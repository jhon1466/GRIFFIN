using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;
using Serilog;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// "Legal coordination" of the Beginner tab (activity 69998, <c>EventSevendayMainTableData</c>): 30 tasks (<c>EventSevendayTasklistData</c>) in 5 phases
    /// (<c>EventSevendayGroupData</c>; phase n opens n-1 days after the first visit), each paying 20 points (item 190010); the points open 5 chests
    /// (<c>EventSevendayStepData</c>, 120..600) and finishing every task pays the main reward (Cheeta, column 3). The client reads the tasks as
    /// <see cref="CommonQuestCounters"/> of type Newbee (completed task id -> taken), claims them with <c>CS_CommonQuestTakeReward</c>, the chests with
    /// <c>CS_NewbeeTakeStepRewardV2</c> and the main reward with <c>CS_NewbeeTakeFirstRewardV2</c>. Conditions (column 4) by the task texts: 402 commander
    /// level, 207 a story stage (the stage is only in the text, see <see cref="StageOfTask"/>), 1009 Cheeta's level, 1006 the level of any SMG weapon,
    /// 1010 Cheeta's class, 1007 nodes of Cheeta's neural helix, 1008 Cheeta's grade, 1001 battles won with Cheeta.
    /// </summary>
    public interface INewbeeQuestService : IGameService
    {
        SC_GetNewbeeQuestV2 Info(uint uid, long now);

        CommonQuestCounters Counters(uint uid, long now);

        List<uint> Claim(uint uid, IEnumerable<uint> ids, long now, List<IMessage> messages);

        bool TakeStep(uint uid, uint stepId, List<IMessage> messages);

        bool TakeMain(uint uid, long now, List<IMessage> messages);

        /// <summary>Counts a won battle whose team had Cheeta.</summary>
        void OnBattleWon(uint uid, IEnumerable<uint> team);
    }

    public sealed class NewbeeQuestState
    {
        public long Start { get; set; }
        public List<uint> Taken { get; set; } = [];
        public List<uint> Steps { get; set; } = [];
        public bool MainTaken { get; set; }
        public uint CheetaWins { get; set; }
    }

    public sealed class NewbeeQuestService(
        ITableService tableService,
        IAccountStateService accountState,
        IRewardService rewardService,
        IGunService gunService,
        IWeaponService weaponService,
        ICommanderLevelService commanderLevel) : INewbeeQuestService
    {
        public const uint EventId = 69998;
        public const uint Cheeta = 1024;
        private const uint SmgWeaponType = 2;
        private const string StateKey = "newbee.v2";

        /// <summary>Story stages of the condition-207 tasks (2-5, 2-10, 3-3, 3-10, 4-5, 5-3).</summary>
        private static readonly Dictionary<uint, uint> StageOfTask = new() { [2] = 10205, [5] = 10210, [8] = 10303, [14] = 10310, [20] = 10405, [26] = 10503 };

        private NewbeeQuestState State(uint uid, long now)
        {
            NewbeeQuestState? state = accountState.Get<NewbeeQuestState>(uid, StateKey);
            if (state is not null)
                return state;
            state = new NewbeeQuestState { Start = now };
            accountState.Set(uid, StateKey, state);
            return state;
        }

        private void Save(uint uid, NewbeeQuestState state) => accountState.Set(uid, StateKey, state);

        private static uint Phase(NewbeeQuestState state, long now) => (uint)Math.Clamp(1 + (now - state.Start) / 86400, 1, 5);

        /// <summary>The task ids of the opened phases (a group opens on day NMJMILMCLPB + 1).</summary>
        private HashSet<uint> OpenTasks(NewbeeQuestState state, long now)
        {
            uint phase = Phase(state, now);
            return tableService.GetTable<EventSevendayGroupData>().Where(g => g.Id <= phase).SelectMany(g => g.BEOEBDGMAAO).ToHashSet();
        }

        private bool Done(uint uid, NewbeeQuestState state, EventSevendayTasklistData task)
        {
            uint n = task.ConditionNum;
            GunEntity? cheeta = gunService.GetPlayerGuns(uid).FirstOrDefault(g => g.GunId == Cheeta);
            switch (task.CKJBNFIDNAF)
            {
                case 402: return commanderLevel.Level(uid) >= n;
                case 207:
                    HashSet<uint> cleared = AchievementService.ClearedStages(accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? []);
                    return StageOfTask.TryGetValue(task.Id, out uint stage) && cleared.Contains(stage);
                case 1009: return cheeta is not null && cheeta.Level >= n;
                case 1010: return cheeta is not null && cheeta.GunClass >= n;
                case 1007: return cheeta is not null && cheeta.TalentTree.Count >= n;
                case 1008: return cheeta is not null && cheeta.Grade >= n;
                case 1001: return state.CheetaWins >= n;
                case 1006:
                    HashSet<uint> smg = tableService.GetTable<GunWeaponData>().Where(w => w.Type == SmgWeaponType).Select(w => w.Id).ToHashSet();
                    return weaponService.GetPlayerWeapons(uid).Any(w => smg.Contains(w.WeaponId) && w.Level >= n);
                default: return false;
            }
        }

        public SC_GetNewbeeQuestV2 Info(uint uid, long now)
        {
            NewbeeQuestState state = State(uid, now);
            KBJGHCKJJAJ info = new() { JODLPGFGDDN = Phase(state, now), BPJMFIBFGKC = state.Start, IIOPIOOLBOA = state.MainTaken };
            foreach (uint step in state.Steps)
                info.CDFBDNJIEOP[step] = true;
            return new SC_GetNewbeeQuestV2 { ONMNEMDCEIJ = EventId, LKAHOENFDFN = info };
        }

        public CommonQuestCounters Counters(uint uid, long now)
        {
            NewbeeQuestState state = State(uid, now);
            HashSet<uint> taken = state.Taken.ToHashSet();
            CommonQuestCounters counters = new() { Type = CommonQuestCounters.Types.Type.Newbee };
            foreach (EventSevendayTasklistData task in tableService.GetTable<EventSevendayTasklistData>())
                if (taken.Contains(task.Id) || Done(uid, state, task))
                    counters.Rewards[task.Id] = taken.Contains(task.Id);
            return counters;
        }

        public List<uint> Claim(uint uid, IEnumerable<uint> ids, long now, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                NewbeeQuestState state = State(uid, now);
                HashSet<uint> open = OpenTasks(state, now);
                HashSet<uint> wanted = ids.ToHashSet();
                List<uint> taken = [];
                foreach (EventSevendayTasklistData task in tableService.GetTable<EventSevendayTasklistData>()
                             .Where(t => wanted.Contains(t.Id) && open.Contains(t.Id) && !state.Taken.Contains(t.Id) && Done(uid, state, t)))
                {
                    foreach ((uint item, uint count) in task.Reward)
                        if (item > 0 && count > 0)
                            rewardService.Grant(uid, item, checked((int)count), messages);
                    state.Taken.Add(task.Id);
                    taken.Add(task.Id);
                }

                if (taken.Count > 0)
                    Save(uid, state);
                return taken;
            }
        }

        public bool TakeStep(uint uid, uint stepId, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                NewbeeQuestState state = State(uid, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                EventSevendayStepData? step = tableService.GetTable<EventSevendayStepData>().FirstOrDefault(s => s.Id == stepId);
                // the points are the 20 of every task taken (item 190010 is not spent by the chests)
                uint points = (uint)state.Taken.Count * 20;
                if (step is null || state.Steps.Contains(stepId) || points < step.StepNum)
                    return false;

                foreach ((uint item, uint count) in step.Reward)
                    if (item > 0 && count > 0)
                        rewardService.Grant(uid, item, checked((int)count), messages);
                state.Steps.Add(stepId);
                Save(uid, state);
                return true;
            }
        }

        public bool TakeMain(uint uid, long now, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                NewbeeQuestState state = State(uid, now);
                int total = tableService.GetTable<EventSevendayTasklistData>().Count;
                if (state.MainTaken || state.Taken.Count < total)
                    return false;

                EventSevendayMainTableData? main = tableService.GetTable<EventSevendayMainTableData>().FirstOrDefault(m => m.Id == EventId);
                foreach ((uint item, uint count) in main?.APDGIDNGLDE ?? [])
                    if (item > 0 && count > 0)
                        rewardService.Grant(uid, item, checked((int)count), messages);
                state.MainTaken = true;
                Save(uid, state);
                Log.Information("Newbee: account {Uid} took the main reward of event {EventId}.", uid, EventId);
                return true;
            }
        }

        public void OnBattleWon(uint uid, IEnumerable<uint> team)
        {
            if (!team.Contains(Cheeta))
                return;
            lock (AccountLock.For(uid))
            {
                NewbeeQuestState state = State(uid, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                state.CheetaWins++;
                Save(uid, state);
            }
        }
    }
}
