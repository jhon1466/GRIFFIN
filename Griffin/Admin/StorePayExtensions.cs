using System.Net;
using System.Text;
using System.Text.Json;
using Griffin.Common.Manager;
using Griffin.Common.Networking;
using Griffin.GameServer.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Griffin.Admin;

/// <summary>
/// The SDK payment endpoints of the client's real-money purchases (see <see cref="StorePayService"/>). Response shapes from the client disassembly
/// (docs/community/field-catalog/03_real-payment.md): create returns <c>data.limit</c> (a number: an object means "rate limited"), <c>data.param</c>
/// (the QR text) and <c>data.order_id</c>; confirm returns <c>data = 1</c> once paid, which makes the client show "purchase successful".
/// The order is NOT paid when it is created: the QR text points at the local checkout page of this server (<c>/order/qr?order=...</c>) and the
/// order stays unpaid (confirm answers <c>data = 0</c>, the client keeps polling) until the player confirms it there or in the order list
/// (<c>/pay/orders</c>). Only then the goods are delivered and the client shows the purchase as successful.
/// </summary>
public static class StorePayExtensions
{
    public static WebApplication MapStorePay(this WebApplication app)
    {
        // every payment channel the client offers (weixin / alipay / qr / ...) posts to <channel>/create_order or <channel>/create_order_qr
        app.MapPost("/{channel}/create_order", CreateOrder);
        app.MapPost("/{channel}/create_order_qr", CreateOrder);
        app.MapPost("/order/qr_confirm", Confirm);
        app.MapGet("/order/qr", OrderPage);
        app.MapPost("/order/qr/pay", PayOrder);
        app.MapGet("/pay/orders", OrdersPage);
        app.MapPost("/pay/orders/pay", PayOrder);
        return app;
    }

    private static uint? Buyer(HttpRequest request)
    {
        string token = request.Headers.Authorization.FirstOrDefault() ?? string.Empty;
        return string.IsNullOrWhiteSpace(token) ? null : PlayerSessionManager.Instance.GetSession(token)?.Uid;
    }

    private static async Task<JsonElement?> Body(HttpRequest request)
    {
        try
        {
            using StreamReader reader = new(request.Body);
            string text = await reader.ReadToEndAsync();
            return string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text).RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement? body, string name) =>
        body is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out JsonElement v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString()
            : null;

