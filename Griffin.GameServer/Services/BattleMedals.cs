using Griffin.Common.Proto;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services;

/// <summary>Permanent tactical progress recorded on newly settled victories only.</summary>
internal sealed class BattleMedals
{
    public const string Key = "achievement.tactical.v1";
    public HashSet<uint> Events { get; set; } = [];
    public HashSet<uint> Bosses { get; set; } = [];
    public HashSet<uint> Stages { get; set; } = [];
    public HashSet<uint> Pairs { get; set; } = [];
    public Dictionary<uint, uint> RoundsWon { get; set; } = [];
    public Dictionary<uint, uint> Stars { get; set; } = [];
    public Dictionary<uint, uint> HeroStars { get; set; } = [];
    public Dictionary<uint, uint> DrillGroups { get; set; } = [];
    public uint TotalRounds { get; set; }

    private static uint Plus(uint a, uint b) => (uint)Math.Min((ulong)a + b, uint.MaxValue);

    private static bool InStage(AchievementChallengeClientData row, uint stageId)
    {
        // Every client condition/argument is paired. 28 binds an event to a stage list.
        for (int col = 5; col <= 13; col += 2)
            if (TableFields.U(row, col) == 28 &&
                !TableFields.S(row, col + 1).Split(',').Any(s => uint.TryParse(s, out uint id) && id == stageId))
                return false;
        return true;
    }

    public void Record(ITableService tables, StageData stage, StageProgress result, uint clearedBoss, bool heroic)
    {
        uint stageId = stage.Id;
        if (!TacticalReport.Matches(stageId, result)) return;
        if (clearedBoss != 0) Bosses.Add(clearedBoss);
        Stages.Add(stageId);
        if (result.NonRepeatAchievements.Count != 0)
        {
            var reported = result.NonRepeatAchievements.ToHashSet();
            foreach (var row in tables.GetTable<AchievementChallengeClientData>())
                if (reported.Contains(row.Id) && InStage(row, stageId))
                    Events.Add(row.Id);
        }
        if (TacticalReport.PlayerTurns(result) is uint turns)
        {
            TotalRounds = Plus(TotalRounds, turns);
            // Only the 8+ and 12+ buckets are needed in this build.
            foreach (uint limit in new uint[] { 8, 12 })
                if (turns >= limit) RoundsWon[limit] = Plus(RoundsWon.GetValueOrDefault(limit), 1);
        }
        if (stage.RecommandedPlayerlevel >= 60 &&
            result.Objects.Values.Count(o => (int)o.Type == 2 && o.KGMEBGGOOAM == 1) == 2)
            Pairs.Add(stageId);

        if (stage.ChallengeList.Count == 0) return;
        var earned = TacticalReport.Stars(tables, stage, result);
        uint bits = 0;
        for (int i = 0; i < stage.ChallengeList.Count && i < 32; i++)
            if (earned.Contains(stage.ChallengeList[i])) bits |= 1u << i;
        if (bits == 0) return;
        if (heroic && TableFields.U(stage, 20) == 14)
            HeroStars[stageId] = HeroStars.GetValueOrDefault(stageId) | bits;

        if (TableFields.U(stage, 20) != 50) return;
        if (!DrillGroups.TryGetValue(stageId, out uint group))
        {
            var ids = tables.GetTable<UniteStageData>().Where(r => TableFields.U(r, 3) == stageId)
                .Select(r => TableFields.U(r, 1)).ToHashSet();
            group = tables.GetTable<UniteRotateMissionData>().Where(m => TableFields.List(m, 4).Any(ids.Contains))
                .Select(m => TableFields.U(m, 3)).FirstOrDefault();
            if (group is not (201 or 202)) return;
            DrillGroups[stageId] = group;
        }
        Stars[stageId] = Stars.GetValueOrDefault(stageId) | bits;
    }

    public uint Count(AchievementChallengeDetailData detail)
    {
        uint arg = (uint)Math.Max(0, detail.ConditionArg0);
        return detail.Reward switch
        {
            3502 when Events.Contains(arg) => 1,
            207 when Stages.Contains(arg) => 1,
            3007 => (uint)Bosses.Count,
            3515 => TotalRounds,
            3518 => RoundsWon.GetValueOrDefault(arg),
            3519 when detail.ConditionArg1 == 60 && detail.ConditionArg2 == 2 => (uint)Pairs.Count,
            3005 => DrillStars(202),
            3006 => DrillStars(201),
            3030 => (uint)HeroStars.Values.Sum(System.Numerics.BitOperations.PopCount),
            _ => 0,
        };
    }

    private uint DrillStars(uint group) => (uint)Stars.Where(s => DrillGroups.GetValueOrDefault(s.Key) == group)
        .Sum(s => System.Numerics.BitOperations.PopCount(s.Value));
}
