using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Griffin.Common.Table;
using Griffin.Database.Core;
using Griffin.Database.Entities;
using Griffin.GameServer.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Griffin.Admin;

public static partial class GmAdminExtensions
{
    private static void MapLoadouts(WebApplication app, RouteGroupBuilder api)
    {
        api.MapGet("/accounts/{uid}/loadouts", (uint uid, GriffinDbContext db, ITableService tables) =>
        {
            lock (AccountLock.For(uid))
            {
                if (!db.Accounts.Any(a => a.Uid == uid)) return Results.NotFound();
                return Results.Ok(new GmLoadouts(db, tables, uid).Inspect());
            }
        });

        api.MapPost("/accounts/{uid}/loadouts", async (uint uid, LoadoutRequest request, GriffinDbContext db, ITableService tables) =>
        {
            LoadoutResult result;
            try
            {
                result = GmLoadouts.Apply(db, tables, uid, request);
            }
            catch (InvalidLoadout ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (DbUpdateConcurrencyException)
            {
                return Results.Conflict(new { error = "武器或配件已变化，请重新读取账号并核对。" });
            }

            await AuditAsync(app, uid, "weapons.loadouts", new { request.Single?.GunId, request.Single?.Destination, result });
            return Results.Ok(result);
        });
    }
}

public sealed record LoadoutWeapon(uint Serial, uint WeaponId, uint Owner, int Level, int Tier, int Attached);
public sealed record LoadoutSnapshot(uint Uid, string Version, LoadoutWeapon[] Weapons, int Pending, Dictionary<uint, uint> Starters);
public sealed record LoadoutResult(int CreatedWeapons, int CreatedParts, int UpgradedParts, int ReturnedParts);

public sealed class GmLoadouts
{
    private readonly GriffinDbContext db;
    private readonly uint uid;
    private readonly GmLoadoutCatalog catalog;
    private readonly WeaponEntity[] weapons;
    private readonly WeaponModEntity[] mods;
    private readonly Dictionary<uint, GunEntity> guns;
    private readonly AccountStateEntity? state;
    private readonly Dictionary<string, ModRefineState> refinements;
    private readonly List<WeaponEntity> added = [];
    private readonly List<(WeaponEntity? Target, WeaponModEntity[] Mods, PartSpec[] Specs)> sets = [];
    private int upgraded;
    private int returned;

    public GmLoadouts(GriffinDbContext db, ITableService tables, uint uid)
    {
        this.db = db;
        this.uid = uid;
        catalog = new(tables);
        weapons = db.Weapons.Where(w => w.Account.Uid == uid).OrderBy(w => w.Id).ToArray();
        mods = db.WeaponMods.Where(m => m.Account.Uid == uid).OrderBy(m => m.Id).ToArray();
        guns = db.Guns.Where(g => g.Account.Uid == uid).ToDictionary(g => g.GunId);
        state = db.AccountStates.SingleOrDefault(s => s.AccountUid == uid && s.Key == ModPolarity.StateKey);
        // Work against a private copy. The shared cache must never see uncommitted changes.
        refinements = state is null ? [] :
            JsonSerializer.Deserialize<Dictionary<string, ModRefineState>>(state.Json)
            ?? throw new InvalidDataException("Invalid mod.refine state.");
    }

    private string Version(HashSet<uint> starters)
    {
        // A separate, already confirmed character grant can add exactly one bare starter
        // per new doll between review and execution. All other inventory changes invalidate review.
        var inventory = new
        {
            uid,
            weapons = weapons.Where(w => !starters.Contains(w.GunId))
                .Select(w => new { w.Id, w.WeaponId, w.GunId, w.Level, w.CurExp, w.BreakTimes, w.EquippedModIds }),
            guns = guns.Values.Where(g => !starters.Contains(g.GunId)).OrderBy(g => g.GunId)
                .Select(g => new { g.GunId, g.WeaponId }),
            mods = mods.Select(m => new { m.Id, m.WeaponModId, m.Uid, m.Field7 }),
            state = state?.Json
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(inventory)));
    }

