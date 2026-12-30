using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.GameServer.Services;
using Serilog;

namespace Griffin.GameServer.Handlers
{
    public sealed class ChapterHandler(
        ITableService tableService,
        IAccountStateService accountState,
        IRewardService rewardService) : ChapterHandlerBase
    {
        private const string ClaimedStateKey = "chapter.rewards.claimed";

        public override void HandleChapters(CS_Chapters request, Connection connection)
        {
            var chapters = new SC_Chapters();
            // chapters the player put in heroic mode (Chapter field 7): without it the list switched them back to normal (A-283)
            HashSet<uint> heroic = connection.Account is { } owner
                ? accountState.Get<HashSet<uint>>(owner.Uid, HeroModeHandler.StateKey) ?? []
                : [];
            // Chapter field 3 holds the reward tiers already claimed (1..3; official capture: [1, 2, 3], [1]...), not the star thresholds: sent
            // as 14/28/42, a claimed tier showed "Receipt" again every time the window was opened and the claim gave nothing (2026-12-07).
            Dictionary<string, HashSet<uint>> claimed = connection.Account is { } claimer
                ? accountState.Get<Dictionary<string, HashSet<uint>>>(claimer.Uid, ClaimedStateKey) ?? []
                : [];
            var chapterIds = tableService.GetTable<ChapterData>().Select(row => row.Id).ToHashSet();
            var storiesByChapter = tableService.GetTable<StoryByChapterData>()
                .Where(row => chapterIds.Contains(row.Chapter))
                .GroupBy(row => row.Chapter)
                .ToDictionary(group => group.Key, group => group.SelectMany(row => row.Id).Distinct().ToArray());

            foreach (ChapterData data in tableService.GetTable<ChapterData>().OrderBy(row => row.Id))
            {
                uint chapterType = TableFields.U(data, 6);
                var chapter = new Chapter
                {
                    Id = data.Id,
                    Stories = { storiesByChapter.GetValueOrDefault(data.Id, Array.Empty<uint>()) },
                    Rewards = { (claimed.GetValueOrDefault(data.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)) ?? []).Order() },
                    Main = chapterType == 0 ? 1u : 0u,
                    DFJBDNGOLPG = heroic.Contains(data.Id),
                };
                chapters.Chapters[data.Id] = chapter;
            }

            connection.Send(0, chapters);
        }

        public override void HandleChapterTakeReward(CS_ChapterTakeReward request, Connection connection)
        {
            if (connection.Account is null)
                return;

            ChapterData? chapter = tableService.GetTable<ChapterData>().FirstOrDefault(row => row.Id == request.ChapterId);
            if (chapter is null)
            {
                connection.Send(new SC_ChapterTakeReward { ChapterId = request.ChapterId });
                return;
            }

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                Dictionary<string, HashSet<uint>> claimed = accountState.Get<Dictionary<string, HashSet<uint>>>(uid, ClaimedStateKey) ?? [];
                string chapterKey = chapter.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!claimed.TryGetValue(chapterKey, out HashSet<uint>? chapterClaims))
                    claimed[chapterKey] = chapterClaims = [];

                Dictionary<string, StageRecord> records = accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? [];
                var metChallenges = accountState.Get<Dictionary<string, HashSet<uint>>>(uid, "stage.challenge_ids") ?? [];
                uint progress = CalculateProgress(
                    chapter,
                    tableService.GetTable<StoryByChapterData>(),
                    tableService.GetTable<StageData>(),
                    records,
                    tableService.GetTable<StoryData>(),
                    metChallenges);

                List<ChapterRewardClass> granted = [];
                // The client treats RewardId in SC_ChapterTakeReward as authoritative claimed state.
                // Echo already-claimed IDs for requested tiers so an account that claimed before a
                // reconnect (or before this server version) can resynchronize its UI without receiving
                // the items a second time.
                List<ChapterRewardClass> confirmedClaimed = [];
                List<IMessage> messages = [];
                string[] rewardTiers = (chapter.ChapterReward ?? string.Empty).Split('|', StringSplitOptions.TrimEntries);
                // client 4.0.5142 sends the tiers in reward_ids (field 3, 1..3), not in the old enum field 2 (A-210)
                ChapterRewardClass[] requested = request.RewardId.Concat(request.RewardIds.Select(id => (ChapterRewardClass)id)).Distinct().ToArray();
                foreach (ChapterRewardClass rewardClass in requested)
                {
                    int tier = rewardClass switch
                    {
                        ChapterRewardClass.RewardFirst => 0,
                        ChapterRewardClass.RewardSecond => 1,
                        ChapterRewardClass.RewardThird => 2,
                        _ => -1,
                    };
                    if (tier < 0 || tier >= chapter.ChapterRewardValue.Count || tier >= rewardTiers.Length)
                        continue;

                    uint threshold = chapter.ChapterRewardValue[tier];
                    uint classId = (uint)rewardClass;
                    if (chapterClaims.Contains(classId))
                    {
                        confirmedClaimed.Add(rewardClass);
                        continue;
                    }

                    if (progress < threshold)
                        continue;

                    bool accepted = false;
                    foreach ((uint itemId, int count) in ParseTierReward(rewardTiers[tier]))
                        accepted |= rewardService.Grant(uid, itemId, count, messages).Granted;

                    if (!accepted)
                    {
                        Log.Warning("Chapter reward {ChapterId}/{RewardClass} has no grantable configured items.", chapter.Id, rewardClass);
                        continue;
                    }

                    chapterClaims.Add(classId);
                    granted.Add(rewardClass);
                    confirmedClaimed.Add(rewardClass);
                }

