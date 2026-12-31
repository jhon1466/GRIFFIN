using System.Text;
using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Packets;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.Database.Services;
using Griffin.GameServer.Extensions;
using Serilog;

namespace Griffin.GameServer.Services.Darkov
{
    /// <summary>Persisted state of the Darkov season BattlePass (<c>荒途札记</c>, season 230001) and its 56 season tasks / 6 stage milestones.</summary>
    public sealed class DarkovBattlepassState
    {
        public uint SeasonId { get; set; } = DarkovSeasonService.DefaultSeasonId;
        /// <summary>0 = not yet opened (FirstIn pending), 1 = Base (free), 2 = AdvanceOne (遗尘档案), 3 = AdvanceTwo (危径秘录).</summary>
        public uint Status { get; set; }
        public bool Started { get; set; }
        /// <summary>Claimed reward bitmask per level: bit 1 = base row claimed, bit 2 = advanced row claimed.</summary>
        public Dictionary<uint, uint> Claimed { get; set; } = [];
        public uint ExtraClaimed { get; set; }
        /// <summary>Claimed <c>EsSeasonTaskData</c> ids (Type = DarkovSeason / 76).</summary>
        public HashSet<uint> ClaimedSeasonTasks { get; set; } = [];
        /// <summary>Claimed <c>EsSeasonTaskStageData</c> stage ids (101..106).</summary>
        public HashSet<uint> ClaimedSeasonStages { get; set; } = [];
        /// <summary>Granted <c>BpUnlockRewardData</c> row ids (284..289) so unlock bonuses are never double-granted.</summary>
        public HashSet<uint> GrantedUnlockRows { get; set; } = [];
    }

    public interface IDarkovSeasonService : IGameService
    {
        uint CurrentLevel(uint uid);

        /// <summary>Wire payload of <c>SC_GetBattlepassInfoCommon</c> (12351), verified against official 2026-12-27 capture seq=21765.</summary>
        byte[] BuildInfoPayload(uint uid);

        /// <summary>Wire payload of <c>SC_BattlepassLvUpCommon</c> (12354), verified against official Capture #11 seq=430/8098/15548/15550/15586.</summary>
        byte[] BuildLvUpPayload(uint uid, uint levelBefore);

        /// <summary>Wire payload of <c>SC_BattlepassStatusChangeCommon</c> (12355), verified against official 2026-12-27 capture seq=21811.</summary>
        byte[] BuildStatusChangePayload(uint uid);

        /// <summary>Handles <c>CS_BattlepassFirstInCommon</c> (12358) -> <c>SC 12355</c> + <c>SC 12359</c>.</summary>
        List<(ushort MsgId, byte[] Payload)> HandleFirstIn(uint uid, uint seasonId);

        /// <summary>Handles <c>CS_GetBattlepassRewardCommon</c> (12352) -> <c>SC 11216 + 12360 + 12353 + 12351 + 10377 (+10388)</c> + main account messages.</summary>
        (List<(ushort MsgId, byte[] Payload)> Raw, List<IMessage> Main, bool Granted) HandleClaimReward(uint uid, PbMsg request);

        /// <summary>Called by <see cref="RewardService"/> when Darkov BP exp/level items (9413/9414/9415) are granted; pushes <c>SC 12354</c> live.</summary>
        void OnExpOrLevelGranted(uint uid, uint levelBefore);

        /// <summary>Called by <see cref="RewardService"/> when Darkov BP pass items (9411/9412) are granted; upgrades tier, pays unlock rewards, and pushes <c>12355/12354/12351</c>.</summary>
        void Upgrade(uint uid, uint itemId, List<IMessage> messages);

        /// <summary><c>CommonQuestCounters</c> for <c>Type.DarkovSeason</c> (76) sent in <c>SC_QuestCount</c> and <c>SC_CommonQuestCountUpdate</c>.</summary>
        CommonQuestCounters Counters(uint uid);

        /// <summary><c>SC_PlayerStatusCounterSync</c> (20063, systemId = 92 <c>CounterSystemDarkovSeason</c>) for all 56 <c>EsSeasonTaskData</c> tasks.</summary>
        IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint uid);

        /// <summary>Claims completed <c>EsSeasonTaskData</c> tasks (Type 76 via <c>CS_CommonQuestTakeReward</c>).</summary>
        List<uint> ClaimSeasonTasks(uint uid, IEnumerable<uint> taskIds, List<IMessage> messages, out List<(ushort, byte[])> extraRaw);

        /// <summary>Claims completed <c>EsSeasonTaskStageData</c> milestones 101..106 (Type 76 via <c>CS_CommonQuestTakePhaseReward</c>).</summary>
        List<uint> ClaimSeasonStages(uint uid, IEnumerable<uint> stageIds, List<IMessage> messages);

