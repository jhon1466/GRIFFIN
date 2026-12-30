using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    public sealed class QuestCountHandler(
        ITableService tableService,
        IAccountStateService accountState,
        IDailyQuestProgressService questProgress,
        IAchievementService achievements,
        ISimCombatWeekService week,
        ILobbyMiniGameService miniGames,
        IResourceService resourceService,
        IBattlepassService battlepass,
        IEventTaskService eventTasks,
        ILobbyCookingService cooking,
        IItemService itemService, TreasureHandler treasure, Services.Darkov.IDarkovSeasonService? darkovSeason = null, IControlRoomExamineService? gunExamine = null) : QuestCountHandlerBase
    {
        private const string PointsDayKey = "quest.daily.points-day";

        /// <summary>The daily activity points start again at 0 every game day, as in the official game (A-206).</summary>
        // 8000 is an item, not a resource (type 1): read through the resources it was always 0, so it was never reset and the chest bar kept
        // yesterday's points (R-114)
        private SC_Items? ResetDailyPoints(uint uid)
        {
            string today = GameDay.Key();
            if (accountState.Get<string>(uid, PointsDayKey) == today)
                return null;
            int balance = itemService.GetBalance(uid, CommonQuestHandler.DailyPointsItem);
            SC_Items? update = null;
            if (balance > 0 && itemService.TrySpend(uid, new Dictionary<uint, int> { [CommonQuestHandler.DailyPointsItem] = balance }, out SC_Items spent))
                update = spent;
            accountState.Set(uid, PointsDayKey, today);
            return update;
        }

        public override void HandleQuestCount(CS_QuestCount request, Connection connection)
        {
            var quest = new Quest
            {
                DailyRewardsGroup = tableService.GetTable<DailyRewardGroupData>()
                    .FirstOrDefault(group => group.Id == 1)?.Id ?? 1,
                AlreadyReadQuests = { 7, 5, 10, 12, 11, 6 },
                QuestSeqId = 0,
                KEOFPBKDLEK = 1732339616,
            };

            if (connection.Account is not null)
            {
                if (ResetDailyPoints(connection.Account.Uid) is { } pointsReset)
                    connection.SendAutoEncrypted(pointsReset);
                DailyQuestClaimState state = accountState.Get<DailyQuestClaimState>(connection.Account.Uid, "quest.daily.claims")
                    ?? new DailyQuestClaimState();
                if (!string.Equals(state.Day, CommonQuestHandler.ChinaDateKey(), StringComparison.Ordinal))
                    state = new DailyQuestClaimState { Day = CommonQuestHandler.ChinaDateKey() };

                CommonQuestCounters daily = new() { Type = CommonQuestCounters.Types.Type.Daily };
                foreach (DailyQuestData data in tableService.GetTable<DailyQuestData>())
                {
                    daily.Rewards[data.Id] = state.ClaimedQuests.Contains(data.Id);
                    daily.JGOJBNHMJJH[data.Id] = questProgress.GetProgress(connection.Account.Uid, data.Id);
                }

                DailyRewardGroupData? rewardGroup = tableService.GetTable<DailyRewardGroupData>()
                    .FirstOrDefault(group => group.Id == quest.DailyRewardsGroup);
                if (rewardGroup is not null)
                {
                    foreach (uint phaseId in rewardGroup.RewardList)
                        daily.PhaseRewards[phaseId] = state.ClaimedPhases.Contains(phaseId);
                }

                quest.Counters.Add(daily);
                var cafe = cooking.CafeTasks(connection.Account.Uid, connection.GameClockSeconds());
                if (cafe.JGOJBNHMJJH.Count > 0)
                    quest.Counters.Add(cafe);
                quest.Counters.Add(treasure.Missions(connection.Account.Uid).Counters);
                // the unlock conditions of chapters and activity stories (see IAchievementService)
                quest.Counters.Add(achievements.Counters(connection.Account.Uid));
                quest.Counters.Add(cooking.CafeChallenges(connection.Account.Uid));
                quest.Counters.Add(week.QuestCounters(connection.Account.Uid));
                quest.Counters.Add(miniGames.Counters(connection.Account.Uid));
                quest.Counters.AddRange(battlepass.Counters(connection.Account.Uid));
                // the free skin and ruby shop event tasks (EventTaskService)
                quest.Counters.AddRange(eventTasks.Counters(connection.Account.Uid));
                // Darkov season tasks & stage milestones (荒途札记 56 tasks / 6 stages, Type 76 -> CounterSystem 92)
                if (darkovSeason is not null)
                    quest.Counters.Add(darkovSeason.Counters(connection.Account.Uid));
                // Control Room doll assessments (调度考核 213 tasks / 71 dolls, Type 39 -> CounterSystem 49)
                // Official Capture #12 (seq=215/259/296/363/523/557): SC_CountSection precedes SC_QuestCount so PhaseRewards merges on every Control Room entry.
                if (gunExamine is not null)
                {
                    CommonQuestCounters examineCounters = gunExamine.Counters(connection.Account.Uid);
                    quest.Counters.Add(examineCounters);
                    connection.SendUnsequenced(new SC_CountSection { Counters = { examineCounters } });
                }
            }

            connection.Send(1, new SC_QuestCount
            {
                Quest = quest,
                Types_ =
                {
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)1, CounterType = (PlayerCounterSystem)16 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)3, CounterType = (PlayerCounterSystem)7 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)6, CounterType = (PlayerCounterSystem)9 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)9, CounterType = (PlayerCounterSystem)12 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)10, CounterType = (PlayerCounterSystem)1 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)11, CounterType = (PlayerCounterSystem)2 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)12, CounterType = (PlayerCounterSystem)3 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)13, CounterType = (PlayerCounterSystem)4 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)16, CounterType = (PlayerCounterSystem)18 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)19, CounterType = (PlayerCounterSystem)21 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)21, CounterType = (PlayerCounterSystem)26 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)22, CounterType = (PlayerCounterSystem)29 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)23, CounterType = (PlayerCounterSystem)31 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)24, CounterType = (PlayerCounterSystem)32 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)26, CounterType = (PlayerCounterSystem)34 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)27, CounterType = (PlayerCounterSystem)35 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)29, CounterType = (PlayerCounterSystem)38 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)30, CounterType = (PlayerCounterSystem)40 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)33, CounterType = (PlayerCounterSystem)43 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)34, CounterType = (PlayerCounterSystem)44 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)35, CounterType = (PlayerCounterSystem)45 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)36, CounterType = (PlayerCounterSystem)46 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)37, CounterType = (PlayerCounterSystem)47 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)38, CounterType = (PlayerCounterSystem)48 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)39, CounterType = (PlayerCounterSystem)49 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)40, CounterType = (PlayerCounterSystem)51 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)41, CounterType = (PlayerCounterSystem)52 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)42, CounterType = (PlayerCounterSystem)53 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)43, CounterType = (PlayerCounterSystem)54 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)44, CounterType = (PlayerCounterSystem)55 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)45, CounterType = (PlayerCounterSystem)56 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)46, CounterType = (PlayerCounterSystem)58 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)47, CounterType = (PlayerCounterSystem)59 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)48, CounterType = (PlayerCounterSystem)60 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)49, CounterType = (PlayerCounterSystem)62 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)50, CounterType = (PlayerCounterSystem)63 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)51, CounterType = (PlayerCounterSystem)64 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)52, CounterType = (PlayerCounterSystem)65 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)53, CounterType = (PlayerCounterSystem)66 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)54, CounterType = (PlayerCounterSystem)67 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)55, CounterType = (PlayerCounterSystem)68 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)56, CounterType = (PlayerCounterSystem)69 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)57, CounterType = (PlayerCounterSystem)70 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)58, CounterType = (PlayerCounterSystem)72 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)59, CounterType = (PlayerCounterSystem)73 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)60, CounterType = (PlayerCounterSystem)74 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)61, CounterType = (PlayerCounterSystem)75 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)62, CounterType = (PlayerCounterSystem)76 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)63, CounterType = (PlayerCounterSystem)77 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)64, CounterType = (PlayerCounterSystem)78 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)65, CounterType = (PlayerCounterSystem)80 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)67, CounterType = (PlayerCounterSystem)82 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)68, CounterType = (PlayerCounterSystem)83 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)70, CounterType = (PlayerCounterSystem)86 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)71, CounterType = (PlayerCounterSystem)85 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)72, CounterType = (PlayerCounterSystem)87 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)73, CounterType = (PlayerCounterSystem)88 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)74, CounterType = (PlayerCounterSystem)89 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)75, CounterType = (PlayerCounterSystem)90 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)76, CounterType = (PlayerCounterSystem)92 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)77, CounterType = (PlayerCounterSystem)93 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)78, CounterType = (PlayerCounterSystem)94 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)79, CounterType = (PlayerCounterSystem)95 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)80, CounterType = (PlayerCounterSystem)96 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)81, CounterType = (PlayerCounterSystem)97 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)82, CounterType = (PlayerCounterSystem)99 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)83, CounterType = (PlayerCounterSystem)101 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)84, CounterType = (PlayerCounterSystem)102 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)85, CounterType = (PlayerCounterSystem)103 },
                    new CounterTypeCombination { CommonType = (CommonQuestCounters.Types.Type)86, CounterType = (PlayerCounterSystem)104 },
                },
            });
            if (connection.Account is not null && !LoginSyncs.Defer(connection))
                connection.SendAutoEncrypted(LoginSyncs.Build(connection.Account.Uid, questProgress, battlepass, eventTasks, cooking, connection.GameClockSeconds(), darkovSeason, gunExamine));
        }
    }

    /// <summary>
    /// The counter syncs that follow SC_QuestCount at login (dozens of messages, ~1 s to build and send on a full account) held the next requests
    /// back; the client builds the lobby while it waits and, when SC_BackgroundInfo came late, the lobby showed no doll (A-294). On the first
    /// SC_QuestCount of a connection they wait and go right after SC_BackgroundInfo (built there: the services live only for one request);
    /// a later CS_QuestCount sends them at once.
    /// </summary>
    internal static class LoginSyncs
    {
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Connection, object> Seen = new();
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Connection, object> Pending = new();

        public static Google.Protobuf.IMessage[] Build(uint uid, IDailyQuestProgressService questProgress, IBattlepassService battlepass, IEventTaskService eventTasks,
            ILobbyCookingService cooking, long now, Services.Darkov.IDarkovSeasonService? darkovSeason = null, IControlRoomExamineService? gunExamine = null)
        {
            IEnumerable<Google.Protobuf.IMessage> all = questProgress.CounterSyncs(uid)
                .Concat(battlepass.CounterSyncs(uid))
                .Concat(eventTasks.CounterSyncs(uid));
            if (darkovSeason is not null)
                all = all.Concat(darkovSeason.CounterSyncs(uid));
            if (gunExamine is not null)
                all = all.Concat(gunExamine.CounterSyncs(uid));
            return all.Concat(cooking.CafeSyncs(uid, now)).ToArray();
        }

        /// <summary>True when this is the first request of the connection: the syncs then wait for <see cref="TakePending"/>.</summary>
        public static bool Defer(Connection connection)
        {
            lock (Pending)
            {
                if (!Seen.TryAdd(connection, new object()))
                    return false;
                Pending.AddOrUpdate(connection, new object());
                return true;
            }
        }

        public static bool TakePending(Connection connection)
        {
            lock (Pending)
            {
                // a CS_QuestCount that comes after SC_BackgroundInfo must not wait for it
                Seen.TryAdd(connection, new object());
                return Pending.Remove(connection);
            }
        }
    }
}
