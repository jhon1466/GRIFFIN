using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// "Regular records" of the Beginner tab (activity 69997): <c>EventRankData</c> rows pay their reward once the commander reaches the row's level
    /// (column 4: 10, 20, 25, 35, 40). The client reads them as <see cref="CommonQuestCounters"/> of type BeginnerLevel (row id -> taken) and
    /// claims them with <c>CS_CommonQuestTakeReward</c> of that type.
    /// </summary>
    public interface IBeginnerLevelService : IGameService
    {
        /// <summary>The reached rows with their taken flag.</summary>
        CommonQuestCounters Counters(uint uid, uint commanderLevel);

        /// <summary>Pays the reached and not yet taken rows in <paramref name="ids"/>; returns the ids taken.</summary>
        List<uint> Claim(uint uid, uint commanderLevel, IEnumerable<uint> ids, List<IMessage> messages);
    }

    public sealed class BeginnerLevelService(ITableService tableService, IAccountStateService accountState, IRewardService rewardService) : IBeginnerLevelService
    {
        private const string StateKey = "beginner.level.claimed";

        private HashSet<uint> Claimed(uint uid) => (accountState.Get<List<uint>>(uid, StateKey) ?? []).ToHashSet();

        private IEnumerable<EventRankData> Reached(uint commanderLevel) =>
            tableService.GetTable<EventRankData>().Where(r => r.ConditionNum > 0 && r.ConditionNum <= commanderLevel);

        public CommonQuestCounters Counters(uint uid, uint commanderLevel) => Build(tableService, accountState, uid, commanderLevel);

        /// <summary>The counters without the service (the commander level service pushes them on level-up and cannot depend on rewards).</summary>
        public static CommonQuestCounters Build(ITableService tables, IAccountStateService state, uint uid, uint commanderLevel)
        {
            HashSet<uint> claimed = (state.Get<List<uint>>(uid, StateKey) ?? []).ToHashSet();
            CommonQuestCounters counters = new() { Type = CommonQuestCounters.Types.Type.BeginnerLevel };
            foreach (EventRankData row in tables.GetTable<EventRankData>().Where(r => r.ConditionNum > 0 && r.ConditionNum <= commanderLevel))
                counters.Rewards[row.Id] = claimed.Contains(row.Id);
            return counters;
        }

        public List<uint> Claim(uint uid, uint commanderLevel, IEnumerable<uint> ids, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                HashSet<uint> claimed = Claimed(uid);
                HashSet<uint> wanted = ids.ToHashSet();
                List<uint> taken = [];
                foreach (EventRankData row in Reached(commanderLevel).Where(r => wanted.Contains(r.Id) && !claimed.Contains(r.Id)))
                {
                    foreach ((uint item, uint count) in row.Reward)
                        if (item > 0 && count > 0)
                            rewardService.Grant(uid, item, checked((int)count), messages);
                    claimed.Add(row.Id);
                    taken.Add(row.Id);
                }

                if (taken.Count > 0)
                    accountState.Set(uid, StateKey, claimed.Order().ToList());
                return taken;
            }
        }
    }
}
