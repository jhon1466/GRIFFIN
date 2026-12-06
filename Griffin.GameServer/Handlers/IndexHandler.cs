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

            MarkRead(accountState, connection.Account.Uid, Key(request.Type, request.Id));
            connection.Send(new SC_ReadIndex());
        }

        /// <summary>The read marks of each account, kept in memory: the client marks every new collection entry one request at a time and waits for each
        /// reply. Loading, re-serializing and saving the whole set on every request took ~12 ms; after "/inventory addall" (thousands of new titles, frames,
        /// name cards...) the profile screen sent ~1000 of them and froze for a quarter of a minute (A-293). Saved at most once per second.</summary>
        private sealed class ReadMarks
        {
            public required HashSet<ulong> Set;
            public DateTime SavedAt;
            public bool Dirty;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, ReadMarks> Marks = new();

        private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(1);

        private static ReadMarks MarksOf(IAccountStateService state, uint uid) =>
            Marks.GetOrAdd(uid, id => new ReadMarks { Set = state.Get<HashSet<ulong>>(id, ReadKey) ?? [], SavedAt = DateTime.UtcNow });

        internal static void MarkRead(IAccountStateService state, uint uid, ulong key)
        {
            lock (AccountLock.For(uid))
            {
                ReadMarks marks = MarksOf(state, uid);
                if (marks.Set.Add(key))
                    marks.Dirty = true;
                if (marks.Dirty && DateTime.UtcNow - marks.SavedAt >= SaveEvery)
                    Save(state, uid, marks);
            }
        }

        /// <summary>Marks many entries at once (saved right away), e.g. what a GM command grants: nobody needs a "new" mark on thousands of them.</summary>
        internal static void MarkReadMany(IAccountStateService state, uint uid, IEnumerable<ulong> keys)
        {
            lock (AccountLock.For(uid))
            {
                ReadMarks marks = MarksOf(state, uid);
                foreach (ulong key in keys)
                    marks.Dirty |= marks.Set.Add(key);
                if (marks.Dirty)
                    Save(state, uid, marks);
            }
        }

        /// <summary>The entries the account has looked at (also the ones not saved yet); saves pending marks.</summary>
        internal static IReadOnlySet<ulong> ReadSet(IAccountStateService state, uint uid)
        {
            lock (AccountLock.For(uid))
            {
                ReadMarks marks = MarksOf(state, uid);
                if (marks.Dirty)
                    Save(state, uid, marks);
                return new HashSet<ulong>(marks.Set);
            }
        }

        private static void Save(IAccountStateService state, uint uid, ReadMarks marks)
        {
            state.Set(uid, ReadKey, marks.Set);
            marks.SavedAt = DateTime.UtcNow;
            marks.Dirty = false;
        }
    }
}
