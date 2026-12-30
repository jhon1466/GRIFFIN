using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    public sealed class SyncHandler(ILobbyCookingService cooking) : SyncHandlerBase
    {
        public override void HandleSync(CS_Sync request, Connection connection)
        {
            long now = connection.GameClockSeconds();
            connection.Send(new SC_Sync { Timestamp = now, ActiveTime = 0 });

            // The PC menu can stay open across 05:00 without requesting a new panel.
            if (connection.Account is { } account && CafeSession.ExpireDrink(connection, now))
                connection.Send(cooking.CafeInfo(account.Uid, now));
        }
    }
}
