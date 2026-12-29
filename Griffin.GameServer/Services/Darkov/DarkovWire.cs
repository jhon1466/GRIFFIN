namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>The wire form of the account data of the mode (backpack, storage, hero) shared by the hub answers and the start of a room.</summary>
    public static class DarkovWire
    {
        public static PbW Backpack(DarkovProfile profile)
        {
            var bag = new PbW();
            var slots = new PbW().V(1, (ulong)profile.Bag.Count);
            foreach (DItem? item in profile.Bag)
                slots.M(2, item is null ? new PbW() : new PbW().M(1, item.Write()));
            bag.M(1, slots);
            bag.M(2, new PbW().V(1, 1).M(2, new PbW()));
            bag.M(3, new PbW().Packed(2, profile.QuickSlots.Select(q => (ulong)q)));
            foreach (DItem? item in profile.Equip)
                bag.M(4, item is null ? new PbW() : item.Write());
            foreach ((uint cfg, uint count) in profile.Ammo.OrderByDescending(p => p.Key))
                bag.M(5, new PbW().V(1, cfg).V(2, count));
            return bag;
        }

        public static PbW Stash(DarkovProfile profile)
        {
            var grid = new PbW().V(1, (ulong)profile.Stash.Count);
            foreach (DItem? item in profile.Stash)
                grid.M(2, item is null ? new PbW() : new PbW().M(1, item.Write()));
            var recycle = new PbW().V(1, 200);
            for (int i = 0; i < 200; i++)
                recycle.M(2, new PbW());
            return new PbW().M(1, grid).M(3, recycle);
        }

        internal static List<(ushort, byte[])> LobbyPackets(DarkovProfile profile, ulong finishedRoomId = 0, uint finishedStage = 0)
        {
            List<(ushort, byte[])> packets = [(26001, Info(profile, finishedRoomId, finishedStage))];
            // Restore the claim indicator after the client rebuilds the lobby from SC_GetDarkovInfo.
            if (profile.QuickSupplyDay == DarkovHub.CurrentQuickSupplyDay())
                packets.Add(DarkovHub.QuickSupplyClaimedPacket());
            return packets;
        }

        /// <summary><c>SC_GetDarkovInfo</c>: storage, backpack, heroes, progress and the stages the account may enter.</summary>
        private static byte[] Info(DarkovProfile profile, ulong finishedRoomId, uint finishedStage)
        {
            profile.Normalize();
            var roomStatus = new PbW();
            if (finishedRoomId != 0)
                roomStatus.V(1, finishedRoomId).V(2, finishedStage);
            roomStatus.V(4, 2);
            var w = new PbW().M(1, roomStatus).M(2, Stash(profile)).M(3, Backpack(profile));
            foreach (DHero hero in profile.Heroes)
            {
                var h = new PbW().V(1, hero.HeroId)
                    .M(2, hero.WriteWeapon())
                    .V(7, hero.WeaponUid);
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
            w.M(6, expMsg.V(3, 1));
            w.V(7, 29460);
            w.M(8, new PbW().Packed(1, profile.Formation.Select(f => (ulong)f)).V(2, 3230000));
            foreach (uint stage in profile.UnlockedStages)
                w.M(10, new PbW().V(1, stage).M(2, new PbW().V(1, 1)));
            w.M(11, DarkovHub.Workbench(profile));
            if (profile.LastDeathStage != 0 && profile.LastDeathPos is { Length: >= 3 } dp)
                w.M(12, new PbW().V(1, profile.LastDeathStage).M(3, new PbW().S(4, dp[0]).S(5, dp[1]).S(6, dp[2])));
            w.M(13, new PbW());
            // field 14 lists cleared stages (e.g. [9964] -> [1000, 9964] -> [1000, 9963, 9964]); the prologue flow reads it to advance from 1000 to 9963 and then to the hub
            var passed = new SortedSet<ulong> { 9964 };
            foreach ((uint stage, DExplore progress) in profile.Stages)
                if (progress.Extractions > 0 || (progress.Flags & 1) != 0)
                    passed.Add(stage);
            w.M(14, new PbW().Packed(1, passed));
            w.V(18, profile.CurrentPoi);
            w.M(19, new PbW().V(1, 1001003).V(2, 0));
            return w.ToArray();
        }
    }
}
