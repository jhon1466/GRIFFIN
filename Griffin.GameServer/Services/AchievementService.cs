using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The achievements the client uses as UNLOCK CONDITIONS. <c>ChapterData</c> column 16 (and about sixty other places of the client)
    /// lists achievement ids; the client asks its Quest counters of type Achievement whether the id is complete, i.e. whether the
    /// id is a key of the <c>rewards</c> map (value = reward already taken). With no achievements reported, every chapter that
    /// needs the clearing of the previous one (chapter 2, the hard chapters...) and every past-activity story stayed locked
    /// ("未解锁") although the stage the condition names was cleared. ASSUMPTION A-44: only the conditions the server can know
    /// are reported (commander level; stage cleared, see <c>scripts/gen-achievements.py</c>); the rest (gun levels, logins...) has no
    /// progress here and stays incomplete.
    /// </summary>
    public interface IAchievementService : IGameService
    {
        /// <summary>The achievements of the account that are complete: id -> reward taken (true also when there is no reward).</summary>
        IReadOnlyDictionary<uint, bool> Completed(uint uid);

        /// <summary>The Achievement counters (completed ids and their progress) the client expects in <c>SC_QuestCount</c>/<c>SC_CountSection</c>.</summary>
        CommonQuestCounters Counters(uint uid);

        /// <summary>The counters of the achievements complete now that were not in <paramref name="before"/>; null when there is none.</summary>
        CommonQuestCounters? NewlyCompleted(uint uid, IReadOnlyDictionary<uint, bool> before);

        /// <summary>Takes the reward of every complete, not yet taken achievement of <paramref name="ids"/>; returns the ids taken.</summary>
        List<uint> Claim(uint uid, IEnumerable<uint> ids, List<IMessage> messages);
    }

    public sealed class AchievementService(
        ITableService tableService,
        IAccountStateService accountState,
        IRewardService rewardService,
        IGunService gunService,
        IInventoryService inventoryService,
        IPlayerLevelService playerLevel) : IAchievementService
    {
        private const string ClaimedKey = "achievement.claimed";

        private Dictionary<uint, IReadOnlyList<(uint Item, uint Count)>>? rewards;

        private Dictionary<uint, IReadOnlyList<(uint Item, uint Count)>> Rewards()
        {
            if (rewards is not null)
                return rewards;

            Dictionary<uint, IReadOnlyList<(uint, uint)>> map = [];
            foreach (AchievementDetailData row in tableService.GetTable<AchievementDetailData>())
            {
                IReadOnlyList<(uint, uint)> reward = TableFields.Map(row, 9).Where(p => p.Value > 0).ToList();
                if (reward.Count > 0)
                    map[row.Id] = reward;
            }

            return rewards = map;
        }

        private static IReadOnlyList<(uint Id, uint Gun, uint Level)>? gunLevelConditions;

        /// <summary>
        /// Doll level achievements ("人形升至N级" of the talent tree, "<doll>升级至N解锁" of the dormitory poses), read from the tables loaded NOW,
        /// the same rule as <c>scripts/gen-achievements.py</c>. The generated list only knew the dolls of its tables: a doll added by an update
        /// (1090 Lisbet, client 4.0.5171) had no conditions, and its talent tree, poses and second weapon slot stayed locked at any level (R-72).
        /// </summary>
        private static readonly object GunLevelLock = new();

        private IReadOnlyList<(uint Id, uint Gun, uint Level)> GunLevelConditions() => GunLevelConditions(tableService);

        /// <summary>Reading the text tables takes seconds: <see cref="AchievementWarmup"/> calls this when the server starts.</summary>
        internal static IReadOnlyList<(uint Id, uint Gun, uint Level)> GunLevelConditions(ITableService tableService)
        {
            if (gunLevelConditions is not null)
                return gunLevelConditions;
            lock (GunLevelLock)
                return gunLevelConditions ??= ReadGunLevelConditions(tableService);
        }

        private static IReadOnlyList<(uint Id, uint Gun, uint Level)> ReadGunLevelConditions(ITableService tableService)
        {

            HashSet<(uint, uint, uint)> set = [.. AchievementConditions.GunLevels];
            try
            {
                // the ladders are numbered by SERIES (4 SSS NN); SquadTalentGroupData column 5 names the series of a tree, SquadTalentGunData column 8 the tree of a doll
                Dictionary<uint, HashSet<uint>> treeSeries = [];
                foreach (IMessage point in tableService.GetTable<SquadTalentGroupData>())
                    if (TableFields.U(point, 5) is var cond and not 0)
                    {
                        uint tree = TableFields.U(point, 1) / 1000000;
                        if (!treeSeries.TryGetValue(tree, out HashSet<uint>? series))
                            treeSeries[tree] = series = [];
                        series.Add(cond / 100 % 1000);
                    }
                Dictionary<uint, List<uint>> seriesOwner = [];
                foreach (IMessage gun in tableService.GetTable<SquadTalentGunData>())
                    foreach (uint series in treeSeries.GetValueOrDefault(TableFields.U(gun, 8)) ?? [])
                    {
                        if (!seriesOwner.TryGetValue(series, out List<uint>? owners))
                            seriesOwner[series] = owners = [];
                        owners.Add(TableFields.U(gun, 1));
                    }

                List<(uint Id, long Text)> rows = [];
                foreach (AchievementDetailData row in tableService.GetTable<AchievementDetailData>())
                    if (row.Id is >= 400000 and <= 499999 && AchievementDetailData.Descriptor.FindFieldByNumber(6)?.Accessor.GetValue(row) is IMessage text)
                        rows.Add((row.Id, (long)TableFields.U64(text, 1)));
                HashSet<long> wanted = rows.Select(r => r.Text).ToHashSet();
                Dictionary<long, string> texts = tableService.GetTable<LangPackageTableCnData>().Where(r => wanted.Contains(r.Id))
                    .GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Content);

                foreach ((uint id, long textId) in rows)
                {
                    string t = System.Text.RegularExpressions.Regex.Replace(texts.GetValueOrDefault(textId) ?? "", "<[^>]+>", "").Trim();
                    if (System.Text.RegularExpressions.Regex.Match(t, @"^人形升至(\d+)级$") is { Success: true } ladder)
                    {
                        uint level = uint.Parse(ladder.Groups[1].Value);
                        foreach (uint gun in seriesOwner.GetValueOrDefault(id / 100 % 1000) ?? [1000 + id / 100 % 1000])
                            set.Add((id, gun, level));
                    }
                    else if (System.Text.RegularExpressions.Regex.Match(t, @"^.+升级至(\d+)解锁$") is { Success: true } pose)
                        set.Add((id, id / 10 % 10000, uint.Parse(pose.Groups[1].Value)));
                }
            }
            catch (Exception)
            {
                // a table whose columns moved keeps the generated list
            }

            return set.ToList();
        }

        internal static HashSet<uint> ClearedStages(Dictionary<string, StageRecord> records)
        {
            HashSet<uint> cleared = [];
            foreach ((string key, StageRecord record) in records)
                if (record.FirstPassTime != 0 && uint.TryParse(key, out uint id))
                    cleared.Add(id);
            foreach ((uint stageId, _, _) in Handlers.StageHandler.ActiveClearedStages)
                cleared.Add(stageId);
            return cleared;
        }

        private Dictionary<uint, uint> CompleteProgress(uint uid)
        {
            // id -> progress shown by the client (the commander level, or 1 stage)
            uint accountLevel = playerLevel.GetLevel(uid);
            Dictionary<uint, uint> done = [];
            foreach ((uint id, uint level) in AchievementConditions.Levels)
                if (accountLevel >= level)
                    done[id] = accountLevel;

            // "人形升至N级": the talent tree (Mind Spiral) of a character asks its level ladder; an owned character completes every step up to its level
            Dictionary<uint, int> owned = gunService.GetPlayerGuns(uid).GroupBy(g => g.GunId).ToDictionary(g => g.Key, g => g.Max(x => x.Level));
            foreach ((uint id, uint gun, uint level) in GunLevelConditions())
                if (owned.TryGetValue(gun, out int have) && have >= level)
                    done[id] = (uint)have;

            // Command-center backgrounds (CommandBackgroundData column 7: 43001..43006 for the 3D scenes, 44xxx, 70000.., 71xxx):
            // 3056 (43001, default command room) has no character/costume requirement; rows with GunId (col 12) unlock when that character is owned,
            // and rows with ClothesId (col 15) unlock when that skin is owned.
            HashSet<uint> ownedCostumes = inventoryService.GetPlayerInventory<CostumeEntity>(uid).Select(c => c.CostumeId).ToHashSet();
            bool fresh = FreshStartOptions.IsEnabled;
            foreach (CommandBackgroundData background in tableService.GetTable<CommandBackgroundData>())
            {
                if (background.Args == 0)
                    continue;
                if (fresh && background.GunId == 0 && background.ClothesId == 0 && background.Id != 1001)
                    continue;
                if (background.GunId != 0 && !owned.ContainsKey(background.GunId))
                    continue;
                if (background.ClothesId != 0 && !ownedCostumes.Contains(background.ClothesId))
                    continue;
                done[background.Args] = 1;
            }

            // Dormitory / character-obtain unlock achievements on GunData column 60 (44xxx, 46034): 24+ dolls are not in CommandBackgroundData
            foreach (GunData gun in tableService.GetTable<GunData>())
                if (owned.ContainsKey(gun.Id) && TableFields.U(gun, 60) is var obtainAch and not 0)
                    done[obtainAch] = 1;

            HashSet<uint> cleared = ClearedStages(accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? []);
            foreach ((uint id, uint[] stages) in AchievementConditions.Stages)
                if (stages.Any(cleared.Contains))
                    done[id] = 1;

            return done;
        }

        public IReadOnlyDictionary<uint, bool> Completed(uint uid)
        {
            HashSet<uint> claimed = accountState.Get<HashSet<uint>>(uid, ClaimedKey) ?? [];
            Dictionary<uint, IReadOnlyList<(uint Item, uint Count)>> reward = Rewards();
            return CompleteProgress(uid).Keys.ToDictionary(id => id, id => claimed.Contains(id) || !reward.ContainsKey(id));
        }

        private static CommonQuestCounters Build(IEnumerable<KeyValuePair<uint, bool>> completed, IReadOnlyDictionary<uint, uint> progress)
        {
            CommonQuestCounters counters = new() { Type = CommonQuestCounters.Types.Type.Achievement };
            foreach ((uint id, bool taken) in completed)
            {
                counters.Rewards[id] = taken;
                counters.JGOJBNHMJJH[id] = progress.GetValueOrDefault(id, 1u);
            }

            return counters;
        }

        public CommonQuestCounters Counters(uint uid) => Build(Completed(uid), CompleteProgress(uid));

        public CommonQuestCounters? NewlyCompleted(uint uid, IReadOnlyDictionary<uint, bool> before)
        {
            IReadOnlyDictionary<uint, bool> now = Completed(uid);
            List<KeyValuePair<uint, bool>> added = now.Where(p => !before.ContainsKey(p.Key)).ToList();
            return added.Count == 0 ? null : Build(added, CompleteProgress(uid));
        }

        public List<uint> Claim(uint uid, IEnumerable<uint> ids, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                HashSet<uint> claimed = accountState.Get<HashSet<uint>>(uid, ClaimedKey) ?? [];
                IReadOnlyDictionary<uint, bool> completed = Completed(uid);
                Dictionary<uint, IReadOnlyList<(uint Item, uint Count)>> reward = Rewards();
                List<uint> taken = [];
                foreach (uint id in ids.Distinct())
                {
                    if (!completed.TryGetValue(id, out bool already) || already || !reward.TryGetValue(id, out IReadOnlyList<(uint Item, uint Count)>? items))
                        continue;

                    foreach ((uint item, uint count) in items)
                        rewardService.Grant(uid, item, checked((int)count), messages);
                    claimed.Add(id);
                    taken.Add(id);
                }

                if (taken.Count > 0)
                    accountState.Set(uid, ClaimedKey, claimed);
                return taken;
            }
        }
    }

    /// <summary>Builds the doll level conditions when the server starts, before any player logs in (R-72).</summary>
    public sealed class AchievementWarmup(ITableService tables) : Microsoft.Extensions.Hosting.BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Run(() => AchievementService.GunLevelConditions(tables), stoppingToken);
    }
}
