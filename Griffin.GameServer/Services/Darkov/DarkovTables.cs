namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>
    /// Cached table-driven rules for Darkov (危区探遗), parsed directly from client <c>.bytes</c> tables
    /// (<c>EsInterMainData</c>, <c>EsIobjInteractData</c>, <c>EsDropPlanData</c>, <c>EsExplorationEnumData</c>,
    /// <c>EsTechLevelData</c>, <c>EsTechUpgradeData</c>, <c>EsQuestMainData</c>) so container loot, item consumption,
    /// persistent world states, exploration counters, tech bonuses, and weekly quests never rely on magic numbers.
    /// </summary>
    public static class DarkovTables
    {
        private sealed record Snapshot(
            HashSet<uint> DropPlans,
            HashSet<uint> ContainerKinds,
            HashSet<uint> OpenLootStates,
            HashSet<uint> OpenLootTargetStates,
            HashSet<uint> ConsumeItemStates,
            HashSet<uint> PermanentEffectStates,
            Dictionary<uint, uint> AnimNextStates,
            HashSet<uint> SupplyExplorationKinds,
            Dictionary<uint, List<uint>> WeeklyQuestPool);

        private static Snapshot? cached;

        private static Snapshot Data => cached ??= Build();

        private static Snapshot Build()
        {
            var dropPlans = new HashSet<uint>();
            foreach (PbMsg r in RawTables.Rows("EsDropPlanData"))
                if (r.U(1) is var id and > 0)
                    dropPlans.Add((uint)id);

            var containerKinds = new HashSet<uint>();
            foreach (PbMsg r in RawTables.Rows("EsInterMainData"))
            {
                uint kind = (uint)r.U(1);
                uint type = (uint)r.U(5);
                if (kind != 0 && type is 2 or 32)
                    containerKinds.Add(kind);
            }

            var openLootStates = new HashSet<uint>();
            var openLootTargetStates = new HashSet<uint>();
            var consumeItemStates = new HashSet<uint>();
            var permanentEffectStates = new HashSet<uint>();
            var animNextStates = new Dictionary<uint, uint>();

            foreach (PbMsg r in RawTables.Rows("EsIobjInteractData"))
            {
                uint st = (uint)r.U(1);
                if (st == 0) continue;

                string f5 = r.Str(5);
                if (!string.IsNullOrEmpty(f5))
                {
                    foreach (string cond in f5.Replace('|', '&').Split('&', StringSplitOptions.RemoveEmptyEntries))
                        if (cond.Trim().Split(':')[0] == "1")
                            consumeItemStates.Add(st);
                }

                string f6 = r.Str(6);
                if (!string.IsNullOrEmpty(f6))
                {
                    string[] effs = f6.Split(';', StringSplitOptions.RemoveEmptyEntries);
                    bool hasOpen = false;
                    uint nextSt = 0;
                    foreach (string rawEff in effs)
                    {
                        string eff = rawEff.Trim();
                        if (eff == "1")
                            hasOpen = true;
                        else if (eff == "9")
                            permanentEffectStates.Add(st);
                        else if (eff.StartsWith("5:", StringComparison.Ordinal) && uint.TryParse(eff[2..], out uint ns) && ns != 0)
                            nextSt = ns;
                    }
                    if (hasOpen)
                    {
                        openLootStates.Add(st);
                        if (nextSt != 0)
                            openLootTargetStates.Add(nextSt);
                    }
                }

                string f22 = r.Str(22);
                if (!string.IsNullOrEmpty(f22))
                {
                    foreach (string rawEff in f22.Split(';', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string eff = rawEff.Trim();
                        if (eff.StartsWith("5:", StringComparison.Ordinal) && uint.TryParse(eff[2..], out uint ns) && ns != 0)
                            animNextStates[st] = ns;
                    }
                }
            }

            // Include settled animation states of open-loot transitions (e.g. 108 -> 109, 127 -> 128)
            foreach (uint t in openLootTargetStates.ToList())
                if (animNextStates.TryGetValue(t, out uint settled))
                    openLootTargetStates.Add(settled);

            var supplyKinds = new HashSet<uint> { 111, 113, 152, 153, 141, 143 };
            foreach (PbMsg r in RawTables.Rows("EsExplorationEnumData"))
            {
                if (r.U(1) != 1) continue;
                var parsed = r.Nums(5).Select(x => (uint)x).Where(x => x != 0).ToList();
                if (parsed.Count > 0)
                    supplyKinds = [.. parsed];
            }

            var weeklyPool = new Dictionary<uint, List<uint>> { [1] = [], [2] = [], [3] = [] };
            foreach (PbMsg r in RawTables.Rows("EsQuestMainData"))
            {
                if (r.U(5) != 4) continue; // f5 == 4: weekly season quest
                uint qid = (uint)r.U(1);
                uint tier = (uint)r.U(17);
                if (qid != 0 && weeklyPool.TryGetValue(tier, out var list))
                    list.Add(qid);
            }
            foreach (var list in weeklyPool.Values)
                list.Sort();

            return new Snapshot(dropPlans, containerKinds, openLootStates, openLootTargetStates,
                consumeItemStates, permanentEffectStates, animNextStates, supplyKinds, weeklyPool);
        }

        public static bool IsDropPlan(uint planId) => planId != 0 && Data.DropPlans.Contains(planId);

        public static bool IsContainerKind(uint kind) => Data.ContainerKinds.Contains(kind);

        public static bool IsOpenLootState(uint state) => Data.OpenLootStates.Contains(state);

        public static bool IsOpenLootTransition(uint prevState, uint nextState) =>
            Data.OpenLootStates.Contains(prevState) || Data.OpenLootTargetStates.Contains(nextState);

        public static bool ConsumesItem(uint prevState) => Data.ConsumeItemStates.Contains(prevState);

        /// <summary>Follows <c>EsIobjInteractData.f22</c> animation-end transitions (e.g. 306->308, 297->298, 119->120, 613->614) to the settled state.</summary>
        public static uint SettledStateOf(uint state)
        {
            uint cur = state;
            for (int hop = 0; hop < 4; hop++)
            {
                if (Data.AnimNextStates.TryGetValue(cur, out uint next) && next != 0 && next != cur)
                    cur = next;
                else
                    break;
            }
            return cur;
        }

        /// <summary>
        /// True when an interactive object state change represents a permanent cross-raid map unlock/repair/collectible:
        /// - <c>EsIobjInteractData.f6</c> contains effect <c>9</c> (permanent shortcut/key doors 296/304/306/333 -> 298/308)
        /// - Repairable bridges &amp; structures (<c>kind 310/318</c> bridge 208->209, <c>kind 397</c> repair 295->220)
        /// - Permanent key/password/world-level doors (<c>kind 201/202/206/207/208/210/213/216/220/222</c>)
        /// - One-time famous-gun box (<c>kind 196</c> 118->120) &amp; green balls (<c>kind 501/502/503/507/508</c> -> 614/605).
        /// Per-raid loot containers (密藏箱/普通箱/装备箱) return false so they refresh cleanly on every raid!
        /// </summary>
        public static bool IsPersistentWorldObject(uint kind, uint prevState, uint nextState)
        {
            if (nextState == 0 || nextState == prevState)
                return false;
            if (Data.PermanentEffectStates.Contains(prevState) || Data.PermanentEffectStates.Contains(nextState))
                return true;
            return kind switch
            {
                310 or 318 or 397 => nextState is 209 or 220 || prevState is 208 or 295, // repairable bridges & map repairs
                201 or 202 or 206 or 207 or 208 or 210 or 213 or 216 or 220 or 222 => nextState is 297 or 298 or 305 or 306 or 308 or 315,
                196 => nextState is 119 or 120,               // one-time famous-gun stash
                329 or 330 or 332 => nextState == 422,        // solved template 1002 pedals
                333 => nextState == 418,                      // disarmed magnetic fog trap
                501 or 502 or 503 or 504 or 505 or 507 or 508 => nextState is 602 or 605 or 613 or 614 or 615, // green balls (incl. trapped 504 & hidden 505)
                _ => false,
            };
        }

        public static bool IsSupplyExplorationKind(uint kind) => Data.SupplyExplorationKinds.Contains(kind);

        public static IReadOnlyDictionary<uint, List<uint>> WeeklyQuestPool => Data.WeeklyQuestPool;

        // ---- Tech / Facility Bonuses (EsTechLevelData -> EsTechUpgradeData) ------------------------------------------------------------------------

        private static IEnumerable<(uint EffType, uint Param1, long Value)> ActiveTechUpgrades(DarkovProfile profile)
        {
            if (profile.TechLevels.Count == 0)
                yield break;
            var groups = new HashSet<uint>();
            foreach (PbMsg r in RawTables.Rows("EsTechLevelData"))
            {
                uint depart = (uint)r.U(2);
                uint lv = (uint)r.U(4);
                if (profile.TechLevels.TryGetValue(depart, out uint cur) && lv <= cur && r.U(7) is var grp and > 0)
                    groups.Add((uint)grp);
            }
            if (groups.Count == 0)
                yield break;
            foreach (PbMsg u in RawTables.Rows("EsTechUpgradeData"))
            {
                if (!groups.Contains((uint)u.U(2))) continue;
                yield return ((uint)u.U(3), (uint)u.U(4), unchecked((long)u.U(5)));
            }
        }

        /// <summary>Total extra stash slots from Trade Station (<c>EsTechUpgradeData</c> eff=14, attr=9001: +10/+15 per tier, up to +100).</summary>
        public static int TechStashBonus(DarkovProfile profile)
        {
            long sum = 0;
            foreach (var (eff, attr, val) in ActiveTechUpgrades(profile))
                if (eff == 14 && attr == 9001 && val > 0)
                    sum += val;
            return (int)Math.Clamp(sum, 0, 200);
        }

        /// <summary>Craft queue slots unlocked for a specific workshop department (<c>EsTechUpgradeData</c> eff=9, param1=depart: 1..2 slots per station).</summary>
        public static int TechCraftSlotsForDepart(DarkovProfile profile, uint depart)
        {
            if (depart is not (1 or 2 or 3))
                return 0;
            long sum = 0;
            foreach (var (eff, param1, val) in ActiveTechUpgrades(profile))
                if (eff == 9 && param1 == depart && val > 0)
                    sum += val;
            return (int)Math.Clamp(sum, 0, 4);
        }

        /// <summary>Total extra workbench craft slots from workshop upgrades (<c>EsTechUpgradeData</c> eff=9).</summary>
        public static int TechCraftSlotBonus(DarkovProfile profile)
        {
            long sum = 0;
            foreach (var (eff, _, val) in ActiveTechUpgrades(profile))
                if (eff == 9 && val > 0)
                    sum += val;
            return (int)Math.Clamp(sum, 0, 6);
        }

        /// <summary>Crafting speed bonus in permille (<c>EsTechUpgradeData</c> eff=4, e.g. 150 = +15%); filtered by <paramref name="depart"/> when non-zero.</summary>
        public static long TechCraftSpeedPermille(DarkovProfile profile, uint depart = 0)
        {
            long sum = 0;
            foreach (var (eff, param1, val) in ActiveTechUpgrades(profile))
                if (eff == 4 && val > 0 && (depart == 0 || param1 == 0 || param1 == depart))
                    sum += val;
            return Math.Clamp(sum, 0, 1500);
        }

        /// <summary>Repair cost discount in permille from Repair Station (<c>EsTechUpgradeData</c> eff=14, attr=9007, negative signed int64).</summary>
        public static long TechRepairDiscountPermille(DarkovProfile profile)
        {
            long discount = 0;
            foreach (var (eff, attr, val) in ActiveTechUpgrades(profile))
                if (eff == 14 && attr == 9007 && val < 0)
                    discount += -val;
            return Math.Clamp(discount, 0, 800);
        }

        private static uint TechEffectBase(uint effectId, uint fallback) =>
            RawTables.ById("EsTechEffectData").TryGetValue(effectId, out PbMsg? row) && row.U(5) > 0
                ? (uint)row.U(5)
                : fallback;

        /// <summary>
        /// Current Trade Level (<c>EsTechEffectData</c> eff=7, base 1 + Trade Station Lv 2/4/7/10 each +1 => 1..5).
        /// Gates <c>EsGoodsData</c> rows with <c>f14 = 4 (store_limit)</c>.
        /// </summary>
        public static uint TechTradeLevel(DarkovProfile profile)
        {
            long level = TechEffectBase(7, 1);
            foreach (var (eff, _, val) in ActiveTechUpgrades(profile))
                if (eff == 7 && val > 0)
                    level += val;
            return (uint)Math.Clamp(level, 1, 99);
        }

        /// <summary>
        /// Current Black Market Level (<c>EsTechEffectData</c> eff=8, base 1 + Trade Station Lv 6/9/12 each +1 => 1..4).
        /// Gates <c>EsGoodsData</c> rows with <c>f14 = 5 (blackstore_limit)</c>.
        /// </summary>
        public static uint TechBlackStoreLevel(DarkovProfile profile)
        {
            long level = TechEffectBase(8, 1);
            foreach (var (eff, _, val) in ActiveTechUpgrades(profile))
                if (eff == 8 && val > 0)
                    level += val;
            return (uint)Math.Clamp(level, 1, 99);
        }

        /// <summary>
        /// Evaluates <c>EsGoodsData</c> unlock gate (<c>f14</c> = <c>EsGoodsShowDescData</c> id, <c>f15</c> = required threshold):
        /// 1=level_limit (阅历等级), 2=item_limit (图鉴获得), 3=quest_limit (任务完成),
        /// 4=store_limit (交易等级), 5=blackstore_limit (暗商等级), 6=difficult_limit (探遗深度).
        /// </summary>
        public static bool IsStoreGoodUnlocked(DarkovProfile profile, PbMsg good)
        {
            uint unlockType = (uint)good.U(14);
            uint unlockParam = (uint)good.U(15);
            if (unlockType == 0 || unlockParam == 0)
                return true;
            return unlockType switch
            {
                1 => Math.Max(1u, profile.Level) >= unlockParam,
                2 => profile.GalleryItems.Contains(unlockParam),
                3 => profile.Quests.TryGetValue(unlockParam, out DQuest? q) && q.Claimed,
                4 => TechTradeLevel(profile) >= unlockParam,
                5 => TechBlackStoreLevel(profile) >= unlockParam,
                6 => Math.Max(1u, profile.WorldLevel) >= unlockParam,
                _ => true,
            };
        }

        /// <summary>True for Darkov weapon mods (<c>306xxxxxx</c>, <c>EsWeaponModData</c>: muzzle/optic/grip-stock/magazine) stored in Bag/Stash.</summary>
        public static bool IsWeaponMod(uint cfg) => cfg / 1000000u == 306u;

        /// <summary>True for Darkov weapon co-computing units (<c>319xxxx</c> 协算单元: 生存/火力/机动单元, <c>ItemType=318</c>) stored in <c>Container 11</c>.</summary>
        public static bool IsCoComputeUnit(uint cfg) => cfg / 10000u == 319u;

        /// <summary>Number of co-computing unit slots (<c>weapon.f12.f6</c>) from <c>EsWeaponAttachmentTypeByWeaponTypeData</c>: 3 for exclusive weapons (<c>ItemType=323</c>), 2 for standard weapons (<c>ItemType=337</c>).</summary>
        public static int WeaponAttachmentSlotCount(uint weaponCfg)
        {
            if (weaponCfg != 0 && RawTables.ById("ItemData").TryGetValue(weaponCfg, out PbMsg? row) && row.U(6) == 323)
                return 3;
            return 2;
        }

        /// <summary>
        /// Validates whether <paramref name="modCfg"/> can be mounted into 0-based <c>ModBag</c> (<c>Container 6</c>)
        /// <paramref name="slot"/> (<c>0=Muzzle</c>, <c>1=Optic</c>, <c>2=Grip/Stock</c>, <c>3=Magazine</c>) of <paramref name="weaponCfg"/>
        /// using <c>EsWeaponModData</c>, <c>EsWeaponModTypeData</c>, and <c>DarkovGunConfigData</c>.
        /// </summary>
        public static bool IsWeaponModCompatible(uint weaponCfg, int slot, uint modCfg, out int expectedSlot, out uint gunType)
        {
            expectedSlot = -1;
            gunType = 0;
            if (slot is < 0 or >= 4 || !IsWeaponMod(modCfg))
                return false;

            var modTbl = RawTables.ById("EsWeaponModData");
            var modTypeTbl = RawTables.ById("EsWeaponModTypeData");
            if (modTbl.Count == 0 || modTypeTbl.Count == 0)
                return true;

            if (!modTbl.TryGetValue(modCfg, out PbMsg? modRow))
                return false;
            ulong modTypeId = modRow.U(2);
            if (!modTypeTbl.TryGetValue(modTypeId, out PbMsg? typeRow))
                return false;

            int slot1Based = 0;
            string slotStr = typeRow.Str(3);
            if (!int.TryParse(slotStr, out slot1Based))
                slot1Based = (int)typeRow.U(3);
            if (slot1Based is < 1 or > 4)
                return false;

            expectedSlot = slot1Based - 1;
            if (slot != expectedSlot)
                return false;

            var gunTbl = RawTables.ById("DarkovGunConfigData");
            if (weaponCfg != 0 && gunTbl.TryGetValue(weaponCfg, out PbMsg? gunRow))
            {
                gunType = (uint)gunRow.U(3);
                List<ulong> allowedGunTypes = typeRow.Nums(5);
                if (gunType != 0 && allowedGunTypes.Count > 0 && !allowedGunTypes.Contains(gunType))
                    return false;
            }

            return true;
        }
    }
}
