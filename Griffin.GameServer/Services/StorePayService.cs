using System.Collections.Concurrent;
using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.GameServer.Handlers;
using Serilog;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Real-money goods (themes, packs, credits...: StoreGoodData rows reached from StorePayData). The client creates a QR order on the SDK
    /// server (<c>/{channel}/create_order[_qr]</c>, body <c>product_id</c> = StorePayData column 2) and then polls <c>/order/qr_confirm</c>;
    /// a local server has no payment provider, so the order is paid as soon as it is created and the goods is delivered like a shop
    /// purchase (same limit and history as <see cref="StoreHandler"/>). Field layout from docs/community/field-catalog/03_real-payment.md
    /// (PR #3, client disassembly). The buyer is the uid of the signed SDK session, never "whoever is connected".
    /// </summary>
    public interface IStorePayService : IGameService
    {
        /// <summary>Opens an order for <paramref name="productId"/>; null when the product is unknown or sold out.</summary>
        StorePayOrder? CreateOrder(uint uid, string productId);

        /// <summary>Delivers the pending order (or the account's latest one when <paramref name="orderId"/> is empty); null when there is none.</summary>
        StorePayDelivery? Confirm(uint uid, string? orderId);
    }

    public sealed record StorePayOrder(string OrderId, uint Uid, uint GoodsId, string ProductId);

    public sealed record StorePayDelivery(StorePayOrder Order, bool AlreadyDelivered, IReadOnlyList<IMessage> Messages);

    public sealed class StorePayService(ITableService tableService, IAccountStateService accountState, IRewardService rewardService) : IStorePayService
    {
        // pending and delivered orders live in memory: an order is created and confirmed within the same minute of the same client session
        private static readonly ConcurrentDictionary<string, StorePayOrder> Pending = new();
        private static readonly ConcurrentDictionary<string, StorePayOrder> Delivered = new();

        public StorePayOrder? CreateOrder(uint uid, string productId)
        {
            StorePayData? pay = tableService.GetTable<StorePayData>().FirstOrDefault(p => p.NDBHJAMGEDF == productId);
            StoreGoodData? good = pay is null ? null : tableService.GetTable<StoreGoodData>().FirstOrDefault(g => g.Id == pay.MNAIKLPNEIN);
            if (good is null)
            {
                Log.Warning("StorePay: account {Uid} ordered unknown product {ProductId}.", uid, productId);
                return null;
            }

            uint limit = StoreHandler.LimitOf(good);
            if (limit > 0 && StoreHandler.LoadPurchases(accountState, tableService, uid).GetValueOrDefault(good.Id) >= limit)
            {
                Log.Information("StorePay: account {Uid} ordered sold-out goods {GoodsId}.", uid, good.Id);
                return null;
            }

            StorePayOrder order = new(Guid.NewGuid().ToString("N"), uid, good.Id, productId);
            Pending[order.OrderId] = order;
            Log.Information("StorePay: account {Uid} opened order {OrderId} for goods {GoodsId} ({ProductId}).", uid, order.OrderId, good.Id, productId);
            return order;
        }

        public StorePayDelivery? Confirm(uint uid, string? orderId)
        {
            if (!string.IsNullOrEmpty(orderId) && Delivered.TryGetValue(orderId, out StorePayOrder? done) && done.Uid == uid)
                return new StorePayDelivery(done, true, []);
            // a poll without order id: the goods were already given when the order was created, so it only answers "paid"
            if (string.IsNullOrEmpty(orderId) && !Pending.Values.Any(o => o.Uid == uid) && Delivered.Values.FirstOrDefault(o => o.Uid == uid) is { } last)
                return new StorePayDelivery(last, true, []);

            StorePayOrder? order = !string.IsNullOrEmpty(orderId)
                ? Pending.GetValueOrDefault(orderId)
                : Pending.Values.Where(o => o.Uid == uid).LastOrDefault();
            if (order is null || order.Uid != uid || !Pending.TryRemove(order.OrderId, out _))
                return null;

            StoreGoodData good = tableService.GetTable<StoreGoodData>().First(g => g.Id == order.GoodsId);
            List<IMessage> messages = [];
            lock (StoreHandler.AccountLock(uid))
            {
                Dictionary<uint, uint> purchases = StoreHandler.LoadPurchases(accountState, tableService, uid);
                uint bought = purchases.GetValueOrDefault(good.Id);
                uint limit = StoreHandler.LimitOf(good);
                if (limit > 0 && bought >= limit)
                {
                    Log.Warning("StorePay: order {OrderId} of account {Uid} reached the limit of goods {GoodsId}; not delivered.", order.OrderId, uid, good.Id);
                    Delivered[order.OrderId] = order;
                    return new StorePayDelivery(order, true, []);
                }

                List<(uint ItemId, int Count)> obtained = [];
                List<IMessage> granted = [];
                int ambience = 0;
                foreach ((uint itemId, int count) in rewardService.ParseRewards(good.Reward))
                {
                    if (itemId == 0 || count <= 0) continue;
                    var result = rewardService.GrantPurchase(uid, itemId, count, granted);
                    if (!result.Granted) continue;
                    obtained.Add((itemId, count));
                    ambience = checked(ambience + (int)result.LobbyExperience);
                }
                if (ambience > 0) obtained.Insert(0, (ILobbyProgressService.ExpItem, ambience));
                if (obtained.Count == 0)
                    Log.Warning("StorePay: goods {GoodsId} has nothing deliverable ('{Reward}').", good.Id, good.Reward);

                purchases[good.Id] = bought + 1;
                StoreHandler.StorePurchases(accountState, uid, purchases, good);
                messages.AddRange(granted);
                messages.Add(new SC_StoreHistoryUp { Id = good.Id, History = new StoreHistory { Count = bought + 1, Total = limit } });
                PurchaseFeedback.Add(messages, obtained);
                // the client opens the "obtained" window only on a successful SC_StoreBuy (code 0), as after a shop purchase (A-200)
                messages.Add(new SC_StoreBuy { Code = MANKAOBLPBJ.Types.Code.Normal, GoodsId = good.Id, PriceType = 0 });
                Log.Information("StorePay: account {Uid} paid order {OrderId}: goods {GoodsId} delivered [{Items}] ({Bought}/{Limit}).",
                    uid, order.OrderId, good.Id, string.Join(", ", obtained.Select(o => $"{o.ItemId}x{o.Count}")), bought + 1, limit == 0 ? "unlimited" : limit);
            }

            Delivered[order.OrderId] = order;
            return new StorePayDelivery(order, false, messages);
        }
    }
}
