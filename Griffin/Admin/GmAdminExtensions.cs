using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Griffin.Command;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Core;
using Griffin.Database.Entities;
using Griffin.Database.Repositories;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Handlers;
using Griffin.GameServer.Services;
using Griffin.GameServer.Services.Darkov;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Griffin.Admin;

/// <summary>Wrong GM tokens: after 10 in 10 minutes the API refuses everything for 10 minutes (behind a tunnel all clients share one address).</summary>
internal static class GmFailures
{
    private static readonly object Gate = new();
    private static readonly Queue<DateTime> Recent = new();
    private static DateTime lockedUntil;

    public static bool Locked()
    {
        lock (Gate)
            return DateTime.UtcNow < lockedUntil;
    }

    public static void Fail()
    {
        lock (Gate)
        {
            DateTime now = DateTime.UtcNow;
            Recent.Enqueue(now);
            while (Recent.Count > 0 && Recent.Peek() < now.AddMinutes(-10))
                Recent.Dequeue();
            if (Recent.Count >= 10)
            {
                lockedUntil = now.AddMinutes(10);
                Recent.Clear();
            }
        }
    }
}

public static partial class GmAdminExtensions
{
    private static readonly DateTime StartedAtUtc = DateTime.UtcNow;

    public static WebApplication MapGmAdmin(this WebApplication app)
    {
        var api = app.MapGroup("/api/gm");
        api.AddEndpointFilter(async (context, next) =>
        {
            HttpContext http = context.HttpContext;
            IPAddress? remote = http.Connection.RemoteIpAddress;
            string host = http.Request.Host.Host.Trim('[', ']');
            // Remote administration (the GM Tools on another machine reaching the Pixel through the VPS) is off unless GRIFFIN_GM_REMOTE=1.
            // A tunnel (frp) makes every client look like 127.0.0.1, so then the protection is HTTPS + a long token + a failure limit (R-88).
            bool remoteAllowed = Environment.GetEnvironmentVariable("GRIFFIN_GM_REMOTE") == "1";
            bool localOnly = http.Request.Path.Value?.TrimEnd('/').EndsWith("/loadouts", StringComparison.OrdinalIgnoreCase) == true;
            if ((!remoteAllowed || localOnly) && (remote is null || !IPAddress.IsLoopback(remote)
                || !(host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                    || IPAddress.TryParse(host, out IPAddress? hostAddress) && IPAddress.IsLoopback(hostAddress))))
                return Results.NotFound();
            if (GmFailures.Locked())
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);

            if (!http.Request.IsHttps)
                return Results.StatusCode(StatusCodes.Status426UpgradeRequired);

            string? expected = Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN")
                ?? app.Configuration["GmAdmin:Token"];
            string supplied = http.Request.Headers["X-GM-Token"].ToString();
            if (string.IsNullOrWhiteSpace(expected) || expected.Length < (remoteAllowed ? 32 : 24)
                || !FixedTimeEquals(expected, supplied))
            {
                GmFailures.Fail();
                return Results.Unauthorized();
            }

            if (http.Request.Headers.TryGetValue("Origin", out var origin)
                && (!Uri.TryCreate(origin.ToString(), UriKind.Absolute, out Uri? originUri)
                    || (!originUri.IsLoopback && !remoteAllowed) || !originUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            http.Response.Headers["Cache-Control"] = "no-store";
            http.Response.Headers["X-Content-Type-Options"] = "nosniff";
            http.Response.Headers["X-Frame-Options"] = "DENY";

            // A GM action on an account runs in that account's mode, as its game requests do: without it a fresh-start account was handled as
            // a veteran and, for example, the commander EXP it was given was dropped (R-70).
            if (http.Request.RouteValues.TryGetValue("uid", out object? rawUid) && uint.TryParse(rawUid?.ToString(), out uint modeUid)
                && http.RequestServices.GetService(typeof(IAccountStateService)) is IAccountStateService modeState)
            {
                FreshStartOptions.Remember(modeUid, modeState.Get<bool?>(modeUid, FreshStartOptions.StateKey) == true);
                using IDisposable modeScope = FreshStartOptions.Enter(modeUid);
                return await next(context);
            }

            return await next(context);
        });

        MapLoadouts(app, api);

        api.MapGet("/status", async (GriffinDbContext db, ConnectionManager connections) =>
        {
            bool dbAvailable = await db.Database.CanConnectAsync();
            return Results.Ok(new
            {
                startedAtUtc = StartedAtUtc,
                uptimeSeconds = (long)(DateTime.UtcNow - StartedAtUtc).TotalSeconds,
                database = dbAvailable ? "connected" : "unavailable",
                accounts = dbAvailable ? await db.Accounts.CountAsync() : (int?)null,
                online = connections.Connections.Count(c => c.Account != null),
                gmApi = "enabled",
                announced = new { res = Griffin.Common.Utils.StaticConfig.AbResourceVersion, stc = Griffin.Common.Utils.StaticConfig.StcVersion },
                official = OfficialVersionWatcher.Latest
            });
        });

        // What exists in the loaded tables, with the Chinese names: the GM Tools adds the dolls and objects of a new update that its bundled catalog lacks.
        api.MapGet("/catalog", (ITableService tables) =>
        {
            Dictionary<long, string> texts = tables.GetTable<LangPackageTableCnData>().GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Content);
            string Name(long id) => texts.GetValueOrDefault(id, string.Empty);
            var characters = tables.GetTable<GunData>().Where(r => r.Id != 0).DistinctBy(r => r.Id).OrderBy(r => r.Id)
                .Select(r => new { id = r.Id, name = Name(r.Name?.Id ?? 0), en = r.EnName }).ToArray();
            var weapons = tables.GetTable<GunWeaponData>().Where(r => r.Id != 0).DistinctBy(r => r.Id).OrderBy(r => r.Id)
                .Select(r => new { id = r.Id, name = Name(r.Name?.Id ?? 0) }).ToArray();
            var items = tables.GetTable<ItemData>().Where(r => r.Id != 0).DistinctBy(r => r.Id).OrderBy(r => r.Id)
                .Select(r => new { id = r.Id, name = Name(r.Name?.Id ?? 0), type = r.Type }).ToArray();
            return Results.Ok(new
            {
                characterIds = characters.Select(c => c.id).ToArray(),
                weaponIds = weapons.Select(w => w.id).ToArray(),
                itemIds = items.Select(i => i.id).ToArray(),
                characters,
                weapons,
                items,
            });
        });

        // Events of the game (ActivityListData): list, open by hand for some days, or back to the official dates.
        api.MapGet("/events", (ITableService tables, Griffin.GameServer.Services.IEventOverrideService overrides) =>
            Results.Ok(Griffin.GameServer.Services.EventCatalog.All(tables, overrides)));

        api.MapPost("/events/{id}", (uint id, EventOpenRequest request, ITableService tables, Griffin.GameServer.Services.IEventOverrideService overrides) =>
        {
            if (tables.GetTable<ActivityListData>().All(r => r.Id != id))
                return Results.NotFound(new { error = "unknown event" });
            var window = overrides.Open(id, request.Days <= 0 ? 14 : request.Days);
            return Results.Ok(new { id, open = window.Open, close = window.Close });
        });

        api.MapDelete("/events/{id}", (uint id, Griffin.GameServer.Services.IEventOverrideService overrides) =>
            Results.Ok(new { id, closed = overrides.Close(id) }));

        api.MapGet("/accounts", async (string? q, int? limit, GriffinDbContext db) =>
        {
            int take = Math.Clamp(limit ?? 30, 1, 100);
            IQueryable<AccountEntity> query = db.Accounts.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(q))
            {
                string term = q.Trim();
                if (uint.TryParse(term, NumberStyles.None, CultureInfo.InvariantCulture, out uint uid))
                    query = query.Where(a => a.Uid == uid || EF.Functions.ILike(a.Email, $"%{term}%"));
                else
                    query = query.Where(a => EF.Functions.ILike(a.Email, $"%{term}%"));
            }

            var rows = await query.OrderByDescending(a => a.TimeLastLogin).Take(take)
                .Select(a => new { a.Uid, a.Email, a.IsGuest, a.TimeCreated, a.TimeLastLogin, a.BackgroundId })
                .ToListAsync();
            return Results.Ok(rows);
        });

