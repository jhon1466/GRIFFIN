using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.GameServer.Extensions;
using Griffin.Common.Table;
using Griffin.GameServer.Services;
using Serilog;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// Table-backed daily quest and point-reward claims. Claims require persisted daily progress and use table-defined
    /// rewards; supported actions update progress through IDailyQuestProgressService.
    /// Claims are persisted per account and China-local calendar day to prevent repeat grants.
    /// </summary>
    public sealed class CommonQuestHandler(
        ITableService tableService,
        IAccountStateService accountState,
        IDailyQuestProgressService questProgress,
        IRewardService rewardService,
        IAchievementService achievements,
        ISimCombatWeekService week,
        ILobbyMiniGameService miniGames,
        IResourceService resourceService,
        IBattlepassService battlepass,
        IActivityLotteryService lottery,
        IEventTaskService eventTasks,
        IBeginnerLevelService beginnerLevel,
        ICommanderLevelService commanderLevel,
        INewbeeQuestService newbee,
        IGuideQuestService guideQuests,
        IGuildService guilds,
        INrtPvpService nrtPvp,
        ILobbyCookingService cooking,
        IItemService itemService, TreasureHandler treasure, Services.Darkov.IDarkovSeasonService? darkovSeason = null, IControlRoomExamineService? gunExamine = null) : CommonQuestHandlerBase
    {
        /// <summary>The daily activity points (DailyQuestData rewards 8000:20/8000:10): the client fills the chest bar from this balance.</summary>
        internal const uint DailyPointsItem = 8000;
        private const string StateKey = "quest.daily.claims";

        public override void HandleCommonQuestTakeReward(CS_CommonQuestTakeReward request, Connection connection)
        {
            if (connection.Account is null)
                return;

            // every claim shows the client's "obtained" window and pushes the new counts live (A-206)
            using RewardDrops drops = RewardDrops.Begin();

            if (request.Type is CommonQuestCounters.Types.Type.LobbyBedRoom or CommonQuestCounters.Types.Type.AchievementChallenge)
            {
                List<IMessage> updates = [];
                var ids = request.Type == CommonQuestCounters.Types.Type.AchievementChallenge
                    ? cooking.ClaimCafeChallenges(connection.Account.Uid, request.QuestId, updates)
                    : cooking.ClaimCafeTasks(connection.Account.Uid, connection.GameClockSeconds(), request.QuestId, updates);
                if (ids.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                    return;
                }
                drops.Finish(updates);
                updates.Add(new SC_CommonQuestTakeReward { Type = request.Type, QuestId = { ids } });
                connection.SendAutoEncrypted(OfficialOrder(updates, request.Type));
                return;
            }

            if (request.Type == CommonQuestCounters.Types.Type.Treasure)
            {
                treasure.ClaimMissions(request, connection, connection.Account.Uid);
                return;
            }

            if (request.Type == CommonQuestCounters.Types.Type.Achievement)
            {
                // Achievements known to the server (commander level, stage cleared): the reward of the complete ones is taken here.
                List<IMessage> achievementMessages = [];
                List<uint> taken = achievements.Claim(connection.Account.Uid, request.QuestId, achievementMessages);
                if (taken.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                    return;
                }

                drops.Finish(achievementMessages);
                achievementMessages.Add(new SC_CommonQuestTakeReward { Type = request.Type, QuestId = { taken } });
                connection.SendAutoEncrypted(OfficialOrder(achievementMessages, request.Type));
                return;
            }

            if (request.Type == CommonQuestCounters.Types.Type.Guide)
            {
                // "Evaluation objectives" (GuideQuestService)
                List<IMessage> guideMessages = [];
                List<uint> takenGuide = guideQuests.Claim(connection.Account.Uid, request.QuestId, guideMessages);
                if (takenGuide.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                    return;
                }

                drops.Finish(guideMessages);
                guideMessages.Add(new SC_CommonQuestTakeReward { Type = request.Type, QuestId = { takenGuide } });
                guideMessages.Add(new SC_CommonQuestCountUpdate { Counters = guideQuests.Counters(connection.Account.Uid) });
                connection.SendAutoEncrypted(OfficialOrder(guideMessages, request.Type));
                return;
            }

            if (request.Type == CommonQuestCounters.Types.Type.Newbee)
            {
                // "Legal coordination" tasks: 20 points each (NewbeeQuestService)
                long now = connection.GameClockSeconds();
                List<IMessage> newbeeMessages = [];
                List<uint> takenNewbee = newbee.Claim(connection.Account.Uid, request.QuestId, now, newbeeMessages);
                if (takenNewbee.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                    return;
                }

                drops.Finish(newbeeMessages);
                newbeeMessages.Add(new SC_CommonQuestTakeReward { Type = request.Type, QuestId = { takenNewbee } });
                newbeeMessages.Add(new SC_CommonQuestCountUpdate { Counters = newbee.Counters(connection.Account.Uid, now) });
                connection.SendAutoEncrypted(OfficialOrder(newbeeMessages, request.Type));
                return;
            }

            if (request.Type == CommonQuestCounters.Types.Type.BeginnerLevel)
            {
                // "Regular records" of the Beginner tab: commander-level rewards (EventRankData), each paid once
                uint level = commanderLevel.Level(connection.Account.Uid);
                List<IMessage> levelMessages = [];
                List<uint> takenLevel = beginnerLevel.Claim(connection.Account.Uid, level, request.QuestId, levelMessages);
                if (takenLevel.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                    return;
                }

                drops.Finish(levelMessages);
                levelMessages.Add(new SC_CommonQuestTakeReward { Type = request.Type, QuestId = { takenLevel } });
                levelMessages.Add(new SC_CommonQuestCountUpdate { Counters = beginnerLevel.Counters(connection.Account.Uid, level) });
                connection.SendAutoEncrypted(OfficialOrder(levelMessages, request.Type));
                return;
            }

            if (request.Type == CommonQuestCounters.Types.Type.LobbyMiniGame)
            {
                // the achievements of the Game Center (A-166): the reward of each complete one is item 1610000, paid once
                List<IMessage> gameMessages = [];
                List<uint> takenGame = miniGames.Claim(connection.Account.Uid, request.QuestId, gameMessages);
                if (takenGame.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                    return;
                }

                drops.Finish(gameMessages);
                gameMessages.Add(new SC_CommonQuestTakeReward { Type = request.Type, QuestId = { takenGame } });
                // the client only marks the taken ids in its phase-reward map: the counters follow so its reward map says "taken" too (otherwise the red dot of the button stays lit)
                gameMessages.Add(new SC_CommonQuestCountUpdate { Counters = miniGames.Counters(connection.Account.Uid) });
                connection.SendAutoEncrypted(OfficialOrder(gameMessages, request.Type));
                return;
            }

            if (request.Type == CommonQuestCounters.Types.Type.WeeklyChallenge)
            {
                // the mission objectives of 要塞伯爵 (A-136): complete ones are paid once
                List<IMessage> weekMessages = [];
                List<uint> takenWeek = week.ClaimQuests(connection.Account.Uid, request.QuestId, weekMessages);
                if (takenWeek.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                    return;
                }

                drops.Finish(weekMessages);
                weekMessages.Add(new SC_CommonQuestTakeReward { Type = request.Type, QuestId = { takenWeek } });
                connection.SendAutoEncrypted(OfficialOrder(weekMessages, request.Type));
                return;
            }

            if (eventTasks.IsTaskType(request.Type))
            {
                // the free skin / ruby shop event tasks: finished ones pay their table reward once
                List<IMessage> eventMessages = [];
                List<uint> takenEvent = eventTasks.Claim(connection.Account.Uid, request.Type, request.QuestId, eventMessages);
                if (takenEvent.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                    return;
                }

                drops.Finish(eventMessages);
                eventMessages.Add(new SC_CommonQuestTakeReward { Type = request.Type, QuestId = { takenEvent } });
                connection.SendAutoEncrypted(OfficialOrder(eventMessages, request.Type));
                return;
            }

            if (request.Type == CommonQuestCounters.Types.Type.DarkovSeason && darkovSeason is not null)
            {
                // Darkov season tasks (荒途札记 56 EsSeasonTaskData tasks -> 9415 见闻 + main rewards, verified Capture #11 seq=430/8098/15550/15586)
                List<IMessage> dkMessages = [];
                List<uint> takenDk = darkovSeason.ClaimSeasonTasks(connection.Account.Uid, request.QuestId, dkMessages, out var extraRaw);
                if (takenDk.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                    return;
                }

                drops.Finish(dkMessages);
                dkMessages.Add(new SC_CommonQuestTakeReward { Type = request.Type, QuestId = { takenDk } });
                dkMessages.Add(new SC_CommonQuestCountUpdate { Counters = darkovSeason.Counters(connection.Account.Uid) });
                IMessage[] ordered = ClaimBatch.Order(dkMessages, (FMMNODBGEJC)521, m => m is SC_CommonQuestTakeReward or SC_CommonQuestCountUpdate);
                if (extraRaw.Count > 0)
                {
                    var rawFirst = new List<(ushort, byte[])>();
                    var rest = new List<IMessage>();
                    foreach (IMessage m in ordered)
                    {
                        if (m is SC_DropCollect)
                            rawFirst.Add(((ushort)MsgId.MsgScDropCollect, m.ToByteArray()));
                        else
                            rest.Add(m);
                    }
                    rawFirst.AddRange(extraRaw);
                    connection.SendRawPacketsWith(rawFirst, rest.ToArray());
                }
                else
                    connection.SendAutoEncrypted(ordered);
                return;
            }

            if (request.Type == CommonQuestCounters.Types.Type.GunExamine && gunExamine is not null)
            {
                // Control Room doll assessment tasks (调度考核, Type 39 -> CounterSystem 49)
                List<IMessage> examineMessages = [];
                List<uint> takenExamine = gunExamine.ClaimTasks(connection.Account.Uid, request.QuestId, examineMessages, out HNINDAOJCKP examineError);
                if (takenExamine.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, examineError);
                    return;
                }

                drops.Finish(examineMessages);
                examineMessages.Add(new SC_CommonQuestTakeReward { Type = request.Type, QuestId = { takenExamine } });
                examineMessages.Add(new SC_CommonQuestCountUpdate { Counters = gunExamine.Counters(connection.Account.Uid) });
                connection.SendAutoEncrypted(ClaimBatch.Order(examineMessages, FMMNODBGEJC.ControlRoomGunExamineReward,
                    m => m is SC_CommonQuestTakeReward or SC_CommonQuestCountUpdate));
                return;
            }

            if (battlepass.IsTaskType(request.Type))
            {
                // the battle pass tasks (A-207): finished ones are paid once per period
                List<IMessage> bpMessages = [];
                List<uint> takenBp = battlepass.ClaimTasks(connection.Account.Uid, request.Type, request.QuestId, bpMessages);
                if (takenBp.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                    return;
                }

                drops.Finish(bpMessages);
                bpMessages.Add(new SC_CommonQuestTakeReward { Type = request.Type, QuestId = { takenBp } });
                connection.SendAutoEncrypted(OfficialOrder(bpMessages, request.Type));
                return;
            }

            if (request.Type != CommonQuestCounters.Types.Type.Daily)
            {
                Log.Warning("Daily quest reward handler received unsupported quest type {Type} for account {Uid}.",
                    request.Type, connection.Account.Uid);
                // The other quest types (weekly challenge, achievements...) have no progress on this server: nothing is complete, and the client gets its own refusal instead of silence.
                connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                return;
            }

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                DailyQuestClaimState state = GetState(uid);
                HashSet<uint> knownIds = tableService.GetTable<DailyQuestData>().Select(q => q.Id).ToHashSet();
                List<uint> accepted = request.QuestId
                    .Where(id => knownIds.Contains(id)
                        && !state.ClaimedQuests.Contains(id)
                        && questProgress.IsComplete(uid, id))
                    .Distinct()
                    .ToList();
                List<IMessage> messages = [];
                List<uint> granted = [];

                foreach (uint questId in accepted)
                {
                    DailyQuestData quest = tableService.GetTable<DailyQuestData>().First(q => q.Id == questId);
                    int before = messages.Count;
                    foreach ((uint itemId, uint count) in quest.RewardList)
                    {
                        if (count == 0 || count > int.MaxValue)
                            continue;
                        rewardService.Grant(uid, itemId, (int)count, messages);
                    }

                    // RewardService sends a delta for every table-backed resource/item/character/weapon it accepts.
                    // Never mark the quest claimed if none of its configured rewards was recognized.
                    if (messages.Count > before || quest.RewardList.Count == 0)
                        granted.Add(questId);
                }

                foreach (uint id in granted)
                    state.ClaimedQuests.Add(id);
                SaveState(uid, state);
                drops.Finish(messages);
                messages.Add(new SC_CommonQuestTakeReward
                {
                    Type = request.Type,
                    QuestId = { granted },
                });
                connection.SendAutoEncrypted(OfficialOrder(messages, request.Type));

                // R-101: like the official counters, claiming daily quests counts for class 1002 (orders claimed) and 1115 (daily points
                // gained), link 7001, which the battle pass daily and season tasks ask for; sent after the reply
                if (granted.Count > 0)
                {
                    questProgress.AddCondition(uid, conditionClass: 1002, link: "7001", amount: (uint)granted.Count);
                    uint points = (uint)granted.Sum(id => tableService.GetTable<DailyQuestData>().First(q => q.Id == id).RewardList
                        .Where(r => r.Key == DailyPointsItem).Sum(r => (long)r.Value));
                    if (points > 0)
                        questProgress.AddCondition(uid, conditionClass: 1115, link: "7001", amount: points);
                }
            }
        }

        /// <summary>
        /// The order and drop source of the official claim of a quest (capture 2026-12-19): the "obtained" window (SC_DropCollect, its drops with
        /// the source of the quest: daily 127, battle pass 124, achievement 126) and the progress pushes, then the claim answer, then the item
        /// and resource updates. Griffin sent the updates first and no source, and the daily and pass claims showed no reward window (R-115).
        /// </summary>
        internal static IMessage[] OfficialOrder(List<IMessage> messages, CommonQuestCounters.Types.Type type)
        {
            FMMNODBGEJC source = type switch
            {
                CommonQuestCounters.Types.Type.Daily => FMMNODBGEJC.DailyQuestReward,
                CommonQuestCounters.Types.Type.BattlepassDaily or CommonQuestCounters.Types.Type.BattlepassWeekly
                    or CommonQuestCounters.Types.Type.BattlepassSeason => FMMNODBGEJC.BattlepassQuest,
                CommonQuestCounters.Types.Type.Achievement => FMMNODBGEJC.AchievementQuestReward,
                CommonQuestCounters.Types.Type.AchievementChallenge => FMMNODBGEJC.AchievementChallengeQuestReward,
                CommonQuestCounters.Types.Type.GunExamine => FMMNODBGEJC.ControlRoomGunExamineReward,
                _ => FMMNODBGEJC.NoneNull,
            };
            return ClaimBatch.Order(messages, source, m => m is SC_CommonQuestTakeReward or SC_CommonQuestTakePhaseReward);
        }

        public override void HandleCommonQuestTakePhaseReward(CS_CommonQuestTakePhaseReward request, Connection connection)
        {
            if (connection.Account is null)
                return;

            using RewardDrops drops = RewardDrops.Begin();
            if (request.Type == CommonQuestCounters.Types.Type.DarkovSeason && darkovSeason is not null)
            {
                // Darkov season stage milestones (EsSeasonTaskStageData 101..106)
                List<IMessage> stageMessages = [];
                List<uint> takenStages = darkovSeason.ClaimSeasonStages(connection.Account.Uid, request.PhaseId, stageMessages);
                if (takenStages.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakePhaseReward, HNINDAOJCKP.QuestPhaseCondNotMatch);
                    return;
                }

                drops.Finish(stageMessages);
                stageMessages.Add(new SC_CommonQuestTakePhaseReward { Type = request.Type, PhaseId = { takenStages } });
                stageMessages.Add(new SC_CommonQuestCountUpdate { Counters = darkovSeason.Counters(connection.Account.Uid) });
                connection.SendAutoEncrypted(ClaimBatch.Order(stageMessages, (FMMNODBGEJC)522, m => m is SC_CommonQuestTakePhaseReward or SC_CommonQuestCountUpdate));
                return;
            }

            if (request.Type == CommonQuestCounters.Types.Type.GunExamine && gunExamine is not null)
            {
                // Control Room doll assessment 3/3 final reward (ControlRoomExamineRewardData)
                List<IMessage> finalMessages = [];
                List<uint> takenFinals = gunExamine.ClaimFinalRewards(connection.Account.Uid, request.PhaseId, finalMessages, out HNINDAOJCKP finalError);
                if (takenFinals.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakePhaseReward, finalError);
                    return;
                }

                CommonQuestCounters fresh = gunExamine.Counters(connection.Account.Uid);
                drops.Finish(finalMessages);
                finalMessages.Add(new SC_CommonQuestTakePhaseReward { Type = request.Type, PhaseId = { takenFinals } });
                // SC_CountSection merges PhaseRewards in the client (see ActivityHandler.HandleActivityLotteryInfo)
                finalMessages.Add(new SC_CountSection { Counters = { fresh } });
                finalMessages.Add(new SC_CommonQuestCountUpdate { Counters = fresh });
                connection.SendAutoEncrypted(ClaimBatch.Order(finalMessages, FMMNODBGEJC.ControlRoomGunExamineFinalReward,
                    m => m is SC_CommonQuestTakePhaseReward or SC_CountSection or SC_CommonQuestCountUpdate));
                return;
            }

            if (request.Type == CommonQuestCounters.Types.Type.Guide)
            {
                using RewardDrops guideDrops = RewardDrops.Begin();
                List<IMessage> phaseMessages = [];
                List<uint> phases = guideQuests.ClaimPhase(connection.Account.Uid, request.PhaseId, phaseMessages);
                if (phases.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakePhaseReward, HNINDAOJCKP.QuestPhaseCondNotMatch);
                    return;
                }

                guideDrops.Finish(phaseMessages);
                phaseMessages.Add(new SC_CommonQuestTakePhaseReward { Type = request.Type, PhaseId = { phases } });
                phaseMessages.Add(new SC_CommonQuestCountUpdate { Counters = guideQuests.Counters(connection.Account.Uid) });
                connection.SendAutoEncrypted(OfficialOrder(phaseMessages, request.Type));
                return;
            }

            if (request.Type == CommonQuestCounters.Types.Type.Lottery)
            {
                // the tickets of the lottery activity (ActivityLotteryService): no item reward, the reply marks them taken
                List<uint> tickets = lottery.ClaimPhases(connection.Account.Uid, request.PhaseId);
                if (tickets.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakePhaseReward, HNINDAOJCKP.ActivityLotteryPhaseScoreNotEnough);
                    return;
                }
                connection.SendAutoEncrypted(new SC_CommonQuestTakePhaseReward { Type = request.Type, PhaseId = { tickets } });
                return;
            }
            if (request.Type == CommonQuestCounters.Types.Type.PvpDailyPoints)
            {
                List<(uint Item, int Count)> pvpRewards = [];
                List<uint> pvpTaken = nrtPvp.ClaimDaily(connection.Account.Uid, request.PhaseId, pvpRewards);
                if (pvpTaken.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakePhaseReward, HNINDAOJCKP.QuestPhaseCondNotMatch);
                    return;
                }
                List<IMessage> pvpMessages = [new SC_CommonQuestTakePhaseReward { Type = request.Type, PhaseId = { pvpTaken } }];
                using (RewardDrops pvpDrops = RewardDrops.Begin())
                {
                    foreach ((uint item, int count) in pvpRewards)
                        rewardService.Grant(connection.Account.Uid, item, count, pvpMessages);
                    pvpDrops.Finish(pvpMessages);
                }
                connection.SendAutoEncrypted(OfficialOrder(pvpMessages, request.Type));
                return;
            }
            if (request.Type != CommonQuestCounters.Types.Type.Daily)
            {
                Log.Warning("Daily quest phase handler received unsupported quest type {Type} for account {Uid}.",
                    request.Type, connection.Account.Uid);
                connection.Refuse(MsgId.MsgCsCommonQuestTakePhaseReward, HNINDAOJCKP.QuestPhaseCondNotMatch);
                return;
            }

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                DailyQuestClaimState state = GetState(uid);
                Dictionary<uint, uint> configuredPhases = tableService.GetTable<DailyRewardGroupData>()
                    .Where(group => group.Id == 1)
                    .SelectMany(group => group.RewardList)
                    .Select(id => tableService.GetTable<DailyRewardData>().FirstOrDefault(row => row.Id == id))
                    .Where(row => row is not null)
                    .ToDictionary(row => row!.Id, row => row!.Value);
                uint dailyPoints = Math.Max(questProgress.GetPoints(uid), (uint)Math.Max(0, itemService.GetBalance(uid, DailyPointsItem)));
                List<uint> accepted = request.PhaseId
                    .Where(id => configuredPhases.TryGetValue(id, out uint threshold)
                        && dailyPoints >= threshold
                        && !state.ClaimedPhases.Contains(id))
                    .Distinct()
                    .ToList();
                List<IMessage> messages = [];
                List<uint> granted = [];

                foreach (uint phaseId in accepted)
                {
                    DailyRewardData? reward = tableService.GetTable<DailyRewardData>().FirstOrDefault(r => r.Id == phaseId);
                    if (reward is null || reward.RewardList.Count == 0)
                        continue;

                    int before = messages.Count;
                    foreach ((uint itemId, uint amount) in reward.RewardList)
                    {
                        if (amount == 0 || amount > int.MaxValue)
                            continue;
                        rewardService.Grant(uid, itemId, (int)amount, messages);
                    }

                    if (messages.Count > before)
                        granted.Add(phaseId);
                }

                foreach (uint id in granted)
                    state.ClaimedPhases.Add(id);
                SaveState(uid, state);
                // the last chest of the daily tasks (要务) done: the member's guild gets its task supply (GuildSupplyCData 802xxx, R-79)
                if (configuredPhases.Count > 0 && granted.Contains(configuredPhases.MaxBy(p => p.Value).Key))
                    guilds.TaskSupply(uid);
                drops.Finish(messages);
                messages.Add(new SC_CommonQuestTakePhaseReward
                {
                    Type = request.Type,
                    PhaseId = { granted },
                });
                connection.SendAutoEncrypted(OfficialOrder(messages, request.Type));
            }
        }

        internal DailyQuestClaimState GetState(uint uid)
        {
            DailyQuestClaimState? state = accountState.Get<DailyQuestClaimState>(uid, StateKey);
            string today = ChinaDateKey();
            if (state is null || !string.Equals(state.Day, today, StringComparison.Ordinal))
                state = new DailyQuestClaimState { Day = today };
            return state;
        }

        internal void SaveState(uint uid, DailyQuestClaimState state) => accountState.Set(uid, StateKey, state);

        internal static string ChinaDateKey() => GameDay.Key();
    }

    public sealed class DailyQuestClaimState
    {
        public string Day { get; set; } = string.Empty;
        public HashSet<uint> ClaimedQuests { get; set; } = [];
        public HashSet<uint> ClaimedPhases { get; set; } = [];
    }
}