    public LoadoutSnapshot Inspect() => new(uid, Version([]),
        weapons.Select(w => new LoadoutWeapon(w.Id, w.WeaponId, w.GunId, w.Level, w.BreakTimes,
            w.EquippedModIds.Count(id => id != 0))).ToArray(),
        mods.Count(m => catalog.Upgrade(m, ModPolarity.From(refinements, m.Id)) != null),
        catalog.Starters.Where(pair => pair.Value != 0 && !guns.ContainsKey(pair.Key)).ToDictionary());

    public static LoadoutResult Apply(GriffinDbContext db, ITableService tables, uint uid, LoadoutRequest request)
    {
        lock (AccountLock.For(uid))
        {
            using var tx = db.Database.BeginTransaction(IsolationLevel.RepeatableRead);
            var account = db.Accounts.SingleOrDefault(a => a.Uid == uid)
                ?? throw new InvalidLoadout("账号不存在。");
            var inventory = new GmLoadouts(db, tables, uid);
            inventory.Plan(request);
            var result = inventory.Save(account);
            tx.Commit();
            AccountStateService.Invalidate(uid, ModPolarity.StateKey);
            return result;
        }
    }

    private void Plan(LoadoutRequest request)
    {
        if ((request.Single is null) == (request.Batch is null) || request.Starters is null)
            throw new InvalidLoadout("请选择一种配装操作。");
        var starters = request.Starters.ToHashSet();
        foreach (uint id in starters)
        {
            var owned = weapons.Where(w => w.GunId == id).ToArray();
            if (id == 0 || !guns.TryGetValue(id, out var gun) || owned.Length != 1 ||
                owned[0].Id != gun.WeaponId || owned[0].WeaponId != catalog.Starters.GetValueOrDefault(id) ||
                owned[0].Level != 1 || owned[0].BreakTimes != 1 || owned[0].EquippedModIds.Any(m => m != 0))
                throw new DbUpdateConcurrencyException();
        }
        if (request.Version != Version(starters)) throw new DbUpdateConcurrencyException();
        if (request.Single is { } single) Single(single);
        else Batch(request.Batch!);
    }

    private WeaponEntity NewWeapon(uint model)
    {
        var weapon = GunService.CreateDefaultWeapon(model, 0);
        added.Add(weapon);
        return weapon;
    }

    private void Fit(WeaponEntity? target, PartSpec[] specs)
    {
        var parts = specs.Select(s => new WeaponModEntity
        {
            WeaponModId = s.ModId, Uid = WeaponModService.GenerateUid(), Field7 = s.Affixes
        }).ToArray();
        if (target != null) returned += target.EquippedModIds.Count(id => id != 0);
        sets.Add((target, parts, specs));
    }

    private GunEntity? equip;
    private WeaponEntity? equipped;

    private void Single(SingleLoadout request)
    {
        var specs = catalog.Resolve(request.Kit);
        uint model = request.Kit.WeaponId, gunId = request.GunId;
        if (!catalog.Compatible(gunId, model) || request.Destination is not ("equip" or "install" or "store"))
            throw new InvalidLoadout("人形、武器或装配方式不匹配。");
        bool storage = request.Destination == "store";
        WeaponEntity? target = null;
        if (!storage || request.Fresh)
        {
            if (request.Level is < 1 or > 60 || request.Tier is < 1 or > 5)
                throw new InvalidLoadout("武器等级或精炼超出范围。");
            if (!request.Fresh)
            {
                var copies = weapons.Where(w => w.WeaponId == model);
                target = copies.FirstOrDefault(w => w.GunId == gunId)
                    ?? copies.FirstOrDefault(w => w.GunId == 0 && !guns.Values.Any(g => g.WeaponId == w.Id));
            }
            target ??= NewWeapon(model);
            if (target.Level != request.Level) target.CurExp = 0;
            target.Level = request.Level;
            target.BreakTimes = request.Tier;
        }
        if (request.Destination == "equip")
        {
            if (!guns.TryGetValue(gunId, out equip)) throw new InvalidLoadout("账号未持有该人形，请先发放人形或选用其他装配方式。");
            foreach (var old in weapons.Where(w => w.GunId == gunId)) old.GunId = 0;
            equipped = target!;
            equipped.GunId = gunId;
        }
        Fit(storage ? null : target, specs);
    }

