using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Google.Protobuf;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    public sealed class NewbeeQuestHandler(INewbeeQuestService newbee) : NewbeeQuestHandlerBase
    {
        // "Legal coordination" (69998): phase opened, start, chests taken and main reward (see NewbeeQuestService); the tasks follow as counters
        public override void HandleGetNewbeeQuestV2(CS_GetNewbeeQuestV2 request, Connection connection)
        {
            if (connection.Account is null)
                return;
            long now = connection.GameClockSeconds();
            connection.SendAutoEncrypted<IMessage>(
                newbee.Info(connection.Account.Uid, now),
                new SC_CommonQuestCountUpdate { Counters = newbee.Counters(connection.Account.Uid, now) });
        }
    }
}
