namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>The wire form of the account data of the mode (backpack, storage, hero) shared by the hub answers and the start of a room.</summary>
    public static class DarkovWire
    {
        public static PbW Grid(List<DItem?> items, int capacity, List<int>? lockedSlots = null)
        {
            var grid = new PbW().V(1, (ulong)Math.Max(capacity, items.Count));
            for (int i = 0; i < Math.Max(capacity, items.Count); i++)
            {
                DItem? item = i < items.Count ? items[i] : null;
                var slot = new PbW();
                if (item is not null)
                    slot.M(1, item.Write());
                if (lockedSlots is not null && lockedSlots.Contains(i))
                    slot.V(2, 1);
                grid.M(2, slot);
            }
            return grid;
        }

        public static PbW Backpack(DarkovProfile profile)
        {
            var bag = new PbW();
            bag.M(1, Grid(profile.Bag, profile.Bag.Count, profile.BagLockedSlots));
            bag.M(2, Grid(profile.SafeBox, Math.Max(1, profile.SafeBoxSlots)));
            bag.M(3, new PbW().Packed(2, profile.QuickSlots.Select(q => (ulong)q)));
            foreach (DItem? item in profile.Equip)
                bag.M(4, item is null ? new PbW() : item.Write());
            foreach ((uint cfg, uint count) in profile.Ammo.OrderByDescending(p => p.Key))
                bag.M(5, new PbW().V(1, cfg).V(2, count));
            return bag;
        }

        public static PbW Stash(DarkovProfile profile)
        {
            return new PbW()
                .M(1, Grid(profile.Stash, profile.Stash.Count, profile.StashLockedSlots))
                .M(3, Grid(profile.AttachmentStorage, DarkovProfile.AttachmentStorageSlots));
        }

        /// <summary>Lobby entry / post-settlement snapshot (<c>26001 SC_GetDarkovInfo</c> + <c>26111</c> daily quick-supply indicator).</summary>
        internal static List<(ushort, byte[])> LobbyPackets(DarkovProfile profile, ulong roomId = 0, uint roomStage = 0, IReadOnlyList<uint>? activeFormation = null, bool suspended = false) =>
        [
            (26001, Info(profile, roomId, roomStage, activeFormation, suspended)),
            DarkovHub.QuickSupplyClaimedPacket(profile.QuickSupplyDay == DarkovHub.CurrentQuickSupplyDay()),
        ];

        /// <summary><c>SC_GetDarkovInfo</c>: storage, backpack, heroes, progress and the stages the account may enter.</summary>
        public static byte[] Info(DarkovProfile profile, ulong roomId = 0, uint roomStage = 0, IReadOnlyList<uint>? activeFormation = null, bool suspended = false)
        {
            profile.Normalize();
            var roomStatus = new PbW();
            if (roomId != 0)
                roomStatus.V(1, roomId).V(2, roomStage);
            if (activeFormation is { Count: > 0 })
                roomStatus.Packed(3, activeFormation.Select(h => (ulong)h));
            // Official: 2 = exploration in progress, 3 = temporarily away (暂离), with the formation still present.
            roomStatus.V(4, suspended ? 3u : 2u);
            var w = new PbW().M(1, roomStatus).M(2, Stash(profile)).M(3, Backpack(profile));
            foreach (DHero hero in profile.Heroes)
            {
                var h = new PbW().V(1, hero.HeroId)
                    .M(2, hero.WriteWeapon());
                if (hero.Costume != 0)
                    h.V(5, hero.Costume);
                if (hero.WeaponSkin != 0)
                    h.V(6, hero.WeaponSkin);
                h.V(7, hero.WeaponUid);
                for (int ai = 0; ai < 4; ai++)
                {
                    DItem? att = ai < hero.Attachments.Count ? hero.Attachments[ai] : null;
                    h.M(8, att is null ? new PbW() : att.Write());
                }
                if (hero.Magazine is { Count: > 0 })
                    h.M(9, hero.Magazine.Write());
                if (hero.AmmoCfg != 0)
                    h.V(10, hero.AmmoCfg);
                if (hero.Exp != 0)
                    h.V(11, hero.Exp);
                h.V(12, 1);
                w.M(5, h);
            }
            var expMsg = new PbW().V(1, profile.Exp);
            if (profile.ClaimedLevelRewards.Count > 0)
                expMsg.Packed(2, profile.ClaimedLevelRewards.Select(id => (ulong)id));
            w.M(6, expMsg.V(3, Math.Max(1u, profile.WorldLevel)));
            w.V(7, 29460);
            w.M(8, new PbW().Packed(1, profile.Formation.Select(f => (ulong)f)).V(2, profile.KillEffect != 0 ? profile.KillEffect : 3230000u));
            foreach (uint stage in profile.UnlockedStages)
                w.M(10, new PbW().V(1, stage).M(2, new PbW().V(1, 1)));
            w.M(11, DarkovHub.Workbench(profile));
            if (DarkovCorpseDeploy.HasLostItems(profile, profile.LastDeathStage) && profile.LastDeathPos is { Length: >= 3 } dp)
            {
                var deathMsg = new PbW().V(1, profile.LastDeathStage)
                    .M(3, new PbW().S(4, dp[0]).S(5, dp[1]).S(6, dp[2]));
                w.M(12, deathMsg);
            }
            w.M(13, new PbW());
            // field 14 lists cleared stages (e.g. [9964] -> [1000, 9964] -> [1000, 9963, 9964]); the prologue flow reads it to advance from 1000 to 9963 and then to the hub
            var passed = new SortedSet<ulong> { 9964 };
            foreach ((uint stage, DExplore progress) in profile.Stages)
                if (progress.Extractions > 0 || (progress.Flags & 1) != 0)
                    passed.Add(stage);
            w.M(14, new PbW().Packed(1, passed));
            w.V(18, profile.CurrentPoi);
            w.M(19, new PbW().V(1, 1001003).V(2, 0));
            if (profile.SettingGroups.Count > 0 || profile.OptionLayouts.Count > 0)
                w.M(21, Settings(profile));
            return w.ToArray();
        }

        /// <summary>Builds <c>IBJKDEGHMNM</c> (<c>SC_DarkovGetSetting.f1</c>, <c>SC_DarkovSetSetting.f1</c>, <c>SC_GetDarkovInfo.f21</c>).</summary>
        public static PbW Settings(DarkovProfile profile)
        {
            var outer = new PbW();
            var platforms = new SortedSet<uint>(profile.SettingGroups.Keys);
            if (profile.OptionLayouts.Count > 0)
                platforms.Add(1u); // Mobile platform (EsSettingData platform = 1)
            foreach (uint platform in platforms)
            {
                var group = new PbW();
                if (profile.SettingGroups.TryGetValue(platform, out var values))
                {
                    foreach ((uint settingId, string b64) in values.OrderBy(p => p.Key))
                        group.M(1, new PbW().V(1, settingId).B(2, Convert.FromBase64String(b64 ?? "")));
                }
                if (platform == 1u && profile.OptionLayouts.Count > 0)
                {
                    foreach ((uint optionId, string b64) in profile.OptionLayouts.OrderBy(p => p.Key))
                        group.M(4, new PbW().V(1, optionId).B(2, Convert.FromBase64String(b64 ?? "")));
                }
                outer.M(1, new PbW().V(1, platform).M(2, group));
            }
            return outer;
        }
    }
}
