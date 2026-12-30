using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services;

public interface IDailyQuestRewardService : IGameService
{
    CommonQuestCounters Counters(uint uid, out SC_Items? reset);

    // null selects all eligible rewards of that kind. An empty list selects none.
    DailyClaim Claim(uint uid, List<IMessage> messages, IReadOnlyCollection<uint>? questIds, IReadOnlyCollection<uint>? phaseIds);
}

public sealed class DailyQuestRewardService(
    ITableService tableService,
    IAccountStateService accountState,
    IDailyQuestProgressService questProgress,
    IItemService itemService,
    IRewardService rewards,
    IGuildService guilds) : IDailyQuestRewardService
{
    private const uint DailyPointsItem = 8000;
    private const string PointsDayKey = "quest.daily.points-day";

    public const uint RewardGroup = 1;
    private const string ClaimsKey = "quest.daily.claims";

    private DailyQuestClaimState Claims(uint uid, string day)
    {
        var claims = accountState.Get<DailyQuestClaimState>(uid, ClaimsKey);
        return claims?.Day == day ? claims : new DailyQuestClaimState { Day = day };
    }

    // A claim can arrive before the panel opens. Use one day and one account lock for
    // the rollover, progress snapshot and claims, including the combined claim path.
    private SC_Items? ResetDailyPoints(uint uid, string day)
    {
        if (accountState.Get<string>(uid, PointsDayKey) == day)
            return null;

        int balance = itemService.GetBalance(uid, DailyPointsItem);
        SC_Items? update = null;
        if (balance > 0)
        {
            if (!itemService.TrySpend(uid, new Dictionary<uint, int> { [DailyPointsItem] = balance }, out SC_Items spent))
                throw new InvalidOperationException("Daily activity balance changed during rollover.");
            update = spent;
        }
        accountState.Set(uid, PointsDayKey, day);
        return update;
    }

    private IEnumerable<uint> PhaseIds() =>
        tableService.GetTable<DailyRewardGroupData>().FirstOrDefault(g => g.Id == RewardGroup)?.RewardList ?? [];

    public CommonQuestCounters Counters(uint uid, out SC_Items? reset)
    {
        lock (AccountLock.For(uid))
        {
            string day = GameDay.Key();
            reset = ResetDailyPoints(uid, day);
            var progress = questProgress.Snapshot(uid, day);
            var claims = Claims(uid, day);
            CommonQuestCounters daily = new() { Type = CommonQuestCounters.Types.Type.Daily };
            foreach (var (id, value) in progress)
            {
                daily.Rewards[id] = claims.ClaimedQuests.Contains(id);
                daily.JGOJBNHMJJH[id] = value;
            }
            foreach (uint id in PhaseIds())
                daily.PhaseRewards[id] = claims.ClaimedPhases.Contains(id);
            return daily;
        }
    }

    public DailyClaim Claim(uint uid, List<IMessage> messages, IReadOnlyCollection<uint>? questIds, IReadOnlyCollection<uint>? phaseIds)
    {
        lock (AccountLock.For(uid))
        {
            string day = GameDay.Key();
            if (ResetDailyPoints(uid, day) is { } reset)
                messages.Add(reset);
            var claims = Claims(uid, day);
            DailyClaim result = new();
            bool lastChest = false;
            if (questIds is not { Count: 0 })
            {
                var progress = questProgress.Snapshot(uid, day);
                var quests = tableService.GetTable<DailyQuestData>().ToDictionary(row => row.Id);
                foreach (uint id in questIds?.Distinct() ?? quests.Keys)
                {
                    if (claims.ClaimedQuests.Contains(id) || !quests.TryGetValue(id, out var row)
                        || row.MFGPFKBGFKF == 0 || progress.GetValueOrDefault(id) < row.MFGPFKBGFKF)
                        continue;
                    if (row.RewardList.Count > 0 && !Grant(row.RewardList))
                        continue;
                    claims.ClaimedQuests.Add(id);
                    result.Quests.Add(id);
                }
            }

            if (phaseIds is not { Count: 0 })
            {
                // Read the inventory after paying quests. Uncollected points cannot open chests.
                int points = itemService.GetBalance(uid, DailyPointsItem);
                var configured = PhaseIds().ToHashSet();
                var phases = tableService.GetTable<DailyRewardData>().Where(r => configured.Contains(r.Id)).ToDictionary(r => r.Id);
                uint? last = phases.Values.MaxBy(row => row.Value)?.Id;
                foreach (uint id in phaseIds?.Distinct() ?? phases.Keys)
                {
                    if (claims.ClaimedPhases.Contains(id) || !phases.TryGetValue(id, out var row)
                        || points < row.Value || !Grant(row.RewardList))
                        continue;
                    claims.ClaimedPhases.Add(id);
                    result.Phases.Add(id);
                    lastChest |= id == last;
                }
            }

            if (result.Quests.Count > 0 || result.Phases.Count > 0)
                accountState.Set(uid, ClaimsKey, claims);
            if (lastChest)
                guilds.TaskSupply(uid);
            return result;

            bool Grant(IEnumerable<KeyValuePair<uint, uint>> items)
            {
                bool paid = false;
                foreach (var (item, count) in items)
                {
                    if (count is 0 or > int.MaxValue || !rewards.Grant(uid, item, (int)count, messages).Granted)
                        continue;
                    paid = true;
                    if (item == DailyPointsItem)
                        result.Points += count;
                }
                return paid;
            }
        }
    }
}

public sealed class DailyClaim
{
    public List<uint> Quests { get; } = [];
    public List<uint> Phases { get; } = [];
    public uint Points { get; internal set; }

    // Push pass and event progress after the ordered reward response (R-101).
    public void Notify(uint uid, IDailyQuestProgressService progress)
    {
        if (Quests.Count > 0)
            progress.AddCondition(uid, 1002, "7001", (uint)Quests.Count);
        if (Points > 0)
            progress.AddCondition(uid, 1115, "7001", Points);
    }
}

internal sealed class DailyQuestClaimState
{
    public string Day { get; set; } = string.Empty;
    public HashSet<uint> ClaimedQuests { get; set; } = [];
    public HashSet<uint> ClaimedPhases { get; set; } = [];
}
