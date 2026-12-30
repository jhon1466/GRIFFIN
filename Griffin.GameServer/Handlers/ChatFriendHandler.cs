using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    public sealed class ChatFriendHandler(IAccountStateService accountState) : ChatFriendHandlerBase
    {
        // These local conversation slots include the in-game chat used by the server's
        // command interface. Keep them visible even though this server has no other players.
        public override void HandleChatFriendList(CS_ChatFriendList request, Connection connection)
        {
            Chat EmptyConversation() => new()
            {
                CounterType = JCODPDKNMBI.CounterDefault,
                LastId = DPKCGBBDMAM.ResetNone,
                PJBOAGJCMKK = KCCBHFPHCPD.Default,
                AJNAPNNKIFC = false,
            };

            connection.Send(new SC_ChatFriendList
            {
                Friend = { EmptyConversation(), EmptyConversation(), EmptyConversation() },
            });

            // the lobby asks for the conversations once it is up: the free-server notice arrives once per account on first login
            if (connection.Account is not null && ChatHandler.PushFreeNotice(connection, accountState) is { } notice)
                connection.Send(new SC_Chat { Uid = ChatHandler.FreeNoticeSender, Message = notice });
        }
    }
}
