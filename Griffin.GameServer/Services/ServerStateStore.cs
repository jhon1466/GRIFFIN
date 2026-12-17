using System.Text.Json;
using Griffin.Database.Core;
using Microsoft.EntityFrameworkCore;

namespace Griffin.GameServer.Services
{
    /// <summary>Server-wide JSON values (table <c>ServerStates</c>), for data shared by several accounts such as the guilds.</summary>
    public sealed class ServerStateStore(GriffinDbContext db) : IServerStateStore
    {
        public T? Get<T>(string key)
        {
            string? json = db.Database.SqlQuery<string>($"""SELECT "Json"::text AS "Value" FROM "ServerStates" WHERE "Key" = {key}""").AsEnumerable().FirstOrDefault();
            return json is null ? default : JsonSerializer.Deserialize<T>(json);
        }

        public void Set<T>(string key, T value)
        {
            string json = JsonSerializer.Serialize(value);
            DateTime now = DateTime.UtcNow;
            db.Database.ExecuteSqlInterpolated($"""
                INSERT INTO "ServerStates" ("Key", "Json", "UpdatedAt") VALUES ({key}, CAST({json} AS jsonb), {now})
                ON CONFLICT ("Key") DO UPDATE SET "Json" = EXCLUDED."Json", "UpdatedAt" = EXCLUDED."UpdatedAt"
                """);
        }
    }

    public interface IServerStateStore : IGameService
    {
        T? Get<T>(string key);
        void Set<T>(string key, T value);
    }
}
