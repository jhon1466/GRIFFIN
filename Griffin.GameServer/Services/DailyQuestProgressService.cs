using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services;

public interface IDailyQuestProgressService : IGameService
{
    IReadOnlyDictionary<uint, uint> Snapshot(uint uid, string day);

    void CountSupplyWins(uint uid, StageData stage, uint times = 1);

    void AddCondition(uint accountUid, uint conditionClass, string? link = null, uint amount = 1, bool countDaily = true);

    /// <summary>The daily quest progress as the client reads it: player counters of system 3 (one sync per value).</summary>
    IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint accountUid);
}

/// <summary>
/// Persists daily mission counters by account and China-local date. In this client table build,
/// DailyQuestData field 10 is conditionClass and field 11 is conditionNum; the checked-in proto names
/// those fields Reward and MFGPFKBGFKF, respectively.
/// </summary>
public sealed class DailyQuestProgressService(
    ITableService tableService,
    IAccountStateService accountState,
    IBattlepassService? battlepass = null,
    IEventTaskService? eventTasks = null,
    ConnectionManager? connections = null) : IDailyQuestProgressService
{
    /// <summary>
    /// The client shows a daily quest's progress from the player counters of the system that SC_QuestCount maps to the Daily type
    /// (PlayerCounterSystem 3 for type Daily = 12; BOEEGCDCJEG.KDGIMOGCBPG -> IKKGFEGEINB.LPDFLMODCLG), never from the counters inside SC_QuestCount, so every
    /// quest showed 0 even when done (A-205).
    /// </summary>
    public const uint DailyCounterSystem = 3;

    public IReadOnlyDictionary<uint, uint> Snapshot(uint uid, string day)
    {
        lock (AccountLock.For(uid))
        {
            var state = GetState(uid, day);
            return tableService.GetTable<DailyQuestData>().Where(row => row.Id != 0)
                .ToDictionary(row => row.Id, row => Progress(state, row));
        }
    }

    public IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint uid) =>
        Syncs(Snapshot(uid, GameDay.Key()).Select(pair => (pair.Key, pair.Value)));

    private static List<SC_PlayerStatusCounterSync> Syncs(IEnumerable<(uint QuestId, uint Value)> values) =>
        values.GroupBy(pair => pair.Value)
            .Select(group =>
            {
                SC_PlayerStatusCounterSync sync = new() { Num = group.Key };
                foreach ((uint questId, _) in group)
                    sync.Watchers.Add(new PELLFAAPKOL { SystemId = DailyCounterSystem, UniqueId = questId });
                return sync;
            }).ToList();

    private void Push(uint accountUid, List<SC_PlayerStatusCounterSync> syncs)
    {
        if (connections is null || syncs.Count == 0)
            return;
        Google.Protobuf.IMessage[] payload = syncs.Cast<Google.Protobuf.IMessage>().ToArray();
        foreach (Connection connection in connections.Connections.Where(c => c.Account?.Uid == accountUid))
        {
            try { connection.SendBackgroundPush(payload); }
            catch { }
        }
    }

    private const string StateKey = "quest.daily.progress";

    /// <summary>
    /// Condition classes (<c>DailyQuestData</c> col 10, meaning read from the quest texts 6252-6279) the server counts: 400 login, 750 lounge,
    /// 2/1000 stamina spent, 201/3800 directed research wins (stage type 41), 201/21001 daily duty wins (type 42), 209/1098 supply battle wins
    /// (SimCombatResourceData), 1303/4015 gifts given, 1504/41001 control room dispatches, 3621/32007 dishes
    /// cooked, 4110/32017 plant waterings, 301/3014 arena wins, 407/2 gem stamina refills and 1118/21001 settled guild battles (尘烟前线).
    /// Untracked conditions still use the fallback below.
    /// </summary>
    private static bool IsCounted(DailyQuestData row) =>
        row.Reward is 400 or 750 || (row.Reward == 2 && row.Link == "1000") || (row.Reward == 201 && row.Link is "3800" or "21001")
        || (row.Reward == 209 && row.Link == "1098") || (row.Reward == 1303 && row.Link == "4015") || (row.Reward == 1504 && row.Link == "41001")
        || (row.Reward == 3621 && row.Link == "32007") || (row.Reward == 4110 && row.Link == "32017")
        || (row.Reward == 301 && row.Link == "3014") || (row.Reward == 407 && row.Link == "2") || (row.Reward == 1118 && row.Link == "21001");

    private static uint Progress(DailyQuestProgressState state, DailyQuestData row)
    {
        if (!IsCounted(row))
        {
            if (FreshStartOptions.IsEnabled && TableFields.U(row, 12) is 14000u or 99103u)
                return 0;
            return row.MFGPFKBGFKF;
        }

        return Math.Min(state.Progress.GetValueOrDefault(row.Id), row.MFGPFKBGFKF);
    }

    // Both battles and sweeps use the resource-stage list. Directed Research counts for both tasks.
    public void CountSupplyWins(uint uid, StageData stage, uint times = 1)
    {
        if (!tableService.GetTable<SimCombatResourceData>().Any(row => row.Id == stage.Id))
            return;
        AddCondition(uid, conditionClass: 209, link: "1098", amount: times);
        if (TableFields.U(stage, 20) == 41)
            AddCondition(uid, conditionClass: 201, link: "3800", amount: times);
    }

    public void AddCondition(uint accountUid, uint conditionClass, string? link = null, uint amount = 1, bool countDaily = true)
    {
        if (conditionClass == 0 || amount == 0)
            return;

        battlepass?.OnCondition(accountUid, conditionClass, link, amount);
        eventTasks?.OnCondition(accountUid, conditionClass, link, amount);
        if (!countDaily)
            return;

        List<SC_PlayerStatusCounterSync> toPush;
        lock (AccountLock.For(accountUid))
        {
            var rows = tableService.GetTable<DailyQuestData>().Where(row => row.Reward == conditionClass
                && (link is null || row.Link == link) && row.MFGPFKBGFKF > 0 && IsCounted(row));
            DailyQuestProgressState? state = null;
            List<(uint QuestId, uint Value)> changed = [];
            foreach (var row in rows)
            {
                state ??= GetState(accountUid, GameDay.Key());
                uint current = state.Progress.GetValueOrDefault(row.Id);
                if (current >= row.MFGPFKBGFKF)
                    continue;
                uint value = current + Math.Min(amount, row.MFGPFKBGFKF - current);
                state.Progress[row.Id] = value;
                changed.Add((row.Id, value));
            }
            if (state is null || changed.Count == 0)
                return;
            accountState.Set(accountUid, StateKey, state);
            toPush = Syncs(changed);
        }

        Push(accountUid, toPush);
    }

    private DailyQuestProgressState GetState(uint accountUid, string today)
    {
        var state = accountState.Get<DailyQuestProgressState>(accountUid, StateKey);
        return state?.Day == today ? state : new DailyQuestProgressState { Day = today };
    }
}

public sealed class DailyQuestProgressState
{
    public string Day { get; set; } = string.Empty;

    public Dictionary<uint, uint> Progress { get; set; } = [];
}
