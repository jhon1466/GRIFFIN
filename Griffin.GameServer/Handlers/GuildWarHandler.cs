using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.Common.Table;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;
using Griffin.GameServer.Services.Darkov;
using static Griffin.GameServer.Services.GuildService;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// The guild war of client 4.0.5171 (拓界征途, the V2 messages), phase 1 (R-81): the season (<c>GuildwarPlanData</c>, columns 3/4 its dates,
    /// 6 its number, 8 its group of forces), its phases (<c>GuildwarPhaseData</c> of that number: 1 邀约期 to choose a force, 2 拓荒期 explore,
    /// 3 休整期, 4 征讨期, 5 公示期), the forces of the season (<c>GuildwarForceData</c> column 2 = the group) and the guild's choice of a force,
    /// made by its leader or a manager during the 邀约期. The story read marks are kept per account.
    /// </summary>
    public sealed class GuildWarHandler(IGuildWarService war, IGuildService guilds, IAccountStateService accountState, IGuildWarExploreService explore, IRewardService rewards) : GuildWarHandlerBase
    {
        private const string StoryKey = "guildwar.story.v2";
        public const string BossrushHistoryKey = "guildwar.bossrush.v2.history";

        private sealed class StoryState
        {
            public HashSet<uint> Stories { get; set; } = [];
            public HashSet<uint> Infos { get; set; } = [];
        }

        public sealed class BossrushRecord
        {
            public ulong BattleId { get; set; }
            public uint Season { get; set; }
            public uint StageId { get; set; }
            public uint BossrushId { get; set; }
            public uint Score { get; set; }
            public uint Grade { get; set; }
            public long StartTime { get; set; }
            public long EndTime { get; set; }
            public List<uint> GunIds { get; set; } = [];
        }

        public static void RecordBossrush(IAccountStateService accountState, uint uid, uint season, uint stageId, uint bossrushId, uint score, uint grade, IReadOnlyList<uint> gunIds)
        {
            lock (AccountLock.For(uid))
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                List<BossrushRecord> list = [.. accountState.Get<List<BossrushRecord>>(uid, BossrushHistoryKey) ?? []];
                list.Add(new BossrushRecord
                {
                    BattleId = (ulong)DateTime.UtcNow.Ticks,
                    Season = season,
                    StageId = stageId,
                    BossrushId = bossrushId,
                    Score = score,
                    Grade = grade,
                    StartTime = now,
                    EndTime = now,
                    GunIds = [.. gunIds],
                });
                accountState.Set(uid, BossrushHistoryKey, list.TakeLast(50).ToList());
            }
        }

        /// <summary>
        /// The bases of the guild by season, as in the capture: season → {area the guild explored → the force it fought for that season}
        /// ({10003: {30001: 30001, 30002: 30001}}).
        /// </summary>
        public override void HandleGuildWarBaseListV2(CS_GuildWarBaseListV2 request, Connection connection)
        {
            SC_GuildWarBaseListV2 reply = new();
            uint uid = connection.Account?.Uid ?? 0;
            if (uid != 0)
            {
                Guild? guild = guilds.Of(uid);
                uint activePlan = war.Plan()?.Id ?? 10003u;
                uint activePhase = war.Phase()?.Id ?? 30004u;
                uint activeForce = war.ForceOf(uid, activePlan);
                if (activePlan != 0)
                {
                    // Official 094700 (no guild): {10003: {}}; Capture #8 [0050] (in guild): {10003: {30004: 30001}}
                    var activeBases = new SC_GuildWarBaseListV2.Types.DarkZoneMonthlyInfo();
                    if (guild is not null && activeForce != 0)
                        activeBases.LFNJGAMFKKD[activePhase] = activeForce;
                    reply.JGKNEHFJAAA[activePlan] = activeBases;
                }

                IEnumerable<uint> members = guild is not null ? guild.Members.Keys.Select(m => (uint)m) : [uid];
                foreach (uint member in members)
                {
                    foreach ((uint seasonId, IReadOnlyCollection<uint> areas) in explore.ExploredAreas(member))
                    {
                        uint force = war.ForceOf(uid, seasonId);
                        if (force == 0)
                            continue;
                        if (!reply.JGKNEHFJAAA.TryGetValue(seasonId, out var bases))
                            reply.JGKNEHFJAAA[seasonId] = bases = new SC_GuildWarBaseListV2.Types.DarkZoneMonthlyInfo();
                        foreach (uint area in areas)
                            bases.LFNJGAMFKKD[area] = force;
                    }
                }
            }
            connection.Send(reply);
        }

        public override void HandleGuildWarInformationV2(CS_GuildWarInformationV2 request, Connection connection)
        {
            uint plan = request.EPCCANNLACO != 0 ? request.EPCCANNLACO : war.Plan()?.Id ?? 0;
            uint seasonNum = GuildWarTables.SeasonNumOf(plan);
            SC_GuildWarInformationV2 reply = new() { EPCCANNLACO = plan };

            // Official Capture #8 [0276]: return unlocked GuildwarInformationData entries for the active season (e.g. 30xxx for season 3)
            HashSet<uint> unlockedInfos = [.. GuildWarTables.SeasonUnlockedInfos(seasonNum)];
            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;
                lock (AccountLock.For(uid))
                {
                    foreach (uint id in Story(uid).Infos)
                        if (id < 100000)
                            unlockedInfos.Add(id);
                }
                foreach ((uint item, DECPDDBMLKB find) in war.Finds(uid))
                    reply.MPBPMJOCFFM[item] = find;
            }
            reply.MIFEJHLBDHA.AddRange(unlockedInfos.OrderBy(id => id));
            connection.Send(reply);
        }

        public override void HandleGuildWarStoryV2(CS_GuildWarStoryV2 request, Connection connection)
        {
            uint plan = request.EPCCANNLACO != 0 ? request.EPCCANNLACO : war.Plan()?.Id ?? 0;
            uint seasonNum = GuildWarTables.SeasonNumOf(plan);
            SC_GuildWarStoryV2 reply = new() { EPCCANNLACO = plan };
            StoryState state;
            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;
                lock (AccountLock.For(uid))
                    state = Story(uid);
            }
            else
            {
                state = new StoryState();
            }

            // Official Capture #8 [0192]: populate LGNOAHMHJHH (storyId -> isRead) and DDIGKNLHJIN (paragraphId -> isRead)
            // for all unlocked stories of the season (GuildwarStoryData col 2 == seasonNum, col 6 == paragraph IDs).
            foreach (PbMsg row in GuildWarTables.SeasonStories(seasonNum))
            {
                uint storyId = (uint)row.U(1);
                if (storyId != 0)
                    reply.LGNOAHMHJHH[storyId] = state.Stories.Contains(storyId);
                foreach (ulong para in row.Nums(6))
                    if (para != 0)
                        reply.DDIGKNLHJIN[(uint)para] = state.Infos.Contains((uint)para);
            }
            foreach (uint id in state.Stories)
                reply.LGNOAHMHJHH[id] = true;
            foreach (uint id in state.Infos)
                if (id >= 100000)
                    reply.DDIGKNLHJIN[id] = true;
            connection.Send(reply);
        }

        public override void HandleGuildWarReadStoryV2(CS_GuildWarReadStoryV2 request, Connection connection)
        {
            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;
                lock (AccountLock.For(uid))
                {
                    StoryState state = Story(uid);
                    state.Stories.UnionWith(request.LGNOAHMHJHH);
                    state.Infos.UnionWith(request.DDIGKNLHJIN);
                    accountState.Set(uid, StoryKey, state);
                }
            }
            connection.Send(new SC_GuildWarReadStoryV2 { EPCCANNLACO = request.EPCCANNLACO, LGNOAHMHJHH = { request.LGNOAHMHJHH }, DDIGKNLHJIN = { request.DDIGKNLHJIN } });
        }

        // Note: 22129 (WorldQuestV2), 22133, 22139, 22141, and 22149..22157 are owned by GuildWarDistrictRawHandler.

        /// <summary>The end of an exploration (R-105 + Capture #8): its points, area currency reward (field 4), and district points (field 11 + 22150 push) go to the player.</summary>
        public override void HandleGuildWarExploreSettleV2(CS_GuildWarExploreSettleV2 request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            uint season = request.EPCCANNLACO != 0 ? request.EPCCANNLACO : war.Plan()?.Id ?? 0;
            SC_GuildWarExploreSettleV2 reply = explore.Settle(uid, season, request.BPNFDHPFKHB);
            uint districtPoints = explore.DistrictPointsFor(reply.PCNMEIHMFBD);
            var push = new List<Google.Protobuf.IMessage>();
            using (RewardDrops drops = RewardDrops.Begin())
            {
                foreach ((uint item, uint count) in reply.Rewards)
                    if (count > 0)
                        rewards.Grant(uid, item, (int)count, push);
                foreach ((uint item, uint count) in reply.ALKOJNOAGDG)
                    if (count > 0)
                    {
                        rewards.Grant(uid, item, (int)count, push);
                        if (item == 800001)
                            guilds.Edit<bool>((all, _) =>
                            {
                                Guild? g = all.Values.FirstOrDefault(x => x.Members.ContainsKey(uid));
                                if (g is null) return (false, false);
                                guilds.AddExp(g, count);
                                g.Members[uid].Reputation += count;
                                return (true, true);
                            });
                    }
                drops.Finish(push);
            }
            // Capture #8 [0515..0516]: push updated 22150 district points right before 22094, and include field 11 on 22094
            if (districtPoints > 0)
                connection.SendRawPacket(22150, GuildWarDistrictRawHandler.AddDistrictPoints(accountState, uid, season, districtPoints));

            if (districtPoints > 0)
            {
                byte[] baseBytes = Google.Protobuf.MessageExtensions.ToByteArray(reply);
                byte[] extra = new Services.Darkov.PbW().V(11, districtPoints).ToArray();
                byte[] combined = new byte[baseBytes.Length + extra.Length];
                Buffer.BlockCopy(baseBytes, 0, combined, 0, baseBytes.Length);
                Buffer.BlockCopy(extra, 0, combined, baseBytes.Length, extra.Length);
                connection.SendRawPacket((ushort)MsgId.MsgScGuildWarExploreSettleV2, combined);
            }
            else
            {
                connection.Send(reply);
            }
            foreach (Google.Protobuf.IMessage message in push)
                connection.Send(message);
        }

        /// <summary>
        /// The exploration records: with ELEJLKDILCB the official answer is only the echo; without it, the finished explorations of the guild's members
        /// (LILCNBCBJNO = their card and {id, end, uid, area, points, start}), newest first, as in the capture.
        /// </summary>
        public override void HandleGetGuildWarExploreRecordV2(CS_GetGuildWarExploreRecordV2 request, Connection connection)
        {
            uint uid = connection.Account?.Uid ?? 0;
            SC_GetGuildWarExploreRecordV2 reply = explore.Records(uid, request.EPCCANNLACO, request.ELEJLKDILCB, request.AreaId);
            if (!request.ELEJLKDILCB && uid != 0)
            {
                IEnumerable<uint> members = guilds.Of(uid) is { } guild ? guild.Members.Keys.Select(m => (uint)m) : [uid];
                var all = members.SelectMany(m => explore.History(m).Select(r => (Uid: m, Record: r)))
                    .Where(x => request.AreaId == 0 || x.Record.Area == request.AreaId)
                    .OrderByDescending(x => x.Record.Time).Take(50);
                foreach (var (member, record) in all)
                {
                    ClientData data = new() { Id = record.Id, NNLFNANMFLF = record.Time, Uid = member, AreaId = record.Area, StartTime = record.Start };
                    foreach ((uint k, uint v) in record.Points.Where(p => p.Value > 0))
                        data.OONJAFKILOI[k] = v;
                    foreach ((uint k, uint v) in record.Rewards)
                        data.Rewards[k] = v;
                    reply.GHMFCOBBGCF.Add(new LILCNBCBJNO { PBJAABKNKAP = guilds.Binary(member), Records = data });
                }
            }
            connection.Send(reply);
        }

        /// <summary>The guilds of the server ranked by the exploration points of their members (the official answer: a page of AHAMDEKFMFE and the own guild apart).</summary>
        public override void HandleGetGuildWarPointRankV2(CS_GetGuildWarPointRankV2 request, Connection connection)
        {
            uint uid = connection.Account?.Uid ?? 0;
            uint season = request.EPCCANNLACO != 0 ? request.EPCCANNLACO : war.Plan()?.Id ?? 0;
            var ranked = guilds.All()
                .Select(g => (Guild: g, Points: g.Members.Keys.Sum(m => (long)explore.TotalPoints((uint)m, season))))
                .OrderByDescending(x => x.Points).ThenBy(x => x.Guild.CreatedAt).ToList();
            AHAMDEKFMFE Row(int i) => new()
            {
                Id = ranked[i].Guild.Id, Name = ranked[i].Guild.Name, Level = ranked[i].Guild.Level, CPAHOGDFLFH = ranked[i].Guild.FlagBg,
                NDIFIFKGALK = ranked[i].Guild.FlagMark, Point = (ulong)ranked[i].Points, Rank = (uint)i + 1,
                PBJAABKNKAP = ranked[i].Guild.Leader == 0 ? new BinaryUser() : guilds.Binary(ranked[i].Guild.Leader), OALPNKOAGHO = ranked[i].Guild.Members.ContainsKey(uid),
            };
            int start = (int)Math.Max(0, request.CLKNBKDMMNL > 0 ? request.CLKNBKDMMNL - 1 : 0);
            int count = request.Num == 0 ? 30 : (int)Math.Min(request.Num, 100u);
            SC_GetGuildWarPointRankV2 reply = new() { EPCCANNLACO = season };
            for (int i = start; i < Math.Min(ranked.Count, start + count); i++)
                reply.ODBPJJNLGCH.Add(Row(i));
            int mine = ranked.FindIndex(x => x.Guild.Members.ContainsKey(uid));
            if (mine >= 0)
                reply.LNJJNHKMCAE = Row(mine);
            connection.Send(reply);
        }

        public override void HandleGetGuildWarBossrushRecordV2(CS_GetGuildWarBossrushRecordV2 request, Connection connection)
        {
            uint uid = connection.Account?.Uid ?? 0;
            uint season = request.EPCCANNLACO != 0 ? request.EPCCANNLACO : war.Plan()?.Id ?? 0;
            SC_GetGuildWarBossrushRecordV2 reply = new() { EPCCANNLACO = season, ELEJLKDILCB = request.ELEJLKDILCB };
            if (!request.ELEJLKDILCB && uid != 0)
            {
                IEnumerable<uint> members = guilds.Of(uid) is { } guild ? guild.Members.Keys.Select(m => (uint)m) : [uid];
                var records = members
                    .SelectMany(m => (accountState.Get<List<BossrushRecord>>(m, BossrushHistoryKey) ?? []).Select(r => (Uid: m, Record: r)))
                    .Where(x => season == 0 || x.Record.Season == 0 || x.Record.Season == season)
                    .OrderByDescending(x => x.Record.EndTime)
                    .Take(50);
                foreach (var (member, rec) in records)
                {
                    BDGEEKDJPJE data = new()
                    {
                        BattleId = rec.BattleId,
                        JGAFCKGBLCM = rec.BossrushId != 0 ? rec.BossrushId : rec.StageId,
                        Score = rec.Score,
                        COCHLPMJPOJ = rec.Grade,
                        NNLFNANMFLF = rec.EndTime,
                        Uid = member,
                        EPCCANNLACO = rec.Season != 0 ? rec.Season : season,
                        StartTime = rec.StartTime,
                    };
                    foreach (uint gId in rec.GunIds)
                        data.NDKGOAHEAMJ.Add(new PEIJMOFDLAK { Id = gId, Level = 60 });
                    reply.GHMFCOBBGCF.Add(new HKGEKAJEJEA { PBJAABKNKAP = guilds.Binary(member), Records = data });
                }
            }
            connection.Send(reply);
        }

        private StoryState Story(uint uid) => accountState.Get<StoryState>(uid, StoryKey) ?? new StoryState();
    }

    public sealed class GuildWarChooseHandler(IGuildWarService war, IGuildService guilds) : GuildWarChooseHandlerBase
    {
        private const int Leader = (int)BLPACHOMKPJ.JobLeader;
        private const int Manager = (int)BLPACHOMKPJ.JobManager;

        public override void HandleGuildWarChooseInfoV2(CS_GuildWarChooseInfoV2 request, Connection connection) =>
            connection.Send(war.ChooseInfo(connection.Account?.Uid ?? 0));

        /// <summary>The guild's leader or a manager picks the force of the season, only in the 邀约期 (phase type 1).</summary>
        public override void HandleGuildWarChooseUpdateV2(CS_GuildWarChooseUpdateV2 request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            GuildwarPlanData? plan = war.Plan();
            if (plan is null)
            {
                connection.Refuse(MsgId.MsgCsGuildWarChooseUpdateV2, HNINDAOJCKP.GuildWarInProgress);
                return;
            }
            if (!war.Forces(plan).Any(f => f.Id == request.AELCJIDJPCB))
            {
                connection.Refuse(MsgId.MsgCsGuildWarChooseUpdateV2, HNINDAOJCKP.GuildWarNotChooseForce);
                return;
            }
            HNINDAOJCKP error = HNINDAOJCKP.None;
            guilds.Edit<bool>((all, _) =>
            {
                Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null || guild.Members[uid].Job is not (Leader or Manager))
                {
                    error = guild is null ? HNINDAOJCKP.GuildNotJoin : HNINDAOJCKP.GuildNoAccess;
                    return (false, false);
                }
                guild.WarForce[plan.Id] = new WarChoice { Force = request.AELCJIDJPCB, Uid = uid, Time = Now() };
                return (true, true);
            });
            if (error != HNINDAOJCKP.None)
            {
                connection.Refuse(MsgId.MsgCsGuildWarChooseUpdateV2, error);
                return;
            }
            SC_GuildWarChooseInfoV2 info = war.ChooseInfo(uid);
            SC_GuildWarChooseUpdateV2 reply = new() { EPCCANNLACO = info.EPCCANNLACO, PhaseId = info.PhaseId, AELCJIDJPCB = info.AELCJIDJPCB, MLHNBJOHAHK = info.MLHNBJOHAHK };
            foreach ((uint key, uint value) in info.PCDNOLBEHOM)
                reply.PCDNOLBEHOM[key] = value;
            connection.Send(reply);
            // the other members see the choice at once
            if (guilds.Of(uid) is { } own)
                foreach (uint member in own.Members.Keys.Where(m => m != uid))
                    guilds.SendTo(member, reply);
        }
    }
}
