using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.GameServer.Services.Darkov;
using Serilog;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Rouge2 (烬墟轶闻 / RougeGame, plan 600004, season 4), aligned with official 4.0.5136 captures:
    /// - Persistent season progress (level, exp, talent points, cleared difficulties, unlocked talents, grade rewards, chip/precious collection).
    /// - Full opening flow: Difficulty -> Sect -> 3 Guns -> 3 Chips -> 3 Precious -> ConfirmStart -> Started (with SC_RougeGameUpdate + SC_RougeGameMapLayer).
    /// - Real branching layer maps built from Rouge2MapLibraryData & Rouge2NodeLibraryData (battle, elite, boss, event, shop, gun training/upgrade, gun recruit).
    /// - Full external battle buffs via StageOther.RougeV2 (LLNGDCKAAPD: sect points, active build/master skills, tag counts, precious, chips, sect).
    /// - Clean exit & settlement via CS_RougeFinish (plan 600004) using Rouge2SettlementData & Rouge2DifficultyData.
    /// </summary>
    public interface IRouge2Service : IGameService
    {
        bool IsPlan(uint plan);

        BKJNOBAKFDO BuildSeasonInfo(uint uid, uint plan);

        CCIBDHDDGCD? Run(uint uid, uint plan);

        void Opening(uint uid, CS_RougeGameOpening request, List<IMessage> replies);

        void Node(uint uid, CS_RougeGameNode request, List<IMessage> replies);

        void Option(uint uid, CS_RougeGameOption request, List<IMessage> replies);

        void NextLayer(uint uid, CS_RougeGameNextLayer request, List<IMessage> replies);

        SC_RougeGameMapLayer MapLayer(uint uid, CS_RougeGameMapLayer request);

        void ClaimCollectionReward(uint uid, CS_RougeGameCollectionReward request, List<IMessage> replies);

        HNINDAOJCKP? TakeGradeReward(uint uid, uint plan, IReadOnlyCollection<uint> ids, List<IMessage> messages, out List<uint> taken);

        HNINDAOJCKP? UnlockTalent(uint uid, uint plan, uint talentId, List<IMessage> messages, out List<uint> unlocked);

        HNINDAOJCKP? Finish(uint uid, uint plan, CDPCJHMOCPM reason, out SC_RougeFinish? result, List<IMessage> messages);

        HNINDAOJCKP? BeginBattle(uint uid, uint plan, uint nodeId, uint stageId);

        IReadOnlyList<RougeService.TeamGun> Team(uint uid, uint plan);

        LLNGDCKAAPD BuildBattleOther(uint uid, uint plan, uint nodeId);

        IReadOnlyList<uint> BattleBuffsFor(uint uid, uint plan);

        uint BattleLevelOf(uint uid, uint plan, uint nodeId);

        void EndBattle(uint uid, uint plan, uint nodeId, bool won, List<IMessage> push);

        void OnStageResult(uint uid, uint stageId, bool won, List<IMessage> push);
    }

    public sealed class Rouge2Service(
        ITableService tableService,
        IAccountStateService accountState,
        IGunService gunService,
        IRewardService rewardService) : IRouge2Service
    {
        public const uint PlanId = 600004;
        private const uint SeasonId = 4;
        private const int MaxLayers = 6;
        private const int OpeningGunCount = 3;
        private const int OpeningChipCount = 3;
        private const int OpeningPreciousCount = 3;
        private const uint OpeningGunPool = 9999;
        private const uint OpeningChipPool = 1010;
        private const uint OpeningPreciousPool = 40001;

        public bool IsPlan(uint plan) => plan == PlanId;

        public sealed class SeasonState
        {
            public List<uint> Cleared { get; set; } = [];
            public List<uint> Talents { get; set; } = [];
            public List<uint> GradeTaken { get; set; } = [];
            public Dictionary<uint, bool> ChipsCollected { get; set; } = [];
            public Dictionary<uint, bool> PreciousCollected { get; set; } = [];
            public Dictionary<uint, bool> EventsCollected { get; set; } = [];
            public uint Exp { get; set; }
            public uint TalentPoints { get; set; }
        }

        public sealed class ExtraEventState
        {
            public uint EventId { get; set; }
            public List<uint> PickedOptions { get; set; } = [];
            public bool Done { get; set; }
            public ExtraEventState? Child { get; set; }
        }

        public sealed class PendingOffer
        {
            public string Kind { get; set; } = string.Empty;
            public uint Pool { get; set; }
            public int Count { get; set; } = 3;
            public List<uint> FixedIds { get; set; } = [];
            public bool CanGiveUp { get; set; }
            public bool AllowRefresh { get; set; } = true;
        }

        public sealed class RunGun
        {
            public uint GunId { get; set; }
            public uint Grade { get; set; } = 3;
            public uint CostumeId { get; set; }
        }

        public sealed class ShopGoodState
        {
            public int Kind { get; set; } // 1=Chip, 2=Precious, 3=Item
            public uint SlotId { get; set; }
            public uint ItemId { get; set; }
            public uint Price { get; set; }
            public bool Sold { get; set; }
        }

        public sealed class MapNode
        {
            public uint Id { get; set; }
            public uint Depth { get; set; }
            public List<uint> NextIds { get; set; } = [];
            public uint Type { get; set; } // 1=normal, 2=elite, 3=boss, 4=final_boss, 5=event, 6=shop, 7=gun_training, 8=challenge, 9=gun_get
            public uint Pool { get; set; }
            public bool Done { get; set; }
            public uint BattleId { get; set; }
            public uint StageId { get; set; }
            public bool BattleOpen { get; set; }
            public bool BattleWin { get; set; }
            public bool BattleRewardGiven { get; set; }
            public uint EventId { get; set; }
            public List<uint> EventOptions { get; set; } = [];
            public List<uint> EventPickedOptions { get; set; } = [];
            public bool EventDone { get; set; }
            public ExtraEventState? ExtraEvent { get; set; }
            public List<ShopGoodState> ShopGoods { get; set; } = [];
            public uint ShopRefreshCount { get; set; }
            public bool ShopClosed { get; set; }
            public bool GunPicked { get; set; }
            public uint UpgradeCount { get; set; }
            public Dictionary<uint, uint> UpgradedGuns { get; set; } = [];
        }

        public sealed class MapLayerData
        {
            public uint TemplateId { get; set; }
            public List<MapNode> Nodes { get; set; } = [];
        }

        public sealed class State
        {
            public uint Plan { get; set; } = PlanId;
            public long RoomId { get; set; }
            public int Phase { get; set; } = (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseDifficulty;
            public uint Difficulty { get; set; } = 1;
            public List<uint> DifficultyArgs { get; set; } = [];
            public uint Sect { get; set; }
            public List<uint> OpeningGuns { get; set; } = [];
            public List<uint> OpeningChips { get; set; } = [];
            public List<uint> OpeningPrecious { get; set; } = [];
            public List<RunGun> Guns { get; set; } = [];
            public List<uint> Chips { get; set; } = [];
            public List<uint> Precious { get; set; } = [];
            public Dictionary<uint, uint> SectPoints { get; set; } = [];
            public uint ShopCoins { get; set; }
            public uint GradePoints { get; set; }
            public string OfferKind { get; set; } = string.Empty;
            public uint OfferPool { get; set; }
            public int OfferCount { get; set; } = 3;
            public List<uint> Offer { get; set; } = [];
            public uint OfferRefreshNum { get; set; }
            public bool OfferCanGiveUp { get; set; }
            public bool OfferBattleOpened { get; set; }
            public List<PendingOffer> OfferQueue { get; set; } = [];
            public uint PendingEventBattleId { get; set; }
            public uint PendingEventStageId { get; set; }
            public uint NextEffectSeq { get; set; } = 10000;
            public uint BonusOfferRefresh { get; set; }
            public uint ShopDiscountPermille { get; set; }
            public uint BattleCoinBonusPermille { get; set; }
            public uint ExtraBattleChipOffers { get; set; }
            public uint ExtraBattleChipPool { get; set; }
            public uint ExtraBattleChipBuffSeq { get; set; }
            public uint ExtraBattleChipBuffId { get; set; }
            public Dictionary<uint, uint> SlgBuffs { get; set; } = [];
            public uint Layer { get; set; }
            public List<MapLayerData> Layers { get; set; } = [];
            public uint CurrentNode { get; set; }
            public long StartTime { get; set; }
            public long ConfirmedTime { get; set; }
        }

        private static string RunKey(uint plan) => $"rouge2.{plan}";
        private static string SeasonKey(uint plan) => $"rouge2.season.{plan}";

        private State? LoadRun(uint uid, uint plan) => accountState.Get<State>(uid, RunKey(plan));
        private void SaveRun(uint uid, State? state, uint plan) => accountState.Set(uid, RunKey(plan), state);

        private SeasonState LoadSeason(uint uid, uint plan) => accountState.Get<SeasonState>(uid, SeasonKey(plan)) ?? new SeasonState();
        private void SaveSeason(uint uid, uint plan, SeasonState season) => accountState.Set(uid, SeasonKey(plan), season);

        private IEnumerable<T> Rows<T>() where T : IMessage<T>, new() => tableService.GetTable<T>();

        // ---------------------------------------------------------------- season / grade / talent

        private List<(uint Id, uint Level, uint Exp, IReadOnlyList<(uint Key, uint Value)> Rewards)> GradeRows() =>
            Rows<Rouge2GradeData>()
                .Select(r => (r.Id, Level: TableFields.U(r, 2), Exp: TableFields.U(r, 4), Rewards: TableFields.Map(r, 5)))
                .OrderBy(x => x.Level)
                .ToList();

        private (uint Level, uint ExpInLevel) LevelAndExpOf(uint totalExp)
        {
            uint level = 0;
            uint spent = 0;
            foreach ((_, uint rowLevel, uint need, _) in GradeRows())
            {
                if (need == 0 || spent + need > totalExp)
                    break;
                spent += need;
                level = rowLevel;
            }
            return (level, totalExp - spent);
        }

        public BKJNOBAKFDO BuildSeasonInfo(uint uid, uint plan)
        {
            lock (AccountLock.For(uid))
            {
                SeasonState season = LoadSeason(uid, plan);
                (uint level, uint expInLevel) = LevelAndExpOf(season.Exp);
                var barrack = new Barrack();
                foreach ((uint cid, bool val) in season.ChipsCollected)
                    barrack.IHOAILNKNNE[cid] = val;
                foreach ((uint pid, bool val) in season.PreciousCollected)
                    barrack.JGNJBEEBDPM[pid] = val;
                foreach ((uint eid, bool val) in season.EventsCollected)
                    barrack.LIMKACAINNP[eid] = val;

                return new BKJNOBAKFDO
                {
                    SeasonId = SeasonId,
                    LLCCGNFALPF = { season.Cleared },
                    HFKBNKKKCAP = { season.Talents },
                    PJENNLFCFOI = { season.GradeTaken },
                    OEPHLBHMBCM = barrack,
                    Level = level,
                    BJAGNIJOBIL = season.TalentPoints,
                    Exp = expInLevel,
                };
            }
        }

        /// <summary>Sum of <c>Rouge2TalentData</c> col 9 ({effectType: value}) across all unlocked season talents (6=free shop refresh, 8=opening guns, 9=opening chips, 10=opening precious, 12=battle coin %).</summary>
        private uint TalentBonus(SeasonState season, uint effectType)
        {
            if (season.Talents.Count == 0)
                return 0;
            HashSet<uint> active = season.Talents.ToHashSet();
            return (uint)Rows<Rouge2TalentData>()
                .Where(r => active.Contains(TableFields.U(r, 1)))
                .SelectMany(r => TableFields.Map(r, 9))
                .Where(kv => kv.Key == effectType)
                .Sum(kv => (long)kv.Value);
        }

        public void ClaimCollectionReward(uint uid, CS_RougeGameCollectionReward request, List<IMessage> replies)
        {
            lock (AccountLock.For(uid))
            {
                SeasonState season = LoadSeason(uid, request.PlanId);
                Dictionary<uint, Rouge2PreciousData> preciousTbl = Rows<Rouge2PreciousData>().ToDictionary(r => r.Id);
                Dictionary<uint, Rouge2EventData> eventTbl = Rows<Rouge2EventData>().ToDictionary(r => TableFields.U(r, 1));
                var push = new List<IMessage>();
                using (RewardDrops drops = RewardDrops.Begin())
                {
                    foreach (IADFELFDNEJ entry in request.CDLEKMIMBEP)
                    {
                        foreach (uint id in entry.MPBPMJOCFFM.Keys)
                        {
                            if (entry.ACGLBIIEJEB == IADFELFDNEJ.Types.LKMJIJNNLDF.CollectionChip)
                            {
                                if (season.ChipsCollected.TryGetValue(id, out bool unclaimed) && unclaimed)
                                    rewardService.Grant(uid, 2, 500, push);
                                season.ChipsCollected[id] = false;
                            }
                            else if (entry.ACGLBIIEJEB == IADFELFDNEJ.Types.LKMJIJNNLDF.CollectionPrecious)
                            {
                                if (season.PreciousCollected.TryGetValue(id, out bool unclaimed) && unclaimed)
                                {
                                    if (preciousTbl.TryGetValue(id, out Rouge2PreciousData? pr))
                                    {
                                        var rewMap = TableFields.Map(pr, 9);
                                        if (rewMap.Count > 0)
                                            foreach ((uint item, uint cnt) in rewMap)
                                                if (item != 0 && cnt > 0)
                                                    rewardService.Grant(uid, item, (int)cnt, push);
                                        else
                                            rewardService.Grant(uid, 2, 1000, push);
                                    }
                                    else
                                        rewardService.Grant(uid, 2, 1000, push);
                                }
                                season.PreciousCollected[id] = false;
                            }
                            else if (entry.ACGLBIIEJEB == IADFELFDNEJ.Types.LKMJIJNNLDF.CollectionEvent)
                            {
                                if (season.EventsCollected.TryGetValue(id, out bool unclaimed) && unclaimed)
                                {
                                    if (eventTbl.TryGetValue(id, out Rouge2EventData? ev))
                                    {
                                        var rewMap = TableFields.Map(ev, 13);
                                        if (rewMap.Count > 0)
                                            foreach ((uint item, uint cnt) in rewMap)
                                                if (item != 0 && cnt > 0)
                                                    rewardService.Grant(uid, item, (int)cnt, push);
                                        else
                                            rewardService.Grant(uid, 2, 1000, push);
                                    }
                                    else
                                        rewardService.Grant(uid, 2, 1000, push);
                                }
                                season.EventsCollected[id] = false;
                            }
                        }
                    }
                    drops.Finish(push);
                }
                SaveSeason(uid, request.PlanId, season);
                replies.Add(new SC_RougeGameCollectionReward());
                replies.AddRange(push);
            }
        }

        public HNINDAOJCKP? TakeGradeReward(uint uid, uint plan, IReadOnlyCollection<uint> ids, List<IMessage> messages, out List<uint> taken)
        {
            taken = [];
            if (!IsPlan(plan))
                return HNINDAOJCKP.RougeTakeGradeRewardSeason;

            lock (AccountLock.For(uid))
            {
                SeasonState season = LoadSeason(uid, plan);
                (uint level, _) = LevelAndExpOf(season.Exp);
                var rows = GradeRows().ToDictionary(r => r.Id);
                foreach (uint id in ids.Distinct())
                {
                    if (!rows.TryGetValue(id, out var row))
                        return HNINDAOJCKP.RougeTakeGradeRewardSeason;
                    if (row.Level > level)
                        return HNINDAOJCKP.RougeTakeGradeRewardLevel;
                    if (season.GradeTaken.Contains(id))
                        return HNINDAOJCKP.RougeTakeGradeRewardPicked;
                    foreach ((uint item, uint count) in row.Rewards)
                        if (item != 0 && count > 0)
                            rewardService.Grant(uid, item, (int)count, messages);
                    season.GradeTaken.Add(id);
                    taken.Add(id);
                }
                SaveSeason(uid, plan, season);
                return null;
            }
        }

        public HNINDAOJCKP? UnlockTalent(uint uid, uint plan, uint talentId, List<IMessage> messages, out List<uint> unlocked)
        {
            unlocked = [];
            if (!IsPlan(plan))
                return HNINDAOJCKP.RougeUnlockTalentSeason;

            lock (AccountLock.For(uid))
            {
                SeasonState season = LoadSeason(uid, plan);
                unlocked = season.Talents;
                Rouge2TalentData? row = Rows<Rouge2TalentData>().FirstOrDefault(r => TableFields.U(r, 1) == talentId);
                if (row is null)
                    return HNINDAOJCKP.RougeUnlockTalentSeasonCfg;
                if (season.Talents.Contains(talentId))
                    return HNINDAOJCKP.RougeUnlockTalentUnlocked;
                // Rouge2TalentData col 13 is a repeated/packed prerequisite list (e.g. [2,3], [10,11,12]); check ALL listed prerequisites!
                IReadOnlyList<uint> pres = TableFields.List(row, 13);
                if (pres.Count == 0 && TableFields.U(row, 13) is var singlePre and not 0)
                    pres = [singlePre];
                if (pres.Any(pre => pre != 0 && !season.Talents.Contains(pre)))
                    return HNINDAOJCKP.RougeUnlockTalentLocked;
                uint cost = TableFields.U(row, 11);
                if (season.TalentPoints < cost)
                    return HNINDAOJCKP.ItemNotEnough;

                season.TalentPoints -= cost;
                season.Talents.Add(talentId);
                SaveSeason(uid, plan, season);
                unlocked = season.Talents;
                messages.Add(new SC_RougeGameUpdate { PlanId = plan, TalentPoint = season.TalentPoints });
                Log.Information("Rouge2: account {Uid} unlocked talent {Talent} (cost {Cost}, remaining {Pts}).", uid, talentId, cost, season.TalentPoints);
                return null;
            }
        }

        // ---------------------------------------------------------------- preset / build helpers

        private uint OwnedGrade(uint uid, uint gunId) =>
            gunService.GetPlayerGuns(uid).FirstOrDefault(g => g.GunId == gunId)?.Grade ?? 0;

        private uint OwnedCostume(uint uid, uint gunId) =>
            gunService.GetPlayerGuns(uid).FirstOrDefault(g => g.GunId == gunId)?.CostumeId ?? 0;

        private (uint Grade, uint PresetId, uint Level, uint UpgradeCost) PresetInfoOf(uint gunId, uint desiredGrade)
        {
            Rouge2PresetByGunIdData? link = Rows<Rouge2PresetByGunIdData>().FirstOrDefault(r => TableFields.U(r, 1) == gunId);
            var presets = Rows<Rouge2PresetData>().ToDictionary(r => r.Id);
            List<(uint Grade, uint PresetId, uint Cost)> list = (link is null ? [] : TableFields.List(link, 2))
                .Where(presets.ContainsKey)
                .Select(id => (Grade: TableFields.U(presets[id], 3), PresetId: TableFields.U(presets[id], 4), Cost: TableFields.U(presets[id], 5)))
                .OrderBy(e => e.Grade)
                .ToList();
            if (list.Count == 0)
            {
                list = Rows<Rouge2PresetData>()
                    .Where(r => TableFields.U(r, 2) == gunId)
                    .Select(r => (Grade: TableFields.U(r, 3), PresetId: TableFields.U(r, 4), Cost: TableFields.U(r, 5)))
                    .OrderBy(e => e.Grade)
                    .ToList();
            }
            if (list.Count == 0)
                return (Math.Max(3u, desiredGrade), 0u, 35u, 40u);

            uint target = Math.Max(3u, desiredGrade);
            var chosen = list.Any(e => e.Grade == target)
                ? list.First(e => e.Grade == target)
                : target > list[^1].Grade ? list[^1] : list.First(e => e.Grade >= target);
            GunPresetData? gp = Rows<GunPresetData>().FirstOrDefault(r => r.Id == chosen.PresetId);
            uint lv = gp is null ? 35u : Math.Max(1u, TableFields.U(gp, 6));
            return (chosen.Grade, chosen.PresetId, lv, chosen.Cost == 0 ? 40u : chosen.Cost);
        }

        private StageEnemy ToStageEnemy(RunGun g)
        {
            var e = new StageEnemy { GunId = g.GunId, MNNKMKJFABP = g.Grade };
            if (g.CostumeId != 0) e.CostumeId = g.CostumeId;
            return e;
        }

        private void AddGunToRun(uint uid, State state, uint gunId, List<IMessage> replies)
        {
            if (state.Guns.Any(g => g.GunId == gunId))
                return;
            uint startGrade = Math.Max(3u, OwnedGrade(uid, gunId));
            var (grade, _, _, _) = PresetInfoOf(gunId, startGrade);
            var rg = new RunGun { GunId = gunId, Grade = grade, CostumeId = OwnedCostume(uid, gunId) };
            state.Guns.Add(rg);
            replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, GunAddtion = ToStageEnemy(rg) });

            // Rouge2GunData col 6 = build tags; first build gets +55 points (matching official Capture #7 [1084]/[1088]/[1092])
            Rouge2GunData? gRow = Rows<Rouge2GunData>().FirstOrDefault(r => TableFields.U(r, 2) == gunId);
            uint buildId = gRow is null ? 0 : TableFields.List(gRow, 6).FirstOrDefault();
            if (buildId == 0) buildId = state.Sect;
            if (buildId != 0)
                AddSectPoints(state, buildId, 55, replies);
        }

        private void RecordEventCollected(uint uid, uint plan, uint eventId)
        {
            if (eventId == 0) return;
            SeasonState season = LoadSeason(uid, plan);
            if (!season.EventsCollected.ContainsKey(eventId))
            {
                season.EventsCollected[eventId] = true;
                SaveSeason(uid, plan, season);
            }
        }

        private void AddChipToRun(uint uid, State state, uint chipId, List<IMessage> replies, List<PendingOffer>? batch = null)
        {
            if (chipId == 0)
                return;
            state.Chips.Add(chipId);
            SeasonState season = LoadSeason(uid, state.Plan);
            if (!season.ChipsCollected.ContainsKey(chipId))
            {
                season.ChipsCollected[chipId] = true;
                SaveSeason(uid, state.Plan, season);
            }
            replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ChipAddition = chipId });

            Rouge2ChipData? cRow = Rows<Rouge2ChipData>().FirstOrDefault(r => r.Id == chipId);
            if (cRow is not null)
            {
                if (state.Phase == (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseStarted)
                {
                    uint chipBuffId = TableFields.U(cRow, 6);
                    if (chipBuffId != 0)
                        ApplyBuff(uid, state, null, chipBuffId, PLMNJEJEIAJ.Types.INMBPHKMPBM.SourceChip, replies, batch ?? []);
                }
                uint buildId = TableFields.U(cRow, 7);
                uint pts = TableFields.U(cRow, 8);
                if (buildId != 0 && pts > 0)
                    AddSectPoints(state, buildId, pts, replies);
            }
        }

        private bool RemoveChipFromRun(State state, uint chipId, List<IMessage> replies)
        {
            if (!state.Chips.Remove(chipId))
                return false;
            replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ChipDelete = chipId });
            Rouge2ChipData? cRow = Rows<Rouge2ChipData>().FirstOrDefault(r => r.Id == chipId);
            if (cRow is not null)
            {
                uint buildId = TableFields.U(cRow, 7);
                uint pts = TableFields.U(cRow, 8);
                if (buildId != 0 && pts > 0 && state.SectPoints.TryGetValue(buildId, out uint cur))
                {
                    uint next = cur > pts ? cur - pts : 0u;
                    state.SectPoints[buildId] = next;
                    replies.Add(new SC_RougeGameUpdate
                    {
                        PlanId = state.Plan,
                        SectPointUpdate = new SC_RougeGameUpdate.Types.PCGGEDCGDLC { IJPNIFKPALL = buildId, MDGOABKAJDK = next },
                    });
                }
            }
            return true;
        }

        private void AddPreciousToRun(uint uid, State state, uint preciousId, List<IMessage> replies, List<PendingOffer>? batch = null, bool triggerEffects = false, bool allowOffersRefresh = true)
        {
            if (preciousId == 0)
                return;
            state.Precious.Add(preciousId);
            SeasonState season = LoadSeason(uid, state.Plan);
            if (!season.PreciousCollected.ContainsKey(preciousId))
            {
                season.PreciousCollected[preciousId] = true;
                SaveSeason(uid, state.Plan, season);
            }
            replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, PreciousAddition = preciousId });

            if (triggerEffects)
                TriggerPreciousBuffs(uid, state, preciousId, replies, batch ?? [], allowOffersRefresh);
        }

        private void TriggerPreciousBuffs(uint uid, State state, uint preciousId, List<IMessage> replies, List<PendingOffer> batch, bool allowOffersRefresh)
        {
            Rouge2PreciousData? pr = Rows<Rouge2PreciousData>().FirstOrDefault(r => r.Id == preciousId);
            if (pr is null)
                return;
            List<uint> buffIds = TableFields.List(pr, 6).Where(x => x != 0).ToList();
            if (buffIds.Count == 0 && TableFields.U(pr, 6) is var single and not 0)
                buffIds.Add(single);
            foreach (uint bid in buffIds)
                ApplyBuff(uid, state, null, bid, PLMNJEJEIAJ.Types.INMBPHKMPBM.SourcePrecious, replies, batch, allowOffersRefresh);
        }

        private static void AddSectPoints(State state, uint buildId, uint delta, List<IMessage> replies)
        {
            if (buildId == 0 || delta == 0) return;
            uint cur = state.SectPoints.GetValueOrDefault(buildId) + delta;
            state.SectPoints[buildId] = cur;
            replies.Add(new SC_RougeGameUpdate
            {
                PlanId = state.Plan,
                SectPointUpdate = new SC_RougeGameUpdate.Types.PCGGEDCGDLC { IJPNIFKPALL = buildId, MDGOABKAJDK = cur },
            });
        }

        // ---------------------------------------------------------------- offer helpers

        private static uint PickWeighted(IReadOnlyList<(uint Id, uint Weight)> candidates)
        {
            if (candidates.Count == 0)
                return 0;
            ulong total = 0;
            foreach ((_, uint w) in candidates)
                total += Math.Max(1u, w);
            ulong roll = (ulong)Random.Shared.NextInt64(0, (long)Math.Max(1ul, total));
            foreach ((uint id, uint w) in candidates)
            {
                ulong weight = Math.Max(1u, w);
                if (roll < weight)
                    return id;
                roll -= weight;
            }
            return candidates[^1].Id;
        }

        /// <summary>
        /// Per-BuildId weight multipliers (percent, base 100) matching official Capture #7 [1093..1160] (~73% chosen-sect match):
        /// chosen sect (+400%), owned chips of same build (+100%/chip, cap +400%), squad dolls matching build (+40%/doll, cap +160%),
        /// and universal chips build=0 (+50%).
        /// </summary>
        private Dictionary<uint, uint> BuildWeightPct(State state)
        {
            Dictionary<uint, uint> chipBuild = Rows<Rouge2ChipData>().ToDictionary(r => r.Id, r => TableFields.U(r, 7));
            Dictionary<uint, uint> ownedCounts = [];
            foreach (uint cid in state.Chips)
                if (chipBuild.TryGetValue(cid, out uint b) && b != 0)
                    ownedCounts[b] = ownedCounts.GetValueOrDefault(b) + 1;

            HashSet<uint> squadGuns = state.Guns.Select(g => g.GunId).ToHashSet();
            Dictionary<uint, uint> dollMatches = [];
            foreach (Rouge2GunData gRow in Rows<Rouge2GunData>())
            {
                if (!squadGuns.Contains(TableFields.U(gRow, 2)))
                    continue;
                IReadOnlyList<uint> builds = TableFields.List(gRow, 6);
                if (builds.Count == 0 && TableFields.U(gRow, 6) is var single and not 0)
                    builds = [single];
                foreach (uint b in builds.Distinct())
                    if (b != 0)
                        dollMatches[b] = dollMatches.GetValueOrDefault(b) + 1;
            }

            Dictionary<uint, uint> pct = new() { [0] = 150u };
            HashSet<uint> allBuilds = ownedCounts.Keys.Concat(dollMatches.Keys).ToHashSet();
            if (state.Sect != 0)
                allBuilds.Add(state.Sect);
            foreach (uint b in allBuilds)
            {
                uint bonus = (b == state.Sect ? 400u : 0u)
                           + Math.Min(400u, ownedCounts.GetValueOrDefault(b) * 100u)
                           + Math.Min(160u, dollMatches.GetValueOrDefault(b) * 40u);
                pct[b] = 100u + bonus;
            }
            return pct;
        }

        private List<uint> PickWeightedChips(State state, uint poolId, int count, IEnumerable<uint> exclude)
        {
            HashSet<uint> skip = exclude.ToHashSet();
            Dictionary<uint, uint> buildPct = BuildWeightPct(state);
            Dictionary<uint, uint> chipBuild = Rows<Rouge2ChipData>().ToDictionary(r => r.Id, r => TableFields.U(r, 7));

            List<uint> pool = Rows<Rouge2ChipPoolData>()
                .Where(r => TableFields.U(r, 2) == poolId && (state.Sect == 0 || TableFields.U(r, 3) == state.Sect))
                .Select(r => TableFields.U(r, 4))
                .Where(id => id != 0)
                .Distinct()
                .ToList();
            if (pool.Count == 0)
                pool = Rows<Rouge2ChipPoolData>().Where(r => TableFields.U(r, 2) == poolId).Select(r => TableFields.U(r, 4)).Where(id => id != 0).Distinct().ToList();
            if (pool.Count == 0)
                pool = Rows<Rouge2ChipData>().Select(r => r.Id).ToList();

            List<uint> fresh = pool.Where(id => !skip.Contains(id)).ToList();
            List<uint> source = fresh.Count >= count ? fresh : pool;
            var candidates = source.Select(id => (Id: id, Weight: buildPct.GetValueOrDefault(chipBuild.GetValueOrDefault(id), 100u))).ToList();

            var picked = new List<uint>();
            while (picked.Count < count && candidates.Count > 0)
            {
                uint id = PickWeighted(candidates);
                picked.Add(id);
                candidates.RemoveAll(c => c.Id == id);
            }
            return picked;
        }

        private List<uint> PickWeightedGuns(State state, uint poolId, int count, IEnumerable<uint> exclude)
        {
            HashSet<uint> skip = exclude.ToHashSet();
            Dictionary<uint, uint> buildPct = BuildWeightPct(state);
            Dictionary<uint, List<uint>> gunBuilds = [];
            foreach (Rouge2GunData gRow in Rows<Rouge2GunData>())
            {
                uint gid = TableFields.U(gRow, 2);
                if (gid == 0) continue;
                List<uint> bs = TableFields.List(gRow, 6).Where(b => b != 0).Distinct().ToList();
                if (bs.Count == 0 && TableFields.U(gRow, 6) is var single and not 0)
                    bs = [single];
                gunBuilds[gid] = bs;
            }

            List<uint> pool = Rows<Rouge2GunPoolData>()
                .Where(r => TableFields.U(r, 2) == poolId && (state.Sect == 0 || TableFields.U(r, 3) == state.Sect))
                .Select(r => TableFields.U(r, 4))
                .Where(id => id != 0)
                .Distinct()
                .ToList();
            if (pool.Count == 0)
                pool = Rows<Rouge2GunPoolData>().Where(r => TableFields.U(r, 2) == poolId).Select(r => TableFields.U(r, 4)).Where(id => id != 0).Distinct().ToList();
            if (pool.Count == 0)
                pool = Rows<Rouge2GunData>().Select(r => TableFields.U(r, 2)).Where(id => id != 0).Distinct().ToList();

            List<uint> fresh = pool.Where(id => !skip.Contains(id)).ToList();
            List<uint> source = fresh.Count >= count ? fresh : pool;
            var candidates = source.Select(gid =>
            {
                uint w = 100u;
                if (gunBuilds.TryGetValue(gid, out List<uint>? bs) && bs.Count > 0)
                    w = bs.Max(b => buildPct.GetValueOrDefault(b, 100u));
                return (Id: gid, Weight: w);
            }).ToList();

            var picked = new List<uint>();
            while (picked.Count < count && candidates.Count > 0)
            {
                uint id = PickWeighted(candidates);
                picked.Add(id);
                candidates.RemoveAll(c => c.Id == id);
            }
            return picked;
        }

        private List<uint> PickRandom(IEnumerable<uint> pool, int count, IEnumerable<uint> exclude)
        {
            HashSet<uint> skip = exclude.ToHashSet();
            List<uint> candidates = pool.Where(id => id != 0 && !skip.Contains(id)).Distinct().ToList();
            if (candidates.Count < count)
                candidates = pool.Where(id => id != 0).Distinct().ToList();
            return candidates.OrderBy(_ => Random.Shared.Next()).Take(count).ToList();
        }

        private static uint NextSeq(State state)
        {
            if (state.NextEffectSeq < 10000) state.NextEffectSeq = 10000;
            return state.NextEffectSeq++;
        }

        private uint RefreshAllowance(uint uid, State state)
        {
            if (state.Phase != (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseStarted)
                return 0;
            return TalentBonus(LoadSeason(uid, state.Plan), 11) + state.BonusOfferRefresh;
        }

        private static void ClearActiveOffer(State state)
        {
            state.OfferKind = string.Empty;
            state.OfferPool = 0;
            state.OfferCount = 3;
            state.Offer = [];
            state.OfferRefreshNum = 0;
            state.OfferCanGiveUp = false;
            state.OfferBattleOpened = false;
        }

        private void ActivateOffer(uint uid, State state, PendingOffer pending, IEnumerable<uint>? extraExclude = null, uint? overrideRefreshNum = null)
        {
            ClearActiveOffer(state);
            state.OfferKind = pending.Kind;
            state.OfferPool = pending.Pool;
            state.OfferCount = Math.Max(1, pending.Count);
            state.OfferCanGiveUp = pending.CanGiveUp;
            uint defaultRefresh = pending.Kind switch
            {
                "gun" or "chip" or "precious" => pending.AllowRefresh ? RefreshAllowance(uid, state) : 0u,
                "buff" => pending.AllowRefresh && state.OfferCount > 1 ? RefreshAllowance(uid, state) : 0u,
                _ => 0u,
            };
            state.OfferRefreshNum = overrideRefreshNum ?? defaultRefresh;
            IEnumerable<uint> extra = extraExclude ?? [];

            switch (pending.Kind)
            {
                case "gun":
                {
                    uint p = pending.Pool != 0 ? pending.Pool : OpeningGunPool;
                    state.OfferPool = p;
                    state.Offer = PickWeightedGuns(state, p, state.OfferCount, state.Guns.Select(g => g.GunId).Concat(extra));
                    break;
                }
                case "chip":
                {
                    uint p = pending.Pool != 0 ? pending.Pool : OpeningChipPool;
                    state.OfferPool = p;
                    state.Offer = PickWeightedChips(state, p, state.OfferCount, state.Chips.Concat(extra));
                    break;
                }
                case "precious":
                {
                    uint p = pending.Pool != 0 ? pending.Pool : OpeningPreciousPool;
                    state.OfferPool = p;
                    var poolPrecious = Rows<Rouge2PreciousPoolData>().Where(r => TableFields.U(r, 2) == p).Select(r => TableFields.U(r, 3)).ToList();
                    if (poolPrecious.Count == 0)
                        poolPrecious = Rows<Rouge2PreciousData>().Select(r => r.Id).ToList();
                    state.Offer = PickRandom(poolPrecious, state.OfferCount, state.Precious.Concat(extra));
                    break;
                }
                case "buff":
                {
                    var poolEntries = RawTables.Rows("Rouge2BuffPoolData")
                        .Where(r => (uint)r.U(2) == pending.Pool)
                        .Select(r => (uint)r.U(1))
                        .Where(id => id != 0)
                        .ToList();
                    if (poolEntries.Count == 0)
                        poolEntries = RawTables.Rows("Rouge2BuffPoolData").Select(r => (uint)r.U(1)).Where(id => id != 0).Take(10).ToList();
                    state.Offer = PickRandom(poolEntries, state.OfferCount, extra);
                    break;
                }
                case "battle":
                case "event":
                case "gun_upgrade":
                    state.Offer = [.. pending.FixedIds];
                    break;
                default:
                    ClearActiveOffer(state);
                    break;
            }
        }

        private void EnqueueFrontAndActivate(uint uid, State state, List<PendingOffer> batch)
        {
            ClearActiveOffer(state);
            if (batch.Count > 0)
                state.OfferQueue.InsertRange(0, batch);
            if (state.OfferQueue.Count > 0)
            {
                PendingOffer next = state.OfferQueue[0];
                state.OfferQueue.RemoveAt(0);
                ActivateOffer(uid, state, next);
            }
        }

        private void SetOffer(uint uid, State state, string kind, uint poolId = 0, bool allowRefresh = false)
        {
            state.OfferQueue.Clear();
            if (string.IsNullOrEmpty(kind))
            {
                ClearActiveOffer(state);
                return;
            }
            ActivateOffer(uid, state, new PendingOffer { Kind = kind, Pool = poolId, Count = 3, AllowRefresh = allowRefresh });
        }

        private LIPIBCHIEDC? OfferProto(uint uid, State state)
        {
            if (string.IsNullOrEmpty(state.OfferKind) || state.Offer.Count == 0)
                return null;
            LIPIBCHIEDC option = new()
            {
                RefreshNum = state.OfferRefreshNum,
                PMKLMGFKBLG = state.OfferCanGiveUp,
            };
            switch (state.OfferKind)
            {
                case "gun":
                {
                    var guns = new LIPIBCHIEDC.Types.GENCFMKMIMN { CAOJBLLLBIB = state.OfferPool != 0 ? state.OfferPool : OpeningGunPool };
                    foreach (uint id in state.Offer)
                    {
                        uint grade = Math.Max(3u, OwnedGrade(uid, id));
                        var (g, _, _, _) = PresetInfoOf(id, grade);
                        var se = new StageEnemy { GunId = id, MNNKMKJFABP = g };
                        uint cos = OwnedCostume(uid, id);
                        if (cos != 0) se.CostumeId = cos;
                        guns.NDKGOAHEAMJ.Add(se);
                    }
                    option.Guns = guns;
                    break;
                }
                case "chip":
                {
                    var chips = new LIPIBCHIEDC.Types.NMDHLNDFMLH { CAOJBLLLBIB = state.OfferPool != 0 ? state.OfferPool : OpeningChipPool };
                    chips.KHCOBICFFMB.AddRange(state.Offer);
                    option.Chips = chips;
                    break;
                }
                case "precious":
                {
                    var precious = new LIPIBCHIEDC.Types.MonsterInfo { CAOJBLLLBIB = state.OfferPool != 0 ? state.OfferPool : OpeningPreciousPool };
                    precious.DCOABIJHPBO.AddRange(state.Offer);
                    option.Precious = precious;
                    break;
                }
                case "buff":
                {
                    var buff = new LIPIBCHIEDC.Types.GECAOHLMKAN { CAOJBLLLBIB = state.OfferPool };
                    buff.GAHKOGOCKLE.AddRange(state.Offer);
                    option.Buff = buff;
                    break;
                }
                case "battle":
                {
                    option.Battle = new LIPIBCHIEDC.Types.IKOCIJGHLPL
                    {
                        BattleId = state.Offer[0],
                        PMEDDDCJKNE = state.OfferBattleOpened,
                    };
                    break;
                }
                case "event":
                {
                    option.Event = new LIPIBCHIEDC.Types.KBGHOGABCAO
                    {
                        EventId = state.Offer[0],
                        PPKOENOLCIO = true,
                    };
                    break;
                }
                case "gun_upgrade":
                {
                    option.Upgrade = new LIPIBCHIEDC.Types.HIHCNDEKCEM
                    {
                        OFKCLHDIOOI = state.Offer[0],
                    };
                    break;
                }
                default:
                    return null;
            }
            return option;
        }

        // ---------------------------------------------------------------- unified Rouge2BuffData -> Rouge2EffectData engine

        private static ExtraEventState? FindActiveExtraEvent(MapNode? node, uint targetEventId)
        {
            ExtraEventState? cur = node?.ExtraEvent;
            ExtraEventState? lastUnfinished = null;
            while (cur is not null)
            {
                if (!cur.Done)
                {
                    if (targetEventId != 0 && cur.EventId == targetEventId)
                        return cur;
                    lastUnfinished = cur;
                }
                cur = cur.Child;
            }
            return lastUnfinished;
        }

        private static void AttachExtraEvent(MapNode? node, uint subEventId)
        {
            if (node is null || subEventId == 0)
                return;
            var next = new ExtraEventState { EventId = subEventId };
            if (node.ExtraEvent is null)
            {
                node.ExtraEvent = next;
                return;
            }
            ExtraEventState cur = node.ExtraEvent;
            while (cur.Child is not null)
                cur = cur.Child;
            cur.Child = next;
        }

        private void ApplyBuff(
            uint uid,
            State state,
            MapNode? node,
            uint buffId,
            PLMNJEJEIAJ.Types.INMBPHKMPBM source,
            List<IMessage> replies,
            List<PendingOffer> batch,
            bool allowOffersRefresh = true)
        {
            if (buffId == 0)
                return;
            PbMsg? buffRow = RawTables.ById("Rouge2BuffData").GetValueOrDefault(buffId);
            if (buffRow is null)
            {
                // Fallback if ID refers directly to Rouge2EffectData
                if (RawTables.ById("Rouge2EffectData").ContainsKey(buffId))
                    ApplyEffect(uid, state, node, buffId, NextSeq(state), 0, buffId, 1, replies, batch, allowOffersRefresh);
                return;
            }

            uint buffType = (uint)buffRow.U(2);
            if (buffType == 1)
            {
                // SLG / battle buff or curse (e.g. 102021): emits SlgBuffAddition (f19) and ticks down after battles (f23)
                uint charges = Math.Max(1u, (uint)buffRow.U(7));
                state.SlgBuffs[buffId] = charges;
                replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, SlgBuffAddition = buffId });
                return;
            }

            uint buffSeq = NextSeq(state);
            uint count = (uint)buffRow.U(7);
            List<uint> effIds = buffRow.Str(4)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(s => uint.TryParse(s, out _))
                .Select(uint.Parse)
                .ToList();

            var buffMsg = new PLMNJEJEIAJ
            {
                FHNNKPLCLPI = buffSeq,
                OGDIAOFKCIA = buffId,
                Count = count,
                EKJAPMBFOIH = source,
            };

            foreach (uint effId in effIds)
            {
                uint effSeq = NextSeq(state);
                buffMsg.PECAABFHPCJ.Add(new FBCBMMHIMDC { PECAABFHPCJ = effSeq, DBKHBMIEKOG = effId });
                ApplyEffect(uid, state, node, effId, effSeq, buffSeq, buffId, count, replies, batch, allowOffersRefresh);
            }

            replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, BuffAddition = buffMsg });
        }

        private void ApplyEffect(
            uint uid,
            State state,
            MapNode? node,
            uint effId,
            uint effSeq,
            uint buffSeq,
            uint buffId,
            uint buffCount,
            List<IMessage> replies,
            List<PendingOffer> batch,
            bool allowOffersRefresh)
        {
            PbMsg? effRow = RawTables.ById("Rouge2EffectData").GetValueOrDefault(effId);
            if (effRow is null)
                return;

            void EmitResult(ENFAMIJGANH body)
            {
                body.PECAABFHPCJ = effSeq;
                body.BENIBPLIPBG = effId;
                replies.Add(new SC_RougeGameEffectResult { PlanId = state.Plan, GLODAHAKGLK = body });
            }

            uint effType = (uint)effRow.U(2);
            uint f3 = (uint)effRow.U(3);
            uint f4 = (uint)effRow.U(4);
            uint f5 = (uint)effRow.U(5);

            switch (effType)
            {
                case 1: // Chip offer (f3=pool, f4=count)
                    batch.Add(new PendingOffer
                    {
                        Kind = "chip",
                        Pool = f3 != 0 ? f3 : OpeningChipPool,
                        Count = (int)(f4 != 0 ? f4 : 3u),
                        AllowRefresh = allowOffersRefresh,
                    });
                    break;

                case 2: // Gun offer (f3=pool, f4=count)
                    batch.Add(new PendingOffer
                    {
                        Kind = "gun",
                        Pool = f3 != 0 ? f3 : OpeningGunPool,
                        Count = (int)(f4 != 0 ? f4 : 3u),
                        AllowRefresh = allowOffersRefresh,
                    });
                    break;

                case 3: // Precious offer (f3=pool, f4=count)
                    batch.Add(new PendingOffer
                    {
                        Kind = "precious",
                        Pool = f3 != 0 ? f3 : OpeningPreciousPool,
                        Count = (int)(f4 != 0 ? f4 : 3u),
                        AllowRefresh = allowOffersRefresh,
                    });
                    break;

                case 4: // Event ambush battle (f3=battlePool)
                {
                    var poolRows = Rows<Rouge2BattlePoolData>().Where(r => TableFields.U(r, 2) == f3).ToList();
                    if (poolRows.Count == 0)
                        poolRows = Rows<Rouge2BattlePoolData>().ToList();
                    if (poolRows.Count > 0)
                    {
                        var picked = poolRows[Random.Shared.Next(poolRows.Count)];
                        EmitResult(new ENFAMIJGANH { Battle = picked.Id });
                        batch.Add(new PendingOffer
                        {
                            Kind = "battle",
                            Pool = f3,
                            Count = 1,
                            FixedIds = [picked.Id],
                            AllowRefresh = false,
                        });
                    }
                    break;
                }

                case 5: // Item pool grant (Rouge2ItemPoolData: 9990122=ShopCoins, 9990221=GradePoints)
                {
                    var itemRows = RawTables.Rows("Rouge2ItemPoolData").Where(r => (uint)r.U(2) == f3).ToList();
                    uint rolls = Math.Max(1u, f4);
                    for (uint i = 0; i < rolls && itemRows.Count > 0; i++)
                    {
                        PbMsg picked = itemRows[Random.Shared.Next(itemRows.Count)];
                        string[] parts = picked.Str(3).Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        if (parts.Length >= 2 && uint.TryParse(parts[0], out uint itemId) && uint.TryParse(parts[1], out uint amt) && amt > 0)
                        {
                            if (itemId == 9990122)
                            {
                                state.ShopCoins += amt;
                                replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
                            }
                            else if (itemId == 9990221)
                            {
                                state.GradePoints += amt;
                                replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, GradePoint = state.GradePoints });
                            }
                        }
                    }
                    break;
                }

                case 8: // Delete up to f3 random chips (e.g. Precious 1012 / 1010)
                {
                    int delCount = (int)Math.Min((ulong)state.Chips.Count, Math.Max(1u, f3));
                    if (delCount > 0)
                    {
                        List<uint> victims = state.Chips.OrderBy(_ => Random.Shared.Next()).Take(delCount).ToList();
                        var deleted = new List<uint>();
                        foreach (uint cid in victims)
                            if (RemoveChipFromRun(state, cid, replies))
                                deleted.Add(cid);
                        if (deleted.Count > 0)
                        {
                            var cd = new ENFAMIJGANH.Types.OKKCODPKJLL();
                            cd.KHCOBICFFMB.AddRange(deleted);
                            EmitResult(new ENFAMIJGANH { ChipDelete = cd });
                        }
                    }
                    break;
                }

                case 9: // Delete up to f3 random precious
                {
                    int delCount = (int)Math.Min((ulong)state.Precious.Count, Math.Max(1u, f3));
                    if (delCount > 0)
                    {
                        List<uint> victims = state.Precious.OrderBy(_ => Random.Shared.Next()).Take(delCount).ToList();
                        var deleted = new List<uint>();
                        foreach (uint pid in victims)
                        {
                            if (state.Precious.Remove(pid))
                            {
                                deleted.Add(pid);
                                replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, PreciousDelete = pid });
                            }
                        }
                        if (deleted.Count > 0)
                        {
                            var pd = new ENFAMIJGANH.Types.AOJFCAFOLPL();
                            pd.DCOABIJHPBO.AddRange(deleted);
                            EmitResult(new ENFAMIJGANH { PreciousDelete = pd });
                        }
                    }
                    break;
                }

                case 10: // Deduct coins (9990122) or grade points (9990221)
                {
                    if (f3 == 9990122)
                    {
                        uint spent = Math.Min(state.ShopCoins, f4);
                        state.ShopCoins -= spent;
                        replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
                    }
                    else if (f3 == 9990221)
                    {
                        uint spent = Math.Min(state.GradePoints, f4);
                        state.GradePoints -= spent;
                        replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, GradePoint = state.GradePoints });
                    }
                    EmitResult(new ENFAMIJGANH
                    {
                        ItemDelete = new LIPIBCHIEDC.Types.MCDHEGALFEG { ItemId = f3, ItemNum = f4 },
                    });
                    break;
                }

                case 13: // Chain nested ExtraEvent (f3=subEventId)
                    if (f3 != 0)
                    {
                        AttachExtraEvent(node, f3);
                        RecordEventCollected(uid, state.Plan, f3);
                        EmitResult(new ENFAMIJGANH { NewEvent = f3 });
                        batch.Add(new PendingOffer
                        {
                            Kind = "event",
                            Pool = f3,
                            Count = 1,
                            FixedIds = [f3],
                            AllowRefresh = false,
                        });
                    }
                    break;

                case 15: // Extra post-battle chip offer charges (e.g. Precious 1005: f3=1, f4=4, f5=103)
                {
                    uint charges = Math.Max(1u, buffCount);
                    state.ExtraBattleChipOffers += charges;
                    state.ExtraBattleChipPool = f5 != 0 ? f5 : OpeningChipPool;
                    state.ExtraBattleChipBuffSeq = buffSeq;
                    state.ExtraBattleChipBuffId = buffId;
                    EmitResult(new ENFAMIJGANH
                    {
                        ExtraGacha = new ENFAMIJGANH.Types.DFHEEJJJADE
                        {
                            MHBPLELPJDC = f3,
                            HCHDKPGPIKA = f4,
                            CAOJBLLLBIB = f5,
                        },
                    });
                    break;
                }

                case 16: // Battle coin reward bonus permille (e.g. Chip 1121: f3=9990122, f4=50)
                    if (f3 == 9990122 && f4 > 0)
                        state.BattleCoinBonusPermille += f4;
                    EmitResult(new ENFAMIJGANH
                    {
                        RewardUp = new ENFAMIJGANH.Types.FEKJALCCLIF { ItemId = f3, JNNIKFGGLGC = f4 },
                    });
                    break;

                case 18: // Shop discount permille (e.g. Precious 1009: f3=1, f4=500 -> 50% off)
                    state.ShopDiscountPermille = Math.Min(800u, state.ShopDiscountPermille + f4);
                    EmitResult(new ENFAMIJGANH
                    {
                        Discount = new ENFAMIJGANH.Types.CKGMDBKCEBM { EEIPEKENIJM = f3, KJLIJMJODGB = f4 },
                    });
                    break;

                case 19: // Bonus offer refresh count (e.g. Precious 1011: f3=1)
                {
                    uint add = Math.Max(1u, f3);
                    state.BonusOfferRefresh += add;
                    EmitResult(new ENFAMIJGANH { RewardPoolRefresh = add });
                    break;
                }

                case 22: // Free shop refresh bonus
                    EmitResult(new ENFAMIJGANH { ShopRefresh = Math.Max(1u, f3) });
                    break;

                case 26: // Buff pool offer (Rouge2BuffPoolData: col 2 == f3, f4=count)
                    if (f3 != 0)
                    {
                        int cnt = (int)Math.Max(1u, f4);
                        batch.Add(new PendingOffer
                        {
                            Kind = "buff",
                            Pool = f3,
                            Count = cnt,
                            AllowRefresh = cnt > 1,
                        });
                    }
                    break;

                case 101: // Free gun upgrade offer
                {
                    uint upgCnt = Math.Max(1u, f3);
                    EmitResult(new ENFAMIJGANH { Upgrade = new LIPIBCHIEDC.Types.HIHCNDEKCEM { OFKCLHDIOOI = upgCnt } });
                    batch.Add(new PendingOffer
                    {
                        Kind = "gun_upgrade",
                        Pool = 0,
                        Count = 1,
                        FixedIds = [upgCnt],
                        AllowRefresh = false,
                    });
                    break;
                }

                default:
                    Log.Warning("Rouge2 ApplyEffect: unhandled effectType={EffectType} effId={EffId} buffId={BuffId} (f3={F3}, f4={F4}, f5={F5}).",
                        effType, effId, buffId, f3, f4, f5);
                    break;
            }
        }

        // ---------------------------------------------------------------- map generation from Rouge2MapLibraryData / Rouge2NodeLibraryData

        private MapLayerData BuildRealLayer(uint layerIndex, uint difficulty)
        {
            uint layerKey = Math.Clamp(layerIndex, 1u, (uint)MaxLayers) * 1000u + 1u;
            uint diffTier = Math.Clamp(difficulty, 1u, 3u);
            List<Rouge2MapLibraryData> templates = Rows<Rouge2MapLibraryData>()
                .Where(r => TableFields.U(r, 2) == layerKey && TableFields.U(r, 3) == diffTier)
                .ToList();
            if (templates.Count == 0)
                templates = Rows<Rouge2MapLibraryData>().Where(r => TableFields.U(r, 2) == layerKey).ToList();
            if (templates.Count == 0)
                templates = Rows<Rouge2MapLibraryData>().Take(10).ToList();

            Rouge2MapLibraryData chosen = templates[Random.Shared.Next(templates.Count)];
            uint nodeGroup = TableFields.U(chosen, 9);
            List<Rouge2NodeLibraryData> nodeRows = Rows<Rouge2NodeLibraryData>()
                .Where(r => TableFields.U(r, 2) == nodeGroup)
                .OrderBy(r => r.Id)
                .ToList();

            var layer = new MapLayerData { TemplateId = chosen.Id };
            foreach (Rouge2NodeLibraryData nr in nodeRows)
            {
                uint depth = uint.TryParse(TableFields.S(nr, 3), out uint d) ? d : 1u;
                List<uint> nextIds = TableFields.S(nr, 4)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(s => uint.TryParse(s, out _))
                    .Select(uint.Parse)
                    .ToList();
                layer.Nodes.Add(new MapNode
                {
                    Id = nr.Id,
                    Depth = depth,
                    NextIds = nextIds,
                    Type = TableFields.U(nr, 5),
                    Pool = TableFields.U(nr, 6),
                });
            }

            if (layer.Nodes.Count == 0)
            {
                // Safety fallback if table is unexpectedly empty
                var bp = Rows<Rouge2BattlePoolData>().FirstOrDefault();
                layer.Nodes.Add(new MapNode { Id = layerIndex * 1000 + 1, Depth = 1, Type = 1, Pool = bp is null ? 1101u : TableFields.U(bp, 2) });
            }

            return layer;
        }

        private void EnsureNodeInitialized(State state, MapNode node)
        {
            switch (node.Type)
            {
                case 1 or 2 or 3 or 4 or 8:
                    if (node.BattleId == 0)
                    {
                        var poolRows = Rows<Rouge2BattlePoolData>().Where(r => TableFields.U(r, 2) == node.Pool).ToList();
                        if (poolRows.Count == 0)
                            poolRows = Rows<Rouge2BattlePoolData>().ToList();
                        if (poolRows.Count > 0)
                        {
                            var picked = poolRows[Random.Shared.Next(poolRows.Count)];
                            node.BattleId = picked.Id;
                            node.StageId = TableFields.U(picked, 3);
                        }
                    }
                    break;
                case 5:
                    if (node.EventId == 0)
                    {
                        Rouge2EventData? ev = Rows<Rouge2EventData>().FirstOrDefault(r => TableFields.U(r, 1) == node.Pool);
                        if (ev is null)
                        {
                            var evIds = Rows<Rouge2EventPoolData>().Where(r => TableFields.U(r, 2) == node.Pool).Select(r => TableFields.U(r, 3)).ToList();
                            if (evIds.Count > 0)
                            {
                                uint pickedId = evIds[Random.Shared.Next(evIds.Count)];
                                ev = Rows<Rouge2EventData>().FirstOrDefault(r => TableFields.U(r, 1) == pickedId);
                            }
                        }
                        ev ??= Rows<Rouge2EventData>().FirstOrDefault();
                        if (ev is not null)
                        {
                            node.EventId = TableFields.U(ev, 1);
                            node.EventOptions = TableFields.List(ev, 11).Where(x => x != 0).ToList();
                        }
                    }
                    break;
                case 6:
                    if (node.ShopGoods.Count == 0)
                        RollShopGoods(state, node);
                    break;
            }
        }

        private void RollShopGoods(State state, MapNode node)
        {
            node.ShopGoods.Clear();
            var shopRows = Rows<Rouge2ShopData>().Where(r => TableFields.U(r, 2) == Math.Max(1u, node.Pool)).ToList();
            if (shopRows.Count == 0)
                shopRows = Rows<Rouge2ShopData>().Where(r => TableFields.U(r, 2) == 1).ToList();

            var usedItems = new HashSet<uint>(state.Chips);
            uint slot = 1;
            foreach (Rouge2ShopData sr in shopRows.Take(8))
            {
                uint poolId = TableFields.U(sr, 4);
                uint price = TableFields.U(sr, 5);
                List<uint> picked = PickWeightedChips(state, poolId, 1, usedItems);
                if (picked.Count == 0)
                    continue;
                uint chipId = picked[0];
                usedItems.Add(chipId);
                Rouge2ChipData? cRow = Rows<Rouge2ChipData>().FirstOrDefault(r => r.Id == chipId);
                uint finalPrice = price > 0 ? price : (cRow is null ? 20u : Math.Max(10u, TableFields.U(cRow, 17)));
                if (state.ShopDiscountPermille > 0)
                    finalPrice = Math.Max(1u, (uint)Math.Round(finalPrice * (1000u - Math.Min(800u, state.ShopDiscountPermille)) / 1000.0));
                node.ShopGoods.Add(new ShopGoodState { Kind = 1, SlotId = slot++, ItemId = chipId, Price = finalPrice });
            }
        }

        // ---------------------------------------------------------------- proto builders

        private static IFKECOJMCHO OpeningProto(State state)
        {
            var opening = new IFKECOJMCHO
            {
                IFNEDNHKBJN = state.Difficulty,
                IJPNIFKPALL = state.Sect,
                KFJDLALJNDI = (IFKECOJMCHO.Types.OKHIGJOBCNM)state.Phase,
            };
            opening.JMHJALPBGLA.AddRange(state.DifficultyArgs);
            opening.GGOLBAILKIO.AddRange(state.OpeningGuns);
            opening.AIDCCKPDEFL.AddRange(state.OpeningChips);
            opening.DJGHDKIDMKO.AddRange(state.OpeningPrecious);
            return opening;
        }

        private static LIPIBCHIEDC.Types.KBGHOGABCAO BuildExtraEventProto(ExtraEventState extra)
        {
            var proto = new LIPIBCHIEDC.Types.KBGHOGABCAO
            {
                EventId = extra.EventId,
                JONLCAGBGJE = extra.Done,
                PPKOENOLCIO = true,
            };
            proto.HKIFMICJODM.AddRange(extra.PickedOptions);
            if (extra.Child is not null)
                proto.ALGHBJNIDPI = BuildExtraEventProto(extra.Child);
            return proto;
        }

        private BEIJDBCIDNC NodeProto(State state, MapNode node)
        {
            var proto = new BEIJDBCIDNC
            {
                JBEONCNOEEA = node.Id,
                AIODFHGMBME = node.Type,
                ANJHKELIAFF = node.Pool,
                JONLCAGBGJE = node.Done,
                PMEDDDCJKNE = node.Id == state.CurrentNode,
            };

            if (node.BattleId != 0)
            {
                proto.BattleInfo = new LIPIBCHIEDC.Types.IKOCIJGHLPL
                {
                    BattleId = node.BattleId,
                    JFDFMDBHOKO = node.BattleRewardGiven,
                    PMEDDDCJKNE = node.BattleOpen,
                    Win = node.BattleWin,
                };
            }
            else if (node.Type == 5 && node.EventId != 0)
            {
                var ev = new LIPIBCHIEDC.Types.KBGHOGABCAO
                {
                    EventId = node.EventId,
                    JONLCAGBGJE = node.EventDone,
                };
                ev.HKIFMICJODM.AddRange(node.EventPickedOptions);
                if (node.ExtraEvent is not null)
                    ev.ALGHBJNIDPI = BuildExtraEventProto(node.ExtraEvent);
                proto.EventInfo = ev;
            }
            else if (node.Type == 6 && node.ShopGoods.Count > 0)
            {
                var shop = new BEIJDBCIDNC.Types.LBINEPMMBJI
                {
                    IHIDHNBBBBN = node.ShopRefreshCount,
                    OBLIPNMEJJC = node.ShopClosed,
                };
                foreach (ShopGoodState g in node.ShopGoods)
                {
                    if (g.Sold) continue;
                    shop.MJNHEFGCBDF.Add(new BEIJDBCIDNC.Types.FLPIJGABBGE
                    {
                        EEIPEKENIJM = (BEIJDBCIDNC.Types.COAILHIENPC)g.Kind,
                        BFOLFKPANIA = g.SlotId,
                        ItemId = g.ItemId,
                        CCFMFADEACE = g.Price,
                    });
                }
                proto.Shop = shop;
            }
            else if (node.Type == 7)
            {
                var upg = new LIPIBCHIEDC.Types.HIHCNDEKCEM { OFKCLHDIOOI = node.UpgradeCount };
                foreach ((uint gid, uint cnt) in node.UpgradedGuns)
                    upg.DLLHCKFEGFD[gid] = cnt;
                proto.Upgrade = upg;
            }
            else if (node.Type == 9)
            {
                proto.Guns = new BEIJDBCIDNC.Types.POGILMEMGJK { JFDFMDBHOKO = node.GunPicked };
            }
            return proto;
        }

        private HHLHLIMEJBE LayerProto(State state, uint layer)
        {
            var proto = new HHLHLIMEJBE();
            if (layer >= 1 && layer <= state.Layers.Count)
            {
                MapLayerData ld = state.Layers[(int)layer - 1];
                proto.KCGAILCKCLC = ld.TemplateId;
                foreach (MapNode node in ld.Nodes)
                    proto.LGNOAHMHJHH.Add(NodeProto(state, node));
            }
            return proto;
        }

        public CCIBDHDDGCD? Run(uint uid, uint plan)
        {
            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, plan);
                if (state is null)
                    return null;

                var run = new CCIBDHDDGCD
                {
                    KOHGNMPNAMJ = OpeningProto(state),
                    StartTime = state.StartTime,
                    KMOBAPGDBHG = state.ConfirmedTime,
                    RoomId = state.RoomId,
                    MIELBFDOBBE = 60,
                    EIHEMBPHMAD = OpeningPreciousPool,
                    AIKAOAMLHNF = OpeningChipPool,
                    LCENJLFNDHL = state.ShopCoins,
                    BJNOFHFNPCK = state.GradePoints,
                };
                if (OfferProto(uid, state) is { } offer)
                    run.EABFOMIKCDM = offer;
                foreach (RunGun g in state.Guns)
                    run.Guns.Add(ToStageEnemy(g));
                foreach (uint cid in state.Chips)
                    run.IHOAILNKNNE[cid] = new CAEGIFOGLCK();
                foreach (uint pid in state.Precious)
                    run.JGNJBEEBDPM[pid] = new Group { AIFPHPAJNJJ = -1 };
                foreach ((uint bid, uint pts) in state.SectPoints)
                    run.NMMMKOFAJFJ[bid] = pts;
                if (state.BonusOfferRefresh > 0)
                    run.MMPOOGBEBIM[10003] = state.BonusOfferRefresh;

                if (state.Layer > 0 && state.Layers.Count > 0)
                {
                    var map = new BCMKILHKMEH
                    {
                        BCCLAJIJJOA = state.Layer,
                        EOGKFFCDMMJ = state.CurrentNode,
                    };
                    for (uint l = 1; l <= state.Layers.Count; l++)
                        map.KDOHJCDHBLF.Add(LayerProto(state, l));
                    run.Map = map;
                }
                return run;
            }
        }

        // ---------------------------------------------------------------- opening / node / option / layer

        public void Opening(uint uid, CS_RougeGameOpening request, List<IMessage> replies)
        {
            lock (AccountLock.For(uid))
            {
                State state = LoadRun(uid, request.PlanId) ?? new State
                {
                    Plan = request.PlanId,
                    RoomId = Random.Shared.NextInt64(1, long.MaxValue),
                    StartTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                };

                SeasonState season = LoadSeason(uid, request.PlanId);
                int maxOpeningGuns = OpeningGunCount + (int)TalentBonus(season, 8);
                int maxOpeningChips = OpeningChipCount + (int)TalentBonus(season, 9);
                int maxOpeningPrecious = OpeningPreciousCount + (int)TalentBonus(season, 10);

                switch (request.EHBNJHGCLGNCase)
                {
                    case CS_RougeGameOpening.EHBNJHGCLGNOneofCase.Difficulty:
                        state = new State
                        {
                            Plan = request.PlanId,
                            RoomId = Random.Shared.NextInt64(1, long.MaxValue),
                            StartTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                            Difficulty = Math.Max(1u, request.Difficulty.IFNEDNHKBJN),
                            DifficultyArgs = [.. request.Difficulty.KLJDJPFMKMN],
                            Phase = (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseSect,
                        };
                        break;

                    case CS_RougeGameOpening.EHBNJHGCLGNOneofCase.Sect:
                        state.Sect = request.Sect.IJPNIFKPALL;
                        state.Phase = (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseGun;
                        SetOffer(uid, state, "gun", OpeningGunPool);
                        break;

                    case CS_RougeGameOpening.EHBNJHGCLGNOneofCase.Gun:
                        if (request.Gun.GunId != 0 && !state.OpeningGuns.Contains(request.Gun.GunId))
                        {
                            state.OpeningGuns.Add(request.Gun.GunId);
                            AddGunToRun(uid, state, request.Gun.GunId, replies);
                        }
                        if (state.OpeningGuns.Count < maxOpeningGuns)
                            SetOffer(uid, state, "gun", OpeningGunPool);
                        else
                        {
                            state.Phase = (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseChip;
                            SetOffer(uid, state, "chip", OpeningChipPool);
                        }
                        break;

                    case CS_RougeGameOpening.EHBNJHGCLGNOneofCase.Chip:
                        if (request.Chip.ODMEICDCEDP != 0)
                        {
                            state.OpeningChips.Add(request.Chip.ODMEICDCEDP);
                            AddChipToRun(uid, state, request.Chip.ODMEICDCEDP, replies);
                        }
                        if (state.OpeningChips.Count < maxOpeningChips)
                            SetOffer(uid, state, "chip", OpeningChipPool);
                        else
                        {
                            state.Phase = (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhasePrecious;
                            SetOffer(uid, state, "precious", OpeningPreciousPool);
                        }
                        break;

                    case CS_RougeGameOpening.EHBNJHGCLGNOneofCase.Precious:
                        if (request.Precious.JBGNPDHGCCB != 0)
                        {
                            state.OpeningPrecious.Add(request.Precious.JBGNPDHGCCB);
                            AddPreciousToRun(uid, state, request.Precious.JBGNPDHGCCB, replies, triggerEffects: false);
                        }
                        if (state.OpeningPrecious.Count < maxOpeningPrecious)
                            SetOffer(uid, state, "precious", OpeningPreciousPool);
                        else
                        {
                            state.Phase = (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseConfirmStart;
                            SetOffer(uid, state, string.Empty);
                        }
                        break;

                    case CS_RougeGameOpening.EHBNJHGCLGNOneofCase.Start:
                        state.Phase = (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseStarted;
                        state.ConfirmedTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        state.Layer = 1;
                        state.Layers.Clear();
                        state.Layers.Add(BuildRealLayer(1, state.Difficulty));
                        state.CurrentNode = 0;
                        SetOffer(uid, state, string.Empty);
                        // Clear previous run's saved battle lineup so a fresh run starts clean!
                        accountState.Set<Handlers.StageHandler.SavedLineup?>(uid, $"rouge.lineup.{request.PlanId}", null);
                        replies.Add(new SC_RougeGameMapLayer { PlanId = request.PlanId, BDEGMAFIOFK = LayerProto(state, 1) });
                        // Fire opening precious buffs on ConfirmStart (matching official Capture #9 [0053]..[0060])
                        var startBatch = new List<PendingOffer>();
                        foreach (uint pid in state.OpeningPrecious)
                            TriggerPreciousBuffs(uid, state, pid, replies, startBatch, allowOffersRefresh: false);
                        if (startBatch.Count > 0)
                            EnqueueFrontAndActivate(uid, state, startBatch);
                        break;

                    case CS_RougeGameOpening.EHBNJHGCLGNOneofCase.Reopen:
                        state = new State
                        {
                            Plan = request.PlanId,
                            RoomId = Random.Shared.NextInt64(1, long.MaxValue),
                            StartTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                            Phase = (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseDifficulty,
                        };
                        break;

                    case CS_RougeGameOpening.EHBNJHGCLGNOneofCase.GiveUp:
                        SaveRun(uid, null, request.PlanId);
                        replies.Add(new SC_RougeGameOpening
                        {
                            PlanId = request.PlanId,
                            EAPNGPFEJNM = new IFKECOJMCHO { KFJDLALJNDI = IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseDifficulty },
                        });
                        return;
                }

                SaveRun(uid, state, request.PlanId);
                var reply = new SC_RougeGameOpening
                {
                    PlanId = request.PlanId,
                    EAPNGPFEJNM = OpeningProto(state),
                };
                if (OfferProto(uid, state) is { } offer)
                    reply.FADFGFNOGEB = offer;
                foreach (RunGun g in state.Guns)
                    reply.Guns.Add(ToStageEnemy(g));
                replies.Add(reply);
            }
        }

        public void Node(uint uid, CS_RougeGameNode request, List<IMessage> replies)
        {
            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, request.PlanId);
                MapNode? node = state?.Layers.SelectMany(l => l.Nodes).FirstOrDefault(n => n.Id == request.JBEONCNOEEA);
                if (state is null || node is null)
                {
                    replies.Add(new SC_RougeGameNode { PlanId = request.PlanId });
                    return;
                }

                EnsureNodeInitialized(state, node);

                switch (request.OIALKMKLMKICase)
                {
                    case CS_RougeGameNode.OIALKMKLMKIOneofCase.Preview:
                        // Just preview node content (already initialized above)
                        break;

                    case CS_RougeGameNode.OIALKMKLMKIOneofCase.Open:
                        state.CurrentNode = node.Id;
                        if (node.Type == 5 && node.EventId != 0)
                            RecordEventCollected(uid, state.Plan, node.EventId);
                        if (node.Type == 9 && !node.GunPicked && !node.Done)
                            SetOffer(uid, state, "gun", node.Pool != 0 ? node.Pool : OpeningGunPool, allowRefresh: true);
                        break;

                    case CS_RougeGameNode.OIALKMKLMKIOneofCase.BattleOpen:
                        state.CurrentNode = node.Id;
                        if (request.BattleOpen.BattleId != 0)
                        {
                            node.BattleId = request.BattleOpen.BattleId;
                            if (Rows<Rouge2BattlePoolData>().FirstOrDefault(r => r.Id == node.BattleId) is { } bRow)
                                node.StageId = TableFields.U(bRow, 3);
                        }
                        node.BattleOpen = true;
                        break;

                    case CS_RougeGameNode.OIALKMKLMKIOneofCase.BattleSkip:
                        state.CurrentNode = node.Id;
                        if (!node.BattleWin)
                            GrantBattleRewards(uid, state, node, replies);
                        break;

                    case CS_RougeGameNode.OIALKMKLMKIOneofCase.Event:
                        state.CurrentNode = node.Id;
                        if (!node.EventDone)
                        {
                            uint optId = request.Event?.KDLJGHCNJHN ?? 0;
                            node.EventDone = true;
                            if (node.EventId != 0)
                                RecordEventCollected(uid, state.Plan, node.EventId);
                            if (optId != 0 && !node.EventPickedOptions.Contains(optId))
                                node.EventPickedOptions.Add(optId);
                            var evBatch = new List<PendingOffer>();
                            ResolveEventOption(uid, state, node, node.EventId, optId, replies, evBatch);
                            if (evBatch.Count > 0)
                                EnqueueFrontAndActivate(uid, state, evBatch);
                        }
                        break;

                    case CS_RougeGameNode.OIALKMKLMKIOneofCase.Shop:
                        state.CurrentNode = node.Id;
                        HandleShopOp(uid, state, node, request.Shop.ToByteArray(), replies);
                        break;

                    case CS_RougeGameNode.OIALKMKLMKIOneofCase.GunUpgrade:
                    {
                        state.CurrentNode = node.Id;
                        RunGun? target = state.Guns.FirstOrDefault(g => g.GunId == request.GunUpgrade.GunId);
                        if (target is not null && target.Grade < 6)
                        {
                            var (_, _, _, cost) = PresetInfoOf(target.GunId, target.Grade + 1);
                            bool free = request.GunUpgrade.DEABACNNJHH;
                            if (free || state.GradePoints >= cost)
                            {
                                if (!free)
                                    state.GradePoints -= cost;
                                target.Grade++;
                                node.UpgradeCount++;
                                node.UpgradedGuns[target.GunId] = node.UpgradedGuns.GetValueOrDefault(target.GunId) + 1;
                                replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, GradePoint = state.GradePoints });
                                replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, GunUpdate = ToStageEnemy(target) });
                            }
                        }
                        break;
                    }

                    case CS_RougeGameNode.OIALKMKLMKIOneofCase.Gun:
                        state.CurrentNode = node.Id;
                        if (request.Gun.GunId != 0)
                        {
                            AddGunToRun(uid, state, request.Gun.GunId, replies);
                            node.GunPicked = true;
                            EnqueueFrontAndActivate(uid, state, []);
                        }
                        break;

                    case CS_RougeGameNode.OIALKMKLMKIOneofCase.Finish:
                        state.CurrentNode = node.Id;
                        node.Done = true;
                        SetOffer(uid, state, string.Empty);
                        replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, NodeFinish = node.Id });
                        break;
                }

                SaveRun(uid, state, request.PlanId);
                var resp = new SC_RougeGameNode { PlanId = request.PlanId, GCMADDJNGMI = NodeProto(state, node) };
                if (OfferProto(uid, state) is { } offer)
                    resp.FADFGFNOGEB = offer;
                replies.Add(resp);
            }
        }

        /// <summary>
        /// Resolves a Rouge 2 event or extra-event option via the unified official 3-table chain:
        /// <c>Rouge2EventOptionData.col7 -> Rouge2BuffData.col4 -> Rouge2EffectData</c>, emitting
        /// <c>SC_RougeGameEffectResult</c>, <c>SC_RougeGameUpdate.BuffAddition</c>, and <c>SC_RougeGameUpdate.EventOption</c>.
        /// </summary>
        private void ResolveEventOption(uint uid, State state, MapNode? node, uint eventId, uint optionId, List<IMessage> replies, List<PendingOffer> batch)
        {
            PbMsg? optRow = optionId == 0 ? null : RawTables.ById("Rouge2EventOptionData").GetValueOrDefault(optionId);
            uint buffId = optRow is null ? 0 : (uint)optRow.U(7);

            if (buffId != 0)
            {
                ApplyBuff(uid, state, node, buffId, PLMNJEJEIAJ.Types.INMBPHKMPBM.SourceEvent, replies, batch);
            }
            else
            {
                // Fallback for synthetic/empty optionId
                state.ShopCoins += 15;
                replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
                batch.Add(new PendingOffer { Kind = "chip", Pool = OpeningChipPool, Count = 3, AllowRefresh = true });
            }

            if (eventId != 0 && optionId != 0)
            {
                replies.Add(new SC_RougeGameUpdate
                {
                    PlanId = state.Plan,
                    EventOption = new SC_RougeGameUpdate.Types.OKJKGFFMBBB { CIBAPJPIMCE = eventId, JMCDDJDPMJH = optionId },
                });
            }
        }

        private void HandleShopOp(uint uid, State state, MapNode node, byte[] rawShop, List<IMessage> replies)
        {
            if (rawShop.Length == 0)
                return;
            try
            {
                PbMsg m = PbMsg.Parse(rawShop);
                // Shop oneof tags: 1=buy slot, 2=refresh, 3=close shop (OBLIPNMEJJC), 4=sell chip, 5=sell grade points
                if (m.Msg(1) is { } buyMsg && buyMsg.U(1) is var slotId and > 0)
                {
                    ShopGoodState? good = node.ShopGoods.FirstOrDefault(g => g.SlotId == slotId && !g.Sold);
                    if (good is not null && state.ShopCoins >= good.Price)
                    {
                        state.ShopCoins -= good.Price;
                        good.Sold = true;
                        var buyBatch = new List<PendingOffer>();
                        if (good.Kind == 1) AddChipToRun(uid, state, good.ItemId, replies, buyBatch);
                        else if (good.Kind == 2) AddPreciousToRun(uid, state, good.ItemId, replies, buyBatch, triggerEffects: true);
                        replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
                        if (buyBatch.Count > 0)
                            EnqueueFrontAndActivate(uid, state, buyBatch);
                    }
                }
                else if (m.Msg(2) is not null)
                {
                    // Refresh shop: honor free refreshes granted by Rouge2TalentData type 6 (支援终端重置)
                    SeasonState season = LoadSeason(uid, state.Plan);
                    uint freeRefreshes = TalentBonus(season, 6);
                    uint cost = node.ShopRefreshCount < freeRefreshes ? 0u : 5u;
                    if (state.ShopCoins >= cost)
                    {
                        state.ShopCoins -= cost;
                        node.ShopRefreshCount++;
                        RollShopGoods(state, node);
                        replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
                    }
                }
                else if (m.Msg(3) is not null)
                {
                    node.ShopClosed = true;
                }
                else if (m.Msg(4) is { } sellChip && (uint)sellChip.U(1) is var chipId and > 0)
                {
                    if (RemoveChipFromRun(state, chipId, replies))
                    {
                        state.ShopCoins += 10;
                        replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
                    }
                }
                else if (m.Msg(5) is { } sellPts && (uint)sellPts.U(1) is var amt and > 0)
                {
                    uint sold = Math.Min(amt, state.GradePoints);
                    if (sold > 0)
                    {
                        state.GradePoints -= sold;
                        state.ShopCoins += sold;
                        replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, GradePoint = state.GradePoints });
                        replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Rouge2: could not parse CS_RougeGameNode.Shop payload ({Len} bytes).", rawShop.Length);
            }
        }

        public void Option(uint uid, CS_RougeGameOption request, List<IMessage> replies)
        {
            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, request.PlanId);
                if (state is null)
                {
                    replies.Add(new SC_RougeGameOption { PlanId = request.PlanId });
                    return;
                }

                MapNode? curNode = state.Layers.SelectMany(l => l.Nodes).FirstOrDefault(n => n.Id == state.CurrentNode);
                var batch = new List<PendingOffer>();

                switch (request.EANNMDMFKHDCase)
                {
                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.Gun:
                        if (request.Gun.GunId != 0)
                            AddGunToRun(uid, state, request.Gun.GunId, replies);
                        if (curNode is { Type: 9 })
                            curNode.GunPicked = true;
                        EnqueueFrontAndActivate(uid, state, batch);
                        break;

                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.Chip:
                        if (request.Chip.ODMEICDCEDP != 0)
                            AddChipToRun(uid, state, request.Chip.ODMEICDCEDP, replies, batch);
                        EnqueueFrontAndActivate(uid, state, batch);
                        break;

                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.Precious:
                    {
                        bool allowRef = state.OfferRefreshNum > 0 || state.CurrentNode != 0;
                        if (request.Precious.JBGNPDHGCCB != 0)
                            AddPreciousToRun(uid, state, request.Precious.JBGNPDHGCCB, replies, batch, triggerEffects: true, allowOffersRefresh: allowRef);
                        EnqueueFrontAndActivate(uid, state, batch);
                        break;
                    }

                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.Buff:
                    {
                        uint entryId = request.Buff.HHKIGDIMFGC;
                        PbMsg? poolRow = entryId == 0 ? null : RawTables.ById("Rouge2BuffPoolData").GetValueOrDefault(entryId);
                        uint buffId = poolRow is not null ? (uint)poolRow.U(3) : entryId;
                        if (buffId != 0)
                            ApplyBuff(uid, state, curNode, buffId, PLMNJEJEIAJ.Types.INMBPHKMPBM.SourceEvent, replies, batch);
                        EnqueueFrontAndActivate(uid, state, batch);
                        break;
                    }

                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.RefreshGun:
                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.RefreshChip:
                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.RefreshPrecious:
                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.RefreshBuff:
                    {
                        string expectedKind = request.EANNMDMFKHDCase switch
                        {
                            CS_RougeGameOption.EANNMDMFKHDOneofCase.RefreshGun => "gun",
                            CS_RougeGameOption.EANNMDMFKHDOneofCase.RefreshChip => "chip",
                            CS_RougeGameOption.EANNMDMFKHDOneofCase.RefreshPrecious => "precious",
                            _ => "buff",
                        };
                        if (state.OfferRefreshNum > 0 && (state.OfferKind == expectedKind || string.IsNullOrEmpty(state.OfferKind)))
                        {
                            uint nextRef = state.OfferRefreshNum - 1;
                            var prev = state.Offer.ToList();
                            var reroll = new PendingOffer
                            {
                                Kind = expectedKind,
                                Pool = state.OfferPool,
                                Count = Math.Max(1, state.OfferCount),
                                CanGiveUp = state.OfferCanGiveUp,
                                AllowRefresh = true,
                            };
                            ActivateOffer(uid, state, reroll, extraExclude: prev, overrideRefreshNum: nextRef);
                        }
                        break;
                    }

                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.GunUpgrade:
                    {
                        RunGun? target = state.Guns.FirstOrDefault(g => g.GunId == request.GunUpgrade.GunId);
                        if (target is not null && target.Grade < 6)
                        {
                            target.Grade++;
                            replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, GunUpdate = ToStageEnemy(target) });
                        }
                        EnqueueFrontAndActivate(uid, state, batch);
                        break;
                    }

                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.ExtraEvent:
                    {
                        uint optId = request.ExtraEvent.KDLJGHCNJHN;
                        uint activeEvId = state.OfferKind == "event" && state.Offer.Count > 0 ? state.Offer[0] : 0;
                        ExtraEventState? extra = FindActiveExtraEvent(curNode, activeEvId);
                        uint evId = extra?.EventId ?? activeEvId;
                        if (extra is not null)
                        {
                            extra.Done = true;
                            if (optId != 0 && !extra.PickedOptions.Contains(optId))
                                extra.PickedOptions.Add(optId);
                        }
                        if (evId != 0)
                            RecordEventCollected(uid, state.Plan, evId);
                        ResolveEventOption(uid, state, curNode, evId, optId, replies, batch);
                        EnqueueFrontAndActivate(uid, state, batch);
                        break;
                    }

                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.BattleOpen:
                    {
                        uint battleId = request.BattleOpen.BattleId;
                        if (battleId == 0 && state.OfferKind == "battle" && state.Offer.Count > 0)
                            battleId = state.Offer[0];
                        if (battleId != 0)
                        {
                            state.PendingEventBattleId = battleId;
                            state.PendingEventStageId = Rows<Rouge2BattlePoolData>().FirstOrDefault(r => r.Id == battleId) is { } bRow
                                ? TableFields.U(bRow, 3) : 0u;
                            state.OfferKind = "battle";
                            state.Offer = [battleId];
                            state.OfferBattleOpened = true;
                        }
                        break;
                    }

                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.GiveUp:
                        EnqueueFrontAndActivate(uid, state, batch);
                        break;

                    default:
                        Log.Warning("Rouge2 Option: unhandled oneof case {Case} for uid={Uid} plan={Plan} hex={Hex}.",
                            request.EANNMDMFKHDCase, uid, request.PlanId, Griffin.Common.Utils.ProtocolDebug.HexSnippet(request.ToByteArray()));
                        break;
                }

                SaveRun(uid, state, request.PlanId);
                var resp = new SC_RougeGameOption { PlanId = request.PlanId };
                if (OfferProto(uid, state) is { } offer)
                    resp.FADFGFNOGEB = offer;
                replies.Add(resp);
            }
        }

        public void NextLayer(uint uid, CS_RougeGameNextLayer request, List<IMessage> replies)
        {
            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, request.PlanId);
                if (state is null)
                {
                    replies.Add(new SC_RougeGameNextLayer { PlanId = request.PlanId });
                    return;
                }

                if (state.Layer < MaxLayers)
                {
                    state.Layer++;
                    if (state.Layers.Count < state.Layer)
                        state.Layers.Add(BuildRealLayer(state.Layer, state.Difficulty));
                    state.CurrentNode = 0;
                    SetOffer(uid, state, string.Empty);
                }

                SaveRun(uid, state, request.PlanId);
                replies.Add(new SC_RougeGameNextLayer { PlanId = request.PlanId, BLFKCHCCLGI = LayerProto(state, state.Layer) });
            }
        }

        public SC_RougeGameMapLayer MapLayer(uint uid, CS_RougeGameMapLayer request)
        {
            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, request.PlanId);
                return new SC_RougeGameMapLayer
                {
                    PlanId = request.PlanId,
                    BDEGMAFIOFK = state is null ? new HHLHLIMEJBE() : LayerProto(state, request.JBONGGMEDFF == 0 ? state.Layer : request.JBONGGMEDFF),
                };
            }
        }

        // ---------------------------------------------------------------- battle integration + external buffs

        public HNINDAOJCKP? BeginBattle(uint uid, uint plan, uint nodeId, uint stageId)
        {
            if (!IsPlan(plan))
                return HNINDAOJCKP.RougeNodeOpenIdx;

            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, plan);
                if (state is null)
                    return HNINDAOJCKP.RougeNodeOpenIdx;

                // Event ambush battle (CS_StageStart carries nodeId=0, GDBEPAKOHEN=true; Capture #9 [0344]/[0519])
                if (nodeId == 0 && state.PendingEventBattleId != 0)
                {
                    if (stageId != 0 && state.PendingEventStageId == 0)
                        state.PendingEventStageId = stageId;
                    state.OfferBattleOpened = true;
                    SaveRun(uid, state, plan);
                    return null;
                }

                MapNode? node = state.Layers.SelectMany(l => l.Nodes).FirstOrDefault(n => n.Id == nodeId);
                if (node is null)
                    return HNINDAOJCKP.RougeNodeOpenIdCfg;
                EnsureNodeInitialized(state, node);
                state.CurrentNode = node.Id;
                node.BattleOpen = true;
                if (stageId != 0 && node.StageId == 0)
                    node.StageId = stageId;
                SaveRun(uid, state, plan);
                return null;
            }
        }

        public IReadOnlyList<RougeService.TeamGun> Team(uint uid, uint plan)
        {
            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, plan);
                if (state is null)
                    return [];

                var result = new List<RougeService.TeamGun>();
                foreach (RunGun g in state.Guns)
                {
                    var (grade, presetId, level, _) = PresetInfoOf(g.GunId, g.Grade);
                    result.Add(new RougeService.TeamGun(g.GunId, grade, presetId, level));
                }
                return result;
            }
        }

        public IReadOnlyList<uint> BattleBuffsFor(uint uid, uint plan)
        {
            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, plan);
                if (state is null || state.SlgBuffs.Count == 0)
                    return [];
                List<uint> ids = [];
                foreach ((uint buffId, uint count) in state.SlgBuffs)
                {
                    if (count == 0) continue;
                    PbMsg? row = RawTables.ById("Rouge2BuffData").GetValueOrDefault(buffId);
                    if (row is null) continue;
                    foreach (string part in row.Str(4).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        if (uint.TryParse(part, out uint slgId) && slgId != 0)
                            ids.Add(slgId);
                }
                return ids;
            }
        }

        public uint BattleLevelOf(uint uid, uint plan, uint nodeId)
        {
            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, plan);
                if (state is null) return 25;
                uint diffOffset = state.Difficulty > 1 ? (state.Difficulty - 1u) * 5u : 0u;
                // Official Capture #9 (8/8 battles: 61146=25, 61213=28, 61312=31, 61313=31, 61424=35, 61231=37, 61315=43)
                // matches StageData col 29 (stage battle level) exactly at Difficulty 1, plus difficulty scaling on Diff 2..5.
                uint stageId = nodeId == 0
                    ? state.PendingEventStageId
                    : (state.Layers.SelectMany(l => l.Nodes).FirstOrDefault(n => n.Id == nodeId)?.StageId ?? 0u);
                uint stageLv = stageId != 0 && Rows<StageData>().FirstOrDefault(r => r.Id == stageId) is { } stageRow
                    ? TableFields.U(stageRow, 29)
                    : 0u;
                if (stageLv > 0)
                    return Math.Min(65u, stageLv + diffOffset);
                uint layer = Math.Max(1u, state.Layer);
                return Math.Min(65u, 25u + (layer - 1u) * 7u + diffOffset);
            }
        }

        /// <summary>
        /// Builds <c>StageOther.RougeV2</c> (LLNGDCKAAPD) carrying ALL external Rouge 2 buffs into battle,
        /// matching official Capture #7 [1150]/[1152]: sect points, active build/master skills, chip tag counts, precious, chips, sect.
        /// </summary>
        public LLNGDCKAAPD BuildBattleOther(uint uid, uint plan, uint nodeId)
        {
            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, plan);
                var other = new LLNGDCKAAPD
                {
                    PlanId = plan,
                    JBEONCNOEEA = nodeId,
                    GDBEPAKOHEN = nodeId == 0,
                };
                if (state is null)
                    return other;

                other.LIFMNGEOJIL = state.Sect;
                other.LCENJLFNDHL = state.ShopCoins;
                other.JMHJALPBGLA.AddRange(state.DifficultyArgs);

                // f4: Sect / Build points
                foreach ((uint bid, uint pts) in state.SectPoints)
                    other.GBLNNGBEDFB[bid] = pts;

                // f5: Active Build skills (Rouge2BuildSkillData: col 2 = buildId, col 4 = threshold)
                var chipMap = Rows<Rouge2ChipData>().ToDictionary(r => r.Id);
                var buildChipCounts = new Dictionary<uint, uint>();
                foreach (uint cid in state.Chips)
                {
                    if (chipMap.TryGetValue(cid, out var cr))
                    {
                        uint bid = TableFields.U(cr, 7);
                        if (bid != 0)
                            buildChipCounts[bid] = buildChipCounts.GetValueOrDefault(bid) + 1;
                    }
                }
                foreach ((uint bid, uint cnt) in buildChipCounts)
                    other.HHIOBMMFPDN[bid] = cnt;

                foreach (var grp in Rows<Rouge2BuildSkillData>().GroupBy(r => TableFields.U(r, 2)))
                {
                    uint bid = grp.Key;
                    uint pts = state.SectPoints.GetValueOrDefault(bid);
                    uint unlocked = (uint)grp.Count(r => pts >= TableFields.U(r, 4));
                    if (unlocked > 0)
                        other.KOHNCIFAAHC[bid] = unlocked;
                }

                // f8: Precious relics; f12: Chips
                other.JGNJBEEBDPM.AddRange(state.Precious);
                other.IHOAILNKNNE.AddRange(state.Chips);
                return other;
            }
        }

        private void GrantBattleRewardsCore(uint uid, State state, uint battleId, List<IMessage> push)
        {
            Rouge2BattlePoolData? bRow = Rows<Rouge2BattlePoolData>().FirstOrDefault(r => r.Id == battleId);
            uint coinAdd = ParseRangeMid(bRow is null ? "" : TableFields.S(bRow, 5), 5u);
            uint coinBonusPct = TalentBonus(LoadSeason(uid, state.Plan), 12);
            if (coinBonusPct > 0)
                coinAdd = (uint)Math.Round(coinAdd * (100u + coinBonusPct) / 100.0);
            uint gradeAdd = ParseRangeMid(bRow is null ? "" : TableFields.S(bRow, 6), 10u);
            uint chipPool = bRow is not null && uint.TryParse(TableFields.S(bRow, 4), out uint cp) && cp != 0 ? cp : OpeningChipPool;

            state.ShopCoins += coinAdd;
            push.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
            if (state.BattleCoinBonusPermille > 0 && coinAdd > 0)
            {
                uint bonusCoins = Math.Max(1u, (uint)Math.Round(coinAdd * state.BattleCoinBonusPermille / 1000.0));
                state.ShopCoins += bonusCoins;
                push.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
            }
            state.GradePoints += gradeAdd;
            push.Add(new SC_RougeGameUpdate { PlanId = state.Plan, GradePoint = state.GradePoints });

            // Tick down active SLG battle buffs / curses (e.g. 102021: f23 SlgBuffCountUpdate, f20 SlgBuffDelete)
            foreach (uint sbid in state.SlgBuffs.Keys.ToList())
            {
                uint left = state.SlgBuffs[sbid] > 1 ? state.SlgBuffs[sbid] - 1 : 0u;
                if (left > 0)
                {
                    state.SlgBuffs[sbid] = left;
                    push.Add(new SC_RougeGameUpdate
                    {
                        PlanId = state.Plan,
                        SlgBuffCountUpdate = new SC_RougeGameUpdate.Types.GKIANEEGOKI { OGDIAOFKCIA = sbid, Count = left },
                    });
                }
                else
                {
                    state.SlgBuffs.Remove(sbid);
                    push.Add(new SC_RougeGameUpdate
                    {
                        PlanId = state.Plan,
                        SlgBuffCountUpdate = new SC_RougeGameUpdate.Types.GKIANEEGOKI { OGDIAOFKCIA = sbid, Count = 0 },
                    });
                    push.Add(new SC_RougeGameUpdate { PlanId = state.Plan, SlgBuffDelete = sbid });
                }
            }

            var battleOffers = new List<PendingOffer>
            {
                new() { Kind = "chip", Pool = chipPool, Count = 3, AllowRefresh = true },
            };

            // Extra post-battle chip offer charges (e.g. Precious 1005: f22 BuffCountUpdate + PMKLMGFKBLG=true)
            if (state.ExtraBattleChipOffers > 0)
            {
                state.ExtraBattleChipOffers--;
                push.Add(new SC_RougeGameUpdate
                {
                    PlanId = state.Plan,
                    BuffCountUpdate = new SC_RougeGameUpdate.Types.MGPGNGOLLJP
                    {
                        FHNNKPLCLPI = state.ExtraBattleChipBuffSeq,
                        OGDIAOFKCIA = state.ExtraBattleChipBuffId,
                        Count = state.ExtraBattleChipOffers,
                    },
                });
                if (state.ExtraBattleChipOffers == 0 && state.ExtraBattleChipBuffId != 0)
                {
                    push.Add(new SC_RougeGameUpdate
                    {
                        PlanId = state.Plan,
                        BuffDelete = new PLMNJEJEIAJ
                        {
                            FHNNKPLCLPI = state.ExtraBattleChipBuffSeq,
                            OGDIAOFKCIA = state.ExtraBattleChipBuffId,
                            EKJAPMBFOIH = PLMNJEJEIAJ.Types.INMBPHKMPBM.SourcePrecious,
                        },
                    });
                }
                battleOffers.Add(new PendingOffer
                {
                    Kind = "chip",
                    Pool = state.ExtraBattleChipPool != 0 ? state.ExtraBattleChipPool : OpeningChipPool,
                    Count = 3,
                    CanGiveUp = true,
                    AllowRefresh = true,
                });
            }

            EnqueueFrontAndActivate(uid, state, battleOffers);
        }

        private void GrantBattleRewards(uint uid, State state, MapNode node, List<IMessage> push)
        {
            node.BattleWin = true;
            node.BattleRewardGiven = true;
            GrantBattleRewardsCore(uid, state, node.BattleId, push);
        }

        private static uint ParseRangeMid(string text, uint fallback)
        {
            string[] parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 2 && uint.TryParse(parts[0], out uint lo) && uint.TryParse(parts[1], out uint hi))
                return (uint)Random.Shared.Next((int)lo, (int)Math.Max(lo, hi) + 1);
            if (parts.Length == 1 && uint.TryParse(parts[0], out uint v) && v > 0)
                return v;
            return fallback;
        }

        public void EndBattle(uint uid, uint plan, uint nodeId, bool won, List<IMessage> push)
        {
            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, plan);
                if (state is null)
                    return;

                // Event ambush battle resolution (nodeId == 0; Capture #9 [0353]..[0356] / [0528]..[0544])
                if (nodeId == 0 && state.PendingEventBattleId != 0)
                {
                    uint ambushBattleId = state.PendingEventBattleId;
                    if (won)
                    {
                        state.PendingEventBattleId = 0;
                        state.PendingEventStageId = 0;
                        state.OfferBattleOpened = false;
                        GrantBattleRewardsCore(uid, state, ambushBattleId, push);
                    }
                    SaveRun(uid, state, plan);
                    MapNode? evNode = state.Layers.SelectMany(l => l.Nodes).FirstOrDefault(n => n.Id == state.CurrentNode);
                    var evResp = new SC_RougeGameNode
                    {
                        PlanId = plan,
                        GCMADDJNGMI = evNode is not null ? NodeProto(state, evNode) : new BEIJDBCIDNC(),
                    };
                    if (OfferProto(uid, state) is { } evOffer)
                        evResp.FADFGFNOGEB = evOffer;
                    push.Add(evResp);
                    return;
                }

                MapNode? node = state.Layers.SelectMany(l => l.Nodes).FirstOrDefault(n => n.Id == nodeId)
                    ?? state.Layers.SelectMany(l => l.Nodes).FirstOrDefault(n => n.Id == state.CurrentNode);
                if (node is null)
                    return;

                if (won && !node.BattleWin)
                    GrantBattleRewards(uid, state, node, push);

                SaveRun(uid, state, plan);
                var resp = new SC_RougeGameNode { PlanId = plan, GCMADDJNGMI = NodeProto(state, node) };
                if (OfferProto(uid, state) is { } offer)
                    resp.FADFGFNOGEB = offer;
                push.Add(resp);
            }
        }

        public void OnStageResult(uint uid, uint stageId, bool won, List<IMessage> push)
        {
            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, PlanId);
                if (state is null)
                    return;
                if (state.PendingEventBattleId != 0 && state.PendingEventStageId == stageId)
                {
                    EndBattle(uid, PlanId, 0, won, push);
                    return;
                }
                MapNode? node = state.Layers.SelectMany(l => l.Nodes).FirstOrDefault(n => n.Id == state.CurrentNode && n.StageId == stageId);
                if (node is null || !won || node.BattleWin)
                    return;
                EndBattle(uid, PlanId, node.Id, won, push);
            }
        }

        // ---------------------------------------------------------------- finish / exit (CS_RougeFinish for 600004!)

        public HNINDAOJCKP? Finish(uint uid, uint plan, CDPCJHMOCPM reason, out SC_RougeFinish? result, List<IMessage> messages)
        {
            result = null;
            if (!IsPlan(plan))
                return HNINDAOJCKP.RougeFinishNoSeason;

            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, plan);
                SeasonState season = LoadSeason(uid, plan);

                if (state is null)
                {
                    result = new SC_RougeFinish { PlanId = plan, Reason = reason };
                    return null;
                }

                List<MapNode> allNodes = state.Layers.SelectMany(l => l.Nodes).ToList();
                uint layersCleared = (uint)state.Layers.Count(l => l.Nodes.Any(n => n.Done && n.NextIds.Count == 0));
                uint nodesDone = (uint)allNodes.Count(n => n.Done);
                uint normalWon = (uint)allNodes.Count(n => n.BattleWin && n.Type == 1);
                uint hardWon = (uint)allNodes.Count(n => n.BattleWin && n.Type == 2);
                uint bossWon = (uint)allNodes.Count(n => n.BattleWin && n.Type == 3);
                uint finalWon = (uint)allNodes.Count(n => n.BattleWin && n.Type == 4);
                uint chipCount = (uint)state.Chips.Count;
                uint totalBuildPts = (uint)state.SectPoints.Values.Sum(v => (long)v);

                bool complete = finalWon > 0 || (state.Layer >= MaxLayers && layersCleared >= MaxLayers);
                CDPCJHMOCPM outcome = reason == CDPCJHMOCPM.RougeFinishOptionBattleFailure ? reason
                    : complete ? CDPCJHMOCPM.RougeFinishReasonSuccessQuit : reason;

                // Table-driven Rouge2SettlementData unit scores (col 1 = type, col 4 = unitScore), with verified fallback
                Dictionary<uint, uint> unitScores = RawTables.Rows("Rouge2SettlementData")
                    .Where(r => r.U(1) > 0)
                    .ToDictionary(r => (uint)r.U(1), r => (uint)r.U(4));
                uint UnitOf(uint type, uint fallback) => unitScores.TryGetValue(type, out uint v) ? v : fallback;

                (uint Type, uint Count, uint Unit)[] rowSpecs =
                [
                    (1, layersCleared, UnitOf(1, 5)),
                    (2, nodesDone, UnitOf(2, 1)),
                    (3, normalWon, UnitOf(3, 4)),
                    (4, hardWon, UnitOf(4, 8)),
                    (5, bossWon, UnitOf(5, 15)),
                    (6, chipCount, UnitOf(6, 2)),
                    (8, finalWon, UnitOf(8, 30)),
                    (9, totalBuildPts, UnitOf(9, 0)),
                ];

                long elapsed = state.StartTime == 0 ? 0 : Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - state.StartTime);
                var settlement = new SC_RougeFinish { PlanId = plan, Reason = outcome, NAIHOEJOHDE = elapsed };
                uint total = 0;
                foreach ((uint type, uint count, uint unit) in rowSpecs)
                {
                    uint score = count * unit;
                    total += score;
                    settlement.PLDHFBFAKDI.Add(new NGIAKMJGMLG { Type = type, Count = count, Score = score });
                }

                Rouge2DifficultyData? diffRow = Rows<Rouge2DifficultyData>().FirstOrDefault(r => TableFields.U(r, 3) == Math.Max(1u, state.Difficulty));
                uint expPct = diffRow is null ? 100u : Math.Max(1u, TableFields.U(diffRow, 6));
                uint ptPct = diffRow is null ? 150u : Math.Max(1u, TableFields.U(diffRow, 7));

                settlement.Score = total;
                settlement.Exp = (uint)Math.Round(total * expPct / 100.0);
                settlement.Point = (uint)Math.Round(total * ptPct / 100.0);

                season.Exp += settlement.Exp;
                season.TalentPoints += settlement.Point;
                if (outcome == CDPCJHMOCPM.RougeFinishReasonSuccessQuit && state.Difficulty != 0 && !season.Cleared.Contains(state.Difficulty))
                    season.Cleared.Add(state.Difficulty);
                SaveSeason(uid, plan, season);

                // Clear active run so player exits cleanly!
                SaveRun(uid, null, plan);

                (uint newLv, uint newExp) = LevelAndExpOf(season.Exp);
                messages.Add(new SC_RougeGameUpdate
                {
                    PlanId = plan,
                    LevelExp = new SC_RougeGameUpdate.Types.MFMOFBELGAE { Level = newLv, Exp = newExp },
                });
                messages.Add(new SC_RougeGameUpdate { PlanId = plan, TalentPoint = season.TalentPoints });

                result = settlement;
                Log.Information("Rouge2: account {Uid} finished plan {Plan} ({Reason}), score {Score}, exp {Exp}, point {Point}.", uid, plan, outcome, total, settlement.Exp, settlement.Point);
                return null;
            }
        }
    }
}
