using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.Common.Table;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;
using Serilog;

namespace Griffin.GameServer.Handlers
{
    // Requests that used to end in "function locked" (-10018). Each one now answers with its real contract; where the game
    // rules or the data that would give a reward are not known, the answer confirms the request and grants nothing (no invented rewards).

    /// <summary>AFK assistant: ends the session; the server keeps no AFK run, so the reply carries no results.</summary>
    public sealed class AfkAssistantHandler(ITableService tableService) : AfkAssistantHandlerBase
    {
        /// <summary>
        /// The AFK assistant panel (lobby button). With an empty reply the client had no display order and sorted the 14 entries itself
        /// (NDOCGLEDLKM.HABPLBJACCF); its comparer threw and the panel never opened (the client froze). The reply now carries one entry
        /// per AfkAssistantData row (id = system) and the order (field 6) from the table's sort column, so the client uses it as given.
        /// </summary>
        public override void HandleAfkAssistantInfo(CS_AfkAssistantInfo request, Connection connection)
        {
            LBMHFNEHFCP data = new();
            foreach (AfkAssistantData row in tableService.GetTable<AfkAssistantData>().OrderBy(r => r.Sort).ThenBy(r => r.Id))
            {
                // type 0 = not configured: a non-zero type makes the panel divide by the system's stamina cost, which is 0 for PvP/guild entries.
                data.Data[row.Id] = new ABAHIONHKPP();
                data.LEKFONGLCIJ.Add(row.Id);
            }

            connection.Send(new SC_AfkAssistantInfo { Data = data });
        }

        public override void HandleAfkAssistantEnd(CS_AfkAssistantEnd request, Connection connection) =>
            connection.Send(new SC_AfkAssistantEnd());
    }

    /// <summary>
    /// Server-side battle channel (login and loading of a battle room). Campaign and practice battles run in the client, so there is no room:
    /// login and loading are confirmed and the in-battle messages that have no reply are accepted.
    /// </summary>
    public sealed class BattleHandler : BattleHandlerBase
    {
        public override void HandleBattleLogin(CS_BattleLogin request, Connection connection) => connection.Send(new SC_BattleLogin());

        public override void HandleBattleLoading(CS_BattleLoading request, Connection connection) => connection.Send(new SC_BattleLoading());

        public override void HandleBattleDeploymentModification(CS_BattleDeploymentModification request, Connection connection) { }

        public override void HandleBattlePlayerAction(CS_BattlePlayerAction request, Connection connection) { }

        public override void HandleBattlePlayerReadyForAction(CS_BattlePlayerReadyForAction request, Connection connection) { }
    }

    /// <summary>Client keepalive heartbeats carry no server-side reply; accept cleanly without logging warnings or touching Postgres.</summary>
    public sealed class HeartBeatHandler : HeartBeatHandlerBase
    {
        public override void HandleHeartBeat(CS_HeartBeat request, Connection connection) { }

        public override void HandleBattleHeartBeat(CS_BattleHeartBeat request, Connection connection) { }
    }

    /// <summary>
    /// Hero (hard) mode of a chapter. The client keeps it in <c>Chapter</c> field 7 and rebuilds every chapter from <c>SC_Chapters</c>, so a choice
    /// that was only echoed was lost at the next chapter list: "continue" after a heroic stage opened the next one in normal mode (A-283).
    /// The chapters in heroic mode are kept per account and sent back in SC_Chapters.
    /// </summary>
    public sealed class HeroModeHandler(IAccountStateService accountState) : HeroModeHandlerBase
    {
        public const string StateKey = "chapter.heromode";

        public override void HandleChapterHeroMode(CS_ChapterHeroMode request, Connection connection)
        {
            if (connection.Account is { } account)
            {
                lock (AccountLock.For(account.Uid))
                {
                    HashSet<uint> heroic = accountState.Get<HashSet<uint>>(account.Uid, StateKey) ?? [];
                    bool changed = request.COFDFFJMNMA ? heroic.Add(request.ChapterId) : heroic.Remove(request.ChapterId);
                    if (changed)
                        accountState.Set(account.Uid, StateKey, heroic);
                }
            }

            connection.Send(new SC_ChapterHeroMode { ChapterId = { request.ChapterId }, COFDFFJMNMA = request.COFDFFJMNMA });
        }
    }

