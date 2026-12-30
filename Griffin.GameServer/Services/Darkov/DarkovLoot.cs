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
    public static class DarkovLoot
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
            Blueprint,
            Valuable,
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

            // Dedup identical (cat, rank, cfg, count) pairs while keeping their max official weight
            var dedup = new Dictionary<(LootCat, int, uint, uint), int>();
            foreach (PbMsg row in RawTables.Rows("EsDropItemData"))
            {
                foreach (var (cfg, count, weight) in Entries(row.Str(2)))
                {
                    if (!TryClassify(cfg, out LootCat lootCat))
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

        private static bool TryClassify(uint cfg, out LootCat category)
        {
            // Exclude quest-exclusive, mission-only, and boss-proof items from generic/tiered loot pools
            if (cfg / 1000u == 302255u || cfg == 3024304u)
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
                    uint sub = cfg / 100u;
                    if (sub == 30253u) { category = LootCat.Blueprint; return true; }
                    if (sub is >= 30240u and <= 30244u or 30252u or 30254u) { category = LootCat.Valuable; return true; }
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
            uint enemyRank = 1)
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

            // 3. Discrete 5%-step tiered loot driven by WorldLevel (Depth 1..6), container/enemy tier (T0..T6),
            //    map stage (Zone 1 vs Zone 2 vs High-Risk Boss), and local sub-zone danger.
            //    Every non-zero rarity probability is an explicit multiple of 5% (minimum non-zero step = 5%,
            //    generously rounded upward from higher rarities, remainder on the base rarity, summing to 100%).
            //    Key invariant: Rank is rolled FIRST from this exact 5%-step table, then category is chosen only
            //    from categories with minRank <= targetRank (never upgrading a low-rank roll into Blue/Purple).
            uint wl = Math.Clamp(worldLevel, 1u, 6u);
            uint wlMid = (wl - 1u) * 5u + 3u;
            uint wlMax = wl * 5u;
            uint effLevel = dangerLevel > 0 ? Math.Clamp(dangerLevel, 1u, 30u) : wlMid;
            bool isHighRiskBossStage = stage is >= 1201 and <= 1210;
            uint effectiveWl = isHighRiskBossStage ? 6u : wl;

            int sourceTier;
            int minRolls, maxRolls;
            (LootCat Cat, int Weight)[] profileWeights;

            if (corpse)
            {
                if (enemyRank >= 3)
                {
                    // T6: Boss corpse
                    sourceTier = 6;
                    minRolls = 4; maxRolls = 6;
                    profileWeights =
                    [
                        (LootCat.Armor, 24), (LootCat.WeaponMod, 22), (LootCat.Valuable, 20),
                        (LootCat.TacticalUnit, 14), (LootCat.Ammo, 14), (LootCat.ArmorPlugin, 10), (LootCat.Medical, 8),
                    ];
                }
                else if (enemyRank == 2)
                {
                    // T4: Elite enemy corpse
                    sourceTier = 4;
                    minRolls = 3; maxRolls = 4;
                    profileWeights =
                    [
                        (LootCat.Ammo, 24), (LootCat.Armor, 20), (LootCat.WeaponMod, 16),
                        (LootCat.Medical, 16), (LootCat.Valuable, 14), (LootCat.ArmorPlugin, 10), (LootCat.Material, 10),
                    ];
                }
                else
                {
                    // T0: Normal enemy corpse
                    sourceTier = 0;
                    minRolls = 2; maxRolls = 3;
                    profileWeights =
                    [
                        (LootCat.Ammo, 30), (LootCat.Material, 24), (LootCat.Valuable, 16),
                        (LootCat.Medical, 14), (LootCat.Armor, 10), (LootCat.Grenade, 4), (LootCat.ArmorPlugin, 2),
                    ];
                }
            }
            else
            {
                (sourceTier, minRolls, maxRolls, profileWeights) = ContainerProfile(kind);
            }

            // Base 5%-quantized probability table [R1..R6] (sum = 100) for (effectiveWl, sourceTier)
            Span<int> rankProbs = stackalloc int[6];
            FillBaseRankProbs(effectiveWl, sourceTier, rankProbs);

            // Preserve exact 5% step quantization when applying Stage 2 / high-danger sub-zone / Boss-stage bonuses:
            // each +1 shift moves 5% from the lowest active rank into the highest active rank (never breaking the tier cap).
            int bonusShifts = 0;
            if (isHighRiskBossStage) bonusShifts += 2;
            else if (stage is 1002 or 1004) bonusShifts += 1;
            if (!isHighRiskBossStage && effLevel >= wlMax) bonusShifts += 1;
            if (bonusShifts > 0)
                ApplyFivePercentShift(rankProbs, bonusShifts);

            int rollCount = rng.Next(minRolls, maxRolls + 1);
            var catalog = GetCatalog();
            var result = new List<DItem?>(rollCount);
            var pickedUnique = new HashSet<uint>();
            int maxRankSeen = 0;

            for (int i = 0; i < rollCount; i++)
            {
                int targetRank = PickRankFromTable(rng, rankProbs);
                LootCat chosenCat = PickCategoryForRank(rng, profileWeights, catalog, targetRank);
                int actualRank = HighestRankAtOrBelow(catalog.AvailableRanks[chosenCat], targetRank);
                if (!catalog.Buckets.TryGetValue((chosenCat, actualRank), out var bucket) || bucket.Count == 0)
                    continue;
                DropEntry entry = PickEntry(rng, bucket, pickedUnique);
                if (entry.Count == 1)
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

                // Depth 6 (WL6) & High-Risk Boss Maps (1201..1210): Orange/Red core, 5-30% Red across crates/Elites/Vaults/Bosses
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

        private static (int Tier, int MinRolls, int MaxRolls, (LootCat, int)[] Weights) ContainerProfile(uint kind) => kind switch
        {
            // T1: 杂物箱I / 杂物I (Tier 1 common junk)
            144 or 147 => (1, 2, 3,
            [
                (LootCat.Material, 46), (LootCat.Valuable, 30), (LootCat.Medical, 14),
                (LootCat.Ammo, 10),
            ]),

            // T2: 杂物箱II / 杂物II / 损毁的好兵 (Tier 2 mid containers)
            105 or 119 or 145 or 148 or 197 or 198 => (2, 2, 3,
            [
                (LootCat.Material, 32), (LootCat.Valuable, 28), (LootCat.Medical, 14),
                (LootCat.Ammo, 10), (LootCat.ArmorPlugin, 6), (LootCat.Armor, 6), (LootCat.Blueprint, 4),
            ]),

            // T3: 杂物箱III / 杂物III / 重要杂物 (Tier 3 common high-value crates; below Vaults)
            112 or 146 or 149 or 154 or 155 or 156 or 191 or 192 or 193 => (3, 3, 4,
            [
                (LootCat.Valuable, 32), (LootCat.Material, 26), (LootCat.ArmorPlugin, 12),
                (LootCat.WeaponMod, 10), (LootCat.Blueprint, 10), (LootCat.TacticalUnit, 6), (LootCat.ArmorAccessory, 4),
            ]),

            // T5: 密藏箱 / 密码密藏箱 / 被封锁宝箱 / 被封锁密藏箱 (High-tier Vaults & Safes!)
            111 or 113 or 126 or 152 or 153 or 183 => (5, 3, 5,
            [
                (LootCat.Valuable, 30), (LootCat.Armor, 18), (LootCat.WeaponMod, 18),
                (LootCat.TacticalUnit, 14), (LootCat.ArmorPlugin, 12), (LootCat.ArmorAccessory, 8),
            ]),

            // T6: 空投物资箱 / 武造储藏箱 (Top-tier Airdrops & Weapon Vaults!)
            110 or 159 or 195 or 196 => (6, 4, 6,
            [
                (LootCat.Armor, 24), (LootCat.WeaponMod, 24), (LootCat.Ammo, 18),
                (LootCat.TacticalUnit, 14), (LootCat.Valuable, 12), (LootCat.Medical, 8),
            ]),

            // T3: 装备箱 (Armor / Helmet / Backpack crates)
            107 or 121 or 139 or 141 or 182 or 184 => (3, 2, 3,
            [
                (LootCat.Armor, 60), (LootCat.ArmorPlugin, 26), (LootCat.ArmorAccessory, 14),
            ]),

            // T3: 配件箱 (Weapon attachment crates)
            143 or 185 => (3, 2, 3,
            [
                (LootCat.WeaponMod, 75), (LootCat.Blueprint, 25),
            ]),

            // T1: 弹药箱 / 投掷箱 (Ammo & Grenade crates)
            106 or 120 or 127 or 138 or 150 or 180 or 186 or 187 => (1, 2, 3,
            [
                (LootCat.Ammo, 82), (LootCat.Grenade, 18),
            ]),

            // T1: 补给箱 / 修理箱 (Medical, Repair plates, Stims, Radiators)
            103 or 104 or 117 or 118 or 136 or 137 or 151 or 181 or 188 => (1, 2, 4,
            [
                (LootCat.Medical, 82), (LootCat.Grenade, 18),
            ]),

            // T1: 材料箱 (Crafting materials)
            102 or 116 or 142 => (1, 3, 4,
            [
                (LootCat.Material, 84), (LootCat.Blueprint, 16),
            ]),

            // T3: 装备插件箱 (kind 189)
            189 => (3, 2, 3,
            [
                (LootCat.ArmorPlugin, 85), (LootCat.ArmorAccessory, 15),
            ]),

            // T1: Default fallback (misc boxes, cargo 161, quest boxes 125/157/407)
            _ => (1, 2, 3,
            [
                (LootCat.Material, 32), (LootCat.Valuable, 26), (LootCat.Ammo, 18),
                (LootCat.Medical, 14), (LootCat.Armor, 6), (LootCat.WeaponMod, 4),
            ]),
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
                // Even if a specialized crate (e.g. Material/Medical/Mod) has no R6 in its own categories,
                // award a Red Valuable (一袋黄金 / 一盒坍塌晶条) so a Red roll always feels like a real Red drop.
                if (cat.Buckets.TryGetValue((LootCat.Valuable, 6), out var redVal) && redVal.Count > 0)
                    return LootCat.Valuable;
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
