using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Progress of 峰值推定 (simulated combat "mythic"). Read from the 4.0.5136 client (A-284):
    /// <list type="bullet">
    /// <item>SimCombatMythicGroupData = the groups (1..9); column 7 = its SimCombatMythicConfigData row, whose column 2 lists the group's levels
    /// (SimCombatMythicLevelData: column 4 = the stage, column 7 = the reward of the level).</item>
    /// <item>A battle is named in StageOther.mythic with floor = group, level = level of the group (1-based), hard = 0.</item>
    /// <item>After a won battle the client waits for SC_SimCombatMythicUpdate {floor = group, level = level, hard = state} (state 2 = new pass,
    /// 1 = finished, 0 = not passed): without it the result screen froze and the next level stayed locked.</item>
    /// <item>SC_SimCombatMythicInfo.info.stage_info = group -> {level -> state}; info.ELECCHPPDOD = level id -> reward already claimed.</item>
    /// </list>
    /// </summary>
    public static class MythicProgress
    {
        private const string ProgressKey = "mythic.progress";
        private const string ClaimedKey = "mythic.claimed";

        public const uint NotPassed = 0;
        public const uint Finished = 1;
        public const uint NewPass = 2;

        /// <summary>group -> level -> state.</summary>
        public static Dictionary<uint, Dictionary<uint, uint>> Progress(IAccountStateService state, uint uid) =>
            state.Get<Dictionary<uint, Dictionary<uint, uint>>>(uid, ProgressKey) ?? [];

        /// <summary>SimCombatMythicLevelData id -> reward claimed.</summary>
        public static Dictionary<uint, bool> Claimed(IAccountStateService state, uint uid) =>
            state.Get<Dictionary<uint, bool>>(uid, ClaimedKey) ?? [];

        /// <summary>The level ids of a group, in order (SimCombatMythicGroupData column 7 -> SimCombatMythicConfigData column 2).</summary>
        public static IReadOnlyList<uint> LevelsOf(ITableService tables, uint group)
        {
            IMessage? groupRow = tables.GetTable<SimCombatMythicGroupData>().Cast<IMessage>().FirstOrDefault(row => TableFields.U(row, 1) == group);
            if (groupRow is null)
                return [];
            uint config = TableFields.U(groupRow, 7);
            IMessage? configRow = tables.GetTable<SimCombatMythicConfigData>().Cast<IMessage>().FirstOrDefault(row => TableFields.U(row, 1) == config);
            return configRow is null ? [] : TableFields.List(configRow, 2);
        }

        public static EKOHFHNPMFN Info(IAccountStateService state, uint uid)
        {
            EKOHFHNPMFN info = new();
            foreach ((uint group, Dictionary<uint, uint> levels) in Progress(state, uid))
            {
                MythicLeveL entry = new();
                foreach ((uint level, uint value) in levels)
                    entry.Level[level] = value;
                info.StageInfo[group] = entry;
            }

            foreach ((uint levelId, bool claimed) in Claimed(state, uid))
                info.ELECCHPPDOD[levelId] = claimed;
            return info;
        }

        /// <summary>A won battle of the mode: marks the level as newly passed (once) and returns the update the client waits for.</summary>
        public static SC_SimCombatMythicUpdate? OnWin(ITableService tables, IAccountStateService state, uint uid, OKIBJBKOFAD mythic)
        {
            uint group = mythic.Floor, level = mythic.Level;
            IReadOnlyList<uint> levelIds = LevelsOf(tables, group);
            if (level == 0 || level > levelIds.Count)
                return null;

            lock (AccountLock.For(uid))
            {
                Dictionary<uint, Dictionary<uint, uint>> progress = Progress(state, uid);
                if (!progress.TryGetValue(group, out Dictionary<uint, uint>? levels))
                    progress[group] = levels = [];
                uint current = levels.GetValueOrDefault(level);
                if (current == NotPassed)
                {
                    levels[level] = NewPass;
                    state.Set(uid, ProgressKey, progress);
                    Dictionary<uint, bool> claimed = Claimed(state, uid);
                    claimed.TryAdd(levelIds[(int)level - 1], false);
                    state.Set(uid, ClaimedKey, claimed);
                }

                return new SC_SimCombatMythicUpdate { Floor = group, Level = level, Hard = levels[level] };
            }
        }

        /// <summary>The client saw the new passes (CS_SimCombatMythicConfirmNewPass): they become finished. Ids may be groups or level ids.</summary>
        public static void ConfirmNewPass(ITableService tables, IAccountStateService state, uint uid, IEnumerable<uint> ids)
        {
            lock (AccountLock.For(uid))
            {
                Dictionary<uint, Dictionary<uint, uint>> progress = Progress(state, uid);
                HashSet<uint> wanted = ids.ToHashSet();
                bool all = wanted.Count == 0;
                foreach ((uint group, Dictionary<uint, uint> levels) in progress)
                {
                    IReadOnlyList<uint> levelIds = LevelsOf(tables, group);
                    foreach (uint level in levels.Keys.ToList())
                    {
                        uint levelId = level >= 1 && level <= levelIds.Count ? levelIds[(int)level - 1] : 0;
                        if (levels[level] == NewPass && (all || wanted.Contains(group) || wanted.Contains(levelId)))
                            levels[level] = Finished;
                    }
                }

                state.Set(uid, ProgressKey, progress);
            }
        }

        /// <summary>Claims the rewards of passed levels (SimCombatMythicLevelData column 7) not claimed yet; returns what was paid.</summary>
        public static List<(uint Item, int Count)> ClaimRewards(ITableService tables, IAccountStateService state, uint uid, IEnumerable<uint> levelIds)
        {
            List<(uint, int)> paid = [];
            lock (AccountLock.For(uid))
            {
                Dictionary<uint, bool> claimed = Claimed(state, uid);
                List<uint> wanted = levelIds.ToList();
                if (wanted.Count == 0)
                    wanted = claimed.Where(pair => !pair.Value).Select(pair => pair.Key).ToList();
                foreach (uint levelId in wanted.Distinct())
                {
                    if (!claimed.TryGetValue(levelId, out bool done) || done)
                        continue;
                    claimed[levelId] = true;
                    if (tables.GetTable<SimCombatMythicLevelData>().Cast<IMessage>().FirstOrDefault(row => TableFields.U(row, 1) == levelId) is { } row)
                        foreach ((uint item, uint count) in TableFields.Map(row, 7))
                            paid.Add((item, (int)count));
                }

                state.Set(uid, ClaimedKey, claimed);
            }

            return paid;
        }
    }
}
