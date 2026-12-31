namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>Darkov hub workbench crafting, facility tech upgrades, and season/general talents.</summary>
    public static partial class DarkovHub
    {
        // ---- workbench -------------------------------------------------------------------------------------------------------------------------------

        private static Dictionary<uint, uint> RecipeMaterials(PbMsg recipe, uint times)
        {
            // EsUnlockRecipeData f8 encodes material costs as { f1: repeated/packed cfgs, f2: repeated/packed counts }
            // (single-material rows use varints; multi-material AP ammo / gear rows use packed bytes).
            var totals = new Dictionary<uint, uint>();
            foreach (PbMsg costMsg in recipe.Msgs(8))
            {
                var cfgs = costMsg.Nums(1);
                var counts = costMsg.Nums(2);
                for (int i = 0; i < cfgs.Count; i++)
                {
                    uint cfg = (uint)cfgs[i];
                    uint cnt = (i < counts.Count ? (uint)counts[i] : 1u) * times;
                    if (cfg != 0 && cnt != 0)
                        totals[cfg] = totals.GetValueOrDefault(cfg) + cnt;
                }
            }
            return totals;
        }

        private static uint RecipeOutputCount(PbMsg recipe, uint times) =>
            times * (uint)Math.Max(1UL, recipe.U(10));

        private static bool IsMedicalRecipe(PbMsg recipe) =>
            // EsCraftTypeData (recipe f3): 6=医疗, 9=生存恢复品, 10=稳态恢复品, 12=心智恢复品
            recipe.U(3) is 6 or 9 or 10 or 12;

        public static PbW CraftEntry(DCraft craft)
        {
            // Official SC 26023 / SC 26065 (verified Mobile #14 seq=38650 & Capture #6 seq=76375):
            //   f1=recipeId, f2=times, f3=finishAt, f4=totalOutputCount (times * recipe.f10), f5=consumedMaterials
            uint totalOutput = RawTables.ById("EsUnlockRecipeData").TryGetValue(craft.Recipe, out PbMsg? recipe)
                ? RecipeOutputCount(recipe, craft.Count)
                : Math.Max(1u, craft.Count);
            var w = new PbW().V(1, craft.Recipe).V(2, craft.Count).V(3, (ulong)craft.FinishAt).V(4, totalOutput);
            var materials = new PbW();
            foreach ((uint cfg, uint count) in craft.Materials)
                materials.M(1, new PbW().V(1, cfg).V(2, count));
            return w.M(5, materials);
        }

        /// <summary>The legacy workbench summary in <c>SC_GetDarkovInfo.f11</c> (official servers always send 3 slots; live multi-slot queues travel in <c>SC 26065</c>).</summary>
        public static PbW Workbench(DarkovProfile profile)
        {
            var slots = new PbW().V(1, 3);
            for (int i = 0; i < 3; i++)
                slots.M(2, new PbW());
            return new PbW().V(1, 1).M(2, slots);
        }

        private static (List<(ushort, byte[])>, bool) StartCraft(PbMsg request, DarkovProfile profile, Func<uint, uint, bool>? spendMain = null)
        {
            PbMsg? order = request.Msg(1);
            uint recipeId = order is null ? 0 : (uint)order.U(1);
            uint times = order is null ? 0 : (uint)Math.Max(1, order.U(2));
            uint depart = (uint)request.U(2);
            int queueIdx = (int)request.U(3);
            bool instant = request.U(5) != 0;
            if (!RawTables.ById("EsUnlockRecipeData").TryGetValue(recipeId, out PbMsg? recipe)
                || depart is not (1 or 2 or 3))
                return Refuse();
            List<DCraft?> queue = profile.CraftQueue(depart);
            if (queueIdx < 0 || queueIdx >= queue.Count || (!instant && queue[queueIdx] is not null))
                return Refuse();

            var totals = RecipeMaterials(recipe, times);
            foreach ((uint cfg, uint amount) in totals)
                if (!HasItem(profile, cfg, amount))
                    return Refuse();

            long baseSec = Math.Max(1, (long)recipe.U(12)) * times;
            long speedPermille = DarkovTables.TechCraftSpeedPermille(profile, depart);
            long craftSec = Math.Max(1, baseSec * 1000 / (1000 + speedPermille));

            // Instant Craft (CS 26022 with f5 != 0, verified Mobile #14 seq=38955..38959):
            //   Consumes 制造加急凭证 (GlobalDarkovData f102=3041002, f103=600s/voucher) first, buying shortfall
            //   at EsGoodsData[1088] price (30 x Item 1 per voucher) via spendMain, delivers output immediately into
            //   Bag->Stash (with IsModDur=true for 306xxxxxx), emits SC 11216(source=516) + SC 26023({1: req}, NO f2) + SC 10377.
            if (instant)
            {
                const uint VoucherCfg = 3041002;
                long unitSec = 600;
                uint voucherPrice = 30;
                uint mainCurrencyId = 1;
                var globalRows = RawTables.Rows("GlobalDarkovData");
                if (globalRows.Count > 0 && globalRows[0].U(103) > 0)
                    unitSec = (long)globalRows[0].U(103);
                if (RawTables.ById("EsGoodsData").TryGetValue(1088, out PbMsg? vGood) && vGood.Msg(5) is { } vPrice && vPrice.U(1) != 0 && vPrice.U(2) > 0)
                {
                    mainCurrencyId = (uint)vPrice.U(1);
                    voucherPrice = (uint)vPrice.U(2);
                }

                uint vouchersNeeded = (uint)Math.Max(1L, (craftSec + unitSec - 1L) / unitSec);
                uint haveVouchers = profile.Ammo.GetValueOrDefault(VoucherCfg);
                uint useVouchers = Math.Min(haveVouchers, vouchersNeeded);
                uint shortfall = vouchersNeeded - useVouchers;
                uint mainCost = shortfall * voucherPrice;

                // Stage inventory mutation on a clone first so storage-full or insufficient currency never half-mutates profile
                DarkovProfile pending = DarkovProfiles.Clone(profile);
                var changed = new List<PbW>();
                var changedMoney = new HashSet<uint>();
                foreach ((uint cfg, uint amount) in totals)
                    if (!Take(pending, cfg, amount, changed))
                        return Refuse();

                uint craftedCfg = (uint)recipe.U(4);
                uint totalOut = RecipeOutputCount(recipe, times);
                if (!GiveBagThenStash(pending, craftedCfg, totalOut, changed))
                    return Refuse();

                if (mainCost > 0)
                {
                    if (spendMain is not null)
                    {
                        if (!spendMain(mainCurrencyId, mainCost))
                            return Refuse();
                    }
                    else
                    {
                        uint haveMain = pending.Ammo.GetValueOrDefault(mainCurrencyId);
                        if (haveMain < mainCost)
                            return Refuse();
                        pending.Ammo[mainCurrencyId] = haveMain - mainCost;
                        changedMoney.Add(mainCurrencyId);
                    }
                }
                if (useVouchers > 0)
                {
                    pending.Ammo[VoucherCfg] = haveVouchers - useVouchers;
                    changedMoney.Add(VoucherCfg);
                }

                profile.Bag = pending.Bag;
                profile.Stash = pending.Stash;
                profile.Ammo = pending.Ammo;
                profile.NextUid = pending.NextUid;
                profile.RecordGallery(craftedCfg);
                profile.TotalCrafts += times;
                if (IsMedicalRecipe(recipe))
                    profile.TotalMedicalCrafts += times;

                var instantPackets = new List<(ushort, byte[])>
                {
                    DropCollectPacket([(craftedCfg, totalOut)], 516),
                    (CraftReply, PbW.EchoWrap(request)),
                    (ItemUpdate, Update(changed, profile, changedMoney)),
                };
                foreach (uint qid in DarkovQuests.SyncLobbyProgress(profile, craftedItem: craftedCfg, craftedCount: totalOut))
                    instantPackets.Add((DarkovQuests.UpdateReply, new PbW().M(1, DarkovQuests.Write(qid, profile.Quests[qid])).ToArray()));
                return (instantPackets, true);
            }

            var timedChanged = new List<PbW>();
            foreach ((uint cfg, uint amount) in totals)
                Take(profile, cfg, amount, timedChanged);
            var craft = new DCraft
            {
                Recipe = recipeId, Count = times, FinishAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + craftSec,
                Materials = totals,
            };
            queue[queueIdx] = craft;
            profile.SyncLegacyCrafts();
            // Official SC 26023 (verified Mobile #17 L41694): f1 echoes full CS 26022 request (incl. f3 queueIndex), f2 = CraftEntry.
            var reply = new PbW().B(1, request.Original).M(2, CraftEntry(craft));
            return ([(ItemUpdate, Update(timedChanged)), (CraftReply, reply.ToArray())], true);
        }

        private static (List<(ushort, byte[])>, bool) PickCraft(PbMsg request, DarkovProfile profile)
        {
            // Official CS 26068: repeated f1 = { 1: depart (1..3), 2?: { 1: packed 0-based queueIndices } }.
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var picks = request.Msgs(1).ToList();
            if (picks.Count == 0)
                return Refuse();
            var toPick = new List<(uint Depart, int Index, DCraft Craft, PbMsg Recipe, uint OutputCfg, uint OutputCount)>();
            var seen = new HashSet<(uint, int)>();
            var recipeTbl = RawTables.ById("EsUnlockRecipeData");
            foreach (PbMsg pick in picks)
            {
                uint depart = (uint)pick.U(1);
                if (depart is not (1 or 2 or 3))
                    continue;
                List<DCraft?> queue = profile.CraftQueue(depart);
                var indices = pick.Msg(2)?.Nums(1).Select(x => (int)x).Distinct().ToList() ?? [];
                if (indices.Count == 0)
                    indices.Add(0);
                foreach (int idx in indices)
                {
                    if (!seen.Add((depart, idx)))
                        continue;
                    if (idx < 0 || idx >= queue.Count || queue[idx] is not { } craft || craft.FinishAt > now)
                        continue;
                    if (!recipeTbl.TryGetValue(craft.Recipe, out PbMsg? recipe))
                        continue;
                    toPick.Add((depart, idx, craft, recipe, (uint)recipe.U(4), RecipeOutputCount(recipe, craft.Count)));
                }
            }
            if (toPick.Count == 0)
                return Refuse();

            DarkovProfile pending = DarkovProfiles.Clone(profile);
            var changed = new List<PbW>();
            var drops = new List<(uint ItemId, uint Count)>();
            // Official SC 26069 / 10377 (verified across all CraftPick captures):
            //   delivers totalOut (= craft.Count * recipe.f10) into Bag first then Stash, and emits SC 11216 (source=516).
            foreach (var item in toPick)
            {
                if (!GiveBagThenStash(pending, item.OutputCfg, item.OutputCount, changed))
                    return Refuse();
                drops.Add((item.OutputCfg, item.OutputCount));
            }
            profile.Bag = pending.Bag;
            profile.Stash = pending.Stash;
            profile.NextUid = pending.NextUid;
            var questUpdates = new HashSet<uint>();
            foreach (var item in toPick)
            {
                profile.RecordGallery(item.OutputCfg);
                profile.CraftQueue(item.Depart)[item.Index] = null;
                profile.TotalCrafts += item.Craft.Count;
                if (IsMedicalRecipe(item.Recipe))
                    profile.TotalMedicalCrafts += item.Craft.Count;
                foreach (uint qid in DarkovQuests.SyncLobbyProgress(profile, craftedItem: item.OutputCfg, craftedCount: item.OutputCount))
                    questUpdates.Add(qid);
            }
            profile.SyncLegacyCrafts();

            var pickPackets = new List<(ushort, byte[])>
            {
                DropCollectPacket(drops, 516),
                (CraftPickReply, PbW.EchoWrap(request)),
                (ItemUpdate, Update(changed)),
            };
            foreach (uint qid in questUpdates)
                pickPackets.Add((DarkovQuests.UpdateReply, new PbW().M(1, DarkovQuests.Write(qid, profile.Quests[qid])).ToArray()));
            return (pickPackets, true);
        }

        private static (List<(ushort, byte[])>, bool) CancelCraft(PbMsg request, DarkovProfile profile)
        {
            // Verified Capture #11 seq=22534 & Darkov.proto: CS 26070 sends f1 = depart (1..3), f2 = 0-based queueIndex; accept legacy nested {1: {1: depart, 2?: queueIdx}} too.
            PbMsg? nested = request.Msg(1);
            uint depart = nested is not null && nested.U(1) > 0 ? (uint)nested.U(1) : (uint)request.U(1);
            int queueIdx = nested is not null && nested.U(1) > 0 ? (int)nested.U(2) : (int)request.U(2);
            if (depart is not (1 or 2 or 3))
                return Refuse();
            List<DCraft?> queue = profile.CraftQueue(depart);
            if (queueIdx < 0 || queueIdx >= queue.Count || queue[queueIdx] is not { } craft)
                return Refuse();
            var changed = new List<PbW>();
            foreach ((uint cfg, uint amount) in craft.Materials)
                Give(profile, cfg, amount, changed);
            queue[queueIdx] = null;
            profile.SyncLegacyCrafts();
            byte[] echo = nested is not null ? request.Original : PbW.EchoWrap(request);
            return ([(ItemUpdate, Update(changed)), (CraftCancelReply, echo)], true);
        }

        // ---- tech / facilities, weapon upgrades, formation, talents, quick supply --------------------------------------------------------------------

        /// <summary>
        /// Official <c>SC_DarkovGetTechInfo</c> (26065, verified against Mobile #17 L28495/L28899 &amp; Mobile #14 seq=38650):
        /// <c>{ f1: { repeated f1: { 1: depart, 2: { 1: level, repeated 2: CraftEntry | {} } } } }</c>.
        /// Crafting stations (depart 1/2/3) carry one <c>f2</c> entry per unlocked queue slot (1 at Lv.1, 2 at depart1 Lv.4 / depart2 Lv.3 / depart3 Lv.6).
        /// </summary>
        public static byte[] TechInfoPayload(DarkovProfile profile)
        {
            var inner = new PbW();
            foreach ((uint depart, uint level) in profile.TechLevels.Where(p => p.Value > 0).OrderBy(p => p.Key))
            {
                var info = new PbW().V(1, level);
                if (depart is 1 or 2 or 3)
                {
                    List<DCraft?> queue = profile.CraftQueue(depart);
                    int slotCount = Math.Max(1, DarkovTables.TechCraftSlotsForDepart(profile, depart));
                    for (int i = 0; i < Math.Max(slotCount, queue.Count); i++)
                    {
                        DCraft? active = i < queue.Count ? queue[i] : null;
                        if (i < slotCount || active is not null)
                            info.M(2, active is null ? new PbW() : CraftEntry(active));
                    }
                }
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

        private static (List<(ushort, byte[])>, bool) SpeedCraft(PbMsg request, DarkovProfile profile, Func<uint, uint, bool>? spendMain = null)
        {
            // Official CS_DarkovCraftItemSpeed (26072, verified Darkov.proto + Mobile #15 seq=34267 & seq=34477):
            //   f1 = depart (1..3), f2 = 0-based queueIndex (omitted when 0), f3 = speedUpUnits (600s each; consumes 3041002 vouchers first, then 30 x Item 1 per shortfall).
            //   Backward-compatible fallback: if f2 > 0 targets an empty/OOB queue slot while slot 0 is active, interpret f2 as explicit voucher count + f3 as crystal units on slot 0.
            uint depart = (uint)request.U(1);
            if (depart is not (1 or 2 or 3))
                return Refuse();
            List<DCraft?> queue = profile.CraftQueue(depart);
            uint f2 = (uint)request.U(2);
            uint f3 = (uint)request.U(3);

            DCraft? craft;
            bool legacyVoucherSplit = false;
            if (f2 < queue.Count && queue[(int)f2] is { } indexedCraft)
            {
                craft = indexedCraft;
            }
            else if (f2 > 0 && queue.Count > 0 && queue[0] is { } slot0Craft)
            {
                craft = slot0Craft;
                legacyVoucherSplit = true;
            }
            else
            {
                return Refuse();
            }

            const uint VoucherCfg = 3041002;
            long unitSec = 600;
            uint voucherPrice = 30;
            uint mainCurrencyId = 1;
            var globalRows = RawTables.Rows("GlobalDarkovData");
            if (globalRows.Count > 0 && globalRows[0].U(103) > 0)
                unitSec = (long)globalRows[0].U(103);
            if (RawTables.ById("EsGoodsData").TryGetValue(1088, out PbMsg? vGood) && vGood.Msg(5) is { } vPrice && vPrice.U(1) != 0 && vPrice.U(2) > 0)
            {
                mainCurrencyId = (uint)vPrice.U(1);
                voucherPrice = (uint)vPrice.U(2);
            }

            uint totalUnits = legacyVoucherSplit ? f2 + f3 : f3;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var changedMoney = new HashSet<uint>();

            if (totalUnits > 0)
            {
                uint haveVouchers = profile.Ammo.GetValueOrDefault(VoucherCfg);
                uint useVouchers;
                uint crystalUnits;
                if (legacyVoucherSplit)
                {
                    if (f2 > haveVouchers)
                        return Refuse();
                    useVouchers = f2;
                    crystalUnits = f3;
                }
                else
                {
                    useVouchers = Math.Min(haveVouchers, totalUnits);
                    crystalUnits = totalUnits - useVouchers;
                }
                uint mainCost = crystalUnits * voucherPrice;
                if (mainCost > 0)
                {
                    if (spendMain is not null)
                    {
                        if (!spendMain(mainCurrencyId, mainCost))
                            return Refuse();
                    }
                    else
                    {
                        uint haveMain = profile.Ammo.GetValueOrDefault(mainCurrencyId);
                        if (haveMain < mainCost)
                            return Refuse();
                        profile.Ammo[mainCurrencyId] = haveMain - mainCost;
                        changedMoney.Add(mainCurrencyId);
                    }
                }
                if (useVouchers > 0)
                {
                    profile.Ammo[VoucherCfg] = haveVouchers - useVouchers;
                    changedMoney.Add(VoucherCfg);
                }
                craft.FinishAt = Math.Max(now, craft.FinishAt - (long)totalUnits * unitSec);
            }
            else
            {
                // Legacy/unit-test form {1: depart, 2?: queueIdx} with omitted f3: finish immediately
                craft.FinishAt = now - 1;
            }

            var reply = new PbW().B(1, request.Original).M(2, CraftEntry(craft));
            var packets = new List<(ushort, byte[])> { (CraftSpeedReply, reply.ToArray()) };
            if (changedMoney.Count > 0)
                packets.Add((ItemUpdate, Update([], profile, changedMoney)));
            return (packets, true);
        }

    }
}
