using Griffin.Common.Proto;
using Griffin.Common.Table;
using static Griffin.GameServer.Services.GuildService;

namespace Griffin.GameServer.Services
{
    /// <summary>Season, phase and forces of the guild war 拓界征途 (V2) from the tables, and the forces chosen by the guilds (R-81).</summary>
    public sealed class GuildWarService(ITableService tables, IGuildService guilds, IGuildWarExploreService explore) : IGuildWarService
    {
        /// <summary>The season running now (GuildwarPlanData columns 3..4); after the last one, the latest stays.</summary>
        public GuildwarPlanData? Plan()
        {
            long now = Now();
            List<GuildwarPlanData> plans = tables.GetTable<GuildwarPlanData>().OrderBy(p => TableFields.I(p, 3)).ToList();
            return plans.FirstOrDefault(p => TableFields.U64(p, 3) <= (ulong)now && (ulong)now < TableFields.U64(p, 4))
                ?? plans.LastOrDefault(p => TableFields.U64(p, 3) <= (ulong)now) ?? plans.FirstOrDefault();
        }

        public GuildwarPhaseData? Phase()
        {
            if (Plan() is not { } plan)
                return null;
            uint number = TableFields.U(plan, 6);
            long now = Now();
            List<GuildwarPhaseData> phases = tables.GetTable<GuildwarPhaseData>().Where(p => TableFields.U(p, 2) == number)
                .OrderBy(p => TableFields.I(p, 5)).ToList();
            return phases.FirstOrDefault(p => TableFields.U64(p, 5) <= (ulong)now && (ulong)now < TableFields.U64(p, 6))
                ?? phases.LastOrDefault(p => TableFields.U64(p, 5) <= (ulong)now) ?? phases.FirstOrDefault();
        }

        /// <summary>1 邀约期, 2 拓荒期, 3 休整期, 4 征讨期, 5 公示期 (GuildwarPhaseData column 4).</summary>
        public uint PhaseType() => Phase() is { } phase ? TableFields.U(phase, 4) : 0;

        public IReadOnlyList<GuildwarForceData> Forces(GuildwarPlanData plan) =>
            tables.GetTable<GuildwarForceData>().Where(f => TableFields.U(f, 2) == TableFields.U(plan, 8)).ToList();

        /// <summary>For each force of the season: how many guilds chose it, and the last choice (when, who, which guild).</summary>
        public IReadOnlyDictionary<uint, DECPDDBMLKB> ForceCounts(uint plan)
        {
            Dictionary<uint, DECPDDBMLKB> counts = [];
            if (tables.GetTable<GuildwarPlanData>().FirstOrDefault(p => p.Id == plan) is { } row)
                foreach (GuildwarForceData force in Forces(row))
                    counts[force.Id] = new DECPDDBMLKB();
            foreach (Guild guild in guilds.All())
                if (guild.WarForce.TryGetValue(plan, out WarChoice? choice))
                {
                    if (!counts.TryGetValue(choice.Force, out DECPDDBMLKB? count))
                        counts[choice.Force] = count = new DECPDDBMLKB();
                    count.Num++;
                    if (choice.Time >= count.KFALCBEOMPA)
                    {
                        count.KFALCBEOMPA = choice.Time;
                        count.Uid = choice.Uid;
                        count.Name = guild.Name;
                    }
                }
            return counts;
        }

        public uint ForceOf(uint uid, uint plan) => guilds.Of(uid) is { } guild && guild.WarForce.TryGetValue(plan, out WarChoice? choice) ? choice.Force : 0;

        /// <summary>
        /// The choice screen of the capture: own force (3, and 4 the force the guild fights for), how many guilds chose each force (5), the guild's
        /// reputation with its force (6 = the exploration points of its members), what the guild's members found exploring (7, see
        /// <see cref="Finds"/>) and the base multipliers of the four kinds of points (10, 10000 = x1).
        /// </summary>
        public SC_GuildWarChooseInfoV2 ChooseInfo(uint uid)
        {
            uint plan = Plan()?.Id ?? 0;
            uint force = ForceOf(uid, plan);
            SC_GuildWarChooseInfoV2 reply = new() { EPCCANNLACO = plan, PhaseId = Phase()?.Id ?? 0, AELCJIDJPCB = force, MLHNBJOHAHK = force };
            foreach ((uint id, DECPDDBMLKB count) in ForceCounts(plan))
                reply.PCDNOLBEHOM[id] = count.Num;
            if (force != 0 && guilds.Of(uid) is { } guild)
                reply.DPBEBMJHFLO[force] = (uint)guild.Members.Keys.Sum(m => (long)explore.TotalPoints((uint)m, plan));
            foreach ((uint item, DECPDDBMLKB find) in Finds(uid))
                reply.MPBPMJOCFFM[item] = find;
            for (uint kind = 1; kind <= 4; kind++)
                reply.LHCJFEJKJHN[kind] = 10000;
            return reply;
        }

        /// <summary>What the members of the player's guild (or the player alone) gathered in their explorations: item → total, last time, finder.</summary>
        public IReadOnlyDictionary<uint, DECPDDBMLKB> Finds(uint uid)
        {
            Dictionary<uint, DECPDDBMLKB> finds = [];
            IEnumerable<uint> members = guilds.Of(uid) is { } guild ? guild.Members.Keys.Select(m => (uint)m) : [uid];
            foreach (uint member in members)
                foreach (GuildWarExploreService.Record record in explore.History(member))
                    foreach ((uint item, uint num) in record.Rewards)
                    {
                        if (!finds.TryGetValue(item, out DECPDDBMLKB? find))
                            finds[item] = find = new DECPDDBMLKB();
                        find.Num += num;
                        if (record.Time >= find.KFALCBEOMPA)
                        {
                            find.KFALCBEOMPA = record.Time;
                            find.Uid = member;
                            find.Name = guilds.Name(member);
                        }
                    }
            return finds;
        }
    }

    public interface IGuildWarService : IGameService
    {
        GuildwarPlanData? Plan();
        GuildwarPhaseData? Phase();
        uint PhaseType();
        IReadOnlyList<GuildwarForceData> Forces(GuildwarPlanData plan);
        IReadOnlyDictionary<uint, DECPDDBMLKB> ForceCounts(uint plan);
        uint ForceOf(uint uid, uint plan);
        SC_GuildWarChooseInfoV2 ChooseInfo(uint uid);
        IReadOnlyDictionary<uint, DECPDDBMLKB> Finds(uint uid);
    }
}
