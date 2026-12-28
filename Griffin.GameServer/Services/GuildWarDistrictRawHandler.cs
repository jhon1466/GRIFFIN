using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Packets;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.GameServer.Services.Darkov;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Handles all 4.0.5171 GuildWar V2 District, WorldQuest, SingleQuest, IndividualReward, Vote, Target, RankReward, and Issue RPCs
    /// decoded from Capture #8 (2026-12-28):
    /// <list type="bullet">
    /// <item>22129 → 22130 (<c>GuildWarWorldQuestV2</c>): daily single quests (field 5) + district faction progress (field 7).</item>
    /// <item>22133 → 22134 (<c>GuildWarGetQuestRewardsV2</c>): claim daily single quests / district tasks, grant items, add district points, push 22150.</item>
    /// <item>22139 → 22140 (<c>GuildWarIndividualRewardsV2</c>): claimed individual reward ids (field 2) + per-area score breakdown (field 3).</item>
    /// <item>22141 → 22142 (<c>GuildWarGetIndividualRewardsV2</c>): claim <c>GuildwarIndividualrewardData</c> milestones (1/3 solo thresholds).</item>
    /// <item>22149 → 22150 (<c>GetGuildWarDistrict</c>): {1 season, 2 {3 vote, 4 points, 5 [{1 phase, 2 mask}...], 6 packed[rankPhases]}}.</item>
    /// <item>22151 → 22152 (<c>GuildWarDistrictVote</c>): {1 season, 2 district} → {1 {1 season, 2 district}}.</item>
    /// <item>22153 → 22154 (<c>GuildWarDistrictTargetReward</c>): {1 season, 2 phaseId, 3 [1..5]} → {1 [{1 phaseId, 2 mask}...]} + <c>GuildwarForceTargetData</c> cols 14,16,18,20,22.</item>
    /// <item>22155 → 22156 (<c>GuildWarDistrictRankReward</c>): {1 season, 2 phaseId} → {1 {1 season, 2 phaseId}} + <c>GuildwarForceTargetData</c> col 24 (Rank 1).</item>
    /// <item>22157 → 22158 (<c>GuildWarIssueChoose</c>): {1 season, 2 issueId, 3 option} → echo.</item>
    /// </list>
    /// </summary>
    public sealed class GuildWarDistrictRawHandler(
        IAccountStateService accountState,
        IGuildWarService war,
        IGuildWarExploreService explore,
        IGuildService guilds,
        IRewardService rewards) : IRawPacketHandler
    {
        private const ushort WorldQuest = 22129, GetQuestRewards = 22133, IndividualRewards = 22139, GetIndividualRewards = 22141;
        private const ushort GetDistrict = 22149, DistrictVote = 22151, TargetReward = 22153, RankReward = 22155, IssueChoose = 22157;
        private const string StateKey = "guildwar.district.state.v2";
        private const string LegacyTargetsKey = "guildwar.district.targets.v1";

        /// <summary>Individual reward threshold divisor (1 = normal official thresholds).</summary>
        public const uint ThresholdDivisor = 1u;

        public sealed class SeasonDistrictState
        {
            public uint Vote { get; set; }
            public uint Points { get; set; }
            public Dictionary<uint, uint> ClaimedTargets { get; set; } = [];
            public HashSet<uint> ClaimedRankPhases { get; set; } = [];
            public Dictionary<uint, uint> ClaimedSingleQuests { get; set; } = [];
            public string SingleQuestDay { get; set; } = string.Empty;
            public HashSet<uint> ClaimedIndividualRewards { get; set; } = [];
            public Dictionary<uint, uint> IssueChoices { get; set; } = [];
        }

        private static SeasonDistrictState LoadState(IAccountStateService accountState, uint uid, uint season)
        {
            var all = accountState.Get<Dictionary<uint, SeasonDistrictState>>(uid, StateKey) ?? [];
            if (!all.TryGetValue(season, out SeasonDistrictState? state))
            {
                state = new SeasonDistrictState();
                // Migrate legacy target masks if present
                if (accountState.Get<Dictionary<uint, uint>>(uid, LegacyTargetsKey) is { Count: > 0 } legacy)
                    foreach ((uint k, uint v) in legacy)
                        state.ClaimedTargets[k] = v;
            }
            string today = GuildService.Today();
            if (state.SingleQuestDay != today)
            {
                state.SingleQuestDay = today;
                state.ClaimedSingleQuests.Clear();
            }
            return state;
        }

        private static void SaveState(IAccountStateService accountState, uint uid, uint season, SeasonDistrictState state)
        {
            var all = accountState.Get<Dictionary<uint, SeasonDistrictState>>(uid, StateKey) ?? [];
            all[season] = state;
            accountState.Set(uid, StateKey, all);
        }

        /// <summary>Adds district progress points (from exploration settlement or daily quests) and returns the encoded 22150 payload.</summary>
        public static byte[] AddDistrictPoints(IAccountStateService accountState, uint uid, uint season, uint delta)
        {
            lock (AccountLock.For(uid))
            {
                SeasonDistrictState state = LoadState(accountState, uid, season);
                if (delta > 0)
                {
                    state.Points += delta;
                    SaveState(accountState, uid, season, state);
                }
                return BuildDistrictPayload(season, state);
            }
        }

        public static byte[] BuildDistrictPayload(uint season, SeasonDistrictState state)
        {
            PbW reply = new PbW().V(1, season);
            bool hasBody = state.Vote != 0 || state.Points != 0 || state.ClaimedTargets.Count > 0 || state.ClaimedRankPhases.Count > 0;
            if (hasBody)
            {
                PbW district = new();
                if (state.Vote != 0)
                    district.V(3, state.Vote);
                if (state.Points != 0)
                    district.V(4, state.Points);
                foreach ((uint phaseId, uint mask) in state.ClaimedTargets.OrderBy(p => p.Key))
                    if (mask != 0)
                        district.M(5, new PbW().V(1, phaseId).V(2, mask));
                if (state.ClaimedRankPhases.Count > 0)
                    district.Packed(6, state.ClaimedRankPhases.OrderBy(x => x).Select(x => (ulong)x));
                reply.M(2, district);
            }
            return reply.ToArray();
        }

        public bool TryHandle(Connection connection, ushort rawMsgId, byte[] payload)
        {
            if (rawMsgId is not (WorldQuest or GetQuestRewards or IndividualRewards or GetIndividualRewards
                or GetDistrict or DistrictVote or TargetReward or RankReward or IssueChoose)
                || connection.Account is null)
                return false;

            uint uid = connection.Account.Uid;
            PbMsg req = PbMsg.Parse(payload);
            uint season = req.U(1) is var s and > 0 ? (uint)s : war.Plan()?.Id ?? 10003u;
            uint force = war.ForceOf(uid, season);
            if (force == 0)
                force = war.DefaultForce(season);

            lock (AccountLock.For(uid))
            {
                SeasonDistrictState state = LoadState(accountState, uid, season);
                switch (rawMsgId)
                {
                    case WorldQuest:
                        HandleWorldQuest(connection, uid, season, force, state);
                        return true;
                    case GetQuestRewards:
                        HandleGetQuestRewards(connection, uid, season, req, state);
                        return true;
                    case IndividualRewards:
                        HandleIndividualRewards(connection, uid, season, state);
                        return true;
                    case GetIndividualRewards:
                        HandleGetIndividualRewards(connection, uid, season, req, state);
                        return true;
                    case GetDistrict:
                        connection.SendRawPacket(GetDistrict + 1, BuildDistrictPayload(season, state));
                        return true;
                    case DistrictVote:
                        HandleDistrictVote(connection, uid, season, req, state);
                        return true;
                    case TargetReward:
                        HandleTargetReward(connection, uid, season, force, req, state);
                        return true;
                    case RankReward:
                        HandleRankReward(connection, uid, season, force, req, state);
                        return true;
                    case IssueChoose:
                        HandleIssueChoose(connection, uid, season, req, state);
                        return true;
                }
            }
            return false;
        }

        /// <summary>Selects the active daily single-quest row of the season from <c>GuildwarSinglequestDailyData</c>.</summary>
        private PbMsg? ActiveDailyRow(uint season)
        {
            uint seasonGroup = war.Plan() is { } plan ? TableFields.U(plan, 6) : 3u;
            long now = GuildService.Now();
            List<PbMsg> rows = RawTables.Rows("GuildwarSinglequestDailyData")
                .Where(r => r.U(3) == seasonGroup)
                .OrderBy(r => r.U(4)).ToList();
            // Prefer current date window; otherwise pick the latest exploration-phase row (e.g. 3009 with quests 3000101..3000103)
            return rows.FirstOrDefault(r => r.U(4) <= (ulong)now && (ulong)now < r.U(5))
                ?? rows.LastOrDefault(r => r.Nums(7).Count >= 3)
                ?? rows.LastOrDefault();
        }

        private static IReadOnlyList<uint> DailyQuestsOf(PbMsg? row, uint force)
        {
            if (row is null)
                return [];
            // Columns (6,7), (9,10), (12,13) are (forceId, questIds) pairs; fall back to col 7.
            foreach ((int fCol, int qCol) in new[] { (6, 7), (9, 10), (12, 13) })
                if (row.U(fCol) == force && row.Nums(qCol).Count > 0)
                    return row.Nums(qCol).Select(x => (uint)x).ToList();
            return row.Nums(7).Select(x => (uint)x).ToList();
        }

        private void HandleWorldQuest(Connection connection, uint uid, uint season, uint force, SeasonDistrictState state)
        {
            PbW reply = new PbW().V(1, season);

            // Field 5 (OGGODLNBKLN): daily single quests (matching Capture #8 [0191]/[0555])
            PbMsg? dailyRow = ActiveDailyRow(season);
            uint dailyId = dailyRow is not null ? (uint)dailyRow.U(1) : 3009u;
            IReadOnlyList<uint> questIds = DailyQuestsOf(dailyRow, force);
            PbW single = new();
            uint claimedCount = 0;
            foreach (uint qid in questIds)
            {
                uint status = state.ClaimedSingleQuests.GetValueOrDefault(qid);
                if (status > 0)
                    claimedCount++;
                single.M(1, new PbW().V(1, qid).V(2, status));
            }
            if (claimedCount > 0)
                single.V(2, claimedCount);
            single.V(4, dailyId);
            reply.M(5, single);

            // Field 7 (4.0.5171 District faction progress): supply solo-scaled force scores so all 5 ForceTarget milestones
            // and Rank 1 rewards are reachable by a single player without needing 1000+ other players.
            uint seasonGroup = war.Plan() is { } plan ? TableFields.U(plan, 6) : 3u;
            List<uint> activePhases = RawTables.Rows("GuildwarForceTargetData")
                .Where(r => r.U(4) == seasonGroup)
                .Select(r => (uint)r.U(6)).Distinct().OrderBy(x => x).ToList();
            if (activePhases.Count == 0)
                activePhases = [30002u, 30004u];

            List<uint> forceIds = war.Plan() is { } p
                ? war.Forces(p).Select(f => f.Id).Distinct().OrderBy(x => x).ToList()
                : [30001u, 30002u, 30003u];
            if (forceIds.Count == 0)
                forceIds = [30001u, 30002u, 30003u];

            ulong playerPts = explore.TotalPoints(uid, season);
            PbW f7 = new();
            for (uint distId = 1; distId <= 5; distId++)
            {
                PbW distVal = new();
                foreach (uint ph in activePhases)
                {
                    PbMsg? ftRow = RawTables.Rows("GuildwarForceTargetData")
                        .FirstOrDefault(r => r.U(4) == seasonGroup && r.U(5) == force && r.U(6) == ph)
                        ?? RawTables.Rows("GuildwarForceTargetData").FirstOrDefault(r => r.U(6) == ph);
                    ulong topTarget = ftRow is not null ? Math.Max(ftRow.U(21), 16_000_000UL) : 36_000_000UL;
                    PbW forceMap = new();
                    foreach (uint fid in forceIds)
                    {
                        // Player's chosen force leads cleanly past Target 5; rival forces stay slightly below so Rank 1 belongs to player's force
                        ulong score = fid == force
                            ? topTarget + 5_000_000UL + playerPts * 1000UL
                            : topTarget - 2_000_000UL;
                        forceMap.M(1, new PbW().V(1, fid).M(2, new PbW().V(1, score)));
                    }
                    distVal.M(1, new PbW().V(1, ph).M(2, forceMap));
                }
                distVal.V(4, 1);
                f7.M(1, new PbW().V(1, distId).M(2, distVal));
            }
            reply.M(7, f7);

            connection.SendRawPacket(WorldQuest + 1, reply.ToArray());
        }

        private void HandleGetQuestRewards(Connection connection, uint uid, uint season, PbMsg req, SeasonDistrictState state)
        {
            uint rewardType = (uint)req.U(2);
            uint questId = (uint)req.U(3);
            List<uint> requested = req.Nums(4).Select(x => (uint)x).Distinct().ToList();
            if (requested.Count == 0 && questId != 0)
                requested.Add(questId);

            uint claimedCount = 0;
            uint districtGain = 0;
            List<IMessage> push = [];
            using (RewardDrops drops = RewardDrops.Begin())
            {
                foreach (uint qid in requested)
                {
                    if (state.ClaimedSingleQuests.GetValueOrDefault(qid) > 0)
                        continue;

                    bool grantedAny = false;
                    // 1) GuildwarSinglequestData (Capture #8: rewardType=6, questId=3009, reward_ids=[3000101])
                    if (RawTables.Rows("GuildwarSinglequestData").FirstOrDefault(r => r.U(1) == qid) is { } sqRow)
                    {
                        if (sqRow.Msg(8) is { } rewMsg)
                        {
                            List<ulong> ids = rewMsg.Nums(1);
                            List<ulong> counts = rewMsg.Nums(2);
                            for (int i = 0; i < Math.Min(ids.Count, counts.Count); i++)
                            {
                                if (ids[i] != 0 && counts[i] != 0)
                                {
                                    rewards.Grant(uid, (uint)ids[i], (int)counts[i], push);
                                    GrantGuildExpIfCurrency(uid, (uint)ids[i], (uint)counts[i]);
                                    grantedAny = true;
                                }
                            }
                        }
                        districtGain += (uint)sqRow.U(15);
                    }
                    // 2) GuildwarDistrictTaskData (col 10 = "item:count", col 11 = district points)
                    else if (RawTables.Rows("GuildwarDistrictTaskData").FirstOrDefault(r => r.U(1) == qid) is { } dtRow)
                    {
                        foreach ((uint itemId, int count) in rewards.ParseRewards(dtRow.Str(10)))
                        {
                            rewards.Grant(uid, itemId, count, push);
                            GrantGuildExpIfCurrency(uid, itemId, (uint)count);
                            grantedAny = true;
                        }
                        districtGain += (uint)dtRow.U(11);
                    }

                    state.ClaimedSingleQuests[qid] = 1;
                    if (grantedAny || districtGain > 0)
                        claimedCount++;
                }
                drops.Finish(push);
            }

            if (districtGain > 0)
                state.Points += districtGain;
            SaveState(accountState, uid, season, state);

            // Capture #8 [0549..0550]: push updated 22150 BEFORE sending 22134
            if (districtGain > 0)
                connection.SendRawPacket(GetDistrict + 1, BuildDistrictPayload(season, state));

            PbW reply = new PbW()
                .V(1, season)
                .V(2, rewardType)
                .V(3, questId)
                .V(4, claimedCount > 0 ? claimedCount : (uint)requested.Count);
            connection.SendRawPacket(GetQuestRewards + 1, reply.ToArray());
            foreach (IMessage message in push)
                connection.Send(message);
        }

        private void HandleIndividualRewards(Connection connection, uint uid, uint season, SeasonDistrictState state)
        {
            PbW reply = new PbW().V(1, season);
            if (state.ClaimedIndividualRewards.Count > 0)
                reply.Packed(2, state.ClaimedIndividualRewards.OrderBy(x => x).Select(x => (ulong)x));

            // Capture #8 [0524]/[2870]: field 3 = map<areaId, {1: total, 3: {1: map<investigationType, points>}}>
            foreach ((uint areaId, (uint total, Dictionary<uint, uint> byType)) in explore.AreaBreakdown(uid, season))
            {
                PbW inner = new();
                if (total > 0)
                    inner.V(1, total);
                PbW typeWrap = new();
                foreach ((uint kind, uint pts) in byType.OrderBy(p => p.Key))
                    if (pts > 0)
                        typeWrap.M(1, new PbW().V(1, kind).V(2, pts));
                inner.M(3, typeWrap);
                reply.M(3, new PbW().V(1, areaId).M(2, inner));
            }
            connection.SendRawPacket(IndividualRewards + 1, reply.ToArray());
        }

        private void HandleGetIndividualRewards(Connection connection, uint uid, uint season, PbMsg req, SeasonDistrictState state)
        {
            uint seasonGroup = war.Plan() is { } plan ? TableFields.U(plan, 6) : 3u;
            uint totalPoints = explore.TotalPoints(uid, season);
            List<uint> requested = req.Nums(2).Select(x => (uint)x).Distinct().ToList();
            List<PbMsg> rows = RawTables.Rows("GuildwarIndividualrewardData")
                .Where(r => r.U(3) == seasonGroup)
                .OrderBy(r => r.U(1)).ToList();
            if (rows.Count == 0)
                rows = RawTables.Rows("GuildwarIndividualrewardData").OrderBy(r => r.U(1)).ToList();

            List<uint> newlyClaimed = [];
            List<IMessage> push = [];
            using (RewardDrops drops = RewardDrops.Begin())
            {
                foreach (PbMsg row in rows)
                {
                    uint rid = (uint)row.U(1);
                    if (requested.Count > 0 && !requested.Contains(rid))
                        continue;
                    if (state.ClaimedIndividualRewards.Contains(rid))
                        continue;
                    uint threshold = (uint)row.U(5) / ThresholdDivisor;
                    if (totalPoints < threshold)
                        continue;

                    state.ClaimedIndividualRewards.Add(rid);
                    newlyClaimed.Add(rid);
                    foreach (PbMsg rew in row.Msgs(6))
                    {
                        uint itemId = (uint)rew.U(1);
                        uint count = (uint)rew.U(2);
                        if (itemId != 0 && count != 0)
                        {
                            rewards.Grant(uid, itemId, (int)count, push);
                            GrantGuildExpIfCurrency(uid, itemId, count);
                        }
                    }
                }
                drops.Finish(push);
            }

            if (newlyClaimed.Count > 0)
                SaveState(accountState, uid, season, state);

            PbW reply = new PbW().V(1, season);
            if (newlyClaimed.Count > 0)
                reply.Packed(2, newlyClaimed.Select(x => (ulong)x));
            connection.SendRawPacket(GetIndividualRewards + 1, reply.ToArray());
            foreach (IMessage message in push)
                connection.Send(message);
        }

        private void HandleDistrictVote(Connection connection, uint uid, uint season, PbMsg req, SeasonDistrictState state)
        {
            uint vote = (uint)req.U(2);
            state.Vote = vote;
            SaveState(accountState, uid, season, state);
            // Capture #8 [0543]: SC 22152 -> {1: {1: season, 2: vote}}
            connection.SendRawPacket(DistrictVote + 1, new PbW().M(1, new PbW().V(1, season).V(2, vote)).ToArray());
        }

        private void HandleTargetReward(Connection connection, uint uid, uint season, uint force, PbMsg req, SeasonDistrictState state)
        {
            uint phaseOrAreaId = (uint)req.U(2);
            uint seasonGroup = war.Plan() is { } plan ? TableFields.U(plan, 6) : 3u;
            uint mask = state.ClaimedTargets.GetValueOrDefault(phaseOrAreaId);

            // Capture #8 [0319]/[0556]: field 2 is the phaseId (30002 / 30004) in GuildwarForceTargetData (cols 14,16,18,20,22)
            PbMsg? ftRow = RawTables.Rows("GuildwarForceTargetData")
                .FirstOrDefault(r => r.U(4) == seasonGroup && r.U(5) == force && r.U(6) == phaseOrAreaId)
                ?? RawTables.Rows("GuildwarForceTargetData").FirstOrDefault(r => r.U(6) == phaseOrAreaId);
            PbMsg? areaRow = ftRow is null ? RawTables.Rows("GuildwarAreaData").FirstOrDefault(r => r.U(1) == phaseOrAreaId) : null;

            List<IMessage> push = [];
            using (RewardDrops drops = RewardDrops.Begin())
            {
                foreach (uint target in req.Nums(3).Select(x => (uint)x).Distinct())
                {
                    if (target is < 1 or > 5)
                        continue;
                    uint bit = 1u << (int)(target - 1);
                    if ((mask & bit) != 0)
                        continue;
                    mask |= bit;
                    if (ftRow is not null)
                    {
                        string rewardStr = ftRow.Str(12 + (int)target * 2); // cols 14, 16, 18, 20, 22
                        foreach ((uint itemId, int count) in rewards.ParseRewards(rewardStr))
                        {
                            rewards.Grant(uid, itemId, count, push);
                            GrantGuildExpIfCurrency(uid, itemId, (uint)count);
                        }
                    }
                    else if (areaRow is not null)
                    {
                        foreach (PbMsg rew in areaRow.Msgs(25 + (int)target))
                        {
                            if (rew.U(1) != 0 && rew.U(2) != 0)
                            {
                                rewards.Grant(uid, (uint)rew.U(1), (int)rew.U(2), push);
                                GrantGuildExpIfCurrency(uid, (uint)rew.U(1), (uint)rew.U(2));
                            }
                        }
                    }
                }
                drops.Finish(push);
            }

            state.ClaimedTargets[phaseOrAreaId] = mask;
            SaveState(accountState, uid, season, state);

            // Capture #8 [0561]: return ALL claimed {phaseId -> mask} entries in field 1!
            PbW reply = new();
            foreach ((uint pid, uint m) in state.ClaimedTargets.OrderBy(p => p.Key))
                if (m != 0)
                    reply.M(1, new PbW().V(1, pid).V(2, m));
            connection.SendRawPacket(TargetReward + 1, reply.ToArray());
            foreach (IMessage message in push)
                connection.Send(message);
        }

        private void HandleRankReward(Connection connection, uint uid, uint season, uint force, PbMsg req, SeasonDistrictState state)
        {
            uint phaseId = (uint)req.U(2);
            uint seasonGroup = war.Plan() is { } plan ? TableFields.U(plan, 6) : 3u;
            List<IMessage> push = [];
            if (!state.ClaimedRankPhases.Contains(phaseId))
            {
                state.ClaimedRankPhases.Add(phaseId);
                PbMsg? ftRow = RawTables.Rows("GuildwarForceTargetData")
                    .FirstOrDefault(r => r.U(4) == seasonGroup && r.U(5) == force && r.U(6) == phaseId)
                    ?? RawTables.Rows("GuildwarForceTargetData").FirstOrDefault(r => r.U(6) == phaseId);
                // Col 24 = Rank 1 reward (e.g. "1310109:1,1:200,800001:1500"), fallback Col 25 = Rank 2 ("1:150,800001:1000")
                string rewardStr = ftRow?.Str(24) is { Length: > 0 } r1 ? r1 : (ftRow?.Str(25) ?? "1:150,800001:1000");
                using (RewardDrops drops = RewardDrops.Begin())
                {
                    foreach ((uint itemId, int count) in rewards.ParseRewards(rewardStr))
                    {
                        rewards.Grant(uid, itemId, count, push);
                        GrantGuildExpIfCurrency(uid, itemId, (uint)count);
                    }
                    drops.Finish(push);
                }
                SaveState(accountState, uid, season, state);
            }

            // Capture #8 [0572]: SC 22156 -> {1: {1: season, 2: phaseId}}
            connection.SendRawPacket(RankReward + 1, new PbW().M(1, new PbW().V(1, season).V(2, phaseId)).ToArray());
            foreach (IMessage message in push)
                connection.Send(message);
        }

        private void HandleIssueChoose(Connection connection, uint uid, uint season, PbMsg req, SeasonDistrictState state)
        {
            uint issueId = (uint)req.U(2);
            uint option = (uint)req.U(3);
            if (issueId != 0)
            {
                state.IssueChoices[issueId] = option;
                SaveState(accountState, uid, season, state);
            }
            PbW reply = new PbW().V(1, season).M(2, new PbW().V(1, issueId).V(2, option));
            connection.SendRawPacket(IssueChoose + 1, reply.ToArray());
        }

        private void GrantGuildExpIfCurrency(uint uid, uint itemId, uint count)
        {
            if (itemId != 800001 || count == 0)
                return;
            guilds.Edit<bool>((all, _) =>
            {
                GuildService.Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null)
                    return (false, false);
                guilds.AddExp(guild, count);
                guild.Members[uid].Reputation += count;
                return (true, true);
            });
        }
    }
}
