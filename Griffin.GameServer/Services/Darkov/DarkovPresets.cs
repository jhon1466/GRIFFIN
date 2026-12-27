namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>The preset characters of the tutorial stages (<c>DarkovPresetCharacter</c>): what the hero carries when the room does not use the account's loadout.</summary>
    public static class DarkovPresets
    {
        /// <summary>Maps tutorial and training stages to their <c>DarkovPresetCharacterData</c> id, or 0 for account-loadout stages.</summary>
        public static uint PresetForStage(uint stage) => stage switch
        {
            1000 => 1009001u,
            9963 => 1009002u,
            9964 => 1009003u,
            2001 => 2001001u,
            2002 => 2001001u,
            2003 => 2001001u,
            2004 => 2001003u,
            2005 => 2001001u,
            2006 => 2001001u,
            2007 => 2001001u,
            2008 => 2001002u,
            2009 => 2001002u,
            2010 => 2001001u,
            2011 => 2001001u,
            2012 => 2001009u,
            2013 => 2001010u,
            2014 => 2001013u,
            2015 => 2001014u,
            2016 => 2001012u,
            2017 => 2001006u,
            2018 => 2001008u,
            _ => 0u,
        };

        public static DarkovProfile Create(uint preset)
        {
            var profile = new DarkovProfile { Bag = [], Equip = [null, null, null, null], Ammo = [], QuickSlots = new uint[6], Heroes = [] };
            if (!RawTables.ById("DarkovPresetCharacterData").TryGetValue(preset, out PbMsg? row))
            {
                profile.Normalize(preset == 1009002 ? 28 : 20);
                return profile;
            }

            uint heroId = row.U(2) != 0 ? (uint)row.U(2) : 1009u;
            uint weaponCfg = row.U(5) != 0 ? (uint)row.U(5) : DarkovProfile.DefaultGearForHero(heroId).WeaponCfg;
            uint weaponLevel = row.U(6) != 0 ? (uint)row.U(6) : 1u;
            uint ammo = (uint)row.U(17);
            uint ammoCfg = ammo != 0 ? ammo : DarkovProfile.DefaultAmmoForWeapon(weaponCfg);
            profile.Hero = heroId;
            profile.Formation = [heroId, 0, 0];
            var hero = profile.EnsureHero(heroId, weaponCfg, ammoCfg);
            hero.WeaponLevel = weaponLevel;
            if (weaponCfg == 1010171)
                hero.WeaponDurCur = hero.WeaponDurMax = 48000;
            profile.Normalize(preset == 1009002 ? 28 : (preset is >= 2001000 and < 2002000 ? 23 : 20));

            var items = RawTables.ById("EsItemData");
            DItem Make(uint cfg, uint count)
            {
                var item = new DItem { Uid = profile.NewUid(), Cfg = cfg, Count = count };
                if (items.TryGetValue(cfg, out PbMsg? info) && info.U(13) > 0)
                    item.DurCur = item.DurMax = (uint)info.U(13);
                return item;
            }

            // equipment: helmet (9), armour (10) and backpack (11) of the preset
            uint[] gear = [(uint)row.U(9), (uint)row.U(10), (uint)row.U(11)];
            for (int i = 0; i < gear.Length; i++)
                if (gear[i] != 0)
                    profile.Equip[i] = Make(gear[i], 1);
            if (ammo != 0)
            {
                uint stack = (uint)Math.Max(30, items.GetValueOrDefault(ammo)?.U(5) ?? 60);
                profile.Bag[0] = Make(ammo, stack);
                profile.Bag[1] = Make(ammo, stack);
                if (preset == 1009002)
                {
                    profile.Bag[2] = Make(ammo, stack);
                    profile.Bag[3] = Make(3130201, 5);
                }
            }

            return profile;
        }
    }
}
