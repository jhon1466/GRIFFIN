namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>Per-raid damage limits. Uses the room's simulation clock (20 frames per second).</summary>
    internal sealed class DarkovBalance
    {
        public static bool Applies(uint stage) => stage is 1001 or 1002 or 1004 or >= 1201 and <= 1210;

        // Fixed reference rifle progression (1010170..1010173). Never scale against the equipped weapon.
        private static readonly int[] ReferenceDamage = [500, 886, 1197, 2207, 3299, 4149];
        private static readonly int[] HitBudget = [10, 11, 9, 9, 8, 8];
        private readonly Queue<(uint Frame, long Hp, long Shield)> recent = new();
        private long recentHp, recentShield;
        private readonly int depth;
        private readonly int normalCap;

        public DarkovBalance(uint worldLevel)
        {
            depth = (int)Math.Clamp(worldLevel, 1u, 6u) - 1;
            int previous = ReferenceDamage[Math.Max(0, depth - 1)];
            normalCap = Math.Min(ReferenceDamage[depth] * HitBudget[depth], previous * (depth < 2 ? 16 : 14));
        }

        public long EnemyHealth(long hp, uint rank)
        {
            int cap = normalCap * (rank >= 3 ? 12 : rank == 2 ? 5 : 1);
            // Continuous at 75% of the budget. Keep the ordering of stronger enemies.
            if (hp <= cap * 3L / 4) return hp;
            return (long)(cap - (decimal)cap * cap / (16m * hp - 8m * cap));
        }

        // Preserve light hits, halve growth past half the limit, then cap large spikes.
        private static long Soften(long value, decimal limit) =>
            (long)Math.Min(value, Math.Min(limit, value * 0.5m + limit * 0.25m));

        public (long Hp, long Shield) Limit(uint frame, uint rank, long maxHp, bool shielded,
            bool headshot, bool skill, long hp, long shield)
        {
            while (recent.TryPeek(out var oldest) && frame >= oldest.Frame && frame - oldest.Frame >= 20)
            {
                recent.Dequeue();
                recentHp -= oldest.Hp;
                recentShield -= oldest.Shield;
            }

            if (!skill)
            {
                // Depth-two body/head P90 as a fraction of max HP, with and without stability.
                decimal fraction = shielded ? (headshot ? 0.0457m : 0.0334m) : (headshot ? 0.1077m : 0.0942m);
                decimal scale = (depth < 2 ? 0.90m : depth < 4 ? 0.70m : 0.65m)
                              * (rank >= 3 ? 1.50m : rank == 2 ? 1.25m : 1m);
                hp = Soften(hp, maxHp * fraction * scale);
                shield = Soften(shield, 88m * scale);
            }

            // Skills share the burst budget without receiving the single-projectile reduction.
            hp = Math.Min(hp, Math.Max(0, maxHp / (depth < 4 ? 4 : 5) - recentHp));
            shield = Math.Min(shield, Math.Max(0, (depth < 4 ? 500 : 450) - recentShield));
            if (hp > 0 || shield > 0)
            {
                recent.Enqueue((frame, hp, shield));
                recentHp += hp;
                recentShield += shield;
            }
            return (hp, shield);
        }
    }
}
