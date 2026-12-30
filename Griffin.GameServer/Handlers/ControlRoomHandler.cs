using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.GameServer.Extensions;
using Griffin.Common.Table;
using Griffin.Database.Services;
using Griffin.GameServer.Services;
using Griffin.GameServer.Services.Darkov;
using Serilog;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// Control room (<c>调度室</c>), verified against official 4.0 Capture #12 (<c>20261230-231300</c> seq=214..559):
    /// <list type="bullet">
    /// <item><b>Production timers (<see cref="KOEDCHCBJNJ"/>)</b>: <c>JEELHBDIIHI</c> (f1) stores accumulated <b>seconds</b> (NOT integer items)
    /// and <c>RefreshTime</c> (f2) is the client-clock start timestamp (<c>0</c> pauses overflow stamina when commander stamina &lt; 240).
    /// Gain materials (<c>ControlRoomMaterialData</c>: col 2 = per-day rate, col 3 = unit cap) yield <c>86400 / rate</c> seconds per unit
    /// (verified seq=217->525: item 25 at 2400/day = 36s/unit, 584s elapsed -> withdraw 16, remainder <c>584 - 16*36 = 8s</c>).
    /// Overflow stamina (<c>ControlRoomData</c>: col 4 = overflow conversion ratio 0.25..1.0, col 5 = unit cap 30..100) yields
    /// <c>300 / ratio</c> seconds per unit (verified seq=214->216 &amp; Capture #10: Lv.1 = 1200s/unit, cap = 36000s = 30 stamina).
    /// Withdrawals emit <c>SC_DropCollect</c> (source 261/263) + <c>SC_ControlRoomItemProductUpdate</c> (22020) + reply.</item>
    /// <item><b>Dispatches (<c>ControlRoomDispatchPlaceData</c> + <c>ControlRoomDispatchTagData</c>)</b>: <c>SC_ControlRoomDispatch</c>
    /// carries both <c>BKIHEHENEAG</c> (f2 = placeId) and <c>ALPADFHJFBJ.NHNBEILIKHN</c> (f3 = matched duty tag ids, verified 4/4 in
    /// seq=306/313/558/559). Settling pays base reward (col 5) plus extra reward (col 6) when all required place tags (col 4) are matched.</item>
    /// <item><b>Room upgrade &amp; milestones</b>: <c>ControlRoomData</c> col 3 costs item 191001 (<c>复合建材</c>); <c>SC_ControlRoomInfo</c>
    /// reports <c>GANJJEKKNMJ</c> (completed dispatches) and <c>MFNMINHPEJF</c> (claimed milestone ids).</item>
    /// </list>
    /// <c>GRIFFIN_CONTROLROOM_TIME_SCALE</c> speeds the clocks up (tests use it; default 1).
    /// </summary>
    public sealed class ControlRoomHandler(
        IAccountStateService accountState,
        IAccountService accountService,
        ITableService tableService,
        IRewardService rewardService,
        IItemUseService itemUse,
        IStaminaService staminaService,
        IDailyQuestProgressService questProgress) : ControlRoomHandlerBase
    {
        public const string StateKey = "controlroom";
        private const int CommanderStaminaCap = 240;
        private const double BaseStaminaIntervalSeconds = 300.0;

        public sealed class RoomState
        {
            public uint Level { get; set; } = 1;
            /// <summary>True once <see cref="GainSeconds"/> and <see cref="StaminaSeconds"/> hold seconds (migrated from legacy unit fields).</summary>
            public bool UsesSeconds { get; set; }
            /// <summary>The material the room produces (0 = none), accumulated seconds waiting to be withdrawn and last tick (real UTC seconds).</summary>
            public uint GainItem { get; set; }
            public double GainStored { get; set; }
            public double GainSeconds { get; set; }
            public long GainTick { get; set; }
            /// <summary>Overflow stamina accumulated seconds and last tick (real UTC seconds; 0 = paused because commander stamina &lt; 240).</summary>
            public double StaminaStored { get; set; }
            public double StaminaSeconds { get; set; }
            public long StaminaTick { get; set; }
            public uint Completed { get; set; }
            public string WeekKey { get; set; } = string.Empty;
            public List<uint> ClaimedTotals { get; set; } = [];
            public Dictionary<uint, Dispatch> Dispatches { get; set; } = [];
        }

        public sealed class Dispatch
        {
            public List<uint> Guns { get; set; } = [];
            public long Start { get; set; }
            public List<uint> Tags { get; set; } = [];
        }

        private static readonly double TimeScale = double.TryParse(Environment.GetEnvironmentVariable("GRIFFIN_CONTROLROOM_TIME_SCALE"),
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double scale) && scale > 0 ? scale : 1;

        private static readonly object TagCacheGate = new();
        private static int tagCacheGen = -1;
        private static Dictionary<uint, HashSet<uint>>? tagGunsCache;
        private static Dictionary<uint, List<uint>>? placeTagsCache;
        private static Dictionary<uint, IReadOnlyList<(uint ItemId, uint Count)>>? placeExtraRewardsCache;
        private static Dictionary<uint, uint>? loveExpOfferCache;
        private static Dictionary<uint, IReadOnlyList<(uint ItemId, uint Count)>>? levelDispatchBaseBonusCache;
        private static Dictionary<uint, IReadOnlyList<(uint ItemId, uint Count)>>? levelDispatchTagBonusCache;
        private static int maxConcurrentDispatchesCache = 5;

        private static IReadOnlyList<(uint ItemId, uint Count)> ParseRewardMap(PbMsg row, int fieldNumber)
        {
            var list = new List<(uint, uint)>();
            foreach (PbMsg entry in row.Msgs(fieldNumber))
            {
                List<ulong> ks = entry.Nums(1);
                List<ulong> vs = entry.Nums(2);
                int n = Math.Min(ks.Count, vs.Count);
                for (int i = 0; i < n; i++)
                    if (ks[i] > 0 && vs[i] > 0)
                        list.Add(((uint)ks[i], (uint)vs[i]));
            }
            return list;
        }

        private static void EnsureDispatchTablesLocked()
        {
            int gen = TableService.Generation;
            if (tagGunsCache is not null && tagCacheGen == gen)
                return;

            var tags = new Dictionary<uint, HashSet<uint>>();
            foreach (PbMsg row in RawTables.Rows("ControlRoomDispatchTagData"))
            {
                uint tagId = (uint)row.U(1);
                if (tagId == 0)
                    continue;
                tags[tagId] = row.Nums(3).Select(v => (uint)v).Where(v => v != 0).ToHashSet();
            }

            var pTags = new Dictionary<uint, List<uint>>();
            var pExtras = new Dictionary<uint, IReadOnlyList<(uint, uint)>>();
            foreach (PbMsg row in RawTables.Rows("ControlRoomDispatchPlaceData"))
            {
                uint placeId = (uint)row.U(1);
                if (placeId == 0)
                    continue;
                pTags[placeId] = row.Nums(4).Select(v => (uint)v).Where(v => v != 0).ToList();
                pExtras[placeId] = ParseRewardMap(row, 6);
            }

            var loveOffer = new Dictionary<uint, uint>();
            foreach (PbMsg row in RawTables.Rows("ControlRoomExpOfferData"))
            {
                uint lv = (uint)row.U(1);
                if (lv > 0)
                    loveOffer[lv] = (uint)row.U(2);
            }

            var lvBaseBonus = new Dictionary<uint, IReadOnlyList<(uint, uint)>>();
            var lvTagBonus = new Dictionary<uint, IReadOnlyList<(uint, uint)>>();
            foreach (PbMsg row in RawTables.Rows("ControlRoomData"))
            {
                uint lv = (uint)row.U(1);
                if (lv == 0)
                    continue;
                lvBaseBonus[lv] = ParseRewardMap(row, 7);
                lvTagBonus[lv] = ParseRewardMap(row, 8);
            }

            int maxConcurrent = 5;
            foreach (PbMsg row in RawTables.Rows("ControlRoomConfigData"))
            {
                uint v = (uint)row.U(4);
                if (v > 0)
                {
                    maxConcurrent = (int)v;
                    break;
                }
            }

            tagGunsCache = tags;
            placeTagsCache = pTags;
            placeExtraRewardsCache = pExtras;
            loveExpOfferCache = loveOffer;
            levelDispatchBaseBonusCache = lvBaseBonus;
            levelDispatchTagBonusCache = lvTagBonus;
            maxConcurrentDispatchesCache = maxConcurrent;
            tagCacheGen = gen;
        }

        private static int MaxConcurrentDispatches()
        {
            lock (TagCacheGate)
            {
                EnsureDispatchTablesLocked();
                return maxConcurrentDispatchesCache;
            }
        }

        private static (IReadOnlyList<(uint ItemId, uint Count)> BaseBonus, IReadOnlyList<(uint ItemId, uint Count)> TagBonus) LevelDispatchBonuses(uint level)
        {
            lock (TagCacheGate)
            {
                EnsureDispatchTablesLocked();
                return (
                    levelDispatchBaseBonusCache!.GetValueOrDefault(level) ?? [],
                    levelDispatchTagBonusCache!.GetValueOrDefault(level) ?? []);
            }
        }

        /// <summary>
        /// Computes total Control Room sync EXP (<c>同调数据</c>) from owned dolls' <c>LoveLevel</c> using
        /// <c>ControlRoomExpOfferData</c> (Lv.1=0, Lv.2=10, Lv.3=30, Lv.4=60, Lv.5=100, Lv.6=110, Lv.7=125, Lv.8=150, Lv.9=185).
        /// </summary>
        public static uint ComputeSyncExp(IEnumerable<Griffin.Database.Entities.GunEntity> guns)
        {
            Dictionary<uint, uint> offer;
            lock (TagCacheGate)
            {
                EnsureDispatchTablesLocked();
                offer = loveExpOfferCache!;
            }

            uint total = 0;
            foreach (Griffin.Database.Entities.GunEntity gun in guns)
                total += offer.GetValueOrDefault(gun.LoveLevel);
            return total;
        }

        /// <summary>Monday 05:00 UTC+8 (midnight of <see cref="GameDay.Now"/>) week key (<c>yyyy-MM-dd</c>).</summary>
        public static string CurrentWeekKey()
        {
            DateTimeOffset today = GameDay.Now();
            int offsetFromMonday = ((int)today.DayOfWeek + 6) % 7;
            return today.Date.AddDays(-offsetFromMonday).ToString("yyyy-MM-dd");
        }

        /// <summary>Resets weekly dispatch count and milestone claims on Monday 05:00 UTC+8 rollover.</summary>
        public static bool EnsureCurrentWeek(RoomState state)
        {
            string week = CurrentWeekKey();
            if (string.IsNullOrEmpty(state.WeekKey))
            {
                state.WeekKey = week;
                return false;
            }
            if (string.Equals(state.WeekKey, week, StringComparison.Ordinal))
                return false;
            state.WeekKey = week;
            state.Completed = 0;
            state.ClaimedTotals.Clear();
            return true;
        }

        private static List<uint> MatchedTags(uint placeId, IReadOnlyCollection<uint> guns)
        {
            lock (TagCacheGate)
            {
                EnsureDispatchTablesLocked();
                if (!placeTagsCache!.TryGetValue(placeId, out List<uint>? required) || required.Count == 0)
                    return [];
                var matched = new List<uint>();
                foreach (uint tagId in required)
                    if (tagGunsCache!.TryGetValue(tagId, out HashSet<uint>? tagGuns) && guns.Any(tagGuns.Contains))
                        matched.Add(tagId);
                return matched;
            }
        }

        private static (List<uint> RequiredTags, IReadOnlyList<(uint ItemId, uint Count)> ExtraReward) PlaceBonus(uint placeId)
        {
            lock (TagCacheGate)
            {
                EnsureDispatchTablesLocked();
                return (
                    placeTagsCache!.GetValueOrDefault(placeId) ?? [],
                    placeExtraRewardsCache!.GetValueOrDefault(placeId) ?? []);
            }
        }

        private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        /// <summary>
        /// The state keeps real (UTC) seconds, but the client computes elapsed times against ITS clock (<c>SC_Sync</c>, the game clock, months behind
        /// the real one): a real timestamp made "stored + (clientNow - refresh)" hugely negative, and the stamina purchase dialog (which reads the
        /// stored stamina of the room) crashed with a stack overflow. Every timestamp sent is re-expressed in the client's clock, keeping the
        /// elapsed time. ASSUMPTION A-52.
        /// </summary>
        private static long ToGame(Connection connection, long realSeconds) =>
            realSeconds <= 0 ? 0 : connection.GameClockSeconds() - Math.Max(0, Now() - realSeconds);

        private static ALPADFHJFBJ ToProto(Connection connection, uint placeId, Dispatch dispatch)
        {
            ALPADFHJFBJ proto = new() { StartTime = ToGame(connection, dispatch.Start) };
            proto.GGOLBAILKIO.AddRange(dispatch.Guns);
            List<uint> tags = dispatch.Tags.Count > 0 ? dispatch.Tags : MatchedTags(placeId, dispatch.Guns);
            proto.NHNBEILIKHN.AddRange(tags);
            return proto;
        }

        private IMessage? Place(uint id) => tableService.GetTable<ControlRoomDispatchPlaceData>().FirstOrDefault(p => TableFields.U(p, 1) == id);

        private IMessage? Material(uint item) => tableService.GetTable<ControlRoomMaterialData>().FirstOrDefault(m => TableFields.U(m, 1) == item);

        private static uint ByLevel(IMessage material, int column, uint level) =>
            TableFields.Map(material, column).Where(pair => pair.Key == level).Select(pair => pair.Value).FirstOrDefault();

        private (double SecPerStamina, double CapSec, uint CapUnits) StaminaParams(uint level)
        {
            IMessage? room = tableService.GetTable<ControlRoomData>().FirstOrDefault(r => TableFields.U(r, 1) == level);
            double ratio = room is null ? 0.25 : TableFields.Double(room, 4);
            if (ratio <= 0)
                ratio = 0.25;
            uint capUnits = room is null ? 30u : TableFields.U(room, 5);
            double secPerStamina = BaseStaminaIntervalSeconds / ratio;
            return (secPerStamina, capUnits * secPerStamina, capUnits);
        }

        private (double SecPerItem, double CapSec, uint CapUnits) GainParams(uint itemId, uint level)
        {
            if (itemId == 0 || Material(itemId) is not { } material)
                return (0, 0, 0);
            uint ratePerDay = ByLevel(material, 2, level);
            uint capUnits = ByLevel(material, 3, level);
            if (ratePerDay == 0 || capUnits == 0)
                return (0, 0, 0);
            double secPerItem = 86400.0 / ratePerDay;
            return (secPerItem, capUnits * secPerItem, capUnits);
        }

        /// <summary>Loads and normalizes persisted Control Room state (migration + weekly rollover) for both handler and GM endpoints.</summary>
        public static RoomState LoadNormalized(IAccountStateService accountState, ITableService tables, uint uid)
        {
            RoomState state = accountState.Get<RoomState>(uid, StateKey) ?? new RoomState();
            if (state.Level == 0)
                state.Level = 1;
            if (!state.UsesSeconds)
            {
                // Migrate legacy unit-based stored values into exact seconds without losing progress.
                var (secPerSt, stCapSec, _) = ComputeStaminaParams(tables, state.Level);
                if (state.StaminaStored > 0)
                    state.StaminaSeconds = Math.Min(stCapSec, state.StaminaStored * secPerSt);
                var (secPerGain, gainCapSec, _) = ComputeGainParams(tables, state.GainItem, state.Level);
                if (state.GainStored > 0 && secPerGain > 0)
                    state.GainSeconds = Math.Min(gainCapSec, state.GainStored * secPerGain);
                state.UsesSeconds = true;
            }
            EnsureCurrentWeek(state);
            return state;
        }

        private RoomState Load(uint uid) => LoadNormalized(accountState, tableService, uid);

        /// <summary>Builds a full <see cref="SC_ControlRoomInfo"/> snapshot from persisted state (also used by GM live push).</summary>
        public static SC_ControlRoomInfo BuildInfoMessage(Connection connection, RoomState state)
        {
            SC_ControlRoomInfo info = new()
            {
                LIGIJKFNABP = new FOFHJPHAJBB
                {
                    Level = state.Level == 0 ? 1u : state.Level,
                    DFABABLCGHH = new KOEDCHCBJNJ
                    {
                        JEELHBDIIHI = (long)Math.Floor(Math.Max(0, state.StaminaSeconds)),
                        RefreshTime = state.StaminaTick > 0 ? ToGame(connection, state.StaminaTick) : 0,
                    },
                    GANJJEKKNMJ = state.Completed,
                    NOMKAFOLOIO = 0,
                    BBBLPEMJMJN = 0,
                },
            };
            info.LIGIJKFNABP.MFNMINHPEJF.AddRange(state.ClaimedTotals);
            foreach ((uint place, Dispatch dispatch) in state.Dispatches)
                info.LIGIJKFNABP.BCFPLLOKLOJ[place] = ToProto(connection, place, dispatch);
            if (state.GainItem != 0)
            {
                info.LIGIJKFNABP.OIMEBMHAFPE[state.GainItem] = new KOEDCHCBJNJ
                {
                    JEELHBDIIHI = (long)Math.Floor(Math.Max(0, state.GainSeconds)),
                    RefreshTime = ToGame(connection, state.GainTick == 0 ? Now() : state.GainTick),
                };
            }
            return info;
        }

        /// <summary>Exposes stamina production parameters for GM Tools production refill.</summary>
        public static (double SecPerStamina, double CapSec, uint CapUnits) ComputeStaminaParams(ITableService tables, uint level)
        {
            IMessage? room = tables.GetTable<ControlRoomData>().FirstOrDefault(r => TableFields.U(r, 1) == level);
            double ratio = room is null ? 0.25 : TableFields.Double(room, 4);
            if (ratio <= 0)
                ratio = 0.25;
            uint capUnits = room is null ? 30u : TableFields.U(room, 5);
            double secPerStamina = BaseStaminaIntervalSeconds / ratio;
            return (secPerStamina, capUnits * secPerStamina, capUnits);
        }

        /// <summary>Exposes material production parameters for GM Tools production refill.</summary>
        public static (double SecPerItem, double CapSec, uint CapUnits) ComputeGainParams(ITableService tables, uint itemId, uint level)
        {
            if (itemId == 0)
                return (0, 0, 0);
            IMessage? material = tables.GetTable<ControlRoomMaterialData>().FirstOrDefault(m => TableFields.U(m, 1) == itemId);
            if (material is null)
                return (0, 0, 0);
            uint ratePerDay = ByLevel(material, 2, level);
            uint capUnits = ByLevel(material, 3, level);
            if (ratePerDay == 0 || capUnits == 0)
                return (0, 0, 0);
            double secPerItem = 86400.0 / ratePerDay;
            return (secPerItem, capUnits * secPerItem, capUnits);
        }

        private bool IsCommanderStaminaFull(uint uid, Connection connection) =>
            staminaService.GetOrSeed(uid, StaminaService.StartingValue, connection.GameClockSeconds()).Value >= CommanderStaminaCap;

        /// <summary>Updates stored stamina seconds and pause/resume clock according to whether commander stamina is overflowing (>= 240).</summary>
        private void SyncStaminaClock(uint uid, Connection connection, RoomState state, bool forceSettle)
        {
            long now = Now();
            var (_, capSec, _) = StaminaParams(state.Level);
            bool overflowing = IsCommanderStaminaFull(uid, connection);

            if (overflowing)
            {
                if (state.StaminaTick == 0)
                {
                    state.StaminaTick = now;
                }
                else if (forceSettle)
                {
                    double elapsed = Math.Max(0, now - state.StaminaTick) * TimeScale;
                    state.StaminaSeconds = Math.Min(capSec, state.StaminaSeconds + elapsed);
                    state.StaminaTick = now;
                }
            }
            else if (state.StaminaTick != 0)
            {
                double elapsed = Math.Max(0, now - state.StaminaTick) * TimeScale;
                state.StaminaSeconds = Math.Min(capSec, state.StaminaSeconds + elapsed);
                state.StaminaTick = 0; // paused until commander stamina reaches cap again
            }
        }

        private void SettleGain(RoomState state)
        {
            long now = Now();
            var (secPerItem, capSec, _) = GainParams(state.GainItem, state.Level);
            if (secPerItem > 0 && state.GainTick > 0)
            {
                double elapsed = Math.Max(0, now - state.GainTick) * TimeScale;
                state.GainSeconds = Math.Min(capSec, state.GainSeconds + elapsed);
            }
            state.GainTick = now;
        }

        private KOEDCHCBJNJ BuildStaminaProto(Connection connection, RoomState state) => new()
        {
            JEELHBDIIHI = (long)Math.Floor(Math.Max(0, state.StaminaSeconds)),
            RefreshTime = state.StaminaTick > 0 ? ToGame(connection, state.StaminaTick) : 0,
        };

        private KOEDCHCBJNJ BuildGainProto(Connection connection, RoomState state) => new()
        {
            JEELHBDIIHI = (long)Math.Floor(Math.Max(0, state.GainSeconds)),
            RefreshTime = ToGame(connection, state.GainTick == 0 ? Now() : state.GainTick),
        };

        public override void HandleControlRoomWithdrawStamina(CS_ControlRoomWithdrawStamina request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                RoomState state = Load(uid);
                SyncStaminaClock(uid, connection, state, forceSettle: true);
                var (secPerStamina, capSec, _) = StaminaParams(state.Level);
                uint available = secPerStamina > 0 ? (uint)Math.Floor(state.StaminaSeconds / secPerStamina) : 0;

                if (request.Num == 0 || available < request.Num)
                {
                    connection.Refuse(MsgId.MsgCsControlRoomWithdrawStamina, HNINDAOJCKP.ItemNotEnough);
                    return;
                }

                // Matches Capture #12 seq=216: withdrawing from cap leaves 0s; partial withdrawal keeps remainder seconds.
                double deduct = request.Num * secPerStamina;
                state.StaminaSeconds = state.StaminaSeconds >= capSec - 0.5 && request.Num == available
                    ? 0
                    : Math.Max(0, state.StaminaSeconds - deduct);
                long now = Now();
                StaminaBalance balance = staminaService.Add(uid, (int)request.Num, StaminaService.StartingValue, connection.GameClockSeconds());
                state.StaminaTick = balance.Value >= CommanderStaminaCap ? now : 0;
                accountState.Set(uid, StateKey, state);

                // Official order (Capture #12 seq=216): DropCollect(261) -> StaminaUpdate(11203) -> ProductUpdate(22020) -> WithdrawStamina(22005)
                var drop = new SC_DropCollect();
                drop.Drops.Add(new UserDropCache { ItemId = 101, ItemNum = request.Num, CIPFHAHNMBM = FMMNODBGEJC.ControlRoomWithdrawStamina });
                connection.SendUnsequenced(drop);
                connection.SendRawPacketsWith(
                    [((ushort)MsgId.MsgScStaminaTypeResourceUpdate, StaminaService.BuildUpdatePayload(101, balance))],
                    new SC_ControlRoomItemProductUpdate { Item = BuildStaminaProto(connection, state), ItemId = 101 },
                    new SC_ControlRoomWithdrawStamina());
            }
        }

        private SC_ControlRoomSetGainItem GainMap(Connection connection, RoomState state)
        {
            SC_ControlRoomSetGainItem reply = new();
            if (state.GainItem != 0)
                reply.OIMEBMHAFPE[state.GainItem] = BuildGainProto(connection, state);
            return reply;
        }

        public override void HandleControlRoomSetGainItem(CS_ControlRoomSetGainItem request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                RoomState state = Load(uid);
                var (secPerItem, _, _) = GainParams(request.ItemId, state.Level);
                if (secPerItem <= 0)
                {
                    connection.Refuse(MsgId.MsgCsControlRoomSetGainItem, HNINDAOJCKP.ControlRoomGainItemLocked);
                    return;
                }

                if (state.GainItem != request.ItemId)
                {
                    state.GainItem = request.ItemId;
                    state.GainSeconds = 0;
                    state.GainTick = Now();
                }
                else if (state.GainTick == 0)
                {
                    state.GainTick = Now();
                }

                accountState.Set(uid, StateKey, state);
                connection.Send(GainMap(connection, state));
            }
        }

        public override void HandleControlRoomWithdrawGainItem(CS_ControlRoomWithdrawGainItem request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                RoomState state = Load(uid);
                if (state.GainItem == 0 || state.GainItem != request.ItemId)
                {
                    connection.Refuse(MsgId.MsgCsControlRoomWithdrawGainItem, HNINDAOJCKP.ControlRoomWithdrawGainItemNotInProduct);
                    return;
                }

                SettleGain(state);
                var (secPerItem, _, _) = GainParams(state.GainItem, state.Level);
                uint available = secPerItem > 0 ? (uint)Math.Floor(state.GainSeconds / secPerItem) : 0;
                if (request.Num == 0 || available < request.Num)
                {
                    connection.Refuse(MsgId.MsgCsControlRoomWithdrawGainItem, HNINDAOJCKP.ControlRoomWithdrawGainItemNotEnough);
                    return;
                }

                // Exact match to Capture #12 seq=525: 584s elapsed - 16*36s = 8s remainder returned in SC_ControlRoomItemProductUpdate.
                state.GainSeconds = Math.Max(0, state.GainSeconds - request.Num * secPerItem);
                state.GainTick = Now();
                accountState.Set(uid, StateKey, state);

                using RewardDrops drops = RewardDrops.Begin();
                List<IMessage> messages = [];
                rewardService.Grant(uid, request.ItemId, (int)request.Num, messages);
                drops.Finish(messages);
                messages.Add(new SC_ControlRoomItemProductUpdate { Item = BuildGainProto(connection, state), ItemId = request.ItemId });
                messages.Add(new SC_ControlRoomWithdrawGainItem());
                connection.SendAutoEncrypted(ClaimBatch.Order(messages, FMMNODBGEJC.ControlRoomWithdrawGainItem,
                    m => m is SC_ControlRoomItemProductUpdate or SC_ControlRoomWithdrawGainItem));
            }
        }

        public override void HandleControlRoomInfo(CS_ControlRoomInfo request, Connection connection)
        {
            RoomState state;
            if (connection.Account is null)
            {
                state = new RoomState { UsesSeconds = true };
            }
            else
            {
                uint uid = connection.Account.Uid;
                lock (AccountLock.For(uid))
                {
                    state = Load(uid);
                    // Preserve RefreshTime without resetting when already running (matches Capture #12 seq=522/556).
                    SyncStaminaClock(uid, connection, state, forceSettle: false);
                    if (state.GainItem != 0 && state.GainTick == 0)
                        state.GainTick = Now();
                    accountState.Set(uid, StateKey, state);
                }
            }

            connection.Send(BuildInfoMessage(connection, state));
        }

        public override void HandleControlRoomDispatch(CS_ControlRoomDispatch request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                RoomState state = Load(uid);
                IMessage? place = Place(request.BGDEDEFLJJO);
                uint needed = place is null ? 0 : TableFields.U(place, 8);
                List<uint> owned = accountService.GetByUid(uid)?.Guns.Select(g => g.GunId).ToList() ?? [];
                List<uint> guns = request.GGOLBAILKIO.Distinct().ToList();
                bool busy = state.Dispatches.Values.Any(d => d.Guns.Intersect(guns).Any());
                bool atMaxDispatches = state.Dispatches.Count >= MaxConcurrentDispatches();
                if (place is null || state.Dispatches.ContainsKey(request.BGDEDEFLJJO) || TableFields.U(place, 9) > state.Level
                    || atMaxDispatches || guns.Count == 0 || (needed > 0 && guns.Count > needed) || guns.Any(g => !owned.Contains(g)) || busy)
                {
                    Log.Warning("ControlRoomDispatch {Place} refused for account {Uid} (guns {Guns}, active={Active}).", request.BGDEDEFLJJO, uid, string.Join(",", guns), state.Dispatches.Count);
                    connection.Refuse(MsgId.MsgCsControlRoomDispatch, place is null ? HNINDAOJCKP.ClientInputInvalid
                        : state.Dispatches.ContainsKey(request.BGDEDEFLJJO) ? HNINDAOJCKP.ControlRoomDispatchPlaceIsUsing
                        : TableFields.U(place, 9) > state.Level ? HNINDAOJCKP.ControlRoomDispatchPlaceIsLocked
                        : atMaxDispatches ? HNINDAOJCKP.ControlRoomDispatchReachMaxNum
                        : guns.Any(g => !owned.Contains(g)) ? HNINDAOJCKP.GunNotFound
                        : busy ? HNINDAOJCKP.ControlRoomGunUsedInAnotherDispatch
                        : HNINDAOJCKP.ControlRoomDispatchGunNumNotMatch);
                    return;
                }

                List<uint> matched = MatchedTags(request.BGDEDEFLJJO, guns);
                Dispatch dispatch = new() { Guns = guns, Start = Now(), Tags = matched };
                state.Dispatches[request.BGDEDEFLJJO] = dispatch;
                accountState.Set(uid, StateKey, state);
                // Matches Capture #12 seq=306/313/558/559: reply includes BKIHEHENEAG = placeId and NHNBEILIKHN = matched tags.
                connection.Send(new SC_ControlRoomDispatch
                {
                    HLIHNOCKGLD = ToProto(connection, request.BGDEDEFLJJO, dispatch),
                    BKIHEHENEAG = request.BGDEDEFLJJO,
                });
            }
        }

        public override void HandleControlRoomAbortDispatch(CS_ControlRoomAbortDispatch request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                RoomState state = Load(uid);
                if (!state.Dispatches.Remove(request.BGDEDEFLJJO))
                {
                    connection.Refuse(MsgId.MsgCsControlRoomAbortDispatch, HNINDAOJCKP.ControlRoomDispatchNotExist);
                    return;
                }

                accountState.Set(uid, StateKey, state);
                connection.Send(new SC_ControlRoomAbortDispatch { BGDEDEFLJJO = request.BGDEDEFLJJO });
            }
        }

        public override void HandleControlRoomDispatchSettle(CS_ControlRoomDispatchSettle request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                RoomState state = Load(uid);
                using RewardDrops drops = RewardDrops.Begin();
                List<IMessage> messages = [];
                SC_ControlRoomDispatchSettle response = new();
                foreach (uint placeId in request.HABGIDKHDMP.Distinct())
                {
                    IMessage? place = Place(placeId);
                    if (place is null || !state.Dispatches.TryGetValue(placeId, out Dispatch? dispatch))
                        continue;

                    if (Now() < dispatch.Start + (long)(TableFields.U(place, 7) / TimeScale))
                        continue;

                    var (lvBaseBonus, lvTagBonus) = LevelDispatchBonuses(state.Level);
                    foreach ((uint item, uint count) in TableFields.Map(place, 5))
                        rewardService.Grant(uid, item, (int)count, messages);
                    // ControlRoomData col 7 (OMGIKMPEHNI): extra dispatch records (191004) scaled by Control Room level.
                    foreach ((uint item, uint count) in lvBaseBonus)
                        rewardService.Grant(uid, item, (int)count, messages);

                    // Pay extra reward (place col 6) + ControlRoomData col 8 (ILHBKIEFONP) when all required duty tags (col 4) are matched.
                    var (requiredTags, extraReward) = PlaceBonus(placeId);
                    List<uint> matched = dispatch.Tags.Count > 0 ? dispatch.Tags : MatchedTags(placeId, dispatch.Guns);
                    if (requiredTags.Count > 0 && matched.Count >= requiredTags.Count)
                    {
                        foreach ((uint item, uint count) in extraReward)
                            rewardService.Grant(uid, item, (int)count, messages);
                        foreach ((uint item, uint count) in lvTagBonus)
                            rewardService.Grant(uid, item, (int)count, messages);
                    }

                    state.Dispatches.Remove(placeId);
                    state.Completed++;
                    response.HABGIDKHDMP.Add(placeId);
                }

                if (response.HABGIDKHDMP.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsControlRoomDispatchSettle, HNINDAOJCKP.ControlRoomDispatchTimeNotEnough);
                    return;
                }

                accountState.Set(uid, StateKey, state);
                drops.Finish(messages);
                messages.Add(response);
                connection.SendAutoEncrypted(ClaimBatch.Order(messages, FMMNODBGEJC.ControlRoomDispatchReward,
                    m => m is SC_ControlRoomDispatchSettle));
                questProgress.AddCondition(uid, conditionClass: 1504, link: "41001", amount: (uint)response.HABGIDKHDMP.Count);
            }
        }

        public override void HandleControlRoomUpgrade(CS_ControlRoomUpgrade request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                RoomState state = Load(uid);
                ControlRoomData? next = tableService.GetTable<ControlRoomData>().FirstOrDefault(r => TableFields.U(r, 1) == state.Level + 1);
                if (next is null)
                {
                    connection.Refuse(MsgId.MsgCsControlRoomUpgrade, HNINDAOJCKP.ControlRoomAlreadyReachMaxLevel);
                    return;
                }

                // Official upgrade gate #1: total affection sync EXP (同调数据, ControlRoomData.exp col 2) computed from owned dolls' LoveLevel.
                uint requiredExp = TableFields.U(next, 2);
                if (requiredExp > 0)
                {
                    uint currentExp = ComputeSyncExp(accountService.GetByUid(uid)?.Guns ?? []);
                    if (currentExp < requiredExp)
                    {
                        Log.Information("ControlRoomUpgrade refused for account {Uid}: sync exp {Current}/{Required} for Lv.{Next}.", uid, currentExp, requiredExp, state.Level + 1);
                        connection.Refuse(MsgId.MsgCsControlRoomUpgrade, HNINDAOJCKP.ControlRoomExpNotEnough);
                        return;
                    }
                }

                // Official upgrade gate #2: composite building materials (复合建材 191001, ControlRoomData.upgrade_cost col 3).
                Dictionary<uint, int> cost = TableFields.Map(next, 3).ToDictionary(pair => pair.Key, pair => (int)pair.Value);
                List<IMessage> messages = [];
                if (!itemUse.Spend(uid, cost, messages))
                {
                    connection.Refuse(MsgId.MsgCsControlRoomUpgrade, HNINDAOJCKP.ItemNotEnough);
                    return;
                }

                // Settle current clocks at old level's rates before scaling up to the new level.
                SyncStaminaClock(uid, connection, state, forceSettle: true);
                SettleGain(state);
                var (oldStSec, _, _) = StaminaParams(state.Level);
                var (oldGainSec, _, _) = GainParams(state.GainItem, state.Level);
                double stUnits = oldStSec > 0 ? state.StaminaSeconds / oldStSec : 0;
                double gainUnits = oldGainSec > 0 ? state.GainSeconds / oldGainSec : 0;

                state.Level++;

                // Preserve earned fractional units across the rate change so upgrading never loses stored progress.
                var (newStSec, newStCap, _) = StaminaParams(state.Level);
                var (newGainSec, newGainCap, _) = GainParams(state.GainItem, state.Level);
                state.StaminaSeconds = Math.Min(newStCap, stUnits * newStSec);
                if (newGainSec > 0)
                    state.GainSeconds = Math.Min(newGainCap, gainUnits * newGainSec);

                accountState.Set(uid, StateKey, state);
                messages.Add(new SC_ControlRoomUpgrade { JLHFICPMAEI = state.Level });
                connection.SendAutoEncrypted(messages.ToArray());
            }
        }

        /// <summary>Milestone rewards for the number of finished dispatches (claimed once).</summary>
        public override void HandleControlRoomDispatchReward(CS_ControlRoomDispatchReward request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                RoomState state = Load(uid);
                using RewardDrops drops = RewardDrops.Begin();
                List<IMessage> messages = [];
                SC_ControlRoomDispatchReward response = new();
                foreach (uint id in request.RewardIds.Distinct())
                {
                    ControlRoomDispatchTotalRewardData? row = tableService.GetTable<ControlRoomDispatchTotalRewardData>().FirstOrDefault(r => TableFields.U(r, 1) == id);
                    if (row is null || state.ClaimedTotals.Contains(id) || state.Completed < TableFields.U(row, 2))
                        continue;

                    foreach ((uint item, uint count) in TableFields.Map(row, 3))
                        rewardService.Grant(uid, item, (int)count, messages);

                    state.ClaimedTotals.Add(id);
                    response.RewardIds.Add(id);
                }

                if (response.RewardIds.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsControlRoomDispatchReward, HNINDAOJCKP.ControlRoomDispatchNumNotEnough);
                    return;
                }

                accountState.Set(uid, StateKey, state);
                drops.Finish(messages);
                messages.Add(response);
                connection.SendAutoEncrypted(ClaimBatch.Order(messages, FMMNODBGEJC.ControlRoomDispatchWeekReward,
                    m => m is SC_ControlRoomDispatchReward));
            }
        }

        public override void HandleControlRoomScheme(CS_ControlRoomScheme request, Connection connection)
        {
            SC_ControlRoomScheme response = new()
            {
                FIBHCMPGDIK = new OneUnit
                {
                    OBMLMKKHBIA =
                    {
                        1647247360, 1645478144, 1638859520, 1640563712, 1645678848, 1645744386, 1649742336, 1646723584, 1646724352, 1645413888, 1645545216, 1645611008, 1645807872, 1645873664, 1646136064, 1646201856, 1647447296, 1647513088, 1647578880, 1647710208, 1647841282, 1647907330, 1648300800, 1648366592
                    },
                    OAADPGBJAFC = { 1704003614 },
                    FJFCNNNPACN = 1335002,
                    ELANFNLJCFM = 1335101,
                    GMHAPPNLCPG =
                    {
                        61, 501, 980, 594, 699, 1210, 152, 0, 0
                    },
                    AHGJPJEKGJH = { },
                    CDJLGOLKEBG = { },
                },
                HAOEIOLJDNP = 0,
                KKABLJJJBHM = { },
            };

            // SetWeaponExhibition is persisted by PreferenceResponder, but returning the captured exhibition here made every
            // visit to the control-room weapons wall visually undo the player's selection. This query is the read side of that
            // preference: field 1's selected weapon values map to OneUnit.field 5, and field 2 is already the matching map shape.
            if (connection.Account is not null
                && PreferenceResponder.Recall<CS_ControlRoomSetWeaponExhibition>(accountState, connection.Account.Uid, "ControlRoomSetWeaponExhibition") is { } saved)
            {
                response.FIBHCMPGDIK.GMHAPPNLCPG.Clear();
                response.FIBHCMPGDIK.GMHAPPNLCPG.AddRange(saved.HEBDFNGPBPH.OrderBy(pair => pair.Key).Select(pair => pair.Value));
                response.FIBHCMPGDIK.AHGJPJEKGJH.Clear();
                foreach ((ulong key, uint value) in saved.AHGJPJEKGJH)
                    response.FIBHCMPGDIK.AHGJPJEKGJH[key] = value;
            }

            connection.Send(response);
        }

        // Recycling needs the recycle table of the room, which the client data does not link to the item; the request is confirmed and the item kept.
        public override void HandleControlRoomRecycle(CS_ControlRoomRecycle request, Connection connection) =>
            connection.Send(new SC_ControlRoomRecycle());
    }
}
