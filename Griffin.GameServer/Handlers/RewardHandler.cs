using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.Common.Table;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// Reward claims that the protocol groups in one handler base. Battle pass levels are claimed here (the rules are in
    /// <see cref="IBattlepassService"/>); each claim is granted once and answered with the item updates and then the reply.
    /// </summary>
    public sealed class RewardHandler(IBattlepassService battlepass, IExThemeService exThemes, ITableService tableService, IEventOverrideService eventOverrides,
        IAccountStateService accountState, IRewardService rewardService, GuildHandler guild, TreasureHandler treasure) : RewardHandlerBase
    {
        public override void HandleUnlockAdvancedReward(CS_UnlockAdvancedReward request, Connection connection) =>
            treasure.BuyAdvanced(request, connection);

        // the individual score rewards of the guild battle (R-80)
        public override void HandleGainIndividualScoreReward(CS_GainIndividualScoreReward request, Connection connection) =>
            guild.GainIndividualScoreReward(request, connection);

        // row / column / full-card rewards of the treasure bingo card (rules in Bingo, BingoHandler.cs)
        public override void HandleTakeBingoExtraReward(CS_TakeBingoExtraReward request, Connection connection) =>
            Bingo.TakeExtraReward(request, connection, tableService, eventOverrides, accountState, rewardService);

        // The elite doll picked after 260 standard pulls (GachaOptional), once per account.
        public override void HandleGetGachaOptionalReward(CS_GetGachaOptionalReward request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            if (GachaOptional.Claimed(accountState, uid) || !GachaOptional.IsSelectable(tableService, request.Id)
                || GachaOptional.StandardPulls(accountState, tableService, uid) < GachaOptional.PullsNeeded)
            {
                connection.Refuse(MsgId.MsgCsGetGachaOptionalReward, HNINDAOJCKP.GachaOptionCannotGet);
                return;
            }
            accountState.Set(uid, GachaOptional.ClaimedKey, true);
            List<IMessage> bundle = [];
            rewardService.Grant(uid, request.Id, 1, bundle);
            connection.SendAutoEncrypted([new SC_GetGachaOptionalReward { Id = request.Id }, .. bundle]);
        }

        /// <summary>Picks the reward of an EX combat theme (see <see cref="ExHandler"/>), once per theme.</summary>
        public override void HandleExPickThemeReward(CS_ExPickThemeReward request, Connection connection)
        {
            if (connection.Account is null)
                return;

            List<IMessage> messages = [];
            Dictionary<uint, uint>? rewards = exThemes.Pick(connection.Account.Uid, request.ThemeId, messages);
            if (rewards is null)
            {
                connection.Refuse(MsgId.MsgCsExPickThemeReward, HNINDAOJCKP.ItemConfigNotExist);
                return;
            }

            SC_ExPickThemeReward reply = new();
            foreach ((uint item, uint count) in rewards)
                reply.Rewards[item] = count;
            messages.Add(reply);
            connection.SendAutoEncrypted(messages.ToArray());
        }

        public override void HandleGetBattlepassReward(CS_GetBattlepassReward request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            List<IMessage> messages = [];
            using RewardDrops drops = RewardDrops.Begin();
            uint claimedLevel = request.RewardLevel;
            bool granted = request.RewardType == BpRewardGetType.GetTypeExtra
                ? battlepass.ClaimExtra(uid, messages) > 0
                : battlepass.Claim(uid, request.RewardLevel,
                    // 一键领取 (GetTypeAll) takes both rows the player has; the client sends it as type Base even with the advanced pass, so only
                    // the free row was paid (R-117)
                    request.RewardType == BpRewardGetType.GetTypeAll ? BattlepassType.None : request.Type, messages, out claimedLevel,
                    request.OOHCIIFGABF.ToDictionary(p => p.Key, p => (IReadOnlyList<uint>)p.Value.LFBPBCHGCIH.ToList()),
                    request.EDKCBGOCEGB.ToDictionary(p => p.Key, p => (IReadOnlyList<uint>)p.Value.LFBPBCHGCIH.ToList()));
            if (!granted)
            {
                connection.Refuse(MsgId.MsgCsGetBattlepassReward, request.RewardType == BpRewardGetType.GetTypeExtra ? HNINDAOJCKP.BattlepassAllGeted : HNINDAOJCKP.BattlepassGeted);
                return;
            }

            drops.Finish(messages);   // the "obtained" window and live counts (A-206)
            messages.Add(new SC_GetBattlepassReward
            {
                Type = request.Type,
                // the official reply carries the highest level claimed (capture: 一键领取 answered reward_level 6, then 8); with 0 the client
                // marked nothing and kept every level red, "奖励已领取" on the next try (R-114)
                RewardLevel = request.RewardType == BpRewardGetType.GetTypeExtra ? request.RewardLevel : claimedLevel,
                LeftRewardNum = battlepass.Build(uid).LeftRewardNum,
                RewardType = request.RewardType,
            });
            // and the whole pass again, so the client marks both rows of every level paid whatever the type of the answer (R-117)
            messages.Add(new SC_GetBattlepassInfo { Battlepass = battlepass.Build(uid) });
            connection.SendAutoEncrypted(ClaimBatch.Order(messages, FMMNODBGEJC.BattlepassReward, m => m is SC_GetBattlepassReward or SC_GetBattlepassInfo));
        }

        // Adjutant reward pick: the server keeps no adjutant reward pool, so the pick is confirmed and nothing is granted.
        public override void HandleAssistantRewardPick(CS_AssistantRewardPick request, Connection connection) =>
            connection.Send(new SC_AssistantRewardPick());
    }
}
