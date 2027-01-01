using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Griffin.Common.Utils;
using Griffin.SDKServer.Models;
using Serilog;

namespace Griffin.SDKServer.Controllers
{
    [ApiController]
    [Route("/zone")]
    public class ZoneController : ControllerBase
    {
        [HttpGet("gatelist")]
        public IResult GetGatelist()
        {
            GatelistDto gatelist = new()
            {
                Code = 0,
                Msg = "OK",
                Data = [$"{ReachableGameHost()}:{StaticConfig.GameServerPort}"],
            };

            return Results.Json(gatelist);
        }

        // The SDK can be reached directly over either Wi-Fi or Tailscale. The game
        // opens a separate TCP connection, so announce the same local interface for
        // those two paths. Never construct the game endpoint from a Host header.
        private string ReachableGameHost()
        {
            string configured = StaticConfig.GameServerHost;
            if (!IPAddress.TryParse(configured, out IPAddress? ip))
                return configured;
            IPAddress? reached = HttpContext.Connection.LocalIpAddress;
            if (reached?.IsIPv4MappedToIPv6 == true)
                reached = reached.MapToIPv4();

            if ((IsPrivate(ip) || IsShared(ip) || IPAddress.IsLoopback(ip)) &&
                PlayerHost(reached) is { } route)
                return route;

            if (reached is not null && ((IsShared(ip) && IsPrivate(reached)) ||
                                        (IsPrivate(ip) && IsShared(reached))))
                return reached.ToString();

            // Keep explicitly configured relays, public hosts and loopback tunnels.
            // Retain the existing fallback for a LAN address that has gone away.
            if (!IsPrivate(ip))
                return configured;
            if (Assigned(ip))
                return configured;
            if (reached == null)
                return configured;
            if (reached.AddressFamily != AddressFamily.InterNetwork)
                return "127.0.0.1";
            Log.Warning("GameServer host {Configured} is not on this PC; advertising {Reached} instead", configured, reached);
            return reached.ToString();
        }

        // GM Tools writes both optional overrides in one state.json rename. Read it
        // only at gate selection time so existing matches never need to disconnect.
        private static string? PlayerHost(IPAddress? reached)
        {
            if (reached is null || (!IsPrivate(reached) && !IsShared(reached)))
                return null;
            string? path = Environment.GetEnvironmentVariable("GRIFFIN_PLAYER_ADDRESS_FILE");
            if (string.IsNullOrWhiteSpace(path))
                return null;

            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var json = JsonDocument.Parse(file);
                bool vpn = IsShared(reached);
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return null;
                // An older GM state has no per-route keys. Match the automatic mode
                // shown by the new panel even before the first manual save.
                if (!root.TryGetProperty(vpn ? "tailscaleHost" : "lanHost", out var value))
                    return reached.ToString();

                // Each field can independently follow the incoming adapter. A stale
                // override after a Wi-Fi change must not send a phone to the old IP.
                if (value.ValueKind == JsonValueKind.String &&
                    IPAddress.TryParse(value.GetString(), out var candidate) &&
                    (vpn ? IsShared(candidate) : IsPrivate(candidate)) &&
                    (candidate.Equals(reached) || Assigned(candidate)))
                    return candidate.ToString();

                return reached.ToString();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                or JsonException or NetworkInformationException)
            {
                Log.Debug("Could not read player addresses ({Reason})", ex.GetType().Name);
                return null;
            }
        }

        private static bool Assigned(IPAddress ip) =>
            NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Any(a => a.Address.Equals(ip));

        // RFC 6598 shared address space used by Tailscale, not all of 100.0.0.0/8.
        private static bool IsShared(IPAddress ip)
        {
            byte[] b = ip.GetAddressBytes();
            return b.Length == 4 && b[0] == 100 && b[1] >= 64 && b[1] <= 127;
        }

