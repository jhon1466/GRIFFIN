namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>Darkov hub workbench crafting, facility tech upgrades, and season/general talents.</summary>
    public static partial class DarkovHub
    {
        // ---- workbench -------------------------------------------------------------------------------------------------------------------------------

        public static PbW CraftEntry(DCraft craft)
        {
            ulong state = craft.FinishAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds() ? 1UL : 2UL;
            var w = new PbW().V(1, craft.Recipe).V(2, craft.Count).V(3, (ulong)craft.FinishAt).V(4, state);
            var materials = new PbW();
            foreach ((uint cfg, uint count) in craft.Materials)
                materials.M(1, new PbW().V(1, cfg).V(2, count));
            return w.M(5, materials);
        }

        /// <summary>The workbench in <c>SC_GetDarkovInfo</c>: the slots, each empty or with the recipe being made.</summary>
        public static PbW Workbench(DarkovProfile profile)
        {
            var slots = new PbW().V(1, (ulong)profile.Crafts.Count);
            foreach (DCraft? craft in profile.Crafts)
                slots.M(2, craft is null ? new PbW() : CraftEntry(craft));
            return new PbW().V(1, 1).M(2, slots);
        }

        private static (List<(ushort, byte[])>, bool) StartCraft(PbMsg request, DarkovProfile profile)
        {
            PbMsg? order = request.Msg(1);
            uint recipeId = order is null ? 0 : (uint)order.U(1);
            uint times = order is null ? 0 : (uint)Math.Max(1, order.U(2));
            int slot = (int)request.U(2) - 1;
            if (!RawTables.ById("EsUnlockRecipeData").TryGetValue(recipeId, out PbMsg? recipe) || slot < 0 || slot >= profile.Crafts.Count || profile.Crafts[slot] is not null)
                return Refuse();
            var needs = recipe.Msgs(8).Select(m => ((uint)m.U(1), (uint)m.U(2) * times)).ToList();
            var totals = new Dictionary<uint, uint>();
            foreach ((uint cfg, uint amount) in needs)
                totals[cfg] = totals.GetValueOrDefault(cfg) + amount;
            foreach ((uint cfg, uint amount) in totals)
                if (!HasItem(profile, cfg, amount))
                    return Refuse();
            var changed = new List<PbW>();
            foreach ((uint cfg, uint amount) in needs)
                Take(profile, cfg, amount, changed);
            long baseSec = Math.Max(1, (long)recipe.U(12)) * times;
            long speedPermille = DarkovTables.TechCraftSpeedPermille(profile);
            long craftSec = Math.Max(1, baseSec * 1000 / (1000 + speedPermille));
            var craft = new DCraft
            {
                Recipe = recipeId, Count = times, FinishAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + craftSec,
                Materials = needs.ToDictionary(n => n.Item1, n => n.Item2),
            };
            profile.Crafts[slot] = craft;
            var reply = new PbW().M(1, new PbW().M(1, new PbW().V(1, recipeId).V(2, times)).V(2, (ulong)(slot + 1))).M(2, CraftEntry(craft));
            return ([(ItemUpdate, Update(changed)), (CraftReply, reply.ToArray())], true);
        }

        private static (List<(ushort, byte[])>, bool) PickCraft(PbMsg request, DarkovProfile profile)
        {
            PbMsg? pick = request.Msg(1);
            int slot = pick is null ? -1 : (int)pick.U(1) - 1;
            if (slot < 0 || slot >= profile.Crafts.Count || profile.Crafts[slot] is not { } craft || craft.FinishAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                return Refuse();
            PbMsg recipe = RawTables.ById("EsUnlockRecipeData")[craft.Recipe];
            uint craftedCfg = (uint)recipe.U(4);
            var changed = new List<PbW>();
            if (!Give(profile, craftedCfg, craft.Count, changed))
                return Refuse();
            profile.Crafts[slot] = null;
            profile.TotalCrafts += craft.Count;
            if (recipe.U(2) == 2) // EsTechDepartData 2 = 医疗站
                profile.TotalMedicalCrafts += craft.Count;
            var pickPackets = new List<(ushort, byte[])> { (ItemUpdate, Update(changed)), (CraftPickReply, PbW.EchoWrap(request)) };
            foreach (uint qid in DarkovQuests.SyncLobbyProgress(profile, craftedItem: craftedCfg, craftedCount: craft.Count))
                pickPackets.Add((DarkovQuests.UpdateReply, new PbW().M(1, DarkovQuests.Write(qid, profile.Quests[qid])).ToArray()));
            return (pickPackets, true);
        }

        private static (List<(ushort, byte[])>, bool) CancelCraft(PbMsg request, DarkovProfile profile)
        {
            // Verified in Capture #11 seq=22534: official CS 26070 sends varint f1 = slotId (e.g. {1: 2}); accept legacy nested {1: {1: slotId}} too.
            int slot = request.Msg(1) is { } nested && nested.U(1) > 0 ? (int)nested.U(1) - 1 : (int)request.U(1) - 1;
            if (slot < 0 || slot >= profile.Crafts.Count || profile.Crafts[slot] is not { } craft)
                return Refuse();
            var changed = new List<PbW>();
            foreach ((uint cfg, uint amount) in craft.Materials)
                Give(profile, cfg, amount, changed);
            profile.Crafts[slot] = null;
            byte[] echo = request.Msg(1) is not null ? request.Original : PbW.EchoWrap(request);
            return ([(ItemUpdate, Update(changed)), (CraftCancelReply, echo)], true);
        }

        // ---- tech / facilities, weapon upgrades, formation, talents, quick supply --------------------------------------------------------------------

        /// <summary>
        /// Official <c>SC_DarkovGetTechInfo</c> (26065, verified against <c>bundle_cap6.json</c>):
        /// <c>{ f1: { repeated f1: { 1: depart, 2: { 1: level, 2?: {} } } } }</c>.
        /// </summary>
        public static byte[] TechInfoPayload(DarkovProfile profile)
        {
            var inner = new PbW();
            foreach ((uint depart, uint level) in profile.TechLevels.Where(p => p.Value > 0).OrderBy(p => p.Key))
            {
                var info = new PbW().V(1, level);
                if (depart is 1 or 2 or 3)
                    info.M(2, new PbW());
                inner.M(1, new PbW().V(1, depart).M(2, info));
            }
            return new PbW().M(1, inner).ToArray();
        }

        internal static List<(ushort, byte[])> TechStatePackets(DarkovProfile profile)
        {
            var packets = new List<(ushort, byte[])> { (GetTechInfoReply, TechInfoPayload(profile)) };
            // Follow the snapshot with individual station updates so the hub screen resyncs after login/settlement (PR #21).
            foreach ((uint depart, uint level) in profile.TechLevels.Where(p => p.Value > 0).OrderBy(p => p.Key))
                packets.Add((TechUpgradeReply, new PbW().M(1, new PbW().V(1, depart).V(2, level)).ToArray()));
            return packets;
        }

        private static (List<(ushort, byte[])>, bool) UpgradeTech(PbMsg request, DarkovProfile profile)
        {
            uint depart = (uint)request.U(1), level = (uint)request.U(2);
            uint current = profile.TechLevels.GetValueOrDefault(depart);
            if (level <= current)
                return ([(TechUpgradeReply, new PbW().M(1, new PbW().V(1, depart).V(2, current)).ToArray())], false);
            // every level in between is paid, and all of them must exist
            var steps = RawTables.Rows("EsTechLevelData").Where(r => r.U(2) == depart && r.U(4) > current && r.U(4) <= level).ToList();
            if ((uint)steps.Count != level - current)
                return Refuse();
            uint cost = (uint)steps.Sum(r => (long)r.U(6));
            if (cost > profile.Ammo.GetValueOrDefault(Money))
                return Refuse();
            int stashBefore = profile.EffectiveStashSlots();
            if (cost > 0)
                profile.Ammo[Money] = profile.Ammo.GetValueOrDefault(Money) - cost;
            profile.TechLevels[depart] = level;
            profile.Normalize();
            var packets = new List<(ushort, byte[])> { (TechUpgradeReply, new PbW().M(1, new PbW().V(1, depart).V(2, level)).ToArray()) };
            if (cost > 0)
                packets.Add((ItemUpdate, Update([], profile, [Money])));
            foreach (uint qid in DarkovQuests.SyncLobbyProgress(profile))
                packets.Add((DarkovQuests.UpdateReply, new PbW().M(1, DarkovQuests.Write(qid, profile.Quests[qid])).ToArray()));
            if (profile.EffectiveStashSlots() != stashBefore)
                packets.Add(ContainerCapSync(3, profile));
            if (depart == 5)
                packets.Add((StoreInfoReply, StoreList(profile, 1).ToArray()));
            return (packets, true);
        }

        private static (List<(ushort, byte[])>, bool) EnableSeasonTalent(PbMsg request, DarkovProfile profile)
        {
            uint season = (uint)request.U(1), nodeId = (uint)request.U(2), level = (uint)request.U(3);
            uint current = profile.SeasonTalents.GetValueOrDefault(nodeId);
            // every level in between is paid, and all of them must exist; lowering a node costs nothing
            var steps = RawTables.Rows("SeasonTalentNodeData").Where(r => r.U(2) == nodeId && r.U(4) > current && r.U(4) <= level).ToList();
            if (level > current && (uint)steps.Count != level - current)
                return Refuse();
            uint cost = (uint)steps.Sum(r => (long)r.U(8));
            if (cost > profile.Ammo.GetValueOrDefault(Money))
                return Refuse();
            var extraTotals = new Dictionary<uint, uint>();
            foreach (PbMsg step in steps)
                if (step.Msg(9) is { } extra && extra.U(1) != 0 && extra.U(2) != 0)
                    extraTotals[(uint)extra.U(1)] = extraTotals.GetValueOrDefault((uint)extra.U(1)) + (uint)extra.U(2);
            foreach ((uint cfg, uint cnt) in extraTotals)
                if (!HasItem(profile, cfg, cnt))
                    return Refuse();
            int bagBefore = profile.EffectiveBagSlots();
            var changed = new List<PbW>();
            foreach ((uint cfg, uint cnt) in extraTotals)
                Take(profile, cfg, cnt, changed);
            if (cost > 0)
                profile.Ammo[Money] = profile.Ammo.GetValueOrDefault(Money) - cost;
            profile.SeasonTalents[nodeId] = level;
            profile.Normalize();
            var packets = new List<(ushort, byte[])> { (26036, request.Original) };
            if (cost > 0 || changed.Count > 0)
                packets.Add((ItemUpdate, Update(changed, profile, cost > 0 ? [Money] : [])));
            if (profile.EffectiveBagSlots() != bagBefore)
                packets.Add(ContainerCapSync(0, profile));
            foreach (uint qid in DarkovQuests.SyncLobbyProgress(profile))
                packets.Add((DarkovQuests.UpdateReply, new PbW().M(1, DarkovQuests.Write(qid, profile.Quests[qid])).ToArray()));
            return (packets, true);
        }

        private static (List<(ushort, byte[])>, bool) EnableGeneralTalent(PbMsg request, DarkovProfile profile)
        {
            foreach (ulong n in request.Nums(1))
                if (n != 0 && !profile.GeneralTalents.Contains((uint)n))
                    profile.GeneralTalents.Add((uint)n);
            var packets = new List<(ushort, byte[])> { (26032, request.Original) };
            foreach (uint qid in DarkovQuests.SyncLobbyProgress(profile))
                packets.Add((DarkovQuests.UpdateReply, new PbW().M(1, DarkovQuests.Write(qid, profile.Quests[qid])).ToArray()));
            return (packets, true);
        }

        private static (List<(ushort, byte[])>, bool) ResetGeneralTalent(DarkovProfile profile)
        {
            profile.GeneralTalents.Clear();
            return ([(26034, new PbW().ToArray())], true);
        }

        private static (List<(ushort, byte[])>, bool) ResetSeasonTalent(PbMsg request, DarkovProfile profile)
        {
            // Verified in Capture #11 seq=408 (CS 26037 -> SC 26038 + SC 10377):
            // SC 26038 f1=season, repeated f2=reset nodes {1: nodeId, 2: oldLevel}, repeated f3=refunded items & currency {1: cfg, 2: count}.
            uint season = (uint)request.U(1);
            if (season == 0) season = 1;
            var targets = request.Nums(2).Select(x => (uint)x).ToList();
            int bagBefore = profile.EffectiveBagSlots();
            uint refundMoney = 0;
            var refundItems = new Dictionary<uint, uint>();
            var resetNodes = new List<(uint NodeId, uint OldLevel)>();
            var nodesToClear = targets.Count > 0 ? targets : profile.SeasonTalents.Keys.ToList();
            foreach (uint nodeId in nodesToClear)
            {
                if (!profile.SeasonTalents.TryGetValue(nodeId, out uint cur) || cur == 0) continue;
                resetNodes.Add((nodeId, cur));
                foreach (PbMsg row in RawTables.Rows("SeasonTalentNodeData").Where(r => r.U(2) == nodeId && r.U(4) <= cur))
                {
                    refundMoney += (uint)row.U(8);
                    if (row.Msg(9) is { } extra && extra.U(1) != 0 && extra.U(2) != 0)
                    {
                        uint cfg = (uint)extra.U(1), cnt = (uint)extra.U(2);
                        refundItems[cfg] = refundItems.GetValueOrDefault(cfg) + cnt;
                    }
                }
                profile.SeasonTalents.Remove(nodeId);
            }
            profile.Normalize();

            var w = new PbW().V(1, season);
            foreach ((uint nodeId, uint oldLv) in resetNodes)
                w.M(2, new PbW().V(1, nodeId).V(2, oldLv));

            var changedSlots = new List<PbW>();
            foreach ((uint cfg, uint cnt) in refundItems)
            {
                GiveBagThenStash(profile, cfg, cnt, changedSlots);
                w.M(3, new PbW().V(1, cfg).V(2, cnt));
            }
            if (refundMoney > 0)
            {
                profile.Ammo[Money] = profile.Ammo.GetValueOrDefault(Money) + refundMoney;
                w.M(3, new PbW().V(1, Money).V(2, refundMoney));
            }

            var packets = new List<(ushort, byte[])> { (26038, w.ToArray()) };
            if (changedSlots.Count > 0 || refundMoney > 0)
                packets.Add((ItemUpdate, Update(changedSlots, profile, refundMoney > 0 ? [Money] : [])));
            if (profile.EffectiveBagSlots() != bagBefore)
                packets.Add(ContainerCapSync(0, profile));
            return (packets, true);
        }

        internal static byte[] TalentInfoPayload(DarkovProfile profile)
        {
            var w = new PbW();
            if (profile.GeneralTalents.Count > 0)
                w.Packed(1, profile.GeneralTalents.Select(t => (ulong)t));
            var activeSeason = profile.SeasonTalents.Where(p => p.Value > 0).OrderBy(p => p.Key).ToList();
            if (activeSeason.Count > 0)
            {
                var season = new PbW();
                foreach ((uint nodeId, uint level) in activeSeason)
                    season.M(1, new PbW().V(1, nodeId).V(2, level));
                w.M(2, new PbW().V(1, 1).M(2, season));
            }
            return w.ToArray();
        }

        private static (List<(ushort, byte[])>, bool) GetTalentInfo(DarkovProfile profile) =>
            ([(GetTalentReply, TalentInfoPayload(profile))], false);

        private static (List<(ushort, byte[])>, bool) SpeedCraft(PbMsg request, DarkovProfile profile)
        {
            int slot = (int)request.U(1) - 1;
            if (slot < 0 || slot >= profile.Crafts.Count || profile.Crafts[slot] is not { } craft)
                return Refuse();
            craft.FinishAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1;
            var reply = new PbW().B(1, request.Original).M(2, CraftEntry(craft));
            return ([(CraftSpeedReply, reply.ToArray())], true);
        }

    }
}
