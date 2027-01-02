namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>An item stack of the Darkov mode: unique id, table id (<c>EsItem</c>), amount and, for weapons and armour, the durability (current, maximum).</summary>
    public sealed class DItem
    {
        public ulong Uid { get; set; }
        public uint Cfg { get; set; }
        public uint Count { get; set; } = 1;
        public uint DurCur { get; set; }
        public uint DurMax { get; set; }
        /// <summary>True for weapon attachments/mods whose durability uses field 10 instead of armor field 11.</summary>
        public bool IsModDur { get; set; }
        /// <summary>Armor/helmet embedded chip sockets (<c>f11.f3</c>, e.g. <c>3161088</c>/<c>3161006</c> from <c>EsEquipAttachmentData</c>).</summary>
        public List<uint> Sockets { get; set; } = [];

        public bool HasDur => DurMax > 0;

        public DItem Clone()
        {
            var copy = (DItem)MemberwiseClone();
            copy.Sockets = [.. Sockets];
            return copy;
        }

        public PbW Write()
        {
            var w = new PbW();
            if (Uid != 0)
                w.V(1, Uid);
            if (Cfg != 0)
                w.V(2, Cfg);
            if (Count != 0)
                w.V(3, Count);
            if (HasDur)
            {
                if (IsModDur || Cfg / 1000000 == 306)
                    w.M(10, new PbW().V(1, DurCur).V(2, DurMax));
                else
                    w.M(11, new PbW().V(1, DurCur).V(2, DurMax).Packed(3, Sockets.Count > 0 ? Sockets.Select(s => (ulong)s) : [0UL]));
            }
            return w;
        }

        public static DItem? Read(PbMsg? m)
        {
            if (m is null || !m.Has(2))
                return null;
            var item = new DItem { Uid = m.U(1), Cfg = (uint)m.U(2), Count = (uint)m.U(3) };
            if (m.Msg(10) is { } modDur)
            {
                item.IsModDur = true;
                item.DurCur = (uint)modDur.U(1);
                item.DurMax = (uint)modDur.U(2);
            }
            else if (m.Msg(11) is { } dur)
            {
                item.DurCur = (uint)dur.U(1);
                item.DurMax = (uint)dur.U(2);
                item.Sockets = dur.Nums(3).Select(s => (uint)s).ToList();
            }

            return item;
        }
    }

    /// <summary>What the account has done on a stage: first entered, extractions, exploration counters (EsExplorationEnumData 1..9), and permanent world states (repaired bridges, permanent doors, green balls).</summary>
    public sealed class DExplore
    {
        public long Since { get; set; }
        public uint Extractions { get; set; }
        /// <summary><c>EsExplorationEnumData</c> 1: 高级物资点 (密藏箱/配件箱/装备箱).</summary>
        public uint Supplies { get; set; }
        /// <summary><c>EsExplorationEnumData</c> 7: 头目 (Boss).</summary>
        public uint Bosses { get; set; }
        /// <summary><c>EsExplorationEnumData</c> 2: 迁移点.</summary>
        public uint Teleports { get; set; }
        /// <summary><c>EsExplorationEnumData</c> 3: 挑战 (限时射击等 template 1001).</summary>
        public uint Puzzles { get; set; }
        /// <summary><c>EsExplorationEnumData</c> 6: 谜题 (按顺序踩踏板等 template 1002).</summary>
        public uint Riddles { get; set; }
        /// <summary><c>EsExplorationEnumData</c> 4: 据点.</summary>
        public uint Strongholds { get; set; }
        /// <summary><c>EsExplorationEnumData</c> 5: 区域事务.</summary>
        public uint SideQuests { get; set; }
        /// <summary><c>EsExplorationEnumData</c> 9: 走失格琳球.</summary>
        public uint GreenBalls { get; set; }
        public uint Flags { get; set; }
        public List<uint> CollectedIobjs { get; set; } = [];
        /// <summary>Permanent cross-raid interactive object states on this stage (object cfg -> settled state, e.g. repaired bridges 209, unlocked permanent doors 298/308/315, green balls 614).</summary>
        public Dictionary<uint, uint> PersistentIobjStates { get; set; } = [];
        public List<ulong> CompletedPois { get; set; } = [];
    }

    /// <summary>One slot of the workbench: a recipe being crafted.</summary>
    public sealed class DCraft
    {
        public uint Recipe { get; set; }
        public uint Count { get; set; }
        public long FinishAt { get; set; }
        public Dictionary<uint, uint> Materials { get; set; } = [];
    }

    /// <summary>One owned doll in Darkov mode: its weapon, weapon level, star, skill, skin, costume, durability, loaded magazine and hero experience.</summary>
    public sealed class DHero
    {
        public uint HeroId { get; set; }
        public ulong WeaponUid { get; set; }
        public uint WeaponCfg { get; set; }
        public uint WeaponLevel { get; set; } = 1;
        public uint WeaponStar { get; set; }
        public uint SelectedSkill { get; set; }
        public uint WeaponSkin { get; set; }
        public uint Costume { get; set; }
        public uint WeaponDurCur { get; set; } = 45000;
        public uint WeaponDurMax { get; set; } = 45000;
        public DItem? Magazine { get; set; }
        public List<DItem?> Attachments { get; set; } = [null, null, null, null];
        /// <summary>Raw protobuf bytes (base64) of each weapon co-computing unit slot (<c>weapon.f12.f6</c>; empty string = empty slot).</summary>
        public List<string> WeaponAttachmentSlots { get; set; } = [];
        public uint AmmoCfg { get; set; }
        public uint Exp { get; set; }

        public DHero Clone() => new()
        {
            HeroId = HeroId, WeaponUid = WeaponUid, WeaponCfg = WeaponCfg, WeaponLevel = WeaponLevel,
            WeaponStar = WeaponStar, SelectedSkill = SelectedSkill, WeaponSkin = WeaponSkin, Costume = Costume,
            WeaponDurCur = WeaponDurCur, WeaponDurMax = WeaponDurMax,
            Magazine = Magazine?.Clone(),
            Attachments = Attachments.Select(a => a?.Clone()).ToList(),
            WeaponAttachmentSlots = [.. WeaponAttachmentSlots],
            AmmoCfg = AmmoCfg, Exp = Exp,
        };

        public PbW WriteWeapon()
        {
            var meta = new PbW().V(1, WeaponDurCur).V(2, WeaponDurMax).V(3, Math.Max(1u, WeaponLevel));
            if (WeaponStar > 0)
                meta.V(4, WeaponStar);
            int slotCount = Math.Max(DarkovTables.WeaponAttachmentSlotCount(WeaponCfg), WeaponAttachmentSlots.Count);
            for (int i = 0; i < slotCount; i++)
            {
                string raw = i < WeaponAttachmentSlots.Count ? WeaponAttachmentSlots[i] : string.Empty;
                if (!string.IsNullOrEmpty(raw))
                    meta.B(6, Convert.FromBase64String(raw));
                else
                    meta.M(6, new PbW());
            }
            if (SelectedSkill > 0)
                meta.V(7, SelectedSkill);
            return new PbW().V(1, WeaponUid).V(2, WeaponCfg).V(3, 1).M(12, meta);
        }
    }

    /// <summary>
    /// What the account owns in the Darkov mode (the hub): the storage grid, the backpack with its equipment and quick slots, and the progress.
    /// Persisted per account (<c>darkov.profile</c>); <see cref="DarkovProfiles"/> builds a starter kit for a new account.
    /// </summary>
    public sealed class DarkovProfile
    {
        public const int BaseStashSlots = 50;
        public const int BaseBagSlots = 20;
        public const int AttachmentStorageSlots = 200;

        public uint Hero { get; set; } = 1009;
        public uint Level { get; set; } = 1;
        public uint Exp { get; set; }
        public ulong NextUid { get; set; } = 1877919000000000000;
        public int StashSlots { get; set; } = BaseStashSlots;
        /// <summary>Permanent backpack slot bonuses from <c>33800001</c> (背包扩容模块).</summary>
        public int ExtraBagSlots { get; set; }
        public int SafeBoxSlots { get; set; } = 1;
        public List<DItem?> Stash { get; set; } = [];
        public List<DItem?> Bag { get; set; } = [];
        /// <summary>Safe-box / lock-bag (<c>PlayerLockBag = 1</c>): preserved on death in raid.</summary>
        public List<DItem?> SafeBox { get; set; } = [];
        /// <summary>Attachment storage (<c>PlayerAttachmentStorage = 11</c>, 200 slots in <c>26001.f2.f3</c>).</summary>
        public List<DItem?> AttachmentStorage { get; set; } = [];
        public List<DItem?> Equip { get; set; } = [null, null, null, null];
        public uint[] QuickSlots { get; set; } = new uint[6];
        public Dictionary<uint, uint> Ammo { get; set; } = [];
        /// <summary>Locked slot indices in backpack/stash (<c>CS_DarkovBagSetLock</c> 26044).</summary>
        public List<int> BagLockedSlots { get; set; } = [];
        public List<int> StashLockedSlots { get; set; } = [];
        /// <summary>Discovered item configuration ids for the item gallery (<c>26058/26059</c>).</summary>
        public List<uint> GalleryItems { get; set; } = [];
        public List<uint> UnlockedStages { get; set; } = [1000, 1001, 1002, 1101, 2001, 2002, 2003, 2004, 2005, 2006, 2007, 2008, 2009, 2010, 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018, 8101, 9002, 9963, 9964];
        /// <summary>Goods bought today in the store (EsGoods id -> times).</summary>
        public Dictionary<uint, uint> Bought { get; set; } = [];
        public long BoughtDay { get; set; }
        /// <summary>Exploration of each stage the account has entered.</summary>
        public Dictionary<uint, DExplore> Stages { get; set; } = [];
        /// <summary>Claimed stage exploration milestone rewards (<c>26056/26057</c>: stageId -> rewardIds).</summary>
        public Dictionary<uint, List<uint>> ClaimedExplorationRewards { get; set; } = [];
        /// <summary>Claimed training stage/chapter rewards (<c>26088/26089</c>).</summary>
        public List<uint> ClaimedTrainRewards { get; set; } = [];
        /// <summary>Weekly quest progress, active weekly quest tiers (1..3 -> questIds), reset timestamp &amp; claimed milestone points (<c>26074..26079</c>).</summary>
        public uint WeekQuestPoints { get; set; }
        public List<uint> ClaimedWeekPointRewards { get; set; } = [];
        public uint WeekQuestRefreshCount { get; set; }
        public long WeekQuestResetAt { get; set; }
        public Dictionary<uint, List<uint>> WeekQuestGroups { get; set; } = [];
        public List<DCraft?> Crafts { get; set; } = [null, null, null];
        /// <summary>Per-department craft queues (<c>depart 1..3 -> 0-based queue slots</c>, verified Mobile #17 L28495/L41693).</summary>
        public Dictionary<uint, List<DCraft?>> CraftQueues { get; set; } = [];
        public Dictionary<uint, DQuest> Quests { get; set; } = [];
        public Dictionary<string, uint> Settings { get; set; } = [];
        /// <summary>Darkov settings per platform (<c>CS_DarkovSetSetting</c> 26086: platform -> (settingId -> base64 raw value bytes)).</summary>
        public Dictionary<uint, Dictionary<uint, string>> SettingGroups { get; set; } = [];
        /// <summary>Mobile custom HUD/keybind layouts (<c>CS_DarkovSetSettingOptionLayouts</c> 26112: optionId (24=two-finger, 25=multi-finger) -> base64 raw layout map bytes).</summary>
        public Dictionary<uint, string> OptionLayouts { get; set; } = [];
        public uint CurrentPoi { get; set; } = 10010001;
        public uint WorldLevel { get; set; } = 1;
        public uint KillEffect { get; set; } = 3230000;
        public uint HeroHp { get; set; } = 45000;
        public List<DHero> Heroes { get; set; } = [];
        public uint[] Formation { get; set; } = [1009, 0, 0];
        /// <summary>Facility / tech department levels (<c>EsTechDepart</c> id -> level).</summary>
        public Dictionary<uint, uint> TechLevels { get; set; } = [];
        /// <summary>Enabled season talent nodes (nodeId -> level).</summary>
        public Dictionary<uint, uint> SeasonTalents { get; set; } = [];
        /// <summary>Enabled general talent node ids.</summary>
        public List<uint> GeneralTalents { get; set; } = [];
        /// <summary>Claimed Darkov account level-up rewards (<c>EsLevelData</c> ids via 26028/26029).</summary>
        public List<uint> ClaimedLevelRewards { get; set; } = [];
        /// <summary>Last defeat/death stage, dropped loot snapshot &amp; coordinates for corpse recovery (<c>26001.f12</c>).</summary>
        public uint LastDeathStage { get; set; }
        public long[]? LastDeathPos { get; set; }
        public List<DItem?> LastDeathLoot { get; set; } = [];
        /// <summary>Day key (<see cref="DarkovCorpseDeploy.DayKey"/>) of the last 遗失物回收 deploy and how many free deploys were spent that day.</summary>
        public long CorpseDeployDay { get; set; }
        public uint CorpseDeployUsed { get; set; }
        /// <summary>Day (days since 1970, changing at 05:00 UTC like the store) on which the free part of the quick supply was last given.</summary>
        public long QuickSupplyDay { get; set; }
        /// <summary>Season-long statistics tracked for <c>EsSeasonTaskData</c> (56 tasks in 荒途札记).</summary>
        public uint TotalExtractedValue { get; set; }
        public uint TotalContainersOpened { get; set; }
        public uint TotalRepairs { get; set; }
        public uint TotalCrafts { get; set; }
        public uint TotalMedicalCrafts { get; set; }
        public uint TotalStoreBuys { get; set; }
        public uint ModsLootedR2 { get; set; }
        public uint ModsLootedR3 { get; set; }
        public uint ModsLootedR4 { get; set; }
        public uint ModsLootedR5 { get; set; }
        public Dictionary<uint, uint> HeroDepthKills { get; set; } = [];
        public uint Depth5SheepLizardKills { get; set; }
        /// <summary>Unlocked Exclusive Weapons (e.g. 1056001 试作型·银铁血狐) and their unlocked stream skills (105651/105661).</summary>
        public List<uint> UnlockedExclusiveWeapons { get; set; } = [];
        public List<uint> UnlockedExclusiveSkills { get; set; } = [];

        /// <summary>Computes the current Darkov account level (<c>EsLevelData</c> Lv.1..50) from <see cref="Exp"/>.</summary>
        public uint AccountLevel()
        {
            uint lv = 1;
            foreach (PbMsg row in RawTables.Rows("EsLevelData").OrderBy(r => r.U(1)))
            {
                uint id = (uint)row.U(1);
                uint req = (uint)row.U(2);
                if (id >= 2 && Exp >= req)
                    lv = id;
            }
            return lv;
        }

        public ulong NewUid() => ++NextUid;

        public void RecordGallery(uint cfg)
        {
            if (cfg >= 3000000 && !GalleryItems.Contains(cfg))
                GalleryItems.Add(cfg);
        }

        public void SyncGalleryFromInventory()
        {
            foreach (DItem? it in Bag) if (it is not null) RecordGallery(it.Cfg);
            foreach (DItem? it in Stash) if (it is not null) RecordGallery(it.Cfg);
            foreach (DItem? it in SafeBox) if (it is not null) RecordGallery(it.Cfg);
            foreach (DItem? it in Equip) if (it is not null) RecordGallery(it.Cfg);
            foreach (DItem? it in AttachmentStorage) if (it is not null) RecordGallery(it.Cfg);
            foreach (DHero h in Heroes)
            {
                if (h.Magazine is not null) RecordGallery(h.Magazine.Cfg);
                foreach (DItem? att in h.Attachments) if (att is not null) RecordGallery(att.Cfg);
            }
            foreach (uint cfg in Ammo.Keys) RecordGallery(cfg);
        }

        /// <summary>Effective backpack capacity: base 20 + permanent <see cref="ExtraBagSlots"/> + equipped backpack (<c>EsEquipData.f6[9002]</c>) + season/general talent expansions.</summary>
        public int EffectiveBagSlots(int minBase = BaseBagSlots)
        {
            int slots = Math.Max(BaseBagSlots, minBase) + Math.Max(0, ExtraBagSlots);
            var equipTbl = RawTables.ById("EsEquipData");
            foreach (DItem? eq in Equip)
            {
                if (eq is null || !equipTbl.TryGetValue(eq.Cfg, out PbMsg? row)) continue;
                foreach (PbMsg bonus in row.Msgs(6))
                    if (bonus.U(1) == 9002)
                        slots += (int)bonus.U(2);
            }
            // SeasonTalentNodeData f6==3, "9002:N" (e.g. 2010501 合法扩容 +5/+10)
            if (SeasonTalents.Count > 0)
            {
                foreach (PbMsg row in RawTables.Rows("SeasonTalentNodeData"))
                {
                    if (row.U(6) != 3) continue;
                    uint nodeId = (uint)row.U(2);
                    uint lv = (uint)row.U(4);
                    if (!SeasonTalents.TryGetValue(nodeId, out uint activeLv) || activeLv != lv) continue;
                    foreach (string part in row.Str(7).Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] kv = part.Split(':');
                        if (kv.Length == 2 && uint.TryParse(kv[0], out uint k) && k == 9002 && int.TryParse(kv[1], out int v))
                            slots += v;
                    }
                }
            }
            // GeneralTalentData: 101005 大容量I (+10), 101021 大容量II (+10)
            if (GeneralTalents.Contains(101005u)) slots += 10;
            if (GeneralTalents.Contains(101021u)) slots += 10;
            return Math.Clamp(slots, BaseBagSlots, 80);
        }

        /// <summary>Effective stash capacity: base/unlocked <see cref="StashSlots"/> + Trade Station (<c>EsTechUpgradeData</c> attr 9001) + general talent expansions (+15 each).</summary>
        public int EffectiveStashSlots()
        {
            int slots = Math.Max(BaseStashSlots, StashSlots) + DarkovTables.TechStashBonus(this);
            foreach (uint tid in new uint[] { 101005, 101006, 101021, 101022 })
                if (GeneralTalents.Contains(tid))
                    slots += 15;
            return Math.Clamp(slots, BaseStashSlots, 350);
        }

        /// <summary>Effective workbench craft slots: base 3 + workshop upgrades (<c>EsTechUpgradeData</c> eff 9).</summary>
        public int EffectiveCraftSlots()
        {
            int techBonus = DarkovTables.TechCraftSlotBonus(this);
            return Math.Clamp(3 + techBonus, 3, 9);
        }

        /// <summary>Returns the normalized craft queue for crafting station <paramref name="depart"/> (1..3).</summary>
        public List<DCraft?> CraftQueue(uint depart)
        {
            if (depart is not (1 or 2 or 3))
                return [];
            int target = Math.Max(1, DarkovTables.TechCraftSlotsForDepart(this, depart));
            if (!CraftQueues.TryGetValue(depart, out List<DCraft?>? queue) || queue is null)
            {
                queue = [];
                CraftQueues[depart] = queue;
            }
            while (queue.Count < target)
                queue.Add(null);
            int legacyIdx = (int)depart - 1;
            if (queue[0] is null && legacyIdx < Crafts.Count && Crafts[legacyIdx] is not null)
                queue[0] = Crafts[legacyIdx];
            return queue;
        }

        /// <summary>Mirrors slot 0 of departments 1..3 back to legacy <see cref="Crafts"/> for save/test compatibility.</summary>
        public void SyncLegacyCrafts()
        {
            while (Crafts.Count < 3)
                Crafts.Add(null);
            for (uint d = 1; d <= 3; d++)
                Crafts[(int)d - 1] = CraftQueues.TryGetValue(d, out var q) && q.Count > 0 ? q[0] : null;
        }

        /// <summary>Default weapon and ammo configuration for a doll from <c>DarkovCharacterConfigData</c> / <c>DarkovGunConfigData</c>.</summary>
        public static (uint WeaponCfg, uint AmmoCfg, uint MagSize) DefaultGearForHero(uint heroId)
        {
            uint weaponCfg = 0;
            if (RawTables.ById("DarkovCharacterConfigData").TryGetValue(heroId, out PbMsg? ch) && ch.U(2) != 0)
                weaponCfg = (uint)ch.U(2);
            if (weaponCfg == 0)
                weaponCfg = heroId switch { 1017 => 1010170u, 1015 => 1010151u, 1034 => 1010340u, 1056 => 1010560u, _ => 1010090u };
            uint ammoCfg = DefaultAmmoForWeapon(weaponCfg);
            uint magSize = MagSizeForWeapon(weaponCfg);
            return (weaponCfg, ammoCfg, magSize);
        }

        public static uint DefaultAmmoForWeapon(uint weaponCfg)
        {
            if (RawTables.ById("DarkovGunConfigData").TryGetValue(weaponCfg, out PbMsg? gun))
            {
                // Verified DarkovGunConfigData f3: 1=HG(1009), 2=SMG(1056) -> 3071001 light; 3=SG(1034) -> 3073001; 4=AR(1017) -> 3072001; 5/6=SR(1015) -> 3074001.
                uint gunType = (uint)gun.U(3);
                if (gunType is 1 or 2) return 3071001;
                if (gunType == 3) return 3073001;
                if (gunType == 4) return 3072001;
                if (gunType is 5 or 6) return 3074001;
            }
            return (weaponCfg / 10 % 1000) switch { 17 => 3072001u, 15 => 3074001u, 34 => 3073001u, _ => 3071001u };
        }

        public static uint MagSizeForWeapon(uint weaponCfg)
        {
            if (RawTables.ById("DarkovGunConfigData").TryGetValue(weaponCfg, out PbMsg? gun) && gun.U(23) > 0)
                return (uint)gun.U(23);
            return 6;
        }

        public DHero EnsureHero(uint heroId, uint weaponCfg = 0, uint ammoCfg = 0)
        {
            DHero? existing = Heroes.FirstOrDefault(h => h.HeroId == heroId);
            if (existing is not null)
                return existing;
            var def = DefaultGearForHero(heroId);
            var created = new DHero
            {
                HeroId = heroId,
                WeaponUid = NewUid(),
                WeaponCfg = weaponCfg != 0 ? weaponCfg : def.WeaponCfg,
                WeaponLevel = 1,
                WeaponDurCur = 45000,
                WeaponDurMax = 45000,
                AmmoCfg = ammoCfg != 0 ? ammoCfg : def.AmmoCfg,
            };
            Heroes.Add(created);
            return created;
        }

        public void Normalize(int bagSlots = BaseBagSlots)
        {
            int targetStash = EffectiveStashSlots();
            while (Stash.Count < targetStash)
                Stash.Add(null);
            int targetBag = EffectiveBagSlots(bagSlots);
            while (Bag.Count < targetBag)
                Bag.Add(null);
            // Shrink trailing empty slots only when bag capacity shrinks (never discard items!)
            while (Bag.Count > targetBag && Bag[^1] is null)
                Bag.RemoveAt(Bag.Count - 1);
            int targetSafe = Math.Max(1, SafeBoxSlots);
            while (SafeBox.Count < targetSafe)
                SafeBox.Add(null);
            while (AttachmentStorage.Count < AttachmentStorageSlots)
                AttachmentStorage.Add(null);
            int targetCrafts = EffectiveCraftSlots();
            while (Crafts.Count < targetCrafts)
                Crafts.Add(null);
            for (uint d = 1; d <= 3; d++)
                CraftQueue(d);
            SyncLegacyCrafts();
            while (Equip.Count < 4)
                Equip.Add(null);
            if (QuickSlots.Length < 6)
            {
                var q = new uint[6];
                Array.Copy(QuickSlots, q, QuickSlots.Length);
                QuickSlots = q;
            }
            if (Formation.Length != 3)
                Formation = [Hero != 0 ? Hero : 1009u, 0, 0];
            if (Heroes.Count == 0)
            {
                DHero h = EnsureHero(Hero != 0 ? Hero : 1009u);
                h.WeaponDurCur = Math.Clamp(HeroHp, 1u, h.WeaponDurMax);
            }
            DarkovQuests.EnsureQuestRecruitedHeroes(this);
            foreach (DHero h in Heroes)
            {
                while (h.Attachments.Count < 4)
                    h.Attachments.Add(null);
                if (h.Magazine is { Uid: 0 })
                    h.Magazine.Uid = NewUid();
                for (int ai = 0; ai < h.Attachments.Count; ai++)
                {
                    if (h.Attachments[ai] is not { } att)
                        continue;
                    if (att.Uid == 0)
                        att.Uid = NewUid();
                    // Eject any weapon mod that does not match this slot or gun type back to Stash/Bag so corrupted slots self-heal.
                    if (!DarkovTables.IsWeaponModCompatible(h.WeaponCfg, ai, att.Cfg, out _, out _))
                    {
                        int dst = Stash.FindIndex(s => s is null);
                        if (dst >= 0)
                        {
                            Stash[dst] = att;
                            h.Attachments[ai] = null;
                        }
                        else
                        {
                            int bagDst = Bag.FindIndex(s => s is null);
                            if (bagDst >= 0)
                            {
                                Bag[bagDst] = att;
                                h.Attachments[ai] = null;
                            }
                        }
                    }
                }
            }
            // Migrate co-computing units (319xxxx 协算单元) sitting in Stash into AttachmentStorage (Container 11) first to free Stash slots.
            // Never move out of Bag here because Bag holds active mid-raid loot.
            for (int si = 0; si < Stash.Count; si++)
            {
                if (Stash[si] is not { } unit || !DarkovTables.IsCoComputeUnit(unit.Cfg))
                    continue;
                int dst = AttachmentStorage.FindIndex(s => s is null);
                if (dst >= 0)
                {
                    AttachmentStorage[dst] = unit;
                    Stash[si] = null;
                }
            }
            // Migrate weapon mods (306xxxxxx) erroneously placed in AttachmentStorage (Container 11 = 协算单元仓库) back to Stash/Bag.
            var esItemsTbl = RawTables.ById("EsItemData");
            for (int ai = 0; ai < AttachmentStorage.Count; ai++)
            {
                if (AttachmentStorage[ai] is not { } trapped || !DarkovTables.IsWeaponMod(trapped.Cfg))
                    continue;
                trapped.IsModDur = true;
                if (!trapped.HasDur && esItemsTbl.TryGetValue(trapped.Cfg, out PbMsg? esInfo) && esInfo.U(13) > 0)
                    trapped.DurCur = trapped.DurMax = (uint)esInfo.U(13);
                int dst = Stash.FindIndex(s => s is null);
                if (dst >= 0)
                {
                    Stash[dst] = trapped;
                    AttachmentStorage[ai] = null;
                }
                else
                {
                    int bagDst = Bag.FindIndex(s => s is null);
                    if (bagDst >= 0)
                    {
                        Bag[bagDst] = trapped;
                        AttachmentStorage[ai] = null;
                    }
                }
            }
            // Wallet currencies/vouchers (304xxxx: 空白密钥, 制造加急凭证, 新克朗, etc.) belong in the Ammo wallet, never in physical bag/stash slots.
            foreach (List<DItem?> grid in new[] { Bag, SafeBox, Stash })
            {
                for (int gi = 0; gi < grid.Count; gi++)
                {
                    if (grid[gi] is { } curItem && curItem.Cfg / 10000u == 304u)
                    {
                        ulong sum = (ulong)Ammo.GetValueOrDefault(curItem.Cfg) + curItem.Count;
                        Ammo[curItem.Cfg] = (uint)Math.Min(sum, uint.MaxValue);
                        grid[gi] = null;
                    }
                }
            }
            foreach (DItem? item in Bag.Concat(SafeBox).Concat(Stash).Concat(AttachmentStorage).Concat(Equip))
                if (item is { Uid: 0 })
                    item.Uid = NewUid();
            if (Formation.All(f => f == 0))
                Formation[0] = Heroes[0].HeroId;
            Hero = Formation.FirstOrDefault(f => f != 0, Heroes[0].HeroId);
            if (WorldLevel == 0) WorldLevel = 1;
            if (KillEffect == 0) KillEffect = 3230000;
            foreach (uint stage in new uint[] { 1000, 1001, 1002, 1101, 2001, 2002, 2003, 2004, 2005, 2006, 2007, 2008, 2009, 2010, 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018, 9002, 9963, 9964 })
                if (!UnlockedStages.Contains(stage))
                    UnlockedStages.Add(stage);
        }
    }
}
