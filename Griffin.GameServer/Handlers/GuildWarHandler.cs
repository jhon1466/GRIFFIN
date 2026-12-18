using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.Common.Table;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;
using static Griffin.GameServer.Services.GuildService;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// The guild war of client 4.0.5171 (拓界征途, the V2 messages), phase 1 (R-81): the season (<c>GuildwarPlanData</c>, columns 3/4 its dates,
    /// 6 its number, 8 its group of forces), its phases (<c>GuildwarPhaseData</c> of that number: 1 邀约期 to choose a force, 2 拓荒期 explore,
    /// 3 休整期, 4 征讨期, 5 公示期), the forces of the season (<c>GuildwarForceData</c> column 2 = the group) and the guild's choice of a force,
    /// made by its leader or a manager during the 邀约期. The story read marks are kept per account.
    /// </summary>
    public sealed class GuildWarHandler(IGuildWarService war, IGuildService guilds, IAccountStateService accountState) : GuildWarHandlerBase
    {
        private const string StoryKey = "guildwar.story.v2";

        private sealed class StoryState
        {
            public HashSet<uint> Stories { get; set; } = [];
            public HashSet<uint> Infos { get; set; } = [];
        }

        public override void HandleGuildWarBaseListV2(CS_GuildWarBaseListV2 request, Connection connection) =>
            connection.Send(new SC_GuildWarBaseListV2());

        public override void HandleGuildWarInformationV2(CS_GuildWarInformationV2 request, Connection connection)
        {
            uint plan = request.EPCCANNLACO != 0 ? request.EPCCANNLACO : war.Plan()?.Id ?? 0;
            SC_GuildWarInformationV2 reply = new() { EPCCANNLACO = plan };
            if (connection.Account is not null)
                reply.MIFEJHLBDHA.AddRange(Story(connection.Account.Uid).Infos);
            foreach ((uint force, DECPDDBMLKB count) in war.ForceCounts(plan))
                reply.MPBPMJOCFFM[force] = count;
            connection.Send(reply);
        }

        public override void HandleGuildWarStoryV2(CS_GuildWarStoryV2 request, Connection connection)
        {
            SC_GuildWarStoryV2 reply = new() { EPCCANNLACO = request.EPCCANNLACO };
            if (connection.Account is not null)
            {
                StoryState state = Story(connection.Account.Uid);
                foreach (uint id in state.Stories)
                    reply.LGNOAHMHJHH[id] = true;
                foreach (uint id in state.Infos)
                    reply.DDIGKNLHJIN[id] = true;
            }
            connection.Send(reply);
        }

        public override void HandleGuildWarReadStoryV2(CS_GuildWarReadStoryV2 request, Connection connection)
        {
            if (connection.Account is not null)
            {
                StoryState state = Story(connection.Account.Uid);
                state.Stories.UnionWith(request.LGNOAHMHJHH);
                state.Infos.UnionWith(request.DDIGKNLHJIN);
                accountState.Set(connection.Account.Uid, StoryKey, state);
            }
            connection.Send(new SC_GuildWarReadStoryV2 { EPCCANNLACO = request.EPCCANNLACO, LGNOAHMHJHH = { request.LGNOAHMHJHH }, DDIGKNLHJIN = { request.DDIGKNLHJIN } });
        }

        /// <summary>The world quests of the season (phase 3 of the plan): official answer before the exploration = the plan and an empty progress block.</summary>
        public override void HandleGuildWarWorldQuestV2(CS_GuildWarWorldQuestV2 request, Connection connection) =>
            connection.Send(new SC_GuildWarWorldQuestV2 { EPCCANNLACO = request.EPCCANNLACO != 0 ? request.EPCCANNLACO : war.Plan()?.Id ?? 0, CLPKCCMNKDI = new OGGODLNBKLN() });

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
            if (plan is null || war.PhaseType() != 1)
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
