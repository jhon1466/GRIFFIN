using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    /// <summary>The exploration board of the guild war (拓界征途 V2, R-105): start, operations and the running-state query, see <see cref="GuildWarExploreService"/>.</summary>
    public sealed class GuildWarExploreHandler(IGuildWarExploreService explore, IGuildWarService war) : GuildWarExploreHandlerBase
    {
        private uint Season(uint requested) => requested != 0 ? requested : war.Plan()?.Id ?? 0;

        public override void HandleGuildWarExploreInfoV2(CS_GuildWarExploreInfoV2 request, Connection connection)
        {
            if (connection.Account is null)
                return;
            connection.Send(explore.Info(connection.Account.Uid, Season(request.EPCCANNLACO)));
        }

        public override void HandleGuildWarExploreStartV2(CS_GuildWarExploreStartV2 request, Connection connection)
        {
            if (connection.Account is null)
                return;
            List<IMessage> after = [];
            connection.Send(explore.Start(connection.Account.Uid, Season(request.EPCCANNLACO), request.AreaId, request.KIINPNOKMII, after));
            foreach (IMessage message in after)
                connection.Send(message);
        }

        public override void HandleGuildWarExploreOpV2(CS_GuildWarExploreOpV2 request, Connection connection)
        {
            if (connection.Account is null)
                return;
            List<SC_GuildWarExploreOpV2> replies = explore.Op(connection.Account.Uid, Season(request.EPCCANNLACO), request.Op ?? new COCFIHHCPFM());
            foreach (SC_GuildWarExploreOpV2 reply in replies)
                connection.Send(reply);
        }
    }
}
