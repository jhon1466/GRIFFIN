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
    /// <c>{1: [{1: activity, 2: {4: client values, 5: map helena -> {}, 6: map challenge -> {1: best score}, 7: map, 9: challenges seen}}]}</c>.
    /// The tasks are FitnessgameTaskData (1 id, 2 activity, 5 reward {1 item, 2 count}, 6 condition class, 7 amount), common quest type
    /// FitnessGame 82 and player counter system 99 like the official server. Class 4804: attempt (even rows) or win (odd rows) of each challenge of
    /// the activity in table order (the official counter args are [4804, challenge]); 4807: challenges of one sport won (sports 1..3 in row order).
    /// ASSUMPTION: the finish result 1 is a win (the capture shows a result 2 that did not finish the win task). ASSUMPTION (same policy as the event
    /// tasks): the classes the server cannot observe (training, broadcast) count as done.
    /// </summary>
    public interface IFitnessGameService : IGameService
    {
        byte[] Info(uint uid);

        /// <summary>After a finish: the counter updates and the helena update to send.</summary>
        List<IMessage> OnFinish(uint uid, byte[] finish, List<(ushort, byte[])> raw);

        void OnStart(uint uid, byte[] start);

        void OnClientData(uint uid, byte[] payload);

        CommonQuestCounters Counters(uint uid);

        IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint uid);

        List<uint> Claim(uint uid, IEnumerable<uint> ids, List<IMessage> messages);
    }

    public sealed class FitnessGameService(IAccountStateService accountState, IRewardService rewards) : IFitnessGameService
    {
        public const uint CounterSystem = 99;
        public const ushort HalenaUpdate = 29711;
        private const string Key = "lobby.fitness.v1";

        public sealed class ActivityState
        {
            public List<uint> ClientValues { get; set; } = [];
            public List<uint> Seen { get; set; } = [];
            public HashSet<uint> Helena { get; set; } = [];
            public Dictionary<uint, uint> Best { get; set; } = [];
            public Dictionary<uint, uint> Flags { get; set; } = [];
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

        private State Load(uint uid) => accountState.Get<State>(uid, Key) ?? new State();

        private void Save(uint uid, State state) => accountState.Set(uid, Key, state);

        public byte[] Info(uint uid)
        {
            State state = Load(uid);
            PbW root = new();
            foreach (uint activity in OpenActivities())
            {
                ActivityState a = state.Activities.GetValueOrDefault(activity) ?? new ActivityState();
                PbW body = new();
                if (a.ClientValues.Count > 0)
                    body.Packed(4, a.ClientValues.Select(v => (ulong)v));
                foreach (uint helena in a.Helena.OrderBy(h => h))
                    body.M(5, new PbW().V(1, helena).B(2, []));
                foreach ((uint challenge, uint best) in a.Best.OrderBy(p => p.Key))
                    body.M(6, new PbW().V(1, challenge).M(2, new PbW().V(1, best)));
                foreach ((uint k, uint v) in a.Flags.OrderBy(p => p.Key))
                    body.M(7, new PbW().V(1, k).V(2, v));
                if (a.Seen.Count > 0)
                    body.Packed(9, a.Seen.Select(v => (ulong)v));
                root.M(1, new PbW().V(1, activity).M(2, body));
            }
            return root.ToArray();
        }

        private ActivityState For(State state, uint activity)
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
                // ASSUMPTION: field 7 of the info is the start option the client sent in field 5 (the official info shows {1: 1} after a start with {1: 1})
                if (msg.Msg(5) is { } option && option.U(1) != 0)
                    a.Flags[(uint)option.U(1)] = 1;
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
                    For(state, (uint)seen.U(1)).Seen = seen.Nums(3).Select(v => (uint)v).ToList();
                Save(uid, state);
            }
        }

        public List<IMessage> OnFinish(uint uid, byte[] finish, List<(ushort, byte[])> raw)
        {
            PbMsg msg = PbMsg.Parse(finish);
            PbMsg? start = msg.Msg(1);
            PbMsg? result = msg.Msg(6);
            if (start is null)
                return [];
            uint activity = (uint)start.U(1), challenge = (uint)start.U(2);
            uint score = (uint)(result?.U(1) ?? 0);
            bool win = result?.U(2) == 1;
            Dictionary<uint, uint> before, after;
            lock (AccountLock.For(uid))
            {
                State state = Load(uid);
                before = Progress(state);
                ActivityState a = For(state, activity);
                a.Best[challenge] = Math.Max(a.Best.GetValueOrDefault(challenge), score);
                a.Helena.Add(1);
                state.Tries[challenge] = state.Tries.GetValueOrDefault(challenge) + 1;
                if (win)
                    state.Wins[challenge] = state.Wins.GetValueOrDefault(challenge) + 1;
                Save(uid, state);
                after = Progress(state);
                Log.Information("Fitness game {Challenge} of account {Uid}: score {Score}, win {Win}.", challenge, uid, score, win);
            }

            raw.Add((HalenaUpdate, new PbW().V(1, activity).V(2, 1).B(3, []).ToArray()));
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
                        value = (uint)challenges.Count(c => c.U(6) == sport && state.Wins.GetValueOrDefault((uint)c.U(1)) > 0);
                    }
                    else if (group.Key is 101)
                        value = 0; // the old 擂台 activity (closed)
                    else
                        value = task.Need;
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