        private static bool IsPrivate(IPAddress ip)
        {
            byte[] b = ip.GetAddressBytes();
            return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168));
        }

        private static readonly HttpClient OfficialHttp = new() { Timeout = TimeSpan.FromSeconds(6) };
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> LastOfficial = new(StringComparer.Ordinal);

        /// <summary>
        /// The game asks here which code, binary, resources and tables it must download. The answer is the official one for the
        /// exact platform and version the game sends, taken live, so every official update, pre-download or new build reaches the
        /// game the same way it does on the official server. Only the CDN address (when GRIFFIN_CDN_ORIGIN points elsewhere) and the
        /// shifted table set (when an event is moved) are replaced. Without the official service: its last answer, else the built-in profile.
        /// </summary>
        [HttpGet("client_res_v1")]
        public async Task<IResult> GetClientResV1(
            [FromQuery(Name = "type_id")] string? typeId,
            [FromQuery] string? version,
            [FromQuery(Name = "game_channel_id")] string? gameChannelId,
            [FromQuery] string? t)
        {
            OfficialResourceCatalog.NoteRequested(version);
            bool android = typeId == "1" || (typeId != "3" && StaticConfig.IsAndroidVersion(version));
            string key = $"{typeId}|{version}|{gameChannelId}";
            string? official = null;
            try
            {
                string url = "https://gf2-zoneinfo.sunborngame.com/zone/client_res_v1"
                    + $"?type_id={Uri.EscapeDataString(typeId ?? (android ? "1" : "3"))}"
                    + $"&version={Uri.EscapeDataString(version ?? (android ? StaticConfig.AndroidClientVersion : StaticConfig.ClientVersion))}"
                    + $"&game_channel_id={Uri.EscapeDataString(gameChannelId ?? "5")}";
                string body = await OfficialHttp.GetStringAsync(url, HttpContext.RequestAborted);
                using (System.Text.Json.JsonDocument check = System.Text.Json.JsonDocument.Parse(body))
                    if (check.RootElement.TryGetProperty("code", out var c) && c.ValueKind == System.Text.Json.JsonValueKind.Number && c.GetInt32() == 0
                        && check.RootElement.TryGetProperty("data", out var d) && d.TryGetProperty("ResVersion", out _))
                    {
                        official = body;
                        LastOfficial[key] = body;
                    }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !HttpContext.RequestAborted.IsCancellationRequested)
            {
                Log.Warning("Official client_res_v1 unreachable for {Key} ({Error}); using the last official answer", key, ex.Message);
            }
            official ??= LastOfficial.TryGetValue(key, out string? last) ? last : null;
            if (official is null)
                return Results.Json(CreateClientResV1(android, version));

            System.Text.Json.Nodes.JsonNode root = System.Text.Json.Nodes.JsonNode.Parse(official)!;
            System.Text.Json.Nodes.JsonNode data = root["data"]!;
            string? cdnOrigin = Environment.GetEnvironmentVariable("GRIFFIN_CDN_ORIGIN")?.TrimEnd('/');
            if (cdnOrigin is not null && !cdnOrigin.Contains("sunborngame.com", StringComparison.OrdinalIgnoreCase))
            {
                data["ResUrlCdn"] = $"{cdnOrigin}/game_resources";
                data["ResUrlOss"] = $"{cdnOrigin}/game_resources";
            }
            // the official forced-update thresholds reject the Griffin clients ("当前客户端版本已过时"): keep the server's own
            data["MustUpdateVersionClient"] = StaticConfig.MustUpdateVersionClient;
            data["MustUpdateVersionBin"] = StaticConfig.MustUpdateVersionBin;
            data["MustUpdateVersionStc"] = StaticConfig.MustUpdateVersionStc;
            if (ShiftedTables.Version is { } shifted)
                data["StcVersion"] = shifted;
            return Results.Text(root.ToJsonString(), "application/json");
        }

        private static ClientResV1Dto CreateClientResV1(bool android, string? requestedVersion = null)
        {
            string? cdnOrigin = Environment.GetEnvironmentVariable("GRIFFIN_CDN_ORIGIN")?.TrimEnd('/');
            string resUrl = StaticConfig.ResUrlCdn;
            if (cdnOrigin is not null && !cdnOrigin.Contains("sunborngame.com", StringComparison.OrdinalIgnoreCase))
                resUrl = $"{cdnOrigin}/game_resources";
            string clientVersion = android ? StaticConfig.AndroidClientVersion : StaticConfig.ClientVersion;
            // a client on a newer (or older) official build gets that build's official resources, not the configured build's
            if (!string.IsNullOrWhiteSpace(requestedVersion) && OfficialResourceCatalog.Knows(requestedVersion))
                clientVersion = requestedVersion;
            string configuredResVersion = android ? StaticConfig.AndroidAbResourceVersion : StaticConfig.AbResourceVersion;
            string resVersion = OfficialResourceCatalog.Resolve(clientVersion, configuredResVersion);
            return new ClientResV1Dto
            {
                Code = 0,
                Msg = "OK",
                Data = new ClientResV1Dto.ClientResV1DataDto
                {
                    AuditResVersion = resVersion,
                    ResVersion = resVersion,
                    ResUrlCdn = resUrl,
                    ResUrlOss = resUrl,
                    AppUpdateUrl = "https://gf2.sunborngame.com/",
                    StcVersion = ShiftedTables.Version ?? StaticConfig.StcVersion,
                    ModifyHotfix = false,
                    AppVersionCompatible = [string.Empty],
                    IsAudit = false,
                    BinaryVersion = OfficialResourceCatalog.ResolveBinary(
                        clientVersion, android ? StaticConfig.AndroidBinaryVersion : StaticConfig.BinaryVersion),
                    MustUpdateVersionClient = StaticConfig.MustUpdateVersionClient,
                    MustUpdateVersionBin = StaticConfig.MustUpdateVersionBin,
                    MustUpdateVersionStc = StaticConfig.MustUpdateVersionStc,
                    IsCloseBattle = 1,
                    PreDownloadResVersion = OfficialResourceCatalog.ResolvePreDownloadVersion(
                        clientVersion, android ? 29759 : 29758),
                },
            };
        }
    }
}
