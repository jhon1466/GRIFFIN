using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Serilog;

namespace Griffin.GameServer.Services
{
    public sealed class GardenState
    {
        public uint PlantId { get; set; }
        public uint Exp { get; set; }
        /// <summary>Daily growth rate, from 0 (withered) to 4 (thriving).</summary>
        public uint Vitality { get; set; }
        public long LastWaterDay { get; set; } = -1;
        public long LastWaterTime { get; set; }
        public long PlantedAt { get; set; }
        public long LastDecayDay { get; set; } // Legacy saves credited growth immediately at watering.
        public long? GrowthDay { get; set; }
        public long WitheredAt { get; set; }
        public bool Revived { get; set; }
        public int RoomId { get; set; }
        public List<uint> Decorations { get; set; } = [];
        public long PointTime { get; set; }
        public uint WateredDays { get; set; }
        public long LastTaskDay { get; set; } = -1;
        // Keep one claim per configured ID across harvests. The table has no reset period.
        public HashSet<uint> Claims { get; set; } = [];

        public GardenState WithoutPlant() => new()
        {
            RoomId = RoomId, Decorations = Decorations, PointTime = PointTime,
            WateredDays = WateredDays, LastTaskDay = LastTaskDay, Claims = Claims
        };
    }

    /// <summary>
    /// Lobby flower care. The client shows the current rate per day. Water raises the rate,
    /// fertiliser catches up lost growth, and picking requires a full bloom bar.
    /// See the LobbyPlant tables and the in-game planting and revival help.
    /// </summary>
    public interface ILobbyGardenService : IGameService
    {
        HNINDAOJCKP LastError { get; }

        CommonQuestCounters Tasks(uint uid);

        IEnumerable<IMessage> TaskSyncs(uint uid, bool notify = false);

        List<uint> ClaimTasks(uint uid, IEnumerable<uint>? requested, List<IMessage> messages);

        FOMLKMNAKEC Info(uint uid, long now);

        FOMLKMNAKEC? Plant(uint uid, uint plantId, long now);

        /// <summary>Waters; returns (nutrition, time) or null.</summary>
        (uint Vitality, long Time)? Water(uint uid, uint plantId, long now);

        (uint Exp, uint Vitality)? Fertilise(uint uid, uint plantId, List<IMessage> messages, long now);

        bool Harvest(uint uid, uint plantId, List<IMessage> messages, long now);

        bool Dig(uint uid, uint plantId, long now);

        uint? Rescue(uint uid, uint plantId, List<IMessage> messages, long now);

        bool Dress(uint uid, IEnumerable<uint> decorations, long now);

        long? SetPoint(uint uid, int roomId, long now);
    }

    public sealed class LobbyGardenService(
        IAccountStateService accountState,
        ITableService tableService,
        IItemUseService itemUse,
        IRewardService rewardService) : ILobbyGardenService
    {
        private const string StateKey = "lobby.garden";
        private const uint MaxVitality = 4;

        public HNINDAOJCKP LastError { get; private set; }

        private T? Fail<T>(HNINDAOJCKP error)
        {
            LastError = error;
            return default;
        }

        public CommonQuestCounters Tasks(uint uid)
        {
            lock (AccountLock.For(uid))
            {
                var state = Read(uid);
                CommonQuestCounters tasks = new() { Type = CommonQuestCounters.Types.Type.LobbyPlant };
                foreach (var row in tableService.GetTable<LobbyPlantTaskData>())
                {
                    if (row.ConditionNum == 0)
                        continue;
                    tasks.JGOJBNHMJJH[row.Id] = Math.Min(state.WateredDays, row.ConditionNum);
                    if (state.WateredDays >= row.ConditionNum)
                        tasks.Rewards[row.Id] = state.Claims.Contains(row.Id);
                }
                return tasks;
            }
        }

        public IEnumerable<IMessage> TaskSyncs(uint uid, bool notify = false)
        {
            var tasks = Tasks(uid);
            foreach (var group in tasks.JGOJBNHMJJH.GroupBy(p => p.Value))
                yield return new SC_PlayerStatusCounterSync
                {
                    Num = (uint)group.Key,
                    Watchers = { group.Select(p => new PELLFAAPKOL { SystemId = 85, UniqueId = p.Key }) }
                };
            if (notify && tasks.Rewards.Any(p => !p.Value))
                yield return new SC_CommonQuestCountUpdate { Counters = tasks };
        }

        public List<uint> ClaimTasks(uint uid, IEnumerable<uint>? requested, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                var state = Read(uid);
                var ids = requested?.ToHashSet();
                List<uint> taken = [];
                foreach (var row in tableService.GetTable<LobbyPlantTaskData>())
                {
                    if ((ids != null && !ids.Contains(row.Id)) || state.Claims.Contains(row.Id)
                        || row.ConditionNum == 0 || state.WateredDays < row.ConditionNum || row.RewardList.Count != 1)
                        continue;
                    var reward = row.RewardList.Single();
                    if (reward.Value is 0 or > int.MaxValue || !rewardService.Grant(uid, reward.Key, (int)reward.Value, messages).Granted)
                        continue;
                    state.Claims.Add(row.Id);
                    taken.Add(row.Id);
                }
                if (taken.Count > 0)
                    Save(uid, state);
                return taken;
            }
        }

