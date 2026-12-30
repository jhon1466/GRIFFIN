using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Services;
using Serilog;
using GameBpTaskType = Griffin.Common.Proto.BpTaskType;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Battle pass of the current season (<see cref="SeasonId"/>, the one the client already showed in the first captures).
    /// Table semantics, read by field number (<see cref="TableFields"/>), checked against real values of client 1189260:
    /// <list type="bullet">
    /// <item><c>BpSeasonData</c> (id = season): 6 = maximum level, 7 = experience per level, 8 = maximum number of extra rewards,
    /// 9 / 10 = reward of one extra level for the base / advanced pass.</item>
    /// <item><c>BpRewardDescData</c>: 2 = level, 3 = season, 5 / 6 = base / advanced reward (item → amount).</item>
    /// <item><c>BpTaskData</c>: 2 = kind (1 daily, 2 weekly, 5 season), 12 = season.</item>
    /// <item>Experience is the item 601 ("BP经验") of the inventory: any reward that grants it (the quests of the other
    /// domain do) raises the level. The server does not invent experience.</item>
    /// </list>
    /// Assumptions (no official data): <c>Battlepass.reward[level]</c> is a bit mask (1 = base claimed, 2 = advanced claimed),
    /// the advanced pass is a stored flag (<see cref="BattlepassState.Status"/>), and tasks only change on refresh because
    /// task progress belongs to the quest domain.
    /// </summary>
    public interface IBattlepassService : IGameService
    {
        uint SeasonId { get; }

        Battlepass Build(uint uid);

        /// <summary>Claims the rewards of a level (0 = every claimable level). Returns the reward messages and the claimed levels.</summary>
        bool Claim(uint uid, uint level, BattlepassType type, List<IMessage> messages, out uint claimedLevel,
            IReadOnlyDictionary<uint, IReadOnlyList<uint>>? baseChoices = null, IReadOnlyDictionary<uint, IReadOnlyList<uint>>? advancedChoices = null);

        /// <summary>Claims the extra rewards earned beyond the maximum level; returns the amount of extra rewards granted.</summary>
        int ClaimExtra(uint uid, List<IMessage> messages);

        IReadOnlyList<uint> Tasks(uint uid, GameBpTaskType type);

        bool Refresh(uint uid, GameBpTaskType type, uint index, out uint newTask, out uint refreshCount);

        void Activate(uint uid, bool advanced);

        /// <summary>The advanced pass delivered by its real-money goods (items 401 / 402 / 405, R-116).</summary>
        void Upgrade(uint uid, uint item, List<IMessage> messages);

        uint LeftRewards(uint uid);

        /// <summary>The level reached (the client's level is the number of entries of <c>Battlepass.reward</c>).</summary>
        uint CurrentLevel(uint uid);

        /// <summary>After experience was granted: the official SC_BattlepassLvUp (new levels, experience inside the level) when a level was reached (R-113).</summary>
        void AddLevelUp(uint uid, uint levelBefore, List<IMessage> messages);

        /// <summary>Counts a game event on the battle pass tasks (same condition classes as the daily quests); a finished task waits to be claimed.</summary>
        void OnCondition(uint uid, uint conditionClass, string? link, uint amount);

        /// <summary>The quest counters (claimed flags) of the pass tasks for SC_QuestCount: types BattlepassDaily, BattlepassWeekly, BattlepassSeason.</summary>
        IEnumerable<CommonQuestCounters> Counters(uint uid);

        /// <summary>The task progress as the client reads it (player counters 7 / 9 / 56).</summary>
        IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint uid);

        /// <summary>True when <paramref name="type"/> is a pass task type this service claims.</summary>
        bool IsTaskType(CommonQuestCounters.Types.Type type);

        /// <summary>Claims finished, unclaimed tasks (pays their table reward once per period); returns the claimed ids.</summary>
        List<uint> ClaimTasks(uint uid, CommonQuestCounters.Types.Type type, IEnumerable<uint> ids, List<IMessage> messages);
    }

    public sealed class BattlepassState
    {
        public Dictionary<uint, uint> Claimed { get; set; } = [];
        public uint Status { get; set; }
        public uint ExtraClaimed { get; set; }
        public List<uint> Daily { get; set; } = [];
        public List<uint> Weekly { get; set; } = [];
        public List<uint> Season { get; set; } = [];
        public uint DailyRefreshes { get; set; }
        public uint WeeklyRefreshes { get; set; }
        public bool Started { get; set; }
        /// <summary>Progress and completion of the tasks in the current period (daily: game day, weekly and season: game week).</summary>
        public Dictionary<uint, uint> Progress { get; set; } = [];
        public HashSet<uint> Done { get; set; } = [];
        public string DailyKey { get; set; } = string.Empty;
        public string WeeklyKey { get; set; } = string.Empty;
        /// <summary>The season this state belongs to; a new season starts the pass again (R-101).</summary>
        public uint SeasonId { get; set; }
        /// <summary>The pass experience item count when the season started: the season's experience is the count above it.</summary>
        public uint ExpBase { get; set; }
    }

    public sealed class BattlepassService(
        ITableService tableService,
        IAccountStateService accountState,
        IItemService itemService,
        IRewardService rewardService,
        ConnectionManager? connections = null,
        IItemUseService? itemUse = null) : IBattlepassService
    {
        /// <summary>
        /// The pass tasks are quests of their own type: the client reads their progress from the player counters that SC_QuestCount maps to
        /// the type (BattlepassDaily 3 -> 7, BattlepassWeekly 6 -> 9, BattlepassSeason 45 -> 56) and claims each one with CS_CommonQuestTakeReward.
        /// The old server paid them by itself and never sent progress, so the pass showed 0/x and "go" forever (A-207).
        /// </summary>
        private static readonly (uint Kind, CommonQuestCounters.Types.Type Type, uint Counter)[] Kinds =
        [
            (1, CommonQuestCounters.Types.Type.BattlepassDaily, 7),
            (2, CommonQuestCounters.Types.Type.BattlepassWeekly, 9),
            (5, CommonQuestCounters.Types.Type.BattlepassSeason, 56),
        ];

        public bool IsTaskType(CommonQuestCounters.Types.Type type) => Kinds.Any(k => k.Type == type);

        private IMessage? TaskRow(uint id) => tableService.GetTable<BpTaskData>().FirstOrDefault(r => r.Id == id);

        private static uint Need(IMessage row) => Math.Max(1, TableFields.U(row, 6));

        private static List<uint> TasksOf(BattlepassState state, uint kind) => kind switch { 1 => state.Daily, 2 => state.Weekly, _ => state.Season };

        public IEnumerable<CommonQuestCounters> Counters(uint uid)
        {
            lock (AccountLock.For(uid))
            {
                BattlepassState state = Sync(uid);
                List<CommonQuestCounters> all = [];
                foreach ((uint kind, CommonQuestCounters.Types.Type type, _) in Kinds)
                {
                    CommonQuestCounters counters = new() { Type = type };
                    foreach (uint id in TasksOf(state, kind))
                    {
                        // As the official server: a task is in rewards only once completed (false = to claim, true = claimed). Every task was
                        // listed, so the client offered 领取 on unfinished ones (2/45) and the refusal read "客户端时间不符" (R-113).
                        if (state.Done.Contains(id) || Complete(state, id))
                            counters.Rewards[id] = state.Done.Contains(id);
                        counters.JGOJBNHMJJH[id] = state.Progress.GetValueOrDefault(id);
                    }
                    all.Add(counters);
                }
                return all;
            }
        }

        public IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint uid)
        {
            lock (AccountLock.For(uid))
                return Syncs(Sync(uid), null);
        }

        private static List<SC_PlayerStatusCounterSync> Syncs(BattlepassState state, HashSet<uint>? only)
        {
            List<SC_PlayerStatusCounterSync> syncs = [];
            foreach ((uint kind, _, uint counter) in Kinds)
                foreach (IGrouping<uint, uint> group in TasksOf(state, kind).Where(id => only is null || only.Contains(id))
                             .GroupBy(id => state.Progress.GetValueOrDefault(id)))
                {
                    SC_PlayerStatusCounterSync sync = new() { Num = group.Key };
                    foreach (uint id in group)
                        sync.Watchers.Add(new PELLFAAPKOL { SystemId = counter, UniqueId = id });
                    syncs.Add(sync);
                }
            return syncs;
        }

        private bool Complete(BattlepassState state, uint id) => TaskRow(id) is { } row && state.Progress.GetValueOrDefault(id) >= Need(row);

        private IMessage[] BuildPushMessages(BattlepassState state, HashSet<uint> changed)
        {
            if (connections is null || changed.Count == 0)
                return [];
            List<IMessage> list = [.. Syncs(state, changed)];
            // a task that became complete enters rewards (false) like the official SC_CommonQuestCountUpdate (capture: type 6, 44012 false)
            foreach ((uint kind, CommonQuestCounters.Types.Type type, _) in Kinds)
            {
                CommonQuestCounters done = new() { Type = type };
                foreach (uint id in TasksOf(state, kind).Where(id => changed.Contains(id) && !state.Done.Contains(id) && Complete(state, id)))
                    done.Rewards[id] = false;
                if (done.Rewards.Count > 0)
                    list.Add(new SC_CommonQuestCountUpdate { Counters = done });
            }
            return list.ToArray();
        }

        private void SendPush(uint uid, IMessage[] syncs)
        {
            if (connections is null || syncs.Length == 0)
                return;
            foreach (Connection connection in connections.Connections.Where(c => c.Account?.Uid == uid))
            {
                try { connection.SendBackgroundPush(syncs); }
                catch { }
            }
        }

        public List<uint> ClaimTasks(uint uid, CommonQuestCounters.Types.Type type, IEnumerable<uint> ids, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                BattlepassState state = Sync(uid);
                uint kind = Kinds.First(k => k.Type == type).Kind;
                List<uint> claimed = [];
                foreach (uint id in ids.Distinct())
                {
                    if (!TasksOf(state, kind).Contains(id) || state.Done.Contains(id) || TaskRow(id) is not { } row
                        || state.Progress.GetValueOrDefault(id) < Need(row))
                        continue;
                    foreach ((uint item, uint count) in TableFields.Map(row, 7))
                        if (count > 0)
                            rewardService.Grant(uid, item, (int)count, messages);
                    state.Done.Add(id);
                    claimed.Add(id);
                    Log.Information("Battle pass task {Task} of account {Uid} claimed.", id, uid);
                }
                if (claimed.Count > 0)
                    Save(uid, state);
                return claimed;
            }
        }
        public const uint ExpItem = 601;

        /// <summary>One level of the pass ("BP等级"), what the store sells.</summary>
        public const uint LevelItem = 403;

        public const uint PassItem68 = 401, PassItem128 = 402, RestartPassItem68 = 405;
        private const string StateKey = "battlepass";
        private const int DailyCount = 4;
        private const int WeeklyCount = 9;
        private const int SeasonTaskCount = 6;

        private static int cachedSeasonGen = -1;
        private static uint cachedSeasonId;

        /// <summary>
        /// The current season (R-101): the newest BpSeasonData row that has tasks and level rewards in the loaded tables, like the official server
        /// (season 30044 in the capture of 2026-12-19). Cached per table generation so LINQ predicates never re-scan 3 tables per row.
        /// </summary>
        public uint SeasonId
        {
            get
            {
                int gen = TableService.Generation;
                if (Volatile.Read(ref cachedSeasonGen) == gen && cachedSeasonId != 0)
                    return cachedSeasonId;

                HashSet<uint> withTasks = tableService.GetTable<BpTaskData>().Select(t => TableFields.U(t, 12)).ToHashSet();
                HashSet<uint> withRewards = tableService.GetTable<BpRewardDescData>().Select(r => TableFields.U(r, 3)).ToHashSet();
                uint resolved = tableService.GetTable<BpSeasonData>().Select(s => s.Id).Where(id => withTasks.Contains(id) && withRewards.Contains(id))
                    .DefaultIfEmpty(30034u).Max();
                cachedSeasonId = resolved;
                Volatile.Write(ref cachedSeasonGen, gen);
                return resolved;
            }
        }

        /// <summary>
        /// Task rules (<c>BpTaskData</c>: 5 = condition class, 6 = amount, 7 = reward item -> amount, 8 = link). The counted classes are the ones
        /// <see cref="DailyQuestProgressService"/> counts (400 login, 750 lounge, 2/1000 stamina spent). ASSUMPTION (same policy as the daily quests):
        /// a task of any other class belongs to an action the server cannot observe, so it counts as done when the pass is opened; its reward is the
        /// task's own table reward. Without this the pass had no source of experience at all.
        /// </summary>
        private static bool Observable(IMessage row) =>
            TableFields.U(row, 5) is 400 or 750 || (TableFields.U(row, 5) == 2 && TableFields.S(row, 8) == "1000")
            || (TableFields.U(row, 5) is 1002 or 1115 && TableFields.S(row, 8) == "7001")
            || (TableFields.U(row, 5) == 2 && TableFields.S(row, 8) == "4002") || (TableFields.U(row, 5) == 301 && TableFields.S(row, 8) == "3014");

        /// <summary>Resets the tasks of a finished period, then completes the unobservable ones. Returns the state (saved when changed).</summary>
        private BattlepassState Sync(uint uid)
        {
            BattlepassState state = Load(uid);
            bool changed = false;
            string day = GameDay.Key();
            string week = (GameDay.Number(DateTimeOffset.UtcNow.ToUnixTimeSeconds()) / 7).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (state.DailyKey != day)
            {
                foreach (uint id in state.Daily) { state.Done.Remove(id); state.Progress.Remove(id); }
                state.DailyKey = day;
                changed = true;
            }

            if (state.WeeklyKey != week)
            {
                foreach (uint id in state.Weekly.Concat(state.Season)) { state.Done.Remove(id); state.Progress.Remove(id); }
                state.WeeklyKey = week;
                changed = true;
            }

            foreach (uint id in state.Daily.Concat(state.Weekly).Concat(state.Season))
            {
                if (state.Done.Contains(id) || TaskRow(id) is not { } row || Observable(row) || state.Progress.GetValueOrDefault(id) >= Need(row))
                    continue;

                Complete(state, id, row);
                changed = true;
            }

            if (changed)
                Save(uid, state);
            return state;
        }

        /// <summary>A finished task: its progress reaches the goal; the reward is paid when the player claims it (<see cref="ClaimTasks"/>).</summary>
        private static void Complete(BattlepassState state, uint id, IMessage row) => state.Progress[id] = Need(row);

        public void OnCondition(uint uid, uint conditionClass, string? link, uint amount)
        {
            if (conditionClass == 0 || amount == 0)
                return;

            IMessage[] toPush = [];
            lock (AccountLock.For(uid))
            {
                BattlepassState state = Sync(uid);
                HashSet<uint> changed = [];
                foreach (uint id in state.Daily.Concat(state.Weekly).Concat(state.Season))
                {
                    if (state.Done.Contains(id) || TaskRow(id) is not { } row
                        || TableFields.U(row, 5) != conditionClass || (link is not null && TableFields.S(row, 8) != link && TableFields.S(row, 8) != string.Empty))
                        continue;

                    uint before = state.Progress.GetValueOrDefault(id);
                    uint progress = Math.Min(Need(row), before + amount);
                    if (progress == before)
                        continue;
                    state.Progress[id] = progress;
                    changed.Add(id);
                }

                if (changed.Count > 0)
                {
                    Save(uid, state);
                    toPush = BuildPushMessages(state, changed);
                }
            }

            SendPush(uid, toPush);
        }

        public Battlepass Build(uint uid)
        {
            lock (AccountLock.For(uid))
            {
                BattlepassState state = Sync(uid);
                uint exp = Exp(uid), per = PerLevel(), max = MaxLevel();
                uint reached = Math.Min(max, exp / per);
                Battlepass pass = new()
                {
                    Status = (BattlepassType)Math.Max(1u, state.Status),
                    Exp = exp % per,
                    CurrId = SeasonId,
                    LeftRewardNum = LeftNum(uid, state, reached, max),
                    MaxLevelReward = reached >= max,
                };
                // The client takes the level from the number of entries of reward (0 = reached, not claimed) and exp as the experience inside the
                // level (official capture 2026-12-19: 5 levels and exp 25; +120 at 7 levels reads level 8, exp 20). Only the claimed levels were
                // sent with the whole experience, so the pass read Lv.0 whatever was gained (R-113).
                for (uint level = 1; level <= reached; level++)
                    pass.Reward[level] = state.Claimed.GetValueOrDefault(level);
                foreach ((uint level, uint mask) in state.Claimed)
                    pass.Reward[level] = mask;
                pass.DailyTask.AddRange(state.Daily);
                pass.WeeklyTask.AddRange(state.Weekly);
                pass.OPJONAGNMKE.AddRange(state.Season);
                return pass;
            }
        }

        public bool Claim(uint uid, uint level, BattlepassType type, List<IMessage> messages, out uint claimedLevel,
            IReadOnlyDictionary<uint, IReadOnlyList<uint>>? baseChoices = null, IReadOnlyDictionary<uint, IReadOnlyList<uint>>? advancedChoices = null)
        {
            lock (AccountLock.For(uid))
            {
                claimedLevel = 0;
                BattlepassState state = Load(uid);
                uint reached = Level(uid);
                bool advanced = state.Status >= (uint)BattlepassType.AdvanceOne;
                bool any = false;
                uint seasonId = SeasonId;

                foreach (IMessage row in tableService.GetTable<BpRewardDescData>().Where(r => TableFields.U(r, 3) == seasonId).OrderBy(r => TableFields.U(r, 2)))
                {
                    uint rowLevel = TableFields.U(row, 2);
                    if (rowLevel > reached || (level != 0 && rowLevel != level))
                        continue;

                    state.Claimed.TryGetValue(rowLevel, out uint mask);
                    uint before = mask;
                    if ((mask & 1) == 0 && type != BattlepassType.AdvanceOne && type != BattlepassType.AdvanceTwo)
                    {
                        Grant(uid, TableFields.Map(row, 5), messages, baseChoices?.GetValueOrDefault(rowLevel));
                        mask |= 1;
                    }

                    if ((mask & 2) == 0 && advanced && type != BattlepassType.Base)
                    {
                        Grant(uid, TableFields.Map(row, 6), messages, advancedChoices?.GetValueOrDefault(rowLevel));
                        mask |= 2;
                    }

                    if (mask != before)
                    {
                        state.Claimed[rowLevel] = mask;
                        claimedLevel = rowLevel;
                        any = true;
                    }
                }

                if (any)
                    Save(uid, state);
                return any;
            }
        }

        public int ClaimExtra(uint uid, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                BattlepassState state = Load(uid);
                uint available = ExtraEarned(uid);
                uint pending = available > state.ExtraClaimed ? available - state.ExtraClaimed : 0;
                if (pending == 0)
                    return 0;

                IMessage? season = Season();
                IReadOnlyList<(uint Key, uint Value)> reward = season is null ? [] : TableFields.Map(season, state.Status >= (uint)BattlepassType.AdvanceOne ? 10 : 9);
                foreach ((uint item, uint count) in reward)
                    rewardService.Grant(uid, item, (int)(count * pending), messages);

                state.ExtraClaimed += pending;
                Save(uid, state);
                return (int)pending;
            }
        }

        public IReadOnlyList<uint> Tasks(uint uid, GameBpTaskType type)
        {
            lock (AccountLock.For(uid))
            {
                BattlepassState state = Load(uid);
                return type switch
                {
                    GameBpTaskType.Daily => state.Daily.ToList(),
                    GameBpTaskType.Weekly => state.Weekly.ToList(),
                    _ => [],
                };
            }
        }

        public bool Refresh(uint uid, GameBpTaskType type, uint index, out uint newTask, out uint refreshCount)
        {
            lock (AccountLock.For(uid))
            {
                newTask = 0;
                refreshCount = 0;
                BattlepassState state = Load(uid);
                List<uint> list = type == GameBpTaskType.Daily ? state.Daily : type == GameBpTaskType.Weekly ? state.Weekly : [];
                if (index >= list.Count)
                    return false;

                uint kind = type == GameBpTaskType.Daily ? 1u : 2u;
                uint[] candidates = TaskIds(kind).Where(id => !list.Contains(id)).ToArray();
                if (candidates.Length == 0)
                    return false;

                newTask = candidates[Random.Shared.Next(candidates.Length)];
                list[(int)index] = newTask;
                refreshCount = type == GameBpTaskType.Daily ? ++state.DailyRefreshes : ++state.WeeklyRefreshes;
                Save(uid, state);
                return true;
            }
        }

        public void Activate(uint uid, bool advanced)
        {
            lock (AccountLock.For(uid))
            {
                BattlepassState state = Load(uid);
                state.Started = true;
                if (advanced && state.Status < (uint)BattlepassType.AdvanceOne)
                    state.Status = (uint)BattlepassType.AdvanceOne;
                Save(uid, state);
            }
        }

        /// <summary>
        /// The advanced pass bought with money (simulated like every real-money goods, <see cref="StorePayService"/>): the goods deliver the
        /// item 401 "BP的普通档-68元" (goods 7001, AdvanceOne), 402 "128元" (7002/7005/7008/7009, AdvanceTwo, also the upgrade from 68) or 405
        /// (the restarted pass, 7006, AdvanceOne). Nothing turned them into the pass, so its advanced row stayed locked (R-116).
        /// </summary>
        public void Upgrade(uint uid, uint item, List<IMessage> messages)
        {
            BattlepassType tier = item switch { PassItem68 or RestartPassItem68 => BattlepassType.AdvanceOne, PassItem128 => BattlepassType.AdvanceTwo, _ => BattlepassType.None };
            if (tier == BattlepassType.None)
                return;
            lock (AccountLock.For(uid))
            {
                BattlepassState state = Load(uid);
                state.Started = true;
                if (state.Status < (uint)tier)
                    state.Status = (uint)tier;
                Save(uid, state);
                uint reached = Level(uid), max = MaxLevel();
                messages.Add(new SC_BattlepassStatusChange { Status = (BattlepassType)state.Status, LeftRewardNum = LeftNum(uid, state, reached, max) });
                Log.Information("Battle pass of account {Uid} is now {Tier} (item {Item}).", uid, (BattlepassType)state.Status, item);
            }
        }

        public uint CurrentLevel(uint uid) => Level(uid);

        /// <summary>
        /// left_reward_num: below the maximum level the official server sends the levels reached and not claimed (capture: absent with every
        /// level claimed, 1 then 2 on reaching levels 7 and 8); at the maximum level the extra rewards still to earn.
        /// </summary>
        private uint LeftNum(uint uid, BattlepassState state, uint level, uint max)
        {
            if (level >= max)
                return LeftRewards(uid);
            // a level counts while a row the player has is unclaimed: with the advanced pass the advanced row too (bit 2). Only fully unclaimed
            // levels counted, so after buying the pass it read 0 and the client hid 一键领取 with the advanced rewards waiting (R-117)
            bool advanced = state.Status >= (uint)BattlepassType.AdvanceOne;
            uint left = 0;
            for (uint l = 1; l <= level; l++)
            {
                uint mask = state.Claimed.GetValueOrDefault(l);
                if ((mask & 1) == 0 || (advanced && (mask & 2) == 0))
                    left++;
            }
            return left;
        }

        public void AddLevelUp(uint uid, uint levelBefore, List<IMessage> messages)
        {
            uint now = Level(uid);
            if (now <= levelBefore)
                return;
            SC_BattlepassLvUp up = new() { Exp = Exp(uid) % PerLevel(), LeftRewardNum = LeftNum(uid, Load(uid), now, MaxLevel()) };
            for (uint level = levelBefore + 1; level <= now; level++)
                up.NewLv.Add(level);
            messages.Add(up);
        }

        public uint LeftRewards(uint uid)
        {
            IMessage? season = Season();
            uint max = season is null ? 0 : TableFields.U(season, 8);
            return max > Load(uid).ExtraClaimed ? max - Load(uid).ExtraClaimed : 0;
        }

        private uint MaxLevel() => Season() is { } season ? TableFields.U(season, 6) : 0;

        private uint PerLevel() => Season() is { } season ? Math.Max(1u, TableFields.U(season, 7)) : 100;

        // The pass levels bought in the store (goods 7003) are the item 403 "BP等级": each one is a whole level of experience. They were kept
        // as items and the level did not move (R-115).
        private uint RawExp(uint uid)
        {
            long exp = Math.Max(0, itemService.GetBalance(uid, ExpItem))
                + (long)Math.Max(0, itemService.GetBalance(uid, LevelItem)) * PerLevel();
            return (uint)Math.Min(uint.MaxValue, exp);
        }

        private uint Exp(uint uid)
        {
            uint raw = RawExp(uid);
            uint start = Load(uid).ExpBase;
            return raw > start ? raw - start : 0;
        }

        private uint Level(uint uid) => Math.Min(MaxLevel(), Exp(uid) / PerLevel());

        /// <summary>Extra rewards: every full <c>PerLevel</c> of experience beyond the maximum level, up to the season cap.</summary>
        private uint ExtraEarned(uint uid)
        {
            uint beyond = Exp(uid) / PerLevel();
            uint extra = beyond > MaxLevel() ? beyond - MaxLevel() : 0;
            IMessage? season = Season();
            return season is null ? 0 : Math.Min(extra, TableFields.U(season, 8));
        }

        private IMessage? Season() => tableService.GetTable<BpSeasonData>().FirstOrDefault(s => s.Id == SeasonId);

        private IEnumerable<uint> TaskIds(uint kind) =>
            tableService.GetTable<BpTaskData>()
                .Where(t => TableFields.U(t, 12) == SeasonId && TableFields.U(t, 2) == kind)
                .Select(t => TableFields.U(t, 1))
                .OrderBy(id => id);

        /// <summary>
        /// Pays a level's reward. A selection box of the reward is opened with the player's choice for that level, as the official server does
        /// (capture: level 6 gives box 110114, the client chooses 8329 and receives 8329 x3, not the box); without a valid choice the box itself is given.
        /// </summary>
        private void Grant(uint uid, IReadOnlyList<(uint Key, uint Value)> reward, List<IMessage> messages, IReadOnlyList<uint>? choice = null)
        {
            foreach ((uint item, uint count) in reward)
            {
                if (choice is { Count: > 0 } && itemUse?.SelectionOffers(item) is { } box
                    && choice.Distinct().Count() <= box.Allowed && choice.All(box.Offered.ContainsKey))
                {
                    foreach (uint pick in choice.Distinct())
                        rewardService.Grant(uid, pick, (int)(box.Offered[pick] * count), messages);
                    continue;
                }
                rewardService.Grant(uid, item, (int)count, messages);
            }
        }

        private BattlepassState Load(uint uid)
        {
            BattlepassState state = accountState.Get<BattlepassState>(uid, StateKey) ?? new BattlepassState();
            bool changed = false;
            uint season = SeasonId;
            if (state.SeasonId != season)
            {
                // a new season: the pass starts again from level 0 (the experience item keeps counting; the season uses what is gained from now)
                bool fresh = state.SeasonId == 0 && state.Daily.Count == 0 && state.Claimed.Count == 0;
                state = new BattlepassState { SeasonId = season, ExpBase = fresh ? 0 : RawExp(uid) };
                changed = true;
                Log.Information("Battle pass of account {Uid} moved to season {Season}.", uid, season);
            }
            changed |= Fill(state.Daily, 1, DailyCount);
            changed |= Fill(state.Weekly, 2, WeeklyCount);
            changed |= Fill(state.Season, 5, SeasonTaskCount);
            if (changed)
            {
                accountState.Set(uid, StateKey, state);
                Log.Information("Battle pass of account {Uid} initialised for season {Season}.", uid, SeasonId);
            }

            return state;
        }

        private bool Fill(List<uint> list, uint kind, int count)
        {
            if (list.Count >= count)
                return false;

            foreach (uint id in TaskIds(kind).Where(id => !list.Contains(id)).Take(count - list.Count).ToList())
                list.Add(id);
            return true;
        }

        private void Save(uint uid, BattlepassState state) => accountState.Set(uid, StateKey, state);
    }
}
