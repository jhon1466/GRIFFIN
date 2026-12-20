using Griffin.Common.Protocol;
using Griffin.GameServer.Extensions;
using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Packets;
using Griffin.Common.Proto;
using Griffin.GameServer.Services.Darkov;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The anniversary cake (周年蛋糕, activity 67010 of client 4.0.5171, messages unknown to the protos), from the official capture of 2026-12-19
    /// (R-106). <c>ActivityAnniversary26Data</c> row of the activity: 2 = group of <c>AnniversaryGunData</c> (dolls and their favour levels),
    /// 3 = group of <c>AnniversaryLobbyCakeData</c> (cakes found in the lobby), 4 = group of <c>AnniversaryRankRewardData</c>, 6 = the cake item (91078).
    /// <list type="bullet">
    /// <item>12664 {1 activity} → 12665 {1 {1 activity, 2 map doll → {1 favour, 2 claimed level}, 4 {1 map lobby cake → found}}}.</item>
    /// <item>12666 {1 activity, 2 doll, 3 cakes} → 12667 {1, 2, 3, 4 new favour} + the item update + 12676: each cake is worth 20 favour
    /// (300 + 35 cakes = 1000 in the capture).</item>
    /// <item>12668 {1 activity, 2 lobby cake} → the reward of <c>ActivityAnniversary26ConfigData</c> 1 (10 cakes) + the echo; three lobby cakes a day
    /// (config 6).</item>
    /// <item>12671 {1 activity, 2 doll, 3 levels} → 12672 {1, 2, 3 levels granted}: the levels of <c>AnniversaryGunData</c> whose favour (5) is reached.</item>
    /// <item>12673 {1 activity, 2 doll} → 12674 {1, 2, 3 own entry, 4 [{1 {1 uid, 2 user}, 2 rank, 3 favour, 4 time}]}; 12675 → 12676 {1 [{1 activity,
    /// 2 rank, 4 doll, 5 favour}]} (the capture: rank 99, doll 1090, favour 300).</item>
    /// </list>
    /// </summary>
    public sealed class AnniversaryCakeRawHandler(IAccountStateService accountState, IServerStateStore store, IRewardService rewards, IItemService items,
        IGuildService guilds) : IRawPacketHandler
    {
        private const ushort GetInfo = 12664, GiveCake = 12666, LobbyFinish = 12668, GunLvReward = 12671, GetRank = 12673, MyRank = 12675;
        private const string Key = "anniversary.cake.v1";
        private const string BoardKey = "anniversary.cake.board.v1";
        private const uint FavourPerCake = 20;

        public sealed class State
        {
            public Dictionary<uint, uint> Favour { get; set; } = [];
            public Dictionary<uint, List<uint>> Claimed { get; set; } = [];
            public string Day { get; set; } = "";
            public HashSet<uint> Found { get; set; } = [];
        }

        public sealed class Entry
        {
            public uint Uid { get; set; }
            public uint Doll { get; set; }
            public uint Favour { get; set; }
            public long Time { get; set; }
        }

        public bool TryHandle(Connection connection, ushort rawMsgId, byte[] payload)
        {
            if (rawMsgId is not (GetInfo or GiveCake or LobbyFinish or GunLvReward or GetRank or MyRank) || connection.Account is null)
                return false;
            uint uid = connection.Account.Uid;
            PbMsg req = PbMsg.Parse(payload);
            uint activity = (uint)req.U(1);
            PbMsg? config = RawTables.Rows("ActivityAnniversary26Data").FirstOrDefault(r => r.U(1) == activity)
                ?? RawTables.Rows("ActivityAnniversary26Data").LastOrDefault();
            activity = config is null ? activity : (uint)config.U(1);
            uint cake = config is null ? 91078 : (uint)config.U(6);

            lock (AccountLock.For(uid))
            {
                State s = Load(uid, config);
                switch (rawMsgId)
                {
                    case GetInfo:
                        connection.SendRawPacket(GetInfo + 1, new PbW().M(1, Info(activity, s)).ToArray());
                        break;

                    case GiveCake:
                    {
                        uint doll = (uint)req.U(2), count = (uint)req.U(3);
                        if (count == 0 || !Dolls(config).Contains(doll) || !items.TrySpend(uid, new Dictionary<uint, int> { [cake] = (int)count }, out SC_Items spent))
                        {
                            connection.Refuse((MsgId)GiveCake, HNINDAOJCKP.ItemNotEnough);
                            break;
                        }
                        uint favour = s.Favour[doll] = s.Favour.GetValueOrDefault(doll) + count * FavourPerCake;
                        Save(uid, s);
                        Record(uid, doll, favour);
                        connection.SendRawPacket(GiveCake + 1, new PbW().V(1, (ulong)activity).V(2, (ulong)doll).V(3, (ulong)count).V(4, (ulong)favour).ToArray());
                        connection.Send(new SC_UpdateItem { ItemId = cake, ItemNum = spent.Items.GetValueOrDefault(cake) });
                        connection.SendRawPacket(MyRank + 1, MyRankPayload(uid, activity, s));
                        break;
                    }

                    case LobbyFinish:
                    {
                        uint id = (uint)req.U(2);
                        if (!s.Found.Contains(id) && TodayLobby(config, s).Contains(id))
                        {
                            s.Found.Add(id);
                            Save(uid, s);
                            var push = new List<IMessage>();
                            using (RewardDrops drops = RewardDrops.Begin())
                            {
                                foreach ((uint item, uint n) in LobbyReward(config, cake))
                                    rewards.Grant(uid, item, (int)n, push);
                                drops.Finish(push);
                            }
                            foreach (IMessage m in push.OfType<SC_DropCollect>())
                                connection.Send(m);
                            connection.SendRawPacket(LobbyFinish + 1, new PbW().V(1, (ulong)activity).V(2, (ulong)id).ToArray());
                            foreach (IMessage m in push.Where(m => m is not SC_DropCollect))
                                connection.Send(m);
                        }
                        else
                            connection.SendRawPacket(LobbyFinish + 1, new PbW().V(1, (ulong)activity).V(2, (ulong)id).ToArray());
                        break;
                    }

                    case GunLvReward:
                    {
                        uint doll = (uint)req.U(2);
                        List<uint> wanted = req.Nums(3).Select(x => (uint)x).ToList();
                        uint favour = s.Favour.GetValueOrDefault(doll);
                        List<uint> done = s.Claimed.TryGetValue(doll, out List<uint>? c) ? c : s.Claimed[doll] = [];
                        List<PbMsg> levels = Levels(config, doll).Where(l => favour >= l.U(5) && !done.Contains((uint)l.U(4))
                            && (wanted.Count == 0 || wanted.Contains((uint)l.U(4)))).ToList();
                        var push = new List<IMessage>();
                        using (RewardDrops drops = RewardDrops.Begin())
                        {
                            foreach (PbMsg level in levels)
                            {
                                done.Add((uint)level.U(4));
                                foreach (PbMsg r in level.Msgs(6))
                                    rewards.Grant(uid, (uint)r.U(1), (int)r.U(2), push);
                            }
                            drops.Finish(push);
                        }
                        Save(uid, s);
                        connection.SendRawPacket(GunLvReward + 1, new PbW().V(1, (ulong)activity).V(2, (ulong)doll).Packed(3, levels.Select(l => l.U(4))).ToArray());
                        foreach (IMessage m in push)
                            connection.Send(m);
                        break;
                    }

                    case GetRank:
                    {
                        uint doll = (uint)req.U(2);
                        List<Entry> board = Board(doll);
                        PbW reply = new PbW().V(1, (ulong)activity).V(2, (ulong)doll);
                        int mine = board.FindIndex(e => e.Uid == uid);
                        reply.M(3, new PbW().V(1, (ulong)activity).V(2, mine < 0 ? 0 : (ulong)mine + 1).V(4, (ulong)doll).V(5, (ulong)s.Favour.GetValueOrDefault(doll)));
                        for (int i = 0; i < Math.Min(board.Count, 100); i++)
                        {
                            PbW user = new PbW().V(1, (ulong)board[i].Uid).B(2, guilds.Binary(board[i].Uid).Data.ToByteArray());
                            reply.M(4, new PbW().M(1, user).V(2, (ulong)(ulong)i + 1).V(3, (ulong)board[i].Favour).S(4, board[i].Time));
                        }
                        connection.SendRawPacket(GetRank + 1, reply.ToArray());
                        break;
                    }

                    case MyRank:
                        connection.SendRawPacket(MyRank + 1, MyRankPayload(uid, activity, s));
                        break;
                }
            }
            return true;
        }

        private static IEnumerable<uint> Dolls(PbMsg? config) =>
            RawTables.Rows("AnniversaryGunData").Where(r => config is null || r.U(2) == config.U(2)).Select(r => (uint)r.U(3)).Distinct();

        private static IEnumerable<PbMsg> Levels(PbMsg? config, uint doll) =>
            RawTables.Rows("AnniversaryGunData").Where(r => (config is null || r.U(2) == config.U(2)) && r.U(3) == doll).OrderBy(r => r.U(4));

        /// <summary><c>ActivityAnniversary26ConfigData</c> 1 = {item: count} for a lobby cake (10 cakes).</summary>
        private static IEnumerable<(uint, uint)> LobbyReward(PbMsg? config, uint cake)
        {
            PbMsg? row = RawTables.Rows("ActivityAnniversary26ConfigData").FirstOrDefault();
            List<(uint, uint)> list = row?.Msgs(1).Select(m => ((uint)m.U(1), (uint)m.U(2))).Where(x => x.Item1 != 0).ToList() ?? [];
            return list.Count > 0 ? list : [(cake, 10)];
        }

        /// <summary>Today's lobby cakes: <c>ActivityAnniversary26ConfigData</c> 6 (3) ids of the group, rotating each day (the capture: 26002, 26004, 26006).</summary>
        private static List<uint> TodayLobby(PbMsg? config, State s)
        {
            List<uint> all = RawTables.Rows("AnniversaryLobbyCakeData").Where(r => config is null || r.U(2) == config.U(3)).Select(r => (uint)r.U(1)).OrderBy(x => x).ToList();
            int perDay = (int)Math.Max(1, RawTables.Rows("ActivityAnniversary26ConfigData").FirstOrDefault()?.U(6) ?? 3);
            if (all.Count <= perDay)
                return all;
            int day = (int)(DateTime.UtcNow.AddHours(-5).Date - new DateTime(2020, 1, 1)).TotalDays;
            return all.Where((id, i) => i % 2 == (day + 1) % 2).Take(perDay).ToList();
        }

        private State Load(uint uid, PbMsg? config)
        {
            State s = accountState.Get<State>(uid, Key) ?? new State();
            string today = GuildService.Today();
            if (s.Day != today)
            {
                s.Day = today;
                s.Found.Clear();
            }
            foreach (uint doll in Dolls(config))
                s.Favour.TryAdd(doll, 0);
            return s;
        }

        private void Save(uint uid, State s) => accountState.Set(uid, Key, s);

        private PbW Info(uint activity, State s)
        {
            PbW info = new PbW().V(1, (ulong)activity);
            foreach ((uint doll, uint favour) in s.Favour.Where(f => f.Value > 0).OrderBy(f => f.Key))
            {
                uint claimed = s.Claimed.TryGetValue(doll, out List<uint>? c) && c.Count > 0 ? c.Max() : 0;
                info.M(2, new PbW().V(1, (ulong)doll).M(2, new PbW().V(1, (ulong)favour).V(2, (ulong)claimed)));
            }
            PbW lobby = new();
            foreach (uint id in TodayLobby(RawTables.Rows("ActivityAnniversary26Data").FirstOrDefault(r => r.U(1) == activity), s))
                lobby.M(1, new PbW().V(1, (ulong)id).V(2, s.Found.Contains(id) ? 1ul : 0ul));
            info.M(4, lobby);
            return info;
        }

        private byte[] MyRankPayload(uint uid, uint activity, State s)
        {
            PbW reply = new();
            foreach ((uint doll, uint favour) in s.Favour.Where(f => f.Value > 0).OrderBy(f => f.Key))
            {
                int rank = Board(doll).FindIndex(e => e.Uid == uid);
                reply.M(1, new PbW().V(1, (ulong)activity).V(2, rank < 0 ? 0 : (ulong)rank + 1).V(4, (ulong)doll).V(5, (ulong)favour));
            }
            return reply.ToArray();
        }

        private void Record(uint uid, uint doll, uint favour)
        {
            Dictionary<uint, List<Entry>> all = store.Get<Dictionary<uint, List<Entry>>>(BoardKey) ?? [];
            List<Entry> board = all.TryGetValue(doll, out List<Entry>? b) ? b : all[doll] = [];
            board.RemoveAll(e => e.Uid == uid);
            board.Add(new Entry { Uid = uid, Doll = doll, Favour = favour, Time = GuildService.Now() });
            store.Set(BoardKey, all);
        }

        private List<Entry> Board(uint doll) =>
            (store.Get<Dictionary<uint, List<Entry>>>(BoardKey)?.GetValueOrDefault(doll) ?? []).OrderByDescending(e => e.Favour).ThenBy(e => e.Time).ToList();
    }
}