        public FOMLKMNAKEC Info(uint uid, long now)
        {
            lock (AccountLock.For(uid))
                return ToProto(Load(uid, now), now);
        }

        public FOMLKMNAKEC? Plant(uint uid, uint plantId, long now)
        {
            lock (AccountLock.For(uid))
            {
                GardenState state = Load(uid, now);
                if (state.PlantId != 0)
                    return Fail<FOMLKMNAKEC>(HNINDAOJCKP.ClientInputInvalid);

                if (!tableService.GetTable<LobbyPlantData>().Any(p => TableFields.U(p, 1) == plantId))
                    return Fail<FOMLKMNAKEC>(HNINDAOJCKP.ClientInputInvalid);

                state.PlantId = plantId;
                state.Exp = 0;
                state.Vitality = MaxVitality;
                state.LastWaterDay = -1;
                state.GrowthDay = Day(now);
                state.LastWaterTime = 0;
                state.PlantedAt = now;
                state.WitheredAt = 0;
                Save(uid, state);
                return ToProto(state, now);
            }
        }

        public (uint Vitality, long Time)? Water(uint uid, uint plantId, long now)
        {
            lock (AccountLock.For(uid))
            {
                GardenState state = Load(uid, now);
                if (state.PlantId == 0 || state.PlantId != plantId || Withered(state) || state.Exp >= MaxExp())
                    return Fail<(uint, long)?>(HNINDAOJCKP.ClientInputInvalid);

                long today = Day(now);
                if (state.LastWaterDay == today)
                    return Fail<(uint, long)?>(HNINDAOJCKP.LobbyOperationTooFast);

                state.LastWaterDay = today;
                state.LastWaterTime = now;
                state.Vitality = Math.Min(MaxVitality, state.Vitality + 1);
                // Replanting allows care of the new seed, but cannot earn a second day.
                if (state.LastTaskDay < today)
                {
                    state.LastTaskDay = today;
                    state.WateredDays++;
                }
                Save(uid, state);
                return (state.Vitality, now);
            }
        }

        public (uint Exp, uint Vitality)? Fertilise(uint uid, uint plantId, List<IMessage> messages, long now)
        {
            lock (AccountLock.For(uid))
            {
                GardenState state = Load(uid, now);
                if (state.PlantId == 0 || state.PlantId != plantId || Withered(state) || state.Exp >= MaxExp())
                    return Fail<(uint, uint)?>(HNINDAOJCKP.ClientInputInvalid);

                // The acceleration table is the cumulative target for each elapsed day (0, 4, ... 88).
                uint days = (uint)Age(state, now);
                uint target = tableService.GetTable<LobbyPlantAccelerateData>()
                    .Where(r => TableFields.U(r, 1) == days).Select(r => TableFields.U(r, 2))
                    .DefaultIfEmpty(MaxExp()).First();
                if (state.Vitality >= MaxVitality || state.Exp >= target)
                    return Fail<(uint, uint)?>(HNINDAOJCKP.ClientInputInvalid);

                uint fertiliser = Config(10, 1610002);
                if (!itemUse.Spend(uid, new Dictionary<uint, int> { [fertiliser] = 1 }, messages))
                    return Fail<(uint, uint)?>(HNINDAOJCKP.ItemNotEnough);

                state.Exp = Math.Min(MaxExp(), state.Exp + Math.Min(Config(4, 10), target - state.Exp));
                state.Vitality = Math.Min(MaxVitality, state.Vitality + 1);
                Save(uid, state);
                return (state.Exp, state.Vitality);
            }
        }

        public bool Harvest(uint uid, uint plantId, List<IMessage> messages, long now)
        {
            lock (AccountLock.For(uid))
            {
                GardenState state = Load(uid, now);
                if (state.PlantId == 0 || state.PlantId != plantId || Withered(state) || state.Exp < MaxExp())
                    return Fail<bool>(HNINDAOJCKP.ClientInputInvalid);

                IMessage? row = tableService.GetTable<LobbyPlantData>().FirstOrDefault(p => TableFields.U(p, 1) == plantId);
                IReadOnlyList<uint> flowers = row is null ? [] : TableFields.List(row, 4);
                long days = Age(state, now);
                // The tutorial links quality to time. Estimate the rare window from the
                // earliest full bloom (23 resets on 1238494). No explicit cutoff is known.
                uint peakDays = (MaxExp() + MaxVitality - 1) / MaxVitality;
                uint flower = flowers.Count > 1 && days <= peakDays ? flowers[1] : flowers.FirstOrDefault();
                if (flower == 0 || !rewardService.Grant(uid, flower, 1, messages).Granted)
                    return Fail<bool>(HNINDAOJCKP.ClientInputInvalid);

                Log.Information("Garden: account {Uid} harvested plant {Plant} after {Days} day(s): flower {Flower}.", uid, plantId, days, flower);
                Save(uid, state.WithoutPlant());
                return true;
            }
        }

