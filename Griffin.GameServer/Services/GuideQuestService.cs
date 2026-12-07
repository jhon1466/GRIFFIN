using System.Text.RegularExpressions;
using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Conditions of the Beginner tasks whose target is only in the task text (<c>LangPackageTableCnData</c>): the story stage of
    /// "完成剧情战役关卡2-5" (StageData column 3 is the stage code, "2-5" or "BH-1-1") and the level of "将2名人形提升至8级".
    /// </summary>
    public static partial class BeginnerTaskText
    {
        private static Dictionary<long, string>? texts;
        private static Dictionary<string, uint>? stagesByCode;
        private static readonly object Gate = new();

        public static string Text(ITableService tables, long textId)
        {
            lock (Gate)
            {
                texts ??= tables.GetTable<LangPackageTableCnData>().GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Content);
                return texts.GetValueOrDefault(textId, string.Empty);
            }
        }

        /// <summary>The stage id of a "complete stage X" text, or 0.</summary>
        public static uint Stage(ITableService tables, long textId)
        {
            Match m = StageCode().Match(Text(tables, textId));
            if (!m.Success)
                return 0;
            lock (Gate)
            {
                stagesByCode ??= tables.GetTable<StageData>().Where(s => !string.IsNullOrEmpty(s.Type) && s.Id < 20000)
                    .GroupBy(s => s.Type).ToDictionary(g => g.Key, g => g.Min(s => s.Id));
                return stagesByCode.GetValueOrDefault(m.Groups[1].Value);
            }
        }

        /// <summary>The level of a "raise to N" text ("提升至12级"), or 0.</summary>
        public static uint Level(ITableService tables, long textId)
        {
            Match m = LevelText().Match(Text(tables, textId));
            return m.Success ? uint.Parse(m.Groups[1].Value) : 0;
        }

        public static bool StageCleared(IAccountStateService state, uint uid, uint stageId) =>
            stageId != 0 && AchievementService.ClearedStages(state.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? []).Contains(stageId);

        [GeneratedRegex(@"关卡([A-Za-z]*-?\d+-\d+)")]
        private static partial Regex StageCode();

        [GeneratedRegex(@"至(\d+)级")]
        private static partial Regex LevelText();
    }

    /// <summary>
    /// "Evaluation objectives" (activity 60003 "Elmo's small treasury" of the Beginner tab, <c>GuideQuestData</c>): 60 tasks in 6 phases; phase n opens when every
    /// task of phase n-1 is taken, a task opens when its prerequisite (column 7) is taken. Read as <see cref="CommonQuestCounters"/> of type Guide (completed task -> taken,
    /// phase -> phase reward taken), claimed with <c>CS_CommonQuestTakeReward</c> / <c>CS_CommonQuestTakePhaseReward</c> (<c>GuideQuestPhaseData</c> rewards).
    /// Condition (column 8): 200/207 a story stage, 51 N dolls at a level, 107 N weapons at a level, 603 a neural-helix node; the rest (wins in the simulation modes,
    /// boss and PvP fights, mods owned, helix keys) are actions the server does not observe and count as done, as for the event tasks (EventTaskService).
    /// </summary>
    public interface IGuideQuestService : IGameService
    {
        CommonQuestCounters Counters(uint uid);

        List<uint> Claim(uint uid, IEnumerable<uint> ids, List<IMessage> messages);

        List<uint> ClaimPhase(uint uid, IEnumerable<uint> phases, List<IMessage> messages);
    }

    public sealed class GuideQuestState
    {
        public List<uint> Taken { get; set; } = [];
        public List<uint> Phases { get; set; } = [];
    }

    public sealed class GuideQuestService(
        ITableService tableService,
        IAccountStateService accountState,
        IRewardService rewardService,
        IGunService gunService,
        IWeaponService weaponService) : IGuideQuestService
    {
        private const string StateKey = "guide.quest";

        private GuideQuestState State(uint uid) => accountState.Get<GuideQuestState>(uid, StateKey) ?? new GuideQuestState();

        private bool Done(uint uid, GuideQuestData task)
        {
            uint need = Math.Max(1, task.MFGPFKBGFKF);
            long text = task.ConditionNum?.Id ?? 0;
            switch (task.Reward)
            {
                case 200 or 207:
                    return BeginnerTaskText.StageCleared(accountState, uid, BeginnerTaskText.Stage(tableService, text));
                case 51:
                {
                    uint level = BeginnerTaskText.Level(tableService, text);
                    return gunService.GetPlayerGuns(uid).Count(g => g.Level >= level) >= need;
                }
                case 107:
                {
                    uint level = BeginnerTaskText.Level(tableService, text);
                    return weaponService.GetPlayerWeapons(uid).Count(w => w.Level >= level) >= need;
                }
                case 603:
                    return gunService.GetPlayerGuns(uid).Sum(g => g.TalentTree.Count) >= need;
                default:
                    return true;
            }
        }

        /// <summary>The highest open phase: 1, plus one for every phase whose tasks are all taken.</summary>
        private static uint OpenPhase(List<GuideQuestData> tasks, HashSet<uint> taken)
        {
            uint phase = 1;
            while (tasks.Any(t => t.Phase == phase) && tasks.Where(t => t.Phase == phase).All(t => taken.Contains(t.Id)))
                phase++;
            return phase;
        }

        private bool Open(GuideQuestData task, HashSet<uint> taken, uint openPhase) =>
            task.Phase <= openPhase && (task.GHGNONEDEOP == 0 || taken.Contains(task.GHGNONEDEOP));

        public CommonQuestCounters Counters(uint uid)
        {
            GuideQuestState state = State(uid);
            HashSet<uint> taken = state.Taken.ToHashSet();
            List<GuideQuestData> tasks = tableService.GetTable<GuideQuestData>();
            uint openPhase = OpenPhase(tasks, taken);
            CommonQuestCounters counters = new() { Type = CommonQuestCounters.Types.Type.Guide };
            foreach (GuideQuestData task in tasks)
                if (taken.Contains(task.Id) || (Open(task, taken, openPhase) && Done(uid, task)))
                    counters.Rewards[task.Id] = taken.Contains(task.Id);
            foreach (uint phase in tasks.Select(t => t.Phase).Distinct().Where(p => p < openPhase))
                counters.PhaseRewards[phase] = state.Phases.Contains(phase);
            return counters;
        }

        public List<uint> Claim(uint uid, IEnumerable<uint> ids, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                GuideQuestState state = State(uid);
                HashSet<uint> taken = state.Taken.ToHashSet();
                List<GuideQuestData> tasks = tableService.GetTable<GuideQuestData>();
                List<uint> claimed = [];
                foreach (uint id in ids.Distinct())
                {
                    GuideQuestData? task = tasks.FirstOrDefault(t => t.Id == id);
                    if (task is null || taken.Contains(id) || !Open(task, taken, OpenPhase(tasks, taken)) || !Done(uid, task))
                        continue;
                    foreach ((uint item, uint count) in task.RewardList)
                        if (item > 0 && count > 0)
                            rewardService.Grant(uid, item, checked((int)count), messages);
                    taken.Add(id);
                    claimed.Add(id);
                }

                if (claimed.Count > 0)
                {
                    state.Taken = taken.Order().ToList();
                    accountState.Set(uid, StateKey, state);
                }

                return claimed;
            }
        }

        public List<uint> ClaimPhase(uint uid, IEnumerable<uint> phases, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                GuideQuestState state = State(uid);
                HashSet<uint> taken = state.Taken.ToHashSet();
                List<GuideQuestData> tasks = tableService.GetTable<GuideQuestData>();
                List<uint> claimed = [];
                foreach (uint phase in phases.Distinct())
                {
                    GuideQuestPhaseData? row = tableService.GetTable<GuideQuestPhaseData>().FirstOrDefault(p => p.Id == phase);
                    List<GuideQuestData> ofPhase = tasks.Where(t => t.Phase == phase).ToList();
                    if (row is null || state.Phases.Contains(phase) || ofPhase.Count == 0 || !ofPhase.All(t => taken.Contains(t.Id)))
                        continue;
                    var reward = row.RewardList;
                    for (int i = 0; reward is not null && i < reward.BAALJFJDGBB.Count && i < reward.Value.Count; i++)
                        if (reward.BAALJFJDGBB[i] > 0 && reward.Value[i] > 0)
                            rewardService.Grant(uid, reward.BAALJFJDGBB[i], checked((int)reward.Value[i]), messages);
                    state.Phases.Add(phase);
                    claimed.Add(phase);
                }

                if (claimed.Count > 0)
                    accountState.Set(uid, StateKey, state);
                return claimed;
            }
        }
    }
}