                if (granted.Count > 0)
                    accountState.Set(uid, ClaimedStateKey, claimed);

                Log.Information(
                    "Chapter reward claim account {Uid}, chapter {ChapterId}: progress {Progress}, requested [{Requested}], newly granted [{Granted}], confirmed claimed [{Claimed}].",
                    uid,
                    chapter.Id,
                    progress,
                    string.Join(",", requested),
                    string.Join(",", granted),
                    string.Join(",", confirmedClaimed));

                messages.Add(new SC_ChapterTakeReward
                {
                    ChapterId = chapter.Id,
                    RewardId = { confirmedClaimed },
                    RewardIds = { confirmedClaimed.Select(c => (uint)c) },
                });
                connection.SendAutoEncrypted(messages.ToArray());
            }
        }

        /// <summary>
        /// Totals challenge stars for a public chapter. ChapterData ids contain the UI chapter number (for example 1),
        /// while StageData.chapter contains story ids (101, 102, ...); StoryByChapterData links those namespaces.
        /// Include the same opening-stage records that StageHandler reports to the client when the account has no saved result.
        /// </summary>
        public static uint CalculateProgress(
            ChapterData chapter,
            IEnumerable<StoryByChapterData> storyRelations,
            IEnumerable<StageData> stages,
            IReadOnlyDictionary<string, StageRecord> savedRecords,
            IEnumerable<StoryData>? stories = null,
            IReadOnlyDictionary<string, HashSet<uint>>? metChallenges = null)
        {
            HashSet<uint> storyIds = storyRelations
                .Where(relation => relation.Chapter == chapter.Id)
                .SelectMany(relation => relation.Id)
                .ToHashSet();
            if (storyIds.Count == 0)
            {
                // Activity chapters (ChapterData type 3, ids 3001...) have no row of their own: their stages are listed under the chapter
                // of column 7 (4001...), and that row lists the STAGE ids (30801...), not story groups. ASSUMPTION A-45.
                uint listedUnder = TableFields.U(chapter, 7);
                storyIds = storyRelations.Where(relation => relation.Chapter == listedUnder).SelectMany(relation => relation.Id).ToHashSet();
            }

            // StoryByChapterData lists StoryData ids (e.g. hard chapter 91001 -> stories 161..165 -> stages 10161..10165),
            // whereas StageData.Chapter holds the parent story group (101 for both normal ch1 and hard ch91001).
            // Resolve StoryData col 4 (live stage_id) so hard chapters (91001..91008), normal Ch 4/5, and event chapters match their exact stages.
            HashSet<uint> stageIdsFromStories = [];
            if (stories is not null && storyIds.Count > 0)
            {
                foreach (StoryData story in stories)
                {
                    if (!storyIds.Contains(TableFields.U(story, 1)))
                        continue;
                    uint stageId = TableFields.U(story, 4);
                    if (stageId != 0)
                        stageIdsFromStories.Add(stageId);
                }
            }

            IEnumerable<StageData> chapterStages = stageIdsFromStories.Count > 0
                ? stages.Where(stage => stageIdsFromStories.Contains(stage.Id))
                : stages.Where(stage => storyIds.Contains(stage.Chapter) || storyIds.Contains(stage.Id));

            Dictionary<uint, uint> seededChallenges = StageHandler.ActiveClearedStages
                .ToDictionary(entry => entry.StageId, entry => entry.Challenges);

            uint progress = 0;
            foreach (StageData stage in chapterStages)
            {
                uint mask;
                string stageKey = stage.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (savedRecords.TryGetValue(stageKey, out StageRecord? saved))
                {
                    mask = metChallenges is not null && metChallenges.TryGetValue(stageKey, out HashSet<uint>? met) && met.Count > 0
                        ? StageResultHandler.ChallengeMask(stage, met)
                        : saved.CompleteChallenges;
                }
                else if (seededChallenges.TryGetValue(stage.Id, out uint seeded))
                    mask = seeded;
                else
                    continue;

                // complete_challenges is a bitmask over StageData.challenge_list: the stars are its set bits.
                uint valid = stage.ChallengeList.Count >= 32 ? uint.MaxValue : (1u << stage.ChallengeList.Count) - 1;
                progress = checked(progress + (uint)System.Numerics.BitOperations.PopCount(mask & valid));
            }

            return progress;
        }

        private static IEnumerable<(uint ItemId, int Count)> ParseTierReward(string value)
        {
            foreach (string entry in value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] pair = entry.Split(':', StringSplitOptions.TrimEntries);
                if (pair.Length == 2 && uint.TryParse(pair[0], out uint itemId) && int.TryParse(pair[1], out int count)
                    && itemId > 0 && count > 0)
                    yield return (itemId, count);
            }
        }
    }
}
