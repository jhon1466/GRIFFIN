using System.Text.RegularExpressions;
using Google.Protobuf;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The achievement conditions the server can observe, read from the tables loaded NOW with the rules of <c>scripts/gen-achievements.py</c>
    /// and merged with the generated <see cref="AchievementConditions"/>. The generated list only knew the tables it was made from: after an
    /// update a new doll (1090 Lisbet) had no level ladder (R-72) and the hard campaign chapters asked stages the list did not have, so chapter 2
    /// hard stayed locked with chapter 1 hard at 100% (R-75). Built once when the server starts (<see cref="AchievementWarmup"/>).
    /// </summary>
    public static class LiveAchievementConditions
    {
        public sealed record Conditions(
            IReadOnlyList<(uint Id, uint Level)> Levels,
            IReadOnlyList<(uint Id, uint Gun, uint Level)> GunLevels,
            IReadOnlyList<(uint Id, uint[] Stages)> Stages);

        private static Conditions? loaded;
        private static readonly object Lock = new();

        public static Conditions Get(ITableService tables)
        {
            if (loaded is not null)
                return loaded;
            lock (Lock)
                return loaded ??= Read(tables);
        }

        private static readonly Regex Ladder = new(@"^人形升至(\d+)级$");
        private static readonly Regex Pose = new(@"^.+升级至(\d+)解锁$");
        private static readonly Regex Commander = new(@"^(?:指挥官(?:等级)?达到(\d+)级|指挥官等级(\d+)|等级达到(\d+)级)$");
        private static readonly Regex Stage = new(@"^(?:完成|通关)(?:剧情战役|活动剧情|活动战役)(普通|困难)?([A-Z0-9]+(?:-[A-Z0-9]+)+)$");

        private static Conditions Read(ITableService tables)
        {
            Dictionary<uint, uint> levels = AchievementConditions.Levels.ToDictionary(x => x.Id, x => x.Level);
            HashSet<(uint, uint, uint)> gunLevels = [.. AchievementConditions.GunLevels];
            Dictionary<uint, HashSet<uint>> stages = AchievementConditions.Stages.ToDictionary(x => x.Id, x => x.Stages.ToHashSet());
            try
            {
                // the ladders are numbered by SERIES (4 SSS NN); SquadTalentGroupData column 5 names the series of a tree, SquadTalentGunData column 8 the tree of a doll
                Dictionary<uint, HashSet<uint>> treeSeries = [];
                foreach (IMessage point in tables.GetTable<SquadTalentGroupData>())
                    if (TableFields.U(point, 5) is var cond and not 0)
                    {
                        uint tree = TableFields.U(point, 1) / 1000000;
                        if (!treeSeries.TryGetValue(tree, out HashSet<uint>? series))
                            treeSeries[tree] = series = [];
                        series.Add(cond / 100 % 1000);
                    }
                Dictionary<uint, List<uint>> seriesOwner = [];
                foreach (IMessage gun in tables.GetTable<SquadTalentGunData>())
                    foreach (uint series in treeSeries.GetValueOrDefault(TableFields.U(gun, 8)) ?? [])
                    {
                        if (!seriesOwner.TryGetValue(series, out List<uint>? owners))
                            seriesOwner[series] = owners = [];
                        owners.Add(TableFields.U(gun, 1));
                    }

                Dictionary<string, List<uint>> stagesByName = [];
                foreach (IMessage row in tables.GetTable<StageData>())
                {
                    string name = TableFields.S(row, 3).ToUpperInvariant();
                    if (name.Length == 0)
                        continue;
                    if (!stagesByName.TryGetValue(name, out List<uint>? ids))
                        stagesByName[name] = ids = [];
                    ids.Add(TableFields.U(row, 1));
                }

                List<(uint Id, long Text)> rows = [];
                foreach (AchievementDetailData row in tables.GetTable<AchievementDetailData>())
                {
                    try
                    {
                        if (AchievementDetailData.Descriptor.FindFieldByNumber(6)?.Accessor.GetValue(row) is IMessage text)
                            rows.Add((row.Id, Convert.ToInt64(TableFields.U64(text, 1))));
                    }
                    catch (Exception)
                    {
                        // a row whose column 6 is not a language string is skipped
                    }
                }
                HashSet<long> wanted = rows.Select(r => r.Text).ToHashSet();
                Dictionary<long, string> texts = tables.GetTable<LangPackageTableCnData>().Where(r => wanted.Contains(r.Id))
                    .GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Content);

                foreach ((uint id, long textId) in rows)
                {
                    string t = Regex.Replace(texts.GetValueOrDefault(textId) ?? "", "<[^>]+>", "").Trim();
                    bool dollRange = id is >= 400000 and <= 499999;
                    if (dollRange && Ladder.Match(t) is { Success: true } ladder)
                    {
                        uint level = uint.Parse(ladder.Groups[1].Value);
                        foreach (uint gun in seriesOwner.GetValueOrDefault(id / 100 % 1000) ?? [1000 + id / 100 % 1000])
                            gunLevels.Add((id, gun, level));
                    }
                    else if (dollRange && Pose.Match(t) is { Success: true } pose)
                        gunLevels.Add((id, id / 10 % 10000, uint.Parse(pose.Groups[1].Value)));
                    else if (Commander.Match(t) is { Success: true } commander)
                        levels.TryAdd(id, uint.Parse(commander.Groups.Values.Skip(1).First(g => g.Success).Value));
                    else if (Stage.Match(t) is { Success: true } stage)
                    {
                        string code = stage.Groups[2].Value;
                        // hard campaign stages: HD-1-5 in the older tables, DF-1-5 (10165) since the client 4.0.5171 tables (R-75)
                        string[] names = stage.Groups[1].Value == "困难" && Regex.IsMatch(code, @"^\d+-\d+$") ? ["HD-" + code, "DF-" + code] : [code];
                        foreach (string name in names)
                            if (stagesByName.TryGetValue(name, out List<uint>? ids))
                            {
                                if (!stages.TryGetValue(id, out HashSet<uint>? set))
                                    stages[id] = set = [];
                                set.UnionWith(ids);
                            }
                    }
                }
            }
            catch (Exception ex)
            {
                // a table whose columns moved keeps the generated lists
                Console.Error.WriteLine($"LiveAchievementConditions: {ex.GetType().Name}: {ex.Message}");
            }

            return new Conditions(
                levels.Select(p => (p.Key, p.Value)).ToList(),
                gunLevels.ToList(),
                stages.Select(p => (p.Key, p.Value.OrderBy(s => s).ToArray())).ToList());
        }
    }
}
