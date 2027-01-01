using System.Runtime.CompilerServices;
using System.Text;

namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>Table semantics shared by lobby, raid and settlement. No mutable account state.</summary>
    internal static class DarkovQuestRules
    {
        // f4 is the first batch. Each f14 string starts a new batch; comma siblings are parallel.
        // Cache by the actual row, so changing the table generation cannot reuse stale scripts.
        private static readonly ConditionalWeakTable<PbMsg, uint[][]> Scripts = new();

        private static uint[][] Batches(PbMsg row) => Scripts.GetValue(row, static r =>
        {
            var batches = new List<uint[]> { r.Nums(4).Select(n => (uint)n).ToArray() };
            foreach (var raw in r.RawList(14))
                batches.Add(Encoding.UTF8.GetString(raw).Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(part => uint.TryParse(part, out uint n) ? n : 0u).ToArray());
            return batches.Select(b => b.Where(id => id != 0).Distinct().ToArray()).Where(b => b.Length != 0).ToArray();
        });

        internal static DQuest NewQuest(PbMsg row)
        {
            var q = new DQuest { Order = Batches(row).SelectMany(b => b).Distinct().ToList() };
            foreach (uint t in q.Order) q.Steps[t] = 0;
            return q;
        }

        private static uint ExplicitMap(uint targetId)
        {
            if (!RawTables.ById("EsQuestTargetData").TryGetValue(targetId, out var row)) return 0;
            ulong map = row.U(7);
            if (map == 0 && row.U(14) is 1001 or 1002) map = row.U(14);
            return (uint)map;
        }

        internal static bool OnStage(uint targetId, uint stage)
        {
            uint map = ExplicitMap(targetId);
            return stage == 0 || map == 0 || map == stage;
        }

        internal static uint[] Current(uint id, DQuest q, uint stage)
        {
            if (q.Claimed) return [];
            bool Pending(uint tid) => q.Steps.TryGetValue(tid, out uint n) && !DarkovQuests.IsStepDone(tid, n);
            if (RawTables.ById("EsQuestMainData").TryGetValue(id, out var row))
            {
                uint lastMap = 0;
                foreach (var batch in Batches(row))
                {
                    if (batch.Any(Pending))
                    {
                        // A terminal/exit without an explicit map inherits the previous objective.
                        // Map-neutral kills and hand-ins remain map-neutral.
                        bool Eligible(uint t)
                        {
                            if (stage == 0) return true;
                            uint map = ExplicitMap(t);
                            if (map == 0 && DarkovQuests.ConditionFor(t)?.U(2) is 3 or 4) map = lastMap;
                            return map == 0 || map == stage;
                        }
                        return batch.Where(t => Pending(t) && Eligible(t)).ToArray();
                    }
                    foreach (uint t in batch)
                    {
                        uint m = ExplicitMap(t);
                        if (m != 0) lastMap = m;
                    }
                }
            }
            // Profiles saved against a previous table version may have a legacy target list.
            return q.Order.Where(t => Pending(t) && OnStage(t, stage)).ToArray();
        }

        internal static bool Weekly(uint id) =>
            RawTables.ById("EsQuestMainData").GetValueOrDefault(id)?.U(5) == 4;

        internal static uint Add(uint cur, uint amount, uint goal) => (uint)Math.Min(goal, (ulong)cur + amount);

        internal static bool ExitCondition(PbMsg c) => c.U(2) == 4 && c.Nums(3).Any(n => n is 303 or 313);
        internal static bool Timer(uint tid) => tid is (151703 or 151705) && DarkovQuests.ConditionFor(tid)?.U(2) == 206;

        // Only location/hold/attribute triggers were observed as Op.9. Keep unsupported triggers
        // available, but never let them manufacture server-owned kills, loot or lobby progress.
        internal static bool AllowsTrigger(uint tid) => DarkovQuests.ConditionFor(tid)?.U(2) switch
        {
            1 or 2 or 3 or 4 or 5 or 8 or 9 or 19 or 102 or 104 or 106 or 112 or 113 or 114 or 115 or 116 => false,
            206 => !Timer(tid),
            _ => true
        };

        private sealed record Clause(uint Kind, uint[] Values);
        private static readonly ConditionalWeakTable<PbMsg, Clause[]> Filters = new();
        private static Clause[] Clauses(PbMsg c) => Filters.GetValue(c, static row =>
        {
            var result = new List<Clause>();
            foreach (string field in row.Str(8).Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = field.Split(':', 2);
                if (parts.Length != 2 || !uint.TryParse(parts[0], out uint kind)) return [new(0, [])];
                var values = new List<uint>();
                foreach (string token in parts[1].Split(','))
                {
                    if (!uint.TryParse(token, out uint v)) return [new(0, [])];
                    values.Add(v);
                }
                result.Add(new(kind, values.ToArray()));
            }
            return result.ToArray();
        });

        internal static bool MatchesKill(PbMsg c, uint enemy, uint hero, DHero shooter, uint skill, bool headshot, double distanceSquared)
        {
            var clauses = Clauses(c);
            if (clauses.Length == 0) return c.Nums(3).Contains(enemy);
            foreach (var clause in clauses)
            {
                uint[] v = clause.Values;
                bool valid = clause.Kind switch
                {
                    1 => v.Contains(enemy),
                    2 => v.Contains(hero),
                    3 => shooter.Attachments.Any(a => a != null && v.Contains(a.Cfg)),
                    4 => skill != 0 && v.Contains(skill),
                    6 when v.Length == 2 && v[0] == 4 => distanceSquared <= (double)v[1] * v[1],
                    6 when v.Length == 2 && v[0] == 5 => distanceSquared >= (double)v[1] * v[1],
                    7 when v.Length == 1 && v[0] == 1 => headshot,
                    _ => false
                };
                if (!valid) return false;
            }
            return true;
        }

        // Unsupported kill qualifiers (e.g. weather, exact distance or indirect damage)
        // keep the compatibility path. Never replace measured partial progress with a full bar.
        internal static bool MeasuredKill(PbMsg c)
        {
            var clauses = Clauses(c);
            return clauses.Length == 0 ? c.Nums(3).Count > 0 : clauses.All(x => x.Kind is 1 or 2);
        }

        internal static bool EnemyMatchesConfig(PbMsg c, uint cfg)
        {
            var clauses = Clauses(c);
            if (clauses.Length == 0) return c.Nums(3).Contains(cfg);
            return clauses.Any(x => x.Kind == 1 && x.Values.Contains(cfg));
        }

        // These objective IDs have positive in-room progress in the reference captures.
        // This names the evidence boundary rather than imposing new gates on future content.
        internal static bool ObservedObjective(uint tid) => tid is
            110701 or 110702 or 110703 or 110704 or 110706 or 110801 or 110802 or 110803 or 110804
            or 110805 or 110806 or 120101 or 120301 or 120302 or 120303 or 120401 or 120402
            or 121001 or 121002 or 121003 or 121004 or 121101 or 121104 or 121106
            or 121201 or 121203 or 121501 or 121502
            or 121601 or 122004 or 122002 or 130101 or 130102 or 130103 or 130104;
    }
}
