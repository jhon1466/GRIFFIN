using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.Database.Repositories;
using Griffin.Database.Services;

namespace Griffin.GameServer.Services
{
    public sealed class AvgDuoService(
        IAvgDuoRepository avgDuoRepository,
        IAccountService accountService,
        ITableService tableService) : IAvgDuoService
    {
        // The caller holds the account lock through the corresponding challenge update.
        public bool TryWatch(uint uid, bool branch, IReadOnlyCollection<uint> ids, out HashSet<uint> completed)
        {
            completed = [];
            if (ids.Count == 0)
                return true; // Exiting before a choice sends an empty list.

            var stages = tableService.GetTable<Avg3dDuoStageData>();
            var valid = branch
                ? stages.SelectMany(stage => stage.AFOAOKNKEAN).ToHashSet()
                : stages.Select(stage => stage.Id).ToHashSet();
            if (ids.Any(id => id == 0 || !valid.Contains(id)))
                return false;

            var account = accountService.GetByUid(uid);
            if (account == null)
                return false;

            var saved = account.AvgDuo ??= new AvgDuoEntity();
            var previous = branch ? saved.AvgDuoSubStageIds : saved.AvgDuoMainStageIds;
            var added = ids.Except(previous).ToArray();
            if (added.Length == 0)
                return true;

            var before = CompletedInteractions(saved);
            if (branch)
                saved.AvgDuoSubStageIds = [.. previous, .. added];
            else
                saved.AvgDuoMainStageIds = [.. previous, .. added];
            avgDuoRepository.SaveChanges();
            completed = CompletedInteractions(saved);
            completed.ExceptWith(before);
            return true;
        }

        public HashSet<uint> CompletedInteractions(uint uid) => CompletedInteractions(avgDuoRepository.GetByUid(uid));

        private HashSet<uint> CompletedInteractions(AvgDuoEntity? saved)
        {
            if (saved == null || saved.AvgDuoSubStageIds.Length == 0)
                return [];

            var watched = saved.AvgDuoSubStageIds.ToHashSet();
            var chapters = saved.AvgDuoMainStageIds.ToHashSet();
            var complete = tableService.GetTable<Avg3dDuoStageData>()
                .Where(stage => chapters.Contains(stage.Id) && stage.AFOAOKNKEAN.Count > 0
                    && stage.AFOAOKNKEAN.All(watched.Contains))
                .Select(stage => stage.Id).ToHashSet();

            if (complete.Count == 0)
                return [];

            // Plot column 5 stores "gun:costume". Condition 3622 needs the matching interaction ID.
            var plots = Darkov.RawTables.ById("Avg3DPlotData");
            var pairs = tableService.GetTable<Avg3dDuoPlotData>()
                .Where(plot => plot.NDINCEOKEOA.Count > 0 && plot.NDINCEOKEOA.All(complete.Contains))
                .Select(plot => plots.GetValueOrDefault(plot.PlotId)?.Str(5)).ToHashSet();
            if (pairs.Count == 0)
                return [];

            return tableService.GetTable<LobbyDualInterData>()
                .Where(row => pairs.Contains($"{TableFields.U(row, 6)}:{TableFields.U(row, 12)}"))
                .Select(row => row.Id).ToHashSet();
        }

        public void AddAllAvgDuo(uint accountUid)
        {
            lock (AccountLock.For(accountUid))
            {
                var account = accountService.GetByUid(accountUid)
                    ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");
                var stages = tableService.GetTable<Avg3dDuoStageData>();
                var saved = account.AvgDuo ??= new AvgDuoEntity();
                saved.AvgDuoMainStageIds = stages.Select(stage => stage.Id).ToArray();
                saved.AvgDuoSubStageIds = stages.SelectMany(stage => stage.AFOAOKNKEAN).ToArray();
                avgDuoRepository.SaveChanges();
            }
        }
    }

    public interface IAvgDuoService : IGameService
    {
        bool TryWatch(uint uid, bool branch, IReadOnlyCollection<uint> ids, out HashSet<uint> completed);
        HashSet<uint> CompletedInteractions(uint uid);
        void AddAllAvgDuo(uint accountUid);
    }
}
