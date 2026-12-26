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
/// The QR channels post to <c>create_order_qr</c> and the app channels of the phone (WeChat, Alipay) to <c>create_order</c>; the app channels may
/// never ask <c>/order/qr_confirm</c>, so the goods are delivered when the order is created and a later confirm only answers "paid" (PR #15).
/// </summary>
public static class StorePayExtensions
{
    public static WebApplication MapStorePay(this WebApplication app)
    {
        app.MapPost("/{channel}/create_order", CreateOrder);
        app.MapPost("/{channel}/create_order_qr", CreateOrder);
        app.MapPost("/order/qr_confirm", Confirm);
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

    private static async Task<IResult> CreateOrder(HttpRequest request, IStorePayService pay, ConnectionManager connections, ILoggerFactory loggerFactory)
    {
        uint? uid = Buyer(request);
        string? productId = Text(await Body(request), "product_id");
        if (uid is null || string.IsNullOrWhiteSpace(productId))
            return Results.Json(new { code = 10004, msg = "invalid order" });

        StorePayOrder? order = pay.CreateOrder(uid.Value, productId);
        if (order is null)
            return Results.Json(new { code = 1, msg = "goods not available" });

        if (pay.Confirm(uid.Value, order.OrderId) is { } delivery)
            Push(delivery, uid.Value, connections, loggerFactory);

        string host = request.Host.HasValue ? request.Host.Value : "localhost";
        return Results.Json(new
        {
            code = 0,
            msg = "ok",
            data = new { limit = 0, param = $"http://{host}/order/qr?order={order.OrderId}", order_id = order.OrderId },
        });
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

        Push(delivery, uid.Value, connections, loggerFactory);
        return Results.Json(new { code = 0, msg = "ok", data = 1 });
    }

    private static void Push(StorePayDelivery delivery, uint uid, ConnectionManager connections, ILoggerFactory loggerFactory)
    {
        if (delivery.Messages.Count == 0)
            return;
        foreach (Connection live in connections.Connections.Where(c => c.Account?.Uid == uid))
        {
            try { live.SendAutoEncrypted(delivery.Messages.ToArray()); }
            catch (Exception ex) { loggerFactory.CreateLogger("StorePay").LogWarning(ex, "Could not push order {OrderId} to account {Uid}.", delivery.Order.OrderId, uid); }
        }
    }
}