    private static string Html(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

    private static IResult Page(string body, int status = 200) =>
        Results.Content(
            "<!DOCTYPE html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
            "<title>GRIFFIN 支付</title><style>" +
            "body{margin:0;padding:24px;font-family:system-ui,'Microsoft YaHei',sans-serif;background:#f3f4f6;color:#111827}" +
            ".card{max-width:420px;margin:24px auto;padding:24px;background:#fff;border-radius:12px;box-shadow:0 2px 12px rgba(0,0,0,.08)}" +
            "h1{font-size:20px;margin:0 0 12px}.price{font-size:32px;font-weight:700;margin:8px 0 16px;color:#dc2626}" +
            "p{margin:6px 0;color:#4b5563;font-size:14px}.status{font-weight:600}" +
            "button{width:100%;padding:12px;font-size:16px;border:0;border-radius:8px;background:#2563eb;color:#fff;cursor:pointer}" +
            "button:hover{background:#1d4ed8}table{width:100%;border-collapse:collapse;margin-top:12px}" +
            "td,th{padding:8px;border-bottom:1px solid #e5e7eb;font-size:13px;text-align:left}" +
            "td form button{width:auto;padding:6px 10px;font-size:13px}" +
            "</style></head><body><div class=\"card\">" + body + "</div></body></html>",
            "text/html; charset=utf-8",
            Encoding.UTF8,
            status);

    private static string PayForm(StorePayOrder order, string action) =>
        $"<form method=\"post\" action=\"{action}\"><input type=\"hidden\" name=\"order\" value=\"{Html(order.OrderId)}\"><button type=\"submit\">确认支付 ¥{order.Price}</button></form>";

    private static async Task<IResult> CreateOrder(HttpRequest request, IStorePayService pay, ConnectionManager connections, ILoggerFactory loggerFactory)
    {
        uint? uid = Buyer(request);
        string? productId = Text(await Body(request), "product_id");
        loggerFactory.CreateLogger("StorePay").LogInformation("StorePay: create order request {Path} uid={Uid} product={ProductId}", request.Path.Value, uid, productId);
        if (uid is null || string.IsNullOrWhiteSpace(productId))
            return Results.Json(new { code = 10004, msg = "invalid order" });

        StorePayOrder? order = pay.CreateOrder(uid.Value, productId);
        if (order is null)
            return Results.Json(new { code = 1, msg = "goods not available" });

        // a local server has no payment provider: the order counts as paid and the goods are delivered as soon as the client opens it
        StorePayDelivery? delivery = pay.Confirm(uid.Value, order.OrderId);
        if (delivery is not null && delivery.Messages.Count > 0)
            foreach (Connection live in connections.Connections.Where(c => c.Account?.Uid == uid))
            {
                try { live.SendAutoEncrypted(delivery.Messages.ToArray()); }
                catch (Exception ex) { loggerFactory.CreateLogger("StorePay").LogWarning(ex, "Could not push order {OrderId} to account {Uid}.", delivery.Order.OrderId, uid); }
            }

        return Results.Json(new
        {
            code = 0,
            msg = "ok",
            data = new { limit = 0, param = $"https://gf2-zonepay.sunborngame.com/mock/qr?order={order.OrderId}", order_id = order.OrderId },
        });
    }

    /// <summary>The checkout page the QR text of an order points at: the player opens it and confirms the payment.</summary>
    private static IResult OrderPage(HttpRequest request, IStorePayService pay)
    {
        string orderId = request.Query["order"].FirstOrDefault() ?? string.Empty;
        StorePayOrder? order = pay.Find(orderId);
        if (order is null)
            return Page("<h1>订单不存在或已过期</h1><p>请回到游戏重新下单。</p>", 404);

        string state = order.Paid ? "已支付，正在发货，请返回游戏。" : "等待支付";
        string button = order.Paid ? string.Empty : PayForm(order, "/order/qr/pay");
        return Page(
            $"<h1>{Html(string.IsNullOrWhiteSpace(order.ProductName) ? "商品 " + order.GoodsId : order.ProductName)}</h1>" +
            $"<p class=\"price\">¥{order.Price}</p>" +
            $"<p>订单号：{Html(order.OrderId)}</p>" +
            $"<p class=\"status\">{Html(state)}</p>" +
            button);
    }

    /// <summary>Marks the order paid from the checkout page / the order list; the client's next confirm poll delivers the goods.</summary>
    private static async Task<IResult> PayOrder(HttpRequest request, IStorePayService pay)
    {
        string orderId = request.Query["order"].FirstOrDefault() ?? string.Empty;
        if (string.IsNullOrEmpty(orderId) && request.HasFormContentType)
        {
            IFormCollection form = await request.ReadFormAsync();
            orderId = form["order"].FirstOrDefault() ?? string.Empty;
        }

        if (!pay.MarkPaid(orderId))
            return Page("<h1>订单不存在或已过期</h1><p>请回到游戏重新下单。</p>", 404);

        return Page("<h1>支付成功</h1><p>请返回游戏，购买结果会自动刷新。</p><p><a href=\"/pay/orders\">返回订单列表</a></p>");
    }

    /// <summary>The pending orders of the server (open in a browser on the PC, next to the game, when the QR cannot be scanned).</summary>
    private static IResult OrdersPage(IStorePayService pay)
    {
        IReadOnlyList<StorePayOrder> pending = pay.PendingOrders();
        if (pending.Count == 0)
            return Page("<h1>待支付订单</h1><p>当前没有待支付的订单。</p>");

        var html = new StringBuilder("<h1>待支付订单</h1><table><tr><th>商品</th><th>金额</th><th>账号</th><th>下单时间</th><th></th></tr>");
        foreach (StorePayOrder order in pending)
        {
            html.Append("<tr>")
                .Append($"<td>{Html(string.IsNullOrWhiteSpace(order.ProductName) ? "商品 " + order.GoodsId : order.ProductName)}</td>")
                .Append($"<td>¥{order.Price}</td>")
                .Append($"<td>{order.Uid}</td>")
                .Append($"<td>{order.CreatedAt.ToLocalTime():HH:mm:ss}</td>")
                .Append($"<td>{PayForm(order, "/pay/orders/pay")}</td>")
                .Append("</tr>");
        }

        html.Append("</table><p>确认支付后，游戏内的轮询（每秒一次）会立刻显示购买成功并发货。</p>");
        return Page(html.ToString());
    }

    private static async Task<IResult> Confirm(HttpRequest request, IStorePayService pay, ConnectionManager connections, ILoggerFactory loggerFactory)
    {
        uint? uid = Buyer(request);
        if (uid is null)
            return Results.Json(new { code = 10004, msg = "invalid session", data = 0 });

        JsonElement? body = await Body(request);
        string? orderId = Text(body, "order_id") ?? request.Query["order_id"].FirstOrDefault();
        StorePayDelivery? delivery = pay.Confirm(uid.Value, orderId);
        if (delivery is null)
            return Results.Json(new { code = 0, msg = "ok", data = 0 });

        if (delivery.Messages.Count > 0)
            foreach (Connection live in connections.Connections.Where(c => c.Account?.Uid == uid))
            {
                try { live.SendAutoEncrypted(delivery.Messages.ToArray()); }
                catch (Exception ex) { loggerFactory.CreateLogger("StorePay").LogWarning(ex, "Could not push order {OrderId} to account {Uid}.", delivery.Order.OrderId, uid); }
            }

        return Results.Json(new { code = 0, msg = "ok", data = 1 });
    }
}
