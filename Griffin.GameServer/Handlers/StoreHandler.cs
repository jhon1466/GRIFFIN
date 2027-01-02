using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.Common.Table;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;
using Serilog;

namespace Griffin.GameServer.Handlers
{
    public sealed class StoreHandler(
        ITableService tableService,
        IResourceService resourceService,
        IRewardService rewardService,
        IItemUseService itemUse,
        IItemService itemService,
        IAccountStateService accountState,
        IDailyQuestProgressService questProgress) : StoreHandlerBase
    {
        private const string PurchasesKey = "store.purchases";
        private const string ManualRefreshKey = "store.manual-refresh.v1";
        public static object AccountLock(uint uid) => Services.AccountLock.For(uid);

        public override void HandleStore(CS_Store request, Connection connection)
        {
            SC_Store response = new()
            {
                Mayling = new Mayling(),
                Refresh = new StoreRefresh(),
                Test = new StoreTest { Age = new StoreTest.Types.Age() },
            };
            long storeNow = connection.GameClockSeconds();
            Dictionary<uint, uint> purchases = connection.Account is null ? [] : Purchases(connection.Account.Uid);
            Dictionary<uint, StoreGoodData> goods = tableService.GetTable<StoreGoodData>().ToDictionary(good => good.Id);
            Dictionary<uint, StoreTagData> tags = tableService.GetTable<StoreTagData>().ToDictionary(tag => tag.Id);
            var recipeItems = tableService.GetTable<ItemData>().Where(i => i.Type == GuestRecipe).Select(i => i.Id).ToHashSet();

            // Build the catalog from the installed client's versioned tables. The previous
            // response was copied from another account and contained fixed IDs and deadlines.
            foreach (StoreGoodByTagData group in tableService.GetTable<StoreGoodByTagData>())
            {
                uint tagId = group.Tag;
                if (!tags.TryGetValue(tagId, out StoreTagData? tag) || !IsActive(tag, storeNow))
                    continue;

                MarketTag marketTag = new();
                foreach (uint goodId in group.Id)
                {
                    if (!goods.TryGetValue(goodId, out StoreGoodData? good) || !RecipeOnSale(good, storeNow, recipeItems))
                        continue;

                    uint bought = purchases.GetValueOrDefault(good.Id);
                    if (LimitOf(good) > 0 && bought >= LimitOf(good))
                        continue;

                    marketTag.Goods.Add(new MarketGood
                    {
                        Id = good.Id,
                        Num = LimitOf(good) > 0 ? LimitOf(good) - bought : 0,
                        PriceType = good.PriceType,
                        Price = good.Price,
                        CBGAEKOCDOL = good.BuyReward,
                    });
                }

                if (marketTag.Goods.Count == 0)
                    continue;

                response.Tags[tagId] = marketTag;
                ulong endsAt = TableFields.U64(tag, 13);
                if (endsAt > (ulong)storeNow)
                    response.Refresh.Tags[tagId] = (long)endsAt;
                // only bought goods: the whole answer must stay under 64 KB and an unbought goods has nothing to count down to
                foreach (uint goodId in group.Id.Where(purchases.ContainsKey))
                    if (goods.TryGetValue(goodId, out StoreGoodData? refreshing) && NextRefresh(refreshing) is > 0 and long nextRefresh)
                        response.Refresh.Goods[goodId] = nextRefresh;
            }

            // the client knows the limit from its own table; only bought goods need a history (the answer must stay under 64 KB)
            foreach (StoreGoodData good in goods.Values.Where(good => purchases.ContainsKey(good.Id)))
                response.Histories[good.Id] = new StoreHistory
                {
                    Count = purchases.GetValueOrDefault(good.Id),
                    Total = LimitOf(good),
                };

            if (connection.Account is not null)
            {
                Dictionary<uint, uint> manualRefresh = accountState.Get<Dictionary<uint, uint>>(
                    connection.Account.Uid, ManualRefreshKey) ?? [];
                foreach ((uint tagId, uint count) in manualRefresh)
                    response.ManualRefreshTimes[tagId] = count;
            }

            // BasePacket length is uint16 (65535 bytes): if active tags push SC_Store over 64 KB, drop real-money goods (PriceType == 0) first.
            if (response.CalculateSize() > 64000)
            {
                foreach (uint tagId in response.Tags.Keys.ToList())
                {
                    MarketTag tag = response.Tags[tagId];
                    for (int i = tag.Goods.Count - 1; i >= 0; i--)
                        if (tag.Goods[i].PriceType == 0)
                            tag.Goods.RemoveAt(i);
                    if (tag.Goods.Count == 0)
                        response.Tags.Remove(tagId);
                }
            }

            connection.Send(8, response);
        }
        public override void HandleStoreBuy(CS_StoreBuy request, Connection connection)
        {
            if (connection.Account is null)
                return;

            lock (AccountLock(connection.Account.Uid))
            {
                List<IMessage> messages = [];
                List<(uint ItemId, int Count)> obtained = [];
                SC_StoreBuy result = Buy(connection.Account.Uid, request, messages, obtained, connection.GameClockSeconds());
                PurchaseFeedback.Add(messages, obtained);
                messages.Add(result);
                connection.SendAutoEncrypted(messages.ToArray());
            }
        }

        public override void HandleStoreBatchBuy(CS_StoreBatchBuy request, Connection connection)
        {
            if (connection.Account is null)
                return;

            lock (AccountLock(connection.Account.Uid))
            {
                List<IMessage> messages = [];
                SC_StoreBatchBuy batch = new();
                List<(uint ItemId, int Count)> obtained = [];
                long now = connection.GameClockSeconds();
                foreach (CS_StoreBuy buy in request.HDNGMDLJHGJ)
                    batch.HDNGMDLJHGJ.Add(Buy(connection.Account.Uid, buy, messages, obtained, now));
                PurchaseFeedback.Add(messages, obtained);

                messages.Add(batch);
                connection.SendAutoEncrypted(messages.ToArray());
            }
        }

        public override void HandleStoreBlackBuy(CS_StoreBlackBuy request, Connection connection)
        {
            if (connection.Account is null)
                return;

            lock (AccountLock(connection.Account.Uid))
            {

            // EsBlackstoreTypeData maps the request's type id to one of the two
            // EsGoodsByStoreTagData lists; the request index selects a row in that list.
            EsBlackstoreTypeData? type = tableService.GetTable<EsBlackstoreTypeData>()
                .FirstOrDefault(row => row.Id == request.TagId);
            if (type is null)
            {
                connection.Refuse(MsgId.MsgCsStoreBlackBuy, HNINDAOJCKP.StoreTagNotFound);
                return;
            }

            EsGoodsByStoreTagData? group = tableService.GetTable<EsGoodsByStoreTagData>()
                .FirstOrDefault(row => row.Id == type.Col3);
            if (group is null || request.Index >= group.Goods.Count)
            {
                connection.Refuse(MsgId.MsgCsStoreBlackBuy, HNINDAOJCKP.StoreCannotFindGoods);
                return;
            }

            uint goodId = group.Goods[(int)request.Index];
            EsGoodsData? good = tableService.GetTable<EsGoodsData>().FirstOrDefault(row => row.Id == goodId);
            if (good is null || good.Goods.Count == 0 || good.Price.Count == 0)
            {
                connection.Refuse(MsgId.MsgCsStoreBlackBuy, HNINDAOJCKP.TableDataNotValid);
                return;
            }

            Dictionary<uint, int> cost = [];
            foreach ((uint itemId, uint amount) in good.Price)
            {
                if (itemId == 0 || amount == 0 || amount > int.MaxValue
                    || !tableService.GetTable<ItemData>().Any(item => item.Id == itemId))
                {
                    connection.Refuse(MsgId.MsgCsStoreBlackBuy, HNINDAOJCKP.TableDataNotValid);
                    return;
                }
                cost[itemId] = (int)amount;
            }

            if (good.Goods.Any(pair => pair.Value > int.MaxValue))
            {
                connection.Refuse(MsgId.MsgCsStoreBlackBuy, HNINDAOJCKP.TableDataNotValid);
                return;
            }
            List<(uint ItemId, int Count)> rewards = good.Goods
                .Select(pair => (pair.Key, (int)pair.Value)).ToList();
            if (rewards.Count == 0 || rewards.Any(reward => reward.ItemId == 0 || reward.Count <= 0
                || !IsKnownReward(reward.ItemId)))
            {
                connection.Refuse(MsgId.MsgCsStoreBlackBuy, HNINDAOJCKP.TableDataNotValid);
                return;
            }

            List<IMessage> messages = [];
            if (!itemUse.Spend(connection.Account.Uid, cost, messages))
            {
                connection.Refuse(MsgId.MsgCsStoreBlackBuy, HNINDAOJCKP.ItemNotEnough);
                return;
            }

            foreach ((uint itemId, int amount) in rewards)
            {
                if (rewardService.Grant(connection.Account.Uid, itemId, amount, messages).Granted)
                    continue;

                foreach ((uint refundItem, int refundAmount) in cost)
                    rewardService.Grant(connection.Account.Uid, refundItem, refundAmount, messages);
                connection.Refuse(MsgId.MsgCsStoreBlackBuy, HNINDAOJCKP.TableDataNotValid);
                return;
            }

            PurchaseFeedback.Add(messages, rewards);
            messages.Add(new SC_StoreBlackBuy
            {
                TagId = request.TagId,
                Index = request.Index,
                Good = new MarketGood
                {
                    Id = good.Id,
                    Num = 1,
                    PriceType = cost.Count == 1 ? cost.Keys.Single() : 0,
                    Price = cost.Count == 1 ? cost.Values.Single() : 0,
                },
            });
            connection.SendAutoEncrypted(messages.ToArray());
            }
        }

        private bool IsKnownReward(uint itemId) =>
            tableService.GetTable<GunData>().Any(gun => gun.Id == itemId)
            || tableService.GetTable<GunWeaponData>().Any(weapon => weapon.Id == itemId)
            || tableService.GetTable<WeaponSkinData>().Any(skin => skin.Id == itemId)
            || tableService.GetTable<ClothesData>().Any(clothes => clothes.Id == itemId)
            || tableService.GetTable<ItemData>().Any(item => item.Id == itemId);

        /// <summary>
        /// One purchase from the <c>StoreGoodData</c> table: <c>PriceType</c> is the currency item and <c>Price</c> the amount,
        /// <c>Reward</c> the "item:count,item:count;" payload and <c>Limit</c> the number of purchases (0 = unlimited).
        /// Goods paid with real money are refused (there is no payment); the counters of limited goods never reset (the
        /// refresh periods are not in the tables).
        /// </summary>
        /// <summary>A purchase made by another feature (the bargained skin of an event), under the same rules as the store.</summary>
        public SC_StoreBuy BuyFor(uint uid, uint goodsId, List<IMessage> messages, long now)
        {
            lock (AccountLock(uid))
            {
                // the store checks the price type the client names: take the catalog's own one
                uint priceType = tableService.GetTable<StoreGoodData>().FirstOrDefault(g => g.Id == goodsId)?.PriceType ?? 0;
                List<(uint ItemId, int Count)> obtained = [];
                SC_StoreBuy result = Buy(uid, new CS_StoreBuy { GoodsId = goodsId, PriceType = priceType }, messages, obtained, now);
                PurchaseFeedback.Add(messages, obtained);
                return result;
            }
        }

        private SC_StoreBuy Buy(uint uid, CS_StoreBuy request, List<IMessage> messages, List<(uint ItemId, int Count)> obtained, long now)
        {
            SC_StoreBuy Reply(MANKAOBLPBJ.Types.Code code) =>
                new() { Code = code, GoodsId = request.GoodsId, PriceType = request.PriceType };

            StoreGoodData? good = tableService.GetTable<StoreGoodData>().FirstOrDefault(g => g.Id == request.GoodsId);
            if (good is null)
            {
                Log.Warning("Store: goods {GoodsId} is not in StoreGoodData.", request.GoodsId);
                return Reply(MANKAOBLPBJ.Types.Code.Locked);
            }

            if (!RecipeOnSale(good, now))
                return Reply(MANKAOBLPBJ.Types.Code.Locked);

            // Optional reward selection is a separate catalog flow. Until its price and
            // ownership contract is implemented, reject it rather than granting the default item.
            if (request.Optional.Count != 0)
                return Reply(MANKAOBLPBJ.Types.Code.OptionalError);

            Dictionary<uint, uint> purchases = Purchases(uid);
            uint bought = purchases.GetValueOrDefault(good.Id);
            // hope = how many the player asked for with the quantity selector (1 when absent)
            uint quantity = Math.Clamp(request.Hope, 1u, 999u);
            if (LimitOf(good) > 0 && bought + quantity > LimitOf(good))
                return Reply(MANKAOBLPBJ.Types.Code.LimitAgain);

            // A goods can have two prices and the player picks one: columns 4 and 5 (currency, amount) or columns 9 and 10 (R-126: the furniture and
            // decoration of the crew deck cost 1610000 or credits, 280 goods; paying with the second one was always refused with PriceAgain).
            // Do not silently charge a table-defined currency when the request names another one.
            uint priceType = good.PriceType;
            double price = good.Price;
            if (request.PriceType != priceType)
            {
                uint secondType = TableFields.U(good, 9);
                if (secondType == 0 || request.PriceType != secondType)
                    return Reply(MANKAOBLPBJ.Types.Code.PriceAgain);
                priceType = secondType;
                price = TableFields.Double(good, 10);
                if (price <= 0)
                    return Reply(MANKAOBLPBJ.Types.Code.PriceAgain);
            }

            bool paidWithResource = priceType != 0
                && tableService.GetTable<ItemData>().Any(i => i.Id == priceType && i.Type == ResourceService.ResourceItemType);
            // event shops price their goods in an ordinary item (the event currency, e.g. 179201) that the player holds in the bag
            bool paidWithItem = !paidWithResource && priceType != 0
                && tableService.GetTable<ItemData>().Any(i => i.Id == priceType);
            if (!paidWithResource && !paidWithItem)
            {
                Log.Warning("Store: goods {GoodsId} is paid with real money or an untracked currency (price type {PriceType}); not supported.",
                    good.Id, priceType);
                return Reply(MANKAOBLPBJ.Types.Code.CostError);
            }

            string[] rewardParts = (good.Reward ?? string.Empty)
                .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            IReadOnlyList<(uint ItemId, int Count)> rewards = rewardService.ParseRewards(good.Reward);
            bool rewardsAreValid = rewardParts.Length > 0
                && rewards.Count == rewardParts.Length
                && rewards.All(reward => reward.ItemId > 0 && reward.Count > 0
                    && (tableService.GetTable<GunData>().Any(gun => gun.Id == reward.ItemId)
                        || tableService.GetTable<GunWeaponData>().Any(weapon => weapon.Id == reward.ItemId)
                        || tableService.GetTable<WeaponSkinData>().Any(skin => skin.Id == reward.ItemId)
                        || tableService.GetTable<ClothesData>().Any(clothes => clothes.Id == reward.ItemId)
                        || tableService.GetTable<ItemData>().Any(item => item.Id == reward.ItemId)));
            if (!rewardsAreValid)
            {
                Log.Warning("Store: goods {GoodsId} has an empty, malformed, or unsupported reward '{Reward}'.", good.Id, good.Reward);
                return Reply(MANKAOBLPBJ.Types.Code.Locked);
            }

            // the client sends the unit price it shows (field 7): a discounted goods costs that, never more than the catalog price
            long unitPrice = (long)Math.Ceiling(price);
            if (request.CBGAEKOCDOL > 0 && request.CBGAEKOCDOL < unitPrice)
                unitPrice = request.CBGAEKOCDOL;
            long totalPrice = unitPrice * quantity;
            if (totalPrice > int.MaxValue)
                return Reply(MANKAOBLPBJ.Types.Code.CostError);
            Dictionary<uint, int> cost = ResourceService.PurchaseCost(resourceService, uid, priceType, (int)totalPrice);
            IMessage spent;
            if (paidWithItem)
            {
                if (!itemService.TrySpend(uid, cost, out SC_Items itemsSpent))
                    return Reply(MANKAOBLPBJ.Types.Code.CostError);
                spent = itemsSpent;
            }
            else
            {
                if (!resourceService.TrySpend(uid, cost, out SC_ResourceUpdate resourcesSpent))
                    return Reply(MANKAOBLPBJ.Types.Code.CostError);
                spent = resourcesSpent;
            }

            List<IMessage> granted = [];
            int delivered = 0;
            int ambience = 0;
            foreach (var reward in rewards)
            {
                int amount = (int)Math.Min(int.MaxValue, (long)reward.Count * quantity);
                var result = rewardService.GrantPurchase(uid, reward.ItemId, amount, granted);
                if (!result.Granted) continue;
                delivered++;
                ambience = checked(ambience + (int)result.LobbyExperience);
            }
            if (delivered != rewards.Count)
            {
                // nothing could be delivered: give the money back instead of charging for nothing
                if (paidWithItem)
                    rewardService.Grant(uid, priceType, cost[priceType], []);
                else
                    resourceService.Add(uid, cost);
                Log.Warning("Store: goods {GoodsId} could not be delivered; refunded.", good.Id);
                return Reply(MANKAOBLPBJ.Types.Code.Locked);
            }

            purchases[good.Id] = bought + quantity;
            // the client counts purchases from SC_StoreHistoryUp (LODBPMDNMIG.LIEKIMODFLE): without it a limited goods never showed sold out
            messages.Add(new SC_StoreHistoryUp { Id = good.Id, History = new StoreHistory { Count = bought + quantity, Total = LimitOf(good) } });
            if (ambience > 0) obtained.Add((ILobbyProgressService.ExpItem, ambience));
            obtained.AddRange(rewards.Select(reward => (reward.ItemId, (int)Math.Min(int.MaxValue, (long)reward.Count * quantity))));
            SavePurchases(uid, purchases, good);

            // Daily quest 8 requires the gem refill. Other items and free recovery also add stamina.
            if (good.Id == 3006 && priceType == 1 && totalPrice > 0 && rewards.Any(r => r.ItemId == 101))
                questProgress.AddCondition(uid, conditionClass: 407, link: "2", amount: quantity);

            messages.AddRange(granted);
            messages.Add(spent);
            Log.Information("Store: account {Uid} bought goods {GoodsId} for {Cost} ({Bought}/{Limit}).",
                uid, good.Id, string.Join("+", cost.Select(p => $"{p.Key}x{p.Value}")), bought + quantity, LimitOf(good) == 0 ? "unlimited" : LimitOf(good));
            // field 3 must be 0 on success: the client only shows the reward window and runs the buy callback when it is 0 (LODBPMDNMIG.FCMKPNCGMEK, A-200)
            return new() { Code = MANKAOBLPBJ.Types.Code.Normal, GoodsId = request.GoodsId, PriceType = 0 };
        }

        /// <summary>
        /// How many times a goods can be bought. Client 4.0.5142 reads it from column 16 of StoreGoodData (LGPMJLOHBIM.HJIMJPHENDN, tag 128);
        /// column 11 (the generated "limit") no longer holds it, so every limited goods looked unlimited and never sold out (A-202).
        /// </summary>
        public static uint LimitOf(StoreGoodData good) => TableFields.U(good, 16);

        private const string PurchasePeriodsKey = "store.purchases.period";

        /// <summary>
        /// The bought counters that still count: a goods with a refresh period (StoreGoodData column 44, LGPMJLOHBIM.FEGEDGCLDNI: 1 daily, 2 weekly,
        /// 3 monthly, the client shows "x/limit" with the matching label) starts again at 0 once its period is over (A-203).
        /// </summary>
        private Dictionary<uint, uint> Purchases(uint uid) => LoadPurchases(accountState, tableService, uid);

        private void SavePurchases(uint uid, Dictionary<uint, uint> purchases, StoreGoodData bought) => StorePurchases(accountState, uid, purchases, bought);

        /// <summary>The bought counters of an account (see <see cref="Purchases"/>); shared with the real-money orders of the SDK server.</summary>
        public static Dictionary<uint, uint> LoadPurchases(IAccountStateService accountState, ITableService tableService, uint uid)
        {
            Dictionary<uint, uint> purchases = accountState.Get<Dictionary<uint, uint>>(uid, PurchasesKey) ?? [];
            Dictionary<uint, string> periods = accountState.Get<Dictionary<uint, string>>(uid, PurchasePeriodsKey) ?? [];
            Dictionary<uint, StoreGoodData> goods = tableService.GetTable<StoreGoodData>().ToDictionary(good => good.Id);
            bool changed = false;
            foreach (uint goodId in purchases.Keys.ToList())
            {
                if (!goods.TryGetValue(goodId, out StoreGoodData? good) || PeriodKey(good) is not { } current)
                    continue;
                if (periods.GetValueOrDefault(goodId) != current)
                {
                    purchases.Remove(goodId);
                    periods.Remove(goodId);
                    changed = true;
                }
            }
            if (changed)
            {
                accountState.Set(uid, PurchasesKey, purchases);
                accountState.Set(uid, PurchasePeriodsKey, periods);
            }
            return purchases;
        }

        public static void StorePurchases(IAccountStateService accountState, uint uid, Dictionary<uint, uint> purchases, StoreGoodData bought)
        {
            accountState.Set(uid, PurchasesKey, purchases);
            if (PeriodKey(bought) is { } period)
            {
                Dictionary<uint, string> periods = accountState.Get<Dictionary<uint, string>>(uid, PurchasePeriodsKey) ?? [];
                periods[bought.Id] = period;
                accountState.Set(uid, PurchasePeriodsKey, periods);
            }
        }

        private static uint RefreshTypeOf(StoreGoodData good) => TableFields.U(good, 44);

        /// <summary>The current period of a refreshing goods (game day, ISO week or month, all from the 05:00 China reset), or null when it never refreshes.</summary>
        private static string? PeriodKey(StoreGoodData good)
        {
            DateTimeOffset now = GameDay.Now();
            return RefreshTypeOf(good) switch
            {
                1 => now.ToString("yyyy-MM-dd"),
                2 => $"{System.Globalization.ISOWeek.GetYear(now.DateTime)}-W{System.Globalization.ISOWeek.GetWeekOfYear(now.DateTime)}",
                3 => now.ToString("yyyy-MM"),
                _ => null,
            };
        }

        /// <summary>Unix time of the next refresh of a goods (for the client's countdown, StoreRefresh.goods), or 0 when it never refreshes.</summary>
        private static long NextRefresh(StoreGoodData good)
        {
            DateTimeOffset now = GameDay.Now();
            DateTimeOffset dayStart = new(now.Year, now.Month, now.Day, 0, 0, 0, GameDay.ResetShift);
            DateTimeOffset next = RefreshTypeOf(good) switch
            {
                1 => dayStart.AddDays(1),
                2 => dayStart.AddDays(((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7 is 0 ? 7 : ((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7),
                3 => new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, GameDay.ResetShift).AddMonths(1),
                _ => DateTimeOffset.MinValue,
            };
            return next == DateTimeOffset.MinValue ? 0 : next.ToUnixTimeSeconds();
        }

        // Guest recipes are timed individually, even when the lobby shop stays open.
        // The universal recipe has no sale window and follows the normal monthly limit.
        private const uint LobbyShop = 1008;
        private const uint GuestRecipe = 165;

        private bool RecipeOnSale(StoreGoodData good, long now, HashSet<uint>? recipeItems = null)
        {
            if (good.Tag != LobbyShop)
                return true;
            ulong start = TableFields.U64(good, 18);
            ulong end = TableFields.U64(good, 19);
            if ((start == 0 || start <= (ulong)now) && (end == 0 || end >= (ulong)now))
                return true;

            uint item = TableFields.U(good, 40);
            return !(recipeItems?.Contains(item) ?? tableService.GetTable<ItemData>().Any(i => i.Id == item && i.Type == GuestRecipe));
        }

        private static bool IsActive(StoreTagData tag, long gameNow)
        {
            ulong startsAt = TableFields.U64(tag, 12);
            ulong endsAt = TableFields.U64(tag, 13);
            return (startsAt == 0 || startsAt <= (ulong)gameNow)
                && (endsAt == 0 || endsAt >= (ulong)gameNow);
        }
    }
}
