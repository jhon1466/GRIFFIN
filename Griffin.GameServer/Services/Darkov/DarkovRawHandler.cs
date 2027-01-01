using System.Collections.Concurrent;
using System.Text.Json;
using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Packets;
using Serilog;

namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>Rooms in progress, by account, by id and by the connection that plays them.</summary>
    public static class DarkovRooms
    {
        public static readonly ConcurrentDictionary<uint, DarkovRoom> Active = new();
        public static readonly ConcurrentDictionary<ulong, DarkovRoom> ById = new();
        public static readonly ConcurrentDictionary<string, DarkovRoom> ByConnection = new();
        private static long counter;

        static DarkovRooms()
        {
            // Clean up strictly by connection.Id so a reconnecting room on a new socket is never disturbed.
            Connection.Disconnected += conn => ByConnection.TryRemove(conn.Id, out _);
        }

        public static ulong NewRoomId() => 1877000000000000000UL + (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000 + (ulong)(Interlocked.Increment(ref counter) % 1000);
    }

    /// <summary>
    /// The room messages of the mode (march, start, loaded, heartbeat, operations) read from their wire bytes: the checked-in proto types do not describe them (A-145).
    /// The client plays the room on a second connection of its own (the "DarKov channel", opened at the address the march answer gives), where no login happens: the room
    /// is found by its id (start, loaded, heartbeat) and then by the connection.
    /// </summary>
    public sealed class DarkovRawHandler(IAccountStateService accountState, ConnectionManager connections, IRewardService? rewardService = null, IDarkovSeasonService? darkovSeason = null, IItemUseService? itemUseService = null) : IRawPacketHandler
    {
        private const ushort GetInfo = 26000, GetInfoReply = 26001;
        private const ushort GetReconnectInfo = 26060, GetReconnectInfoReply = 26061;
        private const ushort March = 26002, Exit = 26004, Start = 26006, Loaded = 26008, Heartbeat = 26010, Op = 26012, RoomEnd = 26114;
        private const ushort ExitReply = 26005, RoomEndReply = 26115;

        /// <summary>Single source of truth for sending <c>26001 SC_GetDarkovInfo</c> + <c>26111</c> quick-supply state (used by both raw 26000 and login push).</summary>
        public static void SendInfo(IAccountStateService accountState, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
            if (DarkovRooms.Active.TryGetValue(uid, out DarkovRoom? active) && !active.Finished)
                connection.SendRawPacketsWith(DarkovWire.LobbyPackets(profile, active.RoomId, active.Stage, active.SquadHeroIds, active.Suspended));
            else
                connection.SendRawPacketsWith(DarkovWire.LobbyPackets(profile));
        }

        // Dual-channel dispatch contract:
        //   - Lobby requests (26000, DarkovHub.Handled, 26002 March) arrive on the authenticated main connection;
        //     multi-packet answers MUST be batched into a single SendRawPacketsWith(...) call so same-seq frames are not dropped.
        //   - Room requests (26006 Start, 26008 Loaded, 26010 HeartBeat, 26012 Op, 26004 Exit, 26114 RoomEnd) arrive on the
        //     unauthenticated Darkov room socket bound via DarkovRooms.ByConnection; settlement Commit() writes under
        //     AccountLock.For(room.Uid) and pushes SC_DarkovFinished (26014) + lobby refresh back onto the main connection.
        public bool TryHandle(Connection connection, ushort rawMsgId, byte[] payload)
        {
            if (rawMsgId == GetInfo)
            {
                if (connection.Account is null)
                    return false;
                SendInfo(accountState, connection);
                return true;
            }

            if (rawMsgId == GetReconnectInfo)
            {
                if (connection.Account is null)
                    return false;
                uint uid = connection.Account.Uid;
                byte[] reply = DarkovRooms.Active.TryGetValue(uid, out DarkovRoom? active) && !active.Finished
                    ? active.ReconnectInfo(connection.LocalAddress)
                    : [];
                connection.SendRawPacketsWith([(GetReconnectInfoReply, reply)]);
                return true;
            }

            if (DarkovHub.Handled.Contains(rawMsgId))
            {
                // Setting/layout packets (e.g. 26086, 26112) can also be sent from the in-match room channel where connection.Account is null.
                uint? resolvedUid = connection.Account?.Uid ?? Find(connection, 0)?.Uid;
                if (resolvedUid is not { } accountUid)
                    return false;
                List<(ushort, byte[])> answer;
                var mainRewards = new List<IMessage>();
                bool changed;
                lock (AccountLock.For(accountUid))
                {
                    DarkovProfile profile = DarkovProfiles.Load(accountState, accountUid);
                    Action<uint, uint>? grantMain = rewardService is null
                        ? null
                        : (cfg, cnt) =>
                        {
                            if (cfg > 0 && cnt > 0)
                                rewardService.Grant(accountUid, cfg, (int)Math.Min(cnt, int.MaxValue), mainRewards);
                        };
                    Func<uint, uint, bool>? spendMain = itemUseService is null
                        ? null
                        : (cfg, cnt) => cfg > 0 && cnt > 0 && itemUseService.Spend(accountUid, new Dictionary<uint, int> { [cfg] = (int)Math.Min(cnt, int.MaxValue) }, mainRewards);
                    (answer, changed) = DarkovHub.Handle(rawMsgId, PbMsg.Parse(payload), profile, grantMain, spendMain);
                    if (changed)
                        DarkovProfiles.Save(accountState, accountUid, profile);
                }
                if (mainRewards.Count > 0)
                {
                    var latestItems = new Dictionary<uint, int>();
                    foreach (IMessage m in mainRewards)
                        if (m is Griffin.Common.Proto.SC_Items scItems)
                            foreach (var kv in scItems.Items)
                                latestItems[kv.Key] = kv.Value;
                    foreach (var kv in latestItems)
                        mainRewards.Add(new Griffin.Common.Proto.SC_UpdateItem { ItemId = kv.Key, ItemNum = kv.Value });
                }
                // Pack all raw reply/update packets AND main-account reward deltas into ONE sequenced MainMessage
                // (verified in Capture #11 seq=420: [11216?, 26029, 10377, 11202] — sending separate frames with duplicate seq caused the client to drop follow-up 10377/11202 updates).
                if (answer.Count > 0 || mainRewards.Count > 0)
                    connection.SendRawPacketsWith(answer, mainRewards.ToArray());
                if (changed && darkovSeason is not null && connection.Account is not null)
                    darkovSeason.PushTaskSync(connection, accountUid);
                return true;
            }

            if (rawMsgId is not (March or Exit or Start or Loaded or Heartbeat or Op or RoomEnd))
                return false;

            PbMsg request = PbMsg.Parse(payload);
            List<(ushort, byte[])> packets;
            DarkovRoom? room;
            switch (rawMsgId)
            {
                case March:
                {
                    if (connection.Account is null)
                        return false;
                    uint uid = connection.Account.Uid;
                    uint reconnectType = (uint)request.U(3);
                    uint stage = (uint)request.U(1);
                    uint poi = (uint)request.U(6);
                    DarkovProfile profile;
                    bool paidWithItem = false;
                    lock (AccountLock.For(uid))
                    {
                        // Replayed March packets must neither replace the live room nor spend twice.
                        if (DarkovRooms.Active.TryGetValue(uid, out DarkovRoom? existing) && !existing.Finished)
                        {
                            room = existing;
                            packets = room.March(connection.LocalAddress, isReconnect: existing.Started || reconnectType != 0);
                            Log.Information("Darkov: reusing room {Room} (suspended={Suspended}).", room.RoomId, room.Suspended);
                            break;
                        }
                        if (reconnectType != 0 || stage == 0)
                        {
                            connection.SendRawPacketsWith([(DarkovHub.ReportError, new PbW().V(1, March).S(2, -10008).ToArray())]);
                            return true;
                        }
                        profile = DarkovProfiles.Clone(DarkovProfiles.Load(accountState, uid));
                        bool recovery = DarkovCorpseDeploy.IsRecoveryRequest(profile, stage, poi);
                        DateTimeOffset now = DateTimeOffset.UtcNow;
                        if (recovery && !DarkovCorpseDeploy.TryUse(profile, stage, now, out paidWithItem))
                        {
                            // Keep the bag and let the player choose a regular POI explicitly.
                            Log.Information("Darkov: no free recoveries or beacons for stage {Stage}.", stage);
                            connection.SendRawPacketsWith([(DarkovHub.ReportError, new PbW().V(1, March).S(2, -10008).ToArray())]);
                            return true;
                        }
                        bool newStage = !profile.Stages.ContainsKey(stage);
                        if (newStage)
                            profile.Stages[stage] = new DExplore { Since = now.ToUnixTimeSeconds() };
                        room = new DarkovRoom(DarkovRooms.NewRoomId(), stage, DarkovProfiles.Clone(profile), poi, corpseDeploy: recovery) { Uid = uid };
                        packets = room.March(connection.LocalAddress);
                        if (newStage || recovery)
                            DarkovProfiles.Save(accountState, uid, profile);
                        if (existing != null)
                            DarkovRooms.ById.TryRemove(existing.RoomId, out _);
                        DarkovRooms.Active[uid] = room;
                        DarkovRooms.ById[room.RoomId] = room;
                        if (recovery)
                            Log.Information("Darkov: stage {Stage} lost-item recovery, paid={Paid}, free left={Free}.",
                                stage, paidWithItem, DarkovCorpseDeploy.FreeLeft(profile, now));
                    }
                    if (paidWithItem)
                    {
                        (uint beaconCfg, _) = DarkovCorpseDeploy.Cost;
                        packets.Insert(0, (DarkovHub.ItemUpdate, DarkovHub.Update([], profile, [beaconCfg])));
                    }
                    Log.Information("Darkov: room {Room} created for account {Uid} on stage {Stage} ({Units} units), room server {Address}.", room.RoomId, uid, stage, room.Units.Count, connection.LocalAddress);
                    break;
                }
                case Start:
                    room = Find(connection, request.U(1));
                    if (room is null)
                        return false;
                    DarkovRooms.ByConnection[connection.Id] = room;
                    packets = room.Start(isReconnect: request.U(2) == 2);
                    break;
                case Loaded:
                    room = Find(connection, request.U(1));
                    if (room is null)
                        return false;
                    DarkovRooms.ByConnection[connection.Id] = room;
                    packets = room.Loaded(request.I(2));
                    break;
                case Heartbeat:
                    room = Find(connection, request.U(1));
                    if (room is null)
                        return false;
                    packets = room.Heartbeat(request.I(2));
                    break;
                case Op:
                    room = Find(connection, 0);
                    if (room is null)
                        return false;
                    packets = room.Ops(request);
                    break;
                case RoomEnd:
                    room = Find(connection, 0);
                    if (room is null)
                        return false;
                    room.CompleteTutorial();
                    packets = [(RoomEndReply, new PbW().V(1, 1).ToArray())];
                    break;
                default:
                    room = Find(connection, 0);
                    if (room is null)
                    {
                        connection.SendRawPacketsWith([(ExitReply, [])]);
                        return true;
                    }

                    uint exitType = (uint)request.U(1);
                    if (exitType == 2)
                    {
                        // 暂离: preserve the room and everything in it; only abandon on the other exit types.
                        packets = room.Suspend();
                        Log.Information("Darkov: temporary leave, room {Room}, suspended={Suspended}.", room.RoomId, room.Suspended);
                        packets.Add((ExitReply, new PbW().V(1, 2).ToArray()));
                    }
                    else
                    {
                        packets = room.Abandon();
                        packets.Add((ExitReply, exitType != 0 ? new PbW().V(1, exitType).ToArray() : []));
                    }
                    break;
            }

            foreach ((ushort id, byte[] data) in packets)
                connection.SendRawPacketsWith([(id, data)]);
            if (room.Finished && !room.Committed)
                Commit(room);
            return true;
        }

        private DarkovRoom? Find(Connection connection, ulong roomId)
        {
            if (roomId != 0 && DarkovRooms.ById.TryGetValue(roomId, out DarkovRoom? byId))
                return Bind(connection, byId);
            if (DarkovRooms.ByConnection.TryGetValue(connection.Id, out DarkovRoom? bound))
                return bound;
            if (connection.Account is not null && DarkovRooms.Active.TryGetValue(connection.Account.Uid, out DarkovRoom? byAccount))
                return Bind(connection, byAccount);

            // a connection of the room channel that has not said which room it plays (operations carry no room id): the room of the same client that is in progress
            string address = Host(connection.Id);
            var candidates = DarkovRooms.Active.Values.Where(r => !r.Finished && r.Started
                && connections.Connections.Any(c => c.Account?.Uid == r.Uid && Host(c.Id) == address)).ToList();
            return candidates.Count == 1 ? Bind(connection, candidates[0]) : null;
        }

        private static DarkovRoom Bind(Connection connection, DarkovRoom room)
        {
            DarkovRooms.ByConnection[connection.Id] = room;
            return room;
        }

        private static string Host(string endpoint) => endpoint[..Math.Max(0, endpoint.LastIndexOf(':'))];

        /// <summary>The match is over: what the player brought out goes back to the account and the hub (on the main connection) is refreshed.</summary>
        private void Commit(DarkovRoom room)
        {
            DarkovProfile profile;
            int bagBefore;
            lock (AccountLock.For(room.Uid))
            {
                if (room.Committed)
                    return;
                profile = DarkovProfiles.Clone(DarkovProfiles.Load(accountState, room.Uid));
                bagBefore = profile.EffectiveBagSlots();
                room.Settle(profile);
                DarkovQuests.SyncLobbyProgress(profile);
                DarkovProfiles.Save(accountState, room.Uid, profile);
                room.Committed = true;
            }
            Connection? main = connections.Connections.FirstOrDefault(c => c.Account?.Uid == room.Uid);
            if (main is not null)
            {
                if (profile.EffectiveBagSlots() != bagBefore)
                    main.SendRawPacketsWith([DarkovHub.ContainerCapSync(0, profile)]);
                // Verified Mobile #15 seq=34526: SC 26030 (Profile.Exp sync) is pushed on BOTH extraction win AND defeat!
                if (room.Preset == 0 && room.Stage != 9002)
                    main.SendRawPacketsWith([(26030, new PbW().V(1, profile.Exp).ToArray())]);
                main.SendRawPacketsWith([(DarkovQuests.GetReply, new PbW().B(1, DarkovQuests.List(profile)).ToArray())]);
                main.SendRawPacketsWith([(DarkovHub.ExplorationReply, DarkovHub.ExplorationList(profile))]);
                main.SendRawPacketsWith(DarkovWire.LobbyPackets(profile, room.RoomId, room.Stage));
                if (room.FinishedPayload is not null)
                    main.SendRawPacketsWith([(DarkovRoom.MsgFinished, room.FinishedPayload)]);
                List<(ushort, byte[])> upgrades = DarkovHub.TechStatePackets(profile);
                upgrades.Add((DarkovHub.GetTalentReply, DarkovHub.TalentInfoPayload(profile)));
                main.SendRawPacketsWith(upgrades);
                darkovSeason?.PushTaskSync(main, room.Uid);
            }

            DarkovRooms.Active.TryRemove(new KeyValuePair<uint, DarkovRoom>(room.Uid, room));
            DarkovRooms.ById.TryRemove(room.RoomId, out _);

            Log.Information("Darkov: room {Room} of account {Uid} finished ({Result}), exp now {Exp}.", room.RoomId, room.Uid, room.Win ? "won" : "lost", profile.Exp);
        }
    }

    /// <summary>Loads, saves and creates the Darkov profile of an account.</summary>
    public static class DarkovProfiles
    {
        private const string Key = "darkov.profile";

        public static DarkovProfile Load(IAccountStateService state, uint uid)
        {
            DarkovProfile? profile = state.Get<DarkovProfile>(uid, Key);
            if (profile is null)
            {
                profile = Starter();
                Save(state, uid, profile);
            }

            profile.Normalize();
            return profile;
        }

        public static void Save(IAccountStateService state, uint uid, DarkovProfile profile) => state.Set(uid, Key, profile);

        public static DarkovProfile Clone(DarkovProfile profile) => JsonSerializer.Deserialize<DarkovProfile>(JsonSerializer.Serialize(profile))!;

        /// <summary>What a new account starts with: a pistol, some ammunition and bandages.</summary>
        public static DarkovProfile Starter()
        {
            var profile = new DarkovProfile { Level = 1, Exp = 0 };
            profile.Normalize();
            var items = RawTables.ById("EsItemData");
            DItem Make(uint cfg, uint count)
            {
                var item = new DItem { Uid = profile.NewUid(), Cfg = cfg, Count = count };
                if (items.TryGetValue(cfg, out PbMsg? info) && info.U(13) > 0)
                    item.DurCur = item.DurMax = (uint)info.U(13);
                return item;
            }

            profile.Equip[1] = Make(3052001, 1);
            profile.Bag[0] = Make(3071001, 90);
            profile.Bag[1] = Make(3130201, 5);
            profile.Bag[2] = Make(3130101, 3);
            profile.Bag[3] = Make(3010101, 2);
            profile.QuickSlots[0] = 3130201;
            profile.Ammo[3041001] = 5000;
            profile.Ammo[3041002] = 1;
            return profile;
        }
    }
}
