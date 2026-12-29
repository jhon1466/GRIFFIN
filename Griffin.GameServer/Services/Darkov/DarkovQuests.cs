namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>Progress per target, confirmed item submissions, and reward status for an accepted quest.</summary>
    public sealed class DQuest
    {
        public Dictionary<uint, uint> Steps { get; set; } = [];
        public List<uint> Order { get; set; } = [];
        public HashSet<uint> SubmittedTargets { get; set; } = [];
        public bool Claimed { get; set; }
    }

    /// <summary>
    /// The quest chain of the mode (<c>EsQuestMain</c>: each quest has the steps of column 14 and the closing step of column 4, a reward in column 13 and the quest it follows in
    /// column 6). Each target links to its objective in <c>EsTargetCondition</c>.
    /// </summary>
    public static class DarkovQuests
    {
        public const ushort Get = 10378, GetReply = 10379, Receive = 10380, ReceiveReply = 10381, Update = 10382, UpdateReply = 10383, Finish = 10384, FinishReply = 10385;

        internal static PbMsg? ConditionFor(uint target)
        {
            ulong conditionId = RawTables.ById("EsQuestTargetData").GetValueOrDefault(target)?.U(3) ?? 0;
            return RawTables.ById("EsTargetConditionData").GetValueOrDefault(conditionId == 0 ? target : conditionId);
        }

        internal static uint Goal(PbMsg? condition) => (uint)Math.Max(1, condition?.U(7) ?? 1);

        private static bool IsCurrency(uint cfg) => cfg is 3041001 or 3041002 or 3041006;

        private static bool WasSubmitted(DQuest quest, uint target, PbMsg condition)
        {
            if (quest.Steps.GetValueOrDefault(target) != 3)
                return false;
            if (quest.SubmittedTargets.Contains(target))
                return true;

            // Older servers only deducted items when they found the condition directly by target ID.
            return condition.U(1) == target && condition.U(3) != 0 && !IsCurrency((uint)condition.U(3));
        }

        private static bool IsComplete(DQuest quest, uint target, PbMsg? condition) => condition is not null
            && (condition.U(2) == 5 ? WasSubmitted(quest, target, condition) : quest.Steps.GetValueOrDefault(target) >= Goal(condition));

        public static PbW Write(uint id, DQuest quest)
        {
            var w = new PbW().V(1, id);
            foreach (uint step in quest.Order)
            {
                var s = new PbW().V(1, step);
                uint state = quest.Steps.GetValueOrDefault(step);
                if (ConditionFor(step) is { } condition && condition.U(2) == 5)
                {
                    uint submitted = WasSubmitted(quest, step, condition) ? Goal(condition) : 0;
                    if (submitted != 0)
                    {
                        // The target and its condition each carry the actual progress count.
                        s.V(2, submitted).M(3, new PbW().V(1, condition.U(1)).V(2, submitted));
                    }
                }
                else if (state != 0)
                    s.V(2, state);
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

        /// <summary>Synchronizes lobby-completable quest steps (facility upgrades CondType 104, talent nodes CondType 102) on active quests.</summary>
        public static bool SyncLobbyProgress(DarkovProfile profile)
        {
            bool changed = false;
            foreach (DQuest quest in profile.Quests.Values.Where(q => !q.Claimed))
            {
                foreach (uint step in quest.Order)
                {
                    if (ConditionFor(step) is not { } condition)
                        continue;
                    uint goal = Goal(condition);
                    uint cfg = (uint)condition.U(3);
                    bool complete;
                    switch (condition.U(2))
                    {
                        case 104:
                            complete = profile.TechLevels.GetValueOrDefault(cfg) >= goal;
                            break;
                        case 102:
                            complete = profile.SeasonTalents.GetValueOrDefault(cfg) >= goal
                                || (goal == 1 && profile.GeneralTalents.Contains(cfg));
                            break;
                        default:
                            continue;
                    }
                    uint progress = complete ? goal : 0;
                    if (quest.Steps.GetValueOrDefault(step) == progress)
                        continue;
                    quest.Steps[step] = progress;
                    changed = true;
                }
            }
            return changed;
        }

        public static (List<(ushort, byte[])>, bool) Handle(ushort id, PbMsg request, DarkovProfile profile)
        {
            uint quest = (uint)request.U(1);
            switch (id)
            {
                case Get:
                {
                    bool synced = SyncLobbyProgress(profile);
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
                    if (!profile.Quests.TryGetValue(quest, out DQuest? state) || state.Claimed || !state.Steps.ContainsKey(step)
                        || ConditionFor(step) is not { } cond)
                        return ([(19900, new PbW().V(1, id).S(2, -10008).ToArray())], false);
                    var packets = new List<(ushort, byte[])>();
                    bool submitted = false;
                    bool handIn = cond.U(2) == 5;
                    if (handIn && !WasSubmitted(state, step, cond))
                    {
                        uint itemCfg = (uint)cond.U(3);
                        uint need = Goal(cond);
                        if (itemCfg == 0)
                            return ([(19900, new PbW().V(1, id).S(2, -10008).ToArray())], false);
                        if (IsCurrency(itemCfg))
                        {
                            uint balance = profile.Ammo.GetValueOrDefault(itemCfg);
                            if (balance < need)
                                return ([(19900, new PbW().V(1, id).S(2, -10015).ToArray())], false);
                            profile.Ammo[itemCfg] = balance - need;
                            packets.Add((DarkovHub.ItemUpdate, DarkovHub.Update([], profile, [itemCfg])));
                        }
                        else
                        {
                            var changedSlots = new List<PbW>();
                            if (!DarkovHub.Take(profile, itemCfg, need, changedSlots))
                                return ([(19900, new PbW().V(1, id).S(2, -10015).ToArray())], false);
                            packets.Add((DarkovHub.ItemUpdate, DarkovHub.Update(changedSlots)));
                        }
                        state.SubmittedTargets.Add(step);
                        state.Steps[step] = 3;
                        submitted = true;
                    }
                    else if (!IsComplete(state, step, cond))
                        return ([(19900, new PbW().V(1, id).S(2, -10008).ToArray())], false);
                    packets.Add((UpdateReply, new PbW().M(1, Write(quest, state)).ToArray()));
                    if (handIn)
                        packets.Add((GetReply, new PbW().B(1, List(profile)).ToArray()));
                    return (packets, submitted);
                }
                default:
                {
                    bool synced = SyncLobbyProgress(profile);
                    if (!profile.Quests.TryGetValue(quest, out DQuest? state) || state.Claimed || state.Order.Count == 0
                        || state.Order.Any(step => !IsComplete(state, step, ConditionFor(step)))
                        || !RawTables.ById("EsQuestMainData").TryGetValue(quest, out PbMsg? row))
                        return ([(19900, new PbW().V(1, id).S(2, -10008).ToArray())], synced);
                    state.Claimed = true;
                    var changed = new List<PbW>();
                    PbMsg? reward = row.Msg(13);
                    var items = reward?.Nums(1) ?? [];
                    var counts = reward?.Nums(2) ?? [];
                    var money = new List<uint>();
                    for (int i = 0; i < items.Count; i++)
                    {
                        uint cfg = (uint)items[i], amount = i < counts.Count ? (uint)counts[i] : 1;
                        if (IsCurrency(cfg))
                        {
                            profile.Ammo[cfg] = profile.Ammo.GetValueOrDefault(cfg) + amount;
                            money.Add(cfg);
                        }
                        else
                            DarkovHub.GiveBagThenStash(profile, cfg, amount, changed);
                    }

                    var update = new PbW();
                    foreach (PbW slot in changed)
                        update.M(1, slot);
                    foreach (uint cfg in money)
                        update.M(2, new PbW().V(1, cfg).V(2, profile.Ammo.GetValueOrDefault(cfg)));
                    return ([(FinishReply, new PbW().V(1, quest).ToArray()), (DarkovHub.ItemUpdate, update.ToArray())], true);
                }
            }
        }

        /// <summary>The quest block of a room update (component 14).</summary>
        public static PbW? Component(DarkovProfile profile)
        {
            var current = profile.Quests.Where(p => !p.Value.Claimed).OrderBy(p => p.Key).FirstOrDefault();
            return current.Value is null ? null : new PbW().M(1, Write(current.Key, current.Value));
        }
    }
}
