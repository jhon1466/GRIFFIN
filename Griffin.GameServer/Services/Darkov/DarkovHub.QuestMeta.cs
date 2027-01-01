namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>Darkov hub level rewards, stage exploration, gallery, weekly quests, batch quest finish, training rewards, and world level.</summary>
    public static partial class DarkovHub
    {
        // ---- account level-up rewards (26028 / 26029) -----------------------------------------------------------------------------------------------

        private static (List<(ushort, byte[])>, bool) ClaimLevelRewards(PbMsg request, DarkovProfile profile, Action<uint, uint>? grantMain)
        {
            var levelIds = request.Nums(1);
            var levelTbl = RawTables.ById("EsLevelData");
            var changedSlots = new List<PbW>();
            var changedMoney = new HashSet<uint>();
            var drops = new List<(uint ItemId, uint Count)>();
            bool changed = false;

            foreach (ulong rawLv in levelIds)
            {
                uint lv = (uint)rawLv;
                if (lv == 0 || profile.ClaimedLevelRewards.Contains(lv))
                    continue;
                profile.ClaimedLevelRewards.Add(lv);
                changed = true;
                if (!levelTbl.TryGetValue(lv, out PbMsg? row))
                    continue;
                foreach (PbMsg rew in row.Msgs(3))
                {
                    uint cfg = (uint)rew.U(1), cnt = (uint)rew.U(2);
                    GrantRewardItem(profile, cfg, cnt, changedSlots, changedMoney, grantMain, drops);
                }
            }

            profile.ClaimedLevelRewards.Sort();
            var reply = new PbW().Packed(1, profile.ClaimedLevelRewards.Select(x => (ulong)x));
            var packets = new List<(ushort, byte[])>();
            // Verified in Capture #11 (seq=420/15578/22550): SC_DropCollect (11216, source=505 DarkovLevelReward) precedes 26029 + 10377 (+ 11202).
            if (drops.Count > 0)
                packets.Add(DropCollectPacket(drops, 505));
            packets.Add((26029, reply.ToArray()));
            if (changedSlots.Count > 0 || changedMoney.Count > 0)
                packets.Add((ItemUpdate, Update(changedSlots, profile, changedMoney)));
            return (packets, changed);
        }

        // ---- exploration -----------------------------------------------------------------------------------------------------------------------------

        public static byte[] ExplorationList(DarkovProfile profile)
        {
            var w = new PbW();
            foreach ((uint stage, DExplore progress) in profile.Stages.OrderBy(p => p.Key))
            {
                var entry = new PbW().V(1, stage);
                if (progress.Supplies > 0)
                    entry.M(2, new PbW().V(1, 1).V(2, progress.Supplies));
                if (progress.Teleports > 0)
                    entry.M(2, new PbW().V(1, 2).V(2, progress.Teleports));
                if (progress.Puzzles > 0)
                    entry.M(2, new PbW().V(1, 3).V(2, progress.Puzzles));
                if (progress.Strongholds > 0)
                    entry.M(2, new PbW().V(1, 4).V(2, progress.Strongholds));
                if (progress.SideQuests > 0)
                    entry.M(2, new PbW().V(1, 5).V(2, progress.SideQuests));
                if (progress.Riddles > 0)
                    entry.M(2, new PbW().V(1, 6).V(2, progress.Riddles));
                if (progress.Bosses > 0)
                    entry.M(2, new PbW().V(1, 7).V(2, progress.Bosses));
                if (progress.Extractions > 0)
                    entry.M(2, new PbW().V(1, 8).V(2, progress.Extractions));
                if (progress.GreenBalls > 0)
                    entry.M(2, new PbW().V(1, 9).V(2, progress.GreenBalls));
                uint total = progress.Supplies + progress.Bosses + progress.Teleports + progress.Puzzles + progress.Riddles + progress.Strongholds + progress.SideQuests + progress.Extractions + progress.GreenBalls;
                uint score = Math.Max(total, progress.Flags);
                if (score != 0)
                    entry.V(3, score);
                if (profile.ClaimedExplorationRewards.TryGetValue(stage, out var claimed) && claimed.Count > 0)
                    entry.Packed(4, claimed.Select(id => (ulong)id));
                entry.V(5, (ulong)progress.Since);
                w.M(1, entry);
            }

            return w.ToArray();
        }

        private static (List<(ushort, byte[])>, bool) ClaimExplorationRewards(PbMsg request, DarkovProfile profile, Action<uint, uint>? grantMain)
        {
            uint stageId = (uint)request.U(1);
            var reqIds = request.Nums(2).Select(n => (uint)n).ToList();
            var tbl = RawTables.ById("EsExplorationRewardData");
            if (!profile.ClaimedExplorationRewards.TryGetValue(stageId, out var claimed))
                profile.ClaimedExplorationRewards[stageId] = claimed = [];
            var changedSlots = new List<PbW>();
            var changedMoney = new HashSet<uint>();
            var drops = new List<(uint ItemId, uint Count)>();
            var newlyClaimed = new List<uint>();

            foreach (uint rid in reqIds)
            {
                if (rid == 0 || claimed.Contains(rid)) continue;
                claimed.Add(rid);
                newlyClaimed.Add(rid);
                if (!tbl.TryGetValue(rid, out PbMsg? row)) continue;
                foreach (PbMsg rew in row.Msgs(4))
                {
                    uint cfg = (uint)rew.U(1), cnt = (uint)rew.U(2);
                    GrantRewardItem(profile, cfg, cnt, changedSlots, changedMoney, grantMain, drops);
                }
            }

            var reply = new PbW().V(1, stageId);
            if (newlyClaimed.Count > 0)
                reply.Packed(2, newlyClaimed.Select(x => (ulong)x));
            var packets = new List<(ushort, byte[])>();
            if (drops.Count > 0)
                packets.Add(DropCollectPacket(drops));
            packets.Add((ExplorationRewardReply, reply.ToArray()));
            if (changedSlots.Count > 0 || changedMoney.Count > 0)
                packets.Add((ItemUpdate, Update(changedSlots, profile, changedMoney)));
            return (packets, newlyClaimed.Count > 0);
        }

        private static (List<(ushort, byte[])>, bool) GalleryInfo(DarkovProfile profile)
        {
            int before = profile.GalleryItems.Count;
            profile.SyncGalleryFromInventory();
            var w = new PbW();
            if (profile.GalleryItems.Count > 0)
                w.Packed(1, profile.GalleryItems.OrderBy(x => x).Select(x => (ulong)x));
            return ([(GetGalleryReply, w.ToArray())], profile.GalleryItems.Count != before);
        }

        private static readonly (uint Tier, int Count)[] WeeklyTierQuotas = [(1, 5), (2, 2), (3, 1)];

        private static bool EnsureWeeklyQuests(DarkovProfile profile)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            int daysUntilMon = ((int)DayOfWeek.Monday - (int)DateTimeOffset.UtcNow.DayOfWeek + 7) % 7;
            if (daysUntilMon == 0) daysUntilMon = 7;
            long nextReset = new DateTimeOffset(DateTimeOffset.UtcNow.Date.AddDays(daysUntilMon), TimeSpan.Zero).ToUnixTimeSeconds();
            bool needRoll = profile.WeekQuestResetAt <= now || profile.WeekQuestGroups.Count == 0
                || WeeklyTierQuotas.Any(t => !profile.WeekQuestGroups.TryGetValue(t.Tier, out var l) || l.Count == 0);
            if (!needRoll)
                return false;

            if (profile.WeekQuestResetAt <= now && profile.WeekQuestResetAt != 0)
            {
                profile.WeekQuestPoints = 0;
                profile.ClaimedWeekPointRewards.Clear();
                profile.WeekQuestRefreshCount = 0;
            }
            // A new board starts at zero, even when it draws the very same ID.
            // Leave finished, unclaimed rewards accessible until explicitly collected.
            var pendingRewards = new HashSet<uint>();
            foreach ((uint id, DQuest q) in profile.Quests.Where(kv => DarkovQuestRules.Weekly(kv.Key)).ToList())
            {
                if (!q.Claimed && q.Steps.Count > 0 && q.Steps.All(kv => DarkovQuests.IsStepDone(kv.Key, kv.Value)))
                    pendingRewards.Add(id);
                else
                    profile.Quests.Remove(id);
            }
            profile.WeekQuestResetAt = nextReset;
            var pool = DarkovTables.WeeklyQuestPool;
            foreach ((uint tier, int quota) in WeeklyTierQuotas)
            {
                if (!pool.TryGetValue(tier, out var candidates) || candidates.Count == 0)
                {
                    profile.WeekQuestGroups[tier] = [];
                    continue;
                }
                var picked = candidates.Where(id => !pendingRewards.Contains(id)).OrderBy(_ => Random.Shared.Next()).Take(quota).ToList();
                profile.WeekQuestGroups[tier] = picked;
                foreach (uint qid in picked)
                    DarkovQuests.EnsureAccepted(profile, qid);
            }
            return true;
        }

        /// <summary>
        /// Highest claimed weekly point milestone (<c>EsSeasonWeeklyRewardGroupData.f3</c>: 90/180/270/360/450).
        /// Client <c>DDLBIICAJGN</c> (<c>26075 f1.f3</c>) and <c>CIHOOJLGPKL</c> (<c>26079 f1</c>) both decode a scalar <c>uint32</c>
        /// and compare <c>claimedPoint >= chest.point</c> (<c>EDOILPNKKHO.DEPMEALKONA</c> / <c>OMBLFFDGCEA</c>).
        /// </summary>
        private static uint ClaimedWeekPointThreshold(DarkovProfile profile)
        {
            if (profile.ClaimedWeekPointRewards.Count == 0)
                return 0;
            var tbl = RawTables.ById("EsSeasonWeeklyRewardGroupData");
            uint maxPoint = 0;
            foreach (uint entry in profile.ClaimedWeekPointRewards)
            {
                if (tbl.TryGetValue(entry, out PbMsg? row))
                    maxPoint = Math.Max(maxPoint, (uint)row.U(3));
                else
                    maxPoint = Math.Max(maxPoint, entry);
            }
            return maxPoint;
        }

        public static byte[] WeekQuestPayload(DarkovProfile profile)
        {
            EnsureWeeklyQuests(profile);
            var inner = new PbW();
            for (uint grp = 1; grp <= 3; grp++)
            {
                var qBox = new PbW();
                if (profile.WeekQuestGroups.TryGetValue(grp, out var ids) && ids.Count > 0)
                    qBox.Packed(1, ids.Select(id => (ulong)id));
                inner.M(1, new PbW().V(1, grp).M(2, qBox));
            }
            if (profile.WeekQuestPoints > 0)
                inner.V(2, profile.WeekQuestPoints);
            uint claimedPoint = ClaimedWeekPointThreshold(profile);
            if (claimedPoint > 0)
                inner.V(3, claimedPoint);
            // Verified in Capture #11 seq=15548/15555: SC 26075 f1.f4 is the active WorldLevel (1 at Depth 1 -> 2 at Depth 2)
            inner.V(4, Math.Max(1u, profile.WorldLevel)).V(5, (ulong)profile.WeekQuestResetAt);
            return new PbW().M(1, inner).ToArray();
        }

        private static (List<(ushort, byte[])>, bool) HandleRefreshWeekQuest(PbMsg request, DarkovProfile profile)
        {
            EnsureWeeklyQuests(profile);
            // Client CS_DarkovRefreshWeekQuest (26076, OHKDLPMFFGJ): f1 = oldQid (uint32).
            // Keep legacy {f1=tier, f2=oldQid} compatibility if f2 is present.
            uint oldQid = request.U(2) != 0 ? (uint)request.U(2) : (uint)request.U(1);
            uint tier = request.U(2) != 0 ? (uint)request.U(1) : 0;
            if (tier == 0 && oldQid != 0)
            {
                foreach ((uint grp, var list) in profile.WeekQuestGroups)
                    if (list.Contains(oldQid)) { tier = grp; break; }
            }
            if (tier == 0 && oldQid != 0 && RawTables.ById("EsQuestMainData").TryGetValue(oldQid, out PbMsg? oldRow))
                tier = (uint)oldRow.U(17);

            uint newQid = oldQid;
            if (tier is >= 1 and <= 3 && DarkovTables.WeeklyQuestPool.TryGetValue(tier, out var candidates) && candidates.Count > 0)
            {
                var current = profile.WeekQuestGroups.GetValueOrDefault(tier) ?? [];
                var fresh = candidates.Where(c => !current.Contains(c) && (!profile.Quests.TryGetValue(c, out var qs) || !qs.Claimed)).ToList();
                if (fresh.Count == 0)
                    fresh = candidates.Where(c => !current.Contains(c)).ToList();
                if (fresh.Count > 0)
                {
                    newQid = fresh[Random.Shared.Next(fresh.Count)];
                    int idx = current.IndexOf(oldQid);
                    if (idx >= 0) current[idx] = newQid;
                    else if (current.Count > 0) current[0] = newQid;
                    else current.Add(newQid);
                    profile.WeekQuestGroups[tier] = current;
                    if (oldQid != 0 && oldQid != newQid && profile.Quests.TryGetValue(oldQid, out var oldState) && !oldState.Claimed)
                        profile.Quests.Remove(oldQid);
                    DarkovQuests.EnsureAccepted(profile, newQid);
                }
            }
            profile.WeekQuestRefreshCount++;
            // Client SC_DarkovRefreshWeekQuest (26077, FGEMGAOOEJH): f1 = CS_DarkovRefreshWeekQuest echo, f2 = IDAFIEKOKAI (full quest with steps).
            PbW newQuestPb = profile.Quests.TryGetValue(newQid, out var newState)
                ? DarkovQuests.Write(newQid, newState)
                : new PbW().V(1, newQid);
            var reply = new PbW().B(1, request.Original).M(2, newQuestPb);
            return ([(RefreshWeekQuestReply, reply.ToArray())], true);
        }

        private static (List<(ushort, byte[])>, bool) ClaimWeekQuestPointReward(PbMsg request, DarkovProfile profile, Action<uint, uint>? grantMain)
        {
            var ids = request.Nums(1).Select(x => (uint)x).ToList();
            var tbl = RawTables.ById("EsSeasonWeeklyRewardGroupData");
            // Live client sends empty 0-byte CS_DarkovReceiveWeekQuestPointReward (26078) to claim ALL reached unclaimed point chests (90/180/270/360/450).
            if (ids.Count == 0)
            {
                ids = RawTables.Rows("EsSeasonWeeklyRewardGroupData")
                    .OrderBy(r => r.U(1))
                    .Where(r => r.U(1) != 0 && (r.U(2) == 0 || r.U(2) == 1) && profile.WeekQuestPoints >= r.U(3) && !profile.ClaimedWeekPointRewards.Contains((uint)r.U(1)))
                    .Select(r => (uint)r.U(1))
                    .ToList();
            }

            var changedSlots = new List<PbW>();
            var changedMoney = new HashSet<uint>();
            var drops = new List<(uint ItemId, uint Count)>();
            bool changed = false;

            foreach (uint rid in ids)
            {
                if (rid == 0 || profile.ClaimedWeekPointRewards.Contains(rid)) continue;
                profile.ClaimedWeekPointRewards.Add(rid);
                changed = true;
                if (!tbl.TryGetValue(rid, out PbMsg? row)) continue;
                foreach (PbMsg rew in row.Msgs(4))
                {
                    uint cfg = (uint)rew.U(1), cnt = (uint)rew.U(2);
                    GrantRewardItem(profile, cfg, cnt, changedSlots, changedMoney, grantMain, drops);
                }
            }

            profile.ClaimedWeekPointRewards.Sort();
            uint claimedPoint = ClaimedWeekPointThreshold(profile);
            var reply = new PbW();
            if (claimedPoint > 0)
                reply.V(1, claimedPoint);

            var packets = new List<(ushort, byte[])>();
            if (drops.Count > 0)
                packets.Add(DropCollectPacket(drops));
            if (changed)
                packets.Add((GetWeekQuestReply, WeekQuestPayload(profile)));
            packets.Add((WeekQuestPointRewardReply, reply.ToArray()));
            if (changedSlots.Count > 0 || changedMoney.Count > 0)
                packets.Add((ItemUpdate, Update(changedSlots, profile, changedMoney)));
            return (packets, changed);
        }

        private static (List<(ushort, byte[])>, bool) BatchFinishQuests(PbMsg request, DarkovProfile profile, Action<uint, uint>? grantMain)
        {
            var qids = request.Nums(1).Select(x => (uint)x).ToList();
            if (qids.Count == 0)
                qids = profile.Quests.Where(p => !p.Value.Claimed && p.Value.Steps.All(kv => DarkovQuests.IsStepDone(kv.Key, kv.Value))).Select(p => p.Key).ToList();
            var done = new List<ulong>();
            var dropPackets = new List<(ushort, byte[])>();
            var allPackets = new List<(ushort, byte[])>();
            bool finishedWeekly = false;
            var questTbl = RawTables.ById("EsQuestMainData");
            foreach (uint qid in qids)
            {
                var (pkts, ok) = DarkovQuests.Handle(DarkovQuests.Finish, PbMsg.Parse(new PbW().V(1, qid).ToArray()), profile, grantMain);
                if (ok)
                {
                    done.Add(qid);
                    if (questTbl.TryGetValue(qid, out PbMsg? qrow) && qrow.U(5) == 4)
                        finishedWeekly = true;
                    foreach (var p in pkts)
                    {
                        if (p.Item1 == DropCollectMsg) dropPackets.Add(p);
                        else if (p.Item1 is ItemUpdate or ContainerCapSyncMsg) allPackets.Add(p);
                    }
                }
            }
            // Client SC_DarkovFinishQuests (26081, RawReplyTemplates [10, 0]): outer f1 wraps CS_DarkovFinishQuests ({1: {1: packed[done]}}).
            var inner = new PbW();
            if (done.Count > 0) inner.Packed(1, done);
            var finalPackets = new List<(ushort, byte[])>();
            finalPackets.AddRange(dropPackets);
            if (finishedWeekly)
                finalPackets.Add((GetWeekQuestReply, WeekQuestPayload(profile)));
            finalPackets.Add((FinishQuestsReply, new PbW().M(1, inner).ToArray()));
            finalPackets.AddRange(allPackets);
            return (finalPackets, done.Count > 0);
        }

        private static (List<(ushort, byte[])>, bool) ClaimTrainReward(PbMsg request, DarkovProfile profile, Action<uint, uint>? grantMain)
        {
            var ids = request.Nums(1).Select(x => (uint)x).ToList();
            if (ids.Count == 0 && request.U(2) != 0) ids.Add((uint)request.U(2));
            var stageTbl = RawTables.ById("EsTrainingStageData");
            var chapTbl = RawTables.ById("EsTrainingChaptersData");
            var changedSlots = new List<PbW>();
            var changedMoney = new HashSet<uint>();
            var drops = new List<(uint ItemId, uint Count)>();
            bool changed = false;

            foreach (uint id in ids)
            {
                if (id == 0 || profile.ClaimedTrainRewards.Contains(id)) continue;
                profile.ClaimedTrainRewards.Add(id);
                changed = true;
                IEnumerable<PbMsg> rewards = stageTbl.TryGetValue(id, out PbMsg? stRow) ? stRow.Msgs(6)
                    : chapTbl.TryGetValue(id, out PbMsg? chRow) ? chRow.Msgs(3)
                    : [];
                foreach (PbMsg rew in rewards)
                {
                    uint cfg = (uint)rew.U(1), cnt = (uint)rew.U(2);
                    GrantRewardItem(profile, cfg, cnt, changedSlots, changedMoney, grantMain, drops);
                }
            }

            var packets = new List<(ushort, byte[])>();
            if (drops.Count > 0)
                packets.Add(DropCollectPacket(drops));
            packets.Add((TrainRewardReply, request.Original));
            if (changedSlots.Count > 0 || changedMoney.Count > 0)
                packets.Add((ItemUpdate, Update(changedSlots, profile, changedMoney)));
            return (packets, changed);
        }

        /// <summary>Official <c>SC 10387</c> stage availability/cycle payload (verified in Capture #11 seq=10974 &amp; seq=15555).</summary>
        public static byte[] StageStatusPayload(DarkovProfile profile)
        {
            long cycleSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds() % 86400;
            var w = new PbW().V(1, (ulong)Math.Max(60, cycleSec));
            var stages = new SortedSet<uint>(profile.UnlockedStages);
            for (uint s = 1201; s <= 1210; s++) stages.Add(s);
            foreach (uint s in stages)
                w.M(2, new PbW().V(1, s).M(2, new PbW().V(1, 1)));
            return w.ToArray();
        }

        private static (List<(ushort, byte[])>, bool) UpgradeWorldLevel(DarkovProfile profile)
        {
            // Verified in Capture #11 seq=15555 (CS 26091 -> SC 10379 + SC 26075 + SC 26092 + SC 10387 + SC 26111):
            // upgrading Depth advances WorldLevel, refreshes weekly quests for the new depth, and pushes updated quests/stages/quick-supply.
            int storeCountBefore = UnlockedStoreGoods(profile, 1).Length;
            if (profile.WorldLevel >= 6)
                return ([(WorldLevelUpReply, new PbW().V(1, profile.WorldLevel).ToArray())], false);
            profile.WorldLevel++;
            profile.WeekQuestGroups.Clear();
            EnsureWeeklyQuests(profile);
            DarkovQuests.SyncLobbyProgress(profile);
            var packets = new List<(ushort, byte[])>
            {
                (DarkovQuests.GetReply, new PbW().B(1, DarkovQuests.List(profile)).ToArray()),
                (GetWeekQuestReply, WeekQuestPayload(profile)),
                (WorldLevelUpReply, new PbW().V(1, profile.WorldLevel).ToArray()),
                (StageStatusReply, StageStatusPayload(profile)),
                (QuickSupplyNotify, []),
            };
            if (UnlockedStoreGoods(profile, 1).Length != storeCountBefore)
                packets.Add((StoreInfoReply, StoreList(profile, 1).ToArray()));
            return (packets, true);
        }

        private static (List<(ushort, byte[])>, bool) HandleSkipSeasonQuest(PbMsg request, DarkovProfile profile, Action<uint, uint>? grantMain)
        {
            // CS_DarkovSkipSeasonQuest (26099): skips Exclusive Weapon story quests (e.g. 1221 先锋测试, 1520 银铁血狐V) directly to completion.
            uint questId = (uint)request.U(1);
            if (questId == 0 && request.Msg(1) is { } nested)
                questId = (uint)nested.U(1);
            if (questId == 0)
                return ([(SkipSeasonQuestReply, request.Original)], false);

            DarkovQuests.EnsureAccepted(profile, questId);
            if (profile.Quests.TryGetValue(questId, out DQuest? state) && !state.Claimed)
            {
                foreach (uint step in state.Order.ToList())
                    state.Steps[step] = DarkovQuests.GoalOf(step);
            }

            var (finishPkts, ok) = DarkovQuests.Handle(DarkovQuests.Finish, PbMsg.Parse(new PbW().V(1, questId).ToArray()), profile, grantMain);
            var packets = new List<(ushort, byte[])>();
            foreach (var p in finishPkts)
                if (p.Item1 == DropCollectMsg)
                    packets.Add(p);
            packets.Add((SkipSeasonQuestReply, request.Original));
            packets.Add((DarkovQuests.GetReply, new PbW().B(1, DarkovQuests.List(profile)).ToArray()));
            foreach (var p in finishPkts)
                if (p.Item1 is ItemUpdate or ContainerCapSyncMsg)
                    packets.Add(p);
            return (packets, ok);
        }

    }
}
