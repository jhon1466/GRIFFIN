using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services
{
    public interface ILobbyChallengeService : IGameService
    {
        void BattleWon(uint uid, StageData stage, StageProgress result, uint clearedBoss, bool heroic, List<IMessage> messages);
        CommonQuestCounters Counters(uint uid);
        IEnumerable<IMessage> Syncs(uint uid);
        List<uint> Claim(uint uid, IEnumerable<uint>? requested, List<IMessage> messages);
        bool TryWatchDuo(uint uid, bool branch, IReadOnlyCollection<uint> ids, List<IMessage> messages);
        Dictionary<uint, uint> CafeProgress(CookState state);
        void NotifyCafe(CookState state, Dictionary<uint, uint> before, List<IMessage> messages);
    }

    // The client expects one AchievementChallenge counter for combat, cafe and duo stories.
    public sealed class LobbyChallengeService(
        IAccountStateService accountState,
        ITableService tableService,
        IRewardService rewardService,
        IAvgDuoService duo) : ILobbyChallengeService
    {
        private const uint DuoCondition = 3622;
        private const string CompletionKey = "lobby.duo.completed";
        private const CommonQuestCounters.Types.Type Challenge = CommonQuestCounters.Types.Type.AchievementChallenge;

        // System 63 needs a count. For duo stories the medal history displays the completion date.
        private readonly record struct Entry(AchievementChallengeData Row, uint Count, bool Complete, long Value);

        private IEnumerable<Entry> Progress(CookState? cafe, IReadOnlyDictionary<uint, long>? dates = null, BattleMedals? combat = null)
        {
            uint drinks = 0;
            HashSet<uint> guests = [];
            if (cafe != null)
            {
                var recipes = tableService.GetTable<LobbyCafeBuffData>();
                guests = recipes.Where(r => TableFields.U(r, 3) == 2 && CookState.HasAllTopics(cafe.CoffeeTopics.GetValueOrDefault(r.BuffId)))
                    .Select(r => r.BuffId).ToHashSet();
                drinks = (uint)recipes.Where(r => TableFields.U(r, 22) == 1 || cafe.CoffeeLevels.ContainsKey(r.Flag))
                    .Select(r => r.Flag).Distinct().Count();
            }

            Dictionary<uint, (uint Count, bool Complete, long Value)> details = [];
            foreach (var detail in tableService.GetTable<AchievementChallengeDetailData>())
            {
                // Column 2 is the condition ID despite the generated name "Reward".
                uint arg = (uint)Math.Max(0, detail.ConditionArg0);
                long date = detail.Reward == DuoCondition ? dates?.GetValueOrDefault(arg) ?? 0 : 0;
                uint count = detail.Reward switch
                {
                    3610 => drinks,
                    3611 when guests.Contains(arg) => 1,
                    3613 => (uint)guests.Count,
                    DuoCondition when date > 0 => 1,
                    _ => combat?.Count(detail) ?? 0
                };
                count = Math.Min(count, detail.ConditionNum);
                if (count > 0)
                    details[detail.Id] = (count, count == detail.ConditionNum, date > 0 ? date : count);
            }

            foreach (var row in tableService.GetTable<AchievementChallengeData>())
                if (details.TryGetValue(TableFields.U(row, 2), out var progress))
                    yield return new Entry(row, progress.Count, progress.Complete, progress.Value);
        }

        private Dictionary<uint, long> DuoDates(uint uid, HashSet<uint> completed)
        {
            // Only stories with an achievement need a date. Backfill older saves on first observation.
            if (completed.Count > 0)
                completed.IntersectWith(tableService.GetTable<AchievementChallengeDetailData>()
                    .Where(d => d.Reward == DuoCondition && d.ConditionArg0 > 0).Select(d => (uint)d.ConditionArg0));
            if (completed.Count == 0)
                return [];

            var dates = accountState.Get<Dictionary<uint, long>>(uid, CompletionKey) ?? [];
            if (!completed.IsSubsetOf(dates.Keys))
            {
                dates = new Dictionary<uint, long>(dates);
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                foreach (uint id in completed)
                    dates.TryAdd(id, now);
                accountState.Set(uid, CompletionKey, dates);
            }
            return completed.ToDictionary(id => id, id => dates[id]);
        }

        private IEnumerable<Entry> All(uint uid, CookState state) =>
            Progress(state, DuoDates(uid, duo.CompletedInteractions(uid)), accountState.Get<BattleMedals>(uid, BattleMedals.Key));

        public void BattleWon(uint uid, StageData stage, StageProgress result, uint clearedBoss, bool heroic, List<IMessage> messages)
        {
            if (!TacticalReport.Matches(stage.Id, result)) return;
            lock (AccountLock.For(uid))
            {
                var combat = accountState.Get<BattleMedals>(uid, BattleMedals.Key) ?? new BattleMedals();
                var before = Progress(null, combat: combat).ToDictionary(e => e.Row.Id, e => e.Count);
                combat.Record(tableService, stage, result, clearedBoss, heroic);
                var changes = Progress(null, combat: combat).Where(e => before.GetValueOrDefault(e.Row.Id) < e.Count).ToArray();
                accountState.Set(uid, BattleMedals.Key, combat);
                if (changes.Length > 0)
                {
                    var state = CookState.Load(accountState, uid);
                    messages.AddRange(SyncsFor(changes));
                    messages.Add(new SC_CommonQuestCountUpdate { Counters = CountersFor(changes, state) });
                }
            }
        }

        private static CommonQuestCounters CountersFor(IEnumerable<Entry> entries, CookState state)
        {
            CommonQuestCounters counters = new() { Type = Challenge };
            foreach (var entry in entries)
            {
                counters.JGOJBNHMJJH[entry.Row.Id] = entry.Value;
                if (entry.Complete)
                    counters.Rewards[entry.Row.Id] = state.CafeChallengeClaims.Contains(entry.Row.Id);
            }
            return counters;
        }

        public CommonQuestCounters Counters(uint uid)
        {
            lock (AccountLock.For(uid))
            {
                var state = CookState.Load(accountState, uid);
                return CountersFor(All(uid, state), state);
            }
        }

        public IEnumerable<IMessage> Syncs(uint uid)
        {
            lock (AccountLock.For(uid))
                return SyncsFor(All(uid, CookState.Load(accountState, uid))).ToArray();
        }

        private static IEnumerable<IMessage> SyncsFor(IEnumerable<Entry> entries) =>
            entries.GroupBy(e => e.Count).Select(group => new SC_PlayerStatusCounterSync
            {
                Num = group.Key,
                Watchers = { group.Select(e => new PELLFAAPKOL { SystemId = 63, UniqueId = e.Row.Id }) }
            });

        private static void Notify(CookState state, Entry[] changes, List<IMessage> messages)
        {
            messages.AddRange(SyncsFor(changes));
            var counters = CountersFor(changes, state);
            if (counters.Rewards.Count > 0)
                messages.Add(new SC_CommonQuestCountUpdate { Counters = counters });
        }

        public Dictionary<uint, uint> CafeProgress(CookState state) =>
            Progress(state).ToDictionary(e => e.Row.Id, e => e.Count);

        public void NotifyCafe(CookState state, Dictionary<uint, uint> before, List<IMessage> messages) =>
            Notify(state, Progress(state).Where(e => before.GetValueOrDefault(e.Row.Id) != e.Count).ToArray(), messages);

        public bool TryWatchDuo(uint uid, bool branch, IReadOnlyCollection<uint> ids, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                if (!duo.TryWatch(uid, branch, ids, out var completed))
                    return false;
                if (completed.Count > 0)
                    Notify(CookState.Load(accountState, uid), Progress(null, DuoDates(uid, completed)).ToArray(), messages);
                return true;
            }
        }

        public List<uint> Claim(uint uid, IEnumerable<uint>? requested, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                var state = CookState.Load(accountState, uid);
                var ids = requested?.ToHashSet();
                List<Entry> taken = [];
                foreach (var entry in All(uid, state))
                {
                    var row = entry.Row;
                    if (!entry.Complete || (ids != null && !ids.Contains(row.Id)) || state.CafeChallengeClaims.Contains(row.Id))
                        continue;
                    if (row.Reward.Count != 1 || !row.Reward.TryGetValue(501, out uint medals)
                        || medals is 0 or > int.MaxValue || !rewardService.Grant(uid, 501, (int)medals, messages).Granted)
                        continue;
                    state.CafeChallengeClaims.Add(row.Id);
                    taken.Add(entry);
                }
                if (taken.Count > 0)
                {
                    accountState.Set(uid, CookState.StateKey, state);
                    messages.Add(new SC_CommonQuestCountUpdate { Counters = CountersFor(taken, state) });
                }
                return taken.Select(e => e.Row.Id).ToList();
            }
        }
    }
}
