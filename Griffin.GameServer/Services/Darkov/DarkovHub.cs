namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>
    /// The requests of the lobby side of the mode that change the account's items (A-145): moving items between the backpack, the storage and the equipment, selling, buying in the
    /// store, repairing. Each one is applied to the <see cref="DarkovProfile"/> and answered the way the official server did (an <c>SC_DarkovItemUpdate</c> push that mirrors the change,
    /// then the reply).
    /// </summary>
    public static partial class DarkovHub
    {
        public const ushort ItemExchange = 10373, ItemExchangeReply = 10374, SortBag = 10375, SortBagReply = 10376, ItemUpdate = 10377;
        public const ushort DropCollectMsg = 11216;
        public const ushort StageStatus = 10386, StageStatusReply = 10387, ContainerCapSyncMsg = 10388;
        public const ushort StoreInfo = 26016, StoreInfoReply = 26017, StoreSell = 26018, StoreSellReply = 26019, Repair = 26026, RepairReply = 26027;
        public const ushort AutoFill = 26046, AutoFillReply = 26047, StoreBuy = 26042, StoreBuyReply = 26043, ReportError = 19900;

        public const ushort Craft = 26022, CraftReply = 26023, CraftPick = 26068, CraftPickReply = 26069, CraftCancel = 26070, CraftCancelReply = 26071, CraftSpeed = 26072, CraftSpeedReply = 26073;
        public const ushort Exploration = 26054, ExplorationReply = 26055, ExplorationReward = 26056, ExplorationRewardReply = 26057;
        public const ushort GetGallery = 26058, GetGalleryReply = 26059, Dismantle = 26062, DismantleReply = 26063;
        public const ushort GetTechInfo = 26064, GetTechInfoReply = 26065, TechUpgrade = 26066, TechUpgradeReply = 26067;
        public const ushort UnlockRepoSlot = 26020, UnlockRepoSlotReply = 26021, WeaponUpgrade = 26024, WeaponUpgradeReply = 26025;
        public const ushort BagSetLock = 26044, BagSetLockReply = 26045, GunSetWeapon = 26050, GunSetWeaponReply = 26051, GunSetCostume = 26052, GunSetCostumeReply = 26053;
        public const ushort GetWeekQuest = 26074, GetWeekQuestReply = 26075, RefreshWeekQuest = 26076, RefreshWeekQuestReply = 26077, WeekQuestPointReward = 26078, WeekQuestPointRewardReply = 26079;
        public const ushort FinishQuests = 26080, FinishQuestsReply = 26081, GetLastSeasonItems = 26082, GetLastSeasonItemsReply = 26083;
        public const ushort TrainReward = 26088, TrainRewardReply = 26089, WorldLevelUp = 26091, WorldLevelUpReply = 26092;
        public const ushort WeaponLevelUp = 26093, WeaponLevelUpReply = 26094, WeaponSelectSkill = 26095, WeaponSelectSkillReply = 26096;
        public const ushort ShareReward = 26097, ShareRewardReply = 26098, SkipSeasonQuest = 26099, SkipSeasonQuestReply = 26100;
        public const ushort GunSetWeaponSkin = 26103, GunSetWeaponSkinReply = 26104, GunSetKillEffect = 26105, GunSetKillEffectReply = 26106;
        public const ushort QuickSupply = 26109, QuickSupplyReply = 26110, QuickSupplyNotify = 26111;
        public const ushort GeneralTalentEnable = 26031, GeneralTalentReset = 26033, SeasonTalentEnable = 26035, SeasonTalentReset = 26037, GetTalent = 26039, GetTalentReply = 26040;
        public const ushort GetSetting = 26084, GetSettingReply = 26085, SetSetting = 26086, SetSettingReply = 26087;
        public const ushort SetOptionLayouts = 26112, SetOptionLayoutsReply = 26113;

        public static readonly ushort[] Handled = [ItemExchange, SortBag, StoreInfo, StoreSell, Repair, AutoFill, StoreBuy,
            UnlockRepoSlot, Craft, CraftPick, CraftCancel, CraftSpeed, WeaponUpgrade, BagSetLock,
            GunSetWeapon, GunSetCostume, Exploration, ExplorationReward, GetGallery, Dismantle,
            DarkovQuests.Get, DarkovQuests.Receive, DarkovQuests.Update, DarkovQuests.Finish, FinishQuests, StageStatus,
            GetWeekQuest, RefreshWeekQuest, WeekQuestPointReward,
            GeneralTalentEnable, GeneralTalentReset, SeasonTalentEnable, SeasonTalentReset, GetTalent,
            26107, 26028, GetLastSeasonItems, GetSetting, SetSetting, SetOptionLayouts, GetTechInfo, TechUpgrade, 26048,
            TrainReward, WorldLevelUp, WeaponLevelUp, WeaponSelectSkill, ShareReward, SkipSeasonQuest,
            GunSetWeaponSkin, GunSetKillEffect, QuickSupply];

        private const int InvalidInput = -10008;

        /// <summary>The goods offered in store 1 (official EsGoods ids plus table-loaded store 1 goods).</summary>

        /// <returns>the packets to send, and whether the profile changed.</returns>
        public static (List<(ushort, byte[])> Packets, bool Changed) Handle(ushort id, PbMsg request, DarkovProfile profile, Action<uint, uint>? grantMain = null, Func<uint, uint, bool>? spendMain = null)
        {
            profile.Normalize();
            bool stockChanged = (id is StoreInfo or StoreBuy) && RefreshStock(profile);
            var (packets, changed) = Dispatch(id, request, profile, grantMain, spendMain);
            if (packets.Count == 1 && packets[0].Item1 == ReportError)
            {
                PbMsg err = PbMsg.Parse(packets[0].Item2);
                if (err.U(1) == 0)
                    packets[0] = (ReportError, new PbW().V(1, id).S(2, InvalidInput).ToArray());
                Serilog.Log.Warning("DarkovHub: refusing rawMsgId={MsgId} errCode={Code} reqHex={Hex}",
                    id, err.U(1) == 0 ? InvalidInput : (int)err.I(2), Griffin.Common.Utils.ProtocolDebug.HexSnippet(request.Original));
            }
            else if (packets.Count == 0)
            {
                Serilog.Log.Warning("DarkovHub: rawMsgId={MsgId} produced 0 reply packets (reqHex={Hex})",
                    id, Griffin.Common.Utils.ProtocolDebug.HexSnippet(request.Original));
            }
            else if (Griffin.Common.Utils.ProtocolDebug.IsModuleEnabled("Darkov"))
            {
                Serilog.Log.Information("DarkovHub: rawMsgId={MsgId} changed={Changed} replies=[{Replies}] reqHex={Hex}",
                    id, changed || stockChanged,
                    string.Join(",", packets.Select(p => $"{p.Item1}:{p.Item2.Length}B")),
                    Griffin.Common.Utils.ProtocolDebug.HexSnippet(request.Original));
            }
            return (packets, changed || stockChanged);
        }

        private static (List<(ushort, byte[])> Packets, bool Changed) Dispatch(ushort id, PbMsg request, DarkovProfile profile, Action<uint, uint>? grantMain, Func<uint, uint, bool>? spendMain)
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
                    return ([(StoreInfoReply, StoreList(profile, (uint)Math.Max(1, request.U(1))).ToArray())], false);
                case StoreBuy:
                    return Buy(request, profile, spendMain);
                case StoreSell:
                    return Sell(request, profile);
                case UnlockRepoSlot:
                    return UnlockRepositorySlot(request, profile);
                case Repair:
                    return Mend(request, profile);
                case Craft:
                    return StartCraft(request, profile, spendMain);
                case CraftPick:
                    return PickCraft(request, profile);
                case CraftCancel:
                    return CancelCraft(request, profile);
                case CraftSpeed:
                    return SpeedCraft(request, profile, spendMain);
                case WeaponUpgrade:
                    return UpgradeWeaponStar(request, profile);
                case WeaponSelectSkill:
                    return SelectWeaponSkill(request, profile);
                case BagSetLock:
                    return SetBagLock(request, profile);
                case GunSetWeapon:
                    return SetHeroWeapon(request, profile);
                case GunSetCostume:
                    return SetHeroCostume(request, profile);
                case GunSetWeaponSkin:
                    return SetHeroWeaponSkin(request, profile);
                case GunSetKillEffect:
                    return SetKillEffect(request, profile);
                case Exploration:
                    return ([(ExplorationReply, ExplorationList(profile))], false);
                case ExplorationReward:
                    return ClaimExplorationRewards(request, profile, grantMain);
                case GetGallery:
                    return GalleryInfo(profile);
                case Dismantle:
                    return DismantleItems(request, profile);
                case GetWeekQuest:
                {
                    bool init = EnsureWeeklyQuests(profile);
                    return ([(GetWeekQuestReply, WeekQuestPayload(profile))], init);
                }
                case RefreshWeekQuest:
                    return HandleRefreshWeekQuest(request, profile);
                case WeekQuestPointReward:
                    return ClaimWeekQuestPointReward(request, profile, grantMain);
                case FinishQuests:
                    return BatchFinishQuests(request, profile, grantMain);
                case GetLastSeasonItems:
                    // Official 26082/26083 returns empty bytes in steady state (104/110 official calls); returning non-empty f1 triggers UIESSeasonOpenDialog every time the hub refreshes.
                    return ([(GetLastSeasonItemsReply, [])], false);
                case TrainReward:
                    return ClaimTrainReward(request, profile, grantMain);
                case WorldLevelUp:
                    return UpgradeWorldLevel(profile);
                case ShareReward:
                    return ([(ShareRewardReply, [])], false);
                case SkipSeasonQuest:
                    return HandleSkipSeasonQuest(request, profile, grantMain);
                case GeneralTalentEnable:
                    return EnableGeneralTalent(request, profile);
                case GeneralTalentReset:
                    return ResetGeneralTalent(profile);
                case SeasonTalentEnable:
                    return EnableSeasonTalent(request, profile);
                case SeasonTalentReset:
                    return ResetSeasonTalent(request, profile);
                case GetTalent:
                    return GetTalentInfo(profile);
                case 26028:
                    return ClaimLevelRewards(request, profile, grantMain);
                case 26107:
                    return ([((ushort)(id + 1), payloadOf(request))], false);
                case GetSetting:
                    return ([(GetSettingReply, new PbW().M(1, DarkovWire.Settings(profile)).ToArray())], false);
                case SetSetting:
                    return SaveSettings(request, profile);
                case SetOptionLayouts:
                    return SaveOptionLayouts(request, profile);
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
                    return DarkovQuests.Handle(id, request, profile, grantMain);
                case StageStatus:
                    return ([(StageStatusReply, StageStatusPayload(profile))], false);
            }

            return ([], false);
        }

        // ---- containers ----------------------------------------------------------------------------------------------------------------------------

        private static List<DItem?>? Container(DarkovProfile profile, uint type) => type switch
        {
            0 => profile.Bag,
            1 => profile.SafeBox,
            3 => profile.Stash,
            5 => profile.Equip,
            11 => profile.AttachmentStorage,
            _ => null,
        };

        public static PbW Slot(uint type, int slot, DItem? item, uint ownerId = 0, ulong uid = 0)
        {
            var w = new PbW();
            if (type != 0)
                w.V(1, type);
            if (ownerId != 0)
                w.V(2, ownerId);
            if (uid != 0)
                w.V(3, uid);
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

        /// <summary>Builds <c>SC_DropCollect</c> (11216) so the client pops up the "obtained items" reward dialog (verified in Capture #11: f1={1:itemId, 2:count, 10:source}).</summary>
        public static (ushort, byte[]) DropCollectPacket(IEnumerable<(uint ItemId, uint Count)> drops, uint source = 0)
        {
            var w = new PbW();
            foreach (var grp in drops.Where(d => d.ItemId != 0 && d.Count > 0).GroupBy(d => d.ItemId))
            {
                ulong total = 0;
                foreach (var d in grp) total += d.Count;
                var entry = new PbW().V(1, grp.Key).V(2, total);
                if (source != 0)
                    entry.V(10, source);
                w.M(1, entry);
            }
            return (DropCollectMsg, w.ToArray());
        }

        /// <summary>Official <c>SC 10388</c> container capacity sync push (<c>{1: {1?: type (0=bag, 1=safebox, 3=stash), 2: Grid}}</c>, verified in Capture #11).</summary>
        public static (ushort, byte[]) ContainerCapSync(uint containerType, DarkovProfile profile)
        {
            profile.Normalize();
            var inner = new PbW();
            if (containerType != 0)
                inner.V(1, containerType);
            if (containerType == 3)
                inner.M(2, DarkovWire.Grid(profile.Stash, profile.EffectiveStashSlots(), profile.StashLockedSlots));
            else if (containerType == 1)
                inner.M(2, DarkovWire.Grid(profile.SafeBox, Math.Max(1, profile.SafeBoxSlots)));
            else
                inner.M(2, DarkovWire.Grid(profile.Bag, profile.EffectiveBagSlots(), profile.BagLockedSlots));
            return (ContainerCapSyncMsg, new PbW().M(1, inner).ToArray());
        }

        private static uint StackLimitOf(uint cfg) =>
            (uint)Math.Max(1, RawTables.ById("EsItemData").GetValueOrDefault(cfg)?.U(5) ?? 1);

        public static void GrantRewardItem(DarkovProfile profile, uint cfg, uint amount, List<PbW> changedSlots, HashSet<uint> changedMoney, Action<uint, uint>? grantMain, List<(uint ItemId, uint Count)>? dropLog = null)
        {
            if (cfg == 0 || amount == 0) return;
            dropLog?.Add((cfg, amount));
            if (cfg == 3221001)
            {
                profile.WeekQuestPoints += amount;
                return;
            }
            if (cfg == 3141001)
            {
                profile.Exp += amount;
                return;
            }
            if (cfg == 33800001)
            {
                // 背包扩容模块: permanently expands Darkov backpack capacity by +1 slot
                profile.ExtraBagSlots = Math.Min(40, profile.ExtraBagSlots + (int)amount);
                profile.Normalize();
                return;
            }
            if (cfg == 33800002)
            {
                // Verified in Capture #11 seq=28121 (Quest 1202): 33800002 x1 expands stash capacity by +1 slot (75 -> 76)
                profile.StashSlots = Math.Min(350, profile.StashSlots + (int)amount);
                profile.Normalize();
                return;
            }
            if (cfg == 33800003)
            {
                // 保险存储密钥: expands Darkov safebox capacity by +1 slot
                profile.SafeBoxSlots = Math.Min(9, profile.SafeBoxSlots + (int)amount);
                profile.Normalize();
                return;
            }
            if (cfg / 10000 == 304)
            {
                profile.Ammo[cfg] = profile.Ammo.GetValueOrDefault(cfg) + amount;
                changedMoney.Add(cfg);
                return;
            }
            // Main-inventory items (< 3000000, or Darkov cosmetic unlocks: weapon skins 413xxxx / kill effects 323xxxx)
            if (cfg < 3000000 || cfg / 10000 == 323 || cfg / 10000 == 413)
            {
                if (cfg >= 3000000)
                    profile.RecordGallery(cfg);
                grantMain?.Invoke(cfg, amount);
                return;
            }
            // Co-computing units (319xxxx 协算单元: 生存/火力/机动单元, ItemType=318) belong in AttachmentStorage (Container 11, 26001.f2.f3).
            // Weapon mods (306xxxxxx 枪械配件) belong in Bag/Stash via GiveBagThenStash (verified across all official captures).
            if (DarkovTables.IsCoComputeUnit(cfg))
            {
                GiveAttachmentStorage(profile, cfg, amount, changedSlots);
                return;
            }
            GiveBagThenStash(profile, cfg, amount, changedSlots);
            profile.RecordGallery(cfg);
        }

        /// <summary>Places co-computing units (<c>319xxxx</c> 协算单元) into <see cref="DarkovProfile.AttachmentStorage"/> (<c>Container 11</c>).</summary>
        public static bool GiveAttachmentStorage(DarkovProfile profile, uint cfg, uint amount, List<PbW> changed)
        {
            profile.RecordGallery(cfg);
            int freeSlots = profile.AttachmentStorage.Count(s => s is null);
            if (freeSlots < amount)
                return false;
            var info = RawTables.ById("EsItemData").GetValueOrDefault(cfg);
            for (uint n = 0; n < amount; n++)
            {
                int free = profile.AttachmentStorage.FindIndex(s => s is null);
                if (free < 0) return false;
                var item = new DItem { Uid = profile.NewUid(), Cfg = cfg, Count = 1 };
                if (info is not null && info.U(13) > 0)
                    item.DurCur = item.DurMax = (uint)info.U(13);
                profile.AttachmentStorage[free] = item;
                changed.Add(Slot(11, free, item));
            }
            return true;
        }

        /// <summary>Takes <paramref name="amount"/> of an item from backpack, safe-box, storage, and (for 319xxxx co-computing units or legacy 306xxxxxx) attachment storage.</summary>
        public static bool TakeForQuest(DarkovProfile profile, uint cfg, uint amount, List<PbW> changed)
        {
            var containers = DarkovTables.IsCoComputeUnit(cfg) || DarkovTables.IsWeaponMod(cfg)
                ? new (uint Type, List<DItem?> List)[] { (0, profile.Bag), (1, profile.SafeBox), (3, profile.Stash), (11, profile.AttachmentStorage) }
                : new (uint Type, List<DItem?> List)[] { (0, profile.Bag), (1, profile.SafeBox), (3, profile.Stash) };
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

        /// <summary>Returns true when backpack + storage contain at least <paramref name="amount"/> of <paramref name="cfg"/>.</summary>
        public static bool HasItem(DarkovProfile profile, uint cfg, uint amount)
        {
            if (amount == 0) return true;
            long have = profile.Bag.Where(i => i is not null && i.Cfg == cfg).Sum(i => (long)i!.Count)
                      + profile.Stash.Where(i => i is not null && i.Cfg == cfg).Sum(i => (long)i!.Count);
            return have >= amount;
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
            profile.RecordGallery(cfg);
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
                    {
                        fresh.DurCur = fresh.DurMax = (uint)info.U(13);
                        if (cfg / 1000000u == 306u)
                            fresh.IsModDur = true;
                    }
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
            profile.RecordGallery(cfg);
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
                {
                    fresh.DurCur = fresh.DurMax = (uint)info.U(13);
                    if (cfg / 1000000u == 306u)
                        fresh.IsModDur = true;
                }
                profile.Stash[i] = fresh;
                left -= add;
                changed.Add(Slot(3, i, fresh));
            }

            return left == 0;
        }

        private static uint GiveBagOnly(DarkovProfile profile, uint cfg, uint amount, List<PbW> changed)
        {
            var info = RawTables.ById("EsItemData").GetValueOrDefault(cfg);
            uint stackLimit = (uint)Math.Max(1, info?.U(5) ?? 1);
            uint left = amount;
            for (int i = 0; i < profile.Bag.Count && left > 0; i++)
            {
                DItem? stack = profile.Bag[i];
                if (stack is null || stack.Cfg != cfg || stack.HasDur || stack.Count >= stackLimit) continue;
                uint add = Math.Min(left, stackLimit - stack.Count);
                stack.Count += add;
                left -= add;
                changed.Add(Slot(0, i, stack));
            }
            for (int i = 0; i < profile.Bag.Count && left > 0; i++)
            {
                if (profile.Bag[i] is not null) continue;
                uint add = Math.Min(left, stackLimit);
                var fresh = new DItem { Uid = profile.NewUid(), Cfg = cfg, Count = add };
                if (info is not null && info.U(13) > 0)
                {
                    fresh.DurCur = fresh.DurMax = (uint)info.U(13);
                    if (cfg / 1000000u == 306u)
                        fresh.IsModDur = true;
                }
                profile.Bag[i] = fresh;
                left -= add;
                changed.Add(Slot(0, i, fresh));
            }
            return amount - left;
        }


        private static (List<(ushort, byte[])>, bool) Refuse() => ([(ReportError, new PbW().V(1, 0).S(2, InvalidInput).ToArray())], false);
    }
}
