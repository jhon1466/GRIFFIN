using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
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
        /// <summary>The squad waiting to fight the elite whose stage is <paramref name="stage"/> (its dolls and their order), or null.</summary>
        (List<uint> Guns, List<uint> Sequence)? SquadForStage(uint uid, uint stage);
    }

    public sealed class GuildWarExploreService(ITableService tables, IAccountStateService accountState, IRewardService rewards) : IGuildWarExploreService
    {
        private const string Key = "guildwar.explore.v2";
        private const string HistoryKey = "guildwar.explore.v2.history";

        public sealed class Node
        {
            public uint Id { get; set; }
            public uint Type { get; set; }
            public List<uint> Links { get; set; } = [];
            public uint Resource { get; set; }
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

        private static PbMsg? Area(uint area) => RawTables.Rows("GuildwarAreaData").FirstOrDefault(r => r.U(1) == area);
        private static PbMsg? Monster(uint id) => RawTables.Rows("GuildwarMonsterData").FirstOrDefault(r => r.U(1) == id);
        private static uint MonsterPower(uint id) => Monster(id) is { } m ? (uint)m.U(6) : 50000;
        private static uint MonsterScore(uint id) => Monster(id) is { } m ? (uint)m.U(7) : 0;
        private static uint MonsterMove(uint id) => Monster(id) is { } m && m.U(8) > 0 ? (uint)m.U(8) : 1;
        private static uint MonsterStage(uint id) => Monster(id) is { } m ? (uint)m.U(9) : 0;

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
            return 115u * 60u;
        }

        // ---------- state ----------

        private State? Load(uint uid, uint season) => accountState.Get<State>(uid, Key) is { } s && s.Season == season ? s : null;
        private void Save(uint uid, State? s) => accountState.Set(uid, Key, s);

        public uint TotalPoints(uint uid, uint season) =>
            (uint)(accountState.Get<List<Record>>(uid, HistoryKey) ?? []).Sum(r => r.Points.Values.Sum(v => (long)v));

        public (List<uint> Guns, List<uint> Sequence)? SquadForStage(uint uid, uint stage)
        {
            if (accountState.Get<State>(uid, Key) is not { Finished: false } s || s.PendingEnemy == 0
                || !s.Enemies.TryGetValue(s.PendingEnemy, out Enemy? e) || MonsterStage(e.Monster) != stage || !s.Squads.TryGetValue(s.PendingSquad, out Squad? q))
                return null;
            return (q.Guns, q.Sequence);
        }

        public IReadOnlyList<Record> History(uint uid) => accountState.Get<List<Record>>(uid, HistoryKey) ?? [];

        public uint AreaPoints(uint uid, uint area) =>
            (uint)(accountState.Get<List<Record>>(uid, HistoryKey) ?? []).Where(r => r.Area == area).Sum(r => r.Points.Values.Sum(v => (long)v));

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
            SC_GuildWarExploreStartV2 reply = new() { EPCCANNLACO = season, KCFKDMINJKI = Board(s!), CILFANIMAPD = true };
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
                m.IMOMAEAOOKF = new EIIJPGFCLHL.Types.CommandRoom { Id = n.Resource };
            return m;
        }

        private static Monster SquadMsg(Squad q, bool full)
        {
            Monster m = new()
            {
                Id = q.Id, GEKANOCHHJA = q.Power, BLBKBPOEFPI = q.Supply, BPANBCLENKP = q.MaxSupply, LDLCBHAEFHO = q.Node, AMAEPCECDLP = q.Active,
                GLGACJNLLJL = q.From, FNEINCLCKNI = q.Target,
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

        private BGPDHBGLJCG Board(State s)
        {
            KMHDELMMPNA info = new()
            {
                Id = s.Id, AreaId = s.Area, MJOHEBHBNMF = s.Map, KKPHFEFDKLF = s.Turn, LDPMMACLNJL = s.MaxTurns, StartTime = s.StartTime,
                MLGFMIEMOID = s.Suppression, FIFLONOADAI = s.PlayerTurn, JONLCAGBGJE = s.Finished,
            };
            for (uint t = 1; t <= 4; t++)
            {
                info.GMHDAOMIDGC[t] = 10000;
                info.ELDHKKGKFMN[t] = 0;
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
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.TakeBack: replies = TakeBack(ref s); break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.TakeBackPreview: replies = TakeBackPreview(s); break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.TakeBackList: replies = TakeBackList(s); break;
                case COCFIHHCPFM.APAEOEIBGGEOneofCase.TeleportGunGroup: replies = Teleport(s, op.TeleportGunGroup.BHMNCEGODIO, op.TeleportGunGroup.INIDIJNIJEJ); break;
                default: replies = [Fail(season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ArgsError)]; break;
            }
            foreach (SC_GuildWarExploreOpV2 r in replies)
                r.EPCCANNLACO = season;
            Save(uid, s);
            return replies;
        }

        private List<SC_GuildWarExploreOpV2> Spawn(uint uid, State s, COCFIHHCPFM.Types.MPLOAOCINJM req)
        {
            if (!s.PlayerTurn)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NotPlayerTurn)];
            if (s.ActionPoints < SpawnCost)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.ActionPointsNotEnough)];
            if (req.Guns.Count == 0 || req.Guns.Count > 5)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.MaxCharacters)];
            if (req.Guns.Any(g => s.Squads.Values.Any(q => q.Guns.Contains(g))))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.CharacterUsed)];
            if (!s.Nodes.TryGetValue(req.JBEONCNOEEA, out Node? at) || at.Type != 30)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeTypeNotMatch)];
            if (s.Squads.Values.Any(q => q.Node == at.Id && q.Active))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeNotOccupied)];
            uint maxSquads = Area(s.Area)?.U(11) is var m and > 0 ? (uint)m : 6;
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
            if (s.PendingEnemy != 0)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.PendingCombat)];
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
            if (s.PendingEnemy != enemyId || s.PendingSquad != squad)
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
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.PendingCombat)];

            List<SC_GuildWarExploreOpV2> replies = [];
            s.PlayerTurn = false;
            List<uint> held = s.Squads.Values.Where(q => q.Active).Select(q => q.Node).Distinct().ToList();
            HBDFMLJCDCE Nodes(bool lit)
            {
                HBDFMLJCDCE.Types.AFCNOCDPEIG up = new();
                foreach (uint id in held)
                    if (s.Nodes.TryGetValue(id, out Node? n))
                        up.LGNOAHMHJHH.Add(new EIIJPGFCLHL.Types.NGFAFBANEIN { Id = n.Id, Type = n.Type, ONADFDGBLDC = lit, EIGDHDJCIPB = !lit, FAPHOCGCJDP = true });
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
            foreach (Squad q in s.Squads.Values.Where(q => q.Supply > 0 && !q.Active))
            {
                q.Active = true;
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

        /// <summary>A squad on a resource point (node type 20) gathers it: <c>GuildwarPointTypeData</c> 10 = {resource: weight}, 14 = 1 collect / 2 exploration / 3 survey.</summary>
        private List<SC_GuildWarExploreOpV2> Collect(State s, uint squad)
        {
            if (!s.Squads.TryGetValue(squad, out Squad? q))
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.GunGroupNotExist)];
            if (!s.Nodes.TryGetValue(q.Node, out Node? n) || n.Type != 20 || n.Resource == 0)
                return [Fail(s.Season, n is { Type: 20 } ? HBDFMLJCDCE.Types.LJPDGAGOLOB.IsFullyCollected : HBDFMLJCDCE.Types.LJPDGAGOLOB.NodeTypeNotMatch)];
            PbMsg? point = RawTables.Rows("GuildwarPointTypeData").FirstOrDefault(r => r.U(1) == n.Resource);
            GEDKAMOIMKP kind = point?.U(14) switch
            {
                2 => GEDKAMOIMKP.InvestigationTypeExploration,
                3 => GEDKAMOIMKP.InvestigationTypeMapping,
                _ => GEDKAMOIMKP.InvestigationTypeCollect,
            };
            Dictionary<uint, uint> got = [];
            uint score = 0;
            List<(uint Id, uint Weight)> pool = point?.Msgs(10).Select(m => ((uint)m.U(1), (uint)m.U(2))).ToList() ?? [];
            if (pool.Count > 0)
            {
                long roll = Random.Shared.NextInt64(Math.Max(1, pool.Sum(p => (long)p.Weight)));
                foreach ((uint id, uint weight) in pool)
                {
                    if ((roll -= weight) < 0)
                    {
                        got[id] = 1;
                        score += RawTables.Rows("GuildwarResourceData").FirstOrDefault(r => r.U(1) == id) is { } res ? (uint)res.U(8) : 0;
                        break;
                    }
                }
            }
            foreach (PbMsg m in point?.Msgs(11) ?? [])
                got[(uint)m.U(1)] = got.GetValueOrDefault((uint)m.U(1)) + (uint)m.U(2);
            foreach ((uint id, uint count) in got)
                s.Rewards[id] = s.Rewards.GetValueOrDefault(id) + count;
            s.Points[(uint)kind] = s.Points.GetValueOrDefault((uint)kind) + score;
            n.Resource = 0;
            n.Type = 10;
            n.Captured = true;

            HBDFMLJCDCE.Types.HCIEOIKCKLA settle = new() { GMGCLEOFOPJ = score, JDCHMEBPIHB = kind, JBEONCNOEEA = n.Id, HHMMGKMCOPD = 1 };
            foreach ((uint id, uint count) in got)
                settle.Rewards[id] = count;
            return [Up(new HBDFMLJCDCE { CollectSettle = settle }, new HBDFMLJCDCE { UpMapNode = new HBDFMLJCDCE.Types.AFCNOCDPEIG { LGNOAHMHJHH = { NodeMsg(n) } } })];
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
            if (!s.Nodes.TryGetValue(to, out Node? n) || !n.Captured && n.Type != 30)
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

        private List<SC_GuildWarExploreOpV2> TakeBack(ref State s)
        {
            if (s.TakeBacks >= MaxTakeBacks)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.TakeBackTimesExhausted)];
            if (s.TurnSnapshot is null || System.Text.Json.JsonSerializer.Deserialize<State>(s.TurnSnapshot) is not { } back)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.TakeBackSnapshotNotFound)];
            back.TakeBacks = s.TakeBacks + 1;
            back.TurnSnapshot = s.TurnSnapshot;
            s = back;
            HBDFMLJCDCE.Types.EGKNLFMHDLD info = new() { EEGKNBDKDDD = Board(s), GGEAMLKHGLK = CAGAIENHODO.TakeBackTypeTurn, CPLCKJBGOAP = s.Turn };
            return [Up(new HBDFMLJCDCE { TakeBackInfo = info })];
        }

        private List<SC_GuildWarExploreOpV2> TakeBackPreview(State s)
        {
            if (s.TurnSnapshot is null || System.Text.Json.JsonSerializer.Deserialize<State>(s.TurnSnapshot) is not { } back)
                return [Fail(s.Season, HBDFMLJCDCE.Types.LJPDGAGOLOB.TakeBackSnapshotNotFound)];
            HBDFMLJCDCE.Types.CIFLHCDMCKB preview = new() { EEGKNBDKDDD = Board(back).ToByteString(), GGEAMLKHGLK = CAGAIENHODO.TakeBackTypeTurn, CPLCKJBGOAP = back.Turn };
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
            reply.PCNMEIHMFBD = total;
            reply.FDAMLIGCIKC = s.Turn;

            List<Record> history = accountState.Get<List<Record>>(uid, HistoryKey) ?? [];
            history.Add(new Record { Id = s.Id, Season = s.Season, Start = s.StartTime, Area = s.Area, Time = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Turns = s.Turn, Points = new(s.Points), Rewards = new(s.Rewards) });
            accountState.Set(uid, HistoryKey, history.TakeLast(20).ToList());
            Save(uid, null);
            Log.Information("Guild war explore: account {Uid} settled area {Area} after {Turns} turns, {Points} points.", uid, s.Area, s.Turn, total);
            return reply;
        }

        public SC_GetGuildWarExploreRecordV2 Records(uint uid, uint season, bool last, uint area)
        {
            SC_GetGuildWarExploreRecordV2 reply = new() { EPCCANNLACO = season, ELEJLKDILCB = last, AreaId = area };
            return reply;
        }
    }
}
