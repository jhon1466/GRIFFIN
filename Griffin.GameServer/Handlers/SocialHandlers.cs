using Google.Protobuf;
using Griffin.Common.Packets;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// The profile of another player (CS_OtherUserDisplayBoard, R-84), like the official answer of the capture: the uid, true (the player
    /// exists) and their card with the User data, level, last login and name.
    /// </summary>
    public sealed class OtherUserHandler(IGuildService guilds, Griffin.Database.Services.IAccountService accounts, IPlayerLevelService playerLevel,
        IAccountStateService accountState) : OtherUserHandlerBase
    {
        public override void HandleOtherUserDisplayBoard(CS_OtherUserDisplayBoard request, Connection connection)
        {
            SC_OtherUserDisplayBoard reply = new() { Uid = request.Uid };
            if (request.Uid <= uint.MaxValue && accounts.GetByUid((uint)request.Uid) is { } account)
            {
                User user = guilds.BuildUser(account.Uid);
                reply.DKDGKJJMFJH = true;
                reply.OANKLPINLFB = new IPMBHDNIJAG.Types.HNNCLKHPLDN
                {
                    User = guilds.Binary(account.Uid),
                    GAACAOPBGKO = NameCardHandler.EquippedLobby(accountState, account.Uid),
                    Uid = account.Uid,
                    Level = playerLevel.GetLevel(account.Uid),
                    LoginTime = user.Status?.LoginTime ?? 0,
                    Name = user.Name,
                    NewMedal = { user.NewMedal },
                    AchievementNum = { user.AchievementNum },
                };
            }
            connection.Send(reply);
        }
    }

    /// <summary>
    /// 朋友圈 moments (R-84): a player's good gacha pulls (rank 5) are shown to their friends for three days, each one blessed once by every
    /// friend (op_send). Content = the item pulled (LFPOLPDFKFB.lottery_item_id), as in the official capture.
    /// </summary>
    public sealed class MomentService(IAccountStateService accountState) : IMomentService
    {
        private const string OwnKey = "social.moments.v1";
        private const string BlessedKey = "social.moments.blessed.v1";
        private const string FriendsKey = "social.friends.v1";
        private const long Life = 3 * 86400;

        public sealed class Moment
        {
            public ulong Id { get; set; }
            public uint Item { get; set; }
            public long Time { get; set; }
        }

        public void AddPull(uint uid, uint item)
        {
            List<Moment> own = accountState.Get<List<Moment>>(uid, OwnKey) ?? [];
            long now = GuildService.Now();
            own.RemoveAll(m => m.Time < now - Life);
            own.Add(new Moment { Id = ((ulong)uid << 32) | (uint)(now & 0xFFFFFFF) * 16 + (uint)own.Count % 16, Item = item, Time = now });
            accountState.Set(uid, OwnKey, own);
        }

        public List<GJOMFOACDKM> Feed(uint uid, IGuildService guilds)
        {
            HashSet<ulong> blessed = accountState.Get<HashSet<ulong>>(uid, BlessedKey) ?? [];
            long now = GuildService.Now();
            List<GJOMFOACDKM> feed = [];
            foreach (ulong friend in accountState.Get<List<ulong>>(uid, FriendsKey) ?? [])
            {
                if (friend > uint.MaxValue)
                    continue;
                User user = guilds.BuildUser((uint)friend);
                foreach (Moment moment in accountState.Get<List<Moment>>((uint)friend, OwnKey) ?? [])
                    if (moment.Time >= now - Life)
                        feed.Add(new GJOMFOACDKM
                        {
                            OMDLDJLPBBF = new EEGEPCJLGAK
                            {
                                JEHNONBAMEO = moment.Id, Uid = friend, Name = user.Name, Portrait = user.Portrait, PortraitFrame = user.PortraitFrame,
                                Timestamp = moment.Time, JDABIBIJPHP = new LFPOLPDFKFB { LotteryItemId = moment.Item }, Sex = user.Sex,
                            },
                            Op = blessed.Contains(moment.Id) ? GJOMFOACDKM.Types.DJPFHMKCKOA.OpSend : GJOMFOACDKM.Types.DJPFHMKCKOA.OpNone,
                        });
            }
            return feed.OrderByDescending(m => m.OMDLDJLPBBF.Timestamp).ToList();
        }

        public uint Bless(uint uid, IEnumerable<ulong> ids)
        {
            HashSet<ulong> blessed = accountState.Get<HashSet<ulong>>(uid, BlessedKey) ?? [];
            uint count = (uint)ids.Count(blessed.Add);
            if (count > 0)
                accountState.Set(uid, BlessedKey, blessed);
            return count;
        }
    }

    public interface IMomentService : IGameService
    {
        void AddPull(uint uid, uint item);
        List<GJOMFOACDKM> Feed(uint uid, IGuildService guilds);
        uint Bless(uint uid, IEnumerable<ulong> ids);
    }

    public sealed class MomentHandler(IMomentService moments, IGuildService guilds) : MomentHandlerBase
    {
        public override void HandleMomentFetch(CS_MomentFetch request, Connection connection)
        {
            SC_MomentFetch reply = new();
            if (connection.Account is not null)
                reply.KCMDKLFKKGM.AddRange(moments.Feed(connection.Account.Uid, guilds));
            connection.Send(reply);
        }
    }

    public sealed class MomentBlessHandler(IMomentService moments, IGuildService guilds) : MomentBlessHandlerBase
    {
        public override void HandleMomentBlessAll(CS_MomentBlessAll request, Connection connection)
        {
            SC_MomentBlessAll reply = new();
            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;
                reply.IEKMOJNONDP = moments.Bless(uid, moments.Feed(uid, guilds).Select(m => m.OMDLDJLPBBF.JEHNONBAMEO));
                reply.KCMDKLFKKGM.AddRange(moments.Feed(uid, guilds));
            }
            connection.Send(reply);
        }

        public override void HandleMomentBless(CS_MomentBless request, Connection connection)
        {
            SC_MomentBless reply = new();
            if (connection.Account is not null)
                reply.IEKMOJNONDP = moments.Bless(connection.Account.Uid, [request.JEHNONBAMEO]);
            connection.Send(reply);
        }
    }

    /// <summary>CS_FriendSettingInfo (10650, new in client 4.0.5171): the official server answers {1: 1} (capture).</summary>
    public sealed class FriendSettingRawHandler : IRawPacketHandler
    {
        public bool TryHandle(Connection connection, ushort rawMsgId, byte[] payload)
        {
            if (rawMsgId != 10650)
                return false;
            connection.SendRawPacket(10651, [0x08, 0x01]);
            return true;
        }
    }
}
