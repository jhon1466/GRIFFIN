using System.Collections.Concurrent;
using System.Text.Json;
using Griffin.Database.Repositories;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Typed JSON values per account on top of Codex's <c>AccountStates</c> table (pity, purchase history, mail, claimed
    /// rewards...). One key holds one JSON document; <see cref="Set{T}"/> replaces it.
    /// Concurrency contract: callers performing read-modify-write MUST hold <c>lock (AccountLock.For(accountUid))</c>
    /// around <see cref="Get{T}"/> and <see cref="Set{T}"/>. Internally, <see cref="Set{T}"/> persists to Postgres BEFORE
    /// updating the 15 s static cache so concurrent readers cannot repopulate stale state, and absent keys are cached via
    /// a missing sentinel to eliminate N+1 login queries.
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
        private static readonly object MissingSentinel = new();
        private static readonly ConcurrentDictionary<(uint Uid, string Key), (object Value, long ExpiresAt)> Cache = new();
        private static long lastPruneTicks;

        // A multi-table writer must evict only after its database transaction commits.
        public static void Invalidate(uint accountUid, string key) => Cache.TryRemove((accountUid, key), out _);

        // A failed construction transaction has rolled back its writes. Drop any
        // values cached by this account's request before allowing a retry.
        internal static void InvalidateAfterRollback(uint uid)
        {
            foreach (var key in Cache.Keys)
                if (key.Uid == uid) Cache.TryRemove(key, out _);
        }

        public T? Get<T>(uint accountUid, string key)
        {
            long now = Environment.TickCount64;
            if (Cache.TryGetValue((accountUid, key), out (object Value, long ExpiresAt) cached) && now < cached.ExpiresAt)
            {
                if (ReferenceEquals(cached.Value, MissingSentinel))
                    return default;
                if (cached.Value is T hit)
                    return hit;
            }

            string? json = repository.GetByKey(accountUid, key)?.Json;
            long expiresAt = now + (long)CacheLifetime.TotalMilliseconds;
            MaybePrune(now);
            if (string.IsNullOrWhiteSpace(json))
            {
                Cache[(accountUid, key)] = (MissingSentinel, expiresAt);
                return default;
            }

            try
            {
                T? value = JsonSerializer.Deserialize<T>(json, Options);
                if (value is not null)
                    Cache[(accountUid, key)] = (value, expiresAt);
                else
                    Cache[(accountUid, key)] = (MissingSentinel, expiresAt);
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
            string json = JsonSerializer.Serialize(value, Options);
            // Persist to Postgres FIRST, then update cache so a concurrent reader in the DB window
            // cannot re-populate the cache with pre-update data for 15 s.
            repository.Set(accountUid, key, json);
            long expiresAt = Environment.TickCount64 + (long)CacheLifetime.TotalMilliseconds;
            if (value is null)
                Cache[(accountUid, key)] = (MissingSentinel, expiresAt);
            else
                Cache[(accountUid, key)] = (value, expiresAt);
        }

        public bool Delete(uint accountUid, string key)
        {
            bool deleted = repository.Delete(accountUid, key);
            Cache[(accountUid, key)] = (MissingSentinel, Environment.TickCount64 + (long)CacheLifetime.TotalMilliseconds);
            return deleted;
        }

        private static void MaybePrune(long now)
        {
            if (Cache.Count < 512)
                return;
            long prev = Volatile.Read(ref lastPruneTicks);
            if (now - prev < 60_000 || Interlocked.CompareExchange(ref lastPruneTicks, now, prev) != prev)
                return;
            foreach (var entry in Cache)
                if (now >= entry.Value.ExpiresAt)
                    Cache.TryRemove(entry.Key, out _);
        }
    }
}
