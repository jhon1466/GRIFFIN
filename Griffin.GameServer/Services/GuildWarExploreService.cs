using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Services;
using Griffin.GameServer.Services.Darkov;
using Serilog;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The exploration of the guild war (拓界征途 V2): a turn-based board in the style of the first game. Rules from the official capture of
    /// 2026-12-19 (temp/capture-20261219/guildwar-decoded.txt, one exploration of 4 turns on map 13102) and the tables:
    /// <list type="bullet">
    /// <item><c>GuildwarMapData</c> (2 = map, 3 = point, 5 = links, 6 = "type" or "type:sequence", 7 = {1 kind, 2 value} enemy of the point
    /// (kind 1 = level index of the monster sequence, kind 2/3 = monster id), 8 = behaviour 1 aggressive / 2 guard / 3 alert, 10 = alert range).</item>
    /// <item>Action points: <c>GuildwarValueData</c> 2 (5) + one per active squad at every player turn; spawning costs 3 (1), moving one per node.</item>
    /// <item>Supply (max <c>GuildwarValueData</c> 10 = 12) paid per fight from <c>GuildwarBattleSupplyData</c>: power ratio 0-0.5 = 20 (lost),
    /// 0.5-1 = 6, 1-2 = 3, 2+ = 1 (the capture: 70242 vs 50000 cost 3, 100345 vs 50000 cost 1, 34395 vs 50000 cost 6).</item>
    /// <item>Enemy turn: aggressive enemies (and alert ones with a squad in range) move <c>GuildwarMonsterData</c> 8 nodes toward the nearest squad or
    /// the command post (node type 30) and fight when they reach a squad; reinforcements (<c>GuildwarMapEventData</c> type 1) count down at the start
    /// of each player turn and spawn when they reach 0.</item>
    /// <item>Points of a win = <c>GuildwarMonsterData</c> 7 (90 in the capture), of a collect = <c>GuildwarResourceData</c> 8.</item>
    /// </list>
    /// ASSUMPTIONS (A-200): the capture has no settle, collect, event, supply, take-back or teleport; those follow the protocol and the tables.
    /// The doll power of a squad is 115 per level (34395 for five level-60 dolls in the capture), rented dolls 14000 each; the kind-1 enemies use
    /// the monster sequence of <c>GuildwarAreaData</c> 4 and monster 1000 + <c>GuildwarAreaData</c> 9 + level (1004..1006 on area 30002); the turn limit is <c>GuildwarAreaData</c> 30.
    /// </summary>
    public interface IGuildWarExploreService : IGameService
    {
        SC_GuildWarExploreInfoV2 Info(uint uid, uint season);
        SC_GuildWarExploreStartV2 Start(uint uid, uint season, uint area, bool resume, List<IMessage> after);
        /// <summary>Applies an operation; returns the replies in order (the first is the direct answer).</summary>
        List<SC_GuildWarExploreOpV2> Op(uint uid, uint season, COCFIHHCPFM op);
        /// <summary>The end of a manual fight started from the board (StageOther.guildwar_search).</summary>
        List<SC_GuildWarExploreOpV2> ManualResult(uint uid, uint season, uint group, uint enemy, bool won);
        SC_GuildWarExploreSettleV2 Settle(uint uid, uint season, bool giveUp);
        SC_GetGuildWarExploreRecordV2 Records(uint uid, uint season, bool last, uint area);
        uint TotalPoints(uint uid, uint season);
        /// <summary>The exploration points the player gathered in one area over the season.</summary>
        uint AreaPoints(uint uid, uint area);
        /// <summary>The finished explorations of the player, oldest first (up to the most recent 50 runs).</summary>
        IReadOnlyList<GuildWarExploreService.Record> History(uint uid);
        /// <summary>Cumulative collected GuildwarResourceData totals (survives past the 50-run history window).</summary>
        IReadOnlyDictionary<uint, (uint Count, long LastTime)> ResourceTotals(uint uid);
        /// <summary>All explored areas per season (survives past the 50-run history window).</summary>
        IReadOnlyDictionary<uint, IReadOnlyCollection<uint>> ExploredAreas(uint uid);
        /// <summary>Per-area total points and breakdown by investigation type for the season (SC_GuildWarIndividualRewardsV2).</summary>
        IReadOnlyDictionary<uint, (uint Total, Dictionary<uint, uint> ByType)> AreaBreakdown(uint uid, uint season);
        /// <summary>The squad waiting to fight the elite whose stage is <paramref name="stage"/> (its dolls and their order), or null.</summary>
        (List<uint> Guns, List<uint> Sequence)? SquadForStage(uint uid, uint stage);
        /// <summary>Active manual-battle SLG buff IDs (injected into StageBattle.Side[PlayerSide] field 5) for the GuildWar board fight on <paramref name="stage"/>.</summary>
        IReadOnlyList<uint> BattleBuffsForStage(uint uid, uint stage);
        /// <summary>GuildWar faction armed squads formatted as a battle support unit for manual exploration stages.</summary>
        SupportTeams.Battle? ForceSupportBattle(uint uid);
        /// <summary>District progress points earned from a settled exploration score (total / GuildwarValueData.col78).</summary>
        uint DistrictPointsFor(uint score);
    }

    public sealed class GuildWarExploreService(
        ITableService tables,
        IAccountStateService accountState,
        IRewardService rewards,
        IGunService? guns = null,
        IWeaponService? weapons = null,
        IGuildService? guilds = null) : IGuildWarExploreService
    {
        private const string Key = "guildwar.explore.v2";
        private const string HistoryKey = "guildwar.explore.v2.history";
        private const string TotalsKey = "guildwar.explore.v2.totals";

        public sealed class SeasonTotals
        {
            public uint TotalPoints { get; set; }
            public Dictionary<uint, uint> AreaPoints { get; set; } = [];
            public Dictionary<uint, Dictionary<uint, uint>> AreaByType { get; set; } = [];
            public Dictionary<uint, uint> ResourceTotals { get; set; } = [];
            public Dictionary<uint, long> ResourceLastTime { get; set; } = [];
        }

        public sealed class TotalsStore
        {
            public Dictionary<uint, SeasonTotals> Seasons { get; set; } = [];
        }

        public sealed class Node
        {
            public uint Id { get; set; }
            public uint Type { get; set; }
            public List<uint> Links { get; set; } = [];
            public List<uint> RangeNodes { get; set; } = [];
            public uint Resource { get; set; }
            public bool Collected { get; set; }
            public uint CollectedCount { get; set; }
            public uint CollectedScore { get; set; }
            public Dictionary<uint, uint> CollectedRewards { get; set; } = [];
            public List<uint> CollectedItems { get; set; } = [];
            public bool PlayerOwned { get; set; }
            public bool EnemyOwned { get; set; }
            public bool Seen { get; set; }
            public bool Fog { get; set; }
            public bool Captured { get; set; }
            public bool Locked { get; set; }
            public bool KeyUsed { get; set; }
            public bool TrapUsed { get; set; }
            public uint SupplyLeft { get; set; }
        }

        public sealed class Squad
        {
            public uint Id { get; set; }
            public List<uint> Guns { get; set; } = [];
            public List<uint> Sequence { get; set; } = [];
            public uint BasePower { get; set; }
            public uint Power { get; set; }
            public uint Supply { get; set; }
            public uint MaxSupply { get; set; }
            public uint Node { get; set; }
            public uint LastNode { get; set; }
            public uint From { get; set; }
            public uint Target { get; set; }
            public bool Active { get; set; } = true;
            public bool Acted { get; set; }
            public bool Fortified { get; set; }
            public uint Preset { get; set; }
            public uint Formation { get; set; }
        }

        public sealed class Enemy
        {
            public uint Id { get; set; }
            public uint Monster { get; set; }
            public int Behavior { get; set; }
            public uint Alert { get; set; }
            public uint Node { get; set; }
            public uint Home { get; set; }
            public bool Alive { get; set; } = true;
            public uint Hp { get; set; }
            public bool Spawned { get; set; }
            public uint Event { get; set; }
            public uint StunTurns { get; set; }
            public bool ArmorBroken { get; set; }
        }

        public sealed class Reinforce
        {
            public uint EventId { get; set; }
            public uint Monster { get; set; }
            public int Behavior { get; set; }
            public uint Node { get; set; }
            public uint Countdown { get; set; }
            public uint Period { get; set; }
            public uint Left { get; set; }
        }

        public sealed class State
        {
            public uint Season { get; set; }
            public long Id { get; set; }
            public uint Area { get; set; }
            public uint Map { get; set; }
            public uint Turn { get; set; } = 1;
            public uint MaxTurns { get; set; }
            public uint ActionPoints { get; set; }
            public bool PlayerTurn { get; set; } = true;
            public long StartTime { get; set; }
            public uint Suppression { get; set; }
            public bool Finished { get; set; }
            public Dictionary<uint, Node> Nodes { get; set; } = [];
            public Dictionary<uint, Squad> Squads { get; set; } = [];
            public Dictionary<uint, Enemy> Enemies { get; set; } = [];
            public List<Reinforce> Reinforcements { get; set; } = [];
            public uint PendingSquad { get; set; }
            public uint PendingEnemy { get; set; }
            public Dictionary<uint, uint> Points { get; set; } = [];
            public Dictionary<uint, uint> Rewards { get; set; } = [];
            public uint NextEnemy { get; set; }
            public uint TakeBacks { get; set; }
            public List<uint> EventBuffs { get; set; } = [];
            public bool OwnershipV2 { get; set; }
            public string? TurnSnapshot { get; set; }
            public Dictionary<uint, string> TurnSnapshots { get; set; } = [];
        }

        public sealed class Record
        {
            public long Id { get; set; }
            public uint Season { get; set; }
            public long Start { get; set; }
            public uint Area { get; set; }
            public long Time { get; set; }
            public uint Turns { get; set; }
            public Dictionary<uint, uint> Points { get; set; } = [];
            public Dictionary<uint, uint> Rewards { get; set; } = [];
        }

        // ---------- tables ----------

        private static PbMsg? Value() => GuildWarTables.Value();
        private static uint ValueOf(int field, uint fallback) => GuildWarTables.ValueOf(field, fallback);
        private static uint BaseActionPoints => ValueOf(2, 5);
        private static uint SpawnCost => ValueOf(3, 1);
        private static uint MaxSupply => ValueOf(10, 12);
        private const uint MaxTakeBacks = 3;

        /// <summary>Board enemy strength divisor (1 = normal official GuildwarMonsterData combat power).</summary>
        public const uint EnemyPowerDivisor = 1u;

        private static PbMsg? Area(uint area) => GuildWarTables.Area(area);
        private static PbMsg? Monster(uint id) => GuildWarTables.Monster(id);
        public static uint RawMonsterPower(uint id) => Monster(id) is { } m ? (uint)m.U(6) : 50000;
        public static uint MonsterPower(uint id) => Math.Max(1u, RawMonsterPower(id) / EnemyPowerDivisor);
        private static uint MonsterKind(uint id) => Monster(id) is { } m ? (uint)m.U(3) : 1u;
        private static uint MonsterScore(uint id) => Monster(id) is { } m ? (uint)m.U(7) : 0;
        private static uint MonsterMove(uint id) => Monster(id) is { } m && m.U(8) > 0 ? (uint)m.U(8) : 1;
        private static uint MonsterStage(uint id) => Monster(id) is { } m ? (uint)m.U(9) : 0;
        public uint DistrictPointsFor(uint score) => score / Math.Max(1u, ValueOf(78, 50));

        private static JAHIDCKIOND BehaviorOf(int b) => b switch
        {
            1 => JAHIDCKIOND.GuildWarEnemyBehaviorAggressive,
            2 => JAHIDCKIOND.GuildWarEnemyBehaviorGuard,
            3 => JAHIDCKIOND.GuildWarEnemyBehaviorAlert,
            4 => JAHIDCKIOND.GuildWarEnemyBehaviorPatrol,
            5 => JAHIDCKIOND.GuildWarEnemyBehaviorHunting,
            _ => JAHIDCKIOND.GuildWarEnemyBehaviorGuard,
        };

        /// <summary><c>GuildwarBattleSupplyData</c>: 4 = "from:to" power ratio, 5 = 1 when the fight is won, 6 = supply used.</summary>
        private static (bool Won, uint Cost) FightOutcome(uint power, uint enemyPower)
        {
            double ratio = enemyPower == 0 ? 99 : (double)power / enemyPower;
            foreach (GuildWarTables.BattleSupplyTier tier in GuildWarTables.BattleSupplyTiers)
            {
                if (ratio >= tier.From && ratio < tier.To)
                    return (tier.Won, tier.Cost);
            }
            return (ratio >= 0.5, ratio >= 2 ? 1u : ratio >= 1 ? 3u : 6u);
        }

        private uint DollPower(uint uid, uint gun)
        {
            if (gun > 1000000)
                return 14000;   // a rented doll of GuildwarTeamRentData
            if (guns is not null)
            {
                var owned = guns.GetPlayerGuns(uid).FirstOrDefault(g => g.GunId == gun);
                if (owned is not null)
                {
                    uint lv = (uint)Math.Max(1, owned.Level);
                    uint power = 115u * lv + 1500u * owned.Grade;
                    if (weapons is not null)
                    {
                        var allW = weapons.GetPlayerWeapons(uid);
                        var w = allW.FirstOrDefault(x => x.Id == owned.WeaponId && x.Id != 0)
                            ?? allW.FirstOrDefault(x => x.GunId == owned.GunId);
                        if (w is not null)
                            power += 80u * (uint)Math.Max(1, w.Level) + 500u * (uint)Math.Max(1, w.BreakTimes);
                    }
                    return Math.Max(115u * lv, power);
                }
            }
            return 115u * 60u;
        }

        // ---------- state ----------

        private State? Load(uint uid, uint season)
        {
            if (accountState.Get<State>(uid, Key) is not { } s || s.Season != season)
                return null;
            if (!s.OwnershipV2)
                MigrateLegacyOwnership(s);
            return s;
        }

        private static void MigrateLegacyOwnership(State s)
        {
            foreach (Node n in s.Nodes.Values)
            {
                if (!n.PlayerOwned && !n.EnemyOwned)
                {
                    n.PlayerOwned = n.Seen;
                    n.EnemyOwned = n.Fog && !n.Seen;
                }
            }
            s.OwnershipV2 = true;
            RecalcSuppression(s);
        }

        private static uint NodeSuppressionWeight(uint type) => type switch
        {
            30 or 31 or 32 or 50 or 60 or 80 or 90 => 5u,
            70 => 3u,
            20 or 40 or 41 or 42 or 120 or 130 => 2u,
            _ => 1u,
        };

        /// <summary>
        /// Computes board suppression progress (0..10000) matching official Capture #10 across all 27 transitions on map 13102 (371 -> 8206)
        /// and Capture #8 on map 13101 (451): node territory weights + resource collection weights split the non-elite share, plus +1000 per killed initial elite/boss.
        /// </summary>
        private static void RecalcSuppression(State s)
        {
            ulong totalWeight = 0;
            ulong earnedWeight = 0;
            foreach (Node n in s.Nodes.Values)
            {
                uint w = NodeSuppressionWeight(n.Type);
                totalWeight += w;
                if (n.PlayerOwned)
                    earnedWeight += w;
                if (n.Type == 20)
                {
                    totalWeight += 2;
                    if (n.Collected)
                        earnedWeight += 2;
                }
            }
            uint initialElites = (uint)s.Enemies.Values.Count(e => !e.Spawned && MonsterKind(e.Monster) == 2);
            uint eliteShare = Math.Min(5000u, initialElites * 1000u);
            uint nodeShare = 10000u - eliteShare;
            uint elitesKilled = (uint)s.Enemies.Values.Count(e => !e.Spawned && !e.Alive && MonsterKind(e.Monster) is 2 or 3);
            uint nodeProg = totalWeight > 0 ? (uint)(earnedWeight * nodeShare / totalWeight) : 0u;
            s.Suppression = Math.Min(10000u, nodeProg + elitesKilled * 1000u);
        }
        private void Save(uint uid, State? s) => accountState.Set(uid, Key, s);

        private TotalsStore LoadTotals(uint uid)
        {
            if (accountState.Get<TotalsStore>(uid, TotalsKey) is { } existing)
                return existing;
            TotalsStore store = new();
            foreach (Record r in accountState.Get<List<Record>>(uid, HistoryKey) ?? [])
                AccumulateRecord(store, r);
            if (store.Seasons.Count > 0)
                accountState.Set(uid, TotalsKey, store);
            return store;
        }

        private static void AccumulateRecord(TotalsStore store, Record r)
        {
            if (!store.Seasons.TryGetValue(r.Season, out SeasonTotals? st))
                store.Seasons[r.Season] = st = new SeasonTotals();
            if (!st.AreaByType.TryGetValue(r.Area, out Dictionary<uint, uint>? byType))
                st.AreaByType[r.Area] = byType = [];
            uint runTotal = 0;
            foreach ((uint kind, uint pts) in r.Points)
            {
                if (pts == 0) continue;
                runTotal += pts;
                byType[kind] = byType.GetValueOrDefault(kind) + pts;
            }
            st.TotalPoints += runTotal;
            if (runTotal > 0)
                st.AreaPoints[r.Area] = st.AreaPoints.GetValueOrDefault(r.Area) + runTotal;
            foreach ((uint item, uint num) in r.Rewards)
            {
                if (num == 0) continue;
                st.ResourceTotals[item] = st.ResourceTotals.GetValueOrDefault(item) + num;
                if (r.Time >= st.ResourceLastTime.GetValueOrDefault(item))
                    st.ResourceLastTime[item] = r.Time;
            }
        }

        private uint TotalPointsLocked(uint uid, uint season)
        {
            TotalsStore totals = LoadTotals(uid);
            if (season != 0)
                return totals.Seasons.TryGetValue(season, out SeasonTotals? st) ? st.TotalPoints : 0u;
            return (uint)totals.Seasons.Values.Sum(st => (long)st.TotalPoints);
        }

        /// <summary>Read-only cross-member points lookup that avoids acquiring another account's lock (prevents AB-BA deadlocks in guild sums).</summary>
        private uint ReadTotalPointsNoLock(uint uid, uint season)
        {
            if (accountState.Get<TotalsStore>(uid, TotalsKey) is { } totals)
            {
                if (season != 0)
                    return totals.Seasons.TryGetValue(season, out SeasonTotals? st) ? st.TotalPoints : 0u;
                return (uint)totals.Seasons.Values.Sum(st => (long)st.TotalPoints);
            }
            return (uint)(accountState.Get<List<Record>>(uid, HistoryKey) ?? [])
                .Where(r => season == 0 || r.Season == season)
                .Sum(r => r.Points.Values.Sum(v => (long)v));
        }

        public uint TotalPoints(uint uid, uint season)
        {
            lock (AccountLock.For(uid))
                return TotalPointsLocked(uid, season);
        }

        public (List<uint> Guns, List<uint> Sequence)? SquadForStage(uint uid, uint stage)
        {
            lock (AccountLock.For(uid))
            {
                if (accountState.Get<State>(uid, Key) is not { Finished: false } s)
                    return null;
                (Squad? q, _) = MatchStageCombat(s, stage);
                return q is null ? null : (q.Guns, q.Sequence);
            }
        }

        private static (Squad? Squad, Enemy? Enemy) MatchStageCombat(State s, uint stage)
        {
            Enemy? e = s.PendingEnemy != 0 && s.Enemies.TryGetValue(s.PendingEnemy, out Enemy? pe) && pe.Alive && MonsterStage(pe.Monster) == stage
                ? pe
                : s.Enemies.Values.FirstOrDefault(x => x.Alive && MonsterStage(x.Monster) == stage && s.Squads.Values.Any(q => q.Active && q.Node == x.Node));
            if (e is null)
                return (null, null);
            Squad? q = s.PendingSquad != 0 && s.Squads.TryGetValue(s.PendingSquad, out Squad? pq) && pq.Active && pq.Node == e.Node
                ? pq
                : s.Squads.Values.FirstOrDefault(x => x.Active && x.Node == e.Node);
            return (q, e);
        }

        /// <summary>
        /// Computes all active manual-battle SLG buff IDs (injected into <c>StageBattle.Side[PlayerSide]</c> field 5, verified in Capture #10 [0256]/[0370]):
        /// - Uncaptured Sentry Tower (type 120) covering squad node -> <c>205001</c> (GuildwarBuffData 206).
        /// - Fortified squad (type 70 强化据点) or standing on Defense fort (type 80 驻御据点) -> <c>69203001</c> (GuildwarBuffData 202).
        /// - Captured Sentry Tower covering enemy OR enemy hit by Trap (type 100) -> <c>205001</c> (GuildwarBuffData 205).
        /// - Active Area / Event <c>GuildwarBuffData</c> rows with <c>effType == 50 / 501</c>.
        /// </summary>
        public IReadOnlyList<uint> BattleBuffsForStage(uint uid, uint stage)
        {
            lock (AccountLock.For(uid))
            {
                if (accountState.Get<State>(uid, Key) is not { Finished: false } s)
                    return [];
                (Squad? q, Enemy? e) = MatchStageCombat(s, stage);
                if (q is null || e is null)
                    return [];

                HashSet<uint> ids = [];
                static void AddBattleParam(HashSet<uint> dst, uint buffRowId)
                {
                    if (GuildWarTables.Buff(buffRowId) is { } row && (row.U(6) is 50 or 501)
                        && uint.TryParse(row.Str(7), out uint slgId) && slgId != 0)
                        dst.Add(slgId);
                }

                // 1. Area / Event combat buffs (effType 50 / 501)
                foreach (ulong bid in (Area(s.Area)?.Nums(7) ?? []).Concat(s.EventBuffs.Select(id => (ulong)id)))
                    AddBattleParam(ids, (uint)bid);

                // 2. Fortify (type 70) / Defense Fort (type 80, when player-owned) -> Buff 202 (69203001)
                bool onDefense = s.Nodes.TryGetValue(q.Node, out Node? qn) && qn.Type == 80 && qn.PlayerOwned;
                if (q.Fortified || onDefense)
                    AddBattleParam(ids, 202u);

                // 3. Uncaptured Sentry Tower (type 120) debuffing player squad -> Buff 206 (205001)
                if (IsInSentryZone(s, q.Node, playerOwned: false))
                    AddBattleParam(ids, 206u);

                // 4. Captured Sentry Tower OR Trap ArmorBreak debuffing enemy -> Buff 205 (205001)
                if (e.ArmorBroken || IsInSentryZone(s, e.Node, playerOwned: true))
                    AddBattleParam(ids, 205u);

                return ids.ToList();
            }
        }

        private static bool IsInSentryZone(State s, uint nodeId, bool playerOwned)
        {
            foreach (Node n in s.Nodes.Values)
            {
                if (n.Type == 120 && n.PlayerOwned == playerOwned && n.RangeNodes.Contains(nodeId))
                    return true;
            }
            return false;
        }

        private static void RecalcSquadPower(State s, Squad q)
        {
            if (q.BasePower == 0)
                q.BasePower = q.Power;
            double mult = 1.0;
            // Uncaptured Sentry Tower (type 120) debuffs player squads in range by -30% (Buff 207; Capture #10 [0188..0543]: 100265 -> 70186)
            if (IsInSentryZone(s, q.Node, playerOwned: false))
                mult *= 0.70;
            // Fortify (type 70) or player-owned Defense Fort (type 80; Capture #10 [0340]->[0346]) boosts squad power by +50% (Buff 201)
            bool onDefense = s.Nodes.TryGetValue(q.Node, out Node? qn) && qn.Type == 80 && qn.PlayerOwned;
            if (q.Fortified || onDefense)
                mult *= 1.50;
            // Event / Area effType == 31 (global squad power %)
            foreach (ulong bid in (Area(s.Area)?.Nums(7) ?? []).Concat(s.EventBuffs.Select(id => (ulong)id)))
            {
                if (GuildWarTables.Buff((uint)bid) is { } row && row.U(6) == 31
                    && double.TryParse(row.Str(7), System.Globalization.CultureInfo.InvariantCulture, out double bonus) && bonus > 0)
                    mult *= 1.0 + bonus;
            }
            q.Power = Math.Max(1u, (uint)Math.Round(q.BasePower * Math.Max(0.2, mult), MidpointRounding.AwayFromZero));
        }

        private static void RecalcAllSquadPowers(State s)
        {
            foreach (Squad q in s.Squads.Values)
                RecalcSquadPower(s, q);
        }

        private static List<Squad> RecalcAllSquadPowersChanged(State s)
        {
            List<Squad> changed = [];
            foreach (Squad q in s.Squads.Values)
            {
                uint before = q.Power;
                RecalcSquadPower(s, q);
                if (q.Power != before)
                    changed.Add(q);
            }
            return changed;
        }

        private static uint EffectiveEnemyPower(State s, Enemy e)
        {
            uint basePow = MonsterPower(e.Monster);
            double mult = 1.0;
            // Captured Sentry Tower (type 120) or Trap (type 100) ArmorBreak reduces enemy power by -30% (Buff 204)
            if (e.ArmorBroken || IsInSentryZone(s, e.Node, playerOwned: true))
                mult *= 0.70;
            foreach (ulong bid in (Area(s.Area)?.Nums(7) ?? []).Concat(s.EventBuffs.Select(id => (ulong)id)))
            {
                if (GuildWarTables.Buff((uint)bid) is { } row && row.U(6) == 60)
                {
                    string[] parts = row.Str(7).Split(':');
                    if (parts.Length == 2 && parts[0] == "2"
                        && double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out double debuff) && debuff > 0)
                        mult *= Math.Max(0.2, 1.0 - debuff);
                }
            }
            return Math.Max(1u, (uint)Math.Round(basePow * mult, MidpointRounding.AwayFromZero));
        }

        private double ScoreBonusFactor(State s, GEDKAMOIMKP kind)
        {
            double bonus = 0.0;
            foreach (ulong bid in (Area(s.Area)?.Nums(7) ?? []).Concat(s.EventBuffs.Select(id => (ulong)id)))
            {
                if (GuildWarTables.Buff((uint)bid) is not { } row)
                    continue;
                uint eff = (uint)row.U(6);
                string para = row.Str(7);
                if (eff == 1 && double.TryParse(para, System.Globalization.CultureInfo.InvariantCulture, out double pct1) && pct1 > 0)
                    bonus += pct1;
                else if (eff == 2)
                {
                    string[] parts = para.Split(':');
                    if (parts.Length == 2 && double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out double pct2) && pct2 > 0)
                        bonus += pct2;
                }
                else if (eff == 7 && kind == GEDKAMOIMKP.InvestigationTypeCombat)
                {
                    string[] parts = para.Split(':');
                    if (parts.Length == 2 && double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out double pct7) && pct7 > 0)
                        bonus += pct7;
                }
            }
            return 1.0 + bonus;
        }

        private uint ApplyScoreMultipliers(uint uid, State s, GEDKAMOIMKP kind, uint rawScore)
        {
            if (rawScore == 0) return 0;
            double factionFactor = InvestigationMultiplier(uid, s.Season, kind) / 10000.0;
            double buffFactor = ScoreBonusFactor(s, kind);
            // Official Capture #10 [0707]/[0768]: 190 * 1.15 = 218.5 -> 219, 310 * 1.35 = 418.5 -> 419
            return (uint)Math.Max(rawScore, (long)Math.Round(rawScore * factionFactor * buffFactor, MidpointRounding.AwayFromZero));
        }

        public IReadOnlyList<Record> History(uint uid)
        {
            lock (AccountLock.For(uid))
                return accountState.Get<List<Record>>(uid, HistoryKey) ?? [];
        }

        public IReadOnlyDictionary<uint, (uint Count, long LastTime)> ResourceTotals(uint uid)
        {
            lock (AccountLock.For(uid))
            {
                TotalsStore totals = LoadTotals(uid);
                Dictionary<uint, (uint Count, long LastTime)> map = [];
                foreach (SeasonTotals st in totals.Seasons.Values)
                {
                    foreach ((uint item, uint num) in st.ResourceTotals)
                    {
                        if (num == 0) continue;
                        long lastTime = st.ResourceLastTime.GetValueOrDefault(item);
                        if (map.TryGetValue(item, out var cur))
                            map[item] = (cur.Count + num, Math.Max(cur.LastTime, lastTime));
                        else
                            map[item] = (num, lastTime);
                    }
                }
                return map;
            }
        }

        public IReadOnlyDictionary<uint, IReadOnlyCollection<uint>> ExploredAreas(uint uid)
        {
            lock (AccountLock.For(uid))
            {
                TotalsStore totals = LoadTotals(uid);
                Dictionary<uint, IReadOnlyCollection<uint>> map = [];
                foreach ((uint season, SeasonTotals st) in totals.Seasons)
                {
                    if (season == 0) continue;
                    HashSet<uint> areas = [.. st.AreaPoints.Keys, .. st.AreaByType.Keys];
                    if (areas.Count > 0)
                        map[season] = areas;
                }
                return map;
            }
        }

        public uint AreaPoints(uint uid, uint area)
        {
            lock (AccountLock.For(uid))
            {
                TotalsStore totals = LoadTotals(uid);
                return (uint)totals.Seasons.Values.Sum(st => (long)st.AreaPoints.GetValueOrDefault(area));
            }
        }

        public IReadOnlyDictionary<uint, (uint Total, Dictionary<uint, uint> ByType)> AreaBreakdown(uint uid, uint season)
        {
            lock (AccountLock.For(uid))
            {
                TotalsStore totals = LoadTotals(uid);
                Dictionary<uint, (uint Total, Dictionary<uint, uint> ByType)> map = [];
                foreach ((uint sKey, SeasonTotals st) in totals.Seasons)
                {
                    if (season != 0 && sKey != season)
                        continue;
                    foreach ((uint area, Dictionary<uint, uint> byType) in st.AreaByType)
                    {
                        if (!map.TryGetValue(area, out var entry))
                            entry = (0u, new Dictionary<uint, uint>());
                        uint added = 0;
                        foreach ((uint kind, uint pts) in byType)
                        {
                            if (pts == 0) continue;
                            added += pts;
                            entry.ByType[kind] = entry.ByType.GetValueOrDefault(kind) + pts;
                        }
                        entry.Total += added;
                        map[area] = entry;
                    }
                }
                return map;
            }
        }

        public SC_GuildWarExploreInfoV2 Info(uint uid, uint season)
        {
            lock (AccountLock.For(uid))
            {
                SC_GuildWarExploreInfoV2 info = new() { EPCCANNLACO = season };
                if (Load(uid, season) is { Finished: false } s)
                {
                    info.CKHBBAMNGDF = true;
                    info.AreaId = s.Area;
                    info.CGIECIHKEBP.AddRange(s.Squads.Values.SelectMany(q => q.Guns).Distinct());
                }
                return info;
            }
        }

        public SC_GuildWarExploreStartV2 Start(uint uid, uint season, uint area, bool resume, List<IMessage> after)
        {
            lock (AccountLock.For(uid))
            {
                State? s = Load(uid, season);
                bool resumed = s is { Finished: false };
                if (!resumed)
                {
                    s = NewState(season, area);
                    if (s is null)
                        return new SC_GuildWarExploreStartV2 { EPCCANNLACO = season };
                    RecordTurnSnapshot(s);
                    Save(uid, s);
                }
                else
                {
                    bool changed = false;
                    if (s!.PendingEnemy != 0 || s.PendingSquad != 0)
                    {
                        // Never leave a resumed board permanently locked by an unconfirmed combat prompt (Code 20)
                        s.PendingEnemy = 0;
                        s.PendingSquad = 0;
                        changed = true;
                    }
                    if (s.TurnSnapshots.Count == 0 && s.TurnSnapshot is not null)
                    {
                        s.TurnSnapshots[s.Turn] = s.TurnSnapshot;
                        changed = true;
                    }
                    if (changed)
                        Save(uid, s);
                }
                SC_GuildWarExploreStartV2 reply = new() { EPCCANNLACO = season, KCFKDMINJKI = Board(uid, s!), CILFANIMAPD = true };
                // the official server follows the start with the suppression, the turn, the reinforcement countdowns and an empty update
                after.Add(Up(new HBDFMLJCDCE { UpSuppression = new HBDFMLJCDCE.Types.BDHFDNFBJIO { MLGFMIEMOID = s!.Suppression } }));
                after.Add(Up(ActionPointUp(s), TurnUp(s)));
                after.Add(Up(ReinforceUp(s)));
                after.Add(Up(EventsUp(s!, true)));
                return reply;
            }
        }

        private State? NewState(uint season, uint area)
        {
            PbMsg? areaRow = Area(area);
            if (areaRow is null)
                return null;
            List<ulong> maps = areaRow.Nums(5);
            uint map = maps.Count > 0 ? (uint)maps[Random.Shared.Next(maps.Count)] : 0;
            IReadOnlyList<PbMsg> points = GuildWarTables.MapPoints(map);
            if (points.Count == 0)
                return null;

            State s = new()
            {
                Season = season,
                Id = DateTime.UtcNow.Ticks,
                Area = area,
                Map = map,
                MaxTurns = areaRow.U(30) is var turns and > 0 ? (uint)turns : 5,
                StartTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                OwnershipV2 = true,
            };
            uint offset = (uint)areaRow.U(9);
            IReadOnlyList<ulong> sequence = GuildWarTables.MonsterSequence((uint)areaRow.U(4));

            foreach (PbMsg p in points)
            {
                string[] type = p.Str(6).Split(':');
                Node node = new()
                {
                    Id = (uint)p.U(3),
                    Links = p.Nums(5).Select(x => (uint)x).ToList(),
                    RangeNodes = p.Nums(11).Skip(1).Select(x => (uint)x).Where(x => x != 0).ToList(),
                };
                node.Type = uint.TryParse(type[0], out uint t) ? t : 10;
                if (node.Type == 20 && type.Length > 1 && uint.TryParse(type[1], out uint seq))
                    node.Resource = PickPointType(seq);
                if (node.Type == 20 && node.Resource == 0)
                    node.Type = 10;   // an empty draw: the capture shows such points as plain nodes
                node.SupplyLeft = node.Type == 42 ? 1u : 0u;
                s.Nodes[node.Id] = node;

                if (p.Msg(7) is { } enemy && enemy.U(2) is var value and > 0)
                {
                    uint monster = enemy.U(1) == 1
                        ? 1000u + offset + (uint)(value - 1 < (ulong)sequence.Count ? sequence[(int)value - 1] : 1)
                        : (uint)value;
                    s.Enemies[++s.NextEnemy] = new Enemy
                    {
                        Id = s.NextEnemy, Monster = monster, Behavior = (int)p.U(8), Alert = (uint)p.U(10), Node = node.Id, Home = node.Id,
                        Hp = enemy.U(1) == 1 ? 0u : 100u,
                    };
                }
            }

            // Lock nodes controlled by Key Points (type 140; GuildwarMapData.col 11 = [keyFlag, lockedNodeIds...]; Capture #10 [0437]/[0446])
            foreach (Node keyNode in s.Nodes.Values.Where(n => n.Type == 140))
                foreach (uint targetId in keyNode.RangeNodes)
                    if (s.Nodes.TryGetValue(targetId, out Node? target))
                        target.Locked = true;

            // Initial territory ownership (verified against Capture #8 maps 13101/13103/13106/13201 and Capture #10 map 13102):
            // - Blue (PlayerOwned): Command Post (type 30) + directly adjacent unlocked empty plain nodes (type 10).
            // - Red (EnemyOwned): nodes with initial enemies, Enemy Heliports (31), Sentry Towers (120), Locked nodes,
            //   plus 1-pass interior nodes whose every unlocked neighbor is Red.
            // - Neutral (neither PlayerOwned nor EnemyOwned): unoccupied buffer nodes, traps (100), defense forts (80), etc.
            foreach (Node hq in s.Nodes.Values.Where(n => n.Type == 30))
            {
                hq.PlayerOwned = true;
                foreach (uint nbId in Neighbours(s, hq.Id))
                {
                    if (s.Nodes.TryGetValue(nbId, out Node? nb) && nb.Type == 10 && !nb.Locked && EnemyAt(s, nb.Id) is null)
                        nb.PlayerOwned = true;
                }
            }
            foreach (Node n in s.Nodes.Values)
            {
                if (n.PlayerOwned) continue;
                if (EnemyAt(s, n.Id) is not null || n.Type is 31 or 120 || n.Locked)
                    n.EnemyOwned = true;
            }
            List<Node> interiorRed = [];
            foreach (Node n in s.Nodes.Values)
            {
                if (n.PlayerOwned || n.EnemyOwned || n.Locked) continue;
                List<uint> unbrs = UnlockedNeighbours(s, n.Id);
                if (unbrs.Count > 0 && unbrs.All(id => s.Nodes[id].EnemyOwned))
                    interiorRed.Add(n);
            }
            foreach (Node n in interiorRed)
                n.EnemyOwned = true;

            RecalcSuppression(s);

            // reinforcements of the map: GuildwarMapEventData type 1 whose id starts with the map (131020101 on map 13102):
            // 3 = [?, ?, monster, behaviour, ?, ?, node, countdown, period, count]
            foreach (PbMsg e in GuildWarTables.ReinforcementEvents(map))
            {
                List<string> a = e.RawList(3).Select(b => System.Text.Encoding.UTF8.GetString(b)).ToList();
                if (a.Count < 10 || !uint.TryParse(a[2], out uint monster) || !uint.TryParse(a[6], out uint at) || !s.Nodes.ContainsKey(at))
                    continue;
                uint.TryParse(a[7], out uint countdown);
                uint.TryParse(a[8], out uint period);
                uint.TryParse(a[9], out uint count);
                int.TryParse(a[3], out int behavior);
                if (count == 0)
                    continue;
                s.Reinforcements.Add(new Reinforce
                {
                    EventId = (uint)e.U(1), Monster = monster, Behavior = behavior is >= 1 and <= 5 ? behavior : 1, Node = at,
                    Countdown = Math.Max(1, countdown), Period = Math.Max(1, period), Left = count,
                });
            }
            s.ActionPoints = BaseActionPoints;
            return s;
        }

        /// <summary><c>GuildwarPointTypeData</c> rows of type 20 with level = the sequence of the point; one at random.</summary>
        private static uint PickPointType(uint seq)
        {
            IReadOnlyList<PbMsg> rows = GuildWarTables.ResourcePointTypesForSeq(seq);
            return rows.Count == 0 ? 0 : (uint)rows[Random.Shared.Next(rows.Count)].U(1);
        }

        // ---------- board messages ----------

        private static SC_GuildWarExploreOpV2 Up(params HBDFMLJCDCE[] ups)
        {
            SC_GuildWarExploreOpV2 m = new();
            m.ODHHLKDKIPH.AddRange(ups);
            return m;
        }

        private static HBDFMLJCDCE ActionPointUp(State s) => new() { UpActionPoint = new HBDFMLJCDCE.Types.LCEFLDLIKFJ { GILOMCGBKEJ = s.ActionPoints } };
        private static HBDFMLJCDCE TurnUp(State s) => new() { UpTurn = new HBDFMLJCDCE.Types.KLEFJOMBKHC { FIFLONOADAI = s.PlayerTurn, KKPHFEFDKLF = s.Turn, Phase = s.PlayerTurn ? 1u : 2u } };

        private static IEnumerable<Reinforce> ActiveReinforcements(State s) =>
            s.Reinforcements.Where(e => e.Left > 0 && !(s.Nodes.TryGetValue(e.Node, out Node? rn) && rn.PlayerOwned));

        private static HBDFMLJCDCE ReinforceUp(State s)
        {
            HBDFMLJCDCE.Types.POJMFOCIOBA r = new();
            foreach (Reinforce e in ActiveReinforcements(s))
            {
                HBDFMLJCDCE.Types.FAJKJHGDGKN entry = new() { EventId = e.EventId, ODDKMDAAEHF = e.Countdown };
                entry.EJEPBFCGNLB.Add(new LHNILJKKHHK
                {
                    HCOBNIPEHOH = e.Monster, KEOMOPMGMKI = BehaviorOf(e.Behavior), LDLCBHAEFHO = e.Node, LPFAGOAADJF = e.Node, CDNDJKGIKOE = { 0u },
                });
                r.CNJPBKNCNOG.Add(entry);
            }
            return new HBDFMLJCDCE { SpawnReinforce = r };
        }

        private static EIIJPGFCLHL.Types.NGFAFBANEIN NodeMsg(Node n)
        {
            EIIJPGFCLHL.Types.NGFAFBANEIN m = new()
            {
                Id = n.Id,
                Type = n.Type,
                ONADFDGBLDC = n.PlayerOwned,
                EIGDHDJCIPB = n.EnemyOwned,
                ADDIHOCABPI = n.KeyUsed || n.TrapUsed ? 1u : n.SupplyLeft,
                FAPHOCGCJDP = n.Captured,
            };
            if (n.Resource != 0)
            {
                var room = new EIIJPGFCLHL.Types.CommandRoom { Id = n.Resource };
                if (n.Collected)
                {
                    room.KLBDEIPJNGJ = n.CollectedCount;
                    room.GMGCLEOFOPJ = n.CollectedScore;
                    foreach ((uint id, uint count) in n.CollectedRewards)
                        room.KPEIDEBKINA[id] = count;
                    foreach (uint resId in n.CollectedItems)
                        room.LLLBDIFHIIH.Add(new ECACIEEMFAH { EKFEACPGLIE = resId });
                }
                m.IMOMAEAOOKF = room;
            }
            if (n.Locked)
                m.MergeFrom(new PbW().V(8, 1).ToArray());
            return m;
        }

        private static Monster SquadMsg(Squad q, bool full)
        {
            Monster m = new()
            {
                Id = q.Id, GEKANOCHHJA = q.Power, BLBKBPOEFPI = q.Supply, BPANBCLENKP = q.MaxSupply, LDLCBHAEFHO = q.Node, AMAEPCECDLP = q.Active,
                GLGACJNLLJL = q.From, FNEINCLCKNI = q.Target, GHDEIBJIANI = q.Acted,
            };
            m.Guns.AddRange(q.Guns);
            if (full)
            {
                m.ActionSequence.AddRange(q.Sequence);
                m.KEHLPDCAKCC = q.Formation;
                m.PresetId = q.Preset;
            }
            return m;
        }

        private static LHNILJKKHHK EnemyMsg(Enemy e)
        {
            var m = new LHNILJKKHHK
            {
                Id = e.Id, HCOBNIPEHOH = e.Monster, KEOMOPMGMKI = BehaviorOf(e.Behavior), AELBOGNLEJM = e.Behavior == 3 ? e.Alert : 0,
                LDLCBHAEFHO = e.Node, LPFAGOAADJF = e.Home, AMAEPCECDLP = e.Alive, DAEKPAPAOPG = true, PDLDPKJJEND = e.Hp, SpawnEventId = e.Event,
                CDNDJKGIKOE = { e.Spawned ? new uint[] { 0 } : [] },
            };
            if (e.StunTurns > 0 || e.ArmorBroken)
            {
                List<ulong> statuses = [];
                if (e.StunTurns > 0) statuses.Add(4);
                if (e.ArmorBroken) statuses.Add(1);
                m.MergeFrom(new PbW().Packed(14, statuses).ToArray());
            }
            return m;
        }

        private static HBDFMLJCDCE SquadUp(Squad q, HBDFMLJCDCE.Types.PNCJGPHMMCO kind, bool full = false)
        {
            HBDFMLJCDCE.Types.CGEMACLOFPL up = new() { FPJFLGFKKIA = kind };
            up.NEDOIDBGNLM.Add(SquadMsg(q, full));
            if (kind == HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeSpawn)
                up.CGIECIHKEBP.AddRange(q.Guns);
            return new HBDFMLJCDCE { UpGunGroup = up };
        }

        private static HBDFMLJCDCE EnemyUp(Enemy e, HBDFMLJCDCE.Types.PNCJGPHMMCO kind, IEnumerable<uint>? path = null)
        {
            HBDFMLJCDCE.Types.HOOCMGGAOKB up = new() { ILOFOBDDHHJ = EnemyMsg(e), FPJFLGFKKIA = kind };
            if (path is not null)
                up.GFLJLGOPJPH.AddRange(path);
            return new HBDFMLJCDCE { UpEnemyGroup = up };
        }

        private (uint Force, uint Reputation) ForceContext(uint uid, uint season)
        {
            GuildService.Guild? guild = guilds?.Of(uid);
            uint force = guild is not null && guild.WarForce.TryGetValue(season, out GuildService.WarChoice? choice) && choice.Force != 0
                ? choice.Force
                : GuildWarService.DefaultForceId(season);
            uint reputation = guild is not null
                ? (uint)guild.Members.Keys.Sum(m => (long)((uint)m == uid ? TotalPointsLocked(uid, season) : ReadTotalPointsNoLock((uint)m, season)))
                : TotalPointsLocked(uid, season);
            return (force, reputation);
        }

        public SupportTeams.Battle? ForceSupportBattle(uint uid)
        {
            lock (AccountLock.For(uid))
            {
                if (accountState.Get<State>(uid, Key) is not { Finished: false } s)
                    return null;
                (uint force, uint rep) = ForceContext(uid, s.Season);
                GuildWarService.ForceSupportInfo fs = GuildWarService.BuildForceSupport(force, rep);
                if (fs.Squads.Count == 0)
                    return null;

                List<SupportTeams.BattleSlot> slots = [];
                uint totalLoad = 0;
                foreach (JHIKBHEDKHA sq in fs.Squads)
                {
                    uint grp = GuildWarTables.SupportSkillGroup(sq.Id);
                    PbMsg? skillRow = GuildWarTables.SupportSkillRow(grp, sq.Level);
                    if (skillRow is null)
                        continue;
                    uint ammo = SupportTeams.AmmunitionOf(tables, sq.Id, new SupportTeams.SlotState());
                    uint load = sq.GEKANOCHHJA;
                    totalLoad += load;
                    slots.Add(new SupportTeams.BattleSlot(sq.Id, (uint)skillRow.U(1), ammo, load));
                }
                if (slots.Count == 0)
                    return null;

                int[] stats = SupportTeams.Stats(tables, SupportTeams.RoomLevel(accountState, uid));
                return new SupportTeams.Battle(1u, stats, slots, totalLoad, []);
            }
        }

        private BGPDHBGLJCG Board(uint uid, State s)
        {
            KMHDELMMPNA info = new()
            {
                Id = s.Id, AreaId = s.Area, MJOHEBHBNMF = s.Map, KKPHFEFDKLF = s.Turn, LDPMMACLNJL = s.MaxTurns, StartTime = s.StartTime,
                MLGFMIEMOID = s.Suppression, FIFLONOADAI = s.PlayerTurn, JONLCAGBGJE = s.Finished,
            };
            (uint force, uint reputation) = ForceContext(uid, s.Season);
            GuildWarService.ForceSupportInfo fs = GuildWarService.BuildForceSupport(force, reputation);
            for (uint t = 1; t <= 4; t++)
            {
                info.GMHDAOMIDGC[t] = fs.Multipliers.GetValueOrDefault(t, 10000u);
                info.ELDHKKGKFMN[t] = 0;
            }
            // Official Capture #8 [0388]: populate JJHLEBLEEJF (field 21, faction armed squads e.g. 1108 + 2301)
            // and DPBJIFDKDJL (field 18, area buffs from GuildwarAreaData col 7 + event buffs + force array intensity eff 41).
            info.JJHLEBLEEJF.AddRange(fs.Squads);
            {
                IEnumerable<ulong> buffIds = (Area(s.Area)?.Nums(7) ?? []).Concat(s.EventBuffs.Select(id => (ulong)id));
                foreach (ulong buffId in buffIds)
                {
                    if (GuildWarTables.Buff((uint)buffId) is not { } buffRow)
                        continue;
                    uint effType = (uint)buffRow.U(6);
                    string para = buffRow.Str(7);
                    if (effType == 0 || string.IsNullOrWhiteSpace(para))
                        continue;
                    string[] parts = para.Split(':');
                    if (parts.Length == 2
                        && ulong.TryParse(parts[0], out ulong k)
                        && double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out double v))
                    {
                        info.DPBJIFDKDJL.Add(new APLOAFJLMHC
                        {
                            BENIBPLIPBG = effType,
                            DDLHEHDEDPA = new ILFLPJINNAI { BKHBACLKFBF = k, Value = v },
                        });
                    }
                    else if (double.TryParse(para, System.Globalization.CultureInfo.InvariantCulture, out double vSingle))
                    {
                        info.DPBJIFDKDJL.Add(new APLOAFJLMHC
                        {
                            BENIBPLIPBG = effType,
                            DDLHEHDEDPA = new ILFLPJINNAI { Value = vSingle },
                        });
                    }
                }
            }
            if (fs.ArrayIntensityBonus > 0)
            {
                info.DPBJIFDKDJL.Add(new APLOAFJLMHC
                {
                    BENIBPLIPBG = 41,
                    DDLHEHDEDPA = new ILFLPJINNAI { Value = fs.ArrayIntensityBonus },
                });
            }
            foreach ((uint k, uint v) in s.Points)
                info.OONJAFKILOI[k] = v;
            foreach ((uint k, uint v) in s.Rewards)
                info.Rewards[k] = v;
            foreach (Reinforce e in ActiveReinforcements(s))
            {
                info.NMJEHPMFHLP[e.EventId / 100] = 1;
                info.MHLONHGKDLP.Add(new IMPGNGOBADK { EventId = e.EventId, ODDKMDAAEHF = e.Countdown, IIDCPMPCEIJ = e.Left, CIECILJOIJH = -1 });
            }
            info.KMKJEKJAPPH = new ONALPHHMGOG();
            info.Field23 = 1;
            info.Field24 = new ONALPHHMGOG();

            BGPDHBGLJCG board = new() { Info = info, Map = new EIIJPGFCLHL(), Version = JJHFEHNMMFB.ExploreVersionV2 };
            foreach (Node n in s.Nodes.Values)
                board.Map.LGNOAHMHJHH[n.Id] = NodeMsg(n);
            foreach (Enemy e in s.Enemies.Values.Where(e => e.Alive))
                board.EJEPBFCGNLB[e.Id] = EnemyMsg(e);
            foreach (Squad q in s.Squads.Values)
                board.AFIAOLHIKMK[q.Id] = SquadMsg(q, true);
            return board;
        }

        // ---------- operations ----------

        private static SC_GuildWarExploreOpV2 Fail(uint season, HBDFMLJCDCE.Types.LJPDGAGOLOB code) => new() { EPCCANNLACO = season, Code = code };

        public List<SC_GuildWarExploreOpV2> Op(uint uid, uint season, COCFIHHCPFM op)
        {
            lock (AccountLock.For(uid))
            {
                State? s = Load(uid, season);
                if (s is null)
                    return [Fail(season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ArgsError)];
                if (s.Finished)
                    return [Fail(season, HBDFMLJCDCE.Types.LJPDGAGOLOB.IsFinished)];

                List<SC_GuildWarExploreOpV2> replies;
                switch (op.APAEOEIBGGECase)
                {
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.SpawnGunGroup: replies = Spawn(uid, s, op.SpawnGunGroup); break;
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.MoveGunGroup: replies = Move(s, op.MoveGunGroup); break;
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.FastCombat: replies = Fight(uid, s, op.FastCombat.BHMNCEGODIO, op.FastCombat.HDLCONKPONP); break;
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.AbandonCombat: replies = Abandon(s, op.AbandonCombat.BHMNCEGODIO); break;
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.PredictEnemyNextPosition: replies = Predict(s, op.PredictEnemyNextPosition.HDLCONKPONP); break;
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.EndPlayerTurn: replies = EndTurn(uid, s); break;
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.Collect: replies = Collect(uid, s, op.Collect.BHMNCEGODIO); break;
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.ManualSupply: replies = Supply(s, op.ManualSupply.BHMNCEGODIO); break;
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.SelectEventOption: replies = SelectEventOption(uid, s, op.SelectEventOption); break;
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.TakeBack: replies = TakeBack(uid, ref s, op.TakeBack); break;
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.TakeBackPreview: replies = TakeBackPreview(uid, s, op.TakeBackPreview); break;
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.TakeBackList: replies = TakeBackList(s); break;
                    case COCFIHHCPFM.APAEOEIBGGEOneofCase.TeleportGunGroup: replies = Teleport(s, op.TeleportGunGroup); break;
                    default:
                    {
                        // Undocumented official op tag 14: special-tile Interact ({1: squadId, 2: nodeId}; Key Point 140, Sentry Tower 120, Trap 100, etc.; Capture #10 [0436]/[0542])
                        byte[] rawBytes = op.ToByteArray();
                        PbMsg rawOp = PbMsg.Parse(rawBytes);
                        if (rawOp.Msg(14) is { } interactMsg)
                            replies = Interact(s, (uint)interactMsg.U(1), (uint)interactMsg.U(2));
                        else
                        {
                            Log.Warning("GuildWarExplore: unhandled op case {Case} fields=[{Fields}] hex={Hex} for uid={Uid} season={Season} area={Area}.",
                                op.APAEOEIBGGECase, string.Join(",", rawOp.Numbers), Griffin.Common.Utils.ProtocolDebug.HexSnippet(rawBytes), uid, season, s.Area);
                            replies = [Fail(season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ArgsError)];
                        }
                        break;
                    }
                }
                foreach (SC_GuildWarExploreOpV2 r in replies)
                {
                    r.EPCCANNLACO = season;
                    if (r.Code != 0)
                        Log.Warning("GuildWarExplore: uid={Uid} season={Season} area={Area} op={Op} failed with {Code} (squads={Squads}, ap={Ap}, turn={Turn}, playerTurn={PlayerTurn}).",
                            uid, season, s.Area, op.APAEOEIBGGECase, r.Code, s.Squads.Count, s.ActionPoints, s.Turn, s.PlayerTurn);
                }
                Save(uid, s);
                return replies;
            }
        }

        private List<SC_GuildWarExploreOpV2> Spawn(uint uid, State s, COCFIHHCPFM.Types.MPLOAOCINJM req)
        {
            if (!s.PlayerTurn)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NotPlayerTurn)];
            if (s.PendingEnemy != 0)
            {
                s.PendingEnemy = 0;
                s.PendingSquad = 0;
            }
            if (s.ActionPoints < SpawnCost)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ActionPointsNotEnough)];
            uint maxChars = Math.Max(6u, ValueOf(11, 5));
            if (req.Guns.Count == 0 || req.Guns.Count > maxChars)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.MaxCharacters)];
            if (req.Guns.Any(g => s.Squads.Values.Any(q => q.Guns.Contains(g))))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.CharacterUsed)];
            if (!s.Nodes.TryGetValue(req.JBEONCNOEEA, out Node? at) || !(at.Type is 30 or 32 || (at.Type == 31 && at.PlayerOwned)))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeTypeNotMatch)];
            if (EnemyAt(s, at.Id) is not null)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeOccupiedByEnemy)];
            if (s.Squads.Values.Any(q => q.Node == at.Id && q.Active))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeNotOccupied)];
            // GuildwarAreaData col 13 is the max squad limit (6 on standard areas, 7 on 30008), plus +1 per player-owned Reinforce Fort (type 90).
            uint extraSquads = (uint)s.Nodes.Values.Count(n => n.Type == 90 && n.PlayerOwned);
            uint maxSquads = (Area(s.Area)?.U(13) is var m and > 0 ? (uint)m : ValueOf(60, 6)) + extraSquads;
            if (s.Squads.Count >= maxSquads)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.MaxGunGroup)];

            uint basePow = (uint)req.Guns.Sum(g => (long)DollPower(uid, g));
            Squad q = new()
            {
                Id = (uint)s.Squads.Count + 1, Guns = [.. req.Guns], Sequence = req.ActionSequence.Count > 0 ? [.. req.ActionSequence] : [.. req.Guns],
                BasePower = basePow, Power = basePow, Supply = MaxSupply, MaxSupply = MaxSupply, Node = at.Id,
                Preset = req.PresetId, Formation = req.KEHLPDCAKCC,
            };
            RecalcSquadPower(s, q);
            s.Squads[q.Id] = q;
            s.ActionPoints -= SpawnCost;
            return [Up(SquadUp(q, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeSpawn, true), ActionPointUp(s))];
        }

        private List<SC_GuildWarExploreOpV2> Move(State s, COCFIHHCPFM.Types.CFALLJFCKAE req)
        {
            if (!s.PlayerTurn)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NotPlayerTurn)];
            // If the player dismissed an elite/combat preview without sending AbandonCombat, clear the stale pending state
            // rather than permanently locking the entire board with Code 20 (PendingCombat).
            if (s.PendingEnemy != 0)
            {
                s.PendingEnemy = 0;
                s.PendingSquad = 0;
            }
            if (!s.Squads.TryGetValue(req.BHMNCEGODIO, out Squad? q))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotExist)];
            if (!q.Active)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotActive)];
            List<uint> path = [.. req.NICBDHKJACO];
            if (path.Count == 0)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ArgsError)];
            if (s.ActionPoints < path.Count)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ActionPointsNotEnough)];
            // the client sends the path ending at the destination, either from the squad (40, 28) or reversed; walk it from the squad's node
            if (!Linked(s, q.Node, path[0]) && Linked(s, q.Node, path[^1]))
                path.Reverse();
            uint at = q.Node;
            foreach (uint step in path)
            {
                if (!s.Nodes.TryGetValue(step, out Node? stepNode))
                    return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeNotExist)];
                if (stepNode.Locked)
                    return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeNotOccupied)];
                if (!Linked(s, at, step))
                    return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ArgsError)];
                if (s.Squads.Values.Any(o => o.Id != q.Id && o.Node == step && o.Active))
                    return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeInterimUsed)];
                if (step != path[^1] && EnemyAt(s, step) is not null)
                    return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeOccupiedByEnemy)];
                at = step;
            }

            s.ActionPoints -= (uint)path.Count;
            q.LastNode = q.Node;
            q.From = q.Node;
            q.Node = at;
            foreach (uint step in path)
            {
                // Passing through a Fortify point (type 70 强化据点) grants a 1-battle +50% power & +30% atk/dmg buff!
                if (s.Nodes.TryGetValue(step, out Node? sn) && sn.Type == 70)
                    q.Fortified = true;
            }
            RecalcSquadPower(s, q);
            List<HBDFMLJCDCE> ups = [ActionPointUp(s)];
            Enemy? enemy = EnemyAt(s, at);
            q.Target = enemy?.Id ?? 0;
            // Official Capture #10 [0340]/[0344]: Move does NOT flip tile ownership mid-turn; standing tiles flip Blue at EndPlayerTurn!
            ups.Add(SquadUp(q, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeMove));
            q.From = 0;
            q.Target = 0;
            if (enemy is not null)
            {
                s.PendingSquad = q.Id;
                s.PendingEnemy = enemy.Id;
                ups.Add(new HBDFMLJCDCE { EnemyCombat = new HBDFMLJCDCE.Types.EFBDCOEPBBO { HDLCONKPONP = enemy.Id, BHMNCEGODIO = q.Id } });
            }
            return [Up([.. ups])];
        }

        /// <summary>
        /// Handles undocumented official <c>CS_GuildWarExploreOpV2</c> tag 14 (<c>{1: squadId, 2: nodeId}</c>):
        /// activates special map facilities such as Key Points (type 140, unlocking locked nodes in <c>RangeNodes</c>),
        /// Sentry Towers (type 120, flipping coverage from -30% player debuff to -30% enemy debuff), and Traps (type 100).
        /// Verified against Capture #10 [0436..0440] &amp; [0542..0544].
        /// </summary>
        private List<SC_GuildWarExploreOpV2> Interact(State s, uint squadId, uint nodeId)
        {
            if (!s.PlayerTurn)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NotPlayerTurn)];
            if (s.PendingEnemy != 0)
            {
                s.PendingEnemy = 0;
                s.PendingSquad = 0;
            }
            if (!s.Squads.TryGetValue(squadId, out Squad? q))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotExist)];
            if (!q.Active)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotActive)];
            uint targetNodeId = nodeId != 0 ? nodeId : q.Node;
            if (!s.Nodes.TryGetValue(targetNodeId, out Node? n))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeNotExist)];
            if (q.Node != n.Id)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.CurrentNodeNotMatch)];
            if (s.ActionPoints < 1)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ActionPointsNotEnough)];

            s.ActionPoints--;
            n.PlayerOwned = true;
            n.EnemyOwned = false;
            n.Captured = true;
            RecalcSuppression(s);

            List<EIIJPGFCLHL.Types.NGFAFBANEIN> updatedNodes = [];
            if (n.Type == 140) // 钥匙据点: unlock linked nodes from GuildwarMapData.col 11
            {
                n.KeyUsed = true;
                updatedNodes.Add(NodeMsg(n));
                foreach (uint unlockId in n.RangeNodes)
                {
                    if (s.Nodes.TryGetValue(unlockId, out Node? target))
                    {
                        target.Locked = false;
                        updatedNodes.Add(NodeMsg(target));
                    }
                }
            }
            else if (n.Type == 120) // 哨戒塔: flip tower to player-owned, lifting -30% player debuff
            {
                updatedNodes.Add(NodeMsg(n));
            }
            else if (n.Type == 70) // 强化据点
            {
                q.Fortified = true;
                updatedNodes.Add(NodeMsg(n));
            }
            else
            {
                updatedNodes.Add(NodeMsg(n));
            }

            RecalcAllSquadPowers(s);
            HBDFMLJCDCE.Types.CGEMACLOFPL allSquadsUp = new() { FPJFLGFKKIA = HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeNone };
            foreach (Squad sq in s.Squads.Values)
                allSquadsUp.NEDOIDBGNLM.Add(SquadMsg(sq, false));

            return
            [
                Up(
                    ActionPointUp(s),
                    new HBDFMLJCDCE { UpMapNode = new HBDFMLJCDCE.Types.AFCNOCDPEIG { LGNOAHMHJHH = { updatedNodes } } },
                    new HBDFMLJCDCE { UpGunGroup = allSquadsUp },
                    new HBDFMLJCDCE { UpSuppression = new HBDFMLJCDCE.Types.BDHFDNFBJIO { MLGFMIEMOID = s.Suppression } }),
            ];
        }

        private static bool Linked(State s, uint a, uint b) =>
            s.Nodes.TryGetValue(a, out Node? na) && na.Links.Contains(b) || s.Nodes.TryGetValue(b, out Node? nb) && nb.Links.Contains(a);

        private static Enemy? EnemyAt(State s, uint node) => s.Enemies.Values.FirstOrDefault(e => e.Alive && e.Node == node);

        private List<SC_GuildWarExploreOpV2> Fight(uint uid, State s, uint squad, uint enemyId)
        {
            if (!s.Squads.TryGetValue(squad, out Squad? q))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotExist)];
            if (!s.Enemies.TryGetValue(enemyId, out Enemy? e) || !e.Alive)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.EnemyNotExist)];
            if ((s.PendingEnemy != enemyId || s.PendingSquad != squad) && (!q.Active || q.Node != e.Node))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.EnemyNotActive)];
            if (e.Hp > 0 && MonsterStage(e.Monster) != 0)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.EnemyTypeNotMatch)];   // elites are fought in their stage
            return [Up([.. Resolve(uid, s, q, e, null)])];
        }

        private uint InvestigationMultiplier(uint uid, uint season, GEDKAMOIMKP kind)
        {
            (uint force, uint rep) = ForceContext(uid, season);
            return GuildWarService.BuildForceSupport(force, rep).Multipliers.GetValueOrDefault((uint)kind, 10000u);
        }

        /// <summary>A fight between a squad and an enemy: the supply it costs, the points and the updates (combat result, squad, enemy).</summary>
        private List<HBDFMLJCDCE> Resolve(uint uid, State s, Squad q, Enemy e, bool? manualWin)
        {
            RecalcSquadPower(s, q);
            uint effEnemyPower = EffectiveEnemyPower(s, e);
            (bool won, uint cost) = FightOutcome(q.Power, effEnemyPower);
            if (manualWin is { } manual)
            {
                won = manual;
                cost = manual ? Math.Min(cost, q.Supply) : q.Supply;
            }
            if (cost >= q.Supply)
            {
                cost = q.Supply;
                if (manualWin is null && won && q.Supply < FightOutcome(q.Power, effEnemyPower).Cost)
                    won = false;
            }
            q.Supply -= cost;
            if (q.Supply == 0)
                q.Active = false;
            if (q.Fortified)
            {
                q.Fortified = false;
                RecalcSquadPower(s, q);
            }
            s.PendingEnemy = 0;
            s.PendingSquad = 0;

            uint suppBefore = s.Suppression;
            HBDFMLJCDCE.Types.PPEILFLDGDH result = new() { KABHFLIFDPF = won, EBJCNLFDOLL = cost, HDLCONKPONP = e.Id, BHMNCEGODIO = q.Id };
            if (won)
            {
                uint score = ApplyScoreMultipliers(uid, s, GEDKAMOIMKP.InvestigationTypeCombat, MonsterScore(e.Monster));
                result.GMGCLEOFOPJ = score;
                result.JDCHMEBPIHB = GEDKAMOIMKP.InvestigationTypeCombat;
                s.Points[1] = s.Points.GetValueOrDefault(1u) + score;
                e.Alive = false;
                RecalcSuppression(s);
            }
            List<HBDFMLJCDCE> resolveUps = [];
            if (s.Suppression != suppBefore)
                resolveUps.Add(new HBDFMLJCDCE { UpSuppression = new HBDFMLJCDCE.Types.BDHFDNFBJIO { MLGFMIEMOID = s.Suppression } });
            resolveUps.Add(new HBDFMLJCDCE { CombatResult = result });
            resolveUps.Add(SquadUp(q, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeCombat));
            resolveUps.Add(EnemyUp(e, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeCombat));
            return resolveUps;
        }

        public List<SC_GuildWarExploreOpV2> ManualResult(uint uid, uint season, uint group, uint enemy, bool won)
        {
            lock (AccountLock.For(uid))
            {
                State? s = Load(uid, season);
                if (s is null || !s.Squads.TryGetValue(group, out Squad? q) || !s.Enemies.TryGetValue(enemy, out Enemy? e) || !e.Alive)
                    return [];
                SC_GuildWarExploreOpV2 reply = Up([.. Resolve(uid, s, q, e, won)]);
                reply.EPCCANNLACO = season;
                Save(uid, s);
                return [reply];
            }
        }

        private List<SC_GuildWarExploreOpV2> Abandon(State s, uint squad)
        {
            if (s.PendingSquad != squad || !s.Squads.TryGetValue(squad, out Squad? q))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotExist)];
            // the squad steps back to where it came from (prefer LastNode, then any clear bidirectional neighbour)
            Enemy? e = s.Enemies.GetValueOrDefault(s.PendingEnemy);
            s.PendingEnemy = 0;
            s.PendingSquad = 0;
            bool IsClear(uint nodeId) => nodeId != 0 && s.Nodes.ContainsKey(nodeId) && EnemyAt(s, nodeId) is null && !s.Squads.Values.Any(o => o.Id != q.Id && o.Node == nodeId && o.Active);
            uint back = q.LastNode != 0 && Linked(s, q.Node, q.LastNode) && IsClear(q.LastNode)
                ? q.LastNode
                : Neighbours(s, q.Node).FirstOrDefault(IsClear);
            if (back != 0)
            {
                q.From = q.Node;
                q.Node = back;
                RecalcSquadPower(s, q);
            }
            List<HBDFMLJCDCE> ups = [SquadUp(q, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeMove)];
            q.From = 0;
            if (e is not null)
                ups.Add(EnemyUp(e, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeNone));
            return [Up([.. ups])];
        }

        /// <summary>The next node of an enemy toward its target and whether a squad stands there (the capture: [current, next], flag when it would attack).</summary>
        private List<SC_GuildWarExploreOpV2> Predict(State s, uint enemyId)
        {
            if (!s.Enemies.TryGetValue(enemyId, out Enemy? e) || !e.Alive)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.EnemyNotExist)];
            List<uint> path = EnemyPath(s, e);
            uint next = path.Count > 1 ? path[1] : e.Node;
            HBDFMLJCDCE.Types.BLOMAGAPMCD m = new() { HDLCONKPONP = e.Id, INIDIJNIJEJ = next, OLANLOGAOGA = s.Squads.Values.Any(q => q.Active && q.Node == next) };
            m.GFLJLGOPJPH.AddRange(path.Count > 1 ? path.Take((int)MonsterMove(e.Monster) + 1) : [e.Node]);
            return [Up(new HBDFMLJCDCE { EnemyNextPosition = m })];
        }

        /// <summary>Shortest path from the enemy to its target (nearest active squad or the command post) for the behaviours that move.</summary>
        private static List<uint> EnemyPath(State s, Enemy e)
        {
            bool moves = e.Behavior switch
            {
                1 or 5 => true,
                3 or 4 => s.Squads.Values.Any(q => q.Active && Distance(s, e.Node, q.Node) <= Math.Max(1, e.Alert)),
                _ => false,
            };
            if (!moves)
                return [e.Node];
            HashSet<uint> targets = [.. s.Squads.Values.Where(q => q.Active).Select(q => q.Node)];
            if (s.Nodes.Values.FirstOrDefault(n => n.Type == 30) is { } post)
                targets.Add(post.Id);
            Dictionary<uint, uint> prev = [];
            Queue<uint> queue = new([e.Node]);
            HashSet<uint> seen = [e.Node];
            while (queue.Count > 0)
            {
                uint at = queue.Dequeue();
                if (at != e.Node && targets.Contains(at))
                {
                    List<uint> path = [at];
                    while (prev.TryGetValue(path[0], out uint p))
                        path.Insert(0, p);
                    return path;
                }
                foreach (uint l in Neighbours(s, at))
                    if (seen.Add(l) && (!s.Nodes.TryGetValue(l, out Node? ln) || !ln.Locked) && (EnemyAt(s, l) is null || targets.Contains(l)))
                    {
                        prev[l] = at;
                        queue.Enqueue(l);
                    }
            }
            return [e.Node];
        }

        private static IEnumerable<uint> Neighbours(State s, uint node) =>
            (s.Nodes.TryGetValue(node, out Node? n) ? n.Links : []).Concat(s.Nodes.Values.Where(o => o.Links.Contains(node)).Select(o => o.Id)).Distinct();

        private static List<uint> UnlockedNeighbours(State s, uint node) =>
            Neighbours(s, node).Where(id => s.Nodes.TryGetValue(id, out Node? nb) && !nb.Locked).ToList();

        private static SC_GuildWarExploreOpV2 UpTerritoryChange(State s, IReadOnlyList<Node> changedNodes)
        {
            RecalcSuppression(s);
            List<Squad> powerChanged = RecalcAllSquadPowersChanged(s);
            HBDFMLJCDCE.Types.AFCNOCDPEIG nodeUp = new();
            foreach (Node n in changedNodes)
                nodeUp.LGNOAHMHJHH.Add(NodeMsg(n));
            List<HBDFMLJCDCE> ups = [new HBDFMLJCDCE { UpMapNode = nodeUp }];
            if (powerChanged.Count > 0)
            {
                HBDFMLJCDCE.Types.CGEMACLOFPL sqUp = new() { FPJFLGFKKIA = HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeNone };
                foreach (Squad q in powerChanged)
                    sqUp.NEDOIDBGNLM.Add(SquadMsg(q, false));
                ups.Add(new HBDFMLJCDCE { UpGunGroup = sqUp });
            }
            ups.Add(new HBDFMLJCDCE { UpSuppression = new HBDFMLJCDCE.Types.BDHFDNFBJIO { MLGFMIEMOID = s.Suppression } });
            return Up([.. ups]);
        }

        private static int Distance(State s, uint a, uint b)
        {
            Dictionary<uint, int> dist = new() { [a] = 0 };
            Queue<uint> queue = new([a]);
            while (queue.Count > 0)
            {
                uint at = queue.Dequeue();
                if (at == b)
                    return dist[at];
                foreach (uint l in Neighbours(s, at))
                    if (dist.TryAdd(l, dist[at] + 1))
                        queue.Enqueue(l);
            }
            return int.MaxValue;
        }

        /// <summary>
        /// End of player turn, verified against all 10 turns of official Capture #10 (map 13102):
        /// 1. Player Direct Capture (end of Phase 1, before Phase 2): active player squads flip their current unlocked node Blue (ONADFDGBLDC=1, EIGDHDJCIPB=0, FAPHOCGCJDP=1).
        /// 2. Enter Enemy Phase (UpTurn Phase=2).
        /// 3. Enemy Encirclement (start of Phase 2, before enemies move; Capture #10 [0555]): any unlocked non-Red node whose EVERY unlocked neighbor is Red flips Red.
        /// 4. Enemy Movement &amp; Direct Capture (Capture #10 [0421]/[0524]/[0557]/[0673]/[0728]): enemies move/attack; stepping onto an unoccupied node flips it Red UNLESS it springs a player-owned Trap (type 100), which stuns the enemy and preserves Blue ownership.
        /// 5. Player Encirclement (end of Phase 2, after enemy moves; Capture #10 [0353]/[0422]/[0729]): any unlocked non-Blue node whose EVERY unlocked neighbor is Blue (excluding locked neighbors) flips Blue.
        /// 6. Next player turn (Turn+1 Phase=1) + reinforcement spawns ONLY on non-PlayerOwned heliports (Capture #10 [0526]/[0700]).
        /// </summary>
        private List<SC_GuildWarExploreOpV2> EndTurn(uint uid, State s)
        {
            if (!s.PlayerTurn)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NotPlayerTurn)];
            if (s.PendingEnemy != 0)
            {
                s.PendingEnemy = 0;
                s.PendingSquad = 0;
            }

            List<SC_GuildWarExploreOpV2> replies = [];
            s.PlayerTurn = false;

            // 1. Player Direct Capture (end of Phase 1): active player squads capture their current unlocked node -> Blue
            List<Node> capturedByPlayer = [];
            foreach (uint id in s.Squads.Values.Where(q => q.Active).Select(q => q.Node).Distinct())
            {
                if (s.Nodes.TryGetValue(id, out Node? n) && !n.Locked && EnemyAt(s, id) is null && !n.PlayerOwned)
                {
                    n.PlayerOwned = true;
                    n.EnemyOwned = false;
                    n.Captured = true;
                    capturedByPlayer.Add(n);
                }
            }
            if (capturedByPlayer.Count > 0)
                replies.Add(UpTerritoryChange(s, capturedByPlayer));

            // 2. Enter Enemy Phase (Phase = 2)
            replies.Add(Up(new HBDFMLJCDCE { UpTurn = new HBDFMLJCDCE.Types.KLEFJOMBKHC { KKPHFEFDKLF = s.Turn, Phase = 2 } }));

            // 3. Enemy Encirclement (start of Phase 2, before enemies move; simultaneous snapshot, locked neighbors excluded)
            HashSet<uint> wasRed = s.Nodes.Values.Where(n => !n.Locked && n.EnemyOwned).Select(n => n.Id).ToHashSet();
            List<Node> encircledByEnemy = [];
            foreach (Node n in s.Nodes.Values.OrderBy(n => n.Id))
            {
                if (n.Locked || n.EnemyOwned) continue;
                List<uint> unbrs = UnlockedNeighbours(s, n.Id);
                if (unbrs.Count > 0 && unbrs.All(id => wasRed.Contains(id)))
                    encircledByEnemy.Add(n);
            }
            if (encircledByEnemy.Count > 0)
            {
                foreach (Node n in encircledByEnemy)
                {
                    n.PlayerOwned = false;
                    n.EnemyOwned = true;
                }
                replies.Add(UpTerritoryChange(s, encircledByEnemy));
            }

            // 4. Enemy Movement, Combat, Trap Stun & Direct Capture
            HashSet<uint> trappedThisTurn = [];
            foreach (Enemy e in s.Enemies.Values.Where(e => e.Alive).OrderBy(e => e.Id).ToList())
            {
                if (e.StunTurns > 0)
                {
                    e.StunTurns--;
                    continue;
                }
                List<uint> path = EnemyPath(s, e);
                if (path.Count < 2)
                    continue;
                int steps = Math.Min((int)MonsterMove(e.Monster), path.Count - 1);
                uint from = e.Node;
                uint to = path[steps];
                Squad? victim = s.Squads.Values.FirstOrDefault(q => q.Active && q.Node == to);
                if (victim is null)
                {
                    e.Node = to;
                    // Player-owned Trap Point (type 100): stuns enemy 1 turn + permanent ArmorBreak, and node STAYS Blue (Capture #10 [0728])!
                    if (s.Nodes.TryGetValue(to, out Node? landed) && landed.Type == 100 && landed.PlayerOwned && !landed.TrapUsed)
                    {
                        landed.TrapUsed = true;
                        e.StunTurns = 1;
                        e.ArmorBroken = true;
                        trappedThisTurn.Add(e.Id);
                        replies.Add(Up(
                            EnemyUp(e, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeMove, [from, to]),
                            new HBDFMLJCDCE { UpMapNode = new HBDFMLJCDCE.Types.AFCNOCDPEIG { LGNOAHMHJHH = { NodeMsg(landed) } } }));
                    }
                    else
                    {
                        replies.Add(Up(EnemyUp(e, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeMove, [from, to])));
                        if (s.Nodes.TryGetValue(to, out Node? capNode) && !capNode.Locked && !capNode.EnemyOwned)
                        {
                            capNode.PlayerOwned = false;
                            capNode.EnemyOwned = true;
                            replies.Add(UpTerritoryChange(s, [capNode]));
                        }
                    }
                    continue;
                }
                // it attacks the squad from the node before it; the enemy shows the target node as its position in the move
                e.Node = to;
                HBDFMLJCDCE move = EnemyUp(e, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeMove);
                move.UpEnemyGroup.GFLJLGOPJPH.Clear();
                e.Node = from;
                replies.Add(Up(move, new HBDFMLJCDCE { EnemyCombat = new HBDFMLJCDCE.Types.EFBDCOEPBBO { HDLCONKPONP = e.Id, BHMNCEGODIO = victim.Id, MOKILHLDDFD = true } }));
                s.PendingEnemy = e.Id;
                s.PendingSquad = victim.Id;
                replies.Add(Up([.. Resolve(uid, s, victim, e, null)]));
            }

            // Active un-stunned stationary enemies standing on a non-Red node reclaim it Red (skip if already surrounded by all-Blue unlocked neighbors to avoid R->B flicker)
            List<Node> reclaimedByEnemy = [];
            foreach (uint nodeId in s.Enemies.Values.Where(e => e.Alive && e.StunTurns == 0 && !trappedThisTurn.Contains(e.Id)).Select(e => e.Node).Distinct())
            {
                if (s.Nodes.TryGetValue(nodeId, out Node? n) && !n.Locked && !n.EnemyOwned
                    && !s.Squads.Values.Any(q => q.Active && q.Node == nodeId))
                {
                    List<uint> unbrs = UnlockedNeighbours(s, nodeId);
                    if (unbrs.Count == 0 || !unbrs.All(id => s.Nodes[id].PlayerOwned))
                    {
                        n.PlayerOwned = false;
                        n.EnemyOwned = true;
                        reclaimedByEnemy.Add(n);
                    }
                }
            }
            if (reclaimedByEnemy.Count > 0)
                replies.Add(UpTerritoryChange(s, reclaimedByEnemy));

            // 5. Player Encirclement (end of Phase 2, after enemies move; simultaneous snapshot, locked neighbors excluded)
            HashSet<uint> wasBlue = s.Nodes.Values.Where(n => !n.Locked && n.PlayerOwned).Select(n => n.Id).ToHashSet();
            List<Node> encircledByPlayer = [];
            foreach (Node n in s.Nodes.Values.OrderBy(n => n.Id))
            {
                if (n.Locked || n.PlayerOwned) continue;
                List<uint> unbrs = UnlockedNeighbours(s, n.Id);
                if (unbrs.Count > 0 && unbrs.All(id => wasBlue.Contains(id)))
                    encircledByPlayer.Add(n);
            }
            if (encircledByPlayer.Count > 0)
            {
                foreach (Node n in encircledByPlayer)
                {
                    n.PlayerOwned = true;
                    n.EnemyOwned = false;
                    n.Captured = true;
                }
                replies.Add(UpTerritoryChange(s, encircledByPlayer));
            }

            replies.Add(Up(ReinforceUp(s)));

            // 6. The new player turn
            s.Turn++;
            if (s.Turn > s.MaxTurns)
            {
                s.Finished = true;
                replies.Add(Up(new HBDFMLJCDCE { PendingSettle = new HBDFMLJCDCE.Types.LKKFPIPIAEN { JONLCAGBGJE = true } }));
                return replies;
            }
            s.PlayerTurn = true;
            List<HBDFMLJCDCE> start = [];
            foreach (Squad q in s.Squads.Values)
            {
                bool resumedSquad = q.Supply > 0 && !q.Active;
                bool resetActed = q.Acted;
                q.Acted = false;
                if (resumedSquad)
                    q.Active = true;
                if (resumedSquad || resetActed)
                    start.Add(SquadUp(q, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeActionResume));
            }
            s.ActionPoints = BaseActionPoints + (uint)s.Squads.Values.Count(q => q.Active);
            start.Add(ActionPointUp(s));
            start.Add(TurnUp(s));
            replies.Add(Up([.. start]));

            List<HBDFMLJCDCE> spawns = [];
            foreach (Reinforce r in ActiveReinforcements(s).ToList())
            {
                if (r.Countdown > 1)
                {
                    r.Countdown--;
                    continue;
                }
                r.Countdown = r.Period;
                r.Left--;
                if (EnemyAt(s, r.Node) is not null || s.Squads.Values.Any(q => q.Active && q.Node == r.Node))
                    continue;
                Enemy e = new() { Id = ++s.NextEnemy, Monster = r.Monster, Behavior = r.Behavior, Node = r.Node, Home = r.Node, Spawned = true, Event = r.EventId };
                s.Enemies[e.Id] = e;
                spawns.Add(EnemyUp(e, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeSpawn));
            }
            spawns.Add(EventsUp(s, false));
            replies.Add(Up([.. spawns]));
            replies.Add(Up(ReinforceUp(s)));
            RecordTurnSnapshot(s);
            return replies;
        }

        /// <summary>Update 20 of the capture: the state of the reinforcement events (countdown, spawns left), with their ids at the start.</summary>
        private static HBDFMLJCDCE EventsUp(State s, bool withIds)
        {
            HBDFMLJCDCE.Types.ReinforceEventUpdate up = new();
            foreach (Reinforce r in ActiveReinforcements(s))
            {
                if (withIds)
                    up.EventIds.Add(r.EventId);
                up.Events.Add(new IMPGNGOBADK { EventId = r.EventId, ODDKMDAAEHF = r.Countdown, IIDCPMPCEIJ = r.Left, CIECILJOIJH = -1 });
            }
            return new HBDFMLJCDCE { UpReinforceEvent = up };
        }

        /// <summary>
        /// A squad on a resource point (node type 20) gathers it (Capture #8 [475..476]):
        /// <c>GuildwarPointTypeData</c> col 7 = draw count (2/3/4), col 10 = {GuildwarResourceData id: weight}, col 14 = 1 collect / 2 exploration / 3 mapping.
        /// Note: col 11 is an event-pool ID (331xxxx/332xxxx), NOT a resource item ID — putting it in Rewards crashed the client collect UI.
        /// Returns two packets matching official Capture #8: [UpCollect, UpMapNode (with IMOMAEAOOKF preserved), UpGunGroup(ActionEnded), UpSuppression] followed by [CollectSettle].
        /// </summary>
        private List<SC_GuildWarExploreOpV2> Collect(uint uid, State s, uint squad)
        {
            if (s.PendingEnemy != 0)
            {
                s.PendingEnemy = 0;
                s.PendingSquad = 0;
            }
            if (!s.Squads.TryGetValue(squad, out Squad? q))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotExist)];
            if (!s.Nodes.TryGetValue(q.Node, out Node? n) || n.Type != 20 || n.Resource == 0 || n.Collected)
                return [Fail(s.Season, n is { Type: 20 } ? HBDFMLJCDCE.Types.LJPDGAGOLOB.IsFullyCollected : HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeTypeNotMatch)];
            PbMsg? point = GuildWarTables.PointType(n.Resource);
            GEDKAMOIMKP kind = point?.U(14) switch
            {
                2 => GEDKAMOIMKP.InvestigationTypeExploration,
                3 => GEDKAMOIMKP.InvestigationTypeMapping,
                _ => GEDKAMOIMKP.InvestigationTypeCollect,
            };
            uint draws = point?.U(7) is var c7 and > 0 ? (uint)c7 : 2u;
            Dictionary<uint, uint> got = [];
            List<uint> rolledItems = [];
            uint score = 0;
            IReadOnlyDictionary<uint, uint> resScores = GuildWarTables.ResourceScores;
            List<(uint Id, uint Weight)> pool = point?.Msgs(10)
                .Select(m => ((uint)m.U(1), (uint)m.U(2)))
                .Where(p => p.Item1 != 0 && resScores.ContainsKey(p.Item1))
                .ToList() ?? [];
            long totalWeight = pool.Sum(p => (long)p.Weight);
            if (pool.Count > 0 && totalWeight > 0)
            {
                for (uint draw = 0; draw < draws; draw++)
                {
                    long roll = Random.Shared.NextInt64(totalWeight);
                    foreach ((uint id, uint weight) in pool)
                    {
                        if ((roll -= weight) < 0)
                        {
                            got[id] = got.GetValueOrDefault(id) + 1;
                            rolledItems.Add(id);
                            score += resScores.GetValueOrDefault(id);
                            break;
                        }
                    }
                }
            }
            score = ApplyScoreMultipliers(uid, s, kind, score);
            foreach ((uint id, uint count) in got)
                s.Rewards[id] = s.Rewards.GetValueOrDefault(id) + count;
            s.Points[(uint)kind] = s.Points.GetValueOrDefault((uint)kind) + score;
            n.Collected = true;
            n.CollectedCount = draws;
            n.CollectedScore = score;
            n.CollectedRewards = new Dictionary<uint, uint>(got);
            n.CollectedItems = rolledItems;
            q.Acted = true;
            RecalcSuppression(s);

            HBDFMLJCDCE.Types.LHLAOAFMFFP upCollect = new()
            {
                KLBDEIPJNGJ = draws,
                GMGCLEOFOPJ = score,
                JDCHMEBPIHB = kind,
                JBEONCNOEEA = n.Id,
            };
            foreach (uint resId in rolledItems)
                upCollect.BDFGFDMAMIH.Add(new ECACIEEMFAH { EKFEACPGLIE = resId });

            HBDFMLJCDCE.Types.HCIEOIKCKLA settle = new()
            {
                GMGCLEOFOPJ = score,
                JDCHMEBPIHB = kind,
                JBEONCNOEEA = n.Id,
                HHMMGKMCOPD = draws,
            };
            foreach ((uint id, uint count) in got)
                settle.Rewards[id] = count;

            return
            [
                Up(
                    new HBDFMLJCDCE { UpCollect = upCollect },
                    new HBDFMLJCDCE { UpMapNode = new HBDFMLJCDCE.Types.AFCNOCDPEIG { LGNOAHMHJHH = { NodeMsg(n) } } },
                    SquadUp(q, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeActionEnded),
                    new HBDFMLJCDCE { UpSuppression = new HBDFMLJCDCE.Types.BDHFDNFBJIO { MLGFMIEMOID = s.Suppression } }),
                Up(new HBDFMLJCDCE { CollectSettle = settle }),
            ];
        }

        /// <summary>A squad on a supply point (node type 42, once per point) refills its supply.</summary>
        private List<SC_GuildWarExploreOpV2> Supply(State s, uint squad)
        {
            if (!s.Squads.TryGetValue(squad, out Squad? q))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotExist)];
            if (!s.Nodes.TryGetValue(q.Node, out Node? n) || n.Type is not (42 or 30))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.CannotSupplyHere)];
            if (q.Supply >= q.MaxSupply)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.SupplyAlreadyFull)];
            if (n.Type == 42 && n.SupplyLeft == 0)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.SupplyPointExhausted)];
            if (n.Type == 42)
                n.SupplyLeft--;
            q.Supply = q.MaxSupply;
            q.Active = true;
            return [Up(SquadUp(q, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeActionResume), new HBDFMLJCDCE { UpMapNode = new HBDFMLJCDCE.Types.AFCNOCDPEIG { LGNOAHMHJHH = { NodeMsg(n) } } })];
        }

        /// <summary>
        /// Resolves a resource-node event option from <c>GuildwarResourceEventData</c> (f14/f21/f28):
        /// - Season 3 events (IDs in <c>GuildwarResourceData</c>, e.g. Event 3020 opt 2 -> 3100102; Capture #10 [0722..0724]): awards the chosen resource item + remaining point draws via <c>UpCollect</c> + <c>CollectSettle</c>.
        /// - Season 1/2 buff events (IDs in <c>GuildwarBuffData</c>, e.g. Event 11 opt 2 -> Buff 31): records buff in <c>EventBuffs</c>, recalculates squad powers, and grants points for <c>effType == 1</c>.
        /// </summary>
        private List<SC_GuildWarExploreOpV2> SelectEventOption(uint uid, State s, COCFIHHCPFM.Types.PANDPOJHOGC req)
        {
            if (s.PendingEnemy != 0)
            {
                s.PendingEnemy = 0;
                s.PendingSquad = 0;
            }
            PbMsg? ev = GuildWarTables.ResourceEvent(req.EventId);
            int optField = req.KDLJGHCNJHN switch { 1 => 14, 2 => 21, 3 => 28, _ => 14 };
            List<(uint Id, uint Weight)> pool = ev?.Msgs(optField)
                .Select(m => ((uint)m.U(1), (uint)m.U(2)))
                .Where(p => p.Item1 != 0)
                .ToList() ?? [];
            if (pool.Count == 0 && ev is not null)
                pool = new[] { 14, 21, 28, 10, 18 }
                    .SelectMany(f => ev.Msgs(f).Select(m => ((uint)m.U(1), (uint)m.U(2))))
                    .Where(p => p.Item1 != 0).ToList();

            uint chosenId = 0;
            long totalWeight = pool.Sum(p => (long)Math.Max(1u, p.Weight));
            if (pool.Count > 0 && totalWeight > 0)
            {
                long roll = Random.Shared.NextInt64(totalWeight);
                foreach ((uint cid, uint w) in pool)
                {
                    if ((roll -= Math.Max(1u, w)) < 0)
                    {
                        chosenId = cid;
                        break;
                    }
                }
            }

            // Season 3 Resource-Item Event (Capture #10 [0722..0724]: 3020 opt 2 -> 3100102); prefer Buff branch when ID < 100000 exists in GuildwarBuffData
            IReadOnlyDictionary<uint, uint> resScores = GuildWarTables.ResourceScores;
            if (chosenId != 0 && (chosenId >= 100000 || GuildWarTables.Buff(chosenId) is null) && resScores.TryGetValue(chosenId, out uint evResScore))
            {
                Node? node = req.JBEONCNOEEA != 0 ? s.Nodes.GetValueOrDefault(req.JBEONCNOEEA) : null;
                PbMsg? point = node is { Resource: > 0 } ? GuildWarTables.PointType(node.Resource) : null;
                GEDKAMOIMKP kind = point?.U(14) switch
                {
                    2 => GEDKAMOIMKP.InvestigationTypeExploration,
                    3 => GEDKAMOIMKP.InvestigationTypeMapping,
                    _ => GEDKAMOIMKP.InvestigationTypeCollect,
                };
                uint draws = point?.U(7) is var c7 and > 0 ? (uint)c7 : 2u;
                Dictionary<uint, uint> got = new() { [chosenId] = 1u };
                List<uint> rolledItems = [chosenId];
                uint rawScore = evResScore;

                List<(uint Id, uint Weight)> ptPool = point?.Msgs(10)
                    .Select(m => ((uint)m.U(1), (uint)m.U(2)))
                    .Where(p => p.Item1 != 0 && resScores.ContainsKey(p.Item1))
                    .ToList() ?? [];
                long ptTotal = ptPool.Sum(p => (long)p.Weight);
                if (ptPool.Count > 0 && ptTotal > 0)
                {
                    for (uint d = 1; d < draws; d++)
                    {
                        long r = Random.Shared.NextInt64(ptTotal);
                        foreach ((uint id, uint wt) in ptPool)
                        {
                            if ((r -= wt) < 0)
                            {
                                got[id] = got.GetValueOrDefault(id) + 1;
                                rolledItems.Add(id);
                                rawScore += resScores.GetValueOrDefault(id);
                                break;
                            }
                        }
                    }
                }

                uint finalScore = ApplyScoreMultipliers(uid, s, kind, rawScore);
                foreach ((uint id, uint count) in got)
                    s.Rewards[id] = s.Rewards.GetValueOrDefault(id) + count;
                s.Points[(uint)kind] = s.Points.GetValueOrDefault((uint)kind) + finalScore;

                HBDFMLJCDCE.Types.LHLAOAFMFFP upCollect = new()
                {
                    KLBDEIPJNGJ = draws,
                    GMGCLEOFOPJ = finalScore,
                    JDCHMEBPIHB = kind,
                    JBEONCNOEEA = req.JBEONCNOEEA,
                };
                for (int idx = 0; idx < rolledItems.Count; idx++)
                {
                    var itemMsg = new ECACIEEMFAH { EKFEACPGLIE = rolledItems[idx] };
                    if (idx == 0)
                        itemMsg.MergeFrom(new PbW().V(1, req.EventId).V(2, req.KDLJGHCNJHN).ToArray());
                    upCollect.BDFGFDMAMIH.Add(itemMsg);
                }

                HBDFMLJCDCE.Types.HCIEOIKCKLA settle = new()
                {
                    GMGCLEOFOPJ = finalScore,
                    JDCHMEBPIHB = kind,
                    JBEONCNOEEA = req.JBEONCNOEEA,
                    HHMMGKMCOPD = draws,
                };
                foreach ((uint id, uint count) in got)
                    settle.Rewards[id] = count;

                List<HBDFMLJCDCE> evUps = [new HBDFMLJCDCE { UpCollect = upCollect }];
                if (node is not null)
                {
                    node.Collected = true;
                    node.CollectedCount = draws;
                    node.CollectedScore = finalScore;
                    node.CollectedRewards = new Dictionary<uint, uint>(got);
                    node.CollectedItems = rolledItems;
                    RecalcSuppression(s);
                    evUps.Add(new HBDFMLJCDCE { UpMapNode = new HBDFMLJCDCE.Types.AFCNOCDPEIG { LGNOAHMHJHH = { NodeMsg(node) } } });
                    if (s.Squads.Values.FirstOrDefault(q => q.Active && q.Node == node.Id) is { } collector)
                    {
                        collector.Acted = true;
                        evUps.Add(SquadUp(collector, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeActionEnded));
                    }
                }
                evUps.Add(new HBDFMLJCDCE { UpSuppression = new HBDFMLJCDCE.Types.BDHFDNFBJIO { MLGFMIEMOID = s.Suppression } });
                return [Up([.. evUps]), Up(new HBDFMLJCDCE { CollectSettle = settle })];
            }

            // Season 1/2 Buff Event (e.g. Event 11 opt 2 -> Buff 31)
            if (chosenId != 0 && !s.EventBuffs.Contains(chosenId))
            {
                s.EventBuffs.Add(chosenId);
                RecalcAllSquadPowers(s);
            }

            List<HBDFMLJCDCE> ups = [];
            if (req.JBEONCNOEEA != 0 && s.Nodes.TryGetValue(req.JBEONCNOEEA, out Node? bNode))
            {
                bNode.Captured = true;
                ups.Add(new HBDFMLJCDCE { UpMapNode = new HBDFMLJCDCE.Types.AFCNOCDPEIG { LGNOAHMHJHH = { NodeMsg(bNode) } } });
            }

            PbMsg? buffRow = chosenId == 0 ? null : GuildWarTables.Buff(chosenId);
            if (buffRow is not null && buffRow.U(6) == 1)
            {
                GEDKAMOIMKP kind = GEDKAMOIMKP.InvestigationTypeExploration;
                uint basePts = 50u;
                if (double.TryParse(buffRow.Str(7), System.Globalization.CultureInfo.InvariantCulture, out double pct) && pct > 0)
                    basePts = Math.Max(50u, (uint)Math.Round(500.0 * pct));
                uint mult = InvestigationMultiplier(uid, s.Season, kind);
                uint pts = mult > 10000u ? (uint)Math.Max(basePts, (ulong)basePts * mult / 10000UL) : basePts;
                s.Points[(uint)kind] = s.Points.GetValueOrDefault((uint)kind) + pts;
                ups.Add(new HBDFMLJCDCE
                {
                    UpInvestigationPoint = new HBDFMLJCDCE.Types.OPFIOFBICBJ
                    {
                        JDCHMEBPIHB = kind,
                        KKNIJGNGAAC = pts,
                        OONJAFKILOI = s.Points[(uint)kind],
                    },
                });
            }
            ups.Add(new HBDFMLJCDCE { UpSuppression = new HBDFMLJCDCE.Types.BDHFDNFBJIO { MLGFMIEMOID = s.Suppression } });
            return [Up([.. ups])];
        }

        private List<SC_GuildWarExploreOpV2> Teleport(State s, COCFIHHCPFM.Types.KMEEEMIOPCG req)
        {
            uint squad = req.BHMNCEGODIO;
            uint to = req.INIDIJNIJEJ;
            bool isRange = req.DLCNJFNGDPN == HPINLFPFOKP.TeleportTypeRange;
            if (s.PendingEnemy != 0)
            {
                s.PendingEnemy = 0;
                s.PendingSquad = 0;
            }
            if (!s.Squads.TryGetValue(squad, out Squad? q))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotExist)];
            if (!s.Nodes.TryGetValue(to, out Node? n))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeNotExist)];
            bool inTeleportRange = s.Nodes.TryGetValue(q.Node, out Node? curNode) && curNode.Type == 50 && curNode.RangeNodes.Contains(to);
            if (!inTeleportRange && !n.PlayerOwned && n.Type is not (30 or 32))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeNotOccupied)];
            if (n.Locked)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeNotOccupied)];
            if (EnemyAt(s, to) is not null || s.Squads.Values.Any(o => o.Id != q.Id && o.Active && o.Node == to))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeInterimUsed)];
            if (s.ActionPoints < 1 && !inTeleportRange)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ActionPointsNotEnough)];
            if (!inTeleportRange)
                s.ActionPoints--;
            q.LastNode = q.Node;
            q.Node = to;
            if (n.Type == 70)
                q.Fortified = true;
            RecalcSquadPower(s, q);
            var upKind = isRange || inTeleportRange
                ? HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeTeleportRange
                : HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeTeleport;
            return inTeleportRange
                ? [Up(SquadUp(q, upKind))]
                : [Up(ActionPointUp(s), SquadUp(q, upKind))];
        }

        // ---------- multi-turn take back (Capture #10 [0441..0450]) ----------

        private static string Snapshot(State s)
        {
            string? keepSingle = s.TurnSnapshot;
            Dictionary<uint, string> keepMap = s.TurnSnapshots;
            s.TurnSnapshot = null;
            s.TurnSnapshots = [];
            string json = System.Text.Json.JsonSerializer.Serialize(s);
            s.TurnSnapshot = keepSingle;
            s.TurnSnapshots = keepMap;
            return json;
        }

        private static void RecordTurnSnapshot(State s)
        {
            string snap = Snapshot(s);
            s.TurnSnapshot = snap;
            s.TurnSnapshots[s.Turn] = snap;
        }

        private static string? FindSnapshot(State s, uint requestedTurn)
        {
            if (requestedTurn != 0 && s.TurnSnapshots.TryGetValue(requestedTurn, out string? exact))
                return exact;
            if (s.TurnSnapshots.Count > 0)
                return s.TurnSnapshots.OrderByDescending(kv => kv.Key).First().Value;
            return s.TurnSnapshot;
        }

        private List<SC_GuildWarExploreOpV2> TakeBack(uint uid, ref State s, COCFIHHCPFM.Types.OCMLHEGCBGG req)
        {
            if (s.TakeBacks >= MaxTakeBacks)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.TakeBackTimesExhausted)];
            string? snap = FindSnapshot(s, req.CPLCKJBGOAP);
            if (snap is null || System.Text.Json.JsonSerializer.Deserialize<State>(snap) is not { } back)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.TakeBackSnapshotNotFound)];
            if (!back.OwnershipV2)
                MigrateLegacyOwnership(back);
            back.TakeBacks = s.TakeBacks + 1;
            back.TurnSnapshots = s.TurnSnapshots
                .Where(kv => kv.Key <= back.Turn)
                .ToDictionary(kv => kv.Key, kv => kv.Value);
            back.TurnSnapshots[back.Turn] = snap;
            back.TurnSnapshot = snap;
            s = back;
            CAGAIENHODO tbType = req.GGEAMLKHGLK != CAGAIENHODO.TakeBackTypeNone ? req.GGEAMLKHGLK : CAGAIENHODO.TakeBackTypeTurn;
            HBDFMLJCDCE.Types.EGKNLFMHDLD info = new() { EEGKNBDKDDD = Board(uid, s), GGEAMLKHGLK = tbType, CPLCKJBGOAP = s.Turn };
            return [Up(new HBDFMLJCDCE { TakeBackInfo = info })];
        }

        private List<SC_GuildWarExploreOpV2> TakeBackPreview(uint uid, State s, COCFIHHCPFM.Types.GEBHKLHAJON req)
        {
            string? snap = FindSnapshot(s, req.CPLCKJBGOAP);
            if (snap is null || System.Text.Json.JsonSerializer.Deserialize<State>(snap) is not { } back)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.TakeBackSnapshotNotFound)];
            if (!back.OwnershipV2)
                MigrateLegacyOwnership(back);
            CAGAIENHODO tbType = req.GGEAMLKHGLK != CAGAIENHODO.TakeBackTypeNone ? req.GGEAMLKHGLK : CAGAIENHODO.TakeBackTypeTurn;
            HBDFMLJCDCE.Types.CIFLHCDMCKB preview = new() { EEGKNBDKDDD = Board(uid, back).ToByteString(), GGEAMLKHGLK = tbType, CPLCKJBGOAP = back.Turn };
            return [Up(new HBDFMLJCDCE { TakeBackPreview = preview })];
        }

        private List<SC_GuildWarExploreOpV2> TakeBackList(State s)
        {
            HBDFMLJCDCE.Types.DMGKNKDNKGG list = new();
            if (s.TakeBacks < MaxTakeBacks)
            {
                List<uint> savedTurns = s.TurnSnapshots.Count > 0
                    ? s.TurnSnapshots.Keys.OrderBy(t => t).ToList()
                    : (s.TurnSnapshot is not null ? [s.Turn] : []);
                foreach (uint t in savedTurns)
                {
                    // Official Capture #10 [0442] on Turn 5: f1 (Turn-type) = [1..4], f2 (Op-type) = [1..5]
                    if (t < s.Turn || savedTurns.Count == 1)
                        list.FIHNLBJDFJK.Add(t);
                    list.ODNAILPLAHH.Add(t);
                }
            }
            return [Up(new HBDFMLJCDCE { TakeBackList = list })];
        }

        // ---------- settle and records ----------

        public SC_GuildWarExploreSettleV2 Settle(uint uid, uint season, bool giveUp)
        {
            lock (AccountLock.For(uid))
            {
                SC_GuildWarExploreSettleV2 reply = new() { EPCCANNLACO = season };
                State? s = Load(uid, season);
                if (s is null)
                    return reply;
                if (giveUp)
                {
                    // Official Capture #10 [0169..0170]/[0263..0264]/[0319..0320]: giveUp returns empty settle & discards run
                    Save(uid, null);
                    Log.Information("Guild war explore: account {Uid} abandoned area {Area} on turn {Turn}.", uid, s.Area, s.Turn);
                    return reply;
                }
                foreach ((uint k, uint v) in s.Points)
                    reply.OONJAFKILOI[k] = v;
                foreach ((uint k, uint v) in s.Rewards)
                    reply.Rewards[k] = v;
                uint total = (uint)s.Points.Values.Sum(v => (long)v);
                if (total > 0)
                {
                    // Capture #8 [0516] & Capture #10 [0780]: field 4 (ALKOJNOAGDG) carries area guild-currency reward
                    if (Area(s.Area) is { } areaRow)
                    {
                        foreach (PbMsg reward in areaRow.Msgs(25))
                        {
                            uint itemId = (uint)reward.U(1);
                            uint count = (uint)reward.U(2);
                            if (itemId != 0 && count != 0)
                                reply.ALKOJNOAGDG[itemId] = (reply.ALKOJNOAGDG.TryGetValue(itemId, out uint prev) ? prev : 0u) + count;
                        }
                    }
                    reply.PCNMEIHMFBD = total;
                    reply.FDAMLIGCIKC = s.Turn;
                }

                List<Record> history = [.. accountState.Get<List<Record>>(uid, HistoryKey) ?? []];
                Record settled = new() { Id = s.Id, Season = s.Season, Start = s.StartTime, Area = s.Area, Time = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Turns = s.Turn, Points = new(s.Points), Rewards = new(s.Rewards) };
                TotalsStore totals = LoadTotals(uid);
                AccumulateRecord(totals, settled);
                accountState.Set(uid, TotalsKey, totals);
                history.Add(settled);
                accountState.Set(uid, HistoryKey, history.TakeLast(50).ToList());
                Save(uid, null);
                Log.Information("Guild war explore: account {Uid} settled area {Area} after {Turns} turns, {Points} points.", uid, s.Area, s.Turn, total);
                return reply;
            }
        }

        public SC_GetGuildWarExploreRecordV2 Records(uint uid, uint season, bool last, uint area)
        {
            SC_GetGuildWarExploreRecordV2 reply = new() { EPCCANNLACO = season, ELEJLKDILCB = last, AreaId = area };
            return reply;
        }
    }
}
