using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The NRT PvP arena (R-82), the parts the tables describe: the defence team of every map (saved per account and shown to the others),
    /// the points and the rank (<c>NrtpvpLevelData</c>: lower/upper points of each level), the five opponents of a refresh
    /// (<c>NrtpvpMatchingData</c> of the level: for each slot a points range around the player), taken from the other accounts of the server
    /// that saved a defence and, when there are not enough, from the bots of <c>PvpDummyData</c> nearest in points (the client builds a bot
    /// from its own table by <c>dummy_id</c>). The battle itself waits for a capture of the official server: the defence of a real opponent
    /// travels as client battle data the tables do not describe.
    /// </summary>
    public sealed class NrtPvpService(ITableService tables, IAccountStateService accountState, IGuildService guilds, IServerStateStore store, IServiceProvider? services = null) : INrtPvpService
    {
        private const string Key = "pvp.nrt.v1";
        private static readonly object Gate = new();
        /// <summary>Accounts that saved a defence: the pool the opponents of the others come from (server-wide, kept in ServerStates).</summary>
        private const string PoolKey = "pvp.nrt.pool";

        public sealed class State
        {
            public int Points { get; set; }
            public uint CurrMap { get; set; }
            public Dictionary<uint, string> Defends { get; set; } = [];
            public long NextRefresh { get; set; }
            public uint FreeTimes { get; set; } = 5;
            public string FreeDay { get; set; } = string.Empty;
            public long NextOpponentId { get; set; } = 1;
            public Dictionary<long, string> Opponents { get; set; } = [];
            public uint AtkTotal { get; set; }
            public uint AtkWin { get; set; }
            public uint DefTotal { get; set; }
            public uint DefWin { get; set; }
            public HashSet<uint> UpgradeTaken { get; set; } = [];
            /// <summary>The last battles, attacks and defences (newest last), as NrtPvpHistory bytes.</summary>
            public List<string> History { get; set; } = [];
            public long NextBattleId { get; set; } = 1;
            public uint MaxLevel { get; set; }
            public string AttackDay { get; set; } = string.Empty;
            public uint DailyAttacks { get; set; }
            public HashSet<uint> DailyClaimed { get; set; } = [];
        }

        public State Load(uint uid)
        {
            State state = accountState.Get<State>(uid, Key) ?? new State();
            if (state.CurrMap == 0)
                state.CurrMap = DefaultMap();
            string today = GuildService.Today();
            if (state.FreeDay != today)
            {
                state.FreeDay = today;
                state.FreeTimes = 5;
            }
            return state;
        }

        public void Save(uint uid, State state)
        {
            accountState.Set(uid, Key, state);
            if (state.Defends.Count == 0)
                return;
            lock (Gate)
            {
                HashSet<uint> pool = store.Get<HashSet<uint>>(PoolKey) ?? [];
                if (pool.Add(uid))
                    store.Set(PoolKey, pool);
            }
        }

        /// <summary>The running arena season: PlanData system 2 open now (its args[0] = the NrtpvpSeasonData id) and the one before it.</summary>
        public NrtPvpSeason Season()
        {
            long now = GuildService.Now();
            List<PlanData> plans = tables.GetTable<PlanData>().Where(p => p.System == 2).OrderBy(p => TableFields.I(p, 4)).ToList();
            PlanData? current = plans.FirstOrDefault(p => TableFields.U64(p, 4) <= (ulong)now && (ulong)now < TableFields.U64(p, 5))
                ?? plans.LastOrDefault(p => TableFields.U64(p, 4) <= (ulong)now) ?? plans.LastOrDefault();
            PlanData? previous = current is null ? null : plans.LastOrDefault(p => TableFields.U64(p, 5) <= TableFields.U64(current, 4));
            uint season = current is null ? 0 : TableFields.List(current, 6).FirstOrDefault();
            uint lastSeason = previous is null ? 0 : TableFields.List(previous, 6).FirstOrDefault();
            uint levelType = tables.GetTable<NrtpvpSeasonData>().FirstOrDefault(s => s.Id == season)?.LevelType ?? LevelType();
            return new NrtPvpSeason { LevelType = levelType, PlanId = current?.Id ?? 0, LastPlanId = previous?.Id ?? 0, SeasonId = season, LastSeasonId = lastSeason };
        }

        public uint DefaultMap() => tables.GetTable<NrtpvpMapData>().Where(m => m.MapType == 1).Select(m => m.Id).DefaultIfEmpty(1004u).First();

        public uint LevelType()
        {
            uint season = SeasonIdNow();
            return tables.GetTable<NrtpvpSeasonData>().FirstOrDefault(s => s.Id == season)?.LevelType
                ?? tables.GetTable<NrtpvpSeasonData>().OrderByDescending(s => s.Id).Select(s => s.LevelType).FirstOrDefault(1u);
        }

        private uint SeasonIdNow()
        {
            long now = GuildService.Now();
            PlanData? current = tables.GetTable<PlanData>().Where(p => p.System == 2)
                .FirstOrDefault(p => TableFields.U64(p, 4) <= (ulong)now && (ulong)now < TableFields.U64(p, 5));
            return current is null ? 0 : TableFields.List(current, 6).FirstOrDefault();
        }

        /// <summary>The level of a points total (NrtpvpLevelData of the season's level type).</summary>
        public NrtpvpLevelData? Level(int points) =>
            tables.GetTable<NrtpvpLevelData>().Where(l => l.Type == LevelType()).OrderBy(l => l.LowerLimitPoints)
                .LastOrDefault(l => points >= l.LowerLimitPoints) ?? tables.GetTable<NrtpvpLevelData>().Where(l => l.Type == LevelType()).OrderBy(l => l.LowerLimitPoints).FirstOrDefault();

        public NrtPvpRank Rank(uint uid, State state)
        {
            NrtpvpLevelData? level = Level(state.Points);
            return new NrtPvpRank
            {
                Uid = uid,
                Points = state.Points,
                Level = level?.LevelId ?? 1,
                SeasonAtk = new NrtPvpMatchNum { Total = state.AtkTotal, Win = state.AtkWin },
                SeasonDef = new NrtPvpMatchNum { Total = state.DefTotal, Win = state.DefWin },
            };
        }

        public IEnumerable<PvpDefend> Defends(State state)
        {
            if (state.Defends.Count == 0)
                return [new PvpDefend { MapId = state.CurrMap }];
            return state.Defends.Values.Select(b => PvpDefend.Parser.ParseFrom(Convert.FromBase64String(b)));
        }

        /// <summary>Five opponents for the slots of NrtpvpMatchingData: real accounts with a defence first, PvpDummyData bots for the rest.</summary>
        public Dictionary<long, NrtPvpOpponent> Refresh(uint uid, State state)
        {
            NrtpvpLevelData? level = Level(state.Points);
            NrtpvpMatchingData? matching = tables.GetTable<NrtpvpMatchingData>().FirstOrDefault(m => m.Id == (level?.LevelId ?? 1))
                ?? tables.GetTable<NrtpvpMatchingData>().FirstOrDefault();
            List<uint> others;
            lock (Gate)
                others = (store.Get<HashSet<uint>>(PoolKey) ?? []).Where(other => other != uid).ToList();
            HashSet<uint> used = [];
            HashSet<uint> usedBots = [];
            state.Opponents.Clear();
            Dictionary<long, NrtPvpOpponent> result = [];
            for (int slot = 0; slot < 5; slot++)
            {
                IReadOnlyList<uint> range = matching is null ? [] : TableFields.List(matching, 2 + slot);
                int low = state.Points - (range.Count > 0 ? (int)range[0] : 200);
                int high = state.Points + (range.Count > 1 ? (int)range[1] : 200);
                NrtPvpOpponent? opponent = null;
                foreach (uint other in others.OrderBy(_ => Random.Shared.Next()))
                {
                    if (used.Contains(other))
                        continue;
                    State theirs = Load(other);
                    if (theirs.Defends.Count == 0 || theirs.Points < low - 400 || theirs.Points > high + 400)
                        continue;
                    used.Add(other);
                    PvpDefend defend = Defends(theirs).FirstOrDefault(d => d.MapId == theirs.CurrMap) ?? Defends(theirs).First();
                    opponent = new NrtPvpOpponent
                    {
                        Uid = other,
                        Base = guilds.Binary(other),
                        Points = theirs.Points,
                        Level = Level(theirs.Points)?.LevelId ?? 1,
                        MapId = defend.MapId,
                    };
                    PvpSyncDefend sync = new() { DefendGuns = new GunAvatars() };
                    foreach (PvpDefendLineUp line in defend.NrtPvpDefend)
                    {
                        sync.DefendGuns.Avatars.AddRange(line.NrtPvpLineUp.Where(g => g != 0).Select(g => new GunAvatar { Id = g, Level = 60 }));
                        sync.DefendRobots.AddRange(line.NrtPvpRobots);
                    }
                    opponent.DefendGuns.Add(sync);
                    break;
                }
                if (opponent is null)
                {
                    PvpDummyData? bot = tables.GetTable<PvpDummyData>().Where(d => !usedBots.Contains(d.Id))
                        .OrderBy(d => Math.Abs(d.Points - (low + high) / 2)).ThenBy(_ => Random.Shared.Next()).FirstOrDefault();
                    if (bot is null)
                        continue;
                    usedBots.Add(bot.Id);
                    // official capture: a bot carries its card (level and avatar; the client takes the name from PvpDummyData) and its defence
                    // avatars (humanoid_id = doll * 100 + level, costume 1000000 + doll * 100); without them it showed "Rank 0 / PlayerName" (R-93)
                    User botUser = new() { Level = bot.Level, Portrait = bot.Portrait };
                    opponent = new NrtPvpOpponent
                    {
                        Points = bot.Points, Level = bot.Level, MapId = bot.MapId, DummyId = bot.Id,
                        Base = new BinaryUser { Data = botUser.ToByteString() },
                    };
                    PvpSyncDefend botDefend = new() { DefendGuns = new GunAvatars() };
                    foreach (uint humanoid in bot.HumanoidId.Where(h => h != 0))
                        botDefend.DefendGuns.Avatars.Add(new GunAvatar { Id = humanoid, Level = bot.Level, Grade = 1, CostumeId = 1000000 + humanoid / 100 * 100 });
                    opponent.DefendGuns.Add(botDefend);
                }
                opponent.OpponentId = state.NextOpponentId++;
                opponent.Idx = (uint)slot;
                result[opponent.OpponentId] = opponent;
                state.Opponents[opponent.OpponentId] = Convert.ToBase64String(opponent.ToByteArray());
            }
            state.NextRefresh = GuildService.Now() + 3600;
            return result;
        }

        /// <summary>
        /// The end of an attack (R-83, from the official capture): the points of the opponent's slot (NrtpvpPointsData of the attacker's level:
        /// player{slot}_add on a win, _cost on a loss; a real defender gets defender_cost/defender_add the other way), the reward of the level
        /// (atk_win_reward / atk_lose_reward), the season counters and a history line on both sides. Returns the new rank and the old points.
        /// </summary>
        public (NrtPvpRank Rank, int OldPoints, List<(uint Item, int Count)> Rewards) Resolve(uint uid, long opponentId, bool won)
        {
            // R-103: an arena fight is condition class 301 link 3014 (实兵演习 tasks of the battle pass and events), like the official counter [301]
            if (services is not null)
                DeferredConditions.Add(services, uid, 301, "3014");
            State state = Load(uid);
            int old = state.Points;
            List<(uint Item, int Count)> rewards = [];
            if (!Opponents(state).TryGetValue(opponentId, out NrtPvpOpponent? opponent))
                return (Rank(uid, state), old, rewards);
            NrtpvpLevelData? level = Level(state.Points);
            NrtpvpPointsData? points = tables.GetTable<NrtpvpPointsData>().FirstOrDefault(p => p.Id == (level?.LevelId ?? 1));
            int slot = (int)Math.Min(opponent.Idx, 4);
            int change = points is null ? (won ? 10 : 0) : won ? TableFields.I(points, 2 + slot * 2) : -TableFields.I(points, 3 + slot * 2);
            state.Points = Math.Max(0, state.Points + change);
            state.MaxLevel = Math.Max(state.MaxLevel, Level(state.Points)?.LevelId ?? 1);
            state.AtkTotal++;
            if (won)
                state.AtkWin++;
            RollDay(state);
            state.DailyAttacks++;
            if (level is not null && TableFields.Value(level, won ? 10 : 11) is IMessage reward)
            {
                IReadOnlyList<uint> ids = TableFields.List(reward, 1), counts = TableFields.List(reward, 2);
                for (int i = 0; i < Math.Min(ids.Count, counts.Count); i++)
                    rewards.Add((ids[i], (int)counts[i]));
            }
            opponent.Result = won ? NrtPvpResult.NrtPvpWin : NrtPvpResult.NrtPvpLose;
            state.Opponents[opponentId] = Convert.ToBase64String(opponent.ToByteArray());
            long now = GuildService.Now();
            AddHistory(state, new NrtPvpHistory { BattleId = state.NextBattleId++, Positive = true, Result = won, BattleTime = now, Opponent = opponent, ChangePoint = change });
            Save(uid, state);

            if (opponent.Uid != 0)
            {
                uint defender = (uint)opponent.Uid;
                State theirs = Load(defender);
                int defChange = points is null ? 0 : won ? -TableFields.I(points, 13) : TableFields.I(points, 12);
                theirs.Points = Math.Max(0, theirs.Points + defChange);
                theirs.DefTotal++;
                if (!won)
                    theirs.DefWin++;
                NrtPvpOpponent attacker = new() { Uid = uid, Base = guilds.Binary(uid), Points = old, Level = level?.LevelId ?? 1, MapId = opponent.MapId };
                AddHistory(theirs, new NrtPvpHistory { BattleId = theirs.NextBattleId++, Positive = false, Result = !won, BattleTime = now, Opponent = attacker, ChangePoint = defChange });
                Save(defender, theirs);
            }
            return (Rank(uid, state), old, rewards);
        }

        private static void AddHistory(State state, NrtPvpHistory line)
        {
            state.History.Add(Convert.ToBase64String(line.ToByteArray()));
            if (state.History.Count > 30)
                state.History.RemoveRange(0, state.History.Count - 30);
        }

        public IEnumerable<NrtPvpHistory> History(State state) =>
            Enumerable.Reverse(state.History).Select(h => NrtPvpHistory.Parser.ParseFrom(Convert.FromBase64String(h)));

        private static void RollDay(State state)
        {
            string today = GuildService.Today();
            if (state.AttackDay == today)
                return;
            state.AttackDay = today;
            state.DailyAttacks = 0;
            state.DailyClaimed.Clear();
        }

        /// <summary>
        /// The chests of the arena's daily progress (演习进度, NrtpvpRewardData: value = battles of the day, reward_list): claimed once a day when
        /// the battles are reached. The client asked with CS_CommonQuestTakePhaseReward type PvpDailyPoints and got "undefined:11121" (R-93).
        /// </summary>
        public List<uint> ClaimDaily(uint uid, IEnumerable<uint> phases, List<(uint Item, int Count)> rewards)
        {
            State state = Load(uid);
            RollDay(state);
            List<uint> taken = [];
            foreach (uint phase in phases.Distinct())
            {
                if (state.DailyClaimed.Contains(phase) || tables.GetTable<NrtpvpRewardData>().FirstOrDefault(r => r.Id == phase) is not { } row
                    || state.DailyAttacks < row.Value)
                    continue;
                state.DailyClaimed.Add(phase);
                taken.Add(phase);
                if (TableFields.Value(row, 3) is IMessage reward)
                {
                    IReadOnlyList<uint> ids = TableFields.List(reward, 1), counts = TableFields.List(reward, 2);
                    for (int i = 0; i < Math.Min(ids.Count, counts.Count); i++)
                        rewards.Add((ids[i], (int)counts[i]));
                }
            }
            Save(uid, state);
            return taken;
        }

        public Dictionary<long, NrtPvpOpponent> Opponents(State state) =>
            state.Opponents.ToDictionary(o => o.Key, o => NrtPvpOpponent.Parser.ParseFrom(Convert.FromBase64String(o.Value)));
    }

    public interface INrtPvpService : IGameService
    {
        NrtPvpService.State Load(uint uid);
        void Save(uint uid, NrtPvpService.State state);
        uint DefaultMap();
        NrtPvpSeason Season();
        NrtpvpLevelData? Level(int points);
        NrtPvpRank Rank(uint uid, NrtPvpService.State state);
        IEnumerable<PvpDefend> Defends(NrtPvpService.State state);
        Dictionary<long, NrtPvpOpponent> Refresh(uint uid, NrtPvpService.State state);
        Dictionary<long, NrtPvpOpponent> Opponents(NrtPvpService.State state);
        (NrtPvpRank Rank, int OldPoints, List<(uint Item, int Count)> Rewards) Resolve(uint uid, long opponentId, bool won);
        IEnumerable<NrtPvpHistory> History(NrtPvpService.State state);
        List<uint> ClaimDaily(uint uid, IEnumerable<uint> phases, List<(uint Item, int Count)> rewards);
    }
}
