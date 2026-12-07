using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    public sealed class OutfitCollectionHandler : OutfitCollectionHandlerBase
    {
        public override void HandleOutfitCollectionInfo(CS_OutfitCollectionInfo request, Connection connection)
        {
            bool fresh = FreshStartOptions.IsEnabled;
            connection.Send(new SC_OutfitCollectionInfo
            {
                MPBPMJOCFFM = new IDDNGKGGPCB
                {
                    DEGNALHNOMI = fresh ? 0u : 2294u,
                    JBDNIBGJKNO = fresh ? 0u : 2294u,
                    BDJAJPIEIHJ = fresh ? 0u : 21u,
                },
            });
        }

        public override void HandleOutfitCollectionConfirmScore(CS_OutfitCollectionConfirmScore request, Connection connection)
        {
            connection.Send(new SC_OutfitCollectionConfirmScore()
            {
                HGJIGJJOMNG = FreshStartOptions.IsEnabled ? 0u : 999999u
            });
        }

        public override void HandleOutfitCollectionLevelReward(CS_OutfitCollectionLevelReward request, Connection connection)
        {
            connection.Send(new SC_OutfitCollectionLevelReward()
            {
                Level = FreshStartOptions.IsEnabled ? 0u : 999999u
            });
        }
    }
}
