namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>One thing in the room that is not the player: an enemy, an interactive object (container, door, exit...) or something dropped on the floor.</summary>
    public sealed class DUnit
    {
        public uint Id { get; set; }
        public bool Enemy { get; set; }
        public uint Cfg { get; set; }
        public uint Yaw { get; set; }
        public long X { get; set; }
        public long Y { get; set; }
        public long Z { get; set; }
        public uint State { get; set; }
        /// <summary>EsIobjDepotV1 type (column 4).</summary>
        public uint Kind { get; set; }
        public ulong Depot { get; set; }
        public ulong V1 { get; set; }
        public uint Group { get; set; }
        /// <summary>Enemy level: the spawn group's level, or the next one (the official server rolled between them).</summary>
        public uint Level { get; set; } = 1;
        public ulong Field6 { get; set; }
        public uint Count { get; set; }
        public bool Dynamic { get; set; }
        public uint Frame { get; set; }
        public uint DropPlan { get; set; }
        public uint Rolls { get; set; }
        /// <summary>Raw <c>EsIobjDepotV1Data</c> field 8 parameter (e.g. teleport destination "x,y,z", key/bridge cost "ms;items;counts").</summary>
        public string Param { get; set; } = "";
        /// <summary>What it holds once it is opened or killed (null while it has not been rolled).</summary>
        public List<DItem?>? Container { get; set; }

        public PbW WritePos()
        {
            var w = new PbW();
            if (Yaw != 0)
                w.V(3, Yaw);
            return w.S(4, X).S(5, Y).S(6, Z);
        }

        public PbW WriteContainer()
        {
            var w = new PbW().V(1, (ulong)Container!.Count);
            foreach (DItem? item in Container)
                w.M(2, item is null ? new PbW() : new PbW().M(1, item.Write()));
            return w;
        }

        /// <summary>An interactive object: <c>{1: id, 2: config, 3: position, 4: state, 7: depot row, 10: frame}</c>.</summary>
        public PbW WriteIobj()
        {
            var w = new PbW().V(1, Id).V(2, Cfg).M(3, WritePos()).V(4, State).V(7, V1);
            if (Dynamic)
                w.V(8, 1);
            if (Count != 0)
                w.V(9, Count);
            w.V(10, Frame);
            if (Container is not null)
                w.M(5, WriteContainer());
            return w;
        }

        /// <summary>An enemy: <c>{1: id, 2: {1: id, 2: config, 3: position, 4: depot, 5: spawn group, 6: carried loot, 8: depot row, 9: dynamic}}</c>.</summary>
        public PbW WriteEnemy()
        {
            var body = new PbW().V(1, Id).V(2, Cfg).M(3, WritePos()).V(4, Depot).V(5, Group);
            if (Field6 != 0)
                body.V(6, Field6);
            body.V(8, V1);
            if (Dynamic)
                body.V(9, 1);
            return new PbW().V(1, Id).M(2, body);
        }
    }

    /// <summary>A wave-spawning POI stronghold (<c>DarkovPoiDepotV1Data</c> template 1005): spawns enemies periodically when alive count is below <see cref="MaxAlive"/>, and unlocks <see cref="RewardUnitIds"/> to <see cref="UnlockState"/> once cleared.</summary>
    public sealed class DPoiSpawner
    {
        public ulong PoiV1 { get; init; }
        public uint PoiId { get; init; }
        public List<uint> SpawnerUnitIds { get; } = [];
        public List<uint> RewardUnitIds { get; } = [];
        public uint SpawnGroup { get; init; }
        public uint MaxAlive { get; init; }
        public uint IntervalFrames { get; init; }
        public uint CountPerTick { get; init; }
        public uint SpawnState { get; init; }
        public uint UnlockState { get; init; } = 106;
        public uint DelayFrames { get; init; }
        public List<DUnit> Templates { get; } = [];
    }

    /// <summary>A puzzle / timed shooting POI (<c>DarkovPoiDepotV1Data</c> template 1001 / 9001): triggered by <see cref="TriggerCfg"/>, unlocks <see cref="RewardCfg"/> to <see cref="UnlockState"/> on completion.</summary>
    public sealed class DPoiPuzzle
    {
        public ulong PoiV1 { get; init; }
        public uint PoiId { get; init; }
        public uint TriggerCfg { get; init; }
        public uint RewardCfg { get; init; }
        public uint UnlockState { get; init; } = 602;
    }

    /// <summary>A pedal / rune puzzle POI (<c>DarkovPoiDepotV1Data</c> template 1002): when all <see cref="TriggerCfgs"/> reach <see cref="TriggerState"/>, transitions <see cref="RewardCfgs"/> to <see cref="RewardStates"/>.</summary>
    public sealed class DPoiPedal
    {
        public ulong PoiV1 { get; init; }
        public uint PoiId { get; init; }
        public List<uint> TriggerCfgs { get; init; } = [];
        public List<uint> RewardCfgs { get; init; } = [];
        public uint TriggerState { get; init; } = 422;
        public List<uint> RewardStates { get; init; } = [];
    }

    /// <summary>Wave / defense / clear-enemies POI (<c>DarkovPoiDepotV1Data</c> templates 1006 Airdrop, 1008 Clear-to-Unlock, 2001/2004 Guard, 2002/2003 Occupy).</summary>
    public sealed class DPoiWaveEvent
    {
        public ulong PoiV1 { get; init; }
        public uint PoiId { get; init; }
        public uint Template { get; init; }
        public uint TriggerCfg { get; init; }
        /// <summary>Wave-arrival beacon cue state from <c>f8[0]</c> for templates 2001/2004 (e.g. 284 on 100121002, 432 on 100121001).</summary>
        public uint WaveCueState { get; init; }
        public List<uint> RewardCfgs { get; init; } = [];
        public List<uint> WaveGroups { get; init; } = [];
        public List<uint> TargetStates { get; init; } = [];
    }

    /// <summary>An in-raid NPC (<c>EsNpcDepotV1Data</c>, e.g. the Black Market bottle-cap merchant <c>10010002</c> / <c>10022001</c>, or story NPCs), broadcast via <c>Comp 27</c>.</summary>
    public sealed class DNpc
    {
        public uint Id { get; set; }
        public uint Cfg { get; set; }
        public uint Yaw { get; set; }
        public long X { get; set; }
        public long Y { get; set; }
        public long Z { get; set; }
        public ulong V1 { get; set; }
        public uint NpcKind { get; set; }
        public string Condition { get; set; } = "";
        public string Talks { get; set; } = "";

        public bool IsBlackstore => NpcKind == 1004
            || Talks.Split(',', StringSplitOptions.RemoveEmptyEntries).Contains("1004");

        /// <summary>Encodes one NPC entry for <c>Comp 27</c> (verified in Capture #13 L883 &amp; Mobile #14/#15): <c>{1: id, 2: cfg, 3: {3?: yaw, 4: x, 5: y, 6: z}, 6: v1}</c>.</summary>
        public PbW WriteNpc()
        {
            var pos = new PbW();
            if (Yaw != 0)
                pos.V(3, Yaw);
            pos.S(4, X).S(5, Y).S(6, Z);
            return new PbW().V(1, Id).V(2, Cfg).M(3, pos).V(6, V1);
        }
    }

    /// <summary>
    /// The world of a room generated from the client tables of the mode (A-145): the stage level picks the depot rows (<c>EsIobjDepotV1</c> interactive objects with their
    /// drop plan and chance, <c>EsEnemyDepotV1</c> enemies grouped by <c>EsEnemySpawnGroupV1</c>) and the points of interest (<c>DarkovPoiDepotV1</c>).
    /// </summary>
    public sealed class DarkovWorld
    {
        public uint Stage { get; init; }
        public uint Variant { get; init; }
        public List<DUnit> Units { get; } = [];
        public List<DNpc> Npcs { get; } = [];
        public List<(ulong V1, uint Poi)> Pois { get; } = [];
        public List<(ulong V1, uint Poi)> AlwaysActivePois { get; } = [];
        public List<DPoiSpawner> Spawners { get; } = [];
        public List<DPoiPuzzle> Puzzles { get; } = [];
        public List<DPoiPedal> Pedals { get; } = [];
        public List<DPoiWaveEvent> WaveEvents { get; } = [];
        public (long X, long Y, long Z) Spawn { get; set; }
        public uint NextId { get; set; } = 1002;
        public uint SpawnPoi { get; set; }

        public static DarkovWorld Build(uint stage, uint variant, uint poi, Random rng)
        {
            var world = new DarkovWorld { Stage = stage, Variant = variant };
            string prefix = $"{stage}{variant}";

            var enemyGroupCfg = RawTables.ById("EsEnemyGroupConfigData");
            var depotGroup = new Dictionary<ulong, (uint Group, uint Cfg, uint Level)>();
            foreach (PbMsg group in RawTables.Rows("EsEnemySpawnGroupV1Data").Where(r => r.U(1).ToString().StartsWith(prefix)))
                foreach (ulong depot in group.Nums(4))
                    depotGroup[depot] = ((uint)group.U(2), (uint)group.U(8), (uint)group.U(10));

            // EsStageLevelData f8 lists the initial interactive objects of the level (excluding quest-spawned objects, challenge phantoms, and event objects).
            // f14 lists the initial NPC depot configs (e.g. Black Market merchant 10010002 on Stage 1001 WL2..6, 10022001/10022002 on Stage 1002 WL3..6).
            // For training stages (2001..2018), f9 also defines the initial enemy groups while script effects spawn later waves.
            HashSet<ulong>? initialIobjCfgs = null;
            HashSet<ulong>? initialNpcCfgs = null;
            HashSet<ulong>? initialEnemyGroups = null;
            PbMsg? levelRow = RawTables.Rows("EsStageLevelData").FirstOrDefault(r => r.U(2) == stage && r.U(3) == variant);
            if (levelRow is not null)
            {
                var f8 = levelRow.Nums(8);
                if (f8.Count > 0) initialIobjCfgs = [.. f8];
                var f14 = levelRow.Nums(14);
                if (f14.Count > 0) initialNpcCfgs = [.. f14];
                if (stage is >= 2001 and <= 2018)
                    initialEnemyGroups = [.. levelRow.Nums(9)];
            }

            // Exclude dynamically-spawned wave groups (EsTargetEffectData type 4 quest spawns, trigger-activated POI waves,
            // DarkovGlobalEventData storm/night waves like 10010038 Lv.15, and DarkovSpEventData/DarkovPoiEventData random events) from initial open-world enemy placement
            HashSet<uint>? dynamicEnemyGroups = null;
            if (initialEnemyGroups is null)
            {
                dynamicEnemyGroups = [];
                foreach (PbMsg eff in RawTables.Rows("EsTargetEffectData").Where(r => r.U(2) == 4))
                    if (uint.TryParse(eff.Str(3), out uint g) && g != 0)
                        dynamicEnemyGroups.Add(g);
                foreach (PbMsg poiRow in RawTables.Rows("DarkovPoiDepotV1Data").Where(r => r.U(1).ToString().StartsWith(prefix) && r.U(5) != 0))
                    foreach (string part in poiRow.Str(7).Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                        if (uint.TryParse(part, out uint g) && g != 0)
                            dynamicEnemyGroups.Add(g);
                foreach (PbMsg ge in RawTables.Rows("DarkovGlobalEventData").Where(r => r.U(4) == 1))
                    foreach (string token in ge.Str(6).Split(':', StringSplitOptions.RemoveEmptyEntries))
                        if (uint.TryParse(token, out uint g) && g != 0)
                            dynamicEnemyGroups.Add(g);
                foreach (PbMsg sp in RawTables.Rows("DarkovSpEventData"))
                    foreach (string token in sp.Str(7).Split(new[] { ':', ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                        if (uint.TryParse(token, out uint g) && g != 0)
                            dynamicEnemyGroups.Add(g);
                foreach (PbMsg pe in RawTables.Rows("DarkovPoiEventData"))
                    foreach (string token in pe.Str(4).Split(new[] { ':', ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                        if (uint.TryParse(token, out uint g) && g != 0)
                            dynamicEnemyGroups.Add(g);
            }

            // enemies: half of the rows of the level (or only initial groups on training stages)
            foreach (PbMsg row in RawTables.Rows("EsEnemyDepotV1Data").Where(r => r.U(1).ToString().StartsWith(prefix)))
            {
                ulong depot = row.U(2);
                bool grouped = depotGroup.TryGetValue(depot, out var group);
                if (initialEnemyGroups is not null && (!grouped || !initialEnemyGroups.Contains(group.Group)))
                    continue;
                if (dynamicEnemyGroups is not null && grouped && (dynamicEnemyGroups.Contains(group.Group) || (group.Cfg == 0 && group.Group % 10000 >= 2000)))
                    continue;
                if (initialEnemyGroups is null && grouped && group.Cfg != 0 && rng.NextDouble() > 0.5)
                    continue;
                // small stages list the enemy configuration on the row itself
                uint cfg = grouped ? PickEnemy(enemyGroupCfg, group.Cfg, rng) : 0;
                if (cfg == 0)
                    cfg = (uint)row.U(6);
                if (cfg == 0)
                    continue;
                long[] pos = RawTables.Numbers(row.Str(4));
                if (pos.Length < 3)
                    continue;
                uint enemyLevel = grouped && group.Level > 0 ? group.Level : 1;
                if (stage == 9002)
                {
                    enemyLevel = cfg switch { 800007 => 5u, 800008 => 15u, 800009 => 25u, _ => enemyLevel };
                }
                world.Units.Add(new DUnit
                {
                    Id = world.NextId++, Enemy = true, Yaw = (uint)row.U(5), Cfg = cfg, Level = enemyLevel, X = pos[0], Y = pos[1], Z = pos[2], Depot = depot, V1 = row.U(1), Group = group.Group,
                    Field6 = ComputeEnemyField6(cfg, enemyLevel),
                });
            }

            // interactive objects: the kinds the official server was seen to place, with the chance the row declares
            foreach (PbMsg row in RawTables.Rows("EsIobjDepotV1Data").Where(r => r.U(1).ToString().StartsWith(prefix)))
            {
                if (initialIobjCfgs is not null && !initialIobjCfgs.Contains(row.U(2)))
                    continue;
                // the object type (EsInterMain): the row's own type, or the type of its configuration when the row uses a stage-specific one; the table holds the initial state (14) and amount (7)
                uint kind = (uint)row.U(4);
                var interMain = RawTables.ById("EsInterMainData");
                if (!interMain.ContainsKey(kind) && RawTables.ById("EsIobjDepotData").TryGetValue(row.U(2), out PbMsg? config))
                    kind = (uint)config.U(2);
                if (!interMain.TryGetValue(kind, out PbMsg? inter) || !inter.Has(14))
                    continue;
                (uint State, uint Count) learned = ((uint)inter.U(14), inter.U(7) == ulong.MaxValue ? 0 : (uint)inter.U(7));
                string rawParam = row.Str(8);
                string lootSpec = !string.IsNullOrEmpty(rawParam) ? rawParam : inter.Str(3);
                string[] plan = lootSpec.Split(';');
                uint parsedPlanId = 0, parsedRolls = 0;
                double percent = 0, chance = 1;
                bool isLootContainer = plan.Length >= 3
                    && uint.TryParse(plan[0], out parsedPlanId)
                    && DarkovTables.IsDropPlan(parsedPlanId)
                    && uint.TryParse(plan[1], out parsedRolls)
                    && double.TryParse(plan[2], System.Globalization.CultureInfo.InvariantCulture, out percent)
                    && percent > 0;
                if (isLootContainer)
                    chance = percent / 100.0;
                if (rng.NextDouble() > chance)
                    continue;
                long[] pos = RawTables.Numbers(row.Str(5));
                if (pos.Length < 3)
                    continue;
                var unit = new DUnit
                {
                    Id = world.NextId++, Cfg = (uint)row.U(2), X = pos[0], Y = pos[1], Z = pos[2], State = learned.State, Count = learned.Count, V1 = row.U(1), Kind = kind, Param = rawParam,
                };
                if (isLootContainer)
                {
                    unit.DropPlan = parsedPlanId;
                    unit.Rolls = Math.Max(1u, parsedRolls);
                }
                else if (DarkovTables.IsContainerKind(kind))
                {
                    // Fallback drop plan for container kinds whose depot row omitted explicit plan params
                    unit.DropPlan = 10001u;
                    unit.Rolls = 4u;
                }

                world.Units.Add(unit);
            }

            // in-raid NPCs (EsNpcDepotV1Data, e.g. Black Market bottle-cap merchant 10010002 on Stage 1001 WL2..6, 10022001 on Stage 1002 WL3..6, 11013001 on Stage 1101)
            foreach (PbMsg npcRow in RawTables.Rows("EsNpcDepotV1Data"))
            {
                ulong npcV1 = npcRow.U(1);
                string v1Str = npcV1.ToString();
                bool stageMatch = v1Str.StartsWith(prefix, StringComparison.Ordinal)
                    || (npcRow.U(3) == 0 && v1Str.StartsWith(stage.ToString(), StringComparison.Ordinal));
                if (!stageMatch)
                    continue;
                uint npcCfg = (uint)npcRow.U(2);
                if (initialNpcCfgs is not null && !initialNpcCfgs.Contains(npcCfg))
                    continue;
                long[] pos = RawTables.Numbers(npcRow.Str(5));
                if (pos.Length < 3)
                    continue;
                long[] rot = RawTables.Numbers(npcRow.Str(6));
                uint yaw = rot.Length >= 2 && rot[1] > 0 ? (uint)rot[1] : 0u;
                world.Npcs.Add(new DNpc
                {
                    Cfg = npcCfg, Yaw = yaw, X = pos[0], Y = pos[1], Z = pos[2],
                    V1 = npcV1, NpcKind = (uint)npcRow.U(4), Condition = npcRow.Str(7), Talks = npcRow.Str(8),
                });
            }

            // the official rooms number the objects first (in depot order), then NPCs, and the enemies after them
            uint next = 1002;
            foreach (DUnit unit in world.Units.Where(u => !u.Enemy).OrderBy(u => u.V1))
                unit.Id = next++;
            foreach (DNpc npc in world.Npcs.OrderBy(n => n.V1))
                npc.Id = next++;
            foreach (DUnit unit in world.Units.Where(u => u.Enemy).OrderBy(u => u.V1))
                unit.Id = next++;
            world.NextId = next;

            // points of interest of the level (all table-driven templates: 1001/9001 timed shooting, 1002 pedal puzzle, 1005 stronghold spawner, 1006 airdrop, 1008 clear-to-unlock, 2001..2004 guard/occupy)
            foreach (PbMsg row in RawTables.Rows("DarkovPoiDepotV1Data").Where(r => r.U(1).ToString().StartsWith(prefix)))
            {
                world.Pois.Add((row.U(1), (uint)row.U(2)));
                if (row.U(5) == 0)
                    world.AlwaysActivePois.Add((row.U(1), (uint)row.U(2)));
                uint tpl = (uint)row.U(4);
                if (tpl is 1001 or 9001)
                {
                    uint triggerCfg = (uint)row.U(5);
                    uint rewardCfg = uint.TryParse(row.Str(6).Split(';')[0].Split(',')[0], out uint rc) ? rc : 0u;
                    string[] p8 = row.Str(8).Split(';');
                    uint unlockState = p8.Length >= 3 && uint.TryParse(p8[2], out uint us) ? us : 602u;
                    world.Puzzles.Add(new DPoiPuzzle { PoiV1 = row.U(1), PoiId = (uint)row.U(2), TriggerCfg = triggerCfg, RewardCfg = rewardCfg, UnlockState = unlockState });
                    continue;
                }
                if (tpl == 1002)
                {
                    string[] p6 = row.Str(6).Split(';');
                    string[] p8 = row.Str(8).Split(';');
                    var trigCfgs = p6.Length > 0 ? p6[0].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => uint.TryParse(s, out uint v) ? v : 0u).Where(v => v != 0).ToList() : [];
                    var rewCfgs = p6.Length > 1 ? p6[1].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => uint.TryParse(s, out uint v) ? v : 0u).Where(v => v != 0).ToList() : [];
                    uint trigState = p8.Length > 0 && uint.TryParse(p8[0], out uint ts) ? ts : 422u;
                    var rewStates = p8.Length > 1 ? p8[1].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => uint.TryParse(s, out uint v) ? v : 0u).Where(v => v != 0).ToList() : [602u];
                    if (trigCfgs.Count > 0)
                        world.Pedals.Add(new DPoiPedal { PoiV1 = row.U(1), PoiId = (uint)row.U(2), TriggerCfgs = trigCfgs, RewardCfgs = rewCfgs, TriggerState = trigState, RewardStates = rewStates });
                    continue;
                }
                if (tpl is 1006 or 1008 or 2001 or 2002 or 2003 or 2004)
                {
                    var rewCfgs = row.Str(6).Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => uint.TryParse(s, out uint v) ? v : 0u).Where(v => v != 0).ToList();
                    var waves = row.Str(7).Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => uint.TryParse(s, out uint v) ? v : 0u).Where(v => v != 0).ToList();
                    string[] p8 = row.Str(8).Split(';');
                    var targetStates = tpl == 1008 && p8.Length >= 2
                        ? p8[1].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => uint.TryParse(s, out uint v) ? v : 0u).Where(v => v != 0).ToList()
                        : (tpl == 1006 && p8.Length >= 1
                            ? p8[0].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => uint.TryParse(s, out uint v) ? v : 0u).Where(v => v != 0).ToList()
                            : []);
                    uint waveCue = (tpl is 2001 or 2004) && p8.Length >= 1 && uint.TryParse(p8[0], out uint wc) ? wc : 0u;
                    world.WaveEvents.Add(new DPoiWaveEvent { PoiV1 = row.U(1), PoiId = (uint)row.U(2), Template = tpl, TriggerCfg = (uint)row.U(5), WaveCueState = waveCue, RewardCfgs = rewCfgs, WaveGroups = waves, TargetStates = targetStates });
                    continue;
                }
                if (tpl != 1005)
                    continue;
                string[] parts = row.Str(8).Split(';');
                if (parts.Length < 4 || !uint.TryParse(parts[0], out uint maxAlive) || !uint.TryParse(parts[1], out uint intervalMs)
                    || !uint.TryParse(parts[2], out uint countPerTick) || !uint.TryParse(parts[3], out uint spawnState))
                    continue;
                uint spawnerUnlockState = parts.Length >= 5 && uint.TryParse(parts[4], out uint sus) ? sus : 106u;
                uint delayMs = parts.Length >= 6 && uint.TryParse(parts[5], out uint dms) ? dms : 500;
                if (!uint.TryParse(row.Str(7).Split(',')[0], out uint spawnGroup) || spawnGroup == 0)
                    continue;
                var spawner = new DPoiSpawner
                {
                    PoiV1 = row.U(1),
                    PoiId = (uint)row.U(2),
                    SpawnGroup = spawnGroup,
                    MaxAlive = Math.Max(1u, maxAlive),
                    IntervalFrames = Math.Max(10u, intervalMs / 50u),
                    CountPerTick = Math.Max(1u, countPerTick),
                    SpawnState = spawnState,
                    UnlockState = spawnerUnlockState,
                    DelayFrames = Math.Max(2u, delayMs / 50u),
                };
                var spawnerCfgs = row.Str(6).Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => uint.TryParse(s, out uint c) ? c : 0u).Where(c => c != 0).ToHashSet();
                foreach (DUnit iobj in world.Units.Where(u => !u.Enemy && spawnerCfgs.Contains(u.Cfg)))
                {
                    if (iobj.State == 111)
                        spawner.RewardUnitIds.Add(iobj.Id);
                    else
                        spawner.SpawnerUnitIds.Add(iobj.Id);
                }
                foreach (DUnit enemy in world.Units.Where(u => u.Enemy && u.Group == spawnGroup))
                {
                    enemy.Dynamic = true;
                    spawner.Templates.Add(enemy);
                }
                if (spawner.Templates.Count > 0)
                    world.Spawners.Add(spawner);
            }

            // where the player appears: the spawn row of the point of interest asked for (any variant), or the first one of the level
            var spawns = RawTables.Rows("EsPlayerSpawnV1Data").Where(r => r.U(1).ToString().StartsWith(stage.ToString())).ToList();
            PbMsg? spawn = spawns.FirstOrDefault(r => poi != 0 && r.U(2) == poi && r.U(3) == variant) ?? spawns.FirstOrDefault(r => poi != 0 && r.U(2) == poi)
                ?? spawns.FirstOrDefault(r => r.U(1).ToString().StartsWith(prefix)) ?? spawns.FirstOrDefault();
            world.SpawnPoi = spawn is null ? poi : (uint)spawn.U(2);
            long[] at = spawn is null ? [] : RawTables.Numbers(spawn.Str(4));
            world.Spawn = at.Length >= 3 ? (at[0], at[1], at[2]) : (19056, 500, 3029);
            return world;
        }

        /// <summary>Builds a dynamic interactive object from <c>EsIobjDepotV1Data</c> by config id (used by <c>EsTargetEffectData</c> type 1).</summary>
        public DUnit? BuildDynamicIobj(uint cfg, uint frame)
        {
            string prefix = $"{Stage}{Variant}";
            PbMsg? row = RawTables.Rows("EsIobjDepotV1Data").FirstOrDefault(r => r.U(2) == cfg && r.U(1).ToString().StartsWith(prefix))
                ?? RawTables.Rows("EsIobjDepotV1Data").FirstOrDefault(r => r.U(2) == cfg);
            if (row is null)
                return null;
            uint kind = (uint)row.U(4);
            var interMain = RawTables.ById("EsInterMainData");
            if (!interMain.ContainsKey(kind) && RawTables.ById("EsIobjDepotData").TryGetValue(row.U(2), out PbMsg? config))
                kind = (uint)config.U(2);
            if (!interMain.TryGetValue(kind, out PbMsg? inter) || !inter.Has(14))
                return null;
            long[] pos = RawTables.Numbers(row.Str(5));
            if (pos.Length < 3)
                return null;
            string rawParam = row.Str(8);
            string[] plan = rawParam.Split(';');
            var created = new DUnit
            {
                Id = NextId++, Cfg = (uint)row.U(2), X = pos[0], Y = pos[1], Z = pos[2],
                State = (uint)inter.U(14), Count = inter.U(7) == ulong.MaxValue ? 0 : (uint)inter.U(7),
                V1 = row.U(1), Kind = kind, Param = rawParam, Dynamic = true, Frame = frame,
            };
            if (plan.Length >= 3 && uint.TryParse(plan[0], out uint planId) && uint.TryParse(plan[1], out uint rolls) && double.TryParse(plan[2], out double pct) && pct > 0)
            {
                created.DropPlan = planId;
                created.Rolls = rolls;
            }
            return created;
        }

        /// <summary>Builds dynamic enemies for a spawn group from <c>EsEnemySpawnGroupV1Data</c> / <c>EsEnemyDepotV1Data</c> (used by <c>EsTargetEffectData</c> type 4).</summary>
        public List<DUnit> BuildDynamicEnemyGroup(uint spawnGroup, uint frame, Random rng)
        {
            string prefix = $"{Stage}{Variant}";
            var enemyGroupCfg = RawTables.ById("EsEnemyGroupConfigData");
            PbMsg? groupRow = RawTables.Rows("EsEnemySpawnGroupV1Data").FirstOrDefault(r => r.U(2) == spawnGroup && r.U(1).ToString().StartsWith(prefix))
                ?? RawTables.Rows("EsEnemySpawnGroupV1Data").FirstOrDefault(r => r.U(2) == spawnGroup);
            var depots = groupRow is null ? new HashSet<ulong>() : groupRow.Nums(4).ToHashSet();
            uint groupCfg = groupRow is null ? 0 : (uint)groupRow.U(8);
            uint level = groupRow is null ? 1 : (uint)Math.Max(1, groupRow.U(10));
            var list = new List<DUnit>();
            foreach (PbMsg row in RawTables.Rows("EsEnemyDepotV1Data").Where(r => r.U(1).ToString().StartsWith(prefix) && depots.Contains(r.U(2))))
            {
                uint cfg = groupCfg != 0 ? PickEnemy(enemyGroupCfg, groupCfg, rng) : 0;
                if (cfg == 0) cfg = (uint)row.U(6);
                if (cfg == 0) continue;
                long[] pos = RawTables.Numbers(row.Str(4));
                if (pos.Length < 3) continue;
                list.Add(new DUnit
                {
                    Id = NextId++, Enemy = true, Yaw = (uint)row.U(5), Cfg = cfg, Level = level,
                    X = pos[0], Y = pos[1], Z = pos[2], Depot = row.U(2), V1 = row.U(1), Group = spawnGroup,
                    Field6 = ComputeEnemyField6(cfg, level), Dynamic = true, Frame = frame,
                });
            }
            return list;
        }

        /// <summary>
        /// Computes <c>Comp 8</c> enemy <c>field 6</c>: <c>(Level &lt;&lt; 16) | (ArmorConfigId &lt;&lt; 8) | BulletConfigId</c>
        /// (<c>DarkovEnemyArmorConfigData</c> id 1..210 and <c>DarkovEnemyBulletConfigData</c> id 1..70).
        /// Verified across Capture #11 Depth 1 (lv 1..5), Depth 2 (lv 6..10), and Shooting Range 9002 (800007/800008/800009/800011/800013):
        /// every 5 levels (+1 depth tier) advances both ArmorConfigId and BulletConfigId by +1, while within-tier level 3 adds +21 and 4..5 adds +42 to armor.
        /// </summary>
        public static ulong ComputeEnemyField6(uint cfg, uint level)
        {
            uint lv = Math.Max(1u, Math.Min(level, 255u));
            uint family = cfg / 100;
            if (family == 8000)
            {
                (uint a, uint b) = cfg switch
                {
                    800007 => (114u, 44u),
                    800008 => (116u, 46u),
                    800009 => (118u, 48u),
                    800011 or 800013 => (116u, 46u),
                    _ => (114u, 44u),
                };
                return ((ulong)lv << 16) | ((ulong)a << 8) | b;
            }
            uint tierOffset = (lv - 1) / 5;
            uint inTier = (lv - 1) % 5 + 1;
            uint armorStep = inTier >= 4 ? 42u : inTier == 3 ? 21u : 0u;
            (uint armorBase, uint bulletBase, bool scalesStep) = family switch
            {
                1100 => (106u, 37u, false),
                6110 => (9u, 9u, true),
                6111 => (2u, 23u, true),
                6112 => (9u, 2u, true),
                6113 => (9u, 2u, true),
                6114 => (16u, 9u, true),
                6115 => (2u, 9u, true),
                6116 => (9u, 30u, true),
                6141 => (72u, 16u, false),
                6143 => (65u, 9u, false),
                6144 => (79u, 2u, false),
                6145 => (72u, 23u, false),
                6169 => (100u, 2u, false),
                6213 => (107u, 37u, true),
                _ => RawTables.ById("EsEnemyConfigData").TryGetValue(cfg, out PbMsg? ec) && ec.U(24) != 0 ? (9u, 9u, true) : (107u, 37u, true),
            };
            uint armor = Math.Min(210u, armorBase + tierOffset + (scalesStep ? armorStep : 0u));
            uint bullet = Math.Min(70u, bulletBase + tierOffset);
            return ((ulong)lv << 16) | ((ulong)armor << 8) | bullet;
        }

        private static uint PickEnemy(IReadOnlyDictionary<ulong, PbMsg> groups, uint groupConfig, Random rng)
        {
            if (!groups.TryGetValue(groupConfig, out PbMsg? config))
                return 0;
            var cfgs = config.Str(2).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(uint.Parse).ToList();
            return cfgs.Count == 0 ? 0 : cfgs[rng.Next(cfgs.Count)];
        }
    }
}