        api.MapGet("/accounts/{uid}", async (uint uid, GriffinDbContext db, ConnectionManager connections, IPlayerLevelService playerLevel) =>
        {
            AccountEntity? account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Uid == uid);
            if (account is null) return Results.NotFound(new { error = "No existe esa cuenta." });

            var items = await db.Items.AsNoTracking().Where(i => i.Account.Uid == uid)
                .OrderBy(i => i.Type).ThenBy(i => i.ItemId)
                .Select(i => new { i.ItemId, i.Type, i.Count }).ToListAsync();
            var guns = (await db.Guns.AsNoTracking().Where(g => g.Account.Uid == uid)
                .OrderBy(g => g.GunId).ToListAsync())
                .Select(g => new { g.GunId, g.Level, g.GunClass, g.Energy, g.LoveLevel, g.LoveExp, g.WeaponId, g.CostumeId,
                    Vowed = g.GunTalentConsume.GetValueOrDefault(LoveHandler.VowTimeKey) != 0 })
                .ToList();
            var weapons = await db.Weapons.AsNoTracking().Where(w => w.Account.Uid == uid)
                .OrderBy(w => w.Id).Select(w => new { w.Id, w.WeaponId, w.Level, w.GunId, w.EquippedSkinId })
                .ToListAsync();
            var stateKeys = await db.AccountStates.AsNoTracking().Where(s => s.AccountUid == uid)
                .OrderBy(s => s.Key).Select(s => new { s.Key, s.UpdatedAt }).ToListAsync();
            bool online = connections.Connections.Any(c => c.Account?.Uid == uid);

            return Results.Ok(new
            {
                account = new { account.Uid, account.Email, account.IsGuest, account.TimeCreated, account.TimeLastLogin, account.BackgroundId },
                commander = new { fresh = FreshStartOptions.IsEnabled, level = playerLevel.GetLevel(uid), exp = playerLevel.GetExp(uid) },
                online,
                loadoutApi = 1,
                inventory = new { items, guns, weapons,
                    costumes = await db.Costumes.AsNoTracking().Where(x => x.Account.Uid == uid).Select(x => x.CostumeId).ToListAsync(),
                    costumeParts = await db.CostumeParts.AsNoTracking().Where(x => x.Account.Uid == uid).Select(x => x.CostumePartId).ToListAsync(),
                    weaponMods = await db.WeaponMods.AsNoTracking().Where(x => x.Account.Uid == uid).Select(x => x.WeaponModId).ToListAsync(),
                    weaponSkins = await db.WeaponSkins.AsNoTracking().Where(x => x.Account.Uid == uid).Select(x => x.WeaponSkinId).ToListAsync(),
                    weaponModSkins = await db.WeaponModSkins.AsNoTracking().Where(x => x.Account.Uid == uid).Select(x => x.WeaponModSkinId).ToListAsync(),
                    backgrounds = await db.Backgrounds.AsNoTracking().Where(x => x.Account.Uid == uid).Select(x => x.BackgroundId).ToListAsync() },
                accountStateKeys = stateKeys
            });
        });

        api.MapDelete("/accounts/{uid}", async (uint uid, GriffinDbContext db, ConnectionManager connections,
            ILoggerFactory loggerFactory) =>
        {
            if (uid == 0) return Results.BadRequest(new { error = "El UID debe ser positivo." });
            lock (AccountLock.For(uid))
            {
                if (connections.Connections.Any(c => c.Account?.Uid == uid))
                    return Results.Conflict(new { error = "Cierra sesión de esa cuenta en el juego antes de eliminarla." });

                AccountEntity? account = db.Accounts.SingleOrDefault(a => a.Uid == uid);
                if (account is null) return Results.NotFound(new { error = "No existe esa cuenta." });
                db.Accounts.Remove(account);
                db.SaveChanges();
            }

            try { await AuditAsync(app, uid, "account.delete", new { deleted = true }); }
            catch (Exception ex) { loggerFactory.CreateLogger("GmAdmin").LogError(ex, "Account {Uid} was deleted but its audit file could not be written.", uid); }
            return Results.Ok(new { uid, deleted = true });
        });

        // A player who forgot the password (the client only says "账户登录信息已失效": a wrong password answers 10004) gets a new one here.
        api.MapPost("/accounts/{uid}/password", async (uint uid, ResetPasswordRequest request, GriffinDbContext db, ILoggerFactory loggerFactory) =>
        {
            if (uid == 0) return Results.BadRequest(new { error = "El UID debe ser positivo." });
            string password = request.Password ?? string.Empty;
            if (password.Length < 6 || password.Length > 64 || password.Trim() != password)
                return Results.BadRequest(new { error = "La contraseña debe tener entre 6 y 64 caracteres, sin espacios al principio ni al final." });
            lock (AccountLock.For(uid))
            {
                AccountEntity? account = db.Accounts.SingleOrDefault(a => a.Uid == uid);
                if (account is null) return Results.NotFound(new { error = "No existe esa cuenta." });
                account.PasswordHash = Griffin.SDKServer.Services.AuthService.HashPassword(password);
                db.SaveChanges();
            }

            try { await AuditAsync(app, uid, "account.password", new { reset = true }); }
            catch (Exception ex) { loggerFactory.CreateLogger("GmAdmin").LogError(ex, "Password of account {Uid} was reset but its audit file could not be written.", uid); }
            return Results.Ok(new { uid, reset = true });
        });

        api.MapPost("/accounts/{uid}/items", async (uint uid, GrantItemRequest request,
            GriffinDbContext db, ITableService tables, IItemService itemService,
            IResourceService resources, IRewardService rewards, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (request.ItemId == 0 || request.Count is < 1 or > 1_000_000)
                return Results.BadRequest(new { error = "itemId debe ser positivo y count debe estar entre 1 y 1.000.000." });
            AccountEntity? account = await db.Accounts.SingleOrDefaultAsync(a => a.Uid == uid);
            if (account is null) return Results.NotFound(new { error = "No existe esa cuenta." });

            ItemData? definition = tables.GetTable<ItemData>().FirstOrDefault(i => i.Id == request.ItemId);
            if (definition is null || definition.Id == 0)
                return Results.BadRequest(new { error = "El ID no existe en ItemData de las tablas cargadas." });

            // Same path as every other reward (shop, mail, stages): resources, stamina (item 101, its own balance), plain items, weapon mods as
            // their own instances... and the client is told with the messages that path builds (A-150).
            // every weapon mod is its own row with its own affixes: do not create thousands of them at once
            if (request.Count > 100 && (tables.GetTable<WeaponModData>().Any(m => m.Id == request.ItemId) || Griffin.GameServer.Services.PluginInventory.IsPluginItem(tables, request.ItemId)))
                return Results.BadRequest(new { error = "Los accesorios y chips del nucleo se entregan como unidades independientes: maximo 100 por operacion." });
            List<Google.Protobuf.IMessage> grantMessages = [];
            GrantResult granted = rewards.Grant(uid, request.ItemId, request.Count, grantMessages);
            if (!granted.Granted)
                return Results.BadRequest(new { error = "El servidor no pudo entregar ese ID (no es un objeto entregable)." });
            Connection? liveConnection = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
            if (liveConnection is not null && grantMessages.Count > 0)
            {
                try { liveConnection.SendAutoEncrypted(grantMessages.ToArray()); }
                catch (Exception ex) { loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push the item grant to account {Uid}.", uid); }
            }

            await AuditAsync(app, uid, "item.grant", new { request.ItemId, request.Count, itemType = definition.Type });
            return Results.Ok(new { uid, itemId = request.ItemId, countAdded = request.Count, itemType = definition.Type, online = connections.Connections.Any(c => c.Account?.Uid == uid) });
        });

        // Commander level of a fresh-start account (veterans are always 60): raising it grants the commander EXP it takes, so the level-up
        // rewards and the Beginner level rewards come as in the game; lowering it only sets the level.
        api.MapPost("/accounts/{uid}/commander-level", async (uint uid, CommanderLevelRequest request, GriffinDbContext db,
            IPlayerLevelService playerLevel, IRewardService rewards, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (request.Level is < 1 or > 60)
                return Results.BadRequest(new { error = "El nivel debe estar entre 1 y 60." });
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });
            if (!FreshStartOptions.IsEnabled)
                return Results.BadRequest(new { error = "Es una cuenta veterana: ya tiene el nivel 60." });

            List<Google.Protobuf.IMessage> messages = [];
            uint before = playerLevel.GetLevel(uid);
            uint exp = playerLevel.ExpToReach(uid, request.Level);
            if (exp > 0)
                rewards.Grant(uid, 200, checked((int)exp), messages);
            else
                playerLevel.SetLevel(uid, request.Level, messages);

            Connection? live = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
            if (live is not null && messages.Count > 0)
            {
                try { live.SendAutoEncrypted(messages.ToArray()); }
                catch (Exception ex) { loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push the commander level to account {Uid}.", uid); }
            }

            await AuditAsync(app, uid, "commander.level", new { before, after = playerLevel.GetLevel(uid) });
            return Results.Ok(new { uid, before, level = playerLevel.GetLevel(uid), online = live is not null });
        });

        api.MapPost("/accounts/{uid}/characters", async (uint uid, CharacterRequest request,
            GriffinDbContext db, ITableService tables, IGunService guns, IInventoryService inventory, IAchievementService achievements,
            ConnectionManager connections, ILoggerFactory loggerFactory, IGunListService gunList) =>
        {
            if (request.GunId == 0) return Results.BadRequest(new { error = "gunId debe ser positivo." });
            if (request.Level is < 1 or > 60) return Results.BadRequest(new { error = "El nivel de personaje debe estar entre 1 y 60." });
            GunData? definition = tables.GetTable<GunData>().FirstOrDefault(g => g.Id == request.GunId);
            if (definition is null || definition.Id == 0)
                return Results.BadRequest(new { error = "El personaje no existe en GunData de las tablas cargadas." });
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });

            GunEntity? existing = await db.Guns.SingleOrDefaultAsync(g => g.Account.Uid == uid && g.GunId == request.GunId);
            List<Google.Protobuf.IMessage> live = [];
            var achievementsBefore = achievements.Completed(uid);
            if (existing is null)
            {
                GunEntity gun = GunService.CreateDefault(definition, request.Level, grade: (uint)Math.Clamp(request.Segment ?? 0, 0, 6));
                guns.AddGun(uid, gun); // creates the doll's own weapon too; making another here left two weapons owned by the doll
                WeaponEntity? weapon = gun.WeaponId == 0 ? null
                    : inventory.GetPlayerInventory<WeaponEntity>(uid).FirstOrDefault(w => w.Id == gun.WeaponId && w.WeaponId != 0);

                // Same announcements as RewardService.GrantGun: the client must learn the character's own weapon (and its collection
                // indices) before the character, otherwise the barracks screen looks up a weapon it never received and freezes (A-147).
                if (weapon is not null)
                {
                    live.Add(new SC_NewGunWeapon { Weapon = weapon.ToProtoWeapon() });
                    live.Add(new SC_AddIndex { Type = 20, Id = weapon.WeaponId, Ts = 0 });
                    WeaponSkinData? weaponSkin = tables.GetTable<WeaponSkinData>().Where(k => k.WeaponId == weapon.WeaponId).OrderByDescending(k => k.OpenType == 1).FirstOrDefault();
                    if (weaponSkin is not null)
                    {
                        lock (AccountLock.For(uid))
                            if (!inventory.GetPlayerInventory<WeaponSkinEntity>(uid).Any(k => k.WeaponSkinId == weaponSkin.Id))
                                inventory.Add(uid, new WeaponSkinEntity { WeaponSkinId = weaponSkin.Id });
                        live.Add(new SC_AddIndex { Type = 60, Id = weaponSkin.Id, Ts = 0 });
                    }
                }

                live.Add(new SC_NewGun { Gun = gun.ToProtoGunCharacter() });
                if (weapon is not null)
                    live.Add(new SC_GunWeaponBelong { Id = weapon.Id, GunId = request.GunId });
                live.Add(new SC_AddIndex { Type = 10, Id = request.GunId, Ts = 0 });
                if (gun.CostumeId != 0)
                {
                    lock (AccountLock.For(uid))
                        if (!inventory.GetPlayerInventory<CostumeEntity>(uid).Any(c => c.CostumeId == gun.CostumeId))
                            inventory.Add(uid, new CostumeEntity { CostumeId = gun.CostumeId });
                    live.Add(new SC_AddIndex { Type = 13, Id = gun.CostumeId, Ts = 0 });
                }

                existing = gun;
            }
            else
            {
                // the game reads the characters from the service's in-memory account, not from this DbContext: change THAT entity (else the level is
                // only seen after a server restart)
                GunEntity cached = guns.GetPlayerGuns(uid).FirstOrDefault(g => g.GunId == request.GunId) ?? existing;
                cached.Level = request.Level;
                cached.GunClass = Math.Max(cached.GunClass, GunService.ClassForLevel(request.Level));
                if (request.Segment is int segment)
                    cached.Grade = (uint)Math.Clamp(segment, 0, 6);
                guns.Save();
                live.Add(gunList.Build(uid));
                existing = cached;
            }

            // the talent tree asks achievements of the kind "character reaches level L": the client only learns they are done from this push
            if (achievements.NewlyCompleted(uid, achievementsBefore) is { } unlocked)
                live.Add(new SC_CommonQuestCountUpdate { Counters = unlocked });

            Connection? liveConnection = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
            if (liveConnection is not null)
            {
                try { liveConnection.SendAutoEncrypted(live.ToArray()); }
                catch (Exception ex) { loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push the character grant to account {Uid}.", uid); }
            }

            await AuditAsync(app, uid, "character.grant_or_level", new { request.GunId, request.Level });
            return Results.Ok(new { uid, gunId = request.GunId, level = existing.Level, online = connections.Connections.Any(c => c.Account?.Uid == uid) });
        });

        // removes one character from an account (to hand it out again, or to test unlocking it with its fragments)
        api.MapDelete("/accounts/{uid}/characters/{gunId}", async (uint uid, uint gunId, IGunService guns) =>
        {
            GunEntity? gun = guns.GetPlayerGuns(uid).FirstOrDefault(g => g.GunId == gunId);
            if (gun is null) return Results.NotFound(new { error = "La cuenta no tiene ese personaje." });
            bool removed = guns.RemoveGun(uid, gun);
            await AuditAsync(app, uid, "character.remove", new { gunId });
            return Results.Ok(new { uid, gunId, removed });
        });

        api.MapPost("/accounts/{uid}/weapons", async (uint uid, GrantWeaponRequest request,
            GriffinDbContext db, ITableService tables, IInventoryService inventory,
            IAccountStateService accountState,
            ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (request.WeaponId == 0 || request.Count is < 1 or > 50)
                return Results.BadRequest(new { error = "weaponId debe ser positivo y count debe estar entre 1 y 50." });
            if (!tables.GetTable<GunWeaponData>().Any(row => row.Id == request.WeaponId))
                return Results.BadRequest(new { error = "El arma no existe en GunWeaponData de las tablas cargadas." });
            if (!await db.Accounts.AnyAsync(account => account.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            List<WeaponEntity> added = [];
            lock (AccountLock.For(uid))
            {
                for (int index = 0; index < request.Count; index++)
                {
                    WeaponEntity weapon = GunService.CreateDefaultWeapon(request.WeaponId, gunId: 0);
                    inventory.Add(uid, weapon);
                    added.Add(weapon);
                }
            }

            // Same bookkeeping as RewardService.GrantWeapon: the equip screen of the client looks up the collection index (20) and the default
            // skin of the weapon (index 60); without them it hits a null and the UI freezes (A-147).
            WeaponSkinData? defaultSkin = tables.GetTable<WeaponSkinData>()
                .Where(s => s.WeaponId == request.WeaponId)
                .OrderByDescending(s => s.OpenType == 1)
                .FirstOrDefault();
            if (defaultSkin is not null)
            {
                lock (AccountLock.For(uid))
                {
                    var owned = inventory.GetPlayerInventory<WeaponSkinEntity>(uid);
                    if (!owned.Any(s => s.WeaponSkinId == defaultSkin.Id))
                        inventory.Add(uid, new WeaponSkinEntity { WeaponSkinId = defaultSkin.Id });
                }
            }

            Connection? live = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
            bool refreshedLive = false;
            if (live is not null)
            {
                try
                {
                    // SC_GunWeapons is a complete collection snapshot. The live client merges those
                    // entries into its weapon map with Dictionary.Add instead of replacing the map,
                    // so resending existing IDs throws (observed: duplicate key 868) and freezes UI.
                    // The game uses SC_NewGunWeapon for a newly granted weapon; send only these
                    // incremental additions and keep SC_GunWeapons for the normal inventory query.
                    Google.Protobuf.IMessage[] updates = added
                        .Select(weapon => (Google.Protobuf.IMessage)new SC_NewGunWeapon
                        {
                            Weapon = weapon.ToProtoWeapon(WeaponModSkins.Of(accountState, uid, weapon.Id)),
                        })
                        .ToArray();
                    List<Google.Protobuf.IMessage> indices = [new SC_AddIndex { Type = 20, Id = request.WeaponId, Ts = 0 }];
                    if (defaultSkin is not null)
                        indices.Add(new SC_AddIndex { Type = 60, Id = defaultSkin.Id, Ts = 0 });
                    live.SendAutoEncrypted(updates.Concat(indices).ToArray());
                    refreshedLive = true;
                }
                catch (Exception ex)
                {
                    loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push the complete weapon inventory to account {Uid}; persisted grant remains available after relogin.", uid);
                }
            }
            await AuditAsync(app, uid, "weapon.grant", new { request.WeaponId, request.Count });
            return Results.Ok(new { uid, weaponId = request.WeaponId, countAdded = added.Count, online = live is not null, refreshedLiveClient = refreshedLive });
        });

        api.MapPost("/accounts/{uid}/costumes", async (uint uid, GrantCostumeRequest request,
            GriffinDbContext db, ITableService tables, IInventoryService inventory, IRewardService rewards,
            ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!tables.GetTable<ClothesData>().Any(row => row.Id == request.CostumeId && request.CostumeId != 0))
                return Results.BadRequest(new { error = "La skin no existe en ClothesData de las tablas cargadas." });
            if (!await db.Accounts.AnyAsync(account => account.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            bool added;
            List<Google.Protobuf.IMessage> messages = [];
            lock (AccountLock.For(uid))
            {
                added = !inventory.GetPlayerInventory<CostumeEntity>(uid).Any(c => c.CostumeId == request.CostumeId);
                // the same path as the store and the gashapon: the outfit with its parts, avatar, frame and couple story (R-127)
                rewards.Grant(uid, request.CostumeId, 1, messages);
            }

            foreach (Google.Protobuf.IMessage message in messages)
                SendLive(connections, uid, message, loggerFactory);
            await AuditAsync(app, uid, "costume.grant", new { request.CostumeId, added });
            return Results.Ok(new { uid, costumeId = request.CostumeId, added, online = connections.Connections.Any(c => c.Account?.Uid == uid) });
        });

        api.MapPost("/accounts/{uid}/weapon-skins", async (uint uid, GrantWeaponSkinRequest request,
            GriffinDbContext db, ITableService tables, IInventoryService inventory,
            ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!tables.GetTable<WeaponSkinData>().Any(row => row.Id == request.SkinId && request.SkinId != 0))
                return Results.BadRequest(new { error = "La skin de arma no existe en WeaponSkinData de las tablas cargadas." });
            if (!await db.Accounts.AnyAsync(account => account.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            bool added;
            lock (AccountLock.For(uid))
            {
                added = !inventory.GetPlayerInventory<WeaponSkinEntity>(uid).Any(s => s.WeaponSkinId == request.SkinId);
                if (added) inventory.Add(uid, new WeaponSkinEntity { WeaponSkinId = request.SkinId });
            }

            if (added) SendLive(connections, uid, new SC_AddIndex { Type = 60, Id = request.SkinId, Ts = 0 }, loggerFactory);
            await AuditAsync(app, uid, "weapon_skin.grant", new { request.SkinId, added });
            return Results.Ok(new { uid, skinId = request.SkinId, added, online = connections.Connections.Any(c => c.Account?.Uid == uid) });
        });

        api.MapPost("/accounts/{uid}/inventory/add-all", async (uint uid, AddAllRequest request,
            GriffinDbContext db, ConnectionManager connections, CommandDispatcher dispatcher,
            IInventoryService inventory, IProvisioningService provisioning) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });
            string category = (request.Category ?? "all").Trim().ToLowerInvariant();
            string[] allowed = ["all", "gun", "weapon", "weaponmod", "weaponskin", "weaponmodskin", "item", "costume", "costumepart", "background", "avgduo"];
            if (!allowed.Contains(category, StringComparer.Ordinal))
                return Results.BadRequest(new { error = "Categoría no válida.", allowed });

            Connection? live = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
            if (live is not null)
            {
                dispatcher.Dispatch(category == "all" ? "inventory addall" : $"inventory addall {category}", CommandSource.Client, live);
            }
            else if (category == "all")
            {
                provisioning.Provision(uid, refill: true, full: true);
                AddAllExceptItems(inventory, uid);
            }
            else if (category == "item")
            {
                provisioning.Provision(uid, refill: true, full: true);
            }
            else
            {
                AddInventoryCategory(inventory, uid, category);
            }

            await AuditAsync(app, uid, "inventory.add_all", new { category, online = live is not null });
            return Results.Ok(new { uid, category, online = live is not null, refreshedLiveClient = live is not null });
        });

        // GM Tools "give all": every doll (with its costumes, optionally at level 60 and segment 6), every material and resource raised to an amount,
        // N copies of every weapon, or every weapon skin. The tables decide what exists, so new dolls and objects of an update are included.
        api.MapPost("/accounts/{uid}/give-all", async (uint uid, GiveAllRequest request,
            GriffinDbContext db, ITableService tables, Griffin.Database.Services.IAccountService accounts, IInventoryService inventory, IProvisioningService provisioning,
            IGunService guns, IWeaponService weapons, ConnectionManager connections, CommandDispatcher dispatcher) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });
            string kind = (request.Kind ?? "").Trim().ToLowerInvariant();
            int added = 0;
            switch (kind)
            {
                case "dolls":
                {
                    AccountEntity account = accounts.GetByUid(uid)!;
                    HashSet<uint> owned = account.Guns.Select(g => g.GunId).ToHashSet();
                    foreach (GunData data in tables.GetTable<GunData>().Where(d => d.Id != 0 && !owned.Contains(d.Id)))
                    {
                        GunEntity gun = GunService.CreateDefault(data, request.Maxed ? 60 : 1, grade: request.Maxed ? 6u : 0u);
                        guns.AddGun(uid, gun); // creates the doll's own weapon (a second one was made here before)
                        added++;
                    }
                    if (request.Maxed)
                    {
                        foreach (GunEntity gun in account.Guns)
                        {
                            gun.Level = Math.Max(gun.Level, 60);
                            gun.GunClass = GunService.ClassForLevel(gun.Level);
                            gun.Grade = Math.Max(gun.Grade, 6u);
                        }
                    }
                    guns.Save();
                    inventory.AddAll<CostumeEntity>(uid);
                    inventory.AddAll<CostumePartEntity>(uid);
                    break;
                }
                case "items":
                {
                    int amount = Math.Clamp(request.Count ?? 9999, 1, 999_999_999);
                    ProvisionReport report = provisioning.Provision(uid, refill: true, full: true, stackAmount: amount);
                    added = report.ItemsAdded + report.ItemsRepaired + report.ResourcesRepaired;
                    break;
                }
                case "weapons":
                {
                    int copies = Math.Clamp(request.Count ?? 1, 1, 10);
                    foreach (GunWeaponData data in tables.GetTable<GunWeaponData>().Where(d => d.Id != 0))
                    {
                        for (int i = 0; i < copies; i++)
                        {
                            inventory.Add(uid, new WeaponEntity
                            {
                                WeaponId = data.Id, Level = 1, CurExp = 0, BreakTimes = 1, GunId = 0, Flags = 0,
                                EquippedSkinId = 0, EquippedModIds = [], TimeCreated = DateTime.UtcNow,
                            });
                            added++;
                        }
                    }
                    weapons.Save();
                    break;
                }
                case "weaponskins":
                    inventory.AddAll<WeaponSkinEntity>(uid);
                    break;
                default:
                    return Results.BadRequest(new { error = "Tipo no válido.", allowed = new[] { "dolls", "items", "weapons", "weaponSkins" } });
            }

            await AuditAsync(app, uid, "inventory.give_all", new { kind, request.Count, request.Maxed, added });
            bool online = connections.Connections.Any(c => c.Account?.Uid == uid);
            return Results.Ok(new { uid, kind, added, online });
        });

        // GM "Neural Helix max": every owned doll (or one gunId) gets every regular node of its Neural Helix (SquadTalentGroupData) unlocked, free
        // and without character-level conditions. It also grants the keys: the public key of each completed tree (as the key node's button does)
        // and the affinity key of each doll (as love level 5 does), both announced live.
        api.MapPost("/accounts/{uid}/helix-max", async (uint uid, HelixMaxRequest request,
            GriffinDbContext db, ConnectionManager connections, IGunService guns, IGunListService gunList, IAccountStateService accountState,
            ILoveBackfillService loveBackfill, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });

            List<GunEntity> targets;
            int nodes = 0;
            List<uint> completed = [];
            List<PublicTalentHandler.ExtraItem> newKeys = [];
            List<(uint Gun, uint Key)> publicKeys = [];
            lock (AccountLock.For(uid))
            {
                targets = guns.GetPlayerGuns(uid).Where(g => (request.GunId ?? 0) == 0 || g.GunId == request.GunId).ToList();
                if (targets.Count == 0)
                    return Results.NotFound(new { error = (request.GunId ?? 0) == 0 ? "La cuenta no tiene personajes." : "La cuenta no tiene ese personaje." });

                foreach (GunEntity gun in targets)
                {
                    foreach (ulong point in TalentBits.AllPoints(gun.GunId))
                        if (!gun.TalentTree.ContainsKey(point))
                        {
                            gun.TalentTree[point] = 1;
                            nodes++;
                        }
                    if (!gun.IsAllTalentUnlock && TalentBits.AllUnlocked(gun.GunId, gun.TalentTree.Keys))
                    {
                        gun.IsAllTalentUnlock = true;
                        completed.Add(gun.GunId);
                    }
                }

                // public key of each completed tree: same state change as HandleGetGunPublicSkillItem
                List<PublicTalentHandler.ExtraItem> extra = accountState.Get<List<PublicTalentHandler.ExtraItem>>(uid, PublicTalentHandler.ExtraKey) ?? [];
                foreach (GunEntity gun in targets.Where(g => !g.IsGetPublicTalentSkillItem))
                {
                    uint keyItem = TalentBits.KeyItemOf(gun.GunId);
                    if (keyItem == 0 || !(gun.IsAllTalentUnlock || TalentBits.AllUnlocked(gun.GunId, gun.TalentTree.Keys)))
                        continue;
                    if (!extra.Any(e => e.StcId == keyItem))
                    {
                        PublicTalentHandler.ExtraItem received = new() { Id = 1843288605358900000UL + keyItem, StcId = keyItem };
                        extra.Add(received);
                        newKeys.Add(received);
                    }
                    gun.IsAllTalentUnlock = true;
                    gun.IsGetPublicTalentSkillItem = true;
                    publicKeys.Add((gun.GunId, keyItem));
                }
                if (newKeys.Count > 0)
                    accountState.Set(uid, PublicTalentHandler.ExtraKey, extra);
                guns.Save();
            }

            // affinity key of each doll (the ones love level 5 gives)
            IReadOnlyList<PublicTalentHandler.ExtraItem> affinityKeys = loveBackfill.GrantAffinityKeys(uid, targets.Select(g => g.GunId));

            List<Google.Protobuf.IMessage> live = [];
            foreach (uint gunId in completed)
                live.Add(new SC_GunTalnetAllUnlock { GunId = gunId });
            foreach (PublicTalentHandler.ExtraItem key in newKeys.Concat(affinityKeys))
                live.Add(new SC_NewPublicTalentSkillItem { PublicSkillItem = PublicTalentHandler.ToProto(key.Id, key.StcId, 0) });
            foreach ((uint gunId, uint keyItem) in publicKeys)
                live.Add(new SC_GetGunPublicSkillItem { PublicTalentSkill = keyItem, GunId = gunId });
            live.Add(gunList.Build(uid));
            Connection? connection = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
            if (connection is not null)
            {
                try { connection.SendAutoEncrypted(live.ToArray()); }
                catch (Exception ex) { loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push the Neural Helix update to account {Uid}.", uid); }
            }

            await AuditAsync(app, uid, "character.helix_max", new { count = targets.Count, gunId = request.GunId, nodes, publicKeys = publicKeys.Count, affinityKeys = affinityKeys.Count });
            return Results.Ok(new { uid, updated = targets.Count, nodesUnlocked = nodes, publicKeys = publicKeys.Count, affinityKeys = affinityKeys.Count, online = connection is not null });
        });

        // GM "affection max": every owned doll (or one gunId) is raised to the requested love level with its bar filled. Default level 8
        // (the cap, full bar: every affection story unlocked, the vow button available) and level 9 completes the vow as well. The level /
        // spec reward masks are marked paid so the next login does not pay the rewards of the skipped levels again, and the vow
        // projection backfill is marked served so items are not granted a second time.
        api.MapPost("/accounts/{uid}/love-max", async (uint uid, LoveMaxRequest request,
            GriffinDbContext db, ConnectionManager connections, IGunService guns, ILoveService love, ILoveBackfillService loveBackfill,
            IGunListService gunList, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });
            uint targetLevel = request.Level ?? 8;
            if (targetLevel < 1) targetLevel = 1;
            if (targetLevel > LoveHandler.VowLevel) targetLevel = LoveHandler.VowLevel;

            List<GunEntity> targets;
            long fullExp = love.Threshold(Math.Min(targetLevel, love.Cap));
            lock (AccountLock.For(uid))
            {
                targets = guns.GetPlayerGuns(uid).Where(g => (request.GunId ?? 0) == 0 || g.GunId == request.GunId).ToList();
                if (targets.Count == 0)
                    return Results.NotFound(new { error = (request.GunId ?? 0) == 0 ? "La cuenta no tiene personajes." : "La cuenta no tiene ese personaje." });

                uint levelPaid = (1u << (int)(targetLevel + 1)) - 1; // bit 0 = mask ready, bits 2..level = rewards already paid
                uint specPaid = uint.MaxValue & ~1u;                 // LoveSpecData bits 1..31
                foreach (GunEntity gun in targets)
                {
                    gun.LoveLevel = targetLevel;
                    gun.LoveExp = fullExp;
                    if (targetLevel >= LoveHandler.VowLevel && gun.GunTalentConsume.GetValueOrDefault(LoveHandler.VowTimeKey) == 0)
                        gun.GunTalentConsume[LoveHandler.VowTimeKey] = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    if (targetLevel < LoveHandler.VowLevel)
                        gun.GunTalentConsume.Remove(LoveHandler.VowTimeKey); // lowered below the vow: the vow is undone (the ring stays paid)
                    if (targetLevel >= LoveHandler.VowLevel)
                        gun.GunTalentConsume[LoveHandler.RingPaidKey] = 1;
                    // Levels already paid stay paid when lowering, so raising again by play does not pay them twice.
                    gun.GunTalentConsume[LoveService.LevelPaidKey] = levelPaid | gun.GunTalentConsume.GetValueOrDefault(LoveService.LevelPaidKey);
                    gun.GunTalentConsume[LoveService.SpecPaidKey] = specPaid;
                    _ = loveBackfill.Claim(uid, gun.GunId); // marks the level-5 projection as served (nothing is granted here)
                }
                guns.Save();
            }
            IReadOnlyList<PublicTalentHandler.ExtraItem> keys = targetLevel >= 5
                ? loveBackfill.BackfillAffinityKeys(uid)
                : [];

            List<Google.Protobuf.IMessage> live = [];
            foreach (GunEntity gun in targets)
                live.Add(new SC_LoveLevelUpdate { GunId = gun.GunId, JLHFICPMAEI = gun.LoveLevel, FDKIHAPHHPD = 0 });
            foreach (PublicTalentHandler.ExtraItem key in keys)
                live.Add(new SC_NewPublicTalentSkillItem { PublicSkillItem = PublicTalentHandler.ToProto(key.Id, key.StcId, 0) });
            live.Add(gunList.Build(uid));
            Connection? connection = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
            if (connection is not null)
            {
                try { connection.SendAutoEncrypted(live.ToArray()); }
                catch (Exception ex) { loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push the love update to account {Uid}.", uid); }
            }

            await AuditAsync(app, uid, "character.love_max", new { count = targets.Count, gunId = request.GunId, level = targetLevel, keysAdded = keys.Count });
            return Results.Ok(new { uid, updated = targets.Count, loveLevel = targetLevel, loveExp = fullExp, keysAdded = keys.Count, online = connection is not null });
        });

        // GM "stories unlock all": every lobby story (LobbyGunStoryData) of the owned dolls is written as claimed, from the table, so
        // new dolls/stories of a later version are included; the story rewards are not granted again.
        api.MapPost("/accounts/{uid}/stories/unlock-all", async (uint uid,
            GriffinDbContext db, ITableService tables, IAccountStateService accountState, IGunService guns, ConnectionManager connections) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });
            int added = UnlockAllLobbyStories(tables, accountState, guns, uid);
            await AuditAsync(app, uid, "story.unlock_all", new { added });
            return Results.Ok(new { uid, added, online = connections.Connections.Any(c => c.Account?.Uid == uid) });
        });

        // GM "full clear": all story progress of the account is built from the installed client tables, so a game update or a new
        // account only needs one call again — stages + challenges (StageData), 3D plots (Avg3dDuoStageData), hard-mode plot stages
        // and their story screen (DifficultyStoryData) and every doll's lobby stories (LobbyGunStoryData).
        api.MapPost("/accounts/{uid}/full-clear", async (uint uid,
            GriffinDbContext db, ITableService tables, IAccountStateService accountState, IAvgDuoService avgDuo, IGunService guns,
            ConnectionManager connections) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });

            Dictionary<string, StageRecord> previous = accountState.Get<Dictionary<string, StageRecord>>(uid, "stage.records") ?? [];
            Dictionary<string, StageRecord> records = new(previous.Count + 1024);
            Dictionary<string, HashSet<uint>> challenges = [];
            const long DefaultFirstPass = 1728667765; // the timestamp of the original full-clear records
            int stageRows = 0;
            foreach (StageData stage in tables.GetTable<StageData>())
            {
                if (stage.Id == 0) continue;
                string key = stage.Id.ToString();
                long firstPass = previous.TryGetValue(key, out StageRecord? old) && old.FirstPassTime != 0 ? old.FirstPassTime : DefaultFirstPass;
                records[key] = new StageRecord
                {
                    StageId = stage.Id,
                    FirstPassTime = firstPass,
                    CompleteChallenges = StageResultHandler.ChallengeMask(stage, stage.ChallengeList),
                    HKEGGELDDEP = 1,
                    MCDNPPCAFOK = true,
                };
                if (stage.ChallengeList.Count > 0)
                    challenges[key] = new HashSet<uint>(stage.ChallengeList);
                stageRows++;
            }
            accountState.Set(uid, "stage.records", records);
            accountState.Set(uid, "stage.challenge_ids", challenges);

            avgDuo.AddAllAvgDuo(uid);

            Dictionary<uint, DifficultHandler.DifficultStoryState> difficult =
                accountState.Get<Dictionary<uint, DifficultHandler.DifficultStoryState>>(uid, "difficult.stories") ?? [];
            HashSet<uint> clues = accountState.Get<HashSet<uint>>(uid, "difficult.cleared") ?? [];
            int difficultRows = 0;
            foreach (DifficultyStoryData row in tables.GetTable<DifficultyStoryData>())
            {
                if (row.Id == 0) continue;
                clues.Add(row.Id);
                DifficultHandler.DifficultStoryState state = difficult.GetValueOrDefault(row.Id) ?? new DifficultHandler.DifficultStoryState();
                state.Unlocked = true;
                difficult[row.Id] = state;
                difficultRows++;
            }
            accountState.Set(uid, "difficult.cleared", clues);
            accountState.Set(uid, "difficult.stories", difficult);

            int storiesAdded = UnlockAllLobbyStories(tables, accountState, guns, uid);
            await AuditAsync(app, uid, "account.full_clear", new { stages = stageRows, challengeStages = challenges.Count, difficultRows, storiesAdded });
            return Results.Ok(new
            {
                uid, stages = stageRows, challengeStages = challenges.Count, difficultStories = difficultRows, storiesAdded,
                online = connections.Connections.Any(c => c.Account?.Uid == uid),
                note = "El cliente conectado debe volver a iniciar sesión para ver el estado nuevo.",
            });
        });

        api.MapPost("/accounts/{uid}/clean", async (uint uid, CleanRequest request,
            GriffinDbContext db, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (request.ConfirmUid != uid)
                return Results.BadRequest(new { error = "Para confirmar, confirmUid debe coincidir exactamente con el UID objetivo." });
            string type = (request.Type ?? "").Trim().ToLowerInvariant();
            if (type is not ("items" or "resources"))
                return Results.BadRequest(new { error = "type debe ser 'items' o 'resources'." });

            AccountEntity? account = await db.Accounts.SingleOrDefaultAsync(a => a.Uid == uid);
            if (account is null) return Results.NotFound(new { error = "No existe esa cuenta." });
            int targetType = type == "resources" ? ResourceService.ResourceItemType : -1;
            List<ItemEntity> rows = await db.Items.Where(i => i.Account.Uid == uid
                && (targetType < 0 ? i.Type != ResourceService.ResourceItemType : i.Type == targetType)).ToListAsync();
            foreach (ItemEntity row in rows) row.Count = 0;
            await db.SaveChangesAsync();

            if (type == "resources")
            {
                SC_ResourceUpdate update = new();
                foreach (ItemEntity row in rows) update.ResourceEx[row.ItemId] = 0;
                SendLive(connections, uid, update, loggerFactory);
            }
            else
            {
                SC_Items update = new();
                foreach (ItemEntity row in rows) update.Items[row.ItemId] = 0;
                SendLive(connections, uid, update, loggerFactory);
            }

            await AuditAsync(app, uid, "inventory.clean", new { type, zeroedItems = rows.Count });
            return Results.Ok(new { uid, type, zeroedItems = rows.Count, online = connections.Connections.Any(c => c.Account?.Uid == uid) });
        });

        api.MapGet("/commands", (CommandRegistry registry) => Results.Ok(registry.GetAll()
            .Where(c => c.AllowedSources.HasFlag(CommandSource.Console))
            .OrderBy(c => c.Name)
            .Select(c => new { c.Name, c.Description, c.Usage })));

        api.MapPost("/commands", async (CommandRequest request, CommandRegistry registry,
            CommandDispatcher dispatcher) =>
        {
            if (string.IsNullOrWhiteSpace(request.Command) || request.Command.Length > 500)
                return Results.BadRequest(new { error = "Escribe un comando de hasta 500 caracteres." });
            (string? name, _) = CommandParser.Parse(request.Command);
            if (name is null || !registry.TryGet(name, out CommandRegistration? registration)
                || !registration.AllowedSources.HasFlag(CommandSource.Console))
                return Results.BadRequest(new { error = "Ese comando no está habilitado para administración por consola." });
            List<string> output = [];
            dispatcher.Dispatch(request.Command, CommandSource.Console, clientReplyCallback: output.Add);
            await AuditAsync(app, null, "command.execute", new { command = name });
            return Results.Ok(new { command = name, output });
        });

        api.MapGet("/remoulding/traits-catalog", (ITableService tables) =>
        {
            var catalog = tables.GetTable<FeaturesEntryData>().Select(r => new
            {
                id = r.Id,
                name = $"Trait #{r.Id}",
                type = TableFields.U(r, 7),
                group = TableFields.U(r, 8),
                level = TableFields.U(r, 9),
                value = TableFields.U(r, 12),
            });
            return Results.Ok(catalog);
        });

        api.MapGet("/accounts/{uid}/remoulding/characters", async (uint uid, GriffinDbContext db, IGunService guns, IAccountStateService accountState) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });
            var characters = guns.GetPlayerGuns(uid)
                .Where(RemouldingPlugins.HasCore)
                .Select(g => new
                {
                    id = g.GunId,
                    level = g.Level,
                    coreLevel = RemouldingCores.LevelOf(g),
                    slots = RemouldingPlugins.SlotsOf(accountState, uid, g.GunId).Select(s => s.ToString()).ToArray(),
                });
            return Results.Ok(new { uid, characters });
        });

        api.MapGet("/accounts/{uid}/remoulding/slots/{gunId}", async (uint uid, uint gunId, GriffinDbContext db, ITableService tables, IAccountStateService accountState) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });
            SC_GunRemouldingPlugins catalog = PluginInventory.Catalog(tables, accountState, uid);
            Dictionary<ulong, GunRemouldingPlugin> byId = catalog.RemouldingPlugins.ToDictionary(p => p.Id);
            ulong[] slotIds = RemouldingPlugins.SlotsOf(accountState, uid, gunId);
            var slots = slotIds.Select((pluginUid, idx) =>
            {
                byId.TryGetValue(pluginUid, out GunRemouldingPlugin? plugin);
                uint? stcId = plugin?.StcId;
                int? type = stcId is > 0 ? (int)((stcId.Value / 100) % 10) : null;
                var entries = plugin?.ACEIFDEGLMH.Select(id => new
                {
                    id,
                    name = $"Trait #{id}",
                    level = (int)(id % 100),
                }).ToArray() ?? [];
                return new
                {
                    slot = idx + 1,
                    pluginId = pluginUid == 0 ? null : pluginUid.ToString(),
                    editable = plugin is not null,
                    coreId = stcId,
                    stcId,
                    type,
                    entries,
                };
            });
            return Results.Ok(new { uid, gunId, slots });
        });

        api.MapGet("/accounts/{uid}/remoulding/plugins", async (uint uid, GriffinDbContext db, ITableService tables, IAccountStateService accountState) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });
            SC_GunRemouldingPlugins catalog = PluginInventory.Catalog(tables, accountState, uid);
            var plugins = catalog.RemouldingPlugins.Select(p =>
            {
                uint stcId = p.StcId;
                int type = (int)((stcId / 100) % 10);
                int rank = (int)((stcId / 1000) % 10);
                return new
                {
                    pluginId = p.Id.ToString(),
                    stcId,
                    row = (uint?)null,
                    type,
                    rank,
                    gunId = RemouldingPlugins.GunOf(accountState, uid, p.Id),
                    locked = p.MDFIDAFPBJN,
                    entries = p.ACEIFDEGLMH.ToArray(),
                    traits = p.ACEIFDEGLMH.Select(id => new { id, level = (int)(id % 100), type }).ToArray(),
                };
            });
            return Results.Ok(plugins);
        });

        api.MapPost("/accounts/{uid}/remoulding/core-level", async (uint uid, RemouldingCoreLevelRequest request, GriffinDbContext db,
            IGunService guns, IGunListService gunList, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });
            if (request.Level < 1 || request.Level > RemouldingCores.MaxLevel)
                return Results.BadRequest(new { error = $"El nivel debe estar entre 1 y {RemouldingCores.MaxLevel}." });

            lock (AccountLock.For(uid))
            {
                var gun = guns.GetPlayerGuns(uid).FirstOrDefault(g => g.GunId == request.GunId);
                if (gun is null || !RemouldingPlugins.HasCore(gun))
                    return Results.NotFound(new { error = "Ese personaje no tiene núcleo." });
                RemouldingCores.SetLevel(gun, request.Level);
                guns.Save();
            }

            Connection? connection = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
            if (connection is not null)
            {
                try { connection.SendAutoEncrypted(gunList.Build(uid)); }
                catch (Exception ex) { loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push the core level to account {Uid}.", uid); }
            }

            await AuditAsync(app, uid, "remoulding.core_level", new { gunId = request.GunId, level = request.Level });
            return Results.Ok(new { uid, gunId = request.GunId, coreLevel = request.Level });
        });

        api.MapPost("/accounts/{uid}/remoulding/traits", async (uint uid, RemouldingTraitsRequest request, GriffinDbContext db, ITableService tables, IAccountStateService accountState, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid)) return Results.NotFound(new { error = "No existe esa cuenta." });
            if (!ulong.TryParse(request.PluginId, out ulong pluginId) || pluginId == 0)
                return Results.BadRequest(new { error = "pluginId inválido." });
            if (request.Traits is null || request.Traits.Count == 0)
                return Results.BadRequest(new { error = "Indica al menos un rasgo (trait)." });
            if (!PluginInventory.SetTraits(tables, accountState, uid, pluginId, request.Traits))
                return Results.BadRequest(new { error = "No se encontró el chip o los rasgos indicados." });

            SC_GunRemouldingPlugins updated = PluginInventory.Catalog(tables, accountState, uid);
            foreach (GunRemouldingPlugin plugin in updated.RemouldingPlugins)
                plugin.GunId = RemouldingPlugins.GunOf(accountState, uid, plugin.Id);
            SendLive(connections, uid, updated, loggerFactory);

            await AuditAsync(app, uid, "remoulding.traits", new { pluginId = request.PluginId, traits = request.Traits });
            return Results.Ok(new { uid, pluginId = request.PluginId, traits = request.Traits });
        });

        api.MapGet("/accounts/{uid}/weapon-mods", async (uint uid, GriffinDbContext db, ITableService tables,
            IWeaponService weaponService, IWeaponModService weaponModService, IAccountStateService accountState) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            WeaponEntity[] weapons = weaponService.GetPlayerWeapons(uid);
            WeaponModEntity[] mods = weaponModService.GetPlayerWeaponMods(uid);
            Dictionary<string, ModRefineState> allRefine = ModPolarity.All(accountState, uid);
            Dictionary<uint, WeaponModEntity> modById = mods.ToDictionary(m => m.Id);

            Dictionary<uint, WeaponModData> modDataById = [];
            foreach (WeaponModData row in tables.GetTable<WeaponModData>())
                modDataById[row.Id] = row;

            Dictionary<uint, uint[]> affixPlans = [];
            foreach (AffixPlanIdData row in tables.GetTable<AffixPlanIdData>())
                affixPlans[TableFields.U(row, 1)] = [TableFields.U(row, 2), TableFields.U(row, 3), TableFields.U(row, 4), TableFields.U(row, 5)];

            Dictionary<uint, uint[]> affixGroupMembers = [];
            foreach (AffixGroupByAffixGroupData row in tables.GetTable<AffixGroupByAffixGroupData>())
                affixGroupMembers[TableFields.U(row, 1)] = TableFields.List(row, 2).ToArray();

            Dictionary<uint, (uint Property, uint Kind, uint Min, uint Max, uint Step)> affixRows = [];
            foreach (AffixGroupData row in tables.GetTable<AffixGroupData>())
                affixRows[TableFields.U(row, 1)] = (TableFields.U(row, 3), TableFields.U(row, 4), TableFields.U(row, 5), TableFields.U(row, 6), TableFields.U(row, 7));

            Dictionary<uint, uint[]> powerPlans = [];
            foreach (ModPowerBySuitPlanIdData row in tables.GetTable<ModPowerBySuitPlanIdData>())
                powerPlans[TableFields.U(row, 1)] = TableFields.List(row, 2).ToArray();

            var weaponList = weapons
                .OrderBy(w => w.GunId == 0 ? 1 : 0)
                .ThenBy(w => w.WeaponId)
                .ThenBy(w => w.Id)
                .Select(weapon =>
                {
                    var slots = Enumerable.Range(0, 4).Select(slotIndex =>
                    {
                        uint equippedModId = weapon.EquippedModIds is not null && slotIndex < weapon.EquippedModIds.Length
                            ? weapon.EquippedModIds[slotIndex]
                            : 0;
                        WeaponModEntity? mod = equippedModId != 0 && modById.TryGetValue(equippedModId, out WeaponModEntity? found) ? found : null;
                        if (mod is null)
                        {
                            return (object)new
                            {
                                slot = slotIndex + 1,
                                mod = (object?)null,
                            };
                        }

                        ModRefineState refine = ModPolarity.From(allRefine, mod.Id);
                        modDataById.TryGetValue(mod.WeaponModId, out WeaponModData? modData);
                        uint rank = modData is null ? 0 : TableFields.U(modData, 3);
                        uint affixPlanId = modData is null ? 0 : TableFields.U(modData, 11);
                        uint powerPlanId = modData is null ? 0 : TableFields.U(modData, 12);
                        affixPlans.TryGetValue(affixPlanId, out uint[]? plan);

                        var affixes = Enumerable.Range(0, 4).Select(s =>
                        {
                            uint pair = (uint)((mod.Field7 >> (s * 16)) & 0xFFFF);
                            uint property = pair >> 8;
                            uint value = pair & 0xFF;
                            uint calibrationPermille = ModPolarity.PermilleOf(refine.Polarity, s);

                            List<object> options = [];
                            uint matchedKind = 1;
                            if (plan is not null && plan[s] != 0 && affixGroupMembers.TryGetValue(plan[s], out uint[]? candidateIds))
                            {
                                HashSet<uint> seenProps = [];
                                foreach (uint cid in candidateIds)
                                {
                                    if (!affixRows.TryGetValue(cid, out var row) || row.Property == 0 || !seenProps.Add(row.Property))
                                        continue;
                                    if (row.Property == property)
                                        matchedKind = row.Kind;
                                    options.Add(new
                                    {
                                        property = row.Property,
                                        kind = row.Kind,
                                        min = row.Min,
                                        max = row.Max,
                                        step = row.Step,
                                        tiers = ModAffixes.Tiers(row.Min, row.Max, row.Step),
                                    });
                                }
                            }

                            return new
                            {
                                slot = s + 1,
                                enabled = options.Count > 0,
                                property,
                                value,
                                kind = matchedKind,
                                calibrationPermille,
                                options,
                            };
                        }).ToArray();

                        uint[] availablePowers = powerPlanId != 0 && powerPlans.TryGetValue(powerPlanId, out uint[]? powers)
                            ? powers
                            : [];
                        uint powerId = ModPower.PowerOf(tables, mod, customPowerId: refine.CustomPowerId);
                        uint effectId = ModPower.EffectIdOf(tables, mod, customPowerId: refine.CustomPowerId);

                        return (object)new
                        {
                            slot = slotIndex + 1,
                            mod = new
                            {
                                modId = mod.Id,
                                modUid = mod.Uid.ToString(),
                                weaponModId = mod.WeaponModId,
                                rank,
                                level = mod.Level,
                                locked = mod.Field5 != 0,
                                powerId,
                                effectId,
                                availablePowers,
                                affixes,
                            },
                        };
                    }).ToArray();

                    bool hasAttachments = weapon.EquippedModIds is not null
                        && weapon.EquippedModIds.Take(4).Any(id => id != 0 && modById.ContainsKey(id));

                    return new
                    {
                        weaponInstanceId = weapon.Id,
                        weaponId = weapon.WeaponId,
                        level = weapon.Level,
                        breakTimes = weapon.BreakTimes,
                        gunId = weapon.GunId,
                        hasAttachments,
                        slots,
                    };
                }).ToArray();

            return Results.Ok(new { uid, weapons = weaponList });
        });

        api.MapPost("/accounts/{uid}/weapons/{weaponId}/stats", async (uint uid, uint weaponId, WeaponStatsRequest request,
            GriffinDbContext db, IWeaponRepository weaponRepository, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (request.Level is < 1 or > 60)
                return Results.BadRequest(new { error = "Level must be between 1 and 60." });
            if (request.BreakTimes is < 1 or > 6)
                return Results.BadRequest(new { error = "BreakTimes must be between 1 and 6 (V1–V6)." });
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            WeaponEntity? weapon;
            lock (AccountLock.For(uid))
            {
                weapon = weaponRepository.GetWeaponsByUid(uid).FirstOrDefault(w => w.Id == weaponId);
                if (weapon is null)
                    return Results.NotFound(new { error = "Weapon not found on this account." });

                weapon.Level = request.Level;
                weapon.CurExp = 0;
                weapon.BreakTimes = request.BreakTimes;
                weaponRepository.SaveChanges();
            }

            Connection? live = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
            if (live is not null)
            {
                try
                {
                    live.SendAutoEncrypted<Google.Protobuf.IMessage>(
                        new SC_GunWeaponUp { Id = weapon.Id, Level = (uint)weapon.Level, Exp = weapon.CurExp },
                        new SC_GunWeaponBreak { Id = weapon.Id, BreakTimes = (uint)weapon.BreakTimes });
                }
                catch (Exception ex)
                {
                    loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push weapon stats update to account {Uid}.", uid);
                }
            }

            await AuditAsync(app, uid, "weapon.stats", new { weaponInstanceId = weapon.Id, weapon.WeaponId, weapon.Level, weapon.BreakTimes });
            return Results.Ok(new
            {
                uid,
                weaponInstanceId = weapon.Id,
                weaponId = weapon.WeaponId,
                level = weapon.Level,
                breakTimes = weapon.BreakTimes,
                online = live is not null,
            });
        });

        api.MapPost("/accounts/{uid}/weapon-mods/{modId}", async (uint uid, uint modId, UpdateWeaponModRequest request,
            GriffinDbContext db, ITableService tables, IWeaponModRepository weaponModRepository,
            IAccountStateService accountState, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });
            if (request.Affixes is null || request.Affixes.Count > 4)
                return Results.BadRequest(new { error = "Affixes must contain between 0 and 4 slots." });

            WeaponModEntity? mod;
            ulong newField7 = 0;
            ulong newPolarity = 0;
            uint savedPowerId = 0;

            lock (AccountLock.For(uid))
            {
                mod = weaponModRepository.GetWeaponModsByUid(uid).FirstOrDefault(m => m.Id == modId);
                if (mod is null)
                    return Results.NotFound(new { error = "Attachment not found on this account." });

                for (int s = 0; s < request.Affixes.Count; s++)
                {
                    WeaponModAffixSlotRequest slotReq = request.Affixes[s];
                    if (slotReq.CalibrationPermille > 2000)
                        return Results.BadRequest(new { error = $"Calibration permille for slot {s + 1} must be between 0 and 2000." });

                    if (slotReq.Property == 0 && slotReq.Value == 0)
                        continue;

                    if (slotReq.Property == 0 || slotReq.Property > 0xFF || slotReq.Value == 0 || slotReq.Value > 0xFF)
                        return Results.BadRequest(new { error = $"Invalid affix property/value in slot {s + 1}." });

                    var range = ModAffixes.RangeOf(tables, mod.WeaponModId, s, slotReq.Property);
                    if (range is null)
                        return Results.BadRequest(new { error = $"Property {slotReq.Property} is not valid for slot {s + 1} of this attachment." });

                    List<uint> tiers = ModAffixes.Tiers(range.Value.Min, range.Value.Max, range.Value.Step);
                    if (!tiers.Contains(slotReq.Value))
                        return Results.BadRequest(new { error = $"Value {slotReq.Value} is not a valid tier for property {slotReq.Property} in slot {s + 1}." });

                    newField7 |= ((ulong)(slotReq.Property << 8) | slotReq.Value) << (s * 16);
                    if (slotReq.CalibrationPermille > 0)
                        newPolarity |= (ulong)(0x1000 | (slotReq.CalibrationPermille & 0xFFF)) << (s * 16);
                }

                WeaponModData? modData = tables.GetTable<WeaponModData>().FirstOrDefault(r => r.Id == mod.WeaponModId);
                uint powerPlanId = modData is null ? 0 : TableFields.U(modData, 12);
                IReadOnlyList<uint> availablePowers = powerPlanId == 0
                    ? []
                    : (tables.GetTable<ModPowerBySuitPlanIdData>().FirstOrDefault(r => TableFields.U(r, 1) == powerPlanId) is { } pRow
                        ? TableFields.List(pRow, 2)
                        : []);

                if (request.PowerId.HasValue && request.PowerId.Value != 0 && !availablePowers.Contains(request.PowerId.Value))
                    return Results.BadRequest(new { error = $"PowerId {request.PowerId.Value} is not valid for this attachment." });

                mod.Field7 = newField7;
                weaponModRepository.SaveChanges();

                ModRefineState refine = ModPolarity.Get(accountState, uid, mod.Id);
                refine.Polarity = newPolarity;
                if (request.PowerId.HasValue)
                    refine.CustomPowerId = request.PowerId.Value;
                ModPolarity.Set(accountState, uid, mod.Id, refine);
                savedPowerId = ModPower.PowerOf(tables, mod, customPowerId: refine.CustomPowerId);
            }

            SendLive(connections, uid, new SC_WeaponModAdvanceEnhance
            {
                Mod = ModPolarity.ToProto(tables, accountState, uid, mod),
            }, loggerFactory);

            await AuditAsync(app, uid, "weapon_mod.update", new { modId = mod.Id, mod.WeaponModId, field7 = newField7, polarity = newPolarity, powerId = savedPowerId });
            return Results.Ok(new
            {
                uid,
                modId = mod.Id,
                weaponModId = mod.WeaponModId,
                field7 = newField7,
                polarity = newPolarity,
                powerId = savedPowerId,
                effectId = ModPower.EffectIdOf(tables, mod, accountState, uid),
                online = connections.Connections.Any(c => c.Account?.Uid == uid),
            });
        });

        // ---- Darkov (危区探遗) GM administration endpoints ---------------------------------------------------------------------------------------

        api.MapGet("/darkov/catalog", (ITableService tables) =>
        {
            Dictionary<long, string> cnTexts = tables.GetTable<LangPackageTableCnData>()
                .GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Content);
            Dictionary<uint, ItemData> itemById = tables.GetTable<ItemData>()
                .Where(r => r.Id != 0).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());

            var items = RawTables.Rows("EsItemData")
                .Where(r => r.U(1) != 0)
                .Select(r =>
                {
                    uint id = (uint)r.U(1);
                    itemById.TryGetValue(id, out ItemData? itemData);
                    string name = itemData?.Name is { Id: > 0 } n ? cnTexts.GetValueOrDefault(n.Id, string.Empty) : string.Empty;
                    uint itemType = (uint)Math.Max(0, itemData?.Type ?? 0);
                    uint rank = (uint)Math.Max(1, itemData?.Rank ?? 1);
                    uint stackMax = (uint)Math.Max(1, r.U(5));
                    uint durMax = (uint)r.U(13);
                    bool isCurrency = id / 10000 == 304;
                    bool isAttachment = id / 10000 == 319;
                    return new
                    {
                        id,
                        name = string.IsNullOrWhiteSpace(name) ? $"EsItem #{id}" : name,
                        itemType,
                        rank,
                        stackMax,
                        durMax,
                        isCurrency,
                        isAttachment,
                    };
                })
                .OrderBy(x => x.itemType)
                .ThenByDescending(x => x.rank)
                .ThenBy(x => x.id)
                .ToArray();

            return Results.Ok(new { items });
        });

        api.MapGet("/accounts/{uid}/darkov", async (uint uid, GriffinDbContext db, IAccountStateService accountState, ConnectionManager connections) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            DarkovProfile profile;
            lock (AccountLock.For(uid))
                profile = DarkovProfiles.Clone(DarkovProfiles.Load(accountState, uid));

            static object[] SerializeSlots(List<DItem?> list) => list
                .Select((it, idx) => it is null ? null : (object)new
                {
                    slot = idx,
                    uid = it.Uid.ToString(CultureInfo.InvariantCulture),
                    cfg = it.Cfg,
                    count = it.Count,
                    durCur = it.DurCur,
                    durMax = it.DurMax,
                    isModDur = it.IsModDur,
                })
                .Where(x => x is not null)
                .ToArray()!;

            uint[] standardCurrencies = [3041006, 3041001, 3041002, 3041003, 3041004, 3041005];
            var allCurrencyIds = standardCurrencies.Concat(profile.Ammo.Keys.OrderBy(k => k)).Distinct().ToArray();
            var currencies = allCurrencyIds.Select(cid => new { id = cid, count = profile.Ammo.GetValueOrDefault(cid) }).ToArray();
            bool online = connections.Connections.Any(c => c.Account?.Uid == uid);
            bool inRaid = DarkovRooms.Active.TryGetValue(uid, out DarkovRoom? activeRoom) && !activeRoom.Finished;

            return Results.Ok(new
            {
                uid,
                online,
                inRaid,
                level = profile.AccountLevel(),
                exp = profile.Exp,
                worldLevel = profile.WorldLevel,
                stashSlots = profile.EffectiveStashSlots(),
                baseStashSlots = profile.StashSlots,
                bagSlots = profile.EffectiveBagSlots(),
                extraBagSlots = profile.ExtraBagSlots,
                safeBoxSlots = profile.SafeBoxSlots,
                attachmentSlots = DarkovProfile.AttachmentStorageSlots,
                currencies,
                stash = SerializeSlots(profile.Stash),
                bag = SerializeSlots(profile.Bag),
                safeBox = SerializeSlots(profile.SafeBox),
                attachmentStorage = SerializeSlots(profile.AttachmentStorage),
                equip = SerializeSlots(profile.Equip),
            });
        });

        api.MapPost("/accounts/{uid}/darkov/items", async (uint uid, DarkovGrantItemRequest request,
            GriffinDbContext db, IAccountStateService accountState, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });
            if (request.ItemId == 0 || request.Count == 0 || request.Count > 10_000_000)
                return Results.BadRequest(new { error = "itemId must be positive and count must be between 1 and 10,000,000." });

            PbMsg? info = RawTables.ById("EsItemData").GetValueOrDefault(request.ItemId);
            if (info is null)
                return Results.BadRequest(new { error = "Item ID does not exist in EsItemData." });

            bool isCurrency = request.ItemId / 10000 == 304;
            bool isWeaponMod = request.ItemId / 1000000 == 306;
            bool isCoComputeUnit = request.ItemId / 10000 == 319;
            uint stackLimit = (uint)Math.Max(1, info.U(5));
            uint durMax = (uint)info.U(13);
            if (!isCurrency && (isWeaponMod || isCoComputeUnit || durMax > 0 || stackLimit <= 1) && request.Count > 50)
                return Results.BadRequest(new { error = "Non-stackable / durability items are capped at 50 per operation." });

            string target = (request.Target ?? "auto").Trim().ToLowerInvariant();
            var changedSlots = new List<PbW>();
            var changedMoney = new HashSet<uint>();
            bool capChanged = false;
            uint addedCount = 0;
            DarkovProfile savedProfile;

            lock (AccountLock.For(uid))
            {
                DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
                if (isCurrency)
                {
                    profile.Ammo[request.ItemId] = (uint)Math.Min(uint.MaxValue, (ulong)profile.Ammo.GetValueOrDefault(request.ItemId) + request.Count);
                    profile.RecordGallery(request.ItemId);
                    changedMoney.Add(request.ItemId);
                    addedCount = request.Count;
                }
                else if (request.ItemId == 3141001)
                {
                    profile.Exp += request.Count;
                    addedCount = request.Count;
                }
                else if (request.ItemId == 3221001)
                {
                    profile.WeekQuestPoints += request.Count;
                    addedCount = request.Count;
                }
                else if (request.ItemId == 33800001)
                {
                    profile.ExtraBagSlots = Math.Min(40, profile.ExtraBagSlots + (int)request.Count);
                    profile.Normalize();
                    capChanged = true;
                    addedCount = request.Count;
                }
                else if (request.ItemId == 33800002)
                {
                    profile.StashSlots = Math.Min(350, profile.StashSlots + (int)request.Count);
                    profile.Normalize();
                    capChanged = true;
                    addedCount = request.Count;
                }
                else if (request.ItemId == 33800003)
                {
                    profile.SafeBoxSlots = Math.Min(9, profile.SafeBoxSlots + (int)request.Count);
                    profile.Normalize();
                    capChanged = true;
                    addedCount = request.Count;
                }
                else
                {
                    (uint Type, List<DItem?> List)[] destinations = target switch
                    {
                        "bag" => [(0u, profile.Bag)],
                        "safebox" => [(1u, profile.SafeBox)],
                        "stash" => [(3u, profile.Stash)],
                        "attachments" => [(11u, profile.AttachmentStorage)],
                        _ when isCoComputeUnit => [(11u, profile.AttachmentStorage)],
                        _ => [(3u, profile.Stash), (0u, profile.Bag)],
                    };
                    addedCount = GrantIntoDarkovContainers(profile, request.ItemId, request.Count, stackLimit, durMax, isWeaponMod, destinations, changedSlots);
                    if (addedCount == 0)
                        return Results.BadRequest(new { error = "Target Darkov container has no free space." });
                }

                DarkovProfiles.Save(accountState, uid, profile);
                savedProfile = DarkovProfiles.Clone(profile);
            }

            PushDarkovLiveUpdate(connections, accountState, uid, savedProfile, changedSlots, changedMoney, fullSync: capChanged || request.ItemId is 3141001 or 3221001, loggerFactory);
            await AuditAsync(app, uid, "darkov.item_grant", new { request.ItemId, requested = request.Count, added = addedCount, target });
            return Results.Ok(new
            {
                uid,
                itemId = request.ItemId,
                countAdded = addedCount,
                target,
                online = connections.Connections.Any(c => c.Account?.Uid == uid),
            });
        });

        api.MapPost("/accounts/{uid}/darkov/items/update", async (uint uid, DarkovUpdateItemRequest request,
            GriffinDbContext db, IAccountStateService accountState, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            var changedSlots = new List<PbW>();
            DarkovProfile savedProfile;
            lock (AccountLock.For(uid))
            {
                DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
                if (!TryResolveDarkovContainer(profile, request.Container, out uint ctype, out List<DItem?>? list) || list is null)
                    return Results.BadRequest(new { error = "Invalid Darkov container." });
                if (request.Slot < 0 || request.Slot >= list.Count || list[request.Slot] is not { } item)
                    return Results.NotFound(new { error = "No item found in that slot." });

                if (request.Count is uint newCount)
                {
                    if (newCount == 0)
                    {
                        list[request.Slot] = null;
                    }
                    else
                    {
                        uint lim = (uint)Math.Max(1, RawTables.ById("EsItemData").GetValueOrDefault(item.Cfg)?.U(5) ?? 999);
                        item.Count = Math.Min(newCount, Math.Max(lim, 9999u));
                    }
                }
                if (request.Repair == true && list[request.Slot] is { DurMax: > 0 } rep)
                    rep.DurCur = rep.DurMax;

                changedSlots.Add(DarkovHub.Slot(ctype, request.Slot, list[request.Slot]));
                DarkovProfiles.Save(accountState, uid, profile);
                savedProfile = DarkovProfiles.Clone(profile);
            }

            PushDarkovLiveUpdate(connections, accountState, uid, savedProfile, changedSlots, [], fullSync: false, loggerFactory);
            await AuditAsync(app, uid, "darkov.item_update", new { request.Container, request.Slot, request.Count, request.Repair });
            return Results.Ok(new { uid, request.Container, request.Slot, updated = true });
        });

        api.MapPost("/accounts/{uid}/darkov/items/remove", async (uint uid, DarkovRemoveItemRequest request,
            GriffinDbContext db, IAccountStateService accountState, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            var changedSlots = new List<PbW>();
            int removedSlots = 0;
            DarkovProfile savedProfile;
            lock (AccountLock.For(uid))
            {
                DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
                if (!TryResolveDarkovContainer(profile, request.Container, out uint ctype, out List<DItem?>? list) || list is null)
                    return Results.BadRequest(new { error = "Invalid Darkov container." });

                if (request.Slot < 0)
                {
                    if (request.ConfirmUid != uid)
                        return Results.BadRequest(new { error = "confirmUid must match target UID to clear an entire container." });
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (list[i] is not null)
                        {
                            list[i] = null;
                            changedSlots.Add(DarkovHub.Slot(ctype, i, null));
                            removedSlots++;
                        }
                    }
                }
                else
                {
                    if (request.Slot >= list.Count || list[request.Slot] is null)
                        return Results.NotFound(new { error = "Slot is already empty." });
                    list[request.Slot] = null;
                    changedSlots.Add(DarkovHub.Slot(ctype, request.Slot, null));
                    removedSlots = 1;
                }

                DarkovProfiles.Save(accountState, uid, profile);
                savedProfile = DarkovProfiles.Clone(profile);
            }

            PushDarkovLiveUpdate(connections, accountState, uid, savedProfile, changedSlots, [], fullSync: request.Slot < 0, loggerFactory);
            await AuditAsync(app, uid, "darkov.item_remove", new { request.Container, request.Slot, removedSlots });
            return Results.Ok(new { uid, request.Container, removedSlots });
        });

        api.MapPost("/accounts/{uid}/darkov/profile", async (uint uid, DarkovUpdateProfileRequest request,
            GriffinDbContext db, IAccountStateService accountState, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            var changedMoney = new HashSet<uint>();
            bool fullSync = false;
            DarkovProfile savedProfile;
            lock (AccountLock.For(uid))
            {
                DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
                if (request.WorldLevel is uint wl)
                {
                    profile.WorldLevel = Math.Clamp(wl, 1u, 6u);
                    fullSync = true;
                }
                if (request.Exp is uint exp)
                {
                    profile.Exp = Math.Min(exp, 50_000_000u);
                    profile.Level = profile.AccountLevel();
                    fullSync = true;
                }
                if (request.StashSlots is int ss)
                {
                    profile.StashSlots = Math.Clamp(ss, DarkovProfile.BaseStashSlots, 350);
                    fullSync = true;
                }
                if (request.SafeBoxSlots is int sb)
                {
                    profile.SafeBoxSlots = Math.Clamp(sb, 1, 9);
                    fullSync = true;
                }
                if (request.ExtraBagSlots is int eb)
                {
                    profile.ExtraBagSlots = Math.Clamp(eb, 0, 40);
                    fullSync = true;
                }
                if (request.Currencies is { Count: > 0 })
                {
                    foreach ((string rawCid, uint amount) in request.Currencies)
                    {
                        if (!uint.TryParse(rawCid, out uint cid) || cid / 10000 != 304) continue;
                        profile.Ammo[cid] = amount;
                        profile.RecordGallery(cid);
                        changedMoney.Add(cid);
                    }
                }
                profile.Normalize();
                DarkovProfiles.Save(accountState, uid, profile);
                savedProfile = DarkovProfiles.Clone(profile);
            }

            PushDarkovLiveUpdate(connections, accountState, uid, savedProfile, [], changedMoney, fullSync: fullSync, loggerFactory);
            await AuditAsync(app, uid, "darkov.profile_update", new { request.WorldLevel, request.Exp, request.StashSlots, request.SafeBoxSlots, request.ExtraBagSlots, currencies = changedMoney.Count });
            return Results.Ok(new
            {
                uid,
                level = savedProfile.AccountLevel(),
                exp = savedProfile.Exp,
                worldLevel = savedProfile.WorldLevel,
                stashSlots = savedProfile.EffectiveStashSlots(),
                safeBoxSlots = savedProfile.SafeBoxSlots,
                bagSlots = savedProfile.EffectiveBagSlots(),
                online = connections.Connections.Any(c => c.Account?.Uid == uid),
            });
        });

        api.MapPost("/accounts/{uid}/darkov/kit", async (uint uid, DarkovKitRequest request,
            GriffinDbContext db, IAccountStateService accountState, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            string kit = (request.Kit ?? "starter_max").Trim().ToLowerInvariant();
            var changedSlots = new List<PbW>();
            var changedMoney = new HashSet<uint>();
            int grantedStacks = 0;
            DarkovProfile savedProfile;

            lock (AccountLock.For(uid))
            {
                DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
                var esItems = RawTables.ById("EsItemData");
                void AddCfg(uint cfg, uint count)
                {
                    if (!esItems.TryGetValue(cfg, out PbMsg? info)) return;
                    if (cfg / 10000 == 304)
                    {
                        profile.Ammo[cfg] = Math.Max(profile.Ammo.GetValueOrDefault(cfg), count);
                        profile.RecordGallery(cfg);
                        changedMoney.Add(cfg);
                        grantedStacks++;
                        return;
                    }
                    uint lim = (uint)Math.Max(1, info.U(5));
                    uint dur = (uint)info.U(13);
                    bool isWeaponMod = cfg / 1000000 == 306;
                    bool isCoComputeUnit = cfg / 10000 == 319;
                    var dests = isCoComputeUnit
                        ? new (uint, List<DItem?>)[] { (11u, profile.AttachmentStorage) }
                        : new (uint, List<DItem?>)[] { (3u, profile.Stash), (0u, profile.Bag) };
                    if (GrantIntoDarkovContainers(profile, cfg, count, lim, dur, isWeaponMod, dests, changedSlots) > 0)
                        grantedStacks++;
                }

                switch (kit)
                {
                    case "currencies":
                        AddCfg(3041006, 1_000_000); // 新克朗
                        AddCfg(3041001, 500_000);   // 空白密钥
                        AddCfg(3041002, 500);       // 制造加急凭证
                        AddCfg(3041003, 100);       // 赛季库扩容凭证
                        AddCfg(3041004, 100);       // 遗失物回收信标
                        AddCfg(3041005, 50_000);    // 深域交换筹码
                        break;
                    case "top_gear":
                        AddCfg(3051026, 1); // 传奇防弹头盔
                        AddCfg(3052026, 1); // 传奇防弹背心
                        AddCfg(3053006, 1); // 传奇战术背包
                        AddCfg(3071016, 270); // 王牌轻型穿甲弹
                        AddCfg(3072016, 240); // 王牌中型穿甲弹
                        AddCfg(3073016, 80);  // 王牌重型穿甲弹
                        AddCfg(3074016, 80);  // 王牌穿甲霰弹
                        AddCfg(3130205, 10);  // 高级医疗补充包
                        AddCfg(3130404, 10);  // 顶级散热器
                        AddCfg(3130601, 5);   // 负重针
                        AddCfg(3130603, 5);   // 移速针
                        AddCfg(3130701, 5);   // 折光匿踪剂
                        break;
                    default:
                        return Results.BadRequest(new { error = "Unknown kit. Allowed: currencies, top_gear." });
                }

                DarkovProfiles.Save(accountState, uid, profile);
                savedProfile = DarkovProfiles.Clone(profile);
            }

            PushDarkovLiveUpdate(connections, accountState, uid, savedProfile, changedSlots, changedMoney, fullSync: true, loggerFactory);
            await AuditAsync(app, uid, "darkov.kit", new { kit, grantedStacks });
            return Results.Ok(new { uid, kit, grantedStacks, online = connections.Connections.Any(c => c.Account?.Uid == uid) });
        });

        api.MapGet("/accounts/{uid}/darkov/quests", async (uint uid,
            GriffinDbContext db, ITableService tables, IAccountStateService accountState, ConnectionManager connections) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            Dictionary<long, string> cnLang = tables.GetTable<LangPackageTableCnData>()
                .GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Content);

            DarkovProfile profile;
            lock (AccountLock.For(uid))
                profile = DarkovProfiles.Clone(DarkovProfiles.Load(accountState, uid));

            bool online = connections.Connections.Any(c => c.Account?.Uid == uid);
            bool inRaid = DarkovRooms.Active.TryGetValue(uid, out DarkovRoom? activeRoom) && !activeRoom.Finished;
            DarkovQuestSnapshot snapshot = DarkovQuestChain.Inspect(profile, cnLang);

            return Results.Ok(new
            {
                uid,
                online,
                inRaid,
                worldLevel = snapshot.WorldLevel,
                heroes = snapshot.Heroes,
                summary = new
                {
                    totalCount = snapshot.TotalCount,
                    claimedCount = snapshot.ClaimedCount,
                    activeCount = snapshot.ActiveCount,
                    currentActiveIds = snapshot.CurrentActiveIds,
                    preservedWeeklyCount = snapshot.PreservedWeeklyCount,
                },
                chapters = snapshot.Chapters,
                quests = snapshot.Quests,
            });
        });

        api.MapPost("/accounts/{uid}/darkov/quests/jump", async (uint uid, DarkovQuestJumpRequest request,
            GriffinDbContext db, ITableService tables, IAccountStateService accountState, ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            Dictionary<long, string> cnLang = tables.GetTable<LangPackageTableCnData>()
                .GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Content);
            var catalog = DarkovQuestChain.BuildCatalog(cnLang);
            var options = new DarkovQuestJumpOptions(
                TargetQuestId: request.TargetQuestId,
                Mode: request.Mode ?? "active",
                DryRun: request.DryRun,
                CleanQuestItems: request.CleanQuestItems,
                ResetQuestGates: request.ResetQuestGates,
                SyncWorldLevel: request.SyncWorldLevel,
                RemoveUnreachedHeroes: request.RemoveUnreachedHeroes);

            if (!DarkovQuestChain.TryValidateOptions(options, catalog, out string normalizedMode, out string? validationError))
                return Results.BadRequest(new { error = validationError });

            bool inRaid = DarkovRooms.Active.TryGetValue(uid, out DarkovRoom? activeRoom) && !activeRoom.Finished;
            if (!request.DryRun && inRaid)
                return Results.Conflict(new { error = "Account is currently in a Darkov raid; extract to the lobby before modifying the quest chain." });

            DarkovQuestJumpResult result;
            List<PbW> changedSlots;
            DarkovProfile? savedProfile = null;
            lock (AccountLock.For(uid))
            {
                DarkovProfile profile = DarkovProfiles.Load(accountState, uid);
                result = DarkovQuestChain.PlanAndApply(profile, options, cnLang, out changedSlots);
                if (!request.DryRun)
                {
                    DarkovProfiles.Save(accountState, uid, profile);
                    savedProfile = DarkovProfiles.Clone(profile);
                }
            }

            bool online = connections.Connections.Any(c => c.Account?.Uid == uid);
            if (!request.DryRun && savedProfile is not null)
            {
                PushDarkovLiveUpdate(connections, accountState, uid, savedProfile, changedSlots, [], fullSync: true, loggerFactory);
                Connection? live = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
                if (live is not null && !inRaid)
                {
                    try
                    {
                        live.SendRawPacketsWith([(DarkovQuests.GetReply, new PbW().B(1, DarkovQuests.List(savedProfile)).ToArray())]);
                    }
                    catch (Exception ex)
                    {
                        loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push Darkov quest chain update (SC 10379) to account {Uid}.", uid);
                    }
                }
                await AuditAsync(app, uid, "darkov.quests_jump", new
                {
                    request.TargetQuestId,
                    mode = normalizedMode,
                    claimed = result.WillClaim.Count,
                    reset = result.WillReset.Count,
                    cleanedItems = result.CleanedQuestItems.Count,
                    resetGates = result.ResetGates.Count,
                    heroesAdded = result.HeroesAdded.Count,
                    heroesRemoved = result.HeroesRemoved.Count,
                });
            }

            return Results.Ok(new
            {
                uid,
                online,
                inRaid,
                result.DryRun,
                result.TargetQuestId,
                result.TargetName,
                result.Mode,
                result.WillClaim,
                result.WillReset,
                result.WillActivate,
                result.CleanedQuestItems,
                result.ResetGates,
                result.WorldLevelBefore,
                result.WorldLevelAfter,
                result.HeroesAdded,
                result.HeroesRemoved,
                result.AutoCompletedSteps,
                result.PreservedWeeklyCount,
                result.Loop2ResetIds,
            });
        });

        // Control Room (调度室) GM endpoints: inspect state/dispatches/assessments, finish active dispatches immediately,
        // complete all doll assessments, and update level / weekly dispatch count / production storage.
        api.MapGet("/accounts/{uid}/controlroom", async (uint uid,
            GriffinDbContext db, ITableService tables, IAccountStateService accountState, IGunService guns,
            IControlRoomExamineService examine, ConnectionManager connections) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            ControlRoomHandler.RoomState state;
            lock (AccountLock.For(uid))
                state = ControlRoomHandler.LoadNormalized(accountState, tables, uid);

            uint syncExp = ControlRoomHandler.ComputeSyncExp(guns.GetPlayerGuns(uid));
            List<ControlRoomData> roomRows = tables.GetTable<ControlRoomData>().OrderBy(r => TableFields.U(r, 1)).ToList();
            uint maxLevel = roomRows.Count > 0 ? TableFields.U(roomRows[^1], 1) : 36u;
            ControlRoomData? nextRow = roomRows.FirstOrDefault(r => TableFields.U(r, 1) == state.Level + 1);
            uint nextLevelExp = nextRow is null ? 0u : TableFields.U(nextRow, 2);
            uint nextLevelCost = nextRow is null ? 0u : TableFields.Map(nextRow, 3).Where(p => p.Key == 191001u).Select(p => p.Value).FirstOrDefault();

            int buildingMaterials = await db.Items.AsNoTracking()
                .Where(i => i.Account.Uid == uid && i.ItemId == 191001)
                .Select(i => i.Count)
                .FirstOrDefaultAsync();

            Dictionary<long, string> cnLang = tables.GetTable<LangPackageTableCnData>()
                .GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First().Content);
            Dictionary<uint, ControlRoomDispatchPlaceData> placesById = tables.GetTable<ControlRoomDispatchPlaceData>()
                .Where(p => TableFields.U(p, 1) != 0)
                .GroupBy(p => TableFields.U(p, 1))
                .ToDictionary(g => g.Key, g => g.First());

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var dispatches = state.Dispatches.OrderBy(kv => kv.Key).Select(kv =>
            {
                placesById.TryGetValue(kv.Key, out ControlRoomDispatchPlaceData? place);
                uint duration = place is null ? 72000u : TableFields.U(place, 7);
                if (duration == 0) duration = 72000u;
                long elapsed = Math.Max(0, now - kv.Value.Start);
                long remaining = Math.Max(0, duration - elapsed);
                string placeName = place?.Name is not null && cnLang.TryGetValue(place.Name.Id, out string? nm) ? nm : $"#{kv.Key}";
                return new
                {
                    placeId = kv.Key,
                    placeName,
                    guns = kv.Value.Guns,
                    tags = kv.Value.Tags,
                    startReal = kv.Value.Start,
                    durationSec = duration,
                    remainingSec = remaining,
                    ready = remaining == 0,
                };
            }).ToArray();

            var (stSecPerUnit, _, stCapUnits) = ControlRoomHandler.ComputeStaminaParams(tables, state.Level);
            uint stUnits = stSecPerUnit > 0 ? Math.Min(stCapUnits, (uint)Math.Floor(Math.Max(0, state.StaminaSeconds) / stSecPerUnit)) : 0u;
            var (gainSecPerUnit, _, gainCapUnits) = ControlRoomHandler.ComputeGainParams(tables, state.GainItem, state.Level);
            uint gainUnits = gainSecPerUnit > 0 ? Math.Min(gainCapUnits, (uint)Math.Floor(Math.Max(0, state.GainSeconds) / gainSecPerUnit)) : 0u;
            var (claimedTasks, totalTasks, claimedFinals, totalDolls) = examine.ProgressSummary(uid);

            return Results.Ok(new
            {
                uid,
                online = connections.Connections.Any(c => c.Account?.Uid == uid),
                level = state.Level,
                maxLevel,
                syncExp,
                nextLevelExp,
                nextLevelCost,
                buildingMaterials,
                weeklyCompleted = state.Completed,
                weekKey = state.WeekKey,
                claimedMilestones = state.ClaimedTotals.Count,
                staminaUnits = stUnits,
                staminaCap = stCapUnits,
                gainItem = state.GainItem,
                gainUnits,
                gainCap = gainCapUnits,
                examineTasksClaimed = claimedTasks,
                examineTasksTotal = totalTasks,
                examineFinalsClaimed = claimedFinals,
                examineFinalsTotal = totalDolls,
                dispatches,
            });
        });

        api.MapPost("/accounts/{uid}/controlroom/finish-dispatches", async (uint uid,
            GriffinDbContext db, ITableService tables, IAccountStateService accountState,
            ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            Dictionary<uint, uint> durations = tables.GetTable<ControlRoomDispatchPlaceData>()
                .Where(p => TableFields.U(p, 1) != 0)
                .GroupBy(p => TableFields.U(p, 1))
                .ToDictionary(g => g.Key, g => Math.Max(72000u, TableFields.U(g.First(), 7)));

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            int finished = 0;
            int total = 0;
            ControlRoomHandler.RoomState saved;

            lock (AccountLock.For(uid))
            {
                ControlRoomHandler.RoomState state = ControlRoomHandler.LoadNormalized(accountState, tables, uid);
                total = state.Dispatches.Count;
                foreach ((uint placeId, ControlRoomHandler.Dispatch dispatch) in state.Dispatches)
                {
                    uint dur = durations.GetValueOrDefault(placeId, 72000u);
                    long readyStart = now - dur - 60;
                    if (dispatch.Start > readyStart)
                    {
                        dispatch.Start = readyStart;
                        finished++;
                    }
                }
                accountState.Set(uid, ControlRoomHandler.StateKey, state);
                saved = state;
            }

            Connection? live = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
            if (live is not null)
            {
                try { live.SendBackgroundPush(ControlRoomHandler.BuildInfoMessage(live, saved)); }
                catch (Exception ex) { loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push ControlRoom dispatch completion to account {Uid}.", uid); }
            }

            await AuditAsync(app, uid, "controlroom.finish_dispatches", new { finished, total });
            return Results.Ok(new { uid, finished, total, online = live is not null });
        });

        api.MapPost("/accounts/{uid}/controlroom/complete-examine", async (uint uid,
            GriffinDbContext db, IControlRoomExamineService examine,
            ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            var (newTasks, newFinals, totalTasks, totalDolls, liveMessages) = examine.CompleteAllForGm(uid);

            Connection? live = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
            if (live is not null && liveMessages.Count > 0)
            {
                try
                {
                    foreach (Google.Protobuf.IMessage msg in liveMessages)
                        live.SendBackgroundPush(msg);
                }
                catch (Exception ex)
                {
                    loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push ControlRoom examine completion to account {Uid}.", uid);
                }
            }

            await AuditAsync(app, uid, "controlroom.complete_examine", new { newTasks, newFinals, totalTasks, totalDolls });
            return Results.Ok(new { uid, newTasks, newFinals, totalTasks, totalDolls, online = live is not null });
        });

        api.MapPost("/accounts/{uid}/controlroom/update", async (uint uid, ControlRoomUpdateRequest request,
            GriffinDbContext db, ITableService tables, IAccountStateService accountState,
            ConnectionManager connections, ILoggerFactory loggerFactory) =>
        {
            if (!await db.Accounts.AnyAsync(a => a.Uid == uid))
                return Results.NotFound(new { error = "No existe esa cuenta." });

            uint maxLevel = tables.GetTable<ControlRoomData>().Select(r => TableFields.U(r, 1)).DefaultIfEmpty(36u).Max();
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            ControlRoomHandler.RoomState saved;

            lock (AccountLock.For(uid))
            {
                ControlRoomHandler.RoomState state = ControlRoomHandler.LoadNormalized(accountState, tables, uid);
                if (request.Level is uint lv)
                {
                    uint clamped = Math.Clamp(lv, 1u, maxLevel);
                    if (clamped != state.Level)
                    {
                        var (oldStSec, _, _) = ControlRoomHandler.ComputeStaminaParams(tables, state.Level);
                        var (oldGainSec, _, _) = ControlRoomHandler.ComputeGainParams(tables, state.GainItem, state.Level);
                        double stUnits = oldStSec > 0 ? state.StaminaSeconds / oldStSec : 0;
                        double gainUnits = oldGainSec > 0 ? state.GainSeconds / oldGainSec : 0;
                        state.Level = clamped;
                        var (newStSec, newStCap, _) = ControlRoomHandler.ComputeStaminaParams(tables, state.Level);
                        var (newGainSec, newGainCap, _) = ControlRoomHandler.ComputeGainParams(tables, state.GainItem, state.Level);
                        state.StaminaSeconds = Math.Min(newStCap, stUnits * newStSec);
                        if (newGainSec > 0)
                            state.GainSeconds = Math.Min(newGainCap, gainUnits * newGainSec);
                    }
                }
                if (request.WeeklyCompleted is uint completed)
                    state.Completed = Math.Min(completed, 999u);
                if (request.ResetWeeklyClaims)
                    state.ClaimedTotals.Clear();
                if (request.FillProduction)
                {
                    var (_, stCapSec, _) = ControlRoomHandler.ComputeStaminaParams(tables, state.Level);
                    state.StaminaSeconds = stCapSec;
                    state.StaminaTick = now;
                    var (_, gainCapSec, _) = ControlRoomHandler.ComputeGainParams(tables, state.GainItem, state.Level);
                    if (gainCapSec > 0)
                    {
                        state.GainSeconds = gainCapSec;
                        state.GainTick = now;
                    }
                }
                accountState.Set(uid, ControlRoomHandler.StateKey, state);
                saved = state;
            }

            Connection? live = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
            if (live is not null)
            {
                try { live.SendBackgroundPush(ControlRoomHandler.BuildInfoMessage(live, saved)); }
                catch (Exception ex) { loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push ControlRoom update to account {Uid}.", uid); }
            }

            await AuditAsync(app, uid, "controlroom.update", new { saved.Level, saved.Completed, request.FillProduction, request.ResetWeeklyClaims });
            return Results.Ok(new { uid, level = saved.Level, weeklyCompleted = saved.Completed, fillProduction = request.FillProduction, online = live is not null });
        });

        return app;
    }

    private static bool TryResolveDarkovContainer(DarkovProfile profile, string? name, out uint containerType, out List<DItem?>? list)
    {
        switch ((name ?? "").Trim().ToLowerInvariant())
        {
            case "bag":
                containerType = 0; list = profile.Bag; return true;
            case "safebox":
                containerType = 1; list = profile.SafeBox; return true;
            case "stash":
                containerType = 3; list = profile.Stash; return true;
            case "equip":
                containerType = 5; list = profile.Equip; return true;
            case "attachments":
                containerType = 11; list = profile.AttachmentStorage; return true;
            default:
                containerType = 0; list = null; return false;
        }
    }

    private static uint GrantIntoDarkovContainers(
        DarkovProfile profile, uint cfg, uint amount, uint stackLimit, uint durMax, bool isModDur,
        (uint Type, List<DItem?> List)[] destinations, List<PbW> changedSlots)
    {
        profile.RecordGallery(cfg);
        uint left = amount;
        bool stackable = durMax == 0 && !isModDur && stackLimit > 1;
        if (stackable)
        {
            foreach ((uint ctype, List<DItem?> list) in destinations)
            {
                for (int i = 0; i < list.Count && left > 0; i++)
                {
                    DItem? stack = list[i];
                    if (stack is null || stack.Cfg != cfg || stack.HasDur || stack.Count >= stackLimit) continue;
                    uint add = Math.Min(left, stackLimit - stack.Count);
                    stack.Count += add;
                    left -= add;
                    changedSlots.Add(DarkovHub.Slot(ctype, i, stack));
                }
            }
        }
        foreach ((uint ctype, List<DItem?> list) in destinations)
        {
            for (int i = 0; i < list.Count && left > 0; i++)
            {
                if (list[i] is not null) continue;
                uint add = stackable ? Math.Min(left, stackLimit) : 1u;
                var fresh = new DItem { Uid = profile.NewUid(), Cfg = cfg, Count = add, IsModDur = isModDur };
                if (durMax > 0)
                    fresh.DurCur = fresh.DurMax = durMax;
                list[i] = fresh;
                left -= add;
                changedSlots.Add(DarkovHub.Slot(ctype, i, fresh));
            }
        }
        return amount - left;
    }

    private static void PushDarkovLiveUpdate(
        ConnectionManager connections, IAccountStateService accountState, uint uid, DarkovProfile profile,
        List<PbW> changedSlots, HashSet<uint> changedMoney, bool fullSync, ILoggerFactory loggerFactory)
    {
        Connection? live = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
        if (live is null) return;
        // Avoid colliding with an in-progress raid room snapshot; the DB change persists for when the player returns to hub.
        if (DarkovRooms.Active.TryGetValue(uid, out DarkovRoom? activeRoom) && !activeRoom.Finished)
            return;
        try
        {
            if (changedSlots.Count > 0 || changedMoney.Count > 0)
            {
                byte[] delta = DarkovHub.Update(changedSlots, changedMoney.Count > 0 ? profile : null, changedMoney.Count > 0 ? changedMoney : null);
                live.SendRawPacketsWith([(DarkovHub.ItemUpdate, delta)]);
            }
            if (fullSync)
                DarkovRawHandler.SendInfo(accountState, live);
        }
        catch (Exception ex)
        {
            loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push Darkov GM update to connected account {Uid}.", uid);
        }
    }

    private static bool FixedTimeEquals(string expected, string supplied)
    {
        byte[] left = Encoding.UTF8.GetBytes(expected);
        byte[] right = Encoding.UTF8.GetBytes(supplied);
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }

    private static void SendLive<T>(ConnectionManager connections, uint uid, T message, ILoggerFactory loggerFactory)
        where T : Google.Protobuf.IMessage
    {
        Connection? connection = connections.Connections.FirstOrDefault(c => c.Account?.Uid == uid);
        if (connection is null) return;
        try { connection.SendAutoEncrypted(message!); }
        catch (Exception ex) { loggerFactory.CreateLogger("GmAdmin").LogWarning(ex, "Could not push GM update to connected account {Uid}; persisted change remains available on next refresh.", uid); }
    }

    private static readonly SemaphoreSlim AuditLock = new(1, 1);

    private static async Task AuditAsync(WebApplication app, uint? uid, string operation, object details)
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "logs");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"gm-audit-{DateTime.UtcNow:yyyy-MM-dd}.jsonl");
        string json = JsonSerializer.Serialize(new { atUtc = DateTime.UtcNow, actor = "loopback-gm", uid, operation, details });
        await AuditLock.WaitAsync();
        try
        {
            await File.AppendAllTextAsync(path, json + Environment.NewLine, Encoding.UTF8);
        }
        finally
        {
            AuditLock.Release();
        }
        app.Logger.LogInformation("GM operation {Operation} on account {Uid}", operation, uid);
    }

    private static void AddInventoryCategory(IInventoryService inventory, uint uid, string category)
    {
        switch (category)
        {
            case "gun": inventory.AddAll<GunEntity>(uid); break;
            case "weapon": inventory.AddAll<WeaponEntity>(uid); break;
            case "weaponmod": inventory.AddAll<WeaponModEntity>(uid); break;
            case "weaponskin": inventory.AddAll<WeaponSkinEntity>(uid); break;
            case "weaponmodskin": inventory.AddAll<WeaponModSkinEntity>(uid); break;
            case "costume": inventory.AddAll<CostumeEntity>(uid); break;
            case "costumepart": inventory.AddAll<CostumePartEntity>(uid); break;
            case "background": inventory.AddAll<BackgroundEntity>(uid); break;
            case "avgduo": inventory.AddAll<AvgDuoEntity>(uid); break;
            default: throw new ArgumentOutOfRangeException(nameof(category), category, "Unsupported inventory category.");
        }
    }

    private static int UnlockAllLobbyStories(ITableService tables, IAccountStateService accountState, IGunService guns, uint uid)
    {
        HashSet<uint> owned = guns.GetPlayerGuns(uid).Select(g => g.GunId).ToHashSet();
        List<uint> storyIds = tables.GetTable<LobbyGunStoryData>()
            .Where(row => owned.Contains(TableFields.U(row, 3)))
            .Select(row => TableFields.U(row, 1))
            .Where(id => id != 0)
            .Distinct()
            .ToList();
        List<uint> claimed = accountState.Get<List<uint>>(uid, "lobby.stories") ?? [];
        HashSet<uint> known = claimed.ToHashSet();
        List<uint> added = storyIds.Where(id => known.Add(id)).ToList();
        if (added.Count == 0)
            return 0;
        claimed.AddRange(added);
        claimed.Sort();
        accountState.Set(uid, "lobby.stories", claimed);
        return added.Count;
    }

    private static void AddAllExceptItems(IInventoryService inventory, uint uid)
    {
        foreach (string category in new[] { "gun", "weapon", "weaponmod", "weaponskin", "weaponmodskin", "costume", "costumepart", "background", "avgduo" })
            AddInventoryCategory(inventory, uid, category);
    }

    public sealed record CommanderLevelRequest(uint Level);
    public sealed record GrantItemRequest(uint ItemId, int Count);
    public sealed record ResetPasswordRequest(string? Password);
    public sealed record CharacterRequest(uint GunId, int Level = 1, int? Segment = null);
    public sealed record RemouldingCoreLevelRequest(uint GunId, uint Level);
    public sealed record RemouldingTraitsRequest(string PluginId, List<uint> Traits);
    public sealed record GrantWeaponRequest(uint WeaponId, int Count = 1);
    public sealed record GrantCostumeRequest(uint CostumeId);
    public sealed record GrantWeaponSkinRequest(uint SkinId);
    public sealed record AddAllRequest(string? Category = "all");
    public sealed record GiveAllRequest(string? Kind, int? Count = null, bool Maxed = false);
    public sealed record HelixMaxRequest(uint? GunId);
    public sealed record LoveMaxRequest(uint? GunId = null, uint? Level = null);
    public sealed record CleanRequest(uint ConfirmUid, string? Type);
    public sealed record CommandRequest(string Command);
    public sealed record WeaponStatsRequest(int Level, int BreakTimes);
    public sealed record WeaponModAffixSlotRequest(uint Property, uint Value, uint CalibrationPermille = 0);
    public sealed record UpdateWeaponModRequest(List<WeaponModAffixSlotRequest>? Affixes, uint? PowerId = null);
    public sealed record DarkovGrantItemRequest(uint ItemId, uint Count, string? Target = "auto");
    public sealed record DarkovUpdateItemRequest(string Container, int Slot, uint? Count = null, bool? Repair = null);
    public sealed record DarkovRemoveItemRequest(string Container, int Slot, uint? ConfirmUid = null);
    public sealed record DarkovUpdateProfileRequest(uint? WorldLevel = null, uint? Exp = null, int? StashSlots = null, int? SafeBoxSlots = null, int? ExtraBagSlots = null, Dictionary<string, uint>? Currencies = null);
    public sealed record DarkovKitRequest(string? Kit = "top_gear");
    public sealed record DarkovQuestJumpRequest(
        uint TargetQuestId,
        string? Mode = "active",
        bool DryRun = false,
        bool CleanQuestItems = true,
        bool ResetQuestGates = true,
        bool SyncWorldLevel = true,
        bool RemoveUnreachedHeroes = false);
    public sealed record ControlRoomUpdateRequest(uint? Level = null, uint? WeeklyCompleted = null, bool FillProduction = false, bool ResetWeeklyClaims = false);
}

public sealed record EventOpenRequest(int Days);
