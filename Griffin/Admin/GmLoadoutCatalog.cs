using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.GameServer.Services;

namespace Griffin.Admin;

public sealed record LoadoutRoll(uint PropertyId, uint Base, uint Calibration);
public sealed record LoadoutPiece(uint? EffectId, LoadoutRoll[] Rolls);
public sealed record LoadoutKit(uint WeaponId, LoadoutPiece[] Pieces);
public sealed record SingleLoadout(uint GunId, LoadoutKit Kit, string Destination, bool Fresh, int Level, int Tier);
public sealed record BatchLoadout(int Copies, bool Refine, bool WeaponLevel, bool OwnedParts, LoadoutKit[] Kits);
public sealed record LoadoutRequest(string Version, uint[] Starters, SingleLoadout? Single, BatchLoadout? Batch);

internal sealed class InvalidLoadout(string message) : Exception(message);
internal sealed record PartSpec(uint ModId, ulong Affixes, ulong Polarity, uint PowerId);

// Resolve part templates and legal values on the server. The editor never submits
// database instance IDs, packed fields or a client-chosen refinement cap.
internal sealed class GmLoadoutCatalog(ITableService tables)
{
    private readonly Dictionary<uint, GunWeaponData> weapons = tables.GetTable<GunWeaponData>().ToDictionary(w => w.Id);
    public int WeaponCount => weapons.Count;
    public bool Known(uint model) => model != 0 && weapons.ContainsKey(model);
    public readonly Dictionary<uint, uint> Starters = tables.GetTable<GunData>()
        .Where(g => g.Id != 0).ToDictionary(g => g.Id, GunService.GetDefaultWeaponId);

    // GunWeaponData[30] lists the four part types in client slot order.
    // WeaponModData[10] = part type * 100 + variant. Choose a stable standard
    // rank-5 variant, not the alternative event affix plan.
    private readonly Dictionary<uint, WeaponModData> parts = tables.GetTable<WeaponModData>()
        .Where(m => TableFields.U(m, 3) == 5 && TableFields.U(m, 11) is 541 or 531)
        .GroupBy(m => TableFields.U(m, 10) / 100).ToDictionary(g => g.Key, g => g.MinBy(m => m.Id)!);
    private readonly Dictionary<uint, uint> effects = tables.GetTable<ModPowerData>()
        .ToDictionary(row => TableFields.U(row, 1), row => TableFields.U(row, 3));
    private readonly Dictionary<uint, IReadOnlyList<uint>> powers = tables.GetTable<ModPowerBySuitPlanIdData>()
        .ToDictionary(row => TableFields.U(row, 1), row => TableFields.List(row, 2));
    private readonly Dictionary<uint, uint[]> levels = [];
    private readonly Dictionary<(uint, int, uint), List<uint>> tiers = [];

    private uint[] Levels(uint id)
    {
        if (!levels.TryGetValue(id, out var result))
            levels[id] = result = ModPolarity.Permilles(tables, id);
        return result;
    }

    private List<uint> Tiers(uint id, int slot, uint property)
    {
        var key = (id, slot, property);
        if (!tiers.TryGetValue(key, out var result))
            tiers[key] = result = ModAffixes.RangeOf(tables, id, slot, property) is { } r
                ? ModAffixes.Tiers(r.Min, r.Max, r.Step) : [];
        return result;
    }

    public bool Compatible(uint gunId, uint weaponId) =>
        weapons.TryGetValue(Starters.GetValueOrDefault(gunId), out var starter) &&
        weapons.TryGetValue(weaponId, out var weapon) && starter.Type == weapon.Type;

    public PartSpec[] Resolve(LoadoutKit kit)
    {
        if (kit is null || !weapons.TryGetValue(kit.WeaponId, out var weapon) || kit.Pieces is not { Length: 4 })
            throw new InvalidLoadout("武器或配件数量无效。");
        var slots = TableFields.List(weapon, 30);
        if (slots.Count != 4) throw new InvalidLoadout("武器槽位与当前数据表不匹配。");
        var result = new PartSpec[4];
        for (int i = 0; i < slots.Count; i++)
        {
            LoadoutPiece piece = kit.Pieces[i];
            if (!parts.TryGetValue(slots[i], out var row) || piece?.Rolls is null ||
                piece.Rolls.Length != (TableFields.U(row, 11) == 541 ? 4 : 3))
                throw new InvalidLoadout("配件部位或词条数量无效。");
            uint plan = TableFields.U(row, 12);
            uint power = 0;
            if (plan != 0 && powers.TryGetValue(plan, out var options))
                power = options.FirstOrDefault(id => effects.GetValueOrDefault(id) == piece.EffectId);
            if (plan == 0 ? piece.EffectId != null : power == 0 || piece.EffectId is null or 0)
                throw new InvalidLoadout("配件套装不适用于该部位。");

            var seen = new HashSet<uint>();
            ulong affixes = 0, polarity = 0;
            for (int j = 0; j < piece.Rolls.Length; j++)
            {
                LoadoutRoll roll = piece.Rolls[j];
                if (roll is null || roll.PropertyId is 0 or > 255 || roll.Base > 255 || !seen.Add(roll.PropertyId)
                    || !Tiers(row.Id, j, roll.PropertyId).Contains(roll.Base)
                    || (roll.Calibration != 0 && !Levels(row.Id).Contains(roll.Calibration)))
                    throw new InvalidLoadout("配件词条重复或数值不在当前数据表的有效档位内。");
                affixes |= (ulong)((roll.PropertyId << 8) | roll.Base) << (j * 16);
                if (roll.Calibration != 0) polarity |= (ulong)(0x1000 | roll.Calibration) << (j * 16);
            }
            result[i] = new(row.Id, affixes, polarity, power);
        }
        return result;
    }

    // Do not change the set, stat identities, number of slots or rank of existing parts.
    public (ulong Affixes, ulong Polarity)? Upgrade(WeaponModEntity mod, ModRefineState state)
    {
        uint max = Levels(mod.WeaponModId).DefaultIfEmpty().Max();
        ulong bits = mod.Field7, polarity = state.Polarity;
        for (int j = 0; j < 4; j++)
        {
            int shift = j * 16;
            uint property = (uint)((bits >> (shift + 8)) & 255);
            if (property == 0) continue;
            var values = Tiers(mod.WeaponModId, j, property);
            if (values.Count == 0) return null;
            bits = (bits & ~(255UL << shift)) | ((ulong)values[^1] << shift);
            if (max != 0)
                polarity = (polarity & ~(65535UL << shift)) | ((ulong)(0x1000 | max) << shift);
        }
        return (bits, polarity) == (mod.Field7, state.Polarity) ? null : (bits, polarity);
    }
}
