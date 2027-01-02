using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.GameServer.Services;
using Serilog;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// Resolves the client's submitted result against the account's pending table-backed stage.
    /// The client still simulates combat locally; this does not provide server-authoritative battle validation.
    /// </summary>
    public sealed class StageResultHandler(
        ITableService tableService,
        IAccountStateService accountState,
        IRewardService rewardService,
        ILobbyCookingService cooking,
        IItemUseService itemUse,
        IDailyQuestProgressService questProgress,
        IAchievementService achievements, ILoadingPictureService loadingPictures,
        IGunService gunService,
        ILoveService love,
        IRougeService rouge,
        ISimCombatWeekService week,
        IEndlessTowerService endlessTower,
        IRouge2Service rouge2,
        IEventTaskService eventTasks,
        INewbeeQuestService newbee,
        ISystemUnlockService systemUnlocks,
        IGuildBattleService guildBattle,
        INrtPvpService nrtPvp,
        IGuildWarExploreService guildWarExplore,
        TreasureHandler treasure,
        ILobbyChallengeService battleChallenges,
        IControlRoomExamineService? gunExamine = null) : StageResultHandlerBase
    {
        /// <summary>
        /// Winning the together-battle of an affection event (<c>LoveEventData</c> type 2, levels 5 to 7) completes it: the level rises and the
        /// client is told with <c>SC_LoveLevelUpdate</c> (field 2 = level, field 3 = next pending event). ASSUMPTION A-55.
        /// </summary>
        private void CompleteLoveEvent(uint uid, StageHandler.PendingStage? pending, uint stageId, SC_StageResult response, List<Google.Protobuf.IMessage> push)
        {
            lock (AccountLock.For(uid))
            {
                GunEntity? gun = gunService.GetPlayerGuns(uid).FirstOrDefault(g =>
                    (pending is null || pending.TogetherGun == 0 || g.GunId == pending.TogetherGun) && love.Pending(g) is { Type: 2 } e && e.Stage == stageId);
                if (gun is null)
                    return;

                love.Advance(uid, gun, push);
                gunService.Save();
                response.StageOther = new StageOther { Together = new CKAOJMGCFFF { GunId = gun.GunId, KFIAKLNJHMB = gun.LoveLevel } };
                push.Add(new SC_LoveLevelUpdate { GunId = gun.GunId, JLHFICPMAEI = gun.LoveLevel, FDKIHAPHHPD = love.Pending(gun)?.Suffix ?? 0 });
                Log.Information("Love event: account {Uid} gun {Gun} won stage {Stage} -> level {Level}.", uid, gun.GunId, stageId, gun.LoveLevel);
            }
        }

        /// <summary>
        /// The 4.0.5136 client does not put the battle report (<c>stage_progress</c>: the challenges it met, the units...) in
        /// <c>CS_StageResult</c>: it announces how many 65 500-byte chunks it holds (<c>stage_count</c>; <c>count</c> is the replay
        /// record) and waits for the server to ask for each one with <c>SC_StageResultNext</c>; it answers with <c>CS_StageResultNext</c>
        /// {seq_id, data, type} (type 1 = the report, a serialised <c>CS_StageResult.Types.DGCMCOFLOJF</c>; type 0 = the replay record,
        /// never requested here). The report is only complete after the last chunk, so the result is resolved then.
        /// </summary>
        public override void HandleStageResultNext(CS_StageResultNext request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            if (request.Type == StageResultType.StageResult && Uploads.TryGetValue(uid, out ResultUpload? upload))
            {
                if (request.SeqId == upload.NextSeq)
                {
                    upload.Buffer.Write(request.Data.Span);
                    upload.NextSeq++;
                }

                if (upload.NextSeq < upload.Expected)
                {
                    connection.Send(new SC_StageResultNext { NextSeqId = upload.NextSeq, Type = StageResultType.StageResult });
                    return;
                }

                Uploads.TryRemove(uid, out _);
                StageProgress? progress = null;
                try
                {
                    progress = CS_StageResult.Types.DGCMCOFLOJF.Parser.ParseFrom(upload.Buffer.ToArray()).StageProgress;
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Stage result report of account {Uid} could not be parsed ({Bytes} bytes); no challenges counted.", uid, upload.Buffer.Length);
                }

                Resolve(connection, uid, upload.Result, progress);
                return;
            }

            connection.Send(new SC_StageResultNext { NextSeqId = request.SeqId, Type = request.Type });
        }

        private sealed class ResultUpload(BattleResult result, uint expected)
        {
            public BattleResult Result { get; } = result;
            public uint Expected { get; } = expected;
            public uint NextSeq { get; set; }
            public MemoryStream Buffer { get; } = new();
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, ResultUpload> Uploads = new();

        public override void HandleStageResultConfirm(CS_StageResultConfirm request, Connection connection)
        {
            bool pushWeekInfo = false;
            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;
                accountState.Set<StageHandler.PendingStage?>(uid, "stage.pending", null);
                week.ConfirmStageResult(uid, request.StageId, out pushWeekInfo);
            }

            connection.Send(new SC_StageResultConfirm());

            if (pushWeekInfo && connection.Account is not null)
            {
                // Final phase of a weekly level/boss just settled: push SC_SimCombatWeekInfo AFTER
                // SC_StageResultConfirm so client IDEAFEIPKMO runs first, and the lobby then sees
                // entry.f2 = 0 (settled) with updated maxScore and objectives.
                var extra = new List<Google.Protobuf.IMessage>();
                (ushort infoId, byte[] infoPayload) = week.BuildInfo(connection.Account.Uid, extra);
                connection.SendRawPacketsWith([(infoId, infoPayload)], extra.ToArray());
            }
        }

        public override void HandleStageResult(CS_StageResult request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            if (request.StageProgress is null && request.StageCount > 0)
            {
                Uploads[uid] = new ResultUpload(request.BattleResult, request.StageCount);
                connection.Send(new SC_StageResultNext { NextSeqId = 0, Type = StageResultType.StageResult });
                return;
            }

            Resolve(connection, uid, request.BattleResult, request.StageProgress);
        }

        /// <summary>
        /// Plot-only stages (StageData column 21 = 3: SL-, AS-, LS-, BS-... 317 of them, no enemies and no objectives): the real client plays the dialogue
        /// and sends NOTHING afterwards (no StageInto, no StageResult), so the stage never counted as passed and the next one stayed locked. The
        /// stage is therefore passed when it is started: record, first-clear reward, achievements and the update of the record, but no battle result
        /// screen. ASSUMPTION A-63 (seen in the live log: StageStart 10281 followed only by ClientDataUpload and Sync).
        /// </summary>
        public void CompletePlotStage(Connection connection, uint uid)
        {
            StageHandler.PendingStage? pending = accountState.Get<StageHandler.PendingStage>(uid, "stage.pending");
            Resolve(connection, uid, BattleResult.Win, null, announce: false);

            // The map of the chapter is hidden while the plot plays and does not redraw itself when it comes back (the next stage looked locked until
            // the screen was left and entered again): the record is sent again after the next requests of the client for a while (A-64).
            var records = accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? [];
            if (pending is not null && records.TryGetValue(pending.StageId.ToString(), out StageRecord? record)
                && tableService.GetTable<StageData>().FirstOrDefault(row => row.Id == pending.StageId) is { } stage)
            {
                // The chapter screen redraws its map when it comes back from the plot only if it was told (event 1105) that the chapter changed: the client
                // raises it when it receives SC_ChapterHeroMode, whose list may be empty. The ticks and unlocks of the nodes are drawn when the screen
                // rebuilds, not on a record update (A-69).
                SC_ChapterHeroMode refresh = new();
                List<Google.Protobuf.IMessage> again = [new SC_StageRecordUpdate { Type = (int)TableFields.U(stage, 20), Record = record }, new SC_StageRecordUpdateBatch { Record = { record } }, refresh];
                if (TableFields.U(stage, 20) != 11)
                    again.Insert(1, new SC_StageRecordUpdate { Type = 11, Record = record }); // event screens redraw on the type-11 copy (A-221)
                connection.KeepSending(again, TimeSpan.FromMinutes(3));
            }
        }

        private void Resolve(Connection connection, uint uid, BattleResult battleResult, StageProgress? stageProgress, bool announce = true)
        {
            StageHandler.PendingStage? pending = accountState.Get<StageHandler.PendingStage>(uid, "stage.pending");
            uint reportedStageId = stageProgress?.StageInfo?.StcStageId ?? 0;
            uint stageId = pending?.StageId ?? 0;
            // The stage played is the pending one of StageStart (the client reports it in stage_progress.stage_info only after the chunked
            // upload, and may name a sub-stage); a report that names another stage is logged but the pending stage still decides.
            if (reportedStageId != 0 && stageId != 0 && reportedStageId != stageId)
                Log.Warning("Stage result of account {Uid} names stage {Reported} but stage {Pending} is pending; resolving the pending one.", uid, reportedStageId, stageId);
            StageData? stage = stageId == 0
                ? null
                : tableService.GetTable<StageData>().FirstOrDefault(row => row.Id == stageId);
            if (stage is null)
            {
                Log.Warning("Ignoring stage result for account {Uid}: no matching pending stage (reported={ReportedStageId}, pending={PendingStageId}).", uid, reportedStageId, stageId);
                connection.Send(new SC_StageResult { StageId = reportedStageId, BattleResult = BattleResult.Lose });
                return;
            }

            bool won = battleResult == BattleResult.Win;
            Settle(connection, uid, battleResult, stageProgress, announce, pending!, stage, won);

            // Only a consumed pending fight can generate permanent battle progress.
            // This covers normal and chunked uploads and every early-return branch.
            if (!won || !announce || pending is null || stageProgress is null ||
                !TacticalReport.Matches(stage.Id, stageProgress) ||
                accountState.Get<StageHandler.PendingStage>(uid, "stage.pending") != null)
                return;

            List<Google.Protobuf.IMessage> updates = [];
            uint completedBoss = pending.Weekly && pending.WeeklyBoss != 0 && week.BossOf(uid, pending.WeeklyBoss).Cleared
                ? pending.WeeklyBoss : 0;
            battleChallenges.BattleWon(uid, stage, stageProgress, completedBoss, pending.HeroLevel > 0, updates);
            if (updates.Count > 0) connection.SendAutoEncrypted(updates.ToArray());
        }

        private void Settle(Connection connection, uint uid, BattleResult battleResult, StageProgress? stageProgress,
            bool announce, StageHandler.PendingStage pending, StageData stage, bool won)
        {
            if (pending is { RougePlan: not 0 })
            {
                ResolveRouge(connection, uid, pending, stage, battleResult);
                return;
            }

            if (pending is { Weekly: true })
            {
                ResolveWeekly(connection, uid, pending, stage, battleResult, stageProgress);
                return;
            }

            if (pending is { PvpOpponent: not 0 })
            {
                ResolveNrtPvp(connection, uid, pending, stage, battleResult);
                return;
            }

            if (pending?.StartOther is { Length: > 0 } searchOther)
            {
                StageOther? parsedOther = TryParseOther(searchOther);
                if (parsedOther?.GuildwarSearch is { HDLCONKPONP: not 0 } search)
                {
                    // a fight started from the exploration board (R-105): the board update comes before the result, as on the official server
                    foreach (SC_GuildWarExploreOpV2 update in guildWarExplore.ManualResult(uid, search.EPCCANNLACO, search.BHMNCEGODIO, search.HDLCONKPONP, battleResult == BattleResult.Win))
                        connection.Send(update);
                    connection.Send(new SC_StageResult { StageId = stage.Id, BattleResult = battleResult, StageOther = new StageOther { GuildwarSearch = search } });
                    if (won && gunExamine is not null)
                    {
                        List<uint> searchGuns = DeployedGunIds(uid, stageProgress, guildWarExplore.SquadForStage(uid, stage.Id)?.Guns);
                        List<Google.Protobuf.IMessage> examineUpdates = gunExamine.OnBattleWon(uid, searchGuns, stage.Id);
                        if (examineUpdates.Count > 0)
                            connection.SendAutoEncrypted(examineUpdates.ToArray());
                    }
                    accountState.Set<StageHandler.PendingStage?>(uid, "stage.pending", null);
                    return;
                }
                if (parsedOther?.GuildwarBossrush is { EPCCANNLACO: not 0 } bossrush)
                {
                    ResolveGuildWarBossrush(connection, uid, stage, battleResult, bossrush, stageProgress);
                    return;
                }
            }

            if (guildBattle.MissionOfStage(stage.Id) is not null)
            {
                ResolveGuildBattle(connection, uid, pending!, stage, battleResult, stageProgress);
                return;
            }

            var response = new SC_StageResult
            {
                StageId = stage.Id,
                BattleResult = battleResult,
                StageOther = new StageOther(),
            };
            var push = new List<Google.Protobuf.IMessage>();
            // a floor of the endless tower of the events (EndlessTowerService)
            if (won)
                endlessTower.OnStageWon(uid, stage.Id, push);
            // battles won with Cheeta (the "Legal coordination" tasks of the Beginner tab)
            StageHandler.SavedLineup? savedLineup = won ? accountState.Get<StageHandler.SavedLineup>(uid, "stage.lineup") : null;
            if (won && savedLineup is not null)
                newbee.OnBattleWon(uid, savedLineup.Lineup);
            // a fight of a Rouge2 run (Rouge2Service)
            rouge2.OnStageResult(uid, stage.Id, won, push);
            // a stage of the MultiWave defense mode: best score per wave and the grade rewards it reaches (MultiWaveHandler)
            MultiWaveHandler.OnStageResult(tableService, accountState, rewardService, uid, stage.Id, stageProgress?.Points ?? 0, response, push);

            var records = accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? [];
            records.TryGetValue(stage.Id.ToString(), out StageRecord? prior);
            IReadOnlyDictionary<uint, bool> achievementsBefore = won ? achievements.Completed(uid) : new Dictionary<uint, bool>();
            IReadOnlySet<uint> picturesBefore = won ? loadingPictures.Unlocked(uid) : new HashSet<uint>();
            IReadOnlySet<uint> unlocksBefore = won && FreshStartOptions.IsEnabled ? systemUnlocks.UnlockedSet(uid) : new HashSet<uint>();
            if (won)
            {
                questProgress.CountSupplyWins(uid, stage);
                if (TableFields.U(stage, 20) == 42)
                    questProgress.AddCondition(uid, conditionClass: 201, link: "21001");

                // the first clear of a hard story stage gives the clue that unlocks the next one (A-208)
                DifficultStoryClues.OnStageWon(tableService, accountState, rewardService, uid, stage.Id, push);

                bool firstClear = prior is null || prior.FirstPassTime == 0;
                var validChallenges = TacticalReport.Stars(tableService, stage, stageProgress);

                // a heroic battle (英雄模式) keeps its own objectives: the client reads them from StageRecord field 8 (BEGDAIAHIBG), the normal
                // ones from field 4; filed together the heroic progress never showed and the normal stars took the heroic ones (A-283)
                bool heroic = pending?.HeroLevel > 0;
                string challengeKey = heroic ? "stage.challenge_ids.hero" : "stage.challenge_ids";
                Dictionary<string, HashSet<uint>> challengeState =
                    accountState.Get<Dictionary<string, HashSet<uint>>>(uid, challengeKey) ?? [];
                string stageKey = stage.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!challengeState.TryGetValue(stageKey, out HashSet<uint>? completedChallenges))
                    challengeState[stageKey] = completedChallenges = [];
                // Progress initially imported from records can predate challenge_ids.
                uint previousMask = (heroic ? prior?.BEGDAIAHIBG : prior?.CompleteChallenges) ?? 0;
                for (int n = 0; n < stage.ChallengeList.Count && n < 32; n++)
                    if ((previousMask & (1u << n)) != 0) completedChallenges.Add(stage.ChallengeList[n]);
                uint oldMask = ChallengeMask(stage, completedChallenges);
                completedChallenges.UnionWith(validChallenges);

                var record = prior?.Clone() ?? new StageRecord { StageId = stage.Id };
                record.StageId = stage.Id;
                if (record.FirstPassTime == 0)
                    record.FirstPassTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                // ASSUMPTION (copied from the records of the original server kept in StageHandler.ClearedStages): a passed stage also
                // carries field 6 = 1 and field 7 = true.
                if (record.HKEGGELDDEP == 0)
                    record.HKEGGELDDEP = 1;
                record.MCDNPPCAFOK = true;
                // complete_challenges is a BITMASK, not a count (the client counts the set bits for the stars and tests bit j for the
                // j-th entry of StageData.challenge_list on the result screen; the original server's records hold 7 for 3 objectives).
                // Separate runs accumulate: an objective met once stays met.
                uint newMask = ChallengeMask(stage, completedChallenges);
                if (heroic)
                {
                    record.BEGDAIAHIBG = newMask;
                    // a heroic clear also clears the normal stage with the same objectives (field 4): since the heroic ones went to field 8 alone, a
                    // stage won only in heroic mode stayed unfinished in the normal map (A-290)
                    Dictionary<string, HashSet<uint>> normalState = accountState.Get<Dictionary<string, HashSet<uint>>>(uid, "stage.challenge_ids") ?? [];
                    if (!normalState.TryGetValue(stageKey, out HashSet<uint>? normalDone))
                        normalState[stageKey] = normalDone = [];
                    normalDone.UnionWith(validChallenges);
                    record.CompleteChallenges |= ChallengeMask(stage, normalDone);
                    accountState.Set(uid, "stage.challenge_ids", normalState);
                }
                else
                    record.CompleteChallenges = newMask;
                // old_ccs / new_ccs of SC_StageResult (fields 10 / 11): ASSUMPTION (no official capture) that they are the objective masks
                // before and after this clear; the result screen only lit the objectives it saw change while both were 0.
                response.OldCcs = oldMask;
                response.NewCcs = newMask;
                accountState.Set(uid, challengeKey, challengeState);
                records[stage.Id.ToString()] = record;
                accountState.Set(uid, "stage.records", records);
                // Type = the stage type (StageData col 20): the client files its records per type (11, 12, 13...) and looks a stage up
                // under its own type, so a record update with another type is invisible to the result screen.
                SC_StageRecordUpdate recordUpdate = new() { Type = (int)TableFields.U(stage, 20), Record = record };
                if (announce)
                    connection.Send(recordUpdate);
                else
                {
                    // A plot stage has no result screen. The client starts the dialogue (and puts the chapter screen on top once, which is when that
                    // screen rebuilds its map if it was told that the chapter changed, event 1105 = SC_ChapterHeroMode) as soon as the first SEQUENCED
                    // message of the request arrives: the record, the batch and that notice go first WITHOUT a sequence, so the data is in place when the
                    // reply triggers the rebuild; the ticks and unlocks are drawn then, not later (A-69/A-70).
                    // Event chapter screens (stage type 14) redraw on client event 1104, which the client raises for a type-11 record update of a
                    // plot stage (CKFOKNLIGDF): that copy goes in this same unsequenced group, so it arrives before the reply exactly like the
                    // campaign's data; type-11 stages (campaign) send nothing more (A-221).
                    List<Google.Protobuf.IMessage> early = [recordUpdate, new SC_StageRecordUpdateBatch { Record = { record } }, new SC_ChapterHeroMode()];
                    if (recordUpdate.Type != 11)
                        early.Insert(1, new SC_StageRecordUpdate { Type = 11, Record = record });
                    connection.SendUnsequenced(early.ToArray());
                    connection.Send(recordUpdate);

                }

                GrantRepeatableDrops(uid, stage, response, push);
                // A disconnected battle can resume after reset. Do not apply a new cup to an earlier payment.
                if (pending is { CafeStamina: > 0 })
                {
                    long now = connection.GameClockSeconds();
                    if (pending.CafeDay == GameDay.Number(now))
                        response.OtherDrop.AddRange(cooking.GrantCafeDrops(uid, now, pending.CafeStamina, push));
                }
                GrantSyncGrades(uid, stage, stageProgress, response, push);
                CompleteLoveEvent(uid, pending, stage.Id, response, push);

                if (firstClear)
                {
                    foreach ((uint itemId, uint count) in stage.FirstReward)
                    {
                        response.FirstDrop.Add(new UserDropCache { ItemId = itemId, ItemNum = count });
                        rewardService.Grant(uid, itemId, checked((int)count), push);
                    }
                    // a plot stage has no result screen to show its first-clear reward: show the "obtained" window instead (A-224)
                    if (!announce)
                        PurchaseFeedback.Add(push, stage.FirstReward.Select(r => (r.Key, (int)r.Value)));
                }

                // Clearing the stage a chapter / activity story asks for completes its achievement: tell the client now, so the
                // next chapter (or the past-activity story) opens without logging in again.
                if (achievements.NewlyCompleted(uid, achievementsBefore) is { } unlocked)
                    push.Add(new SC_CommonQuestCountUpdate { Counters = unlocked });
                if (loadingPictures.NewlyUnlocked(uid, picturesBefore) is { } pictures)
                    push.Add(new SC_CommonQuestCountUpdate { Counters = pictures });
                // event main tasks that ask for this stage (ActivityMainTaskData, counter system 43) are finished now (A-223)
                if (firstClear)
                    push.AddRange(eventTasks.OnStageCleared(uid, stage.Id));
                if (firstClear && stage.Type.StartsWith("DF-", StringComparison.Ordinal))
                    push.AddRange(treasure.MissionUpdates(uid));
                // Control Room doll assessments (作战记录 1001 & 作战进度 207)
                if (gunExamine is not null)
                    push.AddRange(gunExamine.OnBattleWon(uid, DeployedGunIds(uid, stageProgress, savedLineup?.Lineup), stage.Id));

                if (FreshStartOptions.IsEnabled)
                {
                    // Commander experience: the first clear gives StageData field 68 (named skip_result in our proto: the names from field 65 on are
                    // shifted by 3; 1-5 has 30 there, the 30 experience its first-clear rewards show), later clears field 11 (exp, the stamina stages).
                    uint firstExp = TableFields.U(stage, 68);
                    uint commanderExp = firstClear && firstExp > 0 ? firstExp : stage.Exp;
                    if (commanderExp > 0)
                    {
                        rewardService.Grant(uid, 200u, checked((int)commanderExp), push);
                        // shown on the result screen with the other first-clear rewards, as the stage preview lists it
                        if (firstClear && firstExp > 0)
                            response.FirstDrop.Add(new UserDropCache { ItemId = 200u, ItemNum = firstExp });
                    }

                    // the commander level-up inside Grant already pushed the level unlocks: only send what is still new
                    HashSet<uint> pushed = push.OfType<SC_SystemUnlock>().Select(u => u.UnlockId).ToHashSet();
                    IReadOnlyList<uint> newUnlocks = systemUnlocks.NewlyUnlocked(uid, unlocksBefore).Where(u => !pushed.Contains(u)).ToList();
                    if (newUnlocks.Count > 0)
                    {
                        foreach (uint unlockId in newUnlocks)
                            push.Add(new SC_SystemUnlock { UnlockId = unlockId });
                        push.Add(systemUnlocks.BuildUnlocksMessage(uid));
                    }
                }
            }

            // the mods that dropped must be known to the client before the result screen asks for them
            foreach (SC_NewGunWeaponMod newMod in push.OfType<SC_NewGunWeaponMod>().ToList())
            {
                connection.Send(newMod);
                push.Remove(newMod);
            }

            // 峰值推定: the client waits for the level update before it leaves the result screen and opens the next level (A-284)
            if (pending?.StartOther is { Length: > 0 } startOther)
            {
                StageOther other = StageOther.Parser.ParseFrom(Convert.FromBase64String(startOther));
                if (other.Mythic is { } mythic)
                {
                    // the result screen reads the level it shows from StageOther.mythic: the official server echoes the one of the start, on a defeat too
                    response.StageOther = new StageOther { Mythic = mythic };
                    if (!won)
                        Log.Information("Mythic stage {Stage} of account {Uid} lost.", stage.Id, uid);
                    else if (MythicProgress.OnWin(tableService, accountState, uid, mythic) is { } mythicUpdate)
                    {
                        connection.Send(mythicUpdate);
                        push.AddRange(treasure.MissionUpdates(uid));
                    }
                    else
                        Log.Warning("Mythic win of account {Uid}: group {Group} level {Level} is not in SimCombatMythicGroupData/ConfigData.", uid, mythic.Floor, mythic.Level);
                }
            }
            else if (won && pending is not null && stage.Id is >= 20000 and < 21000)
                Log.Information("Stage {Stage} won without the StageOther of its start (mythic update not sent).", stage.Id);

            if (announce)
                connection.Send(response);
            foreach (Google.Protobuf.IMessage message in push)
                connection.Send(message);

            // a plot stage keeps its pending entry: a client (or test) that still sends StageInto/StageResult after it finds the stage
            if (announce)
                accountState.Set<StageHandler.PendingStage?>(uid, "stage.pending", null);
            Log.Information("Stage result resolved for account {Uid}, stage {StageId}: {Result}, first clear={FirstClear}.", uid, stage.Id, battleResult, won && (prior is null || prior.FirstPassTime == 0));
        }

        /// <summary>
        /// The end of a battle node of the 遗珍回收 map (A-121): a win finishes the node of the run. The stage is a repeatable run stage, so it keeps no
        /// stage record, first-clear reward or daily-quest progress. The client is told the finished node with the message of an interaction (it redraws
        /// the map from it) after the result.
        /// </summary>
        private void ResolveRouge(Connection connection, uint uid, StageHandler.PendingStage pending, StageData stage, BattleResult battleResult)
        {
            bool won = battleResult == BattleResult.Win;
            var extra = new List<Google.Protobuf.IMessage>();
            var drops = new List<UserDropCache>();
            StageOther other;
            if (rouge2.IsPlan(pending.RougePlan))
            {
                rouge2.EndBattle(uid, pending.RougePlan, pending.RougeNode, won, extra);
                other = new StageOther { RougeV2 = rouge2.BuildBattleOther(uid, pending.RougePlan, pending.RougeNode) };
            }
            else
            {
                rouge.EndBattle(uid, pending.RougePlan, pending.RougeNode, won, extra, drops);
                other = new StageOther { Rouge = new GPNFHGOODHA { PMFFONMEDCP = pending.RougeNode, PlanId = pending.RougePlan } };
            }

            var result = new SC_StageResult
            {
                StageId = stage.Id,
                BattleResult = battleResult,
                StageOther = other,
            };
            result.OtherDrop.AddRange(drops);
            if (won && gunExamine is not null)
            {
                StageHandler.SavedLineup? rougeLineup = accountState.Get<StageHandler.SavedLineup>(uid, $"rouge.lineup.{pending.RougePlan}");
                extra.AddRange(gunExamine.OnBattleWon(uid, rougeLineup?.Lineup ?? [], stage.Id));
            }
            connection.Send(result);
            if (extra.Count > 0)
                connection.SendAutoEncrypted(extra.ToArray());
            accountState.Set<StageHandler.PendingStage?>(uid, "stage.pending", null);
            Log.Information("Rouge: account {Uid} {Result} node {Node} (stage {Stage}) of plan {Plan}.", uid, battleResult, pending.RougeNode, stage.Id, pending.RougePlan);
        }

        /// <summary>
        /// The end of a battle of the weekly mode 要塞伯爵 (A-131): a win scores the squad and moves the attempt to the next one; like the 遗珍回收 stages the stage keeps no
        /// stage record, first-clear reward or daily-quest progress. The score is told with the push of the mode after the result.
        /// </summary>
        /// <summary>
        /// The end of a PvP attack (R-83), in the order of the official server: the stage result with the level's reward in other_drop, then the
        /// rank with the old points (SC_NrtPvpRank). An abandoned battle changes nothing (the official answer to CS_StageGiveUp).
        /// </summary>
        private void ResolveNrtPvp(Connection connection, uint uid, StageHandler.PendingStage pending, StageData stage, BattleResult battleResult)
        {
            bool won = battleResult == BattleResult.Win;
            var (rank, oldPoints, rewards, resolved) = nrtPvp.Resolve(uid, pending.PvpOpponent, won);
            var push = new List<Google.Protobuf.IMessage>();
            var response = new SC_StageResult { StageId = stage.Id, BattleResult = battleResult, StageOther = new StageOther() };
            using (RewardDrops drops = RewardDrops.Begin())
            {
                foreach ((uint item, int count) in rewards)
                {
                    response.OtherDrop.Add(new UserDropCache { ItemId = item, ItemNum = (uint)count });
                    rewardService.Grant(uid, item, count, push);
                }
                drops.Finish(push);
            }
            if (won && gunExamine is not null)
                push.AddRange(gunExamine.OnBattleWon(uid, DeployedGunIds(uid, null, accountState.Get<StageHandler.SavedLineup>(uid, "stage.lineup")?.Lineup), stage.Id));
            connection.Send(response);
            connection.Send(new SC_NrtPvpRank { Rank = rank, OldPoints = oldPoints });
            foreach (Google.Protobuf.IMessage message in push)
                connection.Send(message);
            accountState.Set<StageHandler.PendingStage?>(uid, "stage.pending", null);
            // R-103: notify passes and events of resolved attacks. Quest 6 requires a win.
            // Count after the battle reply but before the next request can read the panel.
            if (resolved)
                questProgress.AddCondition(uid, 301, "3014", countDaily: won);
            Log.Information("NrtPvp: account {Uid} {Result}: points {Old} -> {New}.", uid, battleResult, oldPoints, rank.Points);
        }

        /// <summary>The end of a guild-battle mission (R-80): its score goes to the member and the guild; the result screen reads it from StageOther.guild.</summary>
        private static StageOther? TryParseOther(string base64)
        {
            try { return StageOther.Parser.ParseFrom(Convert.FromBase64String(base64)); }
            catch (Exception e) when (e is FormatException or Google.Protobuf.InvalidProtocolBufferException) { return null; }
        }

        private void ResolveGuildWarBossrush(Connection connection, uint uid, StageData stage, BattleResult battleResult, MOOPPIDGBNP bossrush, StageProgress? stageProgress)
        {
            var push = new List<Google.Protobuf.IMessage>();
            Services.Darkov.PbMsg? row = Services.Darkov.RawTables.Rows("GuildwarBossrushData").FirstOrDefault(r => r.U(6) == stage.Id);
            uint score = battleResult == BattleResult.Win || stageProgress is not null ? SimCombatWeekService.PhaseFacts.FromProgress(stageProgress).Score : 0;
            int grade = 0;
            if (row is not null)
            {
                foreach (ulong threshold in row.Nums(18))
                    if (score >= threshold)
                        grade++;
                using (RewardDrops drops = RewardDrops.Begin())
                {
                    foreach (Services.Darkov.PbMsg rew in row.Msgs(19 + Math.Min(grade, 4)))
                        if (rew.U(1) != 0 && rew.U(2) != 0)
                            rewardService.Grant(uid, (uint)rew.U(1), (int)rew.U(2), push);
                    drops.Finish(push);
                }
            }
            List<uint> guns = stageProgress?.Guns.Select(g => g.Id).Where(id => id != 0).Distinct().ToList() ?? [];
            uint bossrushId = bossrush.HFNDPBHFOJF != 0 ? bossrush.HFNDPBHFOJF : (row is not null ? (uint)row.U(1) : stage.Id);
            GuildWarHandler.RecordBossrush(accountState, uid, bossrush.EPCCANNLACO, stage.Id, bossrushId, score, (uint)grade, guns);
            if (battleResult == BattleResult.Win && gunExamine is not null)
                push.AddRange(gunExamine.OnBattleWon(uid, DeployedGunIds(uid, stageProgress, guns), stage.Id));
            connection.Send(new SC_StageResult
            {
                StageId = stage.Id,
                BattleResult = battleResult,
                StageOther = new StageOther { GuildwarBossrush = bossrush },
            });
            foreach (Google.Protobuf.IMessage message in push)
                connection.Send(message);
            accountState.Set<StageHandler.PendingStage?>(uid, "stage.pending", null);
            Log.Information("GuildWar Bossrush: account {Uid} {Result} stage {Stage}, score {Score}, grade {Grade}.", uid, battleResult, stage.Id, score, grade);
        }

        private void ResolveGuildBattle(Connection connection, uint uid, StageHandler.PendingStage pending, StageData stage, BattleResult battleResult, StageProgress? stageProgress)
        {
            Loot? start = null;
            if (pending.StartOther is { } startOther)
                try { start = StageOther.Parser.ParseFrom(Convert.FromBase64String(startOther)).Guild; } catch (Google.Protobuf.InvalidProtocolBufferException) { }
            uint score = battleResult == BattleResult.Win || stageProgress is not null ? SimCombatWeekService.PhaseFacts.FromProgress(stageProgress).Score : 0;
            List<uint> guns = stageProgress?.Guns.Select(g => g.Id).Where(id => id != 0).Distinct().ToList() ?? [];
            var push = new List<Google.Protobuf.IMessage>();
            Loot? loot;
            using (RewardDrops drops = RewardDrops.Begin())
            {
                loot = guildBattle.End(uid, stage.Id, start?.JGAFCKGBLCM ?? 0, start?.BuffId ?? 0, score, guns, push);
                drops.Finish(push);
            }
            if (battleResult == BattleResult.Win && gunExamine is not null)
                push.AddRange(gunExamine.OnBattleWon(uid, DeployedGunIds(uid, stageProgress, guns), stage.Id));
            connection.Send(new SC_StageResult
            {
                StageId = stage.Id,
                BattleResult = battleResult,
                StageOther = new StageOther { Guild = loot ?? new Loot() },
            });
            foreach (Google.Protobuf.IMessage message in push)
                connection.Send(message);
            accountState.Set<StageHandler.PendingStage?>(uid, "stage.pending", null);
            // Daily quest 14 asks for a completed guild battle, not a victory or a score threshold.
            if (loot is not null && battleResult is BattleResult.Win or BattleResult.Lose or BattleResult.Over)
                questProgress.AddCondition(uid, conditionClass: 1118, link: "21001");
            Log.Information("Guild battle: account {Uid} {Result} stage {Stage}: score {Score}.", uid, battleResult, stage.Id, loot?.LINAMHCCBPL ?? 0);
        }

        private void ResolveWeekly(Connection connection, uint uid, StageHandler.PendingStage pending, StageData stage, BattleResult battleResult, StageProgress? stageProgress)
        {
            bool won = battleResult == BattleResult.Win;
            var extra = new List<Google.Protobuf.IMessage>();
            uint score;
            if (pending.WeeklyBoss != 0)
            {
                week.EndBossBattle(uid, pending.WeeklyBoss, won, SimCombatWeekService.PhaseFacts.FromProgress(stageProgress), extra);
                score = week.BossOf(uid, pending.WeeklyBoss).Score;
            }
            else
            {
                week.EndBattle(uid, won, SimCombatWeekService.PhaseFacts.FromProgress(stageProgress).Score, [], extra);
                score = week.ViewOf(uid).Score;
            }

            // the objectives this win completed reach the client BEFORE the result: the result screen reads them from the common quest counters when it opens (A-136)
            SC_CommonQuestCountUpdate[] questUpdates = extra.OfType<SC_CommonQuestCountUpdate>().ToArray();
            extra.RemoveAll(m => m is SC_CommonQuestCountUpdate);
            if (questUpdates.Length > 0)
                connection.SendAutoEncrypted(questUpdates);
            if (won)
            {
                // the client's result screen offers "continue" only when the cleared stage has a record (like a campaign clear): weekly stages never had one
                Dictionary<string, StageRecord> weeklyRecords = accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? [];
                StageRecord weeklyRecord = weeklyRecords.TryGetValue(stage.Id.ToString(), out StageRecord? priorRecord) ? priorRecord.Clone() : new StageRecord { StageId = stage.Id };
                weeklyRecord.StageId = stage.Id;
                if (weeklyRecord.FirstPassTime == 0)
                    weeklyRecord.FirstPassTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (weeklyRecord.HKEGGELDDEP == 0)
                    weeklyRecord.HKEGGELDDEP = 1;
                weeklyRecord.MCDNPPCAFOK = true;
                weeklyRecords[stage.Id.ToString()] = weeklyRecord;
                accountState.Set(uid, "stage.records", weeklyRecords);
                connection.Send(new SC_StageRecordUpdate { Type = (int)TableFields.U(stage, 20), Record = weeklyRecord });
                connection.Send(new SC_StageRecordUpdateBatch { Record = { weeklyRecord } });
                if (gunExamine is not null)
                    extra.AddRange(gunExamine.OnBattleWon(uid, DeployedGunIds(uid, stageProgress, week.SquadFor(uid, stage.Id)), stage.Id));
            }

            connection.Send(new SC_StageResult
            {
                StageId = stage.Id,
                BattleResult = battleResult,
                StageOther = new StageOther { Weekly = new AEMFCIEIHLK { Id = pending.WeeklyId, Status = pending.WeeklyBoss != 0 ? SimCombatWeekly.Types.Status.Final : SimCombatWeekly.Types.Status.StepB, KNPHEBDLFFP = pending.WeeklyBoss, Score = score } },
            });
            // Do NOT push SC_SimCombatWeekInfo here: the client buffers the phase result from
            // SC_SimCombatWeekStepBscore (11924) and commits entry.f2 only on CS_StageResultConfirm
            // (DLOEMLBCMAL.IDEAFEIPKMO). Pushing 11921 early shifts PHDPNOHMKIK() by +1 (making Phase 2
            // of a 3-phase boss show "Settle") or resets it to 0 on clear (making Phase 3 show "Continue"
            // and crash out-of-range when clicked). Completed objectives are already updated via
            // SC_CommonQuestCountUpdate sent before SC_StageResult.
            if (extra.Count > 0)
                connection.SendAutoEncrypted(extra.ToArray());
            accountState.Set<StageHandler.PendingStage?>(uid, "stage.pending", null);
            Log.Information("SimCombatWeek: account {Uid} {Result} stage {Stage}: score {Score}.", uid, battleResult, stage.Id, score);
        }

        /// <summary>Bit j set = the j-th objective of <c>StageData.challenge_list</c> (col 14) was met.</summary>
        public static uint ChallengeMask(StageData stage, IReadOnlyCollection<uint> met)
        {
            // The opening stages the original server reported as passed (StageHandler.ClearedStages) keep the objectives of that record.
            uint mask = StageHandler.ClearedStages.Where(s => s.StageId == stage.Id).Select(s => s.Challenges).FirstOrDefault();
            for (int j = 0; j < stage.ChallengeList.Count && j < 32; j++)
                if (met.Contains(stage.ChallengeList[j]))
                    mask |= 1u << j;
            return stage.ChallengeList.Count >= 32 ? mask : mask & ((1u << stage.ChallengeList.Count) - 1);
        }

        /// <summary>
        /// What every victory gives, listed in <c>other_drop</c> of the result screen: one weighted pick of each package of
        /// <c>StageData.normal_drop_list</c> (col 18; <c>DropPackageData</c> entries <c>item:count:weight</c>, count 0 = nothing), the fixed
        /// <c>exp_reward</c> map (col 17) and <c>coin</c> (col 16, ASSUMPTION: gold, item 2). Stars have no item reward of their own
        /// (<c>StageChallengeData</c> has none; the chapter star rewards are claimed in <c>ChapterHandler</c>), so <c>challenge_drop</c> stays
        /// empty. Character/commander experience of the stage (<c>gun_exp</c>, <c>exp</c>) is not applied.
        /// </summary>
        /// <summary>
        /// The standardized-sync stages (StageData col 20 = 20, <c>SimCombatResourceData</c>): the battle reports its sync value in <c>StageProgress.Points</c>; every
        /// grade of the stage (<c>CashGradeData</c> of the group in <c>CashGroupId</c>: minimum value and drop packages) that the value reaches pays on EVERY run (that is
        /// what the Auto button repeats), and the best value is told to the client (<c>SC_SimCombatResourceUpdate</c>), which marks the objectives as done (A-149).
        /// </summary>
        private void GrantSyncGrades(uint uid, StageData stage, StageProgress? progress, SC_StageResult response, List<Google.Protobuf.IMessage> push)
        {
            uint points = progress?.Points ?? 0;
            if (points == 0 || SyncGradePackages(tableService, stage.Id, points).Count == 0 && !IsSyncStage(tableService, stage.Id))
                return;

            foreach (uint package in SyncGradePackages(tableService, stage.Id, points))
                foreach ((uint item, int count) in itemUse.RollPackage(package))
                {
                    rewardService.Grant(uid, item, count, push);
                    response.OtherDrop.Add(new UserDropCache { ItemId = item, ItemNum = (uint)count });
                }

            // the result screen draws the sync value, its grade and the objectives from StageOther.cash (field 3, point = the value of this run)
            response.StageOther ??= new StageOther();
            response.StageOther.Cash = new OHGAMIFMMGJ { Point = points };

            uint stageType = TableFields.U(stage, 20);
            var all = accountState.Get<Dictionary<string, Dictionary<string, uint>>>(uid, "simcombat.resource") ?? [];
            if (!all.TryGetValue(stageType.ToString(), out Dictionary<string, uint>? stages))
                all[stageType.ToString()] = stages = [];
            uint best = Math.Max(stages.GetValueOrDefault(stage.Id.ToString()), points);
            stages[stage.Id.ToString()] = best;
            accountState.Set(uid, "simcombat.resource", all);
            push.Add(new SC_SimCombatResourceUpdate { Type = stageType, StageId = stage.Id, Point = best });
        }

        public static bool IsSyncStage(ITableService tables, uint stageId) =>
            tables.GetTable<SimCombatResourceData>().Any(r => r.Id == stageId && r.CashGroupId.Count > 0);

        /// <summary>The drop packages of the grades of a sync stage that a value reaches (all of them, once per run).</summary>
        public static List<uint> SyncGradePackages(ITableService tables, uint stageId, uint points)
        {
            SimCombatResourceData? resource = tables.GetTable<SimCombatResourceData>().FirstOrDefault(r => r.Id == stageId);
            if (resource is null || resource.CashGroupId.Count == 0 || points == 0)
                return [];

            uint group = resource.CashGroupId[0];
            return tables.GetTable<CashGradeData>().Where(g => g.GradeGroupId == group && g.MinScore <= points).OrderBy(g => g.GradeId)
                .SelectMany(g => g.AwardDropList).ToList();
        }

        private void GrantRepeatableDrops(uint uid, StageData stage, SC_StageResult response, List<Google.Protobuf.IMessage> push)
        {
            List<(uint Item, int Count)> drops = [];
            foreach (uint package in stage.NormalDropList)
                drops.AddRange(itemUse.RollPackage(package));
            foreach ((uint item, uint count) in stage.ExpReward)
                if (count > 0)
                    drops.Add((item, checked((int)count)));
            if (stage.Coin > 0)
                drops.Add((2, checked((int)stage.Coin)));

            // weapon-part stages: the dropped mods carry the effect the player wished (A-229)
            ModWish.CurrentEffect = ModWish.EffectOfSuit(tableService, ModWish.SuitFor(tableService, accountState.Get<ModWish.State>(uid, ModWish.Key), stage.Id));
            try
            {
            foreach ((uint rolled, int count) in drops)
            {
                uint item = ModWish.Substitute(tableService, rolled, ModWish.CurrentEffect);
                GrantResult granted = rewardService.Grant(uid, item, count, push);
                if (granted.ModIds is { Count: > 0 })
                {
                    // one entry per mod instance: the result screen looks it up by its id to show its effects (A-148)
                    foreach (uint modId in granted.ModIds)
                        response.OtherDrop.Add(new UserDropCache { ItemId = item, ItemNum = 1, Relate = modId });
                    continue;
                }

                response.OtherDrop.Add(new UserDropCache { ItemId = item, ItemNum = (uint)count });
            }
            }
            finally
            {
                ModWish.CurrentEffect = 0;
            }
        }

        private List<uint> DeployedGunIds(uint uid, StageProgress? stageProgress, IEnumerable<uint>? fallback)
        {
            var set = new HashSet<uint>();
            if (stageProgress is not null)
                foreach (var g in stageProgress.Guns)
                    if (g.Id != 0 && g.Id < 100000)
                        set.Add(g.Id);
            if (fallback is not null)
                foreach (uint id in fallback)
                    if (id != 0 && id < 100000)
                        set.Add(id);
            if (set.Count == 0 && accountState.Get<StageHandler.SavedLineup>(uid, "stage.lineup") is { } saved)
                foreach (uint id in saved.Lineup)
                    if (id != 0 && id < 100000)
                        set.Add(id);
            return set.ToList();
        }
    }
}
