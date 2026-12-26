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
    /// server (<c>/alipay|weixin/create_order_qr</c>, body <c>product_id</c> = StorePayData column 2) and then polls <c>/order/qr_confirm</c>;
    /// a local server has no payment provider, so the order is paid as soon as it is confirmed and the goods is delivered like a shop
    /// purchase (same limit and history as <see cref="StoreHandler"/>). Field layout from docs/community/field-catalog/03_real-payment.md
    /// (PR #3, client disassembly). The buyer is the uid of the signed SDK session, never "whoever is connected".
    /// </summary>
    public interface IStorePayService : IGameService
    {
        /// <summary>Opens an order for <paramref name="productId"/>; null when the product is unknown or sold out.</summary>
        StorePayOrder? CreateOrder(uint uid, string productId);

        /// <summary>The order with that id (pending or delivered), or null.</summary>
        StorePayOrder? Find(string orderId);

        /// <summary>Marks the order as paid (the local checkout page of the SDK); false when it is unknown or already expired.</summary>
        bool MarkPaid(string orderId);

        /// <summary>The orders opened and not paid yet, oldest first.</summary>
        IReadOnlyList<StorePayOrder> PendingOrders();

        /// <summary>Delivers the order once it is paid (or the account's latest one when <paramref name="orderId"/> is empty); null while it is unpaid or missing.</summary>
        StorePayDelivery? Confirm(uint uid, string? orderId);
    }

    public sealed class StorePayOrder
    {
        public required string OrderId { get; init; }
        public required uint Uid { get; init; }
        public required uint GoodsId { get; init; }
        public required string ProductId { get; init; }
        public string ProductName { get; init; } = string.Empty;
        public uint Price { get; init; }
        public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
        /// <summary>Set by the checkout page of the SDK (<see cref="MarkPaid"/>); the goods are only delivered once it is true.</summary>
        public bool Paid { get; set; }
    }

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

            StorePayOrder order = new() { OrderId = Guid.NewGuid().ToString("N"), Uid = uid, GoodsId = good.Id, ProductId = productId, ProductName = pay!.Name, Price = pay.Price, Paid = true };
            Pending[order.OrderId] = order;
            Log.Information("StorePay: account {Uid} opened order {OrderId} for goods {GoodsId} ({ProductId}).", uid, order.OrderId, good.Id, productId);
            return order;
        }

        /// <summary>How long an unpaid order stays open before the checkout page drops it.</summary>
        public static readonly TimeSpan OrderLifetime = TimeSpan.FromMinutes(15);

        private static void Expire()
        {
            DateTimeOffset cut = DateTimeOffset.UtcNow - OrderLifetime;
            foreach (StorePayOrder expired in Pending.Values.Where(o => !o.Paid && o.CreatedAt < cut).ToList())
                Pending.TryRemove(expired.OrderId, out _);
        }

        public StorePayOrder? Find(string orderId)
        {
            Expire();
            return Pending.GetValueOrDefault(orderId) ?? Delivered.GetValueOrDefault(orderId);
        }

        public bool MarkPaid(string orderId)
        {
            Expire();
            if (Delivered.ContainsKey(orderId))
                return true;
            if (!Pending.TryGetValue(orderId, out StorePayOrder? order))
                return false;
            if (!order.Paid)
            {
                order.Paid = true;
                Log.Information("StorePay: order {OrderId} of account {Uid} was paid on the checkout page (goods {GoodsId}).", order.OrderId, order.Uid, order.GoodsId);
            }

            return true;
        }

        public IReadOnlyList<StorePayOrder> PendingOrders()
        {
            Expire();
            return Pending.Values.OrderBy(o => o.CreatedAt).ToList();
        }

        public StorePayDelivery? Confirm(uint uid, string? orderId)
        {
            Expire();
            if (!string.IsNullOrEmpty(orderId) && Delivered.TryGetValue(orderId, out StorePayOrder? done) && done.Uid == uid)
                return new StorePayDelivery(done, true, []);

            StorePayOrder? order = !string.IsNullOrEmpty(orderId)
                ? Pending.GetValueOrDefault(orderId)
                : Pending.Values.Where(o => o.Uid == uid).LastOrDefault();
            if (order is null)
            {
                // already delivered (the goods are given at order time): answer success so the client stops polling
                StorePayOrder? doneOrder = !string.IsNullOrEmpty(orderId)
                    ? Delivered.GetValueOrDefault(orderId)
                    : Delivered.Values.Where(o => o.Uid == uid).OrderByDescending(o => o.CreatedAt).FirstOrDefault();
                return doneOrder is not null && doneOrder.Uid == uid ? new StorePayDelivery(doneOrder, true, []) : null;
            }

            if (order.Uid != uid)
                return null;
            // local server: every order counts as paid as soon as the client opens it (no payment provider), the first poll delivers the goods
            if (!order.Paid)
                order.Paid = true;
            if (!Pending.TryRemove(order.OrderId, out _))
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
                foreach ((uint itemId, int count) in rewardService.ParseRewards(good.Reward))
                    if (itemId > 0 && count > 0 && rewardService.Grant(uid, itemId, count, granted).Granted)
                        obtained.Add((itemId, count));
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
