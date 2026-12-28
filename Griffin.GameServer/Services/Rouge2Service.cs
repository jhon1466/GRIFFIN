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
            public uint Exp { get; set; }
            public uint TalentPoints { get; set; }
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
            public bool EventDone { get; set; }
            public List<ShopGoodState> ShopGoods { get; set; } = [];
            public uint ShopRefreshCount { get; set; }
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
            public List<uint> Offer { get; set; } = [];
            public uint OfferRefreshNum { get; set; }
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

        public void ClaimCollectionReward(uint uid, CS_RougeGameCollectionReward request, List<IMessage> replies)
        {
            lock (AccountLock.For(uid))
            {
                SeasonState season = LoadSeason(uid, request.PlanId);
                foreach (IADFELFDNEJ entry in request.CDLEKMIMBEP)
                {
                    foreach (uint id in entry.MPBPMJOCFFM.Keys)
                    {
                        if (entry.ACGLBIIEJEB == IADFELFDNEJ.Types.LKMJIJNNLDF.CollectionChip)
                            season.ChipsCollected[id] = false;
                        else if (entry.ACGLBIIEJEB == IADFELFDNEJ.Types.LKMJIJNNLDF.CollectionPrecious)
                            season.PreciousCollected[id] = false;
                    }
                }
                SaveSeason(uid, request.PlanId, season);
                replies.Add(new SC_RougeGameCollectionReward());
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
                uint pre = TableFields.U(row, 13);
                if (pre != 0 && !season.Talents.Contains(pre))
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

        private void AddChipToRun(uint uid, State state, uint chipId, List<IMessage> replies)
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
                uint buildId = TableFields.U(cRow, 7);
                uint pts = TableFields.U(cRow, 8);
                if (buildId != 0 && pts > 0)
                    AddSectPoints(state, buildId, pts, replies);
            }
        }

        private void AddPreciousToRun(uint uid, State state, uint preciousId, List<IMessage> replies)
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

        private void SetOffer(State state, string kind, uint poolId = 0)
        {
            state.OfferKind = kind;
            state.OfferPool = poolId;
            state.OfferRefreshNum = 0;
            switch (kind)
            {
                case "gun":
                {
                    uint p = poolId != 0 ? poolId : OpeningGunPool;
                    state.OfferPool = p;
                    state.Offer = PickWeightedGuns(state, p, 3, state.Guns.Select(g => g.GunId));
                    break;
                }
                case "chip":
                {
                    uint p = poolId != 0 ? poolId : OpeningChipPool;
                    state.OfferPool = p;
                    state.Offer = PickWeightedChips(state, p, 3, state.Chips);
                    break;
                }
                case "precious":
                {
                    uint p = poolId != 0 ? poolId : OpeningPreciousPool;
                    state.OfferPool = p;
                    var poolPrecious = Rows<Rouge2PreciousPoolData>().Where(r => TableFields.U(r, 2) == p).Select(r => TableFields.U(r, 3)).ToList();
                    if (poolPrecious.Count == 0)
                        poolPrecious = Rows<Rouge2PreciousData>().Select(r => r.Id).ToList();
                    state.Offer = PickRandom(poolPrecious, 3, state.Precious);
                    break;
                }
                default:
                    state.OfferKind = string.Empty;
                    state.OfferPool = 0;
                    state.Offer = [];
                    break;
            }
        }

        private LIPIBCHIEDC? OfferProto(uint uid, State state)
        {
            if (string.IsNullOrEmpty(state.OfferKind) || state.Offer.Count == 0)
                return null;
            LIPIBCHIEDC option = new() { RefreshNum = state.OfferRefreshNum };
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
                default:
                    return null;
            }
            return option;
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
                ev.HKIFMICJODM.AddRange(node.EventOptions);
                proto.EventInfo = ev;
            }
            else if (node.Type == 6 && node.ShopGoods.Count > 0)
            {
                var shop = new BEIJDBCIDNC.Types.LBINEPMMBJI { IHIDHNBBBBN = node.ShopRefreshCount };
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
                        SetOffer(state, "gun", OpeningGunPool);
                        break;

                    case CS_RougeGameOpening.EHBNJHGCLGNOneofCase.Gun:
                        if (request.Gun.GunId != 0 && !state.OpeningGuns.Contains(request.Gun.GunId))
                        {
                            state.OpeningGuns.Add(request.Gun.GunId);
                            AddGunToRun(uid, state, request.Gun.GunId, replies);
                        }
                        if (state.OpeningGuns.Count < OpeningGunCount)
                            SetOffer(state, "gun", OpeningGunPool);
                        else
                        {
                            state.Phase = (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseChip;
                            SetOffer(state, "chip", OpeningChipPool);
                        }
                        break;

                    case CS_RougeGameOpening.EHBNJHGCLGNOneofCase.Chip:
                        if (request.Chip.ODMEICDCEDP != 0)
                        {
                            state.OpeningChips.Add(request.Chip.ODMEICDCEDP);
                            AddChipToRun(uid, state, request.Chip.ODMEICDCEDP, replies);
                        }
                        if (state.OpeningChips.Count < OpeningChipCount)
                            SetOffer(state, "chip", OpeningChipPool);
                        else
                        {
                            state.Phase = (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhasePrecious;
                            SetOffer(state, "precious", OpeningPreciousPool);
                        }
                        break;

                    case CS_RougeGameOpening.EHBNJHGCLGNOneofCase.Precious:
                        if (request.Precious.JBGNPDHGCCB != 0)
                        {
                            state.OpeningPrecious.Add(request.Precious.JBGNPDHGCCB);
                            AddPreciousToRun(uid, state, request.Precious.JBGNPDHGCCB, replies);
                        }
                        if (state.OpeningPrecious.Count < OpeningPreciousCount)
                            SetOffer(state, "precious", OpeningPreciousPool);
                        else
                        {
                            state.Phase = (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseConfirmStart;
                            SetOffer(state, string.Empty);
                        }
                        break;

                    case CS_RougeGameOpening.EHBNJHGCLGNOneofCase.Start:
                        state.Phase = (int)IFKECOJMCHO.Types.OKHIGJOBCNM.PhaseStarted;
                        state.ConfirmedTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        state.Layer = 1;
                        state.Layers.Clear();
                        state.Layers.Add(BuildRealLayer(1, state.Difficulty));
                        state.CurrentNode = 0;
                        SetOffer(state, string.Empty);
                        replies.Add(new SC_RougeGameMapLayer { PlanId = request.PlanId, BDEGMAFIOFK = LayerProto(state, 1) });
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
                        if (node.Type == 9 && !node.GunPicked && !node.Done)
                            SetOffer(state, "gun", node.Pool != 0 ? node.Pool : OpeningGunPool);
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
                            GrantBattleRewards(state, node, replies);
                        break;

                    case CS_RougeGameNode.OIALKMKLMKIOneofCase.Event:
                        state.CurrentNode = node.Id;
                        if (!node.EventDone)
                        {
                            node.EventDone = true;
                            // Grant event reward: coins + a 3-chip offer (or precious/gun depending on option)
                            state.ShopCoins += 10;
                            replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
                            SetOffer(state, "chip", OpeningChipPool);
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
                            SetOffer(state, string.Empty);
                        }
                        break;

                    case CS_RougeGameNode.OIALKMKLMKIOneofCase.Finish:
                        state.CurrentNode = node.Id;
                        node.Done = true;
                        SetOffer(state, string.Empty);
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

        private void HandleShopOp(uint uid, State state, MapNode node, byte[] rawShop, List<IMessage> replies)
        {
            if (rawShop.Length == 0)
                return;
            try
            {
                PbMsg m = PbMsg.Parse(rawShop);
                // Check common shop oneof tags (buy slot, refresh, sell chip, sell grade points)
                if (m.Msg(1) is { } buyMsg && buyMsg.U(1) is var slotId and > 0)
                {
                    ShopGoodState? good = node.ShopGoods.FirstOrDefault(g => g.SlotId == slotId && !g.Sold);
                    if (good is not null && state.ShopCoins >= good.Price)
                    {
                        state.ShopCoins -= good.Price;
                        good.Sold = true;
                        replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
                        if (good.Kind == 1) AddChipToRun(uid, state, good.ItemId, replies);
                        else if (good.Kind == 2) AddPreciousToRun(uid, state, good.ItemId, replies);
                    }
                }
                else if (m.Msg(2) is not null)
                {
                    // Refresh shop
                    uint cost = 5;
                    if (state.ShopCoins >= cost)
                    {
                        state.ShopCoins -= cost;
                        node.ShopRefreshCount++;
                        RollShopGoods(state, node);
                        replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
                    }
                }
                else if (m.Msg(4) is { } sellChip && (uint)sellChip.U(1) is var chipId and > 0)
                {
                    if (state.Chips.Remove(chipId))
                    {
                        state.ShopCoins += 10;
                        replies.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ChipDelete = chipId });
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

                switch (request.EANNMDMFKHDCase)
                {
                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.Gun:
                        if (request.Gun.GunId != 0)
                            AddGunToRun(uid, state, request.Gun.GunId, replies);
                        if (state.Layers.SelectMany(l => l.Nodes).FirstOrDefault(n => n.Id == state.CurrentNode) is { Type: 9 } gNode)
                            gNode.GunPicked = true;
                        SetOffer(state, string.Empty);
                        break;

                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.Chip:
                        if (request.Chip.ODMEICDCEDP != 0)
                            AddChipToRun(uid, state, request.Chip.ODMEICDCEDP, replies);
                        SetOffer(state, string.Empty);
                        break;

                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.Precious:
                        if (request.Precious.JBGNPDHGCCB != 0)
                            AddPreciousToRun(uid, state, request.Precious.JBGNPDHGCCB, replies);
                        SetOffer(state, string.Empty);
                        break;

                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.RefreshGun:
                    {
                        uint r = state.OfferRefreshNum + 1;
                        SetOffer(state, "gun", state.OfferPool);
                        state.OfferRefreshNum = r;
                        break;
                    }
                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.RefreshChip:
                    {
                        uint r = state.OfferRefreshNum + 1;
                        SetOffer(state, "chip", state.OfferPool);
                        state.OfferRefreshNum = r;
                        break;
                    }
                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.RefreshPrecious:
                    {
                        uint r = state.OfferRefreshNum + 1;
                        SetOffer(state, "precious", state.OfferPool);
                        state.OfferRefreshNum = r;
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
                        SetOffer(state, string.Empty);
                        break;
                    }
                    case CS_RougeGameOption.EANNMDMFKHDOneofCase.GiveUp:
                        SetOffer(state, string.Empty);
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
                    SetOffer(state, string.Empty);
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

        public uint BattleLevelOf(uint uid, uint plan, uint nodeId)
        {
            lock (AccountLock.For(uid))
            {
                State? state = LoadRun(uid, plan);
                if (state is null) return 25;
                uint layer = Math.Max(1u, state.Layer);
                uint diffOffset = state.Difficulty > 1 ? (state.Difficulty - 1) * 5u : 0u;
                // Official Capture #7 Layer 1 diff 1 = 25, scaling cleanly per layer & difficulty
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
                var other = new LLNGDCKAAPD { PlanId = plan, JBEONCNOEEA = nodeId };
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

        private void GrantBattleRewards(State state, MapNode node, List<IMessage> push)
        {
            node.BattleWin = true;
            node.BattleRewardGiven = true;
            Rouge2BattlePoolData? bRow = Rows<Rouge2BattlePoolData>().FirstOrDefault(r => r.Id == node.BattleId);
            uint coinAdd = ParseRangeMid(bRow is null ? "" : TableFields.S(bRow, 5), 5u);
            uint gradeAdd = ParseRangeMid(bRow is null ? "" : TableFields.S(bRow, 6), 10u);
            uint chipPool = bRow is not null && uint.TryParse(TableFields.S(bRow, 4), out uint cp) && cp != 0 ? cp : OpeningChipPool;

            state.ShopCoins += coinAdd;
            state.GradePoints += gradeAdd;
            push.Add(new SC_RougeGameUpdate { PlanId = state.Plan, ShopCoin = state.ShopCoins });
            push.Add(new SC_RougeGameUpdate { PlanId = state.Plan, GradePoint = state.GradePoints });
            SetOffer(state, "chip", chipPool);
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
                MapNode? node = state.Layers.SelectMany(l => l.Nodes).FirstOrDefault(n => n.Id == nodeId)
                    ?? state.Layers.SelectMany(l => l.Nodes).FirstOrDefault(n => n.Id == state.CurrentNode);
                if (node is null)
                    return;

                if (won && !node.BattleWin)
                    GrantBattleRewards(state, node, push);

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
                MapNode? node = state?.Layers.SelectMany(l => l.Nodes).FirstOrDefault(n => n.Id == state.CurrentNode && n.StageId == stageId);
                if (state is null || node is null || !won || node.BattleWin)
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

                // Official Rouge2SettlementData unit scores: 1=5, 2=1, 3=4, 4=8, 5=15, 6=2, 8=30, 9=0 (point_num display)
                (uint Type, uint Count, uint Unit)[] rowSpecs =
                [
                    (1, layersCleared, 5),
                    (2, nodesDone, 1),
                    (3, normalWon, 4),
                    (4, hardWon, 8),
                    (5, bossWon, 15),
                    (6, chipCount, 2),
                    (8, finalWon, 30),
                    (9, totalBuildPts, 0),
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
