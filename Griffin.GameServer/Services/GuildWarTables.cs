using System.Collections.Concurrent;
using System.Globalization;
using Griffin.GameServer.Services.Darkov;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Lazy-cached, O(1) lookup indices over all GuildWar V2 (拓界征途) <c>.bytes</c> tables backed by <see cref="RawTables"/>.
    /// Eliminates repeated full-table linear scans and per-request <c>ToDictionary()</c> allocations on hot board/district paths,
    /// while using duplicate-safe <c>TryAdd</c> indexing so future client table updates cannot throw on duplicate keys.
    /// </summary>
    public static class GuildWarTables
    {
        public readonly record struct BattleSupplyTier(double From, double To, bool Won, uint Cost);

        private static Dictionary<uint, PbMsg> IndexById(string table, int idField = 1)
        {
            Dictionary<uint, PbMsg> map = [];
            foreach (PbMsg row in RawTables.Rows(table))
            {
                uint id = (uint)row.U(idField);
                if (id != 0)
                    map.TryAdd(id, row);
            }
            return map;
        }

        private static Dictionary<uint, IReadOnlyList<PbMsg>> GroupBy(string table, int keyField, int orderField = 0)
        {
            Dictionary<uint, List<PbMsg>> grouped = [];
            foreach (PbMsg row in RawTables.Rows(table))
            {
                uint key = (uint)row.U(keyField);
                if (!grouped.TryGetValue(key, out List<PbMsg>? list))
                    grouped[key] = list = [];
                list.Add(row);
            }
            Dictionary<uint, IReadOnlyList<PbMsg>> result = new(grouped.Count);
            foreach ((uint key, List<PbMsg> list) in grouped)
                result[key] = orderField > 0 ? list.OrderBy(r => r.U(orderField)).ToList() : list;
            return result;
        }

        // ---- core value & season tables ------------------------------------------------------------------

        private static readonly Lazy<PbMsg?> ValueRowLazy = new(() => RawTables.Rows("GuildwarValueData").FirstOrDefault());
        private static readonly Lazy<IReadOnlyList<PbMsg>> PlansLazy = new(() => RawTables.Rows("GuildwarPlanData").ToList());
        private static readonly Lazy<Dictionary<uint, PbMsg>> PlansByIdLazy = new(() => IndexById("GuildwarPlanData"));

        public static PbMsg? Value() => ValueRowLazy.Value;

        public static uint ValueOf(int field, uint fallback) =>
            Value() is { } v && v.U(field) is var x and > 0 ? (uint)x : fallback;

        public static PbMsg? Plan(uint id) => PlansByIdLazy.Value.GetValueOrDefault(id);

        public static PbMsg? PlanOrLast(uint season) =>
            PlansByIdLazy.Value.GetValueOrDefault(season) ?? (PlansLazy.Value.Count > 0 ? PlansLazy.Value[^1] : null);

        public static uint SeasonNumOf(uint planId)
        {
            if (Plan(planId) is { } planRow && planRow.U(6) is var s and > 0)
                return (uint)s;
            return planId >= 10000 ? planId - 10000 : 3u;
        }

        // ---- exploration board tables --------------------------------------------------------------------

        private static readonly Lazy<Dictionary<uint, PbMsg>> AreasLazy = new(() => IndexById("GuildwarAreaData"));
        private static readonly Lazy<Dictionary<uint, PbMsg>> MonstersLazy = new(() => IndexById("GuildwarMonsterData"));
        private static readonly Lazy<Dictionary<uint, IReadOnlyList<ulong>>> MonsterSeqLazy = new(() =>
        {
            Dictionary<uint, IReadOnlyList<ulong>> map = [];
            foreach (PbMsg row in RawTables.Rows("GuildwarMonsterSequenceData"))
            {
                uint id = (uint)row.U(1);
                if (id != 0)
                    map.TryAdd(id, row.Nums(3));
            }
            return map;
        });

        private static readonly Lazy<IReadOnlyList<BattleSupplyTier>> SupplyTiersLazy = new(() =>
        {
            List<BattleSupplyTier> tiers = [];
            foreach (PbMsg row in RawTables.Rows("GuildwarBattleSupplyData"))
            {
                string[] range = row.Str(4).Split(':');
                if (range.Length == 2
                    && double.TryParse(range[0], CultureInfo.InvariantCulture, out double from)
                    && double.TryParse(range[1], CultureInfo.InvariantCulture, out double to))
                    tiers.Add(new BattleSupplyTier(from, to, row.U(5) == 1, (uint)row.U(6)));
            }
            return tiers;
        });

        private static readonly Lazy<Dictionary<uint, IReadOnlyList<PbMsg>>> MapPointsLazy = new(() => GroupBy("GuildwarMapData", 2, 3));
        private static readonly Lazy<IReadOnlyList<PbMsg>> Type1MapEventsLazy = new(() =>
            RawTables.Rows("GuildwarMapEventData").Where(r => r.U(2) == 1).ToList());
        private static readonly ConcurrentDictionary<uint, IReadOnlyList<PbMsg>> ReinforcementsByMap = new();

        private static readonly Lazy<Dictionary<uint, PbMsg>> PointTypesLazy = new(() => IndexById("GuildwarPointTypeData"));
        private static readonly Lazy<Dictionary<uint, IReadOnlyList<uint>>> PointTypeBuffsByTypeLazy = new(() =>
        {
            Dictionary<uint, IReadOnlyList<uint>> map = [];
            foreach (PbMsg row in RawTables.Rows("GuildwarPointTypeData"))
            {
                uint type = (uint)row.U(6);
                if (type == 0) continue;
                List<uint> buffs = row.Nums(17).Select(x => (uint)x).Where(x => x != 0).ToList();
                if (buffs.Count > 0)
                    map.TryAdd(type, buffs);
            }
            return map;
        });
        private static readonly Lazy<IReadOnlyList<PbMsg>> ResourcePointTypesLazy = new(() =>
            RawTables.Rows("GuildwarPointTypeData").Where(r => r.U(6) == 20).ToList());
        private static readonly ConcurrentDictionary<uint, IReadOnlyList<PbMsg>> ResourcePointTypesBySeq = new();

        private static readonly Lazy<Dictionary<uint, uint>> ResourceScoresLazy = new(() =>
        {
            Dictionary<uint, uint> map = [];
            foreach (PbMsg row in RawTables.Rows("GuildwarResourceData"))
            {
                uint id = (uint)row.U(1);
                if (id != 0)
                    map.TryAdd(id, (uint)row.U(8));
            }
            return map;
        });
        private static readonly Lazy<HashSet<uint>> ValidResourcesLazy = new(() => [.. ResourceScoresLazy.Value.Keys]);

        private static readonly Lazy<Dictionary<uint, PbMsg>> ResourceEventsLazy = new(() => IndexById("GuildwarResourceEventData"));
        private static readonly Lazy<Dictionary<uint, PbMsg>> BuffsLazy = new(() => IndexById("GuildwarBuffData"));

        public static PbMsg? Area(uint id) => AreasLazy.Value.GetValueOrDefault(id);
        public static PbMsg? Monster(uint id) => MonstersLazy.Value.GetValueOrDefault(id);
        public static IReadOnlyList<ulong> MonsterSequence(uint id) => MonsterSeqLazy.Value.GetValueOrDefault(id) ?? [];
        public static IReadOnlyList<BattleSupplyTier> BattleSupplyTiers => SupplyTiersLazy.Value;
        public static IReadOnlyList<PbMsg> MapPoints(uint mapId) => MapPointsLazy.Value.GetValueOrDefault(mapId) ?? [];

        public static IReadOnlyList<PbMsg> ReinforcementEvents(uint mapId) =>
            ReinforcementsByMap.GetOrAdd(mapId, static m =>
            {
                string prefix = m.ToString();
                return Type1MapEventsLazy.Value.Where(r => r.U(1).ToString().StartsWith(prefix)).ToList();
            });

        public static PbMsg? PointType(uint id) => PointTypesLazy.Value.GetValueOrDefault(id);
        public static IReadOnlyList<uint> PointTypeBuffs(uint type) => PointTypeBuffsByTypeLazy.Value.GetValueOrDefault(type) ?? [];

        public static IReadOnlyList<PbMsg> ResourcePointTypesForSeq(uint seq) =>
            ResourcePointTypesBySeq.GetOrAdd(seq, static s =>
            {
                List<PbMsg> matched = ResourcePointTypesLazy.Value
                    .Where(r => r.U(7) == s + 1 || r.U(1) == s + 4)
                    .ToList();
                return matched.Count > 0 ? matched : ResourcePointTypesLazy.Value;
            });

        public static IReadOnlyDictionary<uint, uint> ResourceScores => ResourceScoresLazy.Value;
        public static IReadOnlySet<uint> ValidResources => ValidResourcesLazy.Value;
        public static PbMsg? ResourceEvent(uint id) => ResourceEventsLazy.Value.GetValueOrDefault(id);
        public static PbMsg? Buff(uint id) => BuffsLazy.Value.GetValueOrDefault(id);

        // ---- force, reputation & support tables ----------------------------------------------------------

        private static readonly Lazy<Dictionary<uint, PbMsg>> ForcesLazy = new(() => IndexById("GuildwarForceData"));
        private static readonly Lazy<Dictionary<uint, IReadOnlyList<PbMsg>>> ForcesByGroupLazy = new(() => GroupBy("GuildwarForceData", 2, 1));
        private static readonly Lazy<Dictionary<uint, IReadOnlyList<PbMsg>>> ForceRepLazy = new(() => GroupBy("GuildwarForceReputationData", 2, 3));
        private static readonly Lazy<Dictionary<uint, uint>> SupportGroupsLazy = new(() =>
        {
            Dictionary<uint, uint> map = [];
            foreach (PbMsg row in RawTables.Rows("SupportData"))
            {
                uint id = (uint)row.U(1);
                if (id != 0)
                    map.TryAdd(id, (uint)row.U(12));
            }
            return map;
        });
        private static readonly Lazy<Dictionary<(uint Group, uint Level), PbMsg>> SupportSkillsLazy = new(() =>
        {
            Dictionary<(uint, uint), PbMsg> map = [];
            foreach (PbMsg row in RawTables.Rows("SupportSkillGroupData"))
                map.TryAdd(((uint)row.U(2), (uint)row.U(3)), row);
            return map;
        });

        public static PbMsg? Force(uint id) => id == 0 ? null : ForcesLazy.Value.GetValueOrDefault(id);

        public static IReadOnlyList<PbMsg> ForcesByGroup(uint group) => ForcesByGroupLazy.Value.GetValueOrDefault(group) ?? [];

        public static IReadOnlyList<PbMsg> ForceReputationRows(uint force) => ForceRepLazy.Value.GetValueOrDefault(force) ?? [];

        public static uint SupportSkillGroup(uint supportId) => SupportGroupsLazy.Value.GetValueOrDefault(supportId);

        public static PbMsg? SupportSkillRow(uint groupId, uint level) =>
            groupId == 0
                ? null
                : SupportSkillsLazy.Value.GetValueOrDefault((groupId, level))
                  ?? SupportSkillsLazy.Value.GetValueOrDefault((groupId, 1u));

        // ---- district, quests, rewards, story & info tables ----------------------------------------------

        private static readonly Lazy<Dictionary<uint, IReadOnlyList<PbMsg>>> DailyQuestsByGroupLazy = new(() => GroupBy("GuildwarSinglequestDailyData", 3, 4));
        private static readonly Lazy<Dictionary<uint, PbMsg>> SingleQuestsLazy = new(() => IndexById("GuildwarSinglequestData"));
        private static readonly Lazy<Dictionary<uint, PbMsg>> DistrictTasksLazy = new(() => IndexById("GuildwarDistrictTaskData"));
        private static readonly Lazy<IReadOnlyList<PbMsg>> AllIndividualRewardsLazy = new(() =>
            RawTables.Rows("GuildwarIndividualrewardData").OrderBy(r => r.U(1)).ToList());
        private static readonly Lazy<Dictionary<uint, IReadOnlyList<PbMsg>>> IndividualRewardsByGroupLazy = new(() =>
            GroupBy("GuildwarIndividualrewardData", 3, 1));

        private static readonly Lazy<(Dictionary<uint, IReadOnlyList<uint>> PhasesByGroup, Dictionary<(uint Group, uint Force, uint Phase), PbMsg> Exact, Dictionary<uint, PbMsg> ByPhase)> ForceTargetsLazy = new(() =>
        {
            Dictionary<uint, SortedSet<uint>> phases = [];
            Dictionary<(uint, uint, uint), PbMsg> exact = [];
            Dictionary<uint, PbMsg> byPhase = [];
            foreach (PbMsg row in RawTables.Rows("GuildwarForceTargetData"))
            {
                uint sg = (uint)row.U(4);
                uint force = (uint)row.U(5);
                uint ph = (uint)row.U(6);
                if (!phases.TryGetValue(sg, out SortedSet<uint>? set))
                    phases[sg] = set = [];
                set.Add(ph);
                exact.TryAdd((sg, force, ph), row);
                byPhase.TryAdd(ph, row);
            }
            Dictionary<uint, IReadOnlyList<uint>> phaseLists = new(phases.Count);
            foreach ((uint sg, SortedSet<uint> set) in phases)
                phaseLists[sg] = set.ToList();
            return (phaseLists, exact, byPhase);
        });

        private static readonly Lazy<Dictionary<uint, IReadOnlyList<PbMsg>>> StoriesBySeasonLazy = new(() => GroupBy("GuildwarStoryData", 2));
        private static readonly ConcurrentDictionary<uint, IReadOnlyList<uint>> UnlockedInfosBySeason = new();

        public static IReadOnlyList<PbMsg> DailyQuestRows(uint seasonGroup) =>
            DailyQuestsByGroupLazy.Value.GetValueOrDefault(seasonGroup) ?? [];

        public static PbMsg? SingleQuest(uint id) => SingleQuestsLazy.Value.GetValueOrDefault(id);

        public static PbMsg? DistrictTask(uint id) => DistrictTasksLazy.Value.GetValueOrDefault(id);

        public static IReadOnlyList<PbMsg> IndividualRewards(uint seasonGroup) =>
            IndividualRewardsByGroupLazy.Value.TryGetValue(seasonGroup, out IReadOnlyList<PbMsg>? rows) && rows.Count > 0
                ? rows
                : AllIndividualRewardsLazy.Value;

        public static IReadOnlyList<uint> ActivePhases(uint seasonGroup) =>
            ForceTargetsLazy.Value.PhasesByGroup.GetValueOrDefault(seasonGroup) ?? [];

        public static PbMsg? ForceTarget(uint seasonGroup, uint force, uint phaseId) =>
            ForceTargetsLazy.Value.Exact.GetValueOrDefault((seasonGroup, force, phaseId))
            ?? ForceTargetsLazy.Value.ByPhase.GetValueOrDefault(phaseId);

        public static IReadOnlyList<PbMsg> SeasonStories(uint seasonNum) =>
            StoriesBySeasonLazy.Value.GetValueOrDefault(seasonNum) ?? [];

        public static IReadOnlyList<uint> SeasonUnlockedInfos(uint seasonNum) =>
            UnlockedInfosBySeason.GetOrAdd(seasonNum, static s =>
            {
                HashSet<uint> seasonGroups = RawTables.Rows("GuildwarInformationGroupData")
                    .Where(r => r.U(6) == s)
                    .Select(r => (uint)r.U(1))
                    .ToHashSet();
                SortedSet<uint> infos = [];
                foreach (PbMsg row in RawTables.Rows("GuildwarInformationData"))
                {
                    uint id = (uint)row.U(1);
                    uint grp = (uint)row.U(3);
                    if (id != 0 && (seasonGroups.Contains(grp) || (id / 10000 == s)))
                        infos.Add(id);
                }
                return infos.ToList();
            });
    }
}
