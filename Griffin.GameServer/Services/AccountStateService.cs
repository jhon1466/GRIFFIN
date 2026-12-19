using System.Collections.Concurrent;
using System.Text.Json;
using Griffin.Database.Repositories;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Typed JSON values per account on top of Codex's <c>AccountStates</c> table (pity, purchase history, mail, claimed
    /// rewards...). One key holds one JSON document; <see cref="Set{T}"/> replaces it.
    /// </summary>
    public interface IAccountStateService : IGameService
    {
        T? Get<T>(uint accountUid, string key);

        void Set<T>(uint accountUid, string key, T value);

        bool Delete(uint accountUid, string key);
    }

    public sealed class AccountStateService(IAccountStateRepository repository) : IAccountStateService
    {
        private static readonly JsonSerializerOptions Options = new() { IncludeFields = false, WriteIndented = false };

        // A full-clear account keeps a 1 MB stage.records document (5556 stages) plus 90 KB of stage.challenge_ids, and
        // one lobby sync reads them from dozens of handlers within a second or two. Without a cache every read is a
        // DB round-trip plus a full JSON decode, and the sync stretches past the client's 1 s "WeakNet" threshold, which
        // shows the network wait dialog. Services are scoped per request, so the cache is static; every Set/Delete drops
        // the key at once and entries expire after a few seconds so a change made outside the service is still seen.
        private static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(15);
        private static readonly ConcurrentDictionary<(uint Uid, string Key), (object Value, long ExpiresAt)> Cache = new();

        public T? Get<T>(uint accountUid, string key)
        {
            if (Cache.TryGetValue((accountUid, key), out (object Value, long ExpiresAt) cached))
            {
                if (cached.Value is T hit && Environment.TickCount64 < cached.ExpiresAt)
                    return hit;
            }

            string? json = repository.GetByKey(accountUid, key)?.Json;
            if (string.IsNullOrWhiteSpace(json))
                return default;

            try
            {
                T? value = JsonSerializer.Deserialize<T>(json, Options);
                if (value is not null)
                    Cache[(accountUid, key)] = (value, Environment.TickCount64 + (long)CacheLifetime.TotalMilliseconds);
                return value;
            }
            catch (JsonException ex)
            {
                Serilog.Log.Warning(ex, "Account state {Key} of account {Uid} is not valid {Type} JSON; ignoring it.", key, accountUid, typeof(T).Name);
                return default;
            }
        }

        public void Set<T>(uint accountUid, string key, T value)
        {
            Cache.TryRemove((accountUid, key), out _);
            repository.Set(accountUid, key, JsonSerializer.Serialize(value, Options));
        }

        public bool Delete(uint accountUid, string key)
        {
            Cache.TryRemove((accountUid, key), out _);
            return repository.Delete(accountUid, key);
        }
    }
}
