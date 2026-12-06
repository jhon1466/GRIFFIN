using Griffin.Common.Networking;
using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.Common.Table;
using Griffin.Database.Services;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// Character stories of the lobby (<c>LobbyGunStoryData</c>: 1 = story, 3 = character, 5 = story that must be claimed first,
    /// 10 = reward). Assumptions: the first story of every character is claimed as in the info this server has always sent,
    /// the others are claimable once, in order, for characters the account owns; the reward is granted once and stored in
    /// <c>lobby.stories</c>; the unlock by affection level is not evaluated.
    /// </summary>
    public sealed class LobbyCharacterHandler(
        IAccountStateService accountState,
        IAccountService accountService,
        ITableService tableService,
        IRewardService rewardService) : LobbyCharacterHandlerBase
    {
        private const string StateKey = "lobby.stories";
        private const string UnlockedKey = "lobby.stories.unlocked";

        /// <summary>The client announces that an affection story became available: it is stored so the info keeps it as unlocked.</summary>
        public override void HandleLobbyCharacterUnlockStory(CS_LobbyCharacterUnlockStory request, Connection connection)
        {
            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;
                List<uint> unlocked = accountState.Get<List<uint>>(uid, UnlockedKey) ?? [];
                if (tableService.GetTable<LobbyGunStoryData>().Any(r => TableFields.U(r, 1) == request.StoryId) && !unlocked.Contains(request.StoryId))
                {
                    unlocked.Add(request.StoryId);
                    accountState.Set(uid, UnlockedKey, unlocked);
                }
            }

            connection.Send(new SC_LobbyCharacterUnlockStory { StoryId = request.StoryId });
        }

        public override void HandleLobbyCharacterClaimReward(CS_LobbyCharacterClaimReward request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            IMessage? story = tableService.GetTable<LobbyGunStoryData>().FirstOrDefault(r => TableFields.U(r, 1) == request.StoryId);
            if (story is null)
            {
                connection.Refuse(MsgId.MsgCsLobbyCharacterClaimReward, HNINDAOJCKP.StoryConfigNotFound);
                return;
            }

            List<uint> claimed = accountState.Get<List<uint>>(uid, StateKey) ?? [];
            uint previous = TableFields.U(story, 5);
            bool PreviousClaimed() => previous == 0 || claimed.Contains(previous) || IsFirstStory(previous);
            if (claimed.Contains(request.StoryId) || IsFirstStory(request.StoryId))
            {
                connection.Refuse(MsgId.MsgCsLobbyCharacterClaimReward, HNINDAOJCKP.LobbyStoryClaimed);
                return;
            }

            if (!PreviousClaimed() || accountService.GetByUid(uid)?.Guns.Any(g => g.GunId == TableFields.U(story, 3)) != true)
            {
                connection.Refuse(MsgId.MsgCsLobbyCharacterClaimReward, HNINDAOJCKP.StoryLocked);
                return;
            }

            List<IMessage> messages = [];
            foreach ((uint item, uint count) in TableFields.Map(story, 10))
                rewardService.Grant(uid, item, (int)count, messages);

            claimed.Add(request.StoryId);
            accountState.Set(uid, StateKey, claimed);
            messages.Add(new SC_LobbyCharacterClaimReward { StoryId = request.StoryId });
            connection.SendAutoEncrypted(messages.ToArray());
        }

        /// <summary>The first stories this server has always announced as done (characters up to 1078). A newer character (e.g. 1088) is not in
        /// it: its first story comes unlocked (false) and must be claimable; it was refused as "already claimed" (-18025) because every id ending
        /// in 0301 counted as done, and the story screen went black on the next try (A-295).</summary>
        private static readonly HashSet<uint> DoneFirstStories = [10010301, 10080301, 10090301, 10130301, 10150301, 10170301, 10210301, 10220301, 10230301, 10240301, 10250301, 10260301, 10270301, 10280301, 10290301, 10320301, 10330301, 10340301, 10350301, 10360301, 10370301, 10380301, 10390301, 10400301, 10410301, 10420301, 10430301, 10440301, 10450301, 10470301, 10480301, 10490301, 10500301, 10510301, 10520301, 10530301, 10540301, 10550301, 10560301, 10570301, 10580301, 10590301, 10600301, 10610301, 10620301, 10630301, 10640301, 10650301, 10660301, 10670301, 10680301, 10690301, 10700301, 10710301, 10720301, 10730301, 10740301, 10750301, 10760301, 10770301, 10780301];

        private static bool IsFirstStory(uint story) => DoneFirstStories.Contains(story);


        public override void HandleLobbyCharacterInfo(CS_LobbyCharacterInfo request, Connection connection)
        {
            SC_LobbyCharacterInfo info = new();
            foreach (uint story in DoneFirstStories)
                info.ALPKEDLGCBP[story] = true;

            // stories claimed on this server are announced like the ones of the original state; the ones unlocked (LobbyCharacterUnlockStory)
            // and not claimed yet are announced with false (the client reads true = claimed, false = unlocked)
            if (connection.Account is not null)
            {
                foreach (uint story in accountState.Get<List<uint>>(connection.Account.Uid, UnlockedKey) ?? [])
                    info.ALPKEDLGCBP.TryAdd(story, false);
                foreach (uint story in accountState.Get<List<uint>>(connection.Account.Uid, StateKey) ?? [])
                    info.ALPKEDLGCBP[story] = true;
            }

            connection.Send(info);
        }
    }
}
