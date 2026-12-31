namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>Darkov hub squad formation, weapon level/star/skill upgrades, and hero cosmetics.</summary>
    public static partial class DarkovHub
    {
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
                if (!HasItem(profile, cfg, cnt))
                    return Refuse();
            foreach ((uint cfg, uint cnt) in needed)
                Take(profile, cfg, cnt, changed);
            hero.WeaponLevel = targetLevel;
            var packets = new List<(ushort, byte[])> { (WeaponLevelUpReply, new PbW().V(1, heroId).M(2, hero.WriteWeapon()).ToArray()) };
            if (changed.Count > 0)
                packets.Add((ItemUpdate, Update(changed)));
            return (packets, true);
        }

        private static (List<(ushort, byte[])>, bool) SetHeroWeapon(PbMsg request, DarkovProfile profile)
        {
            uint heroId = (uint)request.U(1);
            ulong weaponArg = request.U(2);
            byte[] echo = PbW.EchoWrap(request);
            if (heroId == 0) return ([(GunSetWeaponReply, echo)], false);
            DHero hero = profile.EnsureHero(heroId);
            if (weaponArg != 0)
            {
                DItem? found = profile.Stash.Concat(profile.Bag).FirstOrDefault(i => i is not null && (i.Uid == weaponArg || i.Cfg == weaponArg));
                if (found is not null)
                {
                    hero.WeaponUid = found.Uid;
                    hero.WeaponCfg = found.Cfg;
                    hero.AmmoCfg = DarkovProfile.DefaultAmmoForWeapon(found.Cfg);
                    if (RawTables.ById("EsItemData").TryGetValue(found.Cfg, out PbMsg? wRow) && wRow.U(13) > 0)
                    {
                        hero.WeaponDurMax = (uint)wRow.U(13);
                        hero.WeaponDurCur = Math.Min(hero.WeaponDurCur > 0 ? hero.WeaponDurCur : hero.WeaponDurMax, hero.WeaponDurMax);
                    }
                }
                else if (weaponArg < 10_000_000 && RawTables.ById("EsItemData").TryGetValue((uint)weaponArg, out PbMsg? cfgRow))
                {
                    hero.WeaponCfg = (uint)weaponArg;
                    hero.AmmoCfg = DarkovProfile.DefaultAmmoForWeapon(hero.WeaponCfg);
                    if (cfgRow.U(13) > 0)
                    {
                        hero.WeaponDurMax = (uint)cfgRow.U(13);
                        hero.WeaponDurCur = hero.WeaponDurMax;
                    }
                }
                else
                {
                    hero.WeaponUid = weaponArg;
                }
            }
            var packets = new List<(ushort, byte[])> { (GunSetWeaponReply, echo) };
            foreach (uint qid in DarkovQuests.SyncLobbyProgress(profile))
                packets.Add((DarkovQuests.UpdateReply, new PbW().M(1, DarkovQuests.Write(qid, profile.Quests[qid])).ToArray()));
            return (packets, true);
        }

        private static (List<(ushort, byte[])>, bool) SetHeroCostume(PbMsg request, DarkovProfile profile)
        {
            uint heroId = (uint)request.U(1), costume = (uint)request.U(2);
            byte[] echo = PbW.EchoWrap(request);
            if (heroId == 0) return ([(GunSetCostumeReply, echo)], false);
            profile.EnsureHero(heroId).Costume = costume;
            return ([(GunSetCostumeReply, echo)], true);
        }

        private static (List<(ushort, byte[])>, bool) SetHeroWeaponSkin(PbMsg request, DarkovProfile profile)
        {
            uint heroId = (uint)request.U(1), skin = (uint)request.U(2);
            byte[] echo = PbW.EchoWrap(request);
            if (heroId == 0) return ([(GunSetWeaponSkinReply, echo)], false);
            profile.EnsureHero(heroId).WeaponSkin = skin;
            return ([(GunSetWeaponSkinReply, echo)], true);
        }

        private static (List<(ushort, byte[])>, bool) SetKillEffect(PbMsg request, DarkovProfile profile)
        {
            uint eff = (uint)request.U(1);
            if (eff != 0) profile.KillEffect = eff;
            return ([(GunSetKillEffectReply, PbW.EchoWrap(request))], eff != 0);
        }

        private static (List<(ushort, byte[])>, bool) UpgradeWeaponStar(PbMsg request, DarkovProfile profile)
        {
            uint heroId = (uint)request.U(1), weaponCfg = (uint)request.U(2);
            DHero hero = profile.EnsureHero(heroId, weaponCfg);
            var starTbl = RawTables.ById("EsWeaponStarData");
            uint nextCfg = hero.WeaponCfg;
            if (starTbl.TryGetValue(hero.WeaponCfg, out PbMsg? curRow) && curRow.U(8) != 0)
                nextCfg = (uint)curRow.U(8);
            var changed = new List<PbW>();
            if (nextCfg != hero.WeaponCfg && starTbl.TryGetValue(nextCfg, out PbMsg? nextRow))
            {
                // Deduct materials in f4 ({1: [cfgs], 2: [counts]}) atomically if present
                if (nextRow.Msg(4) is { } costMsg)
                {
                    var cfgs = costMsg.Nums(1);
                    var cnts = costMsg.Nums(2);
                    var needed = new Dictionary<uint, uint>();
                    for (int i = 0; i < cfgs.Count; i++)
                    {
                        uint cfg = (uint)cfgs[i], cnt = i < cnts.Count ? (uint)cnts[i] : 1u;
                        if (cfg != 0 && cnt != 0)
                            needed[cfg] = needed.GetValueOrDefault(cfg) + cnt;
                    }
                    foreach ((uint cfg, uint cnt) in needed)
                        if (!HasItem(profile, cfg, cnt))
                            return Refuse();
                    foreach ((uint cfg, uint cnt) in needed)
                        Take(profile, cfg, cnt, changed);
                }
                hero.WeaponCfg = nextCfg;
                hero.WeaponStar = nextRow.U(2) > 0 ? (uint)nextRow.U(2) : hero.WeaponStar + 1;
                // Verified in Capture #11 seq=22546 (26024 -> 26025): breakthrough updates DurMax from EsItemData (e.g. 45000 -> 48000),
                // resets WeaponLevel to 1 for the new star tier, and preserves current durability WeaponDurCur.
                if (RawTables.ById("EsItemData").TryGetValue(nextCfg, out PbMsg? nextItem) && nextItem.U(13) > 0)
                    hero.WeaponDurMax = (uint)nextItem.U(13);
                hero.WeaponDurCur = Math.Min(hero.WeaponDurCur, hero.WeaponDurMax);
                hero.WeaponLevel = 1;
            }
            var packets = new List<(ushort, byte[])> { (WeaponUpgradeReply, new PbW().V(1, heroId).M(2, hero.WriteWeapon()).ToArray()) };
            if (changed.Count > 0)
                packets.Add((ItemUpdate, Update(changed)));
            foreach (uint qid in DarkovQuests.SyncLobbyProgress(profile))
                packets.Add((DarkovQuests.UpdateReply, new PbW().M(1, DarkovQuests.Write(qid, profile.Quests[qid])).ToArray()));
            return (packets, true);
        }

        private static (List<(ushort, byte[])>, bool) SelectWeaponSkill(PbMsg request, DarkovProfile profile)
        {
            uint heroId = (uint)request.U(1), skillId = (uint)request.U(3);
            DHero hero = profile.EnsureHero(heroId, (uint)request.U(2));
            hero.SelectedSkill = skillId;
            return ([(WeaponSelectSkillReply, new PbW().V(1, heroId).M(2, hero.WriteWeapon()).ToArray())], true);
        }

    }
}
