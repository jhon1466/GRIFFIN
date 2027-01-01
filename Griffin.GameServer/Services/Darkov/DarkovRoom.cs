using Griffin.Common.Utils;
using Serilog;

namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>
    /// One match of the Darkov mode (危区探遗): the state the room server keeps and the answers it gives (A-145). The client plays the match and reports what it did (movement,
    /// shots, hits, item moves, interactions) in <c>CS_DarkovOp</c>; the server keeps the books - attributes, hit points, containers, bag - and answers with
    /// <c>SC_DarkovRoomUpdate</c> deltas (components, each one a single-field message: 3 bag, 6 attributes, 9 objects, 11 unit attributes, 22 object state...).
    /// Every method returns the packets to send, in order, as (message id, payload).
    /// </summary>
    public sealed class DarkovRoom
    {
        public const ushort MsgMarchReply = 26003, MsgStartReply = 26007, MsgLoadedReply = 26009, MsgHeartReply = 26011, MsgOpReply = 26013, MsgFinished = 26014, MsgUpdate = 26015;

        private const int TicksPerSecond = 20;
        private const uint PlayerUnitId = 1001;

        private readonly Random rng;
        private readonly Dictionary<uint, DUnit> units = [];
        private readonly Dictionary<uint, DNpc> npcs = [];
        private readonly Dictionary<uint, BlackstoreState> blackstores = [];
        private readonly Dictionary<uint, Dictionary<uint, long>> unitAttrs = [];
        private readonly Dictionary<uint, long> attrs = [];
        private readonly DarkovBalance? balance;
        private readonly uint[] entryCalibers;
        private readonly Dictionary<uint, long> equipAttrBonus = [];
        private readonly Dictionary<uint, List<(uint AttrId, long Delta)>> activeBuffAttrDeltas = [];
        private uint activeWeightBuff;
        private long activeWeightSpeedDelta;
        private ulong activeWeightLevel;
        private readonly HashSet<uint> deadEnemies = [];
        private readonly List<SpawnerState> spawners = [];
        private readonly List<DHero> roomHeroes = [];
        private readonly HashSet<uint> recruitedHeroIds = [];
        private readonly HashSet<uint> trialHeroIds = [];
        private readonly Dictionary<uint, DQuest> roomQuests = [];
        private readonly Dictionary<ulong, List<(uint Cfg, uint Count)>> guaranteedDrops = [];
        private readonly Dictionary<uint, List<(uint Cfg, uint Count)>> guaranteedIobjItems = [];
        private readonly Dictionary<ulong, uint> poiStartFrame = [];
        private readonly HashSet<ulong> completedPois = [];
        private readonly Dictionary<ulong, List<uint>> pedalProgress = [];
        private readonly HashSet<uint> collectedIobjs = [];
        private readonly Dictionary<uint, uint> persistentIobjStates = [];
        private readonly HashSet<uint> openedSupplyUnits = [];
        private readonly Dictionary<ulong, int> activeWaveEvents = [];
        private readonly HashSet<uint> pauseFlags = [];
        private readonly List<(uint BuffId, uint ExpireFrame, long HealPerSec, uint NextTickFrame)> activeHots = [];
        private readonly List<(uint BuffId, uint ExpireFrame, bool IsDebuff)> activeTimedBuffs = [];
        private uint sanityLockedUntilFrame;
        private uint deathCorpseUnitId;
        private bool deathCorpseLooted;
        private bool cheatDeathUsed;
        private uint activeWeightBonusBuff;
        private uint lastSpecialEquipWearFrame;
        public byte[]? FinishedPayload { get; private set; }

        private sealed class SpawnerState(DPoiSpawner def)
        {
            public DPoiSpawner Def { get; } = def;
            public uint NextTriggerFrame { get; set; }
            public bool PendingSpawn { get; set; }
            public uint PendingSpawnFrame { get; set; }
            public int Cursor { get; set; }
        }

        private sealed class BlackstoreState
        {
            public uint NpcUnitId { get; init; }
            public List<(uint GoodId, uint Remaining)> Stock { get; set; } = [];
            public long NextRefreshAt { get; set; }
        }

        public ulong RoomId { get; }
        public uint Uid { get; set; }
        public uint Stage { get; }
        public DarkovProfile Profile { get; }
        /// <summary>The preset character the tutorial stages give instead of the account's loadout (<c>DarkovPresetCharacter</c>), or 0.</summary>
        public uint Preset { get; }
        public DarkovWorld World { get; private set; }
        public uint Frame { get; private set; }
        public bool Started { get; private set; }
        public bool Finished { get; private set; }
        public int Kills { get; private set; }
        private readonly HashSet<ulong> openedContainers = [];
        private uint containersOpened;
        private uint blackstoreBuysThisRun;
        private uint extractedValueThisRun;
        private readonly Dictionary<uint, uint> heroKillsThisRun = [];
        private uint sheepLizardKillsThisRun;

        private uint lastTickFrame, loadedFrame, createdFrame;
        private bool loadedOnce;
        private ulong pauseOffset;
        private uint pauseStartFrame;
        private uint lastStaminaFrame, lastMoveFrame, lastMoveState;
        private bool staminaExhausted;
        private long staminaFrac;
        private long clientBase, serverBase;
        private readonly long createdMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        private readonly uint roomToken;
        private readonly uint requestedPoi;
        private readonly uint startingExplorationCurrency;
        private uint activeHeroId;
        private uint lastKillerCfg;
        private (long X, long Y, long Z) playerPos;
        private uint playerYaw;
        private uint supplyCount, bossCount, teleportCount, puzzleCount, riddleCount, strongholdCount, greenBallCount;

        public IReadOnlyList<uint> SquadHeroIds => roomHeroes.Select(h => h.HeroId).ToList();

        public DarkovRoom(ulong roomId, uint stage, DarkovProfile profile, uint poi, Random? random = null)
        {
            rng = random ?? new Random();
            roomToken = (uint)rng.NextInt64(1, uint.MaxValue);
            RoomId = roomId;
            requestedPoi = poi;
            Stage = stage;
            Preset = DarkovPresets.PresetForStage(stage);
            Profile = Preset == 0 ? profile : DarkovPresets.Create(Preset);
            Profile.Normalize();
            startingExplorationCurrency = Profile.Ammo.GetValueOrDefault(3041006u);
            uint variant = DarkovStages.Variant(stage, Profile.WorldLevel, rng);
            World = DarkovWorld.Build(stage, variant, poi, rng);
            playerPos = World.Spawn;
            foreach (DUnit unit in World.Units)
                units[unit.Id] = unit;
            foreach (DNpc npc in World.Npcs)
                if (npc.IsBlackstore || IsNpcConditionMet(npc.Condition))
                    npcs[npc.Id] = npc;
            foreach (DPoiSpawner spawner in World.Spawners)
                spawners.Add(new SpawnerState(spawner));

            // Restore persistent stage exploration progress (repaired bridges, permanent doors/shortcuts, green balls, completed POIs, exploration counters)
            if (Preset == 0 && Profile.Stages.TryGetValue(stage, out DExplore? prevExplore))
            {
                supplyCount = prevExplore.Supplies;
                bossCount = prevExplore.Bosses;
                teleportCount = prevExplore.Teleports;
                puzzleCount = prevExplore.Puzzles;
                riddleCount = prevExplore.Riddles;
                strongholdCount = prevExplore.Strongholds;
                greenBallCount = prevExplore.GreenBalls;
                foreach (uint cfg in prevExplore.CollectedIobjs)
                    collectedIobjs.Add(cfg);
                foreach ((uint cfg, uint st) in prevExplore.PersistentIobjStates)
                    persistentIobjStates[cfg] = st;
                foreach (ulong pv1 in prevExplore.CompletedPois)
                    completedPois.Add(pv1);
                foreach (DUnit u in units.Values)
                {
                    if (u.Enemy) continue;
                    if (persistentIobjStates.TryGetValue(u.Cfg, out uint savedState) && savedState != 0)
                        u.State = savedState;
                    else if (collectedIobjs.Contains(u.Cfg))
                        u.State = 614;
                }
                // Ensure completed template 1002 pedal puzzles & 1001 timed-shooting rewards are settled even if player extracted mid-animation
                foreach (DPoiPedal pedal in World.Pedals)
                {
                    if (!completedPois.Contains(pedal.PoiV1)) continue;
                    foreach (uint trigCfg in pedal.TriggerCfgs)
                        if (units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == trigCfg) is { } pu)
                            pu.State = pedal.TriggerState;
                    for (int i = 0; i < pedal.RewardCfgs.Count; i++)
                    {
                        uint rewCfg = pedal.RewardCfgs[i];
                        uint rewState = i < pedal.RewardStates.Count ? pedal.RewardStates[i] : pedal.RewardStates.LastOrDefault(602u);
                        if (units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == rewCfg) is { } ro)
                            ro.State = DarkovTables.SettledStateOf(rewState);
                    }
                }
                foreach (DPoiPuzzle puzzle in World.Puzzles)
                {
                    if (!completedPois.Contains(puzzle.PoiV1) || puzzle.RewardCfg == 0) continue;
                    if (units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == puzzle.RewardCfg) is { } ro)
                        ro.State = DarkovTables.SettledStateOf(puzzle.UnlockState);
                }
            }

            // Death Corpse Recovery (verified in EsIobjDepotV1Data & Capture #11 Room #11):
            // spawn a retrievable corpse container (Cfg=1002, V1=1002+wl*5 -> WL1=1007, WL2=1012, ..., State=103) at LastDeathPos!
            if (Preset == 0 && stage != 9002 && Profile.LastDeathStage == stage && Profile.LastDeathPos is { Length: >= 3 } dp && Profile.LastDeathLoot.Any(x => x is not null))
            {
                uint wl = Math.Clamp(Profile.WorldLevel, 1u, 6u);
                var corpse = new DUnit
                {
                    Id = World.NextId++, Cfg = 1002, V1 = 1002u + wl * 5u, State = 103, Dynamic = true,
                    X = dp[0], Y = dp[1], Z = dp[2],
                    Container = Profile.LastDeathLoot.Where(x => x is not null).Select(x => (DItem?)x!.Clone()).ToList(),
                };
                units[corpse.Id] = corpse;
                deathCorpseUnitId = corpse.Id;
            }

            // Initialize squad heroes from Formation (or preset hero)
            var squadIds = Preset == 0
                ? Profile.Formation.Where(id => id != 0).Distinct().ToList()
                : [Profile.Hero];
            if (squadIds.Count == 0)
                squadIds.Add(Profile.Hero != 0 ? Profile.Hero : 1009u);
            foreach (uint hid in squadIds)
            {
                DHero h = Profile.EnsureHero(hid).Clone();
                uint magSize = DarkovProfile.MagSizeForWeapon(h.WeaponCfg);
                uint ammoCfg = h.AmmoCfg != 0 ? h.AmmoCfg : DarkovProfile.DefaultAmmoForWeapon(h.WeaponCfg);
                h.AmmoCfg = ammoCfg;
                if (h.Magazine is null)
                    h.Magazine = new DItem { Uid = Profile.NewUid(), Cfg = ammoCfg, Count = Preset == 1009001 ? 0u : magSize };
                roomHeroes.Add(h);
            }
            activeHeroId = roomHeroes[0].HeroId;
            if (Preset == 0 && DarkovBalance.Applies(stage))
                balance = new DarkovBalance(Profile.WorldLevel);
            entryCalibers = roomHeroes.Select(h => h.AmmoCfg / 1000u)
                .Where(c => c is >= 3071 and <= 3074).Distinct().ToArray();

            foreach ((uint id, long value) in PlayerAttributes())
                attrs[id] = value;
            InitQuestGuaranteedDrops();
        }

        private DHero ActiveHero => roomHeroes.FirstOrDefault(h => h.HeroId == activeHeroId) ?? roomHeroes[0];

        // ------------------------------------------------------------------------------------------------------------------------------------------------
        // answers of the lobby side of the room
        // ------------------------------------------------------------------------------------------------------------------------------------------------

        /// <summary>The room information shared by March and Start replies (verified in Capture #11: f6=f7=WorldLevel, f11=corpse position).</summary>
        public PbW RoomInfo(bool withLoadout)
        {
            uint wl = Preset == 0 ? Math.Max(1u, Profile.WorldLevel) : 1u;
            var info = new PbW().V(1, RoomId).V(2, Stage).V(3, 1617669);
            foreach (DHero h in roomHeroes)
                info.M(4, new PbW().V(1, h.HeroId));
            if (withLoadout)
                info.M(5, Loadout());
            if (Preset == 0 && Stage != 9002)
                info.V(6, wl);
            info.V(7, wl).V(8, 3230000);
            if (requestedPoi != 0)
                info.V(10, requestedPoi);
            if (Preset == 0 && Stage != 9002 && Profile.LastDeathStage == Stage && Profile.LastDeathPos is { Length: >= 3 } dp)
                info.M(11, new PbW().S(4, dp[0]).S(5, dp[1]).S(6, dp[2]));
            return info.V(12, 1);
        }

        /// <summary>Official <c>SC_DarkovGetReconnectInfo</c> (26061, verified Mobile #17 L28397/L28802): <c>{ 1: { 1: roomId, 2: { 1: [{ 1: host }] }, 5: createdMs }, 2: 1 }</c>.</summary>
        public byte[] ReconnectInfo(string host) =>
            new PbW()
                .M(1, new PbW().V(1, RoomId).M(2, new PbW().M(1, new PbW().Str(1, host))).V(5, (ulong)createdMs))
                .V(2, 1) // DarkovReconnectType_Reconnect
                .ToArray();

        public List<(ushort, byte[])> March(string host, bool isReconnect = false)
        {
            var reply = new PbW().M(1, RoomInfo(false)).M(2, new PbW().M(1, new PbW().Str(1, host)));
            if (!isReconnect)
                reply.V(3, 50);
            reply.V(5, (ulong)createdMs);
            if (isReconnect)
                reply.V(6, 1); // DarkovReconnectType_Reconnect (verified Mobile #17 L28481/L28886)
            reply.V(7, (ulong)Now()).V(8, roomToken);
            return [(MsgMarchReply, reply.ToArray())];
        }

        public List<(ushort, byte[])> Start(bool isReconnect = false)
        {
            var reply = new PbW().M(1, RoomInfo(true)).V(2, 1).V(3, TimeLimit);
            return [(MsgStartReply, reply.ToArray())];
        }

        private const uint TimeLimit = 28800;

        private PbW WriteRoomHero(DHero h, bool isRecruited = false, bool isTrial = false)
        {
            var hero = new PbW().V(1, h.HeroId).M(3, h.WriteWeapon());
            if (Preset == 0 && !isRecruited && !isTrial)
                hero.V(7, 6);
            for (int i = 0; i < 4; i++)
            {
                DItem? att = i < h.Attachments.Count ? h.Attachments[i] : null;
                hero.M(8, att is null ? new PbW() : att.Write());
            }
            if (Preset != 1009001 && h.Magazine is { Count: > 0 })
                hero.M(9, h.Magazine.Write());
            if (Preset != 1009001 && h.AmmoCfg != 0)
                hero.V(10, h.AmmoCfg);
            hero.V(11, h.WeaponUid);
            if (isTrial)
                hero.V(15, 2);
            else if (isRecruited)
                hero.V(15, 1);
            else if (Preset == 0)
                hero.V(12, h.Exp > 0 ? h.Exp : 10u);
            else
                hero.V(13, Preset);
            return hero;
        }

        /// <summary>What the player carries into the room (or current live squad/bag/position on reconnect, verified Mobile #17 L39481/L6).</summary>
        private PbW Loadout()
        {
            var bag = Backpack();
            var player = new PbW().V(1, PlayerUnitId);
            foreach (DHero h in roomHeroes)
                player.M(2, WriteRoomHero(h, recruitedHeroIds.Contains(h.HeroId), trialHeroIds.Contains(h.HeroId)));
            var pos = new PbW();
            if (playerYaw != 0)
                pos.V(3, playerYaw);
            pos.S(4, playerPos.X).S(5, playerPos.Y).S(6, playerPos.Z);
            player.M(3, bag).M(4, pos).V(5, activeHeroId);
            if (Profile.Exp != 0)
                player.V(6, Profile.Exp);
            return new PbW().V(1, 1617669).M(2, player);
        }

        public PbW Backpack() => DarkovWire.Backpack(Profile);

        // ------------------------------------------------------------------------------------------------------------------------------------------------
        // loaded: the world is sent (both initial enter and mid-raid reconnect, verified Mobile #17 s6/s7/s1)
        // ------------------------------------------------------------------------------------------------------------------------------------------------

        public List<(ushort, byte[])> Loaded(long clientTime)
        {
            bool isReconnect = loadedOnce;
            Started = true;
            if (!isReconnect)
            {
                loadedOnce = true;
                clientBase = clientTime;
                serverBase = clientTime + 111649659;
                // the frame clock is the server time in 50 ms steps (what the client derives its own frame from: 117059047 ms <-> frame 2341180 in the official rooms)
                Frame = (uint)(serverBase / 50);
                createdFrame = Frame - 123;
                lastTickFrame = loadedFrame = lastStaminaFrame = lastMoveFrame = Frame;
                pauseOffset = Seed;
                pauseStartFrame = 0;
                foreach (DUnit unit in units.Values)
                    unit.Frame = createdFrame;
            }
            else
            {
                // Preserve monotonic room clock & original createdFrame across reconnects (verified Mobile #17 L39483 & L8).
                long elapsedClient = Math.Max(0L, clientTime - clientBase);
                serverBase = Math.Max(serverBase + elapsedClient, (long)(Frame + 1) * 50);
                clientBase = clientTime;
                Frame = (uint)(serverBase / 50);
                lastTickFrame = lastStaminaFrame = lastMoveFrame = Frame;
            }
            uint created = createdFrame;
            long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long elapsedSec = Math.Max(0L, nowSec - createdMs / 1000);
            ulong remainingSec = (ulong)Math.Max(1L, 12594L - elapsedSec);

            var timing = new PbW().M(1, new PbW().V(1, (ulong)(createdMs / 1000)).V(2, (ulong)rng.Next(1, 1_000_000_000)))
                .M(2, new PbW().V(1, (ulong)Math.Max(createdMs / 1000 + 6, nowSec)).V(2, (ulong)rng.Next(1, 1_000_000_000)))
                .M(3, new PbW().V(1, (ulong)(createdMs / 1000)).V(2, (ulong)rng.Next(1, 1_000_000_000)))
                .V(4, TimeLimit).V(6, remainingSec).V(7, created).V(8, created + 12594 * 20).V(9, Frame);
            var delta = new PbW().M(1, new PbW().M(1, new PbW().V(1, RoomId).V(2, Stage).V(5, 1).V(6, 1).M(10, timing)))
                .M(2, Comp(51, new PbW().V(1, 1).V(2, Seed))).V(3, Frame);
            var reply = new PbW().V(1, RoomId).M(2, delta).V(4, 50).V(5, (ulong)clientTime).V(6, (ulong)serverBase).V(7, (ulong)serverBase)
                .M(8, new PbW().V(1, 5000).V(2, 15000).V(3, 10).V(4, 7).V(5, 200).V(6, 100).V(7, 500).V(8, 10).V(9, 100).V(10, 1000))
                .M(9, new PbW().V(1, (ulong)rng.NextInt64(1, long.MaxValue)));
            var packets = new List<(ushort, byte[])> { (MsgLoadedReply, reply.ToArray()) };

            // Evaluate initial carry weight BEFORE building firstBurst so Comp(6) 5030, Comp(12) 5032, and Comp(17) 100003..100008
            // arrive atomically on frame 0 (matching Official Capture #11 7020->3334 f=25024982); on reconnect weight state is already live.
            if (!isReconnect)
                UpdateWeightState(Frame, [], isInitial: true);

            // the first burst: the seed, then the attributes, buffs, hero, quests
            packets.Add(Update(Comp(51, new PbW().V(2, Seed))));
            var attrList = new PbW();
            foreach ((uint id, long value) in attrs.OrderBy(a => a.Key).Select(a => (a.Key, a.Value)))
            {
                var entry = new PbW().V(1, id);
                if (value != 0)
                    entry.S(2, value);
                attrList.M(1, entry);
            }

            var buffs = new PbW();
            foreach (uint buff in StartingBuffs())
            {
                var info = new PbW().V(2, ulong.MaxValue).V(4, created);
                if (buff / 10000000 == 31)
                    info.V(7, 1);
                var entry = new PbW().V(1, buff).V(2, 1).M(3, info);
                if (Preset != 0 && buff is 100002 or 100023)
                    entry.B(4, [0xF1, 0x07, 0x00, 0x00]);
                buffs.M(13, entry.V(5, 1001));
            }
            if (activeWeightBuff != 0)
                buffs.M(13, new PbW().V(1, activeWeightBuff).V(2, 1).M(3, new PbW().V(2, ulong.MaxValue).V(4, Frame)).V(5, 1001));
            if (activeWeightBonusBuff != 0)
                buffs.M(13, new PbW().V(1, activeWeightBonusBuff).V(2, 1).M(3, new PbW().V(2, ulong.MaxValue).V(4, Frame)).V(5, 1001));
            if (isReconnect)
            {
                foreach (var tb in activeTimedBuffs)
                    if (tb.ExpireFrame > Frame)
                        buffs.M(13, new PbW().V(1, tb.BuffId).V(2, 1).M(3, new PbW().V(2, (ulong)(tb.ExpireFrame - Frame) * 50).V(4, Frame).V(5, tb.ExpireFrame)).V(5, 1001));
            }

            var firstBurst = new List<PbW> { Comp(6, attrList), Comp(17, buffs) };
            foreach (DHero h in roomHeroes)
                firstBurst.Add(Comp(12, BuildHeroAttrsComp(h)));
            if (Preset == 0 && DarkovQuests.Component(Profile) is { } quest)
                firstBurst.Add(Comp(14, quest));
            else if (Preset != 0)
                firstBurst.Add(Comp(14, new PbW()));
            if (Preset != 0)
                firstBurst.Add(Comp(33, new PbW()));
            else
            {
                firstBurst.Add(Comp(33, BuildTalentsComp()));
                firstBurst.Add(Comp(23, new PbW().B(1, [0x01, 0xE8, 0xBD, 0x02, 0x00])));
            }
            packets.Add(Update(firstBurst.ToArray()));

            // alive enemies only (excludes deadEnemies on reconnect, verified Mobile #17 s6 164 -> s7 154 -> s1 149), then live objects
            foreach (var group in units.Values.Where(u => u.Enemy && !deadEnemies.Contains(u.Id)).Chunk(40))
            {
                var comps = new List<PbW> { Comp(8, Chunk(group.Select(u => u.WriteEnemy()), 40).First()) };
                comps.AddRange(group.Select(u => Comp(11, UnitAttrsMessage(u.Id))));
                foreach (DUnit u in group)
                {
                    // Story-dormant Boss 616909 (depot 10010239) starts with passive buff 361691701 (invincible / no HP bar)
                    // until Quest 1220 (2-20 破局) step 122004 unlocks the Nest Heart Fortress gate (verified Capture #11).
                    if (IsDormantStoryBoss(u))
                    {
                        var dormant = new PbW().V(1, 361691701).V(2, 1)
                            .M(3, new PbW().V(2, ulong.MaxValue).V(4, created)).V(5, u.Id);
                        comps.Add(Comp(40, new PbW().V(1, u.Id).M(13, dormant)));
                    }
                }
                packets.Add(Update(comps.ToArray()));
            }
            foreach (var chunk in Chunk(units.Values.Where(u => !u.Enemy).Select(u => u.WriteIobj()), 40))
                packets.Add(Update(Comp(9, chunk)));
            if (npcs.Count > 0)
            {
                var npcList = new PbW();
                foreach (DNpc npc in npcs.Values.OrderBy(n => n.Id))
                    npcList.M(1, npc.WriteNpc());
                packets.Add(Update(Comp(27, npcList)));
            }

            // points of interest and ONLY the always-active ones (trigCfg == 0: 1002 pedal, 1005 spawner, 1008 clear-enemies)
            var pois = new PbW();
            foreach ((ulong v1, uint poi) in World.Pois)
                pois.M(1, new PbW().V(1, v1).V(2, poi).V(4, completedPois.Contains(v1) ? 1UL : ulong.MaxValue));
            packets.Add(Update(Comp(42, pois)));
            var initExplore = new PbW();
            if (Preset == 0)
            {
                Profile.Stages.TryGetValue(Stage, out DExplore? exp);
                if (supplyCount > 0) initExplore.M(1, new PbW().V(1, 1).V(2, supplyCount));
                if (teleportCount > 0) initExplore.M(1, new PbW().V(1, 2).V(2, teleportCount));
                if (puzzleCount > 0) initExplore.M(1, new PbW().V(1, 3).V(2, puzzleCount));
                if (strongholdCount > 0) initExplore.M(1, new PbW().V(1, 4).V(2, strongholdCount));
                if (exp?.SideQuests > 0) initExplore.M(1, new PbW().V(1, 5).V(2, exp.SideQuests));
                if (riddleCount > 0) initExplore.M(1, new PbW().V(1, 6).V(2, riddleCount));
                if (bossCount > 0) initExplore.M(1, new PbW().V(1, 7).V(2, bossCount));
                if (exp?.Extractions > 0) initExplore.M(1, new PbW().V(1, 8).V(2, exp.Extractions));
                if (greenBallCount > 0) initExplore.M(1, new PbW().V(1, 9).V(2, greenBallCount));
            }
            packets.Add(Update(Comp(25, initExplore)));
            packets.Add(Update(Comp(26, null, 1)));
            if (!isReconnect)
            {
                foreach ((ulong v1, uint _) in World.AlwaysActivePois)
                    if (!completedPois.Contains(v1))
                        packets.Add(Update(Comp(43, new PbW().V(1, v1).V(4, Frame).V(2, 0))));

                // Run activation effects ONCE on initial load (never re-run on reconnect, which would duplicate-spawn quest boxes/terminals!)
                if (Preset == 0)
                {
                    var qTargets = RawTables.ById("EsQuestTargetData");
                    var initQuestComps = new List<PbW>();
                    foreach ((uint qid, DQuest dq) in Profile.Quests.Where(p => !p.Value.Claimed).OrderBy(p => p.Key))
                    {
                        uint activeTid = dq.Order.FirstOrDefault(tid => dq.Steps.GetValueOrDefault(tid) == 0);
                        if (activeTid == 0) continue;
                        if (qTargets.TryGetValue(activeTid, out PbMsg? tr) && tr.U(7) != 0 && tr.U(7) != Stage)
                            continue;
                        RunTargetActivationEffects(qid, activeTid, Frame, initQuestComps);
                    }
                    if (initQuestComps.Count > 0)
                        packets.Add(Update(Frame, initQuestComps.ToArray()));
                }
            }
            return packets;
        }

        private ulong Seed => 100 + (RoomId % 400);

        // ------------------------------------------------------------------------------------------------------------------------------------------------
        // heartbeat: time passes, the attributes tick
        // ------------------------------------------------------------------------------------------------------------------------------------------------

        public List<(ushort, byte[])> Heartbeat(long clientTime)
        {
            long server = serverBase + (clientTime - clientBase);
            var reply = new PbW().V(1, RoomId).V(3, (ulong)clientTime).V(4, (ulong)server).V(5, (ulong)server);
            var packets = new List<(ushort, byte[])> { (MsgHeartReply, reply.ToArray()) };
            AdvanceTo((uint)Math.Max(loadedFrame, server / 50), packets);
            return packets;
        }

        /// <summary>Lets the natural attribute ticks (one per second) and POI wave spawners happen up to <paramref name="frame"/>.</summary>
        private void AdvanceTo(uint frame, List<(ushort, byte[])> packets)
        {
            if (!Started || Finished)
                return;
            if (pauseFlags.Count > 0)
            {
                lastTickFrame = Math.Max(lastTickFrame, frame);
                lastStaminaFrame = Math.Max(lastStaminaFrame, frame);
                Frame = Math.Max(Frame, frame);
                return;
            }
            TickSpawners(frame, packets);
            if (frame <= lastTickFrame)
                return;
            while (lastTickFrame + TicksPerSecond <= frame)
            {
                lastTickFrame += TicksPerSecond;
                var changed = new List<uint>();
                Tick(1005, 2009, 5004, changed);
                if (lastTickFrame >= sanityLockedUntilFrame)
                    Tick(1003, 2005, 5003, changed);
                if (lastTickFrame > lastMoveFrame + 2 && StepStaminaTo(lastTickFrame, 0, packets, emitNow: false))
                    changed.Add(1002u);
                for (int i = activeTimedBuffs.Count - 1; i >= 0; i--)
                {
                    if (lastTickFrame >= activeTimedBuffs[i].ExpireFrame)
                    {
                        uint expired = activeTimedBuffs[i].BuffId;
                        activeTimedBuffs.RemoveAt(i);
                        var expComps = new List<PbW> { Comp(18, new PbW().Packed(1, [expired])) };
                        RemovePlayerBuffAttrs(expired, lastTickFrame, expComps);
                        packets.Add(Update(lastTickFrame, expComps.ToArray()));
                    }
                }
                for (int i = activeHots.Count - 1; i >= 0; i--)
                {
                    var hot = activeHots[i];
                    if (lastTickFrame >= hot.NextTickFrame && hot.HealPerSec > 0)
                    {
                        long maxHp = attrs.GetValueOrDefault(3001u, 25000);
                        long cur = attrs.GetValueOrDefault(1001u);
                        long nextHp = Math.Min(maxHp, cur + hot.HealPerSec);
                        if (nextHp != cur)
                        {
                            attrs[1001u] = nextHp;
                            changed.Add(1001u);
                        }
                        hot = (hot.BuffId, hot.ExpireFrame, hot.HealPerSec, lastTickFrame + TicksPerSecond);
                        activeHots[i] = hot;
                    }
                    if (lastTickFrame >= hot.ExpireFrame)
                    {
                        activeHots.RemoveAt(i);
                        packets.Add(Update(lastTickFrame, Comp(18, new PbW().Packed(1, [hot.BuffId]))));
                    }
                }
                if (changed.Count > 0)
                {
                    packets.Add(Update(lastTickFrame, Comp(6, Attrs(changed))));
                    CheckAttrQuestConditions(lastTickFrame, packets);
                }
            }

            Frame = Math.Max(Frame, lastTickFrame);
        }

        private void CheckSpawnerCompletion(SpawnerState st, uint frame, List<(ushort, byte[])> packets)
        {
            if (completedPois.Contains(st.Def.PoiV1))
                return;
            if (st.Def.SpawnerUnitIds.Count == 0 || !st.Def.SpawnerUnitIds.All(id => !units.TryGetValue(id, out DUnit? u) || u.State is 421 or 220))
                return;
            int alive = units.Values.Count(u => u.Enemy && u.Group == st.Def.SpawnGroup && !deadEnemies.Contains(u.Id));
            if (alive > 0)
                return;
            var extra = new List<PbW>();
            foreach (uint rewId in st.Def.RewardUnitIds)
            {
                if (units.TryGetValue(rewId, out DUnit? rew) && rew.State != st.Def.UnlockState)
                {
                    uint oldSt = rew.State;
                    rew.State = st.Def.UnlockState;
                    extra.Add(Comp(22, IobjStateChange(rewId, oldSt, st.Def.UnlockState)));
                }
            }
            CompletePoi(st.Def.PoiV1, st.Def.PoiId, 0, frame, packets, extra, explorationEnum: 0);
        }

        private void CompletePoi(ulong poiV1, uint poiId, uint rewardCoins, uint frame, List<(ushort, byte[])> packets, List<PbW>? extraComps = null, uint explorationEnum = 0)
        {
            if (!completedPois.Add(poiV1))
                return;
            uint startFr = poiStartFrame.GetValueOrDefault(poiV1, loadedFrame);
            var comps = new List<PbW> { Comp(43, new PbW().V(1, poiV1).V(2, 1).V(4, startFr)) };
            if (extraComps is not null)
                comps.AddRange(extraComps);
            if (explorationEnum == 6)
            {
                riddleCount++;
                comps.Add(Comp(25, new PbW().M(1, new PbW().V(1, 6).V(2, riddleCount))));
            }
            else if (explorationEnum == 3)
            {
                puzzleCount++;
                comps.Add(Comp(25, new PbW().M(1, new PbW().V(1, 3).V(2, puzzleCount))));
            }
            if (rewardCoins > 0)
            {
                Profile.Ammo[3041006u] = Profile.Ammo.GetValueOrDefault(3041006u) + rewardCoins;
                comps.Add(Comp(3, new PbW().M(3, new PbW().V(1, 3041006).V(2, Profile.Ammo[3041006u]))));
                comps.Add(Comp(34, new PbW().V(1, 2).V(2, poiId).M(3, new PbW().V(1, 3041006).V(2, rewardCoins))));
            }
            packets.Add(Update(frame, comps.ToArray()));
            OnPoiCompleted(poiId, frame, packets);
        }

        /// <summary>Drives <c>DarkovPoiDepotV1Data</c> template 1005 wave spawners (e.g. stage 9963 reinforcements / stage 1001 &amp; 2017 elid nests): switches the spawner object to state 420 and spawns enemies when alive &lt; max.</summary>
        private void TickSpawners(uint frame, List<(ushort, byte[])> packets)
        {
            foreach (SpawnerState st in spawners)
            {
                // stop spawning if all linked spawner objects were destroyed (state 421 / 220)
                if (st.Def.SpawnerUnitIds.Count > 0 && st.Def.SpawnerUnitIds.All(id => !units.TryGetValue(id, out DUnit? u) || u.State is 421 or 220))
                {
                    CheckSpawnerCompletion(st, frame, packets);
                    continue;
                }
                int alive = units.Values.Count(u => u.Enemy && u.Group == st.Def.SpawnGroup && !deadEnemies.Contains(u.Id));
                if (st.PendingSpawn && frame >= st.PendingSpawnFrame)
                {
                    st.PendingSpawn = false;
                    uint spawnFrame = st.PendingSpawnFrame;
                    int toSpawn = Math.Min((int)st.Def.CountPerTick, Math.Max(0, (int)st.Def.MaxAlive - alive));
                    for (int i = 0; i < toSpawn; i++)
                    {
                        DUnit tpl = st.Def.Templates[st.Cursor++ % st.Def.Templates.Count];
                        var enemy = new DUnit
                        {
                            Id = World.NextId++, Enemy = true, Cfg = tpl.Cfg, Yaw = tpl.Yaw, X = tpl.X, Y = tpl.Y, Z = tpl.Z,
                            Depot = tpl.Depot, V1 = tpl.V1, Group = tpl.Group, Level = tpl.Level, Field6 = tpl.Field6, Dynamic = true, Frame = spawnFrame,
                        };
                        units[enemy.Id] = enemy;
                        packets.Add(Update(spawnFrame, Comp(8, new PbW().M(1, enemy.WriteEnemy())), Comp(11, UnitAttrsMessage(enemy.Id))));
                        alive++;
                    }
                    uint wait = st.Def.IntervalFrames > st.Def.DelayFrames ? st.Def.IntervalFrames - st.Def.DelayFrames : 1u;
                    st.NextTriggerFrame = alive < st.Def.MaxAlive ? spawnFrame + wait : 0u;
                }

                if (!st.PendingSpawn)
                {
                    if (alive >= st.Def.MaxAlive)
                    {
                        st.NextTriggerFrame = 0u;
                    }
                    else if (st.NextTriggerFrame == 0u)
                    {
                        uint wait = st.Def.IntervalFrames > st.Def.DelayFrames ? st.Def.IntervalFrames - st.Def.DelayFrames : 1u;
                        st.NextTriggerFrame = frame + wait;
                    }
                    else if (frame >= st.NextTriggerFrame)
                    {
                        uint trigFrame = st.NextTriggerFrame;
                        foreach (uint spawnerId in st.Def.SpawnerUnitIds)
                        {
                            if (units.TryGetValue(spawnerId, out DUnit? obj) && obj.State != st.Def.SpawnState && obj.State is not (421 or 220))
                            {
                                uint prev = obj.State;
                                obj.State = st.Def.SpawnState;
                                obj.Frame = trigFrame;
                                packets.Add(Update(trigFrame, Comp(22, IobjStateChange(spawnerId, prev, st.Def.SpawnState))));
                            }
                        }
                        st.PendingSpawn = true;
                        st.PendingSpawnFrame = trigFrame + st.Def.DelayFrames;
                    }
                }
            }
        }

        private void Tick(uint attr, uint rate, uint max, List<uint> changed)
        {
            long delta = attrs.GetValueOrDefault(rate);
            long cap = attrs.GetValueOrDefault(max, 100000);
            long before = attrs.GetValueOrDefault(attr);
            long after = Math.Clamp(before + delta, 0, cap);
            if (after == before)
                return;
            attrs[attr] = after;
            changed.Add(attr);
        }

        private PbW Attrs(IEnumerable<uint> ids)
        {
            var w = new PbW();
            foreach (uint id in ids)
            {
                long value = attrs.GetValueOrDefault(id);
                var a = new PbW().V(1, id);
                if (value != 0)
                    a.S(2, value);
                w.M(1, a);
            }

            return w;
        }

        // ------------------------------------------------------------------------------------------------------------------------------------------------
        // operations of the client
        // ------------------------------------------------------------------------------------------------------------------------------------------------

        public List<(ushort, byte[])> Ops(PbMsg request)
        {
            uint frame = (uint)request.U(2);
            var packets = new List<(ushort, byte[])>();
            var ack = new PbW().V(1, frame);
            var operations = request.Msgs(1).ToList();
            foreach (PbMsg op in operations)
                ack.M(2, op.Has(1) ? new PbW().V(1, op.U(1)) : new PbW());
            if (operations.Count == 0)
                ack.M(2, new PbW());
            // the acknowledgement closes the frame: the official server sent every update of the operations BEFORE it (1952 of 1954 in the capture); the client discards its
            // predicted result when the acknowledgement comes first, and the box it just opened closes again
            if (!Started || Finished)
            {
                packets.Add((MsgOpReply, ack.ToArray()));
                return packets;
            }

            AdvanceTo(frame, packets);
            Frame = Math.Max(Frame, frame);
            foreach (PbMsg op in operations)
            {
                try
                {
                    Apply(op, frame, packets);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Darkov room {Room}: operation {Fields} could not be applied.", RoomId, string.Join(",", op.Numbers));
                }
            }

            FlushShots(frame, packets);
            packets.Add((MsgOpReply, ack.ToArray()));
            return packets;
        }

        // In-match CS_DarkovOp (26012) wire contract (official client oneof enum DFNIMJHPOCE):
        //   2=SetLeader, 3=UseItem(also via f10.1.3.13), 4=Interact, 5=ExchangeItem, 6=DropItem, 7=ReceiveQuest,
        //   8=FinishQuest, 9=UpdateQuest, 10=TpsSyncFrame, 11=SetBagLock, 12=SortBag, 13=FillBullet, 14=FinishPoiEvent,
        //   15=MultiExchangeItem, 16=ChangeFillBullet, 22=FinishStage, 23=Aim(visual no-op), 24/25=Start/StopTimeFreeze.
        //   Room update components (KCJGHLEEEAM): Comp(2)=PlayerUpdate full snapshot (oneof 1:Bag, 2:LockBag, 3:Hotbar),
        //   Comp(3)=PlayerBag per-slot deltas (f1=bag, f2=safebox, f3=currency), Comp(4)=Equip, Comp(15)=WeaponMods, Comp(16)=Bullet.
        //   Invariant: every SC_DarkovRoomUpdate (26015) emitted here MUST precede SC_DarkovOp (26013) ack in Ops().
        private void Apply(PbMsg op, uint frame, List<(ushort, byte[])> packets)
        {
            foreach (int field in op.Numbers.Where(n => n != 1).ToList())
            {
                switch (field)
                {
                    case 2 when op.Msg(2) is { } sw:
                        SwitchHero(sw, frame, packets);
                        break;
                    case 10 when op.Msg(10) is { } m10:
                        if (m10.Has(10))
                        {
                            foreach (PbMsg move in m10.Msgs(10))
                            {
                                if (move.U(2) != PlayerUnitId)
                                    continue;
                                if (move.Msg(1) is { } pos)
                                {
                                    playerPos = (pos.I(4), pos.I(5), pos.I(6));
                                    playerYaw = (uint)pos.U(3);
                                }
                                uint st = (uint)move.U(4);
                                if (frame > lastMoveFrame + 3 && lastStaminaFrame < frame - 1)
                                    StepStaminaTo(frame - 1, 0, packets, emitNow: true);
                                if (st == 3 && lastMoveState != 3) // MoveState_Roll
                                {
                                    long maxHeat = attrs.GetValueOrDefault(5001u, 100000L);
                                    long cur = Math.Clamp(attrs.GetValueOrDefault(1002u, maxHeat) + attrs.GetValueOrDefault(5034u, -30000L), 0L, maxHeat);
                                    attrs[1002u] = cur;
                                    if (cur == 0)
                                    {
                                        staminaExhausted = true;
                                        staminaFrac = 0;
                                    }
                                    packets.Add(Update(frame, Comp(6, Attrs([1002u]))));
                                    OnActionCondition(1, 0, frame, packets);
                                }
                                lastMoveState = st;
                                lastMoveFrame = frame;
                                StepStaminaTo(frame, st, packets, emitNow: true);
                            }
                        }
                        if (m10.Has(1))
                        {
                            foreach (PbMsg actor in m10.Msgs(1))
                                Event(actor, frame, packets);
                        }
                        break;
                    case 4:
                        StateRequest(op.Msg(4)!, frame, packets);
                        break;
                    case 5:
                        TakeItem(op.Msg(5)!, frame, packets);
                        break;
                    case 7:
                        StartTrainingQuest((uint)op.U(7), frame, packets);
                        break;
                    case 9 when op.Msg(9) is { } trig:
                        TriggerQuestTarget(trig, frame, packets);
                        break;
                    case 14 when op.Msg(14) is { } poiOp:
                        FinishPoiChallenge(poiOp, frame, packets);
                        break;
                    case 15:
                        foreach (PbMsg step in op.Msg(15)!.Msgs(1))
                            TakeItem(step, frame, packets);
                        break;
                    case 11 when op.Msg(11) is { } lockOp:
                        SetBagLockInRoom(lockOp, frame, packets);
                        break;
                    case 12:
                        SortBagInRoom(frame, packets);
                        break;
                    case 13:
                        Reload(op.Msg(13)!, frame, packets);
                        break;
                    case 16 when op.Msg(16) is { } selAmmo:
                        SelectAmmo(selAmmo);
                        break;
                    case 17 when op.Msg(17) is { } npcTalk:
                        HandleNpcTalk(npcTalk, frame, packets);
                        break;
                    case 18 when op.Msg(18) is { } openShop:
                        HandleOpenBlackstore(openShop, frame, packets);
                        break;
                    case 19 when op.Msg(19) is { } buyShop:
                        HandleBuyBlackstore(buyShop, frame, packets);
                        break;
                    case 20 when op.Msg(20) is { } refreshShop:
                        HandleRefreshBlackstore(refreshShop, frame, packets);
                        break;
                    case 6:
                        DropItem(op.Msg(6)!, frame, packets);
                        break;
                    case 23:
                        // Aim toggle (DFNIMJHPOCE.Aim): client-side visual state only, no server update needed
                        break;
                    case 24 when op.Msg(24) is { } pauseOp:
                    {
                        bool wasEmpty = pauseFlags.Count == 0;
                        if (wasEmpty)
                            pauseStartFrame = frame;
                        foreach (ulong f in pauseOp.Nums(1))
                            pauseFlags.Add((uint)f);
                        if (wasEmpty && pauseFlags.Count > 0)
                            packets.Add(Update(frame, Comp(51, new PbW().V(1, 16).V(2, pauseOffset))));
                        break;
                    }
                    case 25 when op.Msg(25) is { } resumeOp:
                    {
                        foreach (ulong f in resumeOp.Nums(1))
                            pauseFlags.Remove((uint)f);
                        if (pauseFlags.Count == 0 && pauseStartFrame != 0)
                        {
                            if (frame > pauseStartFrame)
                                pauseOffset += frame - pauseStartFrame;
                            pauseStartFrame = 0;
                            packets.Add(Update(frame, Comp(51, new PbW().V(1, 16).V(2, pauseOffset)), Comp(51, new PbW().V(2, pauseOffset))));
                        }
                        break;
                    }
                    case 22 when Preset != 0 && !Finished:
                        // the second tutorial ends with this operation (the scripted exit)
                        Finish(true, frame, packets);
                        break;
                    default:
                        Log.Warning("Darkov room {Room}: unhandled op field {Field} at frame {Frame} hex={Hex}",
                            RoomId, field, frame, Griffin.Common.Utils.ProtocolDebug.HexSnippet(op.Raw(field) ?? []));
                        break;
                }
                if (field is not (10 or 23) && Griffin.Common.Utils.ProtocolDebug.IsModuleEnabled("Darkov"))
                    Log.Information("Darkov room {Room}: applied op field {Field} at frame {Frame} hex={Hex}",
                        RoomId, field, frame, Griffin.Common.Utils.ProtocolDebug.HexSnippet(op.Raw(field) ?? []));
            }
        }

        private void SwitchHero(PbMsg sw, uint frame, List<(ushort, byte[])> packets)
        {
            uint targetHero = (uint)sw.Nums(1).FirstOrDefault();
            if (targetHero == 0 || !roomHeroes.Any(h => h.HeroId == targetHero))
                return;
            // Flush the outgoing hero's magazine before changing which hero owns the player unit.
            FlushShots(frame, packets);
            activeHeroId = targetHero;
            packets.Add(Update(frame, Comp(13, null, activeHeroId)));
            OnSwitchHeroQuest(frame, packets);
        }

        private void SelectAmmo(PbMsg sel)
        {
            var nums = sel.Nums(1);
            if (nums.Count < 2)
                return;
            uint heroId = (uint)nums[0], ammoCfg = (uint)nums[1];
            if (roomHeroes.FirstOrDefault(h => h.HeroId == heroId) is { } hero && ammoCfg != 0)
                hero.AmmoCfg = ammoCfg;
        }

        /// <summary>Shots, hits, item use, skill casts and buff events reported inside <c>10.1.3</c>.</summary>
        private void Event(PbMsg actor, uint frame, List<(ushort, byte[])> packets)
        {
            uint actorId = (uint)actor.U(1);
            foreach (PbMsg ev in actor.Msgs(3))
            {
                if (ev.Msg(12) is { } hit)
                    Hit(hit, actorId, frame, packets);
                else if (ev.Has(11) && actorId == PlayerUnitId)
                    Shot();
                else if (ev.Msg(13) is { } use)
                    UseItem(use.U(1), frame, packets);
                else if (ev.Msg(14) is { } cast)
                    OnSkillCast((uint)cast.U(1), frame, packets);
                else if (ev.Msg(15) is { } buffEv)
                    HandleBuffEvent(buffEv, frame, packets);
                else if (ev.Msg(16) is { } skill)
                    SkillHit(skill, actorId, frame, packets);
            }
        }

        private void HandleBuffEvent(PbMsg buffEv, uint frame, List<(ushort, byte[])> packets)
        {
            uint op = (uint)buffEv.U(1);
            uint buffId = (uint)buffEv.U(2);
            uint targetId = (uint)buffEv.U(3);
            if (buffId == 0)
                return;
            // Weight tier buffs (100003..100008) are server-authoritative via UpdateWeightState().
            bool isWeightBuff = buffId is >= 100003u and <= 100008u;
            if (op == 1)
            {
                if (targetId == 1001)
                {
                    if (isWeightBuff) return;
                    var evComps = new List<PbW> { Comp(18, new PbW().Packed(1, [buffId])) };
                    RemovePlayerBuffAttrs(buffId, frame, evComps);
                    packets.Add(Update(frame, evComps.ToArray()));
                }
                else
                    packets.Add(Update(frame, Comp(41, new PbW().V(1, targetId).Packed(2, [buffId]))));
            }
            else
            {
                var entry = new PbW().V(1, buffId).V(2, 1).M(3, new PbW().V(2, ulong.MaxValue).V(4, frame).V(7, 1)).V(5, targetId);
                if (targetId == 1001)
                {
                    if (isWeightBuff) return;
                    var evComps = new List<PbW> { Comp(17, new PbW().M(13, entry)) };
                    ApplyPlayerBuffAttrs(buffId, frame, evComps);
                    // Activating Special Equipment (Slot 3: Night Vision 3054001, Speed Boots 3054002, Disguise Masks 3054003..3054005)
                    // consumes gadget durability once per activation (buffId = 300000000 + equipCfg * 10 + 1)
                    if (Profile.Equip.Count > 3 && Profile.Equip[3] is { HasDur: true, DurCur: > 0 } spEquip
                        && buffId == 300_000_000u + spEquip.Cfg * 10u + 1u && frame != lastSpecialEquipWearFrame)
                    {
                        lastSpecialEquipWearFrame = frame;
                        const uint gadgetWear = 1500u;
                        spEquip.DurCur = spEquip.DurCur > gadgetWear ? spEquip.DurCur - gadgetWear : 0;
                        evComps.Add(Comp(4, new PbW().M(1, new PbW().V(1, 3).M(2, spEquip.Write()))));
                    }
                    packets.Add(Update(frame, evComps.ToArray()));
                }
                else
                    packets.Add(Update(frame, Comp(40, new PbW().V(1, targetId).M(13, entry))));
            }
        }

        /// <summary>An item of the backpack/safebox is used (medkit, armor plate, radiator, stim, cleanse...): one is consumed, recovery/buff is applied, and item-use quest conditions (CondType 201) advance.</summary>
        private void UseItem(ulong uid, uint frame, List<(ushort, byte[])> packets)
        {
            bool fromSafeBox = false;
            int slot = Profile.Bag.FindIndex(i => i is not null && i.Uid == uid);
            if (slot < 0)
            {
                slot = Profile.SafeBox.FindIndex(i => i is not null && i.Uid == uid);
                fromSafeBox = slot >= 0;
            }
            if (slot < 0)
                return;
            var container = fromSafeBox ? Profile.SafeBox : Profile.Bag;
            DItem item = container[slot]!;
            uint usedCfg = item.Cfg;
            item.Count--;
            if (item.Count == 0)
                container[slot] = null;
            PbW slotUpdate = fromSafeBox ? SafeBoxSlotUpdate(slot, container[slot]) : BagSlotUpdate(slot, container[slot]);
            var comps = new List<PbW> { Comp(3, fromSafeBox ? new PbW().M(2, slotUpdate) : new PbW().M(1, slotUpdate)) };

            if (usedCfg / 100 == 31301)
            {
                // Armor repair plate (3130101..3130104 防护插板): restore the most damaged armor piece among Helmet (Slot 0) and Vest (Slot 1) via Comp 4
                int armorSlot = -1;
                double lowestRatio = 1.0;
                for (int si = 0; si <= 1 && si < Profile.Equip.Count; si++)
                {
                    if (Profile.Equip[si] is { HasDur: true } eq && eq.DurCur < eq.DurMax)
                    {
                        double ratio = (double)eq.DurCur / eq.DurMax;
                        if (armorSlot < 0 || ratio < lowestRatio)
                        {
                            armorSlot = si;
                            lowestRatio = ratio;
                        }
                    }
                }
                if (armorSlot >= 0)
                {
                    DItem armor = Profile.Equip[armorSlot]!;
                    uint repair = RawTables.ById("EsRecoverData").TryGetValue(usedCfg, out PbMsg? rec) && rec.U(4) > 0
                        ? (uint)(rec.U(4) * 20)
                        : armor.DurMax / 2;
                    armor.DurCur = Math.Min(armor.DurMax, armor.DurCur + repair);
                    var entry = new PbW();
                    if (armorSlot != 0) entry.V(1, (ulong)armorSlot);
                    comps.Add(Comp(4, new PbW().M(1, entry.M(2, armor.Write()))));
                }
            }
            else if (usedCfg / 100 == 31302)
            {
                // Medical injectors & kits (3130201..3130206): 3130204 = 50% max HP, 3130205 = 80% max HP, others flat
                long max = attrs.GetValueOrDefault(3001u, 35000);
                long heal = usedCfg == 3130204 ? max / 2
                    : usedCfg == 3130205 ? max * 80 / 100
                    : RawTables.ById("EsRecoverData").TryGetValue(usedCfg, out PbMsg? rec) ? (long)rec.U(4) * 6 : 9000;
                attrs[1001] = Math.Min(max, attrs.GetValueOrDefault(1001u) + heal);
                comps.Add(Comp(6, Attrs([1001])));
            }
            else if (usedCfg / 100 == 31304)
            {
                // Radiators (3130401..3130404 散热器): restore doll sanity/mind (1003)
                long maxSan = Math.Max(attrs.GetValueOrDefault(5003u, 50000), attrs.GetValueOrDefault(5002u, 50000));
                long gain = RawTables.ById("EsRecoverData").TryGetValue(usedCfg, out PbMsg? rec) ? (long)rec.U(4) * 10 : 15000;
                attrs[1003] = Math.Min(maxSan, attrs.GetValueOrDefault(1003u) + gain);
                comps.Add(Comp(6, Attrs([1003])));
            }
            else if (usedCfg is 3130609 or 3130623)
            {
                // 导染重析回路: restore Confectance Index (1004)
                long maxConf = Math.Max(10000L, attrs.GetValueOrDefault(5005u, 100000));
                attrs[1004] = Math.Min(maxConf, attrs.GetValueOrDefault(1004u) + maxConf / 5);
                comps.Add(Comp(6, Attrs([1004])));
            }
            else if (usedCfg == 3130610)
            {
                // 清理指令: cleanse all active negative debuffs and revert their attribute deltas
                var toRemove = activeTimedBuffs.Where(b => b.IsDebuff).Select(b => (ulong)b.BuffId).ToList();
                activeTimedBuffs.RemoveAll(b => b.IsDebuff);
                if (toRemove.Count > 0)
                {
                    comps.Add(Comp(18, new PbW().Packed(1, toRemove)));
                    foreach (ulong rid in toRemove)
                        RemovePlayerBuffAttrs((uint)rid, frame, comps);
                }
            }
            else if (RawTables.ById("EsRecoverData").TryGetValue(usedCfg, out PbMsg? recover))
            {
                // Stims (3130601..3130622, 3130701): apply DarkovBuffConfigData buff 300000000 + eff*10 + 1
                uint eff = (uint)(recover.U(3) != 0 ? recover.U(3) : usedCfg);
                uint buffId = 300000000u + eff * 10u + 1u;
                var buffTbl = RawTables.ById("DarkovBuffConfigData");
                if (buffTbl.TryGetValue(buffId, out PbMsg? buffRow))
                {
                    ulong durMs = buffRow.U(6) > 0 ? buffRow.U(6) : 60000UL;
                    uint expire = frame + (uint)Math.Max(20UL, durMs / 50UL);
                    if (eff == 3130602)
                    {
                        // 治疗缓释剂: HoT healing over duration
                        activeHots.RemoveAll(h => h.BuffId == buffId);
                        activeHots.Add((buffId, expire, 1500, frame + TicksPerSecond));
                    }
                    else
                    {
                        activeTimedBuffs.RemoveAll(b => b.BuffId == buffId);
                        activeTimedBuffs.Add((buffId, expire, false));
                        if (eff == 3130606)
                            sanityLockedUntilFrame = Math.Max(sanityLockedUntilFrame, expire);
                    }
                    comps.Add(Comp(17, new PbW().M(13, new PbW().V(1, buffId).V(2, 1)
                        .M(3, new PbW().V(2, durMs).V(4, frame).V(5, expire).V(7, 1)).V(5, 1001))));
                    ApplyPlayerBuffAttrs(buffId, frame, comps);
                }
                else if (recover.U(2) == 1)
                {
                    long max = attrs.GetValueOrDefault(3001u, 35000);
                    attrs[1001] = Math.Min(max, attrs.GetValueOrDefault(1001u) + (long)recover.U(4) * 6);
                    comps.Add(Comp(6, Attrs([1001])));
                }
                else if (recover.U(2) == 2)
                {
                    long maxSt = Math.Max(attrs.GetValueOrDefault(5003u, 50000), attrs.GetValueOrDefault(5002u, 50000));
                    attrs[1003] = Math.Min(maxSt, attrs.GetValueOrDefault(1003u) + (long)recover.U(4) * 10);
                    comps.Add(Comp(6, Attrs([1003])));
                }
            }

            UpdateWeightState(frame, comps);
            packets.Add(Update(frame, comps.ToArray()));
            OnActionCondition(6, usedCfg, frame, packets);
            CheckAttrQuestConditions(frame, packets);
        }

        private const uint WearPerShot = 117;

        /// <summary>The active hero fires: one round leaves its magazine and its weapon wears.</summary>
        private bool shotPending;

        private void Shot()
        {
            DHero hero = ActiveHero;
            uint magSize = EffectiveMagSize(hero);
            hero.Magazine ??= new DItem { Uid = Profile.NewUid(), Cfg = hero.AmmoCfg != 0 ? hero.AmmoCfg : 3071001u, Count = magSize };
            if (hero.Magazine.Count == 0)
                return;
            hero.Magazine.Count--;
            // Scale wear by magazine size: AR(30)=33, SMG(25)=40, HG(6)/SR(6)/SG(5)=117 (prevents rapid-fire guns breaking in 2 mags!)
            uint wear = magSize >= 15 ? Math.Clamp(1000u / magSize, 20u, 60u) : WearPerShot;
            hero.WeaponDurCur = hero.WeaponDurCur > wear ? hero.WeaponDurCur - wear : 0;
            for (int ai = 0; ai < hero.Attachments.Count; ai++)
            {
                if (hero.Attachments[ai] is { HasDur: true } att && att.DurCur > 0)
                    att.DurCur = att.DurCur > 4u ? att.DurCur - 4u : 0;
            }
            shotPending = true;
        }

        /// <summary>The shots of one operation message are reported once, with the state they leave (magazine, weapon wear, attachment wear).</summary>
        private void FlushShots(uint frame, List<(ushort, byte[])> packets)
        {
            if (!shotPending)
                return;
            shotPending = false;
            DHero hero = ActiveHero;
            var w16 = hero.Magazine!.Count == 0 ? new PbW().M(1, new PbW().V(1, hero.HeroId)) : new PbW().M(1, new PbW().V(1, hero.HeroId).M(2, hero.Magazine.Write()));
            var comps = new List<PbW> { Comp(16, w16), Comp(10, new PbW().M(1, new PbW().V(1, hero.HeroId).M(2, hero.WriteWeapon()))) };
            for (int ai = 0; ai < hero.Attachments.Count; ai++)
            {
                if (hero.Attachments[ai] is { HasDur: true } att)
                {
                    var m15 = new PbW().V(1, hero.HeroId);
                    if (ai != 0) m15.V(2, (ulong)ai);
                    m15.M(3, att.Write());
                    comps.Add(Comp(15, new PbW().M(1, m15)));
                }
            }
            // Do NOT prematurely overwrite Comp(12) 3010=1 on the exact firing frame of the final round:
            // the bullet is still mid-flight, and zeroing ArmorPiercingLevel before impact turns the last shot into blunt damage (~51 vs ~242).
            UpdateWeightState(frame, comps);
            packets.Add(Update(frame, comps.ToArray()));
        }

        private static uint CombatRank(DUnit enemy)
        {
            if (enemy.Cfg / 10000 == 80) return 3;
            return RawTables.ById("EsEnemyConfigData").TryGetValue(enemy.Cfg, out var row) ? (uint)row.U(3) : 1;
        }

        private void ApplyPlayerHit(uint actorId, long damage, List<(uint, long)> deltas, uint frame,
            List<(ushort, byte[])> packets, PbMsg? bullet = null)
        {
            long oldHp = attrs.GetValueOrDefault(1001u);
            long stability = attrs.GetValueOrDefault(1023u);
            decimal wearScale = 1m;
            bool raidHit = false;
            if (actorId != 0 && actorId != PlayerUnitId && units.TryGetValue(actorId, out DUnit? attacker) && attacker.Enemy)
            {
                if (balance != null)
                {
                    raidHit = true;
                    uint now = Math.Max(frame, Frame);
                    if (Finished || oldHp <= 0 || activeTimedBuffs.Any(b => b.BuffId == 100009 && b.ExpireFrame > now))
                        return;

                    long maxHp = Math.Max(1, attrs.GetValueOrDefault(3001u, oldHp));
                    // Consume HP and stability losses once. Keep other deltas, including positive effects.
                    long rawHp = Math.Max(0, damage), rawShield = 0;
                    foreach (var (id, delta) in deltas)
                    {
                        if (delta >= 0) continue;
                        if (id == 1001) rawHp = Math.Max(rawHp, -delta);
                        if (id == 1023) rawShield -= delta;
                    }
                    deltas.RemoveAll(p => p.Item2 < 0 && p.Item1 is 1001 or 1023);
                    var loss = balance.Limit(now, CombatRank(attacker), maxHp, stability > 0,
                        bullet?.U(4) == 1, bullet == null, rawHp, rawShield);
                    damage = loss.Hp;
                    if (rawShield > 0) deltas.Add((1023, -Math.Min(stability, loss.Shield)));

                    decimal before = 1000m * rawHp + (decimal)maxHp * rawShield;
                    decimal after = 1000m * Math.Min(oldHp, damage) + (decimal)maxHp * Math.Min(stability, loss.Shield);
                    wearScale = before > 0 ? Math.Clamp(after / before, 0m, 1m) : 0m;
                    if (after <= 0 && deltas.Count == 0) return;
                }
                if (!raidHit || wearScale > 0) lastKillerCfg = attacker.Cfg;
            }

            var changed = new List<uint> { 1001 };
            attrs[1001] = Math.Max(0L, oldHp - damage);
            foreach ((uint id, long delta) in deltas)
            {
                attrs[id] = attrs.GetValueOrDefault(id) + delta;
                changed.Add(id);
            }

            var comps = new List<PbW>();
            if (bullet != null && wearScale > 0)
            {
                int wearSlot = bullet.U(4) == 1 ? 0 : 1;
                if (wearSlot < Profile.Equip.Count && Profile.Equip[wearSlot] is { HasDur: true, DurCur: > 0 } worn)
                {
                    long basis = bullet.U(10) != 0 ? (long)bullet.U(10) : bullet.I(3);
                    uint wear = (uint)Math.Clamp(Math.Floor(basis * 1.2459m * wearScale), 1m, uint.MaxValue);
                    worn.DurCur = worn.DurCur > wear ? worn.DurCur - wear : 0;
                    var entry = new PbW();
                    if (wearSlot != 0) entry.V(1, (ulong)wearSlot);
                    comps.Add(Comp(4, new PbW().M(1, entry.M(2, worn.Write()))));
                }
            }

            if ((bullet != null || raidHit) && attrs[1001] == 0 && !Finished && Preset == 0 && !cheatDeathUsed
                && (Profile.SeasonTalents.GetValueOrDefault(2030401u) > 0 || Profile.GeneralTalents.Contains(101039u)))
            {
                cheatDeathUsed = true;
                attrs[1001] = 1;
                uint invExpire = frame + 60;
                activeTimedBuffs.RemoveAll(b => b.BuffId == 100009u);
                activeTimedBuffs.Add((100009u, invExpire, false));
                comps.Add(Comp(17, new PbW().M(13, new PbW().V(1, 100009).V(2, 1)
                    .M(3, new PbW().V(2, 3000).V(4, frame).V(5, invExpire).V(7, 1)).V(5, 1001))));
            }
            comps.Add(Comp(6, Attrs(changed.Distinct())));
            packets.Add(Update(frame, comps.ToArray()));
            if (attrs[1001] == 0 && !Finished)
                Finish(false, frame, packets);
        }

        private void Hit(PbMsg hit, uint actorId, uint frame, List<(ushort, byte[])> packets)
        {
            uint target = (uint)hit.U(2);
            long damage = hit.I(3);
            var deltas = hit.Msgs(6).Select(m => ((uint)m.U(1), m.I(2))).ToList();
            if (target == 1001)
            {
                ApplyPlayerHit(actorId, damage, deltas, frame, packets, hit);
                return;
            }

            if (units.TryGetValue(target, out DUnit? destructible) && !destructible.Enemy && destructible.Count > 0)
            {
                // a destructible object (training target, cover, mine...) counts its hits down; at zero EsIobjInteractData field 14 ("5:<nextState>;...") defines the destroyed state
                destructible.Count--;
                packets.Add(Update(frame, Comp(50, new PbW().V(1, target).V(2, destructible.Count))));
                if (destructible.Count == 0)
                {
                    uint nextState = DestructNextState(destructible.State);
                    if (nextState != 0)
                    {
                        uint prevState = destructible.State;
                        destructible.State = nextState;
                        destructible.Frame = frame;
                        // official server sends reason=2 inside comp 22's state transition ({1: prev, 2: next, 3: 2}) when destroyed by gunfire;
                        // tutorial page 12041016 (f22=2) checks this reason before advancing and unlocking the door
                        packets.Add(Update(frame, Comp(22, IobjStateChange(target, prevState, nextState, reason: 2))));
                        foreach (SpawnerState st in spawners)
                            CheckSpawnerCompletion(st, frame, packets);
                    }
                }

                return;
            }

            ApplyEnemyDamage(target, damage, deltas, hit.Msg(5), frame, packets);
        }

        /// <summary>Skill / grenade / explosive area hits reported in <c>10.1.3.16</c>: <c>field 4</c> holds repeated hit entries <c>{1: target, 2: damage, 4: pos, 5: attr deltas}</c>.</summary>
        private void SkillHit(PbMsg skill, uint actorId, uint frame, List<(ushort, byte[])> packets)
        {
            uint skillId = (uint)skill.U(1);
            foreach (PbMsg entry in skill.Msgs(4))
            {
                uint target = (uint)entry.U(1);
                long damage = entry.I(2);
                if (damage <= 0)
                    continue;
                var deltas = entry.Msgs(5).Select(m => ((uint)m.U(1), m.I(2))).ToList();
                if (target == 1001)
                {
                    ApplyPlayerHit(actorId, damage, deltas, frame, packets);
                }
                else if (units.TryGetValue(target, out DUnit? destructible) && !destructible.Enemy && destructible.Count > 0)
                {
                    // Explosive barrels (kind 346), grenades, skills and spawner eggs (kind 327) hit by AoE
                    destructible.Count = 0;
                    packets.Add(Update(frame, Comp(50, new PbW().V(1, target).V(2, 0))));
                    uint nextState = DestructNextState(destructible.State);
                    if (nextState != 0)
                    {
                        uint prevState = destructible.State;
                        destructible.State = nextState;
                        destructible.Frame = frame;
                        packets.Add(Update(frame, Comp(22, IobjStateChange(target, prevState, nextState, reason: 2))));
                        foreach (SpawnerState st in spawners)
                            CheckSpawnerCompletion(st, frame, packets);
                    }
                }
                else
                    ApplyEnemyDamage(target, damage, deltas, entry.Msg(4), frame, packets, skillId);
            }
        }

        private void ApplyEnemyDamage(uint target, long damage, List<(uint, long)> deltas, PbMsg? at, uint frame, List<(ushort, byte[])> packets, uint skillId = 0)
        {
            if (!units.TryGetValue(target, out DUnit? unit) || !unit.Enemy || deadEnemies.Contains(target))
                return;
            var ua = UnitAttrs(target);
            if (ua.GetValueOrDefault(8007u) > 0)
                return;
            ua[1001] = Math.Max(0, ua[1001] - damage);
            foreach ((uint id, long delta) in deltas)
                ua[id] = ua.GetValueOrDefault(id) + delta;
            bool killed = ua[1001] == 0;
            packets.Add(Update(frame, Comp(11, UnitAttrsMessage(target, [1001, .. deltas.Select(d => d.Item1)]))));
            if (killed)
            {
                // the killing blow: probabilistic corpse loot box matching official Capture #11 (~40% normal, 60% elite, 100% boss/quest), then death announcement
                deadEnemies.Add(target);
                Kills++;
                if (Preset == 0 && Stage != 9002)
                {
                    heroKillsThisRun[activeHeroId] = heroKillsThisRun.GetValueOrDefault(activeHeroId) + 1;
                    if (Profile.WorldLevel >= 5 && Stage == 1002
                        && (unit.Cfg / 10000 == 80 || (RawTables.ById("EsEnemyConfigData").TryGetValue(unit.Cfg, out PbMsg? bossRow) && bossRow.U(3) == 3)))
                        sheepLizardKillsThisRun++;
                }
                if (ShouldSpawnCorpse(unit)) SpawnCorpse(unit, at is null ? (unit.X, unit.Y, unit.Z) : (at.I(4), at.I(5), at.I(6)), frame, packets);
                packets.Add(Update(frame, Comp(7, new PbW().Packed(1, [target]))));
                if (unit.Cfg / 10000 == 80 || (RawTables.ById("EsEnemyConfigData").TryGetValue(unit.Cfg, out PbMsg? ecRow) && ecRow.U(3) == 3))
                {
                    bossCount++;
                    packets.Add(Update(frame, Comp(25, new PbW().M(1, new PbW().V(1, 1).V(2, bossCount)))));
                }
                OnEnemyKilled(unit, skillId, frame, packets);
            }
        }

        /// <summary>Builds <c>Comp 33</c> from the player's real unlocked season talents (fallback to starter node 2030101 if none unlocked).</summary>
        private PbW BuildTalentsComp()
        {
            var inner = new PbW();
            var activeSeason = Profile.SeasonTalents.Where(p => p.Value > 0).OrderBy(p => p.Key).ToList();
            if (activeSeason.Count > 0)
            {
                foreach ((uint nodeId, uint lv) in activeSeason)
                    inner.M(1, new PbW().V(1, nodeId).V(2, lv));
            }
            else
            {
                inner.M(1, new PbW().V(1, 2030101).V(2, 1));
            }
            var w = new PbW().M(1, inner);
            if (Profile.GeneralTalents.Count > 0)
                w.Packed(2, Profile.GeneralTalents.Select(t => (ulong)t));
            return w;
        }

        /// <summary>
        /// The starting attributes of the player: the base of the hero plus the attribute group of every piece of equipment (<c>DarkovEquipAttributeGroup</c>)
        /// and all unlocked Season/General talent bonuses (<c>SeasonTalentNodeData</c>, <c>GeneralTalentData</c>), with the preset character's own values in tutorials.
        /// </summary>
        private Dictionary<uint, long> PlayerAttributes()
        {
            var set = DarkovLearned.PlayerAttrs.ToDictionary(a => a.Id, a => (long)a.Value);
            foreach (uint equipped in new uint[] { 3007, 3013, 3017, 3042 })
                set.Remove(equipped);
            set[6001] = 30000;
            set[2002] = 100;
            if (Preset != 0)
            {
                set[3001] = 25000;
                set[2002] = 100;
                set[2005] = 0;
                set[5055] = 1;
                PbMsg? preset = RawTables.ById("DarkovPresetCharacterData").GetValueOrDefault(Preset);
                set[1003] = preset is not null && preset.U(14) != 0 ? (long)preset.U(14) : 50000;
                set[1001] = preset is not null && preset.U(13) != 0 ? (long)preset.U(13) : 25000;
            }
            else
            {
                // Apply unlocked SeasonTalentNodeData f6==1 direct attribute bonuses (max HP 3001, max sanity 5002, sanity regen 2005, max weight 6001, etc.)
                if (Profile.SeasonTalents.Count > 0)
                {
                    foreach (PbMsg row in RawTables.Rows("SeasonTalentNodeData"))
                    {
                        if (row.U(6) != 1) continue;
                        uint nodeId = (uint)row.U(2);
                        uint lv = (uint)row.U(4);
                        if (!Profile.SeasonTalents.TryGetValue(nodeId, out uint activeLv) || activeLv != lv) continue;
                        foreach (string pair in row.Str(7).Split(',', StringSplitOptions.RemoveEmptyEntries))
                        {
                            string[] kv = pair.Split(':');
                            if (kv.Length == 2 && uint.TryParse(kv[0], out uint aid) && long.TryParse(kv[1], out long delta))
                                set[aid] = set.GetValueOrDefault(aid) + delta;
                        }
                    }
                }
                // Apply DarkovHeroGradeData player-level squad bonuses (e.g. Colphne 1009 Grade 4 -> 6001:+10000 LoadWeight,
                // Vepley 1015 Grade 4 -> 5001:+10000 UnitHeatMax, Groza 1017 Grade 4 -> 3001:+10000 MaxHp), matching WriteRoomHero(grade=6).
                var heroIds = roomHeroes.Select(h => h.HeroId).ToHashSet();
                foreach (PbMsg gr in RawTables.Rows("DarkovHeroGradeData"))
                {
                    uint hid = (uint)gr.U(2);
                    if (!heroIds.Contains(hid) || gr.U(3) > 6) continue;
                    string f4 = gr.Str(4);
                    if (string.IsNullOrEmpty(f4)) continue;
                    foreach (string pair in f4.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] kv = pair.Split(':');
                        if (kv.Length == 2 && uint.TryParse(kv[0], out uint aid) && long.TryParse(kv[1], out long delta)
                            && aid is 3001 or 5001 or 5002 or 5003 or 6001 or 5030)
                        {
                            set[aid] = set.GetValueOrDefault(aid) + delta;
                        }
                    }
                }

                // Apply unlocked GeneralTalentData bonuses (including duty-gated 101035 Vanguard +10% speed and 101044 Bulwark -20% equip weight)
                if (Profile.GeneralTalents.Count > 0)
                {
                    var gunTbl = RawTables.ById("GunData");
                    bool hasBulwark = roomHeroes.Any(h => gunTbl.TryGetValue(h.HeroId, out PbMsg? g) && g.U(13) == 1);
                    bool hasVanguard = roomHeroes.Any(h => gunTbl.TryGetValue(h.HeroId, out PbMsg? g) && g.U(13) == 2);
                    var genTbl = RawTables.ById("GeneralTalentData");
                    foreach (uint tid in Profile.GeneralTalents)
                    {
                        if (tid is 101006 or 101022)
                            set[6001u] = set.GetValueOrDefault(6001u) + 5000; // 强负重I/II: +5kg
                        if (tid == 101035 && hasVanguard)
                            set[5030u] = set.GetValueOrDefault(5030u) + 100;  // 尖兵移速提高 +10%
                        if (tid == 101044 && hasBulwark)
                            set[6011u] = set.GetValueOrDefault(6011u) - 200;  // 防卫装备重量降低 -20% (sent in Comp 6 so client UI matches!)
                        if (!genTbl.TryGetValue(tid, out PbMsg? row) || string.IsNullOrEmpty(row.Str(5))) continue;
                        foreach (string pair in row.Str(5).Split(',', StringSplitOptions.RemoveEmptyEntries))
                        {
                            string[] kv = pair.Split(':');
                            if (kv.Length == 2 && uint.TryParse(kv[0], out uint aid) && long.TryParse(kv[1], out long delta))
                                set[aid] = set.GetValueOrDefault(aid) + delta;
                        }
                    }
                }
                // Start raid with full HP & full sanity reflecting any talent max increases
                if (set.TryGetValue(3001u, out long maxHp) && maxHp > set.GetValueOrDefault(1001u))
                    set[1001u] = maxHp;
                if (set.TryGetValue(5002u, out long maxSan) && maxSan > set.GetValueOrDefault(5003u))
                    set[5003u] = maxSan;
                if (set.TryGetValue(5003u, out long capSan) && capSan > set.GetValueOrDefault(1003u))
                    set[1003u] = capSan;
            }

            equipAttrBonus.Clear();
            var groups = RawTables.ById("DarkovEquipAttributeGroupData");
            foreach (DItem? item in Profile.Equip)
            {
                if (item is null || !groups.TryGetValue(item.Cfg, out PbMsg? group))
                    continue;
                foreach (PbMsg pair in group.Msgs(4))
                {
                    uint aid = (uint)pair.U(1);
                    long val = pair.I(2);
                    equipAttrBonus[aid] = equipAttrBonus.GetValueOrDefault(aid) + val;
                    set[aid] = set.GetValueOrDefault(aid) + val;
                }
            }

            return set;
        }

        private void RefreshEquipAttributes(List<PbW> comps)
        {
            var nextBonus = new Dictionary<uint, long>();
            var groups = RawTables.ById("DarkovEquipAttributeGroupData");
            foreach (DItem? item in Profile.Equip)
            {
                if (item is null || !groups.TryGetValue(item.Cfg, out PbMsg? group))
                    continue;
                foreach (PbMsg pair in group.Msgs(4))
                {
                    uint aid = (uint)pair.U(1);
                    nextBonus[aid] = nextBonus.GetValueOrDefault(aid) + pair.I(2);
                }
            }

            var changed = new List<uint>();
            foreach (uint aid in equipAttrBonus.Keys.Union(nextBonus.Keys))
            {
                long delta = nextBonus.GetValueOrDefault(aid) - equipAttrBonus.GetValueOrDefault(aid);
                if (delta == 0)
                    continue;
                attrs[aid] = attrs.GetValueOrDefault(aid) + delta;
                changed.Add(aid);
            }

            equipAttrBonus.Clear();
            foreach (var kv in nextBonus)
                equipAttrBonus[kv.Key] = kv.Value;

            if (changed.Count > 0)
                comps.Add(Comp(6, Attrs(changed)));
        }

        private static List<(uint AttrId, long Delta)> BuffPlayerAttrEffects(uint buffId)
        {
            var list = new List<(uint, long)>();
            if (!RawTables.ById("DarkovBuffConfigData").TryGetValue(buffId, out PbMsg? bRow))
                return list;
            var attrTbl = RawTables.ById("DarkovAttrConfigData");
            foreach (ulong effId in bRow.Nums(12))
            {
                if (!attrTbl.TryGetValue(effId, out PbMsg? aRow)) continue;
                uint aid = (uint)aRow.U(2);
                long delta = aRow.I(3);
                if (aid == 0 || delta == 0 || aid == 5032 || aid >= 7000) continue;
                list.Add((aid, delta));
            }
            return list;
        }

        /// <summary>Reads all attribute modifiers (including 8000+ state flags such as 8007 invincible / 8023 no-HP-bar) referenced by <c>DarkovBuffConfigData.f12</c>.</summary>
        private static List<(uint AttrId, long Delta)> BuffAttrModifiers(uint buffId)
        {
            var list = new List<(uint, long)>();
            if (buffId == 0 || !RawTables.ById("DarkovBuffConfigData").TryGetValue(buffId, out PbMsg? bRow))
                return list;
            var attrTbl = RawTables.ById("DarkovAttrConfigData");
            foreach (ulong effId in bRow.Nums(12))
            {
                if (!attrTbl.TryGetValue(effId, out PbMsg? aRow)) continue;
                uint aid = (uint)aRow.U(2);
                long val = aRow.I(3);
                if (aid != 0 && val != 0)
                    list.Add((aid, val));
            }
            return list;
        }

        private static (long SpeedDelta, ulong WeightLevel) WeightBuffStats(uint buffId)
        {
            if (buffId == 0 || !RawTables.ById("DarkovBuffConfigData").TryGetValue(buffId, out PbMsg? bRow))
                return (0L, 0UL);
            long speed = 0;
            ulong wLvl = 0;
            var attrTbl = RawTables.ById("DarkovAttrConfigData");
            foreach (ulong effId in bRow.Nums(12))
            {
                if (!attrTbl.TryGetValue(effId, out PbMsg? aRow)) continue;
                uint aid = (uint)aRow.U(2);
                long val = aRow.I(3);
                if (aid == 5030) speed += val;
                else if (aid == 5032 && val > 0) wLvl = (ulong)val;
            }
            return (speed, wLvl);
        }

        private void ApplyPlayerBuffAttrs(uint buffId, uint frame, List<PbW> comps)
        {
            // Revert any prior active delta for this buffId first so refreshing a stim does not double-stack.
            RemovePlayerBuffAttrs(buffId, frame, comps);
            var effects = BuffPlayerAttrEffects(buffId);
            if (effects.Count == 0)
                return;
            activeBuffAttrDeltas[buffId] = effects;
            var changed = new List<uint>();
            bool weightRelevant = false;
            foreach ((uint aid, long delta) in effects)
            {
                attrs[aid] = attrs.GetValueOrDefault(aid) + delta;
                changed.Add(aid);
                if (aid is 6001 or 6010 or 6011 or 6012 or 6013)
                    weightRelevant = true;
            }
            comps.Add(Comp(6, Attrs(changed.Distinct())));
            if (weightRelevant)
                UpdateWeightState(frame, comps);
        }

        private void RemovePlayerBuffAttrs(uint buffId, uint frame, List<PbW> comps)
        {
            if (!activeBuffAttrDeltas.Remove(buffId, out var effects) || effects.Count == 0)
                return;
            var changed = new List<uint>();
            bool weightRelevant = false;
            foreach ((uint aid, long delta) in effects)
            {
                attrs[aid] = attrs.GetValueOrDefault(aid) - delta;
                changed.Add(aid);
                if (aid is 6001 or 6010 or 6011 or 6012 or 6013)
                    weightRelevant = true;
            }
            comps.Add(Comp(6, Attrs(changed.Distinct())));
            if (weightRelevant)
                UpdateWeightState(frame, comps);
        }

        private long ItemWeightGrams(uint cfg, uint count, IReadOnlyDictionary<ulong, PbMsg> items)
        {
            if (cfg == 0 || count == 0 || !items.TryGetValue(cfg, out PbMsg? r))
                return 0;
            long baseGrams = (long)r.U(7) * count;
            if (baseGrams <= 0)
                return 0;
            // Apply the exact same category weight boost ratios (6010..6013) that are synced to the client in Comp(6).
            long ratio = (cfg / 10000u) switch
            {
                307 => attrs.GetValueOrDefault(6010u), // BulletWeightBoostRatio
                305 => attrs.GetValueOrDefault(6011u), // EquipWeightBoostRatio
                313 => attrs.GetValueOrDefault(6013u), // RecoverWeightBoostRatio
                _ when cfg / 1000000u == 306 => attrs.GetValueOrDefault(6012u), // ModWeightBoostRatio
                _ => 0L,
            };
            return ratio == 0 ? baseGrams : baseGrams * Math.Max(0L, 1000L + ratio) / 1000L;
        }

        /// <summary>
        /// Computes carried weight in grams matching Official Capture #11 (<c>7011->11431</c> verified to 10g precision):
        /// Backpack + SafeBox + Equipped gear + Squad weapon magazines + Squad weapon attachments.
        /// </summary>
        private (long Total, long Bag, long Safe, long Equip, long Mag, long Att) CurrentWeightBreakdown()
        {
            var items = RawTables.ById("EsItemData");
            long bagG = 0, safeG = 0, eqG = 0, magG = 0, attG = 0;
            foreach (DItem? it in Profile.Bag)
                if (it is not null && it.Count > 0)
                    bagG += ItemWeightGrams(it.Cfg, it.Count, items);
            foreach (DItem? it in Profile.SafeBox)
                if (it is not null && it.Count > 0)
                    safeG += ItemWeightGrams(it.Cfg, it.Count, items);
            foreach (DItem? it in Profile.Equip)
                if (it is not null && it.Count > 0)
                    eqG += ItemWeightGrams(it.Cfg, it.Count, items);
            foreach (DHero h in roomHeroes)
            {
                if (h.Magazine is { Count: > 0 } mag)
                    magG += ItemWeightGrams(mag.Cfg, mag.Count, items);
                foreach (DItem? att in h.Attachments)
                    if (att is not null && att.Count > 0)
                        attG += ItemWeightGrams(att.Cfg, att.Count, items);
            }
            return (bagG + safeG + eqG + magG + attG, bagG, safeG, eqG, magG, attG);
        }

        /// <summary>
        /// Evaluates <c>DarkovHeroWeightData</c> thresholds (70% Heavy, 100% Overload) against carried weight / <c>attrs[6001]</c>,
        /// honoring <c>举重若轻</c> (2011001 -> 100005/100006, which reduce speed penalty and keep <c>5032 WeightLevel = 0</c>)
        /// and <c>百吨王</c> (2030801 -> bonus DR buffs 100007/100008).
        /// Invariant (verified in Capture #11 <c>7011->11431</c>): <c>attrs[5030]</c> is updated ADDITIVELY by delta so season
        /// talent speed bonuses (+100..+250), speed stims (+150), and skill buffs are never overwritten.
        /// </summary>
        private void UpdateWeightState(uint frame, List<PbW> comps, bool isInitial = false)
        {
            var (totalGrams, bagG, safeG, eqG, magG, attG) = CurrentWeightBreakdown();
            long maxWeight = Math.Max(1L, attrs.GetValueOrDefault(6001u, 30000L));
            int tier = totalGrams >= maxWeight ? 2 : totalGrams * 100 >= maxWeight * 70 ? 1 : 0;
            bool hasLightWeightTalent = Preset == 0 && Profile.SeasonTalents.GetValueOrDefault(2011001u) > 0;
            bool hasHeavyTankTalent = Preset == 0 && Profile.SeasonTalents.GetValueOrDefault(2030801u) > 0;

            uint desiredBuff = tier == 2 ? (hasLightWeightTalent ? 100006u : 100004u)
                : tier == 1 ? (hasLightWeightTalent ? 100005u : 100003u)
                : 0u;
            uint desiredBonus = hasHeavyTankTalent ? (tier == 2 ? 100008u : tier == 1 ? 100007u : 0u) : 0u;
            if (desiredBuff == activeWeightBuff && desiredBonus == activeWeightBonusBuff)
                return;

            var (desiredSpeed, desiredLevel) = WeightBuffStats(desiredBuff);

            var removed = new List<ulong>();
            if (!isInitial && activeWeightBuff != 0 && activeWeightBuff != desiredBuff)
                removed.Add(activeWeightBuff);
            if (!isInitial && activeWeightBonusBuff != 0 && activeWeightBonusBuff != desiredBonus)
                removed.Add(activeWeightBonusBuff);
            if (removed.Count > 0)
                comps.Add(Comp(18, new PbW().Packed(1, removed)));

            // Apply speed delta additively onto attrs[5030] instead of overwriting base talent/stim speed!
            long speedDelta = desiredSpeed - activeWeightSpeedDelta;
            if (speedDelta != 0)
            {
                attrs[5030u] = attrs.GetValueOrDefault(5030u) + speedDelta;
                activeWeightSpeedDelta = desiredSpeed;
                if (!isInitial)
                    comps.Add(Comp(6, Attrs([5030u])));
            }

            // Apply 100007/100008 (百吨王 DR 4002) delta additively too.
            if (desiredBonus != activeWeightBonusBuff)
            {
                long prevDr = activeWeightBonusBuff == 100008u ? -200L : activeWeightBonusBuff == 100007u ? -100L : 0L;
                long nextDr = desiredBonus == 100008u ? -200L : desiredBonus == 100007u ? -100L : 0L;
                if (nextDr != prevDr)
                {
                    attrs[4002u] = attrs.GetValueOrDefault(4002u) + (nextDr - prevDr);
                    if (!isInitial)
                        comps.Add(Comp(6, Attrs([4002u])));
                }
            }

            if (desiredLevel != activeWeightLevel)
            {
                activeWeightLevel = desiredLevel;
                if (!isInitial)
                {
                    foreach (DHero h in roomHeroes)
                    {
                        var e12 = new PbW().V(1, 5032);
                        if (desiredLevel != 0)
                            e12.V(2, desiredLevel);
                        comps.Add(Comp(12, new PbW().V(1, h.HeroId).M(2, e12)));
                    }
                }
            }

            if (!isInitial && desiredBuff != 0 && desiredBuff != activeWeightBuff)
            {
                var entry = new PbW().V(1, desiredBuff).V(2, 1)
                    .M(3, new PbW().V(2, ulong.MaxValue).V(4, frame)).V(5, 1001);
                comps.Add(Comp(17, new PbW().M(13, entry)));
            }
            if (!isInitial && desiredBonus != 0 && desiredBonus != activeWeightBonusBuff)
            {
                var entry = new PbW().V(1, desiredBonus).V(2, 1)
                    .M(3, new PbW().V(2, ulong.MaxValue).V(4, frame)).V(5, 1001);
                comps.Add(Comp(17, new PbW().M(13, entry)));
            }

            activeWeightBuff = desiredBuff;
            activeWeightBonusBuff = desiredBonus;

            if (ProtocolDebug.IsModuleEnabled("Darkov"))
            {
                Log.Information("Darkov Weight: room={Room} total={Total}g (bag={Bag} safe={Safe} eq={Eq} mag={Mag} att={Att}) / max={Max}g ({Pct}%) -> tier={Tier} buff={Buff} 5030={Speed} 5032={WLvl}",
                    RoomId, totalGrams, bagG, safeG, eqG, magG, attG, maxWeight, totalGrams * 100 / maxWeight, tier, desiredBuff, attrs.GetValueOrDefault(5030u), activeWeightLevel);
            }
        }

        /// <summary>
        /// The states the player starts with: those the stage level lists (<c>EsStageLevel</c> column 15), the preset character's (<c>DarkovPresetCharacter</c> column 18),
        /// the hero's grade passive, and unlocked <c>SeasonTalentNodeData</c> passive buffs (<c>f6 == 2</c>).
        /// </summary>
        private IEnumerable<uint> StartingBuffs()
        {
            var buffs = new List<uint>();
            PbMsg? level = RawTables.Rows("EsStageLevelData").FirstOrDefault(r => r.U(2) == Stage && r.U(3) == World.Variant);
            if (level is not null)
                buffs.AddRange(level.Nums(15).Select(n => (uint)n));
            if (RawTables.ById("DarkovPresetCharacterData").GetValueOrDefault(Preset) is { } preset)
                buffs.AddRange(preset.Nums(18).Select(n => (uint)n));
            foreach (DHero h in roomHeroes)
            {
                uint passive = 310002101u + (h.HeroId % 1000u) * 10000u;
                if (!buffs.Contains(passive))
                    buffs.Add(passive);
            }
            if (Preset == 0 && Profile.SeasonTalents.Count > 0)
            {
                foreach (PbMsg row in RawTables.Rows("SeasonTalentNodeData"))
                {
                    if (row.U(6) != 2) continue;
                    uint nodeId = (uint)row.U(2);
                    uint lv = (uint)row.U(4);
                    if (!Profile.SeasonTalents.TryGetValue(nodeId, out uint activeLv) || activeLv != lv) continue;
                    if (uint.TryParse(row.Str(7), out uint buffId) && buffId != 0 && !buffs.Contains(buffId))
                        buffs.Add(buffId);
                }
            }
            return buffs;
        }

        private static readonly Dictionary<uint, Dictionary<uint, long>> PrologueEnemyOverrides = new()
        {
            [110001] = new()
            {
                [1001] = 400, [3001] = 400, [3004] = 150, [3008] = 850, [3011] = 50, [3013] = 0, [3016] = 0, [3042] = 0,
            },
            [110002] = new()
            {
                [1001] = 400, [3001] = 400, [3004] = 150, [3008] = 850, [3011] = 50, [3013] = 0, [3016] = 0, [3042] = 0,
                [7001] = 1, [7002] = 5, [7003] = 30, [7004] = 4, [7005] = 2000, [7007] = 60, [7008] = 10000, [7009] = 10000,
                [7011] = 1000, [7014] = 1000, [7015] = 300, [7016] = 300, [7018] = 1000, [7024] = 100, [7025] = 50,
                [7026] = 500, [7027] = 1500, [7028] = 4000, [7029] = 4500, [7031] = 8, [7032] = 150, [7034] = 6, [7062] = 3,
            },
            [611100] = new()
            {
                [1001] = 200, [3001] = 200, [3004] = 300, [3008] = 4000, [3011] = 50, [3013] = 0, [3016] = 0, [3042] = 0,
                [7001] = 0, [7002] = 1, [7003] = 36, [7004] = 4, [7005] = 3500, [7007] = 60, [7008] = 20000, [7009] = 20000,
                [7011] = 1200, [7014] = 0, [7015] = 0, [7016] = 0, [7018] = 0, [7024] = 0, [7025] = 0, [7026] = 500,
                [7027] = 800, [7028] = 15000, [7029] = 5000, [7031] = 15, [7032] = 250, [7034] = 3, [7062] = 3,
            },
        };

        private bool IsQuest1220BossUnlocked() =>
            Profile.Quests.TryGetValue(1220, out DQuest? q1220)
            && (q1220.Claimed || q1220.Steps.GetValueOrDefault(122004u) > 0);

        /// <summary>
        /// Stage 1001 Nest Heart Fortress Boss 616909 (depot 10010239) carries passive skill 616917 -> buff 361691701
        /// (8007 invincible, 8008 no-collision, 8010 untargetable, 8012 no-attack, 8023 no-HP-bar, 8024 dormant)
        /// until Quest 1220 (2-20 破局) step 122004 unlocks the core gate and EsTargetEffectData[1220013] removes the buff.
        /// </summary>
        private bool IsDormantStoryBoss(DUnit unit) =>
            Preset == 0 && unit.Enemy && unit.Cfg == 616909 && unit.Depot == 10010239 && !IsQuest1220BossUnlocked();

        /// <summary>The attributes of an enemy, created from the typical set of its configuration (or same-family/archetype fallback so AI/stamina/weapon attrs are never missing) plus its level table row.</summary>
        private Dictionary<uint, long> UnitAttrs(uint id)
        {
            if (unitAttrs.TryGetValue(id, out var existing))
                return existing;
            var set = new Dictionary<uint, long> { [1001] = 1500, [1015] = 0, [1023] = 1000 };
            DUnit unit = units[id];
            PbMsg? ecRow = RawTables.ById("EsEnemyConfigData").GetValueOrDefault(unit.Cfg);
            ulong levelRefCfg = ecRow is not null && ecRow.U(35) != 0 ? ecRow.U(35) : unit.Cfg;
            (uint Id, ulong Value)[]? template = null;
            if (!DarkovLearned.EnemyAttrs.TryGetValue(unit.Cfg, out template))
            {
                uint family = unit.Cfg / 100;
                template = DarkovLearned.EnemyAttrs.FirstOrDefault(kv => kv.Key / 100 == family).Value;
                if (template is null)
                {
                    bool hasGun = ecRow is not null && ecRow.U(24) != 0;
                    DarkovLearned.EnemyAttrs.TryGetValue(hasGun ? 611001u : 621301u, out template);
                }
            }
            if (template is not null)
            {
                foreach ((uint attr, ulong value) in template)
                    set[attr] = (long)value;
            }
            else if (DarkovLearned.EnemyHp.TryGetValue(unit.Cfg, out uint hp))
                set[1001] = hp;

            // Base enemy stats from EsEnemyLevelGroupConfigData (honoring EsEnemyConfigData.f35 level-group indirection
            // used by 105 variant enemies/bosses such as 616909/616902/616903/616943 -> 616901) or DarkovEnemyAttributeGroupData.
            var groups = RawTables.ById("DarkovEnemyAttributeGroupData");
            var levelGroups = RawTables.ById("EsEnemyLevelGroupConfigData");
            ulong attrGroupId = 0;
            if (levelGroups.TryGetValue((ulong)unit.Cfg * 1000 + unit.Level, out PbMsg? lvRow) && lvRow.U(5) != 0)
                attrGroupId = lvRow.U(5);
            else if (levelGroups.TryGetValue((ulong)unit.Cfg * 1000 + 1, out PbMsg? lvRow1) && lvRow1.U(5) != 0 && unit.Cfg / 100 == 8000)
                attrGroupId = lvRow1.U(5);
            else if (levelRefCfg != unit.Cfg && levelGroups.TryGetValue(levelRefCfg * 1000 + unit.Level, out PbMsg? lvRefRow) && lvRefRow.U(5) != 0)
                attrGroupId = lvRefRow.U(5);

            if (attrGroupId != 0 && groups.TryGetValue(attrGroupId, out PbMsg? explicitGrp))
            {
                foreach (PbMsg pair in explicitGrp.Msgs(3))
                {
                    uint aid = (uint)pair.U(1);
                    if (aid is 3010 or 3012) continue;
                    set[aid] = pair.I(2);
                }
                if (explicitGrp.Msgs(3).Any(pair => pair.U(1) == 3001))
                    set[1001] = set[3001];
            }
            else
            {
                foreach (ulong baseCfg in levelRefCfg != unit.Cfg ? new ulong[] { unit.Cfg, levelRefCfg } : new ulong[] { unit.Cfg })
                {
                    bool matched = false;
                    for (uint level = unit.Level; level >= 1; level--)
                    {
                        if (!groups.TryGetValue(baseCfg * 1000 + level, out PbMsg? group))
                            continue;
                        foreach (PbMsg pair in group.Msgs(3))
                        {
                            uint aid = (uint)pair.U(1);
                            if (aid is 3010 or 3012) continue;
                            set[aid] = pair.I(2);
                        }
                        if (group.Msgs(3).Any(pair => pair.U(1) == 3001))
                            set[1001] = set[3001];
                        matched = true;
                        break;
                    }
                    if (matched)
                        break;
                }
            }

            // Verified in Capture #11 (Depth 1, Depth 2, and Shooting Range 9002):
            // Enemy BodyArmorLevel (3013), ArmorDurability (3042), DamageReduction (3016), and BulletPen (3010) come directly from
            // Field6's ArmorConfigId -> DarkovEnemyArmorConfigData -> DarkovEnemyAttributeGroupData and BulletConfigId -> DarkovEnemyBulletConfigData!
            if (unit.Field6 != 0 && !PrologueEnemyOverrides.ContainsKey(unit.Cfg))
            {
                uint armorCfgId = (uint)((unit.Field6 >> 8) & 0xFF);
                if (armorCfgId != 0 && RawTables.ById("DarkovEnemyArmorConfigData").TryGetValue(armorCfgId, out PbMsg? armorRow)
                    && groups.TryGetValue(armorRow.U(2), out PbMsg? armorGrp))
                {
                    foreach (PbMsg pair in armorGrp.Msgs(3))
                        set[(uint)pair.U(1)] = pair.I(2);
                }
                uint bulletCfgId = (uint)(unit.Field6 & 0xFF);
                if (bulletCfgId != 0 && RawTables.ById("DarkovEnemyBulletConfigData").TryGetValue(bulletCfgId, out PbMsg? bulletRow)
                    && groups.TryGetValue(bulletRow.U(2), out PbMsg? bulletGrp))
                {
                    foreach (PbMsg pair in bulletGrp.Msgs(3))
                        set[(uint)pair.U(1)] = pair.I(2);
                }
            }

            if (IsDormantStoryBoss(unit))
            {
                foreach ((uint aid, long val) in BuffAttrModifiers(361691701))
                    set[aid] = set.GetValueOrDefault(aid) + val;
            }

            if (PrologueEnemyOverrides.TryGetValue(unit.Cfg, out var ov))
            {
                foreach ((uint k, long v) in ov)
                    set[k] = v;
            }

            else if (balance != null && unit.Enemy && set.TryGetValue(3001, out long hp) && hp > 0)
            {
                long scaled = balance.EnemyHealth(hp, CombatRank(unit));
                set[3001] = scaled;
                set[1001] = (long)Math.Ceiling((decimal)set[1001] * scaled / hp);
            }

            return unitAttrs[id] = set;
        }

        private PbW UnitAttrsMessage(uint id, IEnumerable<uint>? only = null)
        {
            var set = UnitAttrs(id);
            var w = new PbW().V(1, id);
            foreach (uint attr in (only ?? set.Keys.OrderBy(k => k)).Distinct())
            {
                long value = set.GetValueOrDefault(attr);
                var a = new PbW().V(1, attr);
                if (value != 0)
                    a.S(2, value);
                w.M(3, a);
            }

            return w;
        }

        /// <summary>
        /// Determines whether a killed enemy spawns a lootable corpse box (<c>Cfg=1001, V1=1006</c>).
        /// Official Capture #11 measured 27/68 = 39.7% on normal mobs (27/70 = 38.6% overall, NOT 100%):
        /// quest-guaranteed drop targets and Bosses always drop a box, Elites drop at 60%, and Normal mobs drop at 40%.
        /// Tutorials and Shooting Range (9002) never spawn enemy corpses.
        /// </summary>
        private bool ShouldSpawnCorpse(DUnit enemy)
        {
            if (Preset != 0 || Stage == 9002)
                return false;
            if (guaranteedDrops.ContainsKey(enemy.Depot))
                return true;
            uint rank = CombatRank(enemy);
            if (rank >= 3)
                return true;
            double chance = rank == 2 ? 0.60 : 0.40;
            return rng.NextDouble() < chance;
        }

        /// <summary>
        /// Estimates local danger level at <paramref name="pos"/> from nearby enemy spawns within 25m so containers
        /// in harder sub-zones scale modestly above outer edges without letting a single outlier boss/event mob
        /// inflate roadside crates across half the map.
        /// </summary>
        private uint LocalDangerLevel((long X, long Y, long Z) pos)
        {
            if (Stage is >= 1201 and <= 1210)
                return 30u;
            uint wl = Math.Clamp(Profile.WorldLevel, 1u, 6u);
            uint wlMin = (wl - 1u) * 5u + 1u;
            uint wlMax = wl * 5u;
            uint wlMid = wlMin + 2u;

            long nearSum = 0;
            int nearCount = 0;
            long bestDistSq = long.MaxValue;
            uint fallbackClosest = wlMid;
            const long nearRadiusSq = 2500L * 2500L; // ~25m radius
            foreach (DUnit u in World.Units)
            {
                if (!u.Enemy || u.Level == 0) continue;
                // Exclude dynamic/outlier high-level mobs (e.g. Lv.15 storm wave spawns on Depth 1/2)
                if (u.Level > wlMax + 2u) continue;
                long dx = u.X - pos.X, dz = u.Z - pos.Z;
                long d2 = dx * dx + dz * dz;
                if (d2 <= nearRadiusSq)
                {
                    nearSum += u.Level;
                    nearCount++;
                }
                if (d2 < bestDistSq)
                {
                    bestDistSq = d2;
                    fallbackClosest = u.Level;
                }
            }
            if (nearCount > 0)
                return Math.Clamp((uint)Math.Round((double)nearSum / nearCount), wlMin, wlMax);
            return Math.Clamp(fallbackClosest, wlMin, wlMax);
        }

        /// <summary>A killed enemy leaves a container with tiered loot scaled by enemy level, enemy rank (Normal/Elite/Boss), stage, and WorldLevel (plus quest-guaranteed drops).</summary>
        private void SpawnCorpse(DUnit enemy, (long X, long Y, long Z) at, uint frame, List<(ushort, byte[])> packets)
        {
            uint enemyRank = CombatRank(enemy);
            uint wl = Math.Clamp(Profile.WorldLevel, 1u, 6u);
            var loot = DarkovLoot.Roll(rng, Profile, Stage, DarkovLoot.EnemyPlan(enemy.Cfg), 2 + rng.Next(3),
                corpse: true, worldLevel: wl, dangerLevel: enemy.Level, enemyRank: enemyRank);
            if (guaranteedDrops.TryGetValue(enemy.Depot, out var extras))
            {
                foreach ((uint cfg, uint count) in extras)
                    loot.Insert(0, new DItem { Uid = Profile.NewUid(), Cfg = cfg, Count = count });
            }
            // Official EsIobjDepotV1Data mapping (verified Capture #13 + Mobile #14):
            //   Normal (kind 401): Cfg=1001, V1=1001 + wl*5 (WL1=1006, WL2=1011, ..., WL6=1031)
            //   Elite  (kind 404): Cfg=1004, V1=1004 + wl*5 (WL1=1009, WL2=1014, ..., WL6=1034)
            //   Boss   (kind 405): Cfg=1005, V1=1005 + wl*5 (WL1=1010, WL2=1015, ..., WL6=1035)
            uint corpseCfg = enemyRank >= 3u ? 1005u : enemyRank == 2u ? 1004u : 1001u;
            ulong corpseV1 = corpseCfg + wl * 5u;
            var corpse = new DUnit
            {
                Id = World.NextId++, Cfg = corpseCfg, X = at.X, Y = at.Y, Z = at.Z, State = 103, V1 = corpseV1, Dynamic = true, Frame = frame,
                Container = loot,
            };
            units[corpse.Id] = corpse;
            packets.Add(Update(frame, Comp(9, new PbW().M(1, corpse.WriteIobj()))));
        }

        /// <summary>The client changes the state of an object it interacts with (opens a container, unlocks a key door, teleports, rides an elevator, hooks, starts a puzzle/airdrop...) or leaves through an exit.</summary>
        private void StateRequest(PbMsg request, uint frame, List<(ushort, byte[])> packets)
        {
            uint id = (uint)request.U(1);
            if (!units.TryGetValue(id, out DUnit? unit) || unit.Enemy)
                return;
            if (!request.Has(3))
            {
                if (DarkovStages.IsExit(unit) || unit.Kind is 344 or 415)
                {
                    OnIobjInteract(unit, frame, packets);
                    Finish(true, frame, packets, unit);
                }
                else if (request.U(5) == 203 || unit.Kind == 302)
                {
                    // Teleport / migration point (kind 302, state 203): destination coordinates live in EsIobjDepotV1Data.f8 ("x,y,z")
                    EmitTeleport(RawTables.Numbers(unit.Param), 1, frame, packets);
                }
                else if (unit.Kind is 307 or 392 || request.U(5) is 238 or 288)
                {
                    // Hook anchor (kind 307/392): destination in EsIobjDepotV1Data.f8 ("x,y,z") -> TeleportHook (6)
                    EmitTeleport(RawTables.Numbers(unit.Param), 6, frame, packets);
                }
                else if (unit.Kind == 322 || request.U(5) == 226)
                {
                    // Up/down elevator (kind 322): "x1,y1,z1;x2,y2,z2" -> move to the floor further from current playerPos
                    string[] floors = unit.Param.Split(';', StringSplitOptions.RemoveEmptyEntries);
                    if (floors.Length >= 2)
                    {
                        long[] f0 = RawTables.Numbers(floors[0]), f1 = RawTables.Numbers(floors[1]);
                        if (f0.Length >= 3 && f1.Length >= 3)
                        {
                            long d0 = Math.Abs(playerPos.Y - f0[1]), d1 = Math.Abs(playerPos.Y - f1[1]);
                            EmitTeleport(d0 <= d1 ? f1 : f0, 4, frame, packets);
                        }
                    }
                }
                else if (unit.Kind is 323 or 376 || request.U(5) == 228)
                {
                    // Teleport elevator (kind 323/376): "p0;yaw0;p1;p2;destX,destY,destZ;destYaw"
                    string[] parts = unit.Param.Split(';');
                    if (parts.Length >= 5)
                        EmitTeleport(RawTables.Numbers(parts[4]), 5, frame, packets);
                }
                else if (unit.Kind == 601 || request.U(5) == 701)
                {
                    // Elevator caller (kind 601): "elevatorCfg;floorIdx;targetState"
                    string[] parts = unit.Param.Split(';');
                    if (parts.Length >= 3 && uint.TryParse(parts[0], out uint elevCfg) && uint.TryParse(parts[2], out uint targetState)
                        && units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == elevCfg) is { } elev)
                    {
                        uint prevElev = elev.State;
                        elev.State = targetState;
                        packets.Add(Update(frame, Comp(22, IobjStateChange(elev.Id, prevElev, targetState))));
                    }
                }
                else if (DarkovTables.IsOpenLootState((uint)request.U(5)) && unit.Container is not null)
                    // the player re-opens or leaves any opened container (102, 109, 128, 246...): report it as it stands
                    packets.Add(Update(frame, Comp(9, new PbW().M(1, unit.WriteIobj()))));
                return;
            }

            uint next = (uint)request.U(3);
            uint prev = unit.State;
            var comps = new List<PbW>();

            // Table-driven item-consuming interactions (all 23 states where EsIobjInteractData.f5 contains condition 1: bridges, key doors, repairs, boss activators, paid exits...)
            if (DarkovTables.ConsumesItem(prev) && next != prev)
            {
                ConsumeInteractionCost(unit, comps);
                UpdateWeightState(frame, comps);
            }

            // Table-driven container loot roll (all 15 open-loot states: ordinary boxes 103->102, secret stashes 密藏箱 105->108->109, password stashes 104->108, tier-III boxes 106->108, airdrops 107->108, special boxes 126->127, scavenge 243->246...)
            bool isLootOpen = DarkovTables.IsOpenLootTransition(prev, next);
            bool hasLootSource = unit.DropPlan != 0 || guaranteedIobjItems.ContainsKey(unit.Cfg) || DarkovTables.IsContainerKind(unit.Kind);
            if (unit.Container is null && isLootOpen && hasLootSource)
            {
                uint planId = unit.DropPlan != 0 ? unit.DropPlan : 10001u;
                int rolls = unit.DropPlan != 0 ? (int)Math.Max(1, Math.Min(unit.Rolls, 5)) : 3;
                uint localDanger = LocalDangerLevel((unit.X, unit.Y, unit.Z));
                var rolled = DarkovLoot.Roll(rng, Profile, Stage, planId, rolls, v1: unit.V1, kind: unit.Kind,
                    worldLevel: Math.Max(1u, Profile.WorldLevel), dangerLevel: localDanger, entryCalibers: entryCalibers);
                if (guaranteedIobjItems.TryGetValue(unit.Cfg, out var qItems))
                {
                    for (int qi = qItems.Count - 1; qi >= 0; qi--)
                        if (!rolled.Any(it => it is not null && it.Cfg == qItems[qi].Cfg))
                            rolled.Insert(0, new DItem { Uid = Profile.NewUid(), Cfg = qItems[qi].Cfg, Count = qItems[qi].Count });
                }
                unit.Container = rolled;
                if (openedContainers.Add(unit.Id))
                    containersOpened++;
                packets.Add(Update(frame, Comp(9, new PbW().M(1, unit.WriteIobj()))));
                if (DarkovTables.IsSupplyExplorationKind(unit.Kind) && openedSupplyUnits.Add(unit.Id))
                {
                    supplyCount++;
                    comps.Add(Comp(25, new PbW().M(1, new PbW().V(1, 1).V(2, supplyCount))));
                }
            }
            else if (isLootOpen && unit.Container is not null)
            {
                // Re-send container contents on pre-populated quest boxes and animation-end transitions (e.g. 108 -> 109)
                unit.Dynamic = false;
                packets.Add(Update(frame, Comp(9, new PbW().M(1, unit.WriteIobj()))));
            }

            unit.State = next;
            comps.Insert(0, Comp(22, IobjStateChange(id, prev, next)));

            // Record permanent cross-raid map state changes (repaired bridges 208->209, repairs 295->220, permanent shortcut/key doors f6=9 -> 298/308/315, famous-gun box 120, green balls 614)
            if (Preset == 0 && DarkovTables.IsPersistentWorldObject(unit.Kind, prev, next))
            {
                uint settled = DarkovTables.SettledStateOf(next);
                persistentIobjStates[unit.Cfg] = settled;
                if (ProtocolDebug.IsModuleEnabled("Darkov"))
                    Log.Information("Darkov: recorded persistent world state stage={Stage} cfg={Cfg} kind={Kind} {Prev}->{Next} (settled={Settled})",
                        Stage, unit.Cfg, unit.Kind, prev, next, settled);
            }

            // Hook / elevator state-based transitions (EsIobjInteractData: kind 322 uses 226<->702; kind 323/376 uses 228->228; kind 601 calls elevator to targetState)
            if (unit.Kind is 307 or 392 && next != prev)
                EmitTeleport(RawTables.Numbers(unit.Param), 6, frame, packets);
            else if (unit.Kind == 322 && next != prev)
            {
                string[] floors = unit.Param.Split(';', StringSplitOptions.RemoveEmptyEntries);
                if (floors.Length >= 2)
                {
                    long[] f0 = RawTables.Numbers(floors[0]), f1 = RawTables.Numbers(floors[1]);
                    if (f0.Length >= 3 && f1.Length >= 3)
                    {
                        long[] dest = next == 702 ? f1 : next == 226 ? f0 : (Math.Abs(playerPos.Y - f0[1]) <= Math.Abs(playerPos.Y - f1[1]) ? f1 : f0);
                        EmitTeleport(dest, 4, frame, packets);
                    }
                }
            }
            else if (unit.Kind is 323 or 376)
            {
                string[] parts = unit.Param.Split(';');
                if (parts.Length >= 5)
                    EmitTeleport(RawTables.Numbers(parts[4]), 5, frame, packets);
            }
            else if (unit.Kind == 601 && next != prev)
            {
                string[] parts = unit.Param.Split(';');
                if (parts.Length >= 3 && uint.TryParse(parts[0], out uint elevCfg) && uint.TryParse(parts[2], out uint targetState)
                    && units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == elevCfg) is { } elev)
                {
                    uint prevElev = elev.State;
                    elev.State = targetState;
                    comps.Add(Comp(22, IobjStateChange(elev.Id, prevElev, targetState)));
                }
            }

            // Timed shooting challenge trigger (kind 308, 206 -> 221): start POI challenge (Comp 43)
            if (prev == 206 && next == 221)
            {
                if (World.Puzzles.FirstOrDefault(p => p.TriggerCfg == unit.Cfg) is { } puzzle)
                {
                    poiStartFrame[puzzle.PoiV1] = frame;
                    comps.Add(Comp(43, new PbW().V(1, puzzle.PoiV1).V(2, 0).V(4, frame)));
                }
            }
            // Green ball collected (613 -> 614, or kind 507 reveal 615 -> 605): one-time per stage, exploration counter 9 + 50 exploration currency (3041006)
            else if ((next == 614 || (unit.Kind == 507 && prev == 615 && next == 605)) && collectedIobjs.Add(unit.Cfg))
            {
                greenBallCount++;
                Profile.Ammo[3041006u] = Profile.Ammo.GetValueOrDefault(3041006u) + 50;
                comps.Add(Comp(25, new PbW().M(1, new PbW().V(1, 9).V(2, greenBallCount))));
                comps.Add(Comp(3, new PbW().M(3, new PbW().V(1, 3041006).V(2, Profile.Ammo[3041006u]))));
                comps.Add(Comp(34, new PbW().V(1, 1).V(2, unit.Id).M(3, new PbW().V(1, 3041006).V(2, 50))));
            }
            // Stronghold marker completed (426 -> 427): exploration counter 4
            else if (next == 427)
            {
                strongholdCount++;
                comps.Add(Comp(25, new PbW().M(1, new PbW().V(1, 4).V(2, strongholdCount))));
            }

            packets.Add(Update(frame, comps.ToArray()));

            // POI template 1002 (ordered pedal/rune puzzles, verified Mobile #15 L4739..4866):
            // Client steps on pedals sending 411 -> 423 (NOT 422!). Order must follow pedal.TriggerCfgs[0..N-1].
            // - Wrong order: reset all active pedals 423 -> 412 (client animates 412 -> 411 via EsIobjInteractData[412].f22).
            // - Correct full sequence: transition all pedals 423 -> 422 (TriggerState), rewards (e.g. trap 417->418, trapped greenball 606->602),
            //   and complete POI with explorationEnum=6 (Puzzle/谜题) + 100 bottle caps (3041006).
            if (next == 423)
            {
                foreach (DPoiPedal pedal in World.Pedals)
                {
                    if (completedPois.Contains(pedal.PoiV1) || !pedal.TriggerCfgs.Contains(unit.Cfg))
                        continue;
                    if (!pedalProgress.TryGetValue(pedal.PoiV1, out var seq))
                        pedalProgress[pedal.PoiV1] = seq = [];
                    if (seq.Contains(unit.Cfg))
                        break;

                    uint expectedCfg = seq.Count < pedal.TriggerCfgs.Count ? pedal.TriggerCfgs[seq.Count] : 0u;
                    if (unit.Cfg == expectedCfg)
                    {
                        seq.Add(unit.Cfg);
                        if (seq.Count == pedal.TriggerCfgs.Count)
                        {
                            pedalProgress.Remove(pedal.PoiV1);
                            var extra = new List<PbW>();
                            foreach (uint trigCfg in pedal.TriggerCfgs)
                            {
                                if (units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == trigCfg) is { } pu)
                                {
                                    uint oldSt = pu.State;
                                    pu.State = pedal.TriggerState;
                                    extra.Add(Comp(22, IobjStateChange(pu.Id, oldSt, pedal.TriggerState)));
                                    if (Preset == 0)
                                        persistentIobjStates[pu.Cfg] = pedal.TriggerState;
                                }
                            }
                            for (int i = 0; i < pedal.RewardCfgs.Count; i++)
                            {
                                uint rewCfg = pedal.RewardCfgs[i];
                                uint rewState = i < pedal.RewardStates.Count ? pedal.RewardStates[i] : pedal.RewardStates.LastOrDefault(602u);
                                if (units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == rewCfg) is { } ro)
                                {
                                    uint oldSt = ro.State;
                                    ro.State = rewState;
                                    extra.Add(Comp(22, IobjStateChange(ro.Id, oldSt, rewState)));
                                    if (Preset == 0)
                                        persistentIobjStates[ro.Cfg] = DarkovTables.SettledStateOf(rewState);
                                }
                            }
                            CompletePoi(pedal.PoiV1, pedal.PoiId, 100, frame, packets, extra, explorationEnum: 6);
                        }
                    }
                    else
                    {
                        // Wrong pedal stepped: reset all currently-lit pedals of this puzzle (423 -> 412 -> client animates to 411)
                        var resetComps = new List<PbW>();
                        foreach (uint trigCfg in pedal.TriggerCfgs)
                        {
                            if (units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == trigCfg) is { } pu && pu.State == 423)
                            {
                                pu.State = 412;
                                resetComps.Add(Comp(22, IobjStateChange(pu.Id, 423, 412)));
                            }
                        }
                        pedalProgress.Remove(pedal.PoiV1);
                        if (resetComps.Count > 0)
                            packets.Add(Update(frame, resetComps.ToArray()));
                    }
                    break;
                }
            }

            // POI templates 1006 (Airdrop Defense) and 2001/2002/2003/2004 (Guard/Occupy): trigger starts wave 0
            foreach (DPoiWaveEvent ev in World.WaveEvents)
            {
                if (ev.TriggerCfg == 0 || ev.TriggerCfg != unit.Cfg || completedPois.Contains(ev.PoiV1) || activeWaveEvents.ContainsKey(ev.PoiV1))
                    continue;
                StartWavePoi(ev, frame, packets);
            }

            OnIobjInteract(unit, frame, packets);
        }

        private void EmitTeleport(long[] dest, uint teleportType, uint frame, List<(ushort, byte[])> packets)
        {
            if (dest.Length < 3)
                return;
            playerPos = (dest[0], dest[1], dest[2]);
            teleportCount++;
            packets.Add(Update(frame,
                Comp(46, new PbW().M(1, new PbW().S(4, dest[0]).S(5, dest[1]).S(6, dest[2])).V(2, teleportType)),
                Comp(25, new PbW().M(1, new PbW().V(1, 2).V(2, teleportCount)))));
        }

        /// <summary>Encodes wave progress <c>Comp 43.f6</c> (verified Mobile #16 L19377..22532): <c>{1: poiV1, 4: startFr, 6: {1: waveNo, 2?: aliveCount}}</c>.</summary>
        private PbW WaveProgressComp(ulong poiV1, int waveIdx, int aliveCount)
        {
            uint startFr = poiStartFrame.GetValueOrDefault(poiV1, loadedFrame);
            var waveInfo = new PbW().V(1, (ulong)(waveIdx + 1));
            if (aliveCount > 0)
                waveInfo.V(2, (ulong)aliveCount);
            return Comp(43, new PbW().V(1, poiV1).V(4, startFr).M(6, waveInfo));
        }

        private void StartWavePoi(DPoiWaveEvent ev, uint frame, List<(ushort, byte[])> packets)
        {
            poiStartFrame[ev.PoiV1] = frame;
            activeWaveEvents[ev.PoiV1] = 0;
            var comps = new List<PbW> { Comp(43, new PbW().V(1, ev.PoiV1).V(2, 0).V(4, frame)) };
            if (ev.WaveGroups.Count > 0)
            {
                int spawned = SpawnWaveGroup(ev.WaveGroups[0], frame, comps);
                if (ev.WaveCueState != 0 && ev.TriggerCfg != 0
                    && units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == ev.TriggerCfg) is { } beacon && beacon.State != ev.WaveCueState)
                {
                    uint prevSt = beacon.State;
                    beacon.State = ev.WaveCueState;
                    comps.Add(Comp(22, IobjStateChange(beacon.Id, prevSt, ev.WaveCueState)));
                }
                if (spawned > 0)
                    comps.Add(WaveProgressComp(ev.PoiV1, 0, spawned));
                packets.Add(Update(frame, comps.ToArray()));
                if (spawned == 0)
                    FinishWavePoi(ev, frame, packets);
            }
            else
            {
                packets.Add(Update(frame, comps.ToArray()));
                FinishWavePoi(ev, frame, packets);
            }
        }

        private int SpawnWaveGroup(uint spawnGroup, uint frame, List<PbW> comps)
        {
            var spawned = World.BuildDynamicEnemyGroup(spawnGroup, frame, rng);
            if (spawned.Count == 0)
                return 0;
            var enemiesMsg = new PbW();
            foreach (DUnit e in spawned)
            {
                units[e.Id] = e;
                enemiesMsg.M(1, e.WriteEnemy());
            }
            comps.Add(Comp(8, enemiesMsg));
            foreach (DUnit e in spawned)
                comps.Add(Comp(11, UnitAttrsMessage(e.Id)));
            return spawned.Count;
        }

        private void FinishWavePoi(DPoiWaveEvent ev, uint frame, List<(ushort, byte[])> packets)
        {
            activeWaveEvents.Remove(ev.PoiV1);
            var extra = new List<PbW>();
            if (ev.Template == 1006 && ev.TriggerCfg != 0 && units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == ev.TriggerCfg) is { } airdrop)
            {
                uint oldSt = airdrop.State;
                uint openState = ev.TargetStates.FirstOrDefault(114u);
                airdrop.State = openState;
                airdrop.Container ??= DarkovLoot.Roll(rng, Profile, Stage, 10007, 5, kind: 110,
                    worldLevel: Math.Max(1u, Profile.WorldLevel), dangerLevel: LocalDangerLevel((airdrop.X, airdrop.Y, airdrop.Z)));
                extra.Add(Comp(22, IobjStateChange(airdrop.Id, oldSt, openState)));
                extra.Add(Comp(9, new PbW().M(1, airdrop.WriteIobj())));
            }
            for (int i = 0; i < ev.RewardCfgs.Count; i++)
            {
                uint rewCfg = ev.RewardCfgs[i];
                uint targetSt = i < ev.TargetStates.Count ? ev.TargetStates[i] : ev.TargetStates.LastOrDefault(306u);
                if (units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == rewCfg) is { } ro)
                {
                    uint oldSt = ro.State;
                    ro.State = targetSt;
                    extra.Add(Comp(22, IobjStateChange(ro.Id, oldSt, targetSt)));
                }
            }
            // Verified Mobile #16 L22532..22534 & SC 26055: Guard/Airdrop/Clear POIs (1006/1008/2001..2004) do NOT increment enum 3 Challenge or award 100 caps.
            CompletePoi(ev.PoiV1, ev.PoiId, 0, frame, packets, extra, explorationEnum: 0);
        }

        /// <summary>Parses <c>duration;item1,item2;count1,count2</c> from <c>EsIobjDepotV1Data.f8</c> (or <c>EsInterMainData.f3</c>) and deducts required items from the player's bag (and safebox for keys).</summary>
        private void ConsumeInteractionCost(DUnit unit, List<PbW> comps)
        {
            string spec = !string.IsNullOrEmpty(unit.Param) ? unit.Param : RawTables.ById("EsInterMainData").GetValueOrDefault((ulong)unit.Kind)?.Str(3) ?? "";
            string[] parts = spec.Split(';');
            if (parts.Length < 3 || parts[1] == "0")
                return;
            string[] itemStrs = parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries);
            string[] cntStrs = parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries);
            var bagChanges = new PbW();
            bool any = false;
            for (int i = 0; i < itemStrs.Length; i++)
            {
                if (!uint.TryParse(itemStrs[i], out uint cfg) || cfg == 0) continue;
                uint need = i < cntStrs.Length && uint.TryParse(cntStrs[i], out uint c) && c > 0 ? c : 1u;
                foreach ((int fieldTag, List<DItem?> list) in new (int, List<DItem?>)[] { (1, Profile.Bag), (2, Profile.SafeBox) })
                {
                    for (int s = 0; s < list.Count && need > 0; s++)
                    {
                        DItem? stack = list[s];
                        if (stack is null || stack.Cfg != cfg) continue;
                        uint take = Math.Min(need, stack.Count);
                        stack.Count -= take;
                        need -= take;
                        if (stack.Count == 0)
                            list[s] = null;
                        bagChanges.M(fieldTag, fieldTag == 1 ? BagSlotUpdate(s, list[s]) : SafeBoxSlotUpdate(s, list[s]));
                        any = true;
                    }
                }
            }
            if (any)
                comps.Add(Comp(3, bagChanges));
        }

        /// <summary>Handles <c>Op 14</c> (<c>[poiV1, result]</c>): finishes a timed shooting / puzzle POI (template 1001).</summary>
        private void FinishPoiChallenge(PbMsg poiOp, uint frame, List<(ushort, byte[])> packets)
        {
            var nums = poiOp.Nums(1);
            if (nums.Count < 2)
                return;
            ulong poiV1 = nums[0];
            ulong result = nums[1];
            uint startFr = poiStartFrame.GetValueOrDefault(poiV1, frame);
            DPoiPuzzle? puzzle = World.Puzzles.FirstOrDefault(p => p.PoiV1 == poiV1);
            if (result == 0)
            {
                var comps = new List<PbW>();
                if (puzzle is not null && units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == puzzle.TriggerCfg) is { } trig)
                {
                    uint prev = trig.State;
                    trig.State = 206;
                    comps.Add(Comp(22, IobjStateChange(trig.Id, prev, 206)));
                }
                comps.Add(Comp(43, new PbW().V(1, poiV1).V(2, ulong.MaxValue).V(4, startFr)));
                packets.Add(Update(frame, comps.ToArray()));
                return;
            }

            var extra = new List<PbW>();
            if (puzzle is not null && puzzle.RewardCfg != 0 && units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == puzzle.RewardCfg) is { } rewardObj)
            {
                uint prev = rewardObj.State;
                rewardObj.State = puzzle.UnlockState;
                extra.Add(Comp(22, IobjStateChange(rewardObj.Id, prev, puzzle.UnlockState)));
                if (Preset == 0)
                    persistentIobjStates[rewardObj.Cfg] = DarkovTables.SettledStateOf(puzzle.UnlockState);
            }
            CompletePoi(poiV1, puzzle?.PoiId ?? (uint)(poiV1 % 100000000), 100, frame, packets, extra, explorationEnum: 3);
        }

        // ---- in-raid NPCs & Black Market bottle-cap shop (Comp 27, Comp 35, Op 17/18/19/20) ---------------------------------------------------------

        private bool IsNpcConditionMet(string cond)
        {
            if (string.IsNullOrWhiteSpace(cond))
                return true;
            // Format "12:<questId>-1" (quest active/in-progress) or "12:<questId>-2" (quest completed/claimed)
            foreach (string clause in cond.Split(new[] { '&', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] kv = clause.Trim().Split(':');
                if (kv.Length != 2 || kv[0] != "12")
                    continue;
                string[] qParts = kv[1].Split('-');
                if (qParts.Length != 2 || !uint.TryParse(qParts[0], out uint qid) || !uint.TryParse(qParts[1], out uint reqState))
                    continue;
                bool hasQ = Profile.Quests.TryGetValue(qid, out DQuest? q);
                if (reqState == 1 && (!hasQ || q!.Claimed))
                    return false;
                if (reqState == 2 && (!hasQ || !q!.Claimed))
                    return false;
            }
            return true;
        }

        /// <summary>Handles <c>Op 17</c> (<c>{1: packed[npcUnitId, talkId]}</c>, verified Capture #13 L27452): advances <c>EsTargetConditionData</c> type 10 (NPC talk) quest targets.</summary>
        private void HandleNpcTalk(PbMsg npcTalk, uint frame, List<(ushort, byte[])> packets)
        {
            var args = npcTalk.Nums(1);
            if (args.Count < 1)
                return;
            uint npcUnitId = (uint)args[0];
            uint talkId = args.Count >= 2 ? (uint)args[1] : 0u;
            if (!npcs.TryGetValue(npcUnitId, out DNpc? npc))
                return;

            var conds = RawTables.ById("EsTargetConditionData");
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in q.Order)
                {
                    if (q.Steps.GetValueOrDefault(tid) != 0) continue;
                    if (!conds.TryGetValue(tid, out PbMsg? c) || c.U(2) != 10) continue;
                    if (c.U(3) != npc.Cfg) continue;
                    if (c.U(4) != 0 && talkId != 0 && c.U(4) != talkId) continue;
                    CompleteQuestTarget(qid, q, tid, frame, packets);
                }
            }
        }

        /// <summary>Handles <c>Op 18</c> (<c>{1: packed[npcUnitId]}</c>, verified Capture #13 L27458 -> L27460): opens the in-raid Black Market bottle-cap shop and emits <c>Comp 35</c>.</summary>
        private void HandleOpenBlackstore(PbMsg openShop, uint frame, List<(ushort, byte[])> packets)
        {
            var args = openShop.Nums(1);
            if (args.Count < 1)
                return;
            uint npcUnitId = (uint)args[0];
            BlackstoreState store = EnsureBlackstore(npcUnitId, forceRefresh: false);
            packets.Add(Update(frame, WriteBlackstoreComp(store)));
        }

        /// <summary>Handles <c>Op 20</c> (manual Blackstore stock refresh if requested by client): re-rolls stock and emits <c>Comp 35</c>.</summary>
        private void HandleRefreshBlackstore(PbMsg refreshShop, uint frame, List<(ushort, byte[])> packets)
        {
            uint npcUnitId = (uint)(refreshShop.Nums(1).FirstOrDefault());
            if (npcUnitId == 0)
                npcUnitId = (uint)refreshShop.U(1);
            if (npcUnitId == 0)
                npcUnitId = npcs.Values.FirstOrDefault(n => n.IsBlackstore)?.Id ?? 0u;
            if (npcUnitId == 0)
                return;
            BlackstoreState store = EnsureBlackstore(npcUnitId, forceRefresh: true);
            packets.Add(Update(frame, WriteBlackstoreComp(store)));
        }

        /// <summary>
        /// Handles <c>Op 19</c> (<c>{1: npcUnitId, 2: {1: goodId, 2: times}}</c>, verified Capture #13 L27693..28380):
        /// charges <c>3041006</c> (新克朗/瓶盖, honoring discount price <c>EsGoodsData.f6</c> when present), places purchased items directly into
        /// <see cref="DarkovProfile.Bag"/> (including weapon mods with <c>IsModDur=true</c>), decrements stock, and emits <c>Comp 3</c> + <c>Comp 35</c>.
        /// </summary>
        private void HandleBuyBlackstore(PbMsg buyShop, uint frame, List<(ushort, byte[])> packets)
        {
            uint npcUnitId = (uint)buyShop.U(1);
            PbMsg? order = buyShop.Msg(2);
            if (npcUnitId == 0 || order is null)
                return;
            uint goodId = (uint)order.U(1);
            uint times = (uint)Math.Max(1, order.U(2));
            BlackstoreState store = EnsureBlackstore(npcUnitId, forceRefresh: false);

            int stockIdx = store.Stock.FindIndex(s => s.GoodId == goodId);
            if (stockIdx < 0 || store.Stock[stockIdx].Remaining < times)
                return;
            if (!RawTables.ById("EsGoodsData").TryGetValue(goodId, out PbMsg? good) || good.U(11) != 2)
                return;
            PbMsg? item = good.Msg(2);
            PbMsg? discountPrice = good.Msg(6);
            PbMsg? price = discountPrice is not null && discountPrice.U(1) != 0 && discountPrice.U(2) > 0
                ? discountPrice
                : good.Msg(5);
            if (item is null)
                return;

            uint cfg = (uint)item.U(1);
            uint amount = (uint)Math.Max(1, item.U(2)) * times;
            uint costId = price is null || price.U(1) == 0 ? 3041006u : (uint)price.U(1);
            long totalCost = price is null ? 0L : (long)price.U(2) * times;
            uint curBalance = Profile.Ammo.GetValueOrDefault(costId);
            if (totalCost > curBalance)
                return;

            var changedBagSlots = new List<PbW>();
            bool placed;
            if (cfg / 10000 == 304)
            {
                Profile.Ammo[cfg] = Profile.Ammo.GetValueOrDefault(cfg) + amount;
                placed = true;
            }
            else
            {
                placed = AddItemToBagInRoom(cfg, amount, changedBagSlots);
            }
            if (!placed)
                return;

            if (totalCost > 0)
                Profile.Ammo[costId] = (uint)(curBalance - totalCost);
            store.Stock[stockIdx] = (goodId, store.Stock[stockIdx].Remaining - times);
            Profile.RecordGallery(cfg);
            Profile.TotalStoreBuys += times;
            blackstoreBuysThisRun += times;

            var bagDelta = new PbW();
            foreach (PbW slotUpdate in changedBagSlots)
                bagDelta.M(1, slotUpdate);
            if (cfg / 10000 == 304 && cfg != costId)
                bagDelta.M(3, new PbW().V(1, cfg).V(2, Profile.Ammo[cfg]));
            bagDelta.M(3, new PbW().V(1, costId).V(2, Profile.Ammo.GetValueOrDefault(costId)));

            var comps = new List<PbW>
            {
                Comp(3, bagDelta),
                WriteBlackstoreComp(store),
            };
            UpdateWeightState(frame, comps);
            packets.Add(Update(frame, comps.ToArray()));
            OnItemObtained(cfg, 0, frame, packets);
        }

        private BlackstoreState EnsureBlackstore(uint npcUnitId, bool forceRefresh)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!forceRefresh && blackstores.TryGetValue(npcUnitId, out BlackstoreState? existing) && now < existing.NextRefreshAt && existing.Stock.Count > 0)
                return existing;

            uint refreshSec = (uint)(RawTables.ById("EsStoreData").GetValueOrDefault(2ul)?.U(2) ?? 600ul);
            if (refreshSec == 0) refreshSec = 600u;
            var state = new BlackstoreState
            {
                NpcUnitId = npcUnitId,
                Stock = RollBlackstoreStock(),
                NextRefreshAt = now + refreshSec,
            };
            blackstores[npcUnitId] = state;
            return state;
        }

        /// <summary>
        /// Rolls 9 unlocked <c>EsGoodsData (f11 == 2)</c> offers for the in-raid Black Market (暗商) matching official Capture #13 L27460
        /// (<c>GlobalDarkovData.f187 == 9</c>): 1 ammo (<c>f12=1</c>), 1 throwable (<c>f12=2</c>), 1 equip (<c>f12=3</c>), 1 weapon mod (<c>f12=5</c>),
        /// 2 standard misc/key slots (<c>f12=7</c>; on Stage 1001 always both unlocked map keys <c>2088 加油站钥匙</c> and <c>2089 宿舍2楼钥匙</c>
        /// so Quest 2-6 <c>废弃加油站</c> is never gated by RNG), and 3 discounted deals (<c>f6</c> present), each stocked to <c>EsGoodsData.f8</c>.
        /// </summary>
        private List<(uint GoodId, uint Remaining)> RollBlackstoreStock()
        {
            var pool = RawTables.Rows("EsGoodsData")
                .Where(r => r.U(11) == 2 && DarkovTables.IsStoreGoodUnlocked(Profile, r))
                .ToList();
            if (pool.Count == 0)
                return [];

            var picked = new List<(uint GoodId, uint Remaining)>();
            var usedIds = new HashSet<uint>();

            static bool HasDiscount(PbMsg r) => r.Msg(6) is { } d && d.U(1) != 0 && d.U(2) > 0;
            static bool IsKeyGood(PbMsg r) => r.Msg(2) is { } item && item.U(1) / 1000 == 302255;

            void AddExact(PbMsg row)
            {
                uint gid = (uint)row.U(1);
                if (!usedIds.Add(gid))
                    return;
                uint stock = (uint)Math.Max(1, row.U(8));
                picked.Add((gid, stock));
            }

            void PickFrom(List<PbMsg> candidates, int count)
            {
                var avail = candidates.Where(r => !usedIds.Contains((uint)r.U(1))).ToList();
                for (int n = 0; n < count && avail.Count > 0; n++)
                {
                    int totalWeight = avail.Sum(r => (int)Math.Max(1, r.U(7) > 0 ? r.U(7) : 100));
                    int roll = rng.Next(totalWeight);
                    int acc = 0, pickIdx = 0;
                    for (int i = 0; i < avail.Count; i++)
                    {
                        acc += (int)Math.Max(1, avail[i].U(7) > 0 ? avail[i].U(7) : 100);
                        if (roll < acc) { pickIdx = i; break; }
                    }
                    PbMsg chosen = avail[pickIdx];
                    avail.RemoveAt(pickIdx);
                    AddExact(chosen);
                }
            }

            PickFrom(pool.Where(r => r.U(12) == 1 && !HasDiscount(r)).ToList(), 1);
            PickFrom(pool.Where(r => r.U(12) == 2 && !HasDiscount(r)).ToList(), 1);
            PickFrom(pool.Where(r => r.U(12) == 3 && !HasDiscount(r)).ToList(), 1);
            PickFrom(pool.Where(r => r.U(12) == 5 && !HasDiscount(r)).ToList(), 1);

            // Stage 1001 Black Market (official Capture #13 L27460): always stock both Stage 1001 keys (2088 加油站钥匙, 2089 宿舍2楼钥匙)
            // in the two non-discounted f12=7 slots instead of randomly drawing 2 out of 6..12 f12=7 rows.
            int cat7Remaining = 2;
            if (Stage == 1001)
            {
                foreach (PbMsg keyRow in pool.Where(r => r.U(12) == 7 && !HasDiscount(r) && IsKeyGood(r)).OrderBy(r => r.U(1)))
                {
                    AddExact(keyRow);
                    if (cat7Remaining > 0)
                        cat7Remaining--;
                }
            }
            if (cat7Remaining > 0)
            {
                var nonKeyCat7 = pool.Where(r => r.U(12) == 7 && !HasDiscount(r) && !IsKeyGood(r)).ToList();
                PickFrom(nonKeyCat7.Count > 0 ? nonKeyCat7 : pool.Where(r => r.U(12) == 7 && !HasDiscount(r)).ToList(), cat7Remaining);
            }

            PickFrom(pool.Where(HasDiscount).ToList(), 3);
            if (picked.Count < 9)
                PickFrom(pool, 9 - picked.Count);
            return picked;
        }

        /// <summary>Encodes <c>Comp 35</c> matching official Capture #13 L27460..28380 byte-for-byte: <c>{1: npcUnitId, 3: {1: {1: npcUnitId, 2: [{1: goodId, 2: remaining}, ...], 3: nextRefreshAt}}}</c>.</summary>
        private static PbW WriteBlackstoreComp(BlackstoreState store)
        {
            var shop = new PbW().V(1, store.NpcUnitId);
            foreach ((uint goodId, uint remaining) in store.Stock)
                shop.M(2, new PbW().V(1, goodId).V(2, remaining));
            shop.V(3, (ulong)store.NextRefreshAt);
            return Comp(35, new PbW().V(1, store.NpcUnitId).M(3, new PbW().M(1, shop)));
        }

        /// <summary>Atomically adds purchased items into <see cref="DarkovProfile.Bag"/> (honoring stack limits and durable armor/mod durability) and appends slot deltas.</summary>
        private bool AddItemToBagInRoom(uint cfg, uint amount, List<PbW> changedSlots)
        {
            if (amount == 0)
                return true;
            PbMsg? info = RawTables.ById("EsItemData").GetValueOrDefault(cfg);
            uint dur = (uint)(info?.U(13) ?? 0);
            bool isMod = cfg / 1000000 == 306;
            bool durable = dur > 0 || isMod;
            uint stackLimit = durable ? 1u : (uint)Math.Max(1, info?.U(5) ?? 1);

            // Atomic capacity check before mutating Profile.Bag
            long canFit = 0;
            if (!durable && stackLimit > 1)
            {
                for (int i = 0; i < Profile.Bag.Count; i++)
                    if (Profile.Bag[i] is { } st && st.Cfg == cfg && !st.HasDur && st.Count < stackLimit)
                        canFit += stackLimit - st.Count;
            }
            for (int i = 0; i < Profile.Bag.Count; i++)
                if (Profile.Bag[i] is null)
                    canFit += stackLimit;
            if (canFit < amount)
                return false;

            uint left = amount;
            if (!durable && stackLimit > 1)
            {
                for (int i = 0; i < Profile.Bag.Count && left > 0; i++)
                {
                    if (Profile.Bag[i] is not { } st || st.Cfg != cfg || st.HasDur || st.Count >= stackLimit)
                        continue;
                    uint add = Math.Min(left, stackLimit - st.Count);
                    st.Count += add;
                    left -= add;
                    changedSlots.Add(BagSlotUpdate(i, st));
                }
            }
            for (int i = 0; i < Profile.Bag.Count && left > 0; i++)
            {
                if (Profile.Bag[i] is not null)
                    continue;
                uint add = Math.Min(left, stackLimit);
                var item = new DItem { Uid = Profile.NewUid(), Cfg = cfg, Count = add };
                if (isMod)
                    item.IsModDur = true;
                if (dur > 0)
                    item.DurCur = item.DurMax = dur;
                Profile.Bag[i] = item;
                left -= add;
                changedSlots.Add(BagSlotUpdate(i, item));
            }
            return left == 0;
        }

        /// <summary>Encodes an object state transition for component 22 as observed on the official server: <c>{1: {1: id, 4: {1: prevState, 2: nextState, 3?: reason}}}</c>.</summary>
        private static PbW IobjStateChange(uint id, uint prevState, uint nextState, uint reason = 0)
        {
            var tr = new PbW().V(1, prevState).V(2, nextState);
            if (reason != 0)
                tr.V(3, reason);
            return new PbW().M(1, new PbW().V(1, id).M(4, tr));
        }

        /// <summary>Looks up the state an object transitions to when its hit counter reaches zero (<c>EsIobjInteractData</c> field 14, action <c>5:&lt;state&gt;</c>).</summary>
        private static uint DestructNextState(uint state)
        {
            if (!RawTables.ById("EsIobjInteractData").TryGetValue(state, out PbMsg? row))
                return 0;
            string actions = row.Str(14);
            if (string.IsNullOrEmpty(actions))
                return 0;
            foreach (string part in actions.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                if (part.StartsWith("5:", StringComparison.Ordinal) && uint.TryParse(part.AsSpan(2), out uint next))
                    return next;
            }

            return 0;
        }

        /// <summary>An item moves from a container to the backpack (or back): the client sends the container slot and the final stack.</summary>
        private void TakeItem(PbMsg step, uint frame, List<(ushort, byte[])> packets)
        {
            PbMsg? from = step.Msg(1);
            PbMsg? to = step.Msg(2);
            if (to is null)
                return;
            DItem? fromAfter = from is null ? null : DItem.Read(from.Msg(6));
            DItem? stack = DItem.Read(to.Msg(6));
            uint destinationType = (uint)to.U(1);
            int destination = (int)to.U(4);
            uint sourceType = from is null ? 0 : (uint)from.U(1);
            int sourceSlot = from is null ? 0 : (int)from.U(4);

            // Validate ModBag (type == 6) compatibility before mutating either container so bad slots cannot corrupt hero attachments.
            if (destinationType == 6 && stack is not null)
            {
                uint dstHid = (uint)to.U(2);
                DHero dstHero = roomHeroes.FirstOrDefault(x => x.HeroId == dstHid) ?? ActiveHero;
                if (!DarkovTables.IsWeaponModCompatible(dstHero.WeaponCfg, destination, stack.Cfg, out int expectedSlot, out uint gunType))
                {
                    Serilog.Log.Warning("DarkovRoom TakeItem: rejecting incompatible mod cfg={Cfg} for hero={Hero} weapon={Weapon}(gunType={GunType}) slot={Slot} (expectedSlot={Expected})",
                        stack.Cfg, dstHero.HeroId, dstHero.WeaponCfg, gunType, destination, expectedSlot);
                    return;
                }
            }
            if (sourceType == 6 && from is not null && fromAfter is not null)
            {
                uint srcHid = (uint)from.U(2);
                DHero srcHero = roomHeroes.FirstOrDefault(x => x.HeroId == srcHid) ?? ActiveHero;
                if (!DarkovTables.IsWeaponModCompatible(srcHero.WeaponCfg, sourceSlot, fromAfter.Cfg, out int expectedSlot, out uint gunType))
                {
                    Serilog.Log.Warning("DarkovRoom TakeItem: rejecting incompatible swapped mod cfg={Cfg} for hero={Hero} weapon={Weapon}(gunType={GunType}) slot={Slot} (expectedSlot={Expected})",
                        fromAfter.Cfg, srcHero.HeroId, srcHero.WeaponCfg, gunType, sourceSlot, expectedSlot);
                    return;
                }
            }

            // the source loses the stack: a container of the room, backpack, safebox (1), equipment (5), or weapon mod (6)
            uint sourceCfg = 0;
            bool modChanged = false;
            DHero? modHero = null;
            int bagCapBefore = Profile.Bag.Count;
            if (sourceType == 4 && from is not null)
            {
                uint cid = (uint)from.U(2);
                if (units.TryGetValue(cid, out DUnit? container) && container.Container is { } list && sourceSlot >= 0 && sourceSlot < list.Count)
                {
                    sourceCfg = container.Cfg;
                    list[sourceSlot] = fromAfter;
                    packets.Add(Update(frame, Comp(9, new PbW().M(1, container.WriteIobj()))));
                    if (cid == deathCorpseUnitId && list.All(x => x is null))
                        deathCorpseLooted = true;
                }
            }
            else if (sourceType == 0 && from is not null && sourceSlot >= 0 && sourceSlot < Profile.Bag.Count && destinationType != 2)
            {
                if (destinationType != 0 || sourceSlot != destination)
                {
                    Profile.Bag[sourceSlot] = fromAfter;
                    packets.Add(Update(frame, Comp(3, new PbW().M(1, BagSlotUpdate(sourceSlot, fromAfter)))));
                }
            }
            else if (sourceType == 1 && from is not null && sourceSlot >= 0 && destinationType != 2)
            {
                while (Profile.SafeBox.Count <= sourceSlot) Profile.SafeBox.Add(null);
                if (destinationType != 1 || sourceSlot != destination)
                {
                    Profile.SafeBox[sourceSlot] = fromAfter;
                    packets.Add(Update(frame, Comp(3, new PbW().M(2, SafeBoxSlotUpdate(sourceSlot, fromAfter)))));
                }
            }
            else if (sourceType == 5 && sourceSlot >= 0 && sourceSlot < Profile.Equip.Count && (destinationType != 5 || sourceSlot != destination))
            {
                Profile.Equip[sourceSlot] = fromAfter;
                var srcEntry = new PbW();
                if (sourceSlot != 0)
                    srcEntry.V(1, (ulong)sourceSlot);
                packets.Add(Update(frame, Comp(4, new PbW().M(1, fromAfter is null ? srcEntry : srcEntry.M(2, fromAfter.Write())))));
            }
            else if (sourceType == 6 && from is not null && sourceSlot >= 0 && sourceSlot < 4)
            {
                uint hid = (uint)from.U(2);
                DHero h = roomHeroes.FirstOrDefault(x => x.HeroId == hid) ?? ActiveHero;
                while (h.Attachments.Count <= sourceSlot) h.Attachments.Add(null);
                if (fromAfter is not null) fromAfter.IsModDur = true;
                h.Attachments[sourceSlot] = fromAfter;
                var m15 = new PbW().V(1, h.HeroId);
                if (sourceSlot != 0) m15.V(2, (ulong)sourceSlot);
                if (fromAfter is not null) m15.M(3, fromAfter.Write());
                packets.Add(Update(frame, Comp(15, new PbW().M(1, m15))));
                modChanged = true;
                modHero = h;
            }

            switch (destinationType)
            {
                case 0 when stack is not null && destination >= 0 && destination < Math.Max(80, Profile.EffectiveBagSlots()):
                {
                    while (Profile.Bag.Count <= destination)
                        Profile.Bag.Add(null);
                    Profile.Bag[destination] = stack;
                    Profile.RecordGallery(stack.Cfg);
                    packets.Add(Update(frame, Comp(3, new PbW().M(1, BagSlotUpdate(destination, stack)))));
                    OnItemObtained(stack.Cfg, sourceCfg, frame, packets);
                    break;
                }
                case 1 when stack is not null && destination >= 0 && destination < Math.Max(10, Profile.SafeBoxSlots):
                {
                    while (Profile.SafeBox.Count <= destination)
                        Profile.SafeBox.Add(null);
                    Profile.SafeBox[destination] = stack;
                    Profile.RecordGallery(stack.Cfg);
                    packets.Add(Update(frame, Comp(3, new PbW().M(2, SafeBoxSlotUpdate(destination, stack)))));
                    OnItemObtained(stack.Cfg, sourceCfg, frame, packets);
                    break;
                }
                case 5 when stack is not null && destination >= 0 && destination < Profile.Equip.Count:
                {
                    // equipment goes to its own slot (comp 4)
                    Profile.Equip[destination] = stack;
                    Profile.RecordGallery(stack.Cfg);
                    Profile.Normalize();
                    var entry = new PbW();
                    if (destination != 0)
                        entry.V(1, (ulong)destination);
                    packets.Add(Update(frame, Comp(4, new PbW().M(1, entry.M(2, stack.Write())))));
                    break;
                }
                case 6 when stack is not null && destination >= 0 && destination < 4:
                {
                    uint hid = (uint)to.U(2);
                    DHero h = roomHeroes.FirstOrDefault(x => x.HeroId == hid) ?? ActiveHero;
                    while (h.Attachments.Count <= destination) h.Attachments.Add(null);
                    stack.IsModDur = true;
                    h.Attachments[destination] = stack;
                    Profile.RecordGallery(stack.Cfg);
                    var m15 = new PbW().V(1, h.HeroId);
                    if (destination != 0) m15.V(2, (ulong)destination);
                    m15.M(3, stack.Write());
                    packets.Add(Update(frame, Comp(15, new PbW().M(1, m15))));
                    modChanged = true;
                    modHero = h;
                    break;
                }
                case 2:
                {
                    // the quick slots hold the kind of item (comp 2); destination is 0-based (0 = slot 1, 1 = slot 2...)
                    int index = Math.Clamp(destination, 0, Profile.QuickSlots.Length - 1);
                    uint cfg = stack?.Cfg ?? (uint)(to.Msg(6)?.U(2) ?? 0);
                    Profile.QuickSlots[index] = cfg;
                    packets.Add(Update(frame, Comp(2, new PbW().M(3, new PbW().Packed(2, Profile.QuickSlots.Select(q => (ulong)q))))));
                    break;
                }
            }

            if (destinationType != 2)
            {
                var postComps = new List<PbW>();
                if (sourceType == 5 || destinationType == 5)
                {
                    Profile.Normalize();
                    if (Profile.Bag.Count != bagCapBefore)
                        postComps.Add(Comp(2, new PbW().M(1, DarkovWire.Grid(Profile.Bag, Profile.Bag.Count, Profile.BagLockedSlots))));
                    RefreshEquipAttributes(postComps);
                }
                if (modChanged && modHero is not null)
                    postComps.Add(Comp(12, BuildHeroAttrsComp(modHero)));
                UpdateWeightState(frame, postComps);
                if (postComps.Count > 0)
                    packets.Add(Update(frame, postComps.ToArray()));
            }
        }

        /// <summary>Encodes one backpack slot delta (<c>EGDNBKAIPNG</c>) for <c>Comp(3).f1</c>, preserving its <c>BagLockedSlots</c> flag.</summary>
        private PbW BagSlotUpdate(int slot, DItem? item)
        {
            var su = new PbW();
            if (slot != 0)
                su.V(1, (ulong)slot);
            var cell = new PbW();
            if (item is not null)
                cell.M(1, item.Write());
            if (Profile.BagLockedSlots.Contains(slot))
                cell.V(2, 1);
            return su.M(2, cell);
        }

        private static PbW SafeBoxSlotUpdate(int slot, DItem? item)
        {
            var su = new PbW();
            if (slot != 0)
                su.V(1, (ulong)slot);
            return su.M(2, item is null ? new PbW() : new PbW().M(1, item.Write()));
        }

        /// <summary>Handles in-match <c>Op 11</c> (<c>SetBagLock</c>: <c>{1: repeated slotIdx, 2: bool locked}</c>) and pushes affected slots via <c>Comp(3).f1</c>.</summary>
        private void SetBagLockInRoom(PbMsg lockOp, uint frame, List<(ushort, byte[])> packets)
        {
            bool locked = lockOp.U(2) != 0;
            var bagUpdates = new PbW();
            bool any = false;
            foreach (ulong rawIdx in lockOp.Nums(1))
            {
                int idx = (int)rawIdx;
                if (idx < 0 || idx >= Profile.Bag.Count)
                    continue;
                if (locked)
                {
                    if (!Profile.BagLockedSlots.Contains(idx))
                        Profile.BagLockedSlots.Add(idx);
                }
                else
                {
                    Profile.BagLockedSlots.Remove(idx);
                }
                bagUpdates.M(1, BagSlotUpdate(idx, Profile.Bag[idx]));
                any = true;
            }
            if (any)
                packets.Add(Update(frame, Comp(3, bagUpdates)));
        }

        /// <summary>Handles in-match <c>Op 12</c> (<c>SortBag</c>): merges/sorts <see cref="DarkovProfile.Bag"/> honoring locked slots and sends full bag snapshot via <c>Comp(2).f1</c> (<c>PlayerUpdate.Bag</c>).</summary>
        private void SortBagInRoom(uint frame, List<(ushort, byte[])> packets)
        {
            DarkovHub.SortContainer(Profile, Profile.Bag, Profile.BagLockedSlots);
            packets.Add(Update(frame, Comp(2, new PbW().M(1, DarkovWire.Grid(Profile.Bag, Profile.Bag.Count, Profile.BagLockedSlots)))));
        }

        /// <summary>The weapon is reloaded: <c>Op 13</c> carries packed <c>[heroId, ammoCfg, count]</c>. Returns leftover rounds of previous ammo type to bag and draws across multiple stacks!</summary>
        private void Reload(PbMsg op, uint frame, List<(ushort, byte[])> packets)
        {
            var args = op.Nums(1);
            uint heroId = args.Count >= 1 && args[0] != 0 ? (uint)args[0] : activeHeroId;
            DHero hero = roomHeroes.FirstOrDefault(h => h.HeroId == heroId) ?? ActiveHero;
            uint ammoCfg = args.Count >= 2 && args[1] != 0 ? (uint)args[1] : (hero.AmmoCfg != 0 ? hero.AmmoCfg : DarkovProfile.DefaultAmmoForWeapon(hero.WeaponCfg));
            uint magSize = EffectiveMagSize(hero);
            hero.Magazine ??= new DItem { Uid = Profile.NewUid(), Cfg = ammoCfg, Count = 0 };
            bool ammoChanged = hero.Magazine.Cfg != ammoCfg;
            var bagUpdates = new PbW();
            bool anyBagChanged = false;

            if (ammoChanged)
            {
                // Return leftover rounds of the old ammo type back to the player's bag instead of deleting them!
                if (hero.Magazine.Count > 0 && hero.Magazine.Cfg != 0)
                {
                    uint oldCfg = hero.Magazine.Cfg;
                    uint leftReturn = hero.Magazine.Count;
                    uint lim = (uint)Math.Max(1, RawTables.ById("EsItemData").GetValueOrDefault(oldCfg)?.U(5) ?? 90);
                    for (int i = 0; i < Profile.Bag.Count && leftReturn > 0; i++)
                    {
                        DItem? st = Profile.Bag[i];
                        if (st is null || st.Cfg != oldCfg || st.HasDur || st.Count >= lim) continue;
                        uint add = Math.Min(leftReturn, lim - st.Count);
                        st.Count += add;
                        leftReturn -= add;
                        bagUpdates.M(1, BagSlotUpdate(i, st));
                        anyBagChanged = true;
                    }
                    for (int i = 0; i < Profile.Bag.Count && leftReturn > 0; i++)
                    {
                        if (Profile.Bag[i] is not null) continue;
                        uint add = Math.Min(leftReturn, lim);
                        var returned = new DItem { Uid = Profile.NewUid(), Cfg = oldCfg, Count = add };
                        Profile.Bag[i] = returned;
                        leftReturn -= add;
                        bagUpdates.M(1, BagSlotUpdate(i, returned));
                        anyBagChanged = true;
                    }
                }
                hero.Magazine = new DItem { Uid = Profile.NewUid(), Cfg = ammoCfg, Count = 0 };
            }
            hero.AmmoCfg = ammoCfg;
            uint need = magSize - Math.Min(magSize, hero.Magazine.Count);
            if (args.Count >= 3 && args[2] > 0)
                need = Math.Min(need, (uint)args[2]);
            bool wasEmpty = hero.Magazine.Count == 0;
            if (need == 0)
                return;

            // Draw across multiple matching stacks in bag until full!
            uint totalTaken = 0;
            for (int slot = 0; slot < Profile.Bag.Count && need > 0; slot++)
            {
                DItem? stack = Profile.Bag[slot];
                if (stack is null || stack.Cfg != ammoCfg || stack.Count == 0) continue;
                uint taken = Math.Min(need, stack.Count);
                stack.Count -= taken;
                hero.Magazine.Count += taken;
                totalTaken += taken;
                need -= taken;
                if (stack.Count == 0)
                    Profile.Bag[slot] = null;
                bagUpdates.M(1, BagSlotUpdate(slot, Profile.Bag[slot]));
                anyBagChanged = true;
            }
            if (totalTaken == 0 && !anyBagChanged)
                return;
            if (anyBagChanged)
                packets.Add(Update(frame, Comp(3, bagUpdates)));
            packets.Add(Update(frame, Comp(16, new PbW().M(1, new PbW().V(1, hero.HeroId).M(2, hero.Magazine.Write())))));
            if (wasEmpty || ammoChanged)
            {
                var (pen, bluntBonus, armorDmgBonus) = BulletAttrs(ammoCfg);
                packets.Add(Update(frame, Comp(12, new PbW().V(1, hero.HeroId)
                    .M(2, new PbW().V(1, 3010).V(2, pen))
                    .M(2, new PbW().V(1, 3011).V(2, 50 + bluntBonus))
                    .M(2, new PbW().V(1, 3012).V(2, 1000 + armorDmgBonus)))));
            }
            var weightComps = new List<PbW>();
            UpdateWeightState(frame, weightComps);
            if (weightComps.Count > 0)
                packets.Add(Update(frame, weightComps.ToArray()));
        }

        /// <summary>Advances player stamina (<c>1002 UnitHeat</c>) up to <paramref name="targetFrame"/> using <c>5033</c> (run), <c>2011</c> (walk), <c>2003</c> (idle), and <c>2012</c> (exhausted recovery).</summary>
        private bool StepStaminaTo(uint targetFrame, uint moveState, List<(ushort, byte[])> packets, bool emitNow)
        {
            if (targetFrame <= lastStaminaFrame || pauseFlags.Count > 0)
            {
                lastStaminaFrame = Math.Max(lastStaminaFrame, targetFrame);
                return false;
            }
            long maxHeat = attrs.GetValueOrDefault(5001u, 100000L);
            long cur = attrs.GetValueOrDefault(1002u, maxHeat);
            long before = cur;
            uint dt = Math.Min(targetFrame - lastStaminaFrame, 200u);
            for (uint k = 0; k < dt; k++)
            {
                long rate = staminaExhausted ? attrs.GetValueOrDefault(2012u, 33333L)
                    : moveState == 2 ? attrs.GetValueOrDefault(5033u, -15000L)
                    : moveState == 1 ? attrs.GetValueOrDefault(2011u, 10000L)
                    : attrs.GetValueOrDefault(2003u, 20000L);
                long num = rate + staminaFrac;
                long delta = num / TicksPerSecond;
                staminaFrac = num % TicksPerSecond;
                cur = Math.Clamp(cur + delta, 0L, maxHeat);
                if (cur == 0 && !staminaExhausted)
                {
                    staminaExhausted = true;
                    staminaFrac = 0;
                }
                else if (cur >= maxHeat && staminaExhausted)
                {
                    staminaExhausted = false;
                    staminaFrac = 0;
                }
            }
            lastStaminaFrame = targetFrame;
            attrs[1002u] = cur;
            if (cur == before)
                return false;
            if (emitNow)
                packets.Add(Update(targetFrame, Comp(6, Attrs([1002u]))));
            return true;
        }

        private static readonly Dictionary<uint, ulong> Hero1017Overrides = new()
        {
            [3008] = 500, [7001] = 1, [7003] = 50, [7004] = 30, [7005] = 2500, [7007] = 720,
            [7008] = 14000, [7009] = 14000, [7011] = 800, [7015] = 180, [7016] = 540,
            [7019] = 600, [7023] = 800, [7024] = 60, [7025] = 35, [7026] = 200,
            [7034] = 4, [7035] = 8, [7062] = 3,
        };

        /// <summary>Effective magazine size for <paramref name="h"/> including extended-mag weapon mods (<c>7042</c> permille, verified in Capture #11: 30 * 1.6 = 48).</summary>
        private uint EffectiveMagSize(DHero h)
        {
            long baseMag = DarkovProfile.MagSizeForWeapon(h.WeaponCfg);
            long pct = 0;
            var modTbl = RawTables.ById("EsWeaponModData");
            var modAttrTbl = RawTables.ById("DarkovWeaponModAttributeGroupData");
            foreach (DItem? att in h.Attachments)
            {
                if (att is null || !modTbl.TryGetValue(att.Cfg, out PbMsg? modRow)) continue;
                if (!modAttrTbl.TryGetValue(modRow.U(3), out PbMsg? modGrp)) continue;
                foreach (PbMsg pair in modGrp.Msgs(4))
                    if (pair.U(1) == 7042)
                        pct += pair.I(2);
            }
            return (uint)Math.Max(1, baseMag * (1000 + pct) / 1000);
        }

        private PbW BuildHeroAttrsComp(DHero h)
        {
            var (pen, bluntBonus, armorDmgBonus) = BulletAttrs(h.AmmoCfg);
            ulong weightLvl = activeWeightLevel;
            bool is1017 = h.HeroId == 1017 || h.WeaponCfg is 1010170 or 1010171;

            // Compute table-driven weapon stats from DarkovGunConfigData + EsWeaponLevelData (f5 cumulative) + SeasonTalentNodeData (f6==1) + equipped weapon mods
            var gunOverrides = new Dictionary<uint, long>();
            if (RawTables.ById("DarkovGunConfigData").TryGetValue(h.WeaponCfg, out PbMsg? gun))
            {
                if (gun.U(19) > 0) gunOverrides[3008] = (long)gun.U(19);
                gunOverrides[7001] = (long)gun.U(12);
                if (gun.U(14) > 0) gunOverrides[7002] = (long)gun.U(14);
                if (gun.U(15) > 0) gunOverrides[7003] = (long)gun.U(15);
                if (gun.U(23) > 0) gunOverrides[7004] = (long)gun.U(23);
                if (gun.U(16) > 0) gunOverrides[7005] = (long)gun.U(16);
                if (gun.U(13) > 0) gunOverrides[7007] = (long)gun.U(13);
                if (gun.U(17) > 0) gunOverrides[7008] = (long)gun.U(17);
                if (gun.U(18) > 0) gunOverrides[7009] = (long)gun.U(18);
                if (gun.U(21) > 0) gunOverrides[7010] = (long)gun.U(21);
                if (gun.U(22) > 0) gunOverrides[7011] = (long)gun.U(22);
                if (gun.U(25) > 0) gunOverrides[7013] = (long)gun.U(25);
                if (gun.U(28) > 0) gunOverrides[7014] = (long)gun.U(28);
                if (gun.U(27) > 0) gunOverrides[7015] = (long)gun.U(27);
                if (gun.U(26) > 0) gunOverrides[7016] = (long)gun.U(26);
                if (gun.U(29) > 0) gunOverrides[7017] = (long)gun.U(29);
                if (gun.U(33) > 0) gunOverrides[7019] = (long)gun.U(33);
                if (gun.U(32) > 0) gunOverrides[7020] = (long)gun.U(32);
                if (gun.U(31) > 0) gunOverrides[7021] = (long)gun.U(31);
                if (gun.U(30) > 0) gunOverrides[7022] = (long)gun.U(30);
                if (gun.U(35) > 0) gunOverrides[7023] = (long)gun.U(35);
                if (gun.U(37) > 0) gunOverrides[7024] = (long)gun.U(37);
                if (gun.U(38) > 0) gunOverrides[7025] = (long)gun.U(38);
                if (gun.U(39) > 0) gunOverrides[7026] = (long)gun.U(39);
                if (gun.U(40) > 0) gunOverrides[7027] = (long)gun.U(40);
                if (gun.U(41) > 0) gunOverrides[7028] = (long)gun.U(41);
                if (gun.U(42) > 0) gunOverrides[7029] = (long)gun.U(42);
                if (gun.U(43) > 0) gunOverrides[7030] = (long)gun.U(43);
                if (gun.U(44) > 0) gunOverrides[7031] = (long)gun.U(44);
                if (gun.U(45) > 0) gunOverrides[7032] = (long)gun.U(45);
                if (gun.U(46) > 0) gunOverrides[7033] = (long)gun.U(46);
                if (gun.U(47) > 0) gunOverrides[7034] = (long)gun.U(47);
                if (gun.U(48) > 0) gunOverrides[7035] = (long)gun.U(48);
                if (gun.U(55) > 0) gunOverrides[7062] = (long)gun.U(55);
            }
            if (h.WeaponLevel > 1)
            {
                foreach (PbMsg wlr in RawTables.Rows("EsWeaponLevelData").Where(r => r.U(2) == h.WeaponCfg && r.U(3) >= 2 && r.U(3) <= h.WeaponLevel))
                {
                    foreach (PbMsg pair in wlr.Msgs(5))
                    {
                        uint aid = (uint)pair.U(1);
                        if (aid != 0)
                            gunOverrides[aid] = gunOverrides.GetValueOrDefault(aid) + pair.I(2);
                    }
                }
            }

            // Collect percentage (permille) modifiers from weapon mods & season talents (verified in Capture #11 Room #7):
            // 3023 -> 3008 (ATK%), 7042 -> 7004 (MagSize%), 7043 -> 7005 (ReloadTime%), 7046 -> 7008 (Range%),
            // 7047 -> 7009 (EffRange%), 7048 -> 7011 (AimSpeed%), 7056 -> 7024 (VRecoil%), 7057 -> 7025 (HRecoil%).
            var pctMods = new Dictionary<uint, long>();
            var flatMods = new Dictionary<uint, long>();
            void AccumulateMod(uint aid, long val)
            {
                if (aid == 0 || val == 0) return;
                uint pctTarget = aid switch
                {
                    3023 => 3008u,
                    7042 => 7004u,
                    7043 => 7005u,
                    7046 => 7008u,
                    7047 => 7009u,
                    7048 => 7011u,
                    7056 => 7024u,
                    7057 => 7025u,
                    _ => 0u,
                };
                if (pctTarget != 0)
                    pctMods[pctTarget] = pctMods.GetValueOrDefault(pctTarget) + val;
                else
                    flatMods[aid] = flatMods.GetValueOrDefault(aid) + val;
            }

            if (Preset == 0 && Profile.SeasonTalents.Count > 0)
            {
                foreach (PbMsg row in RawTables.Rows("SeasonTalentNodeData"))
                {
                    if (row.U(6) != 1) continue;
                    uint nodeId = (uint)row.U(2), lv = (uint)row.U(4);
                    if (!Profile.SeasonTalents.TryGetValue(nodeId, out uint activeLv) || activeLv != lv) continue;
                    foreach (string part in row.Str(7).Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] kv = part.Split(':');
                        if (kv.Length == 2 && uint.TryParse(kv[0], out uint k) && long.TryParse(kv[1], out long v))
                            if (k is 3005 or 3023 or >= 7000)
                                AccumulateMod(k, v);
                    }
                }
            }

            var modTbl = RawTables.ById("EsWeaponModData");
            var modAttrTbl = RawTables.ById("DarkovWeaponModAttributeGroupData");
            foreach (DItem? att in h.Attachments)
            {
                if (att is null || !modTbl.TryGetValue(att.Cfg, out PbMsg? modRow)) continue;
                ulong grpId = modRow.U(3);
                if (grpId == 0 || !modAttrTbl.TryGetValue(grpId, out PbMsg? modGrp)) continue;
                foreach (PbMsg pair in modGrp.Msgs(4))
                    AccumulateMod((uint)pair.U(1), pair.I(2));
            }

            var learnedMap = DarkovLearned.HeroAttrs.ToDictionary(x => x.Id, x => (long)x.Value);
            long BaseOf(uint id) => gunOverrides.TryGetValue(id, out long g) ? g
                : is1017 && Hero1017Overrides.TryGetValue(id, out ulong ov) ? (long)ov
                : learnedMap.GetValueOrDefault(id);

            foreach ((uint aid, long delta) in flatMods)
                gunOverrides[aid] = BaseOf(aid) + delta;
            foreach ((uint targetId, long pct) in pctMods)
            {
                long b = BaseOf(targetId);
                gunOverrides[targetId] = Math.Max(1L, b * (1000 + pct) / 1000);
            }

            var heroAttrs = new PbW().V(1, h.HeroId);
            var emitted = new HashSet<uint>();
            foreach ((uint id, ulong learnedValue) in DarkovLearned.HeroAttrs)
            {
                emitted.Add(id);
                ulong baseVal = gunOverrides.TryGetValue(id, out long gVal) ? (ulong)Math.Max(0, gVal)
                    : is1017 && Hero1017Overrides.TryGetValue(id, out ulong ov) ? ov : learnedValue;
                ulong value = id == 3010 ? pen
                    : id == 3011 ? 50 + bluntBonus
                    : id == 3012 ? 1000 + armorDmgBonus
                    : id == 5032 ? weightLvl
                    : id == 6004 ? 100000
                    : id == 6005 ? 15000
                    : baseVal;
                if (id == 3010 && (Preset == 1009001 || (h.Magazine is not { Count: > 0 } && Profile.Equip.All(e => e is null))))
                    continue; // no loaded magazine marker
                var entry = new PbW().V(1, id);
                if (value != 0)
                    entry.V(2, value);
                heroAttrs.M(2, entry);
            }
            // Official Comp 12 also includes zero-initialized mod slots 7043/7056/7057
            foreach (uint extraId in new uint[] { 7043, 7056, 7057 })
                if (emitted.Add(extraId))
                    heroAttrs.M(2, new PbW().V(1, extraId));
            return heroAttrs;
        }

        private static (ulong Pen, ulong BluntBonus, ulong ArmorDmgBonus) BulletAttrs(uint ammoCfg)
        {
            ulong pen = 2000, blunt = 0, armorDmg = 0;
            if (ammoCfg != 0 && RawTables.ById("DarkovBulletAttributeGroupData").TryGetValue(ammoCfg, out PbMsg? row))
            {
                foreach (PbMsg pair in row.Msgs(3).Concat(row.Msgs(4)))
                {
                    if (pair.U(1) == 3010 && pair.I(2) > 0) pen = (ulong)pair.I(2);
                    else if (pair.U(1) == 3011 && pair.I(2) > 0) blunt = (ulong)pair.I(2);
                    else if (pair.U(1) == 3012 && pair.I(2) > 0) armorDmg = (ulong)pair.I(2);
                }
            }
            return (pen, blunt, armorDmg);
        }

        /// <summary>A backpack item is thrown on the floor: it becomes an object holding it.</summary>
        private void DropItem(PbMsg op, uint frame, List<(ushort, byte[])> packets)
        {
            ulong uid = op.U(1);
            uint dropCount = (uint)op.U(2);
            int bagSlot = Profile.Bag.FindIndex(i => i is not null && i.Uid == uid);
            int eqSlot = bagSlot < 0 ? Profile.Equip.FindIndex(i => i is not null && i.Uid == uid) : -1;
            if (bagSlot < 0 && eqSlot < 0)
                return;

            DItem sourceItem = bagSlot >= 0 ? Profile.Bag[bagSlot]! : Profile.Equip[eqSlot]!;
            bool partial = bagSlot >= 0 && dropCount > 0 && dropCount < sourceItem.Count;
            DItem dropped;
            if (partial)
            {
                sourceItem.Count -= dropCount;
                dropped = new DItem { Uid = Profile.NewUid(), Cfg = sourceItem.Cfg, Count = dropCount };
            }
            else
            {
                dropped = sourceItem;
                if (bagSlot >= 0) Profile.Bag[bagSlot] = null;
                else Profile.Equip[eqSlot] = null;
            }

            uint dropWl = Math.Clamp(Profile.WorldLevel, 1u, 6u);
            var drop = new DUnit
            {
                Id = World.NextId++, Cfg = 1003, X = playerPos.X, Y = playerPos.Y, Z = playerPos.Z, State = 103, V1 = 1003u + dropWl * 5u, Dynamic = true, Frame = frame,
                Container = [dropped],
            };
            units[drop.Id] = drop;
            packets.Add(Update(frame, Comp(9, new PbW().M(1, drop.WriteIobj()))));

            var dropComps = new List<PbW>();
            if (bagSlot >= 0)
            {
                dropComps.Add(Comp(3, new PbW().M(1, BagSlotUpdate(bagSlot, partial ? sourceItem : null))));
            }
            else
            {
                int bagCapBefore = Profile.Bag.Count;
                Profile.Normalize();
                var eqEntry = new PbW();
                if (eqSlot != 0)
                    eqEntry.V(1, (ulong)eqSlot);
                dropComps.Add(Comp(4, new PbW().M(1, eqEntry)));
                if (Profile.Bag.Count != bagCapBefore)
                    dropComps.Add(Comp(2, new PbW().M(1, DarkovWire.Grid(Profile.Bag, Profile.Bag.Count, Profile.BagLockedSlots))));
                RefreshEquipAttributes(dropComps);
            }
            UpdateWeightState(frame, dropComps);
            packets.Add(Update(frame, dropComps.ToArray()));
        }

        // ------------------------------------------------------------------------------------------------------------------------------------------------
        // table-driven quest & training stage script engine (EsQuestMainData / EsQuestTargetData / EsTargetConditionData / EsTargetEffectData)
        // ------------------------------------------------------------------------------------------------------------------------------------------------

        private IEnumerable<(uint Id, DQuest Quest)> ActiveQuests()
        {
            foreach ((uint id, DQuest q) in roomQuests)
                yield return (id, q);
            if (Preset == 0)
                foreach ((uint id, DQuest q) in Profile.Quests.Where(p => !p.Value.Claimed))
                    yield return (id, q);
        }

        private void InitQuestGuaranteedDrops()
        {
            var targets = RawTables.ById("EsQuestTargetData");
            var effects = RawTables.ById("EsTargetEffectData");
            foreach ((uint _, DQuest quest) in ActiveQuests())
            {
                foreach (uint tid in quest.Order)
                {
                    if (!targets.TryGetValue(tid, out PbMsg? trow)) continue;
                    foreach (ulong eid in trow.Nums(5).Concat(trow.Nums(6)))
                    {
                        if (eid == 0 || !effects.TryGetValue(eid, out PbMsg? erow)) continue;
                        if (erow.U(2) == 12)
                            RegisterGuaranteedDrop(erow);
                        else if (erow.U(2) == 1 && !string.IsNullOrEmpty(erow.Str(4)))
                            RegisterGuaranteedIobjItems(erow);
                    }
                }
            }
        }

        private static List<(uint Cfg, uint Count)> ParseItemPairs(string raw)
        {
            var list = new List<(uint, uint)>();
            string[] parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i += 2)
            {
                if (!uint.TryParse(parts[i], out uint cfg) || cfg == 0) continue;
                uint cnt = i + 1 < parts.Length && uint.TryParse(parts[i + 1], out uint c) && c > 0 ? c : 1u;
                list.Add((cfg, cnt));
            }
            return list;
        }

        private void RegisterGuaranteedIobjItems(PbMsg erow)
        {
            if (!uint.TryParse(erow.Str(3), out uint iobjCfg) || iobjCfg == 0) return;
            var pairs = ParseItemPairs(erow.Str(4));
            if (pairs.Count == 0) return;
            if (!guaranteedIobjItems.TryGetValue(iobjCfg, out var list))
                guaranteedIobjItems[iobjCfg] = list = [];
            foreach (var p in pairs)
                if (!list.Any(x => x.Cfg == p.Cfg))
                    list.Add(p);
        }

        private void RegisterGuaranteedDrop(PbMsg erow)
        {
            if (!ulong.TryParse(erow.Str(3), out ulong depot) || depot == 0) return;
            string[] parts = erow.Str(4).Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 1 || !uint.TryParse(parts[0], out uint cfg) || cfg == 0) return;
            uint count = parts.Length >= 2 && uint.TryParse(parts[1], out uint c) && c > 0 ? c : 1u;
            if (!guaranteedDrops.TryGetValue(depot, out var list))
                guaranteedDrops[depot] = list = [];
            if (!list.Any(x => x.Cfg == cfg))
                list.Add((cfg, count));
        }

        private void StartTrainingQuest(uint questId, uint frame, List<(ushort, byte[])> packets)
        {
            if (questId == 0 || !RawTables.ById("EsQuestMainData").TryGetValue(questId, out PbMsg? row))
                return;
            var q = new DQuest();
            if (row.U(4) != 0)
                q.Order.Add((uint)row.U(4));
            foreach (string raw in row.RawList(14).Select(System.Text.Encoding.UTF8.GetString))
                foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    if (uint.TryParse(part, out uint s))
                        q.Order.Add(s);
            q.Order = q.Order.Distinct().ToList();
            foreach (uint s in q.Order)
                q.Steps[s] = 0;
            roomQuests[questId] = q;

            var comps = new List<PbW>();
            if (q.Order.Count > 0)
                RunTargetActivationEffects(questId, q.Order[0], frame, comps);
            comps.Add(Comp(14, new PbW().M(1, DarkovQuests.Write(questId, q))));
            packets.Add(Update(frame, comps.ToArray()));
        }

        private void TriggerQuestTarget(PbMsg trig, uint frame, List<(ushort, byte[])> packets)
        {
            var args = trig.Nums(1);
            if (args.Count < 2)
                return;
            uint questId = (uint)args[0], targetId = (uint)args[1];
            DQuest? q = roomQuests.GetValueOrDefault(questId) ?? Profile.Quests.GetValueOrDefault(questId);
            if (q is null || !q.Steps.ContainsKey(targetId))
                return;
            CompleteQuestTarget(questId, q, targetId, frame, packets);
        }

        private void OnIobjInteract(DUnit unit, uint frame, List<(ushort, byte[])> packets)
        {
            var conds = RawTables.ById("EsTargetConditionData");
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in q.Order)
                {
                    if (q.Steps.GetValueOrDefault(tid) != 0) continue;
                    if (!conds.TryGetValue(tid, out PbMsg? c) || c.U(2) != 3) continue;
                    if (c.U(3) == unit.Cfg)
                        CompleteQuestTarget(qid, q, tid, frame, packets);
                }
            }
        }

        private void OnEnemyKilled(DUnit enemy, uint skillId, uint frame, List<(ushort, byte[])> packets)
        {
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in q.Order)
                {
                    if (DarkovQuests.ConditionFor(tid) is not { } c) continue;
                    uint goal = (uint)Math.Max(1, c.U(7));
                    if (q.Steps.GetValueOrDefault(tid) >= goal) continue;
                    string filter = c.Str(8);
                    bool match = c.U(2) switch
                    {
                        1 => (c.U(3) != 0 && c.U(3) == enemy.Cfg)
                            || MatchesFilterClause(filter, "1", enemy.Cfg)
                            || (skillId != 0 && MatchesFilterClause(filter, "4", skillId)),
                        8 => c.U(3) == enemy.Depot,
                        _ => false,
                    };
                    if (match)
                        AdvanceQuestTarget(qid, q, tid, frame, packets);
                }
            }

            // Check template 1005 spawner completion
            foreach (SpawnerState st in spawners)
                if (st.Def.SpawnGroup == enemy.Group)
                    CheckSpawnerCompletion(st, frame, packets);

            // Check template 1008 (clear enemy group -> unlock door/iobj) & active 1006/2001..2004 wave POIs
            foreach (DPoiWaveEvent ev in World.WaveEvents)
            {
                if (completedPois.Contains(ev.PoiV1))
                    continue;
                if (ev.Template == 1008 && ev.WaveGroups.Contains(enemy.Group))
                {
                    int alive = units.Values.Count(u => u.Enemy && ev.WaveGroups.Contains(u.Group) && !deadEnemies.Contains(u.Id));
                    if (alive == 0)
                        FinishWavePoi(ev, frame, packets);
                }
                else if (activeWaveEvents.TryGetValue(ev.PoiV1, out int waveIdx) && waveIdx < ev.WaveGroups.Count && ev.WaveGroups[waveIdx] == enemy.Group)
                {
                    int alive = units.Values.Count(u => u.Enemy && u.Group == enemy.Group && !deadEnemies.Contains(u.Id));
                    packets.Add(Update(frame, WaveProgressComp(ev.PoiV1, waveIdx, alive)));
                    if (alive == 0)
                    {
                        int nextWave = waveIdx + 1;
                        if (nextWave < ev.WaveGroups.Count)
                        {
                            activeWaveEvents[ev.PoiV1] = nextWave;
                            var comps = new List<PbW>();
                            int spawned = SpawnWaveGroup(ev.WaveGroups[nextWave], frame, comps);
                            if (ev.WaveCueState != 0 && ev.TriggerCfg != 0
                                && units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == ev.TriggerCfg) is { } beacon && beacon.State != ev.WaveCueState)
                            {
                                uint prevSt = beacon.State;
                                beacon.State = ev.WaveCueState;
                                comps.Add(Comp(22, IobjStateChange(beacon.Id, prevSt, ev.WaveCueState)));
                            }
                            if (spawned > 0)
                                comps.Add(WaveProgressComp(ev.PoiV1, nextWave, spawned));
                            if (comps.Count > 0)
                                packets.Add(Update(frame, comps.ToArray()));
                            if (spawned == 0)
                                FinishWavePoi(ev, frame, packets);
                        }
                        else
                        {
                            FinishWavePoi(ev, frame, packets);
                        }
                    }
                }
            }
        }

        private static bool MatchesFilterClause(string filter, string prefix, uint value)
        {
            if (string.IsNullOrEmpty(filter))
                return false;
            string needle = value.ToString();
            foreach (string clause in filter.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = clause.IndexOf(':');
                if (colon <= 0 || clause[..colon] != prefix) continue;
                foreach (string item in clause[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    if (item == needle)
                        return true;
            }
            return false;
        }

        private void OnPoiCompleted(uint poiId, uint frame, List<(ushort, byte[])> packets)
        {
            var conds = RawTables.ById("EsTargetConditionData");
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in q.Order)
                {
                    if (!conds.TryGetValue(tid, out PbMsg? c) || c.U(2) != 11) continue;
                    if (c.U(3) == poiId)
                        AdvanceQuestTarget(qid, q, tid, frame, packets);
                }
            }
        }

        private void OnActionCondition(uint actionKind, uint arg, uint frame, List<(ushort, byte[])> packets)
        {
            var conds = RawTables.ById("EsTargetConditionData");
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in q.Order)
                {
                    if (!conds.TryGetValue(tid, out PbMsg? c) || c.U(2) != 201) continue;
                    if (c.U(3) != actionKind) continue;
                    if (c.U(4) != 0 && c.U(4) != arg) continue;
                    AdvanceQuestTarget(qid, q, tid, frame, packets);
                }
            }
        }

        private void OnSwitchHeroQuest(uint frame, List<(ushort, byte[])> packets)
        {
            var conds = RawTables.ById("EsTargetConditionData");
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in q.Order)
                {
                    if (!conds.TryGetValue(tid, out PbMsg? c) || c.U(2) != 203) continue;
                    AdvanceQuestTarget(qid, q, tid, frame, packets);
                }
            }
        }

        private void CheckAttrQuestConditions(uint frame, List<(ushort, byte[])> packets)
        {
            var conds = RawTables.ById("EsTargetConditionData");
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in q.Order)
                {
                    if (!conds.TryGetValue(tid, out PbMsg? c) || c.U(2) != 204) continue;
                    uint attrId = (uint)c.U(3);
                    uint goal = (uint)Math.Max(1, c.U(7));
                    if (q.Steps.GetValueOrDefault(tid) >= goal) continue;
                    long maxAttr = attrId switch { 1005 => attrs.GetValueOrDefault(5004u, 100000), 1003 => attrs.GetValueOrDefault(5003u, 50000), _ => attrs.GetValueOrDefault(3001u, 25000) };
                    long pct = maxAttr > 0 ? attrs.GetValueOrDefault(attrId) * 100 / maxAttr : 0;
                    if (pct >= goal)
                        CompleteQuestTarget(qid, q, tid, frame, packets);
                }
            }
        }

        private void OnItemObtained(uint itemCfg, uint sourceCfg, uint frame, List<(ushort, byte[])> packets)
        {
            var conds = RawTables.ById("EsTargetConditionData");
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in q.Order)
                {
                    if (q.Steps.GetValueOrDefault(tid) != 0) continue;
                    if (!conds.TryGetValue(tid, out PbMsg? c) || c.U(2) != 2) continue;
                    if (c.U(3) != itemCfg) continue;
                    ulong reqSrc = c.U(4);
                    if (reqSrc != 0 && reqSrc != ulong.MaxValue && sourceCfg != 0 && reqSrc != sourceCfg)
                        continue;
                    CompleteQuestTarget(qid, q, tid, frame, packets);
                    break;
                }
            }
        }

        private void OnSkillCast(uint skillId, uint frame, List<(ushort, byte[])> packets)
        {
            // Special equipment activation (Slot 3: 3054001 NVG, 3054002 Speed Boots, 3054003..3054005 Disguise Masks) wears gadget durability
            if (Profile.Equip.Count > 3 && Profile.Equip[3] is { HasDur: true, DurCur: > 0 } spEquip
                && skillId == spEquip.Cfg && frame != lastSpecialEquipWearFrame)
            {
                lastSpecialEquipWearFrame = frame;
                const uint gadgetWear = 1500u;
                spEquip.DurCur = spEquip.DurCur > gadgetWear ? spEquip.DurCur - gadgetWear : 0;
                packets.Add(Update(frame, Comp(4, new PbW().M(1, new PbW().V(1, 3).M(2, spEquip.Write())))));
            }
            // Groza / healing skill 100911 grants 7s HoT buff 310091101 (+2200 HP/s, observed in stage 2012)
            if (skillId == 100911)
            {
                uint expire = frame + 140;
                activeHots.RemoveAll(h => h.BuffId == 310091101);
                activeHots.Add((310091101, expire, 2200, frame + TicksPerSecond));
                packets.Add(Update(frame, Comp(17, new PbW().M(13, new PbW().V(1, 310091101).V(2, 1)
                    .M(3, new PbW().V(2, 7000).V(4, frame).V(5, expire).V(7, 1)).V(5, 1001)))));
            }
            var conds = RawTables.ById("EsTargetConditionData");
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in q.Order)
                {
                    if (!conds.TryGetValue(tid, out PbMsg? c)) continue;
                    uint goal = (uint)Math.Max(1, c.U(7));
                    uint cur = q.Steps.GetValueOrDefault(tid);
                    if (cur >= goal) continue;
                    if (c.U(2) == 202 && (skillId == c.U(3) || skillId / 10 == c.U(3)))
                        CompleteQuestTarget(qid, q, tid, frame, packets);
                    else if (c.U(2) == 17 && (skillId == 100151 || skillId == 1009131 || skillId == 100911)
                        && units.Values.Any(u => u.Enemy && u.Depot == c.U(3) && !deadEnemies.Contains(u.Id)))
                        AdvanceQuestTarget(qid, q, tid, frame, packets);
                }
            }
        }

        private void AdvanceQuestTarget(uint questId, DQuest quest, uint targetId, uint frame, List<(ushort, byte[])> packets)
        {
            uint goal = (uint)Math.Max(1, RawTables.ById("EsTargetConditionData").GetValueOrDefault((ulong)targetId)?.U(7) ?? 1);
            uint next = Math.Min(goal, quest.Steps.GetValueOrDefault(targetId) + 1);
            quest.Steps[targetId] = next;
            var comps = new List<PbW>();
            if (next >= goal)
            {
                if (RawTables.ById("EsQuestTargetData").TryGetValue(targetId, out PbMsg? trow))
                    foreach (ulong eid in trow.Nums(6))
                        if (eid != 0)
                            ExecuteTargetEffect(questId, (uint)eid, frame, comps);
                int idx = quest.Order.IndexOf(targetId);
                if (idx >= 0 && idx + 1 < quest.Order.Count)
                    RunTargetActivationEffects(questId, quest.Order[idx + 1], frame, comps);
            }
            comps.Add(Comp(14, new PbW().M(1, DarkovQuests.Write(questId, quest))));
            packets.Add(Update(frame, comps.ToArray()));
        }

        private void CompleteQuestTarget(uint questId, DQuest quest, uint targetId, uint frame, List<(ushort, byte[])> packets)
        {
            if (quest.Steps.GetValueOrDefault(targetId) != 0)
                return;
            uint goal = (uint)Math.Max(1, RawTables.ById("EsTargetConditionData").GetValueOrDefault((ulong)targetId)?.U(7) ?? 1);
            quest.Steps[targetId] = goal;
            var comps = new List<PbW>();
            if (RawTables.ById("EsQuestTargetData").TryGetValue(targetId, out PbMsg? trow))
                foreach (ulong eid in trow.Nums(6))
                    if (eid != 0)
                        ExecuteTargetEffect(questId, (uint)eid, frame, comps);

            int idx = quest.Order.IndexOf(targetId);
            if (idx >= 0 && idx + 1 < quest.Order.Count)
                RunTargetActivationEffects(questId, quest.Order[idx + 1], frame, comps);

            comps.Add(Comp(14, new PbW().M(1, DarkovQuests.Write(questId, quest))));
            packets.Add(Update(frame, comps.ToArray()));
        }

        private void RunTargetActivationEffects(uint questId, uint targetId, uint frame, List<PbW> comps)
        {
            if (!RawTables.ById("EsQuestTargetData").TryGetValue(targetId, out PbMsg? trow))
                return;
            foreach (ulong eid in trow.Nums(5))
                if (eid != 0)
                    ExecuteTargetEffect(questId, (uint)eid, frame, comps);
        }

        private void ExecuteTargetEffect(uint questId, uint effectId, uint frame, List<PbW> comps)
        {
            if (!RawTables.ById("EsTargetEffectData").TryGetValue(effectId, out PbMsg? row))
                return;
            uint type = (uint)row.U(2);
            string p3 = row.Str(3);
            string p4 = row.Str(4);
            switch (type)
            {
                case 1 when uint.TryParse(p3, out uint iobjCfg):
                {
                    var qPairs = string.IsNullOrEmpty(p4) ? [] : ParseItemPairs(p4);
                    if (qPairs.Count > 0)
                        RegisterGuaranteedIobjItems(row);
                    DUnit? existing = units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == iobjCfg);
                    if (existing is not null)
                    {
                        if (qPairs.Count > 0)
                        {
                            existing.State = 103;
                            existing.Container = qPairs.Select(p => (DItem?)new DItem { Uid = Profile.NewUid(), Cfg = p.Cfg, Count = p.Count }).ToList();
                            comps.Add(Comp(9, new PbW().M(1, existing.WriteIobj())));
                        }
                        break;
                    }
                    if (World.BuildDynamicIobj(iobjCfg, frame) is { } created)
                    {
                        if (qPairs.Count > 0)
                        {
                            created.State = 103;
                            created.Container = qPairs.Select(p => (DItem?)new DItem { Uid = Profile.NewUid(), Cfg = p.Cfg, Count = p.Count }).ToList();
                        }
                        units[created.Id] = created;
                        comps.Add(Comp(9, new PbW().M(1, created.WriteIobj())));
                    }
                    break;
                }
                case 2 when uint.TryParse(p3, out uint kind):
                {
                    string[] parts = p4.Split(',', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 1 && uint.TryParse(parts[0], out uint itemCfg))
                    {
                        uint cnt = parts.Length >= 2 && uint.TryParse(parts[1], out uint c) ? c : 1u;
                        if (units.Values.FirstOrDefault(u => !u.Enemy && (u.Kind == kind || u.Cfg == kind)) is { } box)
                        {
                            box.Container = [new DItem { Uid = Profile.NewUid(), Cfg = itemCfg, Count = cnt }];
                            comps.Add(Comp(9, new PbW().M(1, box.WriteIobj())));
                        }
                    }
                    break;
                }
                case 4 when uint.TryParse(p3, out uint spawnGroup):
                {
                    var spawned = World.BuildDynamicEnemyGroup(spawnGroup, frame, rng);
                    if (spawned.Count > 0)
                    {
                        var enemiesMsg = new PbW();
                        foreach (DUnit e in spawned)
                        {
                            units[e.Id] = e;
                            enemiesMsg.M(1, e.WriteEnemy());
                        }
                        comps.Add(Comp(8, enemiesMsg));
                        foreach (DUnit e in spawned)
                            comps.Add(Comp(11, UnitAttrsMessage(e.Id)));
                    }
                    break;
                }
                case 5 when uint.TryParse(p3, out uint stageId) && uint.TryParse(p4, out uint avgId):
                    comps.Add(Comp(29, new PbW().Packed(1, [questId, 5UL, stageId, avgId])));
                    break;
                case 9 when uint.TryParse(p3, out uint rmCfg):
                {
                    var rmIds = units.Values.Where(u => !u.Enemy && u.Cfg == rmCfg).Select(u => (ulong)u.Id).ToList();
                    if (rmIds.Count > 0)
                        comps.Add(Comp(7, new PbW().Packed(1, rmIds)));
                    break;
                }
                case 12:
                    RegisterGuaranteedDrop(row);
                    break;
                case 6 or 13 or 16 when uint.TryParse(p3, out uint presetId):
                    RecruitPresetHero(presetId, type, frame, comps);
                    break;
                case 14 when ulong.TryParse(p3, out ulong poiV1):
                    comps.Add(Comp(29, new PbW().Packed(1, [questId, 14UL, poiV1])));
                    break;
                case 15 when uint.TryParse(p3, out uint rmGroup):
                {
                    var rmIds = units.Values.Where(u => u.Enemy && u.Group == rmGroup && !deadEnemies.Contains(u.Id)).Select(u => (ulong)u.Id).ToList();
                    foreach (ulong rid in rmIds)
                        deadEnemies.Add((uint)rid);
                    if (rmIds.Count > 0)
                        comps.Add(Comp(7, new PbW().Packed(1, rmIds)));
                    break;
                }
                case 17 when ulong.TryParse(p3, out ulong enemyDepot) && uint.TryParse(p4, out uint buffId):
                {
                    // EsTargetEffectData type 17 removes a blocking/dormant buff from a target enemy depot
                    // (e.g. 1220013 removes 361691701 from 616909 depot 10010239 once Nest Heart Fortress gate 122004 is unlocked).
                    if (units.Values.FirstOrDefault(u => u.Enemy && u.Depot == enemyDepot && !deadEnemies.Contains(u.Id)) is { } target)
                    {
                        comps.Add(Comp(41, new PbW().V(1, target.Id).Packed(2, [buffId])));
                        var ua = UnitAttrs(target.Id);
                        var cleared = new List<uint>();
                        foreach ((uint aid, long val) in BuffAttrModifiers(buffId))
                        {
                            long cur = ua.GetValueOrDefault(aid);
                            if (cur != 0)
                            {
                                ua[aid] = Math.Max(0, cur - val);
                                cleared.Add(aid);
                            }
                        }
                        if (cleared.Count > 0)
                            comps.Add(Comp(11, UnitAttrsMessage(target.Id, cleared)));
                    }
                    break;
                }
                case 18:
                {
                    long[] dest = RawTables.Numbers(p3);
                    if (dest.Length >= 3)
                    {
                        playerPos = (dest[0], dest[1], dest[2]);
                        comps.Add(Comp(46, new PbW().M(1, new PbW().S(4, dest[0]).S(5, dest[1]).S(6, dest[2])).V(2, 1)));
                    }
                    break;
                }
            }
        }

        /// <summary>
        /// Mid-match doll recruitment (<c>EsTargetEffectData</c> type 13 permanent recruit e.g. Colphne <c>1017001</c> &amp; Leva <c>1211001</c>,
        /// or type 16 trial doll e.g. <c>1015002</c> / <c>1034001</c>): adds the doll via <c>Comp 32</c> + buffs (<c>Comp 17</c>) + preset armor to bag (<c>Comp 3</c>)
        /// + ammo/backpack supply box (<c>Comp 9</c>, verified Mobile #15 L19917..19927).
        /// </summary>
        private void RecruitPresetHero(uint presetId, uint effectType, uint frame, List<PbW> comps)
        {
            if (!RawTables.ById("DarkovPresetCharacterData").TryGetValue(presetId, out PbMsg? row))
                return;
            uint heroId = row.U(2) != 0 ? (uint)row.U(2) : 1017u;
            if (roomHeroes.Any(h => h.HeroId == heroId))
                return;
            bool isTrial = effectType == 16 || row.U(19) == 1;
            uint weaponCfg = row.U(5) != 0 ? (uint)row.U(5) : DarkovProfile.DefaultGearForHero(heroId).WeaponCfg;
            uint ammoCfg = row.U(17) != 0 ? (uint)row.U(17) : DarkovProfile.DefaultAmmoForWeapon(weaponCfg);
            uint magSize = DarkovProfile.MagSizeForWeapon(weaponCfg);
            uint durMax = (uint)(RawTables.ById("EsItemData").GetValueOrDefault(weaponCfg)?.U(13) ?? 45000ul);
            if (durMax == 0) durMax = 45000u;
            var hero = new DHero
            {
                HeroId = heroId,
                WeaponUid = Profile.NewUid(),
                WeaponCfg = weaponCfg,
                WeaponLevel = (uint)Math.Max(1, row.U(6)),
                WeaponDurCur = durMax,
                WeaponDurMax = durMax,
                AmmoCfg = ammoCfg,
                Magazine = new DItem { Uid = Profile.NewUid(), Cfg = ammoCfg, Count = magSize },
            };
            roomHeroes.Add(hero);
            if (isTrial)
                trialHeroIds.Add(heroId);
            else
                recruitedHeroIds.Add(heroId);

            foreach (ulong buff in row.Nums(18))
            {
                comps.Add(Comp(17, new PbW().M(13, new PbW().V(1, buff).V(2, 1)
                    .M(3, new PbW().V(2, ulong.MaxValue).V(4, frame)).Packed(4, [heroId]).V(5, 1001))));
            }
            uint passiveBuff = 310002101 + (heroId % 1000) * 10000;
            comps.Add(Comp(17, new PbW().M(13, new PbW().V(1, passiveBuff).V(2, 1)
                .M(3, new PbW().V(2, ulong.MaxValue).V(4, frame).V(7, 1)).V(5, 1001))));

            // Verified Mobile #15 L19922 & L19926: preset helmet (f9) & vest (f10) go into player's Bag via Comp 3 (or overflow to supply box 1006);
            // supply box 1006 (V1=1036+wl) holds preset backpack (f11) + ammo (ammoCfg x90 + x30).
            var supplyItems = new List<DItem?>();
            uint backpackCfg = (uint)row.U(11);
            if (backpackCfg != 0)
                supplyItems.Add(new DItem { Uid = Profile.NewUid(), Cfg = backpackCfg, Count = 1 });
            supplyItems.Add(new DItem { Uid = Profile.NewUid(), Cfg = ammoCfg, Count = 90 });
            supplyItems.Add(new DItem { Uid = Profile.NewUid(), Cfg = ammoCfg, Count = 30 });

            var grantedBagSlots = new List<PbW>();
            foreach (uint gearCfg in new[] { (uint)row.U(9), (uint)row.U(10) })
            {
                if (gearCfg == 0) continue;
                if (!AddItemToBagInRoom(gearCfg, 1, grantedBagSlots))
                {
                    uint gDur = (uint)(RawTables.ById("EsItemData").GetValueOrDefault(gearCfg)?.U(13) ?? 0ul);
                    supplyItems.Add(new DItem { Uid = Profile.NewUid(), Cfg = gearCfg, Count = 1, DurCur = gDur, DurMax = gDur });
                }
            }

            uint supplyWl = Math.Clamp(Profile.WorldLevel, 1u, 6u);
            var supply = new DUnit
            {
                Id = World.NextId++, Cfg = 1006, X = playerPos.X, Y = playerPos.Y, Z = playerPos.Z, State = 103, V1 = 1036u + supplyWl, Dynamic = true, Frame = frame,
                Container = supplyItems,
            };
            units[supply.Id] = supply;
            comps.Add(Comp(9, new PbW().M(1, supply.WriteIobj())));
            comps.Add(Comp(32, WriteRoomHero(hero, isRecruited: !isTrial, isTrial: isTrial)));
            if (grantedBagSlots.Count > 0)
            {
                var bagDelta = new PbW();
                foreach (PbW slotUpdate in grantedBagSlots)
                    bagDelta.M(1, slotUpdate);
                comps.Add(Comp(3, bagDelta));
            }
            // Official server (Capture #4 f=21192499 & Mobile #15 L19925) refreshes HP/stamina/durability and sends full Comp 12 hero attrs for the recruited doll
            attrs[1001u] = attrs.GetValueOrDefault(3001u, 35000L);
            attrs[1002u] = attrs.GetValueOrDefault(5001u, 100000L);
            attrs[1003u] = attrs.GetValueOrDefault(5003u, 100000L);
            staminaExhausted = false;
            staminaFrac = 0;
            comps.Add(Comp(6, Attrs([1001u, 1002u, 1003u])));
            comps.Add(Comp(12, BuildHeroAttrsComp(hero)));
            UpdateWeightState(frame, comps);
        }

        // ------------------------------------------------------------------------------------------------------------------------------------------------
        // the end of the match
        // ------------------------------------------------------------------------------------------------------------------------------------------------

        public bool Win { get; private set; }
        public bool Committed { get; set; }

        /// <summary>The account level for an amount of experience: one level for each threshold of <c>EsLevel</c> (column 2, cumulative) reached.</summary>
        public static uint LevelFor(uint exp)
        {
            uint level = 1;
            foreach (PbMsg row in RawTables.Rows("EsLevelData").Where(r => r.U(1) >= 2).OrderBy(r => r.U(1)))
            {
                if (exp < row.U(2))
                    break;
                level = (uint)row.U(1);
            }

            return level;
        }

        /// <summary>The player leaves before reaching an exit.</summary>
        public List<(ushort, byte[])> Abandon()
        {
            var packets = new List<(ushort, byte[])>();
            if (Started && !Finished)
                Finish(false, Frame, packets);
            Finished = true;
            return packets;
        }

        /// <summary>
        /// Settles the match into the account: a win keeps what the player carries (backpack, equipment, ammunition) and gives experience; a loss
        /// takes the backpack and the equipment away.
        /// </summary>
        public void Settle(DarkovProfile account)
        {
            account.Normalize();
            if (Preset == 0 && Stage != 9002)
            {
                long capDelta = (long)Profile.Ammo.GetValueOrDefault(3041006u) - startingExplorationCurrency;
                if (capDelta != 0)
                    account.Ammo[3041006u] = (uint)Math.Max(0L, (long)account.Ammo.GetValueOrDefault(3041006u) + capDelta);
            }
            if (Win && Preset != 0)
            {
                account.Exp += (uint)(66 + Kills * 5);
                account.Level = Math.Max(account.Level, LevelFor(account.Exp));
                if (!account.Stages.TryGetValue(Stage, out DExplore? tutorial))
                    account.Stages[Stage] = tutorial = new DExplore { Since = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
                tutorial.Extractions++;
                tutorial.Flags |= 1;
            }
            else if (Preset != 0 || Stage == 9002)
            {
                // Tutorial rooms and Shooting Range (9002, verified in Capture #11 Room #7) never destroy bag/equip/durability or spawn a corpse on exit!
            }
            else if (Win)
            {
                account.Bag = Profile.Bag;
                account.BagLockedSlots = Profile.BagLockedSlots;
                account.SafeBox = Profile.SafeBox;
                account.Equip = Profile.Equip;
                account.QuickSlots = Profile.QuickSlots;
                foreach (uint cfg in Profile.GalleryItems)
                    account.RecordGallery(cfg);
                account.NextUid = Math.Max(account.NextUid, Profile.NextUid);
                uint gain = (uint)(66 + Kills * 5);
                account.Exp += gain;
                account.Level = Math.Max(account.Level, LevelFor(account.Exp));
                account.WeekQuestPoints += 30;
                foreach (DHero rh in roomHeroes)
                {
                    if (trialHeroIds.Contains(rh.HeroId))
                        continue;
                    bool newlyRecruited = recruitedHeroIds.Contains(rh.HeroId) && !account.Heroes.Any(h => h.HeroId == rh.HeroId);
                    DHero target = account.EnsureHero(rh.HeroId, rh.WeaponCfg, rh.AmmoCfg);
                    if (newlyRecruited)
                    {
                        target.WeaponUid = rh.WeaponUid;
                        target.WeaponCfg = rh.WeaponCfg;
                        target.WeaponDurMax = rh.WeaponDurMax;
                    }
                    target.WeaponLevel = Math.Max(target.WeaponLevel, rh.WeaponLevel);
                    target.WeaponDurCur = rh.WeaponDurCur;
                    target.Magazine = rh.Magazine?.Clone();
                    target.Attachments = rh.Attachments.Select(a => a?.Clone()).ToList();
                    target.AmmoCfg = rh.AmmoCfg;
                    target.Exp += Math.Max(10u, gain / 2);
                }
                if (deathCorpseLooted || account.LastDeathStage == Stage)
                {
                    account.LastDeathStage = 0;
                    account.LastDeathPos = null;
                    account.LastDeathLoot = [];
                }
                if (roomHeroes.FirstOrDefault(h => h.HeroId == account.Hero) is { } mainHero)
                    account.HeroHp = mainHero.WeaponDurCur;
                if (!account.Stages.TryGetValue(Stage, out DExplore? progress))
                    account.Stages[Stage] = progress = new DExplore { Since = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
                progress.Extractions++;
                SaveExploration(progress);
                foreach ((uint id, DQuest quest) in Profile.Quests)
                {
                    if (!account.Quests.TryGetValue(id, out DQuest? current) || current.Claimed)
                        continue;
                    foreach ((uint target, uint progressValue) in quest.Steps)
                    {
                        if (progressValue > current.Steps.GetValueOrDefault(target)
                            && DarkovQuests.ConditionFor(target) is { } condition
                            && condition.U(2) is not (5 or 102 or 104 or 106 or 113 or 116))
                            current.Steps[target] = progressValue;
                    }
                }
                account.TotalExtractedValue += extractedValueThisRun;
                var itemsTbl = RawTables.ById("ItemData");
                foreach (DItem? it in Profile.Bag.Concat(Profile.SafeBox))
                {
                    if (it is null || it.Cfg / 1000000 != 306) continue;
                    ulong r = itemsTbl.GetValueOrDefault(it.Cfg)?.U(9) ?? 0;
                    if (r >= 2) account.ModsLootedR2 += it.Count;
                    if (r >= 3) account.ModsLootedR3 += it.Count;
                    if (r >= 4) account.ModsLootedR4 += it.Count;
                    if (r >= 5) account.ModsLootedR5 += it.Count;
                }
            }
            else
            {
                // Verified in Capture #11 Room #10 -> Room #11 Comp 9 (corpse box Cfg=1002):
                // Death drops backpack items + equipped gear + equipped weapon mods + chambered magazine ammo into LastDeathLoot,
                // while preserving hero base weapons, SafeBox, and warehouse items!
                account.SafeBox = Profile.SafeBox;
                account.BagLockedSlots = Profile.BagLockedSlots;
                foreach (uint cfg in Profile.GalleryItems)
                    account.RecordGallery(cfg);
                var dropped = new List<DItem?>();
                foreach (DItem? it in Profile.Bag)
                    if (it is not null && it.Count > 0) dropped.Add(it.Clone());
                foreach (DItem? it in Profile.Equip)
                    if (it is not null && it.Count > 0) dropped.Add(it.Clone());
                foreach (DHero rh in roomHeroes)
                {
                    if (trialHeroIds.Contains(rh.HeroId))
                        continue;
                    bool newlyRecruited = recruitedHeroIds.Contains(rh.HeroId) && !account.Heroes.Any(h => h.HeroId == rh.HeroId);
                    DHero target = account.EnsureHero(rh.HeroId, rh.WeaponCfg, rh.AmmoCfg);
                    if (newlyRecruited)
                    {
                        target.WeaponUid = rh.WeaponUid;
                        target.WeaponCfg = rh.WeaponCfg;
                        target.WeaponDurMax = rh.WeaponDurMax;
                    }
                    target.WeaponLevel = Math.Max(target.WeaponLevel, rh.WeaponLevel);
                    target.WeaponDurCur = rh.WeaponDurCur;
                    target.AmmoCfg = rh.AmmoCfg;
                    for (int ai = 0; ai < rh.Attachments.Count; ai++)
                    {
                        if (rh.Attachments[ai] is { Count: > 0 } mod)
                            dropped.Add(mod.Clone());
                        if (ai < target.Attachments.Count)
                            target.Attachments[ai] = null;
                    }
                    if (rh.Magazine is { Count: > 0 } mag)
                        dropped.Add(mag.Clone());
                    target.Magazine = null;
                }
                account.LastDeathLoot = dropped;
                account.Bag = [];
                account.Equip = [null, null, null, null];
                account.NextUid = Math.Max(account.NextUid, Profile.NextUid);
                account.LastDeathStage = Stage;
                account.LastDeathPos = [playerPos.X, playerPos.Y, playerPos.Z];
                account.Exp += Math.Max(1u, (uint)Kills);
                account.Level = Math.Max(account.Level, LevelFor(account.Exp));
                if (collectedIobjs.Count > 0 || persistentIobjStates.Count > 0 || completedPois.Count > 0 || supplyCount > 0 || puzzleCount > 0 || riddleCount > 0 || strongholdCount > 0 || greenBallCount > 0 || teleportCount > 0)
                {
                    if (!account.Stages.TryGetValue(Stage, out DExplore? progress))
                        account.Stages[Stage] = progress = new DExplore { Since = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
                    SaveExploration(progress);
                }
            }

            if (Preset == 0 && Stage != 9002)
            {
                account.TotalContainersOpened += containersOpened;
                account.TotalStoreBuys += blackstoreBuysThisRun;
                account.Depth5SheepLizardKills += sheepLizardKillsThisRun;
                foreach ((uint hid, uint k) in heroKillsThisRun)
                {
                    if (k == 0) continue;
                    bool qualifies = (hid == 1009 && account.WorldLevel >= 4)
                                  || (hid == 1056 && account.WorldLevel >= 5)
                                  || (hid == 1015 && account.WorldLevel >= 6);
                    if (qualifies)
                        account.HeroDepthKills[hid] = account.HeroDepthKills.GetValueOrDefault(hid) + k;
                }
            }

            account.Normalize();
        }

        private void SaveExploration(DExplore progress)
        {
            progress.Supplies = Math.Max(progress.Supplies, supplyCount);
            progress.Bosses = Math.Max(progress.Bosses, bossCount);
            progress.Teleports = Math.Max(progress.Teleports, teleportCount);
            progress.Puzzles = Math.Max(progress.Puzzles, puzzleCount);
            progress.Riddles = Math.Max(progress.Riddles, riddleCount);
            progress.Strongholds = Math.Max(progress.Strongholds, strongholdCount);
            progress.GreenBalls = Math.Max(progress.GreenBalls, greenBallCount);
            foreach (uint cfg in collectedIobjs)
                if (!progress.CollectedIobjs.Contains(cfg))
                    progress.CollectedIobjs.Add(cfg);
            foreach ((uint cfg, uint st) in persistentIobjStates)
                progress.PersistentIobjStates[cfg] = st;
            foreach (ulong pv1 in completedPois)
                if (!progress.CompletedPois.Contains(pv1))
                    progress.CompletedPois.Add(pv1);
            progress.Flags = Math.Max(progress.Flags | 1u,
                progress.Supplies + progress.Bosses + progress.Teleports + progress.Puzzles + progress.Riddles + progress.Strongholds + progress.SideQuests + progress.Extractions + progress.GreenBalls);
        }

        /// <summary>The client ends a tutorial room via message 26114.</summary>
        public void CompleteTutorial()
        {
            if (Finished)
                return;
            var packets = new List<(ushort, byte[])>();
            Finish(true, Frame, packets);
        }

        private void Finish(bool win, uint frame, List<(ushort, byte[])> packets, DUnit? exit = null)
        {
            Finished = true;
            Win = win;
            if (win)
            {
                var itemTbl = RawTables.ById("EsItemData");
                long extractedVal = 0;
                foreach (DItem? it in Profile.Bag.Concat(Profile.SafeBox))
                {
                    if (it is null || it.Count == 0) continue;
                    extractedVal += (long)(itemTbl.GetValueOrDefault(it.Cfg)?.U(9) ?? 0) * it.Count;
                }
                extractedValueThisRun = (uint)Math.Clamp(extractedVal, 0, uint.MaxValue);
                DarkovQuests.CompleteOnExtraction(Profile, Stage, extractedValueThisRun);
                if (DarkovQuests.Component(Profile) is { } questState)
                    packets.Add(Update(frame, Comp(14, questState)));
                // official server pushes comp 25 {1: {1: 8, 2: 1}} on the room channel when extraction succeeds
                packets.Add(Update(frame, Comp(25, new PbW().M(1, new PbW().V(1, 8).V(2, 1)))));
            }

            long seconds = Math.Max(1, (Frame - loadedFrame) / TicksPerSecond);
            bool safeExit = win || Stage == 9002;
            uint exp = Preset == 0 && Stage != 9002 ? (win ? (uint)(66 + Kills * 5) : Math.Max(1u, (uint)Kills)) : 0;
            var finished = new PbW().V(1, win ? 1UL : 2UL);
            if (Preset == 0 && Profile.Exp != 0)
                finished.V(3, Profile.Exp);
            if (exp != 0)
                finished.V(4, exp);
            // Official SC_DarkovFinished (26014): win or shooting-range exit => f5=2, f6=activeHeroId; defeat => f5=1, f6=killerEnemyCfg
            finished.V(5, safeExit ? 2UL : 1UL).V(6, safeExit ? activeHeroId : (lastKillerCfg != 0 ? lastKillerCfg : activeHeroId));
            if (exp != 0)
            {
                uint heroGain = win ? Math.Max(10u, exp / 2) : Math.Max(1u, exp);
                foreach (DHero h in roomHeroes)
                {
                    var he = new PbW().V(1, h.HeroId);
                    if (h.Exp != 0) he.V(2, h.Exp);
                    he.V(3, h.Exp + heroGain);
                    finished.M(7, he);
                }
            }
            finished.V(9, Stage);
            foreach (DHero h in roomHeroes)
            {
                var heroSnap = new PbW().V(1, h.HeroId).M(3, h.WriteWeapon());
                for (int i = 0; i < 4; i++)
                {
                    DItem? att = i < h.Attachments.Count ? h.Attachments[i] : null;
                    heroSnap.M(8, att is null ? new PbW() : att.Write());
                }
                if (h.Magazine is { Count: > 0 })
                    heroSnap.M(9, h.Magazine.Write());
                if (Preset != 1009003 && h.AmmoCfg != 0)
                    heroSnap.V(10, h.AmmoCfg);
                heroSnap.V(11, h.WeaponUid);
                if (trialHeroIds.Contains(h.HeroId))
                    heroSnap.V(15, 2);
                else if (recruitedHeroIds.Contains(h.HeroId))
                    heroSnap.V(15, 1);
                else if (Preset != 0)
                    heroSnap.V(13, Preset);
                else if (h.Exp != 0)
                    heroSnap.V(12, h.Exp);
                finished.M(10, heroSnap);
            }
            finished.V(11, (ulong)seconds);
            // SC_DarkovFinished (26014) is pushed on the main (lobby) connection by DarkovRawHandler.Commit, matching the official server
            FinishedPayload = finished.ToArray();
        }

        // ------------------------------------------------------------------------------------------------------------------------------------------------
        // building blocks
        // ------------------------------------------------------------------------------------------------------------------------------------------------

        /// <summary>One component of a room update: a message holding the single field <paramref name="field"/>.</summary>
        private static PbW Comp(int field, PbW? payload, ulong value = 0) =>
            payload is null ? new PbW().V(field, value) : new PbW().M(field, payload);

        private (ushort, byte[]) Update(params PbW[] comps) => Update(Frame, comps);

        private (ushort, byte[]) Update(uint frame, params PbW[] comps)
        {
            var delta = new PbW();
            foreach (PbW comp in comps)
                delta.M(2, comp);
            delta.V(3, frame);
            return (MsgUpdate, new PbW().V(1, RoomId).M(2, delta).ToArray());
        }

        private static IEnumerable<PbW> Chunk(IEnumerable<PbW> items, int size)
        {
            PbW? current = null;
            int count = 0;
            foreach (PbW item in items)
            {
                current ??= new PbW();
                current.M(1, item);
                if (++count == size)
                {
                    yield return current;
                    current = null;
                    count = 0;
                }
            }

            if (current is not null)
                yield return current;
        }

        private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        public IReadOnlyDictionary<uint, DUnit> Units => units;

        /// <summary>Adds (or replaces) a unit with an id chosen by the caller: used by the replay test that plays the recorded operations against the official world.</summary>
        public void AdoptAttrs(uint id, Dictionary<uint, long> set) => unitAttrs[id] = set;

        public void Adopt(DUnit unit)
        {
            units[unit.Id] = unit;
            World.NextId = Math.Max(World.NextId, unit.Id + 1);
        }
    }
}
