using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.GameServer.Handlers;

namespace Griffin.GameServer.Services;

public interface ISystemUnlockService : IGameService
{
    HashSet<uint> UnlockedSet(uint uid);
    SC_SystemUnlocks BuildUnlocksMessage(uint uid);
    IReadOnlyList<uint> NewlyUnlocked(uint uid, IReadOnlySet<uint> before);
}

public sealed class SystemUnlockService(
    ITableService tableService,
    IAccountStateService accountState,
    IPlayerLevelService playerLevel) : ISystemUnlockService
{
    private const uint NotReleasedCondition = 99999;

    /// <summary>
    /// Functions kept closed on purpose. 14000 = PvP (NrtPvp): a local server has no opponents; reported open, the AFK assistant's PvP row
    /// asked for the PvP defence team, which the client only builds after entering the PvP screen, and froze the panel. Locked, it shows
    /// its unlock requirement instead. The guild (19000) stays open: GuildHandler answers with the local guild.
    /// </summary>
    private static readonly HashSet<uint> NeverOpen = [14000];

    /// <summary>Fresh-start mode also keeps the rest of the PvP family closed (NrtPvp sub-modes and chess PvP).</summary>
    private static readonly HashSet<uint> NeverOpenFresh = [14001, 14002, 14003, 14004, 14005, 14006, 14007, 14500, 14501, 32001];

    private static readonly HashSet<uint> AlwaysOpenConditions = [29301, 29401];

    private Dictionary<uint, uint>? levelConds;
    private Dictionary<uint, uint[]>? stageConds;

    private Dictionary<uint, uint> LevelConditions()
    {
        if (levelConds is not null)
            return levelConds;

        var map = LiveAchievementConditions.Get(tableService).Levels.ToDictionary(x => x.Id, x => x.Level);
        // Latest client 1214807 UnlockDetailData level requirements:
        map[11015] = 45;
        map[11020] = 30;
        map[11806] = 50;
        map[12007] = 23;
        map[33006] = 45;
        map[34001] = 45;
        map[35001] = 25;
        map[35002] = 25;
        map[35003] = 25;
        map[37001] = 25;
        map[38001] = 16;
        map[38003] = 16;
        map[39001] = 25;
        map[39003] = 55;
        map[39004] = 55;
        return levelConds = map;
    }

    private Dictionary<uint, uint[]> StageConditions()
    {
        if (stageConds is not null)
            return stageConds;

        var map = LiveAchievementConditions.Get(tableService).Stages.ToDictionary(x => x.Id, x => x.Stages);
        // Latest client 1214807 UnlockDetailData stage requirements:
        map[11014] = [10610u];              // 6-10
        map[11019] = [10305u];              // 3-5
        map[11104] = [10110u];              // 1-8
        map[11105] = [10205u];              // 2-5
        map[11106] = [10301u];              // 3-1
        map[24000] = [10201u];              // 2-1
        map[24001] = [10107u];              // 1-5 (考核目标)
        map[24002] = [10201u];              // 2-1
        map[24003] = [10184u];              // SL-1-2
        map[26001] = [10201u];              // 2-1
        map[26002] = [10201u];              // 2-1
        map[26003] = [10110u];              // 1-8
        map[29002] = [10201u];              // 2-1
        map[29003] = [10201u];              // 2-1
        map[29101] = [10202u];              // 2-2 (远航巡录)
        map[29102] = [10107u];              // 1-5 (人形武器 12003 & 礼包推送 41001)
        map[30001] = [10110u];              // 1-8
        map[31001] = [10101u, 10102u, 10103u]; // 1-1
        map[40001] = [10110u];              // 1-8
        map[43001] = [10110u];              // 1-8
        return stageConds = map;
    }

    public HashSet<uint> UnlockedSet(uint uid)
    {
        var result = new HashSet<uint>();
        bool fresh = FreshStartOptions.IsEnabled;

        uint level = fresh ? playerLevel.GetLevel(uid) : 60u;
        HashSet<uint> cleared = fresh
            ? AchievementService.ClearedStages(accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? [])
            : [];

        Dictionary<uint, uint> lvlMap = LevelConditions();
        Dictionary<uint, uint[]> stgMap = StageConditions();

        foreach (UnlockData unlock in tableService.GetTable<UnlockData>())
        {
            if (TableFields.List(unlock, 3).Contains(NotReleasedCondition) || NeverOpen.Contains(unlock.Id) || (fresh && NeverOpenFresh.Contains(unlock.Id)))
                continue;

            if (fresh && !IsSatisfied(unlock, level, cleared, lvlMap, stgMap))
                continue;

            result.Add(unlock.Id);
        }

        return result;
    }

    private static bool IsSatisfied(
        UnlockData unlock,
        uint level,
        HashSet<uint> cleared,
        Dictionary<uint, uint> lvlMap,
        Dictionary<uint, uint[]> stgMap)
    {
        foreach (uint cond in unlock.Condition)
        {
            // Theme / limited events (29301 ThemeActivity, 29401): the server always announces its events, and with their function locked the
            // client crashed building the event dialog entry (NullReferenceException, "Reactivación de Elmo", 2026-12-07) and froze there.
            if (AlwaysOpenConditions.Contains(cond))
                continue;
            if (lvlMap.TryGetValue(cond, out uint reqLevel))
            {
                if (level < reqLevel)
                    return false;
            }
            else if (stgMap.TryGetValue(cond, out uint[]? reqStages))
            {
                if (!reqStages.Any(cleared.Contains))
                    return false;
            }
            // Non-level / non-stage conditions (tutorial groups, one-time lobby intros, unimplemented mode hooks)
            // are exempted so progression never stalls.
        }

        return true;
    }

    public SC_SystemUnlocks BuildUnlocksMessage(uint uid)
    {
        var msg = new SC_SystemUnlocks
        {
            SystemLock = new SystemUnlock
            {
                Version = 1085571,
            },
        };

        HashSet<uint> unlocked = UnlockedSet(uid);
        foreach (UnlockData unlock in tableService.GetTable<UnlockData>())
        {
            if (!unlocked.Contains(unlock.Id))
                continue;

            msg.SystemLock.Unlocks[unlock.Id] = true;
            ulong unlockTime = TableFields.U64(unlock, 12);
            if (unlockTime > 0 && unlockTime <= long.MaxValue)
                msg.SystemTime[unlock.Id] = (long)unlockTime;
        }

        return msg;
    }

    public IReadOnlyList<uint> NewlyUnlocked(uint uid, IReadOnlySet<uint> before)
    {
        HashSet<uint> now = UnlockedSet(uid);
        return now.Where(id => !before.Contains(id)).OrderBy(id => id).ToList();
    }
}
