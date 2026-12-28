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
        /// <summary>The finished explorations of the player, oldest first.</summary>
        IReadOnlyList<GuildWarExploreService.Record> History(uint uid);
        /// <summary>Per-area total points and breakdown by investigation type for the season (SC_GuildWarIndividualRewardsV2).</summary>
        IReadOnlyDictionary<uint, (uint Total, Dictionary<uint, uint> ByType)> AreaBreakdown(uint uid, uint season);
        /// <summary>The squad waiting to fight the elite whose stage is <paramref name="stage"/> (its dolls and their order), or null.</summary>
        (List<uint> Guns, List<uint> Sequence)? SquadForStage(uint uid, uint stage);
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

        public sealed class Node
        {
            public uint Id { get; set; }
            public uint Type { get; set; }
            public List<uint> Links { get; set; } = [];
            public uint Resource { get; set; }
            public bool Collected { get; set; }
            public uint CollectedCount { get; set; }
            public uint CollectedScore { get; set; }
            public Dictionary<uint, uint> CollectedRewards { get; set; } = [];
            public List<uint> CollectedItems { get; set; } = [];
            public bool Seen { get; set; }
            public bool Fog { get; set; }
            public bool Captured { get; set; }
            public uint SupplyLeft { get; set; }
        }

        public sealed class Squad
        {
            public uint Id { get; set; }
            public List<uint> Guns { get; set; } = [];
            public List<uint> Sequence { get; set; } = [];
            public uint Power { get; set; }
            public uint Supply { get; set; }
            public uint MaxSupply { get; set; }
            public uint Node { get; set; }
            public uint From { get; set; }
            public uint Target { get; set; }
            public bool Active { get; set; } = true;
            public bool Acted { get; set; }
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
            public string? TurnSnapshot { get; set; }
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

        private static PbMsg? Value() => RawTables.Rows("GuildwarValueData").FirstOrDefault();
        private static uint ValueOf(int field, uint fallback) => Value() is { } v && v.U(field) is var x and > 0 ? (uint)x : fallback;
        private static uint BaseActionPoints => ValueOf(2, 5);
        private static uint SpawnCost => ValueOf(3, 1);
        private static uint MaxSupply => ValueOf(10, 12);
        private const uint MaxTakeBacks = 3;

        /// <summary>Board enemy strength divisor (1 = normal official GuildwarMonsterData combat power).</summary>
        public const uint EnemyPowerDivisor = 1u;

        private static PbMsg? Area(uint area) => RawTables.Rows("GuildwarAreaData").FirstOrDefault(r => r.U(1) == area);
        private static PbMsg? Monster(uint id) => RawTables.Rows("GuildwarMonsterData").FirstOrDefault(r => r.U(1) == id);
        public static uint RawMonsterPower(uint id) => Monster(id) is { } m ? (uint)m.U(6) : 50000;
        public static uint MonsterPower(uint id) => Math.Max(1u, RawMonsterPower(id) / EnemyPowerDivisor);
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
            foreach (PbMsg row in RawTables.Rows("GuildwarBattleSupplyData"))
            {
                string[] range = row.Str(4).Split(':');
                if (range.Length == 2 && double.TryParse(range[0], System.Globalization.CultureInfo.InvariantCulture, out double from)
                    && double.TryParse(range[1], System.Globalization.CultureInfo.InvariantCulture, out double to) && ratio >= from && ratio < to)
                    return (row.U(5) == 1, (uint)row.U(6));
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

        private State? Load(uint uid, uint season) => accountState.Get<State>(uid, Key) is { } s && s.Season == season ? s : null;
        private void Save(uint uid, State? s) => accountState.Set(uid, Key, s);

        public uint TotalPoints(uint uid, uint season) =>
            (uint)(accountState.Get<List<Record>>(uid, HistoryKey) ?? []).Sum(r => r.Points.Values.Sum(v => (long)v));

        public (List<uint> Guns, List<uint> Sequence)? SquadForStage(uint uid, uint stage)
        {
            if (accountState.Get<State>(uid, Key) is not { Finished: false } s)
                return null;
            Enemy? e = s.PendingEnemy != 0 && s.Enemies.TryGetValue(s.PendingEnemy, out Enemy? pe) && pe.Alive && MonsterStage(pe.Monster) == stage
                ? pe
                : s.Enemies.Values.FirstOrDefault(x => x.Alive && MonsterStage(x.Monster) == stage && s.Squads.Values.Any(q => q.Active && q.Node == x.Node));
            if (e is null)
                return null;
            Squad? q = s.PendingSquad != 0 && s.Squads.TryGetValue(s.PendingSquad, out Squad? pq) && pq.Active && pq.Node == e.Node
                ? pq
                : s.Squads.Values.FirstOrDefault(x => x.Active && x.Node == e.Node);
            return q is null ? null : (q.Guns, q.Sequence);
        }

        public IReadOnlyList<Record> History(uint uid) => accountState.Get<List<Record>>(uid, HistoryKey) ?? [];

        public uint AreaPoints(uint uid, uint area) =>
            (uint)(accountState.Get<List<Record>>(uid, HistoryKey) ?? []).Where(r => r.Area == area).Sum(r => r.Points.Values.Sum(v => (long)v));

        public IReadOnlyDictionary<uint, (uint Total, Dictionary<uint, uint> ByType)> AreaBreakdown(uint uid, uint season)
        {
            Dictionary<uint, (uint Total, Dictionary<uint, uint> ByType)> map = [];
            foreach (Record r in (accountState.Get<List<Record>>(uid, HistoryKey) ?? []).Where(r => season == 0 || r.Season == season))
            {
                if (!map.TryGetValue(r.Area, out var entry))
                    entry = (0u, new Dictionary<uint, uint>());
                uint runTotal = 0;
                foreach ((uint kind, uint pts) in r.Points)
                {
                    if (pts == 0) continue;
                    runTotal += pts;
                    entry.ByType[kind] = entry.ByType.GetValueOrDefault(kind) + pts;
                }
                entry.Total += runTotal;
                map[r.Area] = entry;
            }
            return map;
        }

        public SC_GuildWarExploreInfoV2 Info(uint uid, uint season)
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

        public SC_GuildWarExploreStartV2 Start(uint uid, uint season, uint area, bool resume, List<IMessage> after)
        {
            State? s = Load(uid, season);
            bool resumed = s is { Finished: false };
            if (!resumed)
            {
                s = NewState(season, area);
                if (s is null)
                    return new SC_GuildWarExploreStartV2 { EPCCANNLACO = season };
                s.TurnSnapshot = Snapshot(s);
                Save(uid, s);
            }
            else if (s!.PendingEnemy != 0 || s.PendingSquad != 0)
            {
                // Never leave a resumed board permanently locked by an unconfirmed combat prompt (Code 20)
                s.PendingEnemy = 0;
                s.PendingSquad = 0;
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

        private State? NewState(uint season, uint area)
        {
            PbMsg? areaRow = Area(area);
            if (areaRow is null)
                return null;
            List<ulong> maps = areaRow.Nums(5);
            uint map = maps.Count > 0 ? (uint)maps[Random.Shared.Next(maps.Count)] : 0;
            List<PbMsg> points = RawTables.Rows("GuildwarMapData").Where(r => r.U(2) == map).OrderBy(r => r.U(3)).ToList();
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
                Suppression = 371,
            };
            uint offset = (uint)areaRow.U(9);
            List<ulong> sequence = RawTables.Rows("GuildwarMonsterSequenceData").FirstOrDefault(r => r.U(1) == areaRow.U(4))?.Nums(3) ?? [];

            foreach (PbMsg p in points)
            {
                string[] type = p.Str(6).Split(':');
                Node node = new() { Id = (uint)p.U(3), Links = p.Nums(5).Select(x => (uint)x).ToList() };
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

            uint post = s.Nodes.Values.FirstOrDefault(n => n.Type == 30)?.Id ?? 0;
            foreach (Node n in s.Nodes.Values)
                n.Fog = n.Id != post && !(s.Nodes.TryGetValue(post, out Node? hq) && hq.Links.Contains(n.Id));
            if (s.Nodes.TryGetValue(post, out Node? command))
            {
                command.Seen = true;
                foreach (uint l in command.Links)
                    if (s.Nodes.TryGetValue(l, out Node? near))
                        near.Seen = true;
            }

            // reinforcements of the map: GuildwarMapEventData type 1 whose id starts with the map (131020101 on map 13102):
            // 3 = [?, ?, monster, behaviour, ?, ?, node, countdown, period, count]
            string prefix = map.ToString();
            foreach (PbMsg e in RawTables.Rows("GuildwarMapEventData").Where(r => r.U(2) == 1 && r.U(1).ToString().StartsWith(prefix)))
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
            List<PbMsg> rows = RawTables.Rows("GuildwarPointTypeData").Where(r => r.U(6) == 20 && r.U(7) == seq + 1 || r.U(6) == 20 && r.U(1) == seq + 4).ToList();
            if (rows.Count == 0)
                rows = RawTables.Rows("GuildwarPointTypeData").Where(r => r.U(6) == 20).ToList();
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

        private static HBDFMLJCDCE ReinforceUp(State s)
        {
            HBDFMLJCDCE.Types.POJMFOCIOBA r = new();
            foreach (Reinforce e in s.Reinforcements.Where(e => e.Left > 0))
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
            EIIJPGFCLHL.Types.NGFAFBANEIN m = new() { Id = n.Id, Type = n.Type, ONADFDGBLDC = n.Seen, EIGDHDJCIPB = n.Fog && !n.Seen, FAPHOCGCJDP = n.Captured };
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

        private static LHNILJKKHHK EnemyMsg(Enemy e) => new()
        {
            Id = e.Id, HCOBNIPEHOH = e.Monster, KEOMOPMGMKI = BehaviorOf(e.Behavior), AELBOGNLEJM = e.Behavior == 3 ? e.Alert : 0,
            LDLCBHAEFHO = e.Node, LPFAGOAADJF = e.Home, AMAEPCECDLP = e.Alive, DAEKPAPAOPG = true, PDLDPKJJEND = e.Hp, SpawnEventId = e.Event,
            CDNDJKGIKOE = { e.Spawned ? new uint[] { 0 } : [] },
        };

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
                ? (uint)guild.Members.Keys.Sum(m => (long)TotalPoints((uint)m, season))
                : TotalPoints(uid, season);
            return (force, reputation);
        }

        public SupportTeams.Battle? ForceSupportBattle(uint uid)
        {
            if (accountState.Get<State>(uid, Key) is not { Finished: false } s)
                return null;
            (uint force, uint rep) = ForceContext(uid, s.Season);
            GuildWarService.ForceSupportInfo fs = GuildWarService.BuildForceSupport(force, rep);
            if (fs.Squads.Count == 0)
                return null;

            var supportGroups = RawTables.Rows("SupportData").ToDictionary(r => (uint)r.U(1), r => (uint)r.U(12));
            var skillRows = RawTables.Rows("SupportSkillGroupData").ToList();
            List<SupportTeams.BattleSlot> slots = [];
            uint totalLoad = 0;
            foreach (JHIKBHEDKHA sq in fs.Squads)
            {
                if (!supportGroups.TryGetValue(sq.Id, out uint grp) || grp == 0)
                    continue;
                PbMsg? skillRow = skillRows.FirstOrDefault(r => r.U(2) == grp && r.U(3) == sq.Level)
                    ?? skillRows.FirstOrDefault(r => r.U(2) == grp && r.U(3) == 1);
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
            // and DPBJIFDKDJL (field 18, area buffs from GuildwarAreaData col 7 + force array intensity eff 41).
            info.JJHLEBLEEJF.AddRange(fs.Squads);
            if (Area(s.Area) is { } areaRow)
            {
                var buffRows = RawTables.Rows("GuildwarBuffData").ToDictionary(r => r.U(1), r => r);
                foreach (ulong buffId in areaRow.Nums(7))
                {
                    if (!buffRows.TryGetValue(buffId, out PbMsg? buffRow))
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
            foreach (Reinforce e in s.Reinforcements.Where(e => e.Left > 0))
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
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.FastCombat: replies = Fight(s, op.FastCombat.BHMNCEGODIO, op.FastCombat.HDLCONKPONP); break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.AbandonCombat: replies = Abandon(s, op.AbandonCombat.BHMNCEGODIO); break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.PredictEnemyNextPosition: replies = Predict(s, op.PredictEnemyNextPosition.HDLCONKPONP); break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.EndPlayerTurn: replies = EndTurn(s); break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.Collect: replies = Collect(s, op.Collect.BHMNCEGODIO); break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.ManualSupply: replies = Supply(s, op.ManualSupply.BHMNCEGODIO); break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.SelectEventOption: replies = [new SC_GuildWarExploreOpV2()]; break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.TakeBack: replies = TakeBack(uid, ref s); break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.TakeBackPreview: replies = TakeBackPreview(uid, s); break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.TakeBackList: replies = TakeBackList(s); break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.TeleportGunGroup: replies = Teleport(s, op.TeleportGunGroup.BHMNCEGODIO, op.TeleportGunGroup.INIDIJNIJEJ); break;
                default: replies = [Fail(season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ArgsError)]; break;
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
            if (!s.Nodes.TryGetValue(req.JBEONCNOEEA, out Node? at) || at.Type is not (30 or 31 or 32))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeTypeNotMatch)];
            if (EnemyAt(s, at.Id) is not null)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeOccupiedByEnemy)];
            if (s.Squads.Values.Any(q => q.Node == at.Id && q.Active))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeNotOccupied)];
            // GuildwarAreaData col 13 is the max squad limit (6 on standard areas, 7 on 30008), matching GuildwarValueData col 60 (6).
            // Col 11 is an area rating (3 on area 30006, 2 on 30008) — reading col 11 caused the 4th squad spawn on 30006 to fail with MaxGunGroup and freeze the UI.
            uint maxSquads = Area(s.Area)?.U(13) is var m and > 0 ? (uint)m : ValueOf(60, 6);
            if (s.Squads.Count >= maxSquads)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.MaxGunGroup)];

            Squad q = new()
            {
                Id = (uint)s.Squads.Count + 1, Guns = [.. req.Guns], Sequence = req.ActionSequence.Count > 0 ? [.. req.ActionSequence] : [.. req.Guns],
                Power = (uint)req.Guns.Sum(g => (long)DollPower(uid, g)), Supply = MaxSupply, MaxSupply = MaxSupply, Node = at.Id,
                Preset = req.PresetId, Formation = req.KEHLPDCAKCC,
            };
            s.Squads[q.Id] = q;
            s.ActionPoints -= SpawnCost;
            Reveal(s, at.Id);
            return [Up(SquadUp(q, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeSpawn, true), ActionPointUp(s))];
        }

        private static void Reveal(State s, uint node)
        {
            if (!s.Nodes.TryGetValue(node, out Node? n))
                return;
            n.Seen = true;
            foreach (uint l in n.Links)
                if (s.Nodes.TryGetValue(l, out Node? near))
                    near.Seen = true;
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
                if (!s.Nodes.ContainsKey(step))
                    return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeNotExist)];
                if (!Linked(s, at, step))
                    return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ArgsError)];
                if (s.Squads.Values.Any(o => o.Id != q.Id && o.Node == step && o.Active))
                    return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeInterimUsed)];
                if (step != path[^1] && EnemyAt(s, step) is not null)
                    return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeOccupiedByEnemy)];
                at = step;
            }

            s.ActionPoints -= (uint)path.Count;
            q.From = q.Node;
            q.Node = at;
            foreach (uint step in path)
                Reveal(s, step);
            List<HBDFMLJCDCE> ups = [ActionPointUp(s)];
            Enemy? enemy = EnemyAt(s, at);
            q.Target = enemy?.Id ?? 0;
            ups.Add(SquadUp(q, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeMove));
            q.From = 0;
            q.Target = 0;
            if (enemy is not null)
            {
                s.PendingSquad = q.Id;
                s.PendingEnemy = enemy.Id;
                ups.Add(new HBDFMLJCDCE { EnemyCombat = new HBDFMLJCDCE.Types.EFBDCOEPBBO { HDLCONKPONP = enemy.Id, BHMNCEGODIO = q.Id } });
            }
            else if (s.Nodes.TryGetValue(at, out Node? landed))
            {
                landed.Captured = true;
            }
            return [Up([.. ups])];
        }

        private static bool Linked(State s, uint a, uint b) =>
            s.Nodes.TryGetValue(a, out Node? na) && na.Links.Contains(b) || s.Nodes.TryGetValue(b, out Node? nb) && nb.Links.Contains(a);

        private static Enemy? EnemyAt(State s, uint node) => s.Enemies.Values.FirstOrDefault(e => e.Alive && e.Node == node);

        private List<SC_GuildWarExploreOpV2> Fight(State s, uint squad, uint enemyId)
        {
            if (!s.Squads.TryGetValue(squad, out Squad? q))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotExist)];
            if (!s.Enemies.TryGetValue(enemyId, out Enemy? e) || !e.Alive)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.EnemyNotExist)];
            if ((s.PendingEnemy != enemyId || s.PendingSquad != squad) && (!q.Active || q.Node != e.Node))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.EnemyNotActive)];
            if (e.Hp > 0 && MonsterStage(e.Monster) != 0)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.EnemyTypeNotMatch)];   // elites are fought in their stage
            return [Up([.. Resolve(s, q, e, null)])];
        }

        /// <summary>A fight between a squad and an enemy: the supply it costs, the points and the updates (combat result, squad, enemy).</summary>
        private List<HBDFMLJCDCE> Resolve(State s, Squad q, Enemy e, bool? manualWin)
        {
            (bool won, uint cost) = FightOutcome(q.Power, MonsterPower(e.Monster));
            if (manualWin is { } manual)
            {
                won = manual;
                cost = manual ? Math.Min(cost, q.Supply) : q.Supply;
            }
            if (cost >= q.Supply)
            {
                cost = q.Supply;
                if (manualWin is null && won && q.Supply < FightOutcome(q.Power, MonsterPower(e.Monster)).Cost)
                    won = false;
            }
            q.Supply -= cost;
            if (q.Supply == 0)
                q.Active = false;
            s.PendingEnemy = 0;
            s.PendingSquad = 0;

            HBDFMLJCDCE.Types.PPEILFLDGDH result = new() { KABHFLIFDPF = won, EBJCNLFDOLL = cost, HDLCONKPONP = e.Id, BHMNCEGODIO = q.Id };
            if (won)
            {
                uint score = MonsterScore(e.Monster);
                result.GMGCLEOFOPJ = score;
                result.JDCHMEBPIHB = GEDKAMOIMKP.InvestigationTypeCombat;
                s.Points[1] = s.Points.GetValueOrDefault(1u) + score;
                e.Alive = false;
                if (s.Nodes.TryGetValue(e.Node, out Node? n))
                    n.Captured = true;
            }
            return
            [
                new HBDFMLJCDCE { CombatResult = result },
                SquadUp(q, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeCombat),
                EnemyUp(e, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeCombat),
            ];
        }

        public List<SC_GuildWarExploreOpV2> ManualResult(uint uid, uint season, uint group, uint enemy, bool won)
        {
            State? s = Load(uid, season);
            if (s is null || !s.Squads.TryGetValue(group, out Squad? q) || !s.Enemies.TryGetValue(enemy, out Enemy? e) || !e.Alive)
                return [];
            SC_GuildWarExploreOpV2 reply = Up([.. Resolve(s, q, e, won)]);
            reply.EPCCANNLACO = season;
            Save(uid, s);
            return [reply];
        }

        private List<SC_GuildWarExploreOpV2> Abandon(State s, uint squad)
        {
            if (s.PendingSquad != squad || !s.Squads.TryGetValue(squad, out Squad? q))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotExist)];
            // the squad steps back to where it came from
            Enemy? e = s.Enemies.GetValueOrDefault(s.PendingEnemy);
            s.PendingEnemy = 0;
            s.PendingSquad = 0;
            uint back = s.Nodes.TryGetValue(q.Node, out Node? n) ? n.Links.FirstOrDefault(l => EnemyAt(s, l) is null && !s.Squads.Values.Any(o => o.Node == l && o.Active)) : 0;
            if (back != 0)
                q.Node = back;
            List<HBDFMLJCDCE> ups = [SquadUp(q, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeMove)];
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
                    if (seen.Add(l) && (EnemyAt(s, l) is null || targets.Contains(l)))
                    {
                        prev[l] = at;
                        queue.Enqueue(l);
                    }
            }
            return [e.Node];
        }

        private static IEnumerable<uint> Neighbours(State s, uint node) =>
            (s.Nodes.TryGetValue(node, out Node? n) ? n.Links : []).Concat(s.Nodes.Values.Where(o => o.Links.Contains(node)).Select(o => o.Id)).Distinct();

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
        /// The end of the player turn, in the official order of the capture: the squads' nodes lit and the suppression raised (432), the enemy phase
        /// (upTurn phase 2), the nodes back under the fog and the suppression back (371), each enemy's move (with its attack and the fight), the
        /// reinforcement countdowns, the new player turn (squads that were stopped resume, action points, upTurn phase 1), the reinforcements that
        /// arrive with the new state of the events (update 20), and the countdowns again.
        /// </summary>
        private List<SC_GuildWarExploreOpV2> EndTurn(State s)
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
            List<uint> held = s.Squads.Values.Where(q => q.Active).Select(q => q.Node).Distinct().ToList();
            HBDFMLJCDCE Nodes(bool lit)
            {
                HBDFMLJCDCE.Types.AFCNOCDPEIG up = new();
                foreach (uint id in held)
                    if (s.Nodes.TryGetValue(id, out Node? n))
                    {
                        // Preserve IMOMAEAOOKF (CommandRoom) on resource nodes (type == 20), matching Capture #8 [0478]/[0483];
                        // omitting IMOMAEAOOKF caused client NullReferenceException in EGJBPMAPION.BIDMDENILAA on EndPlayerTurn.
                        EIIJPGFCLHL.Types.NGFAFBANEIN msg = NodeMsg(n);
                        msg.ONADFDGBLDC = lit;
                        msg.EIGDHDJCIPB = !lit;
                        msg.FAPHOCGCJDP = true;
                        up.LGNOAHMHJHH.Add(msg);
                    }
                return new HBDFMLJCDCE { UpMapNode = up };
            }
            replies.Add(Up(Nodes(true), new HBDFMLJCDCE { UpSuppression = new HBDFMLJCDCE.Types.BDHFDNFBJIO { MLGFMIEMOID = s.Suppression + 61 } }));
            replies.Add(Up(new HBDFMLJCDCE { UpTurn = new HBDFMLJCDCE.Types.KLEFJOMBKHC { KKPHFEFDKLF = s.Turn, Phase = 2 } }));
            replies.Add(Up(Nodes(false), new HBDFMLJCDCE { UpSuppression = new HBDFMLJCDCE.Types.BDHFDNFBJIO { MLGFMIEMOID = s.Suppression } }));

            foreach (Enemy e in s.Enemies.Values.Where(e => e.Alive).OrderBy(e => e.Id).ToList())
            {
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
                    replies.Add(Up(EnemyUp(e, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeMove, [from, to])));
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
                replies.Add(Up([.. Resolve(s, victim, e, null)]));
            }
            replies.Add(Up(ReinforceUp(s)));

            // the new player turn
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
            foreach (Reinforce r in s.Reinforcements.Where(r => r.Left > 0))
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
            s.TurnSnapshot = Snapshot(s);
            return replies;
        }

        /// <summary>Update 20 of the capture: the state of the reinforcement events (countdown, spawns left), with their ids at the start.</summary>
        private static HBDFMLJCDCE EventsUp(State s, bool withIds)
        {
            HBDFMLJCDCE.Types.ReinforceEventUpdate up = new();
            foreach (Reinforce r in s.Reinforcements.Where(r => r.Left > 0))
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
        private List<SC_GuildWarExploreOpV2> Collect(State s, uint squad)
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
            PbMsg? point = RawTables.Rows("GuildwarPointTypeData").FirstOrDefault(r => r.U(1) == n.Resource);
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
            var resScores = RawTables.Rows("GuildwarResourceData").ToDictionary(r => (uint)r.U(1), r => (uint)r.U(8));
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
            foreach ((uint id, uint count) in got)
                s.Rewards[id] = s.Rewards.GetValueOrDefault(id) + count;
            s.Points[(uint)kind] = s.Points.GetValueOrDefault((uint)kind) + score;
            n.Collected = true;
            n.CollectedCount = draws;
            n.CollectedScore = score;
            n.CollectedRewards = new Dictionary<uint, uint>(got);
            n.CollectedItems = rolledItems;
            n.Captured = true;
            q.Acted = true;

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

        private List<SC_GuildWarExploreOpV2> Teleport(State s, uint squad, uint to)
        {
            if (!s.Squads.TryGetValue(squad, out Squad? q))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotExist)];
            if (!s.Nodes.TryGetValue(to, out Node? n) || (!n.Captured && n.Type is not (30 or 31 or 32 or 50)))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeNotOccupied)];
            if (EnemyAt(s, to) is not null || s.Squads.Values.Any(o => o.Id != q.Id && o.Node == to))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeInterimUsed)];
            if (s.ActionPoints < 1)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ActionPointsNotEnough)];
            s.ActionPoints--;
            q.Node = to;
            Reveal(s, to);
            return [Up(ActionPointUp(s), SquadUp(q, HBDFMLJCDCE.Types.PNCJGPHMMCO.UpTypeTeleport))];
        }

        // ---------- take back: the board at the start of the current player turn ----------

        private static string Snapshot(State s)
        {
            string? keep = s.TurnSnapshot;
            s.TurnSnapshot = null;
            string json = System.Text.Json.JsonSerializer.Serialize(s);
            s.TurnSnapshot = keep;
            return json;
        }

        private List<SC_GuildWarExploreOpV2> TakeBack(uint uid, ref State s)
        {
            if (s.TakeBacks >= MaxTakeBacks)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.TakeBackTimesExhausted)];
            if (s.TurnSnapshot is null || System.Text.Json.JsonSerializer.Deserialize<State>(s.TurnSnapshot) is not { } back)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.TakeBackSnapshotNotFound)];
            back.TakeBacks = s.TakeBacks + 1;
            back.TurnSnapshot = s.TurnSnapshot;
            s = back;
            HBDFMLJCDCE.Types.EGKNLFMHDLD info = new() { EEGKNBDKDDD = Board(uid, s), GGEAMLKHGLK = CAGAIENHODO.TakeBackTypeTurn, CPLCKJBGOAP = s.Turn };
            return [Up(new HBDFMLJCDCE { TakeBackInfo = info })];
        }

        private List<SC_GuildWarExploreOpV2> TakeBackPreview(uint uid, State s)
        {
            if (s.TurnSnapshot is null || System.Text.Json.JsonSerializer.Deserialize<State>(s.TurnSnapshot) is not { } back)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.TakeBackSnapshotNotFound)];
            HBDFMLJCDCE.Types.CIFLHCDMCKB preview = new() { EEGKNBDKDDD = Board(uid, back).ToByteString(), GGEAMLKHGLK = CAGAIENHODO.TakeBackTypeTurn, CPLCKJBGOAP = back.Turn };
            return [Up(new HBDFMLJCDCE { TakeBackPreview = preview })];
        }

        private List<SC_GuildWarExploreOpV2> TakeBackList(State s)
        {
            HBDFMLJCDCE.Types.DMGKNKDNKGG list = new();
            if (s.TurnSnapshot is not null && s.TakeBacks < MaxTakeBacks)
                list.FIHNLBJDFJK.Add(s.Turn);
            return [Up(new HBDFMLJCDCE { TakeBackList = list })];
        }

        // ---------- settle and records ----------

        public SC_GuildWarExploreSettleV2 Settle(uint uid, uint season, bool giveUp)
        {
            SC_GuildWarExploreSettleV2 reply = new() { EPCCANNLACO = season };
            State? s = Load(uid, season);
            if (s is null)
                return reply;
            foreach ((uint k, uint v) in s.Points)
                reply.OONJAFKILOI[k] = v;
            foreach ((uint k, uint v) in s.Rewards)
                reply.Rewards[k] = v;
            uint total = (uint)s.Points.Values.Sum(v => (long)v);
            if (!giveUp && total > 0)
            {
                // Capture #8 [0516]: field 4 (ALKOJNOAGDG) carries the area completion guild-currency reward (e.g. 800001: 200 from GuildwarAreaData col 25)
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
            else if (total > 0)
            {
                reply.PCNMEIHMFBD = total;
                reply.FDAMLIGCIKC = s.Turn;
            }

            List<Record> history = accountState.Get<List<Record>>(uid, HistoryKey) ?? [];
            history.Add(new Record { Id = s.Id, Season = s.Season, Start = s.StartTime, Area = s.Area, Time = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Turns = s.Turn, Points = new(s.Points), Rewards = new(s.Rewards) });
            accountState.Set(uid, HistoryKey, history.TakeLast(50).ToList());
            Save(uid, null);
            Log.Information("Guild war explore: account {Uid} settled area {Area} after {Turns} turns, {Points} points (giveUp={GiveUp}).", uid, s.Area, s.Turn, total, giveUp);
            return reply;
        }

        public SC_GetGuildWarExploreRecordV2 Records(uint uid, uint season, bool last, uint area)
        {
            SC_GetGuildWarExploreRecordV2 reply = new() { EPCCANNLACO = season, ELEJLKDILCB = last, AreaId = area };
            return reply;
        }
    }
}