    /// <summary>Treasure (collection pass) level-up: reports the stored level and experience (the pass levels itself from its experience).</summary>
    public sealed class LvUpHandler(IAccountStateService accountState) : LvUpHandlerBase
    {
        public override void HandleTreasureLvUp(CS_TreasureLvUp request, Connection connection)
        {
            TreasurePassState state = connection.Account is null ? new TreasurePassState()
                : accountState.Get<TreasurePassState>(connection.Account.Uid, "treasure.pass.60015") ?? new TreasurePassState();
            connection.Send(new SC_TreasureLvUp { Level = state.Level, Exp = state.Exp });
        }
    }

    /// <summary>
    /// Claim completed dailies, daily point rewards and supported bedroom drink milestones.
    /// </summary>
    public sealed class MultiQuestTypeHandler(
        ITableService tableService,
        IAccountStateService accountState,
        IDailyQuestProgressService questProgress,
        IRewardService rewardService,
        ILobbyCookingService cooking,
        IControlRoomExamineService? gunExamine = null) : MultiQuestTypeHandlerBase
    {
        public override void HandleMultiQuestTypeTakeReward(CS_MultiQuestTypeTakeReward request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            List<IMessage> messages = [];
            if (request.Types_.Contains(CommonQuestCounters.Types.Type.Daily))
            {
                lock (AccountLock.For(uid))
                {
                    DailyQuestClaimState state = accountState.Get<DailyQuestClaimState>(uid, "quest.daily.claims") ?? new DailyQuestClaimState();
                    if (state.Day != CommonQuestHandler.ChinaDateKey())
                        state = new DailyQuestClaimState { Day = CommonQuestHandler.ChinaDateKey() };

                    foreach (DailyQuestData quest in tableService.GetTable<DailyQuestData>())
                    {
                        if (state.ClaimedQuests.Contains(quest.Id) || !questProgress.IsComplete(uid, quest.Id))
                            continue;
                        int before = messages.Count;
                        foreach ((uint item, uint count) in quest.RewardList)
                            if (count > 0 && count <= int.MaxValue)
                                rewardService.Grant(uid, item, (int)count, messages);
                        if (messages.Count > before || quest.RewardList.Count == 0)
                            state.ClaimedQuests.Add(quest.Id);
                    }

                    uint points = questProgress.GetPoints(uid);
                    foreach (uint phaseId in tableService.GetTable<DailyRewardGroupData>().Where(g => g.Id == 1).SelectMany(g => g.RewardList))
                    {
                        DailyRewardData? phase = tableService.GetTable<DailyRewardData>().FirstOrDefault(r => r.Id == phaseId);
                        if (phase is null || state.ClaimedPhases.Contains(phaseId) || points < phase.Value)
                            continue;
                        int before = messages.Count;
                        foreach ((uint item, uint count) in phase.RewardList)
                            if (count > 0 && count <= int.MaxValue)
                                rewardService.Grant(uid, item, (int)count, messages);
                        if (messages.Count > before)
                            state.ClaimedPhases.Add(phaseId);
                    }

                    accountState.Set(uid, "quest.daily.claims", state);
                }
            }

            if (request.Types_.Contains(CommonQuestCounters.Types.Type.LobbyBedRoom))
            {
                using var drops = RewardDrops.Begin();
                cooking.ClaimCafeTasks(uid, connection.GameClockSeconds(), null, messages);
                drops.Finish(messages);
            }

            if (request.Types_.Contains(CommonQuestCounters.Types.Type.AchievementChallenge))
            {
                // Keep the challenge drop source separate from other types claimed in the same request.
                List<IMessage> topics = [];
                using var drops = RewardDrops.Begin();
                cooking.ClaimCafeChallenges(uid, null, topics);
                drops.Finish(topics);
                messages.AddRange(CommonQuestHandler.OfficialOrder(topics, CommonQuestCounters.Types.Type.AchievementChallenge));
            }

            if (request.Types_.Contains(CommonQuestCounters.Types.Type.GunExamine) && gunExamine is not null)
            {
                List<IMessage> examineMsgs = [];
                using var drops = RewardDrops.Begin();
                (List<uint> tasks, List<uint> finals) = gunExamine.ClaimAll(uid, examineMsgs);
                drops.Finish(examineMsgs);
                if (tasks.Count > 0 || finals.Count > 0)
                {
                    CommonQuestCounters fresh = gunExamine.Counters(uid);
                    examineMsgs.Add(new SC_CountSection { Counters = { fresh } });
                    examineMsgs.Add(new SC_CommonQuestCountUpdate { Counters = fresh });
                    messages.AddRange(ClaimBatch.Order(examineMsgs, FMMNODBGEJC.ControlRoomGunExamineReward,
                        m => m is SC_CountSection or SC_CommonQuestCountUpdate));
                }
            }

            messages.Add(new SC_MultiQuestTypeTakeReward { Types_ = { request.Types_ } });
            connection.SendAutoEncrypted(messages.ToArray());
        }
    }

