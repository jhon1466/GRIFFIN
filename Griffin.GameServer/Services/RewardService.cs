using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.Database.Services;
using Griffin.GameServer.Extensions;
using Serilog;

namespace Griffin.GameServer.Services
{
    /// <summary>What happened when one item id was granted.</summary>
    public sealed record GrantResult(
        bool Granted,
        uint Relate = 0,
        bool NewCharacter = false,
        bool DuplicateCharacter = false,
        IReadOnlyList<uint>? ModIds = null,
        uint TranItem = 0,
        uint TranCount = 1,
        bool FirstWeapon = false)
    {
        // For the shop's single obtained-items window. This is the actual
        // incremental credit, not the cumulative value in SC_LobbyUpGrade.
        public uint LobbyExperience { get; init; }
    }

    /// <summary>
    /// Gives items to an account from an item id, the way the shop, gacha, mail and quests all need it: characters (with
    /// their default weapon, costume and collection indices), weapons (with their default skin), resources (currencies) and
    /// plain items. It also builds the messages that tell the client what appeared, in the order of the official captures.
    /// </summary>
    public interface IRewardService : IGameService
    {
        GrantResult Grant(uint accountUid, uint itemId, int count, List<IMessage> messages);

        GrantResult GrantPurchase(uint accountUid, uint itemId, int count, List<IMessage> messages)
            => Grant(accountUid, itemId, count, messages);

        /// <summary>True when the account already has this outfit, outfit part, weapon skin or accessory skin (the things only owned once).</summary>
        bool OwnsAppearance(uint accountUid, uint itemId);

        /// <summary>"110030:1,110037:2;" → [(110030,1),(110037,2)].</summary>
        IReadOnlyList<(uint ItemId, int Count)> ParseRewards(string? text);
    }

