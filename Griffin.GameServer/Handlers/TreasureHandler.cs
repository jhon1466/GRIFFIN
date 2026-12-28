using Google.Protobuf;
using System.Text.RegularExpressions;
using Griffin.Common.Networking;
using Griffin.Common.Protocol;
using Griffin.Database.Core;
using Griffin.GameServer.Extensions;
using Microsoft.EntityFrameworkCore;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.GameServer.Services;
using Serilog;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// Persistent missions, exploration levels and rewards for Journey Logs.
    /// </summary>
    public sealed partial class TreasureHandler(
        ITableService tableService,
        IAccountStateService accountState,
        IRewardService rewardService,
        IEventOverrideService eventOverrides,
        IGunService guns,
        IResourceService resources,
        IItemService items,
        GriffinDbContext db) : TreasureHandlerBase
    {
        private const uint ActiveTreasureId = 60015;
        private const string StateKey = "treasure.pass.60015";


        public override void HandleTreasureData(CS_TreasureData request, Connection connection)
        {
            TreasurePassConfig? pass = GetActivePass();
            if (pass is null)
            {
                Log.Warning("Treasure pass {TreasureId} is absent or has invalid table links.", ActiveTreasureId);
                connection.Send(new SC_TreasureData());
                return;
            }

            TreasurePassState state = connection.Account is null
                ? new TreasurePassState()
                : GetState(connection.Account.Uid, pass);
            SC_TreasureData data = new()
            {
                LLLDFCFANII =
                {
                    [pass.Main.Id] = BuildProtoState(pass, state),
                },
            };
            AddBingoBoards(data, connection);
            connection.Send(data);
            if (connection.Account is not null)
                connection.SendAutoEncrypted(MissionUpdates(connection.Account.Uid));
        }

        /// <summary>
        /// Open treasure activities with a bingo card (TreasureMainData column 3) carry the board in field 5; the client builds its bingo
        /// list only from the treasures of this message (PCDMOKFDIEK.IOPLFMMJFJG). ASSUMPTION: a bingo-only treasure has no pass, so its
        /// level, exp and rewards stay empty.
        /// </summary>
        private void AddBingoBoards(SC_TreasureData data, Connection connection)
        {
            foreach (Bingo.Config bingo in Bingo.Open(tableService, eventOverrides, (ulong)connection.GameClockSeconds()))
            {
                Bingo.Board board = connection.Account is null ? new Bingo.Board() : Bingo.Load(accountState, connection.Account.Uid, bingo.TreasureId);
                if (!data.LLLDFCFANII.TryGetValue(bingo.TreasureId, out IAHOOMEFPND? entry))
                    data.LLLDFCFANII[bingo.TreasureId] = entry = new IAHOOMEFPND();
                entry.DPOCKPGIDJN = Bingo.ToProto(board);
            }
        }

        public override void HandleTreasureTakeReward(CS_TreasureTakeReward request, Connection connection)
        {
            if (connection.Account is null)
                return;

            TreasurePassConfig? pass = GetActivePass();
            if (pass is null || request.ONMNEMDCEIJ != pass.Main.Id)
            {
                connection.Send(new SC_TreasureTakeReward());
                return;
            }

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                List<IMessage> updates = [new SC_TreasureTakeReward()];
                TreasurePassState state = GetState(uid, pass);
                using var transaction = db.Database.BeginTransaction();
                SC_UpdateTreasureReward? changed = ClaimRewards(pass, state, uid, request.GMKOFCCPLOD, updates);
                transaction.Commit();
                if (changed is not null)
                    updates.Add(changed);

                // Refresh the CN client's pass view even on retry, when the claim is already persisted.
                updates.Add(PassUpdate(pass, state));
                connection.SendAutoEncrypted(updates.ToArray());
            }
        }

        public override void HandleTreasureInfo(CS_TreasureInfo request, Connection connection)
        {
            TreasurePassConfig? pass = GetActivePass();
            if (request.ONMNEMDCEIJ != ActiveTreasureId || pass is null || connection.Account is null)
            {
                connection.Send(new SC_TreasureInfo());
                return;
            }

            uint uid = connection.Account.Uid;
            connection.Send(new SC_TreasureInfo { LLLDFCFANII = BuildProtoState(pass, GetState(uid, pass)) });
            connection.SendAutoEncrypted(MissionUpdates(uid));
        }

        internal void BuyAdvanced(CS_UnlockAdvancedReward request, Connection connection)
        {
            TreasurePassConfig? pass = GetActivePass();
            if (request.ONMNEMDCEIJ != ActiveTreasureId || connection.Account is null || pass is null)
            {
                connection.Refuse(MsgId.MsgCsUnlockAdvancedReward, HNINDAOJCKP.ActivityTreasureInvalidStatus);
                return;
            }

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                TreasurePassState state = GetState(uid, pass);
                List<IMessage> messages = [new SC_UnlockAdvancedReward()];
                if (!state.AdvancedPurchased)
                {
                    uint currency = pass.Config.ItemId;
                    ItemData? item = tableService.GetTable<ItemData>().FirstOrDefault(row => row.Id == currency);
                    if (item is null || pass.Config.Price is 0 or > int.MaxValue)
                    {
                        connection.Refuse(MsgId.MsgCsUnlockAdvancedReward, HNINDAOJCKP.ActivityTreasureInvalidStatus);
                        return;
                    }

                    using var transaction = db.Database.BeginTransaction();
                    Dictionary<uint, int> cost = ResourceService.PurchaseCost(resources, uid, currency, (int)pass.Config.Price);
                    bool paid;
                    if (item.Type == ResourceService.ResourceItemType)
                    {
                        paid = resources.TrySpend(uid, cost, out SC_ResourceUpdate update);
                        if (paid) messages.Add(update);
                    }
                    else
                    {
                        paid = items.TrySpend(uid, cost, out SC_Items update);
                        if (paid) messages.Add(update);
                    }

                    if (!paid)
                    {
                        connection.Refuse(MsgId.MsgCsUnlockAdvancedReward, HNINDAOJCKP.ItemNotEnough);
                        return;
                    }

                    state.AdvancedPurchased = true;
                    UnlockRewards(pass, state);
                    accountState.Set(uid, StateKey, state);
                    transaction.Commit();
                }
                messages.Add(PassUpdate(pass, state));
                connection.SendAutoEncrypted(messages.ToArray());
            }
        }

        internal (CommonQuestCounters Counters, IMessage[] Syncs) Missions(uint uid)
        {
            TreasurePassConfig? pass = GetActivePass();
            var counters = new CommonQuestCounters { Type = CommonQuestCounters.Types.Type.Treasure };
            if (pass is null)
                return (counters, []);

            var (state, progress) = MissionProgress(uid, pass);
            foreach (TreasureTaskData task in pass.Tasks)
            {
                uint value = progress.GetValueOrDefault(task.Id);
                counters.JGOJBNHMJJH[task.Id] = value;
                if (state.ClaimedMissions.Contains(task.Id))
                    counters.Rewards[task.Id] = true;
                else if (task.ConditionNum > 0 && value >= task.ConditionNum)
                    counters.Rewards[task.Id] = false;
            }
            IMessage[] syncs = counters.JGOJBNHMJJH.GroupBy(pair => pair.Value).Select(group =>
                (IMessage)new SC_PlayerStatusCounterSync
                {
                    Num = (uint)group.Key,
                    Watchers = { group.Select(pair => new PELLFAAPKOL { SystemId = 31, UniqueId = pair.Key }) },
                }).ToArray();
            return (counters, syncs);
        }

        internal IMessage[] MissionUpdates(uint uid)
        {
            var (counters, syncs) = Missions(uid);
            return [new SC_CommonQuestCountUpdate { Counters = counters }, .. syncs];
        }

        internal void ClaimMissions(CS_CommonQuestTakeReward request, Connection connection, uint uid)
        {
            TreasurePassConfig? pass = GetActivePass();
            if (pass is null || pass.Config.Advanced2Name == 0 || pass.Config.MaxLevel == 0)
            {
                connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                return;
            }

            lock (AccountLock.For(uid))
            {
                var (state, progress) = MissionProgress(uid, pass);
                var requested = request.QuestId.ToHashSet();
                List<uint> claimed = [];
                ulong exp = state.Exp;
                foreach (TreasureTaskData task in pass.Tasks)
                {
                    if (!requested.Contains(task.Id) || task.ConditionNum == 0 ||
                        progress.GetValueOrDefault(task.Id) < task.ConditionNum || !state.ClaimedMissions.Add(task.Id))
                        continue;

                    claimed.Add(task.Id);
                    exp += task.NJHODAIOFMP;
                }

                if (claimed.Count == 0)
                {
                    connection.Refuse(MsgId.MsgCsCommonQuestTakeReward, HNINDAOJCKP.QuestCondNotMatch);
                    return;
                }

                uint expPerLevel = pass.Config.Advanced2Name; // Current CN table column 5.
                uint levels = (uint)Math.Min(pass.Config.MaxLevel - state.Level, exp / expPerLevel);
                state.Level += levels;
                state.Exp = state.Level == pass.Config.MaxLevel ? 0 : (uint)(exp % expPerLevel);
                UnlockRewards(pass, state);
                accountState.Set(uid, StateKey, state);
                connection.SendAutoEncrypted<IMessage>(
                    new SC_CommonQuestTakeReward { Type = request.Type, QuestId = { claimed } },
                    PassUpdate(pass, state));
                connection.SendAutoEncrypted(MissionUpdates(uid));
            }
        }

        private (TreasurePassState State, Dictionary<uint, uint> Progress) MissionProgress(uint uid, TreasurePassConfig pass)
        {
            TreasurePassState state = GetState(uid, pass);
            var cleared = AchievementService.ClearedStages(
                accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? []);
            var clearedCodes = tableService.GetTable<StageData>()
                .Where(row => cleared.Contains(row.Id) && row.Type.StartsWith("DF-", StringComparison.Ordinal))
                .Select(row => row.Type).ToHashSet(StringComparer.Ordinal);
            var mythic = MythicProgress.Progress(accountState, uid);
            uint totalLevels = (uint)guns.GetPlayerGuns(uid).Sum(gun => gun.Level);
            Dictionary<uint, uint> progress = [];
            foreach (TreasureTaskData task in pass.Tasks)
            {
                uint value = task.Reward switch // Current CN table column 7 is the condition.
                {
                    207 => IsStageMissionComplete(BeginnerTaskText.Text(tableService, task.Name?.Id ?? 0),
                        clearedCodes, mythic) ? 1u : 0u,
                    1011 => totalLevels,
                    _ => 0,
                };
                progress[task.Id] = Math.Min(value, task.ConditionNum);
            }
            return (state, progress);
        }

        private static bool IsStageMissionComplete(string text, HashSet<string> clearedCodes,
            Dictionary<uint, Dictionary<uint, uint>> mythic)
        {
            Match hardStage = HardStageCode().Match(text);
            if (hardStage.Success)
                return clearedCodes.Contains(hardStage.Value);

            Match mythicStage = MythicStageCode().Match(text);
            return mythicStage.Success
                && uint.TryParse(mythicStage.Groups[1].Value, out uint floor)
                && uint.TryParse(mythicStage.Groups[2].Value, out uint level)
                && mythic.TryGetValue(floor, out var levels)
                && levels.GetValueOrDefault(level) is MythicProgress.Finished or MythicProgress.NewPass;
        }

        [GeneratedRegex(@"DF-\d+-\d+$", RegexOptions.CultureInvariant)]
        private static partial Regex HardStageCode();

        [GeneratedRegex(@"峰值推定第(\d+)层第(\d+)关", RegexOptions.CultureInvariant)]
        private static partial Regex MythicStageCode();

        private SC_UpdateTreasureReward? ClaimRewards(
            TreasurePassConfig pass,
            TreasurePassState state,
            uint uid,
            IEnumerable<PBILPEAFFIC> requestedRewards,
            List<IMessage> updates)
        {
            Dictionary<uint, ECDNJHCNDJB> changed = [];

            var claims = requestedRewards.Select(reward => (reward.Id, Track: (int)reward.NBOBFEGFAJF))
                .Distinct().ToList();
            // The CN client's Claim All sends only the pass ID.
            if (claims.Count == 0)
            {
                foreach ((uint rewardId, TreasureRewardStatus status) in state.Rewards)
                {
                    if (status.Base == (int)TreasureRewardState.Unlock)
                        claims.Add((rewardId, 0));
                    if (state.AdvancedPurchased && status.Advanced == (int)TreasureRewardState.Unlock)
                        claims.Add((rewardId, 1));
                }
            }

            foreach ((uint rewardId, int track) in claims)
            {
                if (track is < 0 or > 1 || (track == 1 && !state.AdvancedPurchased)
                    || !pass.Rewards.TryGetValue(rewardId, out TreasureRewardData? reward)
                    || reward.LevelId == 0
                    || reward.LevelId > state.Level
                    || !state.Rewards.TryGetValue(rewardId, out TreasureRewardStatus? status)
                    || (track == 0 ? status.Base : status.Advanced) != (int)TreasureRewardState.Unlock)
                    continue;

                var grants = track == 0 ? reward.BaseReward : reward.AdvancedReward;
                bool configuredRewardIsGrantable = grants.Count > 0
                    && grants.All(pair => pair.Key != 0 && pair.Value > 0 && pair.Value <= int.MaxValue
                        && IsKnownRewardItem(pair.Key));
                if (!configuredRewardIsGrantable)
                {
                    Log.Warning("Treasure reward {RewardId} for account {Uid} has empty or unsupported configured items.", reward.Id, uid);
                    continue;
                }

                int before = updates.Count;
                foreach ((uint itemId, uint count) in grants)
                    rewardService.Grant(uid, itemId, (int)count, updates);

                // Do not consume the claim if a known table-backed item still failed to produce an update.
                if (updates.Count == before)
                {
                    Log.Warning("Treasure reward {RewardId} for account {Uid} contains no grantable items.", reward.Id, uid);
                    continue;
                }

                if (track == 0)
                    status.Base = (int)TreasureRewardState.Received;
                else
                    status.Advanced = (int)TreasureRewardState.Received;
                changed[reward.Id] = ToProtoStatus(status);
            }

            if (changed.Count == 0)
                return null;

            accountState.Set(uid, StateKey, state);
            return new SC_UpdateTreasureReward
            {
                ONMNEMDCEIJ = pass.Main.Id,
                Rewards = { changed },
            };
        }

        private bool IsKnownRewardItem(uint itemId) =>
            tableService.GetTable<ItemData>().Any(row => row.Id == itemId)
            || tableService.GetTable<GunData>().Any(row => row.Id == itemId)
            || tableService.GetTable<GunWeaponData>().Any(row => row.Id == itemId);

        private TreasurePassConfig? GetActivePass()
        {
            TreasureMainData? main = tableService.GetTable<TreasureMainData>()
                .FirstOrDefault(row => row.Id == ActiveTreasureId);
            if (main is null || main.NPPHMPAFIPM == 0)
                return null;

            TreasureConfigData? config = tableService.GetTable<TreasureConfigData>()
                .FirstOrDefault(row => row.Id == main.NPPHMPAFIPM);
            if (config is null)
                return null;

            Dictionary<uint, TreasureRewardData> rewards = tableService.GetTable<TreasureRewardData>()
                .Where(row => config.RewardId.Contains(row.Id))
                .ToDictionary(row => row.Id);
            HashSet<uint> taskIds = config.MDNDGAFFNCE.ToHashSet();
            var tasks = tableService.GetTable<TreasureTaskData>().Where(row => taskIds.Contains(row.Id)).ToArray();
            return new TreasurePassConfig(main, config, rewards, tasks);
        }

        private TreasurePassState GetState(uint uid, TreasurePassConfig pass)
        {
            // Copy state before mutating it so a failed transaction cannot modify the read cache.
            TreasurePassState? saved = accountState.Get<TreasurePassState>(uid, StateKey);
            TreasurePassState state = saved is null ? new() : new()
            {
                Level = saved.Level,
                Exp = saved.Exp,
                AdvancedPurchased = saved.AdvancedPurchased,
                ClaimedMissions = [.. saved.ClaimedMissions],
                Rewards = saved.Rewards.ToDictionary(pair => pair.Key, pair => new TreasureRewardStatus
                {
                    Base = pair.Value.Base,
                    Advanced = pair.Value.Advanced,
                }),
            };
            state.Level = Math.Clamp(state.Level, 1u, Math.Max(1u, pass.Config.MaxLevel));
            UnlockRewards(pass, state);
            return state;
        }

        private static void UnlockRewards(TreasurePassConfig pass, TreasurePassState state)
        {
            foreach (TreasureRewardData reward in pass.Rewards.Values)
            {
                if (reward.LevelId == 0 || reward.LevelId > state.Level)
                    continue;
                if (!state.Rewards.TryGetValue(reward.Id, out TreasureRewardStatus? status))
                    state.Rewards[reward.Id] = status = new();
                if (status.Base == (int)TreasureRewardState.None)
                    status.Base = (int)TreasureRewardState.Unlock;
                if (state.AdvancedPurchased && status.Advanced == (int)TreasureRewardState.None)
                    status.Advanced = (int)TreasureRewardState.Unlock;
            }
        }

        private static SC_TreasureData PassUpdate(TreasurePassConfig pass, TreasurePassState state) =>
            new() { LLLDFCFANII = { [pass.Main.Id] = BuildProtoState(pass, state) } };

        private static IAHOOMEFPND BuildProtoState(TreasurePassConfig pass, TreasurePassState state)
        {
            IAHOOMEFPND result = new()
            {
                Level = state.Level,
                Exp = state.Exp,
                IOINKEDEKND = state.AdvancedPurchased,
            };
            foreach (TreasureRewardData reward in pass.Rewards.Values)
            {
                state.Rewards.TryGetValue(reward.Id, out TreasureRewardStatus? saved);
                result.Rewards[reward.Id] = saved is null
                    ? CreateProtoStatus(reward.LevelId <= state.Level ? (int)TreasureRewardState.Unlock : (int)TreasureRewardState.None, 0)
                    : ToProtoStatus(saved);
            }
            return result;
        }

        private static ECDNJHCNDJB ToProtoStatus(TreasureRewardStatus state)
            => CreateProtoStatus(state.Base, state.Advanced);

        private static ECDNJHCNDJB CreateProtoStatus(int baseState, int advancedState)
        {
            ECDNJHCNDJB result = new();
            SetEnumField(result, 1, baseState);
            SetEnumField(result, 2, advancedState);
            return result;
        }

        private static void SetEnumField(ECDNJHCNDJB message, int fieldNumber, int value)
        {
            Google.Protobuf.Reflection.FieldDescriptor field = ECDNJHCNDJB.Descriptor.FindFieldByNumber(fieldNumber);
            object current = field.Accessor.GetValue(message);
            field.Accessor.SetValue(message, Enum.ToObject(current.GetType(), value));
        }

        private sealed record TreasurePassConfig(
            TreasureMainData Main,
            TreasureConfigData Config,
            Dictionary<uint, TreasureRewardData> Rewards,
            TreasureTaskData[] Tasks);
    }

    public sealed class TreasurePassState
    {
        public uint Level { get; set; } = 1;
        public uint Exp { get; set; }
        public bool AdvancedPurchased { get; set; }
        public HashSet<uint> ClaimedMissions { get; set; } = [];
        public Dictionary<uint, TreasureRewardStatus> Rewards { get; set; } = [];
    }

    public sealed class TreasureRewardStatus
    {
        public int Base { get; set; }
        public int Advanced { get; set; }
    }

    internal enum TreasureRewardState
    {
        None = 0,
        Unlock = 1,
        Received = 2,
    }
}