    /// <summary>"Legal coordination" (69998, <see cref="NewbeeQuestService"/>): the chests of the points and the main reward once every task is taken.</summary>
    public sealed class NewbeeHandler(INewbeeQuestService newbee) : NewbeeHandlerBase
    {
        public override void HandleNewbeeTakeFirstRewardV2(CS_NewbeeTakeFirstRewardV2 request, Connection connection)
        {
            if (connection.Account is null)
                return;
            using RewardDrops drops = RewardDrops.Begin();
            List<IMessage> messages = [];
            if (!newbee.TakeMain(connection.Account.Uid, connection.GameClockSeconds(), messages))
            {
                connection.Refuse(MsgId.MsgCsNewbeeTakeFirstRewardV2, HNINDAOJCKP.QuestCondNotMatch);
                return;
            }

            drops.Finish(messages);
            messages.Add(new SC_NewbeeTakeFirstRewardV2 { ONMNEMDCEIJ = request.ONMNEMDCEIJ });
            connection.SendAutoEncrypted(messages.ToArray());
        }

        public override void HandleNewbeeTakeStepRewardV2(CS_NewbeeTakeStepRewardV2 request, Connection connection)
        {
            if (connection.Account is null)
                return;
            using RewardDrops drops = RewardDrops.Begin();
            List<IMessage> messages = [];
            if (!newbee.TakeStep(connection.Account.Uid, request.RewardId, messages))
            {
                connection.Refuse(MsgId.MsgCsNewbeeTakeStepRewardV2, HNINDAOJCKP.QuestPhaseCondNotMatch);
                return;
            }

            drops.Finish(messages);
            messages.Add(new SC_NewbeeTakeStepRewardV2 { ONMNEMDCEIJ = request.ONMNEMDCEIJ, RewardId = request.RewardId });
            connection.SendAutoEncrypted(messages.ToArray());
        }
    }

