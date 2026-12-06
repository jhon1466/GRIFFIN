using System.Text.Json;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    public sealed class IndexHandler(
        IInventoryService inventoryService,
        ITableService tableService,
        IAccountStateService accountState,
        IIndexListService indexList) : IndexHandlerBase
    {
        public override void HandleIndex(CS_Index request, Connection connection)
        {
            if (connection.Account == null) return;
            connection.SendAutoEncrypted(indexList.Build(connection.Account.Uid));
        }

        internal static uint ReadCostumeId(JsonElement placement) =>
            placement.ValueKind == JsonValueKind.Object
            && placement.TryGetProperty("Costume", out JsonElement costume)
            && costume.TryGetUInt32(out uint costumeId)
                ? costumeId
                : 0;

        internal const string ReadKey = "index.read";

        internal static ulong Key(uint type, uint id) => ((ulong)type << 32) | id;

        /// <summary>The client reports an index entry the player has looked at; remember it so it is no longer shown as new.</summary>
        public override void HandleReadIndex(CS_ReadIndex request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                HashSet<ulong> read = accountState.Get<HashSet<ulong>>(uid, ReadKey) ?? [];
                if (read.Add(Key(request.Type, request.Id)))
                    accountState.Set(uid, ReadKey, read);
            }

            connection.Send(new SC_ReadIndex());
        }
    }
}
