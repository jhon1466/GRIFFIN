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
        /// <summary>
        /// The gameplays the name card can show (official capture): one entry per gameplay 1..6, each {1: id, 2: {id: its numbers}}, then the
        /// chosen slots. The numbers of each gameplay are not kept by this server yet, so every entry carries an empty block (the official one
        /// does the same for a gameplay the player has not played).
        /// </summary>
        public override void HandleQueryNameCardGameplayOptions(CS_QueryNameCardGameplayOptions request, Connection connection)
        {
            using MemoryStream body = new();
            Google.Protobuf.CodedOutputStream o = new(body);
            for (int id = 1; id <= 6; id++)
            {
                using MemoryStream entry = new();
                Google.Protobuf.CodedOutputStream e = new(entry);
                e.WriteTag(1, Google.Protobuf.WireFormat.WireType.Varint); e.WriteUInt32((uint)id);
                e.WriteTag(2, Google.Protobuf.WireFormat.WireType.LengthDelimited);
                e.WriteBytes(Google.Protobuf.ByteString.CopyFrom([(byte)((id << 3) | 2), 0]));
                e.Flush();
                o.WriteTag(1, Google.Protobuf.WireFormat.WireType.LengthDelimited);
                o.WriteBytes(Google.Protobuf.ByteString.CopyFrom(entry.ToArray()));
            }
            if (connection.Account is not null
                && PreferenceResponder.Recall<CS_SetNameCardGameplaySlots>(accountState, connection.Account.Uid, "SetNameCardGameplaySlots") is { } slots
                && slots.GPDFKEMELKI.Count > 0)
            {
                using MemoryStream packed = new();
                Google.Protobuf.CodedOutputStream pk = new(packed);
                foreach (uint slot in slots.GPDFKEMELKI)
                    pk.WriteUInt32(slot);
                pk.Flush();
                o.WriteTag(2, Google.Protobuf.WireFormat.WireType.LengthDelimited);
                o.WriteBytes(Google.Protobuf.ByteString.CopyFrom(packed.ToArray()));
            }
            o.Flush();
            connection.SendRawPacket((ushort)Griffin.Common.Protocol.MsgId.MsgScQueryNameCardGameplayOptions, body.ToArray());
        }

        /// <summary>Return saved slots for this category and current dish and drink counts on the lobby tab.</summary>
        public override void HandleQueryNameCardCollectionOptions(CS_QueryNameCardCollectionOptions request, Connection connection)
        {
            SC_QueryNameCardCollectionOptions reply = new() { IMABPMACCPJ = request.IMABPMACCPJ };
            if (connection.Account is { } account && request.IMABPMACCPJ == NameCardHandler.LobbyGameplay)
                foreach (var (id, count) in NameCardHandler.LobbyOptions(accountState, account.Uid))
                    reply.EABFOMIKCDM.Add(new MMCKDBHIPGD { IMABPMACCPJ = request.IMABPMACCPJ, Id = id, Value = count });
            if (connection.Account is not null
                && NameCardHandler.CollectionSlots(accountState, connection.Account.Uid).TryGetValue((int)request.IMABPMACCPJ, out List<uint>? slots))
                reply.NNIHIEBCAGA.AddRange(slots);

            // On PC 4.0.5136 the options populate the totals, but saved lobby slots stay blank
            // after login until the slot sync follows. Replay the saved order, including gaps, without writing it.
            if (request.IMABPMACCPJ == NameCardHandler.LobbyGameplay && reply.NNIHIEBCAGA.Any(id => id != 0))
            {
                connection.SendAutoEncrypted<Google.Protobuf.IMessage>(reply, new SC_SetNameCardCollectionSlots
                {
                    IMABPMACCPJ = request.IMABPMACCPJ, NNIHIEBCAGA = { reply.NNIHIEBCAGA }
                });
                return;
            }
            connection.Send(reply);
        }
    }

    /// <summary>Name card collection slots, kept per category: the preference store only kept the LAST request, so saving the frames lost the
    /// titles that were saved before (A-293).</summary>
    public sealed class NameCardHandler(IAccountStateService accountState) : NameCardHandlerBase
    {
        // Collection option IDs within lobby gameplay are distinct from the saved slot positions.
        internal const HLCNGJHKDDO LobbyGameplay = HLCNGJHKDDO.NameCardCollectionGroupLobbyGameplay;
        internal static Dictionary<uint, uint> LobbyOptions(IAccountStateService state, uint uid)
        {
            var (dishes, drinks) = LobbyCookingService.CollectionCounts(state, uid);
            return new() { [4] = dishes, [5] = drinks };
        }

        internal static NIJALNLPGLB? EquippedLobby(IAccountStateService state, uint uid)
        {
            if (!CollectionSlots(state, uid).TryGetValue((int)LobbyGameplay, out var slots) || slots.Count == 0)
                return null;
            var totals = LobbyOptions(state, uid);
            var card = new NIJALNLPGLB();
            for (int i = 0; i < slots.Count; i++)
                if (totals.TryGetValue(slots[i], out uint value))
                    card.BAJGPCCGEAK.Add(new TriggerCollision
                    {
                        IMABPMACCPJ = LobbyGameplay, OJHHBMEKGLL = (uint)i + 1, Id = slots[i], Value = value
                    });
            return card.BAJGPCCGEAK.Count > 0 ? card : null;
        }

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
