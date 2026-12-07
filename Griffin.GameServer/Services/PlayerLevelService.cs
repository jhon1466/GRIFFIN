using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.GameServer.Handlers;
using Serilog;

namespace Griffin.GameServer.Services;

public interface IPlayerLevelService : IGameService
{
    uint GetLevel(uint uid);
    uint GetExp(uint uid);
    uint GetGunLevelCap(uint uid);
    uint GetWeaponLevelCap(uint uid);
    void EnsureInitialized(uint uid);
    bool AddExp(uint uid, uint amount, List<IMessage> messages, out List<(uint ItemId, uint Count)> upgradeRewards);
}

public sealed class PlayerLevelService(
    IAccountStateService accountState,
    ITableService tableService) : IPlayerLevelService
{
    private const string LevelKey = "player.level";
    private const string ExpKey = "player.exp";
    private const uint MaxLevel = 60;

    private Dictionary<uint, PlayerLevelData>? levelTable;

    private Dictionary<uint, PlayerLevelData> Levels() =>
        levelTable ??= tableService.GetTable<PlayerLevelData>().ToDictionary(row => row.Id);

    public uint GetLevel(uint uid)
    {
        if (!FreshStartOptions.IsEnabled)
            return MaxLevel;

        uint? stored = accountState.Get<uint?>(uid, LevelKey);
        return stored is >= 1 and <= MaxLevel ? stored.Value : FreshStartOptions.InitialLevel;
    }

    public uint GetExp(uint uid)
    {
        if (!FreshStartOptions.IsEnabled)
            return 0;

        return accountState.Get<uint?>(uid, ExpKey) ?? 0u;
    }

    public void EnsureInitialized(uint uid)
    {
        if (!FreshStartOptions.IsEnabled)
            return;

        if (accountState.Get<uint?>(uid, LevelKey) is null)
            accountState.Set(uid, LevelKey, FreshStartOptions.InitialLevel);
        if (accountState.Get<uint?>(uid, ExpKey) is null)
            accountState.Set(uid, ExpKey, 0u);
    }

    public uint GetGunLevelCap(uint uid)
    {
        if (!FreshStartOptions.IsEnabled)
            return MaxLevel;

        uint lv = GetLevel(uid);
        return Levels().TryGetValue(lv, out PlayerLevelData? row) && row.GunLevel > 0 ? row.GunLevel : lv;
    }

    public uint GetWeaponLevelCap(uint uid)
    {
        if (!FreshStartOptions.IsEnabled)
            return MaxLevel;

        uint lv = GetLevel(uid);
        return Levels().TryGetValue(lv, out PlayerLevelData? row) && row.WeaponLevel > 0 ? row.WeaponLevel : lv;
    }

    public bool AddExp(uint uid, uint amount, List<IMessage> messages, out List<(uint ItemId, uint Count)> upgradeRewards)
    {
        upgradeRewards = [];
        if (!FreshStartOptions.IsEnabled || amount == 0)
            return false;

        lock (AccountLock.For(uid))
        {
            EnsureInitialized(uid);
            uint level = GetLevel(uid);
            uint exp = GetExp(uid);

            if (level >= MaxLevel)
            {
                if (exp != 0)
                    accountState.Set(uid, ExpKey, 0u);
                return false;
            }

            exp += amount;
            uint oldLevel = level;
            Dictionary<uint, PlayerLevelData> table = Levels();

            while (level < MaxLevel && table.TryGetValue(level + 1, out PlayerLevelData? nextRow))
            {
                uint needed = nextRow.Exp;
                if (needed == 0 || exp < needed)
                    break;

                exp -= needed;
                level++;

                foreach ((uint itemId, uint count) in nextRow.UpgradeReward)
                {
                    if (count > 0)
                        upgradeRewards.Add((itemId, count));
                }
            }

            if (level >= MaxLevel)
            {
                level = MaxLevel;
                exp = 0;
            }

            accountState.Set(uid, LevelKey, level);
            accountState.Set(uid, ExpKey, exp);
            messages.Add(new SC_LevelUp { Level = level, Exp = exp });
            if (level > oldLevel)
                // the level rewards of the Beginner tab (Regular records) reached by this level-up
                messages.Add(new SC_CommonQuestCountUpdate { Counters = BeginnerLevelService.Build(tableService, accountState, uid, level) });

            if (level > oldLevel)
                Log.Information("Account {Uid} leveled up: {OldLevel} -> {NewLevel} (exp={Exp}).", uid, oldLevel, level, exp);
            else
                Log.Debug("Account {Uid} gained {Amount} exp -> Lv.{Level} ({Exp}).", uid, amount, level, exp);

            return level > oldLevel;
        }
    }
}
