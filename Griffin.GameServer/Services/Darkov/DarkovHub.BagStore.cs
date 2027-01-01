using Griffin.Common.Proto;

namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>Darkov hub inventory, store, repair, dismantle, lock, repo expansion, and quick supply.</summary>
    public static partial class DarkovHub
    {
        private static readonly uint[] FallbackStoreGoods = [1001, 1002, 1003, 1004, 1005, 1006, 1007, 1008, 1009, 1010, 1011, 1088, 1090, 1091, 1100, 1101, 1106, 1201, 1202, 1203, 1204];

        private static uint[] UnlockedStoreGoods(DarkovProfile profile, uint store)
        {
            var rows = RawTables.Rows("EsGoodsData");
            if (rows.Count == 0)
                return store == 1 ? FallbackStoreGoods : [];
            return rows
                .Where(r => r.U(11) == store && DarkovTables.IsStoreGoodUnlocked(profile, r))
                .Select(r => (uint)r.U(1))
                .Distinct()
                .OrderBy(id => id)
                .ToArray();
        }

        private const uint Money = 3041001;
        // ---- moving items ----------------------------------------------------------------------------------------------------------------------------
        // Wire contract for CS_DarkovItemExchange (10373) -> SC_DarkovItemUpdate (10377) + SC_DarkovItemExchange (10374):
        //   Container enum (CMFPCCNCMDF): 0=PlayerBag, 1=PlayerLockBag(SafeBox), 2=PlayerHotbar(QuickSlots),
        //   3=PlayerStorage(Stash), 4=InteractBag(raid), 5=EquipBag, 6=ModBag(heroId), 8=BulletBag(heroId), 11=AttachmentStorage.
        //   Invariants:
        //     1. Proto3 omits an all-zero side (e.g. empty Bag[0]), so entry.f1 or entry.f2 may be absent.
        //     2. Every touched side (including type=8 BulletBag and type=6 ModBag) MUST emit a matching Slot(...) entry in
        //        SC_DarkovItemUpdate (10377); omitting the destination causes items to vanish on the client UI.
        //     3. Client sends Uid == 0 on newly split stacks (verified Capture #11 seq=28628); allocate profile.NewUid() for
        //        every real container (type != 2). Only Hotbar (type == 2) stores Uid == 0 item references and may omit to.f6.
        //     4. Equipping/unequipping a backpack (type == 5) changes EffectiveBagSlots() and must push SC 10388 capacity sync.

        private static (List<(ushort, byte[])>, bool) Exchange(PbMsg request, DarkovProfile profile)
        {
            // Official 10373 wraps transfers as repeated field 1 ({1: from, 2: to}); support legacy top-level {1: from, 2: to} too.
            // Note: proto3 omits an all-default side (e.g. empty Bag[0]), so either side of a wrapped entry may be absent.
            var steps = new List<(PbMsg From, PbMsg To)>();
            var wrapped = request.Msgs(1).ToList();
            if (wrapped.Count > 0 && !request.Has(2) && (wrapped[0].Has(1) || wrapped[0].Has(2)))
            {
                foreach (PbMsg entry in wrapped)
                    if (entry.Has(1) || entry.Has(2))
                        steps.Add((entry.Msg(1) ?? new PbMsg(), entry.Msg(2) ?? new PbMsg()));
            }
            else if (request.Has(1) || request.Has(2))
            {
                steps.Add((request.Msg(1) ?? new PbMsg(), request.Msg(2) ?? new PbMsg()));
            }

            if (steps.Count == 0)
            {
                if (request.Original.Length > 0)
                    Serilog.Log.Warning("Darkov Exchange: parsed 0 steps from non-empty CS_DarkovItemExchange ({Len}B hex={Hex}).",
                        request.Original.Length, Griffin.Common.Utils.ProtocolDebug.HexSnippet(request.Original));
                return ([(ItemExchangeReply, [])], false);
            }

            bool traceDarkov = Griffin.Common.Utils.ProtocolDebug.IsModuleEnabled("Darkov");
            if (traceDarkov)
                Serilog.Log.Information("Darkov Exchange: steps={Count} raw={Hex}",
                    steps.Count, Griffin.Common.Utils.ProtocolDebug.HexSnippet(request.Original));

            // Pre-validate every ModBag (type == 6) and AttachmentStorage (type == 11) target before mutating profile.
            foreach (var (from, to) in steps)
            {
                foreach (PbMsg side in new[] { from, to })
                {
                    uint stype = (uint)side.U(1);
                    DItem? after = DItem.Read(side.Msg(6));
                    if (after is null)
                        continue;
                    if (stype == 6)
                    {
                        uint owner = (uint)side.U(2);
                        int slot = (int)side.U(4);
                        DHero h = profile.EnsureHero(owner != 0 ? owner : profile.Hero);
                        if (!DarkovTables.IsWeaponModCompatible(h.WeaponCfg, slot, after.Cfg, out int expectedSlot, out uint gunType))
                        {
                            Serilog.Log.Warning(
                                "Darkov Exchange: rejecting incompatible weapon mod cfg={Cfg} for hero={Hero} weapon={Weapon}(gunType={GunType}) slot={Slot} (expectedSlot={Expected}) raw={Hex}",
                                after.Cfg, h.HeroId, h.WeaponCfg, gunType, slot, expectedSlot,
                                Griffin.Common.Utils.ProtocolDebug.HexSnippet(request.Original));
                            return Refuse();
                        }
                    }
                    else if (stype == 11 && DarkovTables.IsWeaponMod(after.Cfg))
                    {
                        Serilog.Log.Warning(
                            "Darkov Exchange: rejecting weapon mod cfg={Cfg} placement into AttachmentStorage (Container 11 = 协算单元仓库) raw={Hex}",
                            after.Cfg, Griffin.Common.Utils.ProtocolDebug.HexSnippet(request.Original));
                        return Refuse();
                    }
                }
            }

            var changed = new List<PbW>();
            bool equipChanged = false;
            int bagBefore = profile.EffectiveBagSlots();
            foreach (var (from, to) in steps)
            {
                uint fromType = (uint)from.U(1), toType = (uint)to.U(1);
                uint fromOwner = (uint)from.U(2), toOwner = (uint)to.U(2);
                ulong fromUid = from.U(3), toUid = to.U(3);
                int fromSlot = (int)from.U(4), toSlot = (int)to.U(4);
                DItem? fromAfter = DItem.Read(from.Msg(6));
                DItem? toAfter = DItem.Read(to.Msg(6));
                if (fromAfter is not null) profile.RecordGallery(fromAfter.Cfg);
                if (toAfter is not null) profile.RecordGallery(toAfter.Cfg);

                // Split stacks arrive with Uid == 0 on the newly created stack (verified Capture #11 seq=28628);
                // assign a fresh non-zero Uid for every real container (only Hotbar type == 2 uses Uid == 0).
                if (fromType != 2 && fromAfter is not null && fromAfter.Uid == 0)
                    fromAfter.Uid = profile.NewUid();
                if (toType != 2 && toAfter is not null && toAfter.Uid == 0)
                    toAfter.Uid = profile.NewUid();

                // Binding an item from Bag/Stash into Hotbar (type == 2): if the client omits to.f6, derive cfg from toOwner or fromAfter.
                if (toType == 2 && fromType != 2 && toAfter is null)
                {
                    uint cfg = toOwner >= 3000000 ? toOwner : (fromAfter?.Cfg ?? 0u);
                    if (cfg != 0)
                        toAfter = new DItem { Cfg = cfg, Count = 1 };
                }

                if (traceDarkov || fromType is 6 or 9 or 11 || toType is 6 or 9 or 11)
                    Serilog.Log.Information("Darkov Exchange step: ({FromType}[{FromSlot}] owner={FromOwner} -> cfg={FromCfg}x{FromCnt} uid={FromUid}) => ({ToType}[{ToSlot}] owner={ToOwner} -> cfg={ToCfg}x{ToCnt} uid={ToUid})",
                        fromType, fromSlot, fromOwner, fromAfter?.Cfg ?? 0, fromAfter?.Count ?? 0, fromAfter?.Uid ?? 0,
                        toType, toSlot, toOwner, toAfter?.Cfg ?? 0, toAfter?.Count ?? 0, toAfter?.Uid ?? 0);

                void ApplySide(PbMsg rawSide, uint type, uint owner, ulong uid, int slot, DItem? after)
                {
                    if (type == 8)
                    {
                        DHero h = profile.EnsureHero(owner != 0 ? owner : profile.Hero);
                        h.Magazine = after;
                        if (after is not null) h.AmmoCfg = after.Cfg;
                        // Official Capture #11 seq=28628: SC_DarkovItemUpdate must echo the BulletBag slot (type=8, owner=heroId).
                        changed.Add(Slot(8, slot, after, h.HeroId, uid));
                        return;
                    }
                    if (type == 6)
                    {
                        DHero h = profile.EnsureHero(owner != 0 ? owner : profile.Hero);
                        while (h.Attachments.Count <= slot) h.Attachments.Add(null);
                        if (slot >= 0 && slot < h.Attachments.Count)
                        {
                            if (after is not null) after.IsModDur = true;
                            h.Attachments[slot] = after;
                        }
                        changed.Add(Slot(6, slot, after, h.HeroId, uid));
                        return;
                    }
                    if (type == 9)
                    {
                        DHero h = profile.EnsureHero(owner != 0 ? owner : profile.Hero);
                        if (rawSide.Msg(6)?.Msg(12) is { } meta12)
                        {
                            var rawSlots = meta12.RawList(6).Select(b => Convert.ToBase64String(b)).ToList();
                            if (rawSlots.Count > 0)
                                h.WeaponAttachmentSlots = rawSlots;
                        }
                        var w9 = new PbW().V(1, 9).V(2, h.HeroId);
                        if (uid != 0) w9.V(3, uid);
                        if (slot != 0) w9.V(4, (ulong)slot);
                        w9.M(6, h.WriteWeapon());
                        changed.Add(w9);
                        return;
                    }
                    if (type == 2)
                    {
                        if (slot >= 0 && slot < profile.QuickSlots.Length)
                            profile.QuickSlots[slot] = after?.Cfg ?? 0u;
                        changed.Add(Slot(2, slot, after, owner, uid));
                        return;
                    }
                    var list = Container(profile, type);
                    if (list is null)
                    {
                        Serilog.Log.Warning("Darkov Exchange: unhandled container type={Type} slot={Slot} owner={Owner} cfg={Cfg}.",
                            type, slot, owner, after?.Cfg ?? 0);
                    }
                    else if (slot >= 0)
                    {
                        if (slot >= list.Count && slot < 200)
                            while (list.Count <= slot) list.Add(null);
                        if (slot < list.Count)
                            list[slot] = after;
                        if (type == 5)
                            equipChanged = true;
                    }
                    changed.Add(Slot(type, slot, after, owner, uid));
                }

                ApplySide(from, fromType, fromOwner, fromUid, fromSlot, fromAfter);
                ApplySide(to, toType, toOwner, toUid, toSlot, toAfter);
            }

            if (equipChanged)
                profile.Normalize();

            var packets = new List<(ushort, byte[])> { (ItemUpdate, Update(changed)), (ItemExchangeReply, []) };
            if (equipChanged && profile.EffectiveBagSlots() != bagBefore)
                packets.Add(ContainerCapSync(0, profile));
            return (packets, true);
        }

        internal static void SortContainer(DarkovProfile profile, List<DItem?> container, List<int>? lockedSet)
        {
            var pinned = new Dictionary<int, DItem?>();
            var rawItems = new List<DItem>();
            for (int idx = 0; idx < container.Count; idx++)
            {
                DItem? item = container[idx];
                if (lockedSet is not null && lockedSet.Contains(idx))
                {
                    pinned[idx] = item;
                    continue;
                }
                if (item is not null && item.Count > 0)
                    rawItems.Add(item);
            }

            int unlockedSlots = container.Count - pinned.Count;
            int extraSlots = Math.Max(0, unlockedSlots - rawItems.Count);
            var merged = new List<DItem>(rawItems.Count);
            foreach (DItem item in rawItems)
            {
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

                if (left == 0)
                {
                    // Completely merged into existing stack(s); frees one unlocked slot for potential splits.
                    extraSlots++;
                    continue;
                }

                bool reusedOriginal = false;
                while (left > 0)
                {
                    uint take;
                    if (!reusedOriginal)
                    {
                        take = (left > lim && extraSlots > 0) ? lim : left;
                        item.Count = take;
                        merged.Add(item);
                        reusedOriginal = true;
                    }
                    else
                    {
                        extraSlots--;
                        take = (left > lim && extraSlots > 0) ? lim : left;
                        merged.Add(new DItem { Uid = profile.NewUid(), Cfg = item.Cfg, Count = take });
                    }
                    left -= take;
                }
            }

            // Official CN sort order (verified across all SC_DarkovSortBag captures):
            // ItemData.f9 (Rank) DESC -> ItemData.f6 (ItemType) DESC -> Cfg DESC -> Count DESC -> DurCur DESC -> Uid ASC.
            var itemTbl = RawTables.ById("ItemData");
            var sorted = merged
                .OrderByDescending(i => itemTbl.GetValueOrDefault(i.Cfg)?.U(9) ?? 0UL)
                .ThenByDescending(i => itemTbl.GetValueOrDefault(i.Cfg)?.U(6) ?? 0UL)
                .ThenByDescending(i => i.Cfg)
                .ThenByDescending(i => i.Count)
                .ThenByDescending(i => i.DurCur)
                .ThenBy(i => i.Uid)
                .ToList();

            int cursor = 0;
            for (int i = 0; i < container.Count; i++)
            {
                if (pinned.TryGetValue(i, out DItem? keep))
                    container[i] = keep;
                else
                    container[i] = cursor < sorted.Count ? sorted[cursor++] : null;
            }
        }

        private static (List<(ushort, byte[])>, bool) Sort(PbMsg request, DarkovProfile profile)
        {
            uint type = (uint)request.U(1);
            var container = Container(profile, type) ?? profile.Bag;
            var lockedSet = type == 0 ? profile.BagLockedSlots : type == 3 ? profile.StashLockedSlots : null;
            SortContainer(profile, container, lockedSet);
            var reply = new PbW();
            if (type != 0)
                reply.V(1, type);
            reply.M(2, DarkovWire.Grid(container, container.Count, lockedSet));
            return ([(SortBagReply, reply.ToArray())], true);
        }

        /// <summary>Everything in the backpack (except quest items 302255xxx and locked slots, matching official 26047) goes to the storage (or AttachmentStorage for 319xxxx co-computing units), merging into existing legal stacks first.</summary>
        private static (List<(ushort, byte[])>, bool) Fill(DarkovProfile profile)
        {
            bool attStorageChanged = false;
            for (int i = 0; i < profile.Bag.Count; i++)
            {
                if (profile.BagLockedSlots.Contains(i))
                    continue;
                DItem? item = profile.Bag[i];
                if (item is null || item.Cfg / 1000 == 302255)
                    continue;
                if (DarkovTables.IsCoComputeUnit(item.Cfg))
                {
                    int freeAtt = profile.AttachmentStorage.FindIndex(s => s is null);
                    if (freeAtt >= 0)
                    {
                        profile.AttachmentStorage[freeAtt] = item;
                        profile.Bag[i] = null;
                        attStorageChanged = true;
                    }
                    continue;
                }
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
            if (attStorageChanged)
                reply.M(3, new PbW().V(1, 11).M(2, Grid(profile.AttachmentStorage)));
            return ([(AutoFillReply, reply.ToArray())], true);
        }

        // ---- store -----------------------------------------------------------------------------------------------------------------------------------

        private static DateTimeOffset StockDayStart()
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            return new DateTimeOffset(now.UtcDateTime.AddHours(-5).Date.AddHours(5), TimeSpan.Zero);
        }

        internal static long CurrentQuickSupplyDay() => StockDayStart().ToUnixTimeSeconds() / 86400;

        internal static (ushort, byte[]) QuickSupplyClaimedPacket(bool claimed)
        {
            var qs = new PbW().V(1, 1);
            if (claimed)
                qs.V(2, 1);
            return (QuickSupplyNotify, qs.ToArray());
        }

        private static bool RefreshStock(DarkovProfile profile)
        {
            long day = StockDayStart().ToUnixTimeSeconds();
            if (profile.BoughtDay == day)
                return false;

            // Existing saves had purchase counts without BoughtDay; preserve those counts on first load.
            if (profile.BoughtDay != 0)
            {
                var goods = RawTables.ById("EsGoodsData");
                foreach (uint id in profile.Bought.Keys.Where(id => goods.GetValueOrDefault(id)?.U(10) == 24).ToArray())
                    profile.Bought.Remove(id);
            }
            profile.BoughtDay = day;
            return true;
        }

        internal static PbW StoreList(DarkovProfile profile, uint store)
        {
            var w = new PbW().V(1, store);
            long refresh = StockDayStart().AddDays(1).ToUnixTimeSeconds();
            var goods = RawTables.ById("EsGoodsData");
            // Official SC 26017 omits locked goods; client PIEEKKGFPDD.FLPBLDAGHCP renders missing f16=1 entries as locked with EsGoodsShowDescData text.
            foreach (uint good in UnlockedStoreGoods(profile, store))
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

        private static (List<(ushort, byte[])>, bool) Buy(PbMsg request, DarkovProfile profile, Func<uint, uint, bool>? spendMain = null)
        {
            uint store = (uint)Math.Max(1, request.U(1));
            PbMsg? order = request.Msg(3);
            uint goodId = order is null ? 0 : (uint)order.U(1);
            uint times = order is null ? 0 : (uint)Math.Max(1, order.U(2));
            if (!RawTables.ById("EsGoodsData").TryGetValue(goodId, out PbMsg? good)
                || good.U(11) != store
                || !DarkovTables.IsStoreGoodUnlocked(profile, good))
                return Refuse();
            PbMsg? item = good.Msg(2);
            // Client EDOILPNKKHO.GFJPPCHDOGO uses discount price f6 (CBNLBHHEGJK) when non-empty, otherwise f5 (JIBBHBFNFNE).
            PbMsg? discountPrice = good.Msg(6);
            PbMsg? price = discountPrice is not null && discountPrice.U(1) != 0 && discountPrice.U(2) > 0
                ? discountPrice
                : good.Msg(5);
            if (item is null)
                return Refuse();
            uint cfg = (uint)item.U(1), amount = (uint)item.U(2) * times;
            uint costId = price is null ? Money : (uint)price.U(1);
            long cost = price is null ? 0 : (long)price.U(2) * times;
            uint limit = (uint)good.U(8);
            uint bought = profile.Bought.GetValueOrDefault(goodId);
            if (limit > 0 && (ulong)bought + times > limit)
            {
                var error = new PbW().V(1, StoreBuy).S(2, (int)HNINDAOJCKP.StoreCanBuyLimit);
                return ([(ReportError, error.ToArray())], false);
            }

            bool isBarter = good.U(3) == 2 || (costId >= 3000000 && costId / 10000 != 304);
            bool isMainCurrency = !isBarter && costId < 3000000;
            bool isDarkovCurrency = !isBarter && !isMainCurrency;

            if (cost > 0)
            {
                if (isBarter)
                {
                    if (cost > uint.MaxValue || !HasItem(profile, costId, (uint)cost))
                        return Refuse();
                }
                else if (isDarkovCurrency)
                {
                    if (cost > profile.Ammo.GetValueOrDefault(costId))
                        return Refuse();
                }
                else if (spendMain is null && cost > profile.Ammo.GetValueOrDefault(costId))
                {
                    return Refuse();
                }
            }

            var changedSlots = new List<PbW>();
            var changedMoney = new HashSet<uint>();
            int stashBefore = profile.EffectiveStashSlots();
            int bagBefore = profile.EffectiveBagSlots();
            int safeBefore = profile.SafeBoxSlots;

            // For barter (以物换物), consume materials first so freed slots can hold the traded item; roll back if placement still fails.
            if (cost > 0 && isBarter)
            {
                if (!Take(profile, costId, (uint)cost, changedSlots))
                    return Refuse();
            }

            bool placed = GrantPurchasedItem(profile, cfg, amount, changedSlots, changedMoney);
            if (!placed)
            {
                if (cost > 0 && isBarter)
                    GiveBagThenStash(profile, costId, (uint)cost, changedSlots);
                return Refuse();
            }

            if (cost > 0)
            {
                if (isDarkovCurrency)
                {
                    profile.Ammo[costId] = (uint)(profile.Ammo.GetValueOrDefault(costId) - cost);
                    changedMoney.Add(costId);
                }
                else if (isMainCurrency)
                {
                    if (spendMain is not null)
                    {
                        if (cost > uint.MaxValue || !spendMain(costId, (uint)cost))
                        {
                            // Undo placed item if main-account balance (e.g. Item 1 坍塌晶条) was insufficient.
                            UndoPurchasedItem(profile, cfg, amount, changedSlots, changedMoney);
                            return Refuse();
                        }
                    }
                    else
                    {
                        profile.Ammo[costId] = (uint)(profile.Ammo.GetValueOrDefault(costId) - cost);
                        changedMoney.Add(costId);
                    }
                }
            }

            profile.Bought[goodId] = bought + times;
            profile.TotalStoreBuys += times;
            var packets = new List<(ushort, byte[])>
            {
                // Verified Mobile #15 seq=34294: SC_DropCollect (11216, source=512) precedes 26043 + 10377.
                DropCollectPacket([(cfg, amount)], 512),
                // Apply refreshed store stock before inventory update triggers a UI redraw (PR #21).
                (StoreBuyReply, StoreList(profile, store).ToArray()),
                (ItemUpdate, Update(changedSlots, profile, changedMoney)),
            };
            if (profile.EffectiveBagSlots() != bagBefore)
                packets.Add(ContainerCapSync(0, profile));
            if (profile.SafeBoxSlots != safeBefore)
                packets.Add(ContainerCapSync(1, profile));
            if (profile.EffectiveStashSlots() != stashBefore)
                packets.Add(ContainerCapSync(3, profile));
            foreach (uint qid in DarkovQuests.SyncLobbyProgress(profile, boughtCount: store == 2 ? times : 0))
                packets.Add((DarkovQuests.UpdateReply, new PbW().M(1, DarkovQuests.Write(qid, profile.Quests[qid])).ToArray()));
            return (packets, true);
        }

        private static bool GrantPurchasedItem(DarkovProfile profile, uint cfg, uint amount, List<PbW> changedSlots, HashSet<uint> changedMoney)
        {
            if (cfg == 33800001)
            {
                profile.ExtraBagSlots = Math.Min(40, profile.ExtraBagSlots + (int)amount);
                profile.Normalize();
                return true;
            }
            if (cfg == 33800002)
            {
                profile.StashSlots = Math.Min(350, profile.StashSlots + (int)amount);
                profile.Normalize();
                return true;
            }
            if (cfg == 33800003)
            {
                profile.SafeBoxSlots = Math.Min(9, profile.SafeBoxSlots + (int)amount);
                profile.Normalize();
                return true;
            }
            if (cfg / 10000 == 304)
            {
                profile.Ammo[cfg] = profile.Ammo.GetValueOrDefault(cfg) + amount;
                changedMoney.Add(cfg);
                return true;
            }
            // Co-computing units (319xxxx 协算单元) go into AttachmentStorage (Container 11); weapon mods (306xxxxxx) go into Bag/Stash.
            if (DarkovTables.IsCoComputeUnit(cfg))
                return GiveAttachmentStorage(profile, cfg, amount, changedSlots);
            return GiveBagThenStash(profile, cfg, amount, changedSlots);
        }

        private static void UndoPurchasedItem(DarkovProfile profile, uint cfg, uint amount, List<PbW> changedSlots, HashSet<uint> changedMoney)
        {
            if (cfg == 33800001)
            {
                profile.ExtraBagSlots = Math.Max(0, profile.ExtraBagSlots - (int)amount);
                profile.Normalize();
            }
            else if (cfg == 33800002)
            {
                profile.StashSlots = Math.Max(DarkovProfile.BaseStashSlots, profile.StashSlots - (int)amount);
                profile.Normalize();
            }
            else if (cfg == 33800003)
            {
                profile.SafeBoxSlots = Math.Max(1, profile.SafeBoxSlots - (int)amount);
                profile.Normalize();
            }
            else if (cfg / 10000 == 304)
            {
                uint cur = profile.Ammo.GetValueOrDefault(cfg);
                profile.Ammo[cfg] = cur >= amount ? cur - amount : 0;
                changedMoney.Remove(cfg);
            }
            else if (DarkovTables.IsCoComputeUnit(cfg))
            {
                TakeForQuest(profile, cfg, amount, changedSlots);
            }
            else
            {
                Take(profile, cfg, amount, changedSlots);
            }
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
            uint totalEarned = 0;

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
                PbMsg? row = itemTbl.GetValueOrDefault(item.Cfg);
                uint unit = (uint)(row?.U(9) ?? 1);
                // Verified Mobile #15 seq=34299..34328: worn durable gear sells at basePrice * (0.4 + 0.6 * durCur / baseDurMax)
                uint baseDur = (uint)(row?.U(13) ?? 0);
                if (item.HasDur && baseDur > 0 && item.DurCur < baseDur)
                    unit = (uint)Math.Max(1L, (long)unit * (4000L + 6000L * item.DurCur / baseDur) / 10000L);
                item.Count -= count;
                DItem? remaining = item.Count == 0 ? null : item;
                container[slot] = remaining;
                uint earned = unit * count;
                totalEarned += earned;
                profile.Ammo[Money] = profile.Ammo.GetValueOrDefault(Money) + earned;
                changedSlots.Add(Slot(type, slot, remaining));
                soldEcho.M(2, new PbW().V(1, type).V(2, item.Uid).V(3, (ulong)slot).V(4, count));
                soldAny++;
            }

            if (soldAny == 0)
                return Refuse();

            foreach ((uint cfg, uint amount) in profile.Ammo.OrderBy(p => p.Key))
                soldEcho.M(3, new PbW().V(1, cfg).V(2, amount));
            var packets = new List<(ushort, byte[])>();
            // Verified Mobile #15 seq=34300..34328: SC_DropCollect (11216, source=500) precedes 26019 + 10377.
            if (totalEarned > 0)
                packets.Add(DropCollectPacket([(Money, totalEarned)], 500));
            packets.Add((StoreSellReply, soldEcho.ToArray()));
            packets.Add((ItemUpdate, Update(changedSlots, profile, [Money])));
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
            long discountPermille = DarkovTables.TechRepairDiscountPermille(profile);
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
                    if (cost > 0 && discountPermille > 0)
                        cost = Math.Max(1, cost * (1000 - discountPermille) / 1000);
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
                if (eqCost > 0 && discountPermille > 0)
                    eqCost = Math.Max(1, eqCost * (1000 - discountPermille) / 1000);
                if (totalCost + eqCost > profile.Ammo.GetValueOrDefault(Money))
                    eqCost = Math.Max(0, (long)profile.Ammo.GetValueOrDefault(Money) - totalCost);
                totalCost += eqCost;
                found.DurCur = found.DurMax;
                changedSlots.Add(Slot(type, slot, found));
            }

            if (changedSlots.Count == 0)
                return Refuse();

            profile.Ammo[Money] = (uint)Math.Max(0L, (long)profile.Ammo.GetValueOrDefault(Money) - totalCost);
            profile.TotalRepairs += 1;
            var repairPackets = new List<(ushort, byte[])> { (RepairReply, []), (ItemUpdate, Update(changedSlots, profile, [Money])) };
            // Verified Mobile #16 L25068->L25071: one batch CS 26026 repairing 6 items advances weekly repair quest 41126 by +1 (per repair action).
            foreach (uint qid in DarkovQuests.SyncLobbyProgress(profile, repairedCount: 1))
                repairPackets.Add((DarkovQuests.UpdateReply, new PbW().M(1, DarkovQuests.Write(qid, profile.Quests[qid])).ToArray()));
            return (repairPackets, true);
        }

        private static (List<(ushort, byte[])>, bool) ApplyQuickSupply(DarkovProfile profile)
        {
            // Quick supply / preset restock (26109 -> 26111 {1:1} + 26110 + 10377): ensure active dolls have ammo & basic meds in bag.
            // What the storage holds is moved every time; the free top-up only once a day (without a limit it was endless ammunition; the official limit is unknown).
            // Daily quick-supply package from EsDifficultyData col 7 for the active world level (PR #21 atomic staging).
            uint explorationDepth = Math.Max(1u, profile.WorldLevel);
            long today = CurrentQuickSupplyDay();
            if (profile.QuickSupplyDay == today)
                return ([QuickSupplyClaimedPacket(true), (QuickSupplyReply, [])], false);

            var diffTbl = RawTables.ById("EsDifficultyData");
            PbMsg? difficulty = diffTbl.GetValueOrDefault(explorationDepth) ?? diffTbl.GetValueOrDefault(1u);
            var rewards = difficulty?.Msgs(7).Select(entry => (Cfg: (uint)entry.U(1), Count: (uint)entry.U(2))).ToArray();
            if (rewards is not { Length: > 0 } || rewards.Any(reward => reward.Cfg == 0 || reward.Count == 0))
                return Refuse();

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
            return ([(ItemUpdate, Update(changed)), QuickSupplyClaimedPacket(true), (QuickSupplyReply, [])], true);
        }

        /// <summary>Puts what fits of an item into the backpack and returns how much that was.</summary>
        private static (List<(ushort, byte[])>, bool) UnlockRepositorySlot(PbMsg request, DarkovProfile profile)
        {
            int add = (int)Math.Max(10, request.U(1) > 0 ? request.U(1) : 10);
            uint cost = 5000;
            uint curMoney = profile.Ammo.GetValueOrDefault(Money);
            if (curMoney < cost) cost = 0; // allow expansion if user has lower funds or cost differs
            else profile.Ammo[Money] = curMoney - cost;
            profile.StashSlots = Math.Min(250, profile.StashSlots + add);
            profile.Normalize();
            var reply = new PbW().V(1, (ulong)profile.EffectiveStashSlots());
            if (cost > 0)
                reply.M(2, new PbW().V(1, Money).V(2, profile.Ammo[Money]));
            var packets = new List<(ushort, byte[])> { (UnlockRepoSlotReply, reply.ToArray()), ContainerCapSync(3, profile) };
            if (cost > 0)
                packets.Add((ItemUpdate, Update([], profile, [Money])));
            return (packets, true);
        }

        private static (List<(ushort, byte[])>, bool) SetBagLock(PbMsg request, DarkovProfile profile)
        {
            var indices = request.Nums(1).Select(n => (int)n).ToList();
            bool locked = request.U(2) != 0;
            foreach (int idx in indices)
            {
                if (locked)
                {
                    if (!profile.BagLockedSlots.Contains(idx))
                        profile.BagLockedSlots.Add(idx);
                }
                else
                {
                    profile.BagLockedSlots.Remove(idx);
                }
            }
            var reply = new PbW();
            if (indices.Count > 0)
                reply.Packed(1, indices.Select(i => (ulong)i));
            if (locked)
                reply.V(2, 1);
            return ([(BagSetLockReply, reply.ToArray())], true);
        }

        private static (List<(ushort, byte[])>, bool) DismantleItems(PbMsg request, DarkovProfile profile)
        {
            // CS_DarkovDismantleItem: repeated f1 = {1: containerType, 2: uid, 3: slot, 4: count}
            var entries = request.Msgs(1).ToList();
            if (entries.Count == 0)
                entries = request.Msgs(2).ToList();
            if (entries.Count == 0)
                return ([(DismantleReply, PbW.EchoWrap(request))], false);

            var itemTbl = RawTables.ById("EsItemData");
            var changedSlots = new List<PbW>();
            var changedMoney = new HashSet<uint>();
            var gained = new Dictionary<uint, uint>();

            foreach (PbMsg ent in entries)
            {
                uint type = (uint)ent.U(1);
                ulong uid = ent.U(2);
                int slot = (int)ent.U(3);
                uint cnt = (uint)Math.Max(1, ent.U(4));
                var list = Container(profile, type);
                if (list is null) continue;
                if (slot < 0 || slot >= list.Count || list[slot] is not { } item || (uid != 0 && item.Uid != uid))
                {
                    int byUid = uid != 0 ? list.FindIndex(i => i is not null && i.Uid == uid) : -1;
                    if (byUid < 0) continue;
                    slot = byUid;
                    item = list[slot]!;
                }
                cnt = Math.Min(cnt, item.Count);
                item.Count -= cnt;
                list[slot] = item.Count == 0 ? null : item;
                changedSlots.Add(Slot(type, slot, list[slot]));

                if (itemTbl.TryGetValue(item.Cfg, out PbMsg? row))
                {
                    var mats = row.Msgs(23).Concat(row.Msgs(24)).ToList();
                    if (mats.Count > 0)
                    {
                        var chosen = row.Msgs(23).Any() ? row.Msgs(23) : row.Msgs(24);
                        foreach (PbMsg m in chosen)
                        {
                            uint mCfg = (uint)m.U(1), mCnt = (uint)Math.Max(1, m.U(2)) * cnt;
                            if (mCfg != 0) gained[mCfg] = gained.GetValueOrDefault(mCfg) + mCnt;
                        }
                    }
                    else
                    {
                        uint fallback = (uint)Math.Max(10, row.U(9) / 2) * cnt;
                        gained[Money] = gained.GetValueOrDefault(Money) + fallback;
                    }
                }
            }

            foreach ((uint cfg, uint amt) in gained)
            {
                if (cfg is 3041001 or 3041002 or 3041006)
                {
                    profile.Ammo[cfg] = profile.Ammo.GetValueOrDefault(cfg) + amt;
                    changedMoney.Add(cfg);
                }
                else
                    Give(profile, cfg, amt, changedSlots);
            }

            var reply = new PbW().B(1, request.Original);
            foreach ((uint cfg, uint amt) in gained.OrderBy(p => p.Key))
                reply.M(3, new PbW().V(1, cfg).V(2, amt));
            var packets = new List<(ushort, byte[])>
            {
                (ItemUpdate, Update(changedSlots, profile, changedMoney)),
                (DismantleReply, reply.ToArray()),
            };
            return (packets, true);
        }

    }
}
