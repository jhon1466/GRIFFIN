namespace Griffin.GameServer.Services.Darkov
{
    public sealed partial class DarkovRoom
    {
        private uint? lastRestoreFrame, lastSummonFrame;

        // 2-20, Nest Heart. Keep the client's skill timing. A single observation
        // does not establish an HP threshold for either skill.
        private void MarauderEvent(uint actorId, PbMsg ev, uint frame, List<(ushort, byte[])> packets)
        {
            if (Stage != 1001 || World.Variant != 2 || Preset != 0 || !units.TryGetValue(actorId, out var boss)
                || !boss.Enemy || boss.Cfg != 616909 || boss.Depot != 10010239 || deadEnemies.Contains(actorId))
                return;
            var stats = UnitAttrs(actorId);
            if (stats.GetValueOrDefault(8007u) != 0 || stats.GetValueOrDefault(1001u) <= 0 ||
                !Profile.Quests.TryGetValue(1220, out var q) || q.Steps.GetValueOrDefault(122004u) == 0 ||
                q.Steps.GetValueOrDefault(122001u) != 0) return;

            if (ev.Msg(14)?.U(1) == 616916 && !(lastRestoreFrame >= frame))
            {
                lastRestoreFrame = frame;
                if (stats.GetValueOrDefault(1023u) >= 1000) return;
                stats[1023] = 1000;
                packets.Add(Update(frame, Comp(11, UnitAttrsMessage(actorId, [1023u]))));
                return;
            }
            if (ev.Msg(17) is not { } summon || summon.U(1) != 616915 || lastSummonFrame >= frame) return;
            var positions = summon.Msgs(3).Take(5).ToArray();
            // The four locations are near the boss. Reject invalid or out-of-scene
            // values as a unit, never substitute the world origin.
            if (positions.Length != 4 || positions.Any(p => !p.Has(4) || !p.Has(6)
                || Math.Abs((double)p.I(4) - boss.X) > 10000 || Math.Abs((double)p.I(6) - boss.Z) > 10000
                || Math.Abs((double)p.I(5) - boss.Y) > 5000)) return;
            const uint group = 61691501;
            var roster = RawTables.ById("EsEnemySpawnGroupV1Data").GetValueOrDefault(616915012UL)?.Nums(4);
            if (roster == null || roster.Count != positions.Length) return;
            var rows = RawTables.Rows("EsEnemyDepotV1Data").Where(row => row.U(3) == 2 && roster.Contains(row.U(2)))
                .OrderBy(row => row.U(2)).ToArray();
            if (rows.Length != positions.Length || rows.Any(row => row.U(6) == 0)) return;
            lastSummonFrame = frame;
            var updates = new List<PbW>();
            for (int i = 0; i < positions.Length; i++)
            {
                var pos = positions[i];
                var row = rows[(i % 2) * 2 + i / 2];
                uint cfg = (uint)row.U(6);
                const uint level = 10; // Both reported reinforcements match level 10, HP 18,400.
                var add = new DUnit
                {
                    Id = World.NextId++, Enemy = true, Dynamic = true, Owner = boss.Id,
                    Cfg = cfg, X = pos.I(4), Y = pos.I(5), Z = pos.I(6), Level = level,
                    Field6 = DarkovWorld.ComputeEnemyField6(cfg, level), Frame = frame,
                    Group = group, Depot = row.U(2), V1 = row.U(1)
                };
                units[add.Id] = add;
                updates.Add(Comp(8, new PbW().M(1, add.WriteEnemy())));
                updates.Add(Comp(11, UnitAttrsMessage(add.Id)));
            }
            packets.Add(Update(frame, updates.ToArray()));
        }
    }
}
