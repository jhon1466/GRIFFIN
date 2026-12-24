using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Packets;
using Griffin.Common.Proto;
using Griffin.GameServer.Services.Darkov;
using Serilog;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// 燃力运动 (lobby game type 2, client 4.0.5171), from the official capture of 2026-12-19 (R-100). The lobby game messages carry it in field 3
    /// (the protos of the server only knew the 擂台 field 2). Start, finish and client data are echoed like the official server; the info is
    /// <c>{1: [{1: activity, 2: {3: map broadcast -> {1: score}, 4: client values, 5: map helena -> {1: map slot -> {1: training level, 2: result},
    /// 2: map challenge won -> {}}, 6: map challenge -> {1: best score}, 7: map sport -> helena, 8/9/10: helenas/challenges/broadcasts seen}}]}</c>
    /// (field meanings read from the client code, R-125: a challenge only counts as completed, and unlocks the next, when it is in the map 5.2).
    /// The header of start and finish is <c>{1: activity, 2: level, 3: game type, 4: {1: helena, 2: slot} (training), 5: {1: helena} (challenge)}</c>;
    /// the finish adds the result in 5 (broadcast), 6 (challenge) or 7 (training). Lobby game results: 1 win, 2 lose; training: 0 lose, 1 win, 2 great.
    /// The tasks are FitnessgameTaskData (1 id, 2 activity, 5 reward {1 item, 2 count}, 6 condition class, 7 amount), common quest type
    /// FitnessGame 82 and player counter system 99 like the official server. Class 4803: different broadcasts seen; 4804: attempt (even rows) or win
    /// (odd rows) of each challenge of the activity in table order (the official counter args are [4804, challenge]); 4805: training of each helena
    /// in table order; 4806: items triggered in broadcasts; 4807: challenges of one sport won by the same helena (sports 1..3 in row order).
    /// ASSUMPTION: a training also puts the helena on that sport (field 7); the capture only shows it for a challenge.
    /// </summary>
    public interface IFitnessGameService : IGameService
    {
        byte[] Info(uint uid);

        /// <summary>After a finish: the counter updates and the helena update to send.</summary>
        List<IMessage> OnFinish(uint uid, byte[] finish, List<(ushort, byte[])> raw);

        void OnStart(uint uid, byte[] start);

        void OnClientData(uint uid, byte[] payload);

        /// <summary>Clears training slots of a helena; returns the helena update that answers the request.</summary>
        byte[] ResetTraining(uint uid, byte[] payload);

        CommonQuestCounters Counters(uint uid);

        IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint uid);

        List<uint> Claim(uint uid, IEnumerable<uint> ids, List<IMessage> messages);
    }

    public sealed class FitnessGameService(IAccountStateService accountState, IRewardService rewards) : IFitnessGameService
    {
        public const uint CounterSystem = 99;
        public const ushort HalenaUpdate = 29711;
        private const string Key = "lobby.fitness.v1";

        private const uint GameNormal = 0, GameBroadcast = 1, GameTraining = 2, GameChallenge = 3;

        public sealed class TrainingSlot
        {
            public uint Level { get; set; }
            public uint Result { get; set; }
        }

        public sealed class HelenaState
        {
            public Dictionary<uint, TrainingSlot> Training { get; set; } = [];
            public HashSet<uint> Won { get; set; } = [];
            /// <summary>Trained at least once; a reset does not undo the task.</summary>
            public bool Trained { get; set; }
        }

        public sealed class ActivityState
        {
            public List<uint> ClientValues { get; set; } = [];
            public List<uint> SeenHelenas { get; set; } = [];
            public List<uint> Seen { get; set; } = [];
            public List<uint> SeenBroadcasts { get; set; } = [];
            public Dictionary<uint, HelenaState> Helenas { get; set; } = [];
            public Dictionary<uint, uint> Best { get; set; } = [];
            public Dictionary<uint, uint> Broadcasts { get; set; } = [];
            public Dictionary<uint, uint> Sports { get; set; } = [];
            public uint ItemsTriggered { get; set; }
        }

        public sealed class State
        {
            public Dictionary<uint, ActivityState> Activities { get; set; } = [];
            public Dictionary<uint, uint> Tries { get; set; } = [];
            public Dictionary<uint, uint> Wins { get; set; } = [];
            public HashSet<uint> Claimed { get; set; } = [];
        }

        private record Task(uint Id, uint Activity, uint Class, uint Need, IReadOnlyList<(uint Item, uint Count)> Reward);

        private static IEnumerable<Task> Tasks() => RawTables.Rows("FitnessgameTaskData").Where(r => r.U(1) != 0).Select(r =>
            new Task((uint)r.U(1), (uint)r.U(2), (uint)r.U(6), (uint)Math.Max(1, r.U(7)),
                r.Msgs(5).Select(m => ((uint)m.U(1), (uint)m.U(2))).Where(p => p.Item1 != 0).ToList()));

        private static List<PbMsg> Challenges(uint activity) =>
            RawTables.Rows("FitnessgameChallengeData").Where(r => r.U(2) == activity).OrderBy(r => r.U(1)).ToList();

        private static IEnumerable<uint> OpenActivities() =>
            RawTables.Rows("FitnessgameChallengeData").Select(r => (uint)r.U(2)).Where(a => a != 0).Distinct().OrderBy(a => a);

        private static List<uint> HelenaIds(uint activity) =>
            RawTables.Rows("FitnessHelenaData").Where(r => r.U(2) == activity).Select(r => (uint)r.U(1)).OrderBy(id => id).ToList();

        private static uint SportOf(string table, uint level) => (uint)(RawTables.Rows(table).FirstOrDefault(r => r.U(1) == level)?.U(6) ?? 0);

        /// <summary>The state; challenges won before R-125 were stored without their helena and are given to the first one, the client's default.</summary>
        private State Load(uint uid)
        {
            State state = accountState.Get<State>(uid, Key) ?? new State();
            foreach (uint activity in OpenActivities())
            {
                List<uint> lost = Challenges(activity).Select(c => (uint)c.U(1)).Where(c => state.Wins.GetValueOrDefault(c) > 0
                    && state.Activities.GetValueOrDefault(activity)?.Helenas.Values.Any(h => h.Won.Contains(c)) != true).ToList();
                if (lost.Count > 0 && HelenaIds(activity) is [uint first, ..])
                    HelenaOf(For(state, activity), first).Won.UnionWith(lost);
            }
            return state;
        }

        private void Save(uint uid, State state) => accountState.Set(uid, Key, state);

        public byte[] Info(uint uid)
        {
            State state = Load(uid);
            PbW root = new();
            foreach (uint activity in OpenActivities())
            {
                ActivityState a = state.Activities.GetValueOrDefault(activity) ?? new ActivityState();
                PbW body = new();
                foreach ((uint broadcast, uint score) in a.Broadcasts.OrderBy(p => p.Key))
                    body.M(3, new PbW().V(1, broadcast).M(2, new PbW().V(1, score)));
                if (a.ClientValues.Count > 0)
                    body.Packed(4, a.ClientValues.Select(v => (ulong)v));
                foreach ((uint helena, HelenaState h) in a.Helenas.OrderBy(p => p.Key))
                    body.M(5, new PbW().V(1, helena).M(2, HelenaBody(h)));
                foreach ((uint challenge, uint best) in a.Best.OrderBy(p => p.Key))
                    body.M(6, new PbW().V(1, challenge).M(2, new PbW().V(1, best)));
                foreach ((uint sport, uint helena) in a.Sports.OrderBy(p => p.Key))
                    body.M(7, new PbW().V(1, sport).V(2, helena));
                foreach ((int field, List<uint> seen) in new[] { (8, a.SeenHelenas), (9, a.Seen), (10, a.SeenBroadcasts) })
                    if (seen.Count > 0)
                        body.Packed(field, seen.Select(v => (ulong)v));
                root.M(1, new PbW().V(1, activity).M(2, body));
            }
            return root.ToArray();
        }

        private static PbW HelenaBody(HelenaState h)
        {
            PbW body = new();
            foreach ((uint slot, TrainingSlot t) in h.Training.OrderBy(p => p.Key))
                body.M(1, new PbW().V(1, slot).M(2, new PbW().V(1, t.Level).V(2, t.Result)));
            foreach (uint challenge in h.Won.OrderBy(c => c))
                body.M(2, new PbW().V(1, challenge).B(2, []));
            return body;
        }

        private static byte[] Update(uint activity, uint helena, HelenaState h) =>
            new PbW().V(1, activity).V(2, helena).M(3, HelenaBody(h)).ToArray();

        private static HelenaState HelenaOf(ActivityState a, uint helena)
        {
            if (!a.Helenas.TryGetValue(helena, out HelenaState? h))
                a.Helenas[helena] = h = new HelenaState();
            return h;
        }

        private static ActivityState For(State state, uint activity)
        {
            if (!state.Activities.TryGetValue(activity, out ActivityState? a))
                state.Activities[activity] = a = new ActivityState();
            return a;
        }

        public void OnStart(uint uid, byte[] start)
        {
            PbMsg msg = PbMsg.Parse(start);
            lock (AccountLock.For(uid))
            {
                State state = Load(uid);
                ActivityState a = For(state, (uint)msg.U(1));
                // the official info shows {sport 1: helena 1} after starting challenge 20101 (sport 1) with helena 1
                (uint helena, uint sport) = (uint)msg.U(3) switch
                {
                    GameTraining => ((uint)(msg.Msg(4)?.U(1) ?? 0), SportOf("FitnessgameLevelData", (uint)msg.U(2))),
                    GameChallenge => ((uint)(msg.Msg(5)?.U(1) ?? 0), SportOf("FitnessgameChallengeData", (uint)msg.U(2))),
                    _ => (0u, 0u),
                };
                if (helena != 0 && sport != 0)
                    a.Sports[sport] = helena;
                Save(uid, state);
            }
        }

        public void OnClientData(uint uid, byte[] payload)
        {
            PbMsg msg = PbMsg.Parse(payload);
            lock (AccountLock.For(uid))
            {
                State state = Load(uid);
                if (msg.Msg(2) is { } value && value.U(1) != 0)
                {
                    ActivityState a = For(state, (uint)value.U(1));
                    if (!a.ClientValues.Contains((uint)value.U(2)))
                        a.ClientValues.Add((uint)value.U(2));
                }
                if (msg.Msg(3) is { } seen && seen.U(1) != 0)
                {
                    ActivityState a = For(state, (uint)seen.U(1));
                    a.SeenHelenas = a.SeenHelenas.Union(seen.Nums(2).Select(v => (uint)v)).ToList();
                    a.Seen = a.Seen.Union(seen.Nums(3).Select(v => (uint)v)).ToList();
                    a.SeenBroadcasts = a.SeenBroadcasts.Union(seen.Nums(4).Select(v => (uint)v)).ToList();
                }
                Save(uid, state);
            }
        }

        public byte[] ResetTraining(uint uid, byte[] payload)
        {
            PbMsg msg = PbMsg.Parse(payload);
            uint activity = (uint)msg.U(1), helena = (uint)msg.U(2);
            lock (AccountLock.For(uid))
            {
                State state = Load(uid);
                HelenaState h = HelenaOf(For(state, activity), helena);
                foreach (ulong slot in msg.Nums(3))
                    h.Training.Remove((uint)slot);
                Save(uid, state);
                return Update(activity, helena, h);
            }
        }

        public List<IMessage> OnFinish(uint uid, byte[] finish, List<(ushort, byte[])> raw)
        {
            PbMsg msg = PbMsg.Parse(finish);
            PbMsg? start = msg.Msg(1);
            if (start is null)
                return [];
            uint activity = (uint)start.U(1), level = (uint)start.U(2), game = (uint)start.U(3);
            Dictionary<uint, uint> before, after;
            lock (AccountLock.For(uid))
            {
                State state = Load(uid);
                before = Progress(state);
                ActivityState a = For(state, activity);
                PbMsg? result = msg.Msg(game switch { GameNormal => 4, GameBroadcast => 5, GameTraining => 7, _ => 6 });
                uint score = (uint)(result?.U(1) ?? 0), outcome = (uint)(result?.U(2) ?? 0);
                uint helena = 0;
                switch (game)
                {
                    case GameBroadcast:
                        // the client marks a broadcast as completed whatever its result
                        a.Broadcasts[level] = Math.Max(a.Broadcasts.GetValueOrDefault(level), score);
                        // 3: {1: map item -> {1: failed, 2: triggered}}
                        a.ItemsTriggered += (uint)(result?.Msg(3)?.Msgs(1).Sum(e => (long)(e.Msg(2)?.U(2) ?? 0)) ?? 0);
                        break;
                    case GameTraining when start.Msg(4) is { } training && training.U(1) != 0:
                        helena = (uint)training.U(1);
                        HelenaState trained = HelenaOf(a, helena);
                        trained.Training[(uint)training.U(2)] = new TrainingSlot { Level = level, Result = outcome };
                        trained.Trained = true;
                        break;
                    case GameChallenge:
                        helena = (uint)(start.Msg(5)?.U(1) ?? 0);
                        a.Best[level] = Math.Max(a.Best.GetValueOrDefault(level), score);
                        state.Tries[level] = state.Tries.GetValueOrDefault(level) + 1;
                        if (outcome == 1)
                        {
                            state.Wins[level] = state.Wins.GetValueOrDefault(level) + 1;
                            if (helena != 0)
                                HelenaOf(a, helena).Won.Add(level);
                        }
                        break;
                }
                if (helena != 0)
                    raw.Add((HalenaUpdate, Update(activity, helena, HelenaOf(a, helena))));
                Save(uid, state);
                after = Progress(state);
                Log.Information("Fitness game {Level} (type {Game}, helena {Helena}) of account {Uid}: score {Score}, result {Result}.", level, game, helena, uid, score, outcome);
            }

            List<uint> changed = after.Where(p => before.GetValueOrDefault(p.Key) != p.Value).Select(p => p.Key).ToList();
            List<IMessage> messages = [];
            if (changed.Count == 0)
                return messages;
            messages.AddRange(Syncs(changed.Select(id => (id, after[id]))));
            Dictionary<uint, Task> tasks = Tasks().GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
            CommonQuestCounters finished = new() { Type = CommonQuestCounters.Types.Type.FitnessGame };
            foreach (uint id in changed.Where(id => tasks.TryGetValue(id, out Task? t) && after[id] >= t.Need))
                finished.Rewards[id] = false;
            if (finished.Rewards.Count > 0)
                messages.Add(new SC_CommonQuestCountUpdate { Counters = finished });
            return messages;
        }

        private static Dictionary<uint, uint> Progress(State state)
        {
            Dictionary<uint, uint> progress = [];
            foreach (IGrouping<uint, Task> group in Tasks().GroupBy(t => t.Activity))
            {
                List<PbMsg> challenges = Challenges(group.Key);
                ActivityState a = state.Activities.GetValueOrDefault(group.Key) ?? new ActivityState();
                List<uint> helenas = HelenaIds(group.Key);
                List<Task> trainings = group.Where(t => t.Class == 4805).OrderBy(t => t.Id).ToList();
                List<Task> attempts = group.Where(t => t.Class == 4804).OrderBy(t => t.Id).ToList();
                List<Task> sports = group.Where(t => t.Class == 4807).OrderBy(t => t.Id).ToList();
                foreach (Task task in group)
                {
                    uint value;
                    if (task.Class == 4804)
                    {
                        int index = attempts.IndexOf(task);
                        uint challenge = index / 2 < challenges.Count ? (uint)challenges[index / 2].U(1) : 0;
                        value = index % 2 == 0 ? state.Tries.GetValueOrDefault(challenge) : state.Wins.GetValueOrDefault(challenge);
                    }
                    else if (task.Class == 4807)
                    {
                        ulong sport = (ulong)sports.IndexOf(task) + 1;
                        value = (uint)a.Helenas.Values.Select(h => challenges.Count(c => c.U(6) == sport && h.Won.Contains((uint)c.U(1)))).DefaultIfEmpty(0).Max();
                    }
                    else if (task.Class == 4803)
                        value = (uint)a.Broadcasts.Count;
                    else if (task.Class == 4805)
                    {
                        int index = trainings.IndexOf(task);
                        value = index < helenas.Count && a.Helenas.GetValueOrDefault(helenas[index])?.Trained == true ? 1u : 0;
                    }
                    else if (task.Class == 4806)
                        value = a.ItemsTriggered;
                    else
                        value = 0; // 4801/4802: the old 擂台 activity (closed)
                    progress[task.Id] = Math.Min(task.Need, value);
                }
            }
            return progress;
        }

        private static List<SC_PlayerStatusCounterSync> Syncs(IEnumerable<(uint Id, uint Value)> values) =>
            values.GroupBy(v => v.Value).Select(group =>
            {
                SC_PlayerStatusCounterSync sync = new() { Num = group.Key };
                foreach ((uint id, _) in group)
                    sync.Watchers.Add(new PELLFAAPKOL { SystemId = CounterSystem, UniqueId = id });
                return sync;
            }).ToList();

        public CommonQuestCounters Counters(uint uid)
        {
            State state = Load(uid);
            Dictionary<uint, uint> progress = Progress(state);
            CommonQuestCounters counters = new() { Type = CommonQuestCounters.Types.Type.FitnessGame };
            foreach (Task task in Tasks())
            {
                counters.JGOJBNHMJJH[task.Id] = progress.GetValueOrDefault(task.Id);
                if (state.Claimed.Contains(task.Id))
                    counters.Rewards[task.Id] = true;
                else if (progress.GetValueOrDefault(task.Id) >= task.Need)
                    counters.Rewards[task.Id] = false;
            }
            return counters;
        }

        public IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint uid) => Syncs(Progress(Load(uid)).Select(p => (p.Key, p.Value)));

        public List<uint> Claim(uint uid, IEnumerable<uint> ids, List<IMessage> messages)
        {
            List<uint> claimed = [];
            lock (AccountLock.For(uid))
            {
                State state = Load(uid);
                Dictionary<uint, uint> progress = Progress(state);
                Dictionary<uint, Task> tasks = Tasks().GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
                foreach (uint id in ids.Distinct())
                {
                    if (!tasks.TryGetValue(id, out Task? task) || state.Claimed.Contains(id) || progress.GetValueOrDefault(id) < task.Need)
                        continue;
                    foreach ((uint item, uint count) in task.Reward)
                        if (count > 0)
                            rewards.Grant(uid, item, (int)count, messages);
                    state.Claimed.Add(id);
                    claimed.Add(id);
                }
                if (claimed.Count > 0)
                    Save(uid, state);
            }
            return claimed;
        }
    }

    /// <summary>29710 LobbyFitnessHalenaTrainingReset {1: activity, 2: helena, 3: slots}: answered with the helena update 29711 (R-125).</summary>
    public sealed class LobbyFitnessTrainingResetRawHandler(IFitnessGameService fitness) : IRawPacketHandler
    {
        public bool TryHandle(Connection connection, ushort rawMsgId, byte[] payload)
        {
            if (rawMsgId != 29710 || connection.Account is null)
                return false;
            connection.SendRawPacket(FitnessGameService.HalenaUpdate, fitness.ResetTraining(connection.Account.Uid, payload));
            return true;
        }
    }

    /// <summary>29708 LobbyGameClientDataUpload (unknown to the protos): kept for the fitness info and echoed, like the official server.</summary>
    public sealed class LobbyGameClientDataRawHandler(IFitnessGameService fitness) : IRawPacketHandler
    {
        public bool TryHandle(Connection connection, ushort rawMsgId, byte[] payload)
        {
            if (rawMsgId != 29708 || connection.Account is null)
                return false;
            fitness.OnClientData(connection.Account.Uid, payload);
            connection.SendRawPacket(29709, payload);
            return true;
        }
    }
}
