using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;

namespace Griffin.GameServer.Services
{
    public sealed record LobbyProgress(uint Level, ulong Exp, IReadOnlyList<uint> ClaimedLevels);

    public interface ILobbyProgressService : IGameService
    {
        const ulong BaseExp = 40360;
        const uint ExpItem = 201;

        LobbyProgress Get(uint uid);
        void InitializeNew(uint uid);
        void AddExperience(uint uid, uint amount, List<IMessage> messages);
        IReadOnlyList<uint> Claim(uint uid, IEnumerable<uint> levels, List<IMessage> messages, out HNINDAOJCKP error);
    }

    /// <summary>The authoritative balance is item 201. Send the new level and cumulative
    /// experience even when a grant does not cross a level boundary.</summary>
    public sealed class LobbyProgressService(
        ITableService tableService,
        IAccountStateService accountState,
        IItemService itemService,
        IRewardService rewardService) : ILobbyProgressService
    {
        internal const string NewFloorKey = "lobby.tutorial-start.v1";
        private const string StateKey = "lobby.levels";

        // Called once for a newly created fresh-start account. Only carry over permanent
        // lobby tutorial progress, never a captured player's daily/weekly counters.
        public void InitializeNew(uint uid)
        {
            lock (AccountLock.For(uid))
            {
                if (accountState.Get<bool>(uid, NewFloorKey)) return;
                // Seed the three owned items directly. Their ambience is already included.
                foreach (var (id, amount) in new (uint, int)[] {
                    (201, 770), (202, 10), (1610000, 360), (1620003, 1), (1620004, 1), (1620064, 1)
                })
                {
                    int missing = amount - itemService.GetBalance(uid, id);
                    if (missing > 0)
                    {
                        var row = tableService.GetTable<ItemData>().Single(x => x.Id == id);
                        itemService.Grant(uid, id, row.Type, missing);
                    }
                }
                accountState.Set(uid, StateKey, new List<uint> { 2, 3 });
                accountState.Set(uid, NewFloorKey, true);
            }
        }

        public LobbyProgress Get(uint uid)
        {
            // Store delivery can run outside the player's network request.
            bool fresh = accountState.Get<bool?>(uid, FreshStartOptions.StateKey) ?? FreshStartOptions.IsFresh(uid);
            ulong exp = (fresh ? 0UL : ILobbyProgressService.BaseExp)
                + (ulong)Math.Max(0, itemService.GetBalance(uid, ILobbyProgressService.ExpItem));
            uint level = 1;
            foreach (var row in tableService.GetTable<LobbyLevelExpData>())
                if (TableFields.U(row, 2) <= exp)
                    level = Math.Max(level, TableFields.U(row, 1));

            var claimed = new HashSet<uint>(accountState.Get<List<uint>>(uid, StateKey) ?? []);
            if (!fresh) claimed.UnionWith(Enumerable.Range(2, 48).Select(n => (uint)n));
            return new LobbyProgress(level, exp, claimed.Order().ToArray());
        }

        public void AddExperience(uint uid, uint amount, List<IMessage> messages)
        {
            if (amount == 0) return;
            lock (AccountLock.For(uid))
            {
                var before = Get(uid);
                const uint id = ILobbyProgressService.ExpItem;
                var row = tableService.GetTable<ItemData>().Single(x => x.Id == id);
                itemService.Grant(uid, id, row.Type, checked((int)amount));
                var after = Get(uid);
                messages.Add(new SC_LobbyUpGrade { JLHFICPMAEI = after.Level, JKGBIKEDACK = after.Exp });
                if (after.Level <= before.Level) return;

                // The client expects automatic payout and a cumulative claim list.
                // Never pay earlier, unclaimed levels as part of a new win.
                var levels = Enumerable.Range((int)before.Level + 1, (int)(after.Level - before.Level)).Select(i => (uint)i);
                if (Claim(uid, levels, messages, out _).Count > 0)
                    messages.Add(ClaimedMessage(uid));
            }
        }

        internal SC_LobbyClaimLevelReward ClaimedMessage(uint uid)
        {
            var response = new SC_LobbyClaimLevelReward();
            response.CFOCLIHKKJL.AddRange(Get(uid).ClaimedLevels);
            return response;
        }

        public IReadOnlyList<uint> Claim(uint uid, IEnumerable<uint> levels, List<IMessage> messages, out HNINDAOJCKP error)
        {
            lock (AccountLock.For(uid))
            {
                error = HNINDAOJCKP.LobbyLevelRewardClaimed;
                var progress = Get(uid);
                List<uint> done = [];
                foreach (uint level in levels.Distinct().Order())
                {
                    if (progress.ClaimedLevels.Contains(level)) continue;
                    var row = tableService.GetTable<LobbyLevelExpData>().FirstOrDefault(r => TableFields.U(r, 1) == level);
                    if (row is null || level > progress.Level)
                    {
                        error = HNINDAOJCKP.LobbyLevelNotEnough;
                        continue;
                    }
                    foreach ((uint item, uint count) in TableFields.Map(row, 3))
                        rewardService.Grant(uid, item, checked((int)count), messages);
                    done.Add(level);
                }
                if (done.Count > 0)
                {
                    // A level reward can itself be a new piece of furniture with XP.
                    var stored = accountState.Get<List<uint>>(uid, StateKey) ?? [];
                    accountState.Set(uid, StateKey, stored.Union(done).Order().ToList());
                    error = HNINDAOJCKP.None;
                }
                return done;
            }
        }
    }
}
