using Google.Protobuf;
using Griffin.Common.Proto;

namespace Griffin.ProtocolSmoke;

// Use separate temporary accounts for each scenario, except for the explicit restart checks.
internal sealed class DailySmoke(GameClient main, Action<string, bool, string> check, string scenario)
{
    private void Check(string name, bool pass, string detail = "") => check(name, pass, detail);

    public void Run()
    {
        bool firstDailyRead = true;
        List<IMessage> ReadDaily()
        {
            main.Send(new CS_QuestCount());
            if (firstDailyRead)
            {
                // R-55: the first set of counters is deferred until the background reply.
                firstDailyRead = false;
                main.Send(new CS_BackgroundInfo());
            }
            return main.ReadThroughSync().Select(p => p.Message).OfType<IMessage>().ToList();
        }

        static uint? Counter(List<IMessage> replies, uint id) => replies.OfType<SC_PlayerStatusCounterSync>()
            .LastOrDefault(s => s.Watchers.Any(w => w.SystemId == 3 && w.UniqueId == id))?.Num;

        void CheckDailyCounters(uint id1, uint expected1, uint id2, uint expected2)
        {
            var replies = ReadDaily();
            var daily = replies.OfType<SC_QuestCount>().SingleOrDefault()?.Quest.Counters
                .SingleOrDefault(c => c.Type == CommonQuestCounters.Types.Type.Daily);
            foreach (var (id, expected) in new[] { (id1, expected1), (id2, expected2) })
            {
                uint? counter = Counter(replies, id);
                var panel = daily?.JGOJBNHMJJH.GetValueOrDefault(id);
                Check($"daily: quest {id} at {expected}", counter == expected && panel == expected,
                    $"watcher={counter}, panel={panel}");
            }
        }

        // On a fresh veteran account run raid-meter, then raid-revisit after a restart. Use another account for raid-difficult.
        if (scenario is "raid-meter" or "raid-revisit" or "raid-difficult")
        {
            void CheckStamina(uint first, uint second) => CheckDailyCounters(3, first, 4, second);

            void Sweep(uint stage, uint times, bool allowed)
            {
                main.Send(new CS_Raid { StcStageId = stage, RaidTimes = times });
                var replies = main.ReadThroughSync().Select(p => p.Message).ToList();
                Check($"raid: {stage} x{times} {(allowed ? "accepted" : "rejected")}",
                    allowed ? replies.OfType<SC_Raid>().SingleOrDefault()?.RaidTimes == times
                            : !replies.OfType<SC_Raid>().Any() && !replies.OfType<SC_PlayerStatusCounterSync>()
                                .Any(s => s.Watchers.Any(w => w.SystemId == 3 && w.UniqueId is 3 or 4)));
            }

            if (scenario == "raid-meter")
            {
                CheckStamina(0, 0);
                main.Send(new CS_StageStart { StcStageId = 26301 });
                main.ReadThroughSync();
                main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 });
                Check("raid: stage cleared", main.ReadThroughSync().Any(p => p.Message is SC_StageResult));
                CheckStamina(10, 10);
                Sweep(26301, 0, false);
                Sweep(26302, 1, false);
                Sweep(26301, 100, false);
                CheckStamina(10, 10);
                Sweep(26301, 5, true);
                CheckStamina(60, 60);
            }
            else if (scenario == "raid-revisit")
            {
                CheckStamina(60, 60);
                Sweep(26301, 6, true);
                CheckStamina(60, 120);
            }
            else
            {
                main.Send(new CS_DifficultChapterRaid { Chapter = 101, Num = 0 });
                Check("raid: no chapter clears", main.ReadThroughSync()
                    .Any(p => p.Message is SC_DifficultChapterRaid { TotalNum: 0 }));
                CheckStamina(0, 0);
                main.Send(new CS_DifficultChapterRaid { Chapter = 101, Num = 1 });
                Check("raid: one chapter clear", main.ReadThroughSync()
                    .Any(p => p.Message is SC_DifficultChapterRaid { TotalNum: 1 }));
                CheckStamina(20, 20);
                main.Send(new CS_DifficultUnlockStory { StoryId = 24101 });
                main.ReadThroughSync();
                main.Send(new CS_DifficultStoryRaid { StageId = 24101, Num = 2 });
                Check("raid: two story clears", main.ReadThroughSync()
                    .Any(p => p.Message is SC_DifficultStoryRaid { Num: 2 }));
                CheckStamina(60, 60);
            }
        }

        // Fresh veteran: supply-win, advance to the next game day, supply-sweep. Use fresh accounts for supply-event and supply-directed.
        if (scenario is "supply-win" or "supply-sweep" or "supply-directed" or "supply-event")
        {
            void CheckSupply(uint supply, uint directed) => CheckDailyCounters(5, supply, 7, directed);

            void Fight(uint stage, BattleResult result)
            {
                main.Send(new CS_StageStart { StcStageId = stage });
                main.ReadThroughSync();
                main.Send(new CS_StageResult { BattleResult = result, Count = 1 });
                Check($"supply: {stage} {result}", main.ReadThroughSync()
                    .Any(p => p.Message is SC_StageResult r && r.StageId == stage && r.BattleResult == result));
            }
            void Sweep(uint stage, uint times)
            {
                main.Send(new CS_Raid { StcStageId = stage, RaidTimes = times });
                Check($"supply: {stage} x{times}", main.ReadThroughSync()
                    .Any(p => p.Message is SC_Raid r && r.StcStageId == stage && r.RaidTimes == times));
            }
            CheckSupply(0, 0);
            if (scenario == "supply-event")
            {
                Fight(30861, BattleResult.Win); // event story, type 14
                CheckSupply(0, 0);
            }
            else if (scenario == "supply-win")
            {
                Fight(26301, BattleResult.Lose);
                CheckSupply(0, 0);
                Fight(26301, BattleResult.Win);
                CheckSupply(1, 0);
            }
            else if (scenario == "supply-sweep")
            {
                Sweep(26301, 2);
                CheckSupply(1, 0);
            }
            else
            {
                Fight(27101, BattleResult.Win);
                CheckSupply(1, 1);
                main.Send(new CS_Raid { StcStageId = 27101, RaidTimes = 0 });
                Check("supply: empty sweep rejected", !main.ReadThroughSync().Any(p => p.Message is SC_Raid));
                CheckSupply(1, 1);
                Sweep(27101, 1);
                CheckSupply(1, 2);
            }
        }

        // Scenario daily-arena: new veteran account, then daily-arena-revisit after a restart.
        // Use another account for daily-arena-loss. A defeat must not satisfy the victory requirement.
        if (scenario is "daily-arena" or "daily-arena-loss" or "daily-arena-revisit")
        {
            uint? ArenaProgress() => Counter(ReadDaily(), 6);

            void CheckArenaClaim(string label, bool expected)
            {
                main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.Daily, QuestId = { 6u } });
                var result = main.ReadThroughSync().Select(p => p.Message).ToList();
                var claim = result.OfType<SC_CommonQuestTakeReward>().FirstOrDefault();
                Check(label, claim is not null && claim.QuestId.Contains(6u) == expected
                    && result.OfType<SC_DropCollect>().Any(d => d.Drops.Count > 0) == expected);
            }

            if (scenario != "daily-arena-revisit")
            {
                Check("arena daily: a new account has zero progress", ArenaProgress() == 0);
                CheckArenaClaim("arena daily: no reward before a fight", false);
                main.Send(new CS_NrtPvpMatch());
                var bot = main.ReadThroughSync().Select(p => p.Message).OfType<SC_NrtPvpMatch>()
                    .FirstOrDefault()?.Opponents.Values.FirstOrDefault(o => o.DummyId != 0);
                Check("arena daily: found a bot opponent", bot is not null);
                if (bot is null) return;
                main.Send(new CS_NrtPvpStart { OpponentId = bot.OpponentId });
                Check("arena daily: battle opens", main.ReadThroughSync().Any(p => p.Message is SC_StageStart));
                Check("arena daily: starting alone does not complete the quest", ArenaProgress() == 0);
                bool won = scenario == "daily-arena";
                main.Send(new CS_StageResult { BattleResult = won ? BattleResult.Win : BattleResult.Lose, Count = 1 });
                Check("arena daily: battle finishes", main.ReadThroughSync().Any(p => p.Message is SC_NrtPvpRank));
                Check("arena daily: first query after the result counts only a win", ArenaProgress() == (won ? 1u : 0u));
                CheckArenaClaim("arena daily: only a win pays the reward", won);
            }
            else
            {
                Check("arena daily: completed progress survives a restart", ArenaProgress() == 1);
            }

            CheckArenaClaim("arena daily: no second reward", false);
        }

        // Use separate new accounts, optionally with 80 points left over from the previous game day.
        // Neither claim path may require opening the quest panel first.
        if (scenario is "daily-points" or "daily-points-all" or "daily-points-chest")
        {
            const CommonQuestCounters.Types.Type daily = CommonQuestCounters.Types.Type.Daily;
            if (scenario == "daily-points-chest")
            {
                main.Send(new CS_CommonQuestTakePhaseReward { Type = daily, PhaseId = { 1u, 2u, 3u, 4u } });
                var early = main.ReadThroughSync().Select(p => p.Message).ToList();
                Check("daily points: uncollected quests and yesterday's balance cannot pay chests",
                    early.OfType<SC_CommonQuestTakePhaseReward>().Any(c => c.PhaseId.Count == 0)
                    && !early.Any(m => m is SC_DropCollect) && early.OfType<SC_Items>().All(i => i.Items.GetValueOrDefault(8000u) == 0));
            }
            main.Send(new CS_DailyCheckIn());
            Check("daily points: signed in", main.ReadThroughSync().Any(p => p.Message is SC_DailyCheckIn));

            if (scenario != "daily-points-all")
                main.Send(new CS_CommonQuestTakeReward { Type = daily, QuestId = { 1u, 1u, uint.MaxValue } });
            else
                main.Send(new CS_MultiQuestTypeTakeReward { Types_ = { daily } });
            var claim = main.ReadThroughSync().Select(p => p.Message).ToList();
            int points = claim.OfType<SC_Items>().Where(i => i.Items.ContainsKey(8000u)).Select(i => i.Items[8000u]).LastOrDefault();
            if (scenario != "daily-points-all")
                Check("daily points: sign-in pays exactly 20 before opening quests",
                    claim.OfType<SC_CommonQuestTakeReward>().Any(c => c.QuestId.SequenceEqual([1u])) && points == 20, $"points={points}");
            else
                Check("daily points: claim all excludes yesterday's points",
                    claim.OfType<SC_MultiQuestTypeTakeReward>().Any() && points == 20, $"points={points}");

            if (scenario == "daily-points-all")
            {
                Check("daily points: claim all reports the granted rewards", claim.OfType<SC_DropCollect>().Any(d => d.Drops.Count > 0));
                main.Send(new CS_MultiQuestTypeTakeReward { Types_ = { daily, daily } });
                var again = main.ReadThroughSync().Select(p => p.Message).ToList();
                Check("daily points: repeating claim all never pays twice", again.Any(m => m is SC_MultiQuestTypeTakeReward)
                    && !again.Any(m => m is SC_DropCollect or SC_Items or SC_ResourceUpdate));
            }
            main.Send(new CS_QuestCount());
            var page = main.ReadThroughSync().Select(p => p.Message).ToList();
            var counters = page.OfType<SC_QuestCount>().SelectMany(q => q.Quest.Counters).FirstOrDefault(c => c.Type == daily);
            // Season 30044 uses 44001 for points earned and 44020 for orders collected.
            var pass = page.OfType<SC_QuestCount>().SelectMany(q => q.Quest.Counters)
                .Where(c => c.Type is CommonQuestCounters.Types.Type.BattlepassDaily or CommonQuestCounters.Types.Type.BattlepassSeason)
                .SelectMany(c => c.JGOJBNHMJJH).ToDictionary();
            if (pass.ContainsKey(44001u) && pass.ContainsKey(44020u))
                Check("daily points: both claim paths credit the pass once",
                    pass.GetValueOrDefault(44001u) == 20 && pass.GetValueOrDefault(44020u) == 1);
            Check("daily points: opening quests preserves today's balance", counters?.Rewards.GetValueOrDefault(1u) == true
                && page.OfType<SC_Items>().All(i => !i.Items.ContainsKey(8000u) || i.Items[8000u] == points));

            if (scenario == "daily-points-all")
                Check("daily points: claim all opens only affordable chests", counters is not null
                    && new uint[] { 1, 2, 3, 4 }.All(id => counters.PhaseRewards.GetValueOrDefault(id) == (points >= id * 20)));
            else
            {
                main.Send(new CS_CommonQuestTakePhaseReward { Type = daily, PhaseId = { 1u, 2u, 1u, uint.MaxValue } });
                var phases = main.ReadThroughSync().Select(p => p.Message).OfType<SC_CommonQuestTakePhaseReward>().FirstOrDefault();
                Check("daily points: 20 pays only the first chest", phases is not null && phases.PhaseId.SequenceEqual([1u]));
            }
            main.Send(new CS_CommonQuestTakePhaseReward { Type = daily, PhaseId = { 1u } });
            var repeat = main.ReadThroughSync().Select(p => p.Message).ToList();
            Check("daily points: cannot collect the same chest twice",
                repeat.OfType<SC_CommonQuestTakePhaseReward>().Any(c => c.PhaseId.Count == 0) && !repeat.Any(m => m is SC_DropCollect));
        }

        // Seed this account with 60 collected points for today and no claimed orders.
        if (scenario == "daily-points-final")
        {
            main.Send(new CS_CreateGuild { Name = "D" + Guid.NewGuid().ToString("N")[..8], CPAHOGDFLFH = 1, NDIFIFKGALK = 1 });
            Check("daily final: created a guild", main.ReadThroughSync().Any(p => p.Message is SC_CreateGuild { GuildId: > 0 }));
            main.Send(new CS_DailyCheckIn());
            Check("daily final: sign-in ready", main.ReadThroughSync().Any(p => p.Message is SC_DailyCheckIn));

            int Supplies()
            {
                main.Send(new CS_GetGuildSupplyList());
                return main.ReadThroughSync().Select(p => p.Message).OfType<SC_GetGuildSupplyList>().Single()
                    .GIFBPKDGGIP.Count(x => x.StcId / 1000 == 802);
            }

            Check("daily final: no guild supply before collecting", Supplies() == 0);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                main.Send(new CS_MultiQuestTypeTakeReward { Types_ = { CommonQuestCounters.Types.Type.Daily } });
                var got = main.ReadThroughSync().Select(p => p.Message).ToList();
                Check($"daily final: claim {attempt + 1} pays just once",
                    got.Any(m => m is SC_MultiQuestTypeTakeReward)
                    && got.OfType<SC_Items>().Any(m => m.Items.GetValueOrDefault(8000u) == 80) == (attempt == 0));
                Check($"daily final: one guild supply after claim {attempt + 1}", Supplies() == 1);
            }
        }

        // Use a disposable veteran account and an active GuildBattleBaseData season. Rerun daily-actions-revisit after restarting.
        if (scenario is "daily-actions" or "daily-actions-revisit" or "daily-actions-exit" or "daily-actions-loss")
        {
            void Progress(uint exchange, uint front)
            {
                var replies = ReadDaily();
                uint? Read(uint id) => Counter(replies, id);
                Check($"daily: exchange={exchange}, front={front}", Read(8) == exchange && Read(14) == front,
                    $"actual {Read(8)}, {Read(14)}");
            }
            void Claim(params uint[] expected)
            {
                main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.Daily, QuestId = { 8u, 14u } });
                var result = main.ReadThroughSync().Select(p => p.Message).ToList();
                var claim = result.OfType<SC_CommonQuestTakeReward>().FirstOrDefault();
                Check($"daily: paid [{string.Join(",", expected)}] only", claim != null && claim.QuestId.Order().SequenceEqual(expected)
                    && result.OfType<SC_DropCollect>().Any(d => d.Drops.Count > 0) == (expected.Length != 0));
            }

            if (scenario == "daily-actions-revisit")
            {
                Progress(1, 1);
                Claim();
            }
            else
            {
                bool exit = scenario == "daily-actions-exit";
                Progress(0, 0);
                Claim();
                main.Send(new CS_StoreBuy { GoodsId = 3006, PriceType = 1, Hope = 99 });
                Check("daily: over-limit refill denied", main.ReadThroughSync().Any(p => p.Message is SC_StoreBuy { Code: not 0 }));
                main.Send(new CS_StoreBuy { GoodsId = 3011, PriceType = 1 });
                Check("daily: unrelated purchase succeeds", main.ReadThroughSync().Any(p => p.Message is SC_StoreBuy { Code: 0 }));
                Progress(0, 0);
                if (!exit)
                {
                    main.Send(new CS_StoreBuy { GoodsId = 3006, PriceType = 1 });
                    var refill = main.ReadThroughSync().Select(p => p.Message).ToList();
                    Check("daily: paid stamina refill delivered and counter pushed", refill.OfType<SC_StoreBuy>().Any(b => (int)b.Code == 0)
                        && refill.OfType<SC_StaminaTypeResourceUpdate>().Any(s => s.ItemId == 101)
                        && refill.OfType<SC_PlayerStatusCounterSync>().Any(s => s.Num == 1 && s.Watchers.Any(w => w.SystemId == 3 && w.UniqueId == 8)));
                    Progress(1, 0);
                    Claim(8);
                    Claim();
                }
                main.Send(new CS_CreateGuild { Name = "D" + Guid.NewGuid().ToString("N")[..8], CPAHOGDFLFH = 1, NDIFIFKGALK = 1 });
                Check("daily: created a test guild", main.ReadThroughSync().Any(p => p.Message is SC_CreateGuild { GuildId: > 0 }));
                main.Send(new CS_GetGuildBattleMissionInfo());
                Check("daily: active front season", main.ReadThroughSync().Any(p => p.Message is SC_GetGuildBattleMissionInfo { SeasonId: > 0 }));
                main.Send(new CS_StageStart { StcStageId = 80011, Other = new StageOther { Guild = new Loot { JGAFCKGBLCM = 10001 } } });
                Check("daily: front battle started", main.ReadThroughSync().Any(p => p.Message is SC_StageStart));
                Progress(exit ? 0u : 1u, 0);
                main.Send(new CS_StageResult { BattleResult = exit ? BattleResult.Exit : scenario == "daily-actions-loss" ? BattleResult.Lose : BattleResult.Win, Count = 1,
                    StageProgress = new StageProgress { Points = exit ? 0u : 3000u } });
                Check("daily: guild battle answered", main.ReadThroughSync().Any(p => p.Message is SC_StageResult { StageId: 80011 }));
                Progress(exit ? 0u : 1u, exit ? 0u : 1u);
                if (!exit)
                    Claim(14);
                Claim();
            }
        }
    }
}
