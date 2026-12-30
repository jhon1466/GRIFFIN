using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.GameServer.Services.Darkov;
using Serilog;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Control Room doll assessments (<c>调度室 -> 调度考核</c>, <see cref="CommonQuestCounters.Types.Type.GunExamine"/> = 39,
    /// <see cref="PlayerCounterSystem.CounterSystemGunExamine"/> = 49), table-driven from <c>ControlRoomTaskData</c> (213 tasks across
    /// 71 dolls), <c>ControlRoomTaskByGroupData</c> (3 tasks per doll), and <c>ControlRoomExamineRewardData</c> (per-doll 3/3 final reward).
    /// Wire shape verified against official 4.0 captures (<c>20261228-140400 seq=493..853</c>, <c>20261229-184500</c>, <c>20261229-192500 seq=665</c>):
    /// <list type="bullet">
    /// <item><c>SC_PlayerStatusCounterSync</c> (<c>SystemId = 49</c>, <c>UniqueId = taskId</c>, <c>Num = progress</c>) drives progress counters.</item>
    /// <item><c>CommonQuestCounters</c> (<c>Type = GunExamine</c>): <c>Rewards</c> omits unfinished tasks, sets <c>false</c> when claimable and
    /// <c>true</c> when claimed; <c>PhaseRewards</c> sets <c>gunId -> true</c> once the 3/3 final reward is claimed.</item>
    /// <item>Individual tasks are claimed via <c>CS_CommonQuestTakeReward</c> (drop source <see cref="FMMNODBGEJC.ControlRoomGunExamineReward"/> = 265)
    /// and 3/3 final rewards via <c>CS_CommonQuestTakePhaseReward</c> (drop source <see cref="FMMNODBGEJC.ControlRoomGunExamineFinalReward"/> = 266).</item>
    /// </list>
    /// </summary>
    public interface IControlRoomExamineService : IGameService
    {
        /// <summary>Full <see cref="CommonQuestCounters"/> for <c>Type.GunExamine</c> (39) sent in <c>SC_CountSection</c> / <c>SC_QuestCount</c>.</summary>
        CommonQuestCounters Counters(uint uid);

        /// <summary>All non-zero <c>SC_PlayerStatusCounterSync</c> packets (<c>SystemId = 49</c>) for login and Control Room entry.</summary>
        IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint uid);

        /// <summary>Claims completed, unclaimed <c>ControlRoomTaskData</c> tasks; grants rewards and returns claimed task ids.</summary>
        List<uint> ClaimTasks(uint uid, IEnumerable<uint> taskIds, List<IMessage> messages, out HNINDAOJCKP error);

        /// <summary>Claims per-doll 3/3 final rewards (<c>ControlRoomExamineRewardData</c>); requires all tasks of the doll to be claimed.</summary>
        List<uint> ClaimFinalRewards(uint uid, IEnumerable<uint> gunIds, List<IMessage> messages, out HNINDAOJCKP error);

        /// <summary>Claims all claimable tasks and eligible final rewards for batch/multi-quest claim requests.</summary>
        (List<uint> Tasks, List<uint> Finals) ClaimAll(uint uid, List<IMessage> messages);

        /// <summary>Records affection gift(s) sent to <paramref name="gunId"/> and returns live counter + quest update messages.</summary>
        List<IMessage> OnGiftSent(uint uid, uint gunId, uint count = 1);

        /// <summary>Records a battle victory with <paramref name="deployedGunIds"/> (and optional cleared stage) and returns live update messages.</summary>
        List<IMessage> OnBattleWon(uint uid, IEnumerable<uint> deployedGunIds, uint clearedStageId = 0);

        /// <summary>Builds live counter + quest update messages after <paramref name="gunId"/> changes level.</summary>
        List<IMessage> OnGunLevelChanged(uint uid, uint gunId);

        /// <summary>Builds live counter + quest update messages after obtaining new doll(s).</summary>
        List<IMessage> OnGunsObtained(uint uid, IEnumerable<uint> gunIds);

        /// <summary>GM helper: completes &amp; claims every assessment task and per-doll final reward, crediting unclaimed items.</summary>
        (int NewlyClaimedTasks, int NewlyClaimedFinals, int TotalTasks, int TotalDolls, List<IMessage> LiveMessages) CompleteAllForGm(uint uid);

        /// <summary>Returns current assessment claim progress for GM Tools display.</summary>
        (int ClaimedTasks, int TotalTasks, int ClaimedFinals, int TotalDolls) ProgressSummary(uint uid);
    }

    public sealed class ControlRoomExamineState
    {
        /// <summary>Gift count sent per doll (<c>ControlRoomTaskData</c> condition class 1307).</summary>
        public Dictionary<uint, uint> GiftedGuns { get; set; } = [];

        /// <summary>Stages won with each doll deployed (<c>ControlRoomTaskData</c> condition class 1001).</summary>
        public Dictionary<uint, uint> BattleClearedGuns { get; set; } = [];

        /// <summary>Claimed <c>ControlRoomTaskData.Id</c> values.</summary>
        public HashSet<uint> ClaimedTasks { get; set; } = [];

        /// <summary>Claimed <c>ControlRoomExamineRewardData.Id</c> (gunId) values.</summary>
        public HashSet<uint> ClaimedRewards { get; set; } = [];
    }

    public sealed class ControlRoomExamineService(
        IAccountStateService accountState,
        IGunService gunService,
        IRewardService rewardService) : IControlRoomExamineService
    {
        public const uint CounterSystemGunExamine = (uint)PlayerCounterSystem.CounterSystemGunExamine; // 49
        private const string StateKey = "controlroom.examine";

        private sealed record TaskRow(
            uint Id,
            uint GroupGunId,
            uint CondClass,
            uint Target,
            uint Arg1,
            IReadOnlyList<(uint ItemId, uint Count)> Rewards);

        private sealed record TableSnapshot(
            IReadOnlyList<TaskRow> Tasks,
            IReadOnlyDictionary<uint, TaskRow> TaskById,
            IReadOnlyDictionary<uint, IReadOnlyList<TaskRow>> TasksByGroup,
            IReadOnlyDictionary<uint, IReadOnlyList<uint>> GroupTaskIds,
            IReadOnlyDictionary<uint, IReadOnlyList<(uint ItemId, uint Count)>> FinalRewards);

        private static readonly object CacheGate = new();
        private static int cachedGeneration = -1;
        private static TableSnapshot? cachedSnapshot;

        private static TableSnapshot Tables()
        {
            lock (CacheGate)
            {
                int gen = TableService.Generation;
                if (cachedSnapshot is not null && cachedGeneration == gen)
                    return cachedSnapshot;

                var tasks = new List<TaskRow>();
                var byId = new Dictionary<uint, TaskRow>();
                var byGroup = new Dictionary<uint, List<TaskRow>>();

                foreach (PbMsg row in RawTables.Rows("ControlRoomTaskData"))
                {
                    uint id = (uint)row.U(1);
                    if (id == 0)
                        continue;
                    uint group = (uint)row.U(2);
                    uint condClass = (uint)row.U(7);
                    uint target = (uint)Math.Max(1, row.U(8));
                    uint arg1 = (uint)row.U(9);
                    var rewards = DecodeRewardMap(row, 14);
                    var task = new TaskRow(id, group, condClass, target, arg1, rewards);
                    tasks.Add(task);
                    byId[id] = task;
                    if (!byGroup.TryGetValue(group, out var list))
                        byGroup[group] = list = [];
                    list.Add(task);
                }

                var groupTaskIds = new Dictionary<uint, IReadOnlyList<uint>>();
                foreach (PbMsg row in RawTables.Rows("ControlRoomTaskByGroupData"))
                {
                    uint group = (uint)row.U(1);
                    if (group == 0)
                        continue;
                    var ids = row.Nums(2).Select(v => (uint)v).Where(v => v != 0).ToList();
                    if (ids.Count > 0)
                        groupTaskIds[group] = ids;
                }
                foreach ((uint group, List<TaskRow> list) in byGroup)
                    if (!groupTaskIds.ContainsKey(group))
                        groupTaskIds[group] = list.Select(t => t.Id).ToList();

                var finalRewards = new Dictionary<uint, IReadOnlyList<(uint ItemId, uint Count)>>();
                foreach (PbMsg row in RawTables.Rows("ControlRoomExamineRewardData"))
                {
                    uint gunId = (uint)row.U(1);
                    if (gunId == 0)
                        continue;
                    finalRewards[gunId] = DecodeRewardMap(row, 2);
                }

                cachedGeneration = gen;
                return cachedSnapshot = new TableSnapshot(
                    tasks,
                    byId,
                    byGroup.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<TaskRow>)kv.Value),
                    groupTaskIds,
                    finalRewards);
            }
        }

        private static IReadOnlyList<(uint ItemId, uint Count)> DecodeRewardMap(PbMsg row, int fieldNumber)
        {
            var list = new List<(uint, uint)>();
            foreach (PbMsg entry in row.Msgs(fieldNumber))
            {
                List<ulong> keys = entry.Nums(1);
                List<ulong> vals = entry.Nums(2);
                int n = Math.Min(keys.Count, vals.Count);
                for (int i = 0; i < n; i++)
                    if (keys[i] > 0 && vals[i] > 0)
                        list.Add(((uint)keys[i], (uint)vals[i]));
            }
            return list;
        }

        private ControlRoomExamineState Load(uint uid) =>
            accountState.Get<ControlRoomExamineState>(uid, StateKey) ?? new ControlRoomExamineState();

        private void Save(uint uid, ControlRoomExamineState state) =>
            accountState.Set(uid, StateKey, state);

        private Dictionary<uint, GunEntity> OwnedGuns(uint uid)
        {
            var map = new Dictionary<uint, GunEntity>();
            foreach (GunEntity gun in gunService.GetPlayerGuns(uid))
                if (!map.TryGetValue(gun.GunId, out GunEntity? existing) || gun.Level > existing.Level)
                    map[gun.GunId] = gun;
            return map;
        }

        private HashSet<uint> ClearedStages(uint uid) =>
            AchievementService.ClearedStages(accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? []);

        /// <summary>
        /// Evaluates raw counter progress for a <c>ControlRoomTaskData</c> row.
        /// Condition classes in current tables (all 213 rows):
        /// 5 = own doll, 207 = clear story stage (1-8 / 10108), 1009 = doll level,
        /// 1307 = gift doll (backfilled if doll already has LoveLevel &gt; 1 or LoveExp &gt; 0),
        /// 1001 = clear any stage with doll deployed.
        /// </summary>
        private static uint Evaluate(
            TaskRow task,
            ControlRoomExamineState state,
            Dictionary<uint, GunEntity> owned,
            HashSet<uint> clearedStages)
        {
            switch (task.CondClass)
            {
                case 5: // 闪亮登场: own doll
                    return owned.ContainsKey(task.Arg1) ? 1u : 0u;

                case 207: // 作战进度: clear story stage (10108 = 1-8)
                    return clearedStages.Contains(task.Arg1) ? 1u : 0u;

                case 1009: // 等级提升: doll level >= target (1 for starters, 15 for others)
                    return owned.TryGetValue(task.Arg1, out GunEntity? lvGun)
                        ? (uint)Math.Max(0, lvGun.Level)
                        : 0u;

                case 1307: // 心意赠礼: gift doll >= 1 time (backfill already-gifted dolls via LoveLevel/LoveExp)
                {
                    uint gifted = state.GiftedGuns.GetValueOrDefault(task.Arg1);
                    if (owned.TryGetValue(task.Arg1, out GunEntity? loveGun) && (loveGun.LoveLevel > 1 || loveGun.LoveExp > 0))
                        gifted = Math.Max(gifted, 1u);
                    return gifted;
                }

                case 1001: // 作战记录: clear any stage with doll in squad
                    return state.BattleClearedGuns.GetValueOrDefault(task.Arg1);

                default:
                    return 0u;
            }
        }

        public CommonQuestCounters Counters(uint uid)
        {
            TableSnapshot tbl = Tables();
            ControlRoomExamineState state;
            lock (AccountLock.For(uid))
                state = Load(uid);

            Dictionary<uint, GunEntity> owned = OwnedGuns(uid);
            HashSet<uint> cleared = ClearedStages(uid);

            var counters = new CommonQuestCounters { Type = CommonQuestCounters.Types.Type.GunExamine };
            foreach (TaskRow task in tbl.Tasks)
            {
                if (state.ClaimedTasks.Contains(task.Id))
                {
                    counters.Rewards[task.Id] = true;
                    continue;
                }

                uint progress = Evaluate(task, state, owned, cleared);
                if (progress >= task.Target)
                    counters.Rewards[task.Id] = false;
            }

            // Matches official 4.0 login capture (20261229-184500): PhaseRewards stores claimed final rewards (gunId -> true).
            foreach (uint gunId in state.ClaimedRewards)
                counters.PhaseRewards[gunId] = true;

            return counters;
        }

        public IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint uid)
        {
            TableSnapshot tbl = Tables();
            ControlRoomExamineState state;
            lock (AccountLock.For(uid))
                state = Load(uid);

            Dictionary<uint, GunEntity> owned = OwnedGuns(uid);
            HashSet<uint> cleared = ClearedStages(uid);

            var pairs = new List<(uint TaskId, uint Num)>();
            foreach (TaskRow task in tbl.Tasks)
            {
                uint progress = Evaluate(task, state, owned, cleared);
                if (progress == 0 && state.ClaimedTasks.Contains(task.Id))
                    progress = task.Target;
                if (progress > 0)
                    pairs.Add((task.Id, progress));
            }

            return GroupSyncs(pairs);
        }

        private static List<SC_PlayerStatusCounterSync> GroupSyncs(IEnumerable<(uint TaskId, uint Num)> pairs) =>
            pairs.GroupBy(p => p.Num)
                .Select(group =>
                {
                    var sync = new SC_PlayerStatusCounterSync { Num = group.Key };
                    foreach ((uint taskId, _) in group)
                        sync.Watchers.Add(new PELLFAAPKOL { SystemId = CounterSystemGunExamine, UniqueId = taskId });
                    return sync;
                })
                .ToList();

        public List<uint> ClaimTasks(uint uid, IEnumerable<uint> taskIds, List<IMessage> messages, out HNINDAOJCKP error)
        {
            error = HNINDAOJCKP.ControlRoomGunExamineNotFinish;
            TableSnapshot tbl = Tables();

            lock (AccountLock.For(uid))
            {
                ControlRoomExamineState state = Load(uid);
                Dictionary<uint, GunEntity> owned = OwnedGuns(uid);
                HashSet<uint> cleared = ClearedStages(uid);
                var claimed = new List<uint>();

                foreach (uint id in taskIds.Distinct())
                {
                    if (!tbl.TaskById.TryGetValue(id, out TaskRow? task))
                        continue;
                    if (state.ClaimedTasks.Contains(id))
                        continue;

                    uint progress = Evaluate(task, state, owned, cleared);
                    if (progress < task.Target)
                    {
                        error = HNINDAOJCKP.ControlRoomGunExamineNotFinish;
                        continue;
                    }

                    foreach ((uint itemId, uint count) in task.Rewards)
                        if (itemId > 0 && count > 0)
                            rewardService.Grant(uid, itemId, checked((int)count), messages);

                    state.ClaimedTasks.Add(id);
                    claimed.Add(id);
                }

                if (claimed.Count > 0)
                {
                    Save(uid, state);
                    Log.Information("ControlRoomExamine: account {Uid} claimed tasks [{Tasks}].", uid, string.Join(",", claimed));
                }

                return claimed;
            }
        }

        public List<uint> ClaimFinalRewards(uint uid, IEnumerable<uint> gunIds, List<IMessage> messages, out HNINDAOJCKP error)
        {
            error = HNINDAOJCKP.ControlRoomGunExamineNormalRewardNotClaim;
            TableSnapshot tbl = Tables();

            lock (AccountLock.For(uid))
            {
                ControlRoomExamineState state = Load(uid);
                var claimed = new List<uint>();

                foreach (uint gunId in gunIds.Distinct())
                {
                    if (!tbl.FinalRewards.TryGetValue(gunId, out var rewards))
                        continue;
                    if (state.ClaimedRewards.Contains(gunId))
                    {
                        error = HNINDAOJCKP.ControlRoomGunExamineFinalRewardClaimed;
                        continue;
                    }
                    if (!tbl.GroupTaskIds.TryGetValue(gunId, out var groupTasks) || groupTasks.Count == 0
                        || !groupTasks.All(tid => state.ClaimedTasks.Contains(tid)))
                    {
                        error = HNINDAOJCKP.ControlRoomGunExamineNormalRewardNotClaim;
                        continue;
                    }

                    foreach ((uint itemId, uint count) in rewards)
                        if (itemId > 0 && count > 0)
                            rewardService.Grant(uid, itemId, checked((int)count), messages);

                    state.ClaimedRewards.Add(gunId);
                    claimed.Add(gunId);
                }

                if (claimed.Count > 0)
                {
                    Save(uid, state);
                    Log.Information("ControlRoomExamine: account {Uid} claimed final rewards for dolls [{Guns}].", uid, string.Join(",", claimed));
                }

                return claimed;
            }
        }

        public (List<uint> Tasks, List<uint> Finals) ClaimAll(uint uid, List<IMessage> messages)
        {
            TableSnapshot tbl = Tables();
            List<uint> tasks = ClaimTasks(uid, tbl.Tasks.Select(t => t.Id), messages, out _);
            List<uint> finals = ClaimFinalRewards(uid, tbl.FinalRewards.Keys, messages, out _);
            return (tasks, finals);
        }

        public List<IMessage> OnGiftSent(uint uid, uint gunId, uint count = 1)
        {
            if (gunId == 0 || count == 0)
                return [];

            lock (AccountLock.For(uid))
            {
                ControlRoomExamineState state = Load(uid);
                state.GiftedGuns[gunId] = state.GiftedGuns.GetValueOrDefault(gunId) + count;
                Save(uid, state);
                return BuildUpdatesForTasksLocked(uid, state, TasksOfGuns([gunId]));
            }
        }

        public List<IMessage> OnBattleWon(uint uid, IEnumerable<uint> deployedGunIds, uint clearedStageId = 0)
        {
            TableSnapshot tbl = Tables();
            List<uint> validGuns = deployedGunIds.Where(id => id != 0 && id < 100000).Distinct().ToList();
            var affectedTasks = new List<TaskRow>();

            lock (AccountLock.For(uid))
            {
                ControlRoomExamineState state = Load(uid);
                bool dirty = false;
                foreach (uint gunId in validGuns)
                {
                    if (tbl.TasksByGroup.ContainsKey(gunId))
                    {
                        state.BattleClearedGuns[gunId] = state.BattleClearedGuns.GetValueOrDefault(gunId) + 1;
                        dirty = true;
                    }
                }
                if (dirty)
                    Save(uid, state);

                affectedTasks.AddRange(TasksOfGuns(validGuns));
                if (clearedStageId != 0)
                    affectedTasks.AddRange(tbl.Tasks.Where(t => t.CondClass == 207 && t.Arg1 == clearedStageId));

                if (affectedTasks.Count == 0)
                    return [];
                return BuildUpdatesForTasksLocked(uid, state, affectedTasks.DistinctBy(t => t.Id));
            }
        }

        public List<IMessage> OnGunLevelChanged(uint uid, uint gunId)
        {
            if (gunId == 0)
                return [];
            lock (AccountLock.For(uid))
            {
                ControlRoomExamineState state = Load(uid);
                return BuildUpdatesForTasksLocked(uid, state, TasksOfGuns([gunId]));
            }
        }

        public List<IMessage> OnGunsObtained(uint uid, IEnumerable<uint> gunIds)
        {
            List<uint> ids = gunIds.Where(id => id != 0).Distinct().ToList();
            if (ids.Count == 0)
                return [];
            lock (AccountLock.For(uid))
            {
                ControlRoomExamineState state = Load(uid);
                return BuildUpdatesForTasksLocked(uid, state, TasksOfGuns(ids));
            }
        }

        public (int ClaimedTasks, int TotalTasks, int ClaimedFinals, int TotalDolls) ProgressSummary(uint uid)
        {
            TableSnapshot tbl = Tables();
            ControlRoomExamineState state;
            lock (AccountLock.For(uid))
                state = Load(uid);
            return (state.ClaimedTasks.Count, tbl.Tasks.Count, state.ClaimedRewards.Count, tbl.FinalRewards.Count);
        }

        public (int NewlyClaimedTasks, int NewlyClaimedFinals, int TotalTasks, int TotalDolls, List<IMessage> LiveMessages) CompleteAllForGm(uint uid)
        {
            TableSnapshot tbl = Tables();
            var liveMessages = new List<IMessage>();
            int newTasks = 0;
            int newFinals = 0;

            lock (AccountLock.For(uid))
            {
                ControlRoomExamineState state = Load(uid);

                foreach (TaskRow task in tbl.Tasks)
                {
                    if (task.CondClass == 1307 && task.Arg1 > 0 && state.GiftedGuns.GetValueOrDefault(task.Arg1) < task.Target)
                        state.GiftedGuns[task.Arg1] = task.Target;
                    else if (task.CondClass == 1001 && task.Arg1 > 0 && state.BattleClearedGuns.GetValueOrDefault(task.Arg1) < task.Target)
                        state.BattleClearedGuns[task.Arg1] = task.Target;

                    if (state.ClaimedTasks.Add(task.Id))
                    {
                        newTasks++;
                        foreach ((uint itemId, uint count) in task.Rewards)
                            if (itemId > 0 && count > 0)
                                rewardService.Grant(uid, itemId, checked((int)count), liveMessages);
                    }
                }

                foreach ((uint gunId, IReadOnlyList<(uint ItemId, uint Count)> rewards) in tbl.FinalRewards)
                {
                    if (state.ClaimedRewards.Add(gunId))
                    {
                        newFinals++;
                        foreach ((uint itemId, uint count) in rewards)
                            if (itemId > 0 && count > 0)
                                rewardService.Grant(uid, itemId, checked((int)count), liveMessages);
                    }
                }

                Save(uid, state);
                Log.Information("ControlRoomExamine GM complete-all for account {Uid}: +{Tasks} tasks, +{Finals} final rewards.", uid, newTasks, newFinals);
            }

            liveMessages.AddRange(CounterSyncs(uid));
            liveMessages.Add(new SC_CommonQuestCountUpdate { Counters = Counters(uid) });
            return (newTasks, newFinals, tbl.Tasks.Count, tbl.FinalRewards.Count, liveMessages);
        }

        private static IEnumerable<TaskRow> TasksOfGuns(IEnumerable<uint> gunIds)
        {
            TableSnapshot tbl = Tables();
            foreach (uint gunId in gunIds.Distinct())
                if (tbl.TasksByGroup.TryGetValue(gunId, out var tasks))
                    foreach (TaskRow task in tasks)
                        yield return task;
        }

        /// <summary>
        /// Emits delta <c>SC_PlayerStatusCounterSync</c> (SystemId 49) and <c>SC_CommonQuestCountUpdate</c> (Type 39)
        /// for newly progressed/completed tasks, matching official 4.0 capture <c>20261228-140400 seq=853</c>.
        /// </summary>
        private List<IMessage> BuildUpdatesForTasksLocked(uint uid, ControlRoomExamineState state, IEnumerable<TaskRow> tasks)
        {
            List<TaskRow> list = tasks.ToList();
            if (list.Count == 0)
                return [];

            Dictionary<uint, GunEntity> owned = OwnedGuns(uid);
            HashSet<uint> cleared = ClearedStages(uid);

            var syncPairs = new List<(uint TaskId, uint Num)>();
            var deltaCounters = new CommonQuestCounters { Type = CommonQuestCounters.Types.Type.GunExamine };

            foreach (TaskRow task in list)
            {
                uint progress = Evaluate(task, state, owned, cleared);
                if (progress > 0)
                    syncPairs.Add((task.Id, progress));
                if (state.ClaimedTasks.Contains(task.Id))
                    deltaCounters.Rewards[task.Id] = true;
                else if (progress >= task.Target)
                    deltaCounters.Rewards[task.Id] = false;
            }

            var messages = new List<IMessage>();
            messages.AddRange(GroupSyncs(syncPairs));
            if (deltaCounters.Rewards.Count > 0)
                messages.Add(new SC_CommonQuestCountUpdate { Counters = deltaCounters });
            return messages;
        }
    }
}
