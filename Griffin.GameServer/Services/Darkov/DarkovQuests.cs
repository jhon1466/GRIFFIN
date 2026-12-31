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
            var state = new DQuest();
            foreach (ulong s in row.Nums(4))
                if (s != 0)
                    state.Order.Add((uint)s);
            foreach (string raw in row.RawList(14).Select(System.Text.Encoding.UTF8.GetString))
                foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    if (uint.TryParse(part, out uint s))
                        state.Order.Add(s);
            state.Order = state.Order.Distinct().ToList();
            foreach (uint step in state.Order)
                state.Steps[step] = 0;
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

        /// <summary>Synchronizes lobby-completable quest steps (weapon star 19, talent nodes 102, facility upgrades 104, crafting 106, store buys 113, equipment repairs 116) from current profile state and returns progressed quest ids.</summary>
        public static List<uint> SyncLobbyProgress(DarkovProfile profile, int repairedCount = 0, uint craftedItem = 0, uint craftedCount = 0, uint boughtCount = 0)
        {
            var progressed = new List<uint>();
            foreach ((uint qid, DQuest quest) in profile.Quests.Where(p => !p.Value.Claimed))
            {
                bool qChanged = false;
                foreach (uint step in quest.Order)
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
                        quest.Steps[step] = Math.Min(goal, cur + craftedCount);
                        qChanged = true;
                    }
                    else if (boughtCount > 0 && ctype == 113)
                    {
                        quest.Steps[step] = Math.Min(goal, cur + boughtCount);
                        qChanged = true;
                    }
                    else if (repairedCount > 0 && ctype is 116 or 105)
                    {
                        quest.Steps[step] = Math.Min(goal, cur + (uint)repairedCount);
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
                    var state = new DQuest();
                    foreach (ulong s in row.Nums(4))
                        if (s != 0)
                            state.Order.Add((uint)s);
                    foreach (string raw in row.RawList(14).Select(System.Text.Encoding.UTF8.GetString))
                        foreach (string part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries))
                            if (uint.TryParse(part, out uint s))
                                state.Order.Add(s);
                    state.Order = state.Order.Distinct().ToList();
                    foreach (uint step in state.Order)
                        state.Steps[step] = 0;
                    profile.Quests[quest] = state;
                    SyncLobbyProgress(profile);
                    return ([(ReceiveReply, new PbW().M(1, Write(quest, state)).ToArray())], true);
                }
                case Update:
                {
                    uint step = (uint)request.U(2);
                    if (!profile.Quests.TryGetValue(quest, out DQuest? state) || !state.Steps.ContainsKey(step))
                        return ([(19900, new PbW().V(1, id).S(2, -10008).ToArray())], false);
                    PbMsg? cond = ConditionFor(step);
                    uint goal = (uint)Math.Max(1, cond?.U(7) ?? 1);
                    var changed = new List<PbW>();
                    var changedCurrencies = new List<uint>();
                    // EsTargetConditionData type 5 = submit item/currency (f3 = itemCfg, f7 = count): consume from currency wallet or bag/safebox/stash/attachments
                    bool handIn = cond is not null && cond.U(2) == 5;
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
                    else if (cond is not null && cond.U(2) != 0 && state.Steps[step] == 0)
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

        /// <summary>A successful extraction completes active in-raid steps for quests on the extracted stage (or stage-agnostic quests) up to their table goal.</summary>
        public static void CompleteOnExtraction(DarkovProfile profile, uint stage = 0, uint extractedValue = 0)
        {
            var targets = RawTables.ById("EsQuestTargetData");
            foreach (DQuest quest in profile.Quests.Values.Where(q => !q.Claimed))
            {
                foreach (uint step in quest.Order.ToList())
                {
                    PbMsg? cond = ConditionFor(step);
                    uint ctype = (uint)(cond?.U(2) ?? 0);
                    // Lobby-only conditions (submit item/currency 5, weapon star 19, talents 102, tech 104, craft 106, store buy 113, repair 116) are tracked in the hub.
                    if (ctype is 5 or 19 or 102 or 104 or 106 or 113 or 116) continue;
                    uint goal = (uint)Math.Max(1, cond?.U(7) ?? 1);
                    uint cur = quest.Steps.GetValueOrDefault(step);
                    if (cur >= goal) continue;
                    if (stage != 0 && targets.TryGetValue(step, out PbMsg? tr) && tr.U(7) != 0 && tr.U(7) != stage)
                        continue;
                    if (ctype == 112)
                    {
                        if (extractedValue > 0)
                            quest.Steps[step] = Math.Min(goal, cur + extractedValue);
                        continue;
                    }
                    if (ctype == 115)
                    {
                        if (extractedValue >= goal)
                            quest.Steps[step] = goal;
                        else if (extractedValue > cur)
                            quest.Steps[step] = extractedValue;
                        continue;
                    }
                    quest.Steps[step] = goal;
                }
            }
            SyncLobbyProgress(profile);
        }

        /// <summary>The quest block of a room update (component 14): emits ALL active unclaimed quests so multi-quest tracking works.</summary>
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
