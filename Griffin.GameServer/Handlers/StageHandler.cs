using Griffin.Common.Networking;
using Griffin.Common.Protocol;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;
using Google.Protobuf;
using Serilog;

namespace Griffin.GameServer.Handlers
{
    public sealed class StageHandler(
        ITableService tableService,
        IAccountStateService accountState,
        IGunService gunService,
        IWeaponService weaponService,
        IWeaponModService weaponModService,
        ILobbyCookingService cooking,
        IResourceService resourceService,
        IStaminaService staminaService,
        IItemUseService itemUse,
        IDailyQuestProgressService questProgress,
        IRougeService rouge,
        IRouge2Service rouge2,
        ISimCombatWeekService week,
        StageResultHandler results,
        IGuildBattleService guildBattle,
        INrtPvpService nrtPvp,
        IGuildWarExploreService guildWarExplore) : StageHandlerBase
    {
        public override void HandleStageUsableGuns(CS_StageUsableGuns request, Connection connection)
        {
            // lineup / lineup_guns are the characters a stage LENDS to the player (trial or fixed squads); for an ordinary stage the
            // client uses the account's own characters and the official reply is empty. Filling lineup_guns with every owned
            // character (what this handler did until 13:00) made the client's formation screen mix them with its own list: the
            // 12:56 session ended in a native stack overflow (0xC00000FD, a 5-function cycle repeated ~290 times) while it loaded
            // the third character model of the 1-4 squad. The original server did not answer this request either.
            var response = new SC_StageUsableGuns { StageId = request.StageId };
            // The deployment screen preselects `lineup` (field 2, one gun id per slot, 0 = empty) and orders the turns by `sequence` (field 4): the team the
            // player took into their last battle, remembered from CS_StageInto (A-90). Characters the account no longer owns are left out.
            // The battle of the weekly mode 要塞伯爵 deploys the squad chosen for it: the deployment screen takes its limit and its characters from this reply (A-132)
            if (connection.Account is not null && guildWarExplore.SquadForStage(connection.Account.Uid, request.StageId) is { } search)
            {
                // the elite of the guild-war board is fought by the squad that reached it (R-108): like the official answer, its dolls with their
                // data, their order and the limit 6
                Dictionary<uint, GunEntity> owned = gunService.GetPlayerGuns(connection.Account.Uid).GroupBy(g => g.GunId).ToDictionary(g => g.Key, g => g.First());
                response.Lineup.AddRange(search.Guns);
                response.Sequence.AddRange(search.Sequence.Count > 0 ? search.Sequence : search.Guns);
                foreach (uint id in search.Guns)
                    if (owned.TryGetValue(id, out GunEntity? gun))
                        response.LineupGuns[id] = gun.ToProtoGunCharacter();
                response.BEKFFNBBCCM = 6;
            }
            else if (connection.Account is not null && week.SquadFor(connection.Account.Uid, request.StageId) is { Count: > 0 } weekSquad)
            {
                // Restrict the deployment screen to the exact squad locked for this phase (same pattern as GuildWarExplore above):
                // leaving LineupGuns empty makes the client fall back to the entire owned roster and lets players reuse dolls from earlier phases.
                Dictionary<uint, GunEntity> owned = gunService.GetPlayerGuns(connection.Account.Uid).GroupBy(g => g.GunId).ToDictionary(g => g.Key, g => g.First());
                response.Lineup.AddRange(weekSquad);
                response.Sequence.AddRange(weekSquad);
                foreach (uint id in weekSquad)
                {
                    if (owned.TryGetValue(id, out GunEntity? gun))
                        response.LineupGuns[id] = gun.ToProtoGunCharacter();
                    else if (id >= 100000 && tableService.GetTable<GunPresetData>().FirstOrDefault(r => r.Id == id) is { } preset)
                        response.LineupGuns[id] = new Gun { Id = TableFields.U(preset, 2), Preset = GunPresetType.Preset, PresetId = id, Level = TableFields.U(preset, 3) };
                }

                response.BEKFFNBBCCM = (uint)weekSquad.Count;
            }
            else if (connection.Account is not null && accountState.Get<PendingStage>(connection.Account.Uid, "stage.pending") is { RougePlan: not 0 } rougePending)
            {
                // Official Capture #7 (SC_StageUsableGuns 10301): Rouge deployment pre-populates Lineup (f2) and Sequence (f4)
                // using GunIds (e.g. 1040, 1021), NOT GunPresetData IDs (404003). Sending PresetIds caused the Rouge prep board
                // to match 0 dolls and open empty on every battle.
                IReadOnlyList<RougeService.TeamGun> team = rouge2.IsPlan(rougePending.RougePlan)
                    ? rouge2.Team(connection.Account.Uid, rougePending.RougePlan)
                    : rouge.Team(connection.Account.Uid, rougePending.RougePlan);
                HashSet<uint> teamGunIds = team.Select(t => t.GunId).ToHashSet();
                uint ToTeamGunId(uint id)
                {
                    if (teamGunIds.Contains(id))
                        return id;
                    if (team.FirstOrDefault(t => t.PresetId == id) is { } byPreset)
                        return byPreset.GunId;
                    if (id >= 100000
                        && tableService.GetTable<GunPresetData>().FirstOrDefault(r => r.Id == id) is { } presetRow
                        && TableFields.U(presetRow, 2) is var gid
                        && teamGunIds.Contains(gid))
                        return gid;
                    return 0;
                }

                SavedLineup? last = accountState.Get<SavedLineup>(connection.Account.Uid, $"rouge.lineup.{rougePending.RougePlan}");
                List<uint> ids = last is null
                    ? []
                    : last.Lineup.Select(ToTeamGunId).Where(id => id != 0).Distinct().ToList();
                if (ids.Count == 0)
                    ids = team.Select(t => t.GunId).ToList();
                List<uint> seq = last is null
                    ? [.. ids]
                    : last.Sequence.Select(ToTeamGunId).Where(id => id != 0 && ids.Contains(id)).Distinct().ToList();
                foreach (uint id in ids)
                    if (!seq.Contains(id))
                        seq.Add(id);
                response.Lineup.AddRange(ids);
                response.Sequence.AddRange(seq);
            }
            else if (connection.Account is not null && accountState.Get<SavedLineup>(connection.Account.Uid, "stage.lineup") is { } saved)
            {
                HashSet<uint> owned = gunService.GetPlayerGuns(connection.Account.Uid).Select(g => g.GunId).ToHashSet();
                response.Lineup.AddRange(saved.Lineup.Select(id => owned.Contains(id) ? id : 0u));
                response.Sequence.AddRange(saved.Sequence.Where(owned.Contains));
            }

            connection.Send(response);
        }

        public override void HandleStageRecord(CS_StageRecord request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            var stored = accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? [];
            var metChallenges = accountState.Get<Dictionary<string, HashSet<uint>>>(uid, "stage.challenge_ids") ?? [];

            // A full-clear account has all 5556 stages: one SC_StageRecord far exceeds the ushort packet length
            // (System.OverflowException in BasePacket, client shows "account data abnormal" via SC_ReportError).
            // Official 4.0.5136 server behaviour: each CS_StageRecord(type) answer carries ONLY the records of the
            // stages of THAT type (StageData col 20), at most 50 records per 10321 packet, all packets inside one main
            // message (max 60000 bytes body), and the LAST packet has field 3 = true (sync complete).
            // The client sends one CS_StageRecord per type while it fills the lobby: only the stages of the requested
            // type are cloned and have their objective mask rebuilt, so 23 requests stay cheap on a full-clear account.
            const int RecordBatchSize = 50;
            List<KeyValuePair<uint, StageRecord>> pool = [];
            foreach (StageData stage in tableService.GetTable<StageData>())
            {
                if (TableFields.U(stage, 20) != request.Type)
                    continue;

                string key = stage.Id.ToString();
                StageRecord record;
                if (stored.TryGetValue(key, out StageRecord? saved))
                {
                    // complete_challenges is a bitmask over StageData.challenge_list; records saved before 21:50 held a COUNT there, so
                    // the mask is rebuilt from the objectives actually reported (none known = no objective marked).
                    record = saved.Clone();
                    record.CompleteChallenges = StageResultHandler.ChallengeMask(stage, metChallenges.GetValueOrDefault(key) ?? []);
                }
                else
                {
                    // The opening stages are always reported as passed, exactly as the original server's records did (types 11, 12, 13): the
                    // 4.0.5136 client keeps its records per stage type and, with 1-1..1-3 not passed, starts the 1-1 tutorial battle by
                    // itself right after the lobby loads, then 1-4 and so on (12:32 and 12:53 sessions). The forced tutorial battles need
                    // the full unit data of the official server, which is not complete yet.
                    int cleared = Array.FindIndex(ActiveClearedStages, entry => entry.StageId == stage.Id);
                    if (cleared < 0)
                        continue;

                    (_, long passedAt, uint challenges) = ActiveClearedStages[cleared];
                    record = new StageRecord
                    {
                        StageId = stage.Id,
                        FirstPassTime = passedAt,
                        CompleteChallenges = challenges,
                        HKEGGELDDEP = 1,
                        MCDNPPCAFOK = true,
                    };
                }

                pool.Add(new KeyValuePair<uint, StageRecord>(stage.Id, record));
            }
            pool.Sort((left, right) => left.Key.CompareTo(right.Key));

            if (pool.Count == 0)
            {
                connection.SendRawPacket(10321, new byte[] { 0x18, 0x01 });
                return;
            }
            const int MainMessageLimit = 60000; // the body length in the 5-byte header is a ushort
            List<(ushort MsgId, byte[] Payload)> packets = [];
            int packetBytes = 0;
            for (int offset = 0; offset < pool.Count; offset += RecordBatchSize)
            {
                List<KeyValuePair<uint, StageRecord>> batch = pool.Skip(offset).Take(RecordBatchSize).ToList();
                SC_StageRecord reply = new SC_StageRecord();
                foreach ((uint stageId, StageRecord record) in batch)
                    reply.Records[stageId] = record;
                byte[] payload = reply.ToByteArray();
                if (offset + RecordBatchSize >= pool.Count)
                {
                    // field 3 = true on the last message of the answer ("sync complete")
                    byte[] withFlag = new byte[payload.Length + 2];
                    Buffer.BlockCopy(payload, 0, withFlag, 0, payload.Length);
                    withFlag[payload.Length] = 0x18;
                    withFlag[payload.Length + 1] = 0x01;
                    payload = withFlag;
                }
                if (packets.Count > 0 && packetBytes + payload.Length + 4 > MainMessageLimit)
                {
                    connection.SendRawPacketsWith(packets);
                    packets.Clear();
                    packetBytes = 0;
                }
                packets.Add((10321, payload));
                packetBytes += payload.Length + 4;
            }
            if (packets.Count > 0)
                connection.SendRawPacketsWith(packets);
        }

        internal static (uint StageId, long PassedAt, uint Challenges)[] ActiveClearedStages =>
            FreshStartOptions.IsEnabled ? FreshStartOptions.ClearedStages : ClearedStages;

        /// <summary>Stage, first pass time and cleared challenges of the original server's records (the prologue and the early campaign).</summary>
        internal static readonly (uint StageId, long PassedAt, uint Challenges)[] ClearedStages =
        [
            (10101, 1703900194, 0), (10102, 1703900349, 0), (10103, 1703900704, 7),
            (10104, 1703900906, 7), (10105, 1703901048, 7), (10106, 1703901190, 7), (10107, 1728667765, 7),
            (10108, 1728668071, 7), (10109, 1728668217, 7), (10110, 1728668611, 7),
            (10141, 1728667617, 7), (10142, 1728667936, 7), (10143, 1728668327, 7),
            (10183, 1703901077, 0), (10184, 1703901217, 0),
            (10001, 1703592371, 0),
        ];

        public override void HandleStageStart(CS_StageStart request, Connection connection)
        {
            if (connection.Account is null)
                return;

            StageData? stage = tableService.GetTable<StageData>().FirstOrDefault(row => row.Id == request.StcStageId);
            if (stage is null)
            {
                Log.Warning("Account {Uid} requested unknown stage {StageId}.", connection.Account.Uid, request.StcStageId);
                connection.Send(new SC_StageStart());
                return;
            }

            // StageData fields 8/9 are cost item and amount in the installed 4.0.5136 tables.
            // Charge before opening the stage so the client cannot start a paid run without stamina.
            uint costItem = TableFields.U(stage, 8);
            uint costAmount = TableFields.U(stage, 9);
            // Validate mode-specific entry preconditions BEFORE deducting stamina/items/resources so refused
            // entries never lose stamina or tickets.
            // a battle node of the 遗珍回收 map (Rouge 1 plans 600002/600003 OR Rouge 2 plan 600004)
            GPNFHGOODHA? rougeOther = request.Other?.Rouge;
            LLNGDCKAAPD? rouge2Other = request.Other?.RougeV2;
            uint rougePlan = 0;
            uint rougeNode = 0;
            if (rougeOther is not null && rougeOther.PlanId != 0)
            {
                if (rouge.BeginBattle(connection.Account.Uid, rougeOther.PlanId, rougeOther.PMFFONMEDCP, stage.Id) is { } rougeError)
                {
                    connection.RefuseRouge(MsgId.MsgCsStageStart, rougeError);
                    return;
                }
                rougePlan = rougeOther.PlanId;
                rougeNode = rougeOther.PMFFONMEDCP;
            }
            else if (rouge2Other is not null && rouge2Other.PlanId != 0)
            {
                if (rouge2.BeginBattle(connection.Account.Uid, rouge2Other.PlanId, rouge2Other.JBEONCNOEEA, stage.Id) is { } rouge2Error)
                {
                    connection.RefuseRouge(MsgId.MsgCsStageStart, rouge2Error);
                    return;
                }
                rougePlan = rouge2Other.PlanId;
                rougeNode = rouge2Other.JBEONCNOEEA;
            }
            else
            {
                rougeOther = null;
                rouge2Other = null;
            }

            // a battle of the weekly mode 要塞伯爵 (A-131): the attempt has to be started and the stage has to be the one of the level
            AEMFCIEIHLK? weeklyOther = request.Other?.Weekly;
            if (weeklyOther is not null && (weeklyOther.Status == SimCombatWeekly.Types.Status.Final
                    ? week.BeginBossBattle(connection.Account.Uid, weeklyOther.KNPHEBDLFFP, stage.Id)
                    : week.BeginBattle(connection.Account.Uid, stage.Id)) is { } weekError)
            {
                connection.Refuse(MsgId.MsgCsStageStart, weekError);
                return;
            }

            // a mission of the guild battle (尘烟前线, R-80): in a guild, with a battle chance
            // (the spent battle chance goes AFTER SC_StageStart: the first message of the request's sequence is its answer, R-87)
            List<Google.Protobuf.IMessage> guildPush = [];
            bool guildMission = guildBattle.MissionOfStage(stage.Id) is not null;
            if (guildMission && guildBattle.BeginMission(connection.Account.Uid, guildPush) is { } guildError)
            {
                connection.Refuse(MsgId.MsgCsStageStart, guildError);
                return;
            }

            uint cafeStamina = 0;
            long cafeDay = 0;
            // Test switch of the campaign sweep (scripts/campaign-sweep-list.py): thousands of stages in one run cannot be paid with the stamina of one account.
            if (Environment.GetEnvironmentVariable("GRIFFIN_FREE_STAGES") == "1")
                costItem = costAmount = 0;
            // GuildBattleService.BeginMission tops up daily tickets and
            // spends one. Other stages can use the same item without being guild missions.
            bool guildTicket = guildMission && costItem == GuildBattleService.TicketItem;
            SC_ResourceUpdate? resourceUpdate = null;
            if (!guildTicket && costItem != 0 && costAmount != 0)
            {
                bool spent;
                if (costItem == 101)
                {
                    // Stamina is Resource.stamina_type_resource, not an entry in resource_ex / ItemEntity.
                    // The startup response currently seeds 183 for item 101; LoginHandler must seed/read this
                    // persisted value too so reconnects retain the balance.
                    if (costAmount > int.MaxValue)
                    {
                        spent = false;
                    }
                    else
                    {
                        long paidAt = connection.GameClockSeconds();
                        // A drink ordered while a paid battle is suspended cannot cover that battle.
                        if (cooking.HasActiveCoffee(connection.Account.Uid, paidAt))
                        {
                            cafeStamina = costAmount;
                            cafeDay = GameDay.Number(paidAt);
                        }
                        spent = staminaService.TrySpend(connection.Account.Uid, (int)costAmount,
                            startingValue: StaminaService.StartingValue, refreshTime: paidAt, out StaminaBalance balance);
                        if (spent)
                            connection.SendRawPacket((ushort)MsgId.MsgScStaminaTypeResourceUpdate,
                                StaminaService.BuildUpdatePayload(itemId: 101, balance));
                    }
                }
                else if (tableService.GetTable<ItemData>().FirstOrDefault(i => i.Id == costItem) is { } costData
                         && costData.Type != ResourceService.ResourceItemType)
                {
                    // an inventory item, e.g. the event supply tickets (179203 准入密钥 for DF-1-x): it is not a currency, so the
                    // resource wallet always answered "not enough" and the stage never started
                    List<Google.Protobuf.IMessage> itemUpdate = [];
                    spent = costAmount <= int.MaxValue && itemUse.Spend(connection.Account.Uid,
                        new Dictionary<uint, int> { [costItem] = (int)costAmount }, itemUpdate);
                    if (spent && itemUpdate.Count > 0)
                        connection.SendAutoEncrypted(itemUpdate.ToArray());
                }
                else
                {
                    spent = costAmount <= int.MaxValue && resourceService.TrySpend(connection.Account.Uid,
                        new Dictionary<uint, int> { [costItem] = (int)costAmount }, out resourceUpdate);
                }

                if (!spent)
                {
                    connection.Refuse(MsgId.MsgCsStageStart,
                        costItem == 101 ? HNINDAOJCKP.StaminaNotEnough : HNINDAOJCKP.ItemNotEnough);
                    return;
                }

                // DailyQuestData condition class 2/link 1000 counts Intelligence Puzzle (stamina) spent.
                if (costItem == 101)
                    questProgress.AddCondition(connection.Account.Uid, conditionClass: 2, link: "1000", amount: costAmount);
            }

            // a heroic chapter battle (英雄模式): the client names the level the enemies scale to in
            // StageOther.hero_chapter; without it the battle level stayed at the stage's recommended
            // level and the in-battle units showed the normal-mode level while the preview showed the heroic one
            GKAIDEKFIKC? heroOther = request.Other?.HeroChapter;
            if (heroOther is not { LBCHINFNBCM: true, MIELBFDOBBE: > 0 })
                heroOther = null;

            StageBattle battle = CreateBattle(stage, request.IsAuto, connection: rougePlan != 0 ? connection : null,
                rougePlan: rougePlan, rougeNode: rougeNode, heroLevel: heroOther?.MIELBFDOBBE ?? 0, populateUnits: rougePlan == 0);
            // the official start names the player's side too (userSides {uid: Player1}), as the entry does
            battle.UserSides[connection.Account.Uid] = BattleUnitBuilder.PlayerSide;
            StageOther replyOther = rougePlan != 0 && rouge2.IsPlan(rougePlan)
                ? new StageOther { RougeV2 = rouge2.BuildBattleOther(connection.Account.Uid, rougePlan, rougeNode) }
                : request.Other?.Clone() ?? new StageOther();
            accountState.Set(connection.Account.Uid, "stage.pending",
                new PendingStage(stage.Id, request.IsAuto, battle.Id, battle.RandomSeed, request.Other?.Together?.GunId ?? 0, request.Other?.Together?.KFIAKLNJHMB ?? 0,
                    rougePlan, rougeNode, weeklyOther is not null, weeklyOther?.Id ?? 0, weeklyOther?.Status == SimCombatWeekly.Types.Status.Final ? weeklyOther.KNPHEBDLFFP : 0,
                    request.Other is { } startOther ? Convert.ToBase64String(startOther.ToByteArray()) : null,
                    heroOther?.MIELBFDOBBE ?? 0, heroOther?.ChapterId ?? 0, CafeStamina: cafeStamina, CafeDay: cafeDay));
            if (resourceUpdate is not null)
                connection.SendAutoEncrypted(resourceUpdate);
            // a plot-only stage (dialogue, no battle) is passed by playing it: the client plays the AVG by itself and reports nothing at the end (A-63).
            // It gets no SC_StageStart: that reply is the "battle starts" one and the client's handler threw an error with it after the dialogue (A-66).
            bool plotOnly = TableFields.U(stage, 21) == 3;
            if (!plotOnly)
                connection.Send(new SC_StageStart
                {
                    Stage = battle,
                    Other = replyOther,
                });
            foreach (Google.Protobuf.IMessage message in guildPush)
                connection.Send(message);
            Log.Information("Stage {StageId} started for account {Uid} (auto={Auto}).", stage.Id, connection.Account.Uid, request.IsAuto);

            if (plotOnly)
                results.CompletePlotStage(connection, connection.Account.Uid);
        }

        public override void HandleStageInto(CS_StageInto request, Connection connection)
        {
            if (connection.Account is null)
                return;

            PendingStage? pending = accountState.Get<PendingStage>(connection.Account.Uid, "stage.pending");
            StageData? stage = pending is null ? null : tableService.GetTable<StageData>().FirstOrDefault(row => row.Id == pending.StageId);
            if (stage is null)
            {
                Log.Warning("Account {Uid} requested stage entry without a valid pending stage.", connection.Account.Uid);
                connection.Send(new SC_StageInto());
                return;
            }

            if (pending!.Weekly && week.SquadFor(connection.Account.Uid, stage.Id) is { Count: > 0 } weeklySquad)
            {
                HashSet<uint> allowed = weeklySquad.ToHashSet();
                if (request.Guns.Values.Any(id => !allowed.Contains(id)))
                {
                    Log.Warning("SimCombatWeek: account {Uid} attempted to field dolls outside locked squad for stage {StageId}.", connection.Account.Uid, stage.Id);
                    connection.Refuse(MsgId.MsgCsStageInto, HNINDAOJCKP.ClientInputInvalid);
                    return;
                }
            }

            // the squad of a 遗珍回收 battle names GunPresetData ids, not characters: it is not the player's own last team (A-123)
            if (pending!.RougePlan == 0 && !pending.Weekly && request.Guns.Values.All(id => id < 100000))
                accountState.Set(connection.Account.Uid, "stage.lineup", new SavedLineup(request.Guns.Values.ToList(), request.ActionSequence.ToList()));
            else if (pending.RougePlan != 0 && request.Guns.Count > 0)
            {
                // Save fielded dolls as GunIds (not PresetIds) in wire order so SC_StageUsableGuns pre-populates the next battle
                // cleanly even after in-run grade upgrades (verified against Capture #7 CS_StageInto -> SC_StageUsableGuns).
                uint ResolveRougeGunId(uint id) => id < 100000
                    ? id
                    : tableService.GetTable<GunPresetData>().FirstOrDefault(r => r.Id == id) is { } p && TableFields.U(p, 2) is var gid and not 0
                        ? gid : id;
                List<uint> gunIds = request.Guns.Values.Select(ResolveRougeGunId).Where(id => id != 0).Distinct().ToList();
                List<uint> seqIds = request.ActionSequence.Select(ResolveRougeGunId).Where(id => id != 0).Distinct().ToList();
                accountState.Set(connection.Account.Uid, $"rouge.lineup.{pending.RougePlan}", new SavedLineup(gunIds, seqIds));
            }
            StageBattle battle = CreateBattle(stage, pending!.IsAuto, request.Guns, connection,
                pending.BattleId, pending.RandomSeed, pending.TogetherGun, pending.RougePlan, request.KOJIOLCLCPO, heroLevel: pending.HeroLevel,
                enemyUnits: pending.PvpOpponent != 0 ? PvpEnemyUnits(connection.Account.Uid, stage, pending.PvpOpponent) : null,
                rougeNode: pending.RougeNode);
            // as in the capture, the entry closes the deployment (16 = true) and carries the battle's start time (27)
            battle.PredeploymentComplated = true;
            if (pending.BattleId == 0 || pending.RandomSeed == 0)
            {
                // Migrate an in-flight battle created by an older server build without
                // replacing its stage/auto selection.
                accountState.Set(connection.Account.Uid, "stage.pending",
                    pending with { BattleId = battle.Id, RandomSeed = battle.RandomSeed });
            }

            connection.Send(new SC_StageInto
            {
                Stage = battle,
                Other = pending.Weekly
                    ? new StageOther { Weekly = new AEMFCIEIHLK { Id = pending.WeeklyId, Status = pending.WeeklyBoss != 0 ? SimCombatWeekly.Types.Status.Final : SimCombatWeekly.Types.Status.StepB, KNPHEBDLFFP = pending.WeeklyBoss } }
                    : pending.RougePlan != 0 && rouge2.IsPlan(pending.RougePlan)
                    ? new StageOther { RougeV2 = rouge2.BuildBattleOther(connection.Account.Uid, pending.RougePlan, pending.RougeNode) }
                    : pending.RougePlan != 0
                    ? new StageOther { Rouge = new GPNFHGOODHA { PMFFONMEDCP = pending.RougeNode, PlanId = pending.RougePlan } }
                    // any other case (the heroic mode's hero_chapter, A-258...) is the StageOther the client sent in CS_StageStart: the client hands
                    // SC_StageInto.Other to its battle core (MFLIDGNAOFD.OLBGLAABAHH -> BLFPGCKKFLE), and an empty one dropped the heroic flag there
                    : pending.TogetherGun == 0 ? (pending.StartOther is { Length: > 0 } saved ? StageOther.Parser.ParseFrom(Convert.FromBase64String(saved)) : new StageOther()) : new StageOther { Together = new CKAOJMGCFFF { GunId = pending.TogetherGun, KFIAKLNJHMB = pending.TogetherLevel } },
            });
        }

        public override void HandleStageExit(CS_StageExit request, Connection connection)
        {
            if (connection.Account is null)
                return;

            accountState.Set<PendingStage?>(connection.Account.Uid, "stage.pending", null);
            connection.Send(new SC_StageExit { State = request.State });
        }

        private StageBattle CreateBattle(StageData stage, bool isAuto,
            Google.Protobuf.Collections.MapField<uint, uint>? requestedGuns = null,
            Connection? connection = null, long battleId = 0, long randomSeed = 0, uint togetherGun = 0, uint rougePlan = 0,
            Google.Protobuf.Collections.MapField<uint, uint>? requestedDevices = null, uint heroLevel = 0, IReadOnlyList<byte[]>? enemyUnits = null,
            uint rougeNode = 0, bool populateUnits = true)
        {
            // a heroic battle (英雄模式) scales its enemies to the level the client names in
            // StageOther.hero_chapter (MIELBFDOBBE), and 遗珍回收 scales by layer/depth/difficulty.
            uint stageType = TableFields.U(stage, 20);
            bool isGuildStage = stageType is 42 or 44 or 71 or 72 || guildBattle.MissionOfStage(stage.Id) is not null;
            uint baseLevel = Math.Max(1u, stage.RecommandedPlayerlevel);
            uint battleLevel = heroLevel > 0 ? heroLevel
                : (rougePlan != 0 && connection?.Account is { } rAcc)
                    ? (rouge2.IsPlan(rougePlan) ? rouge2.BattleLevelOf(rAcc.Uid, rougePlan, rougeNode) : rouge.BattleLevelOf(rAcc.Uid, rougePlan, rougeNode))
                : isGuildStage ? GuildBattleLevel(tableService, baseLevel)
                : baseLevel;
            var battle = new StageBattle
            {
                Id = battleId > 0 ? battleId : Random.Shared.NextInt64(1, long.MaxValue),
                StcStageId = stage.Id,
                StageClass = (JLHABLIBDCH)stage.StageClass,
                RandomSeed = randomSeed > 0 ? randomSeed : Random.Shared.NextInt64(1, long.MaxValue),
                BattleLevel = battleLevel,
                Auto = isAuto,
                Side = BattleUnitBuilder.PlayerSide,
                StartTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                FormationId = 0,
            };

            if (connection?.Account is not { } account)
                return battle;

            ulong uid = account.Uid;
            battle.UserSides[uid] = BattleUnitBuilder.PlayerSide;

            // External Rouge 1 chips (Camp field 13) and enemy affixes (Camp field 14) must be sent on BOTH SC_StageStart and SC_StageInto!
            IReadOnlyList<uint>? rouge1Chips = rougePlan != 0 && !rouge2.IsPlan(rougePlan)
                ? rouge.ActiveChips(account.Uid, rougePlan)
                : null;
            IReadOnlyList<(uint Key, uint Value)>? rougeEnemyAffixes = rougePlan != 0
                ? [(1u, 0u), (2u, 0u), (4u, 0u)]
                : null;

            if (!populateUnits)
            {
                battle.Camps.Add(BattleUnitBuilder.Camp(BattleUnitBuilder.EnemySide, [], campAffixes: rougeEnemyAffixes));
                if (rouge1Chips is { Count: > 0 })
                    battle.Camps.Add(BattleUnitBuilder.Camp(BattleUnitBuilder.PlayerSide, [], campBuffs: rouge1Chips));
                return battle;
            }
            StageConfigData? config = tableService.GetTable<StageConfigData>()
                .FirstOrDefault(row => row.StageId == stage.StageConfig);
            if (config is null)
            {
                Log.Warning("Stage {StageId} has no StageConfigData row {ConfigId}.", stage.Id, stage.StageConfig);
                return battle;
            }

            Dictionary<uint, GunEntity> ownedGuns = gunService.GetPlayerGuns(account.Uid)
                .GroupBy(gun => gun.GunId).ToDictionary(group => group.Key, group => group.First());
            WeaponEntity[] weapons = weaponService.GetPlayerWeapons(account.Uid);
            WeaponEntity? WeaponOf(GunEntity gun) =>
                PresetLoadouts.TryGetValue(gun, out PresetLoadout? loadout) ? loadout.Weapon :
                weapons.FirstOrDefault(w => w.Id == gun.WeaponId && w.Id != 0) ?? weapons.FirstOrDefault(w => w.GunId == gun.GunId);
            // "pointId:(rotation):gunId:..." per starter unit: the facing the client expects for each deployment point
            // Merge col 16 (default_guns) and col 3 (gun_birth_points) so fixed/preset points also get their facing.
            Dictionary<uint, string> rotations = new();
            foreach (string sourceText in new[] { TableFields.S(config, 16), config.DefaultGuns })
            {
                foreach (string row in sourceText.Split('|', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = row.Split(':');
                    if (fields.Length >= 2 && uint.TryParse(fields[0], out uint pt) && !string.IsNullOrWhiteSpace(fields[1]))
                        rotations.TryAdd(pt, fields[1]);
                }
            }
            string RotationOf(uint pointId) => rotations.GetValueOrDefault(pointId, BattleUnitBuilder.DefaultRotation);
            var playerUnits = new List<byte[]>();
            // account data that adds to the stats of every character: control room level and the stages passed (A-73)
            uint controlRoomLevel = accountState.Get<ControlRoomHandler.RoomState>(account.Uid, ControlRoomHandler.StateKey)?.Level ?? 1;
            HashSet<uint> passedStages = (accountState.Get<Dictionary<string, StageRecord>>(account.Uid, "stage.records") ?? [])
                .Where(entry => entry.Value.FirstPassTime != 0 && uint.TryParse(entry.Key, out _)).Select(entry => uint.Parse(entry.Key)).ToHashSet();
            WeaponModEntity[] mods = weaponModService.GetPlayerWeaponMods(account.Uid);
            Dictionary<string, ModRefineState> allRefine = ModPolarity.All(accountState, account.Uid);
            IReadOnlyList<uint> supportRows = SupportChips.ActiveRows(tableService, accountState, account.Uid);
            IReadOnlyList<(ulong Id, uint StcId)> publicKeys = PublicTalentHandler.ItemsOf(accountState, account.Uid);
            StatInputs InputsOf(GunEntity gun) => PresetLoadouts.TryGetValue(gun, out PresetLoadout? preset)
                ? new StatInputs(gun, 0, EmptyPassedStages, preset.ModAffixes, [], [], [], [],
                    preset.ModSkills, null, preset.Skills, preset.Keys, [], [], preset.ExtraSkills)
                : BaseInputsOf(gun);
            StatInputs BaseInputsOf(GunEntity gun) => new(gun, controlRoomLevel, passedStages,
                (WeaponOf(gun)?.EquippedModIds ?? []).Where(id => id != 0).Select(id => mods.FirstOrDefault(m => m.Id == id)).Where(m => m is not null)
                    .SelectMany(m => ModPolarity.Values(m!.Field7, ModPolarity.From(allRefine, m.Id).Polarity)).ToList(),
                gun.PublicTalentSkillItemsUid.Where(id => id != 0).Select(id => publicKeys.FirstOrDefault(k => k.Id == id)).Where(k => k.Id != 0)
                    .Select(k => (k.StcId, PublicTalentHandler.AffixesOf(accountState, account.Uid, k.Id))).ToList(),
                PluginAffixesOf(account.Uid, gun.GunId), cooking.FoodRows(account.Uid, gun.GunId), supportRows,
                ModSkillsOf(WeaponOf(gun)?.EquippedModIds ?? [], mods, allRefine),
                WeaponOf(gun) is { } own ? WeaponModSkins.Of(accountState, account.Uid, own.Id) : null,
                WeaponMods: (WeaponOf(gun)?.EquippedModIds ?? []).Where(id => id != 0).Select(id => mods.FirstOrDefault(m => m.Id == id)).Where(m => m is not null)
                    .Select(m => ModPolarity.ToProto(tableService, allRefine, m!)).ToList(),
                Plugins: PluginsOf(account.Uid, gun.GunId));
            // The squad of a 遗珍回收 battle (Rouge 1 & Rouge 2): the preset squad of the run (at each doll's upgraded in-run grade).
            IReadOnlyList<RougeService.TeamGun> rougeTeam = rougePlan == 0 ? []
                : rouge2.IsPlan(rougePlan) ? rouge2.Team((uint)uid, rougePlan)
                : rouge.Team((uint)uid, rougePlan);
            if (rougeTeam.Count > 0)
            {
                var chosen = requestedGuns is { Count: > 0 }
                    ? requestedGuns.OrderBy(pair => pair.Key).Select(pair => (Unit: pair.Key, Gun: rougeTeam.FirstOrDefault(t => t.PresetId == pair.Value || t.GunId == pair.Value))).Where(e => e.Gun is not null).ToList()
                    : [];
                if (chosen.Count == 0)
                {
                    uint[] points = config.DefaultGuns.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(row => row.Split(':')[0])
                        .Where(f => uint.TryParse(f, out _)).Select(uint.Parse).Distinct().ToArray();
                    chosen = rougeTeam.Take(points.Length).Select((t, i) => (Unit: points[i], Gun: (RougeService.TeamGun?)t)).ToList();
                }

                foreach ((uint unitId, RougeService.TeamGun? member) in chosen)
                {
                    // Official behavior across all three 遗珍回收 modes (600002 更迭流转, 600003 异位紊流, 600004 烬墟轶闻):
                    // every unit fights with its locked Lv.35 GunPresetData loadout at the run's grade (min Grade 3, or owned/upgraded Grade up to 6),
                    // keeping only the player's equipped costume (matching Capture #7 [0047], [1152], [1238]).
                    ownedGuns.TryGetValue(member!.GunId, out GunEntity? ownedForCosmetics);
                    GunEntity gun = RougeUnitOf(member, null);
                    gun.GunClass = GunService.ClassForLevel((int)Math.Max(1, gun.Level));
                    if (ownedForCosmetics is not null)
                    {
                        gun.CostumeId = ownedForCosmetics.CostumeId;
                        gun.CostumeParts = ownedForCosmetics.CostumeParts;
                    }
                    PresetLoadout loadout = member.PresetId != 0 && tableService.GetTable<GunPresetData>().FirstOrDefault(row => row.Id == member.PresetId) is { } memberPreset
                        ? LoadoutOf(memberPreset, (uint)Math.Max(1, gun.Level))
                        : new PresetLoadout(null, [], [], [], [], []);
                    PresetLoadouts.AddOrUpdate(gun, loadout);
                    playerUnits.Add(BattleUnitBuilder.GunUnit(tableService, unitId, gun.GunId, gun.ToProtoGunCharacter(), WeaponOf(gun), RotationOf(unitId), InputsOf(gun)));
                }
            }
            else
            {
                // StageConfigData col 16 (default_guns): fixed/preset units required by story/campaign stages
                // Formats: "point:rot:gunId:0", "point:rot:presetId:1", "point:rot:gunId:2:presetId"
                List<(uint PointId, uint GunOrPresetId, uint PresetId)> fixedEntries = [];
                foreach (string row in TableFields.S(config, 16).Split('|', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = row.Split(':');
                    if (fields.Length < 4 || !uint.TryParse(fields[0], out uint pt) || !uint.TryParse(fields[2], out uint id))
                        continue;
                    uint entryType = uint.TryParse(fields[3], out uint t) ? t : 0;
                    uint presetId = entryType == 2 && fields.Length >= 5 && uint.TryParse(fields[4], out uint pid) ? pid
                        : entryType == 1 ? id : 0;
                    fixedEntries.Add((pt, id, presetId));
                }

                GunEntity? ResolveUnit(uint unitId, uint gunId)
                {
                    // A type-2 point ("point:rot:gunId:2:presetId") offers the preset OR the player's own copy: the client sends the preset id when the
                    // preset is chosen and the raw gun id for the player's own doll. The own doll used to be turned into the preset there (preset grade,
                    // level and skills over the player's data) and fought with other stats than its preview (FA-1-7 34307, Dushevnaya, A-296).
                    if (ownedGuns.TryGetValue(gunId, out GunEntity? owned) && gunId < 100000)
                        return owned;
                    if (tableService.GetTable<GunPresetData>().FirstOrDefault(row => row.Id == gunId) is { } preset)
                        return PresetUnitOf(preset, ownedGuns.GetValueOrDefault(TableFields.U(preset, 2)), heroLevel);
                    if (fixedEntries.FirstOrDefault(e => e.PointId == unitId && e.PresetId != 0) is { PresetId: not 0 } fallbackFixed
                        && tableService.GetTable<GunPresetData>().FirstOrDefault(row => row.Id == fallbackFixed.PresetId) is { } fallbackPreset)
                        return PresetUnitOf(fallbackPreset, ownedGuns.GetValueOrDefault(TableFields.U(fallbackPreset, 2)), heroLevel);
                    return null;
                }

                HashSet<uint> deployedPoints = [];
                if (requestedGuns is { Count: > 0 })
                {
                    foreach ((uint unitId, uint gunId) in requestedGuns.OrderBy(pair => pair.Key))
                    {
                        if (ResolveUnit(unitId, gunId) is not { } gun)
                            continue;
                        deployedPoints.Add(unitId);
                        playerUnits.Add(BattleUnitBuilder.GunUnit(tableService, unitId, gun.GunId, gun.ToProtoGunCharacter(), WeaponOf(gun), RotationOf(unitId), InputsOf(gun)));
                    }
                }

                // Ensure any required fixed/preset units from StageConfigData col 16 are deployed even if omitted by auto-battle or StageStart.
                foreach ((uint pt, uint id, uint presetId) in fixedEntries)
                {
                    if (deployedPoints.Contains(pt))
                        continue;
                    uint lookupId = presetId != 0 ? presetId : id;
                    if (ResolveUnit(pt, lookupId) is not { } gun)
                        continue;
                    deployedPoints.Add(pt);
                    playerUnits.Add(BattleUnitBuilder.GunUnit(tableService, pt, gun.GunId, gun.ToProtoGunCharacter(), WeaponOf(gun), RotationOf(pt), InputsOf(gun)));
                }
            }

            // A together battle (affection event, A-55/A-106): the client sends no characters, its stage names the partner in StageOther.together and the first default point of the
            // configuration has no character ("1507348:(0.0, 0.0, 0.0)::false"): that is where the partner fights. Without it the camp held only the support unit and the
            // battle ended with a NullReference in the client's end-of-battle coroutine, so the victory animation never came.
            if (playerUnits.Count == 0 && togetherGun != 0 && ownedGuns.TryGetValue(togetherGun, out GunEntity? partner))
            {
                string firstRow = config.DefaultGuns.Split('|', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
                if (uint.TryParse(firstRow.Split(':')[0], out uint partnerPoint))
                    playerUnits.Add(BattleUnitBuilder.GunUnit(tableService, partnerPoint, partner.GunId, partner.ToProtoGunCharacter(), WeaponOf(partner), RotationOf(partnerPoint), InputsOf(partner)));
            }

            // The first tutorial may omit the selection map. Its own table defines the starter
            // deployment; include only characters actually present in this account.
            if (playerUnits.Count == 0)
            {
                foreach (string row in config.DefaultGuns.Split('|', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = row.Split(':');
                    if (fields.Length < 3
                        || !uint.TryParse(fields[0], out uint unitId)
                        || !uint.TryParse(fields[2], out uint gunId))
                        continue;
                    GunEntity? gun;
                    if (ownedGuns.TryGetValue(gunId, out GunEntity? ownedGun) && gunId < 100000)
                        gun = ownedGun;
                    else if (tableService.GetTable<GunPresetData>().FirstOrDefault(preset => preset.Id == gunId) is { } presetRow)
                    {
                        // the stage lends its own character (story missions such as 2-10 and SL-4-5 name a GunPresetData id here, not one of the account's characters): without a
                        // unit the client has nothing to control, skips every turn by itself and freezes (A-170)
                        // same builder as every other preset unit: level (heroic too), costume and the preset's own skills (A-288)
                        gun = PresetUnitOf(presetRow, ownedGuns.GetValueOrDefault(TableFields.U(presetRow, 2)), heroLevel);
                    }
                    else
                        continue;
                    playerUnits.Add(BattleUnitBuilder.GunUnit(tableService, unitId, gun.GunId, gun.ToProtoGunCharacter(), WeaponOf(gun), RotationOf(unitId), InputsOf(gun)));
                }
            }

            // The support formation of the battle (A-95): omitted in Together battles and 遗珍回收 (Rouge 1/2, matching official Captures #7 & #9);
            // in GuildWar exploration (拓界征途), deploy the faction's armed squads (e.g. 1108 美食家 + 2301 兵蚁S12); otherwise use 备勤区.
            SupportTeams.Battle? support = togetherGun != 0 || rougePlan != 0
                ? null
                : (guildWarExplore.SquadForStage(account.Uid, stage.Id) is not null
                    ? guildWarExplore.ForceSupportBattle(account.Uid) ?? SupportTeams.ForBattle(tableService, accountState, account.Uid)
                    : SupportTeams.ForBattle(tableService, accountState, account.Uid));
            if (support is not null)
                playerUnits.Add(BattleUnitBuilder.SupportUnit(support, 60u));

            // Inject SLG battle-level buffs into StageBattle.Side[PlayerSide] field 5 (verified in Capture #9 Rouge2 [0463] & Capture #10 GuildWar [0256]/[0370]):
            // GuildWar V2 fortify/defense/sentry/trap/area buffs, or Rouge2 active SLG curses/buffs.
            List<uint> sideBuffs = [];
            if (rougePlan != 0 && rouge2.IsPlan(rougePlan))
                sideBuffs.AddRange(rouge2.BattleBuffsFor(account.Uid, rougePlan));
            else if (guildWarExplore.SquadForStage(account.Uid, stage.Id) is not null)
                sideBuffs.AddRange(guildWarExplore.BattleBuffsForStage(account.Uid, stage.Id));

            // The 4.0.5136 client's own StageBattle constructor initializes two camps (player side 1 and enemy side 2), then creates
            // stage enemies from its own StageConfig/StageEnemy tables. Mirror both descriptors, injecting SLG buffs (field 5),
            // Rouge 1 camp chips (field 13) and Rouge enemy affixes (field 14) matching official Captures #7/#9/#10.
            battle.Camps.Add(BattleUnitBuilder.Camp(BattleUnitBuilder.PlayerSide, playerUnits, campBuffs: rouge1Chips, sideBuffs: sideBuffs));
            // a PvP battle (R-83): the enemy camp is the opponent's defence, like the official SC_StageStart/SC_StageInto
            battle.Camps.Add(BattleUnitBuilder.Camp(BattleUnitBuilder.EnemySide, enemyUnits ?? [], campAffixes: rougeEnemyAffixes));
            if (requestedDevices is { Count: > 0 })
            {
                List<byte[]> deviceUnits = requestedDevices
                    .OrderBy(pair => pair.Key)
                    .Select(pair => BattleUnitBuilder.DeviceUnit(tableService, pair.Key, pair.Value, stage.RecommandedPlayerlevel))
                    .ToList();
                battle.Camps.Add(BattleUnitBuilder.Camp((FMMHAOHCKFN)4, deviceUnits));
            }

            Log.Information("Stage {StageId} battle composed from table config {ConfigId}: {PlayerUnits} player units.",
                stage.Id, config.StageId, playerUnits.Count);
            return battle;
        }

        /// <summary>What a preset unit brings from its GunPresetData row instead of the account's copy of the doll (A-288).</summary>
        private sealed record PresetLoadout(WeaponEntity? Weapon, IReadOnlyList<(int Property, int Value)> ModAffixes, IReadOnlyList<(uint Skill, int[] Values)> ModSkills, IReadOnlyList<uint> Skills, IReadOnlyList<uint> Keys, IReadOnlyList<uint> ExtraSkills);

        /// <summary>The loadout of every preset unit built for a battle, keyed by that unit.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GunEntity, PresetLoadout> PresetLoadouts = new();
        private static readonly HashSet<uint> EmptyPassedStages = [];

        /// <summary>
        /// The loadout of a GunPresetData row (A-288), columns read against the tables: 18 = weapon (GunWeaponData), 20 = its level, 21 = its breaks; 22 = the
        /// accessories (WeaponModData; their affixes are rolled with the preset id as seed, so a preset always gets the same ones); 23 = "n:id" the
        /// PowerSkillCsData row of the set power (skill = column 2, numbers = column 5); 9/47/48 = the stage's own skills and 56 = the fixed keys
        /// (BattleSkillData ids). Before, a preset unit fought with the account's own weapon, no accessories and the doll's normal skills.
        /// </summary>
        private PresetLoadout LoadoutOf(GunPresetData preset, uint level)
        {
            uint weaponId = TableFields.U(preset, 18);
            List<WeaponModEntity> mods = TableFields.List(preset, 22).Where(id => id != 0 && tableService.GetTable<WeaponModData>().Any(row => row.Id == id))
                .Select((id, slot) => new WeaponModEntity { Id = 0, WeaponModId = id, Field7 = ModAffixes.Roll(tableService, id, preset.Id * 10UL + (ulong)slot) }).ToList();
            WeaponEntity? weapon = weaponId == 0 || !tableService.GetTable<GunWeaponData>().Any(row => row.Id == weaponId) ? null : new WeaponEntity
            {
                Id = 0,
                WeaponId = weaponId,
                Level = (int)Math.Max(1u, TableFields.U(preset, 20) is var weaponLevel and > 0 ? weaponLevel : level),
                BreakTimes = (int)Math.Max(1u, TableFields.U(preset, 21)),
            };

            List<(int Property, int Value)> affixes = mods.SelectMany(mod => ModPolarity.Values(mod.Field7, 0)).ToList();
            List<(uint Skill, int[] Values)> powers = [];
            string power = TableFields.S(preset, 23);
            if (power.Split(':').LastOrDefault() is { } powerId && uint.TryParse(powerId, out uint powerRowId)
                && tableService.GetTable<PowerSkillCsData>().FirstOrDefault(row => TableFields.U(row, 1) == powerRowId) is { } powerRow)
            {
                int[] numbers = TableFields.List(powerRow, 5).Select(v => (int)v).ToArray();
                if (numbers.Length == 0)
                    numbers = [TableFields.I(powerRow, 5)];
                powers.Add((TableFields.U(powerRow, 2), numbers));
            }

            HashSet<uint> known = tableService.GetTable<BattleSkillData>().Select(row => TableFields.U(row, 1)).ToHashSet();
            List<uint> keys = TableFields.List(preset, 56).Where(known.Contains).ToList();
            return new PresetLoadout(weapon, affixes, powers, BattleUnitBuilder.PresetSkills(tableService, preset), keys, BattleUnitBuilder.PresetExtraSkills(tableService, preset));
        }

        private GunEntity PresetUnitOf(GunPresetData preset, GunEntity? owned, uint heroLevel = 0)
        {
            uint source = TableFields.U(preset, 2);
            // a heroic battle (英雄模式) scales the forced units to the heroic level like its enemies: they kept the normal-mode level of their
            // preset (Lv.18 against Lv.60 enemies, stage 34804 of chapter 4052) (A-282)
            uint level = Math.Max(Math.Max(1u, TableFields.U(preset, 6)), heroLevel);
            uint costume = TableFields.U(preset, 3);
            // grade = column 17 (0..6; a 0 is left out of the row), not column 16, which no preset fills (every preset unit fought at grade 0)
            GunEntity gun = RougeUnitOf(new RougeService.TeamGun(source, TableFields.U(preset, 17), preset.Id, level), owned);
            // No Preset/PresetId marking (A-257): every unit built with it vanished as soon as the battle began (CA-1-6 33605 / CA-1-8 33607 forced
            // units, also when the player put their own copy there, and the partner of the affection battle 42071), while the lent units of A-123/A-130/A-170,
            // built exactly like this without the marking, fight normally.
            gun.GunClass = Math.Max(gun.GunClass, GunService.ClassForLevel((int)level));
            if (costume != 0)
                gun.CostumeId = costume;
            // the stage's own skills of the preset (GunPresetData columns 9, 47, 48): the dice throws that score in DA-1-5 (精准稳掷 / 狂热豪掷 of presets
            // 3270501/3270502). Built with the doll's own skills the unit could never score and the stage could not be won (A-288).
            PresetLoadouts.AddOrUpdate(gun, LoadoutOf(preset, level));
            return gun;
        }

        /// <summary>The character of a 遗珍回收 preset: the account's own entry (its weapon, costume...) with the level and grade of the preset, or a bare entry when it does not own the character.</summary>
        /// <summary>
        /// The units of a PvP opponent (R-83): the dolls of their saved defence (a real account) or of the bot (PvpDummyData humanoid_id at its level),
        /// one per slot of the line-up, on the stage's defence points (StageConfigData.defend_birth_points, slot i = point i), facing the attacker.
        /// </summary>
        internal IReadOnlyList<byte[]> PvpEnemyUnits(uint uid, StageData stage, long opponentId)
        {
            List<byte[]> units = [];
            if (!nrtPvp.Opponents(nrtPvp.Load(uid)).TryGetValue(opponentId, out NrtPvpOpponent? opponent))
                return units;
            StageConfigData? config = tableService.GetTable<StageConfigData>().FirstOrDefault(row => row.StageId == stage.StageConfig);
            List<(uint Point, string Rotation)> points = [];
            foreach (string entry in (config is null ? "" : TableFields.S(config, 15)).Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] fields = entry.Split(':');
                if (uint.TryParse(fields[0], out uint point))
                    points.Add((point, fields.Length > 1 && fields[1].Length > 0 ? fields[1] : "(0.0, 180.0, 0.0)"));
            }

            List<GunEntity?> slots = [];
            if (opponent.Uid != 0)
            {
                NrtPvpService.State theirs = nrtPvp.Load((uint)opponent.Uid);
                PvpDefend? defend = nrtPvp.Defends(theirs).FirstOrDefault(d => d.MapId == opponent.MapId) ?? nrtPvp.Defends(theirs).FirstOrDefault();
                Dictionary<uint, GunEntity> owned = gunService.GetPlayerGuns((uint)opponent.Uid).GroupBy(g => g.GunId).ToDictionary(g => g.Key, g => g.First());
                foreach (uint gunId in defend?.NrtPvpDefend.FirstOrDefault()?.NrtPvpLineUp ?? [])
                    slots.Add(gunId != 0 && owned.TryGetValue(gunId, out GunEntity? gun) ? gun : null);
            }
            else if (tableService.GetTable<PvpDummyData>().FirstOrDefault(d => d.Id == opponent.DummyId) is { } bot)
            {
                foreach (uint gunId in bot.HumanoidId)
                    slots.Add(gunId == 0 ? null : new GunEntity { GunId = gunId, Level = (int)Math.Max(1u, bot.Level), Grade = 1, GunClass = 1, LoveLevel = 1,
                        TimeCreated = DateTime.UtcNow, PrivateTalentSkillItems = [0, 0, 0], PublicTalentSkillItems = [0, 0, 0], PublicTalentSkillItemsUid = [0, 0, 0], TalentTree = [] });
            }

            for (int i = 0; i < Math.Min(slots.Count, points.Count); i++)
                if (slots[i] is { } gun)
                    units.Add(BattleUnitBuilder.GunUnit(tableService, points[i].Point, gun.GunId, gun.ToProtoGunCharacter(), null, points[i].Rotation));
            return units;
        }

        /// <summary>CS_NrtPvpStart: the battle against an opponent of the list, on the stage of their map (NrtpvpMapData.barrier_id), with their defence as the enemy camp.</summary>
        public void StartNrtPvp(CS_NrtPvpStart request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            if (!nrtPvp.Opponents(nrtPvp.Load(uid)).TryGetValue(request.OpponentId, out NrtPvpOpponent? opponent))
            {
                connection.Refuse(MsgId.MsgCsNrtPvpStart, (HNINDAOJCKP)(-10008));
                return;
            }
            NrtpvpMapData? map = tableService.GetTable<NrtpvpMapData>().FirstOrDefault(m => m.Id == opponent.MapId)
                ?? tableService.GetTable<NrtpvpMapData>().FirstOrDefault(m => m.Id == nrtPvp.DefaultMap());
            uint stageId = request.StcStageId != 0 ? request.StcStageId : map?.BarrierId.FirstOrDefault() ?? 81002;
            StageData? stage = tableService.GetTable<StageData>().FirstOrDefault(row => row.Id == stageId);
            if (stage is null)
            {
                connection.Refuse(MsgId.MsgCsNrtPvpStart, (HNINDAOJCKP)(-10008));
                return;
            }
            StageBattle battle = CreateBattle(stage, request.IsAuto, request.Guns.Count > 0 ? request.Guns : null, connection,
                enemyUnits: PvpEnemyUnits(uid, stage, request.OpponentId));
            accountState.Set(uid, "stage.pending", new PendingStage(stage.Id, request.IsAuto, battle.Id, battle.RandomSeed, PvpOpponent: request.OpponentId));
            connection.Send(new SC_StageStart { Stage = battle });
            Log.Information("NrtPvp: account {Uid} attacks opponent {Opponent} (uid {OpponentUid}, bot {Bot}) on stage {Stage}.", uid, request.OpponentId, opponent.Uid, opponent.DummyId, stage.Id);
        }

        private GunEntity RougeUnitOf(RougeService.TeamGun member, GunEntity? owned) => new()
        {
            Id = owned?.Id ?? 0,
            GunId = member.GunId,
            Level = (int)Math.Max(1u, member.Level),
            Grade = member.Grade,
            GunClass = owned?.GunClass ?? 1,
            CostumeId = owned?.CostumeId ?? 0,
            CostumeParts = owned?.CostumeParts ?? 0,
            WeaponId = owned?.WeaponId ?? 0,
            LoveLevel = owned?.LoveLevel ?? 1,
            TimeCreated = owned?.TimeCreated ?? DateTime.UtcNow,
            PrivateTalentSkillItems = owned?.PrivateTalentSkillItems ?? [0, 0, 0],
            PublicTalentSkillItems = owned?.PublicTalentSkillItems ?? [0, 0, 0],
            PublicTalentSkillItemsUid = owned?.PublicTalentSkillItemsUid ?? [0, 0, 0],
            TalentTree = owned?.TalentTree ?? [],
        };

        /// <summary>The powers of the mods a weapon carries (A-78): one skill each with the numbers of its rank; two mods with the same power give the larger numbers once.</summary>
        private IReadOnlyList<(uint Skill, int[] Values)> ModSkillsOf(IEnumerable<uint> equippedIds, WeaponModEntity[] mods, Dictionary<string, ModRefineState> allRefine)
        {
            var skills = new Dictionary<uint, int[]>();
            foreach (uint id in equippedIds.Where(id => id != 0))
                if (mods.FirstOrDefault(m => m.Id == id) is { } mod && ModPower.SkillOf(tableService, mod, customPowerId: ModPolarity.From(allRefine, mod.Id).CustomPowerId) is { } power)
                    if (!skills.TryGetValue(power.Skill, out int[]? known) || known.Sum() < power.Values.Sum())
                        skills[power.Skill] = power.Values;

            return skills.Select(pair => (pair.Key, pair.Value)).ToList();
        }

        /// <summary>The affixes of the plugins in the six slots of the core of a character (A-75).</summary>
        private IReadOnlyList<uint> PluginAffixesOf(uint uid, uint gunId) => PluginsOf(uid, gunId).SelectMany(plugin => plugin.ACEIFDEGLMH).ToList();

        /// <summary>The plugins in the six slots of the core of a character.</summary>
        private IReadOnlyList<GunRemouldingPlugin> PluginsOf(uint uid, uint gunId)
        {
            ulong[] slots = RemouldingPlugins.SlotsOf(accountState, uid, gunId);
            return PluginInventory.Catalog(tableService, accountState, uid).RemouldingPlugins.Where(plugin => slots.Contains(plugin.Id)).ToList();
        }

        /// <summary>Guild battle enemy stat divisor (1 = normal official enemy levels/stats).</summary>
        public const uint GuildEnemyStatDivisor = 1u;

        /// <summary>
        /// Resolves the battle level for Guild stages. With <see cref="GuildEnemyStatDivisor"/> == 1 this returns the exact
        /// official <paramref name="baseLevel"/>; if raised later for solo tuning, maps via <c>RobotLevelData</c>.
        /// </summary>
        public static uint GuildBattleLevel(ITableService tables, uint baseLevel, uint divisor = GuildEnemyStatDivisor)
        {
            if (divisor <= 1u)
                return Math.Max(1u, baseLevel);

            uint MultiplierOf(uint lv)
            {
                RobotLevelData? row = tables.GetTable<RobotLevelData>().FirstOrDefault(r => TableFields.U(r, 1) == lv);
                if (row is null)
                    return 0;
                uint propId = TableFields.U(row, 2);
                IReadOnlyDictionary<int, int> stats = BattleUnitBuilder.RowByDevelopProperty(tables, propId);
                return stats.TryGetValue(1, out int pow) && pow > 0 ? (uint)pow : 0u;
            }

            uint origMult = MultiplierOf(Math.Max(1u, baseLevel));
            if (origMult == 0)
                return Math.Max(1u, baseLevel / divisor);
            uint target = Math.Max(1000u, origMult / divisor);
            uint bestLv = 1u;
            long bestDiff = long.MaxValue;
            foreach (RobotLevelData row in tables.GetTable<RobotLevelData>())
            {
                uint lv = TableFields.U(row, 1);
                if (lv == 0 || lv > baseLevel)
                    continue;
                uint m = MultiplierOf(lv);
                if (m == 0)
                    continue;
                long diff = Math.Abs((long)m - target);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestLv = lv;
                }
            }
            return bestLv;
        }

        /// <summary>TogetherGun/TogetherLevel: the character of a together-battle (affection event, A-55) that the client names in <c>StageOther.together</c>. HeroLevel/HeroChapterId: the enemy level a heroic chapter battle (英雄模式) scales to, named by the client in <c>StageOther.hero_chapter</c>.</summary>
        internal sealed record PendingStage(uint StageId, bool IsAuto, long BattleId = 0, long RandomSeed = 0, uint TogetherGun = 0, uint TogetherLevel = 0, uint RougePlan = 0, uint RougeNode = 0, bool Weekly = false, uint WeeklyId = 0, uint WeeklyBoss = 0, string? StartOther = null, uint HeroLevel = 0, uint HeroChapterId = 0, long PvpOpponent = 0, uint CafeStamina = 0, long CafeDay = 0);
        internal sealed record SavedLineup(List<uint> Lineup, List<uint> Sequence);


        // Borrowed (friend/preset) assistants of a stage: the account has no friends, so none are offered.
        public override void HandleStageAssistantRandom(CS_StageAssistantRandom request, Connection connection) =>
            connection.Send(new SC_StageAssistantRandom { StageId = request.StageId });

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, uint> StageOpSeq = new();

        /// <summary>Relay of a battle operation: the client simulates locally, so the operation is returned with the next sequence number.</summary>
        public override void HandleStageOp(CS_StageOp request, Connection connection)
        {
            uint seq = connection.Account is null ? 1 : StageOpSeq.AddOrUpdate(connection.Account.Uid, 1, (_, s) => s + 1);
            connection.Send(new SC_StageOp { Seq = seq, Op = request.Op, Timestamp = request.Timestamp });
        }
    }
}
