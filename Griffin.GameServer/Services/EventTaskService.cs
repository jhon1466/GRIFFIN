using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Serilog;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The task lists of two event modes that live in the common quest domain (client 4.0.5142):
    /// <list type="bullet">
    /// <item>Free skin (CommonQuestCounters type ActivityFreeSkin 41, player counter system 52; client PDNFMNOFPPL): EventFreeSkinMainData
    /// column 3 is the task list, EventFreeSkinTasklistData rows (1 = task, 2 = task list, 3 = kind, 6 = condition class, 7 = amount,
    /// 10 = reward item -> count, 11 = link) are the tasks; the reward is the progress item of the activity.</item>
    /// <item>Ruby shop (type RubyShop 34, player counter system 44; client JMNHMKLGPLN / LLDICEKPMLG): RubyTaskData rows (1 = task,
    /// 2 = activity, 3 = reward item -> count, 5 = next task of the chain, 6 = condition class, 7 = amount, 8 = condition arg 0). The client
    /// shows the first unclaimed task of each chain and claims the claimable run of the chain in one CS_CommonQuestTakeReward; on success it adds
    /// the claimed currency (RubyMainData column 2) to the shop state field 5, which the server keeps in <c>RubyShopHandler.State.TaskPoints</c>.</item>
    /// </list>
    /// The client reads a task's state from CommonQuestCounters.rewards (BOEEGCDCJEG.GGHHOBHKMND): absent = not finished, false = claimable,
    /// true = claimed; and its progress from the player counter that SC_QuestCount maps to the type (BOEEGCDCJEG.KDGIMOGCBPG), keyed by task id.
    /// </summary>
    public interface IEventTaskService : IGameService
    {
        /// <summary>The counters of both types for SC_QuestCount.</summary>
        IEnumerable<CommonQuestCounters> Counters(uint uid);

        /// <summary>The task progress as player counters (systems 52 and 44).</summary>
        IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint uid);

        bool IsTaskType(CommonQuestCounters.Types.Type type);

        /// <summary>Claims finished, unclaimed tasks of <paramref name="type"/>; returns the claimed ids.</summary>
        List<uint> Claim(uint uid, CommonQuestCounters.Types.Type type, IEnumerable<uint> ids, List<IMessage> messages);

        /// <summary>Counts a game event (same condition classes and links as the daily quests).</summary>
        void OnCondition(uint uid, uint conditionClass, string? link, uint amount);

        /// <summary>After stage <paramref name="stageId"/> is cleared: the updates of the event main tasks that ask for it.</summary>
        List<IMessage> OnStageCleared(uint uid, uint stageId);

        /// <summary>After a motorcycle run: the updates of the motorcycle score tasks.</summary>
        List<IMessage> OnMotorcycleRun(uint uid);
    }

    public sealed class EventTaskState
    {
        public Dictionary<uint, uint> FreeSkin { get; set; } = [];
        public HashSet<uint> FreeSkinClaimed { get; set; } = [];
        public Dictionary<uint, uint> Ruby { get; set; } = [];
        public HashSet<uint> RubyClaimed { get; set; } = [];
        public HashSet<uint> MainClaimed { get; set; } = [];
        public HashSet<uint> MotoClaimed { get; set; } = [];
        public string Day { get; set; } = string.Empty;
    }

    public sealed class EventTaskService(
        ITableService tableService,
        IAccountStateService accountState,
        IRewardService rewardService,
        IFitnessGameService? fitness = null,
        ConnectionManager? connections = null) : IEventTaskService
    {
        private const string StateKey = "event.tasks";
        public const uint FreeSkinCounterSystem = 52;
        public const uint RubyCounterSystem = 44;

        /// <summary>
        /// The (condition class, link) pairs the server reports through IDailyQuestProgressService.AddCondition. A task whose class is not
        /// here belongs to an action the server cannot observe. ASSUMPTION (same policy as the daily quests and the battle pass): such a task
        /// counts as done, so the progress item / currency can still be earned.
        /// </summary>
        private static readonly (uint Class, string Link)[] Fed =
        [
            (400, ""), (750, ""), (2, "1000"), (201, "3800"), (201, "21001"), (209, "1098"), (1303, "4015"), (1504, "41001"),
            (3621, "32007"), (4110, "32017"), (1002, "7001"), (1115, "7001"), (2, "4002"), (301, "3014"),
        ];

        private static bool Observable(uint conditionClass, string link) =>
            Fed.Any(f => f.Class == conditionClass && (link.Length == 0 || f.Link.Length == 0 || f.Link == link));

        public bool IsTaskType(CommonQuestCounters.Types.Type type) =>
            type is CommonQuestCounters.Types.Type.FitnessGame or CommonQuestCounters.Types.Type.ActivityFreeSkin or CommonQuestCounters.Types.Type.RubyShop or CommonQuestCounters.Types.Type.ActivityMainTask or CommonQuestCounters.Types.Type.Motorcycle;

        // ---- table access ----

        private record struct Task(uint Id, uint Class, string Link, uint Need, bool Daily, IReadOnlyList<(uint Key, uint Value)> Reward, uint Activity);

        private IEnumerable<Task> FreeSkinTasks() =>
            tableService.GetTable<EventFreeSkinTasklistData>().Cast<IMessage>()
                .Where(r => TableFields.U(r, 1) != 0)
                // ASSUMPTION: kind 1 (the login / supply / stamina rows that repeat the daily quests) resets every game day; kind 2 is one-time.
                .Select(r => new Task(TableFields.U(r, 1), TableFields.U(r, 6), TableFields.S(r, 11), Math.Max(1, TableFields.U(r, 7)),
                    TableFields.U(r, 3) == 1, TableFields.Map(r, 10), 0));

        // ASSUMPTION: ruby tasks match by condition class only (their arg 0 is not the stage-type link the daily quests use).
        private IEnumerable<Task> RubyTasks() =>
            tableService.GetTable<RubyTaskData>().Cast<IMessage>()
                .Where(r => TableFields.U(r, 1) != 0)
                .Select(r => new Task(TableFields.U(r, 1), TableFields.U(r, 6), string.Empty, Math.Max(1, TableFields.U(r, 7)),
                    false, TableFields.Map(r, 3), TableFields.U(r, 2)));

        // ---- state ----

        private EventTaskState Load(uint uid)
        {
            EventTaskState state = accountState.Get<EventTaskState>(uid, StateKey) ?? new EventTaskState();
            string today = GameDay.Key();
            if (state.Day != today)
            {
                foreach (Task task in FreeSkinTasks().Where(t => t.Daily))
                {
                    state.FreeSkin.Remove(task.Id);
                    state.FreeSkinClaimed.Remove(task.Id);
                }
                state.Day = today;
            }
            return state;
        }

        private void Save(uint uid, EventTaskState state) => accountState.Set(uid, StateKey, state);

        private static uint Progress(Dictionary<uint, uint> progress, Task task) =>
            Observable(task.Class, task.Link) ? Math.Min(task.Need, progress.GetValueOrDefault(task.Id)) : task.Need;

        private CommonQuestCounters Build(CommonQuestCounters.Types.Type type, IEnumerable<Task> tasks, Dictionary<uint, uint> progress, HashSet<uint> claimed)
        {
            CommonQuestCounters counters = new() { Type = type };
            foreach (Task task in tasks)
            {
                uint value = Progress(progress, task);
                counters.JGOJBNHMJJH[task.Id] = value;
                if (claimed.Contains(task.Id))
                    counters.Rewards[task.Id] = true;
                else if (value >= task.Need)
                    counters.Rewards[task.Id] = false;
            }
            return counters;
        }

        public IEnumerable<CommonQuestCounters> Counters(uint uid)
        {
            List<CommonQuestCounters> result;
            lock (AccountLock.For(uid))
            {
                EventTaskState state = Load(uid);
                Save(uid, state);
                result =
                [
                    Build(CommonQuestCounters.Types.Type.ActivityFreeSkin, FreeSkinTasks(), state.FreeSkin, state.FreeSkinClaimed),
                    Build(CommonQuestCounters.Types.Type.RubyShop, RubyTasks(), state.Ruby, state.RubyClaimed),
                    MainCounters(uid, state),
                    MotoCounters(uid, state),
                ];
            }
            if (fitness is not null)
                result.Add(fitness.Counters(uid));
            return result;
        }

        private static List<SC_PlayerStatusCounterSync> Syncs(uint system, IEnumerable<(uint Id, uint Value)> values) =>
            values.GroupBy(v => v.Value).Select(group =>
            {
                SC_PlayerStatusCounterSync sync = new() { Num = group.Key };
                foreach ((uint id, _) in group)
                    sync.Watchers.Add(new PELLFAAPKOL { SystemId = system, UniqueId = id });
                return sync;
            }).ToList();

        public IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint uid)
        {
            List<SC_PlayerStatusCounterSync> result;
            lock (AccountLock.For(uid))
            {
                EventTaskState state = Load(uid);
                HashSet<uint> cleared = ClearedStages(uid);
                Dictionary<uint, uint> best = BestScores(uid);
                result = Syncs(FreeSkinCounterSystem, FreeSkinTasks().Select(t => (t.Id, Progress(state.FreeSkin, t))))
                    .Concat(Syncs(RubyCounterSystem, RubyTasks().Select(t => (t.Id, Progress(state.Ruby, t)))))
                    .Concat(Syncs(MainTaskCounterSystem, MainTasks().Select(t => (t.Id, cleared.Contains(t.Stage) ? t.Need : 0))))
                    .Concat(Syncs(MotoCounterSystem, MotoTasks().Select(t => (t.Id, Math.Min(t.Need, best.GetValueOrDefault(t.Stage))))))
                    .ToList();
            }
            if (fitness is not null)
                result.AddRange(fitness.CounterSyncs(uid));
            return result;
        }

        // ---- event main tasks (ActivityMainTaskData, counter system 43) ----

        public const uint MainTaskCounterSystem = 43;

        public sealed record MainTask(uint Id, uint Stage, uint Need, IReadOnlyList<(uint Key, uint Value)> Reward);

        private static int mainTasksGen = -1;
        private static IReadOnlyList<MainTask>? mainTasks;
        private static readonly System.Text.RegularExpressions.Regex StageCode = new(@"[A-Z]{1,4}-\d+-\d+", System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>
        /// Event main tasks (ActivityMainTaskData: 1 id, 6 description, 7 target, 10 reward map). The client has no condition column: about 600
        /// of the 792 descriptions name the code of the stage to clear (StageData column 3, e.g. AA-1-1). Such a task is finished when that
        /// stage has been cleared, so the rule follows every past and future event by itself. Other kinds (mini game counts) are not listed yet (A-223).
        /// </summary>
        private IReadOnlyList<MainTask> MainTasks()
        {
            int gen = TableService.Generation;
            IReadOnlyList<MainTask>? cached = mainTasks;
            if (cached is not null && mainTasksGen == gen)
                return cached;
            List<ActivityMainTaskData> rows = tableService.GetTable<ActivityMainTaskData>().Where(r => TableFields.U(r, 1) != 0).ToList();
            HashSet<long> wanted = rows.Select(r => r.Des?.Id ?? 0L).Where(i => i != 0).ToHashSet();
            Dictionary<long, string> texts = tableService.GetTable<LangPackageTableCnData>().Where(r => wanted.Contains(r.Id))
                .GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Content);
            // Stage codes repeat between events (AA-1-1 is a stage of chapters 317, 328, 345 and 348): a task looks its code up only among the
            // stages of its own theme (column 2 = ActivityEntranceData id -> ActivityModuleData column 4 values -> StoryByChapterData stage lists).
            Dictionary<string, List<uint>> stagesByCode = tableService.GetTable<StageData>()
                .Select(r => (Code: TableFields.S(r, 3), Id: TableFields.U(r, 1))).Where(x => x.Code.Length > 0)
                .GroupBy(x => x.Code).ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
            Dictionary<uint, IMessage> chapters = tableService.GetTable<StoryByChapterData>().Cast<IMessage>()
                .GroupBy(r => TableFields.U(r, 1)).ToDictionary(g => g.Key, g => g.First());
            Dictionary<uint, IMessage> modules = tableService.GetTable<ActivityModuleData>().Cast<IMessage>()
                .GroupBy(r => TableFields.U(r, 1)).ToDictionary(g => g.Key, g => g.First());
            // The task panel of a theme lists the group of its module's submodule 11002 (client KFLKHGBEPJK.GABPFGIBOJE: PDHNKJMJGDK(.., MainTask)),
            // e.g. theme 2201 -> group 2301: a task group is NOT the theme id. Its stages are the chapters of that same module (A-223).
            const uint MainTaskSubmodule = 11002;
            Dictionary<uint, HashSet<uint>> themeStages = [];
            foreach (IMessage module in modules.Values)
            {
                HashSet<uint> set = [];
                uint group = 0;
                foreach ((uint key, uint value) in TableFields.Map(module, 4))
                {
                    if (key == MainTaskSubmodule)
                        group = value;
                    if (chapters.TryGetValue(value, out IMessage? chapter))
                        set.UnionWith(TableFields.List(chapter, 2));
                }
                if (group != 0)
                {
                    if (!themeStages.TryGetValue(group, out HashSet<uint>? existing))
                        themeStages[group] = existing = [];
                    existing.UnionWith(set);
                }
            }
            List<MainTask> tasks = [];
            foreach (ActivityMainTaskData row in rows)
            {
                if (!texts.TryGetValue(row.Des?.Id ?? 0L, out string? description))
                    continue;
                var match = StageCode.Match(description);
                if (!match.Success || !stagesByCode.TryGetValue(match.Value, out List<uint>? candidates))
                    continue;
                uint stage = themeStages.TryGetValue(TableFields.U(row, 2), out HashSet<uint>? own) && candidates.FirstOrDefault(own.Contains) is uint inTheme and not 0
                    ? inTheme
                    : candidates.Count == 1 ? candidates[0] : 0;
                if (stage == 0)
                    continue;
                var reward = row.RewardList is null ? [] : row.RewardList.BAALJFJDGBB.Zip(row.RewardList.Value, (item, count) => (item, count)).ToList();
                tasks.Add(new MainTask(TableFields.U(row, 1), stage, Math.Max(1u, TableFields.U(row, 7)), reward));
            }
            Log.Information("Event main tasks with a stage condition: {Count} of {Total}.", tasks.Count, rows.Count);
            mainTasksGen = gen;
            return mainTasks = tasks;
        }

        private HashSet<uint> ClearedStages(uint uid) =>
            (accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? [])
                .Where(p => p.Value.FirstPassTime != 0).Select(p => uint.TryParse(p.Key, out uint id) ? id : 0).Where(id => id != 0).ToHashSet();

        private CommonQuestCounters MainCounters(uint uid, EventTaskState state)
        {
            HashSet<uint> cleared = ClearedStages(uid);
            CommonQuestCounters counters = new() { Type = CommonQuestCounters.Types.Type.ActivityMainTask };
            foreach (MainTask task in MainTasks())
            {
                uint value = cleared.Contains(task.Stage) ? task.Need : 0;
                counters.JGOJBNHMJJH[task.Id] = value;
                if (state.MainClaimed.Contains(task.Id))
                    counters.Rewards[task.Id] = true;
                else if (value >= task.Need)
                    counters.Rewards[task.Id] = false;
            }
            return counters;
        }

        public List<IMessage> OnStageCleared(uint uid, uint stageId)
        {
            List<MainTask> hit = MainTasks().Where(t => t.Stage == stageId).ToList();
            if (hit.Count == 0)
                return [];
            CommonQuestCounters mainCounters;
            lock (AccountLock.For(uid))
            {
                EventTaskState state = Load(uid);
                mainCounters = MainCounters(uid, state);
            }
            List<IMessage> messages = [.. Syncs(MainTaskCounterSystem, hit.Select(t => (t.Id, t.Need)))];
            messages.Add(new SC_CommonQuestCountUpdate { Counters = mainCounters });
            return messages;
        }

        private List<uint> ClaimMain(uint uid, IEnumerable<uint> ids, List<IMessage> messages)
        {
            List<uint> claimed = [];
            lock (AccountLock.For(uid))
            {
                EventTaskState state = Load(uid);
                HashSet<uint> cleared = ClearedStages(uid);
                Dictionary<uint, MainTask> tasks = MainTasks().GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
                foreach (uint id in ids.Distinct())
                {
                    if (!tasks.TryGetValue(id, out MainTask? task) || state.MainClaimed.Contains(id) || !cleared.Contains(task.Stage))
                        continue;
                    foreach ((uint item, uint count) in task.Reward)
                        if (count > 0)
                            rewardService.Grant(uid, item, (int)count, messages);
                    state.MainClaimed.Add(id);
                    claimed.Add(id);
                }
                if (claimed.Count > 0)
                {
                    Save(uid, state);
                    Log.Information("Event main tasks {Ids} of account {Uid} claimed.", claimed, uid);
                }
            }
            return claimed;
        }

        // ---- motorcycle score tasks (MotorcycleTaskData, quest type Motorcycle, counter system 62) ----

        public const uint MotoCounterSystem = 62;
        private const uint MotorcycleModule = 24001;

        public sealed record MotoTask(uint Id, uint Condition, uint Stage, uint Need, IReadOnlyList<(uint Key, uint Value)> Reward);

        private static int motoTasksGen = -1;
        private static IReadOnlyList<MotoTask>? motoTasks;

        /// <summary>
        /// MotorcycleTaskData: 4 condition (1 = best score of the stage in column 5 reaches column 6), 11 reward "item:count,...". The 突破奖励
        /// list of every motorcycle event; a task is finished when the saved best score of its stage reaches the target (A-226).
        /// </summary>
        private IReadOnlyList<MotoTask> MotoTasks()
        {
            int gen = TableService.Generation;
            IReadOnlyList<MotoTask>? cached = motoTasks;
            if (cached is not null && motoTasksGen == gen)
                return cached;
            List<MotoTask> tasks = [];
            foreach (IMessage row in tableService.GetTable<MotorcycleTaskData>().Cast<IMessage>())
            {
                uint id = TableFields.U(row, 1);
                if (id == 0 || TableFields.U(row, 4) != 1)
                    continue;
                List<(uint, uint)> reward = [];
                foreach (string part in TableFields.S(row, 11).Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] kv = part.Split(':');
                    if (kv.Length == 2 && uint.TryParse(kv[0], out uint item) && uint.TryParse(kv[1], out uint count))
                        reward.Add((item, count));
                }
                tasks.Add(new MotoTask(id, 1, TableFields.U(row, 5), Math.Max(1u, TableFields.U(row, 6)), reward));
            }
            motoTasksGen = gen;
            return motoTasks = tasks;
        }

        private IEnumerable<uint> MotorcycleThemes()
        {
            HashSet<uint> modules = tableService.GetTable<ActivityModuleData>().Cast<IMessage>()
                .Where(m => TableFields.Map(m, 4).Any(p => p.Key == MotorcycleModule)).Select(m => TableFields.U(m, 1)).ToHashSet();
            return tableService.GetTable<ActivityEntranceData>().Cast<IMessage>()
                .Where(e => modules.Contains(TableFields.U(e, 2))).Select(e => TableFields.U(e, 1)).ToList();
        }

        private Dictionary<uint, uint> BestScores(uint uid)
        {
            Dictionary<uint, uint> best = [];
            foreach (uint theme in MotorcycleThemes())
            {
                ThemeMiniGameStages.State? state = accountState.Get<ThemeMiniGameStages.State>(uid, ThemeMiniGameStages.Key(theme, MotorcycleModule));
                if (state is null)
                    continue;
                foreach ((uint stage, ThemeMiniGameStages.StageRecord rec) in state.Stages)
                    best[stage] = Math.Max(best.GetValueOrDefault(stage), rec.Best);
            }
            return best;
        }

        private CommonQuestCounters MotoCounters(uint uid, EventTaskState state) =>
            BuildMotoCounters(BestScores(uid), state);

        private CommonQuestCounters BuildMotoCounters(Dictionary<uint, uint> best, EventTaskState state)
        {
            CommonQuestCounters counters = new() { Type = CommonQuestCounters.Types.Type.Motorcycle };
            foreach (MotoTask task in MotoTasks())
            {
                uint value = Math.Min(task.Need, best.GetValueOrDefault(task.Stage));
                counters.JGOJBNHMJJH[task.Id] = value;
                if (state.MotoClaimed.Contains(task.Id))
                    counters.Rewards[task.Id] = true;
                else if (value >= task.Need)
                    counters.Rewards[task.Id] = false;
            }
            return counters;
        }

        public List<IMessage> OnMotorcycleRun(uint uid)
        {
            Dictionary<uint, uint> best;
            CommonQuestCounters motoCounters;
            lock (AccountLock.For(uid))
            {
                EventTaskState state = Load(uid);
                best = BestScores(uid);
                motoCounters = BuildMotoCounters(best, state);
            }
            List<IMessage> messages = [.. Syncs(MotoCounterSystem, MotoTasks().Select(t => (t.Id, Math.Min(t.Need, best.GetValueOrDefault(t.Stage)))))];
            messages.Add(new SC_CommonQuestCountUpdate { Counters = motoCounters });
            return messages;
        }

        private List<uint> ClaimMoto(uint uid, IEnumerable<uint> ids, List<IMessage> messages)
        {
            List<uint> claimed = [];
            lock (AccountLock.For(uid))
            {
                EventTaskState state = Load(uid);
                Dictionary<uint, uint> best = BestScores(uid);
                Dictionary<uint, MotoTask> tasks = MotoTasks().GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
                foreach (uint id in ids.Distinct())
                {
                    if (!tasks.TryGetValue(id, out MotoTask? task) || state.MotoClaimed.Contains(id) || best.GetValueOrDefault(task.Stage) < task.Need)
                        continue;
                    foreach ((uint item, uint count) in task.Reward)
                        if (count > 0)
                            rewardService.Grant(uid, item, (int)count, messages);
                    state.MotoClaimed.Add(id);
                    claimed.Add(id);
                }
                if (claimed.Count > 0)
                    Save(uid, state);
            }
            return claimed;
        }

        public List<uint> Claim(uint uid, CommonQuestCounters.Types.Type type, IEnumerable<uint> ids, List<IMessage> messages)
        {
            if (type == CommonQuestCounters.Types.Type.FitnessGame)
                return fitness?.Claim(uid, ids, messages) ?? [];
            if (type == CommonQuestCounters.Types.Type.Motorcycle)
                return ClaimMoto(uid, ids, messages);
            if (type == CommonQuestCounters.Types.Type.ActivityMainTask)
                return ClaimMain(uid, ids, messages);
            bool freeSkin = type == CommonQuestCounters.Types.Type.ActivityFreeSkin;
            List<uint> claimed = [];
            lock (AccountLock.For(uid))
            {
                EventTaskState state = Load(uid);
                Dictionary<uint, uint> progress = freeSkin ? state.FreeSkin : state.Ruby;
                HashSet<uint> done = freeSkin ? state.FreeSkinClaimed : state.RubyClaimed;
                Dictionary<uint, Task> tasks = (freeSkin ? FreeSkinTasks() : RubyTasks()).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
                Dictionary<uint, uint> rubyPoints = [];
                foreach (uint id in ids.Distinct())
                {
                    if (!tasks.TryGetValue(id, out Task task) || done.Contains(id) || Progress(progress, task) < task.Need)
                        continue;
                    foreach ((uint item, uint count) in task.Reward)
                    {
                        if (count == 0)
                            continue;
                        rewardService.Grant(uid, item, (int)count, messages);
                        if (!freeSkin && RubyCurrency(task.Activity) == item)
                            rubyPoints[task.Activity] = rubyPoints.GetValueOrDefault(task.Activity) + count;
                    }
                    done.Add(id);
                    claimed.Add(id);
                }

                if (claimed.Count > 0)
                {
                    Save(uid, state);
                    // the client adds the claimed currency to the shop's task bar (JMNHMKLGPLN.ACCOPLFEOBH); keep the server copy equal
                    foreach ((uint activity, uint points) in rubyPoints)
                    {
                        string key = $"rubyshop.{activity}";
                        Handlers.RubyShopHandler.State shop = accountState.Get<Handlers.RubyShopHandler.State>(uid, key) ?? new Handlers.RubyShopHandler.State();
                        shop.TaskPoints += points;
                        accountState.Set(uid, key, shop);
                    }
                    Log.Information("Event tasks {Ids} ({Type}) of account {Uid} claimed.", claimed, type, uid);
                }
            }
            return claimed;
        }

        private uint RubyCurrency(uint activity) =>
            tableService.GetTable<RubyMainData>().Cast<IMessage>().Where(r => TableFields.U(r, 1) == activity).Select(r => TableFields.U(r, 2)).FirstOrDefault();

        public void OnCondition(uint uid, uint conditionClass, string? link, uint amount)
        {
            if (conditionClass == 0 || amount == 0)
                return;

            IMessage[]? pushMessages = null;
            lock (AccountLock.For(uid))
            {
                EventTaskState state = Load(uid);
                List<uint> changedSkin = [];
                List<uint> changedRuby = [];
                Count(FreeSkinTasks(), state.FreeSkin, state.FreeSkinClaimed, changedSkin);
                Count(RubyTasks(), state.Ruby, state.RubyClaimed, changedRuby);
                if (changedSkin.Count + changedRuby.Count == 0)
                    return;
                Save(uid, state);
                pushMessages = BuildPushMessages(state, changedSkin, changedRuby);
            }

            if (pushMessages is not null && connections is not null)
                SendPush(uid, pushMessages);

            void Count(IEnumerable<Task> tasks, Dictionary<uint, uint> progress, HashSet<uint> claimed, List<uint> changed)
            {
                foreach (Task task in tasks)
                {
                    if (task.Class != conditionClass || claimed.Contains(task.Id)
                        || (link is not null && task.Link.Length != 0 && task.Link != link))
                        continue;
                    uint before = progress.GetValueOrDefault(task.Id);
                    uint after = (uint)Math.Min(task.Need, (ulong)before + amount);
                    if (after == before)
                        continue;
                    progress[task.Id] = after;
                    changed.Add(task.Id);
                }
            }
        }

        /// <summary>Builds the new progress and, for tasks that just finished, the claimable flag.</summary>
        private IMessage[]? BuildPushMessages(EventTaskState state, List<uint> skin, List<uint> ruby)
        {
            if (connections is null)
                return null;
            List<IMessage> messages = [];
            Dictionary<uint, Task> skinTasks = FreeSkinTasks().Where(t => skin.Contains(t.Id)).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
            Dictionary<uint, Task> rubyTasks = RubyTasks().Where(t => ruby.Contains(t.Id)).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
            messages.AddRange(Syncs(FreeSkinCounterSystem, skinTasks.Values.Select(t => (t.Id, Progress(state.FreeSkin, t)))));
            messages.AddRange(Syncs(RubyCounterSystem, rubyTasks.Values.Select(t => (t.Id, Progress(state.Ruby, t)))));
            AddFinished(CommonQuestCounters.Types.Type.ActivityFreeSkin, skinTasks.Values, state.FreeSkin);
            AddFinished(CommonQuestCounters.Types.Type.RubyShop, rubyTasks.Values, state.Ruby);
            return messages.Count == 0 ? null : messages.ToArray();

            void AddFinished(CommonQuestCounters.Types.Type type, IEnumerable<Task> tasks, Dictionary<uint, uint> progress)
            {
                CommonQuestCounters counters = new() { Type = type };
                foreach (Task task in tasks.Where(t => Progress(progress, t) >= t.Need))
                    counters.Rewards[task.Id] = false;
                if (counters.Rewards.Count > 0)
                    messages.Add(new SC_CommonQuestCountUpdate { Counters = counters });
            }
        }

        private void SendPush(uint uid, IMessage[] array)
        {
            foreach (Connection connection in connections!.Connections.Where(c => c.Account?.Uid == uid))
            {
                try
                {
                    connection.SendBackgroundPush(array);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to push event task update to account {Uid}.", uid);
                }
            }
        }
    }
}
