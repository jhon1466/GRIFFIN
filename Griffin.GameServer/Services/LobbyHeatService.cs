using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services
{
    /// <summary>Daily/weekly "heat" of the lobby as the client shows it (<c>SC_LobbyGetQuestInfo</c> and updates).</summary>
    public sealed record LobbyHeatSnapshot(uint Today, uint Week, bool FirstClaimed, IReadOnlyList<uint> Claimed, IReadOnlyDictionary<uint, uint> Counts, uint Total = 0);

    /// <summary>
    /// Activity-room heat. The initial snapshot sends week then day, while
    /// live notifications send day then week. Source IDs are in field 4 of
    /// the notification. Furniture edits and unlocks can each count repeatedly.
    /// </summary>
    public interface ILobbyHeatService : IGameService
    {
        LobbyHeatSnapshot Get(uint uid, long now);

        /// <summary>Counts an activity; returns the messages to send (heat update and the first-interaction reward), none when nothing counted.</summary>
        List<IMessage> Add(uint uid, uint source, long now);

        /// <summary>Claims weekly rewards; returns the claimed ids (empty when nothing is claimable, <paramref name="error"/> says why).</summary>
        IReadOnlyList<uint> ClaimWeekly(uint uid, long now, IEnumerable<uint> ids, List<IMessage> messages, out HNINDAOJCKP error);
    }

    public sealed class LobbyHeatService(ITableService tableService, IAccountStateService accountState, IRewardService rewardService) : ILobbyHeatService
    {
        private const string StateKey = "lobby.heat";

        public static SC_LobbyGetQuestInfo QuestInfo(LobbyHeatSnapshot snapshot)
        {
            SC_LobbyGetQuestInfo reply = new() { PAKHJDKPENP = snapshot.Week, LNJNKGNGBAC = snapshot.Today };
            reply.GKPAAEMKODB.AddRange(snapshot.Claimed);
            foreach ((uint source, uint count) in snapshot.Counts)
                reply.KCABBIEIGCJ[source] = count;
            return reply;
        }

        private static SC_LobbyQuestHeatUpdate Update(HeatState state, uint source) => new()
        {
            IHGKOKKEKDJ = state.Today,
            ELMAEDKKCGF = state.WeekHeat,
            MODEFLLOFOL = source,
            NGCBPMPCMMJ = state.FirstClaimed,
        };

        public sealed class HeatState
        {
            public long Day { get; set; }
            public long Week { get; set; }
            public uint Today { get; set; }
            public uint WeekHeat { get; set; }
            public uint? TotalHeat { get; set; }
            public bool FirstClaimed { get; set; }
            public Dictionary<uint, uint> Counts { get; set; } = [];
            public List<uint> Claimed { get; set; } = [];
        }

        private IMessage? Config => tableService.GetTable<LobbyConfigData>().FirstOrDefault();

        private uint DailyCap => Config is { } c && TableFields.U(c, 15) is var v and > 0 ? v : 100;

        private uint WeeklyCap => Config is { } c && TableFields.U(c, 16) is var v and > 0 ? v : 400;

        /// <summary>Monday of the game week (day 0 of the epoch was a Thursday).</summary>
        private static long WeekOf(long day) => day - ((day + 3) % 7);

        private HeatState Load(uint uid, long now)
        {
            HeatState state = accountState.Get<HeatState>(uid, StateKey) ?? new HeatState();
            // Old saves only have a weekly total. Carry that known amount forward once, before a reset.
            state.TotalHeat ??= state.WeekHeat;
            long day = GameDay.Number(now);
            if (state.Day != day)
            {
                state.Day = day;
                state.Today = 0;
                state.FirstClaimed = false;
                state.Counts = [];
            }

            if (state.Week != WeekOf(day))
            {
                state.Week = WeekOf(day);
                state.WeekHeat = 0;
                state.Claimed = [];
            }

            return state;
        }

        public LobbyHeatSnapshot Get(uint uid, long now)
        {
            lock (AccountLock.For(uid))
            {
                HeatState s = Load(uid, now);
                return new LobbyHeatSnapshot(s.Today, s.WeekHeat, s.FirstClaimed, s.Claimed.ToList(), new Dictionary<uint, uint>(s.Counts), s.TotalHeat.GetValueOrDefault());
            }
        }

        public List<IMessage> Add(uint uid, uint source, long now)
        {
            List<IMessage> messages = [];
            IMessage? row = tableService.GetTable<LobbyDailyHeatData>().FirstOrDefault(r => TableFields.U(r, 1) == source);
            if (row is null)
                return messages;

            lock (AccountLock.For(uid))
            {
                HeatState state = Load(uid, now);
                // Column 3 is a flag. The two observed edits (layout and
                // wall) both paid 5, and both unlocks were in the count map.
                // Retain the existing policy for unrelated activities.
                uint limit = source is 99006 or 99016 ? 0 : TableFields.U(row, 3);
                uint done = state.Counts.GetValueOrDefault(source);
                if (limit != 0 && done >= limit)
                    return messages;

                uint heat = Math.Min(TableFields.U(row, 2), Math.Min(DailyCap - Math.Min(DailyCap, state.Today), WeeklyCap - Math.Min(WeeklyCap, state.WeekHeat)));
                state.Counts[source] = done + 1;
                if (heat == 0)
                {
                    accountState.Set(uid, StateKey, state);
                    return messages;
                }

                if (!state.FirstClaimed)
                {
                    state.FirstClaimed = true;
                    if (Config is { } config)
                    {
                        List<(uint ItemId, int Count)> obtained = [];
                        foreach ((uint item, uint count) in TableFields.Map(config, 13))
                            if (rewardService.Grant(uid, item, checked((int)count), messages).Granted)
                                obtained.Add((item, (int)count));
                        PurchaseFeedback.Add(messages, obtained);
                    }
                    // The first daily grant is signalled before counting the action.
                    messages.Add(Update(state, source));
                }
                state.Today += heat;
                state.WeekHeat += heat;
                state.TotalHeat = (uint)Math.Min(uint.MaxValue, (ulong)state.TotalHeat.GetValueOrDefault() + heat);
                accountState.Set(uid, StateKey, state);
                messages.Add(Update(state, source));
            }

            return messages;
        }

        public IReadOnlyList<uint> ClaimWeekly(uint uid, long now, IEnumerable<uint> ids, List<IMessage> messages, out HNINDAOJCKP error)
        {
            error = HNINDAOJCKP.LobbyWeeklyHeatNotEnough;
            List<uint> done = [];
            lock (AccountLock.For(uid))
            {
                HeatState state = Load(uid, now);
                foreach (uint id in ids.Distinct())
                {
                    IMessage? row = tableService.GetTable<LobbyWeeklyRewardData>().FirstOrDefault(r => TableFields.U(r, 1) == id);
                    if (row is null || state.WeekHeat < TableFields.U(row, 2))
                        continue;
                    if (state.Claimed.Contains(id))
                    {
                        error = HNINDAOJCKP.LobbyWeeklyRewardClaimed;
                        continue;
                    }

                    foreach ((uint item, uint count) in TableFields.Map(row, 3))
                        rewardService.Grant(uid, item, (int)count, messages);
                    state.Claimed.Add(id);
                    done.Add(id);
                }

                if (done.Count > 0)
                    accountState.Set(uid, StateKey, state);
            }

            return done;
        }

        /// <summary>Ids of the weekly rewards reached and not yet claimed.</summary>
        public IEnumerable<uint> Claimable(uint uid, long now)
        {
            LobbyHeatSnapshot snapshot = Get(uid, now);
            return tableService.GetTable<LobbyWeeklyRewardData>()
                .Where(r => snapshot.Week >= TableFields.U(r, 2) && !snapshot.Claimed.Contains(TableFields.U(r, 1)))
                .Select(r => TableFields.U(r, 1));
        }
    }
}
