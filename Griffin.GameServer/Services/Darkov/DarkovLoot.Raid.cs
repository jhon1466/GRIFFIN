namespace Griffin.GameServer.Services.Darkov
{
    public static partial class DarkovLoot
    {
        // Depth indices in this file run from 0 to 5. One distribution per container. Columns: no equipment, white, green, blue, purple, gold, red.
        // The rest of the contents still use the existing category and stack weights.
        private enum Source { Ordinary, Supplies, JunkIII, Armor, Mods, Plugins, Named, Elite, Vault, Locked, Air, Boss }

        private static readonly Dictionary<Source, int[][]> EquipmentOdds = new()
        {
            [Source.Ordinary] =
            [
                [ 85,  15,   0,   0,   0,   0,   0],
                [ 80,  20,   0,   0,   0,   0,   0],
                [ 75,  10,  15,   0,   0,   0,   0],
                [ 75,   0,  15,  10,   0,   0,   0],
                [ 70,   0,  10,  15,   5,   0,   0],
                [ 70,   0,   0,  15,  15,   0,   0],
            ],
            [Source.Supplies] =
            [
                [100,   0,   0,   0,   0,   0,   0],
                [100,   0,   0,   0,   0,   0,   0],
                [100,   0,   0,   0,   0,   0,   0],
                [100,   0,   0,   0,   0,   0,   0],
                [100,   0,   0,   0,   0,   0,   0],
                [100,   0,   0,   0,   0,   0,   0],
            ],
            [Source.JunkIII] =
            [
                [ 95,   5,   0,   0,   0,   0,   0],
                [ 95,   0,   5,   0,   0,   0,   0],
                [ 95,   0,   5,   0,   0,   0,   0],
                [ 95,   0,   0,   5,   0,   0,   0],
                [ 95,   0,   0,   5,   0,   0,   0],
                [ 95,   0,   0,   0,   5,   0,   0],
            ],
            [Source.Armor] =
            [
                [  0,  75,  25,   0,   0,   0,   0],
                [  0,  30,  55,  15,   0,   0,   0],
                [  0,  10,  40,  40,  10,   0,   0],
                [  0,   0,  15,  45,  35,   5,   0],
                [  0,   0,   5,  25,  55,  15,   0],
                [  0,   0,   0,  15,  60,  25,   0],
            ],
            [Source.Mods] =
            [
                [  0,  90,   0,  10,   0,   0,   0],
                [  0,  75,   0,  25,   0,   0,   0],
                [  0,  50,   0,  50,   0,   0,   0],
                [  0,  30,   0,  65,   0,   5,   0],
                [  0,  15,   0,  70,   0,  15,   0],
                [  0,   0,   0,  75,   0,  25,   0],
            ],
            [Source.Plugins] =
            [
                [  0,  75,  25,   0,   0,   0,   0],
                [  0,  35,  50,  15,   0,   0,   0],
                [  0,  15,  40,  35,  10,   0,   0],
                [  0,   0,  20,  45,  30,   5,   0],
                [  0,   0,   5,  35,  45,  15,   0],
                [  0,   0,   0,  20,  55,  25,   0],
            ],
            [Source.Named] =
            [
                [ 20,  65,   0,  15,   0,   0,   0],
                [ 15,  50,   0,  35,   0,   0,   0],
                [ 10,  25,   0,  60,   0,   5,   0],
                [  5,  15,   0,  65,   0,  15,   0],
                [  0,   0,   0,  70,   0,  30,   0],
                [  0,   0,   0,  55,   0,  45,   0],
            ],
            [Source.Elite] =
            [
                [ 20,  55,  25,   0,   0,   0,   0],
                [ 15,  35,  40,  10,   0,   0,   0],
                [ 10,  10,  40,  35,   5,   0,   0],
                [ 10,   0,  15,  40,  30,   5,   0],
                [  5,   0,   5,  25,  50,  15,   0],
                [  5,   0,   0,  15,  50,  25,   5],
            ],
            [Source.Vault] =
            [
                [ 25,  45,  30,   0,   0,   0,   0],
                [ 20,  25,  25,  30,   0,   0,   0],
                [ 15,   5,  30,  35,  15,   0,   0],
                [ 10,   0,  10,  30,  40,  10,   0],
                [  5,   0,   0,  25,  55,  15,   0],
                [  5,   0,   0,  10,  50,  30,   5],
            ],
            [Source.Locked] =
            [
                [ 10,  30,  55,   5,   0,   0,   0],
                [  5,  15,  25,  50,   5,   0,   0],
                [  5,   0,  20,  45,  25,   5,   0],
                [  5,   0,   5,  30,  45,  15,   0],
                [  0,   0,   0,  15,  50,  30,   5],
                [  0,   0,   0,   5,  40,  45,  10],
            ],
            [Source.Air] =
            [
                [  5,  35,  45,  15,   0,   0,   0],
                [  5,  10,  25,  50,  10,   0,   0],
                [  0,   0,  15,  45,  30,  10,   0],
                [  0,   0,   0,  25,  50,  25,   0],
                [  0,   0,   0,  10,  35,  45,  10],
                [  0,   0,   0,   0,  25,  55,  20],
            ],
            [Source.Boss] =
            [
                [  0,  35,  45,  20,   0,   0,   0],
                [  0,  10,  25,  50,  15,   0,   0],
                [  0,   0,  15,  40,  30,  15,   0],
                [  0,   0,   0,  15,  40,  35,  10],
                [  0,   0,   0,   0,  15,  50,  35],
                [  0,   0,   0,   0,   0,  30,  70],
            ],
        };

        private static readonly int[][] AmmoOdds =
        [
            [90, 10,  0,  0,  0,  0],
            [60, 35,  5,  0,  0,  0],
            [10, 50, 35,  5,  0,  0],
            [ 0, 10, 45, 35, 10,  0],
            [ 0,  0, 15, 45, 35,  5],
            [ 0,  0,  0, 25, 60, 15],
        ];
        private static readonly int[] RepeatCaliber = [0, 0, 50, 60, 70, 75];
        private static readonly int[] LightMediumCount = [0, 0, 30, 35, 35, 40];
        private static readonly int[] HeavyShellCount = [10, 10, 10, 10, 15, 15];
        private static readonly int[] CraftSupplyChance = [0, 0, 10, 20, 30, 40];

        // Conditional single-step upgrades from green, blue, purple and gold respectively.
        private static readonly int[][] ValuableOdds =
        [
            [20,  0,  0,  0], [25, 15,  0,  0], [25, 20, 10,  0],
            [25, 20, 15,  5], [30, 25, 15,  5], [30, 25, 20, 10],
        ];

        private static bool Equipment(LootCat cat) =>
            cat is LootCat.Armor or LootCat.ArmorAccessory or LootCat.WeaponMod or LootCat.ArmorPlugin or LootCat.TacticalUnit;

        private static int RollEquipment(Random rng, Source source, int depth, int risk)
        {
            ReadOnlySpan<int> row = EquipmentOdds[source][depth];
            int pick = rng.Next(100);
            if (pick < row[0]) return 0;
            int high = 6;
            while (row[high] == 0) high--;

            // Move mass from the lowest unlocked colours to the highest without changing the empty rate.
            int bonus = depth < 2 ? 0 : risk * (row[high] >= 30 ? 10 : 5);
            pick -= row[0];
            for (int i = 1; i < high; i++)
            {
                int moved = Math.Min(row[i], bonus);
                bonus -= moved;
                pick -= row[i] - moved;
                if (pick < 0) return i;
            }
            return high;
        }

        private static LootCat PrimaryCategory(Random rng, Source source, int rank,
            (LootCat Cat, int Weight)[] weights, LootCatalog catalog)
        {
            if (source is Source.Armor or Source.Ordinary) return LootCat.Armor;
            if (source is Source.Plugins or Source.JunkIII) return LootCat.ArmorPlugin;
            if (source is Source.Mods or Source.Named) return LootCat.WeaponMod;

            // A red roll must not be consumed by ammunition or a valuable.
            bool Supports(LootCat cat) => Equipment(cat) && catalog.Buckets.ContainsKey((cat, rank));
            int total = 0;
            foreach (var (cat, weight) in weights)
                if (Supports(cat)) total += weight;
            if (total == 0) return LootCat.Armor;
            int pick = rng.Next(total);
            foreach (var (cat, weight) in weights)
                if (Supports(cat) && (pick -= weight) < 0) return cat;
            return LootCat.Armor;
        }

        private static DropEntry UpgradeValuable(Random rng, int depth, DropEntry item, LootCatalog catalog,
            IReadOnlyDictionary<ulong, PbMsg> items)
        {
            if (item.Count != 1 || item.Rank is < 2 or > 5 ||
                rng.Next(100) >= ValuableOdds[depth][item.Rank - 2] ||
                !items.TryGetValue(item.Cfg, out var old) || old.U(8) != 3041001 ||
                !catalog.Buckets.TryGetValue((LootCat.Valuable, item.Rank + 1), out var higher))
                return item;

            bool Eligible(DropEntry e) => e.Count == 1 && items.TryGetValue(e.Cfg, out var next)
                && next.U(8) == old.U(8) && next.U(9) > old.U(9);
            int total = 0;
            foreach (var e in higher)
                if (Eligible(e)) total += e.Weight;
            if (total == 0) return item;
            int pick = rng.Next(total);
            foreach (var e in higher)
                if (Eligible(e) && (pick -= e.Weight) < 0) return e;
            return item;
        }

        private static DropEntry AmmoStack(Random rng, int depth, int slot, IReadOnlyList<uint> calibers)
        {
            // Calibers are fixed at entry. The primary weapon never loses its guaranteed stack.
            uint caliber = calibers[0];
            if (slot == 1 && calibers.Count > 1 && rng.Next(100) >= RepeatCaliber[depth])
                caliber = calibers[1];
            int rank = PickRankFromTable(rng, AmmoOdds[depth]);
            uint variant = rank == 6 ? (rng.Next(2) == 0 ? 16u : 26u) : (uint)rank;
            int count = caliber >= 3073 ? HeavyShellCount[depth]
                : depth < 2 ? rng.Next(25, 31) : LightMediumCount[depth];
            return new DropEntry(caliber * 1000 + variant, (uint)count, 1, rank);
        }

        private static List<DItem?> RollRaid(Random rng, DarkovProfile profile, uint kind, Source source,
            int depth, int risk, int count, (LootCat Cat, int Weight)[] weights, LootCat[] guaranteed,
            ReadOnlySpan<int> ranks, LootCatalog catalog, IReadOnlyDictionary<ulong, PbMsg> items,
            IReadOnlyList<uint> calibers)
        {
            int best = RollEquipment(rng, source, depth, risk);
            int primary = guaranteed.Length > 0 && Equipment(guaranteed[0]) ? 0 : guaranteed.Length;
            int secondaryCap = Math.Min(4, best);
            bool ammoBox = guaranteed is [LootCat.Ammo, LootCat.Ammo];
            var remaining = weights.Where(w => Equipment(w.Cat)
                ? catalog.AvailableRanks[w.Cat] is [var first, ..] && first <= secondaryCap
                : !ammoBox || w.Cat != LootCat.Ammo).ToArray();
            var result = new List<DItem?>(count);
            var used = new HashSet<uint>();

            for (int i = 0; i < count; i++)
            {
                DropEntry entry;
                if (calibers.Count > 0 && i < guaranteed.Length && guaranteed[i] == LootCat.Ammo)
                {
                    entry = AmmoStack(rng, depth, ammoBox ? i : 0, calibers);
                    if (!items.ContainsKey(entry.Cfg)) continue;
                }
                else
                {
                    bool main = i == primary && best != 0;
                    int rank = main ? best : PickRankFromTable(rng, ranks);
                    bool goldValuable = kind == 144 && depth is 2 or 3 && rank == 5;
                    LootCat category = main ? PrimaryCategory(rng, source, rank, weights, catalog)
                        : i < guaranteed.Length ? guaranteed[i]
                        : goldValuable ? LootCat.Valuable
                        : PickCategoryForRank(rng, remaining, catalog, rank);
                    if (Equipment(category) && !main) rank = Math.Min(rank, secondaryCap);

                    var available = catalog.AvailableRanks[category];
                    if (available.Length == 0) continue;
                    int actual = HighestRankAtOrBelow(available, rank);
                    entry = PickEntry(rng, catalog.Buckets[(category, actual)], used);
                    if (category == LootCat.Valuable && !goldValuable)
                        entry = UpgradeValuable(rng, depth, entry, catalog, items);
                    if (Equipment(category)) entry = entry with { Count = 1 };
                }
                if (entry.Count == 1 || i < guaranteed.Length) used.Add(entry.Cfg);
                result.Add(CreateItem(rng, profile, entry.Cfg, entry.Count, entry.Rank, items));
            }

            if (kind is 102 or 116 or 142 or 905 && rng.Next(100) < CraftSupplyChance[depth]
                && items.ContainsKey(3022003) && items.ContainsKey(3021903))
            {
                result.Add(CreateItem(rng, profile, 3022003, 30, 3, items));
                result.Add(CreateItem(rng, profile, 3021903, 1, 4, items));
            }
            return result;
        }
    }
}
