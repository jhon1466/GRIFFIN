using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.GameServer.Services.Darkov;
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
            GuildwarPhaseData? current = phases.FirstOrDefault(p => TableFields.U64(p, 5) <= (ulong)now && (ulong)now < TableFields.U64(p, 6));
            // On a private server, never let the season expire into a read-only rest/announcement phase (type 3/5):
            // keep the latest 拓荒期 (phase type 2, e.g. 30004) open so all areas remain playable year-round.
            if (current is not null && TableFields.U(current, 4) is 1 or 2 or 4)
                return current;
            return phases.LastOrDefault(p => TableFields.U(p, 4) == 2)
                ?? current
                ?? phases.LastOrDefault(p => TableFields.U64(p, 5) <= (ulong)now)
                ?? phases.FirstOrDefault();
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

        public uint DefaultForce(uint plan)
        {
            GuildwarPlanData? row = tables.GetTable<GuildwarPlanData>().FirstOrDefault(p => p.Id == plan) ?? Plan();
            if (row is null)
                return 0;
            return Forces(row).OrderBy(f => f.Id).FirstOrDefault()?.Id ?? 0;
        }

        public uint ForceOf(uint uid, uint plan)
        {
            if (plan == 0)
                plan = Plan()?.Id ?? 0;
            Guild? existing = guilds.Of(uid);
            if (existing is null)
                return 0;
            if (existing.WarForce.TryGetValue(plan, out WarChoice? choice) && choice.Force != 0)
                return choice.Force;
            uint fallback = DefaultForce(plan);
            if (fallback != 0)
            {
                guilds.Edit<bool>((all, _) =>
                {
                    if (!all.TryGetValue(existing.Id, out Guild? g) || g.WarForce.ContainsKey(plan))
                        return (false, false);
                    g.WarForce[plan] = new WarChoice { Force = fallback, Uid = uid, Time = Now() };
                    return (true, true);
                });
            }
            return fallback;
        }

        public sealed record ForceSupportInfo(
            uint SkillLevel,
            uint ArrayIntensityBonus,
            IReadOnlyList<JHIKBHEDKHA> Squads,
            IReadOnlyDictionary<uint, uint> Multipliers);

        public static uint DefaultForceId(uint season)
        {
            PbMsg? planRow = RawTables.Rows("GuildwarPlanData").FirstOrDefault(r => r.U(1) == season)
                ?? RawTables.Rows("GuildwarPlanData").LastOrDefault();
            if (planRow is null)
                return 0;
            ulong group = planRow.U(8);
            return RawTables.Rows("GuildwarForceData")
                .Where(r => r.U(2) == group)
                .Select(r => (uint)r.U(1))
                .OrderBy(id => id)
                .FirstOrDefault();
        }

        /// <summary>
        /// Computes the faction's GuildWar armed squads (<c>JHIKBHEDKHA</c>), skill level, array-intensity bonus (effect 41),
        /// and investigation point multipliers (base cols 14/16/18 + unlocked effect 10) from <c>GuildwarForceData</c>,
        /// <c>GuildwarForceReputationData</c>, <c>SupportData</c>, and <c>SupportSkillGroupData</c>.
        /// At reputation 0 for force 30001 (十二局): Lv.1, 1108 (power 1875) + 2301 (power 0), intensity +250,
        /// multipliers {1:10000, 2:11500, 3:12000, 4:13500} — matching official Capture #8 [0170]/[0388] byte-for-byte.
        /// </summary>
        public static ForceSupportInfo BuildForceSupport(uint force, uint reputation)
        {
            PbMsg? forceRow = force == 0 ? null : RawTables.Rows("GuildwarForceData").FirstOrDefault(r => r.U(1) == force);
            Dictionary<uint, uint> mult = new()
            {
                [1] = 10000u,
                [2] = forceRow is not null && forceRow.U(14) is var m2 and > 0 ? (uint)m2 : 10000u,
                [3] = forceRow is not null && forceRow.U(16) is var m3 and > 0 ? (uint)m3 : 10000u,
                [4] = forceRow is not null && forceRow.U(18) is var m4 and > 0 ? (uint)m4 : 10000u,
            };

            uint skillLevel = 1u;
            uint arrayIntensityBonus = 0u;
            if (force != 0)
            {
                ulong cumExp = 0;
                foreach (PbMsg row in RawTables.Rows("GuildwarForceReputationData")
                    .Where(r => r.U(2) == force)
                    .OrderBy(r => r.U(3)))
                {
                    uint lv = (uint)row.U(3);
                    if (lv > 1 && reputation < cumExp)
                        break;
                    uint eff = (uint)row.U(8);
                    string param = row.Str(9);
                    if (eff == 40 && uint.TryParse(param, out uint sl) && sl > skillLevel)
                    {
                        skillLevel = sl;
                    }
                    else if (eff == 41 && uint.TryParse(param, out uint ai))
                    {
                        arrayIntensityBonus += ai;
                    }
                    else if (eff == 10)
                    {
                        string[] parts = param.Split(':');
                        if (parts.Length == 2
                            && uint.TryParse(parts[0], out uint invType)
                            && uint.TryParse(parts[1], out uint add)
                            && mult.ContainsKey(invType))
                            mult[invType] += add;
                    }
                    cumExp += row.U(4);
                }
            }

            List<JHIKBHEDKHA> squads = [];
            if (forceRow is not null)
            {
                var supportGroups = RawTables.Rows("SupportData").ToDictionary(r => (uint)r.U(1), r => (uint)r.U(12));
                var skillRows = RawTables.Rows("SupportSkillGroupData").ToList();
                foreach (uint sid in new[] { (uint)forceRow.U(12), (uint)forceRow.U(30) })
                {
                    if (sid == 0)
                        continue;
                    uint power = 0;
                    if (supportGroups.TryGetValue(sid, out uint grp) && grp != 0)
                    {
                        PbMsg? skillRow = skillRows.FirstOrDefault(r => r.U(2) == grp && r.U(3) == skillLevel)
                            ?? skillRows.FirstOrDefault(r => r.U(2) == grp && r.U(3) == 1);
                        if (skillRow is not null)
                            power = (uint)skillRow.U(14);
                    }
                    squads.Add(new JHIKBHEDKHA { Id = sid, Level = skillLevel, GEKANOCHHJA = power });
                }
            }

            return new ForceSupportInfo(skillLevel, arrayIntensityBonus, squads, mult);
        }

        /// <summary>
        /// The choice screen of the capture: own force (3, and 4 the force the guild fights for), how many guilds chose each force (5), the guild's
        /// reputation with its force (6 = the exploration points of its members), what the guild's members found exploring (7, see
        /// <see cref="Finds"/>), armed squads (9) and multipliers (10, 10000 = x1).
        /// </summary>
        public SC_GuildWarChooseInfoV2 ChooseInfo(uint uid)
        {
            uint plan = Plan()?.Id ?? 0;
            uint force = ForceOf(uid, plan);
            SC_GuildWarChooseInfoV2 reply = new() { EPCCANNLACO = plan, PhaseId = Phase()?.Id ?? 0, AELCJIDJPCB = force, MLHNBJOHAHK = force };
            if (guilds.Of(uid) is not { } guild)
                return reply;
            foreach ((uint id, DECPDDBMLKB count) in ForceCounts(plan))
                reply.PCDNOLBEHOM[id] = count.Num;
            uint reputation = force != 0 ? (uint)guild.Members.Keys.Sum(m => (long)explore.TotalPoints((uint)m, plan)) : 0u;
            if (force != 0)
                reply.DPBEBMJHFLO[force] = reputation;
            foreach ((uint item, DECPDDBMLKB find) in Finds(uid))
                reply.MPBPMJOCFFM[item] = find;

            ForceSupportInfo fs = BuildForceSupport(force, reputation);
            reply.GGJPIBBBILM.AddRange(fs.Squads);
            foreach ((uint invType, uint mult) in fs.Multipliers)
                reply.LHCJFEJKJHN[invType] = mult;
            return reply;
        }

        /// <summary>What the members of the player's guild (or the player alone) gathered in their explorations: valid GuildwarResourceData item → total, last time, finder.</summary>
        public IReadOnlyDictionary<uint, DECPDDBMLKB> Finds(uint uid)
        {
            HashSet<uint> validResources = RawTables.Rows("GuildwarResourceData").Select(r => (uint)r.U(1)).ToHashSet();
            Dictionary<uint, DECPDDBMLKB> finds = [];
            IEnumerable<uint> members = guilds.Of(uid) is { } guild ? guild.Members.Keys.Select(m => (uint)m) : [uid];
            foreach (uint member in members)
                foreach (GuildWarExploreService.Record record in explore.History(member))
                    foreach ((uint item, uint num) in record.Rewards)
                    {
                        if (!validResources.Contains(item))
                            continue;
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
        uint DefaultForce(uint plan);
        SC_GuildWarChooseInfoV2 ChooseInfo(uint uid);
        IReadOnlyDictionary<uint, DECPDDBMLKB> Finds(uint uid);
    }
}
