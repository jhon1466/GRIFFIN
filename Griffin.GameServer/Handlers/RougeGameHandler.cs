using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    /// <summary>Rouge2 (RougeGame / 烬墟轶闻, plan 600004) requests, played by <see cref="Rouge2Service"/>.</summary>
    public sealed class RougeGameHandler(IRouge2Service rouge2) : RougeGameHandlerBase
    {
        public override void HandleRougeGameInfo(CS_RougeGameInfo request, Connection connection)
        {
            if (connection.Account is null)
                return;
            CCIBDHDDGCD? run = rouge2.Run(connection.Account.Uid, request.PlanId);
            // Official capture [0005]/[1192]: when no run is active, send ONLY { PlanId } (no empty DMANPLMCCPG).
            if (run is null)
                connection.Send(new SC_RougeGameInfo { PlanId = request.PlanId });
            else
                connection.Send(new SC_RougeGameInfo { PlanId = request.PlanId, DMANPLMCCPG = run });
        }

        public override void HandleRougeGameOpening(CS_RougeGameOpening request, Connection connection)
        {
            if (connection.Account is null)
                return;
            var replies = new List<IMessage>();
            rouge2.Opening(connection.Account.Uid, request, replies);
            if (replies.Count > 0)
                connection.SendAutoEncrypted(replies.ToArray());
        }

        public override void HandleRougeGameNode(CS_RougeGameNode request, Connection connection)
        {
            if (connection.Account is null)
                return;
            var replies = new List<IMessage>();
            rouge2.Node(connection.Account.Uid, request, replies);
            if (replies.Count > 0)
                connection.SendAutoEncrypted(replies.ToArray());
        }

        public override void HandleRougeGameOption(CS_RougeGameOption request, Connection connection)
        {
            if (connection.Account is null)
                return;
            var replies = new List<IMessage>();
            rouge2.Option(connection.Account.Uid, request, replies);
            if (replies.Count > 0)
                connection.SendAutoEncrypted(replies.ToArray());
        }

        public override void HandleRougeGameNextLayer(CS_RougeGameNextLayer request, Connection connection)
        {
            if (connection.Account is null)
                return;
            var replies = new List<IMessage>();
            rouge2.NextLayer(connection.Account.Uid, request, replies);
            if (replies.Count > 0)
                connection.SendAutoEncrypted(replies.ToArray());
        }

        public override void HandleRougeGameMapLayer(CS_RougeGameMapLayer request, Connection connection)
        {
            if (connection.Account is not null)
                connection.Send(rouge2.MapLayer(connection.Account.Uid, request));
        }

        public override void HandleRougeGameCollectionReward(CS_RougeGameCollectionReward request, Connection connection)
        {
            if (connection.Account is null)
                return;
            var replies = new List<IMessage>();
            rouge2.ClaimCollectionReward(connection.Account.Uid, request, replies);
            if (replies.Count > 0)
                connection.SendAutoEncrypted(replies.ToArray());
        }
    }
}
