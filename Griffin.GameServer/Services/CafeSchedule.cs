using Griffin.Common.Proto;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services;

/// <summary>Single rotation for the calendar, guest dialogue and featured cafe recipe.</summary>
internal static class CafeSchedule
{
    internal const uint SystemId = 20;
    internal const int WeekSeconds = 7 * 86400;

    internal static Plan? Current(ITableService tableService, long now)
    {
        // PlanData column 4 holds Unix seconds. The generated OpenTime is a different field.
        var plans = tableService.GetTable<PlanData>().Where(p => p.System == SystemId)
            .Select(p => (p.Id, Start: p.MNNEDNOKNCE, End: p.CloseTime, Guest: p.Args.FirstOrDefault()))
            .Where(p => p.End >= p.Start).OrderBy(p => p.Start).ToArray();
        if (plans.Length == 0 || now < 0)
            return null;

        // After the last plan, repeat only the final uninterrupted run of full weeks.
        long time = now;
        if (now > plans[^1].End)
        {
            long end = plans[^1].End + 1;
            long first = end;
            for (int i = plans.Length - 1; i >= 0; --i)
            {
                if (plans[i].End != first - 1 || plans[i].Start != first - WeekSeconds)
                    break;
                first = plans[i].Start;
            }
            if (first == end)
                return null;
            time = first + (now - first) % (end - first);
        }

        // Preserve gaps, including weeks whose guest assets have not shipped.
        var plan = plans.LastOrDefault(p => p.Start <= time && time <= p.End);
        if (!HasGuest(tableService, plan.Id, plan.Guest))
            return null;

        long offset = now - time;
        return new Plan
        {
            Id = plan.Id,
            Type = SystemId,
            OpenTime = checked(plan.Start + offset),
            CloseTime = checked(plan.End + offset),
            Args = { plan.Guest }
        };
    }

    private static bool HasGuest(ITableService tables, uint plan, uint guest)
    {
        // The guest gun ID is also the special recipe ID. The two launch plans predate
        // the reverse lookup in column 23 of the recipe.
        if (guest == 0 || !tables.GetTable<LobbyCafeBuffData>().Any(row =>
            row.BuffId == guest && TableFields.U(row, 3) == 2
            && (plan is 200013 or 200014 || TableFields.List(row, 23).Contains(plan))))
            return false;

        var gun = tables.GetTable<LobbyGunData>().FirstOrDefault(g => g.GunId == guest);
        uint plot = gun is null ? 0 : TableFields.U(gun, 6);
        // Some plot columns differ from the generated schema. Only the primary key is needed.
        return plot != 0 && Darkov.RawTables.ById("Avg3DPlotData").ContainsKey(plot);
    }
}
