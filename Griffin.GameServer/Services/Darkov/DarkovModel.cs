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

        public bool HasDur => DurMax > 0;

        public DItem Clone() => (DItem)MemberwiseClone();

        public PbW Write()
        {
            var w = new PbW().V(1, Uid).V(2, Cfg).V(3, Count);
            if (HasDur)
            {
                if (IsModDur || Cfg / 1000000 == 306)
                    w.M(10, new PbW().V(1, DurCur).V(2, DurMax));
                else
                    w.M(11, new PbW().V(1, DurCur).V(2, DurMax).Packed(3, [0UL]));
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
            }

            return item;
        }
    }

    /// <summary>What the account has done on a stage: first entered, extractions, bosses beaten, exploration counters, and one-time collectibles/POIs.</summary>
    public sealed class DExplore
    {
        public long Since { get; set; }
        public uint Extractions { get; set; }
        public uint Bosses { get; set; }
        public uint Teleports { get; set; }
        public uint Puzzles { get; set; }
        public uint Strongholds { get; set; }
        public uint GreenBalls { get; set; }
        public uint Flags { get; set; }
        public List<uint> CollectedIobjs { get; set; } = [];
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

    /// <summary>One owned doll in Darkov mode: its weapon, weapon level, durability, loaded magazine and hero experience.</summary>
    public sealed class DHero
    {
        public uint HeroId { get; set; }
        public ulong WeaponUid { get; set; }
        public uint WeaponCfg { get; set; }
        public uint WeaponLevel { get; set; } = 1;
        public uint WeaponDurCur { get; set; } = 45000;
        public uint WeaponDurMax { get; set; } = 45000;
        public DItem? Magazine { get; set; }
        public List<DItem?> Attachments { get; set; } = [null, null, null, null];
        public uint AmmoCfg { get; set; }
        public uint Exp { get; set; }

        public DHero Clone() => new()
        {
            HeroId = HeroId, WeaponUid = WeaponUid, WeaponCfg = WeaponCfg, WeaponLevel = WeaponLevel,
            WeaponDurCur = WeaponDurCur, WeaponDurMax = WeaponDurMax,
            Magazine = Magazine?.Clone(),
            Attachments = Attachments.Select(a => a?.Clone()).ToList(),
            AmmoCfg = AmmoCfg, Exp = Exp,
        };

        public PbW WriteWeapon() => new PbW()
            .V(1, WeaponUid).V(2, WeaponCfg).V(3, 1)
            .M(12, new PbW().V(1, WeaponDurCur).V(2, WeaponDurMax).V(3, Math.Max(1u, WeaponLevel)).M(6, new PbW()).M(6, new PbW()));
    }

    /// <summary>
    /// What the account owns in the Darkov mode (the hub): the storage grid, the backpack with its equipment and quick slots, and the progress.
    /// Persisted per account (<c>darkov.profile</c>); <see cref="DarkovProfiles"/> builds a starter kit for a new account.
    /// </summary>
    public sealed class DarkovProfile
    {
        public const int StashSlots = 50;

        public uint Hero { get; set; } = 1009;
        public uint Level { get; set; } = 1;
        public uint Exp { get; set; }
        public ulong NextUid { get; set; } = 1877919000000000000;
        public List<DItem?> Stash { get; set; } = [];
        public List<DItem?> Bag { get; set; } = [];
        public List<DItem?> Equip { get; set; } = [null, null, null, null];
        public uint[] QuickSlots { get; set; } = new uint[6];
        public Dictionary<uint, uint> Ammo { get; set; } = [];
        public List<uint> UnlockedStages { get; set; } = [1000, 1001, 1002, 1101, 2001, 2002, 2003, 2004, 2005, 2006, 2007, 2008, 2009, 2010, 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018, 8101, 9002, 9963, 9964];
        /// <summary>Goods bought today in the store (EsGoods id -> times).</summary>
        public Dictionary<uint, uint> Bought { get; set; } = [];
        public long BoughtDay { get; set; }
        /// <summary>Exploration of each stage the account has entered.</summary>
        public Dictionary<uint, DExplore> Stages { get; set; } = [];
        public List<DCraft?> Crafts { get; set; } = [null, null, null];
        public Dictionary<uint, DQuest> Quests { get; set; } = [];
        public Dictionary<string, uint> Settings { get; set; } = [];
        public uint CurrentPoi { get; set; } = 10010001;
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
        /// <summary>Last defeat/death stage &amp; coordinates for corpse recovery marker (<c>26001.f12</c>).</summary>
        public uint LastDeathStage { get; set; }
        public long[]? LastDeathPos { get; set; }
        /// <summary>Day (days since 1970, changing at 05:00 UTC like the store) on which the free part of the quick supply was last given.</summary>
        public long QuickSupplyDay { get; set; }

        public ulong NewUid() => ++NextUid;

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
                // gun type (f3): 1=HG/pistol(3071001), 2=SMG/AR(3072001), 4=AR/SMG(3072001), 3=SG(3073001), 5=SR(3074001)
                uint gunType = (uint)gun.U(3);
                if (gunType == 1) return 3071001;
                if (gunType == 3) return 3073001;
                if (gunType == 5) return 3074001;
                if (gunType is 2 or 4) return 3072001;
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

        public void Normalize(int bagSlots = 20)
        {
            while (Stash.Count < StashSlots)
                Stash.Add(null);
            while (Bag.Count < bagSlots)
                Bag.Add(null);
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
            if (Formation.All(f => f == 0))
                Formation[0] = Heroes[0].HeroId;
            Hero = Formation.FirstOrDefault(f => f != 0, Heroes[0].HeroId);
            foreach (uint stage in new uint[] { 1000, 1001, 1002, 1101, 2001, 2002, 2003, 2004, 2005, 2006, 2007, 2008, 2009, 2010, 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2018, 9002, 9963, 9964 })
                if (!UnlockedStages.Contains(stage))
                    UnlockedStages.Add(stage);
        }
    }
}
