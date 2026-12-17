using Griffin.Common.Proto;
using Griffin.Common.Table;
using static Griffin.GameServer.Services.GuildService;

namespace Griffin.GameServer.Services
{
    /// <summary>Season, phase and forces of the guild war 拓界征途 (V2) from the tables, and the forces chosen by the guilds (R-81).</summary>
    public sealed class GuildWarService(ITableService tables, IGuildService guilds) : IGuildWarService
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

        public SC_GuildWarChooseInfoV2 ChooseInfo(uint uid)
        {
            uint plan = Plan()?.Id ?? 0;
            SC_GuildWarChooseInfoV2 reply = new() { EPCCANNLACO = plan, PhaseId = Phase()?.Id ?? 0, AELCJIDJPCB = ForceOf(uid, plan) };
            foreach ((uint force, DECPDDBMLKB count) in ForceCounts(plan))
                reply.MPBPMJOCFFM[force] = count;
            return reply;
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
    }
}