        public bool Dig(uint uid, uint plantId, long now)
        {
            lock (AccountLock.For(uid))
            {
                GardenState state = Load(uid, now);
                if (state.PlantId == 0 || state.PlantId != plantId)
                    return Fail<bool>(HNINDAOJCKP.ClientInputInvalid);

                Save(uid, state.WithoutPlant());
                return true;
            }
        }

        public uint? Rescue(uint uid, uint plantId, List<IMessage> messages, long now)
        {
            lock (AccountLock.For(uid))
            {
                GardenState state = Load(uid, now);
                if (state.PlantId == 0 || state.PlantId != plantId || !Withered(state) || state.Revived
                    || now < state.WitheredAt || now - state.WitheredAt >= Config(7, 7) * 86400L)
                    return Fail<uint?>(HNINDAOJCKP.ClientInputInvalid);

                Dictionary<uint, int> cost = [];
                if (tableService.GetTable<LobbyPlantingConfigData>().FirstOrDefault() is { } config)
                    foreach ((uint item, uint count) in TableFields.Map(config, 8))
                        cost[item] = (int)count;

                if (cost.Count == 0 || !itemUse.Spend(uid, cost, messages))
                    return Fail<uint?>(HNINDAOJCKP.ItemNotEnough);

                state.Vitality = 1;
                state.WitheredAt = 0;
                state.GrowthDay = Day(now);
                state.Revived = true;
                Save(uid, state);
                return state.Vitality;
            }
        }

        public bool Dress(uint uid, IEnumerable<uint> decorations, long now)
        {
            lock (AccountLock.For(uid))
            {
                GardenState state = Load(uid, now);
                state.Decorations = decorations.Distinct().ToList();
                Save(uid, state);
                return true;
            }
        }

        public long? SetPoint(uint uid, int roomId, long now)
        {
            lock (AccountLock.For(uid))
            {
                GardenState state = Load(uid, now);
                state.RoomId = roomId;
                state.PointTime = now;
                Save(uid, state);
                return state.PointTime;
            }
        }

        private static long Day(long time) => GameDay.Number(time);

        private static bool Withered(GardenState state) => state.PlantId != 0 && state.Vitality == 0;

        private uint Config(int column, uint fallback) =>
            tableService.GetTable<LobbyPlantingConfigData>().FirstOrDefault() is { } config && TableFields.U(config, column) is { } value and > 0 ? value : fallback;

        private uint MaxExp() => Config(6, 90);

        private static long Age(GardenState state, long now) => Math.Max(0, Day(now) - Day(state.PlantedAt));

        private GardenState Read(uint uid) => accountState.Get<GardenState>(uid, StateKey) ?? new GardenState();

        // Settle a day once, even after a long absence. At most one day can have been watered
        // since the last save, so the loop ends after at most one full vitality bar plus one day.
        private GardenState Load(uint uid, long now)
        {
            GardenState state = Read(uid);
            uint max = MaxExp();
            if (state.PlantId == 0 || state.Vitality == 0 || state.Exp >= max)
                return state;

            long today = Day(now);
            long day = state.GrowthDay ?? Math.Max(state.LastDecayDay, state.LastWaterDay) + 1;
            if (day >= today)
                return state;

            while (day < today && state.Vitality > 0 && state.Exp < max)
            {
                state.Exp = Math.Min(max, state.Exp + state.Vitality);
                if (day != state.LastWaterDay && state.Exp < max)
                    state.Vitality--;
                day++;
            }

            if (state.Vitality == 0)
                state.WitheredAt = day * 86400 - (long)GameDay.ResetShift.TotalSeconds;
            state.GrowthDay = day;
            Save(uid, state);
            return state;
        }

        private void Save(uint uid, GardenState state) => accountState.Set(uid, StateKey, state);

        private static FOMLKMNAKEC ToProto(GardenState state, long now)
        {
            FOMLKMNAKEC info = new()
            {
                JJGNOPPPPIB = state.PlantId,
                NPJLLHJBFBP = state.Vitality,
                Exp = state.Exp,
                NCINIEDEDFG = state.PlantId == 0 ? 0 : (uint)Age(state, now) + 1,
                GILBGLLFNEK = Withered(state),
                HMPGFCICDPF = state.LastWaterTime,
                APCCCCBNAJC = state.PlantId != 0 && state.LastWaterDay == Day(now),
                RoomId = state.RoomId,
            };
            info.CCOCGNFFIGD.AddRange(state.Decorations);
            return info;
        }
    }
}
