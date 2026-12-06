using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// Name card gameplay slots: <c>SetNameCardGameplaySlots</c> (stored by <see cref="PreferenceResponder"/>) is what the options query
    /// returns as the selected slots. ASSUMPTION: the list of selectable gameplays (field 1) is empty because the server keeps none.
    /// </summary>
    public sealed class QueryNameCardHandler(IAccountStateService accountState) : QueryNameCardHandlerBase
    {
        public override void HandleQueryNameCardGameplayOptions(CS_QueryNameCardGameplayOptions request, Connection connection)
        {
            SC_QueryNameCardGameplayOptions reply = new();
            if (connection.Account is not null
                && PreferenceResponder.Recall<CS_SetNameCardGameplaySlots>(accountState, connection.Account.Uid, "SetNameCardGameplaySlots") is { } slots)
                reply.GPDFKEMELKI.AddRange(slots.GPDFKEMELKI);
            connection.Send(reply);
        }

        /// <summary>The collection slots chosen for one category of the name card (field 1); empty if none were set. ASSUMPTION: the selectable
        /// options (field 2) stay empty, the client lists what the collection index holds. Before, the request had no handler and got an empty
        /// reply, so the profile showed no slots after saving (A-293).</summary>
        public override void HandleQueryNameCardCollectionOptions(CS_QueryNameCardCollectionOptions request, Connection connection)
        {
            SC_QueryNameCardCollectionOptions reply = new() { IMABPMACCPJ = request.IMABPMACCPJ };
            if (connection.Account is not null
                && NameCardHandler.CollectionSlots(accountState, connection.Account.Uid).TryGetValue((int)request.IMABPMACCPJ, out List<uint>? slots))
                reply.NNIHIEBCAGA.AddRange(slots);
            connection.Send(reply);
        }
    }

    /// <summary>Name card collection slots, kept per category: the preference store only kept the LAST request, so saving the frames lost the
    /// titles that were saved before (A-293).</summary>
    public sealed class NameCardHandler(IAccountStateService accountState) : NameCardHandlerBase
    {
        internal const string SlotsKey = "namecard.collection";

        internal static Dictionary<int, List<uint>> CollectionSlots(IAccountStateService state, uint uid) =>
            state.Get<Dictionary<int, List<uint>>>(uid, SlotsKey) ?? [];

        public override void HandleSetNameCardCollectionSlots(CS_SetNameCardCollectionSlots request, Connection connection)
        {
            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;
                lock (AccountLock.For(uid))
                {
                    Dictionary<int, List<uint>> all = CollectionSlots(accountState, uid);
                    all[(int)request.IMABPMACCPJ] = [.. request.NNIHIEBCAGA];
                    accountState.Set(uid, SlotsKey, all);
                }
            }

            SC_SetNameCardCollectionSlots reply = new() { IMABPMACCPJ = request.IMABPMACCPJ };
            reply.NNIHIEBCAGA.AddRange(request.NNIHIEBCAGA);
            connection.Send(reply);
        }
    }
}
