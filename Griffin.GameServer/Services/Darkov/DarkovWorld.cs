namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>One thing in the room that is not the player: an enemy, an interactive object (container, door, exit...) or something dropped on the floor.</summary>
    public sealed class DUnit
    {
        public uint Id { get; set; }
        public bool Enemy { get; set; }
        public uint Owner { get; set; }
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
            if (Owner != 0) body.V(7, Owner);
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
    public sealed partial class DarkovWorld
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

        /// <summary>
        /// Verified official Stage 1001 WL1 (<c>variant=1</c>) initial enemy depot V1 rows across 15 fresh official raids:
        /// 127 always-on (15/15) + 23 optional (~50%, at most 1 per spawn group) -> 133..142 enemies per raid (mean 138.1).
        /// Excludes disabled WL1 elite/event groups (10010026/28/34/36/38/40/48 and higher-WL reserve slots).
        /// </summary>
        private static readonly HashSet<ulong> Stage1001Var1Always =
        [
            100110002UL, 100110003UL, 100110004UL, 100110005UL, 100110008UL, 100110009UL, 100110011UL, 100110012UL,
            100110013UL, 100110015UL, 100110016UL, 100110017UL, 100110020UL, 100110021UL, 100110023UL, 100110024UL,
            100110025UL, 100110026UL, 100110027UL, 100110028UL, 100110029UL, 100110030UL, 100110031UL, 100110036UL,
            100110037UL, 100110038UL, 100110039UL, 100110040UL, 100110041UL, 100110042UL, 100110043UL, 100110045UL,
            100110048UL, 100110049UL, 100110052UL, 100110053UL, 100110060UL, 100110063UL, 100110064UL, 100110065UL,
            100110066UL, 100110069UL, 100110070UL, 100110071UL, 100110072UL, 100110073UL, 100110074UL, 100110075UL,
            100110076UL, 100110077UL, 100110078UL, 100110081UL, 100110087UL, 100110090UL, 100110091UL, 100110093UL,
            100110096UL, 100110098UL, 100110100UL, 100110101UL, 100110108UL, 100110113UL, 100110116UL, 100110117UL,
            100110118UL, 100110120UL, 100110121UL, 100110124UL, 100110125UL, 100110138UL, 100110140UL, 100110142UL,
            100110143UL, 100110144UL, 100110145UL, 100110146UL, 100110148UL, 100110150UL, 100110151UL, 100110176UL,
            100110178UL, 100110190UL, 100110191UL, 100110195UL, 100110198UL, 100110199UL, 100110200UL, 100110205UL,
            100110206UL, 100110207UL, 100110208UL, 100110209UL, 100110212UL, 100110214UL, 100110218UL, 100110219UL,
            100110220UL, 100110222UL, 100110223UL, 100110227UL, 100110228UL, 100110229UL, 100110230UL, 100110231UL,
            100110232UL, 100110233UL, 100110234UL, 100110235UL, 100110239UL, 100110270UL, 100110295UL, 100110296UL,
            100110297UL, 100110304UL, 100110305UL, 100110306UL, 100110307UL, 100110308UL, 100110309UL, 100110310UL,
            100110318UL, 100110325UL, 100110328UL, 100110333UL, 100110344UL, 100110345UL, 100110348UL,
        ];

        private static readonly HashSet<ulong> Stage1001Var1Optional =
        [
            100110010UL, 100110035UL, 100110050UL, 100110057UL, 100110061UL, 100110082UL, 100110084UL, 100110092UL,
            100110102UL, 100110104UL, 100110109UL, 100110122UL, 100110131UL, 100110149UL, 100110152UL, 100110194UL,
            100110201UL, 100110225UL, 100110311UL, 100110329UL, 100110337UL, 100110349UL, 100110356UL,
        ];

        /// <summary>
        /// Verified official Stage 1001 WL2 (<c>variant=2</c>) initial enemy depot V1 rows across 11 fresh official raids (including all 4 mobile captures):
        /// 151 always-on (11/11) + 19 optional (~50%, at most 1 per spawn group) -> 157..163 enemies per raid (mean 160.0).
        /// Keeps the southern starter zone (番茄小屋 10010002 / 囤积站 10010003 / 巡逻区 10010001) at Lv.6..7 regular soldiers only
        /// (excluding disabled 10010040 Lv.9 elite spawns at 番茄小屋/囤积站, 10010036 Lv.9 at 防护工事, 10010028 flash-soldier event, and 2nd elite slots 100120334/100120336),
        /// while spawning the single Lv.7..8 号令者 at 加油站 (100120335), Lv.9..10 袭击者 at 哨卡 (100120096), Lv.9..10 突进者 at 激战区 (100120340), and Lv.10 掠夺者 at 巢心堡 (100120239).
        /// </summary>
        private static readonly HashSet<ulong> Stage1001Var2Always =
        [
            100120001UL, 100120002UL, 100120003UL, 100120004UL, 100120005UL, 100120008UL, 100120009UL, 100120010UL,
            100120011UL, 100120013UL, 100120015UL, 100120016UL, 100120017UL, 100120020UL, 100120021UL, 100120023UL,
            100120024UL, 100120025UL, 100120026UL, 100120027UL, 100120028UL, 100120029UL, 100120030UL, 100120031UL,
            100120032UL, 100120033UL, 100120036UL, 100120037UL, 100120038UL, 100120039UL, 100120040UL, 100120041UL,
            100120042UL, 100120043UL, 100120045UL, 100120047UL, 100120048UL, 100120049UL, 100120050UL, 100120052UL,
            100120053UL, 100120057UL, 100120060UL, 100120061UL, 100120063UL, 100120064UL, 100120065UL, 100120066UL,
            100120069UL, 100120070UL, 100120071UL, 100120072UL, 100120073UL, 100120074UL, 100120075UL, 100120076UL,
            100120077UL, 100120078UL, 100120081UL, 100120082UL, 100120087UL, 100120090UL, 100120091UL, 100120093UL,
            100120096UL, 100120098UL, 100120100UL, 100120101UL, 100120102UL, 100120104UL, 100120108UL, 100120113UL,
            100120116UL, 100120117UL, 100120118UL, 100120120UL, 100120122UL, 100120124UL, 100120137UL, 100120138UL,
            100120140UL, 100120141UL, 100120142UL, 100120143UL, 100120144UL, 100120145UL, 100120146UL, 100120147UL,
            100120148UL, 100120149UL, 100120150UL, 100120151UL, 100120152UL, 100120173UL, 100120176UL, 100120178UL,
            100120189UL, 100120190UL, 100120191UL, 100120194UL, 100120195UL, 100120198UL, 100120199UL, 100120200UL,
            100120201UL, 100120203UL, 100120205UL, 100120206UL, 100120207UL, 100120208UL, 100120209UL, 100120212UL,
            100120214UL, 100120218UL, 100120219UL, 100120220UL, 100120222UL, 100120223UL, 100120227UL, 100120228UL,
            100120229UL, 100120230UL, 100120231UL, 100120232UL, 100120233UL, 100120234UL, 100120235UL, 100120239UL,
            100120270UL, 100120271UL, 100120287UL, 100120295UL, 100120296UL, 100120304UL, 100120305UL, 100120306UL,
            100120307UL, 100120308UL, 100120309UL, 100120310UL, 100120318UL, 100120324UL, 100120325UL, 100120328UL,
            100120329UL, 100120335UL, 100120340UL, 100120344UL, 100120345UL, 100120348UL, 100120356UL,
        ];

        private static readonly HashSet<ulong> Stage1001Var2Optional =
        [
            100120034UL, 100120035UL, 100120044UL, 100120051UL, 100120084UL, 100120092UL, 100120105UL, 100120106UL,
            100120109UL, 100120126UL, 100120131UL, 100120181UL, 100120225UL, 100120292UL, 100120297UL, 100120311UL,
            100120330UL, 100120337UL, 100120349UL,
        ];

        public static DarkovWorld Build(uint stage, uint variant, uint poi, Random rng) =>
            Build(stage, variant, poi, rng, 1002);

        internal static DarkovWorld Build(uint stage, uint variant, uint poi, Random rng, uint firstUnit)
        {
            var world = new DarkovWorld { Stage = stage, Variant = variant };
            string prefix = $"{stage}{variant}";

            var enemyGroupCfg = RawTables.ById("EsEnemyGroupConfigData");
            var depotGroup = new Dictionary<ulong, (uint Group, uint Cfg, uint Level, int Index, int Total)>();
            foreach (PbMsg group in RawTables.Rows("EsEnemySpawnGroupV1Data").Where(r => r.U(1).ToString().StartsWith(prefix)))
            {
                var deps = group.Nums(4);
                for (int i = 0; i < deps.Count; i++)
                    depotGroup[deps[i]] = ((uint)group.U(2), (uint)group.U(8), (uint)group.U(10), i, deps.Count);
            }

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
            // DarkovGlobalEventData storm/night waves like 10010038 Lv.15 and Stage 1002 comma-separated 10020018/10020042..48,
            // DarkovSpEventData/DarkovPoiEventData random events, flash-soldier anomaly waves 10010028/10020015, and Stage 1001 nest spawner 10010048)
            HashSet<uint>? dynamicEnemyGroups = null;
            if (initialEnemyGroups is null)
            {
                dynamicEnemyGroups = [10010028u, 10010048u, 10020015u];
                foreach (PbMsg eff in RawTables.Rows("EsTargetEffectData").Where(r => r.U(2) == 4))
                    if (uint.TryParse(eff.Str(3), out uint g) && g != 0)
                        dynamicEnemyGroups.Add(g);
                foreach (PbMsg poiRow in RawTables.Rows("DarkovPoiDepotV1Data").Where(r => r.U(1).ToString().StartsWith(prefix) && r.U(5) != 0))
                    foreach (string part in poiRow.Str(7).Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                        if (uint.TryParse(part, out uint g) && g != 0)
                            dynamicEnemyGroups.Add(g);
                foreach (PbMsg ge in RawTables.Rows("DarkovGlobalEventData").Where(r => r.U(4) == 1))
                    foreach (string token in ge.Str(6).Split(new[] { ':', ',' }, StringSplitOptions.RemoveEmptyEntries))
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

            // Pre-roll group-level active counts for open-world stages without a capture-verified per-depot manifest
            // (ordered prefix selection mirrors official WL1/WL2 spawn layout: deterministic base slots + at most 1 optional slot).
            // Mine variants explicitly list initial groups in f9, including 10022001..7.
            // The generic dynamic-ID heuristic below otherwise discards every abnormal enemy.
            // Keep known event-only groups out, and leave observed stage-1001 manifests intact.
            HashSet<ulong>? initialMineGroups = stage == 1002 ? levelRow?.Nums(9).ToHashSet() : null;
            bool useS1001Manifest = stage == 1001 && variant is 1 or 2;
            Dictionary<uint, int>? prefixQuota = null;
            int s1001Group40Chosen = -1;
            if (!useS1001Manifest && initialEnemyGroups is null && stage is 1001 or 1002 or 1101)
            {
                prefixQuota = [];
                double fillRatio = stage == 1001
                    ? Math.Min(0.92, 0.72 + Math.Max(0, (int)variant - 3) * 0.06)
                    : 0.65;
                foreach (PbMsg group in RawTables.Rows("EsEnemySpawnGroupV1Data").Where(r => r.U(1).ToString().StartsWith(prefix)))
                {
                    uint gid = (uint)group.U(2);
                    int n = group.Nums(4).Count;
                    if (n <= 1)
                    {
                        prefixQuota[gid] = n;
                        continue;
                    }
                    int baseCount = Math.Max(1, (int)Math.Floor(n * fillRatio));
                    int extra = baseCount < n && rng.NextDouble() < 0.5 ? 1 : 0;
                    prefixQuota[gid] = Math.Min(n, baseCount + extra);
                }
                if (stage == 1001 && variant >= 3 && rng.NextDouble() < 0.5)
                    s1001Group40Chosen = rng.Next(3);
            }

            var mine = stage == 1002 && variant == 3 ? MineRoster(rng) : null;
            // enemies: capture-verified per-depot placement on Stage 1001 WL1/WL2, ordered prefix placement on WL3..6 / Stage 1002, or initial groups on training stages
            foreach (PbMsg row in RawTables.Rows("EsEnemyDepotV1Data").Where(r => r.U(1).ToString().StartsWith(prefix)))
            {
                ulong v1 = row.U(1);
                ulong depot = row.U(2);
                bool grouped = depotGroup.TryGetValue(depot, out var group);
                if (mine != null && mine.TryGetValue(depot, out uint[]? roster))
                {
                    foreach (uint member in roster) PlaceEnemy(member);
                    continue;
                }
                if (useS1001Manifest)
                {
                    HashSet<ulong> alwaysSet = variant == 1 ? Stage1001Var1Always : Stage1001Var2Always;
                    HashSet<ulong> optSet = variant == 1 ? Stage1001Var1Optional : Stage1001Var2Optional;
                    if (!alwaysSet.Contains(v1) && !(optSet.Contains(v1) && rng.NextDouble() < 0.5))
                        continue;
                }
                else
                {
                    if (initialEnemyGroups is not null && (!grouped || !initialEnemyGroups.Contains(group.Group)))
                        continue;
                    if (dynamicEnemyGroups is not null && grouped)
                    {
                        bool isDynamicRange = stage is 1001 or 1002 or 1101
                            ? group.Group % 10000 >= 1000
                            : (group.Cfg == 0 && group.Group % 10000 >= 2000);
                        if (dynamicEnemyGroups.Contains(group.Group) || (isDynamicRange && initialMineGroups?.Contains(group.Group) != true))
                            continue;
                    }
                    if (prefixQuota is not null && grouped)
                    {
                        if (stage == 1001 && group.Group == 10010040)
                        {
                            if (group.Index != s1001Group40Chosen)
                                continue;
                        }
                        else if (group.Cfg != 0 && prefixQuota.TryGetValue(group.Group, out int quota) && group.Index >= quota)
                        {
                            continue;
                        }
                    }
                    else if (initialEnemyGroups is null && grouped && group.Cfg != 0 && rng.NextDouble() > 0.5)
                    {
                        continue;
                    }
                }
                // Verified across 32/32 official depots: fixed depot row.U(6) ALWAYS takes priority over group.Cfg (EsEnemyGroupConfigData)
                uint cfg = (uint)row.U(6);
                if (cfg == 0 && grouped)
                    cfg = PickEnemy(enemyGroupCfg, group.Cfg, rng);
                if (cfg == 0)
                    continue;
                PlaceEnemy(cfg);

                void PlaceEnemy(uint cfg)
                {
                    long[] pos = RawTables.Numbers(row.Str(4));
                    if (pos.Length < 3)
                        return;
                    long fixedLv = row.I(10);
                    uint enemyLevel = fixedLv > 0
                        ? (uint)fixedLv
                        : RollEnemyLevel(stage, variant, grouped && group.Level > 0 ? group.Level : 1u, rng);
                    if (stage == 9002)
                    {
                        enemyLevel = cfg switch { 800007 => 5u, 800008 => 15u, 800009 => 25u, _ => enemyLevel };
                    }
                    world.Units.Add(new DUnit
                    {
                        Id = world.NextId++, Enemy = true, Yaw = (uint)row.U(5), Cfg = cfg, Level = enemyLevel, X = pos[0], Y = pos[1], Z = pos[2], Depot = depot, V1 = v1, Group = group.Group,
                        Field6 = ComputeEnemyField6(cfg, enemyLevel),
                    });
                }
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
            uint next = firstUnit;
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
                    // In 2-20 the POI's stale reference points at three unrelated
                    // guards. The live portal changes 333 -> 306 on the boss death.
                    if (stage == 1001 && variant == 2 && row.U(1) == 100120009 && tpl == 1008
                        && rewCfgs.Contains(10015167u) && waves.SequenceEqual(new uint[] { 10010009 }))
                        waves[0] = 10010047;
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
                // Stage 1001 POI 10010006 (Elid Nest at 废弃小径) references stale group 10010010 in client DarkovPoiDepotV1Data;
                // verified across all 26 official Stage 1001 raids, the nest dynamically spawns group 10010048 (621331 冠鼹, maxAlive=3).
                if (stage == 1001 && row.U(2) == 10010006 && spawnGroup == 10010010)
                    spawnGroup = 10010048u;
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
                if (spawner.Templates.Count == 0)
                {
                    uint savedNext = world.NextId;
                    foreach (DUnit enemyTpl in world.BuildDynamicEnemyGroup(spawnGroup, 0, rng))
                        spawner.Templates.Add(enemyTpl);
                    world.NextId = savedNext;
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
        public List<DUnit> BuildDynamicEnemyGroup(uint spawnGroup, uint frame, Random rng, uint fallbackDepot = 0)
        {
            string prefix = $"{Stage}{Variant}";
            var enemyGroupCfg = RawTables.ById("EsEnemyGroupConfigData");
            PbMsg? groupRow = RawTables.Rows("EsEnemySpawnGroupV1Data").FirstOrDefault(r => r.U(2) == spawnGroup && r.U(1).ToString().StartsWith(prefix))
                ?? RawTables.Rows("EsEnemySpawnGroupV1Data").FirstOrDefault(r => r.U(2) == spawnGroup);
            var depots = groupRow is null ? new HashSet<ulong>() : groupRow.Nums(4).ToHashSet();
            uint groupCfg = groupRow is null ? 0 : (uint)groupRow.U(8);
            uint baseLevel = groupRow is null ? 1 : (uint)Math.Max(1, groupRow.U(10));
            var list = new List<DUnit>();
            foreach (PbMsg row in RawTables.Rows("EsEnemyDepotV1Data").Where(r => r.U(1).ToString().StartsWith(prefix) && depots.Contains(r.U(2))))
            {
                uint cfg = (uint)row.U(6);
                if (cfg == 0 && groupCfg != 0) cfg = PickEnemy(enemyGroupCfg, groupCfg, rng);
                if (cfg == 0 && groupCfg == 0 && fallbackDepot != 0 && row.U(2) == fallbackDepot)
                    cfg = (uint)(RawTables.ById("EsEnemyDepotData").GetValueOrDefault(fallbackDepot)?.U(4) ?? 0);
                if (cfg == 0) continue;
                long[] pos = RawTables.Numbers(row.Str(4));
                if (pos.Length < 3) continue;
                long fixedLv = row.I(10);
                uint level = fixedLv > 0 ? (uint)fixedLv : RollEnemyLevel(Stage, Variant, baseLevel, rng);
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

        /// <summary>
        /// Rolls an enemy's actual level from its spawn group's table level (<c>EsEnemySpawnGroupV1Data.f10</c>) and depth variant.
        /// Verified across 2,850+ spawns in 26 fresh official raids (Stage 1001 WL1 and WL2):
        /// WL1 (band 1..5): lv1 -> 1 (100%), lv2 -> 2, lv3 -> 3(60%)/4(40%), lv4 -> 4(60%)/5(40%), lv5 -> 5 (100%).
        /// WL2..6 (band [5*(v-1)+1..5*v]): bandMin -> bandMin, bandMin+1 -> bandMin(60%)/bandMin+1(40%),
        /// bandMin+2 -> bandMin+1(60%)/bandMin+2(40%), bandMin+3 -> bandMin+3(60%)/bandMax(40%), bandMax -> bandMax (100%).
        /// </summary>
        public static uint RollEnemyLevel(uint stage, uint variant, uint tableLevel, Random rng)
        {
            uint lv = Math.Max(1u, tableLevel);
            if (variant == 0 || stage is 9002 or (>= 2001 and <= 2018))
                return lv;
            uint bandMin = (variant - 1) * 5 + 1;
            uint bandMax = variant * 5;
            if (lv > bandMax)
                return lv; // e.g. storm/night GlobalEvent Lv.15 wave
            if (variant == 1)
            {
                return lv switch
                {
                    1 or 2 or 5 => lv,
                    3 => rng.NextDouble() < 0.6 ? 3u : 4u,
                    4 => rng.NextDouble() < 0.6 ? 4u : 5u,
                    _ => lv,
                };
            }
            if (lv <= bandMin) return bandMin;
            if (lv == bandMin + 1) return rng.NextDouble() < 0.6 ? bandMin : bandMin + 1;
            if (lv == bandMin + 2) return rng.NextDouble() < 0.6 ? bandMin + 1 : bandMin + 2;
            if (lv == bandMin + 3) return rng.NextDouble() < 0.6 ? bandMin + 3 : bandMax;
            return bandMax;
        }

        /// <summary>
        /// Weighted random enemy selection from <c>EsEnemyGroupConfigData</c>: <c>f2</c> comma-separated cfgs, <c>f7</c> per-entry weights
        /// (verified on <c>1019</c> and <c>1020</c> across 1,041 official WL2 spawns where 611001/611601 carry weight 2 vs 1 for others).
        /// </summary>
        private static uint PickEnemy(IReadOnlyDictionary<ulong, PbMsg> groups, uint groupConfig, Random rng)
        {
            if (!groups.TryGetValue(groupConfig, out PbMsg? config))
                return 0;
            var cfgs = config.Str(2).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(uint.Parse).ToList();
            if (cfgs.Count == 0)
                return 0;
            var weights = config.Nums(7);
            if (weights.Count != cfgs.Count)
                return cfgs[rng.Next(cfgs.Count)];
            ulong total = 0;
            foreach (ulong w in weights)
                total += w > 0 ? w : 1;
            ulong roll = (ulong)rng.NextInt64((long)total);
            ulong acc = 0;
            for (int i = 0; i < cfgs.Count; i++)
            {
                acc += weights[i] > 0 ? weights[i] : 1;
                if (roll < acc)
                    return cfgs[i];
            }
            return cfgs[^1];
        }
    }
}