    private void Batch(BatchLoadout request)
    {
        if (request.Copies is < 0 or > 10 || request.Kits is null || request.Kits.Length > catalog.WeaponCount ||
            (request.Kits.Length == 0 && (request.Copies != 0 || !(request.OwnedParts || request.Refine || request.WeaponLevel))))
            throw new InvalidLoadout("批量配装数量无效。");
        var plans = new Dictionary<uint, PartSpec[]>();
        foreach (var kit in request.Kits)
        {
            if (kit is null || !catalog.Known(kit.WeaponId)) throw new InvalidLoadout("武器型号无效。");
            PartSpec[] resolved = kit.Pieces is { Length: 0 } && request.Copies > 0 ? [] : catalog.Resolve(kit);
            if (!plans.TryAdd(kit.WeaponId, resolved)) throw new InvalidLoadout("武器型号重复。");
        }
        if (request.OwnedParts)
        {
            foreach (var mod in mods)
            {
                var refine = ModPolarity.From(refinements, mod.Id);
                if (catalog.Upgrade(mod, refine) is not { } next) continue;
                mod.Field7 = next.Affixes;
                refine.Polarity = next.Polarity;
                refine.HasBackup = false;
                refine.BackupCount = 0;
                refine.BackupPolarity = refine.CandidateBase = 0;
                refine.Candidates.Clear();
                refinements[mod.Id.ToString()] = refine;
                upgraded++;
            }
        }
        for (int n = 0; n < request.Copies; n++)
            foreach (var id in plans.Keys) NewWeapon(id);

        var byId = mods.ToDictionary(m => m.Id);
        foreach (var weapon in weapons.Concat(added))
        {
            if (request.Refine) weapon.BreakTimes = Math.Max(weapon.BreakTimes, 5);
            if (request.WeaponLevel && weapon.Level < 60) { weapon.Level = 60; weapon.CurExp = 0; }
            if (!plans.TryGetValue(weapon.WeaponId, out var specs) || specs.Length == 0) continue;
            if (weapon.EquippedModIds.Length == specs.Length && specs.Select((spec, i) =>
                byId.TryGetValue(weapon.EquippedModIds[i], out var mod) && Matches(mod, spec)).All(x => x))
                continue;
            Fit(weapon, specs);
        }
    }

    private bool Matches(WeaponModEntity mod, PartSpec spec)
    {
        var refine = ModPolarity.From(refinements, mod.Id);
        return mod.WeaponModId == spec.ModId && mod.Field7 == spec.Affixes &&
            refine.Polarity == spec.Polarity && refine.CustomPowerId == spec.PowerId;
    }

    private LoadoutResult Save(AccountEntity account)
    {
        foreach (var weapon in added) weapon.Account = account;
        db.Weapons.AddRange(added);
        var parts = sets.SelectMany(s => s.Mods).ToArray();
        foreach (var part in parts) part.Account = account;
        db.WeaponMods.AddRange(parts);
        db.SaveChanges(); // Generated IDs are required for the second half of the same transaction.
        if (equip != null) equip.WeaponId = equipped!.Id;
        foreach (var (target, attached, specs) in sets)
        {
            if (target != null) target.EquippedModIds = attached.Select(m => m.Id).ToArray();
            for (int i = 0; i < attached.Length; i++)
                refinements[attached[i].Id.ToString()] = new ModRefineState
                    { Polarity = specs[i].Polarity, CustomPowerId = specs[i].PowerId };
        }
        if (parts.Length != 0 || upgraded != 0)
        {
            var row = state ?? db.AccountStates.Add(new AccountStateEntity { AccountUid = uid, Key = ModPolarity.StateKey }).Entity;
            row.Json = JsonSerializer.Serialize(refinements);
            row.UpdatedAt = DateTime.UtcNow;
        }
        db.SaveChanges();
        return new(added.Count, parts.Length, upgraded, returned);
    }
}
