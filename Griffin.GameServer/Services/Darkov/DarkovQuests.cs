namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>A quest of the account: its steps (0 = in progress, 1 = done, 3 = handed in) and whether the reward was taken.</summary>
    public sealed class DQuest
    {
        public Dictionary<uint, uint> Steps { get; set; } = [];
        public List<uint> Order { get; set; } = [];
        public bool Claimed { get; set; }
    }

    /// <summary>
    /// The quest chain of the mode (<c>EsQuestMain</c>: each quest has the steps of column 14 and the closing step of column 4, a reward in column 13 and the quest it follows in
    /// column 6). The client tables hold what each step asks for (<c>EsTargetCondition</c>, 27 kinds); here a step is completed when the player extracts from a room
    /// (A-145: the in-room objectives are not simulated one by one).
    /// </summary>
    public static class DarkovQuests
    {
        public const ushort Get = 10378, GetReply = 10379, Receive = 10380, ReceiveReply = 10381, Update = 10382, UpdateReply = 10383, Finish = 10384, FinishReply = 10385;

        public static PbW Write(uint id, DQuest quest)
        {
            var w = new PbW().V(1, id);
            foreach (uint step in quest.Order)
            {
                var s = new PbW().V(1, step);
                uint state = quest.Steps.GetValueOrDefault(step);
                if (state != 0)
                {
                    s.V(2, state);
                    if (ConditionFor(step) is { } cond && cond.U(2) == 5)
                        s.M(3, new PbW().V(1, cond.U(1)).V(2, state));
                }
                w.M(2, s);
            }

            return w;
        }

        public static byte[] List(DarkovProfile profile)
        {
            var w = new PbW();
            foreach ((uint id, DQuest quest) in profile.Quests.Where(p => !p.Value.Claimed).OrderBy(p => p.Key))
                w.M(1, Write(id, quest));
            var claimed = profile.Quests.Where(p => p.Value.Claimed).Select(p => (ulong)p.Key).OrderBy(id => id).ToList();
            if (claimed.Count > 0)
                w.Packed(2, claimed);
            return w.ToArray();
        }

        /// <summary>The quest offered next: the first one of the chain whose predecessor is claimed.</summary>
        private static bool CanAccept(uint id, DarkovProfile profile, PbMsg row)
        {
            if (profile.Quests.ContainsKey(id))
                return false;
            foreach (ulong before in row.Nums(6))
                if (!profile.Quests.TryGetValue((uint)before, out DQuest? previous) || !previous.Claimed)
                    return false;
            return true;
        }

        /// <summary>Ensures a quest (e.g. a rolled weekly quest) is accepted into <see cref="DarkovProfile.Quests"/>.</summary>
        public static void EnsureAccepted(DarkovProfile profile, uint questId)
        {
            if (questId == 0 || profile.Quests.ContainsKey(questId))
                return;
            if (!RawTables.ById("EsQuestMainData").TryGetValue(questId, out PbMsg? row))
                return;
            var state = DarkovQuestRules.NewQuest(row);
            profile.Quests[questId] = state;
            SyncLobbyProgress(profile);
        }

        /// <summary>Resolves the <c>EsTargetConditionData</c> row for a quest step, honoring <c>EsQuestTargetData.f3</c> indirection (e.g. step 111201 -&gt; cond 111202).</summary>
        public static PbMsg? ConditionFor(uint step)
        {
            uint condId = step;
            if (RawTables.ById("EsQuestTargetData").TryGetValue(step, out PbMsg? target) && target.U(3) != 0)
                condId = (uint)target.U(3);
            return RawTables.ById("EsTargetConditionData").GetValueOrDefault(condId);
        }

        /// <summary>Required progress count (<c>EsTargetConditionData.f7</c>, minimum 1) for a quest step.</summary>
        public static uint GoalOf(uint step)
        {
            PbMsg? cond = ConditionFor(step);
            return (uint)Math.Max(1, cond?.U(7) ?? 1);
        }

        public static bool IsStepDone(uint step, uint progress) => progress >= GoalOf(step);

        /// <summary>
        /// Ensures quest-unlocked dolls exist permanently in <see cref="DarkovProfile.Heroes"/>:
        /// Groza (1017) on Q1108/Q21108 claimed or step 110803/2110803 done;
        /// Leva (1056) on Q1211/Q21211 claimed or step 121106/2121106 done;
        /// Vepley (1015) only when Q1307 is claimed; Macchiato (1034) only when Q1404 is claimed.
        /// </summary>
        public static List<uint> EnsureQuestRecruitedHeroes(DarkovProfile profile)
        {
            var added = new List<uint>();

            bool IsDone(uint qid, uint step) =>
                profile.Quests.TryGetValue(qid, out DQuest? q) && (q.Claimed || q.Steps.GetValueOrDefault(step) >= 1);
            bool IsClaimed(uint qid) =>
                profile.Quests.TryGetValue(qid, out DQuest? q) && q.Claimed;

            if ((IsDone(1108, 110803) || IsDone(21108, 2110803)) && !profile.Heroes.Any(h => h.HeroId == 1017))
            {
                DHero h = profile.EnsureHero(1017, 1010170, 3072001);
                h.WeaponLevel = Math.Max(1u, h.WeaponLevel);
                added.Add(1017);
            }
            if ((IsDone(1211, 121106) || IsDone(21211, 2121106)) && !profile.Heroes.Any(h => h.HeroId == 1056))
            {
                DHero h = profile.EnsureHero(1056, 1010560, 3071002);
                h.WeaponLevel = Math.Max(4u, h.WeaponLevel);
                added.Add(1056);
            }
            if (IsClaimed(1307) && !profile.Heroes.Any(h => h.HeroId == 1015))
            {
                profile.EnsureHero(1015);
                added.Add(1015);
            }
            if (IsClaimed(1404) && !profile.Heroes.Any(h => h.HeroId == 1034))
            {
                profile.EnsureHero(1034);
                added.Add(1034);
            }
            return added;
        }

        /// <summary>Synchronizes lobby-completable quest steps (weapon star 19, talent nodes 102, facility upgrades 104, crafting 106, store buys 113, equipment repairs 116) from current profile state and returns progressed quest ids.</summary>
        public static List<uint> SyncLobbyProgress(DarkovProfile profile, int repairedCount = 0, uint craftedItem = 0, uint craftedCount = 0, uint boughtCount = 0)
        {
            EnsureQuestRecruitedHeroes(profile);
            var progressed = new List<uint>();
            foreach ((uint qid, DQuest quest) in profile.Quests.Where(p => !p.Value.Claimed))
            {
                bool qChanged = false;
                foreach (uint step in DarkovQuestRules.Current(qid, quest, 0))
                {
                    PbMsg? c = ConditionFor(step);
                    if (c is null) continue;
                    uint goal = (uint)Math.Max(1, c.U(7));
                    uint cur = quest.Steps.GetValueOrDefault(step);
                    if (cur >= goal) continue;
                    uint ctype = (uint)c.U(2);
                    if (ctype == 19)
                    {
                        // Weapon star / weapon cfg breakthrough (e.g. 2-8 火力不足恐惧症 Q1208/Q21208, 3-16 安可曲 Q1316):
                        // evaluate against current hero weapon state retroactively (verified official Capture #13 L792->L793).
                        uint matched = CountMatchingWeaponStar(profile, c);
                        uint next = Math.Min(goal, matched);
                        if (next > cur)
                        {
                            quest.Steps[step] = next;
                            qChanged = true;
                        }
                    }
                    else if (ctype == 104)
                    {
                        uint depart = (uint)c.U(3);
                        uint lv = profile.TechLevels.GetValueOrDefault(depart);
                        uint next = Math.Min(goal, lv);
                        if (next > cur)
                        {
                            quest.Steps[step] = next;
                            qChanged = true;
                        }
                    }
                    else if (ctype == 102)
                    {
                        uint nodeId = (uint)c.U(3);
                        bool unlocked = profile.SeasonTalents.GetValueOrDefault(nodeId) > 0 || profile.GeneralTalents.Contains(nodeId);
                        if (unlocked)
                        {
                            quest.Steps[step] = goal;
                            qChanged = true;
                        }
                    }
                    else if (craftedCount > 0 && ctype == 106 && (c.U(4) == 0 || c.U(4) == craftedItem))
                    {
                        quest.Steps[step] = DarkovQuestRules.Add(cur, craftedCount, goal);
                        qChanged = true;
                    }
                    else if (boughtCount > 0 && ctype == 113)
                    {
                        quest.Steps[step] = DarkovQuestRules.Add(cur, boughtCount, goal);
                        qChanged = true;
                    }
                    else if (repairedCount > 0 && ctype is 116 or 105)
                    {
                        quest.Steps[step] = DarkovQuestRules.Add(cur, (uint)repairedCount, goal);
                        qChanged = true;
                    }
                }
                if (qChanged) progressed.Add(qid);
            }
            return progressed;
        }

        /// <summary>
        /// Counts heroes/weapons satisfying an <c>EsTargetConditionData</c> type 19 weapon-star condition (<c>f3</c> = list of <c>EsWeaponStarData</c> weapon cfgs).
        /// For single-hero conditions (e.g. Q1316 维普蕾 2星: <c>[1010152, 1010153]</c>), requires that hero's weapon to reach the target star tier;
        /// for multi-hero "any doll" conditions (e.g. Q1208/Q21208 任意一名人形武器至1星), accepts any hero whose weapon has reached at least that minimum star tier.
        /// </summary>
        private static uint CountMatchingWeaponStar(DarkovProfile profile, PbMsg cond)
        {
            var starTbl = RawTables.ById("EsWeaponStarData");
            var targetCfgs = new HashSet<uint>();
            var targetHeroes = new HashSet<uint>();
            uint minStar = uint.MaxValue;
            foreach (ulong raw in cond.Nums(3))
            {
                if (raw == 0) continue;
                uint cfg = (uint)raw;
                targetCfgs.Add(cfg);
                if (starTbl.TryGetValue(cfg, out PbMsg? sr))
                {
                    uint heroId = (uint)sr.U(9);
                    if (heroId != 0) targetHeroes.Add(heroId);
                    uint star = (uint)sr.U(2);
                    if (star > 0 && star < minStar) minStar = star;
                }
            }
            if (minStar == uint.MaxValue) minStar = 1u;
            bool anyHeroAllowed = targetCfgs.Count == 0 || targetHeroes.Count > 1;

            uint matched = 0;
            foreach (DHero h in profile.Heroes)
            {
                uint tableStar = starTbl.TryGetValue(h.WeaponCfg, out PbMsg? hsr) ? (uint)hsr.U(2) : 0u;
                uint effectiveStar = Math.Max(h.WeaponStar, tableStar);
                bool hit = targetCfgs.Contains(h.WeaponCfg)
                    || (anyHeroAllowed && effectiveStar >= minStar)
                    || (targetHeroes.Count == 1 && targetHeroes.Contains(h.HeroId) && effectiveStar >= minStar);
                if (hit) matched++;
            }

            if (matched == 0 && targetCfgs.Count > 0)
            {
                // Fallback: player previously unlocked or owns a matching upgraded weapon cfg in gallery/inventory
                if (profile.GalleryItems.Any(id => targetCfgs.Contains(id))
                    || profile.Stash.Concat(profile.Bag).Concat(profile.SafeBox).Any(i => i is not null && targetCfgs.Contains(i.Cfg)))
                    matched = 1;
            }
            return matched;
        }

        public static (List<(ushort, byte[])>, bool) Handle(ushort id, PbMsg request, DarkovProfile profile, Action<uint, uint>? grantMain = null)
        {
            uint quest = (uint)request.U(1);
            switch (id)
            {
                case Get:
                {
                    bool synced = SyncLobbyProgress(profile).Count > 0;
                    return ([(GetReply, new PbW().B(1, List(profile)).ToArray())], synced);
                }
                case Receive:
                {
                    if (!RawTables.ById("EsQuestMainData").TryGetValue(quest, out PbMsg? row) || !CanAccept(quest, profile, row))
                        return ([(19900, new PbW().V(1, id).S(2, -10008).ToArray())], false);
                    var state = DarkovQuestRules.NewQuest(row);
                    profile.Quests[quest] = state;
                    SyncLobbyProgress(profile);
                    return ([(ReceiveReply, new PbW().M(1, Write(quest, state)).ToArray())], true);
                }
                case Update:
                {
                    uint step = (uint)request.U(2);
                    if (!profile.Quests.TryGetValue(quest, out DQuest? state) || state.Claimed || !state.Steps.ContainsKey(step))
                        return ([(19900, new PbW().V(1, id).S(2, -10008).ToArray())], false);
                    PbMsg? cond = ConditionFor(step);
                    uint goal = (uint)Math.Max(1, cond?.U(7) ?? 1);
                    var changed = new List<PbW>();
                    var changedCurrencies = new List<uint>();
                    // EsTargetConditionData type 5 = submit item/currency (f3 = itemCfg, f7 = count): consume from currency wallet or bag/safebox/stash/attachments
                    bool handIn = cond is not null && cond.U(2) == 5;
                    if (handIn && state.Steps[step] < goal && !DarkovQuestRules.Current(quest, state, 0).Contains(step))
                        return ([(19900, new PbW().V(1, id).S(2, -10008).ToArray())], false);
                    if (handIn && cond!.U(3) != 0)
                    {
                        if (state.Steps[step] < goal)
                        {
                            uint itemCfg = (uint)cond.U(3);
                            uint need = goal - state.Steps[step];
                            if (itemCfg / 10000 == 304)
                            {
                                uint have = profile.Ammo.GetValueOrDefault(itemCfg);
                                if (have < need)
                                    return ([(19900, new PbW().V(1, id).S(2, -10015).ToArray())], false);
                                profile.Ammo[itemCfg] = have - need;
                                changedCurrencies.Add(itemCfg);
                            }
                            else if (!DarkovHub.TakeForQuest(profile, itemCfg, need, changed))
                                return ([(19900, new PbW().V(1, id).S(2, -10015).ToArray())], false);
                        }
                    }
                    else if (cond is not null && cond.U(2) != 0 && state.Steps[step] < goal)
                    {
                        return ([(19900, new PbW().V(1, id).S(2, -10008).ToArray())], false);
                    }
                    state.Steps[step] = goal;
                    var packets = new List<(ushort, byte[])>();
                    if (changed.Count > 0 || changedCurrencies.Count > 0)
                        packets.Add((DarkovHub.ItemUpdate, DarkovHub.Update(changed, profile, changedCurrencies)));
                    packets.Add((UpdateReply, new PbW().M(1, Write(quest, state)).ToArray()));
                    if (handIn)
                        packets.Add((GetReply, new PbW().B(1, List(profile)).ToArray()));
                    return (packets, true);
                }
                default:
                {
                    if (!profile.Quests.TryGetValue(quest, out DQuest? state) || state.Claimed
                        || state.Steps.Any(kv => !IsStepDone(kv.Key, kv.Value))
                        || !RawTables.ById("EsQuestMainData").TryGetValue(quest, out PbMsg? row))
                        return ([(19900, new PbW().V(1, id).S(2, -10008).ToArray())], false);
                    state.Claimed = true;
                    int bagBefore = profile.EffectiveBagSlots();
                    int stashBefore = profile.EffectiveStashSlots();
                    int safeBefore = profile.SafeBoxSlots;
                    var changed = new List<PbW>();
                    var drops = new List<(uint ItemId, uint Count)>();
                    PbMsg? reward = row.Msg(13);
                    var items = reward?.Nums(1) ?? [];
                    var counts = reward?.Nums(2) ?? [];
                    var money = new HashSet<uint>();
                    bool hadWeekPointsItem = false;
                    for (int i = 0; i < items.Count; i++)
                    {
                        uint cfg = (uint)items[i], amount = i < counts.Count ? (uint)counts[i] : 1;
                        if (cfg == 3221001) hadWeekPointsItem = true;
                        DarkovHub.GrantRewardItem(profile, cfg, amount, changed, money, grantMain, drops);
                    }
                    // Exclusive Weapon task chain (EsExclusiveWeaponTaskData 1001..1008): grant blueprints (3201001..3201004),
                    // activate Exclusive Weapon (1056001 试作型·银铁血狐), or unlock stream skills (105651 / 105661).
                    ApplyExclusiveWeaponRewards(quest, profile, changed, money, grantMain, drops);
                    var newHeroes = EnsureQuestRecruitedHeroes(profile);

                    if (row.U(5) == 4 && !hadWeekPointsItem)
                    {
                        uint pts = (uint)row.U(17) switch { 3 => 120u, 2 => 80u, _ => 50u };
                        profile.WeekQuestPoints += pts;
                    }

                    var packets = new List<(ushort, byte[])>();
                    if (drops.Count > 0)
                        packets.Add(DarkovHub.DropCollectPacket(drops, 507));
                    if (row.U(5) == 4)
                        packets.Add((DarkovHub.GetWeekQuestReply, DarkovHub.WeekQuestPayload(profile)));
                    packets.Add((FinishReply, new PbW().V(1, quest).ToArray()));
                    if (changed.Count > 0 || money.Count > 0)
                        packets.Add((DarkovHub.ItemUpdate, DarkovHub.Update(changed, profile, money)));
                    if (profile.EffectiveBagSlots() != bagBefore)
                        packets.Add(DarkovHub.ContainerCapSync(0, profile));
                    if (profile.SafeBoxSlots != safeBefore)
                        packets.Add(DarkovHub.ContainerCapSync(1, profile));
                    if (profile.EffectiveStashSlots() != stashBefore)
                        packets.Add(DarkovHub.ContainerCapSync(3, profile));
                    if (newHeroes.Count > 0)
                        packets.Add((26001, DarkovWire.Info(profile)));
                    return (packets, true);
                }
            }
        }

        private static void ApplyExclusiveWeaponRewards(
            uint questId, DarkovProfile profile, List<PbW> changed, HashSet<uint> money,
            Action<uint, uint>? grantMain, List<(uint ItemId, uint Count)> drops)
        {
            var ewTbl = RawTables.ById("EsExclusiveWeaponData");
            foreach (PbMsg taskRow in RawTables.Rows("EsExclusiveWeaponTaskData"))
            {
                if (taskRow.U(11) != questId)
                    continue;
                foreach (PbMsg entry in taskRow.Msgs(7))
                {
                    uint k = (uint)entry.U(1), v = (uint)entry.U(2);
                    if (k == 0 || v == 0) continue;

                    if (ewTbl.TryGetValue(k, out PbMsg? ewRow))
                    {
                        // Unlock Exclusive Weapon itself (e.g. 1056001 试作型·银铁血狐)
                        if (!profile.UnlockedExclusiveWeapons.Contains(k))
                            profile.UnlockedExclusiveWeapons.Add(k);
                        uint ownerHero = (uint)ewRow.U(2);
                        if (ownerHero != 0)
                            profile.EnsureHero(ownerHero);
                        bool alreadyOwned = profile.Heroes.Any(h => h.WeaponCfg == k)
                            || profile.Stash.Concat(profile.Bag).Any(i => i is not null && i.Cfg == k);
                        if (!alreadyOwned)
                        {
                            DarkovHub.Give(profile, k, 1, changed);
                            drops.Add((k, 1));
                        }
                        profile.RecordGallery(k);
                    }
                    else if (ewTbl.ContainsKey(v))
                    {
                        // Unlock Exclusive Weapon stream skill (e.g. {105651: 1056001}, {105661: 1056001})
                        if (!profile.UnlockedExclusiveSkills.Contains(k))
                            profile.UnlockedExclusiveSkills.Add(k);
                    }
                    else
                    {
                        // Blueprints / concept fragments (3201001..3201004)
                        DarkovHub.GrantRewardItem(profile, k, v, changed, money, grantMain, drops);
                    }
                }
            }
        }

        /// <summary>Settle the active batch only. Unmodelled scripts retain the old fallback on their own map.</summary>
        public static void CompleteOnExtraction(DarkovProfile profile, uint stage = 0, uint extractedValue = 0,
            uint exitKind = 0, IReadOnlySet<uint>? liveTargets = null)
        {
            foreach ((uint qid, DQuest quest) in profile.Quests)
            {
                foreach (uint step in DarkovQuestRules.Current(qid, quest, stage))
                {
                    var c = ConditionFor(step);
                    uint goal = GoalOf(step), cur = quest.Steps[step];
                    switch (c?.U(2))
                    {
                        case 5 or 19 or 102 or 104 or 106 or 113 or 116:
                            continue; // Hand-in, equipment, purchases and lobby actions.
                        case 112:
                            quest.Steps[step] = DarkovQuestRules.Add(cur, extractedValue, goal);
                            continue;
                        case 115:
                            quest.Steps[step] = Math.Min(goal, Math.Max(cur, extractedValue));
                            continue;
                        case 4:
                            if (DarkovQuestRules.ExitCondition(c) && exitKind != 0 && c.Nums(3).Contains(exitKind))
                                quest.Steps[step] = goal;
                            continue;
                        case 1 when cur != 0 || DarkovQuestRules.MeasuredKill(c):
                        case 2 or 3 or 6 or 10 or 20 when DarkovQuestRules.ObservedObjective(step):
                        case 8 or 11 when liveTargets?.Contains(step) == true:
                        case 206 when DarkovQuestRules.Timer(step):
                            continue;
                        default:
                            // The client table alone does not prove the server predicate.
                            // Leave uncertain targets compatible, without bypassing later batches.
                            if (cur == 0) quest.Steps[step] = goal;
                            continue;
                    }
                }
            }
            SyncLobbyProgress(profile);
        }

        public static PbW? Component(DarkovProfile profile)
        {
            var active = profile.Quests.Where(p => !p.Value.Claimed).OrderBy(p => p.Key).ToList();
            if (active.Count == 0)
                return null;
            var w = new PbW();
            foreach ((uint id, DQuest quest) in active)
                w.M(1, Write(id, quest));
            return w;
        }
    }
}
