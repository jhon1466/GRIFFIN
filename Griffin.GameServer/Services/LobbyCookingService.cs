using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.Database.Services;
using Serilog;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Griffin.GameServer.Services
{
    public sealed class DishFlags
    {
        public bool Claimed { get; set; }
        public bool Favorite { get; set; }
    }

    public sealed class BagDish
    {
        public uint Dish { get; set; }
        public uint Rank { get; set; }
        public uint Buff { get; set; }
        public uint Count { get; set; }
    }

    public sealed class CookState
    {
        // Other versions also store cafe progress in this document. Keep fields we do not understand.
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Extra { get; set; }

        public uint Proficiency { get; set; }
        /// <summary>Dishes cooked at least once (= unlocked in the illustrated book).</summary>
        public Dictionary<uint, DishFlags> Dishes { get; set; } = [];
        /// <summary>Milestone group → highest claimed level.</summary>
        public Dictionary<uint, uint> Milestones { get; set; } = [];
        // All cooked dishes expire at the same 05:00 China reset. Permanent progress has no expiry.
        public List<BagDish> Bag { get; set; } = [];
        public long BagDay { get; set; } = -1;

        internal CookState WithEmptyBag(long day)
        {
            // AccountStateService caches the object. A read or a refused gift must not mutate it.
            var copy = (CookState)MemberwiseClone();
            copy.Bag = [];
            copy.BagDay = day;
            return copy;
        }
        public long DinnerDay { get; set; } = -1;
        public uint DinnersMade { get; set; }
        public uint DinnerType { get; set; }
        public uint DinnerGun { get; set; }
        public long CoffeeDay { get; set; } = -1;
        public uint CoffeeBuff { get; set; }
        public uint ActiveCoffeeBuff(long now) => CoffeeDay == GameDay.Number(now) ? CoffeeBuff : 0;
        // Default 0 here; Load(uid) resolves 1 (fresh-start) vs 5 (veteran) using the TARGET account's mode,
        // preventing cross-account profile views from poisoning cached CafeLevel.
        public uint CafeLevel { get; set; }
        public uint CoffeeGuest { get; set; }
        public uint DrinksMade { get; set; }
        public HashSet<uint> CafeClaims { get; set; } = [];
        public uint CoffeeRemainder { get; set; }
        public uint CafeRemainder { get; set; }
        public HashSet<uint> CoffeeFavorites { get; set; } = [];
        public Dictionary<uint, uint> CoffeeTopics { get; set; } = [];
        public HashSet<uint> CafeChallengeClaims { get; set; } = [];
        /// <summary>Levels by group. Only basic drinks default to level 1. Free specials are identified by the table.</summary>
        public Dictionary<uint, uint> DinnerLevels { get; set; } = [];
        public Dictionary<uint, uint> CoffeeLevels { get; set; } = [];
        /// <summary>"gun:primary:sub" → satiety experience of that property.</summary>
        public Dictionary<string, uint> Satiety { get; set; } = [];
    }

    /// <summary>
    /// Lobby kitchen and café: dish cooking, the dish bag, gifts, the illustrated book, the daily dinner buff and the daily coffee.
    /// Contracts are those of client 4.0.5136 (ids 29500-29519, 29105-29108, 29131-29137, 29156-29157); rules come from the client tables
    /// read by field number and from its own texts. Nothing of this is confirmed by a real client or by the official server.
    /// <para><b>Read from tables/texts</b>: a recipe is the ingredient multiset of <c>LobbyCookWildcardData</c> (2 → dish 3); a
    /// combination without recipe fails and the ingredients are lost (text 105982); every dish cooked gives +1 proficiency (texts
    /// 98499, 98586); <c>LobbyCookProficiencyData</c> 2 = proficiency needed per level; the book rewards are
    /// <c>LobbyCookIllustrationsData</c> 12 per dish and <c>LobbyCookIllustrationsLevelData</c> (3 level, 6 dishes needed, 7 reward);
    /// affection gifts use <c>LobbyCookLoveData</c> (rank → points), property gifts <c>LobbyCookAttrData</c> (dish → (primary, sub),
    /// rank → satiety) with the levels of <c>LobbyCookPropertyData</c> (5 = experience of the level); coffee rows are
    /// <c>LobbyCafeBuffData</c> (2 = kind, 3 = 1 generic / 2 special, 11 = level, 13 = unlock items, 22 = free, 23 = plans).</para>
    /// <para><b>ASSUMPTIONS</b>: dish ranks are 4 (success) and 5 (great success, the only ranks the tables define); the chance of
    /// a great success is column 4 of <c>LobbyCookProficiencyData</c> in percent (0 below level 4); the character only has to be
    /// owned; the buff (third key of a dish) is always 0; a failed cooking gives no proficiency; the third field of
    /// <c>SC_LobbyDishCook</c> means "first time this dish is cooked"; satiety levels cost 10/15/25 each (column 5, not cumulative
    /// in the table); property gifts of different (primary, sub) cannot be mixed; the property u64 sent is the total satiety;
    /// the dinner is free once a day, extra ones cost <c>LobbyConfigData</c> column 20 (1610000 × 20); only dinner groups 1-9 and 15
    /// at level 1 exist (the group levels the server has always announced); the basic coffee kinds are 1-6 and 67. Specials are
    /// free (column 22) or learned with a recipe. One coffee can be made per day (day changes at 21:00 UTC). Ingredients have no source on this server (use
    /// <c>/inventory</c>). The cafe bonuses use paid stamina at settlement. Dinner effects are handled separately.</para>
    /// </summary>
    public interface ILobbyCookingService : IGameService
    {
        /// <summary>Dinner buff groups the account owns (all at level 1), as announced by the captured <c>SC_LobbyBuffInfo</c>.</summary>
        static readonly uint[] DinnerGroups = [1, 2, 3, 4, 5, 6, 7, 8, 9, 15];

        /// <summary>Coffee kinds the account owns (level 1), as announced by the captured <c>SC_LobbyGetCafeInfo</c>.</summary>
        static readonly uint[] CoffeeKinds = [1, 2, 3, 4, 5, 6, 67];

        EOBBIJAPFPD Info(uint uid);

        Activities Bag(uint uid, long now);

        uint Proficiency(uint uid);

        /// <summary>Active dinner buff of today: (group, level, free dinner already used).</summary>
        (uint Group, uint Level, bool Used) Dinner(uint uid);

        /// <summary>
        /// Today's dinner as the client reads it (A-289, from the client's meal panel): field 3 = the LobbyCookBuffData ROW of the dinner (its group
        /// at its upgrade level; column 2 = the battle buff), field 5 = the battle buff of today's condiment (LobbyCookDailyData row of the weekday:
        /// column 3 when it is the favourite condiment of the character who cooked, column 4 otherwise). Before, the group and the level were sent:
        /// group 3 (战斧牛排) became row 3 (芝士烤土豆 level 3), so the steak showed and applied the potato.
        /// </summary>
        (uint BuffRow, uint CondimentBuff, bool Used) DinnerForClient(uint uid, long now);

        /// <summary>The favourite condiment (LobbyCookDailyData id) of each character (SC_LobbyBuffInfo field KGHAGBOFCMD).</summary>
        static readonly IReadOnlyDictionary<uint, uint> Condiments = new Dictionary<uint, uint> { [1001] = 5, [1008] = 4, [1009] = 5, [1013] = 48, [1015] = 5, [1017] = 5, [1021] = 5, [1022] = 4, [1023] = 4, [1024] = 5, [1025] = 4, [1026] = 5, [1027] = 4, [1029] = 4, [1032] = 7, [1033] = 4, [1034] = 5, [1035] = 4, [1036] = 4, [1038] = 5, [1039] = 8, [1040] = 4, [1042] = 5, [1043] = 4, [1044] = 5, [1045] = 5, [1047] = 4, [1048] = 4, [1049] = 4, [1050] = 4, [1051] = 4, [1052] = 4, [1053] = 5, [1054] = 4, [1055] = 4, [1056] = 4, [1057] = 4, [1058] = 4, [1059] = 4, [1060] = 5, [1061] = 5, [1062] = 4, [1063] = 4, [1064] = 5, [1065] = 5, [1066] = 4, [1068] = 4, [1069] = 4, [1070] = 5, [1071] = 4, [1072] = 4, [1073] = 5, [1074] = 4, [1076] = 4, [1077] = 4 };

        SC_LobbyGetCafeInfo CafeInfo(uint uid, long now);
        bool HasActiveCoffee(uint uid, long now);
        CommonQuestCounters CafeTasks(uint uid, long now);
        CommonQuestCounters CafeChallenges(uint uid);
        List<uint> ClaimCafeChallenges(uint uid, IEnumerable<uint>? requested, List<IMessage> messages);
        IEnumerable<IMessage> CafeSyncs(uint uid, long now, bool notify = false);
        List<uint> ClaimCafeTasks(uint uid, long now, IEnumerable<uint>? requested, List<IMessage> messages);
        HNINDAOJCKP UpgradeCafe(uint uid, uint lobbyLevel, out uint level);
        IReadOnlyList<UserDropCache> GrantCafeDrops(uint uid, long now, uint stamina, List<IMessage> updates);

        HNINDAOJCKP StartCook(uint uid, uint group, uint gun, List<IMessage> messages, long now);

        HNINDAOJCKP Cook(uint uid, IReadOnlyList<uint> ingredients, uint gun, uint wildcardId, List<IMessage> messages, long now);

        HNINDAOJCKP Gift(uint uid, CS_LobbyDishGift request, List<IMessage> messages, long now);

        /// <summary>The PropertyData rows the dishes given to a character switched on (the row of the level each property reached), A-76.</summary>
        IReadOnlyList<uint> FoodRows(uint uid, uint gunId);

        /// <summary>The bytes the client keeps in <c>Gun</c> field 61: the points of each property (slots 0-2 = primary 1 with sub 0-2, slot 7 = the most fed primary 2).</summary>
        ulong FoodBytes(uint uid, uint gunId);

        HNINDAOJCKP ClaimIndex(uint uid, IReadOnlyList<uint> dishes, List<IMessage> messages);

        HNINDAOJCKP ClaimMilestone(uint uid, uint group, List<IMessage> messages, out uint level);

        HNINDAOJCKP Favorite(uint uid, uint dish, out bool favorite);

        HNINDAOJCKP RecordCoffeeTopic(uint uid, uint guest, uint topic, long now, List<IMessage>? updates = null, Plan? lastShift = null);
        HNINDAOJCKP SetCoffeeFavorite(uint uid, uint kind, bool remove);
        HNINDAOJCKP UnlockSpecialCoffee(uint uid, uint kind, bool universal, List<IMessage> messages, out bool learned);
        HNINDAOJCKP MakeCoffee(uint uid, uint kind, long now, out uint buff, out bool made);

        /// <summary>Level of every dinner buff group the account owns.</summary>
        IReadOnlyDictionary<uint, uint> DinnerLevels(uint uid);

        /// <summary>
        /// Raises a dinner buff group / coffee kind by one level, paying the cost of the target row (<c>LobbyCookBuffData</c> col 13 text
        /// "item:amount" for the dinner, <c>LobbyCafeBuffData</c> col 12 map for the coffee; level = col 6 / col 11).
        /// </summary>
        HNINDAOJCKP UpgradeDinner(uint uid, uint group, List<IMessage> messages, out uint level);

        HNINDAOJCKP UpgradeCoffee(uint uid, uint kind, List<IMessage> messages, out uint level);
    }

    public sealed class LobbyCookingService(
        IAccountStateService accountState,
        ITableService tableService,
        IAccountService accountService,
        IGunService gunService,
        IItemUseService itemUse,
        IRewardService rewardService,
        ISystemUnlockService systemUnlocks,
        ILobbyHeatService lobbyHeat,
        ILoveService love) : ILobbyCookingService
    {
        private const string StateKey = "lobby.cook";
        private const uint IngredientType = 173;
        private const uint StackLimit = 999;
        private const uint ProficiencyBonusRank = 5;

        // ----- reads -----

        internal static (uint Dishes, uint Drinks) CollectionCounts(IAccountStateService state, uint uid)
        {
            lock (AccountLock.For(uid))
            {
                var saved = state.Get<CookState>(uid, StateKey);
                // A level-up changes the value for an existing kind. A free special requires no learning.
                uint drinks = (uint)ILobbyCookingService.CoffeeKinds.Length;
                if (saved != null)
                    drinks += (uint)saved.CoffeeLevels.Keys.Except(ILobbyCookingService.CoffeeKinds).Count();
                return ((uint)(saved?.Dishes.Count ?? 0), drinks);
            }
        }

        public EOBBIJAPFPD Info(uint uid)
        {
            lock (AccountLock.For(uid))
            {
                CookState state = Load(uid);
                EOBBIJAPFPD.Types.CKLGALBLAPO group = new() { CJMDEFFJFLM = state.Milestones.GetValueOrDefault(1u) };
                foreach ((uint dish, DishFlags flags) in state.Dishes)
                    group.GMEAMJPGLBH[dish] = new NBCAutoBattle { NHOAAJOECCK = flags.Claimed, BGJNHNFFEKK = flags.Favorite };

                EOBBIJAPFPD info = new() { CLLCFMCMONP = state.Proficiency };
                info.DJCLEPBDFJD[1] = group;
                return info;
            }
        }

        public Activities Bag(uint uid, long now)
        {
            lock (AccountLock.For(uid))
            {
                Activities bag = new();
                foreach (BagDish entry in LoadDishBag(uid, now).Bag.Where(b => b.Count > 0))
                {
                    if (!bag.DABKAEIBBGA.TryGetValue(entry.Dish, out Activities.Types.LoungeChatRoom? ranks))
                        bag.DABKAEIBBGA[entry.Dish] = ranks = new Activities.Types.LoungeChatRoom();
                    if (!ranks.HNGELNIBCMN.TryGetValue(entry.Rank, out Activities.Types.DOEMBLOEHML? buffs))
                        ranks.HNGELNIBCMN[entry.Rank] = buffs = new Activities.Types.DOEMBLOEHML();
                    buffs.PJNFOIALIFH[entry.Buff] = entry.Count;
                }

                return bag;
            }
        }

        public uint Proficiency(uint uid)
        {
            lock (AccountLock.For(uid))
                return Load(uid).Proficiency;
        }

        public (uint Group, uint Level, bool Used) Dinner(uint uid)
        {
            lock (AccountLock.For(uid))
            {
                CookState state = Load(uid);
                bool today = state.DinnerDay == Day(Now());
                return today ? (state.DinnerType, Math.Max(1u, DinnerLevel(state, state.DinnerType)), true) : (0u, 0u, false);
            }
        }

        public (uint BuffRow, uint CondimentBuff, bool Used) DinnerForClient(uint uid, long now)
        {
            lock (AccountLock.For(uid))
            {
                CookState state = Load(uid);
                if (state.DinnerDay != Day(now))
                    return (0u, 0u, false);

                uint level = Math.Max(1u, DinnerLevel(state, state.DinnerType));
                IMessage? row = tableService.GetTable<LobbyCookBuffData>().Cast<IMessage>()
                    .Where(r => TableFields.U(r, 3) == state.DinnerType && TableFields.U(r, 6) <= level)
                    .OrderByDescending(r => TableFields.U(r, 6)).FirstOrDefault();

                // the condiment of the weekday (Monday 1 ... Sunday 7, on the game day that resets at 05:00), stronger when it is the cook's favourite
                uint today = (uint)((Day(now) + 3) % 7 + 1); // Unix day zero was a Thursday.
                IMessage? condiment = tableService.GetTable<LobbyCookDailyData>().Cast<IMessage>().FirstOrDefault(r => TableFields.U(r, 1) == today);
                uint condimentBuff = condiment is null ? 0
                    : ILobbyCookingService.Condiments.GetValueOrDefault(state.DinnerGun) == today ? TableFields.U(condiment, 3) : TableFields.U(condiment, 4);
                return (row is null ? 0 : TableFields.U(row, 1), condimentBuff, true);
            }
        }

        // ----- daily dinner ("old cook") -----

        public HNINDAOJCKP StartCook(uint uid, uint group, uint gun, List<IMessage> messages, long now)
        {
            lock (AccountLock.For(uid))
            {
                if (DinnerLevel(Load(uid), group) == 0
                    || !tableService.GetTable<LobbyCookBuffData>().Any(r => TableFields.U(r, 3) == group && TableFields.U(r, 6) == 1))
                    return HNINDAOJCKP.LobbyFoodBuffLocked;

                if (!Owns(uid, gun))
                    return HNINDAOJCKP.GunNotFound;

                CookState state = Load(uid);
                long today = Day(now);
                if (state.DinnerDay == today)
                {
                    // ASSUMPTION: a second dinner of the day replaces the first and costs the configured price.
                    if (tableService.GetTable<LobbyConfigData>().FirstOrDefault() is not { } config
                        || TableFields.Map(config, 20).FirstOrDefault() is not { Key: > 0 } price)
                        return HNINDAOJCKP.ItemNotEnough;

                    if (!itemUse.Spend(uid, new Dictionary<uint, int> { [price.Key] = (int)price.Value }, messages))
                        return HNINDAOJCKP.ItemNotEnough;
                }

                state.DinnerDay = today;
                state.DinnersMade++;
                state.DinnerType = group;
                state.DinnerGun = gun;
                Save(uid, state);
                Log.Information("Cooking: account {Uid} had dinner of group {Group} with character {Gun}.", uid, group, gun);
                return HNINDAOJCKP.None;
            }
        }

        // ----- dishes -----

        public HNINDAOJCKP Cook(uint uid, IReadOnlyList<uint> ingredients, uint gun, uint wildcardId, List<IMessage> messages, long now)
        {
            lock (AccountLock.For(uid))
            {
                if (ingredients.Count == 0)
                    return HNINDAOJCKP.ClientInputInvalid;

                if (!Owns(uid, gun))
                    return HNINDAOJCKP.GunNotFound;

                IReadOnlyList<ItemData> items = tableService.GetTable<ItemData>().ToList();
                foreach (uint ingredient in ingredients)
                    if (items.FirstOrDefault(i => i.Id == ingredient) is not { } row || row.Type != IngredientType)
                        return HNINDAOJCKP.ItemConfigNotExist;

                uint[] sorted = ingredients.Order().ToArray();
                IMessage? recipe = tableService.GetTable<LobbyCookWildcardData>()
                    .FirstOrDefault(r => TableFields.List(r, 2).Order().SequenceEqual(sorted));
                uint dish = recipe is null ? 0 : TableFields.U(recipe, 3);
                if (dish != 0 && !tableService.GetTable<LobbyCookIllustrationsData>().Any(d => TableFields.U(d, 1) == dish))
                    dish = 0;

                if (wildcardId != 0 && recipe is not null && TableFields.U(recipe, 1) != wildcardId)
                    Log.Warning("Cooking: the client sent recipe row {Sent} but the ingredients match row {Found}; using the latter.", wildcardId, TableFields.U(recipe, 1));

                CookState state = LoadDishBag(uid, now);
                uint rank = 0;
                if (dish != 0)
                {
                    uint chance = GreatChance(state.Proficiency);
                    bool great = Environment.GetEnvironmentVariable("GRIFFIN_COOK_FORCE_GREAT") == "1" || Random.Shared.Next(100) < chance;
                    rank = great ? ProficiencyBonusRank : 4;
                    if (state.Bag.FirstOrDefault(b => b.Dish == dish && b.Rank == rank && b.Buff == 0) is { } stack && stack.Count >= StackLimit)
                        return HNINDAOJCKP.LobbyDishBagLimit;
                }

                Dictionary<uint, int> cost = [];
                foreach (uint ingredient in ingredients)
                    cost[ingredient] = cost.GetValueOrDefault(ingredient) + 1;
                if (!itemUse.Spend(uid, cost, messages))
                    return HNINDAOJCKP.ItemNotEnough;

                if (dish == 0)
                {
                    Log.Information("Cooking: account {Uid} wasted {Count} ingredient(s) on a combination without recipe.", uid, ingredients.Count);
                    messages.Add(new SC_LobbyDishCook { Result = SC_LobbyDishCook.Types.ICIFJHKELNP.Fail });
                    return HNINDAOJCKP.None;
                }

                bool first = !state.Dishes.ContainsKey(dish);
                if (first)
                    state.Dishes[dish] = new DishFlags();
                BagDish entry = AddToBag(state, dish, rank, 0, 1);
                state.Proficiency++;
                Save(uid, state);

                messages.Add(new SC_UpdateDishNum { ItemId = dish, Rank = rank, AEOAALPABHP = 0, Num = entry.Count });
                messages.Add(new SC_LobbyCookingProficiency { DHNFIEFDMCD = state.Proficiency });
                messages.Add(new SC_LobbyDishCook
                {
                    Result = rank == ProficiencyBonusRank ? SC_LobbyDishCook.Types.ICIFJHKELNP.GreatSuccess : SC_LobbyDishCook.Types.ICIFJHKELNP.Success,
                    CGFMCGJBBKB = new HADFNHKDJCB { ItemId = dish, Rank = rank, AEOAALPABHP = 0 },
                    NFDNIGCBNEF = first,
                });
                Log.Information("Cooking: account {Uid} cooked dish {Dish} rank {Rank} (proficiency {Proficiency}).", uid, dish, rank, state.Proficiency);
                return HNINDAOJCKP.None;
            }
        }

        /// <summary>The level of a property for a satiety total: the highest <c>LobbyCookPropertyData</c> row whose accumulated experience (column 5) it reaches.</summary>
        private IMessage? LevelRow(uint primary, uint sub, uint total)
        {
            IMessage? best = null;
            uint accumulated = 0;
            foreach (IMessage row in tableService.GetTable<LobbyCookPropertyData>().Where(r => TableFields.U(r, 2) == primary && TableFields.U(r, 3) == sub).OrderBy(r => TableFields.U(r, 4)))
            {
                accumulated += TableFields.U(row, 5);
                if (total >= accumulated)
                    best = row;
            }

            return best;
        }

        public IReadOnlyList<uint> FoodRows(uint uid, uint gunId)
        {
            lock (AccountLock.For(uid))
            {
                List<uint> rows = [];
                foreach ((string key, uint total) in Load(uid).Satiety)
                {
                    string[] parts = key.Split(':');
                    if (parts.Length == 3 && uint.TryParse(parts[0], out uint gun) && gun == gunId && uint.TryParse(parts[1], out uint primary) && uint.TryParse(parts[2], out uint sub)
                        && LevelRow(primary, sub, total) is { } row)
                        rows.Add(TableFields.U(row, 6));
                }

                return rows;
            }
        }

        public ulong FoodBytes(uint uid, uint gunId)
        {
            lock (AccountLock.For(uid))
                return FoodBytesOf(Load(uid), gunId);
        }

        private static ulong FoodBytesOf(CookState state, uint gunId)
        {
            ulong bytes = 0;
            uint bestElement = 0;
            foreach ((string key, uint total) in state.Satiety)
            {
                string[] parts = key.Split(':');
                if (parts.Length != 3 || !uint.TryParse(parts[0], out uint gun) || gun != gunId || !uint.TryParse(parts[1], out uint primary) || !uint.TryParse(parts[2], out uint sub))
                    continue;

                ulong value = Math.Min(255u, total);
                if (primary == 1 && sub <= 2)
                    bytes |= value << (int)(sub * 8);
                else if (primary == 2 && total > bestElement)
                {
                    bestElement = total;
                    bytes = (bytes & ~(0xFFUL << 56)) | (value << 56);
                }
            }

            return bytes;
        }

        public HNINDAOJCKP Gift(uint uid, CS_LobbyDishGift request, List<IMessage> messages, long now)
        {
            lock (AccountLock.For(uid))
            {
                if (request.Type is not (IKMBDMBBGMH.Love or IKMBDMBBGMH.Property) || request.LIMCAHKNPFJ.Count == 0)
                    return HNINDAOJCKP.ClientInputInvalid;

                GunEntity? gun = accountService.GetByUid(uid)?.Guns.FirstOrDefault(g => g.GunId == request.GunId);
                if (gun is null)
                    return HNINDAOJCKP.GunNotFound;

                CookState state = LoadDishBag(uid, now);
                Dictionary<(uint Dish, uint Rank, uint Buff), uint> wanted = [];
                foreach (var item in request.LIMCAHKNPFJ)
                {
                    var key = (item.ItemId, item.Rank, item.AEOAALPABHP);
                    uint count = wanted.GetValueOrDefault(key);
                    if (item.Num == 0 || item.Num > uint.MaxValue - count)
                        return HNINDAOJCKP.ClientInputInvalid;
                    wanted[key] = count + item.Num;
                }

                foreach (((uint dish, uint rank, uint buff), uint num) in wanted)
                    if ((state.Bag.FirstOrDefault(b => b.Dish == dish && b.Rank == rank && b.Buff == buff)?.Count ?? 0) < num)
                        return HNINDAOJCKP.ItemNotEnough;

                List<IMessage> result = [];
                if (request.Type == IKMBDMBBGMH.Love)
                {
                    long gained = 0;
                    foreach (((uint dish, uint rank, uint _), uint num) in wanted)
                    {
                        IMessage? row = tableService.GetTable<LobbyCookLoveData>().FirstOrDefault(r => TableFields.U(r, 1) == dish);
                        uint points = row is null ? 0 : TableFields.Map(row, 2).FirstOrDefault(p => p.Key == rank).Value;
                        if (points == 0)
                            return HNINDAOJCKP.ClientInputInvalid;
                        gained += (long)points * num;
                    }

                    if (gun.LoveLevel >= LoveCap() && gun.LoveExp >= LoveThreshold(LoveCap()))
                        return HNINDAOJCKP.LoveLevelMax;

                    // the bar of the level is full and its event pending (A-55): no more experience until it is done
                    if (love.Pending(gun) is not null)
                        return HNINDAOJCKP.LoveExpOverflow;

                    Take(state, wanted, result);
                    love.AddExperience(gun, gained);
                    gunService.Save();
                    result.Add(new SC_LoveLevelUpdate { GunId = gun.GunId, JLHFICPMAEI = gun.LoveLevel, FDKIHAPHHPD = love.Pending(gun)?.Suffix ?? 0 });
                    Log.Information("Cooking: account {Uid} gave dishes to {Gun}: +{Gained} affection.", uid, gun.GunId, gained);
                }
                else
                {
                    (uint Primary, uint Sub)? target = null;
                    ulong gain = 0;
                    foreach (((uint dish, uint rank, uint _), uint num) in wanted)
                    {
                        IMessage? row = tableService.GetTable<LobbyCookAttrData>().FirstOrDefault(r => TableFields.U(r, 1) == dish);
                        uint satiety = row is null ? 0 : TableFields.Map(row, 4).FirstOrDefault(p => p.Key == rank).Value;
                        if (row is null || satiety == 0)
                            return HNINDAOJCKP.ClientInputInvalid;

                        (uint, uint) property = (TableFields.U(row, 2), TableFields.U(row, 3));
                        if (target is not null && target != property)
                            return HNINDAOJCKP.LobbyDishCanNotGiftTogether;
                        target = property;
                        gain = Math.Min(uint.MaxValue, gain + (ulong)satiety * num);
                    }

                    (uint primary, uint sub) = target!.Value;
                    IReadOnlyList<IMessage> levels = tableService.GetTable<LobbyCookPropertyData>()
                        .Where(r => TableFields.U(r, 2) == primary && TableFields.U(r, 3) == sub)
                        .OrderBy(r => TableFields.U(r, 4)).ToList();
                    if (levels.Count == 0)
                        return HNINDAOJCKP.ClientInputInvalid;

                    uint max = (uint)levels.Sum(r => TableFields.U(r, 5));
                    string key = $"{gun.GunId}:{primary}:{sub}";
                    uint current = state.Satiety.GetValueOrDefault(key);
                    if (current >= max)
                        return HNINDAOJCKP.LobbyDishExpMax;

                    Take(state, wanted, result);
                    uint total = (uint)Math.Min(max, current + gain);
                    state.Satiety[key] = total;

                    uint level = 0, accumulated = 0;
                    IMessage? levelRow = null;
                    foreach (IMessage row in levels)
                    {
                        accumulated += TableFields.U(row, 5);
                        if (total >= accumulated)
                        {
                            level = TableFields.U(row, 4);
                            levelRow = row;
                        }
                    }

                    result.Add(new SC_GunDishPropertyExpUp
                    {
                        GunId = gun.GunId,
                        FKONCECGFFM = primary,
                        LOJOMOMJLPB = sub,
                        EMOLDIANHCJ = level,
                        JKGBIKEDACK = levelRow is null ? 0 : PropertyValue(TableFields.U(levelRow, 6)),
                        EEPPFPLKGKN = FoodBytesOf(state, gun.GunId),
                    });
                    Log.Information("Cooking: account {Uid} gave dishes to {Gun}: property {Primary}/{Sub} satiety {Total}, level {Level}.", uid, gun.GunId, primary, sub, total, level);
                }

                Save(uid, state);
                messages.AddRange(result);
                return HNINDAOJCKP.None;
            }
        }

        // ----- illustrated book -----

        public HNINDAOJCKP ClaimIndex(uint uid, IReadOnlyList<uint> dishes, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                CookState state = Load(uid);
                if (dishes.Count == 0)
                    return HNINDAOJCKP.ClientInputInvalid;

                foreach (uint dish in dishes.Distinct())
                {
                    if (!state.Dishes.TryGetValue(dish, out DishFlags? flags))
                        return HNINDAOJCKP.LobbyDishIndexUnlock;
                    if (flags.Claimed)
                        return HNINDAOJCKP.LobbyDishIndexClaimed;
                }

                foreach (uint dish in dishes.Distinct())
                {
                    state.Dishes[dish].Claimed = true;
                    IMessage? row = tableService.GetTable<LobbyCookIllustrationsData>().FirstOrDefault(r => TableFields.U(r, 1) == dish);
                    foreach ((uint item, int count) in rewardService.ParseRewards(row is null ? null : TableFields.S(row, 12)))
                        rewardService.Grant(uid, item, count, messages);
                }

                Save(uid, state);
                return HNINDAOJCKP.None;
            }
        }

        public HNINDAOJCKP ClaimMilestone(uint uid, uint group, List<IMessage> messages, out uint level)
        {
            lock (AccountLock.For(uid))
            {
                CookState state = Load(uid);
                uint current = state.Milestones.GetValueOrDefault(group);
                level = current;
                IMessage? row = tableService.GetTable<LobbyCookIllustrationsLevelData>()
                    .FirstOrDefault(r => TableFields.U(r, 2) == group && TableFields.U(r, 3) == current + 1);
                if (row is null || state.Dishes.Count < TableFields.U(row, 6))
                    return HNINDAOJCKP.LobbyDishIndexMilestoneCantUp;

                foreach ((uint item, int count) in rewardService.ParseRewards(TableFields.S(row, 7)))
                    rewardService.Grant(uid, item, count, messages);

                level = current + 1;
                state.Milestones[group] = level;
                Save(uid, state);
                return HNINDAOJCKP.None;
            }
        }

        public HNINDAOJCKP Favorite(uint uid, uint dish, out bool favorite)
        {
            lock (AccountLock.For(uid))
            {
                CookState state = Load(uid);
                favorite = false;
                if (!state.Dishes.TryGetValue(dish, out DishFlags? flags))
                    return HNINDAOJCKP.LobbyDishIndexUnlock;

                flags.Favorite = !flags.Favorite;
                favorite = flags.Favorite;
                Save(uid, state);
                return HNINDAOJCKP.None;
            }
        }

        // ----- coffee -----

        private LobbyCafeBuffData? CoffeeRecipe(CookState state, uint kind)
        {
            uint level = state.CoffeeLevels.GetValueOrDefault(kind, 1u);
            return tableService.GetTable<LobbyCafeBuffData>().FirstOrDefault(row =>
                TableFields.U(row, 2) == kind && (TableFields.U(row, 3) switch
                {
                    1 => ILobbyCookingService.CoffeeKinds.Contains(kind) && TableFields.U(row, 11) == level,
                    2 => TableFields.U(row, 22) == 1 || state.CoffeeLevels.ContainsKey(kind),
                    _ => false
                }));
        }

        public HNINDAOJCKP UnlockSpecialCoffee(uint uid, uint kind, bool universal, List<IMessage> messages, out bool learned)
        {
            lock (AccountLock.For(uid))
            {
                learned = false;
                var row = tableService.GetTable<LobbyCafeBuffData>().FirstOrDefault(r =>
                    TableFields.U(r, 2) == kind && TableFields.U(r, 3) == 2);
                if (kind == 0 || row is null)
                    return HNINDAOJCKP.ClientInputInvalid;

                CookState state = Load(uid);
                if (state.CoffeeLevels.ContainsKey(kind) || TableFields.U(row, 22) == 1)
                    return HNINDAOJCKP.None;

                var price = TableFields.Map(row, 13);
                if (price.Count == 0 || price.Any(p => p.Key == 0 || p.Value is 0 or > int.MaxValue))
                    return HNINDAOJCKP.LobbyCoffeeLocked;

                Dictionary<uint, int> cost;
                if (universal)
                {
                    // The special drinks tab offers the universal recipe for every priced special
                    // (help text 98825). The rotating guest only determines the current conversation.
                    if (tableService.GetTable<LobbyConfigData>().FirstOrDefault() is not { } config
                        || TableFields.U(config, 53) == 0)
                        return HNINDAOJCKP.LobbyCoffeeLocked;
                    cost = new() { [TableFields.U(config, 53)] = 1 };
                }
                else
                    cost = price.ToDictionary(p => p.Key, p => (int)p.Value);

                if (!itemUse.Spend(uid, cost, messages))
                    return HNINDAOJCKP.ItemNotEnough;

                var before = ChallengeCounters(state);
                state.CoffeeLevels[kind] = 1;
                Save(uid, state);
                NotifyChallenges(state, before, messages);
                learned = true;
                return HNINDAOJCKP.None;
            }
        }

        public HNINDAOJCKP UpgradeCafe(uint uid, uint lobbyLevel, out uint level)
        {
            lock (AccountLock.For(uid))
            {
                var state = Load(uid);
                level = state.CafeLevel;
                var levels = tableService.GetTable<LobbyCafeLevelData>();
                var current = levels.FirstOrDefault(r => TableFields.U(r, 1) == state.CafeLevel);
                if (current is null || !levels.Any(r => TableFields.U(r, 1) == state.CafeLevel + 1))
                    return HNINDAOJCKP.LobbyCafeBuffLevelMax;
                if (lobbyLevel < TableFields.U(current, 2))
                    return HNINDAOJCKP.LobbyLevelNotEnough;

                level = ++state.CafeLevel;
                Save(uid, state);
                return HNINDAOJCKP.None;
            }
        }

        public bool HasActiveCoffee(uint uid, long now)
        {
            lock (AccountLock.For(uid))
                return Load(uid).ActiveCoffeeBuff(now) != 0;
        }

        public SC_LobbyGetCafeInfo CafeInfo(uint uid, long now)
        {
            lock (AccountLock.For(uid))
            {
                CookState state = Load(uid);
                var info = new SC_LobbyGetCafeInfo
                {
                    FMICMDLIOJD = state.ActiveCoffeeBuff(now),
                    CMADKJPJPHF = state.CafeLevel,
                    IAOJDFGPGKA = { state.CoffeeTopics },
                    // The client rebuilds unlocked specials from field 5 on login, not the
                    // classic level map. Keep reading both kinds from existing saves.
                    PMNDAICHKKO = { state.CoffeeLevels.Keys.Except(ILobbyCookingService.CoffeeKinds).Order() },
                    POFLALGADAO = { state.CoffeeFavorites.Order() }
                };
                foreach (uint kind in ILobbyCookingService.CoffeeKinds)
                    info.FFNCCJADIDB[kind] = state.CoffeeLevels.GetValueOrDefault(kind, 1u);
                return info;
            }
        }

        public IReadOnlyList<UserDropCache> GrantCafeDrops(uint uid, long now, uint stamina, List<IMessage> updates)
        {
            if (stamina == 0)
                return [];

            lock (AccountLock.For(uid))
            {
                var state = Load(uid);
                uint buff = state.ActiveCoffeeBuff(now);
                if (buff == 0)
                    return [];

                var recipe = tableService.GetTable<LobbyCafeBuffData>().FirstOrDefault(r => TableFields.U(r, 1) == buff);
                var cafe = tableService.GetTable<LobbyCafeLevelData>().FirstOrDefault(r => TableFields.U(r, 1) == state.CafeLevel);
                if (recipe is null || cafe is null)
                    return [];
                uint drinkStep = TableFields.U(recipe, 14);
                uint cafeStep = TableFields.U(cafe, 3);
                if (drinkStep == 0 || cafeStep == 0)
                    return [];

                // The two thresholds are independent. Kind 67 rolls every 60 stamina, credits every 10.
                ulong drinkTotal = (ulong)state.CoffeeRemainder + stamina;
                ulong cafeTotal = (ulong)state.CafeRemainder + stamina;
                state.CoffeeRemainder = (uint)(drinkTotal % drinkStep);
                state.CafeRemainder = (uint)(cafeTotal % cafeStep);
                Save(uid, state);

                List<UserDropCache> drops = [];
                void Grant(uint id, ulong count)
                {
                    if (id != 0 && count is > 0 and <= int.MaxValue && rewardService.Grant(uid, id, (int)count, updates).Granted)
                        drops.Add(new UserDropCache { ItemId = id, ItemNum = (uint)count });
                }

                foreach ((uint item, uint amount) in TableFields.Map(cafe, 4))
                    Grant(item, (cafeTotal / cafeStep) * amount);

                // Column 18 points to a weighted DropPackageData row, including zero drops and
                // variable amounts (e.g. 400012 pays 1 or 2). Roll once per completed interval,
                // then grant the totals so a batch sweep sends one inventory update per item.
                uint package = TableFields.U(recipe, 18);
                ulong rolls = drinkTotal / drinkStep;
                if (package != 0 && rolls > 0)
                {
                    Dictionary<uint, ulong> totals = [];
                    for (ulong i = 0; i < rolls; i++)
                        foreach ((uint item, int count) in itemUse.RollPackage(package))
                            totals[item] = totals.GetValueOrDefault(item) + (uint)count;

                    foreach ((uint item, ulong total) in totals)
                        Grant(item, total);
                }

                return drops;
            }
        }

        // Both the panel and claims use the same capped progress. Only earned heat counts,
        // including heat from the cafe. Daily and weekly reward resets do not undo bedroom progress.
        private IEnumerable<(LobbyBedroomTaskData Task, uint Progress)> BedroomProgress(uint uid, long now, CookState state)
        {
            if (!systemUnlocks.UnlockedSet(uid).Contains(44024))
                yield break;

            uint heat = lobbyHeat.Get(uid, now).Total;
            foreach (var task in tableService.GetTable<LobbyBedroomTaskData>())
            {
                uint condition = TableFields.U(task, 6);
                uint target = TableFields.U(task, 7);
                if (condition is not (4501 or 4502 or 4507) || target == 0
                    || TableFields.U(task, 13) != 0 || TableFields.U64(task, 15) > (ulong)now)
                    continue;
                // Only successful self-made dishes raise proficiency. Earlier saves have no lifetime dinner count.
                ulong progress = condition switch
                {
                    4501 => heat,
                    4502 => state.DrinksMade,
                    _ => (ulong)state.Proficiency + state.DinnersMade
                };
                yield return (task, (uint)Math.Min(progress, target));
            }
        }

        public CommonQuestCounters CafeTasks(uint uid, long now)
        {
            lock (AccountLock.For(uid))
            {
                var state = Load(uid);
                CommonQuestCounters result = new() { Type = CommonQuestCounters.Types.Type.LobbyBedRoom };
                foreach (var (task, progress) in BedroomProgress(uid, now, state))
                {
                    uint target = TableFields.U(task, 7);
                    result.JGOJBNHMJJH[task.Id] = progress;
                    // A false entry means ready to claim. Omit unfinished tasks even when progress is nonzero.
                    if (progress >= target)
                        result.Rewards[task.Id] = state.CafeClaims.Contains(task.Id);
                }
                return result;
            }
        }

        public IEnumerable<IMessage> CafeSyncs(uint uid, long now, bool notify = false)
        {
            var tasks = CafeTasks(uid, now);
            foreach (var group in tasks.JGOJBNHMJJH.GroupBy(pair => pair.Value))
                yield return new SC_PlayerStatusCounterSync
                {
                    Num = (uint)group.Key,
                    Watchers = { group.Select(pair => new PELLFAAPKOL { SystemId = 90, UniqueId = pair.Key }) }
                };

            // Login already includes rewards in SC_QuestCount. During play, tell the client which are ready.
            if (!notify)
            {
                foreach (var update in ChallengeSyncs(CafeChallenges(uid)))
                    yield return update;
                yield break;
            }
            CommonQuestCounters ready = new() { Type = tasks.Type };
            foreach (var reward in tasks.Rewards)
                if (!reward.Value)
                    ready.Rewards[reward.Key] = false;
            if (ready.Rewards.Count > 0)
                yield return new SC_CommonQuestCountUpdate { Counters = ready };
        }

        public List<uint> ClaimCafeTasks(uint uid, long now, IEnumerable<uint>? requested, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                var state = Load(uid);
                var ids = requested?.ToHashSet();
                List<uint> taken = [];
                foreach (var (task, progress) in BedroomProgress(uid, now, state))
                {
                    if ((ids != null && !ids.Contains(task.Id)) || state.CafeClaims.Contains(task.Id)
                        || progress < TableFields.U(task, 7))
                        continue;

                    // Each eligible row grants a single material. Leave unknown reward formats unclaimed.
                    var rewards = TableFields.Map(task, 14);
                    if (rewards.Count != 1 || rewards[0].Value is 0 or > int.MaxValue
                        || !rewardService.Grant(uid, rewards[0].Key, (int)rewards[0].Value, messages).Granted)
                        continue;
                    state.CafeClaims.Add(task.Id);
                    taken.Add(task.Id);
                }
                if (taken.Count > 0)
                    Save(uid, state);
                return taken;
            }
        }

        // The cafe shares the achievement challenge screen with other systems. Conditions
        // 3610, 3611 and 3613 count available recipes, one guest's six topics and full guests.
        private const uint AllTopics = 0x3f;

        private IEnumerable<(AchievementChallengeData Row, uint Progress, uint Target)> ChallengeProgress(CookState state)
        {
            // Count the seven classics and the free special as well as learned specials.
            // Higher levels of a recipe and removed table rows must not inflate the count.
            var recipes = tableService.GetTable<LobbyCafeBuffData>();
            var guests = recipes.Where(r => TableFields.U(r, 3) == 2)
                .Select(r => r.BuffId).Where(id => (state.CoffeeTopics.GetValueOrDefault(id) & AllTopics) == AllTopics)
                .ToHashSet();
            uint drinks = (uint)recipes.Where(r => TableFields.U(r, 22) == 1 || state.CoffeeLevels.ContainsKey(r.Flag))
                .Select(r => r.Flag).Distinct().Count();

            Dictionary<uint, (uint Progress, uint Target)> details = [];
            foreach (var detail in tableService.GetTable<AchievementChallengeDetailData>())
            {
                // The old generated name "Reward" is actually the condition ID (column 2).
                uint progress = detail.Reward switch
                {
                    3610 => drinks,
                    3611 when detail.ConditionArg0 > 0 && guests.Contains((uint)detail.ConditionArg0) => 1,
                    3613 => (uint)guests.Count,
                    _ => 0
                };
                if (progress > 0 && detail.ConditionNum > 0)
                    details[detail.Id] = (Math.Min(progress, detail.ConditionNum), detail.ConditionNum);
            }

            foreach (var row in tableService.GetTable<AchievementChallengeData>())
                if (details.TryGetValue(TableFields.U(row, 2), out var entry))
                    yield return (row, entry.Progress, entry.Target);
        }

        private CommonQuestCounters ChallengeCounters(CookState state)
        {
            CommonQuestCounters counters = new() { Type = CommonQuestCounters.Types.Type.AchievementChallenge };
            foreach (var (row, progress, target) in ChallengeProgress(state))
            {
                counters.JGOJBNHMJJH[row.Id] = progress;
                if (progress == target)
                    counters.Rewards[row.Id] = state.CafeChallengeClaims.Contains(row.Id);
            }
            return counters;
        }

        public CommonQuestCounters CafeChallenges(uint uid)
        {
            lock (AccountLock.For(uid))
                return ChallengeCounters(Load(uid));
        }

        private static IEnumerable<IMessage> ChallengeSyncs(CommonQuestCounters counters)
        {
            foreach (var group in counters.JGOJBNHMJJH.GroupBy(entry => entry.Value))
                yield return new SC_PlayerStatusCounterSync
                {
                    Num = (uint)group.Key,
                    Watchers = { group.Select(entry => new PELLFAAPKOL { SystemId = 63, UniqueId = entry.Key }) }
                };
        }

        private void NotifyChallenges(CookState state, CommonQuestCounters before, List<IMessage> messages)
        {
            var changes = ChallengeCounters(state);
            foreach (var (id, value) in before.JGOJBNHMJJH)
                if (changes.JGOJBNHMJJH.GetValueOrDefault(id) == value)
                    changes.JGOJBNHMJJH.Remove(id);
            foreach (uint id in before.Rewards.Keys)
                changes.Rewards.Remove(id);
            messages.AddRange(ChallengeSyncs(changes));
            if (changes.Rewards.Count > 0)
                messages.Add(new SC_CommonQuestCountUpdate { Counters = changes });
        }

        public List<uint> ClaimCafeChallenges(uint uid, IEnumerable<uint>? requested, List<IMessage> messages)
        {
            lock (AccountLock.For(uid))
            {
                CookState state = Load(uid);
                var ids = requested?.ToHashSet();
                List<uint> taken = [];
                // The client shows a completion toast for every challenge in this update.
                CommonQuestCounters claimed = new() { Type = CommonQuestCounters.Types.Type.AchievementChallenge };
                foreach (var (row, progress, target) in ChallengeProgress(state))
                {
                    if (progress < target || (ids != null && !ids.Contains(row.Id)) || state.CafeChallengeClaims.Contains(row.Id))
                        continue;
                    if (row.Reward.Count != 1 || !row.Reward.TryGetValue(501, out uint medals)
                        || medals is 0 or > int.MaxValue || !rewardService.Grant(uid, 501, (int)medals, messages).Granted)
                        continue;
                    state.CafeChallengeClaims.Add(row.Id);
                    taken.Add(row.Id);
                    claimed.JGOJBNHMJJH[row.Id] = progress;
                    claimed.Rewards[row.Id] = true;
                }
                if (taken.Count > 0)
                {
                    Save(uid, state);
                    messages.Add(new SC_CommonQuestCountUpdate { Counters = claimed });
                }
                return taken;
            }
        }

        private uint CurrentBarista(long now) => CafeSchedule.Current(tableService, now)?.Args.FirstOrDefault() ?? 0;

        public HNINDAOJCKP RecordCoffeeTopic(uint uid, uint guest, uint topic, long now, List<IMessage>? updates = null, Plan? lastShift = null)
        {
            if (guest == 0 || topic is 0 or > 6)
                return HNINDAOJCKP.ClientInputInvalid;

            uint current = CurrentBarista(now);
            if (current != guest && updates != null && lastShift?.Args.FirstOrDefault() == guest
                && now - lastShift.CloseTime is > 0 and <= CafeSchedule.WeekSeconds)
            {
                // Finish a stale PC scene (across gap OR direct adjacent-week guest switch) without crediting a topic. Restore real checkmarks.
                updates.Add(CafeInfo(uid, now));
                return HNINDAOJCKP.None;
            }
            if (current != guest)
                return HNINDAOJCKP.ClientInputInvalid;

            lock (AccountLock.For(uid))
            {
                // PC can finish the guest scene before MakeCoffee. A topic must never consume a cup.
                CookState state = Load(uid);
                if (state.CoffeeDay == Day(now) && state.CoffeeGuest != guest)
                    return HNINDAOJCKP.ClientInputInvalid;

                uint previous = state.CoffeeTopics.GetValueOrDefault(guest);
                uint updated = previous | (1u << ((int)topic - 1));
                if (previous != updated)
                {
                    var before = updates != null && (updated & AllTopics) == AllTopics ? ChallengeCounters(state) : null;
                    state.CoffeeTopics[guest] = updated;
                    Save(uid, state);
                    if (before != null && updates != null)
                        NotifyChallenges(state, before, updates);
                }
                return HNINDAOJCKP.None;
            }
        }

        public HNINDAOJCKP SetCoffeeFavorite(uint uid, uint kind, bool remove)
        {
            lock (AccountLock.For(uid))
            {
                CookState state = Load(uid);
                if (CoffeeRecipe(state, kind) is null)
                    return HNINDAOJCKP.LobbyCoffeeLocked;

                if (remove ? state.CoffeeFavorites.Remove(kind) : state.CoffeeFavorites.Add(kind))
                    Save(uid, state);
                return HNINDAOJCKP.None;
            }
        }

        public HNINDAOJCKP MakeCoffee(uint uid, uint kind, long now, out uint buff, out bool made)
        {
            lock (AccountLock.For(uid))
            {
                made = false;
                buff = 0;
                CookState state = Load(uid);
                var row = CoffeeRecipe(state, kind);
                if (row is null)
                    return HNINDAOJCKP.LobbyCoffeeLocked;

                long today = Day(now);
                if (state.CoffeeDay == today)
                {
                    // A retried order must keep the original buff, even after a drink upgrade.
                    if (!tableService.GetTable<LobbyCafeBuffData>().Any(r =>
                        TableFields.U(r, 1) == state.CoffeeBuff && TableFields.U(r, 2) == kind))
                        return HNINDAOJCKP.LobbyCoffeeBuffAlreadyExist;
                    buff = state.CoffeeBuff;
                    return HNINDAOJCKP.None;
                }

                made = true;
                state.DrinksMade++;
                state.CoffeeRemainder = state.CafeRemainder = 0;

                state.CoffeeGuest = TableFields.U(row, 3) == 2 ? CurrentBarista(now) : 0;
                state.CoffeeDay = today;
                state.CoffeeBuff = buff = TableFields.U(row, 1);
                Save(uid, state);
                Log.Information("Cooking: account {Uid} made coffee kind {Kind} (buff row {Buff}).", uid, kind, buff);
                return HNINDAOJCKP.None;
            }
        }

        // ----- levels -----

        /// <summary>
        /// Level of a dinner dish group. The groups owned from the start (<see cref="ILobbyCookingService.DinnerGroups"/>) are level 1;
        /// every other group of LobbyCookBuffData (the dishes added by later updates, e.g. 19 = Döner Kebab) starts at 0 and is
        /// "unlocked" by buying its level-1 row (column 13 = its price). Before, those groups were refused as invalid input
        /// ("client data anomaly").
        /// </summary>
        private static uint DinnerLevel(CookState state, uint group) =>
            state.DinnerLevels.TryGetValue(group, out uint level) ? level : ILobbyCookingService.DinnerGroups.Contains(group) ? 1u : 0u;

        private IEnumerable<uint> AllDinnerGroups() =>
            tableService.GetTable<LobbyCookBuffData>().Select(r => TableFields.U(r, 3)).Where(g => g != 0).Distinct().Order();

        public IReadOnlyDictionary<uint, uint> DinnerLevels(uint uid)
        {
            lock (AccountLock.For(uid))
            {
                CookState state = Load(uid);
                return AllDinnerGroups().Select(g => (g, DinnerLevel(state, g))).Where(p => p.Item2 > 0).ToDictionary(p => p.g, p => p.Item2);
            }
        }

        public HNINDAOJCKP UpgradeDinner(uint uid, uint group, List<IMessage> messages, out uint level)
        {
            lock (AccountLock.For(uid))
            {
                level = 0;
                if (!AllDinnerGroups().Contains(group))
                    return HNINDAOJCKP.ClientInputInvalid;

                CookState state = Load(uid);
                level = DinnerLevel(state, group);
                uint wanted = level + 1;
                IMessage? next = tableService.GetTable<LobbyCookBuffData>().FirstOrDefault(r => TableFields.U(r, 3) == group && TableFields.U(r, 6) == wanted);
                if (next is null)
                    return HNINDAOJCKP.LobbyFoodBuffLevelMax;

                Dictionary<uint, int> cost = [];
                foreach (string part in TableFields.S(next, 13).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    string[] pair = part.Split(':');
                    if (pair.Length == 2 && uint.TryParse(pair[0], out uint item) && int.TryParse(pair[1], out int count) && count > 0)
                        cost[item] = cost.GetValueOrDefault(item) + count;
                }

                if (cost.Count > 0 && !itemUse.Spend(uid, cost, messages))
                    return HNINDAOJCKP.ItemNotEnough;

                state.DinnerLevels[group] = ++level;
                Save(uid, state);
                Log.Information("Cooking: account {Uid} raised dinner buff group {Group} to level {Level}.", uid, group, level);
                return HNINDAOJCKP.None;
            }
        }

        public HNINDAOJCKP UpgradeCoffee(uint uid, uint kind, List<IMessage> messages, out uint level)
        {
            lock (AccountLock.For(uid))
            {
                level = 0;
                if (!ILobbyCookingService.CoffeeKinds.Contains(kind))
                    return HNINDAOJCKP.LobbyCoffeeLocked;

                CookState state = Load(uid);
                level = state.CoffeeLevels.GetValueOrDefault(kind, 1u);
                uint wanted = level + 1;
                IMessage? next = tableService.GetTable<LobbyCafeBuffData>().FirstOrDefault(r => TableFields.U(r, 2) == kind && TableFields.U(r, 3) == 1 && TableFields.U(r, 11) == wanted);
                if (next is null)
                    return HNINDAOJCKP.LobbyCafeBuffLevelMax;

                Dictionary<uint, int> cost = TableFields.Map(next, 12).Where(p => p.Value > 0).ToDictionary(p => p.Key, p => (int)p.Value);
                if (cost.Count > 0 && !itemUse.Spend(uid, cost, messages))
                    return HNINDAOJCKP.ItemNotEnough;

                state.CoffeeLevels[kind] = ++level;
                Save(uid, state);
                Log.Information("Cooking: account {Uid} raised coffee kind {Kind} to level {Level}.", uid, kind, level);
                return HNINDAOJCKP.None;
            }
        }

        // ----- helpers -----

        // The caller holds the account lock, including when a gift arrives before a bag refresh.
        private CookState LoadDishBag(uint uid, long now)
        {
            CookState state = Load(uid);
            long today = Day(now);
            if (state.BagDay >= today)
                return state;
            if (state.BagDay >= 0 || state.Bag.Count == 0)
                return state.WithEmptyBag(today);

            // A legacy bag has no cooking date. Keep it for its first observed game day.
            // Persist that date once so reconnecting tomorrow cannot extend its lifetime.
            state.BagDay = today;
            Save(uid, state);
            return state;
        }

        private static BagDish AddToBag(CookState state, uint dish, uint rank, uint buff, uint count)
        {
            BagDish? entry = state.Bag.FirstOrDefault(b => b.Dish == dish && b.Rank == rank && b.Buff == buff);
            if (entry is null)
                state.Bag.Add(entry = new BagDish { Dish = dish, Rank = rank, Buff = buff });
            entry.Count += count;
            return entry;
        }

        private static void Take(CookState state, Dictionary<(uint Dish, uint Rank, uint Buff), uint> wanted, List<IMessage> messages)
        {
            foreach (((uint dish, uint rank, uint buff), uint num) in wanted)
            {
                BagDish entry = state.Bag.First(b => b.Dish == dish && b.Rank == rank && b.Buff == buff);
                entry.Count -= num;
                messages.Add(new SC_UpdateDishNum { ItemId = dish, Rank = rank, AEOAALPABHP = buff, Num = entry.Count });
            }

            state.Bag.RemoveAll(b => b.Count == 0);
        }

        private uint GreatChance(uint proficiency)
        {
            IMessage? level = tableService.GetTable<LobbyCookProficiencyData>()
                .Where(r => TableFields.U(r, 2) <= proficiency).OrderBy(r => TableFields.U(r, 3)).LastOrDefault();
            return level is null ? 0 : TableFields.U(level, 4);
        }

        /// <summary>The single numeric stat column of a <c>PropertyData</c> row (ASSUMPTION: its value is what the client prints).</summary>
        private uint PropertyValue(uint rowId)
        {
            IMessage? row = tableService.GetTable<PropertyData>().FirstOrDefault(r => TableFields.U(r, 1) == rowId);
            if (row is null)
                return 0;

            foreach (var field in row.Descriptor.Fields.InFieldNumberOrder().Where(f => f.FieldNumber > 1))
                if (field.Accessor.GetValue(row) is { } value && !field.IsRepeated && !field.IsMap && Convert.ToInt64(value is IMessage ? 0 : value) is var number and > 0)
                    return (uint)number;
            return 0;
        }

        private bool Owns(uint uid, uint gun) => gun != 0 && accountService.GetByUid(uid)?.Guns.Any(g => g.GunId == gun) == true;

        private uint LoveCap() => love.Cap;

        private long LoveThreshold(uint level) => love.Threshold(level);

        private CookState Load(uint uid)
        {
            CookState state = accountState.Get<CookState>(uid, StateKey) ?? new CookState();
            if (state.CafeLevel == 0)
                state.CafeLevel = FreshStartOptions.IsFresh(uid) ? 1u : 5u;
            return state;
        }

        private void Save(uint uid, CookState state) => accountState.Set(uid, StateKey, state);

        private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        /// <summary>Day number; the day changes at 21:00 UTC (05:00 UTC+8).</summary>
        private static long Day(long time) => GameDay.Number(time);
    }
}
