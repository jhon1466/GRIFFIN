using Griffin.Common.Proto;

namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>
    /// The requests of the lobby side of the mode that change the account's items (A-145): moving items between the backpack, the storage and the equipment, selling, buying in the
    /// store, repairing. Each one is applied to the <see cref="DarkovProfile"/> and answered the way the official server did (an <c>SC_DarkovItemUpdate</c> push that mirrors the change,
    /// then the reply).
    /// </summary>
    public static class DarkovHub
    {
        public const ushort ItemExchange = 10373, ItemExchangeReply = 10374, SortBag = 10375, SortBagReply = 10376, ItemUpdate = 10377;
        public const ushort StoreInfo = 26016, StoreInfoReply = 26017, StoreSell = 26018, StoreSellReply = 26019, Repair = 26026, RepairReply = 26027;
        public const ushort AutoFill = 26046, AutoFillReply = 26047, StoreBuy = 26042, StoreBuyReply = 26043, ReportError = 19900;

        public const ushort Craft = 26022, CraftReply = 26023, CraftPick = 26068, CraftPickReply = 26069, CraftCancel = 26070, CraftCancelReply = 26071, Exploration = 26054, ExplorationReply = 26055;
        public const ushort LevelReward = 26028, LevelRewardReply = 26029, GetTalentInfo = 26039, GetTalentInfoReply = 26040;
        public const ushort GetTechInfo = 26064, GetTechInfoReply = 26065, TechUpgrade = 26066, TechUpgradeReply = 26067;
        public const ushort WeaponLevelUp = 26093, WeaponLevelUpReply = 26094, QuickSupply = 26109, QuickSupplyReply = 26110, QuickSupplyNotify = 26111;

        public static readonly ushort[] Handled = [ItemExchange, SortBag, StoreInfo, StoreSell, Repair, AutoFill, StoreBuy, Craft, CraftPick, CraftCancel, Exploration,
            DarkovQuests.Get, DarkovQuests.Receive, DarkovQuests.Update, DarkovQuests.Finish,
            26031, 26033, 26035, GetTalentInfo, 26107, 26086, GetTechInfo, TechUpgrade, 26048, WeaponLevelUp, QuickSupply];

        private const int InvalidInput = -10008;

        /// <summary>The goods offered in store 1 (official EsGoods ids plus table-loaded store 1 goods).</summary>
        private static readonly uint[] FallbackStoreGoods = [1001, 1002, 1003, 1004, 1005, 1006, 1007, 1008, 1009, 1010, 1011, 1088, 1090, 1091, 1100, 1101, 1106, 1201, 1202, 1203, 1204];

        private static uint[]? store1Goods;
        private static uint[] StoreGoodsFor(uint store)
        {
            if (store == 1 && store1Goods is not null)
                return store1Goods;
            var ids = RawTables.Rows("EsGoodsData")
                .Where(r => r.U(11) == store || (store == 1 && FallbackStoreGoods.Contains((uint)r.U(1))))
                .Select(r => (uint)r.U(1)).Distinct().OrderBy(id => id).ToArray();
            if (ids.Length == 0)
                ids = FallbackStoreGoods;
            if (store == 1)
                store1Goods = ids;
            return ids;
        }

        private const uint Money = 3041001;
        internal const uint CollapsePieceId = 1;

        /// <returns>the packets to send, and whether the profile changed.</returns>
        public static (List<(ushort, byte[])> Packets, bool Changed) Handle(ushort id, PbMsg request, DarkovProfile profile)
        {
            profile.Normalize();
            bool stockChanged = (id is StoreInfo or StoreBuy) && RefreshStock(profile);
            var (packets, changed) = Dispatch(id, request, profile);
            if (packets.Count == 1 && packets[0].Item1 == ReportError && PbMsg.Parse(packets[0].Item2).U(1) == 0)
                packets[0] = (ReportError, new PbW().V(1, id).S(2, InvalidInput).ToArray());
            return (packets, changed || stockChanged);
        }

        private static (List<(ushort, byte[])> Packets, bool Changed) Dispatch(ushort id, PbMsg request, DarkovProfile profile)
        {
            byte[] payloadOf(PbMsg m) => m.Original;
            switch (id)
            {
                case ItemExchange:
                    return Exchange(request, profile);
                case SortBag:
                    return Sort(request, profile);
                case AutoFill:
                    return Fill(profile);
                case StoreInfo:
                    return ([(StoreInfoReply, StoreList(profile, (uint)request.U(1)).ToArray())], false);
                case StoreBuy:
                    return Buy(request, profile);
                case StoreSell:
                    return Sell(request, profile);
                case Repair:
                    return Mend(request, profile);
                case Craft:
                    return StartCraft(request, profile);
                case CraftPick:
                    return PickCraft(request, profile);
                case CraftCancel:
                    return CancelCraft(request, profile);
                case Exploration:
                    return ([(ExplorationReply, ExplorationList(profile))], false);
                case 26031:
                    return EnableGeneralTalent(request, profile);
                case 26035:
                    return EnableSeasonTalent(request, profile);
                case GetTalentInfo:
                    return ([(GetTalentInfoReply, TalentInfoPayload(profile))], false);
                case 26033 or 26107 or 26086:
                    return ([((ushort)(id + 1), payloadOf(request))], false);
                case GetTechInfo:
                    return (TechStatePackets(profile), false);
                case TechUpgrade:
                    return UpgradeTech(request, profile);
                case 26048:
                    return SetFormation(request, profile);
                case WeaponLevelUp:
                    return UpgradeWeaponLevel(request, profile);
                case QuickSupply:
                    return ApplyQuickSupply(profile);
                case DarkovQuests.Get or DarkovQuests.Receive or DarkovQuests.Update or DarkovQuests.Finish:
                    return DarkovQuests.Handle(id, request, profile);
            }

            return ([], false);
        }

        // ---- containers ----------------------------------------------------------------------------------------------------------------------------

        private static List<DItem?>? Container(DarkovProfile profile, uint type) => type switch
        {
            0 => profile.Bag,
            3 => profile.Stash,
            5 => profile.Equip,
            _ => null,
        };

        public static PbW Slot(uint type, int slot, DItem? item)
        {
            var w = new PbW();
            if (type != 0)
                w.V(1, type);
            if (slot != 0)
                w.V(4, (ulong)slot);
            if (item is not null)
                w.M(6, item.Write());
            return w;
        }

        public static byte[] Update(IEnumerable<PbW> slots, DarkovProfile? currency = null, IEnumerable<uint>? changedCurrency = null)
        {
            var w = new PbW();
            foreach (PbW slot in slots)
                w.M(1, slot);
            if (currency is not null && changedCurrency is not null)
                foreach (uint cfg in changedCurrency)
                    w.M(2, new PbW().V(1, cfg).V(2, currency.Ammo.GetValueOrDefault(cfg)));
            return w.ToArray();
        }

        // ---- moving items ----------------------------------------------------------------------------------------------------------------------------

        private static (List<(ushort, byte[])>, bool) Exchange(PbMsg request, DarkovProfile profile)
        {
            // Official 10373 wraps transfers as repeated field 1 ({1: from, 2: to}); support legacy top-level {1: from, 2: to} too
            var steps = new List<(PbMsg From, PbMsg To)>();
            var wrapped = request.Msgs(1).ToList();
            if (wrapped.Count > 0 && wrapped[0].Has(2))
            {
                foreach (PbMsg entry in wrapped)
                    if (entry.Msg(1) is { } f && entry.Msg(2) is { } t)
                        steps.Add((f, t));
            }
            else if (request.Msg(1) is { } from && request.Msg(2) is { } to)
            {
                steps.Add((from, to));
            }

            if (steps.Count == 0)
                return ([(ItemExchangeReply, [])], false);

            var changed = new List<PbW>();
            foreach (var (from, to) in steps)
            {
                uint fromType = (uint)from.U(1), toType = (uint)to.U(1);
                int fromSlot = (int)from.U(4), toSlot = (int)to.U(4);
                DItem? fromAfter = DItem.Read(from.Msg(6));
                DItem? toAfter = DItem.Read(to.Msg(6));
                var source = Container(profile, fromType);
                var destination = Container(profile, toType);
                if (fromType == 8)
                {
                    DHero h = profile.EnsureHero((uint)from.U(2));
                    h.Magazine = fromAfter;
                    if (fromAfter is not null) h.AmmoCfg = fromAfter.Cfg;
                }
                else if (source is not null && fromSlot >= 0 && fromSlot < source.Count)
                    source[fromSlot] = fromAfter;
                if (toType == 8)
                {
                    DHero h = profile.EnsureHero((uint)to.U(2));
                    h.Magazine = toAfter;
                    if (toAfter is not null) h.AmmoCfg = toAfter.Cfg;
                }
                else if (destination is not null && toSlot >= 0 && toSlot < destination.Count)
                    destination[toSlot] = toAfter;
                if (fromType != 8)
                    changed.Add(Slot(fromType, fromSlot, fromAfter));
                if (toType != 8)
                    changed.Add(Slot(toType, toSlot, toAfter));
            }

            return ([(ItemUpdate, Update(changed)), (ItemExchangeReply, [])], true);
        }

        private static uint StackLimitOf(uint cfg) =>
            (uint)Math.Max(1, RawTables.ById("EsItemData").GetValueOrDefault(cfg)?.U(5) ?? 1);

        private static (List<(ushort, byte[])>, bool) Sort(PbMsg request, DarkovProfile profile)
        {
            uint type = (uint)request.U(1);
            var container = Container(profile, type) ?? profile.Bag;
            var merged = new List<DItem>();
            foreach (DItem? item in container)
            {
                if (item is null || item.Count == 0)
                    continue;
                uint lim = StackLimitOf(item.Cfg);
                if (item.HasDur || lim <= 1)
                {
                    merged.Add(item);
                    continue;
                }
                uint left = item.Count;
                foreach (DItem existing in merged)
                {
                    if (existing.Cfg != item.Cfg || existing.HasDur || existing.Count >= lim)
                        continue;
                    uint add = Math.Min(left, lim - existing.Count);
                    existing.Count += add;
                    left -= add;
                    if (left == 0)
                        break;
                }
                bool reusedOriginal = false;
                while (left > 0)
                {
                    uint take = Math.Min(left, lim);
                    if (!reusedOriginal)
                    {
                        item.Count = take;
                        merged.Add(item);
                        reusedOriginal = true;
                    }
                    else
                        merged.Add(new DItem { Uid = profile.NewUid(), Cfg = item.Cfg, Count = take });
                    left -= take;
                }
            }
            var sorted = merged.OrderBy(i => i.Cfg).ThenByDescending(i => i.Count).ToList();
            for (int i = 0; i < container.Count; i++)
                container[i] = i < sorted.Count ? sorted[i] : null;
            var body = new PbW().V(1, (ulong)container.Count);
            foreach (DItem? item in container)
                body.M(2, item is null ? new PbW() : new PbW().M(1, item.Write()).V(2, 1));
            return ([(SortBagReply, new PbW().V(1, type).M(2, body).ToArray())], true);
        }

        /// <summary>Everything in the backpack (except quest items 302255xxx, matching official 26047) goes to the storage, merging into existing legal stacks first.</summary>
        private static (List<(ushort, byte[])>, bool) Fill(DarkovProfile profile)
        {
            for (int i = 0; i < profile.Bag.Count; i++)
            {
                DItem? item = profile.Bag[i];
                if (item is null || item.Cfg / 1000 == 302255)
                    continue;
                uint lim = StackLimitOf(item.Cfg);
                if (!item.HasDur && lim > 1)
                {
                    for (int s = 0; s < profile.Stash.Count && item.Count > 0; s++)
                    {
                        DItem? dst = profile.Stash[s];
                        if (dst is null || dst.Cfg != item.Cfg || dst.HasDur || dst.Count >= lim)
                            continue;
                        uint add = Math.Min(item.Count, lim - dst.Count);
                        dst.Count += add;
                        item.Count -= add;
                    }
                    if (item.Count == 0)
                    {
                        profile.Bag[i] = null;
                        continue;
                    }
                }
                while (item.Count > lim && !item.HasDur && lim > 1)
                {
                    int freeSplit = profile.Stash.FindIndex(s => s is null);
                    if (freeSplit < 0)
                        break;
                    profile.Stash[freeSplit] = new DItem { Uid = profile.NewUid(), Cfg = item.Cfg, Count = lim };
                    item.Count -= lim;
                }
                if (item.Count <= lim || item.HasDur)
                {
                    int free = profile.Stash.FindIndex(s => s is null);
                    if (free < 0)
                        break;
                    profile.Stash[free] = item;
                    profile.Bag[i] = null;
                }
            }

            PbW Grid(List<DItem?> list)
            {
                var g = new PbW().V(1, (ulong)list.Count);
                foreach (DItem? item in list)
                    g.M(2, item is null ? new PbW() : new PbW().M(1, item.Write()));
                return g;
            }

            // Official SC_DarkovAutoFillStorage (26047): f3 repeated container snapshots {1?: type, 2: grid}
            var reply = new PbW()
                .M(3, new PbW().M(2, Grid(profile.Bag)))
                .M(3, new PbW().V(1, 3).M(2, Grid(profile.Stash)));
            return ([(AutoFillReply, reply.ToArray())], true);
        }

        // ---- store -----------------------------------------------------------------------------------------------------------------------------------

        private static DateTimeOffset StockDayStart()
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            return new DateTimeOffset(now.UtcDateTime.AddHours(-5).Date.AddHours(5), TimeSpan.Zero);
        }

        private static bool RefreshStock(DarkovProfile profile)
        {
            long day = StockDayStart().ToUnixTimeSeconds();
            if (profile.BoughtDay == day)
                return false;

            // Existing saves had purchase counts but no day. Preserve those counts on first load.
            if (profile.BoughtDay != 0)
            {
                var goods = RawTables.ById("EsGoodsData");
                foreach (uint id in profile.Bought.Keys.Where(id => goods.GetValueOrDefault(id)?.U(10) == 24).ToArray())
                    profile.Bought.Remove(id);
            }
            profile.BoughtDay = day;
            return true;
        }

        private static PbW StoreList(DarkovProfile profile, uint store)
        {
            var w = new PbW().V(1, store);
            long refresh = StockDayStart().AddDays(1).ToUnixTimeSeconds();
            var goods = RawTables.ById("EsGoodsData");
            foreach (uint good in StoreGoodsFor(store))
            {
                var state = new PbW();
                uint bought = profile.Bought.GetValueOrDefault(good);
                if (bought > 0)
                    state.V(1, bought);
                if (goods.GetValueOrDefault(good)?.U(10) == 24)
                    state.V(3, (ulong)refresh);
                w.M(4, new PbW().V(1, good).M(2, state.V(4, 1)));
            }

            return w;
        }

        private static (List<(ushort, byte[])>, bool) Buy(PbMsg request, DarkovProfile profile)
        {
            uint store = (uint)Math.Max(1, request.U(1));
            PbMsg? order = request.Msg(3);
            uint goodId = order is null ? 0 : (uint)order.U(1);
            uint times = order is null ? 0 : (uint)Math.Max(1, order.U(2));
            if (!RawTables.ById("EsGoodsData").TryGetValue(goodId, out PbMsg? good) || !StoreGoodsFor(store).Contains(goodId))
                return Refuse();
            PbMsg? item = good.Msg(2);
            PbMsg? price = good.Msg(5);
            if (item is null)
                return Refuse();
            uint cfg = (uint)item.U(1), amount = (uint)item.U(2) * times;
            uint currency = price is null ? Money : (uint)price.U(1);
            long cost = price is null ? 0 : (long)price.U(2) * times;
            uint limit = (uint)good.U(8);
            uint bought = profile.Bought.GetValueOrDefault(goodId);
            if (limit > 0 && (ulong)bought + times > limit)
            {
                var error = new PbW().V(1, StoreBuy).S(2, (int)HNINDAOJCKP.StoreCanBuyLimit);
                return ([(ReportError, error.ToArray())], false);
            }
            if (cost > profile.Ammo.GetValueOrDefault(currency))
                return Refuse();

            var changedSlots = new List<PbW>();
            if (!GiveBagThenStash(profile, cfg, amount, changedSlots))
                return Refuse();
            profile.Ammo[currency] = (uint)(profile.Ammo.GetValueOrDefault(currency) - cost);
            profile.Bought[goodId] = bought + times;
            var packets = new List<(ushort, byte[])>
            {
                // The purchase callback refreshes the catalog from its own reply. Apply the
                // stock before the inventory update triggers a redraw of the current selection.
                (StoreBuyReply, StoreList(profile, store).ToArray()),
                (ItemUpdate, Update(changedSlots, profile, cost > 0 ? [currency] : [])),
            };
            return (packets, true);
        }

        private static (List<(ushort, byte[])>, bool) Sell(PbMsg request, DarkovProfile profile)
        {
            // Official CS_DarkovStoreSell (26018): f1 = storeId, repeated f2 = {1: containerType, 2: uid, 3: slot, 4: count}
            var sales = request.Msgs(2).ToList();
            if (sales.Count == 0)
                return Refuse();

            var itemTbl = RawTables.ById("EsItemData");
            var changedSlots = new List<PbW>();
            var soldEcho = new PbW().V(1, request.U(1));
            int soldAny = 0;

            foreach (PbMsg sale in sales)
            {
                uint type = (uint)sale.U(1);
                ulong uid = sale.U(2);
                int slot = (int)sale.U(3);
                uint count = (uint)Math.Max(1, sale.U(4));
                var container = Container(profile, type);
                if (container is null)
                    continue;
                if (slot < 0 || slot >= container.Count || container[slot] is not { } item || (uid != 0 && item.Uid != uid))
                {
                    int byUid = uid != 0 ? container.FindIndex(i => i is not null && i.Uid == uid) : -1;
                    if (byUid < 0)
                        continue;
                    slot = byUid;
                    item = container[slot]!;
                }

                count = Math.Min(count, item.Count);
                uint unit = (uint)(itemTbl.GetValueOrDefault(item.Cfg)?.U(9) ?? 1);
                item.Count -= count;
                DItem? remaining = item.Count == 0 ? null : item;
                container[slot] = remaining;
                profile.Ammo[Money] = profile.Ammo.GetValueOrDefault(Money) + unit * count;
                changedSlots.Add(Slot(type, slot, remaining));
                soldEcho.M(2, new PbW().V(1, type).V(2, item.Uid).V(3, (ulong)slot).V(4, count));
                soldAny++;
            }

            if (soldAny == 0)
                return Refuse();

            foreach ((uint cfg, uint amount) in profile.Ammo.OrderBy(p => p.Key))
                soldEcho.M(3, new PbW().V(1, cfg).V(2, amount));
            var packets = new List<(ushort, byte[])>
            {
                (ItemUpdate, Update(changedSlots, profile, [Money])),
                (StoreSellReply, soldEcho.ToArray()),
            };
            return (packets, true);
        }

        // ---- repair ----------------------------------------------------------------------------------------------------------------------------------

        private static (List<(ushort, byte[])>, bool) Mend(PbMsg request, DarkovProfile profile)
        {
            // Official CS_DarkovRepair (26026): repeated f1 = {1: uid, 2?: {1: slot}(equip), 3?: {1: heroId}(hero weapon), 4: targetType (5=equip, 9=heroWeapon)}
            var targets = request.Msgs(1).ToList();
            if (targets.Count == 0)
                return Refuse();

            var itemTbl = RawTables.ById("EsItemData");
            var changedSlots = new List<PbW>();
            long totalCost = 0;

            foreach (PbMsg target in targets)
            {
                ulong uid = target.U(1);
                uint targetType = (uint)target.U(4);

                if (targetType == 9)
                {
                    uint heroId = (uint)(target.Msg(3)?.U(1) ?? 0);
                    DHero? hero = heroId != 0
                        ? profile.Heroes.FirstOrDefault(h => h.HeroId == heroId)
                        : profile.Heroes.FirstOrDefault(h => h.WeaponUid == uid);
                    if (hero is null)
                        continue;
                    uint missing = hero.WeaponDurMax - Math.Min(hero.WeaponDurCur, hero.WeaponDurMax);
                    long cost = missing == 0 ? 0 : Math.Max(1, (long)missing / 500);
                    if (totalCost + cost > profile.Ammo.GetValueOrDefault(Money))
                        cost = Math.Max(0, (long)profile.Ammo.GetValueOrDefault(Money) - totalCost);
                    totalCost += cost;
                    hero.WeaponDurCur = hero.WeaponDurMax;
                    changedSlots.Add(new PbW().V(1, 9).V(2, hero.HeroId).M(6, hero.WriteWeapon()));
                    continue;
                }

                DItem? found = null;
                uint type = targetType;
                int slot = -1;
                if (targetType == 5)
                {
                    int eqSlot = (int)(target.Msg(2)?.U(1) ?? 0);
                    if (eqSlot >= 0 && eqSlot < profile.Equip.Count && profile.Equip[eqSlot] is { } eq && (uid == 0 || eq.Uid == uid))
                    {
                        found = eq;
                        slot = eqSlot;
                    }
                }
                if (found is null)
                {
                    foreach ((uint t, List<DItem?> list) in new (uint, List<DItem?>)[] { (5, profile.Equip), (0, profile.Bag), (3, profile.Stash) })
                    {
                        int index = list.FindIndex(i => i is not null && i.Uid == uid);
                        if (index >= 0)
                        {
                            found = list[index];
                            type = t;
                            slot = index;
                            break;
                        }
                    }
                }

                if (found is null)
                    continue;
                if (found.DurMax == 0)
                    found.DurMax = Math.Max(10000u, found.DurCur);
                uint eqMissing = found.DurMax - Math.Min(found.DurCur, found.DurMax);
                uint price = (uint)(itemTbl.GetValueOrDefault(found.Cfg)?.U(9) ?? 100);
                long eqCost = eqMissing == 0 ? 0 : Math.Max(1, (long)price * eqMissing / Math.Max(1, found.DurMax) / 2);
                if (totalCost + eqCost > profile.Ammo.GetValueOrDefault(Money))
                    eqCost = Math.Max(0, (long)profile.Ammo.GetValueOrDefault(Money) - totalCost);
                totalCost += eqCost;
                found.DurCur = found.DurMax;
                changedSlots.Add(Slot(type, slot, found));
            }

            if (changedSlots.Count == 0)
                return Refuse();

            profile.Ammo[Money] = (uint)Math.Max(0L, (long)profile.Ammo.GetValueOrDefault(Money) - totalCost);
            return ([(RepairReply, []), (ItemUpdate, Update(changedSlots, profile, [Money]))], true);
        }

        // ---- account level-up rewards (26028 / 26029) -----------------------------------------------------------------------------------------------

        // The caller supplies a staged profile. A failed batch must leave both inventories and the claim list intact.
        internal static (List<(ushort, byte[])> Packets, bool Changed, int CollapsePieces) ClaimLevelRewards(PbMsg request, DarkovProfile profile)
        {
            var levels = RawTables.ById("EsLevelData");
            var darkovItems = RawTables.ById("EsItemData");
            var changedSlots = new List<PbW>();
            var changedMoney = new HashSet<uint>();
            bool changed = false;
            int collapsePieces = 0;

            foreach (ulong level in request.Nums(1).Distinct())
            {
                if (!levels.TryGetValue(level, out PbMsg? row) || row.U(2) > profile.Exp
                    || profile.ClaimedLevelRewards.Contains((uint)level))
                    continue;

                foreach (PbMsg reward in row.Msgs(3))
                {
                    uint cfg = (uint)reward.U(1), count = (uint)reward.U(2);
                    if (cfg == 0 || count == 0)
                        continue;
                    if (cfg == CollapsePieceId)
                    {
                        // Collapse Pieces are an account resource, not a Darkov inventory item.
                        collapsePieces = checked(collapsePieces + (int)count);
                    }
                    else if (cfg is Money or 3041002 or 3041006)
                    {
                        profile.Ammo[cfg] = checked(profile.Ammo.GetValueOrDefault(cfg) + count);
                        changedMoney.Add(cfg);
                    }
                    else
                    {
                        if (!darkovItems.ContainsKey(cfg))
                            return LevelRewardError(HNINDAOJCKP.TableDataNotValid);
                        if (!GiveBagThenStash(profile, cfg, count, changedSlots))
                            return LevelRewardError(HNINDAOJCKP.DarkZoneStorageFull);
                    }
                }

                profile.ClaimedLevelRewards.Add((uint)level);
                changed = true;
            }

            var reply = new PbW().Packed(1, profile.ClaimedLevelRewards.Select(level => (ulong)level));
            var packets = new List<(ushort, byte[])> { (LevelRewardReply, reply.ToArray()) };
            if (changedSlots.Count > 0 || changedMoney.Count > 0)
                packets.Add((ItemUpdate, Update(changedSlots, profile, changedMoney)));
            return (packets, changed, collapsePieces);
        }

        private static (List<(ushort, byte[])>, bool, int) LevelRewardError(HNINDAOJCKP code) =>
            ([(ReportError, new PbW().V(1, LevelReward).S(2, (int)code).ToArray())], false, 0);

        // ---- workbench -------------------------------------------------------------------------------------------------------------------------------

        public static PbW CraftEntry(DCraft craft)
        {
            var w = new PbW().V(1, craft.Recipe).V(2, craft.Count).V(3, (ulong)craft.FinishAt).V(4, 2);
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

        /// <summary>Takes <paramref name="amount"/> of an item from the backpack, then the storage; false (and nothing taken) when there is not enough.</summary>
        public static bool Take(DarkovProfile profile, uint cfg, uint amount, List<PbW> changed)
        {
            var containers = new (uint Type, List<DItem?> List)[] { (0, profile.Bag), (3, profile.Stash) };
            uint have = (uint)containers.Sum(c => c.List.Where(i => i is not null && i.Cfg == cfg).Sum(i => (long)i!.Count));
            if (have < amount)
                return false;
            foreach ((uint type, List<DItem?> list) in containers)
            {
                for (int i = 0; i < list.Count && amount > 0; i++)
                {
                    DItem? item = list[i];
                    if (item is null || item.Cfg != cfg)
                        continue;
                    uint used = Math.Min(amount, item.Count);
                    item.Count -= used;
                    amount -= used;
                    if (item.Count == 0)
                        list[i] = null;
                    changed.Add(Slot(type, i, list[i]));
                }
            }

            return true;
        }

        /// <summary>Puts <paramref name="amount"/> of an item into backpack first, overflowing into storage (stacking first).</summary>
        public static bool GiveBagThenStash(DarkovProfile profile, uint cfg, uint amount, List<PbW> changed)
        {
            var info = RawTables.ById("EsItemData").GetValueOrDefault(cfg);
            uint stackLimit = (uint)Math.Max(1, info?.U(5) ?? 1);
            uint left = amount;
            var containers = new (uint Type, List<DItem?> List)[] { (0, profile.Bag), (3, profile.Stash) };
            foreach ((uint type, List<DItem?> list) in containers)
            {
                for (int i = 0; i < list.Count && left > 0; i++)
                {
                    DItem? stack = list[i];
                    if (stack is null || stack.Cfg != cfg || stack.HasDur || stack.Count >= stackLimit)
                        continue;
                    uint add = Math.Min(left, stackLimit - stack.Count);
                    stack.Count += add;
                    left -= add;
                    changed.Add(Slot(type, i, stack));
                }
            }
            foreach ((uint type, List<DItem?> list) in containers)
            {
                for (int i = 0; i < list.Count && left > 0; i++)
                {
                    if (list[i] is not null)
                        continue;
                    uint add = Math.Min(left, stackLimit);
                    var fresh = new DItem { Uid = profile.NewUid(), Cfg = cfg, Count = add };
                    if (info is not null && info.U(13) > 0)
                        fresh.DurCur = fresh.DurMax = (uint)info.U(13);
                    list[i] = fresh;
                    left -= add;
                    changed.Add(Slot(type, i, fresh));
                }
            }

            return left == 0;
        }

        /// <summary>Puts <paramref name="amount"/> of an item into the storage (stacking first); false when it does not fit.</summary>
        public static bool Give(DarkovProfile profile, uint cfg, uint amount, List<PbW> changed)
        {
            var info = RawTables.ById("EsItemData").GetValueOrDefault(cfg);
            uint stackLimit = (uint)Math.Max(1, info?.U(5) ?? 1);
            uint left = amount;
            for (int i = 0; i < profile.Stash.Count && left > 0; i++)
            {
                DItem? stack = profile.Stash[i];
                if (stack is null || stack.Cfg != cfg || stack.HasDur || stack.Count >= stackLimit)
                    continue;
                uint add = Math.Min(left, stackLimit - stack.Count);
                stack.Count += add;
                left -= add;
                changed.Add(Slot(3, i, stack));
            }

            for (int i = 0; i < profile.Stash.Count && left > 0; i++)
            {
                if (profile.Stash[i] is not null)
                    continue;
                uint add = Math.Min(left, stackLimit);
                var fresh = new DItem { Uid = profile.NewUid(), Cfg = cfg, Count = add };
                if (info is not null && info.U(13) > 0)
                    fresh.DurCur = fresh.DurMax = (uint)info.U(13);
                profile.Stash[i] = fresh;
                left -= add;
                changed.Add(Slot(3, i, fresh));
            }

            return left == 0;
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
            var changed = new List<PbW>();
            foreach ((uint cfg, uint amount) in needs)
                if (!Take(profile, cfg, amount, changed))
                    return Refuse();
            var craft = new DCraft
            {
                Recipe = recipeId, Count = times, FinishAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + Math.Max(1, (long)recipe.U(12)) * times,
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
            var changed = new List<PbW>();
            if (!Give(profile, (uint)recipe.U(4), craft.Count, changed))
                return Refuse();
            profile.Crafts[slot] = null;
            return ([(ItemUpdate, Update(changed)), (CraftPickReply, new PbW().B(1, request.Raw(1) ?? []).ToArray())], true);
        }

        private static (List<(ushort, byte[])>, bool) CancelCraft(PbMsg request, DarkovProfile profile)
        {
            PbMsg? cancel = request.Msg(1);
            int slot = cancel is null ? -1 : (int)cancel.U(1) - 1;
            if (slot < 0 || slot >= profile.Crafts.Count || profile.Crafts[slot] is not { } craft)
                return Refuse();
            var changed = new List<PbW>();
            foreach ((uint cfg, uint amount) in craft.Materials)
                Give(profile, cfg, amount, changed);
            profile.Crafts[slot] = null;
            return ([(ItemUpdate, Update(changed)), (CraftCancelReply, new PbW().B(1, request.Raw(1) ?? []).ToArray())], true);
        }

        // ---- tech / facilities, weapon upgrades, formation, talents, quick supply --------------------------------------------------------------------

        internal static List<(ushort, byte[])> TechStatePackets(DarkovProfile profile)
        {
            var levels = profile.TechLevels.OrderBy(pair => pair.Key).ToArray();
            var snapshot = new PbW();
            foreach ((uint depart, uint level) in levels)
                snapshot.M(1, TechLevel(depart, level));

            var packets = new List<(ushort, byte[])> { (GetTechInfoReply, new PbW().M(1, snapshot).ToArray()) };
            // The CN client can leave the stations at level zero after a tech-info snapshot.
            // Follow the snapshot with the individual level updates used by the station screen.
            foreach ((uint depart, uint level) in levels)
                packets.Add(TechLevelUpdate(depart, level));
            return packets;
        }

        private static PbW TechLevel(uint depart, uint level) => new PbW().V(1, depart).V(2, level);

        private static (ushort, byte[]) TechLevelUpdate(uint depart, uint level) =>
            (TechUpgradeReply, new PbW().M(1, TechLevel(depart, level)).ToArray());

        private static (List<(ushort, byte[])>, bool) UpgradeTech(PbMsg request, DarkovProfile profile)
        {
            uint depart = (uint)request.U(1), level = (uint)request.U(2);
            uint current = profile.TechLevels.GetValueOrDefault(depart);
            if (level <= current)
                return ([TechLevelUpdate(depart, current)], false);
            // every level in between is paid, and all of them must exist
            var steps = RawTables.Rows("EsTechLevelData").Where(r => r.U(2) == depart && r.U(4) > current && r.U(4) <= level).ToList();
            if ((uint)steps.Count != level - current)
                return Refuse();
            uint cost = (uint)steps.Sum(r => (long)r.U(6));
            if (cost > profile.Ammo.GetValueOrDefault(Money))
                return Refuse();
            if (cost > 0)
                profile.Ammo[Money] = profile.Ammo.GetValueOrDefault(Money) - cost;
            profile.TechLevels[depart] = level;
            var packets = new List<(ushort, byte[])>();
            if (cost > 0)
                packets.Add((ItemUpdate, Update([], profile, [Money])));
            packets.Add(TechLevelUpdate(depart, level));
            if (DarkovQuests.SyncLobbyProgress(profile))
                packets.Add((DarkovQuests.GetReply, new PbW().B(1, DarkovQuests.List(profile)).ToArray()));
            return (packets, true);
        }

        private static (List<(ushort, byte[])>, bool) SetFormation(PbMsg request, DarkovProfile profile)
        {
            var ids = request.Nums(1).Select(n => (uint)n).ToList();
            uint[] form = [0, 0, 0];
            for (int i = 0; i < Math.Min(3, ids.Count); i++)
            {
                form[i] = ids[i];
                if (ids[i] != 0)
                    profile.EnsureHero(ids[i]);
            }
            if (form.All(f => f == 0))
                form[0] = profile.Hero;
            profile.Formation = form;
            profile.Hero = form.First(f => f != 0);
            return ([(26049, new PbW().M(1, new PbW().Packed(1, form.Select(f => (ulong)f)).V(2, 3230000)).ToArray())], true);
        }

        private static (List<(ushort, byte[])>, bool) UpgradeWeaponLevel(PbMsg request, DarkovProfile profile)
        {
            uint heroId = (uint)request.U(1), weaponCfg = (uint)request.U(2), targetLevel = (uint)request.U(3);
            DHero hero = profile.EnsureHero(heroId, weaponCfg);
            if (targetLevel <= hero.WeaponLevel)
                return ([(WeaponLevelUpReply, new PbW().V(1, heroId).M(2, hero.WriteWeapon()).ToArray())], false);
            var changed = new List<PbW>();
            var levelRows = RawTables.Rows("EsWeaponLevelData")
                .Where(r => r.U(2) == hero.WeaponCfg && r.U(3) > hero.WeaponLevel && r.U(3) <= targetLevel)
                .OrderBy(r => r.U(3)).ToList();
            var needed = new Dictionary<uint, uint>();
            foreach (PbMsg row in levelRows)
            {
                if (row.Msg(7) is not { } costMsg) continue;
                var cfgs = costMsg.Nums(1);
                var counts = costMsg.Nums(2);
                for (int i = 0; i < cfgs.Count; i++)
                {
                    uint cfg = (uint)cfgs[i], cnt = i < counts.Count ? (uint)counts[i] : 1;
                    if (cfg != 0 && cnt != 0)
                        needed[cfg] = needed.GetValueOrDefault(cfg) + cnt;
                }
            }
            foreach ((uint cfg, uint cnt) in needed)
            {
                if (!Take(profile, cfg, cnt, changed))
                    return Refuse();
            }
            hero.WeaponLevel = targetLevel;
            var packets = new List<(ushort, byte[])> { (WeaponLevelUpReply, new PbW().V(1, heroId).M(2, hero.WriteWeapon()).ToArray()) };
            if (changed.Count > 0)
                packets.Add((ItemUpdate, Update(changed)));
            return (packets, true);
        }

        private static (List<(ushort, byte[])>, bool) EnableSeasonTalent(PbMsg request, DarkovProfile profile)
        {
            uint season = (uint)request.U(1), nodeId = (uint)request.U(2), level = (uint)request.U(3);
            uint current = profile.SeasonTalents.GetValueOrDefault(nodeId);
            if (level <= current)
                return ([(26036, new PbW().V(1, season).V(2, nodeId).V(3, current).ToArray())], false);

            // Charge every purchased level and stage all material deductions before saving the upgrade.
            var steps = RawTables.Rows("SeasonTalentNodeData").Where(r => r.U(2) == nodeId && r.U(4) > current && r.U(4) <= level).ToList();
            if ((uint)steps.Count != level - current)
                return Refuse();
            uint cost = (uint)steps.Sum(r => (long)r.U(8));
            if (cost > profile.Ammo.GetValueOrDefault(Money))
                return Refuse();
            var changed = new List<PbW>();
            DarkovProfile pending = DarkovProfiles.Clone(profile);
            foreach (PbMsg extra in steps.SelectMany(step => step.Msgs(9)))
                if (extra.U(1) != 0 && extra.U(2) != 0
                    && !Take(pending, (uint)extra.U(1), (uint)extra.U(2), changed))
                    return Refuse();
            profile.Bag = pending.Bag;
            profile.Stash = pending.Stash;
            if (cost > 0)
                profile.Ammo[Money] = profile.Ammo.GetValueOrDefault(Money) - cost;
            profile.SeasonTalents[nodeId] = level;
            var packets = new List<(ushort, byte[])>();
            if (cost > 0 || changed.Count > 0)
                packets.Add((ItemUpdate, Update(changed, profile, cost > 0 ? [Money] : [])));
            packets.Add((26036, request.Original));
            if (DarkovQuests.SyncLobbyProgress(profile))
                packets.Add((DarkovQuests.GetReply, new PbW().B(1, DarkovQuests.List(profile)).ToArray()));
            return (packets, true);
        }

        private static (List<(ushort, byte[])>, bool) EnableGeneralTalent(PbMsg request, DarkovProfile profile)
        {
            foreach (ulong n in request.Nums(1))
                if (n != 0 && !profile.GeneralTalents.Contains((uint)n))
                    profile.GeneralTalents.Add((uint)n);
            var packets = new List<(ushort, byte[])> { (26032, request.Original) };
            if (DarkovQuests.SyncLobbyProgress(profile))
                packets.Add((DarkovQuests.GetReply, new PbW().B(1, DarkovQuests.List(profile)).ToArray()));
            return (packets, true);
        }

        internal static byte[] TalentInfoPayload(DarkovProfile profile)
        {
            var w = new PbW();
            if (profile.GeneralTalents.Count > 0)
                w.Packed(1, profile.GeneralTalents.Select(t => (ulong)t));
            if (profile.SeasonTalents.Count > 0)
            {
                var season = new PbW();
                foreach ((uint nodeId, uint level) in profile.SeasonTalents.OrderBy(p => p.Key))
                    season.M(1, new PbW().V(1, nodeId).V(2, level));
                w.M(2, new PbW().V(1, 1).M(2, season));
            }
            return w.ToArray();
        }

        internal static long CurrentQuickSupplyDay() => StockDayStart().ToUnixTimeSeconds() / 86400;

        internal static (ushort, byte[]) QuickSupplyClaimedPacket() =>
            (QuickSupplyNotify, new PbW().V(1, 1).ToArray());

        private static (List<(ushort, byte[])>, bool) ApplyQuickSupply(DarkovProfile profile)
        {
            // The lobby currently advertises exploration depth 1. Its daily package is EsDifficultyData field 7.
            const uint explorationDepth = 1;
            long today = CurrentQuickSupplyDay();
            if (profile.QuickSupplyDay == today)
                return ([QuickSupplyClaimedPacket(), (QuickSupplyReply, [])], false);

            PbMsg? difficulty = RawTables.ById("EsDifficultyData").GetValueOrDefault(explorationDepth);
            var rewards = difficulty?.Msgs(7).Select(entry => (Cfg: (uint)entry.U(1), Count: (uint)entry.U(2))).ToArray();
            if (rewards is not { Length: > 0 } || rewards.Any(reward => reward.Cfg == 0 || reward.Count == 0))
                return Refuse();

            // Stage the entire package so a full inventory leaves the claim available for retry.
            DarkovProfile pending = DarkovProfiles.Clone(profile);
            var changed = new List<PbW>();
            foreach ((uint cfg, uint count) in rewards)
            {
                if (!GiveBagThenStash(pending, cfg, count, changed))
                {
                    var error = new PbW().V(1, QuickSupply).S(2, (int)HNINDAOJCKP.DarkZoneStorageFull);
                    return ([(ReportError, error.ToArray())], false);
                }
            }

            profile.Bag = pending.Bag;
            profile.Stash = pending.Stash;
            profile.NextUid = pending.NextUid;
            profile.QuickSupplyDay = today;
            return ([(ItemUpdate, Update(changed)),
                QuickSupplyClaimedPacket(), (QuickSupplyReply, [])], true);
        }

        // ---- exploration -----------------------------------------------------------------------------------------------------------------------------

        public static byte[] ExplorationList(DarkovProfile profile)
        {
            var w = new PbW();
            foreach ((uint stage, DExplore progress) in profile.Stages.OrderBy(p => p.Key))
            {
                var entry = new PbW().V(1, stage);
                if (progress.Bosses > 0)
                    entry.M(2, new PbW().V(1, 1).V(2, progress.Bosses));
                if (progress.Teleports > 0)
                    entry.M(2, new PbW().V(1, 2).V(2, progress.Teleports));
                if (progress.Puzzles > 0)
                    entry.M(2, new PbW().V(1, 3).V(2, progress.Puzzles));
                if (progress.Strongholds > 0)
                    entry.M(2, new PbW().V(1, 4).V(2, progress.Strongholds));
                if (progress.Extractions > 0)
                    entry.M(2, new PbW().V(1, 8).V(2, progress.Extractions));
                if (progress.GreenBalls > 0)
                    entry.M(2, new PbW().V(1, 9).V(2, progress.GreenBalls));
                uint total = progress.Bosses + progress.Teleports + progress.Puzzles + progress.Strongholds + progress.Extractions + progress.GreenBalls;
                uint score = Math.Max(total, progress.Flags);
                if (score != 0)
                    entry.V(3, score);
                entry.V(5, (ulong)progress.Since);
                w.M(1, entry);
            }

            return w.ToArray();
        }

        private static (List<(ushort, byte[])>, bool) Refuse() => ([(ReportError, new PbW().V(1, 0).S(2, InvalidInput).ToArray())], false);
    }
}