    /// <summary>
    /// Sweep ("Raid"): repeats a stage already passed without fighting. Costs the stage cost (<c>StageData</c> col 8/9, energy item 101 or an
    /// item) times the repetitions and pays <c>raid_times</c> x the normal drops of a victory (the same table drops, experience items and
    /// coin as <see cref="StageResultHandler"/>). ASSUMPTIONS: any passed stage can be swept (the official game asks for all stars), 1..10
    /// repetitions per request; first-clear rewards are never paid.
    /// </summary>
    public sealed class RaidHandler(
        ITableService tableService,
        IAccountStateService accountState,
        IRewardService rewardService,
        IItemUseService itemUse,
        IStaminaService staminaService,
        ILobbyCookingService cooking) : RaidHandlerBase
    {
        /// <summary>The real client asked for 24 sweeps of the weapon-experience stage in one go (log 2026-10-16), so the old cap of 10 refused a legitimate request; energy is the limit.</summary>
        private const uint MaxRaidTimes = 100;

        public override void HandleRaid(CS_Raid request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            StageData? stage = tableService.GetTable<StageData>().FirstOrDefault(s => s.Id == request.StcStageId);
            var records = accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? [];
            bool passed = (records.TryGetValue(request.StcStageId.ToString(), out StageRecord? record) && record.FirstPassTime > 0)
                || StageHandler.ClearedStages.Any(s => s.StageId == request.StcStageId);
            if (stage is null || !passed || request.RaidTimes is < 1 or > MaxRaidTimes)
            {
                connection.Refuse(MsgId.MsgCsRaid, HNINDAOJCKP.ClientInputInvalid);
                return;
            }

            List<IMessage> messages = [];
            uint costItem = TableFields.U(stage, 8);
            ulong cost = (ulong)TableFields.U(stage, 9) * request.RaidTimes;
            if (costItem != 0 && cost != 0)
            {
                if (cost > int.MaxValue)
                {
                    connection.Refuse(MsgId.MsgCsRaid, HNINDAOJCKP.ItemNotEnough);
                    return;
                }

                if (costItem == 101)
                {
                    if (!staminaService.TrySpend(uid, (int)cost, StaminaService.StartingValue, connection.GameClockSeconds(), out StaminaBalance balance))
                    {
                        connection.Refuse(MsgId.MsgCsRaid, HNINDAOJCKP.StaminaNotEnough);
                        return;
                    }

                    connection.SendRawPacket((ushort)MsgId.MsgScStaminaTypeResourceUpdate, StaminaService.BuildUpdatePayload(101, balance));
                }
                else if (!itemUse.Spend(uid, new Dictionary<uint, int> { [costItem] = (int)cost }, messages))
                {
                    connection.Refuse(MsgId.MsgCsRaid, HNINDAOJCKP.ItemNotEnough);
                    return;
                }
            }

            // weapon-part stages with a wished effect: their parts are effect carriers with that effect (A-229)
            uint wished = ModWish.EffectOfSuit(tableService, ModWish.SuitFor(tableService, accountState.Get<ModWish.State>(uid, ModWish.Key), stage.Id));
            Dictionary<uint, int> totals = [];
            for (uint i = 0; i < request.RaidTimes; i++)
            {
                foreach (uint package in stage.NormalDropList)
                    foreach ((uint rolled, int count) in itemUse.RollPackage(package))
                    {
                        uint item = ModWish.Substitute(tableService, rolled, wished);
                        totals[item] = totals.GetValueOrDefault(item) + count;
                    }
                // a standardized-sync stage pays the grades of the best value of the account on every sweep (A-149)
                uint bestSync = accountState.Get<Dictionary<string, Dictionary<string, uint>>>(uid, "simcombat.resource") is { } sync
                    && sync.TryGetValue(TableFields.U(stage, 20).ToString(), out Dictionary<string, uint>? syncStages)
                    ? syncStages.GetValueOrDefault(stage.Id.ToString()) : 0;
                foreach (uint package in StageResultHandler.SyncGradePackages(tableService, stage.Id, bestSync))
                    foreach ((uint item, int count) in itemUse.RollPackage(package))
                        totals[item] = totals.GetValueOrDefault(item) + count;
                foreach ((uint item, uint count) in stage.ExpReward)
                    if (count > 0)
                        totals[item] = totals.GetValueOrDefault(item) + (int)count;
                if (stage.Coin > 0)
                    totals[2u] = totals.GetValueOrDefault(2u) + (int)stage.Coin;
            }

            SC_Raid reply = new() { StcStageId = request.StcStageId, RaidTimes = request.RaidTimes, Drops = new StageTotalDrop { Drop = new StageDrop() } };
            StageDrop.Types.DropCache cache = new() { DropType = StageDrop.Types.DropType.DropPackage };
            ModWish.CurrentEffect = wished;
            try
            {
            foreach ((uint item, int count) in totals)
            {
                GrantResult granted = rewardService.Grant(uid, item, count, messages);
                if (granted.ModIds is { Count: > 0 })
                {
                    // every mod is its own instance: the screen looks it up by id to show its effects (A-148)
                    foreach (uint modId in granted.ModIds)
                        cache.Cache.Add(new UserDropCache { ItemId = item, ItemNum = 1, Relate = modId });
                    continue;
                }

                cache.Cache.Add(new UserDropCache { ItemId = item, ItemNum = (uint)count });
            }
            }
            finally
            {
                ModWish.CurrentEffect = 0;
            }

            if (costItem == 101 && cost > 0)
                cache.Cache.AddRange(cooking.GrantCafeDrops(uid, connection.GameClockSeconds(), (uint)cost, messages));
            reply.Drops.Drop.DropCache.Add(cache);
            Log.Information("Raid of stage {Stage} x{Times} for account {Uid}: {Items} item kinds.", request.StcStageId, request.RaidTimes, uid, totals.Count);
            messages.Add(reply);
            connection.SendAutoEncrypted(messages.ToArray());
        }
    }
}
