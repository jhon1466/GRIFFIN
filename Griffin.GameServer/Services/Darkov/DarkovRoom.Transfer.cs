namespace Griffin.GameServer.Services.Darkov
{
    // A raid can contain more than one scene. Keep the same room and player, including
    // damage, item instances, selected hero, one-use passives and the session clock.
    public sealed partial class DarkovRoom
    {
        private bool loadingDestination;
        private uint sceneLoadedFrame;
        private readonly Dictionary<uint, DExplore> previousStages = [];
        private (uint Stage, List<DItem?> Remaining)? previousCorpse;

        private void EnterMine(DUnit portal, uint frame, List<(ushort, byte[])> packets)
        {
            if (loadingDestination || Suspended || Finished || Preset != 0 || Stage != 1001 ||
                portal.Cfg != 10015398 || portal.State != 240 || portal.Kind != 344)
                return;

            // Resolve the route from the stage table, never from arbitrary client coordinates.
            string[] route = portal.Param.Split(';');
            if (route.Length != 2 || !uint.TryParse(route[0], out uint stage) || stage != 1002 ||
                !uint.TryParse(route[1], out uint spawn) || spawn != 10020001)
                return;
            var gate = units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == 10015397);
            if (gate is not { State: 315 }) return;

            uint variant = DarkovStages.Variant(stage, Profile.WorldLevel, rng);
            if (!RawTables.Rows("EsPlayerSpawnV1Data").Any(x => x.U(2) == spawn &&
                x.U(3) == variant && RawTables.Numbers(x.Str(4)).Length >= 3))
                return;
            var destination = DarkovWorld.Build(stage, variant, spawn, rng, World.NextId);
            if (destination.SpawnPoi != spawn || destination.Units.Count == 0) return;

            // Resolve target 130101 on the source map. Its progress is included in
            // the destination's initial quest snapshot, not a lobby settlement.
            OnIobjInteract(portal, frame, []);
            var explored = new DExplore();
            SaveExploration(explored);
            previousStages[Stage] = explored;
            if (deathCorpseUnitId != 0 && units.TryGetValue(deathCorpseUnitId, out var corpse)
                && corpse.Container is { } contents)
                previousCorpse = (Stage, contents.Where(i => i is { Count: > 0 }).Select(i => (DItem?)i!.Clone()).ToList());

            ClearScene();
            Stage = stage;
            World = destination;
            PrepareMineClimate();
            playerPos = World.Spawn;
            playerYaw = 0;
            AttachScene();
            InitQuestGuaranteedDrops();
            loadingDestination = true;
            var transfer = new PbW().V(1, RoomId).V(2, Stage).V(3, 1).M(4, PlayerLoadout());
            packets.Add(Update(frame, Comp(39, transfer)));
        }

        private void ClearScene()
        {
            units.Clear();
            npcs.Clear();
            blackstores.Clear();
            spawners.Clear();
            unitAttrs.Clear();
            deadEnemies.Clear();
            combatPositions.Clear();
            poiStartFrame.Clear();
            completedPois.Clear();
            pedalProgress.Clear();
            collectedIobjs.Clear();
            persistentIobjStates.Clear();
            openedSupplyUnits.Clear();
            openedContainers.Clear();
            activeWaveEvents.Clear();
            guaranteedDrops.Clear();
            guaranteedIobjItems.Clear();
            // The mine's entities and timers are created by ActivateBatch after loading.
            activatedTargets.Clear();
            questCountdowns.Clear();
            pauseFlags.Clear();
            pauseStartFrame = 0;
            lastMoveState = 0;
            deathCorpseUnitId = 0;
            deathCorpseLooted = false;
            supplyCount = bossCount = teleportCount = puzzleCount = riddleCount = strongholdCount = greenBallCount = 0;
        }

        private void SettlePreviousStages(DarkovProfile account)
        {
            foreach (var (stage, state) in previousStages)
            {
                if (!account.Stages.TryGetValue(stage, out DExplore? saved))
                    account.Stages[stage] = saved = new DExplore { Since = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
                // Carry permanent discoveries even on loss. Never count a transfer as an extraction.
                saved.Supplies = Math.Max(saved.Supplies, state.Supplies);
                saved.Bosses = Math.Max(saved.Bosses, state.Bosses);
                saved.Teleports = Math.Max(saved.Teleports, state.Teleports);
                saved.Puzzles = Math.Max(saved.Puzzles, state.Puzzles);
                saved.Riddles = Math.Max(saved.Riddles, state.Riddles);
                saved.Strongholds = Math.Max(saved.Strongholds, state.Strongholds);
                saved.GreenBalls = Math.Max(saved.GreenBalls, state.GreenBalls);
                saved.Flags = Math.Max(saved.Flags, state.Flags);
                foreach (uint cfg in state.CollectedIobjs)
                    if (!saved.CollectedIobjs.Contains(cfg)) saved.CollectedIobjs.Add(cfg);
                foreach (var (cfg, st) in state.PersistentIobjStates) saved.PersistentIobjStates[cfg] = st;
                foreach (ulong poi in state.CompletedPois)
                    if (!saved.CompletedPois.Contains(poi)) saved.CompletedPois.Add(poi);
            }
            if (previousStages.Count != 0 && !account.Stages.ContainsKey(Stage))
                account.Stages[Stage] = new DExplore { Since = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
            if (Win && previousCorpse is { } old && account.LastDeathStage == old.Stage)
            {
                account.LastDeathLoot = old.Remaining;
                if (old.Remaining.Count == 0)
                {
                    account.LastDeathStage = 0;
                    account.LastDeathPos = null;
                }
            }
        }
    }
}
