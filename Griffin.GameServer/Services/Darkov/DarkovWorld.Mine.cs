namespace Griffin.GameServer.Services.Darkov
{
    public sealed partial class DarkovWorld
    {
        // Mine 1002, variant 3 only. The stage's f9 is not a complete allow-list:
        // all three entries also contained 10022008..10022014. Do not apply these
        // estimates to other depths or to later quest/weather summons.
        private static Dictionary<ulong, uint[]> MineRoster(Random rng)
        {
            var plan = new Dictionary<ulong, uint[]>();
            var groups = RawTables.ById("EsEnemyGroupConfigData");
            var enemies = RawTables.ById("EsEnemyConfigData");
            var depots = RawTables.Rows("EsEnemyDepotV1Data")
                .Where(d => d.U(1) / 10000 == 10023).ToDictionary(d => d.U(2));
            // Alternative patrols were mutually exclusive in the three samples.
            bool south = rng.Next(3) == 0;
            bool rare = rng.Next(3) == 0;
            foreach (var row in RawTables.Rows("EsEnemySpawnGroupV1Data").Where(b => b.U(1) / 10000 == 10023))
            {
                uint group = (uint)row.U(2);
                if (group is not (>= 10020001 and <= 10020051 or 10020056 or >= 10022001 and <= 10022014))
                    continue;
                var places = row.Nums(4).Where(depots.ContainsKey).Distinct().ToArray();
                // Only vary groups where the three official openings differed or
                // where the table lists more positions than were used at a time.
                int count = group switch
                {
                    10020001 => rng.Next(1,4),
                    10020002 => 6,
                    10020004 or 10020021 => rng.Next(4,6),
                    10020006 => 8,
                    10020008 => rare ? 1 : 0,
                    10020010 => rare ? 0 : 1,
                    10020013 => rng.Next(8,11),
                    10020014 or 10020015 or 10020018 or 10020029 or 10020037 or >= 10020042 and <= 10020048 => 0,
                    10020016 => south ? 1 : 0,
                    10020019 => rng.Next(2,4),
                    10020020 or 10020050 => rng.Next(3,5),
                    10020024 => rng.Next(3,7),
                    10020026 => rng.Next(3,6),
                    10020027 => rng.Next(7,10),
                    10020030 => south ? 0 : rng.Next(2,4),
                    10020031 => south ? 4 : 0,
                    10020032 => south ? 2 : 0,
                    10020033 => south ? 0 : 3,
                    10020034 => south ? 4 : 2,
                    10020035 => south ? 0 : 1,
                    10020041 => 4,
                    10020051 => rng.Next(1,4),
                    _ => places.Length
                };
                if (count < places.Length) rng.Shuffle(places);
                for (int i=0; i<places.Length; i++)
                {
                    ulong depot = places[i];
                    plan[depot] = [];
                    if (i >= count) continue;
                    uint fixedCfg = (uint)depots[depot].U(6);
                    uint pool = (uint)row.U(8);
                    // A nonzero depot overrides the weighted pool. Some groups
                    // use f5/f6 composition lists and have neither. Restrict those
                    // pools to locally available enemies observed in that group.
                    uint[] choices = fixedCfg != 0 || pool != 0 ? [] : MinePool(group);
                    int copies = group == 10020007 ? 2 : 1;
                    var ids = new List<uint>(copies);
                    for (int j=0; j<copies; j++)
                    {
                        uint id = fixedCfg != 0 ? fixedCfg : pool != 0 ? PickEnemy(groups, pool, rng)
                            : choices.Length != 0 ? choices[rng.Next(choices.Length)] : 0;
                        if (id != 0 && enemies.ContainsKey(id)) ids.Add(id);
                    }
                    plan[depot] = ids.ToArray();
                }
            }
            return plan;
        }

        private static uint[] MinePool(uint group) => group switch
        {
            10020007 => [611001,611201,611301,611401,611501,611601,621001,621301,621601,621701],
            10020009 => [611101,611201,611501,611601],
            10020023 => [621001,621301,621501,621701],
            10020024 => [611001,611201,611501,621001,621301],
            10020025 => [611001,611101,611201,611301,611401,611501,611601,621001],
            10020030 => [611501,621701],
            10020031 => [621001,621701],
            10020032 => [611301],
            10020033 => [621301,621331],
            10022005 => [621301,611301,621001],
            _ => []
        };
    }
}
