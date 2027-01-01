using Griffin.Common.Table;
using Griffin.Common.Utils;
using Serilog;

namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>
    /// Table-driven Darkov loot generator: indexes all official <c>EsDropItemData</c> stacks by item category and
    /// <c>ItemData.Rank</c> (1=White .. 6=Red/Legendary) and scales drop rarity smoothly by map stage, WorldLevel,
    /// local enemy danger level, enemy rank (Normal/Elite/Boss), and container kind (<c>EsInterMainData</c>:
    /// Tier I/II/III junk, Secret Stashes, Airdrops, Armor/Mod/Ammo/Supply/Material crates).
    /// Tutorial boxes (<see cref="DarkovLearned.TutorialLoot"/>) and starter supply boxes (<c>kind == 109</c>) keep exact scripted drops.
    /// </summary>
    public static partial class DarkovLoot
    {
        private enum LootCat
        {
            Ammo,
            Armor,
            ArmorAccessory,
            WeaponMod,
            ArmorPlugin,
            Medical,
            Grenade,
            Material,
            AdvMaterial,
            AmmoMaterial,
            SupplyMaterial,
            Blueprint,
            Valuable,
            DogTag,
            TacticalUnit,
        }

        private readonly record struct DropEntry(uint Cfg, uint Count, int Weight, int Rank);

        private sealed class LootCatalog
        {
            public Dictionary<(LootCat Cat, int Rank), List<DropEntry>> Buckets { get; } = [];
            public Dictionary<LootCat, int[]> AvailableRanks { get; } = [];
        }

        private static LootCatalog? catalog;
        private static int catalogGen = -1;
        private static readonly object CatalogGate = new();

        private static LootCatalog GetCatalog()
        {
            int gen = TableService.Generation;
            if (catalog is not null && catalogGen == gen)
                return catalog;
            lock (CatalogGate)
            {
                gen = TableService.Generation;
                if (catalog is not null && catalogGen == gen)
                    return catalog;
                catalog = BuildCatalog();
                catalogGen = gen;
                return catalog;
            }
        }

        private static LootCatalog BuildCatalog()
        {
            var cat = new LootCatalog();
            var rankById = new Dictionary<uint, int>();
            foreach (PbMsg row in RawTables.Rows("ItemData"))
            {
                uint id = (uint)row.U(1);
                if (id is >= 3_000_000u and <= 400_000_000u)
                    rankById[id] = (int)row.U(9);
            }
            var esItems = RawTables.ById("EsItemData");

            // Dedup identical (cat, rank, cfg, count) pairs while keeping their max official weight
            var dedup = new Dictionary<(LootCat, int, uint, uint), int>();
            foreach (PbMsg row in RawTables.Rows("EsDropItemData"))
            {
                foreach (var (cfg, count, weight) in Entries(row.Str(2)))
                {
                    if (!TryClassify(cfg, esItems, out LootCat lootCat))
                        continue;
                    int rank = rankById.GetValueOrDefault(cfg, 0);
                    if (rank is < 1 or > 6)
                        continue;
                    var key = (lootCat, rank, cfg, Math.Max(1u, count));
                    int w = Math.Max(1, weight);
                    if (!dedup.TryGetValue(key, out int prev) || w > prev)
                        dedup[key] = w;
                }
            }

            // Include top-tier Red (Rank 6) ballistic armor from EsItemData that EsDropItemData omits (3051026/3052026)
            foreach (uint redArmorCfg in new uint[] { 3051026u, 3052026u })
            {
                if (rankById.GetValueOrDefault(redArmorCfg, 0) == 6)
                    dedup.TryAdd((LootCat.Armor, 6, redArmorCfg, 1u), 100);
            }

            foreach (var ((lootCat, rank, cfg, count), w) in dedup)
            {
                var bKey = (lootCat, rank);
                if (!cat.Buckets.TryGetValue(bKey, out var list))
                    cat.Buckets[bKey] = list = [];
                list.Add(new DropEntry(cfg, count, w, rank));
            }

            foreach (LootCat c in Enum.GetValues<LootCat>())
            {
                cat.AvailableRanks[c] = Enumerable.Range(1, 6)
                    .Where(r => cat.Buckets.TryGetValue((c, r), out var l) && l.Count > 0)
                    .ToArray();
            }

            return cat;
        }

        private static bool TryClassify(uint cfg, IReadOnlyDictionary<ulong, PbMsg> esItems, out LootCat category)
        {
            // Exclude quest-exclusive, mission-only, and boss-proof items from generic/tiered loot pools
            if (cfg / 1000u == 302255u || cfg == 3024304u)
            {
                category = default;
                return false;
            }
            // Exclude items absent from EsItemData or marked unreleased / raid-only / unsellable
            // (f28 != 0, f27 == 0, f9 == 0, or empty f19 store-buyback map — e.g. orphan EsDropItemData 113xxxxx rows
            // containing 3010205, 3010506..3010906, 3011209..3011211, 3130104, 3130206, 3130620..3130623).
            if (!esItems.TryGetValue(cfg, out PbMsg? esRow)
                || esRow.U(28) != 0
                || esRow.U(27) == 0
                || esRow.U(9) == 0
                || !esRow.Has(19))
            {
                category = default;
                return false;
            }
            if (cfg >= 306_000_000u && cfg < 307_000_000u)
            {
                category = LootCat.WeaponMod;
                return true;
            }
            uint pref = cfg / 10000u;
            switch (pref)
            {
                case 307: category = LootCat.Ammo; return true;
                case 301: category = LootCat.Grenade; return true;
                case 313: category = LootCat.Medical; return true;
                case 316: category = LootCat.ArmorPlugin; return true;
                case 319: category = LootCat.TacticalUnit; return true;
                // 304xxxx are wallet currencies/vouchers (3041001 空白密钥, 3041002 制造加急凭证, 3041006 新克朗, etc.)
                // granted only by Green Balls, POI challenges, and quests directly into Profile.Ammo — never physical box loot.
                case 304: category = default; return false;
                case 305:
                    category = cfg / 1000u == 3054u ? LootCat.ArmorAccessory : LootCat.Armor;
                    return true;
                case 302:
                    // Official EsItemData classification (verified across all 14 captures & EsItemData f25/f26):
                    //   - 30253xx: Blueprints (方案)
                    //   - 3024401: DogTag (锈蚀身份牌, enemy-corpse exclusive)
                    //   - f26 == 1 (30240xx 酒 / 30241xx 矿石宝石黄金晶条 / 30242xx 罐头): true sellable Valuables
                    //   - 30219xx 火药 / 30220xx 弹头: AmmoMaterial (弹药箱 / 敌人盒子 / 材料箱)
                    //   - 30229xx 注射液 / 30231xx 能量单元 / 30235xx 装甲板 / 3025405 碳纤维: SupplyMaterial (补给箱 / 杂物箱)
                    //   - f25 == 1 (30252xx 枪械组件 / 30254xx 光导纤维束等 / 30202xx 玻璃 / 30204xx 防弹板): AdvMaterial (材料箱 / 杂物箱III / 敌人盒子)
                    //   - remaining 302xx (塑料/螺丝/金属管/传感器/结构件/电路板/特种化工): Material
                    uint sub = cfg / 100u;
                    if (sub == 30253u) { category = LootCat.Blueprint; return true; }
                    if (sub == 30244u) { category = LootCat.DogTag; return true; }
                    if (esRow.U(26) == 1) { category = LootCat.Valuable; return true; }
                    if (sub is 30219u or 30220u) { category = LootCat.AmmoMaterial; return true; }
                    if (sub is 30229u or 30231u or 30235u || cfg == 3025405u) { category = LootCat.SupplyMaterial; return true; }
                    if (esRow.U(25) == 1 || sub is 30202u or 30204u or 30252u or 30254u)
                    {
                        category = LootCat.AdvMaterial;
                        return true;
                    }
                    category = LootCat.Material;
                    return true;
                default:
                    category = default;
                    return false;
            }
        }

        private static IEnumerable<(uint Cfg, uint Count, int Weight)> Entries(string text)
        {
            foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] f = part.Split(':');
                if (f.Length >= 3 && uint.TryParse(f[0], out uint cfg) && uint.TryParse(f[1], out uint count) && int.TryParse(f[2], out int weight))
                    yield return (cfg, count, weight);
            }
        }

        public static uint EnemyPlan(uint enemyCfg) => 10000 + enemyCfg % 100;

        /// <summary>Observed snapshots are kept strictly for tutorial stages (1000 / 9963 / 9964) where scripted drops matter.</summary>
        public static List<DItem?>? Observed(Random rng, DarkovProfile profile, uint stage, uint plan, bool corpse)
        {
            if (stage is not (1000 or 9963 or 9964))
                return null;
            (uint Cfg, uint Count, uint Cur, uint Max)[][]? sets = corpse ? DarkovLearned.CorpseLoot : DarkovLearned.PlanLoot.GetValueOrDefault((ulong)stage * 1000000 + plan);
            if (sets is null || sets.Length == 0)
                return null;
            var validSets = sets.Where(s => s.Any(st => st.Cfg / 1000 != 302255)).ToArray();
            if (validSets.Length == 0)
                return null;
            var chosen = validSets[rng.Next(validSets.Length)];
            var result = new List<DItem?>();
            foreach (var stack in chosen)
            {
                if (stack.Cfg / 1000 == 302255)
                    continue;
                result.Add(new DItem { Uid = profile.NewUid(), Cfg = stack.Cfg, Count = stack.Count, DurCur = stack.Cur, DurMax = stack.Max });
            }
            return result;
        }

        public static List<DItem?> Roll(
            Random rng,
            DarkovProfile profile,
            uint stage,
            uint plan,
            int slots,
            bool corpse = false,
            ulong v1 = 0,
            uint kind = 0,
            uint worldLevel = 1,
            uint dangerLevel = 1,
            uint enemyRank = 1,
            IReadOnlyList<uint>? entryCalibers = null)
        {
            // 1. Scripted tutorial boxes & spawn starter supply box (kind 109)
            if (v1 != 0 && DarkovLearned.TutorialLoot.TryGetValue(v1, out var exact))
                return exact.Select(st => (DItem?)new DItem { Uid = profile.NewUid(), Cfg = st.Cfg, Count = st.Count, DurCur = st.Cur, DurMax = st.Max }).ToList();
            if (kind == 109)
            {
                return
                [
                    new DItem { Uid = profile.NewUid(), Cfg = 3071001, Count = (uint)rng.Next(25, 31) },
                    new DItem { Uid = profile.NewUid(), Cfg = 3072001, Count = (uint)rng.Next(25, 31) },
                    new DItem { Uid = profile.NewUid(), Cfg = 3130201, Count = 2 },
                    new DItem { Uid = profile.NewUid(), Cfg = 3130101, Count = 2 },
                    new DItem { Uid = profile.NewUid(), Cfg = 3052001, Count = 1, DurCur = 95000, DurMax = 120000 },
                ];
            }
            if (Observed(rng, profile, stage, plan, corpse) is { } tutorialSeen)
                return tutorialSeen;

            var items = RawTables.ById("EsItemData");

            // 2. Explicit special/quest drop plans (>= 900000) directly backed by EsDropItemData
            if (!corpse && plan >= 900000u
                && RawTables.ById("EsDropPlanData").TryGetValue(plan, out PbMsg? planRow) && planRow.Raw(2) is { } raw
                && RawTables.ById("EsDropItemData").TryGetValue(PbMsg.Parse(raw).U(1), out PbMsg? dropItem))
            {
                var explicitEntries = Entries(dropItem.Str(2)).ToList();
                if (explicitEntries.Count > 0)
                    return RollExplicit(rng, profile, explicitEntries, Math.Max(1, slots), items);
            }

            // Raid equipment is rolled once per source. Other item slots retain the generic
            // tier weights below. Keep the actual world level even on high-risk maps.
            uint wl = Math.Clamp(worldLevel, 1u, 6u);
            uint wlMid = (wl - 1u) * 5u + 3u;
            uint wlMax = wl * 5u;
            uint effLevel = dangerLevel > 0 ? Math.Clamp(dangerLevel, 1u, 30u) : wlMid;
            bool isHighRiskBossStage = stage is >= 1201 and <= 1210;
            bool raid = DarkovBalance.Applies(stage) && DarkovPresets.PresetForStage(stage) == 0;

            Source source;
            int sourceTier;
            int minRolls, maxRolls;
            (LootCat Cat, int Weight)[] profileWeights;
            LootCat[] guaranteedCats = [];

            if (corpse)
            {
                if (enemyRank >= 3)
                {
                    // T6: Boss corpse (Cfg=1005, kind=405)
                    source = Source.Boss;
                    sourceTier = 6;
                    minRolls = 4; maxRolls = 6;
                    profileWeights =
                    [
                        (LootCat.Armor, 24), (LootCat.WeaponMod, 20), (LootCat.Valuable, 18),
                        (LootCat.TacticalUnit, 14), (LootCat.Ammo, 12), (LootCat.ArmorPlugin, 8), (LootCat.Blueprint, 4),
                    ];
                }
                else if (enemyRank == 2)
                {
                    // T4: Elite enemy corpse (Cfg=1004, kind=404; verified across official captures: Blueprint + AdvMaterial + Mod + Armor + Ammo + Grenade)
                    source = Source.Elite;
                    sourceTier = 4;
                    minRolls = 3; maxRolls = 4;
                    profileWeights =
                    [
                        (LootCat.Blueprint, 24), (LootCat.AdvMaterial, 24), (LootCat.WeaponMod, 16),
                        (LootCat.Armor, 14), (LootCat.Ammo, 12), (LootCat.ArmorPlugin, 6), (LootCat.Grenade, 4),
                    ];
                }
                else
                {
                    // T0: Normal enemy corpse (Cfg=1001, kind=401; verified across 94 official corpses: DogTag + AmmoMaterial + AdvMaterial + Ammo + Armor, 0% Medical)
                    source = Source.Ordinary;
                    sourceTier = 0;
                    minRolls = 2; maxRolls = 4;
                    profileWeights =
                    [
                        (LootCat.DogTag, 24), (LootCat.AmmoMaterial, 22), (LootCat.Ammo, 22),
                        (LootCat.AdvMaterial, 22), (LootCat.Armor, 10),
                    ];
                }
            }
            else
            {
                (source, sourceTier, minRolls, maxRolls, profileWeights, guaranteedCats) = ContainerProfile(kind);
            }

            // Base 5%-quantized probability table [R1..R6] (sum = 100) for (wl, sourceTier)
            Span<int> rankProbs = stackalloc int[6];
            FillBaseRankProbs(wl, sourceTier, rankProbs);

            // Preserve exact 5% step quantization when applying Stage 2 / high-danger sub-zone / Boss-stage bonuses:
            // each +1 shift moves 5% from the lowest active rank into the highest active rank (never breaking the tier cap).
            int bonusShifts = 0;
            if (isHighRiskBossStage) bonusShifts += 2;
            else if (stage is 1002 or 1004) bonusShifts += 1;
            if (!isHighRiskBossStage && effLevel >= wlMax) bonusShifts += 1;
            if (bonusShifts > 0)
                ApplyFivePercentShift(rankProbs, bonusShifts);

            int rollCount = Math.Max(guaranteedCats.Length, rng.Next(minRolls, maxRolls + 1));
            var catalog = GetCatalog();
            if (raid)
            {
                // Kind 144 has a separate gold valuable roll at depths 3 and 4.
                if (kind == 144 && wl is 3 or 4 && rankProbs[0] >= 5)
                {
                    rankProbs[0] -= 5;
                    rankProbs[4] += 5;
                }
                var loot = RollRaid(rng, profile, kind, source, (int)wl - 1, bonusShifts, rollCount,
                    profileWeights, guaranteedCats, rankProbs, catalog, items, entryCalibers ?? []);
                if (ProtocolDebug.IsModuleEnabled("Darkov"))
                    Log.Information("Darkov raid loot: stage={Stage} depth={Depth} risk={Risk} source={Source} count={Count}",
                        stage, wl, bonusShifts, source, loot.Count);
                return loot;
            }
            var result = new List<DItem?>(rollCount);
            var pickedUnique = new HashSet<uint>();
            int maxRankSeen = 0;

            for (int i = 0; i < rollCount; i++)
            {
                int targetRank = PickRankFromTable(rng, rankProbs);
                LootCat chosenCat = i < guaranteedCats.Length
                    ? guaranteedCats[i]
                    : PickCategoryForRank(rng, profileWeights, catalog, targetRank);
                int actualRank = HighestRankAtOrBelow(catalog.AvailableRanks[chosenCat], targetRank);
                if (!catalog.Buckets.TryGetValue((chosenCat, actualRank), out var bucket) || bucket.Count == 0)
                    continue;
                DropEntry entry = PickEntry(rng, bucket, pickedUnique);
                if (entry.Count == 1 || i < guaranteedCats.Length)
                    pickedUnique.Add(entry.Cfg);
                if (entry.Rank > maxRankSeen)
                    maxRankSeen = entry.Rank;
                result.Add(CreateItem(rng, profile, entry.Cfg, entry.Count, entry.Rank, items));
            }

            if (ProtocolDebug.IsModuleEnabled("Darkov"))
            {
                Log.Information("Darkov Loot: stage={Stage} wl={Wl} dangerLv={Lv} {Src}(T{Tier}) probs=[{R1}/{R2}/{R3}/{R4}/{R5}/{R6}] items={Count} maxRank={MaxRank} cfgs=[{Cfgs}]",
                    stage, wl, effLevel, corpse ? $"corpse(rank={enemyRank})" : $"box(kind={kind})", sourceTier,
                    rankProbs[0], rankProbs[1], rankProbs[2], rankProbs[3], rankProbs[4], rankProbs[5],
                    result.Count, maxRankSeen, string.Join(",", result.Where(x => x is not null).Select(x => $"{x!.Cfg}x{x.Count}")));
            }

            return result;
        }

        /// <summary>
        /// Explicit 5%-quantized rarity tables (R1 White, R2 Green, R3 Blue, R4 Purple, R5 Gold, R6 Red; sum = 100)
        /// indexed by (WorldLevel 1..6, SourceTier 0..6):
        /// T0=NormalMob, T1=JunkI/Ammo/Supply/Material, T2=JunkII, T3=JunkIII/Armor/Mod/Plugin, T4=Elite, T5=Vault, T6=Airdrop/Boss.
        /// Every non-zero entry is a multiple of 5% (minimum jump = 5%).
        /// </summary>
        private static void FillBaseRankProbs(uint wl, int tier, Span<int> dst)
        {
            ReadOnlySpan<int> row = (wl, tier) switch
            {
                // Depth 1 (WL1): White/Green core, Blue starts cleanly at 5%..40%, Purple only in Vaults/Airdrops/Bosses
                (1, 0) => [75, 20, 5, 0, 0, 0],
                (1, 1) => [65, 30, 5, 0, 0, 0],
                (1, 2) => [55, 35, 10, 0, 0, 0],
                (1, 3) => [45, 40, 15, 0, 0, 0],
                (1, 4) => [35, 45, 20, 0, 0, 0],
                (1, 5) => [25, 45, 25, 5, 0, 0],
                (1, _) => [15, 35, 40, 10, 0, 0],

                // Depth 2 (WL2): Green core, ordinary boxes 10-15% Blue / 0% Purple, Tier III/Gear 5% Purple, Vault/Boss 10-20% Purple
                (2, 0) => [55, 40, 5, 0, 0, 0],
                (2, 1) => [45, 45, 10, 0, 0, 0],
                (2, 2) => [35, 50, 15, 0, 0, 0],
                (2, 3) => [25, 50, 20, 5, 0, 0],
                (2, 4) => [15, 45, 35, 5, 0, 0],
                (2, 5) => [10, 35, 45, 10, 0, 0],
                (2, _) => [5, 25, 50, 20, 0, 0],

                // Depth 3 (WL3): Green/Blue core, ordinary boxes 5% Purple, Vault/Boss solid Purple + 5% Gold
                (3, 0) => [30, 55, 15, 0, 0, 0],
                (3, 1) => [20, 55, 20, 5, 0, 0],
                (3, 2) => [15, 50, 30, 5, 0, 0],
                (3, 3) => [10, 40, 40, 10, 0, 0],
                (3, 4) => [5, 25, 55, 15, 0, 0],
                (3, 5) => [0, 20, 55, 20, 5, 0],
                (3, _) => [0, 10, 50, 35, 5, 0],

                // Depth 4 (WL4): Blue/Purple core + Orange rising, Vault/Airdrop/Boss unlock first 5% Red
                (4, 0) => [10, 45, 40, 5, 0, 0],
                (4, 1) => [5, 40, 45, 10, 0, 0],
                (4, 2) => [5, 30, 50, 15, 0, 0],
                (4, 3) => [0, 20, 55, 20, 5, 0],
                (4, 4) => [0, 10, 50, 30, 10, 0],
                (4, 5) => [0, 5, 35, 45, 10, 5],
                (4, _) => [0, 0, 25, 45, 25, 5],

                // Depth 5 (WL5): Purple/Orange core, Tier III/Elite 5% Red, Vault 10% Red, Airdrop/Boss 15% Red
                (5, 0) => [0, 25, 50, 20, 5, 0],
                (5, 1) => [0, 20, 45, 30, 5, 0],
                (5, 2) => [0, 15, 40, 35, 10, 0],
                (5, 3) => [0, 10, 35, 40, 10, 5],
                (5, 4) => [0, 5, 20, 45, 25, 5],
                (5, 5) => [0, 0, 15, 40, 35, 10],
                (5, _) => [0, 0, 5, 30, 50, 15],

                // Depth 6 (WL6): Orange/Red core, 5-30% Red across crates/Elites/Vaults/Bosses
                (_, 0) => [0, 10, 40, 40, 10, 0],
                (_, 1) => [0, 5, 30, 45, 15, 5],
                (_, 2) => [0, 5, 20, 50, 20, 5],
                (_, 3) => [0, 0, 15, 45, 30, 10],
                (_, 4) => [0, 0, 5, 35, 45, 15],
                (_, 5) => [0, 0, 5, 25, 50, 20],
                (_, _) => [0, 0, 0, 15, 55, 30],
            };
            row.CopyTo(dst);
        }

        /// <summary>Moves <paramref name="steps"/> x 5% from the lowest active rarity to the highest active rarity while keeping all values multiples of 5%.</summary>
        private static void ApplyFivePercentShift(Span<int> probs, int steps)
        {
            for (int s = 0; s < steps; s++)
            {
                int low = -1, high = -1;
                for (int i = 0; i < 6; i++)
                {
                    if (probs[i] > 0)
                    {
                        if (low < 0) low = i;
                        high = i;
                    }
                }
                if (low < 0 || high <= low || probs[low] < 10)
                    break;
                probs[low] -= 5;
                probs[high] += 5;
            }
        }

        /// <summary>
        /// Container-specific loot pools calibrated against all 14 official CN captures (225 real-raid boxes + 97 corpses):
        /// each crate type only drops items belonging to its official theme (e.g. 杂物箱I/II = materials + valuables + grenades, 0% ammo/meds;
        /// 弹药箱 = 2 guaranteed ammo + ammo materials/grenades, 0% meds/armor/valuables; 补给箱 = 3..6 stacks of meds + supply materials + grenades;
        /// 材料箱 = craft materials + blueprints, 0% sellable valuables/ammo/meds; 密藏箱 = 4..7 stacks of meds + ammo + blueprints + gear).
        /// </summary>
        private static (Source Source, int Tier, int MinRolls, int MaxRolls, (LootCat, int)[] Weights, LootCat[] Guaranteed) ContainerProfile(uint kind) => kind switch
        {
            // T1: 杂物箱I / 杂物I / 通用杂物箱 (n=61 official: SupplyMaterial/Material ~57%, Valuable ~31%, Grenade ~8%; 0% Ammo/Medical/Armor/Mod)
            122 or 123 or 124 or 140 or 144 or 147 => (Source.Supplies, 1, 2, 3,
            [
                (LootCat.SupplyMaterial, 30), (LootCat.Material, 30), (LootCat.Valuable, 30), (LootCat.Grenade, 10),
            ], []),

            // T2: 杂物箱II / 杂物II / 损毁的好兵 (n=30 official: Material/SupplyMaterial ~53%, Valuable ~32%, Grenade ~15%; 0% Ammo/Medical/Armor/Mod)
            105 or 119 or 145 or 148 or 197 or 198 => (Source.Supplies, 2, 2, 4,
            [
                (LootCat.Material, 30), (LootCat.SupplyMaterial, 26), (LootCat.Valuable, 32), (LootCat.Grenade, 12),
            ], []),

            // T3: 杂物箱III / 杂物III / 重要杂物 (n=6 official: AdvMaterial + Valuable + Material + AmmoMaterial + Grenade + rare Blueprint/ArmorPlugin; 0% Ammo/Medical/Armor/Mod)
            112 or 146 or 149 or 154 or 155 or 156 or 191 or 192 or 193 => (Source.JunkIII, 3, 2, 5,
            [
                (LootCat.AdvMaterial, 34), (LootCat.Valuable, 28), (LootCat.Material, 14),
                (LootCat.AmmoMaterial, 8), (LootCat.Grenade, 8), (LootCat.Blueprint, 4), (LootCat.ArmorPlugin, 4),
            ], []),

            // T5: 被封锁密藏箱 / 被封锁宝箱 (n=2 official: 5..7 stacks, Medical + Ammo + Blueprint + Armor + WeaponMod + Valuable)
            126 or 153 => (Source.Locked, 5, 5, 7,
            [
                (LootCat.Medical, 20), (LootCat.Ammo, 20), (LootCat.Blueprint, 16),
                (LootCat.Armor, 14), (LootCat.WeaponMod, 12), (LootCat.Valuable, 10),
                (LootCat.TacticalUnit, 4), (LootCat.ArmorPlugin, 4),
            ], [LootCat.Medical, LootCat.Ammo]),

            // T5: 密藏箱 / 密码密藏箱 (n=4 official: 4..5 stacks, Medical + Ammo + Blueprint + Armor + WeaponMod + Valuable)
            111 or 113 or 152 or 183 => (Source.Vault, 5, 4, 5,
            [
                (LootCat.Medical, 20), (LootCat.Ammo, 20), (LootCat.Blueprint, 16),
                (LootCat.Armor, 14), (LootCat.WeaponMod, 12), (LootCat.Valuable, 10),
                (LootCat.TacticalUnit, 4), (LootCat.ArmorPlugin, 4),
            ], [LootCat.Medical, LootCat.Ammo]),

            // T6: 空投物资箱 / 武造储藏箱 (Top-tier Airdrops & Weapon Vaults)
            110 or 159 or 195 or 196 => (Source.Air, 6, 4, 6,
            [
                (LootCat.Armor, 24), (LootCat.WeaponMod, 22), (LootCat.Ammo, 18),
                (LootCat.TacticalUnit, 14), (LootCat.Valuable, 12), (LootCat.Medical, 6), (LootCat.Blueprint, 4),
            ], []),

            // T3: 装备箱 / 特殊装备箱 (Armor / Helmet / Backpack + ArmorPlugin / ArmorAccessory / Armor craft materials; 0% Ammo/Medical/Mod/Valuable)
            107 or 121 or 139 or 141 or 182 or 184 or 902 => (Source.Armor, 3, 2, 3,
            [
                (LootCat.Armor, 48), (LootCat.ArmorPlugin, 22), (LootCat.ArmorAccessory, 12),
                (LootCat.SupplyMaterial, 10), (LootCat.Material, 8),
            ], [LootCat.Armor]),

            // T3: 配件箱 / 武器箱 / 特殊配件箱 (WeaponMod + Blueprint + industrial materials + small Grenade; 0% Ammo/Medical/Armor/Valuable)
            134 or 143 or 185 or 903 => (Source.Mods, 3, 2, 3,
            [
                (LootCat.WeaponMod, 52), (LootCat.Blueprint, 22), (LootCat.Material, 18), (LootCat.Grenade, 8),
            ], [LootCat.WeaponMod]),

            // T1: 弹药箱 / 特殊弹药箱 (n=16 official: 16/16 gave 2 Ammo stacks + optional AmmoMaterial 弹头/火药 + small Grenade; 0% Medical/Armor/Valuable/Mod)
            106 or 120 or 127 or 138 or 150 or 180 or 186 or 901 => (Source.Supplies, 1, 2, 4,
            [
                (LootCat.Ammo, 35), (LootCat.AmmoMaterial, 45), (LootCat.Grenade, 20),
            ], [LootCat.Ammo, LootCat.Ammo]),

            // T1: 投掷箱 (kind 187, EsInterMainData f3=301: 100% pure Grenades)
            187 => (Source.Supplies, 1, 2, 3,
            [
                (LootCat.Grenade, 100),
            ], []),

            // T1: 补给箱 / 补给 (n=11 official: 3..7 stacks avg 4.5 — MORE items! Guaranteed 2 Medical + SupplyMaterial 碳纤维/装甲板/能量单元/注射液 + small Grenade; 0% Ammo/Armor/Mod/Valuable)
            103 or 104 or 117 or 118 or 151 or 181 or 188 or 906 => (Source.Supplies, 1, 3, 6,
            [
                (LootCat.SupplyMaterial, 65), (LootCat.Medical, 25), (LootCat.Grenade, 10),
            ], [LootCat.Medical, LootCat.Medical]),

            // T1: 修理箱 / 维修箱 / 特殊药品箱 (Medical + SupplyMaterial; 0% Ammo/Armor/Mod/Valuable/Grenade)
            136 or 137 or 904 => (Source.Supplies, 1, 2, 4,
            [
                (LootCat.Medical, 70), (LootCat.SupplyMaterial, 30),
            ], [LootCat.Medical]),

            // T1: 材料箱 / 特殊材料箱 (n=10 official: 3..5 stacks avg 4.0, AdvMaterial 光导纤维束/枪械组件 + AmmoMaterial/Material + Blueprint + tiny Grenade; 0% Sellable Valuable/Ammo/Medical/Armor/Mod)
            102 or 116 or 142 or 905 => (Source.Supplies, 1, 3, 5,
            [
                (LootCat.AdvMaterial, 38), (LootCat.AmmoMaterial, 24), (LootCat.Material, 14),
                (LootCat.Blueprint, 20), (LootCat.Grenade, 4),
            ], [LootCat.AdvMaterial]),

            // T3: 装备插件箱 (kind 189)
            189 => (Source.Plugins, 3, 2, 3,
            [
                (LootCat.ArmorPlugin, 85), (LootCat.ArmorAccessory, 15),
            ], []),

            // T4: 名枪插件道具 (kind 190)
            190 => (Source.Named, 4, 2, 3,
            [
                (LootCat.WeaponMod, 70), (LootCat.Blueprint, 30),
            ], []),

            // T1: Default fallback (misc boxes, cargo 161, quest boxes 125/157/407)
            _ => (Source.Supplies, 1, 2, 3,
            [
                (LootCat.Material, 30), (LootCat.SupplyMaterial, 25), (LootCat.Valuable, 25),
                (LootCat.AdvMaterial, 12), (LootCat.Grenade, 8),
            ], []),
        };

        /// <summary>Rolls a rarity rank (1..6) directly from the 5%-quantized percentage table (sum = 100).</summary>
        private static int PickRankFromTable(Random rng, ReadOnlySpan<int> probs)
        {
            int total = 0;
            for (int i = 0; i < 6; i++)
                total += probs[i];
            int pick = rng.Next(Math.Max(1, total));
            for (int i = 0; i < 6; i++)
            {
                pick -= probs[i];
                if (pick < 0)
                    return i + 1;
            }
            return 1;
        }

        /// <summary>
        /// Chooses an item category eligible at <paramref name="targetRank"/> (i.e. <c>minRank &lt;= targetRank</c>)
        /// so high-rank-only categories such as <see cref="LootCat.ArmorAccessory"/> (R3+) and <see cref="LootCat.TacticalUnit"/> (R3+)
        /// never force a low-rank roll upward into Blue/Purple. When <paramref name="targetRank"/> == 6 (Red), prefers categories
        /// that actually contain R6 items (Ammo, Armor, Valuable) so Red rolls genuinely award Red loot.
        /// </summary>
        private static LootCat PickCategoryForRank(Random rng, (LootCat Cat, int Weight)[] weights, LootCatalog cat, int targetRank)
        {
            if (targetRank == 6)
            {
                int redTotal = 0;
                foreach (var (c, w) in weights)
                    if (cat.Buckets.TryGetValue((c, 6), out var b) && b.Count > 0)
                        redTotal += w;
                if (redTotal > 0)
                {
                    int rPick = rng.Next(redTotal);
                    foreach (var (c, w) in weights)
                    {
                        if (!cat.Buckets.TryGetValue((c, 6), out var b) || b.Count == 0)
                            continue;
                        rPick -= w;
                        if (rPick < 0)
                            return c;
                    }
                }
                // Preserve strict container category purity: never leak Red Valuables (黄金/晶条) into
                // specialized crates (Material/Medical/Mod/Grenade) whose profile does not include Valuable.
            }
            int total = 0;
            foreach (var (c, w) in weights)
                if (cat.AvailableRanks.TryGetValue(c, out int[]? ranks) && ranks.Length > 0 && ranks[0] <= targetRank)
                    total += w;
            if (total > 0)
            {
                int pick = rng.Next(total);
                foreach (var (c, w) in weights)
                {
                    if (!cat.AvailableRanks.TryGetValue(c, out int[]? ranks) || ranks.Length == 0 || ranks[0] > targetRank)
                        continue;
                    pick -= w;
                    if (pick < 0)
                        return c;
                }
            }
            // Fallback: pick any category in profile that has items
            foreach (var (c, _) in weights)
                if (cat.AvailableRanks.TryGetValue(c, out int[]? ranks) && ranks.Length > 0)
                    return c;
            return LootCat.Material;
        }

        /// <summary>Returns the highest available rank in <paramref name="availableRanks"/> that is &lt;= <paramref name="targetRank"/> (never steps up).</summary>
        private static int HighestRankAtOrBelow(int[] availableRanks, int targetRank)
        {
            int best = availableRanks[0];
            for (int i = 0; i < availableRanks.Length; i++)
            {
                if (availableRanks[i] <= targetRank)
                    best = availableRanks[i];
                else
                    break;
            }
            return best;
        }

        private static DropEntry PickEntry(Random rng, List<DropEntry> bucket, HashSet<uint> avoid)
        {
            int total = 0;
            foreach (var e in bucket)
                total += avoid.Contains(e.Cfg) ? Math.Max(1, e.Weight / 5) : e.Weight;
            int pick = rng.Next(Math.Max(1, total));
            foreach (var e in bucket)
            {
                int w = avoid.Contains(e.Cfg) ? Math.Max(1, e.Weight / 5) : e.Weight;
                pick -= w;
                if (pick < 0)
                    return e;
            }
            return bucket[0];
        }

        private static DItem CreateItem(Random rng, DarkovProfile profile, uint cfg, uint count, int rank, IReadOnlyDictionary<ulong, PbMsg> items)
        {
            var item = new DItem { Uid = profile.NewUid(), Cfg = cfg, Count = Math.Max(1u, count) };
            if (items.TryGetValue(cfg, out PbMsg? info) && info.U(13) > 0)
            {
                item.DurMax = (uint)info.U(13);
                double frac = rank >= 5 ? 0.80 + rng.NextDouble() * 0.20 : 0.55 + rng.NextDouble() * 0.45;
                item.DurCur = (uint)Math.Clamp((long)(item.DurMax * frac), 1L, item.DurMax);
                if (cfg >= 306_000_000u && cfg < 307_000_000u)
                    item.IsModDur = true;
            }
            return item;
        }

        private static List<DItem?> RollExplicit(
            Random rng,
            DarkovProfile profile,
            List<(uint Cfg, uint Count, int Weight)> entries,
            int slots,
            IReadOnlyDictionary<ulong, PbMsg> items)
        {
            var result = new List<DItem?>();
            int total = entries.Sum(e => Math.Max(1, e.Weight));
            for (int i = 0; i < slots; i++)
            {
                int pick = rng.Next(total);
                foreach (var e in entries)
                {
                    pick -= Math.Max(1, e.Weight);
                    if (pick >= 0) continue;
                    result.Add(CreateItem(rng, profile, e.Cfg, e.Count, 3, items));
                    break;
                }
            }
            return result;
        }
    }
}