        /// <summary>Pushes fresh <c>SC_CommonQuestCountUpdate</c> (Type 76) + <c>SC_PlayerStatusCounterSync</c> (SystemId 92) to the player's connection.</summary>
        void PushTaskSync(Connection connection, uint uid);
    }

    public sealed class DarkovSeasonService(
        IAccountStateService accountState,
        IItemService itemService,
        IRewardService rewardService,
        IItemUseService itemUse,
        IAccountService accountService,
        ConnectionManager connections) : IDarkovSeasonService
    {
        public const uint DefaultSeasonId = 230001;
        public const uint ExpItem = 9415;       // 见闻 (Darkov BP Exp)
        public const uint LevelItem = 9413;     // BP等级 (StoreGood 97013)
        public const uint ExtraExpItem = 9414;  // 满级后战令经验 (StoreGood 97014)
        public const uint PassItemBase = 9411;  // 暗区普通通行证 -> 遗尘档案 (AdvanceOne, StoreGood 97011 / item 9416)
        public const uint PassItemAdv = 9412;   // 暗区高级通行证 -> 危径秘录 (AdvanceTwo, StoreGood 97012/97015 / items 9417/9418)

        public const ushort MsgCsGetInfo = 12350, MsgScGetInfo = 12351;
        public const ushort MsgCsGetReward = 12352, MsgScGetReward = 12353;
        public const ushort MsgScLvUp = 12354, MsgScStatusChange = 12355;
        public const ushort MsgScAcquire = 12357;
        public const ushort MsgCsFirstIn = 12358, MsgScFirstIn = 12359;
        public const ushort MsgScGetExtraReward = 12360;

        private const uint CounterSystemDarkovSeason = 92;
        private const string StateKey = "darkov.battlepass";
        [ThreadStatic] private static bool suppressLiveLvUp;

        private DarkovBattlepassState Load(uint uid)
        {
            DarkovBattlepassState? state = accountState.Get<DarkovBattlepassState>(uid, StateKey);
            if (state is null || state.SeasonId == 0)
            {
                state = new DarkovBattlepassState { SeasonId = DefaultSeasonId };
                accountState.Set(uid, StateKey, state);
            }
            return state;
        }

        private void Save(uint uid, DarkovBattlepassState state) => accountState.Set(uid, StateKey, state);

        private static PbMsg? SeasonRow(uint seasonId = DefaultSeasonId) =>
            RawTables.ById("BpSeasonData").GetValueOrDefault(seasonId);

        private static uint MaxLevel(uint seasonId = DefaultSeasonId) =>
            (uint)Math.Max(1, SeasonRow(seasonId)?.U(6) ?? 50);

        private static uint PerLevel(uint seasonId = DefaultSeasonId) =>
            (uint)Math.Max(1, SeasonRow(seasonId)?.U(7) ?? 100);

        private static uint MaxExtra(uint seasonId = DefaultSeasonId) =>
            (uint)(SeasonRow(seasonId)?.U(8) ?? 100);

        private uint TotalExp(uint uid, uint seasonId = DefaultSeasonId)
        {
            uint per = PerLevel(seasonId);
            long exp = Math.Max(0, itemService.GetBalance(uid, ExpItem))
                     + Math.Max(0, itemService.GetBalance(uid, ExtraExpItem))
                     + (long)Math.Max(0, itemService.GetBalance(uid, LevelItem)) * per;
            return (uint)Math.Min(uint.MaxValue, exp);
        }

        /// <summary>
        /// Verified in official captures (2026-12-27 seq=21765 &amp; Capture #11 seq=430/8098/15548/15550/15586):
        /// Season 230001 starts at Lv.1 with 0 exp (reward map has {1:0}, 100 exp -> Lv.2, 400 exp -> Lv.5, 4900 exp -> Lv.50).
        /// </summary>
        public uint CurrentLevel(uint uid)
        {
            uint max = MaxLevel();
            uint per = PerLevel();
            return Math.Min(max, 1u + TotalExp(uid) / per);
        }

        private uint ExpInLevel(uint uid)
        {
            uint per = PerLevel();
            return TotalExp(uid) % per;
        }

        private uint ExtraEarned(uint uid)
        {
            uint max = MaxLevel();
            uint per = PerLevel();
            uint threshold = (max - 1) * per;
            uint total = TotalExp(uid);
            if (total <= threshold)
                return 0;
            return Math.Min(MaxExtra(), (total - threshold) / per);
        }

        private uint LeftRewardNum(uint uid, DarkovBattlepassState state)
        {
            uint reached = CurrentLevel(uid);
            uint max = MaxLevel();
            bool advanced = state.Status >= 2;
            uint left = 0;
            for (uint lv = 1; lv <= reached; lv++)
            {
                uint mask = state.Claimed.GetValueOrDefault(lv);
                if ((mask & 1) == 0 || (advanced && (mask & 2) == 0))
                    left++;
            }
            if (reached >= max)
            {
                uint extraEarned = ExtraEarned(uid);
                if (extraEarned > state.ExtraClaimed)
                    left += extraEarned - state.ExtraClaimed;
            }
            return left;
        }

        public byte[] BuildInfoPayload(uint uid)
        {
            DarkovBattlepassState state = Load(uid);
            uint sid = state.SeasonId;
            uint reached = CurrentLevel(uid);
            uint max = MaxLevel(sid);
            uint expInLv = ExpInLevel(uid);
            uint left = LeftRewardNum(uid, state);

            var bp = new PbW();
            if (state.Status > 0)
                bp.V(1, state.Status);
            for (uint lv = 1; lv <= reached; lv++)
                bp.M(2, new PbW().V(1, lv).V(2, state.Claimed.GetValueOrDefault(lv)));
            foreach ((uint lv, uint mask) in state.Claimed.OrderBy(p => p.Key))
                if (lv > reached)
                    bp.M(2, new PbW().V(1, lv).V(2, mask));
            if (expInLv > 0)
                bp.V(3, expInLv);
            bp.V(4, sid);
            if (left > 0)
                bp.V(5, left);
            if (reached >= max)
                bp.V(14, 1);

            // Verified official 12351 wire shape: { 1: { 1: { 1: 230001, 2: Battlepass } } }
            var mapEntry = new PbW().V(1, sid).M(2, bp);
            return new PbW().M(1, new PbW().M(1, mapEntry)).ToArray();
        }

        public byte[] BuildLvUpPayload(uint uid, uint levelBefore)
        {
            DarkovBattlepassState state = Load(uid);
            uint now = CurrentLevel(uid);
            uint expInLv = ExpInLevel(uid);
            uint left = LeftRewardNum(uid, state);

            // Verified official 12354 wire shape: { 1?: packed new_lvs, 2?: exp, 3?: left_reward_num, 4: seasonId }
            var w = new PbW();
            if (now > levelBefore)
            {
                var newLvs = new List<ulong>();
                for (uint lv = levelBefore + 1; lv <= now; lv++)
                    newLvs.Add(lv);
                w.Packed(1, newLvs);
            }
            if (expInLv > 0)
                w.V(2, expInLv);
            if (left > 0)
                w.V(3, left);
            w.V(4, state.SeasonId);
            return w.ToArray();
        }

        public byte[] BuildStatusChangePayload(uint uid)
        {
            DarkovBattlepassState state = Load(uid);
            uint left = LeftRewardNum(uid, state);
            // Verified official 12355 wire shape: { 1: status, 2?: left_reward_num, 3: seasonId }
            var w = new PbW().V(1, Math.Max(1u, state.Status));
            if (left > 0)
                w.V(2, left);
            w.V(3, state.SeasonId);
            return w.ToArray();
        }

        public List<(ushort MsgId, byte[] Payload)> HandleFirstIn(uint uid, uint seasonId)
        {
            DarkovBattlepassState state = Load(uid);
            if (seasonId == 0) seasonId = state.SeasonId;
            state.Started = true;
            if (state.Status < 1)
                state.Status = 1;
            Save(uid, state);
            return
            [
                (MsgScStatusChange, BuildStatusChangePayload(uid)),
                (MsgScFirstIn, new PbW().V(1, seasonId).ToArray()),
            ];
        }

        public void OnExpOrLevelGranted(uint uid, uint levelBefore)
        {
            if (suppressLiveLvUp)
                return;
            byte[] lvUp = BuildLvUpPayload(uid, levelBefore);
            foreach (Connection c in connections.Connections.Where(c => c.Account?.Uid == uid))
                c.SendRawPacketsWith([(MsgScLvUp, lvUp)]);
        }

        public void Upgrade(uint uid, uint itemId, List<IMessage> messages)
        {
            uint targetTier = itemId switch
            {
                PassItemBase => 2u, // AdvanceOne (遗尘档案)
                PassItemAdv => 3u,  // AdvanceTwo (危径秘录)
                _ => 0u,
            };
            if (targetTier == 0)
                return;

            DarkovBattlepassState state = Load(uid);
            uint lvBefore = CurrentLevel(uid);
            state.Started = true;
            if (state.Status < targetTier)
                state.Status = targetTier;

            // Pay BpUnlockRewardData rows for season 230001 when unlocking AdvanceTwo (危径秘录, rows 284..289 including 9415 x1000 = +10 levels)
            var changedSlots = new List<PbW>();
            var changedMoney = new HashSet<uint>();
            DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
            int safeBefore = profile.SafeBoxSlots;
            int bagBefore = profile.EffectiveBagSlots();
            int stashBefore = profile.EffectiveStashSlots();
            bool profileChanged = false;

            if (targetTier >= 3)
            {
                bool prevSuppress = suppressLiveLvUp;
                suppressLiveLvUp = true;
                try
                {
                    foreach (PbMsg row in RawTables.Rows("BpUnlockRewardData").Where(r => r.U(2) == state.SeasonId))
                    {
                        uint rid = (uint)row.U(1);
                        if (state.GrantedUnlockRows.Contains(rid))
                            continue;
                        state.GrantedUnlockRows.Add(rid);
                        foreach (PbMsg rew in row.Msgs(4))
                        {
                            uint cfg = (uint)rew.U(1), cnt = (uint)rew.U(2);
                            if (cfg == 0 || cnt == 0) continue;
                            GrantBpItem(uid, profile, cfg, cnt, null, changedSlots, changedMoney, messages, null);
                            profileChanged = true;
                        }
                    }
                }
                finally { suppressLiveLvUp = prevSuppress; }
            }

            if (profileChanged)
                DarkovProfiles.Save(accountState, uid, profile);
            Save(uid, state);

            var rawPushes = new List<(ushort, byte[])>
            {
                (MsgScStatusChange, BuildStatusChangePayload(uid)),
                (MsgScLvUp, BuildLvUpPayload(uid, lvBefore)),
                (MsgScGetInfo, BuildInfoPayload(uid)),
            };
            if (changedSlots.Count > 0 || changedMoney.Count > 0)
                rawPushes.Add((DarkovHub.ItemUpdate, DarkovHub.Update(changedSlots, profile, changedMoney)));
            if (profile.SafeBoxSlots != safeBefore)
                rawPushes.Add(DarkovHub.ContainerCapSync(1, profile));
            if (profile.EffectiveBagSlots() != bagBefore)
                rawPushes.Add(DarkovHub.ContainerCapSync(0, profile));
            if (profile.EffectiveStashSlots() != stashBefore)
                rawPushes.Add(DarkovHub.ContainerCapSync(3, profile));

            foreach (Connection c in connections.Connections.Where(c => c.Account?.Uid == uid))
                c.SendRawPacketsWith(rawPushes);

            Log.Information("Darkov BattlePass (230001) of account {Uid} upgraded to tier {Tier} via item {Item}.", uid, state.Status, itemId);
        }

        public (List<(ushort MsgId, byte[] Payload)> Raw, List<IMessage> Main, bool Granted) HandleClaimReward(uint uid, PbMsg request)
        {
            DarkovBattlepassState state = Load(uid);
            state.Started = true;
            if (state.Status < 1) state.Status = 1;
            uint seasonId = (uint)request.U(1);
            if (seasonId == 0) seasonId = state.SeasonId;
            uint bpType = (uint)request.U(2);     // 1=Base, 2=AdvanceOne, 3=AdvanceTwo
            uint reqLevel = (uint)request.U(3);
            uint rewardType = (uint)request.U(4); // 0=Single, 1=GetTypeAll, 2=GetTypeExtra

            // Parse self-select box choices: f5 = baseChoices map<lv, {1: packed ids}>, f6 = advChoices map<lv, {1: packed ids}>
            static Dictionary<uint, List<uint>> ParseChoices(PbMsg req, int fieldNo)
            {
                var map = new Dictionary<uint, List<uint>>();
                foreach (PbMsg entry in req.Msgs(fieldNo))
                {
                    uint lv = (uint)entry.U(1);
                    if (entry.Msg(2) is { } val)
                        map[lv] = val.Nums(1).Select(n => (uint)n).ToList();
                }
                return map;
            }
            var baseChoices = ParseChoices(request, 5);
            var advChoices = ParseChoices(request, 6);

            DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
            int bagBefore = profile.EffectiveBagSlots();
            int stashBefore = profile.EffectiveStashSlots();
            int safeBefore = profile.SafeBoxSlots;

            var changedSlots = new List<PbW>();
            var changedMoney = new HashSet<uint>();
            var mainMsgs = new List<IMessage>();
            var drops = new List<(uint ItemId, uint Count)>();

            uint reached = CurrentLevel(uid);
            bool advanced = state.Status >= 2;
            uint highestClaimed = reqLevel;
            bool any = false;

            if (rewardType != 2)
            {
                uint effectiveType = rewardType == 1 ? 0u : bpType;
                foreach (PbMsg row in RawTables.Rows("BpRewardDescData")
                    .Where(r => r.U(3) == seasonId)
                    .OrderBy(r => r.U(2)))
                {
                    uint lv = (uint)row.U(2);
                    if (lv > reached || (rewardType != 1 && reqLevel != 0 && lv != reqLevel))
                        continue;
                    state.Claimed.TryGetValue(lv, out uint mask);
                    uint before = mask;

                    if ((mask & 1) == 0 && effectiveType is 0 or 1)
                    {
                        foreach (PbMsg rew in row.Msgs(5))
                            GrantBpItem(uid, profile, (uint)rew.U(1), (uint)rew.U(2), baseChoices.GetValueOrDefault(lv), changedSlots, changedMoney, mainMsgs, drops);
                        mask |= 1;
                    }
                    if ((mask & 2) == 0 && advanced && effectiveType != 1)
                    {
                        foreach (PbMsg rew in row.Msgs(6))
                            GrantBpItem(uid, profile, (uint)rew.U(1), (uint)rew.U(2), advChoices.GetValueOrDefault(lv), changedSlots, changedMoney, mainMsgs, drops);
                        mask |= 2;
                    }

                    if (mask != before)
                    {
                        state.Claimed[lv] = mask;
                        highestClaimed = Math.Max(highestClaimed, lv);
                        any = true;
                    }
                }
            }

            if (rewardType == 2 || (rewardType == 1 && reached >= MaxLevel(seasonId)))
            {
                uint avail = ExtraEarned(uid);
                uint pending = avail > state.ExtraClaimed ? avail - state.ExtraClaimed : 0;
                if (pending > 0 && SeasonRow(seasonId) is { } sRow)
                {
                    int col = advanced ? 10 : 9;
                    foreach (PbMsg rew in sRow.Msgs(col))
                    {
                        uint cfg = (uint)rew.U(1), cnt = (uint)rew.U(2);
                        for (uint n = 0; n < pending; n++)
                            GrantBpItem(uid, profile, cfg, cnt, null, changedSlots, changedMoney, mainMsgs, drops);
                    }
                    state.ExtraClaimed += pending;
                    any = true;
                }
            }

            if (!any)
                return ([], [], false);

            DarkovProfiles.Save(accountState, uid, profile);
            Save(uid, state);

            uint leftAfter = LeftRewardNum(uid, state);
            var raw = new List<(ushort, byte[])>();
            if (drops.Count > 0)
                raw.Add(DarkovHub.DropCollectPacket(drops, 123)); // 123 = BattlepassReward (verified Capture #11 seq=15593)

            // Verified Capture #11 seq=15593: 12360 (GetExtraRewardCommon) + 12353 (GetBattlepassRewardCommon) + 12351 (GetBattlepassInfoCommon) + 10377 (+10388)
            var extraReply = new PbW();
            uint extraRem = ExtraEarned(uid) > state.ExtraClaimed ? ExtraEarned(uid) - state.ExtraClaimed : 0;
            if (extraRem > 0) extraReply.V(1, extraRem);
            extraReply.V(2, seasonId);
            raw.Add((MsgScGetExtraReward, extraReply.ToArray()));

            var claimReply = new PbW().V(1, seasonId);
            if (bpType > 0) claimReply.V(2, bpType);
            if (highestClaimed > 0) claimReply.V(3, highestClaimed);
            if (leftAfter > 0) claimReply.V(4, leftAfter);
            if (rewardType > 0) claimReply.V(5, rewardType);
            raw.Add((MsgScGetReward, claimReply.ToArray()));

            raw.Add((MsgScGetInfo, BuildInfoPayload(uid)));

            if (changedSlots.Count > 0 || changedMoney.Count > 0)
                raw.Add((DarkovHub.ItemUpdate, DarkovHub.Update(changedSlots, profile, changedMoney)));
            if (profile.EffectiveBagSlots() != bagBefore)
                raw.Add(DarkovHub.ContainerCapSync(0, profile));
            if (profile.SafeBoxSlots != safeBefore)
                raw.Add(DarkovHub.ContainerCapSync(1, profile));
            if (profile.EffectiveStashSlots() != stashBefore)
                raw.Add(DarkovHub.ContainerCapSync(3, profile));

            return (raw, mainMsgs, true);
        }

        /// <summary>
        /// Grants one BattlePass 230001 reward entry, unpacking Darkov supply packs (type 6), DropPackage boxes (type 5),
        /// and Darkov selection boxes (type 339, e.g. 110123 / 110135) directly into Darkov bag/stash or main inventory.
        /// </summary>
        private void GrantBpItem(
            uint uid, DarkovProfile profile, uint cfg, uint count, IReadOnlyList<uint>? choices,
            List<PbW> changedSlots, HashSet<uint> changedMoney, List<IMessage> mainMsgs, List<(uint ItemId, uint Count)>? drops)
        {
            if (cfg == 0 || count == 0) return;

            PbMsg? itemRow = RawTables.ById("ItemData").GetValueOrDefault(cfg);
            uint itemType = (uint)(itemRow?.U(6) ?? 0);
            string payload = itemRow?.Str(18) ?? string.Empty;

            Action<uint, uint> grantMain = (id, cnt) =>
            {
                if (id > 0 && cnt > 0)
                    rewardService.Grant(uid, id, (int)Math.Min(cnt, int.MaxValue), mainMsgs);
            };

            // Type 6: fixed pack ("3071001:50,3072001:50,..." or "4134135:1,7231935:1,...")
            if (itemType == 6 && payload.Contains(':'))
            {
                foreach ((uint innerId, int innerCnt) in rewardService.ParseRewards(payload))
                {
                    if (innerId == 0 || innerCnt <= 0) continue;
                    DarkovHub.GrantRewardItem(profile, innerId, (uint)(innerCnt * count), changedSlots, changedMoney, grantMain, drops);
                }
                return;
            }

            // Type 5: DropPackage random box ("7054" .. "7057")
            if (itemType == 5 && uint.TryParse(payload, out uint pkgId))
            {
                for (uint n = 0; n < count; n++)
                {
                    foreach ((uint innerId, int innerCnt) in itemUse.RollPackage(pkgId))
                    {
                        if (innerId == 0 || innerCnt <= 0) continue;
                        DarkovHub.GrantRewardItem(profile, innerId, (uint)innerCnt, changedSlots, changedMoney, grantMain, drops);
                    }
                }
                return;
            }

            // Type 339 / 8: selection box ("1;3025401:2,3025403:2,3025405:2;" or "3;3025401:2,...")
            if (itemType is 339 or 8 && !string.IsNullOrEmpty(payload))
            {
                string[] segs = payload.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (segs.Length >= 2 && uint.TryParse(segs[0], out uint allowed) && allowed > 0)
                {
                    var offers = new List<(uint Id, uint Qty)>();
                    var qtyById = new Dictionary<uint, uint>();
                    foreach ((uint oid, int oqty) in rewardService.ParseRewards(segs[1]))
                    {
                        if (oid == 0 || oqty <= 0) continue;
                        offers.Add((oid, (uint)oqty));
                        qtyById[oid] = (uint)oqty;
                    }
                    if (offers.Count > 0)
                    {
                        var picks = new List<uint>();
                        if (choices is { Count: > 0 })
                        {
                            foreach (uint p in choices)
                            {
                                if (qtyById.ContainsKey(p) && picks.Count < allowed)
                                    picks.Add(p);
                            }
                        }
                        // Fallback if client didn't pass choices: pick the first 'allowed' offered entries
                        int oi = 0;
                        while (picks.Count < allowed)
                            picks.Add(offers[oi++ % offers.Count].Id);

                        foreach (uint pick in picks)
                            DarkovHub.GrantRewardItem(profile, pick, qtyById[pick] * count, changedSlots, changedMoney, grantMain, drops);
                        return;
                    }
                }
            }

            // Direct item (Darkov currency 304xxxx, expansion 338xxxx, Darkov consumable/material, cosmetic 323xxxx/413xxxx, or main item < 3000000)
            DarkovHub.GrantRewardItem(profile, cfg, count, changedSlots, changedMoney, grantMain, drops);
        }

        // ---- 56 Season Tasks (EsSeasonTaskData) + 6 Stage Milestones (EsSeasonTaskStageData) (Type 76 / Counter 92) --------------------------------

        private uint EvaluateTaskProgress(uint uid, DarkovProfile profile, uint taskId)
        {
            bool QuestDone(uint qid) => profile.Quests.TryGetValue(qid, out DQuest? q) && q.Claimed;
            int TechAtLeast(uint minLv) => profile.TechLevels.Values.Count(lv => lv >= minLv);
            int WeaponTierCount(uint minStar, uint minLv) => profile.Heroes.Count(h =>
            {
                uint star = h.WeaponStar;
                if (star == 0 && RawTables.ById("EsWeaponStarData").TryGetValue(h.WeaponCfg, out PbMsg? sr))
                    star = (uint)sr.U(2);
                return star > minStar || (star == minStar && h.WeaponLevel >= minLv);
            });
            uint CountItems(Func<uint, bool> match)
            {
                long total = 0;
                foreach (DItem? it in profile.Bag.Concat(profile.Stash).Concat(profile.SafeBox).Concat(profile.AttachmentStorage))
                    if (it is not null && match(it.Cfg)) total += it.Count;
                // Also count gallery unlocks so already-used/sold units still count at least 1 each
                uint galleryHits = (uint)profile.GalleryItems.Count(match);
                return (uint)Math.Max(total, galleryHits);
            }
            uint CountModsRarity(uint minRarity)
            {
                var itemsTbl = RawTables.ById("ItemData");
                uint owned = 0;
                foreach (DItem? it in profile.Bag.Concat(profile.Stash).Concat(profile.SafeBox).Concat(profile.AttachmentStorage).Concat(profile.Heroes.SelectMany(h => h.Attachments)))
                {
                    if (it is null || !DarkovTables.IsWeaponMod(it.Cfg)) continue;
                    if (itemsTbl.TryGetValue(it.Cfg, out PbMsg? r) && r.U(9) >= minRarity)
                        owned++;
                }
                uint tracked = minRarity switch
                {
                    2 => profile.ModsLootedR2,
                    3 => profile.ModsLootedR3,
                    4 => profile.ModsLootedR4,
                    _ => profile.ModsLootedR5,
                };
                return Math.Max(owned, tracked);
            }

            return taskId switch
            {
                // Stage 101
                10101 => profile.AccountLevel(),
                10102 => (QuestDone(1111) || QuestDone(21111)) ? 1u : 0u,
                10103 => profile.TotalExtractedValue,
                10104 => profile.TotalContainersOpened,
                10105 => (QuestDone(2006) || profile.ClaimedTrainRewards.Contains(2006) || (profile.Stages.TryGetValue(2006, out DExplore? st2006) && st2006.Extractions > 0)) ? 1u : 0u,
                10106 => profile.WorldLevel,
                // Stage 102
                10201 => profile.TotalRepairs,
                10202 => (uint)WeaponTierCount(1, 1),
                10203 => (uint)WeaponTierCount(1, 2),
                10204 => CountModsRarity(2),
                10205 => (profile.Heroes.Any(h => h.HeroId == 1056) || (accountService.GetByUid(uid)?.Guns.Any(g => g.GunId == 1056) ?? false)) ? 1u : 0u,
                10206 => (uint)profile.SeasonTalents.Count(kv => kv.Value > 0),
                10207 => (uint)TechAtLeast(2),
                10208 => Math.Max(profile.TotalStoreBuys, (uint)profile.Bought.Values.Sum(v => (long)v)),
                10209 => profile.AccountLevel(),
                10210 => profile.WorldLevel,
                // Stage 103
                10301 => QuestDone(1308) ? 1u : 0u,
                10302 => profile.TotalCrafts,
                10303 => profile.AccountLevel(),
                10304 => (uint)TechAtLeast(3),
                10305 => (uint)WeaponTierCount(2, 3),
                10306 => (uint)WeaponTierCount(2, 1),
                10307 => CountItems(c => c is 3191001 or 3191002 or 3191003),
                10308 => CountModsRarity(3),
                10309 => profile.WorldLevel,
                // Stage 104
                10401 => QuestDone(1406) ? 1u : 0u,
                10402 => (uint)profile.SeasonTalents.Count(kv => kv.Value > 0),
                10403 => (uint)TechAtLeast(8),
                10404 => QuestDone(1221) ? 1u : 0u,
                10405 => profile.HeroDepthKills.GetValueOrDefault(1009u),
                10406 => profile.TotalExtractedValue,
                10407 => profile.TotalMedicalCrafts,
                10408 => (uint)WeaponTierCount(3, 1),
                10409 => profile.AccountLevel(),
                10410 => profile.WorldLevel,
                // Stage 105
                10501 => QuestDone(1411) ? 1u : 0u,
                10502 => (uint)WeaponTierCount(3, 5),
                10503 => profile.HeroDepthKills.GetValueOrDefault(1056u),
                10504 => (uint)WeaponTierCount(3, 1),
                10505 => profile.TotalContainersOpened,
                10506 => CountItems(c => c is 3191004 or 3191005 or 3191006),
                10507 => CountModsRarity(4),
                10508 => profile.Depth5SheepLizardKills,
                10509 => QuestDone(1436) ? 1u : 0u,
                10510 => (uint)TechAtLeast(10),
                10511 => profile.AccountLevel(),
                10512 => profile.WorldLevel,
                // Stage 106
                10601 => (uint)WeaponTierCount(3, 5),
                10602 => (profile.UnlockedExclusiveWeapons.Contains(1056001)
                       || profile.Heroes.Any(h => h.WeaponCfg == 1056001)
                       || profile.Stash.Concat(profile.Bag).Any(i => i is not null && i.Cfg == 1056001)) ? 1u : 0u,
                10604 => profile.TotalExtractedValue,
                10605 => profile.TotalContainersOpened,
                10606 => profile.TotalCrafts,
                10607 => (uint)profile.SeasonTalents.Values.Sum(v => (long)v),
                10608 => (uint)TechAtLeast(12),
                10609 => profile.HeroDepthKills.GetValueOrDefault(1015u),
                10610 => CountModsRarity(5),
                _ => 0u,
            };
        }

        public CommonQuestCounters Counters(uint uid)
        {
            DarkovBattlepassState state = Load(uid);
            DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
            var counters = new CommonQuestCounters { Type = CommonQuestCounters.Types.Type.DarkovSeason };

            var claimedByStage = new Dictionary<uint, uint>();
            foreach (PbMsg row in RawTables.Rows("EsSeasonTaskData"))
            {
                uint tid = (uint)row.U(1);
                uint stageId = (uint)row.U(2);
                uint goal = (uint)Math.Max(1, row.U(6));
                uint prog = Math.Min(goal, EvaluateTaskProgress(uid, profile, tid));
                bool claimed = state.ClaimedSeasonTasks.Contains(tid);
                counters.JGOJBNHMJJH[tid] = claimed ? goal : prog;
                if (claimed || prog >= goal)
                    counters.Rewards[tid] = claimed;
                if (claimed)
                    claimedByStage[stageId] = claimedByStage.GetValueOrDefault(stageId) + 1;
            }

            foreach (PbMsg sRow in RawTables.Rows("EsSeasonTaskStageData"))
            {
                uint sid = (uint)sRow.U(1);
                uint need = (uint)Math.Max(1, sRow.U(7));
                bool claimed = state.ClaimedSeasonStages.Contains(sid);
                if (claimed || claimedByStage.GetValueOrDefault(sid) >= need)
                    counters.PhaseRewards[sid] = claimed;
            }
            return counters;
        }

        public IReadOnlyList<SC_PlayerStatusCounterSync> CounterSyncs(uint uid)
        {
            DarkovBattlepassState state = Load(uid);
            DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
            var byNum = new Dictionary<uint, List<uint>>();
            foreach (PbMsg row in RawTables.Rows("EsSeasonTaskData"))
            {
                uint tid = (uint)row.U(1);
                uint goal = (uint)Math.Max(1, row.U(6));
                uint prog = state.ClaimedSeasonTasks.Contains(tid) ? goal : Math.Min(goal, EvaluateTaskProgress(uid, profile, tid));
                if (!byNum.TryGetValue(prog, out var list))
                    byNum[prog] = list = [];
                list.Add(tid);
            }

            var syncs = new List<SC_PlayerStatusCounterSync>();
            foreach ((uint num, List<uint> ids) in byNum)
            {
                var sync = new SC_PlayerStatusCounterSync { Num = num };
                foreach (uint tid in ids)
                    sync.Watchers.Add(new PELLFAAPKOL { SystemId = CounterSystemDarkovSeason, UniqueId = tid });
                syncs.Add(sync);
            }
            return syncs;
        }

        public List<uint> ClaimSeasonTasks(uint uid, IEnumerable<uint> taskIds, List<IMessage> messages, out List<(ushort, byte[])> extraRaw)
        {
            extraRaw = [];
            DarkovBattlepassState state = Load(uid);
            DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
            var tbl = RawTables.ById("EsSeasonTaskData");
            var claimed = new List<uint>();

            foreach (uint tid in taskIds.Distinct())
            {
                if (state.ClaimedSeasonTasks.Contains(tid) || !tbl.TryGetValue(tid, out PbMsg? row))
                    continue;
                uint goal = (uint)Math.Max(1, row.U(6));
                if (EvaluateTaskProgress(uid, profile, tid) < goal)
                    continue;

                uint lvBefore = CurrentLevel(uid);
                bool prevSuppress = suppressLiveLvUp;
                suppressLiveLvUp = true;
                try
                {
                    foreach (PbMsg rew in row.Msgs(7))
                    {
                        uint cfg = (uint)rew.U(1), cnt = (uint)rew.U(2);
                        if (cfg == 0 || cnt == 0) continue;
                        rewardService.Grant(uid, cfg, (int)cnt, messages);
                    }
                }
                finally { suppressLiveLvUp = prevSuppress; }
                state.ClaimedSeasonTasks.Add(tid);
                claimed.Add(tid);
                extraRaw.Add((MsgScLvUp, BuildLvUpPayload(uid, lvBefore)));
            }

            if (claimed.Count > 0)
            {
                Save(uid, state);
                Log.Information("Darkov season tasks [{Tasks}] claimed for account {Uid}.", string.Join(",", claimed), uid);
            }
            return claimed;
        }

        public List<uint> ClaimSeasonStages(uint uid, IEnumerable<uint> stageIds, List<IMessage> messages)
        {
            DarkovBattlepassState state = Load(uid);
            var stageTbl = RawTables.ById("EsSeasonTaskStageData");
            var taskTbl = RawTables.Rows("EsSeasonTaskData");
            var claimed = new List<uint>();

            foreach (uint sid in stageIds.Distinct())
            {
                if (state.ClaimedSeasonStages.Contains(sid) || !stageTbl.TryGetValue(sid, out PbMsg? row))
                    continue;
                uint need = (uint)Math.Max(1, row.U(7));
                uint doneInStage = (uint)taskTbl.Count(r => r.U(2) == sid && state.ClaimedSeasonTasks.Contains((uint)r.U(1)));
                if (doneInStage < need)
                    continue;

                foreach (PbMsg rew in row.Msgs(8))
                {
                    uint cfg = (uint)rew.U(1), cnt = (uint)rew.U(2);
                    if (cfg == 0 || cnt == 0) continue;
                    rewardService.Grant(uid, cfg, (int)cnt, messages);
                }
                state.ClaimedSeasonStages.Add(sid);
                claimed.Add(sid);
            }

            if (claimed.Count > 0)
            {
                Save(uid, state);
                Log.Information("Darkov season stage rewards [{Stages}] claimed for account {Uid}.", string.Join(",", claimed), uid);
            }
            return claimed;
        }

        public void PushTaskSync(Connection connection, uint uid)
        {
            var list = new List<IMessage> { new SC_CommonQuestCountUpdate { Counters = Counters(uid) } };
            list.AddRange(CounterSyncs(uid));
            connection.SendAutoEncrypted(list.ToArray());
        }
    }

    /// <summary>Raw packet handler for Client 4.0 <c>BattlepassCommon</c> RPCs (12350/12352/12358 -> Darkov 荒途札记 season 230001).</summary>
    public sealed class BattlepassCommonRawHandler(IDarkovSeasonService darkovSeason) : IRawPacketHandler
    {
        public bool TryHandle(Connection connection, ushort rawMsgId, byte[] payload)
        {
            if (rawMsgId is not (DarkovSeasonService.MsgCsGetInfo or DarkovSeasonService.MsgCsGetReward or DarkovSeasonService.MsgCsFirstIn))
                return false;
            if (connection.Account is null)
                return false;

            uint uid = connection.Account.Uid;
            PbMsg req = PbMsg.Parse(payload);
            switch (rawMsgId)
            {
                case DarkovSeasonService.MsgCsGetInfo:
                    connection.SendRawPacketsWith([(DarkovSeasonService.MsgScGetInfo, darkovSeason.BuildInfoPayload(uid))]);
                    return true;

                case DarkovSeasonService.MsgCsFirstIn:
                {
                    uint seasonId = (uint)req.U(1);
                    var pkts = darkovSeason.HandleFirstIn(uid, seasonId);
                    connection.SendRawPacketsWith(pkts);
                    return true;
                }

                case DarkovSeasonService.MsgCsGetReward:
                {
                    var (raw, main, granted) = darkovSeason.HandleClaimReward(uid, req);
                    if (!granted)
                    {
                        uint rewardType = (uint)req.U(4);
                        connection.Refuse((Common.Protocol.MsgId)rawMsgId, rewardType == 2 ? HNINDAOJCKP.BattlepassAllGeted : HNINDAOJCKP.BattlepassGeted);
                        return true;
                    }
                    connection.SendRawPacketsWith(raw, main.ToArray());
                    return true;
                }
            }
            return false;
        }
    }
}
