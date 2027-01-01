using Griffin.Common.Proto;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services;

/// <summary>Evidence from one settled fight. Missing combat data is not a zero.</summary>
internal static class TacticalReport
{
    // In 4.0 the round records are (camp, round). Camp 1 is the player's side.
    // A multi-action unit, assist, counter, and the deployment round (0) must not add turns.
    public static uint? PlayerTurns(StageProgress p)
    {
        uint turns = 0;
        if (p.StageInfo is { } info)
        {
            foreach (var row in info.MCKCAFOPEBN)
                if (row.KGMEBGGOOAM == 1 && row.MCKCAFOPEBN > 0)
                    turns = Math.Max(turns, (uint)row.MCKCAFOPEBN);
            if (info.KGMEBGGOOAM == 1)
                turns = Math.Max(turns, info.HJNNMPEMCEN);
        }

        // Cross-check the player's action stamps, including split result uploads.
        foreach (var action in p.GunActions)
            if (action.MCKCAFOPEBN is { KGMEBGGOOAM: 1, MCKCAFOPEBN: > 0 } stamp)
                turns = Math.Max(turns, (uint)stamp.MCKCAFOPEBN);
        return turns == 0 ? null : turns;
    }

    public static bool Matches(uint stage, StageProgress? p) =>
        p != null && (p.StageInfo?.StcStageId is null or 0 || p.StageInfo.StcStageId == stage);

    private static bool BeforeEnemyTurn(StageProgress p)
    {
        if (p.StageInfo is not { } info || PlayerTurns(p) != 1 ||
            !info.MCKCAFOPEBN.Any(r => r.KGMEBGGOOAM == 1 && r.MCKCAFOPEBN == 1))
            return false;

        return !info.MCKCAFOPEBN.Any(r => r.KGMEBGGOOAM == 2 && r.MCKCAFOPEBN > 0)
            && !p.GunActions.Any(a => a.MCKCAFOPEBN is { KGMEBGGOOAM: 2, MCKCAFOPEBN: > 0 });
    }

    public static bool BossDefeatedBeforeEnemyTurn(StageProgress p) =>
        BeforeEnemyTurn(p) && p.Objects.Values.Any(o =>
            (int)o.Type == 3 && o.KGMEBGGOOAM == 2 && o.FINGOFJFMMN > 0 && o.LNGNOFLIBMJ <= 0);

    public static uint? WreckHits(StageProgress p)
    {
        // 6863401 is the cast, 68634011 its effect. A cast can hit several wrecks.
        // A win in the first friendly turn before any enemy turn excludes this attack.
        if (!p.Objects.Values.Any(o => o.StcId is 68643 or 68644 or 68645 && o.KGMEBGGOOAM == 2
            && o.FINGOFJFMMN > 0 && o.LNGNOFLIBMJ <= 0)) return null;
        if (p.SimweekSkillTriggerCount.Any(s => s.Key is 6863401 or 68634011 && s.Value > 0) ||
            p.GunActions.Any(a => a.Skill?.EIGPIDALBAE is 6863401 or 68634011) ||
            p.Objects.Values.Any(o => o.BuffLevel.TryGetValue(6863401, out uint n) && n > 0))
            return null;
        return BeforeEnemyTurn(p) ? 0u : null;
    }

    // Only invoked for a successful stage. Keep explicit challenge IDs for event,
    // tile and skill checks that cannot be reconstructed from a final snapshot.
    public static HashSet<uint> Stars(ITableService tables, StageData stage, StageProgress? p)
    {
        HashSet<uint> earned = [];
        if (stage.ChallengeList.Count == 0 || !Matches(stage.Id, p) || p is null) return earned;
        earned.UnionWith(p.Challenges.Where(stage.ChallengeList.Contains));
        if (earned.Count == stage.ChallengeList.Count) return earned;

        uint? rounds = PlayerTurns(p);
        var dolls = p.Objects.Values.Where(o => o.KGMEBGGOOAM == 1 && (int)o.Type == 2).ToList();
        var enemies = p.Objects.Values.Where(o => o.KGMEBGGOOAM == 2 && (int)o.Type == 3
            && o.FINGOFJFMMN > 0 && o.LNGNOFLIBMJ <= 0).ToList();
        bool known = dolls.Count > 0 && dolls.All(o => o.FINGOFJFMMN > 0);
        int lost = dolls.Count(o => o.LNGNOFLIBMJ <= 0);
        foreach (var row in tables.GetTable<StageChallengeData>())
        {
            if (!stage.ChallengeList.Contains(row.Id) || earned.Contains(row.Id)) continue;
            uint? Arg(int n) => row.Args.Count > n && uint.TryParse(row.Args[n], out uint value) ? value : null;
            uint? a = Arg(0), b = Arg(1);
            int defeated = enemies.Count(e => e.StcId == a);
            // Types and argument order from StageChallengeConditionData. For timed
            // kills a win within the limit proves all recorded kills were in time.
            bool met = row.Type switch
            {
                1 => true,
                2 => rounds <= a,
                3 or 44 or 45 => known && lost <= a,
                6 => a > 0 && enemies.Count >= a,
                7 => a > 0 && rounds <= b && enemies.Count >= a,
                8 => a > 0 && rounds == 1 && enemies.Count >= a,
                9 => rounds <= b && defeated > 0,
                20 => b > 0 && defeated >= b,
                37 => b > 0 && rounds <= Arg(2) && defeated >= b,
                _ => false,
            };
            if (met) earned.Add(row.Id);
        }
        return earned;
    }
}
