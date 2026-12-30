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
            Currency,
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
                case 304: category = LootCat.Currency; return true;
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

            // 3. Tiered open-world container & enemy corpse loot driven by area stage, WorldLevel, local enemy level, enemy rank, and container kind
            uint wl = Math.Max(1u, worldLevel);
            uint effLevel = dangerLevel > 1 ? Math.Clamp(dangerLevel, 1u, 30u)
                : stage is >= 1201 and <= 1210 ? 30u
                : Math.Clamp((wl - 1u) * 5u + 2u, 1u, 30u);

            // Smooth level progression: Lv.1 -> 1.1, Lv.10 -> 2.3, Lv.20 -> 3.6, Lv.30 -> 4.9
            double baseTier = 1.1 + (effLevel - 1u) * (3.8 / 29.0);
            double stageBonus = stage switch
            {
                1002 => 0.45,                         // 猩红矿脉 (Zone 2)
                1004 => 0.50,                         // 数字荒原
                >= 1201 and <= 1210 => 0.75,          // 深度高危/Boss区
                _ => 0.0,                             // 锈迹荒原 (Zone 1)
            };

            double sourceBonus;
            int minRolls, maxRolls;
            (LootCat Cat, int Weight)[] profileWeights;

            if (corpse)
            {
                if (enemyRank >= 3)
                {
                    // Boss corpse: guaranteed high-tier gear, mods, tactical units, valuables, AP/Ace ammo
                    sourceBonus = 1.60;
                    minRolls = 4; maxRolls = 6;
                    profileWeights =
                    [
                        (LootCat.Armor, 24), (LootCat.WeaponMod, 22), (LootCat.Valuable, 20),
                        (LootCat.TacticalUnit, 14), (LootCat.Ammo, 14), (LootCat.ArmorPlugin, 10), (LootCat.Medical, 8),
                    ];
                }
                else if (enemyRank == 2)
                {
                    // Elite enemy corpse
                    sourceBonus = 0.85;
                    minRolls = 3; maxRolls = 4;
                    profileWeights =
                    [
                        (LootCat.Ammo, 24), (LootCat.Armor, 20), (LootCat.WeaponMod, 16),
                        (LootCat.Medical, 16), (LootCat.Valuable, 14), (LootCat.ArmorPlugin, 10), (LootCat.Material, 10),
                    ];
                }
                else
                {
                    // Normal enemy corpse
                    sourceBonus = 0.0;
                    minRolls = 2; maxRolls = 3;
                    profileWeights =
                    [
                        (LootCat.Ammo, 30), (LootCat.Material, 22), (LootCat.Valuable, 18),
                        (LootCat.Medical, 16), (LootCat.Armor, 10), (LootCat.Grenade, 6), (LootCat.ArmorPlugin, 4),
                    ];
                }
            }
            else
            {
                (sourceBonus, minRolls, maxRolls, profileWeights) = ContainerProfile(kind);
            }

            double targetTier = Math.Clamp(baseTier + stageBonus + sourceBonus, 1.0, 6.0);
            int rollCount = rng.Next(minRolls, maxRolls + 1);
            var catalog = GetCatalog();
            var result = new List<DItem?>(rollCount);
            var pickedUnique = new HashSet<uint>();
            int maxRankSeen = 0;

            for (int i = 0; i < rollCount; i++)
            {
                LootCat chosenCat = PickCategory(rng, profileWeights, catalog);
                int chosenRank = PickRank(rng, catalog.AvailableRanks[chosenCat], targetTier);
                if (!catalog.Buckets.TryGetValue((chosenCat, chosenRank), out var bucket) || bucket.Count == 0)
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
                Log.Information("Darkov Loot: stage={Stage} wl={Wl} dangerLv={Lv} {Src} -> targetTier={Tier:F2} items={Count} maxRank={MaxRank} cfgs=[{Cfgs}]",
                    stage, wl, effLevel, corpse ? $"corpse(rank={enemyRank})" : $"box(kind={kind})",
                    targetTier, result.Count, maxRankSeen, string.Join(",", result.Where(x => x is not null).Select(x => $"{x!.Cfg}x{x.Count}")));
            }

            return result;
        }

        private static (double Bonus, int MinRolls, int MaxRolls, (LootCat, int)[] Weights) ContainerProfile(uint kind) => kind switch
        {
            // 杂物箱I / 杂物I (Tier 1 common junk)
            144 or 147 => (-0.40, 2, 3,
            [
                (LootCat.Material, 42), (LootCat.Valuable, 28), (LootCat.Medical, 14),
                (LootCat.Ammo, 10), (LootCat.Currency, 6),
            ]),

            // 杂物箱II / 杂物II / 损毁的好兵 (Tier 2 mid containers)
            105 or 119 or 145 or 148 or 197 or 198 => (0.15, 2, 4,
            [
                (LootCat.Material, 30), (LootCat.Valuable, 26), (LootCat.Medical, 14),
                (LootCat.Ammo, 12), (LootCat.ArmorPlugin, 8), (LootCat.Armor, 6), (LootCat.Blueprint, 4),
            ]),

            // 杂物箱III / 杂物III / 重要杂物 (Tier 3 high-value containers)
            112 or 146 or 149 or 154 or 155 or 156 or 191 or 192 or 193 => (0.75, 3, 5,
            [
                (LootCat.Valuable, 30), (LootCat.Material, 22), (LootCat.ArmorPlugin, 14),
                (LootCat.WeaponMod, 12), (LootCat.TacticalUnit, 10), (LootCat.Blueprint, 8), (LootCat.ArmorAccessory, 4),
            ]),

            // 密藏箱 / 密码密藏箱 / 被封锁宝箱 / 被封锁密藏箱 (High-tier Vaults & Safes!)
            111 or 113 or 126 or 152 or 153 or 183 => (1.35, 3, 5,
            [
                (LootCat.Valuable, 30), (LootCat.Armor, 18), (LootCat.WeaponMod, 18),
                (LootCat.TacticalUnit, 14), (LootCat.ArmorPlugin, 12), (LootCat.ArmorAccessory, 8),
            ]),

            // 空投物资箱 / 武造储藏箱 (Top-tier Airdrops & Weapon Vaults!)
            110 or 159 or 195 or 196 => (1.50, 4, 6,
            [
                (LootCat.Armor, 24), (LootCat.WeaponMod, 24), (LootCat.Ammo, 18),
                (LootCat.TacticalUnit, 14), (LootCat.Valuable, 12), (LootCat.Medical, 8),
            ]),

            // 装备箱 (Armor / Helmet / Backpack crates)
            107 or 121 or 139 or 141 or 182 or 184 => (0.45, 2, 3,
            [
                (LootCat.Armor, 58), (LootCat.ArmorPlugin, 26), (LootCat.ArmorAccessory, 16),
            ]),

            // 配件箱 (Weapon attachment crates)
            143 or 185 => (0.55, 2, 3,
            [
                (LootCat.WeaponMod, 75), (LootCat.Blueprint, 25),
            ]),

            // 弹药箱 / 投掷箱 (Ammo & Grenade crates)
            106 or 120 or 127 or 138 or 150 or 180 or 186 or 187 => (0.35, 2, 4,
            [
                (LootCat.Ammo, 80), (LootCat.Grenade, 20),
            ]),

            // 补给箱 / 修理箱 (Medical, Repair plates, Stims, Radiators)
            103 or 104 or 117 or 118 or 136 or 137 or 151 or 181 or 188 => (0.35, 2, 4,
            [
                (LootCat.Medical, 82), (LootCat.Grenade, 18),
            ]),

            // 材料箱 (Crafting materials)
            102 or 116 or 142 => (0.25, 3, 4,
            [
                (LootCat.Material, 76), (LootCat.Blueprint, 14), (LootCat.Currency, 10),
            ]),

            // 装备插件箱 (kind 189)
            189 => (0.50, 2, 3,
            [
                (LootCat.ArmorPlugin, 85), (LootCat.ArmorAccessory, 15),
            ]),

            // Default fallback (misc boxes, cargo 161, quest boxes 125/157/407)
            _ => (0.20, 2, 4,
            [
                (LootCat.Material, 28), (LootCat.Valuable, 24), (LootCat.Ammo, 18),
                (LootCat.Medical, 14), (LootCat.Armor, 8), (LootCat.WeaponMod, 8),
            ]),
        };

        private static LootCat PickCategory(Random rng, (LootCat Cat, int Weight)[] weights, LootCatalog cat)
        {
            int total = 0;
            foreach (var (c, w) in weights)
                if (cat.AvailableRanks.TryGetValue(c, out int[]? ranks) && ranks.Length > 0)
                    total += w;
            if (total <= 0)
                return LootCat.Material;
            int pick = rng.Next(total);
            foreach (var (c, w) in weights)
            {
                if (!cat.AvailableRanks.TryGetValue(c, out int[]? ranks) || ranks.Length == 0)
                    continue;
                pick -= w;
                if (pick < 0)
                    return c;
            }
            return LootCat.Material;
        }

        private static int PickRank(Random rng, int[] availableRanks, double targetTier)
        {
            if (availableRanks.Length == 1)
                return availableRanks[0];
            // Gaussian bell centered on targetTier (sigma = 0.85) so low zones stay low-rarity and high zones/safes roll purple/gold/red.
            Span<double> weights = stackalloc double[availableRanks.Length];
            double total = 0;
            for (int i = 0; i < availableRanks.Length; i++)
            {
                double diff = availableRanks[i] - targetTier;
                double w = Math.Exp(-0.5 * (diff * diff) / (0.85 * 0.85));
                weights[i] = w;
                total += w;
            }
            double pick = rng.NextDouble() * total;
            for (int i = 0; i < availableRanks.Length; i++)
            {
                pick -= weights[i];
                if (pick <= 0)
                    return availableRanks[i];
            }
            return availableRanks[^1];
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