    public sealed class RewardService(
        IInventoryService inventoryService,
        IAccountService accountService,
        ITableService tableService,
        IResourceService resourceService,
        IItemService itemService,
        IStaminaService staminaService,
        IWeaponModService weaponModService,
        IAccountStateService accountState,
        ICostumePartService costumePartService,
        IPlayerLevelService playerLevel,
        IMonthCardService monthCards,
        IServiceProvider services) : IRewardService
    {
        private const uint StaminaItemId = 101;
        private const uint CommanderExpItemId = 200;
        // Resolve only during a grant. The progress service uses IRewardService to
        // deliver newly reached level rewards, including furniture at some levels.
        private ILobbyProgressService Lobby => (ILobbyProgressService)(services.GetService(typeof(ILobbyProgressService))
            ?? throw new InvalidOperationException("Lobby progress service is missing."));

        public GrantResult Grant(uint accountUid, uint itemId, int count, List<IMessage> messages)
            => Deliver(accountUid, itemId, count, messages, purchase: false);

        public GrantResult GrantPurchase(uint accountUid, uint itemId, int count, List<IMessage> messages)
            => Deliver(accountUid, itemId, count, messages, purchase: true);

        private GrantResult Deliver(uint accountUid, uint itemId, int count, List<IMessage> messages, bool purchase)
        {
            RewardDrops.depth++;
            try
            {
                IBattlepassService? pass = itemId is BattlepassService.ExpItem or BattlepassService.LevelItem ? services.GetService(typeof(IBattlepassService)) as IBattlepassService : null;
                uint passLevel = pass?.CurrentLevel(accountUid) ?? 0;
                Services.Darkov.IDarkovSeasonService? dkSeason = itemId is Services.Darkov.DarkovSeasonService.ExpItem
                    or Services.Darkov.DarkovSeasonService.LevelItem
                    or Services.Darkov.DarkovSeasonService.ExtraExpItem
                    ? services.GetService(typeof(Services.Darkov.IDarkovSeasonService)) as Services.Darkov.IDarkovSeasonService
                    : null;
                uint dkLevel = dkSeason?.CurrentLevel(accountUid) ?? 1;
                GrantResult result = GrantCore(accountUid, itemId, count, messages, purchase);
                if (result.Granted)
                {
                    pass?.AddLevelUp(accountUid, passLevel, messages);
                    dkSeason?.OnExpOrLevelGranted(accountUid, dkLevel);
                }
                if (result.Granted && itemId is BattlepassService.PassItem68 or BattlepassService.PassItem128 or BattlepassService.RestartPassItem68)
                    (services.GetService(typeof(IBattlepassService)) as IBattlepassService)?.Upgrade(accountUid, itemId, messages);
                if (result.Granted && itemId is Services.Darkov.DarkovSeasonService.PassItemBase or Services.Darkov.DarkovSeasonService.PassItemAdv)
                    (services.GetService(typeof(Services.Darkov.IDarkovSeasonService)) as Services.Darkov.IDarkovSeasonService)?.Upgrade(accountUid, itemId, messages);
                if (result.Granted && RewardDrops.depth == 1)
                    RewardDrops.current?.Add((itemId, count));
                return result;
            }
            finally
            {
                RewardDrops.depth--;
            }
        }

        private GrantResult GrantCore(uint accountUid, uint itemId, int count, List<IMessage> messages, bool purchase = false)
        {
            if (itemId == 0 || count <= 0)
                return new GrantResult(false);

            AccountEntity account = accountService.GetByUid(accountUid)
                ?? throw new InvalidOperationException($"Account with uid '{accountUid}' was not found.");

            if (tableService.GetTable<GunData>().Any(g => g.Id == itemId))
                return GrantGun(accountUid, account, itemId, messages);

            if (tableService.GetTable<GunWeaponData>().Any(w => w.Id == itemId))
            {
                bool first = !account.Weapons.Any(w => w.WeaponId == itemId);
                uint relate = 0;
                for (int i = 0; i < count; i++)
                    relate = GrantWeapon(accountUid, account, itemId, messages);

                return new GrantResult(true, relate, FirstWeapon: first);
            }

            // a plugin instance item (98xxxx) is a real chip of the core, not a stackable item (A-231)
            if (PluginInventory.IsPluginItem(tableService, itemId))
            {
                IReadOnlyList<ulong> plugins = PluginInventory.Create(tableService, accountState, accountUid, itemId, Math.Max(1, count), messages);
                return new GrantResult(plugins.Count > 0, itemId);
            }

            if (tableService.GetTable<WeaponModData>().Any(m => m.Id == itemId))
            {
                // A weapon mod is not a stackable item: every one that drops is its own instance with its own affixes (A-74), announced the way the
                // client keeps them (SC_NewGunWeaponMod); the result screen then finds it by the id in UserDropCache.relate and shows its effects (A-148).
                List<uint> ids = [];
                for (int i = 0; i < count; i++)
                {
                    WeaponModEntity mod = weaponModService.Create(accountUid, itemId);
                    ids.Add(mod.Id);
                    messages.Add(new SC_NewGunWeaponMod { Mod = Extensions.ProtoExtensions.ToProtoWeaponMod(mod, null, ModPower.EffectIdOf(tableService, mod)) });
                }

                return new GrantResult(true, ids[^1], ModIds: ids);
            }

            if (tableService.GetTable<WeaponSkinData>().Any(skin => skin.Id == itemId))
            {
                if (!account.WeaponSkins.Any(skin => skin.WeaponSkinId == itemId))
                    inventoryService.Add(accountUid, new WeaponSkinEntity { WeaponSkinId = itemId });

                messages.Add(new SC_AddIndex { Type = 60, Id = itemId, Ts = 0 });
                messages.Add(new SC_UpdateGunWeaponSkinItem { PGMKLGCFAOF = { [itemId] = 1 } });
                return new GrantResult(true, Relate: itemId);
            }

            // An accessory skin (WeaponModSkinData, ItemData type 61) is owned through collection index 61 (A-201): as a plain item it went to the
            // bag and the accessory skin stayed locked (the affinity level 7 reward 涂装·狂猎魔犬, A-280).
            if (tableService.GetTable<WeaponModSkinData>().Any(skin => skin.Id == itemId))
            {
                if (!account.WeaponModSkins.Any(skin => skin.WeaponModSkinId == itemId))
                    inventoryService.Add(accountUid, new WeaponModSkinEntity { WeaponModSkinId = itemId });

                messages.Add(new SC_AddIndex { Type = WeaponModSkinItemType, Id = itemId, Ts = 0 });
                return new GrantResult(true, Relate: itemId);
            }

            // Character outfits are ClothesData rows, not ordinary ItemData. Treating
            // them as generic items left index 13 unset, so the client showed a lock even
            // when the reward flow had announced the outfit and the equip handler accepted it.
            if (tableService.GetTable<ClothesData>().Any(clothes => clothes.Id == itemId))
            {
                if (!account.Costumes.Any(costume => costume.CostumeId == itemId))
                    inventoryService.Add(accountUid, new CostumeEntity { CostumeId = itemId });

                messages.Add(new SC_AddIndex { Type = 13, Id = itemId, Ts = 0 });
                // the parts that come with the outfit (PartsListData column 4 = 1: e.g. the vehicle of 绀星绮愿) are owned with it; without them
                // the parts screen showed them locked and offered to buy them (A-285)
                HashSet<uint> ownedParts = costumePartService.GetPlayerCostumeParts(accountUid).Select(p => p.CostumePartId).ToHashSet();
                foreach (uint part in IncludedParts(tableService, itemId))
                {
                    if (ownedParts.Add(part))
                        costumePartService.AddCostumePart(accountUid, new CostumePartEntity { CostumePartId = part });
                    messages.Add(new SC_AddIndex { Type = CostumePartItemType, Id = part, Ts = 0 });
                }

                // what the game gives with the outfit: its avatar, portrait frame and couple story (R-127)
                foreach (uint gift in OutfitGifts(tableService).GetValueOrDefault(itemId) ?? [])
                    if (itemService.GetBalance(accountUid, gift) <= 0 && !ownedParts.Contains(gift))
                        GrantCore(accountUid, gift, 1, messages);
                return new GrantResult(true, Relate: itemId);
            }

            if (itemId == ILobbyProgressService.ExpItem)
            {
                Lobby.AddExperience(accountUid, checked((uint)count), messages);
                return new GrantResult(true);
            }

            if (itemId == StaminaItemId)
            {
                // Stamina (item 101) is not a resource_ex entry: it lives in its own balance with a recovery clock. Purchases (store goods
                // 3006/3009 give 101:60), stamina items and rewards all arrive here. ASSUMPTION A-53.
                StaminaBalance stamina = staminaService.AddKeepingClock(accountUid, count);
                messages.Add(new SC_StaminaTypeResourceUpdate
                {
                    ItemId = StaminaItemId,
                    Resource = new StaminaTypeResource { Value = stamina.Value, RefreshTime = stamina.RefreshTime },
                });
                return new GrantResult(true);
            }

            if (FreshStartOptions.IsEnabled && itemId == CommanderExpItemId)
            {
                // functions that open with the commander level reach the client at once, not only at the next login (R-95)
                ISystemUnlockService? unlocks = services.GetService(typeof(ISystemUnlockService)) as ISystemUnlockService;
                HashSet<uint>? unlocksBefore = unlocks?.UnlockedSet(accountUid);
                bool leveled = playerLevel.AddExp(accountUid, checked((uint)count), messages, out List<(uint ItemId, uint Count)> upgradeRewards);
                foreach ((uint rewardId, uint rewardCount) in upgradeRewards)
                    GrantCore(accountUid, rewardId, checked((int)rewardCount), messages);
                if (leveled && unlocks is not null && unlocksBefore is not null)
                {
                    IReadOnlyList<uint> opened = unlocks.NewlyUnlocked(accountUid, unlocksBefore);
                    if (opened.Count > 0)
                    {
                        foreach (uint unlockId in opened)
                            messages.Add(new SC_SystemUnlock { UnlockId = unlockId });
                        messages.Add(unlocks.BuildUnlocksMessage(accountUid));
                    }
                }
                return new GrantResult(true);
            }

            if (tableService.GetTable<MonthCardData>().FirstOrDefault(m => m.Id == itemId) is { } monthCard)
            {
                long nowSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                for (int i = 0; i < count; i++)
                {
                    monthCards.Activate(accountUid, monthCard, nowSeconds, out List<(uint ItemId, uint Count)> immediate, out MonthCards protoCard);
                    foreach ((uint rewardId, uint rewardCount) in immediate)
                        GrantCore(accountUid, rewardId, checked((int)rewardCount), messages);
                    messages.Add(new SC_MonthCardsUpdate { ItemId = itemId, Card = protoCard });
                }
                return new GrantResult(true);
            }

            ItemData? data = tableService.GetTable<ItemData>().FirstOrDefault(i => i.Id == itemId);
            if (data is null)
            {
                Log.Warning("Reward item {ItemId} is not in ItemData; not granted.", itemId);
                return new GrantResult(false);
            }

            // A talent key (ItemData type 31 with a TalentKeyData row) is not a bag item. The pluggable ones (9xxxxx) live in the account's public
            // key list (like the key of a completed talent tree): in the bag the client never listed them ("runes" sent by GM, A-281). The doll's
            // fixed keys (20xxxx, 天赋专属技能) open with its talent tree, never as an item: refused instead of leaving a dead item in the bag.
            if (data.Type == TalentKeyItemType && tableService.GetTable<TalentKeyData>().Cast<IMessage>().Any(row => TableFields.U(row, 1) == itemId))
            {
                if (itemId < PublicTalentKeyMin)
                {
                    Log.Warning("Reward item {ItemId} is a doll's fixed talent key: it opens with the talent tree, not granted as an item.", itemId);
                    return new GrantResult(false);
                }

                lock (AccountLock.For(accountUid))
                {
                    List<Handlers.PublicTalentHandler.ExtraItem> extra =
                        accountState.Get<List<Handlers.PublicTalentHandler.ExtraItem>>(accountUid, Handlers.PublicTalentHandler.ExtraKey) ?? [];
                    HashSet<ulong> used = Handlers.PublicTalentHandler.ItemsOf(accountState, accountUid).Select(key => key.Id).ToHashSet();
                    // same id scheme as the key of a completed talent tree; further copies step by 1 000 000 (key ids stay below it)
                    ulong next = 1843288605358900000UL + itemId;
                    for (int i = 0; i < count; i++)
                    {
                        while (used.Contains(next))
                            next += 1_000_000UL;
                        Handlers.PublicTalentHandler.ExtraItem key = new() { Id = next, StcId = itemId };
                        extra.Add(key);
                        used.Add(next);
                        messages.Add(new SC_NewPublicTalentSkillItem { PublicSkillItem = Handlers.PublicTalentHandler.ToProto(key.Id, key.StcId, 0) });
                    }

                    accountState.Set(accountUid, Handlers.PublicTalentHandler.ExtraKey, extra);
                }

                return new GrantResult(true, Relate: itemId);
            }

            // An outfit sold in the store comes as an ItemData row of type 13 whose column 18 names the ClothesData it unlocks (31131 -> 1108801):
            // it unlocks the outfit like the official game instead of sitting in the bag (the outfit was lost unless worn at once) (A-204)
            if (CostumeOfItem(tableService, data) is { } costumeId)
                return Grant(accountUid, costumeId, 1, messages) with { Relate = costumeId };

            // a costume part (ItemData type 14, PartsListData column 6) is owned through collection index 14: register it and tell the client,
            // otherwise the store showed it as sold out but the part stayed locked (A-232)
            if (data.Type == CostumePartItemType)
            {
                if (!costumePartService.GetPlayerCostumeParts(accountUid).Any(p => p.CostumePartId == itemId))
                    costumePartService.AddCostumePart(accountUid, new CostumePartEntity { CostumePartId = itemId });
                messages.Add(new SC_AddIndex { Type = CostumePartItemType, Id = itemId, Ts = 0 });
            }

            if (data.Type is 161 or 164 or 169)
            {
                lock (AccountLock.For(accountUid))
                {
                    // Only migrated accounts have a list of prefilled copies that
                    // have never been credited. A normal grant or an equip must
                    // never convert one of those copies into a purchase.
                    bool first = itemService.GetBalance(accountUid, itemId) <= 0;
                    const string key = "lobby.uncredited-store-furniture.v1";
                    var pending = purchase || first ? accountState.Get<HashSet<uint>>(accountUid, key) : null;
                    bool prefilled = pending?.Contains(itemId) == true;
                    itemService.Grant(accountUid, itemId, data.Type, count);
                    int total = itemService.GetBalance(accountUid, itemId);
                    if (total <= 0) return new GrantResult(false);
                    uint xp = first || prefilled ? LobbyConstruction.FurnitureExperience(tableService, data.Type, itemId) : 0;
                    if (xp > 0) Lobby.AddExperience(accountUid, xp, messages);
                    if (prefilled)
                    {
                        var remaining = new HashSet<uint>(pending!);
                        remaining.Remove(itemId);
                        accountState.Set(accountUid, key, remaining);
                    }
                    messages.Add(new SC_UpdateItem { ItemId = itemId, ItemNum = total });
                    return new GrantResult(true) { LobbyExperience = xp };
                }
            }
            else if (data.Type == ResourceService.ResourceItemType)
                messages.Add(resourceService.Add(accountUid, new Dictionary<uint, int> { [itemId] = count }));
            else
            {
                itemService.Grant(accountUid, itemId, data.Type, count);
                int total = itemService.GetBalance(accountUid, itemId);
                if (total > 0)
                    messages.Add(new SC_Items { Items = { [itemId] = total } });
            }

            // Avatars, titles, portrait frames, badges, name cards, wallpapers...: the client unlocks them from the collection index of their
            // ItemData type, not from the bag. Kept as an item (the login index is rebuilt from it) and announced in that index, otherwise the
            // portrait frame of affinity level 6 (绘像框·稚拙涂鸦) stayed "未解锁" (A-280).
            if (IsCollectionItemType(data.Type))
                messages.Add(new SC_AddIndex { Type = (uint)data.Type, Id = itemId, Ts = 0 });

            return new GrantResult(true);
        }

        public IReadOnlyList<(uint ItemId, int Count)> ParseRewards(string? text)
        {
            List<(uint, int)> rewards = [];
            foreach (string part in (text ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] pair = part.Split(':', StringSplitOptions.TrimEntries);
                if (pair.Length == 2 && uint.TryParse(pair[0], out uint id) && int.TryParse(pair[1], out int count))
                    rewards.Add((id, count));
            }

            return rewards;
        }

        /// <summary>The ClothesData an outfit item (ItemData type 13, column 18) unlocks, or null for any other item.</summary>
        public static uint? CostumeOfItem(ITableService tables, ItemData item)
        {
            if (item.Type != CostumeItemType || !uint.TryParse(TableFields.S(item, 18), out uint costumeId))
                return null;
            return tables.GetTable<ClothesData>().Any(clothes => clothes.Id == costumeId) ? costumeId : null;
        }

        public const int CostumeItemType = 13;

        private static readonly object StaticCacheGate = new();
        private static int includedPartsGen = -1;
        private static Dictionary<uint, IReadOnlyList<uint>>? includedPartsCache;
        private static int outfitGiftsGen = -1;
        private static Dictionary<uint, List<uint>>? outfitGiftsCache;

        /// <summary>
        /// The parts an outfit includes: the parts of its groups (PartsGroupData column 5 = outfit, column 3 = parts) whose PartsListData row has
        /// column 4 = 1 (the others are sold apart, column 5 = store good). Returns the part item ids (PartsListData column 6).
        /// </summary>
        public static IReadOnlyList<uint> IncludedParts(ITableService tables, uint costumeId)
        {
            int gen = TableService.Generation;
            Dictionary<uint, IReadOnlyList<uint>>? map = includedPartsCache;
            if (map is null || includedPartsGen != gen)
            {
                lock (StaticCacheGate)
                {
                    if (includedPartsCache is null || includedPartsGen != gen)
                    {
                        Dictionary<uint, Google.Protobuf.IMessage> parts = tables.GetTable<PartsListData>().Cast<Google.Protobuf.IMessage>()
                            .GroupBy(row => TableFields.U(row, 1)).ToDictionary(group => group.Key, group => group.First());
                        Dictionary<uint, List<uint>> built = [];
                        foreach (Google.Protobuf.IMessage group in tables.GetTable<PartsGroupData>().Cast<Google.Protobuf.IMessage>())
                        {
                            uint cid = TableFields.U(group, 5);
                            if (cid == 0)
                                continue;
                            foreach (uint partId in TableFields.List(group, 3))
                            {
                                if (parts.TryGetValue(partId, out Google.Protobuf.IMessage? part) && TableFields.U(part, 4) == 1)
                                {
                                    if (!built.TryGetValue(cid, out List<uint>? list))
                                        built[cid] = list = [];
                                    list.Add(TableFields.U(part, 6) is var item and > 0 ? item : partId);
                                }
                            }
                        }
                        includedPartsCache = built.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<uint>)kv.Value);
                        includedPartsGen = gen;
                    }
                    map = includedPartsCache;
                }
            }
            return map.TryGetValue(costumeId, out IReadOnlyList<uint>? included) ? included : [];
        }

        public const int CostumePartItemType = 14;

        /// <summary>
        /// Outfit (ClothesData id) → the items that come with it, from its own store goods (StoreGoodData: reward = the outfit item alone, column 20 = gifts:
        /// avatar, portrait frame and, for some, the couple story 时空胶囊 of ItemData type 162). They belong to the outfit however it was obtained: from the
        /// skin gashapon only the outfit came, so Lisbeth's 转角狐步舞 never opened her interaction (R-127).
        /// </summary>
        public static Dictionary<uint, List<uint>> OutfitGifts(ITableService tables)
        {
            int gen = TableService.Generation;
            Dictionary<uint, List<uint>>? cached = outfitGiftsCache;
            if (cached is not null && outfitGiftsGen == gen)
                return cached;

            lock (StaticCacheGate)
            {
                if (outfitGiftsCache is not null && outfitGiftsGen == gen)
                    return outfitGiftsCache;

                Dictionary<uint, uint> outfits = [];
                foreach (ItemData item in tables.GetTable<ItemData>().Where(i => i.Type == CostumeItemType))
                    if (CostumeOfItem(tables, item) is { } costume)
                        outfits[item.Id] = costume;

                Dictionary<uint, List<uint>> gifts = [];
                foreach (StoreGoodData good in tables.GetTable<StoreGoodData>())
                {
                    string[] reward = good.Reward.TrimEnd(';').Split(':');
                    if (reward.Length != 2 || reward[1] != "1" || !uint.TryParse(reward[0], out uint item) || !outfits.TryGetValue(item, out uint costume))
                        continue;
                    foreach (uint gift in TableFields.List(good, 20))
                    {
                        if (!gifts.TryGetValue(costume, out List<uint>? list))
                            gifts[costume] = list = [];
                        if (gift != 0 && !list.Contains(gift))
                            list.Add(gift);
                    }
                }

                outfitGiftsGen = gen;
                return outfitGiftsCache = gifts;
            }
        }

        public bool OwnsAppearance(uint accountUid, uint itemId)
        {
            AccountEntity? account = accountService.GetByUid(accountUid);
            if (account is null)
                return false;
            ItemData? item = tableService.GetTable<ItemData>().FirstOrDefault(i => i.Id == itemId);
            if (item is not null && CostumeOfItem(tableService, item) is { } costume)
                return account.Costumes.Any(c => c.CostumeId == costume);
            return account.Costumes.Any(c => c.CostumeId == itemId)
                || account.WeaponSkins.Any(s => s.WeaponSkinId == itemId)
                || account.WeaponModSkins.Any(s => s.WeaponModSkinId == itemId)
                || costumePartService.GetPlayerCostumeParts(accountUid).Any(p => p.CostumePartId == itemId);
        }

        /// <summary>ItemData type of a talent key (TalentKeyData); ids from <see cref="PublicTalentKeyMin"/> are pluggable public keys.</summary>
        public const int TalentKeyItemType = 31;

        public const uint PublicTalentKeyMin = 900000;

        /// <summary>ItemData type of an accessory skin (WeaponModSkinData) and of its collection index.</summary>
        public const int WeaponModSkinItemType = 61;

        /// <summary>
        /// ItemData types whose items the client reads from the collection index of the same number (SC_Index / SC_AddIndex), not from the bag:
        /// 12 avatar, 36 badge, 37 title, 39 portrait frame, 40 name card, 41 theme, 133 wallpaper, 162 couple story, 171, 181, 201, 187 barrack
        /// background (client 4.0.5171: 整备室背景 «新古典印象» 27001 stayed locked and its store goods 13672 showed sold out after the purchase, R-73)
        /// (the types the official login index carries). Types with their own entity (13 outfit, 14 outfit part, 60 weapon skin, 61 accessory skin)
        /// are handled before.
        /// </summary>
        public static readonly IReadOnlySet<int> CollectionItemTypes = new HashSet<int> { 12, 36, 37, 39, 40, 41, 133, 162, 171, 181, 187, 201 };

        public static bool IsCollectionItemType(int type) => CollectionItemTypes.Contains(type);

        private GrantResult GrantGun(uint uid, AccountEntity account, uint gunId, List<IMessage> messages)
        {
            if (account.Guns.Any(g => g.GunId == gunId))
            {
                // Duplicate character: it turns into one of its "心智存档" (GunData core_item_id, used for its Cloud Ascension), as on
                // the official server. The drop carries it in tran_items; without it the gacha result showed the doll as "NEW".
                uint core = tableService.GetTable<GunData>().First(g => g.Id == gunId).CoreItemId;
                if (core == 0)
                    return new GrantResult(true, DuplicateCharacter: true);
                // One duplicate = one Cloud Ascension step: GunGradeData.cost_piece (30) of the core item.
                uint pieces = tableService.GetTable<GunGradeData>().FirstOrDefault(g => g.Id == gunId * 100 + 2)?.CostPiece ?? 1;
                Grant(uid, core, (int)Math.Max(1, pieces), messages);
                return new GrantResult(true, DuplicateCharacter: true, TranItem: core, TranCount: Math.Max(1, pieces));
            }

            GunData data = tableService.GetTable<GunData>().First(g => g.Id == gunId);
            // A doll obtained in game starts at Cloud Ascension 0 (云图强固); its duplicates give the 心智存档 used to raise it.
            inventoryService.Add<GunEntity>(uid, GunService.CreateDefault(data, level: 1, grade: 0));
            GunEntity gun = account.Guns.First(g => g.GunId == gunId);
            WeaponEntity? weapon = account.Weapons.FirstOrDefault(w => w.Id == gun.WeaponId);

            if (weapon is not null)
            {
                messages.Add(new SC_NewGunWeapon { Weapon = weapon.ToProtoWeapon() });
                AddWeaponIndices(uid, account, weapon.WeaponId, messages);
            }

            messages.Add(new SC_NewGun { Gun = gun.ToProtoGunCharacter() });
            // Send GunWeaponBelong after SC_NewGun so IKOCJDBCPOM.MAGGIKOLLDD finds the newly-added doll and calls
            // IIOGCOKODAC -> GPDCACJHBGB.NFCCOPAEJEN(), keeping EBEBHDJOLKA.BGEEFFIGOCF true so BarrackModel hides on switch.
            if (weapon is not null)
                messages.Add(new SC_GunWeaponBelong { Id = weapon.Id, GunId = gunId });
            messages.Add(new SC_AddIndex { Type = 10, Id = gunId, Ts = 0 });

            if (gun.CostumeId != 0)
            {
                if (!account.Costumes.Any(c => c.CostumeId == gun.CostumeId))
                    inventoryService.Add(uid, new CostumeEntity { CostumeId = gun.CostumeId });

                messages.Add(new SC_AddIndex { Type = 13, Id = gun.CostumeId, Ts = 0 });
            }

            return new GrantResult(true, NewCharacter: true);
        }

        private uint GrantWeapon(uint uid, AccountEntity account, uint weaponId, List<IMessage> messages)
        {
            // Only the first copy of a weapon enters the index: announcing it again for every duplicate made the
            // gacha result call an already owned weapon "NEW" each time.
            bool firstCopy = !account.Weapons.Any(w => w.WeaponId == weaponId);
            WeaponEntity weapon = GunService.CreateDefaultWeapon(weaponId, gunId: 0);
            inventoryService.Add(uid, weapon);

            messages.Add(new SC_NewGunWeapon { Weapon = weapon.ToProtoWeapon() });
            if (firstCopy)
                AddWeaponIndices(uid, account, weaponId, messages);
            return weapon.Id;
        }

        /// <summary>Weapon collection index (20) and its default skin index (60), as in the official capture.</summary>
        private void AddWeaponIndices(uint uid, AccountEntity account, uint weaponId, List<IMessage> messages)
        {
            messages.Add(new SC_AddIndex { Type = 20, Id = weaponId, Ts = 0 });

            WeaponSkinData? skin = tableService.GetTable<WeaponSkinData>()
                .Where(s => s.WeaponId == weaponId)
                .OrderByDescending(s => s.OpenType == 1)
                .FirstOrDefault();
            if (skin is null)
                return;

            if (!account.WeaponSkins.Any(s => s.WeaponSkinId == skin.Id))
                inventoryService.Add(uid, new WeaponSkinEntity { WeaponSkinId = skin.Id });

            messages.Add(new SC_AddIndex { Type = 60, Id = skin.Id, Ts = 0 });
            messages.Add(new SC_UpdateGunWeaponSkinItem { PGMKLGCFAOF = { [skin.Id] = 1 } });
        }
    }
}
