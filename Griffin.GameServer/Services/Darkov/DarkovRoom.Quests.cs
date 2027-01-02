namespace Griffin.GameServer.Services.Darkov
{
    public sealed partial class DarkovRoom
    {
        private readonly HashSet<(uint Quest, uint Target)> activatedTargets = [];
        private readonly HashSet<uint> liveQuestTargets = [];
        private readonly Dictionary<(uint Quest, uint Target), uint> questCountdowns = [];
        private uint questClockFrame;

        private void MergeRaidQuests(DarkovProfile account)
        {
            foreach ((uint id, DQuest quest) in Profile.Quests)
            {
                if (quest.Claimed || !account.Quests.TryGetValue(id, out DQuest? saved) || saved.Claimed) continue;
                bool weekly = DarkovQuestRules.Weekly(id);
                if (weekly && (Profile.WorldLevel != account.WorldLevel || Profile.WeekQuestResetAt != account.WeekQuestResetAt))
                    continue;
                foreach ((uint target, uint value) in quest.Steps)
                {
                    if (!saved.Steps.TryGetValue(target, out uint previous) || value <= previous) continue;
                    if (DarkovQuests.ConditionFor(target) is not { } c || c.U(2) is 5 or 19 or 102 or 104 or 106 or 116)
                        continue;
                    // The post-defeat lobby snapshot keeps weekly kills. Do not infer
                    // analogous treatment for deliveries, extraction values or story steps.
                    if (!Win && !(weekly && c.U(2) == 1)) continue;
                    saved.Steps[target] = Math.Min(value, DarkovQuests.GoalOf(target));
                }
            }
        }

        private void AdvanceQuestClock(uint frame, List<(ushort, byte[])> packets)
        {
            if (frame <= questClockFrame) return;
            uint delta = frame - questClockFrame;
            questClockFrame = frame;
            if (pauseFlags.Count != 0 || questCountdowns.Count == 0) return;
            foreach (var (key, ticks) in questCountdowns.ToArray())
            {
                if (ticks > delta) { questCountdowns[key] = ticks - delta; continue; }
                questCountdowns.Remove(key);
                if (Profile.Quests.TryGetValue(key.Quest, out DQuest? q))
                    CompleteQuestTarget(key.Quest, q, key.Target, frame, packets);
            }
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
                    if (!DarkovQuestRules.OnStage(tid, Stage) || DarkovQuests.IsStepDone(tid, quest.Steps.GetValueOrDefault(tid))) continue;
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
            var q = DarkovQuestRules.NewQuest(row);
            roomQuests[questId] = q;

            var comps = new List<PbW>();
            ActivateBatch(questId, q, frame, comps);
            comps.Add(Comp(14, new PbW().M(1, DarkovQuests.Write(questId, q))));
            packets.Add(Update(frame, comps.ToArray()));
        }

        private void TriggerQuestTarget(PbMsg trig, uint frame, List<(ushort, byte[])> packets)
        {
            var args = trig.Nums(1);
            if (args.Count < 2)
                return;
            uint questId = (uint)args[0], targetId = (uint)args[1];
            DQuest? q = roomQuests.GetValueOrDefault(questId) ?? (Preset == 0 ? Profile.Quests.GetValueOrDefault(questId) : null);
            if (!DarkovQuestRules.AllowsTrigger(targetId) || liveQuestTargets.Contains(targetId)) return;
            if (q is null || !q.Steps.ContainsKey(targetId))
                return;
            CompleteQuestTarget(questId, q, targetId, frame, packets);
        }

        private void OnIobjInteract(DUnit unit, uint frame, List<(ushort, byte[])> packets)
        {
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in DarkovQuestRules.Current(qid, q, Stage))
                {
                    if (q.Steps.GetValueOrDefault(tid) != 0) continue;
                    if (DarkovQuests.ConditionFor(tid) is not { } c || c.U(2) != 3) continue;
                    if (c.U(3) == unit.Cfg)
                        CompleteQuestTarget(qid, q, tid, frame, packets);
                }
            }
        }

        private void CheckQuestHealthThreshold(DUnit unit, long hp, long maxHp, uint frame, List<(ushort, byte[])> packets)
        {
            // Both type-9 rows reference an enemy depot and a remaining-health percentage.
            if (Stage is not (1101 or 2006)) return;
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
                foreach (uint tid in DarkovQuestRules.Current(qid, q, Stage))
                    if (DarkovQuests.ConditionFor(tid) is { } c && c.U(2) == 9 && c.U(3) == unit.Depot
                        && c.U(4) is > 0 and <= 100 && (decimal)hp * 100 <= (decimal)maxHp * c.U(4))
                        CompleteQuestTarget(qid, q, tid, frame, packets);
        }

        private void OnContainerOpened(uint kind, uint frame, List<(ushort, byte[])> packets)
        {
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
                foreach (uint tid in DarkovQuestRules.Current(qid, q, Stage))
                    if (DarkovQuests.ConditionFor(tid) is { } c && c.U(2) == 4
                        && !DarkovQuestRules.ExitCondition(c) && c.Nums(3).Contains(kind))
                        AdvanceQuestTarget(qid, q, tid, frame, packets);
        }

        private void OnBlackstoreBuy(uint times, uint frame, List<(ushort, byte[])> packets)
        {
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
                foreach (uint tid in DarkovQuestRules.Current(qid, q, Stage))
                    if (DarkovQuests.ConditionFor(tid) is { } c && c.U(2) == 113 && c.U(3) == 102)
                        AdvanceQuestTarget(qid, q, tid, frame, packets, times);
        }

        private void OnEnemyKilled(DUnit enemy, uint skillId, uint frame, List<(ushort, byte[])> packets, bool headshot, PbMsg? at)
        {
            bool hasPosition = at != null && (at.Has(4) || at.Has(5) || at.Has(6));
            double dx = (double)(hasPosition ? at!.I(4) : enemy.X) - playerPos.X;
            double dy = (double)(hasPosition ? at!.I(5) : enemy.Y) - playerPos.Y;
            double dz = (double)(hasPosition ? at!.I(6) : enemy.Z) - playerPos.Z;
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                // Snapshot before dispatch. One kill cannot complete consecutive waves.
                foreach (uint tid in DarkovQuestRules.Current(qid, q, Stage))
                {
                    if (DarkovQuests.ConditionFor(tid) is not { } c) continue;
                    bool match = c.U(2) switch
                    {
                        1 => DarkovQuestRules.MatchesKill(c, enemy.Cfg, activeHeroId, ActiveHero, skillId, headshot, dx*dx + dy*dy + dz*dz),
                        8 => enemy.Group != 0 && c.U(3) == enemy.Group
                            && !units.Values.Any(u => u.Enemy && u.Group == enemy.Group && !deadEnemies.Contains(u.Id)),
                        _ => false
                    };
                    if (match) AdvanceQuestTarget(qid, q, tid, frame, packets);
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
                    if (alive == 0) BeginAvailableWave(ev, waveIdx + 1, frame, packets);
                }
            }
        }

        private void OnPoiCompleted(uint poiId, uint frame, List<(ushort, byte[])> packets)
        {
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in DarkovQuestRules.Current(qid, q, Stage))
                {
                    if (DarkovQuests.ConditionFor(tid) is not { } c || c.U(2) != 11) continue;
                    if (c.U(3) == poiId)
                        AdvanceQuestTarget(qid, q, tid, frame, packets);
                }
            }
        }

        private void OnActionCondition(uint actionKind, uint arg, uint frame, List<(ushort, byte[])> packets)
        {
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in DarkovQuestRules.Current(qid, q, Stage))
                {
                    if (DarkovQuests.ConditionFor(tid) is not { } c || c.U(2) != 201) continue;
                    if (c.U(3) != actionKind) continue;
                    if (c.U(4) != 0 && c.U(4) != arg) continue;
                    AdvanceQuestTarget(qid, q, tid, frame, packets);
                }
            }
        }

        private void OnSwitchHeroQuest(uint frame, List<(ushort, byte[])> packets)
        {
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in DarkovQuestRules.Current(qid, q, Stage))
                {
                    if (DarkovQuests.ConditionFor(tid) is not { } c || c.U(2) != 203) continue;
                    AdvanceQuestTarget(qid, q, tid, frame, packets);
                }
            }
        }

        private void CheckAttrQuestConditions(uint frame, List<(ushort, byte[])> packets)
        {
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in DarkovQuestRules.Current(qid, q, Stage))
                {
                    if (DarkovQuests.ConditionFor(tid) is not { } c || c.U(2) != 204) continue;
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
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in DarkovQuestRules.Current(qid, q, Stage))
                {
                    if (q.Steps.GetValueOrDefault(tid) != 0) continue;
                    if (DarkovQuests.ConditionFor(tid) is not { } c) continue;
                    if (c.U(2) == 114 && itemCfg / 1000000 == 306 && sourceCfg != 0
                        && (RawTables.ById("ItemData").GetValueOrDefault(itemCfg)?.U(9) ?? 0) >= c.U(3))
                    {
                        AdvanceQuestTarget(qid, q, tid, frame, packets);
                        continue;
                    }
                    if (c.U(2) != 2) continue;
                    if (c.U(3) != itemCfg) continue;
                    ulong reqSrc = c.U(4);
                    if (reqSrc != 0 && reqSrc != ulong.MaxValue && reqSrc != sourceCfg)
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
            HandlePlayerSkill(skillId, frame, packets);
            foreach ((uint qid, DQuest q) in ActiveQuests().ToList())
            {
                foreach (uint tid in DarkovQuestRules.Current(qid, q, Stage))
                {
                    if (DarkovQuests.ConditionFor(tid) is not { } c) continue;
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

        private void AdvanceQuestTarget(uint questId, DQuest quest, uint targetId, uint frame,
            List<(ushort, byte[])> packets, uint amount = 1)
        {
            if (amount == 0 || !DarkovQuestRules.Current(questId, quest, Stage).Contains(targetId)) return;
            uint goal = DarkovQuests.GoalOf(targetId);
            uint next = DarkovQuestRules.Add(quest.Steps[targetId], amount, goal);
            quest.Steps[targetId] = next;
            var comps = new List<PbW>();
            if (next >= goal)
            {
                questCountdowns.Remove((questId, targetId));
                if (RawTables.ById("EsQuestTargetData").TryGetValue(targetId, out PbMsg? trow))
                    foreach (ulong eid in trow.Nums(6))
                        if (eid != 0) ExecuteTargetEffect(questId, (uint)eid, frame, comps);
                ActivateBatch(questId, quest, frame, comps);
            }
            comps.Add(Comp(14, new PbW().M(1, DarkovQuests.Write(questId, quest))));
            packets.Add(Update(frame, comps.ToArray()));
        }

        private void CompleteQuestTarget(uint questId, DQuest quest, uint targetId, uint frame, List<(ushort, byte[])> packets) =>
            AdvanceQuestTarget(questId, quest, targetId, frame, packets, DarkovQuests.GoalOf(targetId));

        private void ActivateBatch(uint id, DQuest q, uint frame, List<PbW> comps)
        {
            bool questUpdated = false;
            bool hasGrozaKey = Preset == 0 && Stage == 1001
                && Profile.Bag.Concat(Profile.SafeBox).Any(i => i is not null && i.Cfg == 302255002 && i.Count > 0);
            foreach (uint tid in DarkovQuestRules.Current(id, q, Stage))
            {
                if (!activatedTargets.Add((id, tid))) continue;
                if (!RawTables.ById("EsQuestTargetData").TryGetValue(tid, out PbMsg? row)) continue;
                if (Preset == 0 && Stage == 1001 && tid is 110802 or 2110802 && hasGrozaKey)
                {
                    q.Steps[tid] = DarkovQuests.GoalOf(tid);
                    questUpdated = true;
                    foreach (ulong eid in row.Nums(6))
                        if (eid != 0) ExecuteTargetEffect(id, (uint)eid, frame, comps);
                    ActivateBatch(id, q, frame, comps);
                    continue;
                }
                if (Preset == 0 && Stage == 1001 && tid is 110806 or 2110806)
                {
                    DUnit? gate = units.Values.FirstOrDefault(u => !u.Enemy && u.Cfg == 10015012);
                    if (gate is { State: 308 })
                    {
                        q.Steps[tid] = DarkovQuests.GoalOf(tid);
                        questUpdated = true;
                        ActivateBatch(id, q, frame, comps);
                        continue;
                    }
                    foreach (ulong eid in row.Nums(5))
                        if (eid != 0) ExecuteTargetEffect(id, (uint)eid, frame, comps);
                    if (!hasGrozaKey)
                    {
                        uint keyTid = id == 1108 ? 110802u : 2110802u;
                        if (RawTables.ById("EsQuestTargetData").TryGetValue(keyTid, out PbMsg? keyRow))
                            foreach (ulong eid in keyRow.Nums(5))
                                if (eid != 0) ExecuteTargetEffect(id, (uint)eid, frame, comps);
                    }
                    PrepareQuestEntities(q, tid, frame, comps);
                    continue;
                }
                foreach (ulong eid in row.Nums(5))
                    if (eid != 0) ExecuteTargetEffect(id, (uint)eid, frame, comps);
                if (DarkovQuestRules.Timer(tid))
                {
                    ulong ms = DarkovQuests.GoalOf(tid) - q.Steps.GetValueOrDefault(tid);
                    questCountdowns[(id, tid)] = (uint)((ms * TicksPerSecond + 999) / 1000);
                }
                PrepareQuestEntities(q, tid, frame, comps);
            }
            if (questUpdated)
                comps.Add(Comp(14, new PbW().M(1, DarkovQuests.Write(id, q))));
        }

        private bool HasGroup(uint group) => units.Values.Any(u => u.Enemy && u.Group == group && !deadEnemies.Contains(u.Id));

        private void PrepareQuestEntities(DQuest q, uint tid, uint frame, List<PbW> comps)
        {
            if (Preset != 0 || DarkovQuests.ConditionFor(tid) is not { } c) return;
            uint cfg = (uint)c.U(3);
            if (c.U(2) == 8 && cfg != 0)
            {
                // Some clear-group objectives have no type-4 spawn effect (1221, 1404).
                // Only spawn a group explicitly present in this map variant.
                if (!HasGroup(cfg) && HasGroupRow(cfg)) SpawnWaveGroup(cfg, frame, comps);
                if (HasGroup(cfg)) liveQuestTargets.Add(tid);
            }
            else if (c.U(2) == 3 && cfg != 0 && !units.Values.Any(u => !u.Enemy && u.Cfg == cfg))
            {
                // The preceding batch may have created this door in a previous raid.
                // Restore only its object, never re-run rewards, cutscenes or entire waves.
                foreach (uint earlier in q.Order.TakeWhile(t => t != tid))
                {
                    if (!DarkovQuests.IsStepDone(earlier, q.Steps.GetValueOrDefault(earlier))) continue;
                    var tr = RawTables.ById("EsQuestTargetData").GetValueOrDefault(earlier);
                    if (tr == null) continue;
                    foreach (ulong e in tr.Nums(5).Concat(tr.Nums(6)))
                    {
                        var effect = RawTables.ById("EsTargetEffectData").GetValueOrDefault(e);
                        if (effect?.U(2) == 1 && uint.TryParse(effect.Str(3), out uint previous) && previous == cfg)
                        {
                            RestoreQuestObject(cfg, frame, comps);
                            return;
                        }
                    }
                }
            }
            else if (c.U(2) == 1 && Stage == 1001 && World.Variant >= 3 && tid is (141601 or 143503))
            {
                // Restore only when the active target matches the fallback in the base depot.
                // Never add a second boss if either a matching defender or its depot is present.
                const uint depot = 10010239, group = 10010047;
                uint fallback = (uint)(RawTables.ById("EsEnemyDepotData").GetValueOrDefault(depot)?.U(4) ?? 0);
                if (fallback != 0 && DarkovQuestRules.EnemyMatchesConfig(c, fallback)
                    && !units.Values.Any(u => u.Enemy && (u.Depot == depot || DarkovQuestRules.EnemyMatchesConfig(c, u.Cfg)))
                    && HasGroupRow(group))
                    SpawnWaveGroup(group, frame, comps, fallbackDepot: depot);
            }
        }

        private bool HasGroupRow(uint group) => RawTables.Rows("EsEnemySpawnGroupV1Data")
            .Any(r => r.U(2) == group && r.U(1) / 10000 == (ulong)Stage * 10 + World.Variant);

        private void RestoreQuestObject(uint cfg, uint frame, List<PbW> comps)
        {
            if (units.Values.Any(u => !u.Enemy && u.Cfg == cfg)) return;
            if (!RawTables.Rows("EsIobjDepotV1Data").Any(r => r.U(2) == cfg && r.U(1) / 10000 == (ulong)Stage * 10 + World.Variant)) return;
            if (World.BuildDynamicIobj(cfg, frame) is not { } created) return;
            units[created.Id] = created;
            comps.Add(Comp(9, new PbW().M(1, created.WriteIobj())));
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
                    SpawnWaveGroup(spawnGroup, frame, comps);
                    break;
                case 8 when uint.TryParse(p3, out uint eventId):
                {
                    // Resolve the event's explicit entity only. Multi-action scripts need a capture.
                    if (RawTables.ById("DarkovSpEventData").TryGetValue(eventId, out var ev)
                        && uint.TryParse(ev.Str(7), out uint entity) && entity != 0)
                    {
                        if (ev.U(6) == 2 && HasGroupRow(entity) && !HasGroup(entity))
                            SpawnWaveGroup(entity, frame, comps);
                        else if (ev.U(6) == 3)
                            RestoreQuestObject(entity, frame, comps);
                    }
                    break;
                }
                case 5 when uint.TryParse(p3, out uint stageId) && uint.TryParse(p4, out uint avgId):
                    comps.Add(Comp(29, new PbW().Packed(1, [questId, 5UL, stageId, avgId])));
                    break;
                case 9 when uint.TryParse(p3, out uint rmCfg):
                {
                    var rmIds = units.Values.Where(u => !u.Enemy && u.Cfg == rmCfg).Select(u => (ulong)u.Id).ToList();
                    // Despawn in authoritative state too. Otherwise reconnect serializes the
                    // expired supply crate again and stale requests can still reach it.
                    foreach (ulong rid in rmIds)
                    {
                        units.Remove((uint)rid);
                        openedContainers.Remove(rid);
                        openedSupplyUnits.Remove((uint)rid);
                    }
                    guaranteedIobjItems.Remove(rmCfg);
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
                        comps.Add(Comp(41, new PbW().Packed(1, [target.Id, buffId])));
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
        /// + ammo/backpack supply box (<c>Comp 9</c>).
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

            // Preset helmet (f9) & vest (f10) go into player's Bag via Comp 3 (or overflow to supply box 1006);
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
            // The server refreshes HP/stamina/durability and sends full Comp 12 hero attrs for the recruited doll
            attrs[1001u] = attrs.GetValueOrDefault(3001u, 35000L);
            attrs[1002u] = attrs.GetValueOrDefault(5001u, 100000L);
            attrs[1003u] = attrs.GetValueOrDefault(5003u, 100000L);
            staminaExhausted = false;
            staminaFrac = 0;
            comps.Add(Comp(6, Attrs([1001u, 1002u, 1003u])));
            comps.Add(Comp(12, BuildHeroAttrsComp(hero)));
            UpdateWeightState(frame, comps);
        }

    }
}
