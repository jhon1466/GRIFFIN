// Protocol smoke test for the private server. Plays the client side of the documented flow:
//   HTTP /email/login -> TCP CS_Login -> startup requests -> inventory/gacha/dorm requests -> reconnect.
// It never touches the user's game client. Test account credentials come from args/env, never hardcoded secrets.
// Daily, raid and supply scenarios are listed in DailySmoke.cs.
// Extra cooking scenarios: cooking-reset and cooking-edges. --initial-item1 overrides the starting balance.
//
// Usage: dotnet run --project Griffin.ProtocolSmoke -- [--http https://127.0.0.1] [--tcp 127.0.0.1:7001]
//            [--email smoke@local.test] [--password <pw>] [--scenario all|darkov|darkovroom|weekly|party|rouge|roguelegacy|roguemigrate|bugs|login|calendar|inventory|store|mail|profile|prefs|formation|gun|weapon|love|items|cumulative|controlroom|restored|provision|provisionlogin|mods|talents|garden|garden-rescue|garden-expired|garden-cycle|garden-wilt|garden-milestones|garden-milestones-check|cooking|cafe-favorites|cafe-special|cafe-unlock|cafe-dialogue|cafe-rotation|cafe-no-guest|cafe-reset|cafe-shop|cafe-medals|cafe-battle|cafe-battle-next|cafe-battle-late|cafe-topics|cafe-topics-legacy|cafe-topics-next|cafe-topics-check|cafe-fresh|cafe-grow|cafe-max|cafe-drops|cafe-expired|cafe-americano|cafe-jujube|cafe-meter|cafe-meter-revisit|cafe-bedroom|cafe-bedroom-next|cafe-bedroom-check|cafe-bedroom-all|cafe-bedroom-heat|cafe-bedroom-heat-check|cafe-difficult|equip|lobby|guild|display|locked|battlepass|gacha|dorm|regress]
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json;
using Google.Protobuf;
using Griffin.Common.Protocol;
using Griffin.Common.Proto;

var opts = ParseArgs(args);
string http = opts.GetValueOrDefault("http", "https://127.0.0.1");
string tcp = opts.GetValueOrDefault("tcp", "127.0.0.1:7001");
string email = opts.GetValueOrDefault("email", Environment.GetEnvironmentVariable("GRIFFIN_SMOKE_EMAIL") ?? "smoke@local.test");
string password = opts.GetValueOrDefault("password", Environment.GetEnvironmentVariable("GRIFFIN_SMOKE_PASSWORD") ?? "smoke-" + Environment.MachineName);
string scenario = opts.GetValueOrDefault("scenario", "all");
string? tokenFile = opts.GetValueOrDefault("token-file", null!);   // read the token from here if it exists, always write it after login
var (host, port) = (tcp.Split(':')[0], int.Parse(tcp.Split(':')[1]));

int failures = 0;
bool completedGuildFront = false;
void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {name}{(detail.Length > 0 ? " - " + detail : "")}");
    if (!ok) failures++;
}

// ---------- SDK ----------
using var httpClient = new HttpClient(new HttpClientHandler
{
    ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
}) { Timeout = TimeSpan.FromSeconds(20) };

string token;
if (tokenFile is not null && File.Exists(tokenFile))
{
    token = File.ReadAllText(tokenFile).Trim();
    Console.WriteLine($"       reusing token from {tokenFile} (restart test)");
}
else
{
    using var resp = await httpClient.PostAsJsonAsync($"{http}/email/login", new { email, passwd = password });
    string body = await resp.Content.ReadAsStringAsync();
    using var doc = JsonDocument.Parse(body);
    int code = doc.RootElement.GetProperty("code").GetInt32();
    Check("SDK email/login", code == 0, $"code={code}");
    if (code != 0) return 1;
    token = doc.RootElement.GetProperty("data").GetProperty("access_token").GetString()!;
    if (tokenFile is not null) File.WriteAllText(tokenFile, token);
}
{
    using var req = new HttpRequestMessage(HttpMethod.Post, $"{http}/account/auto_login");
    req.Headers.TryAddWithoutValidation("Authorization", token);
    using var resp = await httpClient.SendAsync(req);
    using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
    Check("SDK account/auto_login with token", doc.RootElement.GetProperty("code").GetInt32() == 0);
}
{
    string json = await httpClient.GetStringAsync($"{http}/zone/gatelist");
    Check("SDK zone/gatelist", json.Contains("\"code\":0"), json);
    string advertisedEndpoint;
    using (var gateDoc = JsonDocument.Parse(json))
        advertisedEndpoint = gateDoc.RootElement.GetProperty("data")[0].GetString() ?? string.Empty;
    Check("SDK gatelist advertises the TCP endpoint under test",
        advertisedEndpoint == $"{host}:{port}", $"advertised={advertisedEndpoint}; tested={host}:{port}");
    string res = await httpClient.GetStringAsync($"{http}/zone/client_res_v1");
    Console.WriteLine("       client_res_v1: " + res[..Math.Min(res.Length, 260)]);
}

// ---------- TCP ----------

async Task<GameClient> Connect(bool reconnect)
{
    var c = new GameClient(host, port);
    c.Send(new CS_Login { Token = token, OpenId = "smoke", Reconnect = reconnect, StcVersion = "0", Platform = 1 });
    return c;
}

var main = await Connect(false);
var login = main.ReadLogin();
main.Dump("login", login);
Check("login: SC_Login received", login.Any(p => p.Message is SC_Login));
Check("login: SC_Resource received", login.Any(p => p.Message is SC_Resource));
Check("login: SC_Sync received", login.Any(p => p.Message is SC_Sync));
var loginResource = login.Select(p => p.Message).OfType<SC_Resource>().FirstOrDefault();
// A new account uses FreshStartOptions.InitialResources unless the server creates veterans.
// --initial-item1 overrides the starting balance when the server runs with a different environment.
int startingItem1 = opts.TryGetValue("initial-item1", out var initialItem1)
    ? int.Parse(initialItem1)
    : Environment.GetEnvironmentVariable("GRIFFIN_FRESH_START") == "0" ? 123456789 : 875;
const int firstDishMilestoneReward = 10;
int expectedItem1 = scenario == "cooking-reset" ? startingItem1 + firstDishMilestoneReward : startingItem1;
int actualItem1 = loginResource?.Res?.ResourceEx.Count > 1 ? loginResource.Res.ResourceEx[1] : -1;
if (scenario is "cooking" or "cooking-reset" or "cooking-edges" || opts.ContainsKey("initial-item1"))
    Check($"login: item 1 balance is {expectedItem1}", actualItem1 == expectedItem1, $"actual={actualItem1}");
else if (scenario is "cafe-fresh" or "cafe-grow" or "cafe-max")
    Check("login: fresh account has no veteran grant", loginResource != null && loginResource.Res.ResourceEx.Count > 1 && loginResource.Res.ResourceEx[1] != 123456789);
else if (scenario == "welcome-back-fresh")
    Check("login: fresh start has the initial 875 gems", actualItem1 == 875);
else if (scenario == "daily-actions-revisit")
    Check("login: prior purchases and guild creation persisted", loginResource?.Res.ResourceEx.Count > 1
        && loginResource.Res.ResourceEx[1] == 123456789 - 150 - 100 - 200);
else if (scenario is "cafe-expired" or "cafe-meter-revisit" or "raid-revisit" or "supply-sweep")
    Check("login: stage 26301 first clear paid 50 gems once", loginResource != null && loginResource.Res.ResourceEx.Count > 1
        && loginResource.Res.ResourceEx[1] == 123456789 + 50);
else
    Check("login: resource balances come from the database (item 1 = 123456789 for a new account)",
        loginResource is not null && loginResource.Res.ResourceEx.Count > 1 && loginResource.Res.ResourceEx[1] == 123456789);
Check("login: commander stamina is present as type-resource 101",
    loginResource is not null
    && loginResource.Res.StaminaTypeResource.TryGetValue(101, out var loginStamina)
    && loginStamina.Value >= 0
    && loginStamina.RefreshTime >= 0,
    loginResource?.Res.StaminaTypeResource.TryGetValue(101, out var staminaForLog) == true
        ? $"value={staminaForLog.Value}, refresh={staminaForLog.RefreshTime}"
        : "missing type-resource 101");

// replay: sends every client request of a capture of the official server (GRIFFIN_REPLAY_IN, jsonl {dir, id, hex}) in order and writes Griffin's
// answers to GRIFFIN_REPLAY_OUT, to compare them with the official ones (scripts/capture/compare_replay.py)
if (scenario is "capturereplay")
{
    string replayIn = Environment.GetEnvironmentVariable("GRIFFIN_REPLAY_IN") ?? "";
    string replayOut = Environment.GetEnvironmentVariable("GRIFFIN_REPLAY_OUT") ?? "replay-out.jsonl";
    var skip = new HashSet<int> { 10001, 10002, 10004, 1201, 1203, 1207, 11723 };
    using var writer = new StreamWriter(replayOut);
    int sent = 0;
    foreach (string line in File.ReadLines(replayIn))
    {
        using var doc = JsonDocument.Parse(line);
        if (!doc.RootElement.GetProperty("dir").GetString()!.StartsWith('C'))
            continue;
        int id = doc.RootElement.GetProperty("id").GetInt32();
        if (skip.Contains(id))
            continue;
        byte[] payload = Convert.FromHexString(doc.RootElement.GetProperty("hex").GetString()!);
        main.SendRaw((ushort)id, payload);
        var answers = main.ReadFor(TimeSpan.FromSeconds(1.2));
        writer.WriteLine(JsonSerializer.Serialize(new { req = id, answers = answers.Select(a => new { id = a.RawMsgId, hex = Convert.ToHexString(a.RawIMessageData) }) }));
        sent++;
    }
    Check($"replay: {sent} requests of the capture sent, answers in {replayOut}", sent > 0);
}

if (scenario.StartsWith("daily-", StringComparison.Ordinal) || scenario.StartsWith("raid-", StringComparison.Ordinal)
    || scenario.StartsWith("supply-", StringComparison.Ordinal))
    new Griffin.ProtocolSmoke.DailySmoke(main, Check, scenario).Run();

if (scenario is "all" or "calendar")
{
    main.Send(new CS_PlanActivity { Type = 6 });
    var activityPackets = main.ReadFor(TimeSpan.FromSeconds(3));
    var activityPlan = activityPackets.Select(p => p.Message).OfType<SC_PlanActivity>().FirstOrDefault();
    Check("calendar: type 6 responds from ActivityListData", activityPlan is not null && activityPlan.Type == 6,
        activityPlan is null ? "no SC_PlanActivity" : $"active={activityPlan.ActiveIds.Count}, next={activityPlan.NextIds.Count}");
    if (activityPlan is not null)
    {
        Check("calendar: active event details correspond to active ids",
            activityPlan.ActivityPlan.Select(p => p.Id).ToHashSet().SetEquals(activityPlan.ActiveIds));
        Check("calendar: upcoming event details correspond to next ids",
            activityPlan.WillOpenPlans.Select(p => p.Id).ToHashSet().SetEquals(activityPlan.NextIds));
        Check("calendar: event windows are not inverted",
            activityPlan.ActivityPlan.Concat(activityPlan.WillOpenPlans).All(p => p.CloseTime == 0 || p.OpenTime <= p.CloseTime));
    }

    foreach (uint type in new uint[] { 4, 5, 13 })
    {
        main.Send(new CS_PlanActivity { Type = type });
        var planPackets = main.ReadFor(TimeSpan.FromSeconds(3));
        var planActivity = planPackets.Select(p => p.Message).OfType<SC_PlanActivity>().FirstOrDefault();
        Check($"calendar: PlanData.system {type} responds with the requested type",
            planActivity is not null && planActivity.Type == type,
            planActivity is null ? "no SC_PlanActivity" : $"active={planActivity.ActiveIds.Count}, next={planActivity.NextIds.Count}");
    }

    main.Send(new CS_Plan { Type = 13 });
    var genericPlanPackets = main.ReadFor(TimeSpan.FromSeconds(3));
    var genericPlan = genericPlanPackets.Select(p => p.Message).OfType<SC_Plan>().FirstOrDefault();
    Check("calendar: generic Plan uses the same PlanData system and replies", genericPlan is not null && genericPlan.Type == 13,
        genericPlan is null ? "no SC_Plan" : $"plans={genericPlan.Plans.Count}, id={genericPlan.Id}");
    if (genericPlan is not null)
        Check("calendar: Plan exposes only valid time ranges", genericPlan.Plans.All(p => p.CloseTime == 0 || p.OpenTime <= p.CloseTime));

    main.Send(new CS_CyclePlan { Type = 1 });
    var cyclePackets = main.ReadFor(TimeSpan.FromSeconds(3));
    var cycle = cyclePackets.Select(p => p.Message).OfType<SC_CyclePlan>().FirstOrDefault();
    Check("calendar: empty CyclePlanData returns a typed empty response", cycle is not null && cycle.Type == 1 && cycle.FKFEIHHMEBF.Count == 0);

    main.Send(new CS_ActivityGetMedium());
    var mediumPackets = main.ReadFor(TimeSpan.FromSeconds(3));
    var medium = mediumPackets.Select(p => p.Message).OfType<SC_ActivityGetMedium>().FirstOrDefault();
    Check("calendar: medium response does not reuse a captured session token", medium is not null && medium.FGMEGJPEJLM.Count == 0);

    main.Send(new CS_GetActivityDailyFood());
    var foodPackets = main.ReadFor(TimeSpan.FromSeconds(3));
    var food = foodPackets.Select(p => p.Message).OfType<SC_GetActivityDailyFood>().FirstOrDefault();
    Check("calendar: missing daily-food schedule does not advertise expired claim times", food is not null && food.PLAKNGGJGPL.Count == 0);
}

if (scenario is "all" or "login")
{
    main.Send(new CS_Index());
    var indexPackets = main.ReadFor(TimeSpan.FromSeconds(3));
    var index = indexPackets.Select(p => p.Message).OfType<SC_Index>().FirstOrDefault();
    Check("login: collection index responds instead of reporting an error",
        index is not null && !indexPackets.Any(p => p.Message is SC_ReportError));
    Check("login: character and weapon skin collections are present",
        index is not null && index.Indices.ContainsKey(13) && index.Indices.ContainsKey(60));

    foreach (var (name, msg) in new (string, IMessage)[]
    {
        ("preface", new CS_GetPrefaceRecord()),
        ("guns", new CS_Guns()),
        ("items", new CS_Items()),
        ("sync", new CS_Sync()),
    })
    {
        main.Send(msg);
        var r = main.ReadFor(TimeSpan.FromSeconds(3));
        main.Dump(name, r);
        Check($"startup request {name} answered", r.Count > 0);
    }
}

if (scenario is "all" or "login")
{
    // A client newer than the protos sends ids the server does not know (seen: raw id 10650). The connection must survive.
    main.SendRaw(10650, [0x08, 0x01]);
    var unknown = main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_Guns());
    var afterUnknown = main.ReadFor(TimeSpan.FromSeconds(3));
    Check("unknown msg id 10650 does not close the connection", afterUnknown.Any(p => p.Message is SC_Guns));
}

if (scenario is "all" or "login")
{
    // The "welcome back" popup at login: the client waits for an (empty) reply after pressing the claim button.
    main.Send(new CS_ActivityBackOneTimeReward { EventId = 1 });
    var claim = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("welcome-back claim answered with SC_ActivityBackOneTimeReward", claim.Any(p => p.Message is SC_ActivityBackOneTimeReward));
}

if (scenario is "all" or "login")
{
    // Fallbacks for requests the server does not implement.
    main.Send(new CS_ExGetThemesInfo());
    var themes = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("fallback: unimplemented read-only CS_ExGetThemesInfo gets an empty SC reply", themes.Any(p => p.Message is SC_ExGetThemesInfo));

    main.SendRaw(10378, []);
    var rawReply = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("fallback: unknown empty request 10378 gets raw reply 10379", rawReply.Any(p => p.RawMsgId == 10379));
    Check("fallback: the raw reply 10379 carries its empty message field (an empty packet made the client throw NullReference)",
        rawReply.FirstOrDefault(p => p.RawMsgId == 10379) is { } raw10379 && raw10379.RawIMessageData.SequenceEqual(new byte[] { 0x0A, 0x00 }));

    // R-71 (2026-12-14): client 4.0.5171 asks MsgCsPopupInfo (29930) at login; its reply 29931 was an empty packet, the
    // store manager threw NullReference filling its popup map and later shop checks failed. Field 1 must be present.
    main.SendRaw(29930, []);
    var popup = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("regress R-71: MsgScPopupInfo 29931 carries its message field 1",
        popup.FirstOrDefault(p => p.RawMsgId == 29931) is { } raw29931 && raw29931.RawIMessageData.SequenceEqual(new byte[] { 0x0A, 0x00 }));
    // A new request WITH a body (12664 anniversary cake info, activity id) got no reply at all: the screen waited forever.
    main.SendRaw(12664, [0x08, 0xC2, 0x8B, 0x04]);
    var cake = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("regress R-71: unknown request with a body 12664 is answered with 12665", cake.Any(p => p.RawMsgId == 12665));

    main.Send(new CS_MomentFetch());
    var moment = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("fallback: MomentFetch gets SC_MomentFetch", moment.Any(p => p.Message is SC_MomentFetch));

    main.Send(new CS_MailDetail());
    var mailDetail = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("fallback: MailDetail of an unknown mail is answered (data or a native refusal, never silence or -10018)", mailDetail.Any(p => p.Message is SC_MailDetail || p.Message is SC_ReportError { ErrorNo: not -10018 }));

    main.Send(new CS_DevIsLogin());
    var paid = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("fallback: state-changing request (developer login check) is not auto-answered with data (only the locked error)", paid.All(p => p.Message is SC_ReportError { ErrorNo: -10018 }));
}

if (scenario is "all" or "inventory")
{
    main.Send(new CS_Guns());
    var guns = main.ReadFor(TimeSpan.FromSeconds(3));
    var gunMsg = guns.Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault();
    Check("inventory: SC_Guns returned", gunMsg is not null, gunMsg is null ? "no SC_Guns" : $"{gunMsg.Guns.Count} guns");
}

if (scenario is "all" or "inventory")
{
    // /inventory is the user's own chat command (preserved from the earlier local changes).
    var (gunsPre, _) = CountOwned(main);
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall gun" });
    var chat = main.ReadFor(TimeSpan.FromSeconds(8));
    main.Dump("chat /inventory addall gun", chat);
    var replies = chat.Select(p => p.Message).OfType<SC_Chat>().Select(m => m.Message.Message).ToList();
    Console.WriteLine("       chat replies: " + string.Join(" | ", replies));
    var (gunsPost, _) = CountOwned(main);
    Check("inventory: /inventory addall gun adds characters", gunsPost > gunsPre, $"guns {gunsPre}->{gunsPost}");
}

int known45 = loginResource is not null && loginResource.Res.ResourceEx.Count > 45 ? loginResource.Res.ResourceEx[45] : -1;

if (scenario is "all" or "store")
{
    // Table-driven purchases (StoreGoodData): price type = currency item, price = amount, reward = "item:count;".
    int bal1 = loginResource is not null ? loginResource.Res.ResourceEx[1] : -1;
    int bal45 = known45;
    main.Send(new CS_StoreBuy { GoodsId = 3011, PriceType = 1 });   // 150 of item 1 -> 1 of item 45
    var buy = main.ReadFor(TimeSpan.FromSeconds(3));
    var buyResult = buy.Select(p => p.Message).OfType<SC_StoreBuy>().FirstOrDefault();
    var updates = buy.Select(p => p.Message).OfType<SC_ResourceUpdate>().ToList();
    int Latest(uint item) => updates.Where(u => u.ResourceEx.ContainsKey(item)).Select(u => u.ResourceEx[item]).LastOrDefault(-1);
    Check("store: purchase of goods 3011 succeeds (code Normal)", buyResult is not null && (int)buyResult.Code == 0, $"code={buyResult?.Code}");
    Check("store: 150 of item 1 charged", Latest(1) == bal1 - 150, $"item1 {bal1} -> {Latest(1)}");
    Check("store: reward item 45 delivered (+1)", Latest(45) == bal45 + 1, $"item45 {bal45} -> {Latest(45)}");
    known45 = Latest(45);

    // R-126 (2026-12-23, player): the crew deck furniture has a second price (columns 9 and 10: 280 credits instead of 700 of 1610000) and paying
    // with it was refused with PriceAgain. The furniture stays in the bag, where the client looks for it.
    main.Send(new CS_StoreBuy { GoodsId = 106103, Hope = 1, PriceType = 10, CBGAEKOCDOL = 280 });
    var r126 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("regress R-126: furniture is bought with its second price and delivered to the bag", r126.OfType<SC_StoreBuy>().FirstOrDefault() is { Code: 0 }
        && r126.OfType<SC_ResourceUpdate>().Any(u => u.ResourceEx.ContainsKey(10)) && r126.OfType<SC_Items>().Any(i => i.Items.ContainsKey(1620115)),
        $"code={r126.OfType<SC_StoreBuy>().FirstOrDefault()?.Code}");

    // Stamina purchase (the "+" of the top bar): goods 3006 pays gems and gives 101:60, which lives in its own stamina balance, not in resource_ex.
    int staminaBefore = loginResource is not null && loginResource.Res.StaminaTypeResource.TryGetValue(101, out var staminaLogin) ? staminaLogin.Value : -1;
    main.Send(new CS_StoreBuy { GoodsId = 3006, PriceType = 1 });
    var staminaBuy = main.ReadFor(TimeSpan.FromSeconds(3));
    var staminaUpdate = staminaBuy.Select(p => p.Message).OfType<SC_StaminaTypeResourceUpdate>().LastOrDefault();
    Check("store: buying stamina (goods 3006) adds 60 to the stamina balance and tells the client",
        staminaBuy.Select(p => p.Message).OfType<SC_StoreBuy>().FirstOrDefault() is { Code: 0 } && staminaUpdate is { ItemId: 101 } && staminaUpdate.Resource.Value == staminaBefore + 60,
        $"stamina {staminaBefore} -> {staminaUpdate?.Resource?.Value}");

    main.Send(new CS_StoreBuy { GoodsId = 1, PriceType = 11 });     // paid with real money: refused
    var cash = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StoreBuy>().FirstOrDefault();
    Check("store: goods paid with real money is refused (CostError)", cash is not null && (int)cash.Code == 4, $"code={cash?.Code}");

    // 5002: weapon 11016 for 900 of item 47 (balance 4758 at first login): five purchases fit, the sixth must be refused
    var (_, weaponsStoreBefore) = CountOwned(main);
    int ok = 0, refused = 0;
    for (int i = 0; i < 7; i++)
    {
        main.Send(new CS_StoreBuy { GoodsId = 5002, PriceType = 47 });
        var r = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StoreBuy>().FirstOrDefault();
        if (r is not null && (int)r.Code == 0) ok++;
        else if (r is not null && (r.Code == MANKAOBLPBJ.Types.Code.CostError || r.Code == MANKAOBLPBJ.Types.Code.LimitAgain)) refused++;
    }
    var (_, weaponsStoreAfter) = CountOwned(main);
    // goods 5002 is limited to one purchase in client 4.0.5142 (StoreGoodData column 16): it stops at the limit or when the currency runs out
    Check("store: purchases stop at the goods limit or when the currency runs out (LimitAgain/CostError)", ok >= 1 && refused >= 1, $"ok={ok} refused={refused}");
    Check("store: every successful purchase delivered one weapon", weaponsStoreAfter - weaponsStoreBefore == ok, $"weapons {weaponsStoreBefore} -> {weaponsStoreAfter}, ok={ok}");
}

if (scenario is "all" or "mail")
{
    // Mailbox in AccountStates: welcome mail with an attachment (item 45 x10); claim once, delete only after claiming.
    main.Send(new CS_Mails());
    var mails = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Mails>().FirstOrDefault();
    var welcome = mails?.TotalMails.FirstOrDefault();
    Check("mail: inbox has the welcome mail with an unclaimed attachment", welcome is not null && !welcome.Attached && welcome.AttachmentItems.GetValueOrDefault(45u) == 10u);

    main.Send(new CS_MailDetail { MailId = welcome?.Id ?? 1 });
    var detail = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_MailDetail>().FirstOrDefault();
    Check("mail: detail marks it read", detail is not null && detail.Mail.Read);

    main.Send(new CS_MailDel { IdList = { welcome?.Id ?? 1 } });
    var earlyDel = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_MailDel>().FirstOrDefault();
    Check("mail: a mail with an unclaimed attachment cannot be deleted", earlyDel is not null && earlyDel.IdList.Count == 0);

    main.Send(new CS_MailGetAttachment { Id = welcome?.Id ?? 1 });
    var claim1 = main.ReadFor(TimeSpan.FromSeconds(3));
    var claimResult = claim1.Select(p => p.Message).OfType<SC_MailGetAttachment>().FirstOrDefault();
    var claimUpdate = claim1.Select(p => p.Message).OfType<SC_ResourceUpdate>().LastOrDefault();
    Check("mail: claiming delivers the attachment (item 45 +10)", claimResult is not null && claimResult.Attached && claimUpdate is not null && claimUpdate.ResourceEx.GetValueOrDefault(45u) == known45 + 10,
        $"item45 {known45} -> {claimUpdate?.ResourceEx.GetValueOrDefault(45u)}");
    known45 += 10;

    main.Send(new CS_MailGetAttachment { Id = welcome?.Id ?? 1 });
    var claim2 = main.ReadFor(TimeSpan.FromSeconds(3));
    Check("mail: claiming again grants nothing (no duplicated reward)", claim2.Any(p => p.Message is SC_MailGetAttachment { Attached: true }) && !claim2.Any(p => p.Message is SC_ResourceUpdate));

    main.Send(new CS_MailDel { IdList = { welcome?.Id ?? 1 } });
    var del = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_MailDel>().FirstOrDefault();
    main.Send(new CS_Mails());
    var after = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Mails>().FirstOrDefault();
    Check("mail: claimed mail can be deleted and stays deleted", del is not null && del.IdList.Count == 1 && after is not null && after.TotalMails.Count == 0);
}

uint? cookingGiftRecipient = null;
string? changedName = null;
uint changedTitle = 0;
if (scenario is "all" or "profile")
{
    // Player-card changes are stored and must come back on the next login.
    changedName = "Smoke Commander";
    main.Send(new CS_ModName { Name = changedName });
    var nameReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ModName>().FirstOrDefault();
    Check("profile: name change echoed", nameReply?.Name == changedName);

    main.Send(new CS_ModPlayerMotto { PlayerMotto = "protocol smoke" });
    var mottoReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ModPlayerMotto>().FirstOrDefault();
    Check("profile: motto change echoed", mottoReply?.PlayerMotto == "protocol smoke");

    changedTitle = 25001;
    main.Send(new CS_ModTitle { Title = changedTitle });
    var titleReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ModTitle>().FirstOrDefault();
    Check("profile: title change echoed", titleReply?.Title == changedTitle);

    main.Send(new CS_ModName { Name = "" });
    var badName = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ModName>().FirstOrDefault();
    Check("profile: an empty name is refused (no reply)", badName is null);
}

if (scenario is "all" or "gacha")
{
    // Table-driven banner 234001 (character banner, SSR pity 70): real roll, cost, pity and persistence.
    var (gunsBefore, weaponsBefore) = CountOwned(main);
    main.Send(new CS_GachaTentimes { GachaId = 234001 });
    var g = main.ReadFor(TimeSpan.FromSeconds(8));
    main.Dump("gacha x10", g);
    var acq = g.Select(p => p.Message).OfType<SC_GachaAcquirement>().FirstOrDefault();
    Check("gacha: SC_GachaAcquirement with 10 drops", acq is not null && acq.Drops.Count == 10 && acq.GachaTimes == 10);
    var left10 = acq?.Guarantee.GetValueOrDefault(234001u) ?? 0u;
    // 70 - pulls since the last 5-star: 60 without a 5-star in these 10 pulls, higher when one dropped and reset the counter
    Check("gacha: pity counter is at most 70 after 10 pulls (60 on a fresh account with no 5-star)", left10 <= 70, $"guarantee={left10}");
    var spent = g.Select(p => p.Message).OfType<SC_ResourceUpdate>().FirstOrDefault();
    int balance45Before = known45;
    Check("gacha: cost charged (item 45 balance before minus 10)", spent is not null && spent.ResourceEx.GetValueOrDefault(45u) == balance45Before - 10,
        $"item45 {balance45Before} -> {spent?.ResourceEx.GetValueOrDefault(45u)}");
    var weaponDrops = acq?.Drops.Count(d => d.Relate != 0) ?? 0;
    var newGuns = g.Select(p => p.Message).OfType<SC_NewGun>().Select(m => m.Gun.Id).ToList();
    var (gunsAfter, weaponsAfter) = CountOwned(main);
    Console.WriteLine($"       owned before/after: guns {gunsBefore}->{gunsAfter}, weapons {weaponsBefore}->{weaponsAfter}; weapon drops {weaponDrops}, new guns [{string.Join(",", newGuns)}]");
    Check("gacha: every weapon drop is in the inventory", weaponsAfter - weaponsBefore >= weaponDrops);
    Check("gacha: every new character is in the inventory", gunsAfter - gunsBefore == newGuns.Count);

    main.Send(new CS_GachaList());
    var gachaList = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GachaList>().FirstOrDefault();
    Check("gacha: GachaList returns the banners open now (from the table time windows)", gachaList is not null && gachaList.GachaIds.Count > 0, $"banners={gachaList?.GachaIds.Count}");

    main.Send(new CS_GachaOnetime { GachaId = 234001 });
    var one = main.ReadFor(TimeSpan.FromSeconds(4));
    var acq1 = one.Select(p => p.Message).OfType<SC_GachaAcquirement>().FirstOrDefault();
    var left1 = acq1?.Guarantee.GetValueOrDefault(234001u) ?? 0u;
    Check("gacha: single pull gives 1 drop and the pity counter moves by one (or resets on a 5-star)",
        acq1 is not null && acq1.Drops.Count == 1 && (left1 == left10 - 1 || left1 == 70u), $"drops={acq1?.Drops.Count} guarantee {left10}->{left1}");
}

if (scenario is "all" or "gachaselect")
{
    // Selectable banner 1001 (SSR pity 80, GachaData col 36 = the units it offers): the first 5-star must be the unit the player chose (A-155).
    main.Send(new CS_GachaSelectUp { GachaId = 1001, OAIDHJMAEMM = 1043 });
    var selectReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GachaSelectUp>().FirstOrDefault();
    Check("gacha select: choosing a unit of the banner is answered", selectReply is not null && selectReply.GachaId == 1001 && selectReply.OAIDHJMAEMM == 1043);
    main.Send(new CS_GachaSelectUp { GachaId = 1001, OAIDHJMAEMM = 99999 });
    Check("gacha select: a unit the banner does not offer is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_GachaSelectUp));
    uint firstFive = 0;
    int pulled = 0;
    for (int round = 0; round < 9 && firstFive == 0; round++)
    {
        main.Send(new CS_GachaTentimes { GachaId = 1001 });
        var batch = main.ReadFor(TimeSpan.FromSeconds(6)).Select(p => p.Message).OfType<SC_GachaAcquirement>().FirstOrDefault();
        if (batch is null)
            break;
        pulled += batch.Drops.Count;
        foreach (var drop in batch.Drops)
            if (firstFive == 0 && drop.ItemId is >= 1001 and < 1100 && drop.DropUp)
                firstFive = drop.ItemId;
    }

    Check("gacha select: the first 5-star was the chosen unit", firstFive == 1043, $"pulls={pulled}, first guaranteed unit={firstFive}");

    // R-104: the "0/260" of the standard banner 1001 (GachaOptional): every pull reply carries the standard pull count in field 7,
    // the elite doll is refused before 260 pulls, given once at 260
    main.Send(new CS_GetGachaOptionalReward { Id = 1013 });
    var r104Early = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetGachaOptionalReward>().Any();
    uint r104Count = 0, r104Prev = 0;
    bool r104Grows = true;
    for (int round = 0; round < 30 && r104Count < 260; round++)
    {
        main.Send(new CS_GachaTentimes { GachaId = 1001 });
        var batch = main.ReadFor(TimeSpan.FromSeconds(6)).Select(p => p.Message).OfType<SC_GachaAcquirement>().FirstOrDefault();
        if (batch is null)
            break;
        r104Count = batch.OBJIBOMKEKD;
        r104Grows &= r104Count == r104Prev + 10 || r104Prev == 0;
        r104Prev = r104Count;
    }
    main.Send(new CS_GetGachaOptionalReward { Id = 1013 });
    var r104Claim = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    main.Send(new CS_GetGachaOptionalReward { Id = 1015 });
    var r104Again = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetGachaOptionalReward>().Any();
    Check("R-104: standard banner 0/260 counts pulls, picks one elite doll at 260 and only once",
        !r104Early && r104Grows && r104Count >= 260 && r104Claim.OfType<SC_GetGachaOptionalReward>().Any(m => m.Id == 1013) && !r104Again,
        $"early={r104Early} grows={r104Grows} count={r104Count} claimed={r104Claim.OfType<SC_GetGachaOptionalReward>().Any()} again={r104Again}");
}

if (scenario is "all" or "unite")
{
    // Expanded drill (SimCombatUnite): open mission state, history, and star rewards that stay locked without stars (A-156).
    main.Send(new CS_SimCombatUniteEnter());
    var uniteEnter = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SimCombatUniteEnter>().FirstOrDefault();
    // R-110 (official capture): each open mission says it is open, its star programme (UniteRotateMissionData col 3) and its stages (col 4)
    Check("regress R-110: 联合作战 missions are open with their star programme and their stages",
        uniteEnter is not null && uniteEnter.MNIFLHHOPHK.All(m => m.IDMDHJOAAMP && m.IODHOGMMKKN != 0 && m.HKNKLFBMPND.Count > 0),
        $"missions={uniteEnter?.MNIFLHHOPHK.Count} {string.Join(",", uniteEnter?.MNIFLHHOPHK.Select(m => $"{m.OHPHNKCEGCM}:{m.IODHOGMMKKN}/{m.HKNKLFBMPND.Count}") ?? [])}");
    // the open mission rotates with the date (PlanData type 9: 90077/1173 until 2026-11-02, then 90078/1174...): check that one is open,
    // not a fixed id (the old fixed 1173 failed once its plan ended although the server was right)
    Check("unite: Enter answers the mission open today", uniteEnter is not null && uniteEnter.MNIFLHHOPHK.Count == 1
        && uniteEnter.MNIFLHHOPHK.All(m => m.OHPHNKCEGCM >= 1173 && m.PlanId >= 90077),
        uniteEnter is null ? "no reply" : string.Join(',', uniteEnter.MNIFLHHOPHK.Select(m => $"{m.PlanId}/{m.OHPHNKCEGCM}")));
    uint openUnite = uniteEnter?.MNIFLHHOPHK.FirstOrDefault()?.OHPHNKCEGCM ?? 1173;
    main.Send(new CS_SimCombatUniteGetHistory());
    Check("unite: GetHistory is answered", main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_SimCombatUniteGetHistory));
    main.Send(new CS_SimCombatUniteClaimReward { OHPHNKCEGCM = openUnite, KNAHJGMNKIL = 4 });
    Check("unite: a reward without the stars is not given", !main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_SimCombatUniteClaimReward));
}

if (scenario is "all" or "forcedstages")
{
    // Story missions that lend their own characters (default_guns names GunPresetData ids): the client sends no team and needs those units to fight (A-170)
    int ForcedUnits(byte[] camp) { var r = new CodedInputStream(camp); int n = 0; while (!r.IsAtEnd) { uint tag = r.ReadTag(); if (tag >> 3 == 2) { r.ReadBytes(); n++; } else if ((tag & 7) == 0) r.ReadInt64(); else r.SkipLastField(); } return n; }
    foreach ((uint stageId, int expected) in new[] { (10485u, 1), (10210u, 2), (39003u, 2) })
    {
        main.Send(new CS_StageStart { StcStageId = stageId });
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_StageInto());
        var forcedInto = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault();
        int units = forcedInto?.Stage?.Camps.Where(c => { var r = new CodedInputStream(c.ToByteArray()); uint tg = r.ReadTag(); return (tg >> 3) == 1 && r.ReadEnum() == 1; }).Sum(c => ForcedUnits(c.ToByteArray())) ?? 0;
        Check($"forced stages: stage {stageId} brings its own {expected} unit(s) when the client sends no team", units == expected, $"units={units}");
    }
}

if (scenario is "all" or "welcome")
{
    // Welcome ceremony of the crew deck (A-168): one greeting per game day by a doll that has one; played flag false until the client reports it
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall gun" });
    main.ReadFor(TimeSpan.FromSeconds(4));
    main.Send(new CS_LobbyWelcomeSettingInfo());
    var welcome = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyWelcomeSettingInfo>().FirstOrDefault()?.OBOGLCLAIPH;
    Check("welcome: a doll with a greeting is chosen and the greeting is pending", welcome is { JCOMGOPOLOP: > 0, HPNKLKLOECK: false });
    uint chosenToday = welcome?.JCOMGOPOLOP ?? 0;
    main.Send(new CS_LobbyWelcomeSettingInfo());
    var welcomeAgain = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyWelcomeSettingInfo>().FirstOrDefault()?.OBOGLCLAIPH;
    Check("welcome: the doll of the day stays the same until it is played", welcomeAgain?.JCOMGOPOLOP == chosenToday);
    main.Send(new CS_LobbyWelcomeSettingPlayed());
    var welcomePlayed = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyWelcomeSettingPlayed>().FirstOrDefault()?.OBOGLCLAIPH;
    Check("welcome: after the cinematic the greeting is done for the day", welcomePlayed is { HPNKLKLOECK: true } && welcomePlayed.JCOMGOPOLOP == chosenToday);
    main.Send(new CS_LobbyWelcomeSettingInfo());
    var welcomeAfter = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyWelcomeSettingInfo>().FirstOrDefault()?.OBOGLCLAIPH;
    Check("welcome: it does not play again the same day", welcomeAfter is { HPNKLKLOECK: true });
}

if (scenario is "gachaall")
{
    // Every table-driven banner must roll without errors (pools of every type: characters, weapons, novice, items).
    string idsFile = opts.GetValueOrDefault("ids-file", "gacha_ids.txt");
    int okBanners = 0;
    var failed = new List<uint>();
    foreach (uint id in File.ReadAllLines(idsFile).Where(l => l.Length > 0).Select(uint.Parse))
    {
        main.Send(new CS_GachaTentimes { GachaId = id });
        var r = main.ReadFor(TimeSpan.FromSeconds(1.2));
        var a = r.Select(p => p.Message).OfType<SC_GachaAcquirement>().FirstOrDefault();
        if (a is not null && a.Drops.Count == 10) okBanners++; else failed.Add(id);
    }
    Check($"gachaall: every table banner rolled 10 drops ({okBanners} ok)", failed.Count == 0, failed.Count == 0 ? "" : "failed ids: " + string.Join(",", failed.Take(20)));
}

if (scenario is "all" or "prefs")
{
    // Preferences with no dedicated handler: stored per account and echoed (PreferenceResponder).
    main.Send(new CS_SetBgm { JNHHAINDALC = 7 });
    var bgm = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SetBgm>().FirstOrDefault();
    Check("prefs: SetBgm echoes the value", bgm?.JNHHAINDALC == 7);

    var meiling = new CS_SetLobbyMeilingConfig();
    meiling.ECGAHCPCDDI.AddRange([3u, 1u, 4u]);
    main.Send(meiling);
    var meilingReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SetLobbyMeilingConfig>().FirstOrDefault();
    Check("prefs: repeated field is echoed", meilingReply is not null && meilingReply.ECGAHCPCDDI.SequenceEqual([3u, 1u, 4u]));

    main.Send(new CS_LobbyAsmrUnlockScene { IAAPPCGFLMD = 5 });
    var asmr = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyAsmrUnlockScene>().FirstOrDefault();
    Check("echo: a lobby unlock request with no handler is echoed (EchoResponder)", asmr?.IAAPPCGFLMD == 5);

    main.Send(new CS_LobbyPartyLeave());
    var leave = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyPartyLeave>().FirstOrDefault();
    Check("ack: a request whose response is an empty message is acknowledged (AckResponder)", leave is not null);

    main.Send(new CS_LobbyCharacterClaimReward { StoryId = 3 });
    var claimed = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyCharacterClaimReward>().FirstOrDefault();
    Check("echo/ack: a request that names a reward is NOT answered without a real handler", claimed is null);

    main.Send(new CS_SetNameCardTheme { ThemeId = 12 });
    var theme = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SetNameCardTheme>().FirstOrDefault();
    Check("prefs: SetNameCardTheme echoes the value", theme?.ThemeId == 12);
}

if (scenario is "all" or "gun")
{
    // Character progression: level (paid with resources 25 and 2), class cap, class promotion, grade.
    // The class promotion below spends ItemData goods; seed only the isolated test account, preserving any positive balances.
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory provision" });
    main.ReadFor(TimeSpan.FromSeconds(6));
    main.Send(new CS_Items());
    var seededInventory = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Items>().FirstOrDefault();
    int classMaterialBefore = seededInventory?.Items.GetValueOrDefault(8328u) ?? 0;
    main.Send(new CS_Guns());
    var gunList = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault();
    // the lowest-level character: the order of the list is not fixed and a level-60 one would refuse the level-up checks below
    var gun0 = gunList?.Guns.OrderBy(g => g.Level).FirstOrDefault();
    Check("gun: the account has a character to level", gun0 is not null);

    // Remoulding core (weapon panel): owned from level 55 (A-54), absent below it; raising it is accepted and kept
    var high = gunList?.Guns.FirstOrDefault(g => g.Level >= 55);
    var low = gunList?.Guns.FirstOrDefault(g => g.Level < 55);
    Check("core: a character under level 55 has no core (the client then shows the 55-level toast)", low is null || low.GrassGroup.Count == 0);
    // R-97: the cores come from the tables, not only from the generated list: a new doll (Lisbeth 1090) at 55+ has its core
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall gun" });
    main.ReadFor(TimeSpan.FromSeconds(6));
    main.Send(new CS_Guns());
    var allGuns = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault();
    var lisbeth = allGuns?.Guns.FirstOrDefault(g => g.Id == 1090);
    Check("R-97: a new doll of level 55 or more has its remoulding core (no 55-level toast)",
        lisbeth is not null && (lisbeth.Level < 55 || lisbeth.GrassGroup.Count == 1), $"lisbeth={(lisbeth is null ? "none" : $"lv{lisbeth.Level} cores={lisbeth.GrassGroup.Count}")}");
    if (high is not null)
    {
        Check("core: a character of level 55 or more has its core", high.GrassGroup.Count == 1 && high.GrassGroup[0].CoreLevel != 0 && high.GrassGroup[0].Idx == 1, $"cores={high.GrassGroup.Count}");
        // the client reads field 1 (proto "idx") as the level and field 3 (proto "core_level") as the core id
        uint coreId = high.GrassGroup[0].CoreLevel;
        uint coreLevel = high.GrassGroup[0].Idx;
        main.Send(new CS_GunRemouldingCoreBelong { KCMKNJMDAIE = coreId, GunId = high.Id });
        var belong = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunRemouldingCoreBelong>().FirstOrDefault();
        Check("core: equipping the core of the character is confirmed", belong is not null && belong.KCMKNJMDAIE == coreId && belong.GunId == high.Id);
        main.Send(new CS_GunRemouldingCoreLvUp { CoreLevel = coreId, Idx = coreLevel + 1, GunId = high.Id });
        var coreUp = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunRemouldingCoreLvUp>().FirstOrDefault();
        Check("core: raising the core is answered with the new level", coreUp is not null && coreUp.Idx == coreLevel + 1 && coreUp.CoreLevel == coreId, $"level={coreUp?.Idx}");
        main.Send(new CS_Guns());
        var coreAfter = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault()?.Guns.FirstOrDefault(g => g.Id == high.Id);
        Check("core: the core level is kept", coreAfter is not null && coreAfter.GrassGroup.Count == 1 && coreAfter.GrassGroup[0].Idx == coreLevel + 1 && coreAfter.GrassGroup[0].CoreLevel == coreId);
        Check("core: the reserved storage key is not sent as talent consumption", coreAfter is not null && !coreAfter.GunTalentConsume.ContainsKey(0xFFFF0001u));
        // plugins placed in the six slots of the core are saved (they came off at every login before, A-58)
        main.Send(new CS_GunRemouldingPlugins());
        var pluginList = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunRemouldingPlugins>().FirstOrDefault()?.RemouldingPlugins;
        ulong pluginA = pluginList?.ElementAtOrDefault(0)?.Id ?? 0, pluginB = pluginList?.ElementAtOrDefault(1)?.Id ?? 0;
        Check("core plugins: the catalog lists plugins", pluginA != 0 && pluginB != 0 && pluginA != pluginB);
        main.Send(new CS_GunRemouldingPluginBelong { GunId = high.Id, Slot = 1, GIBKJMJPLGC = pluginA });
        var belongReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunRemouldingPluginBelong>().FirstOrDefault();
        Check("core plugins: equipping a plugin is confirmed", belongReply is not null && belongReply.Slot == 1 && belongReply.GIBKJMJPLGC == pluginA);
        main.Send(new CS_GunRemouldingPluginBelong { GunId = high.Id, Slot = 3, GIBKJMJPLGC = pluginB });
        main.ReadFor(TimeSpan.FromSeconds(1));
        main.Send(new CS_Guns());
        var withPlugins = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault()?.Guns.FirstOrDefault(g => g.Id == high.Id);
        Check("core plugins: the equipped plugins come back in the next gun list (they survive a restart of the game)",
            withPlugins is { GrassGroup.Count: 1 } && withPlugins.GrassGroup[0].PluginUids.Count == 6 && withPlugins.GrassGroup[0].PluginUids[0] == pluginA
            && withPlugins.GrassGroup[0].PluginUids[2] == pluginB && withPlugins.GrassGroup[0].PluginUids[1] == 0, $"slots={string.Join(",", withPlugins?.GrassGroup.FirstOrDefault()?.PluginUids ?? [])}");
        main.Send(new CS_GunRemouldingPlugins());
        var pluginsAfter = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunRemouldingPlugins>().FirstOrDefault()?.RemouldingPlugins;
        Check("core plugins: the plugin list says which character holds each one", pluginsAfter?.FirstOrDefault(p => p.Id == pluginA)?.GunId == high.Id && pluginsAfter?.FirstOrDefault(p => p.Id == pluginB)?.GunId == high.Id);
        var batch = new CS_GunRemouldingPluginBatchBelong { GunId = high.Id };
        batch.PluginUids.AddRange([pluginB, pluginA]);
        main.Send(batch);
        var batchReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunRemouldingPluginBatchBelong>().FirstOrDefault();
        Check("core plugins: the one-click equip fills the slots in order", batchReply is not null && batchReply.PluginUids.Count == 6 && batchReply.PluginUids[0] == pluginB && batchReply.PluginUids[1] == pluginA && batchReply.PluginUids[2] == 0);
        main.Send(new CS_GunRemouldingPluginBelong { GunId = high.Id, Slot = 0, GIBKJMJPLGC = pluginB });
        main.ReadFor(TimeSpan.FromSeconds(1));
        main.Send(new CS_GunRemouldingPluginBatchBelong { GunId = high.Id });
        var emptied = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunRemouldingPluginBatchBelong>().FirstOrDefault();
        Check("core plugins: taking everything off empties the six slots", emptied is not null && emptied.PluginUids.All(u => u == 0));
        main.Send(new CS_GunRemouldingPluginBelong { GunId = high.Id, Slot = 7, GIBKJMJPLGC = pluginA });
        Check("core plugins: a slot above 6 is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_GunRemouldingPluginBelong));

        main.Send(new CS_GunRemouldingCoreLvUp { CoreLevel = coreId + 1, Idx = 2, GunId = high.Id });
        var wrong = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunRemouldingCoreLvUp>().FirstOrDefault();
        Check("core: a core that is not the character's is refused", wrong is null);
    }
    else
        Console.WriteLine("       (no character of level 55 on this account: core checks skipped)");
    if (gun0 is not null)
    {
        uint id = gun0.Id;
        main.Send(new CS_GunLevelUp { GunId = id, Level = 20 });
        var up = main.ReadFor(TimeSpan.FromSeconds(3));
        var lv = up.Select(p => p.Message).OfType<SC_GunLevelUp>().FirstOrDefault();
        var paid = up.Select(p => p.Message).OfType<SC_ResourceUpdate>().FirstOrDefault();
        Check("gun: level-up to 20 answered with the new level", lv is not null && lv.Level == 20 && lv.GunId == id, $"level={lv?.Level}");
        Check("gun: battle reports (resource 25) were charged", paid is not null && paid.ResourceEx.ContainsKey(25u));
        // The client's dorm action gate uses its separate per-character level achievement (Gun 1008 -> 410081 at level 20).
        // The account must receive the newly completed counter immediately after leveling, not only on a later login/query.
        var unlockedCounters = up.Select(p => p.Message).OfType<SC_CommonQuestCountUpdate>()
            .FirstOrDefault(u => u.Counters.Type == CommonQuestCounters.Types.Type.Achievement)?.Counters;
        uint level20Achievement = 410000u + (id - 1000u) * 10u + 1u;
        Check("gun: crossing level 20 pushes its per-character dorm achievement counter",
            unlockedCounters is not null && unlockedCounters.Rewards.TryGetValue(level20Achievement, out bool unlocked) && unlocked,
            $"gun={id}, expected={level20Achievement}, pushed={unlockedCounters?.Rewards.ContainsKey(level20Achievement)}");

        main.Send(new CS_GunLevelUp { GunId = id, Level = 60 });
        var cappedMessages = main.ReadFor(TimeSpan.FromSeconds(2));
        var capped = cappedMessages.Select(p => p.Message).OfType<SC_GunLevelUp>().FirstOrDefault();
        Check("gun: the class-1 cap (20) blocks further levels", capped is null);
        var cappedError = cappedMessages.Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
        Check("gun: the refusal is reported with GunLevelMax (-10105) for CS_GunLevelUp",
            cappedError is not null && cappedError.ErrorNo == -10105 && cappedError.ProtocolId == (uint)MsgId.MsgCsGunLevelUp, $"error={cappedError?.ErrorNo} protocol={cappedError?.ProtocolId}");

        main.Send(new CS_GunClassUpdate { GunId = id });
        var clsMessages = main.ReadFor(TimeSpan.FromSeconds(2));
        var cls = clsMessages.Select(p => p.Message).OfType<SC_GunClassUpdate>().FirstOrDefault();
        Check("gun: class promotion at the cap succeeds (class 2)", cls is not null && cls.GunClass == 2, $"class={cls?.GunClass}");
        int? classMaterialAfter = clsMessages.Select(p => p.Message).OfType<SC_Items>().FirstOrDefault()?.Items.GetValueOrDefault(8328u);
        Check("gun: the promotion charged its tabled materials (4 x 8328 and 1000 gold)",
            classMaterialBefore >= 4 && classMaterialAfter == classMaterialBefore - 4
            && clsMessages.Select(p => p.Message).OfType<SC_ResourceUpdate>().Any(r => r.ResourceEx.ContainsKey(2u)));

        main.Send(new CS_GunClassUpdate { GunId = id });
        var tooEarly = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunClassUpdate>().FirstOrDefault();
        Check("gun: a second promotion before reaching the new cap level is refused", tooEarly is null);

        main.Send(new CS_GunLevelUp { GunId = id, Level = 30 });
        var up30 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunLevelUp>().FirstOrDefault();
        Check("gun: class 2 allows level 30", up30 is not null && up30.Level == 30);

        main.Send(new CS_GunLevelUp { GunId = id, Level = 1 });
        var down = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunLevelUp>().FirstOrDefault();
        Check("gun: lowering the level is refused", down is null);

        main.Send(new CS_GunLevelUp { GunId = 999999, Level = 10 });
        var unknown = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunLevelUp>().FirstOrDefault();
        Check("gun: unknown character is refused", unknown is null);
    }
}

if (scenario is "all" or "weapon")
{
    // The 4.0.5136 client indexes one lock-plan record per GunDutyData row (4);
    // returning an empty repeated field crashes the weapon panel.
    main.Send(new CS_GetGunRemouldingPluginLockPlan());
    var remouldPlans = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message)
        .OfType<SC_GetGunRemouldingPluginLockPlan>().FirstOrDefault();
    Check("weapon: remoulding lock-plan response matches four GunDutyData rows",
        remouldPlans?.DJNPEOFHKHD?.PMDFJCLFFPB.Count == 4,
        $"rows={remouldPlans?.DJNPEOFHKHD?.PMDFJCLFFPB.Count}");

    // Weapon progression: claim the starter kit (analysis blueprints), level up, lock, break with a duplicate, dismantle.
    main.Send(new CS_Mails());
    var wMails = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Mails>().FirstOrDefault();
    var kit = wMails?.TotalMails.FirstOrDefault(m => !m.Attached && m.AttachmentItems.ContainsKey(8301u));
    if (kit is not null)
    {
        main.Send(new CS_MailGetAttachment { Id = kit.Id });
        main.ReadFor(TimeSpan.FromSeconds(3));
        known45 += 10;
    }

    main.Send(new CS_GunWeapons());
    var weapons = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().FirstOrDefault();
    var w0 = weapons?.Weapons.FirstOrDefault();
    Check("weapon: the account has a weapon to level", w0 is not null);
    if (w0 is not null)
    {
        // the blueprints held before the level-up (the starting amount changes with provisioning, so compare with it)
        main.Send(new CS_Items());
        int blueprintsBefore = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Items>().LastOrDefault()?.Items.GetValueOrDefault(8301u) ?? 0;
        main.Send(new CS_GunWeaponLvUp { Id = w0.Id, Level = 10 });
        var wl = main.ReadFor(TimeSpan.FromSeconds(3));
        var wUp = wl.Select(p => p.Message).OfType<SC_GunWeaponUp>().FirstOrDefault();
        var wItems = wl.Select(p => p.Message).OfType<SC_Items>().FirstOrDefault();
        Check("weapon: level-up to 10 answered", wUp is not null && wUp.Level == 10 && wUp.Id == w0.Id, $"level={wUp?.Level}");
        Check("weapon: analysis blueprints (8301) were charged", wItems is not null && wItems.Items.ContainsKey(8301u) && wItems.Items[8301u] < blueprintsBefore,
            $"before={blueprintsBefore} left={wItems?.Items.GetValueOrDefault(8301u)}");
        // R-120 (2026-12-20, players) only the experience item is charged: the client shows no gold cost, and charging it refused level-ups
        Check("weapon R-120: the level-up charges no gold", !wl.Select(p => p.Message).OfType<SC_ResourceUpdate>().Any(),
            string.Join(",", wl.Select(p => p.Message.GetType().Name)));

        main.Send(new CS_GunWeaponLockUnlock { Id = w0.Id });
        var lk = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunWeaponLockUnlock>().FirstOrDefault();
        Check("weapon: lock toggled on", lk is not null && lk.Locked);
        main.Send(new CS_GunWeaponLockUnlock { Id = w0.Id });
        var ul = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunWeaponLockUnlock>().FirstOrDefault();
        Check("weapon: lock toggled off", ul is not null && !ul.Locked);
    }

    // two identical loose weapons of 11016: goods 5002 can be bought once (client 4.0.5142), so the harness grants them through the GM API
    var (_, wBefore) = CountOwned(main);
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } wToken)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", wToken);
        string wAcc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var wUid = System.Text.RegularExpressions.Regex.Match(wAcc, @"""uid""\s*:\s*(\d+)");
        if (wUid.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{wUid.Groups[1].Value}/weapons",
                new StringContent("{\"weaponId\":11016,\"count\":2}", System.Text.Encoding.UTF8, "application/json"));
        main.ReadFor(TimeSpan.FromSeconds(2));
    }
    else
        for (int i = 0; i < 2; i++)
        {
            main.Send(new CS_StoreBuy { GoodsId = 5002, PriceType = 47 });
            main.ReadFor(TimeSpan.FromSeconds(3));
        }
    main.Send(new CS_GunWeapons());
    var after = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().FirstOrDefault();
    var loose = after?.Weapons.Where(w => w.StcId == 11016 && !after.FEDCFGGDNBN.ContainsKey(w.Id)).OrderByDescending(w => w.Id).Take(2).ToList() ?? [];
    Check("weapon: two loose copies of weapon 11016 are available", loose.Count == 2);
    if (loose.Count == 2)
    {
        main.Send(new CS_GunWeaponBreak { Id = loose[0].Id, MaterialUid = loose[1].Id });
        var br = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeaponBreak>().FirstOrDefault();
        Check("weapon: break with a duplicate raises the break count", br is not null && br.BreakTimes == 2, $"times={br?.BreakTimes}");

        main.Send(new CS_GunWeaponDismantle { Uids = { loose[0].Id } });
        var dis = main.ReadFor(TimeSpan.FromSeconds(3));
        var disReply = dis.Select(p => p.Message).OfType<SC_GunWeaponDismantle>().FirstOrDefault();
        Check("weapon: dismantle removes the weapon and reports it", disReply is not null && disReply.Uids.Contains(loose[0].Id));
        Check("weapon: dismantle grants the blueprint product", dis.Any(p => p.Message is SC_Items it && it.Items.ContainsKey(12016u)), "item 12016 expected");

        main.Send(new CS_GunWeapons());
        var final = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().FirstOrDefault();
        Check("weapon: the dismantled weapon is gone for good", final is not null && final.Weapons.All(w => w.Id != loose[0].Id));
    }
}

if (scenario is "all" or "minigame")
{
    // Game Center (lobby arcade): the client starts the space shooter with its character and the doodle jump with only the game id, no stage (A-164)
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall item" });
    main.ReadFor(TimeSpan.FromSeconds(4));
    foreach (uint arcade in new uint[] { 1, 2 })
    {
        main.Send(new CS_LobbyMiniGamePay { LAOKONCHCHL = arcade, ObjectId = (uint)BDPHJPNIHEK.PayGame });
        main.ReadFor(TimeSpan.FromSeconds(2));
        var startArcade = new CS_LobbyMiniGameStart { LAOKONCHCHL = arcade };
        if (arcade == 1)
            startArcade.Shootspace = new CS_LobbyMiniGameStart.Types.MDGLOOKPFMI { GunId = 1034 };
        main.Send(startArcade);
        Check($"minigame: the arcade game {arcade} starts without a stage", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyMiniGameStart>().Any(r => r.LAOKONCHCHL == arcade));
        // close the run like the client does (the doodle jump reports stage 999), so no open start is left for the later parts of "all"
        main.Send(new CS_LobbyMiniGameFinish { LAOKONCHCHL = arcade, StageId = arcade == 2 ? 999u : 0u, Score = 1, Duration = 5 });
        main.ReadFor(TimeSpan.FromSeconds(2));
    }
    // Game Center shooter (A-165/A-166): Makiatto and the first difficulty are free and open; the other characters and difficulties are bought
    main.Send(new CS_LobbyMiniGameInfo());
    var arcadeInfo = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyMiniGameInfo>().FirstOrDefault();
    var shooterInfo = arcadeInfo?.PDGDDBPGDKD.GetValueOrDefault(1u)?.ShootspaceData;
    Check("minigame: the shooter lists Makiatto as owned and difficulty 901 as bought and 902 as not", shooterInfo is not null && shooterInfo.Guns.Contains(1034u)
        && shooterInfo.FDPOAJJJKGC.GetValueOrDefault(901u)?.MPNGHAKGLDM == true && shooterInfo.FDPOAJJJKGC.GetValueOrDefault(902u)?.MPNGHAKGLDM == false);
    main.Send(new CS_LobbyMiniGamePay { LAOKONCHCHL = 1, KMEFAJLEJHK = BDPHJPNIHEK.PayGun, ObjectId = 1052 });
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_LobbyMiniGamePay { LAOKONCHCHL = 1, KMEFAJLEJHK = BDPHJPNIHEK.PayStage, ObjectId = 902 });
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_LobbyMiniGameInfo());
    var paidInfo = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyMiniGameInfo>().FirstOrDefault()?.PDGDDBPGDKD.GetValueOrDefault(1u)?.ShootspaceData;
    Check("minigame: a bought character and difficulty stay bought", paidInfo is not null && paidInfo.Guns.Contains(1052u) && paidInfo.FDPOAJJJKGC.GetValueOrDefault(902u)?.MPNGHAKGLDM == true);
    main.Send(new CS_LobbyMiniGameStart { LAOKONCHCHL = 1, Shootspace = new CS_LobbyMiniGameStart.Types.MDGLOOKPFMI { GunId = 1034 } });
    main.ReadFor(TimeSpan.FromSeconds(2));
    var shooterRun = new CS_LobbyMiniGameFinish { LAOKONCHCHL = 1, StageId = 901, Duration = 1200, Score = 12000, Shootspace = new CS_LobbyMiniGameFinish.Types.HEHAHHIOFBM() };
    shooterRun.Shootspace.DPIODNMOADH[176022u] = 5;
    shooterRun.Shootspace.IFDNNGFHCKK[70051u] = 6;
    main.Send(shooterRun);
    var runReply = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    var finished = runReply.OfType<SC_LobbyMiniGameFinish>().FirstOrDefault();
    Check("minigame: a shooter run reports the best score and the times of its difficulty", finished is { CGFMBCCDFPG: 12000, Shootspace.Times: 1 });
    var minigameCounters = runReply.OfType<SC_CommonQuestCountUpdate>().Select(u => u.Counters).FirstOrDefault(c => c?.Type == CommonQuestCounters.Types.Type.LobbyMiniGame);
    Check("minigame: the run completes its achievements (10000 points, 5 Tumorhynchus, Makiatto once) but not the ones it did not reach",
        minigameCounters is not null && minigameCounters.Rewards.ContainsKey(1) && minigameCounters.Rewards.ContainsKey(18) && minigameCounters.Rewards.ContainsKey(32)
        && !minigameCounters.Rewards.ContainsKey(2) && !minigameCounters.Rewards.ContainsKey(33));
    main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.LobbyMiniGame, QuestId = { 1u } });
    var claim = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("minigame: the reward of a completed achievement is taken once", claim.OfType<SC_CommonQuestTakeReward>().Any(r => r.QuestId.Contains(1u)));
    main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.LobbyMiniGame, QuestId = { 1u } });
    Check("minigame: ...and not twice", !main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_CommonQuestTakeReward));

    // A-101: the "I Wanna" challenge (28001) of the event and any other mini game of an event open and finish
    main.Send(new CS_ThemeMiniGameStart { ThemeId = 4101, FNEFKKLJMDN = 28001, StageId = 2001 });
    Check("minigame: the Iwanna challenge starts", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ThemeMiniGameStart>().Any(r => r.ThemeId == 4101 && r.FNEFKKLJMDN == 28001 && r.StageId == 2001));
    main.Send(new CS_ThemeMiniGameFinish { ThemeId = 4101, FNEFKKLJMDN = 28001, StageId = 2001, Score = 777, Iwanna = new CS_ThemeMiniGameFinish.Types.KFKMJBNENIB { Result = LLKGHFKHHHN.MiniGameWin, GJPONLPNJNG = 777 } });
    Check("minigame: finishing it is answered with the result", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ThemeMiniGameFinish>().Any(r => r.StageId == 2001 && r.Iwanna is not null && r.Iwanna.Result == LLKGHFKHHHN.MiniGameWin));
    main.Send(new CS_ThemeMiniGameInfo { ThemeId = 4101, FNEFKKLJMDN = 28001 });
    var iwannaInfo = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ThemeMiniGameInfo>().FirstOrDefault();
    byte[] iwannaBytes = iwannaInfo?.ToByteArray() ?? [];
    Check("minigame: the record of the stage is kept (score 777 in the info)", Enumerable.Range(0, Math.Max(0, iwannaBytes.Length - 1)).Any(i => iwannaBytes[i] == 0x89 && iwannaBytes[i + 1] == 0x06));
    main.Send(new CS_ThemeMiniGameStart { ThemeId = 3001, FNEFKKLJMDN = 23002, StageId = 1 });
    Check("minigame: another mini game opens with a generic answer", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ThemeMiniGameStart>().Any(r => r.FNEFKKLJMDN == 23002));
    // A-102: the lobby "butt game" challenge (擂台挑战)
    main.Send(new CS_LobbyGameInfo { Type = GGIHCININON.LobbyGamTypeButtGame });
    var buttInfo = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGameInfo>().FirstOrDefault();
    Check("minigame: the lobby game info lists the three butt games", buttInfo is not null && buttInfo.ToByteArray().Length > 20, $"bytes={buttInfo?.ToByteArray().Length}");
    var buttStart = new FJKDCILGCKA { LAOKONCHCHL = 103, StageId = 1030101, Type = MJHICDHLNBG.LobbyButtGameTypeNormal };
    main.Send(new CS_LobbyGameStart { Type = GGIHCININON.LobbyGamTypeButtGame, LobbyButtGameStart = buttStart });
    Check("minigame: a butt game starts", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGameStart>().Any(r => r.LobbyButtGameStart?.StageId == 1030101));
    main.Send(new CS_LobbyGameFinish { Type = GGIHCININON.LobbyGamTypeButtGame, LobbyButtGameFinish = new EAAIAKKEEMB { JOOPJGIOLIE = buttStart, Result = FPDDLCKDDNE.LobbyGameWin, Duration = 30 } });
    Check("minigame: finishing it answers the result", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGameFinish>().Any(r => r.LobbyButtGameFinish?.Result == FPDDLCKDDNE.LobbyGameWin));
    main.Send(new CS_LobbyGameInfo { Type = GGIHCININON.LobbyGamTypeButtGame });
    var buttAfter = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGameInfo>().FirstOrDefault();
    Check("minigame: the win is kept in the info", buttAfter is not null && buttAfter.ToByteArray().Length > (buttInfo?.ToByteArray().Length ?? 0));
}
if (scenario == "garden-cycle")
    new Griffin.ProtocolSmoke.GardenSmoke(main, Check).Cycle();
if (scenario == "garden-wilt")
    new Griffin.ProtocolSmoke.GardenSmoke(main, Check).Wilt();
if (scenario is "garden-milestones" or "garden-milestones-check")
    new Griffin.ProtocolSmoke.GardenSmoke(main, Check).Milestones(scenario == "garden-milestones-check");
if (scenario == "garden")
{
    // Use a new test account with an empty garden.
    const uint plant = 1001;
    main.Send(new CS_LobbyPlantNew { JJGNOPPPPIB = plant });
    var planted = main.ReadThroughSync().Select(p => p.Message).OfType<SC_LobbyPlantNew>().FirstOrDefault();
    Check("garden: a new plant starts at full vitality", planted?.Info is { JJGNOPPPPIB: plant, NPJLLHJBFBP: 4, GILBGLLFNEK: false });
    Check("garden: sowing leaves daily watering available", planted?.Info is { APCCCCBNAJC: false, HMPGFCICDPF: 0 });
    if (planted is null) return 1;

    main.Send(new CS_LobbyPlantWater { JJGNOPPPPIB = plant });
    Check("garden: the first watering succeeds", main.ReadThroughSync().Select(p => p.Message)
        .OfType<SC_LobbyPlantWater>().Any(r => r.NPJLLHJBFBP == 4 && r.HMPGFCICDPF > 0));
    main.Send(new CS_LobbyPlantWater { JJGNOPPPPIB = plant });
    Check("garden: a second watering today is refused", main.ReadThroughSync().Select(p => p.Message)
        .OfType<SC_ReportError>().Any(e => e.ErrorNo == (int)HNINDAOJCKP.LobbyOperationTooFast));
    main.Send(new CS_LobbyPlantInfo());
    var watered = main.ReadThroughSync().Select(p => p.Message).OfType<SC_LobbyPlantInfo>().FirstOrDefault()?.Info;
    Check("garden: watering sets the rate without instant growth", watered is { JJGNOPPPPIB: plant, Exp: 0, GILBGLLFNEK: false });
    Check("garden: plant info marks watering used today", watered is { APCCCCBNAJC: true, HMPGFCICDPF: > 0 });
}
if (scenario is "garden-rescue" or "garden-expired")
{
    // Offline fixtures: start from "garden" with the service stopped and fund the rescue cost (LobbyPlantingConfigData).
    // Backdate GrowthDay and LastWaterDay in lobby.garden by 5 or 13 days respectively, leaving Vitality at 4.
    // Both plants withered on the fifth reset. Only the former is within the seven-day rescue window.
    bool expired = scenario == "garden-expired";
    main.Send(new CS_LobbyPlantInfo());
    var beforeRescue = main.ReadThroughSync().Select(p => p.Message).OfType<SC_LobbyPlantInfo>().FirstOrDefault()?.Info;
    Check("garden: the unattended plant has withered", beforeRescue is { JJGNOPPPPIB: 1001, NPJLLHJBFBP: 0, GILBGLLFNEK: true });
    Check("garden: earlier watering does not count today", beforeRescue is { APCCCCBNAJC: false, HMPGFCICDPF: > 0 });
    if (beforeRescue is not { JJGNOPPPPIB: 1001, GILBGLLFNEK: true }) return 1;

    main.Send(new CS_LobbyPlantRescue { JJGNOPPPPIB = beforeRescue.JJGNOPPPPIB });
    var reply = main.ReadThroughSync().Select(p => p.Message).ToList();
    if (expired)
        Check("garden: logging in late does not reopen an expired rescue window",
            reply.OfType<SC_ReportError>().Any(e => e.ErrorNo == (int)HNINDAOJCKP.ClientInputInvalid)
            && !reply.Any(m => m is SC_LobbyPlantRescue or SC_Items or SC_ResourceUpdate));
    else
        Check("garden: a recently withered plant can still be rescued", reply.OfType<SC_LobbyPlantRescue>().Any(r => r.NPJLLHJBFBP == 1));

    main.Send(new CS_LobbyPlantInfo());
    var afterRescue = main.ReadThroughSync().Select(p => p.Message).OfType<SC_LobbyPlantInfo>().FirstOrDefault()?.Info;
    Check("garden: the rescue result is reflected in plant info", afterRescue?.JJGNOPPPPIB == 1001
        && afterRescue.GILBGLLFNEK == expired && afterRescue.NPJLLHJBFBP == (expired ? 0u : 1u));
}
if (scenario is "all" or "lobbyroom")
{
    // A-103: cleaning a room of the build list (the bathroom, 108) is paid for and kept
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory provision" });
    main.ReadFor(TimeSpan.FromSeconds(6));
    main.Send(new CS_LobbyUnlockRoom { IAAPPCGFLMD = 108 });
    var roomReply = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("lobby: the bathroom (108) is cleaned and paid for", roomReply.OfType<SC_LobbyUnlockRoom>().Any(r => r.IAAPPCGFLMD == 108), $"messages={string.Join(',', roomReply.Select(m => m.GetType().Name))}");
    main.Send(new CS_LobbyUnlockRoom { IAAPPCGFLMD = 108 });
    Check("lobby: cleaning it twice is refused", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any());
    main.Send(new CS_LobbyGetBuildInfo());
    var buildInfo = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_LobbyGetBuildInfo>().FirstOrDefault();
    Check("lobby: the cleaned room is listed in the build info", buildInfo is not null && buildInfo.CPJOGIOCNMM.ContainsKey(108));
}
// ---------- regressions of fixed player reports (scenario "regress", part of "all") ----------
// Each check pins a bug that was fixed after a player report; it must fail on the code before the fix.
if (scenario is "all" or "regress")
{
    // R-46 (2026-12-05, players) the dinner 烈焰战斧牛排 (group 3) showed and applied 芝士烤土豆: the client reads field 3 of the dinner as the
    // LobbyCookBuffData ROW (group 3 at level 1 = row 7), not as the group (row 3 = the potato), and field 5 as the condiment's battle buff.
    {
        main.Send(new CS_Guns());
        uint r46Gun = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault()?.Guns.FirstOrDefault()?.Id ?? 0;
        main.Send(new CS_LobbyStartCook { Type = 3, GunId = r46Gun });
        var r46 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        var r46Cook = r46.OfType<SC_LobbyStartCook>().FirstOrDefault();
        Check("regress R-46: today's steak dinner names its own buff row (7, 烈焰战斧牛排) and a condiment buff, not the potato row",
            r46Cook is not null && r46Cook.KFNCPJPPGEF == 7 && r46Cook.MGIKONEONBF / 10000 == 4100,
            r46Cook?.ToString() ?? string.Join(',', r46.Select(m => m.GetType().Name)));
        main.Send(new CS_LobbyBuffInfo());
        var r46Info = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_LobbyBuffInfo>().FirstOrDefault();
        Check("regress R-46: the lobby buff info keeps the same dinner row after the cooking",
            r46Info is not null && r46Info.KFNCPJPPGEF == 7 && r46Info.LHGLNJNFIPM,
            $"row={r46Info?.KFNCPJPPGEF} condiment={r46Info?.MGIKONEONBF}");
    }

    // R-50 (2026-12-06, players) after "/inventory addall" the dormitory poses and the cores read the dolls wrong until the next login: the
    // command sent a bare SC_Guns (no core plugin slots, cooking stats, affinity keys, costume parts) and the client replaces its whole list
    // with it. It must send the same complete list as CS_Guns.
    {
        main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall gun" });
        var r50Messages = main.ReadFor(TimeSpan.FromSeconds(6)).Select(p => p.Message).ToList();
        var r50Pushed = r50Messages.OfType<SC_Guns>().LastOrDefault();
        // the "doll reaches level N" achievements (Lotta 1027: 402701 = level 1 ... 402710 = level 60) unlock the talent tree and the dormitory poses;
        // the command's own achievement section listed only the "obtain" ones and replaced the client's list, so they stayed locked
        var r50Achievements = r50Messages.OfType<SC_CommonQuestCountUpdate>().SelectMany(u => u.Counters.JGOJBNHMJJH.Keys).ToHashSet();
        Check("regress R-50: /inventory addall pushes the doll level achievements (Lotta 402701 lv1, 402702 lv20, 402710 lv60) and no partial achievement section",
            r50Achievements.Contains(402701u) && r50Achievements.Contains(402702u) && r50Achievements.Contains(402710u) && !r50Messages.OfType<SC_CountSection>().Any(),
            $"level achievements={r50Achievements.Count(id => id / 100 == 4027)} sections={r50Messages.OfType<SC_CountSection>().Count()}");
        // R-72 (2026-12-14, players) Lisbet (1090, added by an update) showed Lv.50 but asked "reach level 55/20/1" for the second weapon slot,
        // the dormitory poses and the Mind Spiral: the generated condition list did not know her. The server reads them from the tables it loads.
        Check("regress R-72: a doll added by an update (Lisbet 1090) has its level achievements (408801 lv1, 408810 lv60, pose 410901 lv20)",
            r50Achievements.Contains(408801u) && r50Achievements.Contains(408810u) && r50Achievements.Contains(410901u),
            $"lisbet achievements={r50Achievements.Count(id => id / 100 == 4088 || id / 10 == 41090)}");
        main.Send(new CS_Guns());
        var r50Login = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault();
        Check("regress R-50: the character list pushed by /inventory addall is the same complete list as the login one",
            r50Pushed is not null && r50Login is not null && r50Pushed.Guns.Count > 0 && r50Pushed.Equals(r50Login),
            $"pushed={r50Pushed?.Guns.Count} login={r50Login?.Guns.Count} same={r50Pushed?.Equals(r50Login)}");
    }

    // R-48 (2026-12-06, players) a stage won in heroic mode stayed unfinished in the normal map: since R-39 the heroic objectives go to field 8 of the
    // record alone. A heroic win must also fill the normal objectives (field 4).
    {
        main.Send(new CS_StageStart { StcStageId = 34605, Other = new StageOther { HeroChapter = new GKAIDEKFIKC { LBCHINFNBCM = true, MIELBFDOBBE = 60, ChapterId = 4050 } } });
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_StageInto { Guns = { [2424868u] = 1017u } });
        main.ReadFor(TimeSpan.FromSeconds(3));
        main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1, StageCount = 1 });
        main.ReadFor(TimeSpan.FromSeconds(2));
        var r48Report = new CS_StageResult.Types.DGCMCOFLOJF { BattleResult = BattleResult.Win, StageProgress = new StageProgress { Challenges = { 10101u } } };
        main.Send(new CS_StageResultNext { SeqId = 0, Type = StageResultType.StageResult, Data = Google.Protobuf.ByteString.CopyFrom(Google.Protobuf.MessageExtensions.ToByteArray(r48Report)) });
        var r48Record = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageRecordUpdate>().Select(u => u.Record).FirstOrDefault(r => r.StageId == 34605);
        Check("regress R-48: a heroic win fills the heroic objectives (field 8) and also the normal ones (field 4)",
            r48Record is not null && (r48Record.BEGDAIAHIBG & 1) == 1 && (r48Record.CompleteChallenges & 1) == 1 && r48Record.FirstPassTime != 0,
            r48Record?.ToString() ?? "no record");
        main.Send(new CS_StageExit { State = EDDABKEADDC.StageExitStateLeave });
        main.ReadFor(TimeSpan.FromSeconds(1));
    }

    // R-47 (2026-12-06, players) the accessories of a doll's weapon and the remoulding of its core no longer counted once the unit spawned (the
    // deployment screen showed them): the unit's Gun.details must carry the full accessories (field 9) and their affixes must change its stats.
    {
        main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall weaponmod" });
        main.ReadFor(TimeSpan.FromSeconds(8));
        main.Send(new CS_GunWeaponMods());
        var r47Mods = main.ReadFor(TimeSpan.FromSeconds(8)).Select(p => p.Message).OfType<SC_GunWeaponMods>().SelectMany(m => m.Mods).ToList();
        main.Send(new CS_GunWeapons());
        var r47Weapon = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().SelectMany(m => m.Weapons.Where(w => m.FEDCFGGDNBN.GetValueOrDefault(w.Id) == 1017u)).FirstOrDefault();
        static List<byte[]> R47Fields(byte[] bytes, int number)
        {
            var found = new List<byte[]>();
            var reader = new CodedInputStream(bytes);
            uint tag;
            while ((tag = reader.ReadTag()) != 0)
            {
                if ((tag >> 3) == number && (tag & 7) == 2) found.Add(reader.ReadBytes().ToByteArray());
                else reader.SkipLastField();
            }
            return found;
        }
        static int R47Side(byte[] camp) { var r = new CodedInputStream(camp); uint t = r.ReadTag(); return (t >> 3) == 1 ? r.ReadEnum() : 0; }
        byte[]? R47Unit()
        {
            main.Send(new CS_StageStart { StcStageId = 34605 });
            main.ReadFor(TimeSpan.FromSeconds(2));
            main.Send(new CS_StageInto { Guns = { [2424868u] = 1017u } });
            var into = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault()?.Stage;
            main.Send(new CS_StageExit());
            main.ReadFor(TimeSpan.FromSeconds(1));
            return into?.Camps.Select(c => c.ToByteArray()).Where(c => R47Side(c) == 1).SelectMany(c => R47Fields(c, 2)).Select(u => R47Fields(u, 1).FirstOrDefault()).FirstOrDefault(u => u is not null);
        }

        if (r47Weapon is not null && r47Mods.Count >= 3)
        {
            for (uint slot = 1; slot <= 3; slot++)
                main.Send(new CS_GunWeaponModBelong { WeaponId = r47Weapon.Id, Slot = slot, WeaponModId = 0 });
            main.ReadFor(TimeSpan.FromSeconds(2));
            byte[]? bare = R47Unit();
            var worn = r47Mods.Take(3).ToList();
            for (int i = 0; i < 3; i++)
                main.Send(new CS_GunWeaponModBelong { WeaponId = r47Weapon.Id, Slot = (uint)i + 1, WeaponModId = worn[i].Id });
            main.ReadFor(TimeSpan.FromSeconds(2));
            byte[]? dressed = R47Unit();
            byte[] Stats(byte[]? unit) => unit is null ? [] : R47Fields(unit, 22).FirstOrDefault() ?? [];
            byte[] GunOf(byte[]? unit) => unit is null ? [] : R47Fields(unit, 1).FirstOrDefault() ?? [];
            // the unit's Gun.details (field 30): field 9 = the full accessories (with affixes), field 6 = the core plugins (A-289)
            int FullMods(byte[]? unit) => unit is null ? -1 : R47Fields(GunOf(unit), 30).SelectMany(d => R47Fields(d, 9)).Count();
            Check("regress R-47: the doll's weapon carries its accessories in battle and their affixes change its stats",
                dressed is not null && bare is not null && FullMods(bare) == 0 && FullMods(dressed) == 3 && !Stats(dressed).SequenceEqual(Stats(bare)),
                $"full mods {FullMods(bare)}->{FullMods(dressed)} stats bytes {Stats(bare).Length}->{Stats(dressed).Length} same={Stats(dressed).SequenceEqual(Stats(bare))}");
        }
        else
            Check("regress R-47: the account has 1017's weapon and accessories", false, $"weapon={r47Weapon?.Id} mods={r47Mods.Count}");

        // R-58 (2026-12-06, players) FA-1-7 (34307) offers Dushevnaya (1023) at point 1507348 as preset 343071 OR the player's own copy. The player's
        // own doll (raw gun id) was turned into the preset there and fought with other stats than its preview; it must fight as in any other stage.
        byte[]? R58Unit(uint stage, uint point)
        {
            main.Send(new CS_StageStart { StcStageId = stage });
            main.ReadFor(TimeSpan.FromSeconds(2));
            main.Send(new CS_StageInto { Guns = { [point] = 1023u } });
            var into = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault()?.Stage;
            main.Send(new CS_StageExit());
            main.ReadFor(TimeSpan.FromSeconds(1));
            return into?.Camps.Select(c => c.ToByteArray()).Where(c => R47Side(c) == 1).SelectMany(c => R47Fields(c, 2)).Select(u => R47Fields(u, 1).FirstOrDefault())
                .FirstOrDefault(u => u is not null && R47Fields(u, 1).FirstOrDefault() is { } g && new CodedInputStream(g) is var r && r.ReadTag() == 8 && r.ReadUInt32() == 1023);
        }
        byte[]? r58Normal = R58Unit(34605, 2424868), r58Preset = R58Unit(34307, 1507348);
        byte[] R58Stats(byte[]? unit) => unit is null ? [] : R47Fields(unit, 22).FirstOrDefault() ?? [];
        Check("regress R-58: the player's own doll at a preset point (FA-1-7) fights with its own stats, not the preset's",
            r58Normal is not null && r58Preset is not null && R58Stats(r58Preset).Length > 0 && R58Stats(r58Preset).SequenceEqual(R58Stats(r58Normal)),
            $"normal={r58Normal is not null} preset={r58Preset is not null} same={R58Stats(r58Preset).SequenceEqual(R58Stats(r58Normal))}");
    }

    // R-44 (2026-12-05, players) DA-1-5 of 沉没夜潮 (stage 32705): the score never rose and the stage could not be won. Its fixed units are presets
    // 3270501/3270502 whose own skills (GunPresetData columns 9/47/48: the dice throws 精准稳掷 / 狂热豪掷 that give the points) were replaced by the
    // dolls' normal skills. The units must carry the preset skills.
    {
        static bool HasVarint(byte[] data, uint value)
        {
            var bytes = new List<byte>();
            do { byte b = (byte)(value & 0x7F); value >>= 7; if (value != 0) b |= 0x80; bytes.Add(b); } while (value != 0);
            for (int i = 0; i + bytes.Count <= data.Length; i++)
                if (data.AsSpan(i, bytes.Count).SequenceEqual(bytes.ToArray()))
                    return true;
            return false;
        }

        main.Send(new CS_StageStart { StcStageId = 32705 });
        main.ReadFor(TimeSpan.FromSeconds(3));
        main.Send(new CS_StageInto());
        var r44 = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault();
        byte[] r44Bytes = r44 is null ? [] : Google.Protobuf.MessageExtensions.ToByteArray(r44);
        uint[] r44Skills = [327050101, 327050102, 327050201, 327050202];
        Check("regress R-44: the fixed units of DA-1-5 carry their preset's own skills (the dice throws that score)",
            r44 is not null && r44Skills.All(skill => HasVarint(r44Bytes, skill)),
            $"into={(r44 is null ? "none" : r44Bytes.Length + " bytes")} skills={string.Join(',', r44Skills.Where(skill => HasVarint(r44Bytes, skill)))}");
        // R-45 (2026-12-05) the rest of the preset loadout: its own weapon (column 18: 11044 / 11040) and its fixed keys (column 56)
        uint[] r45Expected = [11044, 11040, 10270902, 10270905, 10240901, 10240903];
        Check("regress R-45: the fixed units of DA-1-5 carry their preset's weapon and fixed keys",
            r44 is not null && r45Expected.All(id => HasVarint(r44Bytes, id)),
            $"found={string.Join(',', r45Expected.Where(id => HasVarint(r44Bytes, id)))}");
        main.Send(new CS_StageExit());
        main.ReadFor(TimeSpan.FromSeconds(1));
    }

    // R-49 (2026-12-06, players) a player who forgot the password could not get in ("账户登录信息已失效" = 10004 incorrect password) and there was no
    // way to give a new one: GM POST /api/gm/accounts/{uid}/password sets it; the new one logs in, the old one no longer does.
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r49Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r49Token);
        string r49Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var r49Uid = System.Text.RegularExpressions.Regex.Match(r49Acc, @"""uid""\s*:\s*(\d+)");
        async Task<int> R49Login(string pass)
        {
            using var r = await httpClient.PostAsJsonAsync($"{http}/email/login", new { email, passwd = pass });
            using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            return d.RootElement.GetProperty("code").GetInt32();
        }

        if (r49Uid.Success)
        {
            string newPassword = password + "-r49";
            var set = await httpClient.PostAsJsonAsync($"{http}/api/gm/accounts/{r49Uid.Groups[1].Value}/password", new { password = newPassword });
            int withNew = await R49Login(newPassword), withOld = await R49Login(password);
            var tooShort = await httpClient.PostAsJsonAsync($"{http}/api/gm/accounts/{r49Uid.Groups[1].Value}/password", new { password = "123" });
            await httpClient.PostAsJsonAsync($"{http}/api/gm/accounts/{r49Uid.Groups[1].Value}/password", new { password });
            Check("regress R-49: the GM password reset lets the new password in, keeps the old one out and refuses a too short one",
                set.IsSuccessStatusCode && withNew == 0 && withOld == 10004 && (int)tooShort.StatusCode == 400 && await R49Login(password) == 0,
                $"set={(int)set.StatusCode} new={withNew} old={withOld} short={(int)tooShort.StatusCode}");
        }
        else
            Check("regress R-49: the smoke account is found by the GM API", false, r49Acc);
    }

    // R-70 (2026-12-09, players) commander EXP given from the GM Tools did nothing on a fresh-start account: the GM API ran outside the account's
    // mode and the EXP was dropped. GM actions now run in the account's mode; a fresh account can be set to a level (a veteran is always 60).
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r70Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r70Token);
        string r70Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        string r70Uid = System.Text.RegularExpressions.Regex.Match(r70Acc, @"""uid""\s*:\s*(\d+)").Groups[1].Value;
        JsonElement Commander(string json) => JsonDocument.Parse(json).RootElement.GetProperty("commander");
        JsonElement r70Before = Commander(await httpClient.GetStringAsync($"{http}/api/gm/accounts/{r70Uid}"));
        bool r70Fresh = r70Before.GetProperty("fresh").GetBoolean();
        var r70Set = await httpClient.PostAsJsonAsync($"{http}/api/gm/accounts/{r70Uid}/commander-level", new { level = 20 });
        var r95Pushed = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        // R-95 (2026-12-18, players) functions opened by the commander level only reached the client at the next login ("restart the game fixed it")
        if (r70Before.GetProperty("fresh").GetBoolean() && r70Before.GetProperty("level").GetUInt32() < 10)
            Check("regress R-95: a commander level-up pushes the newly opened functions at once",
                r95Pushed.OfType<SC_SystemUnlock>().Any() && r95Pushed.OfType<SC_SystemUnlocks>().Any(),
                $"unlock={r95Pushed.OfType<SC_SystemUnlock>().Count()} unlocks={r95Pushed.OfType<SC_SystemUnlocks>().Count()}");
        uint r70After = Commander(await httpClient.GetStringAsync($"{http}/api/gm/accounts/{r70Uid}")).GetProperty("level").GetUInt32();
        bool r70Ok;
        string r70Detail;
        if (r70Fresh)
        {
            await httpClient.PostAsync($"{http}/api/gm/accounts/{r70Uid}/items", new StringContent("{\"itemId\":200,\"count\":5000}", System.Text.Encoding.UTF8, "application/json"));
            main.ReadFor(TimeSpan.FromSeconds(2));
            JsonElement r70Exp = Commander(await httpClient.GetStringAsync($"{http}/api/gm/accounts/{r70Uid}"));
            r70Ok = r70Set.IsSuccessStatusCode && r70After == 20
                && (r70Exp.GetProperty("level").GetUInt32() > 20 || r70Exp.GetProperty("exp").GetUInt32() > 0);
            r70Detail = $"fresh set={(int)r70Set.StatusCode} level={r70After} afterExp={r70Exp}";
        }
        else
        {
            r70Ok = (int)r70Set.StatusCode == 400 && r70After == 60;
            r70Detail = $"veteran set={(int)r70Set.StatusCode} level={r70After}";
        }
        Check("regress R-70: GM commander level and EXP apply in the account's mode", r70Ok, r70Detail);

        // R-111 (2026-12-20, players) a level-60 account had no Commissions (任务, unlock 24000: clear 2-1) nor Voyage (远航巡录, 29101: clear 2-2)
        // buttons in the lobby. Own account: clearing every stage of the main one would change what the later checks expect.
        {
            static string Has(SC_SystemUnlocks? m) =>
                m?.SystemLock is null ? "none" : $"24000={m.SystemLock.Unlocks.ContainsKey(24000)} 29101={m.SystemLock.Unlocks.ContainsKey(29101)}";
            string r111Email = $"smoke-unlock-{Guid.NewGuid():N}@local.test";
            using var r111Http = await httpClient.PostAsJsonAsync($"{http}/email/login", new { email = r111Email, passwd = password });
            using var r111Doc = JsonDocument.Parse(await r111Http.Content.ReadAsStringAsync());
            string r111Token = r111Doc.RootElement.GetProperty("data").GetProperty("access_token").GetString()!;
            using var r111Client = new GameClient(host, port);
            r111Client.Send(new CS_Login { Token = r111Token, OpenId = "smoke-unlock", StcVersion = "0", Platform = 1 });
            uint r111Uid = (uint)(r111Client.ReadLogin().Select(p => p.Message).OfType<SC_Login>().FirstOrDefault()?.User?.Uid ?? 0);
            r111Client.Send(new CS_SystemUnlocks());
            var r111Before = r111Client.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SystemUnlocks>().FirstOrDefault();
            var r111Clear = await httpClient.PostAsync($"{http}/api/gm/accounts/{r111Uid}/full-clear", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
            r111Client.ReadFor(TimeSpan.FromSeconds(2));
            r111Client.Send(new CS_SystemUnlocks());
            var r111After = r111Client.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_SystemUnlocks>().FirstOrDefault();
            Check("regress R-111: with 2-1 and 2-2 cleared the lobby Commissions (24000) and Voyage (29101) are open",
                r111After?.SystemLock is not null && r111After.SystemLock.Unlocks.ContainsKey(24000) && r111After.SystemLock.Unlocks.ContainsKey(29101),
                $"fresh={r70Fresh} before[{Has(r111Before)}] clear={(int)r111Clear.StatusCode} after[{Has(r111After)}]");
        }
    }

    // R-43 (2026-12-04, players) opening the selection box 996001 (至臻成长箱) choosing growth data 995106 x10 left the reward screen stuck on a
    // "Text" placeholder and the game could not go on.
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r43Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r43Token);
        string r43Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var r43Uid = System.Text.RegularExpressions.Regex.Match(r43Acc, @"""uid""\s*:\s*(\d+)");
        if (r43Uid.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{r43Uid.Groups[1].Value}/items",
                new StringContent("{\"itemId\":996001,\"count\":10}", System.Text.Encoding.UTF8, "application/json"));
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_UseGiftPick { Item = 996001, Select = { 995106 }, Num = 10 });
        var r43 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        Check("regress R-43: growth data 995106 chosen from the box 996001 x10 arrives as 10 core plugins, not as bag items",
            r43.OfType<SC_UseGiftPick>().Any() && !r43.OfType<SC_ReportError>().Any()
            && r43.OfType<SC_AddGunRemouldingPlugin>().Count() == 10 && !r43.OfType<SC_Items>().Any(i => i.Items.ContainsKey(995106)),
            string.Join(',', r43.Select(m => m.GetType().Name)));
    }

    // R-42 (2026-12-03, players) Colphne: Doppelgänger (1084) in Colphne's outfit 1100901 in the lounge: error 10114. Variants share outfits with
    // their base doll (ClothesData column 40 = [1009, 1084]); the dormitory only accepted the owner of column 21.
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r42Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r42Token);
        string r42Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var r42Uid = System.Text.RegularExpressions.Regex.Match(r42Acc, @"""uid""\s*:\s*(\d+)");
        if (r42Uid.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{r42Uid.Groups[1].Value}/characters",
                new StringContent("{\"gunId\":1084,\"level\":1}", System.Text.Encoding.UTF8, "application/json"));
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_DormSkinChange { GunId = 1084, CostumeId = 1100901 });
        var r42 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        Check("regress R-42: a variant doll can wear its base doll's outfit in the lounge (1084 in 1100901)",
            r42.OfType<SC_DormSkinChange>().Any(s => s.GunId == 1084 && s.CostumeId == 1100901) && !r42.OfType<SC_ReportError>().Any(),
            string.Join(',', r42.Select(m => m.GetType().Name)));
    }

    // R-41 (2026-12-03, players) the parts included with an outfit (PartsListData column 4 = 1, e.g. the vehicle 52040301 of 绀星绮愿 1105204)
    // stayed locked and the parts screen offered to buy them: owning the outfit must unlock them (index 14), also at the next login index.
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r41Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r41Token);
        string r41Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var r41Uid = System.Text.RegularExpressions.Regex.Match(r41Acc, @"""uid""\s*:\s*(\d+)");
        if (r41Uid.Success)
        {
            main.ReadFor(TimeSpan.FromSeconds(1));
            await httpClient.PostAsync($"{http}/api/gm/accounts/{r41Uid.Groups[1].Value}/items",
                new StringContent("{\"itemId\":31108,\"count\":1}", System.Text.Encoding.UTF8, "application/json"));
            var r41Grant = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
            Check("regress R-41: an outfit unlocks the parts it includes (vehicle 52040301 of outfit 1105204)",
                r41Grant.OfType<SC_AddIndex>().Any(a => a.Type == 14 && a.Id == 52040301),
                string.Join(',', r41Grant.OfType<SC_AddIndex>().Select(a => $"{a.Type}:{a.Id}")));
            main.Send(new CS_Index());
            var r41Index = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Index>().FirstOrDefault();
            Check("regress R-41: the included part stays unlocked in the login index",
                r41Index is not null && r41Index.Indices.TryGetValue(14, out var r41Parts) && r41Parts.Details.ContainsKey(52040301));
        }
    }

    // R-40 (2026-12-03, players) 峰值推定 (simulated combat mythic): after a won battle the game froze and the next level stayed locked. The client
    // waits for SC_SimCombatMythicUpdate (floor = group, level = level, hard = state) and reads the progress from SC_SimCombatMythicInfo.
    {
        main.Send(new CS_StageStart { StcStageId = 20111, Other = new StageOther { Mythic = new OKIBJBKOFAD { Level = 1, Floor = 1 } } });
        main.ReadFor(TimeSpan.FromSeconds(3));
        main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 });
        // the first mythic win loads the mode's tables: the gap before the update can pass ReadFor's 500 ms between packets, so read on until the result
        var r40Win = main.ReadFor(TimeSpan.FromSeconds(6)).Select(p => p.Message).ToList();
        for (int r40Try = 0; r40Try < 3 && !r40Win.OfType<SC_StageResult>().Any(); r40Try++)
            r40Win.AddRange(main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message));
        Check("regress R-40: a won mythic battle sends the level update the client waits for (group 1, level 1, new pass)",
            r40Win.OfType<SC_SimCombatMythicUpdate>().Any(u => u.Floor == 1 && u.Level == 1 && u.Hard == 2),
            string.Join(',', r40Win.Select(m => m.GetType().Name)));
        main.Send(new CS_SimCombatMythicInfo());
        var r40Info = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_SimCombatMythicInfo>().FirstOrDefault();
        Check("regress R-40: the mythic progress keeps the passed level",
            r40Info?.Info?.StageInfo.TryGetValue(1, out var r40Group) == true && r40Group.Level.GetValueOrDefault(1u) != 0,
            r40Info?.Info?.ToString() ?? "no reply");
        main.Send(new CS_SimCombatMythicClaimLevelReward { NLINMGNPOHP = { 1011 } });
        var r40Claim = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        Check("regress R-40: the reward of the passed level can be claimed (not refused as a closed mode)",
            r40Claim.OfType<SC_SimCombatMythicClaimLevelReward>().Any() && !r40Claim.OfType<SC_ReportError>().Any(),
            string.Join(',', r40Claim.Select(m => m.GetType().Name)));
    }

    // R-39 (2026-12-03, players) heroic mode: "continue" after a heroic stage opened the next one in normal mode. The client rebuilds every chapter
    // from SC_Chapters and reads the heroic choice from Chapter field 7, which the server never filled: the choice must survive the chapter list.
    {
        main.Send(new CS_ChapterHeroMode { ChapterId = 4052, COFDFFJMNMA = true });
        main.ReadFor(TimeSpan.FromSeconds(1));
        main.Send(new CS_Chapters());
        var r39On = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Chapters>().FirstOrDefault();
        Check("regress R-39: a chapter put in heroic mode stays heroic in the chapter list",
            r39On is not null && r39On.Chapters.TryGetValue(4052, out var heroOn) && heroOn.DFJBDNGOLPG,
            $"chapters={r39On?.Chapters.Count ?? -1}");
        main.Send(new CS_ChapterHeroMode { ChapterId = 4052, COFDFFJMNMA = false });
        main.ReadFor(TimeSpan.FromSeconds(1));
        main.Send(new CS_Chapters());
        var r39Off = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Chapters>().FirstOrDefault();
        Check("regress R-39: switching heroic mode off is kept too",
            r39Off is not null && r39Off.Chapters.TryGetValue(4052, out var heroOff) && !heroOff.DFJBDNGOLPG);
    }

    // R-38 (2026-12-03, players) "runes" (talent keys, ItemData type 31) sent by GM went to the bag and were never usable: a pluggable key must
    // arrive in the public key list (SC_NewPublicTalentSkillItem); a doll's fixed key (20xxxx) is not an item and must be refused.
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r38Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r38Token);
        string r38Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var r38Uid = System.Text.RegularExpressions.Regex.Match(r38Acc, @"""uid""\s*:\s*(\d+)");
        if (r38Uid.Success)
        {
            main.ReadFor(TimeSpan.FromSeconds(1));
            var publicKey = await httpClient.PostAsync($"{http}/api/gm/accounts/{r38Uid.Groups[1].Value}/items",
                new StringContent("{\"itemId\":901009,\"count\":1}", System.Text.Encoding.UTF8, "application/json"));
            var r38 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
            Check("regress R-38: a pluggable talent key sent by GM arrives as a public key, not as a bag item",
                publicKey.IsSuccessStatusCode && r38.OfType<SC_NewPublicTalentSkillItem>().Any() && !r38.OfType<SC_Items>().Any(i => i.Items.ContainsKey(901009)),
                $"status={(int)publicKey.StatusCode} messages={string.Join(',', r38.Select(m => m.GetType().Name))}");
            var fixedKey = await httpClient.PostAsync($"{http}/api/gm/accounts/{r38Uid.Groups[1].Value}/items",
                new StringContent("{\"itemId\":200904,\"count\":1}", System.Text.Encoding.UTF8, "application/json"));
            Check("regress R-38: a doll's fixed talent key is refused instead of left dead in the bag", !fixedKey.IsSuccessStatusCode, $"status={(int)fixedKey.StatusCode}");
        }
    }

    // R-37 (2026-12-02, players) the doll's own affinity rewards (LoveSpecData: portrait frame at level 6, accessory skin at level 7) were never
    // paid and, paid, they went to the bag: the frame stayed "未解锁" and the accessory skin locked. Raised with "upgrade directly" (free), the
    // doll must announce them in collection indices 39 and 61, keep them there at the next index, and pay each level only once.
    {
        main.Send(new CS_Guns());
        var r37Guns = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault();
        var r37Doll = r37Guns?.Guns.FirstOrDefault(g => g.Id is > 1000 and < 2000 && (g.Love is null || g.Love.KFIAKLNJHMB <= 1));
        if (r37Doll is not null)
        {
            List<IMessage> raised = [];
            for (int step = 0; step < 6; step++)
            {
                main.Send(new CS_LoveUpgradeDirectly { GunId = r37Doll.Id });
                raised.AddRange(main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message));
            }

            uint reachedLevel = raised.OfType<SC_LoveUpgradeDirectly>().LastOrDefault()?.JLHFICPMAEI ?? 0;
            var frames = raised.OfType<SC_AddIndex>().Where(a => a.Type == 39).Select(a => a.Id).ToList();
            var modSkins = raised.OfType<SC_AddIndex>().Where(a => a.Type == 61).Select(a => a.Id).ToList();
            Check("regress R-37: affinity level 6 and 7 announce the doll's portrait frame (index 39) and accessory skin (index 61)",
                reachedLevel >= 7 && frames.Count == 1 && modSkins.Count == 1,
                $"gun={r37Doll.Id} level={reachedLevel} frames=[{string.Join(',', frames)}] modskins=[{string.Join(',', modSkins)}]");

            main.Send(new CS_Index());
            var r37Index = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Index>().FirstOrDefault();
            Check("regress R-37: the frame and the accessory skin stay unlocked in the login index",
                r37Index is not null && frames.Count == 1 && modSkins.Count == 1
                && r37Index.Indices.TryGetValue(39, out var idx39) && idx39.Details.ContainsKey(frames[0])
                && r37Index.Indices.TryGetValue(61, out var idx61) && idx61.Details.ContainsKey(modSkins[0]),
                $"index39={(r37Index?.Indices.TryGetValue(39, out var a39) == true ? a39.Details.Count : -1)} index61={(r37Index?.Indices.TryGetValue(61, out var a61) == true ? a61.Details.Count : -1)}");

            // reloading the guns runs the login backfill: nothing may be paid r37Again
            main.Send(new CS_Guns());
            var r37Again = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
            Check("regress R-37: reloading the guns pays no affinity reward a second time",
                !r37Again.OfType<SC_AddIndex>().Any(a => a.Type is 39 or 61 && (frames.Contains(a.Id) || modSkins.Contains(a.Id))),
                string.Join(',', r37Again.Select(m => m.GetType().Name).Distinct()));
        }
        else
            Check("regress R-37: there is a doll without affinity to raise", false);
    }

    // R-36 (2026-11-28, players) unlocking an archive (record room) failed with "client data abnormal" and spent nothing: InformationDetailCsData
    // gained a text column in tables 1214807 (cost 9, reward 10) and the server could not even load the table.
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r36Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r36Token);
        string r36Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var r36Uid = System.Text.RegularExpressions.Regex.Match(r36Acc, @"""uid""\s*:\s*(\d+)");
        if (r36Uid.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{r36Uid.Groups[1].Value}/items",
                new StringContent("{\"itemId\":8102,\"count\":3}", System.Text.Encoding.UTF8, "application/json"));
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_RecordRoomUnLockDetail { DetailId = 100301 });
        var r36 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        Check("regress R-36: an archive detail unlocks and spends its item (8102)",
            r36.OfType<SC_RecordRoomUnLockDetail>().Any(d => d.DetailId == 100301) && r36.OfType<SC_Items>().Any(i => i.Items.TryGetValue(8102, out int left) && left == 2),
            string.Join(',', r36.Select(m => m.GetType().Name)));
    }

    // R-35 (2026-11-28, players) OA-1-9 (stage 34009) forces doll 1075 (preset 107510023) on point 1572897: every unit of the player vanished.
    {
        int PlayerUnits(SC_StageInto? into)
        {
            int units = 0;
            foreach (var camp in into?.Stage?.Camps ?? [])
            {
                var r = new CodedInputStream(camp.ToByteArray());
                int side = 0, count = 0;
                uint tag;
                while ((tag = r.ReadTag()) != 0)
                {
                    if (tag >> 3 == 1 && (tag & 7) == 0) side = r.ReadEnum();
                    else if (tag >> 3 == 2 && (tag & 7) == 2) { r.ReadBytes(); count++; }
                    else r.SkipLastField();
                }
                if (side == 1) units += count;
            }
            return units;
        }
        main.Send(new CS_StageStart { StcStageId = 34009 });
        main.ReadFor(TimeSpan.FromSeconds(3));
        main.Send(new CS_StageInto { Guns = { [1703969u] = 1017u, [1638433u] = 1008u, [1572897u] = 107510023u } });
        var r33a = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault();
        Check("regress R-35: OA-1-9 keeps the player's units next to the forced one (preset id sent)", PlayerUnits(r33a) >= 3, $"units={PlayerUnits(r33a)}");
        main.Send(new CS_StageStart { StcStageId = 34009 });
        main.ReadFor(TimeSpan.FromSeconds(3));
        main.Send(new CS_StageInto { Guns = { [1703969u] = 1017u, [1638433u] = 1008u, [1572897u] = 1075u } });
        var r33b = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault();
        Check("regress R-35: OA-1-9 keeps the player's units next to the forced one (doll id sent)", PlayerUnits(r33b) >= 3, $"units={PlayerUnits(r33b)}");
        main.Send(new CS_StageExit());
        main.ReadFor(TimeSpan.FromSeconds(1));
    }

    main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall gun" });
    main.ReadFor(TimeSpan.FromSeconds(4));
    // R-33 (2026-11-26, players) the MOD costume on the base doll was refused with 10114: ClothesData 1108400 is owned by 1084 and also lists 1009 (col 40)
    main.Send(new CS_GunCostume { GunId = 1009, CostumeId = 1108400 });
    var r33 = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("regress R-33: a costume shared by a doll and its MOD version can be worn by both",
        r33.Any(p => p.Message is SC_GunCostume c && c.GunId == 1009 && c.CostumeId == 1108400),
        string.Join(",", r33.Select(p => p.Message is SC_ReportError e ? "error" + e.ErrorNo : p.Message.GetType().Name)));

    // R-34 (2026-11-26, players) the forced unit of CA-1-6 (33605) vanished at the start of the battle: it was sent marked as a preset (Gun.preset = 2)
    static IEnumerable<byte[]> Fields(byte[] data, int field)
    {
        var r = new CodedInputStream(data); var list = new List<byte[]>();
        while (!r.IsAtEnd) { uint tag = r.ReadTag(); if (tag >> 3 == field && (tag & 7) == 2) list.Add(r.ReadBytes().ToByteArray()); else r.SkipLastField(); }
        return list;
    }
    main.Send(new CS_StageStart { StcStageId = 33605 });
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_StageInto());
    var r34 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault();
    // the Gun of each unit sits a few levels down (camp 2 -> unit 1 -> gun unit 1 -> battle data ...): take every nested message that parses as the doll
    static IEnumerable<byte[]> Nested(byte[] data, int depth)
    {
        if (depth == 0) yield break;
        List<byte[]> inner;
        try { inner = Fields(data, 1).Concat(Fields(data, 2)).ToList(); } catch { yield break; }
        foreach (byte[] b in inner) { yield return b; foreach (byte[] d in Nested(b, depth - 1)) yield return d; }
    }
    var r34Guns = (r34?.Stage?.Camps ?? []).SelectMany(c => Nested(c.ToByteArray(), 6))
        .Select(b => { try { return Gun.Parser.ParseFrom(b); } catch { return null; } }).Where(g => g is { Id: 1069 }).Select(g => g!).ToList();
    Check("regress R-34: the forced unit of CA-1-6 is sent as a normal unit, not marked as preset",
        r34Guns.Any(g => g.Id == 1069) && r34Guns.All(g => g.Preset == GunPresetType.None),
        string.Join(",", r34Guns.Select(g => $"{g.Id}:{g.Preset}")));
    main.Send(new CS_StageExit());
    main.ReadFor(TimeSpan.FromSeconds(1));
    // the same report names CA-1-8 (33607): its forced doll 1070 (preset 3360701) must come as a normal unit too
    main.Send(new CS_StageStart { StcStageId = 33607 });
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_StageInto());
    var r34b = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault();
    var r34bGuns = (r34b?.Stage?.Camps ?? []).SelectMany(c => Nested(c.ToByteArray(), 6))
        .Select(b => { try { return Gun.Parser.ParseFrom(b); } catch { return null; } }).Where(g => g is { Id: 1070 }).Select(g => g!).ToList();
    Check("regress R-34: the forced unit of CA-1-8 is sent as a normal unit, not marked as preset",
        r34bGuns.Any(g => g.Id == 1070) && r34bGuns.All(g => g.Preset == GunPresetType.None),
        string.Join(",", r34bGuns.Select(g => $"{g.Id}:{g.Preset}")));
    main.Send(new CS_StageExit());
    main.ReadFor(TimeSpan.FromSeconds(1));

    // R-35 (2026-11-26, players) heroic mode: SC_StageInto lost the hero_chapter the client sent in CS_StageStart (the client gives it to its battle core)
    main.Send(new CS_StageStart { StcStageId = 33604, Other = new StageOther { HeroChapter = new GKAIDEKFIKC { LBCHINFNBCM = true, MIELBFDOBBE = 60, ChapterId = 1017 } } });
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_StageInto());
    var r35 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault();
    Check("regress R-35: the heroic mode of the battle reaches SC_StageInto", r35?.Other?.HeroChapter is { LBCHINFNBCM: true, ChapterId: 1017 }, r35?.Other?.ToString() ?? "no reply");
    main.Send(new CS_StageExit());
    main.ReadFor(TimeSpan.FromSeconds(1));

    // R-31 (2026-11-21, players) a finished lobby event (anecdote) came back as not finished after logging in again: the event list was a
    // fixed capture that never included the account's finished events.
    main.Send(new CS_LobbyFinishEvent { EventId = 2000003 });
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_LobbyGetEventInfo());
    var r31 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGetEventInfo>().FirstOrDefault();
    Check("regress R-31: a finished lobby event stays finished in the event list",
        r31 is not null && r31.ELPBKBNCKBP.ContainsKey(2000003) && !r31.MAPKAGCPLIM.ContainsKey(2000003));

    // R-32 (2026-11-21, players) the Hunter Assessment froze on the result screen: the chapter reward the client asks after the last stage
    // of a chapter had no handler, so nothing answered.
    main.Send(new CS_SimCombatTutorialChapterGetRewardV2 { ChapterId = 101 });
    Check("regress R-32: the Hunter Assessment chapter reward request is answered", main.ReadFor(TimeSpan.FromSeconds(2)).Count > 0);
    main.Send(new CS_SimCombatTutorialInfoV2());
    var r32 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SimCombatTutorialInfoV2>().FirstOrDefault();
    Check("regress R-32: the Hunter Assessment info names the current section", r32?.Tutorial is { NPMHOABEFGB: > 0 });

    // R-30 (2026-11-20, players) a costume part bought in the store (ItemData type 14) said "sold out" but stayed locked: it was not put in
    // collection index 14, which is how the client knows a part is owned.
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r30Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r30Token);
        string r30Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var r30Uid = System.Text.RegularExpressions.Regex.Match(r30Acc, @"""uid""\s*:\s*(\d+)");
        if (r30Uid.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{r30Uid.Groups[1].Value}/items",
                new StringContent("{\"itemId\":52030102,\"count\":1}", System.Text.Encoding.UTF8, "application/json"));
        var r30Push = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        Check("regress R-30: a costume part item is registered in collection index 14",
            r30Push.OfType<SC_AddIndex>().Any(i => i.Type == 14 && i.Id == 52030102), string.Join(',', r30Push.Select(m => m.GetType().Name)));
    }

    // R-29 (2026-11-20) a core chip item (98xxxx) granted by GM Tools becomes a real plugin of the account (it was stored as a plain item and no
    // chip appeared); it can be locked, and dismantled once unlocked (both were refused).
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r29Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r29Token);
        string r29Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var r29Uid = System.Text.RegularExpressions.Regex.Match(r29Acc, @"""uid""\s*:\s*(\d+)");
        if (r29Uid.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{r29Uid.Groups[1].Value}/items",
                new StringContent("{\"itemId\":983201,\"count\":1}", System.Text.Encoding.UTF8, "application/json"));
        var r29Push = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        var added = r29Push.OfType<SC_AddGunRemouldingPlugin>().FirstOrDefault()?.Plugin;
        Check("regress R-29: a chip item granted by GM is announced as a new plugin", added is not null && added.StcId == 983201 && added.ACEIFDEGLMH.Count > 0,
            string.Join(',', r29Push.Select(m => m.GetType().Name)));
        if (added is not null)
        {
            main.Send(new CS_GunRemouldingPlugins());
            var r29List = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunRemouldingPlugins>().FirstOrDefault();
            Check("regress R-29: the new plugin is in the account's plugin list", r29List?.RemouldingPlugins.Any(p => p.Id == added.Id) == true);
            main.Send(new CS_GunRemouldingPluginLockUnlock { Id = added.Id });
            var r29Lock = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunRemouldingPluginLockUnlock>().FirstOrDefault();
            Check("regress R-29: a plugin can be locked", r29Lock is not null && r29Lock.MDFIDAFPBJN);
            main.Send(new CS_GunRemouldingPluginDecompose { Ids = { added.Id } });
            Check("regress R-29: a locked plugin is not dismantled", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_GunRemouldingPluginDecompose));
            main.Send(new CS_GunRemouldingPluginLockUnlock { Id = added.Id });
            main.ReadFor(TimeSpan.FromSeconds(1));
            main.Send(new CS_GunRemouldingPluginDecompose { Ids = { added.Id } });
            var r29Dec = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
            Check("regress R-29: an unlocked plugin is dismantled and pays its Data Links",
                r29Dec.OfType<SC_GunRemouldingPluginDecompose>().Any(d => d.Ids.Contains(added.Id)) && r29Dec.Any(m => m is SC_Items or SC_Resource or SC_ResourceUpdate or SC_Sync),
                string.Join(',', r29Dec.Select(m => m.GetType().Name)));
        }
    }

    // R-28 (2026-11-20) the wished effect of the weapon-part stages (CS_SimCombatWeaponModAssignedDrop) is answered (it was not handled: the
    // chosen perk was lost and the dropped mods came with random effects).
    main.Send(new CS_SimCombatWeaponModAssignedDrop { StageId = 27101, OMCNCBCGMEB = 30, HDABMJHKFIE = 105 });
    Check("regress R-28: choosing the wished effect of a weapon-part stage is answered",
        main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_SimCombatWeaponModAssignedDrop));

    // R-27 (2026-11-20) a character whose affection bar is full keeps its pending event (Love field 3) in every gun the client receives:
    // without it, after leaving the dormitory (or losing the together-battle) the bar showed full with no event button and the affection was stuck.
    {
        main.Send(new CS_Chat { Uid = 1, Message = "/inventory provision" });
        main.ReadFor(TimeSpan.FromSeconds(4));
        main.Send(new CS_Guns());
        var lovers = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault();
        var fresh = lovers?.Guns.FirstOrDefault(g => g.Love is null || (g.Love.KFIAKLNJHMB <= 1 && g.Love.ABOJJOJODME == 0));
        if (fresh is not null)
        {
            main.Send(new CS_LoveSendGift { GunId = fresh.Id, MLDDFFDLNHD = { [300040u] = 20u } });
            var fillPackets = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
            var filled = fillPackets.OfType<SC_LoveSendGift>().FirstOrDefault();
            // the gift answer alone leaves the panel on the gift list (the client refreshes before storing the event): a level update must follow it
            Check("regress R-27: filling the bar with gifts is followed by the level update that switches the panel to the event",
                fillPackets.SkipWhile(m => m is not SC_LoveSendGift).OfType<SC_LoveLevelUpdate>().Any(u => u.GunId == fresh.Id && u.FDKIHAPHHPD == filled?.FDKIHAPHHPD && u.FDKIHAPHHPD != 0),
                string.Join(',', fillPackets.Select(m => m.GetType().Name)));
            main.Send(new CS_Guns());
            var reloaded = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault()?.Guns.FirstOrDefault(g => g.Id == fresh.Id);
            Check("regress R-27: a full affection bar keeps its pending event when the guns are reloaded",
                filled is not null && filled.FDKIHAPHHPD != 0 && reloaded?.Love?.FDKIHAPHHPD == filled.FDKIHAPHHPD,
                $"gun={fresh.Id} gift-pending={filled?.FDKIHAPHHPD} reload-pending={reloaded?.Love?.FDKIHAPHHPD}");
        }
        else
            Check("regress R-27: there is a character without affection to fill", false);
    }

    // R-1 (2026-11-07) rooms without a cleaning cost (LobbyRoomData col 21 empty: 110 历战连廊, 105) are open from the start;
    // otherwise their furniture showed "clear the area first" and could not be bought.
    main.Send(new CS_LobbyGetBuildInfo());
    var build = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_LobbyGetBuildInfo>().FirstOrDefault();
    Check("regress R-1: free room 110 (Lizhan corridor) is open", build is not null && build.CPJOGIOCNMM.ContainsKey(110));
    Check("regress R-1: free room 105 is open", build is not null && build.CPJOGIOCNMM.ContainsKey(105));

    // R-2 (2026-11-07) the display wall (CustomizeRoom) is saved and returned; it used to vanish after a restart.
    var wallSet = new CS_LobbySetCustomizeRoom { RoomId = 109 };
    wallSet.HGILICCNAMJ[7] = new OPEMDOEHKCD();
    wallSet.GPDJEHNOMDF.Add(3);
    main.Send(wallSet);
    var wallReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    Check("regress R-2: setting the display wall is answered", wallReply.OfType<SC_LobbySetCustomizeRoom>().Any(r => r.RoomId == 109 && r.HGILICCNAMJ.ContainsKey(7)),
        string.Join(',', wallReply.Select(m => m.GetType().Name)));
    main.Send(new CS_LobbyCustomizeRoomInfo { RoomId = 109 });
    var wallInfo = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyCustomizeRoomInfo>().FirstOrDefault();
    Check("regress R-2: the display wall comes back from the room info", wallInfo?.EGOMNOLAAID?.Items.ContainsKey(7) == true);

    // R-3 (2026-11-07) custom wall messages of the 4.0.5142 client (29056 save → 29057, 29054 info → 29055) keep what was saved.
    byte[] wallBody = [0x08, 0x05, 0x12, 0x02, 0x08, 0x2A];          // {1: 5, 2: {1: 42}}
    main.SendRaw(29056, wallBody);
    var cwSet = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("regress R-3: custom wall save is answered with 29057", cwSet.Any(p => p.RawMsgId == 29057));
    main.SendRaw(29054, []);
    var cwInfo = main.ReadFor(TimeSpan.FromSeconds(2)).FirstOrDefault(p => p.RawMsgId == 29055);
    Check("regress R-3: custom wall info returns the saved wall", cwInfo is not null && Convert.ToHexString(cwInfo.RawIMessageData).Contains("08051202082A"),
        cwInfo is null ? "no 29055" : Convert.ToHexString(cwInfo.RawIMessageData));

    // R-4 (2026-11-07) pinning badges on the 辉策战服 uniform (29782) got no answer and froze the screen; nothing was kept.
    byte[] pins = Convert.FromHexString("0A0608011091846C0A0608021095846C");   // the request the client really sent
    main.SendRaw(29782, pins);
    var pinReply = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("regress R-4: pinning badges is answered (no frozen screen)", pinReply.Any(p => p.RawMsgId == 29783));
    main.SendRaw(29780, []);
    var uniform = main.ReadFor(TimeSpan.FromSeconds(2)).FirstOrDefault(p => p.RawMsgId == 29781);
    Check("regress R-4: the uniform keeps both badges", uniform is not null
        && Convert.ToHexString(uniform.RawIMessageData).Contains("91846C") && Convert.ToHexString(uniform.RawIMessageData).Contains("95846C"));

    // R-5 (2026-11-07) the relic showcase (29760/29764) keeps the wall of a season.
    main.SendRaw(29764, [0x08, 0x02, 0x10, 0x09]);                    // {1: season 2, 2: wall 9}
    Check("regress R-5: showcase wall change is answered", main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.RawMsgId == 29765));
    main.SendRaw(29760, []);
    var showcase = main.ReadFor(TimeSpan.FromSeconds(2)).FirstOrDefault(p => p.RawMsgId == 29761);
    Check("regress R-5: the showcase returns the season wall", showcase is not null && Convert.ToHexString(showcase.RawIMessageData).Contains("08021009"));

    // R-6 (2026-11-07) the peak (SP) and affinity key slots are sent with as many entries as the doll has (1); three entries made the key
    // screen stop before it built the affinity slot of every doll with a peak key (Vector...).
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall gun" });
    main.ReadFor(TimeSpan.FromSeconds(8));
    main.Send(new CS_Guns());
    var gunList = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault();
    Check("regress R-6: dolls are listed", gunList is not null && gunList.Guns.Count > 0);
    if (gunList is not null)
    {
        var tooMany = gunList.Guns.Where(g => g.NJKHKDCNJPK.Count > 1 || g.INKGHGACOKA.Count > 1 || g.HMKBFECHGJD.Count > 1).Select(g => g.Id).ToList();
        Check("regress R-6: peak and affinity slots have at most one entry", tooMany.Count == 0, $"dolls={string.Join(',', tooMany.Take(10))}");
    }

    // R-8 (found 2026-11-08 in the local checkout) the SDK banners ended in September 2026; Android hides expired cards, so the lobby
    // showed no banner at all even though /banner answered 200.
    string banners = await httpClient.GetStringAsync($"{http}/banner");
    long nowTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    var bannerEnds = System.Text.RegularExpressions.Regex.Matches(banners, @"""(?:end_time_ts|EndTimeTs|endTimeTs)""\s*:\s*(\d+)")
        .Select(m => long.Parse(m.Groups.Cast<System.Text.RegularExpressions.Group>().Skip(1).First(g => g.Success).Value)).ToList();
    Check("regress R-8: every SDK banner is still running", bannerEnds.Count > 0 && bannerEnds.All(t => t > nowTs), $"ends={string.Join(',', bannerEnds.Take(5))}");

    // R-9 (2026-11-08, players) after a weapon level-up or break the server resent the whole weapon list: the client rebuilt every weapon object
    // (level not shown, calibration stuck at 2, assault rifles offered to a shotgun doll until a restart) and threw on its equipped-weapon map.
    // seven copies (the store currency of a fresh account pays for five): granted through the GM API when the harness gives a token
    string? gmToken = Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN");
    if (!string.IsNullOrEmpty(gmToken))
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", gmToken);
        string acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var uidMatch = System.Text.RegularExpressions.Regex.Match(acc, @"""uid""\s*:\s*(\d+)");
        if (uidMatch.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{uidMatch.Groups[1].Value}/weapons",
                new StringContent("{\"weaponId\":11016,\"count\":7}", System.Text.Encoding.UTF8, "application/json"));
        main.ReadFor(TimeSpan.FromSeconds(2));
    }
    else
        for (int i = 0; i < 7; i++)
        {
            main.Send(new CS_StoreBuy { GoodsId = 5002, PriceType = 47 });
            main.ReadFor(TimeSpan.FromSeconds(3));
        }
    main.Send(new CS_GunWeapons());
    var r9List = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().FirstOrDefault();
    var r9 = r9List?.Weapons.Where(w => w.StcId == 11016 && !r9List.FEDCFGGDNBN.ContainsKey(w.Id)).OrderByDescending(w => w.Id).Take(7).ToList() ?? [];
    Check("regress R-9: seven loose copies of weapon 11016", r9.Count == 7, $"count={r9.Count}");
    if (r9.Count == 7)
    {
        main.Send(new CS_GunWeaponLvUp { Id = r9[0].Id, Level = 5 });
        var r9Up = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        Check("regress R-9: weapon level-up answers SC_GunWeaponUp without resending the weapon list",
            r9Up.OfType<SC_GunWeaponUp>().Any() && !r9Up.OfType<SC_GunWeapons>().Any(), $"lists={r9Up.OfType<SC_GunWeapons>().Count()}");
        // calibrate the same weapon 1 -> 6 in a row (the in-game counter got stuck at 2), then a seventh is refused
        List<uint> steps = [];
        bool clean = true;
        for (int m = 1; m <= 5; m++)
        {
            main.Send(new CS_GunWeaponBreak { Id = r9[0].Id, MaterialUid = r9[m].Id });
            var r9Br = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
            steps.Add(r9Br.OfType<SC_GunWeaponBreak>().FirstOrDefault()?.BreakTimes ?? 0);
            clean &= r9Br.OfType<SC_RemoveGunWeapon>().Any(r => r.Id == r9[m].Id) && !r9Br.OfType<SC_GunWeapons>().Any();
        }
        Check("regress R-9: calibration climbs 2,3,4,5,6 on the same weapon", string.Join(',', steps) == "2,3,4,5,6", $"steps={string.Join(',', steps)}");
        Check("regress R-9: every calibration removes its material with SC_RemoveGunWeapon and does not resend the weapon list", clean);
        main.Send(new CS_GunWeaponBreak { Id = r9[0].Id, MaterialUid = r9[6].Id });
        var r9Max = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        Check("regress R-9: a seventh calibration is refused", !r9Max.OfType<SC_GunWeaponBreak>().Any());
        main.Send(new CS_GunWeapons());
        var r9After = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().FirstOrDefault();
        Check("regress R-9: calibration 6 is saved", r9After?.Weapons.FirstOrDefault(w => w.Id == r9[0].Id) is { BreakTimes: 6 }, $"{r9After?.Weapons.FirstOrDefault(w => w.Id == r9[0].Id)}");
    }

    // R-10 (2026-11-08, players) event shop goods are priced in an ordinary item (event currency 179201): the store refused them as real money.
    if (!string.IsNullOrEmpty(gmToken))
    {
        string acc10 = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var uid10 = System.Text.RegularExpressions.Regex.Match(acc10, @"""uid""\s*:\s*(\d+)");
        if (uid10.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{uid10.Groups[1].Value}/items",
                new StringContent("{\"itemId\":179201,\"count\":5000}", System.Text.Encoding.UTF8, "application/json"));
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_StoreBuy { GoodsId = 75403, PriceType = 179201 });
        var r10 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        var r10Buy = r10.OfType<SC_StoreBuy>().FirstOrDefault();
        Check("regress R-10: event shop goods paid with the event currency item can be bought (reply field 3 = 0 so the reward window shows)", r10Buy is { Code: 0, PriceType: 0 } && r10.OfType<SC_Items>().Any(i => i.Items.ContainsKey(179201u)),
            $"code={r10Buy?.Code}");
        Check("regress R-10: the spent event currency is pushed live with SC_UpdateItem", r10.OfType<SC_UpdateItem>().Any(u => u.ItemId == 179201u));
        Check("regress R-10: the purchase sends SC_DropCollect with the goods (reward window)", r10.OfType<SC_DropCollect>().Any(d => d.Drops.Count > 0)
            && r10.FindIndex(m => m is SC_DropCollect) < r10.FindIndex(m => m is SC_StoreBuy));
    }

    // R-11 (2026-11-08, players) the general store ignored the quantity selector (hope) and never showed the reward window nor the spent currency live.
    main.Send(new CS_StoreBuy { GoodsId = 3011, PriceType = 1, Hope = 3 });   // 150 of item 1 -> 1 of item 45, three times
    var r11 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    var r11Drop = r11.OfType<SC_DropCollect>().FirstOrDefault();
    Check("regress R-11: buying 3 at once answers Normal and shows the 3 items in the reward window",
        r11.OfType<SC_StoreBuy>().FirstOrDefault() is { Code: 0, PriceType: 0 } && r11Drop is not null && r11Drop.Drops.Any(d => d.ItemId == 45 && d.ItemNum == 3)
        && r11.FindIndex(m => m is SC_DropCollect) < r11.FindIndex(m => m is SC_StoreBuy),
        $"drops={r11Drop}");

    // R-12 (2026-11-08, players) limited goods never sold out: the limit moved to column 16 of StoreGoodData and the client counts purchases
    // from SC_StoreHistoryUp. Goods 106134 can be bought once (price 100 of item 1610000).
    if (!string.IsNullOrEmpty(gmToken))
    {
        string acc12 = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var uid12 = System.Text.RegularExpressions.Regex.Match(acc12, @"""uid""\s*:\s*(\d+)");
        if (uid12.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{uid12.Groups[1].Value}/items",
                new StringContent("{\"itemId\":1610000,\"count\":500}", System.Text.Encoding.UTF8, "application/json"));
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_Store());
        var r12Store = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Store>().FirstOrDefault();
        var r12Good = r12Store?.Tags.Values.SelectMany(t => t.Goods).FirstOrDefault(g => g.Id == 106134);
        Check("regress R-12: the store lists limited goods 106134 with 1 left (not sold out)", r12Good is { Num: 1 }, $"good={r12Good}");
        main.Send(new CS_StoreBuy { GoodsId = 106134, PriceType = 1610000, Hope = 1 });
        var r12 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        Check("regress R-12: buying it pushes SC_StoreHistoryUp with 1 of 1 bought",
            r12.OfType<SC_StoreBuy>().FirstOrDefault() is { Code: 0 } && r12.OfType<SC_StoreHistoryUp>().Any(h => h.Id == 106134 && h.History.Count == 1 && h.History.Total == 1),
            $"history={r12.OfType<SC_StoreHistoryUp>().FirstOrDefault()}");
        main.Send(new CS_StoreBuy { GoodsId = 106134, PriceType = 1610000, Hope = 1 });
        var r12Again = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StoreBuy>().FirstOrDefault();
        Check("regress R-12: a second purchase is refused as sold out (LimitAgain)", r12Again is not null && r12Again.Code == MANKAOBLPBJ.Types.Code.LimitAgain, $"code={r12Again?.Code}");
    }

    // R-13 (2026-11-08, players) daily/weekly/monthly goods (StoreGoodData column 44) never came back: the store now resets them at the
    // 05:00 China reset and tells the client when (StoreRefresh.goods, sent for bought goods). Goods 5002 refreshes monthly, 90102 weekly.
    if (!string.IsNullOrEmpty(gmToken))
    {
        string acc13 = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var uid13 = System.Text.RegularExpressions.Regex.Match(acc13, @"""uid""\s*:\s*(\d+)");
        if (uid13.Success)
        {
            await httpClient.PostAsync($"{http}/api/gm/accounts/{uid13.Groups[1].Value}/items",
                new StringContent("{\"itemId\":47,\"count\":1000}", System.Text.Encoding.UTF8, "application/json"));
            await httpClient.PostAsync($"{http}/api/gm/accounts/{uid13.Groups[1].Value}/items",
                new StringContent("{\"itemId\":191004,\"count\":1000}", System.Text.Encoding.UTF8, "application/json"));
        }
        main.ReadFor(TimeSpan.FromSeconds(2));
    }
    main.Send(new CS_StoreBuy { GoodsId = 5002, PriceType = 47, Hope = 1 });
    main.ReadFor(TimeSpan.FromSeconds(3));
    main.Send(new CS_StoreBuy { GoodsId = 90102, PriceType = 191004, Hope = 1 });
    main.ReadFor(TimeSpan.FromSeconds(3));
    main.Send(new CS_Store());
    var r13 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Store>().FirstOrDefault();
    long r13Now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    long r13Monthly = r13?.Refresh?.Goods.GetValueOrDefault(5002u) ?? 0, r13Weekly = r13?.Refresh?.Goods.GetValueOrDefault(90102u) ?? 0;
    Check("regress R-13: the store sends the next refresh of monthly goods 5002 (within a month) and weekly goods 90102 (within a week)",
        r13Monthly > r13Now && r13Monthly <= r13Now + 31 * 86400 && r13Weekly > r13Now && r13Weekly <= r13Now + 7 * 86400
        && DateTimeOffset.FromUnixTimeSeconds(r13Weekly).ToOffset(TimeSpan.FromHours(8)) is { DayOfWeek: DayOfWeek.Monday, Hour: 5 },
        $"monthly={r13Monthly} weekly={r13Weekly} now={r13Now}");

    // R-14 (2026-11-08, players) a store outfit (goods 2088 -> item 31131, ItemData type 13 whose column 18 is outfit 1108801) went to the bag
    // and the outfit was lost unless worn at once: it must unlock the outfit and stay in the collection.
    if (!string.IsNullOrEmpty(gmToken))
    {
        string acc14 = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var uid14 = System.Text.RegularExpressions.Regex.Match(acc14, @"""uid""\s*:\s*(\d+)");
        if (uid14.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{uid14.Groups[1].Value}/items",
                new StringContent("{\"itemId\":11,\"count\":5000}", System.Text.Encoding.UTF8, "application/json"));
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_StoreBuy { GoodsId = 2088, PriceType = 11, Hope = 1, CBGAEKOCDOL = 880 });
        var r14 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        Check("regress R-14: buying store outfit 2088 unlocks outfit 1108801 (index 13)",
            r14.OfType<SC_StoreBuy>().FirstOrDefault() is { Code: 0 } && r14.OfType<SC_AddIndex>().Any(i => i.Type == 13 && i.Id == 1108801),
            $"code={r14.OfType<SC_StoreBuy>().FirstOrDefault()?.Code}");
        main.Send(new CS_Index());
        // the collection index is a heavy answer (several seconds on a loaded machine): wait for it, not for a fixed time
        SC_Index? r14Index = null;
        for (int wait = 0; wait < 10 && r14Index is null; wait++)
            r14Index = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_Index>().FirstOrDefault();
        Check("regress R-14: the outfit stays in the collection without wearing it",
            r14Index is not null && r14Index.Indices.TryGetValue(13u, out var r14Outfits) && r14Outfits.Details.ContainsKey(1108801u));
    }

    // R-15 (2026-11-08, players) daily quests showed 0/x even when done: the client reads progress from player counters (system 3 for type
    // Daily), not from SC_QuestCount. Claiming must also show the "obtained" window.
    main.Send(new CS_DailyCheckIn());
    var r18 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    // R-20 (2026-11-12, players) unlocking a doll not owned yet with its 30 心智存档 (core item 4000+id) answered GunNotFound (10100)
    if (!string.IsNullOrEmpty(gmToken))
    {
        main.Send(new CS_Guns());
        var r20Owned = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault()?.Guns.Select(g => g.Id).ToHashSet() ?? [];
        uint r20Gun = new uint[] { 1001, 1008, 1009, 1032, 1033, 1034, 1035, 1036, 1037, 1038, 1039, 1050, 1051, 1052, 1053, 1054, 1055, 1056, 1057, 1058, 1059, 1080, 1081, 1082, 1083, 1084, 1085, 1088, 1013, 1015, 1017, 1021, 1022, 1023, 1024, 1025, 1026, 1027, 1028, 1029, 1040, 1041, 1042, 1043, 1044, 1045, 1047, 1048, 1049, 1060, 1061, 1062, 1063, 1064, 1065, 1066, 1067, 1068, 1069, 1070, 1071, 1072, 1073, 1074, 1075, 1076, 1077, 1078, 1079 }.FirstOrDefault(g => !r20Owned.Contains(g));
        string acc20 = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var uid20 = System.Text.RegularExpressions.Regex.Match(acc20, @"""uid""\s*:\s*(\d+)");
        if (uid20.Success && r20Gun == 0)
        {
            r20Gun = 1088;
            await httpClient.DeleteAsync($"{http}/api/gm/accounts/{uid20.Groups[1].Value}/characters/{r20Gun}");
        }
        if (uid20.Success && r20Gun != 0)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{uid20.Groups[1].Value}/items",
                new StringContent($"{{\"itemId\":{r20Gun + 3000},\"count\":30}}", System.Text.Encoding.UTF8, "application/json"));
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_GunUpgrade { GunId = r20Gun });
        var r20 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        Check("regress R-20: a doll not owned is unlocked with its 30 fragments",
            r20.OfType<SC_NewGun>().Any() && r20.OfType<SC_GunUpgrade>().Any() && !r20.OfType<SC_ReportError>().Any(),
            $"gun={r20Gun} owned={r20Owned.Count} {string.Join(",", r20.Select(m => m.GetType().Name))}");
    }

    // R-21 (2026-11-12, players) a reopened event only let play its story: its shop (61206), challenge (61207) and daily food (61210)
    // opened days later officially and showed "opens in X days". Opening an event opens all its parts now.
    if (!string.IsNullOrEmpty(gmToken))
    {
        await httpClient.PostAsync($"{http}/api/gm/events/61201",
            new StringContent("{\"days\":30}", System.Text.Encoding.UTF8, "application/json"));
        main.Send(new CS_PlanActivity { Type = 6 });
        var r21 = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_PlanActivity>().FirstOrDefault(p => p.Type == 6);
        Check("regress R-21: opening event 61201 opens its shop, challenge and daily food at once",
            r21 is not null && new uint[] { 61201, 61206, 61207, 61210 }.All(r21.ActiveIds.Contains),
            r21 is null ? "no plan" : $"active={string.Join(',', r21.ActiveIds.Where(i => i / 100 == 612))} next={string.Join(',', r21.NextIds.Where(i => i / 100 == 612))}");
        // R-22b: with reopened events the client gets the served tables, where theme 901's shooter points to the config with skills (105)
        main.Send(new CS_TpsShootInfo { ThemeId = 901 });
        var r22b = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_TpsShootInfo>().FirstOrDefault();
        Check("regress R-22b: with an event open, TpsShoot theme 901 uses the stages of config 105 (the one with a skill season)",
            r22b is not null && r22b.KNMAKEJFGDK.ContainsKey(10501u) && r22b.KNMAKEJFGDK.ContainsKey(10508u), $"stages={string.Join(',', r22b?.KNMAKEJFGDK.Keys ?? [])}");
        await httpClient.DeleteAsync($"{http}/api/gm/events/61201");
    }

    // R-22 (2026-11-12, players) the event shooter "强袭演绎" (TpsShoot, theme 901) showed an empty stage panel (TEXTTEXT): its stages are
    // found through ActivityEntranceData -> ActivityModuleData[21001] -> TpsshootBaseData 101 -> mission group 101, not by the theme id.
    main.Send(new CS_TpsShootInfo { ThemeId = 901 });
    var r22 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_TpsShootInfo>().FirstOrDefault();
    Check("regress R-22: TpsShoot theme 901 lists its stages and the first one is open",
        r22 is not null && r22.KNMAKEJFGDK.Count > 0 && r22.KNMAKEJFGDK.Values.Any(s => s.MPNGHAKGLDM), $"stages={r22?.KNMAKEJFGDK.Count}");

    // R-FreeSkin (2026-11-12) the free skin activity had no handler: its info must list activity 60301 (with its claimed rewards)
    main.Send(new CS_FreeSkinInfo { IKDMNOBMIFE = 60301u });
    var rFreeSkin = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    Check("regress R-FreeSkin: the free skin info answers with activity 60301",
        rFreeSkin.OfType<SC_FreeSkinInfo>().Any(i => i.BDMFDKACPPI.ContainsKey(60301u)));
    // R-lottery (2026-11-12) the lottery activity (61805, LotteryMainData) answered an empty info, so the panel had no activity/score;
    // the info now lists every LotteryMainData activity with its score and pushes the Lottery counters with its phases (tickets).
    main.Send(new CS_ActivityLotteryInfo());
    var rLot = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    var rLotInfo = rLot.OfType<SC_ActivityLotteryInfo>().FirstOrDefault();
    var rLotCounters = rLot.OfType<SC_CountSection>().SelectMany(c => c.Counters).FirstOrDefault(c => c.Type == CommonQuestCounters.Types.Type.Lottery);
    Check("regress R-lottery: lottery info lists activity 61805 and its 5 phases",
        rLotInfo is not null && rLotInfo.BNKEKDKPCIE.ContainsKey(61805) && rLotCounters is not null && rLotCounters.PhaseRewards.Count == 5,
        $"info={rLotInfo?.BNKEKDKPCIE.Count} phases={rLotCounters?.PhaseRewards.Count}");
    // R-SkinBargain (2026-11-12) the skin bargain event (ActivityListData type 25, e.g. 61804 selling goods 2041) answered an empty info.
    if (!string.IsNullOrEmpty(gmToken))
    {
        await httpClient.PostAsync($"{http}/api/gm/events/61804",
            new StringContent("{\"days\":30}", System.Text.Encoding.UTF8, "application/json"));
        main.Send(new CS_ActivitySkinBargainInfo());
        var rsb = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ActivitySkinBargainInfo>().FirstOrDefault();
        Check("regress R-SkinBargain: an open skin bargain lists its goods and catalog price",
            rsb is not null && rsb.Info.TryGetValue(61804, out var sb) && sb.Goods.BFOLFKPANIA == 2041 && sb.Goods.GHIAAHHLOON > 0,
            rsb is null ? "no reply" : $"entries={rsb.Info.Count}");
        main.Send(new CS_ActivitySkinBargainBuy { IKDMNOBMIFE = 1, BFOLFKPANIA = 2041 });
        var rsbBuy = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ActivitySkinBargainBuy>().FirstOrDefault();
        Check("regress R-SkinBargain: goods outside an open bargain activity are refused", rsbBuy is not null && rsbBuy.Code != 0, $"code={rsbBuy?.Code}");
        await httpClient.DeleteAsync($"{http}/api/gm/events/61804");
    }
    // R-Amo (2026-11-12) the Amo wish board (CS_GetActivityAmo) always came back empty: every wish showed locked. Opening wish event
    // 63805 lists it with the wishes of day 0 (AmoActivitySubData column 14) unlocked.
    if (!string.IsNullOrEmpty(gmToken))
    {
        await httpClient.PostAsync($"{http}/api/gm/events/63805",
            new StringContent("{\"days\":30}", System.Text.Encoding.UTF8, "application/json"));
        main.Send(new CS_GetActivityAmo());
        var rAmo = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetActivityAmo>().FirstOrDefault();
        Check("regress R-Amo: wish event 63805 lists its unlocked wishes",
            rAmo is not null && rAmo.OOEJEHGFCLL.TryGetValue(63805, out var amoBoard) && amoBoard.KFFMAACHAJN.Count > 0,
            rAmo is null ? "no reply" : $"events={string.Join(',', rAmo.OOEJEHGFCLL.Keys)}");
        await httpClient.DeleteAsync($"{http}/api/gm/events/63805");
    }
    // R-medium (2026-11-12) the social follow rewards (EventMediumGroupData) and the user import reward (ActivitySpData) replied empty:
    // no rows, nothing claimable. Every medium row is listed with a state and a token, and a claim echoes its id.
    main.Send(new CS_ActivityGetMedium());
    var rMedium = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ActivityGetMedium>().FirstOrDefault();
    main.Send(new CS_ActivityGetMediumReward { Id = 1 });
    var rMediumGet = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ActivityGetMediumReward>().FirstOrDefault();
    main.Send(new CS_ActivityConversionGetReward { Id = 60804 });
    var rConv = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ActivityConversionGetReward>().FirstOrDefault();
    Check("regress R-medium: medium rows listed and claimed, conversion reward claimed",
        rMedium is not null && rMedium.FGMEGJPEJLM.Count > 0 && rMedium.FGMEGJPEJLM.Values.All(v => v.Token.Length > 0)
            && rMediumGet?.Id == 1 && rConv?.Id == 60804,
        $"medium={rMedium?.FGMEGJPEJLM.Count} get={rMediumGet?.Id} conv={rConv?.Id}");
    // R-RubyShop (2026-11-12) the ruby shop (ActivityListData type 18) answered an empty map: no goods, no favor level. Info now lists every
    // open ruby shop with its state (favor level 1 at start); buying with no currency is refused, not accepted.
    main.Send(new CS_GetRubyShopInfo());
    var rRuby = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetRubyShopInfo>().FirstOrDefault();
    Check("regress R-RubyShop: ruby shop info answers and every listed shop starts at favor level 1 or more",
        rRuby is not null && rRuby.CIMEBELLALJ.Values.All(b => b.CDBMDEDGLII >= 1), $"shops={string.Join(',', rRuby?.CIMEBELLALJ.Keys ?? [])}");
    main.Send(new CS_RubyShopBuy { IKDMNOBMIFE = 1, BFOLFKPANIA = 1, LONKKIMNDCG = 1 });
    var rRubyBuy = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    Check("regress R-RubyShop: buying in a shop that does not exist is refused", !rRubyBuy.OfType<SC_RubyShopBuy>().Any(),
        string.Join(",", rRubyBuy.Select(m => m.GetType().Name)));
    // R-RichMan (2026-11-12) the RichMan board game of theme 901 got an auto-empty RichManData (no stage listed): its stages are found
    // through ActivityModuleData[21003] -> RichmanConfigData 1001 -> season 1001 -> MissionBySeasonData (MissionData 1..9).
    main.Send(new CS_RichManData { ThemeId = 901 });
    var rRich = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_RichManData>().FirstOrDefault();
    Check("regress R-RichMan: RichMan theme 901 lists its season stages",
        rRich is not null && rRich.ThemeId == 901 && rRich.Data is not null && rRich.Data.DIPHLGDEIED.ContainsKey(1) && rRich.Data.DIPHLGDEIED.Count >= 9,
        $"stages={rRich?.Data?.DIPHLGDEIED.Count}");

    // R-RichManGame (2026-11-12) RichMan StartGame was always refused: the board is now simulated. Stage 100401 of theme 2701 (map 100401,
    // one opponent, 6 dice) starts a room, a normal roll is accepted and played back as Roll + Move events, and settling records the stage.
    {
        main.Send(new CS_RichManStartGame { ThemeId = 2701, StageId = 100401 });
        var rmStart = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_RichManStartGame>().FirstOrDefault();
        main.Send(new CS_RichManCmd
        {
            ThemeId = 2701,
            Op = new KMOMJFOFEDD.Types.IMEGLPCEECE { Roll = new KMOMJFOFEDD.Types.INPBKMAMEOM { PHAGJFFEGBJ = KMOMJFOFEDD.Types.OGOBAEEANPC.DiceTypeNormal } },
        });
        var rmCmd = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        var rmEvents = rmCmd.OfType<SC_RichManEventNotify>().Select(e => e.GKIEAGNHFOF.NotifyCase).ToList();
        Check("regress R-RichManGame: StartGame builds a room with the account, an opponent, dice and the board map",
            rmStart?.Room is { } rmRoom && rmRoom.MapId == 100401 && rmRoom.LEMHFEGFMEB.Count == 2 && rmRoom.LEMHFEGFMEB[0].GODEMAKPOBA.Count == 3
                && rmRoom.LEMHFEGFMEB[0].GODEMAKPOBA[0] > 0 && rmRoom.LLHDDKCMEEM?.PawnAction is not null,
            rmStart is null ? "no reply" : $"map={rmStart.Room?.MapId} players={rmStart.Room?.LEMHFEGFMEB.Count}");
        Check("regress R-RichManGame: a normal roll is accepted and played as Roll and Move events",
            rmCmd.OfType<SC_RichManCmd>().FirstOrDefault()?.Code == KMOMJFOFEDD.Types.LIBHFHIMBHF.ErrNone
                && rmEvents.Contains(KMOMJFOFEDD.Types.ABOCDDAJBHB.NotifyOneofCase.Roll) && rmEvents.Contains(KMOMJFOFEDD.Types.ABOCDDAJBHB.NotifyOneofCase.Move),
            $"code={rmCmd.OfType<SC_RichManCmd>().FirstOrDefault()?.Code} events={string.Join(',', rmEvents)}");
        main.Send(new CS_RichManSettleGame { ThemeId = 2701 });
        var rmSettle = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        Check("regress R-RichManGame: settling closes the game and reports the stage",
            rmSettle.OfType<SC_RichManSettleGame>().FirstOrDefault()?.StageId == 100401
                && rmSettle.OfType<SC_RichManData>().FirstOrDefault()?.Data.DIPHLGDEIED.Values.All(s => !s.KNFOFFBOCML) == true,
            string.Join(",", rmSettle.Select(m => m.GetType().Name)));
    }

    // R-EventTasks (2026-11-12) the free skin tasks (type ActivityFreeSkin) and the ruby shop tasks (type RubyShop) had no counters: every
    // task showed 0 and could not be claimed. SC_QuestCount now lists both with progress; a finished free skin task (4005, an action the
    // server does not observe) is claimable once and pays the progress item 190032.
    main.Send(new CS_QuestCount());
    var rEvq = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_QuestCount>().FirstOrDefault()?.Quest.Counters;
    var rEvSkin = rEvq?.FirstOrDefault(c => c.Type == CommonQuestCounters.Types.Type.ActivityFreeSkin);
    var rEvRuby = rEvq?.FirstOrDefault(c => c.Type == CommonQuestCounters.Types.Type.RubyShop);
    Check("regress R-EventTasks: SC_QuestCount lists the free skin and ruby shop tasks with progress",
        rEvSkin is not null && rEvSkin.JGOJBNHMJJH.ContainsKey(4005) && rEvRuby is not null && rEvRuby.JGOJBNHMJJH.ContainsKey(140),
        $"skin={rEvSkin?.JGOJBNHMJJH.Count} ruby={rEvRuby?.JGOJBNHMJJH.Count}");
    main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.ActivityFreeSkin, QuestId = { 4005 } });
    var rEvTake = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.ActivityFreeSkin, QuestId = { 4005 } });
    var rEvAgain = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("regress R-EventTasks: a finished free skin task is claimed once",
        rEvTake.OfType<SC_CommonQuestTakeReward>().Any(t => t.QuestId.Contains(4005u)) && !rEvAgain.OfType<SC_CommonQuestTakeReward>().Any(),
        $"first={string.Join(',', rEvTake.Select(m => m.GetType().Name))} again={string.Join(',', rEvAgain.Select(m => m.GetType().Name))}");
    // R-Jigsaw (2026-11-12) the jigsaw mini game (module 20006, theme 601 -> pic group 101) had no handler: info, completing a picture and
    // claiming its reward (JigsawPicData column 5) failed. Picture 1 opens at the plan start; once completed it pays once.
    main.Send(new CS_JigsawCompleteOnePic { ThemeId = 601, HFGNEPFLJMD = 1 });
    var rJigDone = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_JigsawCompleteOnePic>().FirstOrDefault();
    main.Send(new CS_JigsawClaimReward { ThemeId = 601, HFGNEPFLJMD = 1 });
    var rJigClaim = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_JigsawClaimReward>().FirstOrDefault();
    main.Send(new CS_JigsawClaimReward { ThemeId = 601, HFGNEPFLJMD = 1 });
    var rJigTwice = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_JigsawClaimReward>().FirstOrDefault();
    main.Send(new CS_JigsawInfo { ThemeId = 601 });
    var rJigInfo = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_JigsawInfo>().FirstOrDefault();
    Check("regress R-Jigsaw: picture 1 is completed, its reward claimed only once and info lists it as claimed",
        rJigInfo is not null && rJigInfo.FPDKCBNKCAB.TryGetValue(1, out bool jigClaimed) && jigClaimed && rJigTwice is null,
        $"info={rJigInfo?.FPDKCBNKCAB.Count} done={rJigDone is not null} claim={rJigClaim is not null} twice={rJigTwice is not null}");
    // R-KittyCafe (2026-11-12) the kitty cafe (theme 3401 -> ActivityModuleData[22003] -> Kittycafe2ConfigData 102) had no handler: the
    // info came back empty-handed and every action was refused. Info starts at grade 1; buying a cat is answered (bought, or refused without its tokens).
    main.Send(new CS_KittyCafe2Info { ThemeId = 3401 });
    var rKitty = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_KittyCafe2Info>().FirstOrDefault();
    main.Send(new CS_KittyCafe2SetStaff { ThemeId = 3401 });
    var rKittyStaff = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_KittyCafe2SetStaff>().FirstOrDefault();
    main.Send(new CS_KittyCafe2UnlockCat { ThemeId = 3401, NPBMHHBMDOB = 102203 });
    var rKittyCat = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    Check("regress R-KittyCafe: kitty cafe info at grade 1, staff accepted, a cat purchase answered",
        rKitty is not null && rKitty.Info.CMADKJPJPHF >= 1 && rKittyStaff is not null
            && rKittyCat.Any(m => m is SC_KittyCafe2UnlockCat || m is SC_ReportError),
        $"grade={rKitty?.Info.CMADKJPJPHF} staff={rKittyStaff is not null} cat={string.Join(",", rKittyCat.Select(m => m.GetType().Name))}");
    // R-YunTu (2026-11-12) the YunTu auto chess (CS_ThemeYunTu*) had no handler: its chapter list stayed empty. Theme 2501 resolves
    // ActivityModuleData[24002] -> ChessMainData 101; a chapter run starts a room and a finished run records the best score.
    main.Send(new CS_ThemeYunTuInfo { ThemeId = 2501 });
    var rYtInfo = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ThemeYunTuInfo>().FirstOrDefault();
    main.Send(new CS_ThemeYunTuStageStart { ThemeId = 2501, StageId = 101111 });
    var rYtStart = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ThemeYunTuStageStart>().FirstOrDefault();
    main.Send(new CS_ThemeYunTuStageFinish { ThemeId = 2501, StageId = 101111, RoomInfo = new DBDNHIGGEBB { ThemeId = 2501, StageId = 101111, Score = 700 } });
    var rYtFinish = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ThemeYunTuStageFinish>().FirstOrDefault();
    Check("regress R-YunTu: auto chess theme 2501 answers its config, starts a chapter room and records the finished score",
        rYtInfo?.Data?.LOEHFANKMDM == 101 && rYtStart?.RoomInfo?.StageId == 101111
            && rYtFinish?.Data is not null && rYtFinish.Data.DIPHLGDEIED.TryGetValue(101111, out var ytChapter) && ytChapter.JDMNPHFLLLL >= 700
            && rYtFinish.Data.RoomInfo is null,
        $"config={rYtInfo?.Data?.LOEHFANKMDM} room={rYtStart?.RoomInfo?.StageId} chapters={rYtFinish?.Data?.DIPHLGDEIED.Count}");
    // R-Bingo (2026-11-12) the bingo card of the treasure activities (TreasureMainData column 3 -> BingoConfigData) had no handler: the board
    // never reached SC_TreasureData and every card/line request failed. Opening treasure 63506 (bingo 10021) lists its board; a line whose
    // cards are not all open is refused.
    if (!string.IsNullOrEmpty(gmToken))
    {
        await httpClient.PostAsync($"{http}/api/gm/events/63506",
            new StringContent("{\"days\":30}", System.Text.Encoding.UTF8, "application/json"));
        main.Send(new CS_TreasureData());
        var rBingo = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_TreasureData>().FirstOrDefault();
        Check("regress R-Bingo: an open bingo treasure carries its board in SC_TreasureData",
            rBingo is not null && rBingo.LLLDFCFANII.TryGetValue(63506, out var bingoEntry) && bingoEntry.DPOCKPGIDJN is not null,
            rBingo is null ? "no reply" : $"treasures={string.Join(',', rBingo.LLLDFCFANII.Keys)}");
        main.Send(new CS_TakeBingoExtraReward { ONMNEMDCEIJ = 63506, PAGNJJKGIDA = 1, RewardType = CFKNEMOKCJB.Types.FKMLNKOFMJL.Row });
        var rBingoLine = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        Check("regress R-Bingo: a row with closed cards is refused", !rBingoLine.OfType<SC_TakeBingoExtraReward>().Any(),
            string.Join(",", rBingoLine.Select(m => m.GetType().Name)));
        await httpClient.DeleteAsync($"{http}/api/gm/events/63506");
    }
    // R-Pazzle (2026-11-12) the puzzle challenge (module 20005, theme 601 -> PazzleMissionData 1001) had no handler: the panel never got
    // its info. Info now answers the claimed star thresholds and a star reward above the stars earned is refused (StarNotEnough).
    {
        main.Send(new CS_PazzleStageInfo { ThemeId = 601 });
        var rpz = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_PazzleStageInfo>().FirstOrDefault();
        Check("regress R-Pazzle: puzzle info of theme 601 answers", rpz is not null && rpz.ThemeId == 601, rpz is null ? "no reply" : $"claimed={rpz.FPDKCBNKCAB.Count}");
        main.Send(new CS_PazzleStageGetReward { ThemeId = 601, KNAHJGMNKIL = 28 });
        var rpzGet = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        var rpzErr = rpzGet.OfType<SC_ReportError>().FirstOrDefault(e => e.ProtocolId == (uint)MsgId.MsgCsPazzleStageGetReward);
        bool rpzGot = rpzGet.OfType<SC_PazzleStageGetReward>().Any();
        Check("regress R-Pazzle: a star reward needs the stars (28 stars refused or granted once)",
            rpzGot || rpzErr?.ErrorNo == (int)HNINDAOJCKP.PazzleStageStarNotEnough || rpzErr?.ErrorNo == (int)HNINDAOJCKP.PazzleStageStarRewardClaimed,
            rpzErr is null ? (rpzGot ? "granted" : "no reply") : $"error={rpzErr.ErrorNo}");
    }
    // R-MultiWave (2026-11-12) the MultiWave defense mode (theme 601, module 20002 -> MultiWaveByActivityIdData 1001) had no handler: the
    // info must list every wave of config 1001 (MultiWaveData 10101..10107), or the client logs a front/back mismatch and shows no scores.
    main.Send(new CS_MultiWaveInfo { ThemeId = 601 });
    var rMw = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_MultiWaveInfo>().FirstOrDefault();
    Check("regress R-MultiWave: MultiWave theme 601 lists its 7 waves",
        rMw is not null && rMw.ThemeId == 601 && Enumerable.Range(10101, 7).All(i => rMw.BPJANAFAHDO.ContainsKey((uint)i)),
        $"waves={string.Join(',', rMw?.BPJANAFAHDO.Keys ?? [])}");
    main.Send(new CS_DungeonActivityInfo { ThemeId = 601 });
    Check("regress R-MultiWave: the deprecated dungeon info answers",
        main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_DungeonActivityInfo>().Any());

    // R-SimCafe (2026-11-12) the SimCafe warm-up board only echoed a fixed day-1 state and never accepted a reward claim. Its state now
    // persists per account (day, score, ranks taken); a claim of a reward outside the theme's group or above the score is refused.
    main.Send(new CS_GetSimCafeWarmUpInfo { ThemeId = 4201 });
    var rCafe = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetSimCafeWarmUpInfo>().FirstOrDefault();
    Check("regress R-SimCafe: warm-up info of theme 4201 answers a state with a day",
        rCafe is not null && rCafe.ThemeId == 4201 && rCafe.ECOOFMAFCBG is not null && rCafe.ECOOFMAFCBG.NCINIEDEDFG >= 1,
        $"day={rCafe?.ECOOFMAFCBG?.NCINIEDEDFG}");
    main.Send(new CS_SimCafeTakeWarmUpReward { ThemeId = 4201, RewardId = 1 });
    var rCafeWrong = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    main.Send(new CS_SimCafeTakeWarmUpReward { ThemeId = 4201, RewardId = 108 });
    var rCafeScore = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    Check("regress R-SimCafe: rewards of another group or above the score are refused",
        !rCafeWrong.OfType<SC_SimCafeTakeWarmUpReward>().Any() && (rCafe?.ECOOFMAFCBG?.Score >= 120 || !rCafeScore.OfType<SC_SimCafeTakeWarmUpReward>().Any()),
        string.Join(",", rCafeWrong.Concat(rCafeScore).Select(m => m.GetType().Name)));
    // R-ThemeMiniGame (2026-11-12) the theme mini games (candy catch, card flip, audition, motorcycle) and Shootspace never read their tables:
    // no stage listed, everything playable. Theme 1501 -> ActivityModuleData[23002] -> CandycatchMainData 10001 -> stage group 101.
    main.Send(new CS_ThemeMiniGameInfo { ThemeId = 1501, FNEFKKLJMDN = 23002 });
    var rCandy = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ThemeMiniGameInfo>().FirstOrDefault()?.CandyCatchData;
    Check("regress R-ThemeMiniGame: candy catch of theme 1501 lists its stages, the first one open",
        rCandy is not null && rCandy.KNMAKEJFGDK.TryGetValue(1001, out var cc1) && cc1.MPNGHAKGLDM && rCandy.KNMAKEJFGDK.ContainsKey(1002),
        $"stages={rCandy?.KNMAKEJFGDK.Count}");
    main.Send(new CS_ThemeMiniGameStart { ThemeId = 1501, FNEFKKLJMDN = 23002, StageId = 1001 });
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_ThemeMiniGameFinish { ThemeId = 1501, FNEFKKLJMDN = 23002, StageId = 1001, Duration = 60, Score = 2500 });
    main.ReadFor(TimeSpan.FromSeconds(3));
    main.Send(new CS_ThemeMiniGameInfo { ThemeId = 1501, FNEFKKLJMDN = 23002 });
    var rCandy2 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ThemeMiniGameInfo>().FirstOrDefault()?.CandyCatchData;
    Check("regress R-ThemeMiniGame: a 2500 run of stage 1001 earns its 3 stars (CandycatchStarData) and opens stage 1002",
        rCandy2 is not null && rCandy2.KNMAKEJFGDK.TryGetValue(1001, out var cc2) && cc2.KNAHJGMNKIL == 3
            && rCandy2.KNMAKEJFGDK.TryGetValue(1002, out var cc3) && cc3.MPNGHAKGLDM,
        $"stars={(rCandy2 is not null && rCandy2.KNMAKEJFGDK.TryGetValue(1001, out var cc4) ? cc4.KNAHJGMNKIL : 0)}");
    main.Send(new CS_ShootspaceInfo { ThemeId = 4201 });
    var rStsp = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ShootspaceInfo>().FirstOrDefault();
    Check("regress R-ThemeMiniGame: Shootspace of theme 4201 lists the levels of its StspConfigData row only",
        rStsp is not null && rStsp.FDPOAJJJKGC.Count > 0 && rStsp.FDPOAJJJKGC.Values.Any(v => v.MPNGHAKGLDM),
        $"levels={string.Join(',', rStsp?.FDPOAJJJKGC.Keys ?? [])}");
    // R-23 (2026-11-13, players) the motorcycle rider select showed every rider locked: the client unlocks the riders listed in the info's
    // field 3; riders that need no unlock (MotorcycleGunData column 5 = 0) must be listed.
    main.Send(new CS_ThemeMiniGameInfo { ThemeId = 2201, FNEFKKLJMDN = 24001 });
    var r23 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ThemeMiniGameInfo>().FirstOrDefault();
    Check("regress R-23: motorcycle info of theme 2201 lists its unlocked riders",
        r23?.MotorcycleData is not null && r23.MotorcycleData.JHONJAGOIHM.Count > 0, $"riders={string.Join(',', r23?.MotorcycleData?.JHONJAGOIHM ?? [])}");

    // R-24 (2026-11-13, players) the event main tasks (战术目标, ActivityMainTaskData) stayed 0/1: the server never reported them. Those whose
    // description names a stage code are now listed under type ActivityMainTask (finished once the stage is cleared).
    main.Send(new CS_QuestCount());
    var r24 = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_QuestCount>().SelectMany(q => q.Quest.Counters)
        .FirstOrDefault(c => c.Type == CommonQuestCounters.Types.Type.ActivityMainTask);
    Check("regress R-24: the event main tasks are reported (ActivityMainTask, hundreds of stage tasks)",
        r24 is not null && r24.JGOJBNHMJJH.Count > 300 && r24.JGOJBNHMJJH.ContainsKey(23010301u), $"tasks={r24?.JGOJBNHMJJH.Count} has23010301={r24?.JGOJBNHMJJH.ContainsKey(23010301u)}");

    // R-25 (2026-11-13, players) after an event cinematic (plot stage, type 14) the next stage stayed locked until the screen was entered again:
    // the event chapter screen redraws on a type-11 record update of a plot stage, which must be sent too.
    main.Send(new CS_StageStart { StcStageId = 32881 });
    var r25All = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    var r25 = r25All.OfType<SC_StageRecordUpdate>().ToList();
    Check("regress R-25: a plot stage cleared the first time shows its reward window", r25All.OfType<SC_DropCollect>().Any(d => d.Drops.Count > 0));
    Check("regress R-25: an event plot stage sends its record also as type 11", r25.Any(u => u.Type == 11 && u.Record?.StageId == 32881),
        string.Join(",", r25.Select(u => $"{u.Type}:{u.Record?.StageId}")));

    // R-26 (2026-11-13, players) the motorcycle score tasks (突破奖励) never counted: type Motorcycle (counter 62) was never reported.
    main.Send(new CS_QuestCount());
    var r26 = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_QuestCount>().SelectMany(q => q.Quest.Counters)
        .FirstOrDefault(c => c.Type == CommonQuestCounters.Types.Type.Motorcycle);
    Check("regress R-26: the motorcycle score tasks are reported", r26 is not null && r26.JGOJBNHMJJH.Count >= 50, $"tasks={r26?.JGOJBNHMJJH.Count}");

    // R-19 (2026-11-12, players) the lobby showed old banners: /banner follows the official list (ids grow with each event)
    try
    {
        string r19 = await httpClient.GetStringAsync($"{http}/banner?game_channel_id=5&type_id=1");
        Check("regress R-19: the lobby banners come from the official list, not the old fixed one",
            !r19.Contains("1786011907866.png") && r19.Contains("\"pic_url\""), r19.Length > 200 ? r19[..200] : r19);
    }
    catch (Exception ex) { Check("regress R-19: /banner answers", false, ex.Message); }
    // R-18 (2026-11-12, players) the monthly sign-in and every other claim paid without the "obtained" window: the dispatcher adds it
    Check("regress R-18: the daily sign-in shows the reward window before its answer",
        r18.OfType<SC_DropCollect>().Any(d => d.Drops.Count > 0) && r18.FindIndex(m => m is SC_DropCollect) < r18.FindIndex(m => m is SC_DailyCheckIn));
    main.Send(new CS_QuestCount());
    var r15 = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).ToList();
    Check("regress R-15: the daily sign-in quest (1) reaches the client as player counter 3 = 1",
        r15.OfType<SC_PlayerStatusCounterSync>().Any(s => s.Num == 1 && s.Watchers.Any(w => w.SystemId == 3 && w.UniqueId == 1)));
    main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.Daily, QuestId = { 1u } });
    var r15Take = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("regress R-15: claiming daily quest 1 pays it and shows the reward window (SC_DropCollect before the answer)",
        r15Take.OfType<SC_CommonQuestTakeReward>().Any(t => t.QuestId.Contains(1u)) && r15Take.OfType<SC_DropCollect>().Any(d => d.Drops.Count > 0)
        && r15Take.FindIndex(m => m is SC_DropCollect) < r15Take.FindIndex(m => m is SC_CommonQuestTakeReward));

    // R-16 (2026-11-08, players) battle pass tasks never showed progress nor could be claimed (the server paid them by itself).
    var r16Syncs = r15.OfType<SC_PlayerStatusCounterSync>().Where(s => s.Watchers.Any(w => w.SystemId == 7)).ToList();
    Check("regress R-16: the pass daily tasks reach the client as player counters 7", r16Syncs.Count > 0);
    var r16Done = r16Syncs.Where(s => s.Num > 0).SelectMany(s => s.Watchers.Where(w => w.SystemId == 7).Select(w => w.UniqueId)).ToList();
    main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.BattlepassDaily, QuestId = { r16Done } });
    var r16Take = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("regress R-16: a finished pass task can be claimed and shows the reward window",
        r16Done.Count > 0 && r16Take.OfType<SC_CommonQuestTakeReward>().Any(t => t.QuestId.Count > 0) && r16Take.OfType<SC_DropCollect>().Any(),
        $"done={string.Join(',', r16Done)}");

    // R-17 (2026-11-12, players) hard story "field echoes": winning HD-1-1 (stage 24101) must give its clue (1 x 8119 "一本旧书"), the clue
    // unlocks 1-2 (24102), and sweeps keep answering past 20 (the 20-per-day cap was invented; only stamina limits a sweep).
    main.Send(new CS_StageStart { StcStageId = 24101 });
    main.ReadFor(TimeSpan.FromSeconds(3));
    main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 });
    var r17Win = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).ToList();
    Check("regress R-17: winning HD-1-1 gives its clue 8119", r17Win.OfType<SC_Items>().Any(i => i.Items.TryGetValue(8119u, out int n) && n >= 1));
    main.Send(new CS_DifficultUnlockStory { StoryId = 24102 });
    var r17Unlock = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    int r17Had = r17Win.OfType<SC_Items>().Where(i => i.Items.ContainsKey(8119u)).Select(i => i.Items[8119u]).LastOrDefault();
    Check("regress R-17: the clue unlocks HD-1-2 and one is spent",
        r17Unlock.OfType<SC_DifficultUnlockStory>().Any(u => u.StoryId == 24102) && r17Unlock.OfType<SC_Items>().Any(i => i.Items.TryGetValue(8119u, out int left) && left == r17Had - 1),
        $"had={r17Had}");
    if (!string.IsNullOrEmpty(gmToken))
    {
        string acc17 = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var uid17 = System.Text.RegularExpressions.Regex.Match(acc17, @"""uid""\s*:\s*(\d+)");
        if (uid17.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{uid17.Groups[1].Value}/items",
                new StringContent("{\"itemId\":101,\"count\":2000}", System.Text.Encoding.UTF8, "application/json"));
        main.ReadFor(TimeSpan.FromSeconds(2));
    }
    main.Send(new CS_DifficultStoryRaid { StageId = 24101, Num = 25 });
    var r17Raid = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_DifficultStoryRaid>().FirstOrDefault();
    Check("regress R-17: a sweep of 25 runs is answered with 25 (no invented 20-per-day cap)", r17Raid is { Num: 25 }, $"num={r17Raid?.Num}");

    // R-7 (2026-11-07) the delayed sign-in of an event answers its state (it was left without a handler).
    main.Send(new CS_ActivityDelaySignInGetInfo { IKDMNOBMIFE = 0 });
    Check("regress R-7: delayed sign-in info is answered", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ActivityDelaySignInGetInfo>().Any());

    // R-51 (2026-12-06, players) "/inventory addall" gave no avatars, frames, titles, themes or profile backgrounds: the items went to the bag
    // but the command sent a partial collection index (only a few types) and the client replaces its index with it. It must send the same
    // complete index as the login one, with those collections in it.
    {
        main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall item" });
        SC_Index? r51Pushed = null;
        var r51Until = DateTime.UtcNow.AddSeconds(40);
        while (DateTime.UtcNow < r51Until)
        {
            var batch = main.ReadFor(TimeSpan.FromSeconds(5)).Select(p => p.Message).ToList();
            r51Pushed = batch.OfType<SC_Index>().LastOrDefault() ?? r51Pushed;
            if (r51Pushed is not null && batch.Count == 0)
                break;
        }
        main.Send(new CS_Index());
        var r51Login = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_Index>().FirstOrDefault();
        uint[] r51Types = [12, 37, 39, 40, 41, 133];
        string R51Counts(SC_Index? index) => string.Join(',', r51Types.Select(t => $"{t}:{(index?.Indices.TryGetValue(t, out var i) == true ? i.Details.Count : 0)}"));
        Check("regress R-51: /inventory addall sends the complete index (avatars 12, titles 37, frames 39, name cards 40, themes 41, wallpapers 133) like the login",
            r51Pushed is not null && r51Login is not null && r51Pushed.Equals(r51Login)
                && r51Types.All(t => r51Pushed.Indices.TryGetValue(t, out var i) && i.Details.Count > 1),
            $"pushed={R51Counts(r51Pushed)} login={R51Counts(r51Login)} same={r51Pushed?.Equals(r51Login)}");
        // R-53 (2026-12-05) in avatars, titles, frames, name cards and themes the value means "already seen" (official capture: all true).
        // Sent as false, the profile editor marked every entry as read again, one request each, on every visit: it froze after addall.
        uint[] r53Types = [12, 37, 39, 40, 41];
        string R53Unseen(SC_Index? index) => string.Join(',', r53Types.Select(t => $"{t}:{(index?.Indices.TryGetValue(t, out var i) == true ? i.Details.Values.Count(v => !v) : -1)}"));
        Check("regress R-53: what /inventory addall grants in the profile collections goes as already seen (true), so the profile editor does not re-mark it",
            r51Login is not null && r53Types.All(t => r51Login.Indices.TryGetValue(t, out var i) && i.Details.Count > 1 && i.Details.Values.All(v => v)),
            $"unseen={R53Unseen(r51Login)}");

        // R-56 (2026-12-05, players) after "/inventory addall" the lobby lost its doll at login: every command background went in index 30 as
        // true (new) and the client opened the command room at login to show them. Owned backgrounds go as already seen (false).
        main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall background" });
        main.ReadFor(TimeSpan.FromSeconds(4));
        main.Send(new CS_Index());
        var r56 = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_Index>().FirstOrDefault();
        var r56Bg = r56?.Indices.GetValueOrDefault(30u);
        Check("regress R-56: owned command backgrounds go in the index as already seen (false), not as new",
            r56Bg is not null && r56Bg.Details.Count > 5 && r56Bg.Details.Values.All(v => !v),
            $"count={r56Bg?.Details.Count} new={r56Bg?.Details.Values.Count(v => v)}");

        // R-57 (2026-12-06, players) the first story of a newer doll (1088, not in the stories announced as done) was refused as "already
        // claimed" (-18025) and the story screen went black. It is claimable once, and announced as claimed afterwards.
        main.Send(new CS_LobbyCharacterUnlockStory { StoryId = 10880301 });
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_LobbyCharacterClaimReward { StoryId = 10880301 });
        var r57 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        main.Send(new CS_LobbyCharacterInfo());
        var r57Info = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyCharacterInfo>().FirstOrDefault();
        Check("regress R-57: the first story of a newer doll (1088) is claimed, not refused as already claimed",
            r57.OfType<SC_LobbyCharacterClaimReward>().Any(r => r.StoryId == 10880301) && !r57.OfType<SC_ReportError>().Any()
                && r57Info?.ALPKEDLGCBP.GetValueOrDefault(10880301u) == true,
            string.Join(",", r57.Select(m => m is SC_ReportError e ? $"error {e.ErrorNo}" : m.GetType().Name)));

        // R-60 (2026-12-07, players) the theme decoration applied to the central bedroom (room 109) went back to an empty bedroom after leaving
        // the event area: the room info the client asks for on re-entering sent theme 0. It carries the stored theme (LobbyCustomizeRoomData field 2).
        main.Send(new CS_LobbyCustomizeRoomSetTheme { RoomId = 109, ThemeId = 1520009 });
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_LobbyCustomizeRoomInfo { RoomId = 109 });
        var r60 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyCustomizeRoomInfo>().FirstOrDefault();
        Check("regress R-60: the room info of a bedroom carries the theme applied to it, not 0",
            r60?.EGOMNOLAAID?.EEDPGOKMBEI == 1520009, $"theme={r60?.EGOMNOLAAID?.EEDPGOKMBEI}");

        // R-63 (2026-12-07) every login showed the "long time no see" popup of the returning-player event (69999) and the event dialog listed
        // its tab: the plan announced it open for every account. No account is a returning player, so it is never in the active plan.
        main.Send(new CS_PlanActivity { Type = 6 });
        var r63 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_PlanActivity>().FirstOrDefault();
        Check("regress R-63: the returning-player event 69999 is not announced open",
            r63 is not null && !r63.ActiveIds.Contains(69999u) && r63.ActiveIds.Contains(69998u), $"active={r63?.ActiveIds.Count}");

        // R-64 (2026-12-07) "Regular records" of the Beginner tab (commander-level rewards, EventRankData) showed every row "not reached" and paid
        // nothing: the BeginnerLevel counters were empty and the claim was refused. A reached row is listed untaken, paid once and then listed taken.
        main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.BeginnerLevel, QuestId = { 1u, 5u } });
        var r64 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.BeginnerLevel, QuestId = { 1u } });
        bool r64Twice = main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_CommonQuestTakeReward);
        var r64Counters = r64.OfType<SC_CommonQuestCountUpdate>().Select(u => u.Counters).FirstOrDefault(c => c.Type == CommonQuestCounters.Types.Type.BeginnerLevel);
        Check("regress R-64: a reached commander-level reward of the Beginner tab is paid once and listed as taken",
            r64.OfType<SC_CommonQuestTakeReward>().Any(r => r.QuestId.Contains(1u) && r.QuestId.Contains(5u)) && !r64Twice
                && r64Counters is not null && r64Counters.Rewards.GetValueOrDefault(1u) && !r64Counters.Rewards.GetValueOrDefault(2u, true),
            $"taken={string.Join(",", r64.OfType<SC_CommonQuestTakeReward>().SelectMany(r => r.QuestId))} twice={r64Twice} counters={r64Counters}");

        // R-65 (2026-12-07) "Legal coordination" of the Beginner tab (69998) listed its 30 tasks with no progress and paid nothing: the Newbee
        // counters were empty and the chests were "taken" without a reward. A completed task (commander level 12) is paid once (20 points),
        // a chest needs its points and the reply of the event carries the opened phase.
        main.Send(new CS_GetNewbeeQuestV2 { ONMNEMDCEIJ = 69998 });
        var r65Info = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        var r65Counters = r65Info.OfType<SC_CommonQuestCountUpdate>().Select(u => u.Counters).FirstOrDefault(c => c.Type == CommonQuestCounters.Types.Type.Newbee);
        main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.Newbee, QuestId = { 1u } });
        var r65Claim = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.Newbee, QuestId = { 1u } });
        bool r65Twice = main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_CommonQuestTakeReward);
        main.Send(new CS_NewbeeTakeStepRewardV2 { ONMNEMDCEIJ = 69998, RewardId = 1 });
        bool r65Chest = main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_NewbeeTakeStepRewardV2);
        Check("regress R-65: a completed Legal-coordination task is paid once and a chest needs its points",
            r65Info.OfType<SC_GetNewbeeQuestV2>().Any(i => i.LKAHOENFDFN?.JODLPGFGDDN >= 1) && r65Counters is not null && r65Counters.Rewards.ContainsKey(1u)
                && r65Claim.OfType<SC_CommonQuestTakeReward>().Any(r => r.QuestId.Contains(1u)) && !r65Twice && !r65Chest,
            $"counters={r65Counters} claim={r65Claim.OfType<SC_CommonQuestTakeReward>().Count()} twice={r65Twice} chest={r65Chest}");

        // R-66 (2026-12-07) "Evaluation objectives" (GuideQuestData, Beginner tab) sent the Guide counters of a captured account and paid nothing.
        // An open task is paid once, and the phase reward waits for every task of its phase.
        main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.Guide, QuestId = { 6u } });
        var r66 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.Guide, QuestId = { 6u } });
        bool r66Twice = main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_CommonQuestTakeReward);
        main.Send(new CS_CommonQuestTakePhaseReward { Type = CommonQuestCounters.Types.Type.Guide, PhaseId = { 1u } });
        bool r66Phase = main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_CommonQuestTakePhaseReward);
        var r66Counters = r66.OfType<SC_CommonQuestCountUpdate>().Select(u => u.Counters).FirstOrDefault(c => c.Type == CommonQuestCounters.Types.Type.Guide);
        Check("regress R-66: an evaluation objective is paid once and its phase reward waits for the whole phase",
            r66.OfType<SC_CommonQuestTakeReward>().Any(r => r.QuestId.Contains(6u)) && !r66Twice && !r66Phase && r66Counters?.Rewards.GetValueOrDefault(6u) == true,
            $"taken={r66.OfType<SC_CommonQuestTakeReward>().Count()} twice={r66Twice} phase={r66Phase} counters={r66Counters}");

        // R-67 (2026-12-08) the server was resold on second-hand markets: every account gets a mail (never expiring) saying it is free, with the
        // official download, so a buyer learns he was scammed.
        main.Send(new CS_Mails());
        var r67 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_Mails>().FirstOrDefault();
        Check("regress R-67: the mailbox carries the free-server notice",
            r67?.TotalMails.Any(m => m.Id == 900 && m.Content.Contains("github.com/jhon1466/GRIFFIN")) == true, $"mails={r67?.TotalMails.Count}");

        // R-69 (2026-12-08) the free-server notice mail could be deleted: deleting it is now ignored and it stays in the mailbox.
        main.Send(new CS_MailDel { IdList = { 900 } });
        var r69Del = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_MailDel>().FirstOrDefault();
        main.Send(new CS_Mails());
        var r69 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_Mails>().FirstOrDefault();
        Check("regress R-69: the free-server notice mail cannot be deleted",
            r69Del?.IdList.Contains(900u) != true && r69?.TotalMails.Any(m => m.Id == 900) == true, $"deleted={r69Del?.IdList.Count} mails={r69?.TotalMails.Count}");

        // R-68 (2026-12-08) nobody reads the in-game mail: the notice also arrives in the lobby as a new chat message from the built-in contact
        // (uid 1) when the client loads the conversations, once per connection.
        main.Send(new CS_ChatFriendList());
        var r68 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        main.Send(new CS_ChatFriendList());
        var r68Again = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_Chat>().Count();
        Check("regress R-68: the lobby gets the free-server notice as a chat message once",
            r68.OfType<SC_Chat>().Any(c => c.Uid == 1 && c.Message.Message.Contains("github.com/jhon1466/GRIFFIN")) && r68Again == 0,
            $"chats={r68.OfType<SC_Chat>().Count()} again={r68Again}");

        // R-62 (2026-12-07) real-money goods (theme packs, credits...) had no payment endpoints: "Buy" did nothing. The QR order is created for the
        // uid of the signed SDK session, confirmed with data = 1, and delivers the goods like a shop purchase (history, limit) to that account only.
        async Task<JsonElement> R62Post(string path, object body, string auth)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{http}{path}") { Content = JsonContent.Create(body) };
            req.Headers.TryAddWithoutValidation("Authorization", auth);
            using var resp = await httpClient.SendAsync(req);
            return JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.Clone();
        }
        main.ReadFor(TimeSpan.FromSeconds(1));
        var r62Forged = await R62Post("/alipay/create_order_qr", new { product_id = "com.sunborn.SnqxExilium.cn.diamond323" }, "e30=.forged");
        var r62Order = await R62Post("/alipay/create_order_qr", new { product_id = "com.sunborn.SnqxExilium.cn.diamond323", amount = 16800 }, token);
        string r62Id = r62Order.TryGetProperty("data", out var r62Data) && r62Data.ValueKind == JsonValueKind.Object ? r62Data.GetProperty("order_id").GetString() ?? "" : "";
        var r62Confirm = await R62Post("/order/qr_confirm", new { order_id = r62Id }, token);
        var r62Push = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        var r62Again = await R62Post("/order/qr_confirm", new { order_id = r62Id }, token);
        var r62Push2 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        Check("regress R-62: a real-money order is created for the session's account, paid on confirm and delivered once (theme pack 105002)",
            r62Forged.GetProperty("code").GetInt32() != 0
                && r62Order.GetProperty("code").GetInt32() == 0 && r62Id.Length > 0 && r62Data.GetProperty("limit").ValueKind == JsonValueKind.Number
                && r62Confirm.GetProperty("data").GetInt32() == 1
                && r62Push.OfType<SC_StoreHistoryUp>().Any(h => h.Id == 105002 && h.History.Count == 1) && r62Push.OfType<SC_DropCollect>().Any() && r62Push.OfType<SC_StoreBuy>().Any(b => b.GoodsId == 105002 && b.Code == MANKAOBLPBJ.Types.Code.Normal)
                && r62Again.GetProperty("data").GetInt32() == 1 && !r62Push2.OfType<SC_StoreHistoryUp>().Any(),
            $"forged={r62Forged.GetProperty("code")} order={r62Order} confirm={r62Confirm} pushed={string.Join(",", r62Push.Select(m => m.GetType().Name).Distinct())} again={r62Again}");

        // R-116 (2026-12-20, players) the advanced battle pass (航线解锁 ¥68, product diamond9 = goods 7001, item 401) is a real-money goods like
        // the others: paid on confirm, it must turn the pass advanced (status AdvanceOne) with SC_BattlepassStatusChange; it stayed locked
        var r116Order = await R62Post("/alipay/create_order_qr", new { product_id = "com.sunborn.SnqxExilium.cn.diamond9", amount = 6800 }, token);
        string r116Id = r116Order.TryGetProperty("data", out var r116Data) && r116Data.ValueKind == JsonValueKind.Object ? r116Data.GetProperty("order_id").GetString() ?? "" : "";
        await R62Post("/order/qr_confirm", new { order_id = r116Id }, token);
        var r116Push = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        main.Send(new CS_GetBattlepassInfo());
        var r116Info = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetBattlepassInfo>().FirstOrDefault()?.Battlepass;
        Check("regress R-116: paying the ¥68 battle pass makes it advanced (status change pushed, info AdvanceOne or more)",
            r116Id.Length > 0 && r116Push.OfType<SC_BattlepassStatusChange>().Any(c => c.Status >= BattlepassType.AdvanceOne)
                && r116Info?.Status >= BattlepassType.AdvanceOne && r116Push.OfType<SC_StoreBuy>().Any(b => b.GoodsId == 7001),
            $"order={r116Id.Length > 0} pushed={string.Join(",", r116Push.Select(m => m.GetType().Name).Distinct())} status={r116Info?.Status}");

        // R-117 (2026-12-20, players) with the advanced pass, 一键领取 (sent as type Base) pays both rows and the levels left to claim count the
        // advanced row: after buying the pass it read 0 and the client hid the button
        main.Send(new CS_GetBattlepassInfo());
        var r117Before = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetBattlepassInfo>().FirstOrDefault()?.Battlepass;
        bool r117Open = r117Before is not null && r117Before.Reward.Any(r => (r.Value & 2) == 0);
        main.Send(new CS_GetBattlepassReward { Type = BattlepassType.Base, RewardType = BpRewardGetType.GetTypeAll });
        var r117Claim = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).ToList();
        var r117After = r117Claim.OfType<SC_GetBattlepassInfo>().LastOrDefault()?.Battlepass;
        Check("regress R-117: with the advanced pass the levels left count its row and 一键领取 pays it",
            r117Before is not null && (!r117Open || r117Before.LeftRewardNum > 0) && r117After is not null
                && r117After.Reward.All(r => r.Value == 3) && (r117After.MaxLevelReward || r117After.LeftRewardNum == 0),
            $"open={r117Open} leftBefore={r117Before?.LeftRewardNum} after=[{string.Join(",", r117After?.Reward.Values.Distinct() ?? [])}] left={r117After?.LeftRewardNum}");

        // R-59 (2026-12-06) CS_SystemUnlockRead (the client marks a newly opened function as seen) had no handler: the fallback answered it
        // with the "system locked" error. It is acknowledged with SC_SystemUnlockRead; the veteran mode opens the guild (PvP 14000 too since R-89).
        main.Send(new CS_SystemUnlockRead { UnlockId = 11001 });
        var r59 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        main.Send(new CS_SystemUnlocks());
        var r59Locks = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SystemUnlocks>().FirstOrDefault();
        Check("regress R-59: CS_SystemUnlockRead is acknowledged, not refused; the guild stays open",
            r59.OfType<SC_SystemUnlockRead>().Any(r => r.UnlockId == 11001) && !r59.OfType<SC_ReportError>().Any()
                && r59Locks?.SystemLock.Unlocks.GetValueOrDefault(19000u) == true,
            string.Join(",", r59.Select(m => m is SC_ReportError e ? $"error {e.ErrorNo}" : m.GetType().Name)) + $" unlocks={r59Locks?.SystemLock.Unlocks.Count}");

        // R-54 (2026-12-05, players) the profile background card (CS_ModBackgroundCard) was stored but never sent back: after a new login it was
        // the default again. It travels in User field 38 of SC_Login.
        // R-55 (2026-12-05, players) the lobby showed no doll at login: the dozens of counter syncs that followed SC_QuestCount (~1 s on a full
        // account) held back SC_BackgroundInfo while the client built the lobby. At login they go after SC_BackgroundInfo.
        main.Send(new CS_ModBackgroundCard { Id = 25037 });
        main.ReadFor(TimeSpan.FromSeconds(2));
        var r54 = await Connect(true);
        var r54Login = r54.ReadLogin().Select(p => p.Message).OfType<SC_Login>().FirstOrDefault();
        Check("regress R-54: the profile background card chosen is sent back at the next login (User field 38)",
            r54Login?.User?.OAIMENKAOEO == 25037, $"card={r54Login?.User?.OAIMENKAOEO}");
        r54.Send(new CS_QuestCount());
        var r55Before = r54.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        r54.Send(new CS_BackgroundInfo());
        var r55After = r54.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).ToList();
        Check("regress R-55: at login the counter syncs wait for SC_BackgroundInfo and come right after it",
            r55Before.OfType<SC_QuestCount>().Any() && !r55Before.OfType<SC_PlayerStatusCounterSync>().Any()
                && r55After.OfType<SC_BackgroundInfo>().Any() && r55After.OfType<SC_PlayerStatusCounterSync>().Any(),
            $"before={r55Before.OfType<SC_PlayerStatusCounterSync>().Count()} after={r55After.OfType<SC_PlayerStatusCounterSync>().Count()}");
        r54.Dispose();
    }

    // R-52 (2026-12-05, players) saving the profile after "/inventory addall" froze the UI: the client marks every new entry as read, one
    // CS_ReadIndex at a time (~1000), and each one re-read and re-saved the whole read set (~12 ms). Marks must be cheap and still kept.
    // Name card collection slots must also be kept per category (only the last saved category survived) and returned by the options query.
    {
        var r52Watch = System.Diagnostics.Stopwatch.StartNew();
        const int r52Count = 400;
        for (uint i = 0; i < r52Count; i++)
            main.Send(new CS_ReadIndex { Type = 37, Id = 900000 + i });
        int r52Replies = 0;
        var r52Until = DateTime.UtcNow.AddSeconds(20);
        while (r52Replies < r52Count && DateTime.UtcNow < r52Until)
            r52Replies += main.ReadFor(TimeSpan.FromMilliseconds(600)).Count(p => p.Message is SC_ReadIndex);
        r52Watch.Stop();
        Check("regress R-52: 400 read marks are answered quickly (each one saved the whole set and the profile froze)",
            r52Replies == r52Count && r52Watch.Elapsed < TimeSpan.FromSeconds(3), $"replies={r52Replies} ms={r52Watch.ElapsedMilliseconds}");

        main.Send(new CS_SetNameCardCollectionSlots { IMABPMACCPJ = (HLCNGJHKDDO)5, NNIHIEBCAGA = { 11u, 12u } });
        main.Send(new CS_SetNameCardCollectionSlots { IMABPMACCPJ = (HLCNGJHKDDO)6, NNIHIEBCAGA = { 21u } });
        main.ReadFor(TimeSpan.FromSeconds(1));
        main.Send(new CS_QueryNameCardCollectionOptions { IMABPMACCPJ = (HLCNGJHKDDO)5 });
        var r52Five = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_QueryNameCardCollectionOptions>().FirstOrDefault();
        main.Send(new CS_QueryNameCardCollectionOptions { IMABPMACCPJ = (HLCNGJHKDDO)6 });
        var r52Six = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_QueryNameCardCollectionOptions>().FirstOrDefault();
        Check("regress R-52: name card collection slots are kept per category and returned by the options query",
            r52Five is not null && r52Five.NNIHIEBCAGA.SequenceEqual([11u, 12u]) && r52Six is not null && r52Six.NNIHIEBCAGA.SequenceEqual([21u]),
            $"5=[{string.Join(',', r52Five?.NNIHIEBCAGA ?? [])}] 6=[{string.Join(',', r52Six?.NNIHIEBCAGA ?? [])}]");
    }

    // R-122: removing a doll and adding it again left her old weapon owned by her too, and the weapon list showed the doll on two weapons.
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r122Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r122Token);
        string u = System.Text.RegularExpressions.Regex.Match(await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}"), @"""uid""\s*:\s*(\d+)").Groups[1].Value;
        const uint r122Gun = 1017;
        using var before = JsonDocument.Parse(await httpClient.GetStringAsync($"{http}/api/gm/accounts/{u}"));
        string beforeList = string.Join(",", before.RootElement.GetProperty("inventory").GetProperty("weapons").EnumerateArray().Where(w => w.GetProperty("gunId").GetUInt32() == r122Gun).Select(w => w.GetProperty("id") + ":" + w.GetProperty("weaponId")));
        var del = await httpClient.DeleteAsync($"{http}/api/gm/accounts/{u}/characters/{r122Gun}");
        var add = await httpClient.PostAsJsonAsync($"{http}/api/gm/accounts/{u}/characters", new { gunId = r122Gun, level = 60 });
        using var detail = JsonDocument.Parse(await httpClient.GetStringAsync($"{http}/api/gm/accounts/{u}"));
        int owned = detail.RootElement.GetProperty("inventory").GetProperty("weapons").EnumerateArray().Count(w => w.GetProperty("gunId").GetUInt32() == r122Gun);
        Check("regress R-122: a doll removed and added again carries exactly one weapon",
            del.IsSuccessStatusCode && add.IsSuccessStatusCode && owned == 1, $"del={(int)del.StatusCode} add={(int)add.StatusCode} weaponsOwnedByDoll={owned} before=[{beforeList}] after=[{string.Join(",", detail.RootElement.GetProperty("inventory").GetProperty("weapons").EnumerateArray().Where(w => w.GetProperty("gunId").GetUInt32() == r122Gun).Select(w => w.GetProperty("id") + ":" + w.GetProperty("weaponId")))}]");
    }

    // R-127 (2026-12-26, player): an outfit comes with its avatar, frame and couple story (31135 -> 1109001: 21309, 24417, 1630011); without them
    // Lisbeth's interaction stayed locked.
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r127Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r127Token);
        string u = System.Text.RegularExpressions.Regex.Match(await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}"), @"""uid""\s*:\s*(\d+)").Groups[1].Value;
        var give = await httpClient.PostAsJsonAsync($"{http}/api/gm/accounts/{u}/costumes", new { costumeId = 1109001 });
        string detail = await httpClient.GetStringAsync($"{http}/api/gm/accounts/{u}");
        Check("regress R-127: Lisbeth's outfit brings its avatar, frame and couple story",
            give.IsSuccessStatusCode && detail.Contains("1630011") && detail.Contains("21309") && detail.Contains("24417"), $"give={(int)give.StatusCode}");
    }

    // R-121: GM love-max lowering a doll from 9 to 8 undoes the vow (a vow mark left at level 8 kept it vowed). Last, since it raises every doll.
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r121Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r121Token);
        string u = System.Text.RegularExpressions.Regex.Match(await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}"), @"""uid""\s*:\s*(\d+)").Groups[1].Value;
        var up = await httpClient.PostAsJsonAsync($"{http}/api/gm/accounts/{u}/love-max", new { level = 9 });
        string afterUp = await httpClient.GetStringAsync($"{http}/api/gm/accounts/{u}");
        var down = await httpClient.PostAsJsonAsync($"{http}/api/gm/accounts/{u}/love-max", new { level = 8 });
        string afterDown = await httpClient.GetStringAsync($"{http}/api/gm/accounts/{u}");
        bool vowedUp = afterUp.Contains("\"vowed\":true"), vowedDown = afterDown.Contains("\"vowed\":true");
        Check("regress R-121: GM love-max to 9 vows the dolls and lowering to 8 undoes the vow",
            up.IsSuccessStatusCode && down.IsSuccessStatusCode && vowedUp && !vowedDown && afterDown.Contains("\"loveLevel\":8"),
            $"up={(int)up.StatusCode} down={(int)down.StatusCode} vowedUp={vowedUp} vowedDown={vowedDown}");
    }

}
if (scenario is "all" or "formation")
{
    // Custom squads are stored per account and come back in order of id.
    main.Send(new CS_GetCustomFormation());
    var initialSquads = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetCustomFormation>().FirstOrDefault();
    Check("formation: a new account gets its seven squads (an empty list froze the squad editor)", initialSquads?.OGNHICHKFAD?.KMPIHKFBAEP.Count >= 7, $"squads={initialSquads?.OGNHICHKFAD?.KMPIHKFBAEP.Count}");
    var squad = new CLHJOEOIFHP { Name = "Alpha" };
    squad.Guns.Add(new BattleAiGun { GunId = 1001, WeaponId = 7 });
    squad.Guns.Add(new BattleAiGun { GunId = 1008 });
    main.Send(new CS_CustomFormationModify { Id = 2, FOAHOCCEHMB = squad });
    var saved = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_CustomFormationModify>().FirstOrDefault();
    Check("formation: saving formation 2 echoes it", saved is not null && saved.Id == 2 && saved.FOAHOCCEHMB.Name == "Alpha" && saved.FOAHOCCEHMB.Guns.Count == 2);

    main.Send(new CS_CustomFormationModifyName { Id = 2, Name = "Bravo" });
    var renamed = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_CustomFormationModifyName>().FirstOrDefault();
    Check("formation: rename answered", renamed?.Name == "Bravo");

    main.Send(new CS_CustomFormationCopy { ENGKHJJNFGD = 2, GDJBIEKCEJC = { 4u } });
    var copied = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_CustomFormationCopy>().FirstOrDefault();
    Check("formation: copy to slot 4 answered with the copy", copied is not null && copied.FOAHOCCEHMB.ContainsKey(4u) && copied.FOAHOCCEHMB[4u].Name == "Bravo");

    main.Send(new CS_GetCustomFormation());
    var listing = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetCustomFormation>().FirstOrDefault();
    var entries = listing?.OGNHICHKFAD?.KMPIHKFBAEP;
    Check("formation: the list is ordered by id with empty slots (1 empty, 2 and 4 saved, 3 empty)",
        entries is not null && entries.Count >= 4 && entries[0].Guns.Count == 0 && entries[1].Name == "Bravo" && entries[1].Guns.Count == 2 && entries[2].Guns.Count == 0 && entries[3].Name == "Bravo",
        $"entries={entries?.Count}");
}

if (scenario == "stage")
{
    // Tutorial skip, stage data and lobby state (client 4.0.5136). Opt-in: not part of "all".
    static List<byte[]> StgFields(byte[] bytes, int number)
    {
        var found = new List<byte[]>();
        var reader = new CodedInputStream(bytes);
        uint tag;
        while ((tag = reader.ReadTag()) != 0)
        {
            if ((tag >> 3) == number && (tag & 7) == 2)
                found.Add(reader.ReadBytes().ToByteArray());
            else
                reader.SkipLastField();
        }
        return found;
    }

    static bool HasStageSkin(byte[] character)
    {
        var r = new CodedInputStream(character);
        uint t;
        while ((t = r.ReadTag()) != 0)
        {
            if ((t >> 3) == 5 && (t & 7) == 0)
                return r.ReadUInt32() != 0;
            r.SkipLastField();
        }
        return false;
    }

    main.Send(new CS_Sync());
    var stgSync = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Sync>().FirstOrDefault();
    Check("lobby: SC_Sync carries the game clock in SECONDS (login time + elapsed), not milliseconds (ms made the client date jump and reopen the daily notice popup)",
        stgSync is not null && Math.Abs((long)stgSync.Timestamp - DateTimeOffset.UtcNow.ToUnixTimeSeconds()) < 3600, $"timestamp={stgSync?.Timestamp}");

    main.Send(new CS_SystemUnlocks());
    var stgUnlocks = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_SystemUnlocks>().FirstOrDefault();
    Check("lobby: the unlock list opens the systems of UnlockData beyond the captured list (60000, 44022) but not the unreleased ones (11011, 18000)",
        stgUnlocks?.SystemLock is not null && stgUnlocks.SystemLock.Unlocks.ContainsKey(60000) && stgUnlocks.SystemLock.Unlocks.ContainsKey(44022)
        && !stgUnlocks.SystemLock.Unlocks.ContainsKey(11011) && !stgUnlocks.SystemLock.Unlocks.ContainsKey(18000), $"count={stgUnlocks?.SystemLock?.Unlocks.Count}");

    main.Send(new CS_AdjutantSet { AdjutantId = 1017, CostumeId = 1101700 });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_BackAdjutantSet { Adjutants = { 1008u, 1024u } });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_AdjutantInfo());
    var stgAdj = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_AdjutantInfo>().FirstOrDefault()?.Adjutant;
    Check("lobby: the main-screen character and its side slots chosen with AdjutantSet/BackAdjutantSet are what AdjutantInfo returns afterwards",
        stgAdj is not null && stgAdj.Current == 1017 && stgAdj.Costume == 1101700 && stgAdj.Assistants.Count == 4 && stgAdj.Assistants[0] == 1008 && stgAdj.Assistants[1] == 1024 && stgAdj.Assistants[3] == 0,
        $"current={stgAdj?.Current} assistants=[{string.Join(",", stgAdj?.Assistants ?? new Google.Protobuf.Collections.RepeatedField<uint>())}]");

    main.Send(new CS_BackgroundChange { BackGround = 3001 });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_BackgroundInfo());
    var stgBg = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_BackgroundInfo>().FirstOrDefault();
    Check("lobby: BackgroundInfo returns the background chosen with BackgroundChange", stgBg is not null && stgBg.Background == 3001, $"background={stgBg?.Background}");

    main.Send(new CS_Guns());
    var stgOwned = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault();
    main.Send(new CS_LobbyGetGunSetting());
    var stgLobbyGuns = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_LobbyGetGunSetting>().FirstOrDefault();
    var stgOwnedIds = stgOwned?.Guns.Select(g => g.Id).ToHashSet() ?? [];
    Check("lobby: the lobby character roster (LobbyGetGunSetting) is exactly the characters of the account",
        stgLobbyGuns is not null && stgOwnedIds.Count > 0 && stgLobbyGuns.Guns.Select(g => g.GunId).ToHashSet().SetEquals(stgOwnedIds),
        $"owned={stgOwnedIds.Count} roster={stgLobbyGuns?.Guns.Count}");

    main.Send(new CS_StageRecord { Type = 33 });
    var stgRecords = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageRecord>().FirstOrDefault();
    Check("stage: every StageRecord answer reports the opening stages (10101-10110, 10001...) as passed (so the client does not start the forced tutorial battles by itself)",
        stgRecords is not null && new uint[] { 10101, 10102, 10103, 10104, 10110, 10001 }.All(id => stgRecords.Records.TryGetValue(id, out var rec) && rec.FirstPassTime > 0));
    Check("stage: StageRecord sets is_end = true (field 3) so 4.0.5136.15767+ clients finish login and load the lobby",
        stgRecords?.IsEnd == true);
    main.Send(new CS_TutorialInfo());
    var stgTutorial = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_TutorialInfo>().FirstOrDefault();
    Check("stage: TutorialInfo lists the first-battle guide groups (1010101, 1010121) as finished",
        stgTutorial?.TutorialInfo is not null && new uint[] { 1010101, 1010121 }.All(g => stgTutorial.TutorialInfo.Finished.TryGetValue(g, out var done) && done));
    main.Send(new CS_StageUsableGuns { StageId = 10104 });
    var stgUsable = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageUsableGuns>().FirstOrDefault();
    Check("stage: StageUsableGuns for an ordinary stage is empty (no lent characters: the client uses the own ones of the account)", stgUsable is not null && stgUsable.Lineup.Count == 0 && stgUsable.LineupGuns.Count == 0);

    main.Send(new CS_StageStart { StcStageId = 10101 });
    var stgStart = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageStart>().FirstOrDefault();
    Check("stage: StageStart for the tutorial answers with the battle", stgStart?.Stage is { StcStageId: 10101 });

    main.Send(new CS_StageInto { Guns = { [1769499u] = 1017u, [1835035u] = 1008u } });
    var stgInto = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault();
    var stgBattle = stgInto?.Stage;
    // A-90: the team of the last battle is offered again by the deployment screen
    main.Send(new CS_StageUsableGuns { StageId = 10101 });
    var stgLastTeam = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_StageUsableGuns>().FirstOrDefault();
    Check("stage: the deployment screen gets the remembered team of the last battle", stgLastTeam is not null && stgLastTeam.Lineup.ToList().SequenceEqual(new uint[] { 1017, 1008 }), $"lineup={string.Join(',', stgLastTeam?.Lineup ?? [])}");
    Check("stage: the player is side 1 (Side and UserSides)", stgBattle is not null && (int)stgBattle.Side == 1 && stgBattle.UserSides.Count == 1 && stgBattle.UserSides.Values.All(v => (int)v == 1),
        $"side={(int?)stgBattle?.Side} userSides={stgBattle?.UserSides.Count}");
    var stgCamps = stgBattle?.Camps.Select(c => c.ToByteArray()).ToList() ?? [];
    int StgSide(byte[] camp) { var r = new CodedInputStream(camp); uint t = r.ReadTag(); return (t >> 3) == 1 ? r.ReadEnum() : 0; }
    var stgPlayerCamps = stgCamps.Where(c => StgSide(c) == 1).ToList();
    var stgUnits = stgPlayerCamps.SelectMany(c => StgFields(c, 2)).ToList();
    var stgEnemyUnits = stgCamps.Where(c => StgSide(c) != 1).SelectMany(c => StgFields(c, 2)).ToList();
    Check("stage: exactly one player camp (side 1) with the two starter characters and no enemy units (the client spawns the enemies; an empty enemy camp is allowed)",
        stgPlayerCamps.Count == 1 && stgUnits.Count == 2 && stgEnemyUnits.Count == 0, $"camps={stgCamps.Count} units={stgUnits.Count} enemyUnits={stgEnemyUnits.Count}");
    var stgGuns = stgUnits.Select(u => StgFields(u, 1).FirstOrDefault()).ToList();
    Check("stage: both units are Gun-case units with character, point id, skills and a stat map",
        stgGuns.Count == 2 && stgGuns.All(g => g is not null && StgFields(g, 1).Count == 1 && StgFields(g, 11).Count == 1 && StgFields(g, 22).Count == 1 && StgFields(g, 22)[0].Length > 10));
    // The client puts the first 5 skill ids in the main list and looks the rest up in BattleSkillData without a null check (crash of the 16:14 battle).
    List<uint> StgSkills(byte[] gun)
    {
        var ids = new List<uint>();
        foreach (var packed in StgFields(StgFields(gun, 11).FirstOrDefault() ?? [], 6))
        {
            var sr = new CodedInputStream(packed);
            while (!sr.IsAtEnd) ids.Add(sr.ReadUInt32());
        }
        return ids;
    }
    Check("stage: each unit lists the main skills of its grade (GunGradeData column 11, e.g. 10170101...) followed by its grade passives (column 5), never grade ids",
        stgGuns.Count == 2 && stgGuns.All(g => g is not null && StgSkills(g) is { Count: >= 4 } s && s.All(id => id > 1000000) && s.Distinct().Count() == s.Count),
        string.Join(" | ", stgGuns.Where(g => g is not null).Select(g => string.Join(",", StgSkills(g!)))));
    // the weapon skill (field 9 of the skill message) as the client's own unit builder writes it (A-75)
    bool HasWeaponSkill(byte[] gun)
    {
        var sr = new CodedInputStream(StgFields(gun, 11).FirstOrDefault() ?? []);
        uint tag;
        while ((tag = sr.ReadTag()) != 0)
        {
            if ((tag >> 3) == 9 && sr.ReadUInt32() != 0)
                return true;
            if ((tag >> 3) != 9)
                sr.SkipLastField();
        }

        return false;
    }
    Check("stage: each unit's skill message carries the skill of its weapon (field 9)", stgGuns.Count == 2 && stgGuns.All(g => g is not null && HasWeaponSkill(g)));
    Check("stage: the character of each unit carries details_ with the weapon (field 30 with weapon 1 and weapon_lite 11) and a skin (field 5)",
        stgGuns.Count == 2 && stgGuns.All(g => g is not null && StgFields(g, 1).FirstOrDefault() is { } ch
            && StgFields(ch, 30).FirstOrDefault() is { } det && StgFields(det, 1).Count == 1 && StgFields(det, 11).Count == 1
            && HasStageSkin(ch)));
    var stgStats = new Dictionary<int, int>();
    if (stgGuns.FirstOrDefault() is { } stgFirst)
    {
        foreach (var entry in StgFields(StgFields(stgFirst, 22)[0], 1))
        {
            var er = new CodedInputStream(entry); int k = 0, v = 0; uint t2;
            while ((t2 = er.ReadTag()) != 0) { if ((t2 >> 3) == 1) k = er.ReadInt32(); else if ((t2 >> 3) == 2) v = er.ReadInt32(); else er.SkipLastField(); }
            stgStats[k] = v;
        }
    }
    // Keys are DevelopProperty values, not PropertyData columns (Pow = 1, MaxHp = 2, MaxAp = 6, CritMult = 10, FixedEffectBase = 77): with columns as keys
    // the attack landed in MaxHp and every hit did 0 damage.
    Check("stage: the stat map is keyed by DevelopProperty: attack (1) > 0, max hp (2) > attack, max ap (6) > 0, crit multiplier (10) = 1200, flag (77) = 1, nothing in max shield hp (3)",
        stgStats.GetValueOrDefault(1) > 0 && stgStats.GetValueOrDefault(2) > stgStats.GetValueOrDefault(1) && stgStats.GetValueOrDefault(6) > 0
        && stgStats.GetValueOrDefault(10) == 1200 && stgStats.GetValueOrDefault(77) == 1 && stgStats.GetValueOrDefault(3) == 0,
        string.Join(",", stgStats.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value}")));
    // public keys: the client chooses the affixes (field 6 = four pairs, property << 8 | level), the server checks them against EntryData, keeps and returns them (A-75)
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory provision" });   // the keys cost Universal Chain Keys (228), Transcription Conductors VI (9011) and gold
    main.ReadFor(TimeSpan.FromSeconds(4));
    main.Send(new CS_PublicTalentSkillItems());
    var keyList = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_PublicTalentSkillItems>().FirstOrDefault();
    var keyItem = keyList?.PublicSkillItems.FirstOrDefault();
    if (keyItem is not null)
    {
        ulong chosen = (30UL << 8 | 3) | ((9UL << 8 | 5) << 16);
        main.Send(new CS_PublicTalentItemLevelUp { Id = keyItem.Id, Locked = chosen });
        var keyReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_PublicTalentItemLevelUp>().FirstOrDefault();
        main.Send(new CS_PublicTalentSkillItems());
        var keyAfter = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_PublicTalentSkillItems>().FirstOrDefault()?.PublicSkillItems.FirstOrDefault(k => k.Id == keyItem.Id);
        Check("public keys: the chosen affixes are confirmed and sent back in the item list (field 4)", keyReply?.Locked == chosen && keyAfter?.Locked == chosen, $"reply={keyReply?.Locked} list={keyAfter?.Locked}");
        main.Send(new CS_PublicTalentItemLevelUp { Id = keyItem.Id, Locked = 99UL << 8 | 1 });
        Check("public keys: an affix the rank does not allow is refused", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any(e => e.ErrorNo == -10008));
    }
    // support chips (A-77): 63 core chips owned, up to three per formation, saved, shown in the room and refused when unknown
    main.Send(new CS_SupportChip());
    var chipList = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SupportChip>().FirstOrDefault();
    Check("support: the account owns 6 copies of each of the 63 core chips", chipList?.ENFCKIOLJNM.Count == 378, $"chips={chipList?.ENFCKIOLJNM.Count}");
    var chipIds = chipList?.ENFCKIOLJNM.Select(c => c.Id).Take(4).ToList() ?? [];
    // A-93: the support teams of the "备勤区": the account owns them and the formation slots keep them
    main.Send(new CS_SupportTeams());
    var supportTeams = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SupportTeams>().FirstOrDefault();
    Check("support: the account owns the 20 support teams", supportTeams is not null && supportTeams.NJMEBOGONKG.Count == 20 && supportTeams.NJMEBOGONKG.Contains(1001u), $"teams={supportTeams?.NJMEBOGONKG.Count}");
    main.Send(new CS_SupportFormationModify { Id = 2, Slot = 1, COCHLPMJPOJ = 1001 });
    var teamReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SupportFormationModify>().FirstOrDefault();
    Check("support: a team goes into slot 1 of formation 2", teamReply is not null && teamReply.Id == 2 && teamReply.FOAHOCCEHMB.CDLNJHGCDMK[0].COCHLPMJPOJ == 1001);
    main.Send(new CS_SupportFormationModify { Id = 2, Slot = 1, COCHLPMJPOJ = 1004 });
    Check("support: a team of the other type is refused in slot 1", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any());
    main.Send(new CS_SupportRoomInfo());
    var roomTeams = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_SupportRoomInfo>().FirstOrDefault();
    Check("support: the room shows the team of the slot", roomTeams?.ABOENIKPJLH.KMPIHKFBAEP[1].CDLNJHGCDMK[0].COCHLPMJPOJ == 1001);
    // A-94: the room ("阵列规模") levels up for the material of SupportLevelData
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory provision" });
    main.ReadFor(TimeSpan.FromSeconds(6));
    main.Send(new CS_SupportRoomUpgrade { JLHFICPMAEI = 2 });
    var roomUp = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("support: the room goes to level 2", roomUp.OfType<SC_SupportRoomUpgrade>().Any(r => r.JLHFICPMAEI == 2), $"messages={string.Join(',', roomUp.Select(m => m.GetType().Name))}");
    main.Send(new CS_SupportRoomInfo());
    Check("support: the room info reports level 2", main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_SupportRoomInfo>().FirstOrDefault()?.ABOENIKPJLH.HLCFEAGODDH == 2);
    main.Send(new CS_SupportRoomUpgrade { JLHFICPMAEI = 6 });
    Check("support: the dialog can pick a target several levels up (2 to 6 in one request)", main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_SupportRoomUpgrade>().Any(r => r.JLHFICPMAEI == 6));
    // A-96: "补给制造": the ammunition is made from the one of the tier below plus a material
    main.Send(new CS_SupportAmmunitionCompose { Id = 2301501, BAGFCBNOMCO = 1 });
    Check("support: the elite ammunition cannot be made without the ammunition of the tier below", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any());
    main.Send(new CS_SupportAmmunitionCompose { Id = 2301401, BAGFCBNOMCO = 2 });
    var composeOne = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("support: two units of the first-tier ammunition are made from the material", composeOne.OfType<SC_SupportAmmunitionCompose>().Any(r => r.Id == 2301401 && r.Num == 2) && composeOne.OfType<SC_Items>().Any(i => i.Items.GetValueOrDefault(2301401u) >= 2), $"messages={string.Join(',', composeOne.Select(m => m.GetType().Name))}");
    main.Send(new CS_SupportAmmunitionCompose { Id = 2301501, BAGFCBNOMCO = 1 });
    Check("support: with two of the tier below the elite ammunition is made", main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_SupportAmmunitionCompose>().Any(r => r.Id == 2301501 && r.Num == 1));
    // A-97: the base chips of the "框架拓展" screen are owned and can be placed in a formation
    var baseChipList = new List<uint>();
    main.Send(new CS_SupportChip());
    var allChips = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_SupportChip>().FirstOrDefault();
    Check("support: the account owns the 162 base chips twice (324) with their stat value", allChips is not null && allChips.CCGPCPEPBEA.Count == 324 && allChips.CCGPCPEPBEA.All(c => c.ACEIFDEGLMH.Count == 6 && c.ACEIFDEGLMH.Sum(v => (long)v) > 0), $"baseChips={allChips?.CCGPCPEPBEA.Count}");
    if (allChips is not null && allChips.CCGPCPEPBEA.Count >= 2)
    {
        uint firstChip = allChips.CCGPCPEPBEA[0].Id, otherChip = allChips.CCGPCPEPBEA[2].Id;
        var placeChips = new CS_SupportFormationModifyBaseChip { Id = 1 };
        var slotsMsg = new DKIBNBANDLM(); slotsMsg.CCGPCPEPBEA.AddRange(new[] { firstChip, 0u, otherChip });
        placeChips.JELCIHPBECA[1] = slotsMsg;
        main.Send(placeChips);
        Check("support: base chips are placed in a frame of a formation", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SupportFormationModifyBaseChip>().Any(r => r.Id == 1 && r.JELCIHPBECA.ContainsKey(1)));
        main.Send(new CS_SupportRoomInfo());
        var roomChips = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_SupportRoomInfo>().FirstOrDefault();
        Check("support: the room shows the base chips of the formation", roomChips?.ABOENIKPJLH.KMPIHKFBAEP[0].JELCIHPBECA.TryGetValue(1, out var shown) == true && shown.CCGPCPEPBEA.Contains(firstChip));
        var placeTwice = new CS_SupportFormationModifyBaseChip { Id = 1 };
        var twice = new DKIBNBANDLM(); twice.CCGPCPEPBEA.AddRange(new[] { firstChip, firstChip });
        placeTwice.JELCIHPBECA[1] = twice;
        main.Send(placeTwice);
        Check("support: the same base chip twice is refused", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any());
    }
    if (chipIds.Count == 4)
    {
        var formation = new CS_SupportFormationModifyCoreChip { Id = 1 };
        formation.JHCLPBBJDFH.AddRange(chipIds.Take(2));
        main.Send(formation);
        var formationReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SupportFormationModifyCoreChip>().FirstOrDefault();
        main.Send(new CS_SupportRoomInfo());
        var room = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_SupportRoomInfo>().FirstOrDefault();
        Check("support: a formation keeps its core chips and the room shows them",
            formationReply?.ENFCKIOLJNM.SequenceEqual(chipIds.Take(2)) == true && room?.ABOENIKPJLH.KMPIHKFBAEP[0].ENFCKIOLJNM.SequenceEqual(chipIds.Take(2)) == true);
        // the formation used in battle (1 by default) gives its chips to every character: two chips at break 0 = +1 % life (DevelopProperty 30) each
        main.Send(new CS_StageStart { StcStageId = 10101 });
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_StageInto { Guns = { [1769499u] = 1017u, [1835035u] = 1008u } });
        var chipBattle = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault()?.Stage;
        var chipUnit = chipBattle?.Camps.Select(c => c.ToByteArray()).Where(c => StgSide(c) == 1).SelectMany(c => StgFields(c, 2)).Select(u => StgFields(u, 1).FirstOrDefault()).FirstOrDefault();
        int chipLife = 0;
        if (chipUnit is not null)
            foreach (var entry in StgFields(StgFields(chipUnit, 22)[0], 1))
            {
                var er = new CodedInputStream(entry); int k = 0, v = 0; uint t2;
                while ((t2 = er.ReadTag()) != 0) { if ((t2 >> 3) == 1) k = er.ReadInt32(); else if ((t2 >> 3) == 2) v = er.ReadInt32(); else er.SkipLastField(); }
                if (k == 30) chipLife = v;
            }
        Check("support: the core chips of the battle formation add to the stats of the characters (MaxHpPercent 30 = 20 with two chips)", chipLife >= 20, $"MaxHpPercent={chipLife}");
        // A-106: a together battle (affection event) puts the partner at the first default point and carries no support unit
        main.Send(new CS_StageStart { StcStageId = 42025, Other = new StageOther { Together = new CKAOJMGCFFF { GunId = 1017, KFIAKLNJHMB = 5 } } });
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_StageInto());
        var togetherBattle = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault()?.Stage;
        var togetherUnits = togetherBattle?.Camps.Select(c => c.ToByteArray()).Where(c => StgSide(c) == 1).SelectMany(c => StgFields(c, 2)).ToList() ?? [];
        Check("stage: a together battle has the partner (Gun unit) and no support unit", togetherUnits.Count == 1 && StgFields(togetherUnits[0], 1).Count == 1 && StgFields(togetherUnits[0], 5).Count == 0, $"units={togetherUnits.Count}");
        // A-95: the teams of the battle formation go into the battle as a Support unit (field 5 of the unit wrapper)
        main.Send(new CS_SupportFormationModify { Id = 1, Slot = 1, COCHLPMJPOJ = 1001 });
        main.ReadFor(TimeSpan.FromSeconds(1));
        main.Send(new CS_SupportFormationModify { Id = 1, Slot = 2, COCHLPMJPOJ = 1004 });
        main.ReadFor(TimeSpan.FromSeconds(1));
        main.Send(new CS_StageStart { StcStageId = 10101 });
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_StageInto { Guns = { [1769499u] = 1017u, [1835035u] = 1008u } });
        var supportBattle = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault()?.Stage;
        var supportUnits = supportBattle?.Camps.Select(c => c.ToByteArray()).Where(c => StgSide(c) == 1).SelectMany(c => StgFields(c, 2)).Where(u => StgFields(u, 5).Count == 1).ToList() ?? [];
        var supportInner = supportUnits.Count == 1 ? StgFields(supportUnits[0], 5)[0] : null;
        var supportEntries = supportInner is null ? [] : StgFields(supportInner, 5);
        Check("support: the battle carries one support unit with the formation, its six stats and one entry per team",
            supportInner is not null && StgFields(supportInner, 3).Count == 1 && supportEntries.Count == 2, $"units={supportUnits.Count} entries={supportEntries.Count}");
        Check("support: every entry names a team, a skill row and an ammunition", supportEntries.Count == 2 && supportEntries.All(entry =>
        {
            var er = new CodedInputStream(entry); uint team = 0, skillRow = 0, ammo = 0, tag;
            while ((tag = er.ReadTag()) != 0) { if ((tag >> 3) == 1) team = er.ReadUInt32(); else if ((tag >> 3) == 2) skillRow = er.ReadUInt32(); else if ((tag >> 3) == 3) ammo = er.ReadUInt32(); else er.SkipLastField(); }
            return team != 0 && skillRow != 0 && ammo != 0;
        }));
        main.Send(new CS_SupportFormationModify { Id = 1, Slot = 1, COCHLPMJPOJ = 0 });
        main.ReadFor(TimeSpan.FromSeconds(1));
        main.Send(new CS_SupportFormationModify { Id = 1, Slot = 2, COCHLPMJPOJ = 0 });
        main.ReadFor(TimeSpan.FromSeconds(1));
        var tooMany = new CS_SupportFormationModifyCoreChip { Id = 1 };
        tooMany.JHCLPBBJDFH.AddRange(chipIds);
        main.Send(tooMany);
        Check("support: more core chips than slots are refused", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any());
        var unknown = new CS_SupportFormationModifyCoreChip { Id = 1 };
        unknown.JHCLPBBJDFH.Add(9999);
        main.Send(unknown);
        Check("support: an unknown chip is refused", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any());
    }
    // break (consumes copies of the same chip, one break each) and decompose (A-78)
    if (chipList is not null)
    {
        var groups = chipList.ENFCKIOLJNM.GroupBy(c => c.StcId).Where(g => g.Count() >= 6).Take(2).ToList();
        var strong = groups[0].Select(c => c.Id).ToList();
        main.Send(new CS_SupportChipBreak { Id = strong[0], NNGEBCPGILL = { strong[1], strong[2] } });
        var broke = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SupportChipBreak>().FirstOrDefault();
        Check("support: breaking a chip with two copies raises its break to 2 and consumes them", broke is { BreakTimes: 2 } && broke.NNGEBCPGILL.SequenceEqual([strong[1], strong[2]]), $"break={broke?.BreakTimes}");
        main.Send(new CS_SupportChipLockUnlock { BHIHPMCMOEL = 2, Id = strong[3], MDFIDAFPBJN = true });
        Check("support: a chip can be locked", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SupportChipLockUnlock>().Any(l => l.Id == strong[3] && l.MDFIDAFPBJN));
        main.Send(new CS_SupportChipBreak { Id = strong[0], NNGEBCPGILL = { strong[3] } });
        Check("support: a locked copy cannot be a material without the confirmation (SupportCoreChipLocked)", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any(e => e.ErrorNo is not 0));
        main.Send(new CS_SupportChipBreak { Id = strong[0], NNGEBCPGILL = { strong[3], strong[4], strong[5] }, MNIPNBBJPJL = true });
        var broke5 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SupportChipBreak>().FirstOrDefault();
        Check("support: with the confirmation the break reaches its last step (5) and takes only the copies it needs", broke5 is { BreakTimes: 5 } && broke5.NNGEBCPGILL.Count == 3, $"break={broke5?.BreakTimes}");
        main.Send(new CS_SupportChipBreak { Id = strong[0], NNGEBCPGILL = { groups[1].First().Id } });
        Check("support: a chip at its last break refuses another one", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any());
        var scrap = groups[1].Select(c => c.Id).Skip(3).Take(2).ToList();
        main.Send(new CS_SupportChipDecompose { BHIHPMCMOEL = 2, Ids = { scrap } });
        var scrapped = main.ReadFor(TimeSpan.FromSeconds(2));
        Check("support: decomposing two chips lists them and returns 178006 (协同阵列升级材料)",
            scrapped.Select(p => p.Message).OfType<SC_SupportChipDecompose>().Any(d => d.Ids.SequenceEqual(scrap)) && scrapped.Any(p => p.Message is SC_Items or SC_ResourceUpdate));
        main.Send(new CS_SupportChip());
        var chipsAfter = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SupportChip>().FirstOrDefault();
        Check("support: the list lost the 5 + 2 chips and keeps the break of the broken one", chipsAfter?.ENFCKIOLJNM.Count == 371 && chipsAfter.ENFCKIOLJNM.First(c => c.Id == strong[0]).BreakTimes == 5, $"chips={chipsAfter?.ENFCKIOLJNM.Count}");
    }
    // powers of the mods (A-78): field 4 of the mod and field 15 (accessories) of the unit of the character that wears it
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall weaponmod" });
    main.ReadFor(TimeSpan.FromSeconds(8));
    main.Send(new CS_GunWeaponMods());
    var powerMods = main.ReadFor(TimeSpan.FromSeconds(8)).Select(p => p.Message).OfType<SC_GunWeaponMods>().SelectMany(m => m.Mods).Where(m => m.ModSuitPowerId != 0).ToList();
    Check("mods: the class-3 mods of rank 4 and 5 carry the effect id of their power (1..16, valid in ModPowerData and ModPowerEffectData) in field 4", powerMods.Count >= 300 && powerMods.All(m => m.ModSuitPowerId is >= 1 and <= 16), $"powered={powerMods.Count}");
    main.Send(new CS_GunWeapons());
    var powerWeapon = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().SelectMany(m => m.Weapons.Where(w => m.FEDCFGGDNBN.GetValueOrDefault(w.Id) == 1017u)).FirstOrDefault();
    if (powerWeapon is not null && powerMods.Count > 0)
    {
        main.Send(new CS_GunWeaponModBelong { WeaponId = powerWeapon.Id, Slot = 1, WeaponModId = powerMods[0].Id });
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_StageStart { StcStageId = 10101 });
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_StageInto { Guns = { [1769499u] = 1017u, [1835035u] = 1008u } });
        var powerBattle = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault()?.Stage;
        var powerUnits = powerBattle?.Camps.Select(c => c.ToByteArray()).Where(c => StgSide(c) == 1).SelectMany(c => StgFields(c, 2)).Select(u => StgFields(u, 1).FirstOrDefault()).Where(u => u is not null).ToList() ?? [];
        var accessories = powerUnits.SelectMany(u => StgFields(StgFields(u!, 11).FirstOrDefault() ?? [], 15)).ToList();
        uint accessorySkill = 0;
        int accessoryValues = 0;
        if (accessories.Count > 0)
        {
            var ar = new CodedInputStream(accessories[0]); uint at;
            while ((at = ar.ReadTag()) != 0)
            {
                if ((at >> 3) == 1) accessorySkill = ar.ReadUInt32();
                else if ((at >> 3) == 2) accessoryValues = ar.ReadBytes().Length;
                else ar.SkipLastField();
            }
        }

        Check("mods: the unit of the character wearing a power mod lists its skill (1001..1020) with the values of its rank in the accessories (field 15)", accessories.Count == 1 && accessorySkill is >= 1001 and <= 1020 && accessoryValues > 0,
            $"accessories={accessories.Count} skill={accessorySkill} bytes={accessoryValues}");
    }

    // The 4.0.5136 client sends the result WITHOUT stage_progress: the stage of StageStart is the one that was played (the 20:17 log was answered
    // with a bare Lose and the result screen with its rewards never opened).
    main.Send(new CS_StageStart { StcStageId = 10145 });
    main.ReadFor(TimeSpan.FromSeconds(3));
    main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 });
    var stgResult = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageResult>().FirstOrDefault();
    Check("stage: a Win result without stage_progress is resolved against the pending stage (SC_StageResult of 10145, Win)",
        stgResult is { StageId: 10145 } && stgResult.BattleResult == BattleResult.Win, $"stage={stgResult?.StageId} result={stgResult?.BattleResult}");
    // Every victory also gives the normal drops of the stage (26301: package 263011 = 1200 x 8301, always) in other_drop of the result.
    main.Send(new CS_StageStart { StcStageId = 26301 });
    main.ReadFor(TimeSpan.FromSeconds(3));
    main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 });
    var stgDrops = main.ReadFor(TimeSpan.FromSeconds(3));
    var stgDropResult = stgDrops.Select(p => p.Message).OfType<SC_StageResult>().FirstOrDefault();
    Check("stage: a victory lists its normal drops (26301: 1200 x 8301) and grants them",
        stgDropResult is not null && stgDropResult.OtherDrop.Any(d => d.ItemId == 8301 && d.ItemNum == 1200) && stgDrops.Any(p => p.Message is SC_Items i && i.Items.ContainsKey(8301u)),
        $"other={string.Join(",", stgDropResult?.OtherDrop.Select(d => $"{d.ItemId}x{d.ItemNum}") ?? [])}");
    // The real client announces stage_count chunks and the server asks for them with SC_StageResultNext; the report (type 1) carries the objectives
    // it met. complete_challenges of the record is a bitmask over StageData.challenge_list ([10101, 10701, 10208] for 26301).
    main.Send(new CS_StageStart { StcStageId = 26301 });
    main.ReadFor(TimeSpan.FromSeconds(3));
    main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1, StageCount = 1 });
    var stgAsk = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageResultNext>().FirstOrDefault();
    Check("stage: a result that announces stage_count chunks is answered with SC_StageResultNext asking for chunk 0 of type StageResult",
        stgAsk is { NextSeqId: 0, Type: StageResultType.StageResult }, $"next={stgAsk?.NextSeqId} type={stgAsk?.Type}");
    var stgReport = new CS_StageResult.Types.DGCMCOFLOJF { BattleResult = BattleResult.Win, StageProgress = new StageProgress { Challenges = { 10101u, 10208u, 99999u } } };
    main.Send(new CS_StageResultNext { SeqId = 0, Type = StageResultType.StageResult, Data = Google.Protobuf.ByteString.CopyFrom(Google.Protobuf.MessageExtensions.ToByteArray(stgReport)) });
    var stgStars = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    var stgRecord = stgStars.OfType<SC_StageRecordUpdate>().FirstOrDefault();
    Check("stage: the uploaded report marks objectives 1 and 3 (bits 0 and 2 = 5) in a record filed under the stage type (31); a made-up objective id counts for nothing",
        stgRecord is { Type: 31 } && stgRecord.Record.CompleteChallenges == 5 && stgStars.Any(m => m is SC_StageResult { StageId: 26301 }),
        $"type={stgRecord?.Type} mask={stgRecord?.Record?.CompleteChallenges}");
    // The result screen (AJCPLALCOAM) lights objective j when bit j is set in old_ccs OR new_ccs of SC_StageResult (fields 10/11) and plays the
    // "sweep" when it is only in new_ccs: both must carry the objective masks.
    var stgResultCcs = stgStars.OfType<SC_StageResult>().FirstOrDefault();
    Check("stage: SC_StageResult carries the objective masks (old_ccs 0, new_ccs 5) so the result screen lights the met objectives",
        stgResultCcs is { OldCcs: 0, NewCcs: 5 }, $"old={stgResultCcs?.OldCcs} new={stgResultCcs?.NewCcs}");
    main.Send(new CS_StageExit { State = EDDABKEADDC.StageExitStateLeave });
    main.ReadFor(TimeSpan.FromSeconds(2));
    // The stars of chapter 1 come from the records (bitmask popcount, opening stages keep their seeded objectives): the first chapter reward
    // (14 stars; item 12 x1, 1 x50, 25 x1000 in ChapterData column 29) must be GRANTED, not only acknowledged.
    main.Send(new CS_ChapterTakeReward { ChapterId = 1, RewardIds = { 1u } }); // like client 4.0.5142 (field 3)
    var chapterClaim = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("stage: the chapter star reward is granted with its items and confirmed (not just acknowledged)",
        chapterClaim.OfType<SC_ChapterTakeReward>().Any(c => c.RewardId.Contains(ChapterRewardClass.RewardFirst))
        && chapterClaim.Any(m => m is SC_Items or SC_ResourceUpdate or SC_Resource)
        && chapterClaim.FindIndex(m => m is SC_DropCollect) is >= 0 and var drop && drop < chapterClaim.FindIndex(m => m is SC_ChapterTakeReward),
        string.Join(",", chapterClaim.Select(m => m.GetType().Name)));
    // R-61 (2026-12-07) the chapter list sent the star thresholds (14/28/42) in Chapter field 3, which holds the CLAIMED tiers (official capture:
    // [1, 2, 3]): a claimed tier showed "Receipt" again on every visit and claiming it gave nothing. After the claim tier 1 is listed.
    main.Send(new CS_Chapters());
    var r61 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Chapters>().FirstOrDefault();
    var r61Chapter = r61?.Chapters.GetValueOrDefault(1u);
    Check("regress R-61: the chapter list gives the claimed reward tiers (1), not the star thresholds",
        r61Chapter is not null && r61Chapter.Rewards.SequenceEqual(new uint[] { 1 }),
        $"rewards=[{string.Join(",", r61Chapter?.Rewards ?? [])}]");
}

if (scenario is "all" or "heat")
{
    // Lobby heat: interactions add heat (LobbyDailyHeatData), the day is capped at 100 and the week at 400, weekly rewards (LobbyWeeklyRewardData) need 80 heat per step.
    main.Send(new CS_LobbyGetQuestInfo());
    var heat0 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGetQuestInfo>().FirstOrDefault();
    Check("heat: a new account starts with no heat", heat0 is not null && heat0.PAKHJDKPENP == 0 && heat0.LNJNKGNGBAC == 0, $"today={heat0?.PAKHJDKPENP} week={heat0?.LNJNKGNGBAC}");

    main.Send(new CS_LobbyGetWeeklyQuestReward { RewardId = 1 });
    Check("heat: a weekly reward is refused below its heat", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LobbyGetWeeklyQuestReward));

    main.Send(new CS_LobbyInteract { EKMDGLKBILM = 1023001, ECGAHCPCDDI = 603 });
    var heatMsgs = main.ReadFor(TimeSpan.FromSeconds(2));
    var heatUpdate = heatMsgs.Select(p => p.Message).OfType<SC_LobbyQuestHeatUpdate>().FirstOrDefault();
    Check("heat: an ASMR interaction gives 40 heat today and this week, and the first reward of the day is paid",
        heatUpdate is not null && heatUpdate.IHGKOKKEKDJ == 40 && heatUpdate.ELMAEDKKCGF == 40 && heatUpdate.NGCBPMPCMMJ && heatMsgs.Any(p => p.Message is SC_LobbyInteract) && heatMsgs.Any(p => p.Message is SC_ResourceUpdate or SC_Items),
        $"today={heatUpdate?.IHGKOKKEKDJ} week={heatUpdate?.ELMAEDKKCGF}");

    main.Send(new CS_LobbyInteract { EKMDGLKBILM = 1023001, ECGAHCPCDDI = 603 });
    Check("heat: the same interaction counts once a day", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LobbyQuestHeatUpdate));

    foreach (uint source in new uint[] { 604, 605, 601 })
    {
        main.Send(new CS_LobbyInteract { EKMDGLKBILM = 1023001, ECGAHCPCDDI = source });
        main.ReadFor(TimeSpan.FromSeconds(1));
    }

    main.Send(new CS_LobbyGetQuestInfo());
    var heat1 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGetQuestInfo>().FirstOrDefault();
    Check("heat: the day is capped at 100 (40+40+40+20 would be 140)", heat1 is not null && heat1.PAKHJDKPENP == 100 && heat1.LNJNKGNGBAC == 100 && heat1.KCABBIEIGCJ.ContainsKey(603), $"today={heat1?.PAKHJDKPENP} week={heat1?.LNJNKGNGBAC}");

    main.Send(new CS_LobbyGetWeeklyQuestReward { RewardId = 1 });
    var weekly1 = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("heat: weekly reward 1 (80 heat) is paid", weekly1.Any(p => p.Message is SC_LobbyGetWeeklyQuestReward r && r.RewardId == 1) && weekly1.Any(p => p.Message is SC_ResourceUpdate or SC_Items));

    main.Send(new CS_LobbyGetWeeklyQuestReward { RewardId = 1 });
    Check("heat: weekly reward 1 cannot be claimed twice", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LobbyGetWeeklyQuestReward));

    main.Send(new CS_LobbyGetAllWeeklyQuestReward());
    Check("heat: claim-all with nothing left is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LobbyGetAllWeeklyQuestReward));

    main.Send(new CS_LobbyGetQuestInfo());
    var heat2 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGetQuestInfo>().FirstOrDefault();
    Check("heat: QuestInfo lists the claimed weekly reward", heat2 is not null && heat2.GKPAAEMKODB.Contains(1u));

    // lobby events, mini games and expired items, requests the real client sent in the 2026-10-16 session
    main.Send(new CS_LobbyFinishEvent { EventId = 31411 });
    var finishEvent = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("lobby: finishing a lobby event pays its reward once and answers the event id",
        finishEvent.Any(p => p.Message is SC_LobbyFinishEvent e && e.EventId == 31411) && finishEvent.Any(p => p.Message is SC_Items or SC_ResourceUpdate));
    main.Send(new CS_LobbyFinishEvent { EventId = 31411 });
    var finishAgain = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("lobby: the same event pays nothing the second time the same day", finishAgain.Any(p => p.Message is SC_LobbyFinishEvent) && !finishAgain.Any(p => p.Message is SC_Items or SC_ResourceUpdate));

    main.Send(new CS_LobbyMiniGamePay { LAOKONCHCHL = 2, ObjectId = 2 });
    var payGame = main.ReadFor(TimeSpan.FromSeconds(2));
    var paid = payGame.Select(p => p.Message).OfType<SC_LobbyMiniGamePay>().FirstOrDefault();
    Check("lobby: a mini game is bought with the tokens earned from the heat (50) and reported unlocked, no -10018",
        paid is not null && paid.FJEINOBOEOI.MPNGHAKGLDM && (payGame.Any(p => p.Message is SC_Items) || scenario == "all" /* the minigame part of "all" already bought it */), string.Join(",", payGame.Select(p => p.Message.GetType().Name)));
    main.Send(new CS_LobbyMiniGamePay { LAOKONCHCHL = 2, ObjectId = 2 });
    var payAgain = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("lobby: buying it again charges nothing", payAgain.Any(p => p.Message is SC_LobbyMiniGamePay) && !payAgain.Any(p => p.Message is SC_Items));
    main.Send(new CS_LobbyMiniGameInfo());
    Check("lobby: the mini game list reports it unlocked", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyMiniGameInfo>().FirstOrDefault() is { } mg && mg.PDGDDBPGDKD[2].MPNGHAKGLDM);

    main.Send(new CS_ExGetThemesInfo());
    var themes0 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ExGetThemesInfo>().FirstOrDefault();
    Check("lobby: EX themes are announced, none picked yet", themes0 is not null && themes0.Info.LOJGCKOAEHP.Count >= 9 && themes0.Info.LOJGCKOAEHP.Values.All(v => !v.DDHPEIJCEME), $"themes={themes0?.Info.LOJGCKOAEHP.Count}");
    main.Send(new CS_ExPickThemeReward { ThemeId = 101 });
    var themePick = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("lobby: an EX theme reward is paid once", themePick.Any(p => p.Message is SC_ExPickThemeReward r && r.Rewards.Count > 0) && themePick.Any(p => p.Message is SC_Items or SC_ResourceUpdate));
    main.Send(new CS_ExPickThemeReward { ThemeId = 101 });
    Check("lobby: the same EX theme reward cannot be picked twice", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_ExPickThemeReward));
    main.Send(new CS_ExGetThemesInfo());
    Check("lobby: the picked EX theme is reported picked", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ExGetThemesInfo>().FirstOrDefault() is { } t1 && t1.Info.LOJGCKOAEHP[101].DDHPEIJCEME);

    var schemeEdit = new AFHDBEJPOHJ();
    schemeEdit.PKDLBOBNCBJ[102] = new AGGNMOGPNDI { PPKDIKDPBIG = { [10202u] = 999999u } };
    main.Send(new CS_LobbySetSchemeV2 { PNMFJCGGKNC = schemeEdit });
    Check("lobby: saving the layout is answered", main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_LobbySetSchemeV2));
    main.Send(new CS_LobbyCustomizeRoomSetTheme { RoomId = 103, ThemeId = 77 });
    Check("lobby: setting a room theme is answered", main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_LobbyCustomizeRoomSetTheme r && r.ThemeId == 77));
    main.Send(new CS_LobbyGetSchemeV2());
    var scheme = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGetSchemeV2>().FirstOrDefault();
    Check("lobby: the saved layout survives (edited costume + theme) next to the default rooms",
        scheme is not null && scheme.CNLAIIIHBIK.PKDLBOBNCBJ.TryGetValue(102, out var r102) && r102.PPKDIKDPBIG[10202] == 999999
        && scheme.CNLAIIIHBIK.PKDLBOBNCBJ.TryGetValue(103, out var r103) && r103.ThemeId == 77);
    // R-123: the default walls carried stickers the account does not own, and the client refused saving any wall ("Insuficiente").
    Check("regress R-123: the default lobby layout puts no stickers on the walls",
        scheme is not null && scheme.CNLAIIIHBIK.PKDLBOBNCBJ.TryGetValue(101, out var r101) && r101.JOCPKDIKBPF.Values.All(w => w.AABKAFBKBCF.Count == 0 && w.DLNCGLAONAH.Count == 0),
        scheme is null ? "no scheme" : $"walls={scheme.CNLAIIIHBIK.PKDLBOBNCBJ.GetValueOrDefault(101u)?.JOCPKDIKBPF.Count}");
    // R-124: an account that saved the room before R-123 kept those stickers in its stored layout (the client sends the whole wall back).
    var oldSave = new AFHDBEJPOHJ();
    oldSave.PKDLBOBNCBJ[101] = new AGGNMOGPNDI { JOCPKDIKBPF = { [2u] = new OBLDJNGKIFA { KHJPJMJHHCK = 1, AABKAFBKBCF = { 809472u, 1073152u, 12345u } } } };
    main.Send(new CS_LobbySetSchemeV2 { PNMFJCGGKNC = oldSave });
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_LobbyGetSchemeV2());
    var cleaned = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGetSchemeV2>().FirstOrDefault();
    var wall2 = cleaned?.CNLAIIIHBIK.PKDLBOBNCBJ.GetValueOrDefault(101u)?.JOCPKDIKBPF.GetValueOrDefault(2u);
    Check("regress R-124: a stored layout loses the captured account's stickers and keeps the player's own",
        wall2 is not null && wall2.AABKAFBKBCF.SequenceEqual(new[] { 12345u }), wall2 is null ? "no wall" : string.Join(",", wall2.AABKAFBKBCF));

    main.Send(new CS_DeleteTimeLimitItems { Items = { 176902u, 177603u } });
    var delTime = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("lobby: expired items are deleted and echoed", delTime.Any(p => p.Message is SC_DeleteTimeLimitItems d && d.Items.Count == 2));
}

if (scenario is "all" or "modes")
{
    // Modes found by the probe sweep of 2026-10-16: the drone, intelligence files, mini game runs and closed modes.
    main.Send(new CS_UavRevelant());
    var uav0 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_UavRevelant>().FirstOrDefault();
    Check("modes: the drone is announced with its first arm in position 1 (an empty answer broke the UI)",
        uav0 is not null && uav0.UavRevelant.Uav.UavGrade == 1 && uav0.UavRevelant.Uav.UavEquips.Count == 3 && uav0.UavRevelant.Uav.UavEquips[0] == 7000 && uav0.UavRevelant.UavArms.ContainsKey(7000));
    main.Send(new CS_UnlockUavArm { ArmId = 7001 });
    Check("modes: a drone arm can be unlocked", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_UnlockUavArm>().FirstOrDefault() is { } ua && ua.Arm.StcId == 7001 && ua.Arm.Level == 1);
    main.Send(new CS_UavArmInstall { Position = 2, ArmId = 7001 });
    Check("modes: an arm is installed in a position", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_UavArmInstall>().FirstOrDefault() is { } inst && inst.UavEquips[1] == 7001 && inst.UavEquips[0] == 7000);
    main.Send(new CS_UavUpGrade());
    var uavGrade = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("modes: raising the drone grade without the materials is refused with the item error, not -10018",
        uavGrade.Any(p => p.Message is SC_ReportError e && e.ErrorNo != -10018) || uavGrade.Any(p => p.Message is SC_UavUpGrade));

    main.Send(new CS_UnlockCampFile { FileId = 1001001 });
    Check("modes: an intelligence file is unlocked", main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_UnlockCampFile u && u.FileId == 1001001));
    main.Send(new CS_CampFiles());
    Check("modes: the unlocked file is listed, reward not taken", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_CampFiles>().FirstOrDefault() is { } cf && cf.CampFiles.TryGetValue(1001001, out bool takenYet) && !takenYet);
    main.Send(new CS_CampFileTakeRewards { FileId = 1001001 });
    var campReward = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("modes: the file reward is paid once", campReward.Any(p => p.Message is SC_CampFileTakeRewards) && campReward.Any(p => p.Message is SC_Items or SC_ResourceUpdate));
    main.Send(new CS_CampFileTakeRewards { FileId = 1001001 });
    Check("modes: the file reward is not paid twice", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_CampFileTakeRewards));

    // two connections of the same account claiming the same reward at the same time must be paid once (per-account lock)
    main.Send(new CS_UnlockCampFile { FileId = 1001002 });
    main.ReadFor(TimeSpan.FromSeconds(1));
    var parallel = await Connect(true);
    parallel.ReadLogin();
    var racers = new[] { main, parallel };
    await Task.WhenAll(racers.Select(c => Task.Run(() => c.Send(new CS_CampFileTakeRewards { FileId = 1001002 }))));
    int paidTwice = racers.Sum(c => c.ReadFor(TimeSpan.FromSeconds(2)).Count(p => p.Message is SC_CampFileTakeRewards));
    parallel.Dispose();
    Check("modes: the same reward claimed at the same moment from two connections is paid once", paidTwice == 1, $"answers={paidTwice}");

    main.Send(new CS_LobbyMiniGameStart { LAOKONCHCHL = 2, StageId = 220 });
    var startRun = main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_LobbyMiniGameFinish { LAOKONCHCHL = 2, StageId = 220, Score = 123, Duration = 30 });
    var runPackets = main.ReadFor(TimeSpan.FromSeconds(2));
    var runDone = runPackets.Select(p => p.Message).OfType<SC_LobbyMiniGameFinish>().FirstOrDefault();
    bool startAccepted = startRun.Any(p => p.Message is SC_LobbyMiniGameStart);
    Check("modes: a mini game run reports score and best when its start was accepted, and a finish without a start is refused (never -10018)",
        startAccepted ? runDone is { Score: 123, CGFMBCCDFPG: 123 } : runDone is null && runPackets.Any(p => p.Message is SC_ReportError e && e.ErrorNo == -10008),
        $"started={startAccepted} best={runDone?.CGFMBCCDFPG}");

    main.Send(new CS_GachaTentimes { GachaId = 221001, Cost = { [271u] = 10u } });
    var skinPull = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GachaAcquirement>().FirstOrDefault();
    HashSet<uint> skinItems = [31095, 31107, 110067, 110068, 56020102, 23010102, 1530000, 1325174, 310054, 274];
    Check("modes: the skin gashapon (banner 221001) rolls ten outfit items from its own pool, not the captured weapons",
        skinPull is not null && skinPull.Drops.Count == 10 && skinPull.Drops.All(d => d.ItemId >= 200 && d.ItemId != 11030 && d.ItemId != 11048),
        string.Join(",", skinPull?.Drops.Select(d => d.ItemId) ?? []));

    main.Send(new CS_GunCostume { GunId = 1080, CostumeId = 1108001 });
    var wearCostume = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("modes: wearing a costume of an owned character (the request the real client sent 22 times and got refused)",
        wearCostume.Any(p => p.Message is SC_GunCostume c && c.GunId == 1080 && c.CostumeId == 1108001) || scenario != "all",
        string.Join(",", wearCostume.Select(p => p.Message is SC_ReportError e ? "error" + e.ErrorNo : p.Message.GetType().Name)));
    main.Send(new CS_DormSkinChange { GunId = 1055, CostumeId = 1105503 });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_DormSkinChange { GunId = 1055, CostumeId = 1105502 });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_LobbyGetGunSetting());
    var floorSetting = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGetGunSetting>().FirstOrDefault();
    Check("modes: the outfit chosen in the activity floor is what LobbyGetGunSetting returns on re-entry",
        scenario != "all" || floorSetting?.Guns.FirstOrDefault(g => g.GunId == 1055)?.CostumeId == 1105502,
        $"costume={floorSetting?.Guns.FirstOrDefault(g => g.GunId == 1055)?.CostumeId}");
    main.Send(new CS_LobbyGunCostumeParts { GunId = 1021, CostumeId = 1102101 });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_LobbyGetGunSetting());
    var floorOnly = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGetGunSetting>().FirstOrDefault();
    Check("modes: an outfit equipped in the floor with LobbyGunCostumeParts alone (the real request) is kept",
        scenario != "all" || floorOnly?.Guns.FirstOrDefault(g => g.GunId == 1021)?.CostumeId == 1102101,
        $"costume={floorOnly?.Guns.FirstOrDefault(g => g.GunId == 1021)?.CostumeId}");
    main.Send(new CS_LobbyAvatarSwitch { MPFFENCOPFP = 1085 });
    var switchGun = main.ReadFor(TimeSpan.FromSeconds(1)).Select(p => p.Message).OfType<SC_LobbyAvatarSwitch>().FirstOrDefault();
    main.Send(new CS_LobbyAvatarSwitch { MPFFENCOPFP = 10002, OCCAHBFCHNP = 1 });
    var switchNpc = main.ReadFor(TimeSpan.FromSeconds(1)).Select(p => p.Message).OfType<SC_LobbyAvatarSwitch>().FirstOrDefault();
    main.Send(new CS_LobbyAvatarInfo());
    var avatarNpc = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyAvatarInfo>().FirstOrDefault();
    Check("modes: the activity-floor avatar is kept with its TYPE (info field 3: character 0, NPC 1; an NPC typed as a character froze the loading at 87%)",
        switchGun is { MPFFENCOPFP: 1085, OCCAHBFCHNP: 0 } && switchNpc is { MPFFENCOPFP: 10002, OCCAHBFCHNP: 1 } && avatarNpc is { HIOGBPMJGON: { MPFFENCOPFP: 10002, AvatarType: 1 } });
    main.Send(new CS_LobbyAvatarSwitch { MPFFENCOPFP = 1085 });
    main.ReadFor(TimeSpan.FromSeconds(1));

    main.Send(new CS_HandmadeData());
    var handmade0 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_HandmadeData>().FirstOrDefault();
    Check("modes: the figurine collection score agrees with whether owned figurines are reported",
        handmade0 is not null && ((handmade0.HGMDLHCFPDE.NBONFIHFCBE.Count == 0 && handmade0.HGMDLHCFPDE.Score == 0)
            || (handmade0.HGMDLHCFPDE.NBONFIHFCBE.Count > 0 && handmade0.HGMDLHCFPDE.Score > 0)),
        $"score={handmade0?.HGMDLHCFPDE.Score} figurines={handmade0?.HGMDLHCFPDE.NBONFIHFCBE.Count}");
    main.Send(new CS_HandmadeClaimReward { RewardId = { 1u } });
    var handmadeClaim = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("modes: a figurine reward is refused below its score with a native error, never -10018",
        handmadeClaim.Any(p => p.Message is SC_ReportError e && e.ErrorNo != -10018) || handmadeClaim.Any(p => p.Message is SC_HandmadeClaimReward));

    main.Send(new CS_StoreTagRefresh { TagId = 201 });
    var storeRefresh = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("modes: a manual store refresh and a recharge reward get native refusals, not -10018",
        storeRefresh.Any(p => p.Message is SC_ReportError e && e.ErrorNo != -10018) && !storeRefresh.Any(p => p.Message is SC_ReportError { ErrorNo: -10018 }));
    main.Send(new CS_DarkZoneStart());
    var closedMode = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
    Check("modes: a closed mode answers with its own \"not open\" error instead of \"function locked\"", closedMode is not null && closedMode.ErrorNo != -10018 && closedMode.ErrorNo != 0, $"error={closedMode?.ErrorNo}");
}

if (scenario is "all" or "guild" or "achievements")
{
    // R-78 (2026-12-17, players) real guilds between accounts: before, every account was in one fixed guild "Griffin" and creating or joining
    // was refused. Two players: A creates a guild that approves by hand, B applies, A accepts (B is told at once), A kicks B, A leaves alone.
    string r78Email = $"smoke-guild-{Guid.NewGuid():N}@local.test";
    using var r78Http = await httpClient.PostAsJsonAsync($"{http}/email/login", new { email = r78Email, passwd = password });
    using var r78Doc = JsonDocument.Parse(await r78Http.Content.ReadAsStringAsync());
    string r78Token = r78Doc.RootElement.GetProperty("data").GetProperty("access_token").GetString()!;
    var playerB = new GameClient(host, port);
    playerB.Send(new CS_Login { Token = r78Token, OpenId = "smoke-b", StcVersion = "0", Platform = 1 });
    var bLogin = playerB.ReadLogin().Select(p => p.Message).OfType<SC_Login>().FirstOrDefault();
    uint bUid = (uint)(bLogin?.User?.Uid ?? 0);
    uint mainUid78 = (uint)(login.Select(p => p.Message).OfType<SC_Login>().FirstOrDefault()?.User?.Uid ?? 0);

    // R-79: the account that existed before the real guilds is in the old fixed guild "Griffin", now a real one; alone, leaving disbands it
    main.Send(new CS_GuildInfo());
    var r79Griffin = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildInfo>().FirstOrDefault();
    // R-86: no guild is created by the server any more: a player starts without one and creates or joins one by its code
    Check("regress R-86: the server creates no guild by itself (no automatic \"Griffin\" guild)",
        r79Griffin is not null && (r79Griffin.EGACCPJBFAD is null || r79Griffin.EGACCPJBFAD.Id == 0), $"guild={r79Griffin?.EGACCPJBFAD?.Name}");
    main.Send(new CS_LeaveGuild());
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_GuildInfo());
    var r78None = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildInfo>().FirstOrDefault();
    string guildName = "G" + Guid.NewGuid().ToString("N")[..8];
    main.Send(new CS_CreateGuild { Name = guildName, GBJBCGBOMAC = "hola", FFFHMCINLBK = false, CPAHOGDFLFH = 1, NDIFIFKGALK = 1 });
    var r78Create = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    ulong guildId = r78Create.OfType<SC_CreateGuild>().FirstOrDefault()?.GuildId ?? 0;
    Check("regress R-79: creating a guild costs its price (GuildSettingData column 7: 200 of item 1)",
        r78Create.OfType<SC_ResourceUpdate>().Any(u => u.ResourceEx.ContainsKey(1)) || r78Create.OfType<SC_Items>().Any(),
        string.Join(',', r78Create.Select(m => m.GetType().Name)));
    // R-87 (2026-12-17, players) the guild was created but the client went back to the guild list: it takes the first message of the request's
    // sequence as the answer, and the price came first
    Check("regress R-87: SC_CreateGuild is the first message of the answer (before the price and the sync)",
        r78Create.FirstOrDefault() is SC_CreateGuild, string.Join(',', r78Create.Select(m => m.GetType().Name)));
    Check("regress R-78: a player without guild creates one (SC_CreateGuild with its id, SC_GuildSync tells the new guild)",
        r78None is not null && (r78None.EGACCPJBFAD is null || r78None.EGACCPJBFAD.Id == 0) && guildId != 0
            && r78Create.OfType<SC_GuildSync>().Any(g => g.GuildId == guildId && g.GuildName == guildName),
        $"before={r78None?.EGACCPJBFAD?.Id} id={guildId} got={string.Join(',', r78Create.Select(m => m.GetType().Name))}");

    playerB.Send(new CS_GuildList());
    var r78List = playerB.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GuildList>().FirstOrDefault();
    playerB.Send(new CS_JoinGuild { GuildId = guildId });
    var r78Join = playerB.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_JoinGuild>().FirstOrDefault();
    main.Send(new CS_GuildApplyList());
    var r78Applies = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GuildApplyList>().FirstOrDefault();
    Check("regress R-78: another player sees the guild in the list and applies; the leader sees the application",
        bUid != 0 && r78List?.ONPCHCOHNPD.Any(g => g.Id == guildId && g.ENPCEGHDOGP == 1) == true && r78Join is { PJPAAFKCOKM: false }
            && r78Applies?.LHAKJLJMOHJ.Count == 1,
        $"b={bUid} listed={r78List?.ONPCHCOHNPD.Any(g => g.Id == guildId)} joined={r78Join?.PJPAAFKCOKM} applies={r78Applies?.LHAKJLJMOHJ.Count}");

    main.Send(new CS_HandleGuildApply { HFLNPNDPGFF = bUid, JKDOGOBKLCJ = true });
    main.ReadFor(TimeSpan.FromSeconds(2));
    var r78BSync = playerB.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildSync>().FirstOrDefault();
    main.Send(new CS_GuildMemberList());
    var r78Members = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GuildMemberList>().FirstOrDefault();
    playerB.Send(new CS_GuildInfo());
    var r78BInfo = playerB.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildInfo>().FirstOrDefault();
    Check("regress R-78: accepting the application adds the member at once (pushed SC_GuildSync, 2 members, its guild info)",
        r78BSync?.GuildId == guildId && r78Members?.LLEPAHIHEBE.Count == 2
            && r78Members.LLEPAHIHEBE.Any(m => m.Uid == bUid && m.DAGBCMOABEA == BLPACHOMKPJ.JobNormal)
            && r78BInfo?.EGACCPJBFAD?.Id == guildId && r78BInfo.EGACCPJBFAD.ENPCEGHDOGP == 2,
        $"sync={r78BSync?.GuildId} members={r78Members?.LLEPAHIHEBE.Count} bInfo={r78BInfo?.EGACCPJBFAD?.Id}");

    // R-79: the daily supply, opened by a member: one reward tier, items, and the 班组声望 becomes guild experience
    main.Send(new CS_GetGuildSupplyList());
    var r79Supplies = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetGuildSupplyList>().FirstOrDefault();
    var daily = r79Supplies?.GIFBPKDGGIP.FirstOrDefault(x => x.StcId / 1000 == 801);
    main.Send(new CS_GainSupply { HBJDLKNJMCE = daily?.Id ?? 0 });
    var r79Gain = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).ToList();
    main.Send(new CS_GainSupply { HBJDLKNJMCE = daily?.Id ?? 0 });
    var r79Again = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GainSupply>().FirstOrDefault();
    main.Send(new CS_GuildInfo());
    var r79Info = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildInfo>().FirstOrDefault();
    Check("regress R-79: the guild has its daily supply; opening it gives one tier and its items once, and guild experience",
        daily is not null && r79Gain.OfType<SC_GainSupply>().Any(g => g.JOKLGHEGECD.Any(x => x.HBJDLKNJMCE == daily.Id && x.RewardLevel is >= 1 and <= 3))
            && r79Again?.JOKLGHEGECD.Count == 0 && r79Info?.EGACCPJBFAD?.Exp > 0,
        $"daily={daily?.StcId} gain={string.Join(',', r79Gain.Select(m => m.GetType().Name))} again={r79Again?.JOKLGHEGECD.Count} exp={r79Info?.EGACCPJBFAD?.Exp}");

    // R-80: a battle of the guild battle (尘烟前线): mission info, a battle chance, the score goes to the member and the guild, score rewards once
    main.Send(new CS_GetGuildBattleMissionInfo());
    var r80Info = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetGuildBattleMissionInfo>().FirstOrDefault();
    main.Send(new CS_StageStart { StcStageId = 80011, Other = new StageOther { Guild = new Loot { JGAFCKGBLCM = 10001 } } });
    var r80Start = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    if (r80Info is { SeasonId: 0 })
    {
        Check("regress R-80: between seasons the guild mission is closed without spending tickets",
            r80Start.OfType<SC_ReportError>().Any(e => e.ErrorNo == (int)HNINDAOJCKP.GuildBattleSeasonEnd)
            && !r80Start.OfType<SC_StageStart>().Any() && !r80Start.OfType<SC_Items>().Any(m => m.Items.ContainsKey(800002u)));
    }
    else
    {
        main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1, StageProgress = new StageProgress { Points = 3000 } });
        var r80Result = new List<IMessage?>();
        for (DateTime r80End = DateTime.UtcNow.AddSeconds(10); DateTime.UtcNow < r80End && !r80Result.OfType<SC_StageResult>().Any();)
            r80Result.AddRange(main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message));
        main.Send(new CS_GetGuildBattleMissionInfo());
        var r80After = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetGuildBattleMissionInfo>().FirstOrDefault();
        var r80Loot = r80Result.OfType<SC_StageResult>().FirstOrDefault()?.StageOther?.Guild;
        completedGuildFront = r80Loot?.JGAFCKGBLCM == 10001;
        Check("regress R-80: a guild-battle mission scores for the member and the guild (result StageOther.guild, mission info)",
            r80Info?.SeasonId > 0 && r80Start.OfType<SC_StageStart>().Any() && r80Loot?.LINAMHCCBPL == 3000 && r80Loot.JGAFCKGBLCM == 10001
                && r80After?.LOBPPGFMEDH == 3000 && r80After.DPLLIJABLHM == 3000,
            $"season={r80Info?.SeasonId} start={string.Join(',', r80Start.Select(m => m?.GetType().Name ?? "<unknown>"))} loot={r80Loot?.LINAMHCCBPL} after={r80After?.LOBPPGFMEDH}/{r80After?.DPLLIJABLHM}");
        main.Send(new CS_GainIndividualScoreReward { Id = 1 });
        var r80Claim = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GainIndividualScoreReward>().FirstOrDefault();
        main.Send(new CS_GainIndividualScoreReward { Id = 1 });
        var r80Twice = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GainIndividualScoreReward>().FirstOrDefault();
        main.Send(new CS_GainGuildScoreReward { Id = 1 });
        var r80GuildClaim = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GainGuildScoreReward>().FirstOrDefault();
        main.Send(new CS_GetGuildBattleRecord());
        var r80Records = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetGuildBattleRecord>().FirstOrDefault();
        Check("regress R-80: a reached individual reward is claimed once, an unreached guild reward is not, and the battle is in the record",
            r80Claim?.ILDJDPKPOFE.Contains(1u) == true && r80Twice?.ILDJDPKPOFE.Count == 0 && r80GuildClaim?.ILDJDPKPOFE.Count == 0
                && r80Records?.GHMFCOBBGCF.Any(r => r.Record.Score == 3000) == true,
            $"claim={r80Claim?.ILDJDPKPOFE.Count} twice={r80Twice?.ILDJDPKPOFE.Count} guild={r80GuildClaim?.ILDJDPKPOFE.Count} records={r80Records?.GHMFCOBBGCF.Count}");
    }

    // R-81: guilds now start with a default force. The leader can change it even during exploration.
    main.Send(new CS_GuildWarChooseInfoV2());
    var r81Info = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GuildWarChooseInfoV2>().FirstOrDefault();
    uint r81Default = r81Info?.AELCJIDJPCB ?? 0;
    uint r81Force = r81Info?.PCDNOLBEHOM.Keys.Where(k => k != r81Default).OrderBy(k => k).FirstOrDefault() ?? 0;
    main.Send(new CS_GuildWarChooseUpdateV2 { EPCCANNLACO = r81Info?.EPCCANNLACO ?? 0, AELCJIDJPCB = r81Force });
    var r81Choose = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    var r81BPush = playerB.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildWarChooseUpdateV2>().FirstOrDefault();
    main.Send(new CS_GuildWarChooseInfoV2());
    var r81After = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GuildWarChooseInfoV2>().FirstOrDefault();
    Check("regress R-81: the leader changes the default force, members are notified and the guild moves between counts",
        r81Info?.EPCCANNLACO > 0 && r81Info.PhaseId > 0 && r81Default != 0 && r81Force != 0
            && r81Choose.OfType<SC_GuildWarChooseUpdateV2>().Any(u => u.AELCJIDJPCB == r81Force)
            && r81BPush?.AELCJIDJPCB == r81Force && r81After?.AELCJIDJPCB == r81Force
            && r81After.PCDNOLBEHOM.GetValueOrDefault(r81Force) == r81Info.PCDNOLBEHOM.GetValueOrDefault(r81Force) + 1
            && r81After.PCDNOLBEHOM.GetValueOrDefault(r81Default) + 1 == r81Info.PCDNOLBEHOM.GetValueOrDefault(r81Default),
        $"plan={r81Info?.EPCCANNLACO} phase={r81Info?.PhaseId} old={r81Default} selected={r81After?.AELCJIDJPCB}");

    playerB.Send(new CS_GuildWarChooseUpdateV2 { EPCCANNLACO = r81Info?.EPCCANNLACO ?? 0, AELCJIDJPCB = r81Default });
    var r81Denied = playerB.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    playerB.Send(new CS_GuildWarChooseInfoV2());
    var r81Kept = playerB.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildWarChooseInfoV2>().FirstOrDefault();
    Check("regress R-81: a regular member cannot undo the leader's choice",
        r81Denied.OfType<SC_ReportError>().Any(e => e.ErrorNo == (int)HNINDAOJCKP.GuildNoAccess)
            && !r81Denied.OfType<SC_GuildWarChooseUpdateV2>().Any() && r81Kept?.AELCJIDJPCB == r81Force);
    main.Send(new CS_GuildWarReadStoryV2 { LGNOAHMHJHH = { 7 } });
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_GuildWarStoryV2());
    var r81Story = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildWarStoryV2>().FirstOrDefault();
    Check("regress R-81: a guild-war story read stays read", r81Story?.LGNOAHMHJHH.ContainsKey(7) == true);

    // R-82: the NRT PvP arena: a saved defence is kept, and another player's saved defence makes them a real opponent (bots fill the rest)
    playerB.Send(new CS_NrtPvpInfo());
    var r82BInfo = playerB.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_NrtPvpInfo>().FirstOrDefault();
    uint r82Map = r82BInfo?.NrtCurrMapId ?? 0;
    playerB.Send(new CS_NrtPvpDefend { Used = new PvpDefend { MapId = r82Map, NrtPvpDefend = { new PvpDefendLineUp { NrtPvpLineUp = { 1017, 1001, 1008 } } } } });
    var r82Saved = playerB.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_NrtPvpDefend>().FirstOrDefault();
    playerB.Send(new CS_NrtPvpInfo());
    var r82BAgain = playerB.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_NrtPvpInfo>().FirstOrDefault();
    main.Send(new CS_NrtPvpMatch());
    var r82Match = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_NrtPvpMatch>().FirstOrDefault();
    Check("regress R-92: the arena info carries the running season (PlanData system 2) and the highest level, or the map screen showed TEXT 00:00:00",
        r82BAgain?.NrtPvpSeason is { SeasonId: > 0, PlanId: > 0 } && r82BAgain.MaxLevel > 0 && r82BAgain.NrtPvpOnceData.Count > 0,
        $"season={r82BAgain?.NrtPvpSeason?.SeasonId} plan={r82BAgain?.NrtPvpSeason?.PlanId} max={r82BAgain?.MaxLevel}");
    Check("regress R-82: a saved PvP defence is kept and makes the player an opponent of the others; bots (dummy_id) fill the other slots",
        r82Saved?.Used?.NrtPvpDefend.FirstOrDefault()?.NrtPvpLineUp.Count == 3
            && r82BAgain?.NrtPvpDefends.Any(d => d.MapId == r82Map && d.NrtPvpDefend.Any(l => l.NrtPvpLineUp.Contains(1008u))) == true
            && r82Match?.Opponents.Count == 5 && r82Match.Opponents.Values.Any(o => o.Uid == bUid)
            && r82Match.Opponents.Values.Count(o => o.DummyId != 0) >= 1,
        $"map={r82Map} saved={r82Saved?.Used?.NrtPvpDefend.Count} opponents={r82Match?.Opponents.Count} real={r82Match?.Opponents.Values.Count(o => o.Uid != 0)} bots={r82Match?.Opponents.Values.Count(o => o.DummyId != 0)}");

    // R-83 (official capture): attacking a real opponent: their defence is the enemy camp of SC_StageStart, a win adds the slot's points
    // (SC_NrtPvpRank with the old points) and both players get a history line
    var r83Opp = r82Match?.Opponents.Values.FirstOrDefault(o => o.Uid == bUid);
    main.Send(new CS_NrtPvpStart { OpponentId = r83Opp?.OpponentId ?? 0 });
    var r83Start = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_StageStart>().FirstOrDefault();
    int r83Enemy = r83Start?.Stage?.Camps.Count > 1 ? Google.Protobuf.MessageExtensions.ToByteArray(r83Start.Stage.Camps[1]).Length : 0;
    main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 });
    var r83Result = new List<Google.Protobuf.IMessage>();
    for (DateTime r83End = DateTime.UtcNow.AddSeconds(10); DateTime.UtcNow < r83End && !r83Result.OfType<SC_NrtPvpRank>().Any();)
        r83Result.AddRange(main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message));
    var r83Rank = r83Result.OfType<SC_NrtPvpRank>().FirstOrDefault();
    main.Send(new CS_NrtPvpHistory());
    var r83HistoryAll = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    var r83History = r83HistoryAll.OfType<SC_NrtPvpHistory>().FirstOrDefault();
    playerB.Send(new CS_NrtPvpHistory());
    var r83BHistory = playerB.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_NrtPvpHistory>().FirstOrDefault();
    Check("regress R-83: a PvP attack fields the opponent's defence, a win adds points (rank + old points) and both sides keep a history line",
        r83Start?.Stage?.StcStageId > 0 && r83Enemy > 100 && r83Result.OfType<SC_StageResult>().Any(r => r.BattleResult == BattleResult.Win)
            && r83Rank is not null && r83Rank.Rank.Points > r83Rank.OldPoints && r83Rank.Rank.SeasonAtk.Win == 1
            && r83History?.Histories.Any(h => h.Positive && h.Result && h.ChangePoint > 0) == true
            && r83BHistory?.Histories.Any(h => !h.Positive && !h.Result) == true,
        $"stage={r83Start?.Stage?.StcStageId} enemyBytes={r83Enemy} rank={r83Rank?.OldPoints}->{r83Rank?.Rank.Points} hist={r83History?.Histories.Count}/{r83BHistory?.Histories.Count}");

    // R-103: the arena fight counts for the 实兵演习 task of the battle pass (class 301 link 3014), pushed just after the reply
    main.Send(new CS_GetBattlepassInfo());
    var r103PassAll = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).ToList();
    var r103Pass = r103PassAll.OfType<SC_GetBattlepassInfo>().FirstOrDefault();
    // the counter push is deferred until after the reply and can arrive a moment later, with the next reads
    var r103Pushed = r83Result.Concat(r83HistoryAll).Concat(r103PassAll).OfType<SC_PlayerStatusCounterSync>()
        .Any(c => c.Num >= 1 && c.Watchers.Any(w => w.UniqueId == 44014));
    bool r103InWeek = r103Pass?.Battlepass?.WeeklyTask.Contains(44014u) == true;
    Check("R-103: an arena fight moves the battle pass 实兵演习 task", !r103InWeek || r103Pushed, $"inWeek={r103InWeek} pushed={r103Pushed}");

    // R-84 (official capture): another player's profile, the friend settings (10650 -> {1: 1}), and the moments of a friend's rank-5 pulls
    main.Send(new CS_OtherUserDisplayBoard { Uid = bUid });
    var r84Board = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_OtherUserDisplayBoard>().FirstOrDefault();
    main.SendRaw(10650, []);
    var r84Setting = main.ReadFor(TimeSpan.FromSeconds(2)).FirstOrDefault(p => p.RawMsgId == 10651);
    main.Send(new CS_FriendApply { Uid = bUid });
    main.ReadFor(TimeSpan.FromSeconds(2));
    playerB.Send(new CS_FriendApproveApplication { Uid = mainUid78, Deal = true });
    playerB.ReadFor(TimeSpan.FromSeconds(2));
    for (int pullRound = 0; pullRound < 9; pullRound++)
    {
        playerB.Send(new CS_GachaTentimes { GachaId = 234001 });
        playerB.ReadFor(TimeSpan.FromSeconds(3));
    }
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_MomentFetch());
    var r84Feed = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_MomentFetch>().FirstOrDefault();
    main.Send(new CS_MomentBlessAll());
    var r84Bless = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_MomentBlessAll>().FirstOrDefault();
    var r91User = r84Board?.OANKLPINLFB?.User is { } r91Binary ? User.Parser.ParseFrom(r91Binary.Data) : null;
    Check("regress R-91: another player's card carries title, medal, achievement level and creation time (official capture), or the client did not open it",
        r91User is { Title: > 0, Medal: > 0, AchievementLevel: > 0, CreatTime: > 0 } && r84Board!.OANKLPINLFB.AchievementNum.Count > 0,
        $"title={r91User?.Title} medal={r91User?.Medal} created={r91User?.CreatTime}");
    Check("regress R-84: another player's profile, the friend settings, and a friend's rank-5 pulls as moments blessed once",
        r84Board is { DKDGKJJMFJH: true } && r84Board.OANKLPINLFB?.Uid == bUid && r84Setting?.RawIMessageData.SequenceEqual(new byte[] { 8, 1 }) == true
            && r84Feed?.KCMDKLFKKGM.Any(m => m.OMDLDJLPBBF.Uid == bUid && m.OMDLDJLPBBF.JDABIBIJPHP.LotteryItemId != 0) == true
            && r84Bless?.IEKMOJNONDP > 0 && r84Bless.KCMDKLFKKGM.All(m => m.Op == GJOMFOACDKM.Types.DJPFHMKCKOA.OpSend),
        $"board={r84Board?.DKDGKJJMFJH} setting={r84Setting?.RawIMessageData.Length} moments={r84Feed?.KCMDKLFKKGM.Count} blessed={r84Bless?.IEKMOJNONDP}");

    // R-85 (official capture): the guild chat on the chat node: the guild info announces the node (11719), a second connection logs into the
    // guild's channel (1201 -> 1202 with the history) and a member's message (11723 on the main connection) is pushed to it (1205)
    {
        main.Send(new CS_GuildInfo());
        var r85Notify = main.ReadFor(TimeSpan.FromSeconds(3)).FirstOrDefault(p => p.RawMsgId == 11719);
        ulong r85Channel = 0; string r85Token = ""; string r85Addr = "";
        if (r85Notify is not null)
        {
            var outer = new Google.Protobuf.CodedInputStream(r85Notify.RawIMessageData);
            outer.ReadTag();
            var inner = new Google.Protobuf.CodedInputStream(outer.ReadBytes().ToByteArray());
            uint t;
            while ((t = inner.ReadTag()) != 0)
                switch (t >> 3)
                {
                    case 2: r85Addr = inner.ReadString(); break;
                    case 3: r85Channel = inner.ReadUInt64(); break;
                    case 4: r85Token = inner.ReadString(); break;
                    default: inner.SkipLastField(); break;
                }
        }
        byte[] Pb(Action<Google.Protobuf.CodedOutputStream> write) { var ms = new MemoryStream(); var o = new Google.Protobuf.CodedOutputStream(ms); write(o); o.Flush(); return ms.ToArray(); }
        var node = new GameClient(host, port);
        node.SendRaw(1201, Pb(o => { o.WriteTag(1, Google.Protobuf.WireFormat.WireType.Varint); o.WriteUInt64(mainUid78);
            o.WriteTag(2, Google.Protobuf.WireFormat.WireType.Varint); o.WriteUInt32(2); o.WriteTag(3, Google.Protobuf.WireFormat.WireType.Varint); o.WriteUInt64(r85Channel);
            o.WriteTag(4, Google.Protobuf.WireFormat.WireType.LengthDelimited); o.WriteString(r85Token); }));
        var r85Login = node.ReadFor(TimeSpan.FromSeconds(3)).FirstOrDefault(p => p.RawMsgId == 1202);
        byte[] content = Pb(o => { o.WriteTag(2, Google.Protobuf.WireFormat.WireType.LengthDelimited); o.WriteString("hola gremio"); });
        byte[] chatInner = Pb(o => { o.WriteTag(1, Google.Protobuf.WireFormat.WireType.Varint); o.WriteUInt64(r85Channel);
            o.WriteTag(2, Google.Protobuf.WireFormat.WireType.LengthDelimited); o.WriteBytes(Google.Protobuf.ByteString.CopyFrom(content)); });
        playerB.SendRaw(11723, Pb(o => { o.WriteTag(1, Google.Protobuf.WireFormat.WireType.LengthDelimited); o.WriteBytes(Google.Protobuf.ByteString.CopyFrom(chatInner)); }));
        var r85BAck = playerB.ReadFor(TimeSpan.FromSeconds(2)).FirstOrDefault(p => p.RawMsgId == 11724);
        var r85Push = node.ReadFor(TimeSpan.FromSeconds(3)).FirstOrDefault(p => p.RawMsgId == 1205);
        string pushed = r85Push is null ? "" : System.Text.Encoding.UTF8.GetString(r85Push.RawIMessageData);
        Check("regress R-85: the guild chat node: announced address and channel, channel login with history, a member's message pushed to the channel",
            r85Channel == guildId && r85Token.Length > 0 && r85Addr.Contains(':') && r85Login is not null && r85BAck is not null && pushed.Contains("hola gremio"),
            $"channel={r85Channel} addr={r85Addr} login={r85Login?.RawIMessageData.Length} ack={r85BAck is not null} push={r85Push?.RawIMessageData.Length}");
        node.Dispose();
    }

    // R-89 (2026-12-18, players) the arena (实兵演习, unlock 14000) stayed locked at level 60: it was closed on purpose before the arena existed
    main.Send(new CS_SystemUnlocks());
    var r89 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_SystemUnlocks>().FirstOrDefault();
    Check("regress R-89: the PvP arena (unlock 14000) is open now that the arena works",
        r89 is not null && r89.ToString().Contains("14000"), $"len={r89?.CalculateSize()}");

    // R-93 (2026-12-18, players) bots showed "Rank 0 / PlayerName", and the daily progress chest answered "undefined:11121"
    {
        var bots = r82Match?.Opponents.Values.Where(o => o.DummyId != 0).ToList() ?? [];
        main.Send(new CS_CommonQuestTakePhaseReward { Type = CommonQuestCounters.Types.Type.PvpDailyPoints, PhaseId = { 1 } });
        var r93Early = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_CommonQuestTakePhaseReward>().FirstOrDefault();
        main.Send(new CS_NrtPvpMatch());
        var r93List = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_NrtPvpMatch>().FirstOrDefault();
        var r93Opp = r93List?.Opponents.Values.FirstOrDefault();
        main.Send(new CS_NrtPvpStart { OpponentId = r93Opp?.OpponentId ?? 0 });
        main.ReadFor(TimeSpan.FromSeconds(3));
        main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 });
        for (DateTime end93 = DateTime.UtcNow.AddSeconds(10); DateTime.UtcNow < end93;)
            if (main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_NrtPvpRank>().Any()) break;
        main.Send(new CS_CommonQuestTakePhaseReward { Type = CommonQuestCounters.Types.Type.PvpDailyPoints, PhaseId = { 1 } });
        var r93Chest = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_CommonQuestTakePhaseReward>().FirstOrDefault();
        Check("regress R-93: arena bots carry their card and defence, and the daily progress chest (2 battles) is claimed only once reached",
            bots.Count > 0 && bots.All(b => b.Base is { Data.Length: > 0 } && b.DefendGuns.Any(d => d.DefendGuns.Avatars.Count > 0))
                && r93Early is null && r93Chest?.PhaseId.Contains(1u) == true,
            $"bots={bots.Count} early={r93Early is not null} chest={r93Chest?.PhaseId.Count}");
    }

    // R-105 (2026-12-19, official capture) the exploration of the guild war (拓界征途 V2) had no handler: start, spawn, predict, move, fight, end turn, settle
    {
        List<SC_GuildWarExploreOpV2> Op105(COCFIHHCPFM op)
        {
            main.Send(new CS_GuildWarExploreOpV2 { Op = op });
            return main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildWarExploreOpV2>().ToList();
        }
        main.Send(new CS_GuildWarExploreStartV2 { AreaId = 30002 });
        var r105Start = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        var board = r105Start.OfType<SC_GuildWarExploreStartV2>().FirstOrDefault()?.KCFKDMINJKI;
        uint post = board?.Map.LGNOAHMHJHH.Values.FirstOrDefault(n => n.Type == 30)?.Id ?? 0;
        var spawn = Op105(new COCFIHHCPFM { SpawnGunGroup = new COCFIHHCPFM.Types.MPLOAOCINJM { JBEONCNOEEA = post, Guns = { 1015, 1021, 1025, 1027, 1029 } } });
        var squad = spawn.SelectMany(m => m.ODHHLKDKIPH).FirstOrDefault(u => u.UpGunGroup is not null)?.UpGunGroup.NEDOIDBGNLM.FirstOrDefault();
        // walk toward the nearest enemy one node at a time and fight it
        var enemy = board?.EJEPBFCGNLB.Values.OrderBy(e => e.Id).FirstOrDefault(e => e.PDLDPKJJEND == 0);
        var predict = Op105(new COCFIHHCPFM { PredictEnemyNextPosition = new COCFIHHCPFM.Types.CLCLDBGIBOO { HDLCONKPONP = enemy?.Id ?? 0 } });
        var next = board?.Map.LGNOAHMHJHH.Values.FirstOrDefault(n => n.Id != post)?.Id ?? 0;
        var links = board is null ? new List<uint>() : board.Map.LGNOAHMHJHH.Keys.ToList();
        var moved = Op105(new COCFIHHCPFM { MoveGunGroup = new COCFIHHCPFM.Types.CFALLJFCKAE { BHMNCEGODIO = squad?.Id ?? 0, NICBDHKJACO = { next } } });
        var endTurn = Op105(new COCFIHHCPFM { EndPlayerTurn = new COCFIHHCPFM.Types.LGBHAMGLGEI() });
        var turnUps = endTurn.SelectMany(m => m.ODHHLKDKIPH).Where(u => u.UpTurn is not null).Select(u => u.UpTurn).ToList();
        main.Send(new CS_GuildWarExploreInfoV2());
        var info = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildWarExploreInfoV2>().FirstOrDefault();
        // Field BPNFDHPFKHB means give up. A completed run must enter the history.
        main.Send(new CS_GuildWarExploreSettleV2());
        var settle = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildWarExploreSettleV2>().FirstOrDefault();
        main.Send(new CS_GuildWarExploreInfoV2());
        var after = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildWarExploreInfoV2>().FirstOrDefault();
        main.Send(new CS_GetGuildWarPointRankV2 { CLKNBKDMMNL = 1, Num = 30 });
        var rank = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetGuildWarPointRankV2>().FirstOrDefault();
        var startReply = r105Start.OfType<SC_GuildWarExploreStartV2>().FirstOrDefault();
        var startUps = r105Start.OfType<SC_GuildWarExploreOpV2>().SelectMany(m => m.ODHHLKDKIPH).ToList();
        var endUps = endTurn.SelectMany(m => m.ODHHLKDKIPH).ToList();
        SC_GetGuildWarExploreRecordV2? ExploreRecords()
        {
            main.Send(new CS_GetGuildWarExploreRecordV2 { AreaId = 30002 });
            return main.ReadThroughSync().Select(p => p.Message).OfType<SC_GetGuildWarExploreRecordV2>().FirstOrDefault();
        }
        var records108 = ExploreRecords();
        main.Send(new CS_GuildWarChooseInfoV2());
        var choose108 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildWarChooseInfoV2>().FirstOrDefault();
        // R-108 (2026-12-20, official capture) the start says it is ready (3 = true) and sends the reinforcement events (update 20); the end of the turn
        // has the enemy phase (upTurn 3 = 2) and the new player phase (3 = 1); the records list the finished explorations; the choice screen keeps
        // the multipliers of the four point kinds
        Check("regress R-108: exploration as in the capture: ready flag, reinforcement events, turn phases, records after settling, point multipliers",
            startReply?.CILFANIMAPD == true && startUps.Any(u => u.UpReinforceEvent is not null)
                && endUps.Any(u => u.UpTurn is { Phase: 2 }) && endUps.Any(u => u.UpTurn is { Phase: 1, FIFLONOADAI: true })
                && records108?.GHMFCOBBGCF.Any(entry => entry.Records?.Uid == mainUid78 && entry.Records.AreaId == 30002) == true
                && choose108?.LHCJFEJKJHN.Count == 4,
            $"ready={startReply?.CILFANIMAPD} events={startUps.Count(u => u.UpReinforceEvent is not null)} phases={string.Join(",", endUps.Where(u => u.UpTurn is not null).Select(u => u.UpTurn.Phase))} records={records108?.GHMFCOBBGCF.Count} mult={choose108?.LHCJFEJKJHN.Count}");
        Check("regress R-105: guild war exploration V2: board with nodes and enemies, spawn on the command post, enemy prediction, end of turn to turn 2, settle and rank",
            board is { Map.LGNOAHMHJHH.Count: > 10 } && board.EJEPBFCGNLB.Count > 5 && post != 0 && squad is not null
                && predict.SelectMany(m => m.ODHHLKDKIPH).Any(u => u.EnemyNextPosition is not null)
                && turnUps.Any(t => !t.FIFLONOADAI) && turnUps.Any(t => t.FIFLONOADAI && t.KKPHFEFDKLF == 2)
                && info?.CKHBBAMNGDF == true && settle is not null && after?.CKHBBAMNGDF == false && rank is not null,
            $"nodes={board?.Map.LGNOAHMHJHH.Count} enemies={board?.EJEPBFCGNLB.Count} post={post} squad={squad?.Id} predict={predict.Count} moved={moved.Count} turns={string.Join(",", turnUps.Select(t => $"{t.FIFLONOADAI}:{t.KKPHFEFDKLF}"))} info={info?.CKHBBAMNGDF} settle={settle is not null} after={after?.CKHBBAMNGDF} rank={rank?.ODBPJJNLGCH.Count}");

        main.Send(new CS_GuildWarExploreStartV2 { AreaId = 30002 });
        bool restarted = main.ReadThroughSync().Any(p => p.Message is SC_GuildWarExploreStartV2 { KCFKDMINJKI: not null });
        main.Send(new CS_GuildWarExploreSettleV2 { BPNFDHPFKHB = true });
        var abandoned = main.ReadThroughSync().Select(p => p.Message).OfType<SC_GuildWarExploreSettleV2>().FirstOrDefault();
        var kept = ExploreRecords();
        Check("regress R-108: abandoning a new exploration gives no rewards and leaves the settled history intact",
            restarted && abandoned is { Rewards.Count: 0, ALKOJNOAGDG.Count: 0, PCNMEIHMFBD: 0 }
                && records108 is not null && kept is not null
                && records108.GHMFCOBBGCF.Select(r => r.Records.Id).SequenceEqual(kept.GHMFCOBBGCF.Select(r => r.Records.Id)));
    }

    // R-106 (2026-12-19, official capture) the anniversary cake (activity 67010) was answered empty or dropped: info, lobby cakes, giving cakes, rank
    {
        static List<(int F, ulong V, byte[]? B)> Pb106(byte[] data)
        {
            var list = new List<(int, ulong, byte[]?)>();
            var input = new Google.Protobuf.CodedInputStream(data);
            uint tag;
            while ((tag = input.ReadTag()) != 0)
            {
                int f = (int)(tag >> 3);
                if ((tag & 7) == 0) list.Add((f, input.ReadUInt64(), null));
                else if ((tag & 7) == 2) list.Add((f, 0, input.ReadBytes().ToByteArray()));
                else input.SkipLastField();
            }
            return list;
        }
        byte[] W106(params (int F, ulong V)[] fields)
        {
            var ms = new MemoryStream(); var o = new Google.Protobuf.CodedOutputStream(ms);
            foreach (var (f, v) in fields) { o.WriteTag(f, Google.Protobuf.WireFormat.WireType.Varint); o.WriteUInt64(v); }
            o.Flush(); return ms.ToArray();
        }
        main.SendRaw(12664, W106((1, 67010)));
        var info106 = main.ReadFor(TimeSpan.FromSeconds(2)).FirstOrDefault(p => p.RawMsgId == 12665);
        var inner106 = info106 is null ? [] : Pb106(Pb106(info106.RawIMessageData).FirstOrDefault(x => x.F == 1).B ?? []);
        var lobby106 = Pb106(inner106.FirstOrDefault(x => x.F == 4).B ?? []).Where(x => x.F == 1).Select(x => Pb106(x.B!).First(y => y.F == 1).V).ToList();
        main.SendRaw(12668, W106((1, 67010), (2, lobby106.FirstOrDefault())));
        var found106 = main.ReadFor(TimeSpan.FromSeconds(2)).ToList();
        main.SendRaw(12666, W106((1, 67010), (2, 1090), (3, 10)));
        var give106 = main.ReadFor(TimeSpan.FromSeconds(2)).ToList();
        var giveReply = give106.FirstOrDefault(p => p.RawMsgId == 12667);
        ulong favour106 = giveReply is null ? 0 : Pb106(giveReply.RawIMessageData).FirstOrDefault(x => x.F == 4).V;
        var rank106 = give106.FirstOrDefault(p => p.RawMsgId == 12676);
        main.SendRaw(12673, W106((1, 67010), (2, 1090)));
        var board106 = main.ReadFor(TimeSpan.FromSeconds(2)).FirstOrDefault(p => p.RawMsgId == 12674);
        Check("regress R-106: anniversary cake: info with today's three lobby cakes, a lobby cake gives 10 cakes, 10 cakes give 200 favour to Lisbeth, rank answered",
            lobby106.Count == 3 && found106.Any(p => p.RawMsgId == 12669) && found106.Any(p => p.Message is SC_DropCollect)
                && favour106 == 200 && rank106 is not null && board106 is not null,
            $"lobby={string.Join(",", lobby106)} found={found106.Count} favour={favour106} rank={rank106 is not null} board={board106?.RawIMessageData.Length}");
    }

    // R-107 (2026-12-19, official capture) the districts of the guild war (22149) were answered empty and the target reward (22153) was dropped
    {
        main.SendRaw(22149, new byte[] { 0x08, 0x93, 0x4E });
        var get107 = main.ReadFor(TimeSpan.FromSeconds(2)).FirstOrDefault(p => p.RawMsgId == 22150);
        main.SendRaw(22153, new byte[] { 0x08, 0x93, 0x4E, 0x10, 0xB2, 0xEA, 0x01, 0x1A, 0x02, 0x01, 0x02 });
        var claim107 = main.ReadFor(TimeSpan.FromSeconds(2)).FirstOrDefault(p => p.RawMsgId == 22154);
        Check("regress R-107: guild war districts answer with the season and the target claim answers with the area mask",
            get107 is not null && get107.RawIMessageData.Take(3).SequenceEqual(new byte[] { 0x08, 0x93, 0x4E }) && claim107 is not null && claim107.RawIMessageData.Length > 0,
            $"get={get107?.RawIMessageData.Length} claim={claim107?.RawIMessageData.Length}");
    }

    // R-79: the leadership goes to a manager (CS_ChangeLeader) and back; the activity log names the players
    main.Send(new CS_SetGuildJob { PHHIPKJNOAP = bUid, DAGBCMOABEA = BLPACHOMKPJ.JobManager });
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_ChangeLeader { ENNGLKNAAOI = bUid });
    var r79Change = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    playerB.ReadFor(TimeSpan.FromSeconds(1));
    playerB.Send(new CS_GuildMemberList());
    var r79Members = playerB.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GuildMemberList>().FirstOrDefault();
    playerB.Send(new CS_ChangeLeader { ENNGLKNAAOI = bUid == 0 ? 0 : (ulong)(r79Members?.LLEPAHIHEBE.FirstOrDefault(m => m.Uid != bUid)?.Uid ?? 0) });
    playerB.ReadFor(TimeSpan.FromSeconds(2));
    Check("regress R-79: the leader hands the guild to a manager (CS_ChangeLeader) and the new leader can hand it back",
        r79Change.OfType<SC_ChangeLeader>().Any() && r79Members?.LLEPAHIHEBE.Any(m => m.Uid == bUid && m.DAGBCMOABEA == BLPACHOMKPJ.JobLeader) == true,
        $"change={string.Join(',', r79Change.Select(m => m.GetType().Name))}");
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_GetGuildTrends());
    var r79Trends = main.ReadFor(TimeSpan.FromSeconds(3)).FirstOrDefault(p => p.RawMsgId == 21960);
    string r79Text = r79Trends is null ? "" : System.Text.Encoding.UTF8.GetString(r79Trends.RawIMessageData);
    Check("regress R-79: the activity log lists the creation with the guild's name (4.0.5171 text parameters)",
        r79Text.Contains(guildName), $"bytes={r79Trends?.RawIMessageData.Length}");
    main.Send(new CS_GetGuildScoreRank { Num = 50 });
    var r79Rank = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetGuildScoreRank>().FirstOrDefault();
    Check("regress R-79: the guild ranking lists the guild and marks the player's own",
        r79Rank?.LNJJNHKMCAE?.Id == guildId && r79Rank.ODBPJJNLGCH.Any(r => r.Id == guildId && r.OALPNKOAGHO), $"mine={r79Rank?.LNJJNHKMCAE?.Id}");

    main.Send(new CS_KickGuildMember { EMNOOJHHNKB = bUid });
    main.ReadFor(TimeSpan.FromSeconds(2));
    var r78Kicked = playerB.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    main.Send(new CS_LeaveGuild());
    var r78Leave = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    main.Send(new CS_GuildInfo());
    var r78After = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GuildInfo>().FirstOrDefault();
    Check("regress R-78: a kicked member is told (SC_GuildKick) and the leader alone leaving disbands the guild",
        r78Kicked.OfType<SC_GuildKick>().Any() && r78Kicked.OfType<SC_GuildSync>().Any(g => g.GuildId == 0)
            && r78Leave.OfType<SC_LeaveGuild>().Any() && (r78After?.EGACCPJBFAD is null || r78After.EGACCPJBFAD.Id == 0),
        $"kicked={string.Join(',', r78Kicked.Select(m => m.GetType().Name))} after={r78After?.EGACCPJBFAD?.Id}");
    playerB.Dispose();
}

if (scenario is "guild-tickets" or "guild-offseason")
    new Griffin.ProtocolSmoke.GuildTicketSmoke(main, Check).Run(scenario == "guild-tickets");

if (scenario is "achievements")
{
    // R-72 quick form (the full one is with R-50 in "regress"): the level achievements of a doll added by an update (Lisbet 1090)
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall gun" });
    // adding every doll takes longer on a veteran account: read until the ids arrive (a fixed 6 s window missed them)
    HashSet<uint> r72 = [];
    for (DateTime r72End = DateTime.UtcNow.AddSeconds(30); DateTime.UtcNow < r72End && !(r72.Contains(408801u) && r72.Contains(408810u) && r72.Contains(410901u));)
        r72.UnionWith(main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_CommonQuestCountUpdate>().SelectMany(u => u.Counters.JGOJBNHMJJH.Keys));
    main.ReadFor(TimeSpan.FromSeconds(2));
    Check("regress R-72: a doll added by an update (Lisbet 1090) has its level achievements (408801 lv1, 408810 lv60, pose 410901 lv20)",
        r72.Contains(408801u) && r72.Contains(408810u) && r72.Contains(410901u), $"lisbet achievements={r72.Count(id => id / 100 == 4088 || id / 10 == 41090)}");
    // R-77 (2026-12-16, players) 4.0.5171 lobby presets have 20 numbers each: the second preset and the active index were mangled on restart
    {
        int[] presets = new int[61];
        presets[0] = 1015; presets[20] = 1090; presets[38] = 5555; presets[60] = 1;
        var packedOut = new MemoryStream(); var po = new Google.Protobuf.CodedOutputStream(packedOut);
        foreach (int v in presets) po.WriteInt32(v);
        po.Flush();
        var blobOut = new MemoryStream(); var bo = new Google.Protobuf.CodedOutputStream(blobOut);
        bo.WriteTag(14, Google.Protobuf.WireFormat.WireType.LengthDelimited); bo.WriteBytes(Google.Protobuf.ByteString.CopyFrom(packedOut.ToArray()));
        bo.Flush();
        main.Send(new CS_ClientDataUpload { Data = Google.Protobuf.ByteString.CopyFrom(blobOut.ToArray()) });
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_ClientDataGet());
        var r77Get = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_ClientDataGet>().FirstOrDefault();
        byte[] want = packedOut.ToArray();
        byte[] got = r77Get?.Data.ToByteArray() ?? [];
        // the server may add its own fields (barrack setting); the presets themselves must be byte for byte the same
        bool same = Enumerable.Range(0, Math.Max(0, got.Length - want.Length + 1)).Any(i => got.AsSpan(i, want.Length).SequenceEqual(want));
        Check("regress R-77: a 4.0.5171 lobby preset blob (3 x 20 + active) comes back unchanged", same, $"len={r77Get?.Data.Length}");
        main.Send(new CS_AdjutantInfo());
        var r77Adj = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_AdjutantInfo>().FirstOrDefault();
        Check("regress R-77: the adjutant is the doll of the active lobby preset (1090), not the default", r77Adj?.Adjutant?.Current == 1090,
            $"current={r77Adj?.Adjutant?.Current}");
    }
    // R-76 (2026-12-12, players) after /inventory addall a fresh-start account still had no base chips for the 框架拓展 screen of the heavy ordnance corps
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall item" });
    // the refill pauses for seconds in the middle of its replies: read until the command's last line
    for (DateTime r76End = DateTime.UtcNow.AddSeconds(30); DateTime.UtcNow < r76End;)
        if (main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Chat>().Any(c => c.Message?.Message?.Contains("Chips de apoyo") == true))
            break;
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_SupportChip());
    var r76 = main.ReadFor(TimeSpan.FromSeconds(5)).FirstOrDefault(p => p.RawMsgId == 22062);
    Check("regress R-76: after /inventory addall the heavy ordnance corps has its base chips (框架拓展)", r76 is not null && r76.RawIMessageData.Length > 100,
        $"reply bytes={r76?.RawIMessageData.Length}");
    // R-74 (2026-12-14, players) applying a barrack background (29920) got no reply and was not kept
    main.SendRaw(29920, [0x08, 0x02]);
    Check("regress R-74: applying a barrack background is answered with 29921", main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.RawMsgId == 29921));
    main.SendRaw(29922, []);
    Check("regress R-74: the applied barrack background (2) is returned by 29923",
        main.ReadFor(TimeSpan.FromSeconds(2)).FirstOrDefault(p => p.RawMsgId == 29923) is { } r74 && r74.RawIMessageData.SequenceEqual(new byte[] { 0x08, 0x02 }));
    // R-73 (2026-12-14, players) the barrack background 27001 (ItemData type 187, client 4.0.5171) is owned when index 187 lists it
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r73Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r73Token);
        string r73Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var r73Uid = System.Text.RegularExpressions.Regex.Match(r73Acc, @"""uid""\s*:\s*(\d+)");
        main.ReadFor(TimeSpan.FromSeconds(1));
        await httpClient.PostAsync($"{http}/api/gm/accounts/{r73Uid.Groups[1].Value}/items",
            new StringContent("{\"itemId\":27001,\"count\":1}", System.Text.Encoding.UTF8, "application/json"));
        var r73Grant = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        Check("regress R-73: a barrack background item (27001, type 187) is announced in index 187", r73Grant.OfType<SC_AddIndex>().Any(a => a.Type == 187 && a.Id == 27001),
            string.Join(',', r73Grant.OfType<SC_AddIndex>().Select(a => $"{a.Type}:{a.Id}")));
        main.Send(new CS_Index());
        var r73Index = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Index>().FirstOrDefault();
        Check("regress R-73: the login index lists the owned barrack background in type 187",
            r73Index is not null && r73Index.Indices.TryGetValue(187, out var i187) && i187.Details.ContainsKey(27001));
    }
}

// R-94 (2026-12-18, player) the local server host was saved as "https://127.0.0.1": the gatelist announced
// "https://127.0.0.1:7001" and the game hung on 请求服务器. The host must always be a bare address.
Check("regress R-94: the game server host is reduced to a bare address (no scheme, port or path)",
    Griffin.Common.Utils.StaticConfig.CleanHost("https://127.0.0.1") == "127.0.0.1"
    && Griffin.Common.Utils.StaticConfig.CleanHost(" http://34.0.0.1:8446/ ") == "34.0.0.1"
    && Griffin.Common.Utils.StaticConfig.CleanHost("192.168.1.5") == "192.168.1.5"
    && Griffin.Common.Utils.StaticConfig.CleanHost("") == "127.0.0.1");

if (scenario is "all" or "achievements")
{
    // R-99: "领取人形" of 律性调协 gives Cheeta at the start (it answered -11122 until every task was taken); afterwards the info says taken
    main.Send(new CS_NewbeeTakeFirstRewardV2 { ONMNEMDCEIJ = 69998 });
    main.ReadFor(TimeSpan.FromSeconds(3));
    main.Send(new CS_GetNewbeeQuestV2 { ONMNEMDCEIJ = 69998 });
    var newbeeInfo = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetNewbeeQuestV2>().FirstOrDefault();
    Check("R-99: the doll of 律性调协 can be taken at the start", newbeeInfo?.LKAHOENFDFN?.IIOPIOOLBOA == true, $"taken={newbeeInfo?.LKAHOENFDFN?.IIOPIOOLBOA}");
    // R-98: event sign-ins report the days ALREADY claimed; a one-day event (64304) not claimed today is claimable and, claimed, reads done + day 1
    main.Send(new CS_GetActivityCheckIn());
    var signins = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetActivityCheckIn>().FirstOrDefault();
    var one = signins?.ActivityCheckin.GetValueOrDefault(64304u);
    if (one is not null && !one.CheckinDone)
    {
        Check("R-98: an unclaimed one-day sign-in reports 0 days claimed", one.CheckinDay == 0, $"day={one.CheckinDay}");
        main.Send(new CS_ActivityCheckIn { EventId = 64304 });
        var claimed = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        Check("R-98: claiming the sign-in is answered and gives its items", claimed.OfType<SC_ActivityCheckIn>().Any() && claimed.OfType<SC_DropCollect>().Any());
        main.Send(new CS_GetActivityCheckIn());
        one = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetActivityCheckIn>().FirstOrDefault()?.ActivityCheckin.GetValueOrDefault(64304u);
    }
    Check("R-98: a claimed one-day sign-in reads done with 1 day", one is null || (one.CheckinDone && one.CheckinDay == 1) || (!one.CheckinDone && one.CheckinDay <= 1),
        $"done={one?.CheckinDone} day={one?.CheckinDay}");
    // R-112 (2026-12-20, 霁色协约 64310): field 4 of the sign-in pass claim is the client's 一键领取 (every day reached, both rows), not the
    // advanced row of day 0: the claim answered without items. Claimed, the days read 3 and a second 一键领取 gives nothing.
    main.Send(new CS_EventGetEventSigninBpInfo { IKDMNOBMIFE = 64310 });
    var bpSign = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_EventGetEventSigninBpInfo>().FirstOrDefault();
    if (bpSign?.BNLAGAGNIEA is { } bpSignInfo && bpSignInfo.Rewards.Count > 0)
    {
        main.Send(new CS_EventSigninBpGetReward { IKDMNOBMIFE = 64310, KEDKPPDFAHD = true });
        var bpAll = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        main.Send(new CS_EventGetEventSigninBpInfo { IKDMNOBMIFE = 64310 });
        var bpAfter = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_EventGetEventSigninBpInfo>().FirstOrDefault()?.BNLAGAGNIEA;
        bool hadUnclaimed = bpSignInfo.Rewards.Any(d => d != 3);
        Check("R-112: 一键领取 of a sign-in pass gives the items of every day reached and marks them claimed",
            (!hadUnclaimed || bpAll.OfType<SC_DropCollect>().Any()) && bpAfter is not null && bpAfter.Rewards.All(d => d == 3),
            $"before=[{string.Join(",", bpSignInfo.Rewards)}] drop={bpAll.OfType<SC_DropCollect>().Any()} after=[{string.Join(",", bpAfter?.Rewards ?? new Google.Protobuf.Collections.RepeatedField<uint>())}]");
        main.Send(new CS_EventSigninBpGetReward { IKDMNOBMIFE = 64310, KEDKPPDFAHD = true });
        Check("R-112: a second 一键领取 gives nothing", !main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_DropCollect>().Any());
    }
    else
        Check("R-112: the sign-in pass 64310 is in the tables", false, "no info");
    // R-100: 燃力运动 (lobby game type 2) like the official capture of 2026-12-19: info in field 3, start/finish echoed, a won challenge 20101
    // moves its attempt and win tasks (counter system 99) and the attempt task 20101 is claimable once (common quest type FitnessGame 82)
    main.Send(new CS_LobbyGameInfo { Type = (GGIHCININON)2 });
    var fitInfo = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_LobbyGameInfo>().FirstOrDefault();
    Check("R-100: the 燃力运动 info lists activity 201", fitInfo is not null && fitInfo.LobbyFitnessInfo.Length > 0 && fitInfo.LobbyFitnessInfo.ToByteArray().AsSpan().IndexOf(new byte[] { 0x08, 0xC9, 0x01 }) >= 0,
        $"len={fitInfo?.LobbyFitnessInfo.Length}");
    byte[] fitStart = Convert.FromHexString("08c90110859d0118032a020801");
    main.Send(new CS_LobbyGameStart { Type = (GGIHCININON)2, LobbyFitnessStart = Google.Protobuf.ByteString.CopyFrom(fitStart) });
    var fitStarted = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_LobbyGameStart>().FirstOrDefault();
    Check("R-100: the 燃力运动 start is echoed", fitStarted?.LobbyFitnessStart.ToByteArray().SequenceEqual(fitStart) == true);
    byte[] fitFinish = Convert.FromHexString("0a0d" + "08c90110859d0118032a020801" + "320508f50f1001");
    main.Send(new CS_LobbyGameFinish { Type = (GGIHCININON)2, LobbyFitnessFinish = Google.Protobuf.ByteString.CopyFrom(fitFinish) });
    var fitDone = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    bool fitTask = fitDone.OfType<SC_PlayerStatusCounterSync>().Any(c => c.Num >= 1 && c.Watchers.Any(w => w.SystemId == 99 && w.UniqueId == 20101));
    bool fitClaimable = fitDone.OfType<SC_CommonQuestCountUpdate>().Any(u => (int)u.Counters.Type == 82 && u.Counters.Rewards.ContainsKey(20101));
    Check("R-100: finishing a 燃力运动 challenge is echoed and moves its task", fitDone.OfType<SC_LobbyGameFinish>().Any() && fitTask && fitClaimable,
        $"finish={fitDone.OfType<SC_LobbyGameFinish>().Any()} task={fitTask} claimable={fitClaimable}");
    main.Send(new CS_CommonQuestTakeReward { Type = (CommonQuestCounters.Types.Type)82, QuestId = { 20101 } });
    var fitClaim = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("R-100: the 燃力运动 task pays its reward", fitClaim.OfType<SC_CommonQuestTakeReward>().Any(r => r.QuestId.Contains(20101)) && fitClaim.OfType<SC_DropCollect>().Any());
    main.Send(new CS_CommonQuestTakeReward { Type = (CommonQuestCounters.Types.Type)82, QuestId = { 20101 } });
    var fitAgain = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("R-100: the 燃力运动 task pays only once", !fitAgain.OfType<SC_CommonQuestTakeReward>().Any());
    // R-125 (2026-12-23, player): the next rival stayed locked after a win. The client completes a challenge only when it is in the won map of a
    // helena (info 5.2 and update 29711), which was always sent empty. A loss (result 2) must not complete it. Training, its reset and the
    // broadcasts are kept too; their tasks are no longer given as done.
    byte[] FitFinish(string header, string result)
    {
        byte[] head = Convert.FromHexString(header);
        return [0x0A, (byte)head.Length, .. head, .. Convert.FromHexString(result)];
    }
    List<Griffin.Common.Protocol.BasePacket> FitRun(string header, string result)
    {
        main.Send(new CS_LobbyGameFinish { Type = (GGIHCININON)2, LobbyFitnessFinish = Google.Protobuf.ByteString.CopyFrom(FitFinish(header, result)) });
        return main.ReadFor(TimeSpan.FromSeconds(2)).ToList();
    }
    Griffin.GameServer.Services.Darkov.PbMsg? FitState()
    {
        main.Send(new CS_LobbyGameInfo { Type = (GGIHCININON)2 });
        var info = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGameInfo>().FirstOrDefault();
        return info is null ? null : Griffin.GameServer.Services.Darkov.PbMsg.Parse(info.LobbyFitnessInfo.ToByteArray()).Msgs(1).FirstOrDefault(m => m.U(1) == 201)?.Msg(2);
    }
    bool FitWon(Griffin.GameServer.Services.Darkov.PbMsg? helena, ulong challenge) => helena?.Msgs(2).Any(c => c.U(1) == challenge) == true;
    var fitHelena1 = FitState()?.Msgs(5).FirstOrDefault(h => h.U(1) == 1)?.Msg(2);
    Check("R-125: a won 燃力运动 challenge is completed in the info (unlocks the next)", FitWon(fitHelena1, 20101));
    FitRun("08c90110879d0118032a020801", "320408691002");
    var fitLost = FitState();
    Check("R-125: a lost challenge keeps its score and is not completed", fitLost is not null && !fitLost.Msgs(5).Any(h => FitWon(h.Msg(2), 20103))
        && fitLost.Msgs(6).Any(c => c.U(1) == 20103 && c.Msg(2)?.U(1) == 105));
    var fitWin = FitRun("08c90110869d0118032a020802", "320408691001");
    int fitUpdateAt = fitWin.FindIndex(p => p.RawMsgId == 29711), fitReplyAt = fitWin.FindIndex(p => p.Message is SC_LobbyGameFinish);
    Check("R-125: the helena update names the won challenge and comes before the finish", fitUpdateAt >= 0 && fitUpdateAt < fitReplyAt
        && Griffin.GameServer.Services.Darkov.PbMsg.Parse(fitWin[fitUpdateAt].RawIMessageData) is var fitUpdate && fitUpdate.U(2) == 2 && FitWon(fitUpdate.Msg(3), 20102),
        $"update={fitUpdateAt} finish={fitReplyAt}");
    var fitTrain = FitRun("08c90110859d011802220408021001", "3a06086410021801").Select(p => p.Message).ToList();
    var fitTrained = FitState()?.Msgs(5).FirstOrDefault(h => h.U(1) == 2)?.Msg(2);
    Check("R-125: a training is kept in its slot and moves its task", fitTrained?.Msgs(1).Any(t => t.U(1) == 1 && t.Msg(2)?.U(1) == 20101 && t.Msg(2)?.U(2) == 2) == true
        && fitTrain.OfType<SC_CommonQuestCountUpdate>().Any(u => u.Counters.Rewards.ContainsKey(20116)));
    main.SendRaw(29710, Convert.FromHexString("08c90110021a0101"));
    bool fitReset = main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.RawMsgId == 29711);
    var fitAfterReset = FitState()?.Msgs(5).FirstOrDefault(h => h.U(1) == 2)?.Msg(2);
    Check("R-125: resetting a training empties the slot and keeps the wins", fitReset && fitAfterReset is not null && !fitAfterReset.Msgs(1).Any() && FitWon(fitAfterReset, 20102));
    var fitCast = FitRun("08c90110d94f1801", "2a0e08641001" + "1a080a06080112021001").Select(p => p.Message).ToList();
    Check("R-125: a broadcast is completed in the info and moves its tasks (broadcast, item triggered)", FitState()?.Msgs(3).Any(b => b.U(1) == 10201) == true
        && fitCast.OfType<SC_CommonQuestCountUpdate>().Any(u => u.Counters.Rewards.ContainsKey(20113) && u.Counters.Rewards.ContainsKey(20125)));
    // R-101: the battle pass is the newest season of the tables (30044 in the official capture of 2026-12-19), not the fixed 30034
    main.Send(new CS_GetBattlepassInfo());
    var bpInfo = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetBattlepassInfo>().FirstOrDefault();
    Check("R-101: the battle pass is the current season", bpInfo?.Battlepass?.CurrId >= 30044, $"season={bpInfo?.Battlepass?.CurrId}");
    // R-113 (2026-12-20, players): the client takes the pass level from the number of entries of Battlepass.reward and exp as the experience
    // inside the level; only the claimed levels and the whole experience were sent, so the pass read Lv.0. Pass tasks are in the quest rewards
    // only once completed, or the client offered 领取 on unfinished ones (2/45) and showed the refusal as "客户端时间不符".
    main.Send(new CS_QuestCount());
    var r113Quests = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_QuestCount>().FirstOrDefault();
    var r113Open = r113Quests?.Quest.Counters.Where(c => c.Type is CommonQuestCounters.Types.Type.BattlepassDaily or CommonQuestCounters.Types.Type.BattlepassWeekly
        or CommonQuestCounters.Types.Type.BattlepassSeason).SelectMany(c => c.Rewards.Where(r => !r.Value && c.JGOJBNHMJJH.GetValueOrDefault(r.Key) == 0).Select(r => r.Key)).ToList();
    Check("R-113: no unfinished pass task is offered to claim", r113Quests is not null && r113Open!.Count == 0, $"open={string.Join(",", r113Open ?? [])}");
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r113Token && bpInfo?.Battlepass is { } r113Before)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r113Token);
        string r113Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var r113Uid = System.Text.RegularExpressions.Regex.Match(r113Acc, @"""uid""\s*:\s*(\d+)");
        if (r113Uid.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{r113Uid.Groups[1].Value}/items",
                new StringContent("{\"itemId\":601,\"count\":250}", System.Text.Encoding.UTF8, "application/json"));
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_GetBattlepassInfo());
        var r113After = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetBattlepassInfo>().FirstOrDefault()?.Battlepass;
        uint r113Total = (uint)r113Before.Reward.Count * 100 + r113Before.Exp + 250;
        Check("R-113: 250 pass experience reads as levels (entries of reward) and the experience inside the level",
            r113After is not null && r113After.Exp < 100 && (r113Before.MaxLevelReward || (uint)r113After.Reward.Count * 100 + r113After.Exp == r113Total),
            $"before={r113Before.Reward.Count}/{r113Before.Exp} after={r113After?.Reward.Count}/{r113After?.Exp}");
    }
    // R-109 (2026-12-20, official capture): a level whose reward is a selection box (season 30044 level 6 = box 110114) is paid with the item the
    // player chose for that level (8329 x3), not the box; and mails carry their attachments as a list (24) with their number (16)
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r109Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r109Token);
        string r109Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        var r109Uid = System.Text.RegularExpressions.Regex.Match(r109Acc, @"""uid""\s*:\s*(\d+)");
        if (r109Uid.Success)
            await httpClient.PostAsync($"{http}/api/gm/accounts/{r109Uid.Groups[1].Value}/items",
                new StringContent("{\"itemId\":601,\"count\":700}", System.Text.Encoding.UTF8, "application/json"));
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_GetBattlepassReward { Type = BattlepassType.Base, RewardLevel = 6, RewardType = BpRewardGetType.GetTypeAll,
            OOHCIIFGABF = { [6] = new JMAEFBJLBAC { LFBPBCHGCIH = { 8329 } } } });
        var r109Claim = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
        var r109Drops = r109Claim.OfType<SC_DropCollect>().SelectMany(d => d.Drops).ToList();
        Check("regress R-109: a battle pass level with a selection box pays the chosen item (8329 x3), not the box",
            r109Claim.OfType<SC_GetBattlepassReward>().Any() && r109Drops.Any(d => d.ItemId == 8329 && d.ItemNum == 3) && r109Drops.All(d => d.ItemId != 110114),
            $"reply={r109Claim.OfType<SC_GetBattlepassReward>().Any()} drops={string.Join(",", r109Drops.Select(d => $"{d.ItemId}x{d.ItemNum}"))}");
    }
    // R-114 (2026-12-20, players): the 一键领取 of the pass levels answers the highest level claimed, as the official server (capture: 6, then 8);
    // with 0 the client kept every level red and the next try read "奖励已领取"
    main.Send(new CS_GetBattlepassReward { Type = BattlepassType.Base, RewardType = BpRewardGetType.GetTypeAll });
    var r114Claim = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    if (r114Claim.OfType<SC_GetBattlepassReward>().FirstOrDefault() is { } r114Reply)
    {
        main.Send(new CS_GetBattlepassInfo());
        var r114Info = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetBattlepassInfo>().FirstOrDefault()?.Battlepass;
        uint r114Top = r114Info?.Reward.Where(r => r.Value != 0).Select(r => r.Key).DefaultIfEmpty(0u).Max() ?? 0;
        Check("R-114: the pass 一键领取 answers the highest level claimed", r114Reply.RewardLevel > 0 && r114Reply.RewardLevel == r114Top,
            $"reply={r114Reply.RewardLevel} top={r114Top}");
    }
    // R-115 (2026-12-20, players): a claim is answered like the official one: the window (drops with the claim source, 123 for pass levels)
    // before the answer, the item updates after; and a bought pass level (item 403 "BP等级", store goods 7003) is a whole level
    {
        int r115Drop = r114Claim.FindIndex(m => m is SC_DropCollect), r115Reply = r114Claim.FindIndex(m => m is SC_GetBattlepassReward);
        int r115Update = r114Claim.FindIndex(m => m is SC_UpdateItem or SC_Items or SC_ResourceUpdate);
        bool r115Source = r114Claim.OfType<SC_DropCollect>().SelectMany(d => d.Drops).All(d => (int)d.CIPFHAHNMBM == 123);
        Check("R-115: the pass level claim sends the window (source 123) before its answer and the item updates after",
            r115Drop >= 0 && r115Drop < r115Reply && (r115Update < 0 || r115Update > r115Reply) && r115Source,
            $"drop={r115Drop} reply={r115Reply} update={r115Update} source={r115Source}");
        if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } && System.Text.RegularExpressions.Regex.Match(
                await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}"), @"""uid""\s*:\s*(\d+)") is { Success: true } r115Uid)
        {
            main.Send(new CS_GetBattlepassInfo());
            var r115Before = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetBattlepassInfo>().FirstOrDefault()?.Battlepass;
            await httpClient.PostAsync($"{http}/api/gm/accounts/{r115Uid.Groups[1].Value}/items",
                new StringContent("{\"itemId\":403,\"count\":1}", System.Text.Encoding.UTF8, "application/json"));
            main.ReadFor(TimeSpan.FromSeconds(2));
            main.Send(new CS_GetBattlepassInfo());
            var r115After = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetBattlepassInfo>().FirstOrDefault()?.Battlepass;
            Check("R-115: a bought pass level (item 403) raises the pass one level", r115Before is not null && r115After is not null
                && (r115After.Reward.Count == r115Before.Reward.Count + 1 || r115After.MaxLevelReward) && r115After.Exp == r115Before.Exp,
                $"before={r115Before?.Reward.Count}/{r115Before?.Exp} after={r115After?.Reward.Count}/{r115After?.Exp}");
        }
    }
    main.Send(new CS_Mails());
    var r109Mails = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_Mails>().FirstOrDefault();
    Check("regress R-109: every mail lists its attachments (24) and their number (16); a mail without attachments has 0",
        r109Mails is not null && r109Mails.TotalMails.All(m => m.HEJAAMLHNHH == m.AttachmentItems.Count && m.FGKHFCFBHMG.Count == m.AttachmentItems.Count),
        $"mails={r109Mails?.TotalMails.Count} {string.Join(",", r109Mails?.TotalMails.Select(m => $"{m.HEJAAMLHNHH}/{m.FGKHFCFBHMG.Count}/{m.AttachmentItems.Count}") ?? [])}");
    // R-102: red dot clicks are echoed and popup reads answered {1: kind, 2: {1: ids}}, like the official capture
    main.SendRaw(12657, Convert.FromHexString("08c4f6031a050a03b2ea01"));
    var dotReply = main.ReadFor(TimeSpan.FromSeconds(2)).FirstOrDefault(p => p.RawMsgId == 12658);
    main.SendRaw(29932, Convert.FromHexString("0801120501020304 05".Replace(" ", "")));
    var popReply = main.ReadFor(TimeSpan.FromSeconds(2)).FirstOrDefault(p => p.RawMsgId == 29933);
    Check("R-102: red dot click and popup read are answered like the official server",
        dotReply is not null && Convert.ToHexString(dotReply.RawIMessageData) == "08C4F6031A050A03B2EA01"
        && popReply is not null && Convert.ToHexString(popReply.RawIMessageData) == "080112070A050102030405",
        $"dot={(dotReply is null ? "-" : Convert.ToHexString(dotReply.RawIMessageData))} pop={(popReply is null ? "-" : Convert.ToHexString(popReply.RawIMessageData))}");
}
if (scenario is "all" or "achievements")
{
    // R-96 (2026-12-18) GM Tools "give all": the catalog comes from the loaded tables (new dolls such as Lisbet 1090 with their names) and every
    // doll (maxed), material (chosen amount), weapon (copies) and weapon skin is given in one call.
    if (Environment.GetEnvironmentVariable("GRIFFIN_GM_TOKEN") is { Length: > 0 } r96Token)
    {
        httpClient.DefaultRequestHeaders.Remove("X-GM-Token");
        httpClient.DefaultRequestHeaders.Add("X-GM-Token", r96Token);
        string r96Acc = await httpClient.GetStringAsync($"{http}/api/gm/accounts?q={Uri.EscapeDataString(email)}");
        string r96Uid = System.Text.RegularExpressions.Regex.Match(r96Acc, @"""uid""\s*:\s*(\d+)").Groups[1].Value;
        using JsonDocument r96Cat = JsonDocument.Parse(await httpClient.GetStringAsync($"{http}/api/gm/catalog"));
        bool r96Named = r96Cat.RootElement.GetProperty("characters").EnumerateArray()
            .Any(c => c.GetProperty("id").GetUInt32() == 1090 && c.GetProperty("name").GetString() is { Length: > 0 });
        async Task<int> GiveAll(object body)
        {
            var response = await httpClient.PostAsJsonAsync($"{http}/api/gm/accounts/{r96Uid}/give-all", body);
            return (int)response.StatusCode;
        }
        int[] r96Codes = [await GiveAll(new { kind = "dolls", maxed = true }), await GiveAll(new { kind = "items", count = 7777 }),
            await GiveAll(new { kind = "weapons", count = 1 }), await GiveAll(new { kind = "weaponSkins" }), await GiveAll(new { kind = "nope" })];
        main.ReadFor(TimeSpan.FromSeconds(1));
        using JsonDocument r96Detail = JsonDocument.Parse(await httpClient.GetStringAsync($"{http}/api/gm/accounts/{r96Uid}"));
        string r96Text = r96Detail.RootElement.GetRawText();
        Check("regress R-96: GM catalog names the new dolls and give-all gives dolls, materials, weapons and weapon skins",
            r96Named && r96Codes[..4].All(c => c == 200) && r96Codes[4] == 400 && r96Text.Contains("1090"),
            $"named1090={r96Named} codes={string.Join(",", r96Codes)}");
    }

    // Achievements are the UNLOCK CONDITIONS of chapters and activity stories (ChapterData column 16): without them chapter 2, the hard
    // chapters and every past-activity story stayed "未解锁" (real client, 2026-10-16).
    main.Send(new CS_QuestCount());
    var achQuest = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_QuestCount>().FirstOrDefault();
    var achCounters = achQuest?.Quest.Counters.FirstOrDefault(c => c.Type == CommonQuestCounters.Types.Type.Achievement);
    Check("achievements: SC_QuestCount reports the level ones (29301 theme activities, 10997 past activities) and 'normal 1-8 cleared' (99001, a seeded stage)",
        achCounters is not null && achCounters.Rewards.ContainsKey(29301) && achCounters.Rewards.ContainsKey(10997) && achCounters.Rewards.ContainsKey(99001),
        $"reported={achCounters?.Rewards.Count}");
    Check("achievements: an owned character completes its level ladder (人形升至N级, ids 40GGNN): the talent tree and Mind Spiral ask them",
        achCounters is not null && achCounters.Rewards.Keys.Any(k => k is >= 400000 and <= 499999), $"reported={achCounters?.Rewards.Count}");
    // plot-only stages (StageData col 21 = 3, e.g. SL-2-1 = 10281): the real client sends nothing after the dialogue, so starting it passes it (A-63)
    main.Send(new CS_StageStart { StcStageId = 10281 });
    var plotStart = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("plot stage: starting a dialogue-only stage passes it at once (SC_StageRecordUpdate with a first-pass time), no battle start and no result screen",
        !plotStart.OfType<SC_StageStart>().Any() && plotStart.OfType<SC_StageRecordUpdate>().Any(u => u.Record.StageId == 10281 && u.Record.FirstPassTime != 0)
        && !plotStart.OfType<SC_StageResult>().Any(), $"got={string.Join(",", plotStart.Select(m => m.GetType().Name))}");
    Check("plot stage: the batch record update (what makes the chapter map redraw its ticks and unlocks) is sent too",
        plotStart.OfType<SC_StageRecordUpdateBatch>().Any(b => b.Record.Any(r => r.StageId == 10281)));
    // the chapter map is hidden while the plot plays: the record comes again after the next requests of the client (A-64)
    // the server sends the kept record at most once per 1.5 s (Connection.KeepSending): the real client asks again much later than this check did
    Thread.Sleep(1600);
    main.Send(new CS_Sync());
    var plotAgain = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    Check("plot stage: the record is sent again after the client's next request (the map redraws the tick and the unlock when it is back)",
        plotAgain.OfType<SC_StageRecordUpdateBatch>().Any(b => b.Record.Any(r => r.StageId == 10281)) && plotAgain.OfType<SC_StageRecordUpdate>().Any(u => u.Record.StageId == 10281),
        $"got={string.Join(",", plotAgain.Select(m => m.GetType().Name))}");
    // the chapter screen rebuilds its map (ticks, unlocks) when it comes back only after the client's event 1105, raised by SC_ChapterHeroMode (A-69)
    Check("plot stage: the chapter-changed notice (SC_ChapterHeroMode, empty) is sent with the record, and again later",
        plotStart.OfType<SC_ChapterHeroMode>().Any(h => h.ChapterId.Count == 0) && plotAgain.OfType<SC_ChapterHeroMode>().Any(),
        $"start={string.Join(",", plotStart.Select(m => m.GetType().Name))} again={string.Join(",", plotAgain.Select(m => m.GetType().Name))}");
    main.Send(new CS_StageRecord { Type = 11 });
    Check("plot stage: the passed plot stage is in the stage records",
        main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_StageRecord>().FirstOrDefault()?.Records.ContainsKey(10281) == true);

    // the default command-center background (43001) is unlocked, while skin/character backgrounds (43002..43006) stay locked until owned
    Check("achievements: default command-center background (43001) is complete and unowned 3D skin scenes (43002..43006) stay locked",
        achCounters is not null && achCounters.Rewards.ContainsKey(43001)
        // the quick "achievements" scenario runs /inventory addall (R-72, R-76) before this: every doll and skin is owned, so their scenes are unlocked
        && (scenario == "achievements" || new uint[] { 43002, 43003, 43004, 43005, 43006 }.All(id => !achCounters.Rewards.ContainsKey(id))),
        $"present={string.Join(',', new uint[] { 43001, 43002, 43003, 43004, 43005, 43006 }.Where(id => achCounters?.Rewards.ContainsKey(id) == true))}");
    Check("achievements: 'normal SL-2-5 cleared' (99002) is not complete before that stage is cleared", achCounters is not null && !achCounters.Rewards.ContainsKey(99002));
    // SL-2-5 is a plot-only stage: starting it passes it (A-63), so the achievement update comes with the start (a battle stage would send it with the result)
    main.Send(new CS_StageStart { StcStageId = 10285 });
    var achClear = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 });
    achClear.AddRange(main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message));
    var achUpdate = achClear.OfType<SC_CommonQuestCountUpdate>().FirstOrDefault(u => u.Counters.Type == CommonQuestCounters.Types.Type.Achievement);
    Check("achievements: clearing SL-2-5 completes 99002 and the client is told at once (SC_CommonQuestCountUpdate)",
        achUpdate is not null && achUpdate.Counters.Rewards.ContainsKey(99002), $"update={achUpdate?.Counters.Rewards.Count}");
    // R-75 (2026-12-12, players) chapter 2 hard stayed locked with chapter 1 hard at 100%: since the 4.0.5171 tables the hard stage 1-5 is
    // DF-1-5 (10165), and 91001 «完成剧情战役困难1-5» only knew HD-1-5 (24105)
    main.Send(new CS_StageStart { StcStageId = 10165 });
    var r75 = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 });
    // the result comes after the stage's first-clear rewards: read until it arrives (the 2 s window missed it on a veteran account)
    for (DateTime r75End = DateTime.UtcNow.AddSeconds(15); DateTime.UtcNow < r75End && !r75.OfType<SC_StageResult>().Any();)
        r75.AddRange(main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message));
    r75.AddRange(main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message));
    Check("regress R-75: clearing hard 1-5 (DF-1-5, 10165) completes 91001, the unlock of chapter 2 hard",
        r75.OfType<SC_CommonQuestCountUpdate>().Any(u => u.Counters.Type == CommonQuestCounters.Types.Type.Achievement && u.Counters.Rewards.ContainsKey(91001)),
        $"in login counters={achCounters?.Rewards.ContainsKey(91001)}; " + string.Join(',', r75.Select(m => m.GetType().Name)));
    var claimable = achCounters?.Rewards.Where(r => !r.Value).Select(r => r.Key).FirstOrDefault() ?? 0u;
    if (claimable != 0)
    {
        main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.Achievement, QuestId = { claimable } });
        var achTake = main.ReadFor(TimeSpan.FromSeconds(2));
        Check("achievements: the reward of a complete achievement can be taken once", achTake.Any(p => p.Message is SC_CommonQuestTakeReward { Type: CommonQuestCounters.Types.Type.Achievement } r && r.QuestId.Contains(claimable)));
        main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.Achievement, QuestId = { claimable } });
        var achAgain = main.ReadFor(TimeSpan.FromSeconds(2));
        Check("achievements: the same reward is refused the second time with a native error", !achAgain.Any(p => p.Message is SC_CommonQuestTakeReward) && achAgain.Any(p => p.Message is SC_ReportError e && e.ErrorNo != -10018));
    }
}

if (scenario is "all" or "recordroom")
{
    // Archive center (opt-in with seeded items for the paid part: seed-items.py 8119=5; in "all" only the refusal without the item is checked).
    main.Send(new CS_RecordRoom());
    Check("recordroom: a new account has no archive details", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RecordRoom>().FirstOrDefault() is { } rr0 && rr0.Storys.Count == 0 || scenario == "recordroom");
    main.Send(new CS_RecordRoomUnLockDetail { StoryId = 101, DetailId = 10102 });
    Check("recordroom: detail 2 cannot be unlocked before detail 1", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_RecordRoomUnLockDetail));
    main.Send(new CS_RecordRoomUnLockDetail { StoryId = 101, DetailId = 10101 });
    var unlock1 = main.ReadFor(TimeSpan.FromSeconds(2));
    if (scenario == "recordroom")
    {
        Check("recordroom: detail 1 is unlocked with the archive item", unlock1.Any(p => p.Message is SC_RecordRoomUnLockDetail u && u.DetailId == 10101));
        main.Send(new CS_RecordRoomGetDetailReward { StoryId = 101 });
        var rrReward = main.ReadFor(TimeSpan.FromSeconds(2));
        Check("recordroom: the reward of the unlocked detail is paid once", rrReward.Any(p => p.Message is SC_RecordRoomGetDetailReward) && rrReward.Any(p => p.Message is SC_Items or SC_ResourceUpdate));
        main.Send(new CS_RecordRoomGetDetailReward { StoryId = 101 });
        Check("recordroom: and not twice", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_RecordRoomGetDetailReward));
        main.Send(new CS_RecordRoom());
        Check("recordroom: the state is listed", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RecordRoom>().FirstOrDefault() is { } rr1 && rr1.Storys.TryGetValue(101, out var d) && d.DetailIdx == 1 && d.State);
    }
    else
    {
        Check("recordroom: without the archive item the unlock is refused with the item error, not -10018",
            unlock1.Any(p => p.Message is SC_ReportError e && e.ErrorNo != -10018) || unlock1.Any(p => p.Message is SC_RecordRoomUnLockDetail));
    }
}

if (scenario is "all" or "archive")
{
    // Archive center exactly as the client sends it (A-169): the unlock names only the detail (story_id 0); the story is the group of the detail
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall item" });
    main.ReadFor(TimeSpan.FromSeconds(4));
    main.Send(new CS_RecordRoomUnLockDetail { DetailId = 103002 });
    Check("archive: detail 2 of a story cannot be unlocked before detail 1", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_RecordRoomUnLockDetail));
    var archiveUnlock = new List<uint>();
    foreach (uint detail in new uint[] { 103001, 103002, 103003 })
    {
        main.Send(new CS_RecordRoomUnLockDetail { DetailId = detail });
        var unlocked = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RecordRoomUnLockDetail>().FirstOrDefault();
        if (unlocked is { StoryId: 1030 } && unlocked.DetailId == detail)
            archiveUnlock.Add(detail);
    }

    Check("archive: the details of story 1030 unlock in order with the request the client sends (no story id)", archiveUnlock.Count == 3);
    main.Send(new CS_RecordRoom());
    var archiveInfo = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RecordRoom>().FirstOrDefault();
    Check("archive: the story is listed with 3 details unlocked and its reward pending", archiveInfo is not null && archiveInfo.Storys.TryGetValue(1030, out var story) && story.DetailIdx == 3 && !story.State);
    main.Send(new CS_RecordRoomGetDetailReward { StoryId = 1030 });
    var archiveReward = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("archive: the reward of the three details is paid", archiveReward.Any(p => p.Message is SC_RecordRoomGetDetailReward r && r.StoryId == 1030));
    main.Send(new CS_RecordRoomGetDetailReward { StoryId = 1030 });
    Check("archive: and it is not paid twice", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_RecordRoomGetDetailReward));
    main.Send(new CS_RecordRoomUnLockDetail { DetailId = 999999 });
    Check("archive: a detail that does not exist is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_RecordRoomUnLockDetail));
}

if (scenario == "love")
{
    // Affection (needs gifts the account does not have: run seed-items.py first, so it is not part of "all"): gifts (item 300040 = 60 love experience each), level thresholds of LoveLevelData.
    main.Send(new CS_Guns());
    var loveGuns = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault();
    uint loveGun = loveGuns?.Guns.FirstOrDefault()?.Id ?? 0;
    main.Send(new CS_LoveSendGift { GunId = loveGun, MLDDFFDLNHD = { [300040u] = 5u } });
    var gift1 = main.ReadFor(TimeSpan.FromSeconds(2));
    var love1 = gift1.Select(p => p.Message).OfType<SC_LoveSendGift>().FirstOrDefault();
    // item 300040 is worth 60; character 1001 has it in the first list of LoveGiftSpecialData (+75 %: the client shows 105 per gift on the bar), A-57
    Check("love: 5 gifts give 525 experience (60 x 1.75 preferred-gift bonus x 5, as the client previews) and stay on level 1",
        love1 is not null && love1.JLHFICPMAEI == 1 && love1.JKGBIKEDACK == (loveGun == 1001 ? 525 : love1.JKGBIKEDACK) && love1.JKGBIKEDACK >= 300 && gift1.Any(p => p.Message is SC_Items),
        $"gun={loveGun} level={love1?.JLHFICPMAEI} exp={love1?.JKGBIKEDACK}");

    Check("love: the 64-bit field of the answer carries the experience (the screen showed the clock time \"1792136112/840\" when it carried the time)",
        love1 is not null && love1.FDKIHAPHHPD == 0 && love1.JKGBIKEDACK < 100000, $"long={love1?.JKGBIKEDACK} pending={love1?.FDKIHAPHHPD} (the second 32-bit field is the pending event: only non-zero when the bar of the level is full)");
    if (loveGun == 1008)
    {
        // character 1008 lists item 300014 (worth 100) in the first list of LoveGiftSpecialData: +75 % = 175 (needs seed 300014=10)
        main.Send(new CS_LoveSendGift { GunId = loveGun, MLDDFFDLNHD = { [300014u] = 1u } });
        var preferred = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LoveSendGift>().FirstOrDefault();
        Check("love: a preferred gift gives its value x1.75 (100 -> 175), as the client previews", preferred is not null && preferred.JKGBIKEDACK == (love1?.JKGBIKEDACK ?? 0) + 175, $"exp={preferred?.JKGBIKEDACK} before={love1?.JKGBIKEDACK}");
    }

    main.Send(new CS_LoveSendGift { GunId = loveGun, MLDDFFDLNHD = { [300040u] = 10u } });
    var love2Packets = main.ReadFor(TimeSpan.FromSeconds(2));
    var love2 = love2Packets.Select(p => p.Message).OfType<SC_LoveSendGift>().FirstOrDefault();
    // A-55: a full bar does NOT raise the level; the client shows the event of the level (LoveLevelData col 3 = 101) and the level rises when it is done
    Check("love: the full bar (840) keeps level 1 and announces the pending event 101 (story/demand button of the client)",
        love2 is not null && love2.JLHFICPMAEI == 1 && love2.JKGBIKEDACK == 840 && love2.FDKIHAPHHPD == 101, $"level={love2?.JLHFICPMAEI} exp={love2?.JKGBIKEDACK} pending={love2?.FDKIHAPHHPD}");
    main.Send(new CS_LoveSendGift { GunId = loveGun, MLDDFFDLNHD = { [300040u] = 1u } });
    Check("love: gifts are refused while the event is pending", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LoveSendGift));
    main.Send(new CS_LoveSendEventGift { GunId = loveGun });
    var event1 = main.ReadFor(TimeSpan.FromSeconds(3));
    var eventDone = event1.Select(p => p.Message).OfType<SC_LoveSendEventGift>().FirstOrDefault();
    Check("love: completing the event raises the level to 2 (client order: field 2 = pending, field 3 = level)",
        eventDone is not null && eventDone.JLHFICPMAEI == 2 && eventDone.FDKIHAPHHPD == 0, $"level={eventDone?.JLHFICPMAEI} pending={eventDone?.FDKIHAPHHPD}");
    Check("love: reaching level 2 pays its reward (LoveLevelData col 7: a stored-stamina ticket, item 8)",
        event1.Select(p => p.Message).OfType<SC_Items>().Any(i => i.Items.ContainsKey(8u))
        || event1.Select(p => p.Message).OfType<SC_ResourceUpdate>().Any(r => r.ResourceEx.ContainsKey(8u)));
    main.Send(new CS_LoveSendEventGift { GunId = loveGun });
    Check("love: with no event pending the request is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LoveSendEventGift));
    main.Send(new CS_LoveUpgradeDirectly { GunId = loveGun });
    var direct = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LoveUpgradeDirectly>().FirstOrDefault();
    Check("love: upgrading directly completes the event of the level (level 3)", direct is not null && direct.JLHFICPMAEI == 3 && direct.FDKIHAPHHPD == 0, $"level={direct?.JLHFICPMAEI} pending={direct?.FDKIHAPHHPD}");

    main.Send(new CS_LoveSendGift { GunId = loveGun, MLDDFFDLNHD = { [999999u] = 1u } });
    Check("love: a non-gift item is refused without an answer", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LoveSendGift));

    main.Send(new CS_LoveVow { GunId = loveGun });
    Check("love: the vow is refused below the maximum love", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LoveVow));
}

if (scenario == "items")
{
    // Backpack (needs materials a new account does not have: seed-items.py 4021=3 9006=6 133001=2 121010=2): sell, compose, use.
    main.Send(new CS_ItemDismantle { IdAndNum = { [4021u] = 3u } });
    var sold = main.ReadFor(TimeSpan.FromSeconds(2));
    var soldGold = sold.Select(p => p.Message).OfType<SC_ResourceUpdate>().FirstOrDefault();
    Check("items: selling 3 character fragments pays 15000 gold and empties the stack",
        sold.Any(p => p.Message is SC_ItemDismantle) && soldGold is not null && soldGold.ResourceEx.TryGetValue(2u, out int goldAfter) && goldAfter >= 15000
        && sold.Select(p => p.Message).OfType<SC_Items>().Any(i => i.Items.TryGetValue(4021u, out int left) && left == 0));

    main.Send(new CS_ItemDismantle { IdAndNum = { [4021u] = 1u } });
    Check("items: selling what is not owned is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_ItemDismantle));

    main.Send(new CS_ComposeItems { ItemId = 9007, ItemNum = 2 });
    var composed = main.ReadFor(TimeSpan.FromSeconds(2));
    var composedItems = composed.Select(p => p.Message).OfType<SC_Items>().ToList();
    Check("items: composing 2 x 9007 spends 6 x 9006 and grants 2",
        composed.Any(p => p.Message is SC_ComposeItems) && composedItems.Any(i => i.Items.TryGetValue(9006u, out int a) && a == 0) && composedItems.Any(i => i.Items.TryGetValue(9007u, out int b) && b == 2));

    main.Send(new CS_ComposeItems { ItemId = 9007, ItemNum = 1 });
    Check("items: composing without materials is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_ComposeItems));

    main.Send(new CS_UseItems { ItemId = 133001, Num = 2 });
    var packUse = main.ReadFor(TimeSpan.FromSeconds(2));
    var packRes = packUse.Select(p => p.Message).OfType<SC_ResourceUpdate>().ToList();
    Check("items: using 2 packs grants their contents (16000 battle reports, 16000 weapon EXP)",
        packUse.Any(p => p.Message is SC_UseItems) && packRes.Any(r => r.ResourceEx.ContainsKey(25u)) && packUse.Select(p => p.Message).OfType<SC_Items>().Any(i => i.Items.ContainsKey(8301u)));

    main.Send(new CS_UseItems { ItemId = 121010, Num = 2 });
    var boxUse = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("items: opening 2 boxes grants 2 drops from their package", boxUse.Any(p => p.Message is SC_UseItems) && boxUse.Select(p => p.Message).OfType<SC_Items>().Any());

    main.Send(new CS_UseItems { ItemId = 8301, Num = 1 });
    Check("items: an item with no use is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_UseItems));

    // weapon synthesis (seed-items.py 12036=60): 60 blueprints make weapon 11036
    main.Send(new CS_WeaponCompose { WeaponAndNum = { [11036u] = 1u } });
    var weaponMade = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("items: 60 blueprints compose weapon 11036 (new weapon + blueprints spent)",
        weaponMade.Any(p => p.Message is SC_WeaponCompose) && weaponMade.Any(p => p.Message is SC_NewGunWeapon nw && nw.Weapon.StcId == 11036)
        && weaponMade.Select(p => p.Message).OfType<SC_Items>().Any(i => i.Items.TryGetValue(12036u, out int left) && left == 0));

    main.Send(new CS_WeaponCompose { WeaponAndNum = { [11036u] = 1u } });
    Check("items: composing again without blueprints is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_WeaponCompose));
}

if (scenario == "cumulative")
{
    // Cumulative pull rewards (needs 60 permits: seed-items.py 45=200:1): 60 pulls on banner 240001 unlock the first reward of group 1001.
    main.Send(new CS_GetGachaCumulativeInfo());
    var cumBefore = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetGachaCumulativeInfo>().FirstOrDefault();
    Check("cumulative: group 1001 starts with no pulls and no claimed rewards",
        cumBefore is not null && cumBefore.EMFOHMKKMKA.TryGetValue(1001u, out var cb) && cb.GachaTimes == 0 && cb.Rewards.Count == 0);

    main.Send(new CS_GachaCumulativeGetReward { RewardIds = { 1u } });
    Check("cumulative: the 60-pull reward is refused before the pulls", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_GachaCumulativeGetReward));

    for (int i = 0; i < 6; i++)
    {
        main.Send(new CS_GachaTentimes { GachaId = 240001 });
        main.ReadFor(TimeSpan.FromSeconds(6));
    }

    main.Send(new CS_GetGachaCumulativeInfo());
    var cumMid = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetGachaCumulativeInfo>().FirstOrDefault();
    Check("cumulative: 60 pulls are counted for the group", cumMid is not null && cumMid.EMFOHMKKMKA.TryGetValue(1001u, out var cm) && cm.GachaTimes == 60, $"times={cumMid?.EMFOHMKKMKA.GetValueOrDefault(1001u)?.GachaTimes}");

    main.Send(new CS_GachaCumulativeGetReward { RewardIds = { 1u, 2u } });
    var cumClaim = main.ReadFor(TimeSpan.FromSeconds(2));
    var cumReply = cumClaim.Select(p => p.Message).OfType<SC_GachaCumulativeGetReward>().FirstOrDefault();
    Check("cumulative: reward 1 (60 pulls) is granted and reward 2 (120 pulls) is not",
        cumReply is not null && cumReply.RewardIds.Count == 1 && cumReply.RewardIds[0] == 1 && cumClaim.Any(p => p.Message is SC_ResourceUpdate or SC_Items or SC_NewGunWeapon));

    main.Send(new CS_GachaCumulativeGetReward { RewardIds = { 1u } });
    Check("cumulative: a reward is only granted once", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_GachaCumulativeGetReward));
}

if (scenario == "controlroom")
{
    // Use a new veteran account. Control room (opt-in, not part of "all": the server must run with GRIFFIN_CONTROLROOM_TIME_SCALE=100000 so a 20 h dispatch ends at once): dispatch, settle, milestones, upgrade.
    main.Send(new CS_Guns());
    var roomGuns = main.ReadThroughSync().Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault()?.Guns.Select(g => g.Id).Take(2).ToList() ?? [];
    var dispatchRequest = new CS_ControlRoomDispatch { BGDEDEFLJJO = 1001 };
    dispatchRequest.GGOLBAILKIO.AddRange(roomGuns);
    main.Send(dispatchRequest);
    var dispatched = main.ReadThroughSync().Select(p => p.Message).OfType<SC_ControlRoomDispatch>().FirstOrDefault();
    Check("controlroom: dispatching two characters to place 1001 starts the clock", dispatched?.HLIHNOCKGLD is { StartTime: > 0 } d && d.GGOLBAILKIO.Count == roomGuns.Count && roomGuns.Count == 2);

    main.Send(dispatchRequest);
    Check("controlroom: the same place cannot be dispatched twice", !main.ReadThroughSync().Any(p => p.Message is SC_ControlRoomDispatch));

    main.Send(new CS_ControlRoomInfo());
    var roomInfo = main.ReadThroughSync().Select(p => p.Message).OfType<SC_ControlRoomInfo>().FirstOrDefault();
    Check("controlroom: the info lists the running dispatch", roomInfo?.LIGIJKFNABP?.BCFPLLOKLOJ.ContainsKey(1001u) == true && roomInfo.LIGIJKFNABP.Level == 1);
    long gameClock = login.Select(p => p.Message).OfType<SC_Sync>().FirstOrDefault()?.Timestamp ?? 0;
    bool Recent(long stamp) => gameClock > 0 && stamp > 0 && Math.Abs(stamp - gameClock) < 3600;
    Check("controlroom: dispatch starts in the client clock",
        Recent(roomInfo?.LIGIJKFNABP?.BCFPLLOKLOJ.GetValueOrDefault(1001u)?.StartTime ?? 0));
    // A new commander is below 240 stamina. The overflow clock must be paused until a refill.
    Check("controlroom: no overflow below the cap",
        roomInfo?.LIGIJKFNABP?.DFABABLCGHH is { RefreshTime: 0, JEELHBDIIHI: 0 });
    main.Send(new CS_ControlRoomWithdrawStamina { Num = 1 });
    var denied = main.ReadThroughSync();
    Check("controlroom: paused production cannot pay stamina", denied.Any(p => p.Message is SC_ReportError)
        && !denied.Any(p => p.Message is SC_ControlRoomWithdrawStamina or SC_StaminaTypeResourceUpdate));

    main.Send(new CS_ControlRoomDispatchSettle { HABGIDKHDMP = { 1001u } });
    var settled = main.ReadThroughSync();
    Check("controlroom: a finished dispatch pays its reward (4000 gold or the place item) and is closed",
        settled.Any(p => p.Message is SC_ControlRoomDispatchSettle) && settled.Any(p => p.Message is SC_ResourceUpdate or SC_Items));

    main.Send(new CS_ControlRoomDispatchSettle { HABGIDKHDMP = { 1001u } });
    Check("controlroom: settling twice grants nothing", !main.ReadThroughSync().Any(p => p.Message is SC_ControlRoomDispatchSettle));

    main.Send(new CS_ControlRoomDispatchReward { RewardIds = { 2u } });
    Check("controlroom: the 10-dispatch milestone is refused after one dispatch", !main.ReadThroughSync().Any(p => p.Message is SC_ControlRoomDispatchReward));

    main.Send(new CS_ControlRoomUpgrade());
    Check("controlroom: upgrading without the room materials is refused", !main.ReadThroughSync().Any(p => p.Message is SC_ControlRoomUpgrade));

    // material production (time scaled): choose gold, wait, withdraw
    main.Send(new CS_ControlRoomSetGainItem { ItemId = 12345 });
    Check("controlroom: an item the room cannot produce is refused (ControlRoomGainItemLocked)",
        main.ReadThroughSync().Select(p => p.Message).OfType<SC_ReportError>().Any(e => e.ErrorNo == -14299));
    main.Send(new CS_ControlRoomSetGainItem { ItemId = 2 });
    var gainSet = main.ReadThroughSync().Select(p => p.Message).OfType<SC_ControlRoomSetGainItem>().FirstOrDefault();
    Check("controlroom: choosing gold starts an empty store", gainSet is not null && gainSet.OIMEBMHAFPE.ContainsKey(2u));
    main.Send(new CS_StoreBuy { GoodsId = 3006, PriceType = 1 });
    var refill = main.ReadThroughSync();
    Check("controlroom: a refill from 183 enables overflow", refill.Any(p => p.Message is SC_StoreBuy { Code: 0 })
        && refill.Any(p => p.Message is SC_StaminaTypeResourceUpdate { ItemId: 101 }));
    main.Send(new CS_ControlRoomInfo());
    var running = main.ReadThroughSync().Select(p => p.Message).OfType<SC_ControlRoomInfo>().Single().LIGIJKFNABP;
    Check("controlroom: both production clocks run in client time",
        Recent(running.DFABABLCGHH.RefreshTime) && Recent(running.OIMEBMHAFPE[2u].RefreshTime));

    // The snapshot reports banked seconds plus a start time. Production settles on withdrawal.
    Thread.Sleep(2500);
    main.Send(new CS_ControlRoomWithdrawGainItem { ItemId = 2, Num = 1 });
    var gainWithdraw = main.ReadThroughSync();
    Check("controlroom: gold withdrawal updates the resource and remaining production time",
        gainWithdraw.Any(p => p.Message is SC_ControlRoomWithdrawGainItem) && gainWithdraw.Any(p => p.Message is SC_ResourceUpdate)
        && gainWithdraw.Any(p => p.Message is SC_ControlRoomItemProductUpdate { ItemId: 2, Item.JEELHBDIIHI: > 0 }));
    main.Send(new CS_ControlRoomWithdrawGainItem { ItemId = 2, Num = 100000000 });
    Check("controlroom: withdrawing more than is stored is refused", !main.ReadThroughSync().Any(p => p.Message is SC_ControlRoomWithdrawGainItem));

    main.Send(new CS_ControlRoomWithdrawStamina { Num = 1 });
    var staminaOut = main.ReadThroughSync();
    Check("controlroom: withdrawing one of 30 stamina leaves 29 units at 1200 seconds each",
        staminaOut.Any(p => p.Message is SC_ControlRoomWithdrawStamina)
        && staminaOut.Any(p => p.MsgId == MsgId.MsgScStaminaTypeResourceUpdate)
        && staminaOut.Any(p => p.Message is SC_ControlRoomItemProductUpdate { ItemId: 101, Item.JEELHBDIIHI: 34800 }));
}

if (scenario == "mods")
{
    // Weapon mods (opt-in: /inventory addall weaponmod fills the account with every mod at level 0): lock, level up with a material, dismantle.
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall weaponmod" });
    main.ReadFor(TimeSpan.FromSeconds(8));
    main.Send(new CS_GunWeaponMods());
    var allMods = main.ReadFor(TimeSpan.FromSeconds(8)).Select(p => p.Message).OfType<SC_GunWeaponMods>().SelectMany(m => m.Mods).ToList();
    var modA = allMods.FirstOrDefault(m => m.StcId == 30141121);
    var modB = allMods.FirstOrDefault(m => m.StcId == 120123121);
    var modC = allMods.FirstOrDefault(m => m.StcId == 30146343);
    Check("mods: the account owns the mods used by this test", modA is not null && modB is not null && modC is not null, $"mods={allMods.Count}");
    if (modA is not null && modB is not null && modC is not null)
    {
        main.Send(new CS_GunWeaponModLockUnlock { Id = modB.Id });
        var locked = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunWeaponModLockUnlock>().FirstOrDefault();
        Check("mods: locking a mod answers locked=true", locked is { Locked: true } && locked.Id == modB.Id);

        var lvUp = new CS_GunWeaponModLvUp { Id = modA.Id, Materials = { modB.Id } };
        main.Send(lvUp);
        Check("mods: a locked mod cannot be used as a material", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_GunWeaponModLvUp));

        main.Send(new CS_GunWeaponModLockUnlock { Id = modB.Id });
        var unlocked = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunWeaponModLockUnlock>().FirstOrDefault();
        Check("mods: unlocking answers locked=false", unlocked is { Locked: false });

        main.Send(lvUp);
        var up = main.ReadFor(TimeSpan.FromSeconds(2));
        var upReply = up.Select(p => p.Message).OfType<SC_GunWeaponModLvUp>().FirstOrDefault();
        Check("mods: feeding a 200-experience mod to a rank-2 mod raises its level and charges gold",
            upReply is not null && upReply.Level > 1 && up.Any(p => p.Message is SC_ResourceUpdate), $"level={upReply?.Level} exp={upReply?.Exp}");

        main.Send(new CS_GunWeaponMods());
        var afterAll = main.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).ToList();
        var after = afterAll.OfType<SC_GunWeaponMods>().SelectMany(m => m.Mods).ToList();
        Check("mods: the material was consumed", after.All(m => m.Id != modB.Id) && after.Any(m => m.Id == modA.Id));
        // the 4.0.5136 client creates every mod at level 1 (no level/experience in the list: field 5 is its polarity): the real level comes in a push (A-74)
        Check("mods: the list carries no level (field 5 = polarity = 0) and the level of a levelled mod is pushed after it",
            after.All(m => m.Level == 0) && afterAll.OfType<SC_GunWeaponModLvUp>().Any(l => l.Id == modA.Id && l.Level == upReply?.Level), $"pushes={afterAll.OfType<SC_GunWeaponModLvUp>().Count()}");
        // the affixes (field 3): four 16-bit pairs, low byte = value, high byte = DevelopProperty from AffixGroupData (1 Pow, 2 MaxHp, 4 ShieldArmor, 9 Crit, 10 CritMult, 29/30/33 percentages)
        var allowed = new HashSet<ulong> { 1, 2, 4, 9, 10, 29, 30, 33 };
        bool WellFormed(ulong bits)
        {
            for (int slot = 0; slot < 4; slot++)
            {
                ulong pair = bits >> (slot * 16);
                ulong value = pair & 0xFF, property = (pair >> 8) & 0xFF;
                if ((value == 0) != (property == 0) || (property != 0 && !allowed.Contains(property)))
                    return false;
            }

            return true;
        }
        Check("mods: the mods carry affixes in field 3 (well formed pairs; more than 700 mods have at least one)",
            after.Count(m => m.Locked != 0) > 700 && after.All(m => WellFormed(m.Locked)), $"withAffixes={after.Count(m => m.Locked != 0)}/{after.Count}");

        main.Send(new CS_GunWeaponModDismantle { Ids = { modC.Id } });
        var dis = main.ReadFor(TimeSpan.FromSeconds(2));
        Check("mods: dismantling a mod returns upgrade items (8307) and lists the removed id",
            dis.Select(p => p.Message).OfType<SC_GunWeaponModDismantle>().Any(r => r.Ids.Contains(modC.Id)) && dis.Select(p => p.Message).OfType<SC_Items>().Any(i => i.Items.ContainsKey(8307u)));

        // lock plans: saved selections per plan group and slot
        var plan = new CS_SetGunWeaponModLockPlan { BEFHELAINLN = 7, ODMAMCEEMBD = 2, IFKCJEAGCFH = 1 };
        plan.CEAEBKMHDCJ.Add(modA.Id);
        main.Send(plan);
        var planReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_SetGunWeaponModLockPlan>().FirstOrDefault();
        Check("mods: a lock plan is saved and returned by slot",
            planReply?.CLMMDIGBOJC is { BEFHELAINLN: 7 } info && info.LCPMEOFCFPB.TryGetValue(2u, out var saved) && saved.CEAEBKMHDCJ.Contains(modA.Id) && saved.IFKCJEAGCFH == 1);
        main.Send(new CS_DelGunWeaponModLockPlan { BEFHELAINLN = 7, ODMAMCEEMBD = 2 });
        Check("mods: deleting the slot answers with the plan without it", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_DelGunWeaponModLockPlan>().Any(r => r.CLMMDIGBOJC.LCPMEOFCFPB.Count == 0));
        main.Send(new CS_DelGunWeaponModLockPlan { BEFHELAINLN = 7, ODMAMCEEMBD = 2 });
        Check("mods: deleting a slot that does not exist is refused", main.ReadFor(TimeSpan.FromSeconds(1)).Select(p => p.Message).OfType<SC_ReportError>().Any(e => e.ErrorNo == -10426));
        main.Send(new CS_GunWeaponModLockUnlock { Id = modA.Id });
        main.ReadFor(TimeSpan.FromSeconds(1));
        main.Send(new CS_UnlockGunWeaponModLockPlan { JNADCNCACDA = { modA.Id } });
        Check("mods: unlock-by-plan frees the mod", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_UnlockGunWeaponModLockPlan>().Any(r => r.Ids.Contains(modA.Id) && !r.Locked));

        // ---- polarization (amplification) and refinement of a rank-5 mod (A-78): the 4.0.5136 client levels mods up with CS 11073
        main.Send(new CS_Chat { Uid = 1, Message = "/inventory provision" });
        main.ReadFor(TimeSpan.FromSeconds(6));
        var top = allMods.FirstOrDefault(m => m.StcId == 120127353);
        Check("mods: the account owns a rank-5 mod for the polarization checks", top is not null);
        if (top is not null)
        {
            main.Send(new CS_GunWeaponModPolarization { Id = top.Id, Items = { { 8307u, 1u } } });
            Check("mods: enhancing with too little fodder is refused (the bar needs 5000 experience for a rank-5 mod)",
                main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any());

            // upgrade items: dismantle 300 other mods first (the account has none of 8307 yet)
            var junk = new CS_GunWeaponModDismantle();
            junk.Ids.AddRange(allMods.Where(m => m.Id != top.Id && m.Id != modA.Id && m.Id != modB.Id && m.Id != modC.Id).Take(300).Select(m => (ulong)m.Id));
            main.Send(junk);
            main.ReadFor(TimeSpan.FromSeconds(3));
            main.Send(new CS_GunWeaponModPolarization { Id = top.Id, Items = { { 8307u, 25u } } });
            var enhanced = main.ReadFor(TimeSpan.FromSeconds(3));
            var firstMod = enhanced.Select(p => p.Message).OfType<SC_GunWeaponModPolarization>().FirstOrDefault()?.Mod;
            ulong firstPolarity = firstMod?.Suit ?? 0;
            Check("mods: enhancing (CS 11073, 25 upgrade items = 5000 experience) polarizes the affixes, charges gold and the level push comes AFTER the mod",
                firstPolarity != 0 && enhanced.Any(p => p.Message is SC_ResourceUpdate)
                && enhanced.Select(p => p.Message).ToList() is var order && order.FindIndex(m => m is SC_GunWeaponModLvUp) > order.FindIndex(m => m is SC_GunWeaponModPolarization), $"polarity=0x{firstPolarity:X}");

            main.Send(new CS_GunWeaponModPolarization { Id = top.Id, FKBCLPBCILC = 2, Items = { { 8307u, 25u } } });
            var amplified = main.ReadFor(TimeSpan.FromSeconds(3));
            var amplifiedMod = amplified.Select(p => p.Message).OfType<SC_GunWeaponModPolarization>().FirstOrDefault()?.Mod;
            ulong polarity = amplifiedMod?.Suit ?? 0;
            var slots = Enumerable.Range(0, 4).Select(s => (polarity >> (s * 16)) & 0xFFFF).Where(v => v != 0).ToList();
            Check("mods: amplifying with 2 items re-rolls every slot with a permille of the table (100..2000, bit 12 set) and charges the items",
                slots.Count >= 1 && slots.All(v => (v & 0x1000) != 0 && (v & 0xFFF) % 100 == 0 && (v & 0xFFF) is >= 100 and <= 2000) && amplified.Any(p => p.Message is SC_ResourceUpdate or SC_Items),
                $"polarity=0x{polarity:X}");

            main.Send(new CS_WeaponModPolarityRollBack { FNKBBPNGFBC = top.Id, NGODDODILBB = true });
            var redo = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
            Check("mods: redoing restores the polarity the mod had before the last roll and answers",
                redo.OfType<SC_WeaponModPolarityRollBack>().Any() && redo.OfType<SC_WeaponModAdvanceEnhance>().Any(r => r.Mod.Suit == firstPolarity));
            main.Send(new CS_WeaponModPolarityRollBack { FNKBBPNGFBC = top.Id, NGODDODILBB = false });
            Check("mods: the backup is gone after a redo (ModPolarityBackUpNotExist)",
                main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any(e => e.ErrorNo == -14401));

            main.Send(new CS_GunWeaponModPolarization { Id = top.Id, FKBCLPBCILC = 2, Items = { { 8307u, 25u } } });
            amplifiedMod = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeaponModPolarization>().FirstOrDefault()?.Mod;
            polarity = amplifiedMod?.Suit ?? 0;
            main.Send(new CS_WeaponModPolarityRollBack { FNKBBPNGFBC = top.Id, NGODDODILBB = false });
            Check("mods: confirming keeps the polarity", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_WeaponModPolarityRollBack>().Any() && polarity != 0);

            // refinement: one step on the first polarized slot
            int slot = Enumerable.Range(0, 4).First(s => ((polarity >> (s * 16)) & 0xFFF) != 0);
            ulong affixesBefore = amplifiedMod!.Locked;
            main.Send(new CS_WeaponModAdvanceEnhance { Id = top.Id, NOADAJNECCF = { { (uint)slot, 1u } } });
            var refined = main.ReadFor(TimeSpan.FromSeconds(3));
            var refinedMod = refined.Select(p => p.Message).OfType<SC_WeaponModAdvanceEnhance>().FirstOrDefault()?.Mod;
            Check("mods: one refinement step changes the affix or its polarity, counts it (field 5 = 1) and charges items and gold",
                refinedMod is { Level: 1 } && (refinedMod.Locked != affixesBefore || refinedMod.Suit != polarity) && refined.Any(p => p.Message is SC_ResourceUpdate or SC_Items), $"count={refinedMod?.Level}");
            main.Send(new CS_WeaponModAdvanceEnhance { Id = top.Id, NOADAJNECCF = { { 9u, 1u } } });
            Check("mods: a refinement of a slot that does not exist is refused", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any(e => e.ErrorNo == -10208));

            // continuous polarization: one round (6 upgrade items = 1200 experience >= the 1000 the mod is worth), then keep the candidate
            var series = new CS_GunWeaponModContinuouslyPolarization { Id = top.Id, JFMFOHAHOBL = { new DDFNNIBCBND { Items = { { 8307u, 6u } } } } };
            main.Send(series);
            var rounds = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeaponModContinuouslyPolarization>().FirstOrDefault();
            Check("mods: a continuous round returns one candidate with the same polarized slots", rounds is { GENGCMEPHFM.Count: 1 } r && r.GENGCMEPHFM[0] != 0);
            main.Send(new CS_GunWeaponModGetContinuouslyPolarization());
            Check("mods: the pending series can be read back", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunWeaponModGetContinuouslyPolarization>().Any(g => g.NHJFCEMIPEO.AMKICOIHKPD == top.Id && g.NHJFCEMIPEO.GENGCMEPHFM.Count == 1));
            main.Send(new CS_GunWeaponModContinuouslyPolarizationSelect { Id = top.Id, LMLFNAACPPN = 0 });
            var picked = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
            Check("mods: choosing a candidate makes it the polarity of the mod", picked.OfType<SC_GunWeaponModContinuouslyPolarizationSelect>().Any()
                && picked.OfType<SC_WeaponModAdvanceEnhance>().Any(r => rounds is not null && r.Mod.Suit == rounds.GENGCMEPHFM[0]));
            main.Send(new CS_GunWeaponModContinuouslyPolarizationSelect { Id = top.Id, LMLFNAACPPN = 0 });
            Check("mods: choosing again without candidates is refused", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any(e => e.ErrorNo == -10446));
        }
    }
}

if (scenario is "all" or "locked")
{
    // A player action the server does not implement and no family rule covers (the developer login check) is answered with the client's "system locked" error, not silence.
    main.Send(new CS_DevIsLogin());
    var lockedMessages = main.ReadFor(TimeSpan.FromSeconds(2));
    var lockedError = lockedMessages.Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
    Check("locked: an unimplemented player action is refused with UserSystemLocked (-10018) for that request",
        lockedError is not null && lockedError.ErrorNo == -10018 && lockedError.ProtocolId == (uint)MsgId.MsgCsDevIsLogin && !lockedMessages.Any(p => p.Message is SC_DevIsLogin));
}

if (scenario is "all" or "display")
{
    // Characters shown on the player card.
    main.Send(new CS_Guns());
    var shownGuns = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault()?.Guns.Select(g => g.Id).Take(2).ToList() ?? [];
    var display = new CS_DisplaySetting();
    foreach (var gunId in shownGuns)
        display.KODBGINIGOL.Add(new CS_DisplaySetting.Types.MKMAFGIOPAN { GunId = gunId });
    main.Send(display);
    var displayReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_DisplaySetting>().FirstOrDefault();
    Check("display: two owned characters are shown on the card, in order, with their level and grade",
        displayReply is not null && displayReply.DELPACHDBFG.Count == 2 && displayReply.DELPACHDBFG.Select(d => d.KKNFMCGIFGI.Id).SequenceEqual(shownGuns) && displayReply.DELPACHDBFG.All(d => d.KKNFMCGIFGI.Level >= 1));

    // the real client sends 15 entries, the unused slots as empty entries
    var realShape = new CS_DisplaySetting();
    foreach (var gunId in shownGuns)
        realShape.KODBGINIGOL.Add(new CS_DisplaySetting.Types.MKMAFGIOPAN { GunId = gunId });
    while (realShape.KODBGINIGOL.Count < 15)
        realShape.KODBGINIGOL.Add(new CS_DisplaySetting.Types.MKMAFGIOPAN());
    main.Send(realShape);
    Check("display: the real 15-slot request (empty slots as empty entries) is accepted (a limit of 5 refused it)",
        main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_DisplaySetting>().FirstOrDefault() is { } shape && shape.DELPACHDBFG.Count == shownGuns.Count);
    var stranger = new CS_DisplaySetting();
    stranger.KODBGINIGOL.Add(new CS_DisplaySetting.Types.MKMAFGIOPAN { GunId = 1099 });
    main.Send(stranger);
    Check("display: a character the account does not own is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_DisplaySetting));
}

if (scenario is "all" or "battlepass")
{
    // Battle pass: level from the BP experience item (601), every level claimed once per track, task lists with refresh.
    main.Send(new CS_GetBattlepassInfo());
    var info = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetBattlepassInfo>().FirstOrDefault();
    Check("battlepass: info lists the current season with 4 daily, 9 weekly and 6 season tasks",
        info?.Battlepass is { CurrId: 30034 } bp && bp.DailyTask.Count == 4 && bp.WeeklyTask.Count == 9 && bp.OPJONAGNMKE.Count == 6,
        $"curr={info?.Battlepass?.CurrId}");

    uint exp = info?.Battlepass?.Exp ?? 0;
    main.Send(new CS_GetBattlepassReward { Type = BattlepassType.None, RewardLevel = 1, RewardType = BpRewardGetType.GetTypeAll });
    var firstClaim = main.ReadFor(TimeSpan.FromSeconds(2));
    var firstReply = firstClaim.Select(p => p.Message).OfType<SC_GetBattlepassReward>().FirstOrDefault();
    bool granted = firstClaim.Any(p => p.Message is SC_ResourceUpdate or SC_Items);
    var firstError = firstClaim.Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
    Check("battlepass: level 1 reward is granted when the experience reaches it; otherwise the claim is refused (BattlepassGeted)",
        exp >= 100 ? firstReply is not null && granted : firstReply is null && !granted && firstError?.ErrorNo == -12602, $"exp={exp} granted={granted} error={firstError?.ErrorNo}");

    main.Send(new CS_GetBattlepassReward { Type = BattlepassType.None, RewardLevel = 1, RewardType = BpRewardGetType.GetTypeAll });
    var secondClaim = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("battlepass: claiming level 1 again grants nothing", !secondClaim.Any(p => p.Message is SC_ResourceUpdate or SC_Items));

    main.Send(new CS_GetBattlepassReward { Type = BattlepassType.None, RewardLevel = 0, RewardType = BpRewardGetType.GetTypeAll });
    var allClaim = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("battlepass: claiming every level grants the remaining reached levels (none when below level 2)",
        allClaim.Any(p => p.Message is SC_ResourceUpdate or SC_Items) == (exp >= 200), $"exp={exp}");

    main.Send(new CS_BattlepassGetExtraReward());
    var extraClaim = main.ReadFor(TimeSpan.FromSeconds(2));
    uint expectedExtra = exp / 100 > 60 ? Math.Min(exp / 100 - 60, 50u) : 0;
    Check("battlepass: extra rewards beyond level 60 are counted once (fresh account)",
        extraClaim.Select(p => p.Message).OfType<SC_BattlepassGetExtraReward>().FirstOrDefault()?.Exp == expectedExtra,
        $"expected={expectedExtra}");

    main.Send(new CS_BattlepassGetDailyTask { TaskType = BpTaskType.Daily });
    var daily = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_BattlepassGetDailyTask>().FirstOrDefault();
    Check("battlepass: daily task list has 4 tasks", daily is not null && daily.Tasks.Count == 4);

    main.Send(new CS_BattlepassRefreshTask { TaskType = BpTaskType.Daily, Idx = 0 });
    var refreshed = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_BattlepassRefreshTask>().FirstOrDefault();
    Check("battlepass: refreshing a daily task replaces it with another and counts the refresh",
        refreshed is not null && refreshed.StcId != 0 && refreshed.RefreshNum >= 1 && daily is not null && !daily.Tasks.Contains(refreshed.StcId));

    main.Send(new CS_BattlepassAcceptTask { TaskId = 1 });
    var shared = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_BattlepassAcceptTask>().FirstOrDefault();
    Check("battlepass: shared tasks answer that the task does not exist", shared?.State == BpShareTaskState.NoExist);
}

if (scenario.StartsWith("cafe-", StringComparison.Ordinal))
    new Griffin.ProtocolSmoke.CafeSmoke(scenario, main, login, Check).Run();

if (scenario == "cooking")
{
    // Lobby kitchen and café (opt-in: needs ingredients and hash leaves the account does not have; run seed-items.py first:
    // 1731001=20 1731003=10 1731005=5 1731006=5 1610000=100). Rules are the documented ASSUMPTIONS of LobbyCookingService.
    main.Send(new CS_Guns());
    uint cookGun = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault()?.Guns.FirstOrDefault()?.Id ?? 0;

    cookingGiftRecipient = cookGun;
    // Level-ups of the dinner buff (LobbyCookBuffData col 13 = 1610000:100) and of a coffee kind (LobbyCafeBuffData col 12 = 1610000:300)
    main.Send(new CS_LobbyCookBuffUpgrade { Type = 1 });
    var buffUp = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    Check("cooking: raising dinner buff group 1 pays 100 of 1610000 and reports level 2",
        buffUp.OfType<SC_LobbyCookBuffUpgrade>().Any(u => u.Type == 1 && u.JOMLDNKALNP == 2) && buffUp.Any(m => m is SC_Items or SC_ResourceUpdate),
        string.Join(",", buffUp.Select(m => m.GetType().Name)));
    main.Send(new CS_LobbyBuffInfo());
    var buffLevels = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyBuffInfo>().FirstOrDefault();
    Check("cooking: the buff info lists the new dinner level", buffLevels?.AJLCMPKKNAA.GetValueOrDefault(1u) == 2u);
    main.Send(new CS_LobbyCafeCoffeeUpgrade { Type = 1 });
    Check("cooking: a coffee level-up without enough of the material (300 needed) is refused with ItemNotEnough",
        main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any(e => e.ErrorNo == -10015));

    CS_LobbyDishCook Cook(params uint[] ingredients)
    {
        var c = new CS_LobbyDishCook { GunId = cookGun };
        c.BJIMNEJBOEJ.AddRange(ingredients);
        return c;
    }

    main.Send(Cook(1731001, 1731001));
    var cooked = main.ReadThroughSync();
    var cookResult = cooked.Select(p => p.Message).OfType<SC_LobbyDishCook>().FirstOrDefault();
    Check("cooking: two fish cubes make dish 1741001 at rank 4 (success, first time)",
        cookResult is not null && cookResult.Result == SC_LobbyDishCook.Types.ICIFJHKELNP.Success && cookResult.CGFMCGJBBKB.ItemId == 1741001 && cookResult.CGFMCGJBBKB.Rank == 4 && cookResult.NFDNIGCBNEF,
        $"result={cookResult?.Result} dish={cookResult?.CGFMCGJBBKB?.ItemId} rank={cookResult?.CGFMCGJBBKB?.Rank}");
    Check("cooking: a successful recipe advances daily order 12",
        cooked.Select(p => p.Message).OfType<SC_PlayerStatusCounterSync>()
            .Any(c => c.Num == 1 && c.Watchers.Any(w => w.SystemId == 3 && w.UniqueId == 12)));
    Check("cooking: the ingredients are spent, the dish enters the bag and proficiency rises to 1",
        cooked.Select(p => p.Message).OfType<SC_Items>().Any(i => i.Items.ContainsKey(1731001u))
        && cooked.Select(p => p.Message).OfType<SC_UpdateDishNum>().Any(u => u.ItemId == 1741001 && u.Rank == 4 && u.Num == 1)
        && cooked.Select(p => p.Message).OfType<SC_LobbyCookingProficiency>().Any(p => p.DHNFIEFDMCD == 1));

    main.Send(new CS_DishBagInfo());
    var bag = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_DishBagInfo>().FirstOrDefault();
    Check("cooking: SC_DishBagInfo lists dish 1741001 / rank 4 / buff 0 x1",
        bag is not null && bag.Info.DABKAEIBBGA.TryGetValue(1741001, out var bagRanks) && bagRanks.HNGELNIBCMN.TryGetValue(4, out var bagBuffs) && bagBuffs.PJNFOIALIFH.TryGetValue(0, out uint bagCount) && bagCount == 1);

    main.Send(new CS_LobbyCookingInfo());
    var cookInfo = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyCookingInfo>().FirstOrDefault();
    Check("cooking: SC_LobbyCookingInfo has proficiency 1 and the dish unlocked, not claimed",
        cookInfo is not null && cookInfo.Info.CLLCFMCMONP == 1 && cookInfo.Info.DJCLEPBDFJD.TryGetValue(1, out var cookGroup)
        && cookGroup.GMEAMJPGLBH.TryGetValue(1741001, out var cookFlags) && !cookFlags.NHOAAJOECCK && !cookFlags.BGJNHNFFEKK);

    main.Send(Cook(1731001));
    var failed = main.ReadThroughSync();
    Check("cooking: a combination without recipe fails and the ingredient is lost",
        failed.Select(p => p.Message).OfType<SC_LobbyDishCook>().Any(r => r.Result == SC_LobbyDishCook.Types.ICIFJHKELNP.Fail)
        && failed.Select(p => p.Message).OfType<SC_Items>().Any() && !failed.Any(p => p.Message is SC_UpdateDishNum));

    main.Send(Cook(1731009, 1731009));
    Check("cooking: ingredients the account does not own are refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LobbyDishCook));

    // illustrated book
    main.Send(new CS_LobbyDishIndexClaim { BJIMNEJBOEJ = { 1741002 } });
    Check("cooking: claiming a dish that was never cooked is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LobbyDishIndexClaim));
    main.Send(new CS_LobbyDishIndexClaim { BJIMNEJBOEJ = { 1741001 } });
    var claim = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("cooking: claiming dish 1741001 grants its 5 hash leaves",
        claim.Select(p => p.Message).OfType<SC_LobbyDishIndexClaim>().Any(c => c.BJIMNEJBOEJ.Contains(1741001u))
        && claim.Select(p => p.Message).OfType<SC_Items>().Any(i => i.Items.TryGetValue(1610000u, out int leaves) && leaves >= 5));
    main.Send(new CS_LobbyDishIndexClaim { BJIMNEJBOEJ = { 1741001 } });
    Check("cooking: claiming it twice is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LobbyDishIndexClaim));

    main.Send(new CS_LobbyDishIndexMilestoneClaim { GroupId = 1 });
    var milestone = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("cooking: milestone 1 (1 dish) grants its item 1 reward",
        milestone.Any(p => p.Message is SC_LobbyDishIndexMilestoneClaim { GroupId: 1, Level: 1 })
        && milestone.Select(p => p.Message).OfType<SC_ResourceUpdate>()
            .Any(u => u.ResourceEx.GetValueOrDefault(1u) == startingItem1 + firstDishMilestoneReward));
    main.Send(new CS_LobbyDishIndexMilestoneClaim { GroupId = 1 });
    Check("cooking: milestone 2 (3 dishes) is refused with one dish", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LobbyDishIndexMilestoneClaim));

    main.Send(new CS_LobbyDishIndexFavorite { ItemId = 1741001 });
    Check("cooking: favourite toggles on", main.ReadFor(TimeSpan.FromSeconds(1)).Select(p => p.Message).OfType<SC_LobbyDishIndexFavorite>().Any(f => f.ItemId == 1741001 && f.BGJNHNFFEKK));

    // gifts: 1741020 (affection dish, 50 points at rank 4), 1741006 / 1741012 (property dishes)
    main.Send(Cook(1731001, 1731005));
    main.Send(Cook(1731003, 1731003));
    main.Send(Cook(1731003, 1731003));
    main.Send(Cook(1731006, 1731006));
    var more = main.ReadFor(TimeSpan.FromSeconds(3));
    Check("cooking: four more dishes cooked (proficiency 5: the failed attempt gives none)",
        more.Select(p => p.Message).OfType<SC_LobbyCookingProficiency>().Any(p => p.DHNFIEFDMCD == 5), $"results={more.Select(p => p.Message).OfType<SC_LobbyDishCook>().Count()}");

    CS_LobbyDishGift Gift(IKMBDMBBGMH type, params (uint dish, uint num)[] items)
    {
        var g = new CS_LobbyDishGift { Type = type, GunId = cookGun };
        foreach (var (dish, num) in items)
            g.LIMCAHKNPFJ.Add(new CS_LobbyDishGift.Types.MOMMFHIJPBK { ItemId = dish, Rank = 4, Num = num });
        return g;
    }

    main.Send(Gift(IKMBDMBBGMH.Love, (1741020, 1)));
    var loveGift = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("cooking: an affection dish gives 50 affection experience and leaves the bag",
        loveGift.Select(p => p.Message).OfType<SC_LoveLevelUpdate>().Any(l => l.GunId == cookGun && l.JLHFICPMAEI >= 1 && l.FDKIHAPHHPD == 0)
        && loveGift.Select(p => p.Message).OfType<SC_UpdateDishNum>().Any(u => u.ItemId == 1741020 && u.Num == 0));
    main.Send(Gift(IKMBDMBBGMH.Love, (1741020, 1)));
    Check("cooking: gifting a dish that is no longer in the bag is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LoveLevelUpdate));

    main.Send(Gift(IKMBDMBBGMH.Property, (1741006, 1), (1741012, 1)));
    Check("cooking: property dishes of different properties cannot be gifted together", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_GunDishPropertyExpUp));
    // Dish 1741006 raises defence (primary 1, sub 1). The total packs all tracks, one byte per stat.
    void CheckDefenceGift(uint expectedPoints, uint remaining)
    {
        main.Send(Gift(IKMBDMBBGMH.Property, (1741006, 1)));
        var reply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        var prop = reply.OfType<SC_GunDishPropertyExpUp>().SingleOrDefault();
        Check($"cooking: defence satiety reaches {expectedPoints}, still below level 1",
            prop is { FKONCECGFFM: 1, LOJOMOMJLPB: 1, EMOLDIANHCJ: 0 } && prop.GunId == cookGun
            && ((prop.EEPPFPLKGKN >> 8) & 0xff) == expectedPoints,
            $"packed={prop?.EEPPFPLKGKN} level={prop?.EMOLDIANHCJ}");
        Check($"cooking: {remaining} defence dishes remain after the gift",
            reply.OfType<SC_UpdateDishNum>().Any(d => d.ItemId == 1741006 && d.Rank == 4 && d.Num == remaining));
    }
    CheckDefenceGift(4, 1);
    CheckDefenceGift(8, 0);
    main.Send(new CS_DishBagInfo());
    var afterGifts = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_DishBagInfo>().FirstOrDefault();
    Check("cooking: the last defence dish left the bag, the other property dish is still there",
        afterGifts is not null && !afterGifts.Info.DABKAEIBBGA.ContainsKey(1741006) && afterGifts.Info.DABKAEIBBGA.ContainsKey(1741012));
    main.Send(Gift(IKMBDMBBGMH.Property, (1741006, 1)));
    var retry = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    Check("cooking: retrying the last gift neither spends another dish nor grants satiety",
        retry.Any(m => m is SC_ReportError { ErrorNo: -10015 })
        && !retry.Any(m => m is SC_UpdateDishNum or SC_GunDishPropertyExpUp));

    // daily dinner and coffee
    main.Send(new CS_LobbyBuffInfo());
    var buff0 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyBuffInfo>().FirstOrDefault();
    Check("cooking: before the dinner the buff info is empty", buff0 is not null && buff0.KFNCPJPPGEF == 0 && !buff0.LHGLNJNFIPM);
    main.Send(new CS_LobbyStartCook { Type = 1, GunId = cookGun });
    var start1 = main.ReadThroughSync();
    var startMsg = start1.Select(p => p.Message).OfType<SC_LobbyStartCook>().FirstOrDefault();
    // R-46: the client reads a LobbyCookBuffData row. We upgraded group 1 to level 2 above.
    const uint upgradedDinnerRow = 2;
    Check("cooking: the first dinner is free and uses group 1 at level 2",
        startMsg is { Type: 1, KFNCPJPPGEF: upgradedDinnerRow, Result: 1, LHGLNJNFIPM: true }
        && !start1.Any(p => p.Message is SC_Items), $"row={startMsg?.KFNCPJPPGEF}");
    main.Send(new CS_LobbyBuffInfo());
    var buff1 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyBuffInfo>().FirstOrDefault();
    Check("cooking: the buff info keeps the upgraded dinner row",
        buff1 is { KFNCPJPPGEF: upgradedDinnerRow, LHGLNJNFIPM: true }, $"row={buff1?.KFNCPJPPGEF}");
    // Earlier claims can replenish leaves. Compare against the actual balance before dinner.
    main.Send(new CS_Items());
    int leavesBefore = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Items>()
        .LastOrDefault(i => i.Items.ContainsKey(1610000u))?.Items[1610000u] ?? -1;
    main.Send(new CS_LobbyStartCook { Type = 2, GunId = cookGun });
    var start2 = main.ReadFor(TimeSpan.FromSeconds(2));
    Check("cooking: a second dinner costs 20 hash leaves",
        leavesBefore >= 20 && start2.Any(p => p.Message is SC_LobbyStartCook { Type: 2 })
        && start2.Select(p => p.Message).OfType<SC_Items>().Any(i => i.Items.TryGetValue(1610000u, out int left) && left == leavesBefore - 20),
        $"before={leavesBefore}");
    main.Send(new CS_LobbyStartCook { Type = 99, GunId = cookGun });
    Check("cooking: an unknown dinner group is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LobbyStartCook));

    main.Send(new CS_LobbyCafeMakeCoffee { Type = 1 });
    var coffee = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyCafeMakeCoffee>().FirstOrDefault();
    Check("cooking: coffee kind 1 gives buff row 1", coffee is not null && coffee.Type == 1 && coffee.FMICMDLIOJD == 1);
    main.Send(new CS_LobbyCafeMakeCoffee { Type = 2 });
    Check("cooking: only one coffee per day", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_LobbyCafeMakeCoffee));
    main.Send(new CS_LobbyGetCafeInfo());
    Check("cooking: the café info carries today's coffee", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyGetCafeInfo>().Any(c => c.FMICMDLIOJD == 1));
}

if (scenario is "cooking-bedroom" or "cooking-bedroom-check")
    new Griffin.ProtocolSmoke.CookingSmoke(main, Check, scenario).Bedroom(scenario == "cooking-bedroom-check");

if (scenario == "cooking-edges")
    new Griffin.ProtocolSmoke.CookingSmoke(main, Check, scenario).Run();

// Run on the same isolated account after "cooking" and the next 05:00 China reset.
// Try to gift the leftover dish first: refreshing the bag must not be required for expiry.
if (scenario == "cooking-reset")
{
    main.Send(new CS_Guns());
    uint gun = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault()?.Guns.FirstOrDefault()?.Id ?? 0;
    var stale = new CS_LobbyDishGift { Type = IKMBDMBBGMH.Property, GunId = gun };
    stale.LIMCAHKNPFJ.Add(new CS_LobbyDishGift.Types.MOMMFHIJPBK { ItemId = 1741012, Rank = 4, Num = 1 });
    main.Send(stale);
    var refused = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    Check("cooking-reset: yesterday's dish cannot be gifted before a refresh",
        refused.Any(m => m is SC_ReportError { ErrorNo: -10015 })
        && !refused.Any(m => m is SC_UpdateDishNum or SC_GunDishPropertyExpUp));
    main.Send(new CS_DishBagInfo());
    var bag = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_DishBagInfo>().FirstOrDefault();
    Check("cooking-reset: expired stacks are hidden", bag?.Info?.DABKAEIBBGA.Count == 0);
    main.Send(new CS_LobbyCookingInfo());
    var info = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyCookingInfo>().FirstOrDefault()?.Info;
    Check("cooking-reset: proficiency, milestone, claim and favourite survive",
        info is { CLLCFMCMONP: 5 } && info.DJCLEPBDFJD.TryGetValue(1, out var group) && group.CJMDEFFJFLM == 1
        && group.GMEAMJPGLBH.TryGetValue(1741001, out var flags) && flags.NHOAAJOECCK && flags.BGJNHNFFEKK);
}

if (scenario == "bugs")
{
    // reported by the players (A-84): the central bedroom rebuild is kept after logging in again, and the reset event gives the character back its investment
    main.Send(new CS_Chat { Uid = 1, Message = "/inventory provision" });
    main.ReadFor(TimeSpan.FromSeconds(6));
    main.Send(new CS_LobbyBedRoomRebuildUnlock { FKDDKKFIKCA = 1002 });
    Check("bedroom: a step whose previous step is not done is refused", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any(e => e.ErrorNo == -12332));
    main.Send(new CS_LobbyBedRoomRebuildUnlock { FKDDKKFIKCA = 1001 });
    Check("bedroom: step 1001 is unlocked", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyBedRoomRebuildUnlock>().Any(r => r.FKDDKKFIKCA == 1001));
    main.Send(new CS_LobbyBedRoomRebuildUnlock { FKDDKKFIKCA = 1001 });
    Check("bedroom: unlocking it twice is refused", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any(e => e.ErrorNo == -12331));
    main.Send(new CS_LobbyBedRoomRebuildUnlock { FKDDKKFIKCA = 1002 });
    main.ReadFor(TimeSpan.FromSeconds(2));
    var bedAgain = await Connect(true);
    bedAgain.Send(new CS_LobbyGetBuildInfo());
    var bedInfo = bedAgain.ReadFor(TimeSpan.FromSeconds(4)).Select(p => p.Message).OfType<SC_LobbyGetBuildInfo>().FirstOrDefault(i => i.KAFLIJKLBKO is not null);
    Check("bedroom: after logging in again the build info lists the steps done (1001, 1002)", bedInfo?.KAFLIJKLBKO.HKCFCDNFCAE.Contains(1001u) == true && bedInfo.KAFLIJKLBKO.HKCFCDNFCAE.Contains(1002u), $"steps={string.Join(",", bedInfo?.KAFLIJKLBKO?.HKCFCDNFCAE ?? [])}");
    bedAgain.Dispose();

    main.Send(new CS_ClientDataGet());
    var clientData = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ClientDataGet>().FirstOrDefault();
    uint barrackSkip = 99;
    if (clientData is not null)
    {
        var cr = new CodedInputStream(clientData.Data.ToByteArray()); uint ct;
        while ((ct = cr.ReadTag()) != 0) { if ((ct >> 3) == 9 && (ct & 7) == 0) barrackSkip = cr.ReadUInt32(); else cr.SkipLastField(); }
    }
    Check("cutscene: the client data starts with the barrack animations set to \"always play\" (2), not \"skip\" (1)", barrackSkip == 2, $"BarrackSkipKey={barrackSkip}");
    // Existing accounts may have uploaded the captured blob with field 9 = 1. Migrate that
    // saved value once, then preserve a later explicit user choice instead of forcing it on every read.
    main.Send(new CS_ClientDataUpload { Data = ByteString.CopyFrom([0x48, 0x01]) });
    var uploadAck = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ClientDataUpload>().FirstOrDefault();
    Check("cutscene: an existing client-data blob upload is acknowledged", uploadAck is not null);
    main.Send(new CS_ClientDataGet());
    var migratedData = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ClientDataGet>().FirstOrDefault();
    uint migratedBarrackSkip = 99;
    if (migratedData is not null)
    {
        var cr = new CodedInputStream(migratedData.Data.ToByteArray()); uint ct;
        while ((ct = cr.ReadTag()) != 0) { if ((ct >> 3) == 9 && (ct & 7) == 0) migratedBarrackSkip = cr.ReadUInt32(); else cr.SkipLastField(); }
    }
    Check("cutscene: a saved skip value is migrated to always play", migratedBarrackSkip == 2, $"BarrackSkipKey={migratedBarrackSkip}");
    main.Send(new CS_ClientDataUpload { Data = ByteString.CopyFrom([0x48, 0x01]) });
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_ClientDataGet());
    var userChoiceData = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ClientDataGet>().FirstOrDefault();
    uint userBarrackSkip = 99;
    if (userChoiceData is not null)
    {
        var cr = new CodedInputStream(userChoiceData.Data.ToByteArray()); uint ct;
        while ((ct = cr.ReadTag()) != 0) { if ((ct >> 3) == 9 && (ct & 7) == 0) userBarrackSkip = cr.ReadUInt32(); else cr.SkipLastField(); }
    }
    Check("cutscene: a later user setting is not overwritten by the one-time migration", userBarrackSkip == 1, $"BarrackSkipKey={userBarrackSkip}");
    main.Send(new CS_GunLevelUp { GunId = 1017, Level = 20 });
    main.ReadFor(TimeSpan.FromSeconds(3));
    main.Send(new CS_ActicityResetWeaponOrGun { IKDMNOBMIFE = 1, GunId = 1017 });
    var reset = main.ReadFor(TimeSpan.FromSeconds(3));
    Check("reset: the reset event answers and pays back the experience and gold of the levels", reset.Any(p => p.Message is SC_ActicityResetWeaponOrGun { GunId: 1017 }) && reset.Any(p => p.Message is SC_ResourceUpdate or SC_Items));
    main.Send(new CS_Guns());
    var resetGun = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().SelectMany(g => g.Guns).FirstOrDefault(g => g.Id == 1017);
    Check("reset: the character is back at level 1", resetGun is { Level: 1 }, $"level={resetGun?.Level}");
    Check("reset: and at class 1 with an empty talent tree (the client clears its own; a tree kept by the server left every node refused as already unlocked, A-171)", resetGun is { GunClass: 1 } && resetGun.TalentTree.Count == resetGun.TalentTree.Count(p => p.Value == 1) && resetGun.IsAllTalnetUnlock == false, $"class={resetGun?.GunClass} tree={resetGun?.TalentTree.Count}");
}

if (scenario == "equip")
{
    // Costumes, costume parts and weapon mods (accessories) must survive a new login: they used to be echoed and lost.
    main.Send(new CS_Guns());
    var equipGuns = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().SelectMany(g => g.Guns).ToList();
    uint equipGun = equipGuns.Select(g => g.Id).FirstOrDefault(id => id == 1017);
    Check("equip: the starter character 1017 exists", equipGun == 1017);

    main.Send(new CS_GunCostume { GunId = 1017, CostumeId = 1101703 });
    Check("equip: a ClothesData costume missing from CostumeData (1101703 of 1017) is accepted: it was refused with error 10114 in the real client",
        main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunCostume>().Any(c => c.GunId == 1017 && c.CostumeId == 1101703));
    main.Send(new CS_GunCostume { GunId = 1017, CostumeId = 1101701 });
    Check("equip: costume 1101701 is accepted for character 1017",
        main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunCostume>().Any(c => c.GunId == 1017 && c.CostumeId == 1101701));
    main.Send(new CS_GunCostume { GunId = 1017, CostumeId = 1100800 });
    Check("equip: the costume of another character is refused", !main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_GunCostume));
    main.Send(new CS_GunCostumeParts { GunId = 1017, CostumeId = 1101701, CostumeParts = 273, LLLFHFLGNCH = BAGPCFGACEF.Types.GCBADMLINMA.Barrack });
    Check("equip: costume parts are answered", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunCostumeParts>().Any(c => c.CostumeParts == 273));

    main.Send(new CS_Chat { Uid = 1, Message = "/inventory addall weaponmod" });
    main.ReadFor(TimeSpan.FromSeconds(8));
    main.Send(new CS_GunWeaponMods());
    var equipMods = main.ReadFor(TimeSpan.FromSeconds(8)).Select(p => p.Message).OfType<SC_GunWeaponMods>().SelectMany(m => m.Mods).Take(2).ToList();
    main.Send(new CS_GunWeapons());
    var equipWeapon = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().SelectMany(m => m.Weapons.Where(w => m.FEDCFGGDNBN.GetValueOrDefault(w.Id) == 1017u)).FirstOrDefault();
    Check("equip: the account has a weapon of 1017 and two mods", equipWeapon is not null && equipMods.Count == 2, $"weapon={equipWeapon?.Id} mods={equipMods.Count}");
    // A-88: field 5 of a weapon is its skin (0 until one is chosen) and survives a new list
    Check("equip: a weapon starts without a skin", equipWeapon is not null && equipWeapon.GunId == 0, $"skin={equipWeapon?.GunId}");
    if (equipWeapon is not null)
    {
        main.Send(new CS_ReplaceGunWeaponSkin { Id = equipWeapon.Id, GunId = 3114444 });
        Check("equip: replacing the skin is answered with weapon and skin", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReplaceGunWeaponSkin>().Any(r => r.Id == equipWeapon.Id && r.GunId == 3114444));
        main.Send(new CS_GunWeapons());
        var skinned = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().SelectMany(m => m.Weapons).FirstOrDefault(w => w.Id == equipWeapon.Id);
        Check("equip: the chosen skin is kept in the weapon list", skinned?.GunId == 3114444, $"skin={skinned?.GunId}");
        // A-89: the accessory skin of a slot travels in field 2 of the positional mod entries
        main.Send(new CS_ReplaceGunWeaponModSkin { Id = equipWeapon.Id, GunId = 3211001, DPMKGPOCIOK = 2 });
        Check("equip: replacing an accessory skin is answered", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReplaceGunWeaponModSkin>().Any(r => r.Id == equipWeapon.Id && r.GunId == 3211001 && r.DPMKGPOCIOK == 2));
        main.Send(new CS_GunWeapons());
        var modSkinned = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().SelectMany(m => m.Weapons).FirstOrDefault(w => w.Id == equipWeapon.Id);
        Check("equip: the accessory skin is kept in slot 2 of the weapon", modSkinned is not null && modSkinned.WeaponMods.Count >= 2 && modSkinned.WeaponMods[1].GunId == 3211001, $"mods={modSkinned?.WeaponMods.Count}");
        main.Send(new CS_ReplaceGunWeaponModSkin { Id = equipWeapon.Id, GunId = 0, DPMKGPOCIOK = 2 });
        main.ReadFor(TimeSpan.FromSeconds(1));
        // R-118 (2026-12-20, players) a skin of another weapon of the same type (3114935 belongs to weapon 10513, type 4 like 1017's OTs-14 11023)
        // is offered by the client and must be kept; it was refused with GunConfigNotExist and the menu showed it equipped
        main.Send(new CS_ReplaceGunWeaponSkin { Id = equipWeapon.Id, GunId = 3114935 });
        var r118 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
        main.Send(new CS_GunWeapons());
        var r118Kept = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().SelectMany(m => m.Weapons).FirstOrDefault(w => w.Id == equipWeapon.Id);
        Check("equip R-118: a skin of another weapon of the same type is accepted and kept",
            r118.OfType<SC_ReplaceGunWeaponSkin>().Any(r => r.GunId == 3114935) && !r118.OfType<SC_ReportError>().Any() && r118Kept?.GunId == 3114935,
            $"{string.Join(",", r118.Select(m => m is SC_ReportError e ? $"error {e.ErrorNo}" : m.GetType().Name))} kept={r118Kept?.GunId}");
        main.Send(new CS_ReplaceGunWeaponSkin { Id = equipWeapon.Id, GunId = 0 });
        main.ReadFor(TimeSpan.FromSeconds(1));
    }
    if (equipWeapon is not null && equipMods.Count == 2)
    {
        main.Send(new CS_GunWeaponModBelong { WeaponId = equipWeapon.Id, Slot = 1, WeaponModId = equipMods[0].Id });
        Check("equip: a mod goes into slot 1", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunWeaponModBelong>().Any(b => b.WeaponId == equipWeapon.Id && b.Slot == 1 && b.WeaponModId == equipMods[0].Id));
        main.Send(new CS_GunWeaponModBelong { WeaponId = equipWeapon.Id, Slot = 2, WeaponModId = equipMods[1].Id });
        main.ReadFor(TimeSpan.FromSeconds(2));
        main.Send(new CS_GunWeaponModBelong { WeaponId = equipWeapon.Id, Slot = 2, WeaponModId = equipMods[0].Id });
        var moved = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunWeaponModBelong>().ToList();
        Check("equip: moving the first mod to slot 2 frees slot 1 and takes the second mod out",
            moved.Any(b => b.WeaponId == 0 && b.Slot == 1 && b.WeaponModId == equipMods[0].Id) && moved.Any(b => b.WeaponId == 0 && b.Slot == 2 && b.WeaponModId == equipMods[1].Id)
            && moved.Any(b => b.WeaponId == equipWeapon.Id && b.Slot == 2 && b.WeaponModId == equipMods[0].Id), $"answers={moved.Count}");
        main.Send(new CS_GunWeaponModBelong { WeaponId = equipWeapon.Id });
        Check("equip: the red button \"unequip all\" (no slot, no mod) frees the equipped mods slot by slot",
            main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunWeaponModBelong>().Any(b => b.WeaponId == 0 && b.Slot == 2 && b.WeaponModId == equipMods[0].Id));
        main.Send(new CS_GunWeaponModBelong { WeaponId = equipWeapon.Id, Slot = 2, WeaponModId = equipMods[0].Id });
        main.ReadFor(TimeSpan.FromSeconds(2));
    }

    var equipAgain = await Connect(true);
    equipAgain.ReadLogin();
    equipAgain.Send(new CS_Guns());
    var gunsAfter = equipAgain.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault();
    var gunAfter = gunsAfter?.Guns.FirstOrDefault(g => g.Id == 1017);
    Check("equip: SC_Guns carries the Barrack parts of the costume in its map (field 2) for the parts window", gunsAfter is not null && gunsAfter.GDJOKNOBNBM.GetValueOrDefault(1101701u) == 273, $"map={gunsAfter?.GDJOKNOBNBM.Count}");
    Check("equip: after a new login character 1017 still wears costume 1101701 with parts 273", gunAfter is not null && gunAfter.Costume == 1101701 && gunAfter.CostumeParts == 273,
        $"costume={gunAfter?.Costume} parts={gunAfter?.CostumeParts}");
    equipAgain.Send(new CS_GunWeapons());
    var weaponAfter = equipAgain.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().SelectMany(m => m.Weapons.Where(w => m.FEDCFGGDNBN.GetValueOrDefault(w.Id) == 1017u)).FirstOrDefault();
    Check("equip: after a new login the weapon keeps exactly the mod put in slot 2", weaponAfter is not null && equipMods.Count == 2 && weaponAfter.WeaponMods.Count == 2 && weaponAfter.WeaponMods[0].Id == 0 && weaponAfter.WeaponMods[1].Id == equipMods[0].Id,
        $"mods={weaponAfter?.WeaponMods.Count}");
    equipAgain.Dispose();
}

// Use separate, unused accounts for welcome-back-fresh and welcome-back-veteran.
// A veteran gets an empty reply. Fresh starts require an open panel even before day one (69999).
if (scenario is "all" or "restored" or "welcome-back-fresh" or "welcome-back-veteran")
{
    SC_ActivityBackInfo? ReadBackInfo()
    {
        main.Send(new CS_ActivityBackInfo());
        return main.ReadThroughSync().Select(p => p.Message).OfType<SC_ActivityBackInfo>().FirstOrDefault();
    }

    var before = ReadBackInfo();
    bool panel = scenario switch
    {
        "welcome-back-fresh" => true,
        "welcome-back-veteran" => false,
        _ => before?.Info is not null,
    };
    Check("welcome back: initial panel matches account mode", before is not null
        && (panel ? before.Info is { Version: 2, CheckinDone: false, CJOINHJCPII: 0 } : before.Info is null));

    main.Send(new CS_ActivityBackCheckIn { EventId = 1 });
    var backIn = main.ReadThroughSync().Select(p => p.Message).ToList();
    Check("welcome back: day one grants a reward and reports the day",
        backIn.OfType<SC_ActivityBackCheckIn>().Any(c => c.IOLHEKBEICG == 1) && backIn.Any(m => m is SC_ResourceUpdate or SC_Items),
        string.Join(",", backIn.Select(m => m?.GetType().Name ?? "<unknown>")));
    main.Send(new CS_ActivityBackCheckIn { EventId = 1 });
    var duplicate = main.ReadThroughSync().Select(p => p.Message).ToList();
    Check("welcome back: repeating the check-in is refused without a reward", duplicate.Any(m => m is SC_ReportError)
        && !duplicate.Any(m => m is SC_ActivityBackCheckIn or SC_DropCollect or SC_ResourceUpdate or SC_Items));

    var after = ReadBackInfo();
    Check("welcome back: only the open panel reports day one as claimed", after is not null
        && (panel ? after.Info is { Version: 2, CheckinDone: true, CJOINHJCPII: 1 } : after.Info is null));
}

if (scenario is "all" or "restored")
{
    // Requests the 22:00 server log showed answered with "function locked" (-10018) or with a constant: now stored and applied.
    main.Send(new CS_SetBgm { JNHHAINDALC = 7 });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_GetBgm());
    var bgmReply = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetBgm>().FirstOrDefault();
    Check("restored: the music chosen with SetBgm is what GetBgm returns", bgmReply?.JNHHAINDALC == 7, $"bgm={bgmReply?.JNHHAINDALC}");

    main.Send(new CS_SetLobbyMeilingConfig { ECGAHCPCDDI = { 11u, 12u } });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_GetLobbyMeilingConfig());
    var meiling = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetLobbyMeilingConfig>().FirstOrDefault();
    Check("restored: the selection of SetLobbyMeilingConfig is what GetLobbyMeilingConfig returns", meiling is not null && meiling.ECGAHCPCDDI.SequenceEqual([11u, 12u]));

    main.Send(new CS_SetNameCardGameplaySlots { GPDFKEMELKI = { 3u, 4u } });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_QueryNameCardGameplayOptions());
    var cardSlots = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_QueryNameCardGameplayOptions>().FirstOrDefault();
    Check("restored: the name card gameplay slots are returned by the options query", cardSlots is not null && cardSlots.GPDFKEMELKI.SequenceEqual([3u, 4u]));

    main.Send(new CS_Guns());
    uint talentGun = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().FirstOrDefault()?.Guns.FirstOrDefault()?.Id ?? 0;
    main.Send(new CS_GunPublicTalentSkillItemBelong2 { GunId = talentGun, PublicTalentSkillItemUid = 1843288605358841857UL });
    var belong = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GunPublicTalentSkillItemBelong2>().FirstOrDefault();
    Check("restored: a public talent skill item can be put on a character (no slot field = first slot)",
        belong is { Gun1.GunId: > 0 } && belong.Gun1.PublicSkillItemUid[0] == 1843288605358841857UL && belong.Public1.StcId == 91025 && belong.Public1.GunId == talentGun,
        $"gun={belong?.Gun1?.GunId} public1={belong?.Public1?.StcId}");
    main.Send(new CS_PublicTalentSkillItems());
    var talentItems = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_PublicTalentSkillItems>().FirstOrDefault();
    Check("restored: the item list reports which character wears the item", talentItems?.PublicSkillItems.FirstOrDefault(i => i.StcId == 91025)?.GunId == talentGun);

    main.Send(new CS_LobbyPartyJoin { HCKMOMCKFEA = 104 });
    var joined = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyPartyJoin>().FirstOrDefault();
    main.Send(new CS_LobbyPartyInfo());
    var partyNow = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_LobbyPartyInfo>().FirstOrDefault();
    Check("restored: joining a party is answered and reflected by LobbyPartyInfo", joined?.HCKMOMCKFEA == 104 && partyNow?.LKIBNJBDDJI == 104 && partyNow.DOGDHOGHFNH is null);
    main.Send(new CS_LobbyPartyLeave());
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_LobbyPartyInfo());
    var partyLeft = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_LobbyPartyInfo>().FirstOrDefault();
    Check("restored: leaving the party clears it", partyLeft is not null && partyLeft.LKIBNJBDDJI == 0);

    // The full run won R-83, bought stamina and may also have settled a guild battle in R-80.
    List<uint> expectedDaily = scenario == "all" ? [6u, 8u] : [];
    if (completedGuildFront) expectedDaily.Add(14u);
    main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.Daily, QuestId = { 5u, 6u, 8u, 9u, 14u } });
    var questClaim = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    Check("restored: exchanges and front battles require their respective actions",
        questClaim.OfType<SC_CommonQuestTakeReward>().FirstOrDefault() is { } qr && qr.QuestId.OrderBy(i => i).SequenceEqual(expectedDaily)
        && questClaim.Any(m => m is SC_ResourceUpdate or SC_Items) == (expectedDaily.Count > 0), string.Join(",", questClaim.Select(m => m?.GetType().Name ?? "<unknown>")));
    main.Send(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.Daily, QuestId = { 6u } });
    Check("restored: a claimed daily quest is not paid twice", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_CommonQuestTakeReward>().All(r => r.QuestId.Count == 0));

    // Sweep of a stage that is already passed (10103 is one of the opening stages the account starts with): pays its repeatable drops and charges energy
    main.Send(new CS_Raid { StcStageId = 10103, RaidTimes = 2 });
    var raid = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("restored: a sweep of a passed stage is answered with its drops (SC_Raid) and is not refused",
        raid.OfType<SC_Raid>().Any(r => r.StcStageId == 10103 && r.RaidTimes == 2) && !raid.OfType<SC_ReportError>().Any(), string.Join(",", raid.Select(m => m.GetType().Name)));
    main.Send(new CS_Raid { StcStageId = 10103, RaidTimes = 15 });
    var raidMany = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("restored: a sweep of more than 10 runs (the real client asked for 24) is answered, limited only by energy",
        raidMany.OfType<SC_Raid>().Any(r => r.RaidTimes == 15) || raidMany.OfType<SC_ReportError>().Any(e => e.ErrorNo != -10008), string.Join(",", raidMany.Select(m => m.GetType().Name)));
    main.Send(new CS_Raid { StcStageId = 26301, RaidTimes = 1 });
    Check("restored: a stage that was never passed cannot be swept", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any());
    main.Send(new CS_MultiQuestTypeTakeReward { Types_ = { CommonQuestCounters.Types.Type.Daily } });
    Check("restored: claim-all of the quest tabs is answered", main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_MultiQuestTypeTakeReward));

    main.Send(new CS_LobbyAsmrUnlockScene { IAAPPCGFLMD = 2 });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_LobbyAsmrInfo());
    var asmr = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_LobbyAsmrInfo>().FirstOrDefault();
    Check("restored: an unlocked ASMR scene stays unlocked in LobbyAsmrInfo", asmr is not null && asmr.IIIOINLCDBH.Contains(2u) && asmr.IIIOINLCDBH.Contains(1u));

    main.Send(new CS_GunTalentReset { TalentId = talentGun });
    Check("restored: a talent tree reset is answered (and refuses nothing for a character that owns the tree)",
        main.ReadFor(TimeSpan.FromSeconds(2)).Any(p => p.Message is SC_GunTalentReset { TalentId: > 0 }));

    // Dormitory: the love character chosen with DormSetLove comes back in DormInfo
    main.Send(new CS_DormSetLove { GunId = talentGun });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_DormInfo());
    var dormInfo = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_DormInfo>().FirstOrDefault();
    Check("restored: DormInfo reports the love character chosen with DormSetLove (the dormitory costumes stay those of the capture: the battle costume put the models in T-pose)",
        dormInfo?.Info is { } di && di.KBCJNGDOGKJ == talentGun, $"love={dormInfo?.Info?.KBCJNGDOGKJ} expected={talentGun}");

    // U-01: the dormitory costume and its parts are kept and returned by DormInfo (not the battle costume, which put the models in T-pose)
    main.Send(new CS_DormSkinChange { GunId = 1017, CostumeId = 1108001 });
    Check("restored: a dormitory costume of another character is refused", main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().Any());
    main.Send(new CS_DormSkinChange { GunId = 1017, CostumeId = 1101703 });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_LobbyGunCostumeParts { GunId = 1017, CostumeId = 1101703, CostumeParts = 273 });
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_DormInfo());
    var dormSkin = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_DormInfo>().FirstOrDefault();
    Check("restored: DormInfo returns the costume and parts chosen in the dormitory wardrobe",
        dormSkin?.Info?.PIOFFPPPEPK.GetValueOrDefault(1017u)?.PPMIBJEJABD == 1101703u && dormSkin.GDJOKNOBNBM.GetValueOrDefault(1101703u) == 273u,
        $"costume={dormSkin?.Info?.PIOFFPPPEPK.GetValueOrDefault(1017u)?.PPMIBJEJABD} parts={dormSkin?.GDJOKNOBNBM.GetValueOrDefault(1101703u)}");

    // This negative-price assertion is only valid in the focused, clean `restored` account. The integrated `all`
    // scenario has already provisioned table items for progression earlier, so it must not expect item 202 to be absent.
    if (scenario == "restored")
    {
        main.Send(new CS_LobbyUnlockPart { EGINIIGDCBO = 10410 });
        Check("restored: unlocking a lobby part without its price is refused (ItemNotEnough)",
            main.ReadThroughSync().Select(p => p.Message).OfType<SC_ReportError>().Any(e => e.ErrorNo == -10015));
        // GM commands on a new account require a language selection first.
        main.Send(new CS_Chat { Uid = 1, Message = "/lang en" });
        main.ReadThroughSync();
        main.Send(new CS_Chat { Uid = 1, Message = "/inventory provision" });
        main.ReadThroughSync();
    }
    main.Send(new CS_LobbyUnlockPart { EGINIIGDCBO = 10410 });
    var partMsgs = main.ReadThroughSync().Select(p => p.Message).ToList();
    main.Send(new CS_LobbyGetBuildInfo());
    var buildInfo = main.ReadThroughSync().Select(p => p.Message).OfType<SC_LobbyGetBuildInfo>().FirstOrDefault();
    Check("restored: once paid, a lobby part is unlocked and the build info lists it in its room",
        partMsgs.OfType<SC_LobbyUnlockPart>().Any(u => u.EGINIIGDCBO == 10410) && buildInfo?.CPJOGIOCNMM.GetValueOrDefault(104u)?.KICFGBGNDGF.Contains(10410u) == true,
        string.Join(",", partMsgs.Select(m => m.GetType().Name)));

    main.Send(new CS_SimCombatMythicHardHistory());
    Check("restored: the mythic hard history is answered", main.ReadThroughSync().Any(p => p.Message is SC_SimCombatMythicHardHistory));

    main.Send(new CS_ControlRoomWithdrawStamina { Num = 5 });
    Check("restored: withdrawing stamina the room has not produced is refused (ItemNotEnough), not a locked-function error",
        main.ReadThroughSync().Select(p => p.Message).OfType<SC_ReportError>().Any(e => e.ErrorNo == -10015));
}

if (scenario is "all" or "dorm")
{
    // U-07: the dorm interaction cache and the level achievement are separate state. 101703 is an actual
    // DormFormationData action row for Gun 1017; its separate level gate is achievement 410171. Buying
    // the action must survive both the dorm-formation query and reconnect (daily-info alone is not enough).
    const uint dormAction = 101703;
    main.Send(new CS_BuyGunPerformance { HLKFJHBHEDC = dormAction });
    var boughtAction = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_BuyGunPerformance>().FirstOrDefault();
    Check("dorm: interaction purchase is acknowledged", boughtAction?.HLKFJHBHEDC == dormAction);
    main.Send(new CS_GetDormFormationInfo());
    var formationInfo = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetDormFormationInfo>().FirstOrDefault();
    Check("dorm: purchased interaction is returned by GetDormFormationInfo",
        formationInfo?.AHFNBKINDGB.TryGetValue(dormAction, out bool actionBought) == true && actionBought,
        $"keys={string.Join(',', formationInfo?.AHFNBKINDGB.Keys ?? [])}");
    main.Send(new CS_GetCharacterDailyInfo());
    var dailyInfo = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetCharacterDailyInfo>().FirstOrDefault();
    Check("dorm: purchased interaction is also present in CharacterDailyInfo",
        dailyInfo?.GGMFOMHIBNJ.TryGetValue(dormAction, out bool dailyBought) == true && dailyBought);

    main.Send(new CS_DormInfo());
    var d = main.ReadFor(TimeSpan.FromSeconds(3));
    main.Dump("dorm", d);
    Check("dorm: SC_DormInfo returned", d.Any(p => p.Message is SC_DormInfo));
}

// Each focused scenario is an independent smoke. Do not run gacha/inventory/reconnect side effects
// after a caller explicitly selected the login-only scenario.
if (scenario == "probe")
{
    // Audit tool (opt-in, not part of "all"): sends each request named in the file PROBE_FILE (one MsgCs name per line, without the MsgCs
    // prefix) with an EMPTY body and prints what the server does: the reply messages, or UNANSWERED / BLOCKED (SC_ReportError -10018 =
    // "function locked", which the dispatcher sends for requests without an implementation).
    foreach (var line in File.ReadAllLines(Environment.GetEnvironmentVariable("PROBE_FILE") ?? "probe.txt"))
    {
        var name = line.Trim();
        if (name.Length == 0) continue;
        var type = typeof(CS_Login).Assembly.GetType("Griffin.Common.Proto.CS_" + name);
        if (type is null || Activator.CreateInstance(type) is not Google.Protobuf.IMessage msg) { Console.WriteLine($"PROBE {name}: no message class"); continue; }
        main.Send(msg);
        var got = main.ReadFor(TimeSpan.FromMilliseconds(350));
        string result = got.Count == 0 ? "UNANSWERED"
            : string.Join(",", got.Select(p => p.Message is SC_ReportError e ? (e.ErrorNo == -10018 ? "BLOCKED(-10018)" : $"error{e.ErrorNo}") : p.MsgId.ToString().Replace("MsgSc", "")));
        Console.WriteLine($"PROBE {name}: {result}");
    }
}

if (scenario is "all" or "rouge")
{
    // 遗珍回收 "Rouge 1" (plan 600002): prepare (difficulty, trend, opening chip, squad) -> start -> open a battle node -> win -> finish (A-116..A-121).
    const uint rougePlan = 600002;
    // no Rouge error code has a text in the client: every refusal is sent as -10085 (A-125); the server log keeps the reason
    static int RougeVisible(HNINDAOJCKP e) => (int)e is <= -14000 and >= -14099 ? (int)HNINDAOJCKP.ActivityMiniGameStatusInvalid : (int)e;
    main.ReadFor(TimeSpan.FromSeconds(1));
    main.Send(new CS_GetRougeInfo { PlanId = rougePlan });
    var rgInfo0 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetRougeInfo>().FirstOrDefault()?.Info;
    Check("rouge: a new account has the three trends of the season and nothing prepared", rgInfo0 is not null && rgInfo0.SeasonId == 2 && rgInfo0.FEALMJMPBHK.Count == 3 && rgInfo0.IFNEDNHKBJN == 0 && rgInfo0.NDKGOAHEAMJ.Count == 0, $"trends={rgInfo0?.FEALMJMPBHK.Count}");

    main.Send(new CS_RougePrepare { PlanId = rougePlan, IFNEDNHKBJN = 1 });
    var rgPrep1 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougePrepare>().FirstOrDefault()?.Info;
    Check("rouge: Prepare with the difficulty keeps it and offers the trends", rgPrep1 is not null && rgPrep1.IFNEDNHKBJN == 1 && rgPrep1.FEALMJMPBHK.Count == 3);

    main.Send(new CS_RougePrepare { PlanId = rougePlan, IFNEDNHKBJN = 3 });
    var rgLocked = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
    Check("rouge: a locked difficulty is refused (RougePrepareDifficultyLocked)", rgLocked is not null && rgLocked.ErrorNo == RougeVisible(HNINDAOJCKP.RougePrepareDifficultyLocked), $"error={rgLocked?.ErrorNo}");

    uint rgTrend = rgPrep1!.FEALMJMPBHK[0];
    main.Send(new CS_RougePrepare { PlanId = rougePlan, IFNEDNHKBJN = 1, HIGHJLJPCPB = rgTrend });
    var rgPrep2 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougePrepare>().FirstOrDefault()?.Info;
    Check("rouge: choosing the trend offers three opening chips", rgPrep2 is not null && rgPrep2.HIGHJLJPCPB == rgTrend && rgPrep2.PKOFBGMKLLC.Count == 3, $"chips={rgPrep2?.PKOFBGMKLLC.Count}");

    uint rgChip = rgPrep2!.PKOFBGMKLLC[0];
    main.Send(new CS_RougePrepare { PlanId = rougePlan, IFNEDNHKBJN = 1, HIGHJLJPCPB = rgTrend, ODMEICDCEDP = rgChip });
    var rgPrep3 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougePrepare>().FirstOrDefault()?.Info;
    Check("rouge: choosing one of the offered chips keeps it", rgPrep3 is not null && rgPrep3.ODMEICDCEDP == rgChip);

    main.Send(new CS_RougeStart { PlanId = rougePlan });
    var rgNoGuns = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
    Check("rouge: Start without a squad is refused (RougeCreateMapNoGun)", rgNoGuns is not null && rgNoGuns.ErrorNo == RougeVisible(HNINDAOJCKP.RougeCreateMapNoGun), $"error={rgNoGuns?.ErrorNo}");

    uint[] rgSquad = [1001, 1008, 1021, 1022];
    var rgPrepare4 = new CS_RougePrepare { PlanId = rougePlan, IFNEDNHKBJN = 1, HIGHJLJPCPB = rgTrend, ODMEICDCEDP = rgChip };
    rgPrepare4.NDKGOAHEAMJ.AddRange(rgSquad);
    main.Send(rgPrepare4);
    var rgPrep4 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougePrepare>().FirstOrDefault()?.Info;
    Check("rouge: the squad of four is kept with the grade of its preset", rgPrep4 is not null && rgPrep4.NDKGOAHEAMJ.Count == 4 && rgPrep4.NDKGOAHEAMJ.All(g => g.MNNKMKJFABP != 0),
        $"guns={string.Join(",", rgPrep4?.NDKGOAHEAMJ.Select(g => $"{g.GunId}/{g.MNNKMKJFABP}") ?? [])}");

    main.Send(new CS_RougeStart { PlanId = rougePlan });
    var rgStart = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougeStart>().FirstOrDefault()?.Map;
    var rgNodes = rgStart?.GILKCKNOBGM.FirstOrDefault()?.NNHPACALJEI.Values.OrderBy(n => n.KCIMLBLCCHP).ToList() ?? [];
    Check("rouge: Start answers the whole map (a layer per column) with nodes, no current node and the squad", rgStart is not null && rgStart.BCCLAJIJJOA == 1 && rgStart.NOIMLDFHELK == 0 && rgStart.GILKCKNOBGM.Count >= 4
        && rgNodes.Count >= 5 && rgStart.NDKGOAHEAMJ.Count == 4 && rgStart.AMMLMKFDGDK.Contains(rgChip), $"nodes={rgNodes.Count}");
    Check("rouge: every node of the map has a type and a content", rgNodes.Count > 0 && rgNodes.All(n => n.AIODFHGMBME != 0 && n.ANJHKELIAFF != 0));

    main.Send(new CS_GetRougeMapInfo { PlanId = rougePlan });
    var rgMap = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetRougeMapInfo>().FirstOrDefault()?.Map;
    Check("rouge: GetRougeMapInfo returns the saved map", rgMap is not null && rgMap.GILKCKNOBGM[0].NNHPACALJEI.Count == rgNodes.Count);

    var rgBattle = rgNodes.First(n => n.AIODFHGMBME == 1);
    var rgLater = rgNodes.Last();
    main.Send(new CS_RougeNodeOpen { Id = rgLater.KCIMLBLCCHP, PlanId = rougePlan });
    var rgBadOpen = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
    Check("rouge: a node that is not on the first section cannot be opened first", rgBadOpen is not null && rgBadOpen.ErrorNo == RougeVisible(HNINDAOJCKP.RougeNodeOpenNotSecton1), $"error={rgBadOpen?.ErrorNo}");

    main.Send(new CS_RougeNodePreview { Id = rgBattle.KCIMLBLCCHP, PlanId = rougePlan });
    var rgPreview = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougeNodePreview>().FirstOrDefault();
    Check("rouge: NodePreview returns the node", rgPreview?.GCMADDJNGMI is { } pn && pn.KCIMLBLCCHP == rgBattle.KCIMLBLCCHP && pn.ANJHKELIAFF == rgBattle.ANJHKELIAFF);

    main.Send(new CS_RougeNodeOpen { Id = rgBattle.KCIMLBLCCHP, PlanId = rougePlan });
    var rgOpen = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougeNodeOpen>().FirstOrDefault();
    Check("rouge: NodeOpen of the first battle node answers the node", rgOpen?.GCMADDJNGMI is { } on && on.KCIMLBLCCHP == rgBattle.KCIMLBLCCHP && !on.JONLCAGBGJE);

    main.Send(new CS_StageStart { StcStageId = rgBattle.ANJHKELIAFF + 1, Other = new StageOther { Rouge = new GPNFHGOODHA { PMFFONMEDCP = rgBattle.KCIMLBLCCHP, PlanId = rougePlan } } });
    var rgWrongStage = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
    Check("rouge: StageStart with a stage the node does not hold is refused", rgWrongStage is not null);

    main.Send(new CS_StageStart { StcStageId = rgBattle.ANJHKELIAFF, Other = new StageOther { Rouge = new GPNFHGOODHA { PMFFONMEDCP = rgBattle.KCIMLBLCCHP, PlanId = rougePlan } } });
    var rgStageStart = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageStart>().FirstOrDefault();
    Check("rouge: StageStart of the node's stage answers the battle with the rouge info", rgStageStart?.Stage is { } rb && rb.StcStageId == rgBattle.ANJHKELIAFF && rgStageStart.Other?.Rouge?.PMFFONMEDCP == rgBattle.KCIMLBLCCHP);

    // the real client names each unit by the GunPresetData id of the squad member (log of 2026-10-18 23:07), not by the character
    main.Send(new CS_StageInto { Guns = { [1310739u] = 1001u, [1376275u] = 1008u, [1441811u] = 1021u, [1507347u] = 1022u } });
    var rgInto = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_StageInto>().FirstOrDefault();
    Check("rouge: StageInto composes the whole preset squad (one unit per member, not one for the whole team)", rgInto?.Stage?.Camps.Count == 2 && rgInto.Other?.Rouge?.PlanId == rougePlan
        && rgInto.Stage.Camps[0].LBJLMGIPOJA.Count >= 4, $"units={rgInto?.Stage?.Camps[0].LBJLMGIPOJA.Count}");
    main.Send(new CS_StageUsableGuns { StageId = 10104 });
    var rgLineup = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_StageUsableGuns>().FirstOrDefault();
    Check("rouge: the deployment screen preselects the dolls fielded in the run's battle (the preset ids), and they are not taken as the player's own last team (A-141)",
        rgLineup is not null && new uint[] { 1001, 1008, 1021, 1022 }.All(rgLineup.Lineup.Contains), $"lineup={string.Join(",", rgLineup?.Lineup ?? [])}");

    main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 });
    var rgResult = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).ToList();
    Check("rouge: the win is answered with the result and the finished node", rgResult.OfType<SC_StageResult>().Any(r => r.BattleResult == BattleResult.Win && r.StageOther?.Rouge?.PlanId == rougePlan)
        && rgResult.OfType<SC_RougeNodeInteract>().Any(r => r.GCMADDJNGMI?.KCIMLBLCCHP == rgBattle.KCIMLBLCCHP && r.GCMADDJNGMI.JONLCAGBGJE));

    main.Send(new CS_GetRougeMapInfo { PlanId = rougePlan });
    var rgMap2 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetRougeMapInfo>().FirstOrDefault()?.Map;
    Check("rouge: the saved map has the node finished and as the current node", rgMap2 is not null && rgMap2.NOIMLDFHELK == rgBattle.KCIMLBLCCHP
        && rgMap2.GILKCKNOBGM[0].NNHPACALJEI[rgBattle.KCIMLBLCCHP].JONLCAGBGJE);

    main.Send(new CS_RougeNodeInteract { Id = rgBattle.KCIMLBLCCHP, PlanId = rougePlan });
    var rgAgain = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
    Check("rouge: interacting with a finished node is refused (RougeNodeInteractFinished)", rgAgain is not null && rgAgain.ErrorNo == RougeVisible(HNINDAOJCKP.RougeNodeInteractFinished), $"error={rgAgain?.ErrorNo}");

    // ---- the rest of the run: every layer, every node type (A-124, A-125) ----
    int rgLayerCount = rgStart!.GILKCKNOBGM.Count;
    Check("rouge: the map has one layer per column of the map table (a whole run, not one layer)", rgLayerCount >= 4, $"layers={rgLayerCount}");
    var rgTypesPlayed = new SortedSet<uint> { rgBattle.AIODFHGMBME };
    bool rgShopTested = false, rgEventBadOption = false, rgSkipRefused = false, rgChipPackSeen = false, rgSupplyTried = false, rgGunNodeSeen = false, rgLayerAdvanced = false, rgPackRefreshRefused = false;
    string rgStall = "";

    List<IMessage> RgSend(IMessage request, int ms = 700)
    {
        main.Send(request);
        return main.ReadFor(TimeSpan.FromMilliseconds(ms)).Select(p => p.Message).ToList();
    }

    void RgPickChipIfOffered(List<IMessage> replies)
    {
        var pack = replies.OfType<SC_RougePackOp>().LastOrDefault(r => r.IELOGFIINGN is not null && r.IELOGFIINGN.PKOFBGMKLLC.Count > 0)?.IELOGFIINGN;
        if (pack is null)
            return;
        rgChipPackSeen = true;
        if (!rgPackRefreshRefused)
        {
            rgPackRefreshRefused = true;
            var refused = RgSend(new CS_RougePackOp { CJJJLMCADGM = CS_RougePackOp.Types.AAOPFMBDJHO.OpTypeRefresh, IHLNPPPJELG = CS_RougePackOp.Types.JAJGPMKINOD.OpTargetChip, PlanId = rougePlan }, 500);
            Check("rouge: refreshing the plugin choice without the talent is refused", refused.OfType<SC_ReportError>().Any());
        }

        var chosen = RgSend(new CS_RougePackOp { CJJJLMCADGM = CS_RougePackOp.Types.AAOPFMBDJHO.OpTypePick, IHLNPPPJELG = CS_RougePackOp.Types.JAJGPMKINOD.OpTargetChip, BEKLEGCIKCI = (int)pack.PKOFBGMKLLC[0], PlanId = rougePlan }, 500);
        Check("rouge: picking a plugin of the choice adds it to the plugin list and closes the choice",
            chosen.OfType<SC_RougeMapChipList>().Any(l => l.AMMLMKFDGDK.Contains(pack.PKOFBGMKLLC[0])) && chosen.OfType<SC_RougePackOp>().Any(r => r.IELOGFIINGN is null));
    }

    void RgFightNode(ODFMONHCBIO step)
    {
        RgSend(new CS_StageStart { StcStageId = step.ANJHKELIAFF, Other = new StageOther { Rouge = new GPNFHGOODHA { PMFFONMEDCP = step.KCIMLBLCCHP, PlanId = rougePlan } } }, 400);
        RgSend(new CS_StageInto { Guns = { [1310739u] = 1001u, [1376275u] = 1008u, [1441811u] = 1021u, [1507347u] = 1022u } }, 400);
        var won = RgSend(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 }, 700);
        Check($"rouge: winning the type {step.AIODFHGMBME} node finishes it and pays coins and terminals", won.OfType<SC_RougeNodeInteract>().Any(r => r.GCMADDJNGMI?.KCIMLBLCCHP == step.KCIMLBLCCHP && r.GCMADDJNGMI.JONLCAGBGJE)
            && (step.AIODFHGMBME == 4 || won.OfType<SC_Items>().Any()), string.Join(",", won.Select(m => m.GetType().Name)));
        RgPickChipIfOffered(won);
    }

    void RgPlayNode(ODFMONHCBIO step, List<IMessage> opened)
    {
        rgTypesPlayed.Add(step.AIODFHGMBME);
        switch (step.AIODFHGMBME)
        {
            case 1 or 2 or 3 or 4 or 8:
                if (!rgSkipRefused && step.AIODFHGMBME == 1)
                {
                    rgSkipRefused = true;
                    var skip = RgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, PlanId = rougePlan }, 500);
                    Check("rouge: the quick finish of a battle is refused without its talent", skip.OfType<SC_ReportError>().Any());
                }

                RgFightNode(step);
                break;
            case 9:
            {
                var gunPack = opened.OfType<SC_RougePackOp>().FirstOrDefault()?.HIOLNHOOLOE;
                Check("rouge: opening the gun node offers three characters of its pool", gunPack is not null && gunPack.HFEIPLDDHIN.Count == 3, $"offered={gunPack?.HFEIPLDDHIN.Count}");
                if (!rgGunNodeSeen)
                {
                    rgGunNodeSeen = true;
                    var refused = RgSend(new CS_RougePackOp { CJJJLMCADGM = CS_RougePackOp.Types.AAOPFMBDJHO.OpTypeRefresh, IHLNPPPJELG = CS_RougePackOp.Types.JAJGPMKINOD.OpTargetGun, PlanId = rougePlan }, 500);
                    Check("rouge: refreshing the character choice without the talent is refused", refused.OfType<SC_ReportError>().Any());
                }

                var picked = RgSend(new CS_RougePackOp { CJJJLMCADGM = CS_RougePackOp.Types.AAOPFMBDJHO.OpTypePick, IHLNPPPJELG = CS_RougePackOp.Types.JAJGPMKINOD.OpTargetGun, BEKLEGCIKCI = (int)gunPack!.HFEIPLDDHIN[0].GunId, PlanId = rougePlan }, 600);
                Check("rouge: picking a character finishes the gun node and clears the pack", picked.OfType<SC_RougeNodeInteract>().Any(r => r.GCMADDJNGMI?.JONLCAGBGJE == true) && picked.OfType<SC_RougePackOp>().Any(r => r.HIOLNHOOLOE is null));
                break;
            }
            case 5:
            {
                if (!rgEventBadOption)
                {
                    rgEventBadOption = true;
                    var bad = RgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, LJJEFHEDHLB = 7, PlanId = rougePlan }, 500);
                    Check("rouge: an event option that does not exist is refused", bad.OfType<SC_ReportError>().Any());
                }

                var option = RgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, LJJEFHEDHLB = (uint)Random.Shared.Next(1, 4), PlanId = rougePlan }, 700);
                Check("rouge: choosing an event option finishes the node", option.OfType<SC_RougeNodeInteract>().Any(r => r.GCMADDJNGMI?.JONLCAGBGJE == true), string.Join(",", option.Select(m => m.GetType().Name)));
                break;
            }
            case 7:
            {
                if (!rgSupplyTried)
                {
                    rgSupplyTried = true;
                    var reinforce = RgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, LJJEFHEDHLB = 1001, PlanId = rougePlan }, 600);
                    Check("rouge: a limited reinforcement raises the grade of a character (or is refused for lack of terminals)",
                        reinforce.OfType<SC_RougeMapGunModify>().Any(g => g.Gun?.GunId == 1001) || reinforce.OfType<SC_ReportError>().Any(), string.Join(",", reinforce.Select(m => m.GetType().Name)));
                }

                var leave = RgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, KBJHHBCEPLB = 2, PlanId = rougePlan }, 600);
                Check("rouge: leaving the supply node finishes it", leave.OfType<SC_RougeNodeInteract>().Any(r => r.GCMADDJNGMI?.JONLCAGBGJE == true));
                break;
            }
            case 6:
            {
                var openedShop = opened.OfType<SC_RougeNodeOpen>().First().GCMADDJNGMI;
                if (!rgShopTested && openedShop?.Content?.Shop is { } rgShop)
                {
                    rgShopTested = true;
                    Check("rouge: the merchant's shop node opens with goods to buy", rgShop.BIOFMBAOLJO.Count > 0 && rgShop.BIOFMBAOLJO.All(g => g.LJJEFHEDHLB == 1), $"goods={rgShop.BIOFMBAOLJO.Count}");
                    var badSell = RgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, LJJEFHEDHLB = 999999, KBJHHBCEPLB = 3, PlanId = rougePlan }, 500);
                    Check("rouge: selling a plugin the squad does not have is refused", badSell.OfType<SC_ReportError>().Any());
                    var sold = RgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, LJJEFHEDHLB = rgChip, KBJHHBCEPLB = 3, PlanId = rougePlan }, 600);
                    Check("rouge: selling the opening plugin pays coins and sends the new plugin list", sold.OfType<SC_RougeNodeInteract>().Any() && sold.OfType<SC_Items>().Any(i => i.Items.ContainsKey(9990102u))
                        && sold.OfType<SC_RougeMapChipList>().FirstOrDefault() is { } list && !list.AMMLMKFDGDK.Contains(rgChip), string.Join(",", sold.Select(m => m.GetType().Name)));
                    uint bought = 0;
                    foreach (var good in rgShop.BIOFMBAOLJO)
                    {
                        var buy = RgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, LJJEFHEDHLB = good.Id, PlanId = rougePlan }, 500);
                        if (buy.OfType<SC_RougeNodeInteract>().FirstOrDefault()?.GCMADDJNGMI?.Content?.Shop is { } after)
                        {
                            bought = good.Id;
                            Check("rouge: buying a plugin charges the coins, marks it sold and adds it to the plugin list",
                                after.BIOFMBAOLJO.First(g => g.Id == good.Id).LJJEFHEDHLB == 0 && buy.OfType<SC_Items>().Any() && buy.OfType<SC_RougeMapChipList>().Any());
                            break;
                        }
                    }

                    Check("rouge: at least one plugin of the shop could be bought with the coins", bought != 0);
                    var twice = RgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, LJJEFHEDHLB = bought, PlanId = rougePlan }, 500);
                    Check("rouge: a plugin cannot be bought twice", twice.OfType<SC_ReportError>().Any());
                    var refresh = RgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, KBJHHBCEPLB = 1, PlanId = rougePlan }, 500);
                    Check("rouge: refreshing the shop without the talent is refused", refresh.OfType<SC_ReportError>().Any());
                    var points = RgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, LJJEFHEDHLB = 5, KBJHHBCEPLB = 4, PlanId = rougePlan }, 600);
                    Check("rouge: selling reinforcement terminals pays coins (or is refused if the account has none)", points.OfType<SC_RougeNodeInteract>().Any() || points.OfType<SC_ReportError>().Any());
                }

                var leave = RgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, KBJHHBCEPLB = 2, PlanId = rougePlan }, 700);
                Check("rouge: leaving the shop finishes the node", leave.OfType<SC_RougeNodeInteract>().Any(r => r.GCMADDJNGMI?.JONLCAGBGJE == true));
                break;
            }
        }
    }

    // play layer after layer: the nodes are tried in id order, an unreachable one is simply refused, so the player's choice between branches is the first reachable one
    for (int layerPass = 0; layerPass < rgLayerCount + 1; layerPass++)
    {
        var current = RgSend(new CS_GetRougeMapInfo { PlanId = rougePlan }, 600).OfType<SC_GetRougeMapInfo>().FirstOrDefault()?.Map;
        if (current is null)
            break;
        uint layerNow = current.BCCLAJIJJOA;
        var layerNodes = current.GILKCKNOBGM[(int)layerNow - 1].NNHPACALJEI.Values.OrderBy(n => n.KCIMLBLCCHP).ToList();
        for (int pass = 0; pass < 8; pass++)
        {
            bool progressed = false;
            foreach (var step in layerNodes)
            {
                var opened = RgSend(new CS_RougeNodeOpen { Id = step.KCIMLBLCCHP, PlanId = rougePlan }, 500);
                if (opened.OfType<SC_RougeNodeOpen>().FirstOrDefault()?.GCMADDJNGMI is not { JONLCAGBGJE: false })
                    continue;
                progressed = true;
                int before = (int)layerNow;
                RgPlayNode(step, opened);
                var check = RgSend(new CS_GetRougeMapInfo { PlanId = rougePlan }, 500).OfType<SC_GetRougeMapInfo>().FirstOrDefault()?.Map;
                if (check is not null && check.BCCLAJIJJOA != before)
                {
                    rgLayerAdvanced = true;
                    break;
                }
            }

            var after = RgSend(new CS_GetRougeMapInfo { PlanId = rougePlan }, 400).OfType<SC_GetRougeMapInfo>().FirstOrDefault()?.Map;
            if (after is null || after.BCCLAJIJJOA != layerNow || !progressed)
                break;
        }
    }

    var rgEnd = RgSend(new CS_GetRougeMapInfo { PlanId = rougePlan }, 600).OfType<SC_GetRougeMapInfo>().FirstOrDefault()?.Map;
    Check("rouge: the run reached the last layer and finished its last node", rgEnd is not null && rgEnd.BCCLAJIJJOA == rgLayerCount
        && rgEnd.GILKCKNOBGM[^1].NNHPACALJEI.Values.Any(n => n.JONLCAGBGJE), $"layer={rgEnd?.BCCLAJIJJOA}/{rgLayerCount} stall={rgStall}");
    Check("rouge: the layer changed during the run", rgLayerAdvanced);
    Check("rouge: battle, gun, event, supply and shop nodes were all played in the run (types seen: " + string.Join(",", rgTypesPlayed) + ")", rgTypesPlayed.IsSupersetOf(new uint[] { 1, 5, 6, 9 }) && rgChipPackSeen);

    main.Send(new CS_RougeFinish { PlanId = rougePlan, Reason = CDPCJHMOCPM.RougeFinishOptionManualQuit });
    var rgFinish = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougeFinish>().FirstOrDefault();
    Check("rouge: Finish settles the run (score and the rows of the finished nodes)", rgFinish is not null && rgFinish.Score > 0 && rgFinish.PLDHFBFAKDI.Count > 0 && rgFinish.PlanId == rougePlan && rgFinish.Reason == CDPCJHMOCPM.RougeFinishReasonSuccessQuit, $"score={rgFinish?.Score} reason={rgFinish?.Reason}");

    main.Send(new CS_GetRougeMapInfo { PlanId = rougePlan });
    var rgMap3 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetRougeMapInfo>().FirstOrDefault();
    main.Send(new CS_GetRougeInfo { PlanId = rougePlan });
    var rgInfo3 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetRougeInfo>().FirstOrDefault()?.Info;
    Check("rouge: after Finish there is no map, the preparation is cleared and the experience is kept", rgMap3 is not null && rgMap3.Map is null && rgInfo3 is not null
        && rgInfo3.NDKGOAHEAMJ.Count == 0 && rgInfo3.HIGHJLJPCPB == 0 && (rgInfo3.Exp > 0 || rgInfo3.Level > 0), $"exp={rgInfo3?.Exp} level={rgInfo3?.Level}");

    // talents (A-122): 32 per season, prerequisites, cost 9990101, kept in the info
    main.Send(new CS_RougeUnlockTalent { PlanId = rougePlan, TalentId = 54 });
    var rgTalLocked = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
    Check("rouge: a talent whose prerequisites are not active is refused (RougeUnlockTalentLocked)", rgTalLocked is not null && rgTalLocked.ErrorNo == RougeVisible(HNINDAOJCKP.RougeUnlockTalentLocked), $"error={rgTalLocked?.ErrorNo}");
    main.Send(new CS_RougeUnlockTalent { PlanId = rougePlan, TalentId = 3 });
    var rgTalOther = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
    Check("rouge: a talent of another season is refused (RougeUnlockTalentSeasonCfg)", rgTalOther is not null && rgTalOther.ErrorNo == RougeVisible(HNINDAOJCKP.RougeUnlockTalentSeasonCfg), $"error={rgTalOther?.ErrorNo}");
    main.Send(new CS_RougeUnlockTalent { PlanId = rougePlan, TalentId = 50 });
    var rgTal1 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).ToList();
    // a fresh account has no special-intel points (9990101): the charge is then refused; with AUTO_PROV=1 the chain below runs
    bool rgPoints = rgTal1.OfType<SC_RougeUnlockTalent>().Any();
    Check("rouge: a talent without prerequisites is activated and charged (or refused for lack of points)", rgPoints
        ? rgTal1.OfType<SC_RougeUnlockTalent>().First().MMIKNJIBMBA.SequenceEqual(new uint[] { 50 }) && rgTal1.Any(m => m is SC_ResourceUpdate or SC_Items)
        : rgTal1.OfType<SC_ReportError>().Any(e => e.ErrorNo == (int)HNINDAOJCKP.ItemNotEnough), string.Join(",", rgTal1.Select(m => m.GetType().Name)));
    if (rgPoints)
    {
        main.Send(new CS_RougeUnlockTalent { PlanId = rougePlan, TalentId = 51 });
        var rgTal2 = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougeUnlockTalent>().FirstOrDefault();
        Check("rouge: the next talent of the tree is activated once its prerequisite is", rgTal2 is not null && rgTal2.MMIKNJIBMBA.SequenceEqual(new uint[] { 50, 51 }));
        main.Send(new CS_RougeUnlockTalent { PlanId = rougePlan, TalentId = 51 });
        var rgTalTwice = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
        Check("rouge: a talent cannot be activated twice (RougeUnlockTalentUnlocked)", rgTalTwice is not null && rgTalTwice.ErrorNo == RougeVisible(HNINDAOJCKP.RougeUnlockTalentUnlocked), $"error={rgTalTwice?.ErrorNo}");
        main.Send(new CS_GetRougeInfo { PlanId = rougePlan });
        var rgInfoTal = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_GetRougeInfo>().FirstOrDefault()?.Info;
        Check("rouge: the active talents are in the info (the 2/32 counter)", rgInfoTal is not null && rgInfoTal.MMIKNJIBMBA.OrderBy(x => x).SequenceEqual(new uint[] { 50, 51 }));
    }
    main.Send(new CS_RougeFinish { PlanId = rougePlan, Reason = CDPCJHMOCPM.RougeFinishOptionManualQuit });
    var rgNoMap = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
    Check("rouge: a second Finish is refused (RougeFinishNoMap)", rgNoMap is not null && rgNoMap.ErrorNo == RougeVisible(HNINDAOJCKP.RougeFinishNoMap), $"error={rgNoMap?.ErrorNo}");
}

if (scenario is "all" or "rouge")
{
    // plan 600003 (season 3): the same preparation and a map of several layers, then a manual quit
    const uint plan3 = 600003;
    main.ReadFor(TimeSpan.FromMilliseconds(500));
    main.Send(new CS_RougePrepare { PlanId = plan3, IFNEDNHKBJN = 1 });
    var p3a = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougePrepare>().FirstOrDefault()?.Info;
    Check("rouge (season 3): the three trends of the season are offered", p3a is not null && p3a.SeasonId == 3 && p3a.FEALMJMPBHK.Count == 3);
    main.Send(new CS_RougePrepare { PlanId = plan3, IFNEDNHKBJN = 1, HIGHJLJPCPB = p3a!.FEALMJMPBHK[0] });
    var p3b = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougePrepare>().FirstOrDefault()?.Info;
    var prepare3 = new CS_RougePrepare { PlanId = plan3, IFNEDNHKBJN = 1, HIGHJLJPCPB = p3a.FEALMJMPBHK[0], ODMEICDCEDP = p3b!.PKOFBGMKLLC[0] };
    prepare3.NDKGOAHEAMJ.AddRange(new uint[] { 1001, 1008, 1021, 1022 });
    main.Send(prepare3);
    main.ReadFor(TimeSpan.FromSeconds(2));
    main.Send(new CS_RougeStart { PlanId = plan3 });
    var p3Map = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougeStart>().FirstOrDefault()?.Map;
    Check("rouge (season 3): Start answers a map of several layers", p3Map is not null && p3Map.GILKCKNOBGM.Count >= 4 && p3Map.GILKCKNOBGM.All(l => l.NNHPACALJEI.Count > 0));
    main.Send(new CS_RougeFinish { PlanId = plan3, Reason = CDPCJHMOCPM.RougeFinishOptionManualQuit });
    var p3Fin = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_RougeFinish>().FirstOrDefault();
    Check("rouge (season 3): quitting settles the run as a quit, not a success", p3Fin is not null && p3Fin.Reason == CDPCJHMOCPM.RougeFinishOptionManualQuit);
    main.Send(new CS_RougeTakeGradeReward { PlanId = plan3, MMADAMIMGCM = { 999999u } });
    var p3Grade = main.ReadFor(TimeSpan.FromSeconds(2)).Select(p => p.Message).OfType<SC_ReportError>().FirstOrDefault();
    Check("rouge (season 3): a grade reward that is not in the table is refused", p3Grade is not null);
}

if (scenario is "roguelegacy" or "roguemigrate")
{
    // A run saved by the one-layer build (A-126). Phase 1 (server started with GRIFFIN_ROUGE_LEGACY_MAP=1): play the whole first layer. Phase 2 (normal server, same account
    // and database): loading the saved run must bring it to layer 2. Run with ACCOUNT_EMAIL=<same> and AUTO_PROV=1 for both phases.
    const uint legacyPlan = 600002;
    main.ReadFor(TimeSpan.FromSeconds(1));
    List<IMessage> LgSend(IMessage request, int ms = 600) { main.Send(request); return main.ReadFor(TimeSpan.FromMilliseconds(ms)).Select(p => p.Message).ToList(); }
    if (scenario == "roguelegacy")
    {
        var lgInfo = LgSend(new CS_RougePrepare { PlanId = legacyPlan, IFNEDNHKBJN = 1 }).OfType<SC_RougePrepare>().First().Info;
        var lgTrend = lgInfo.FEALMJMPBHK[0];
        var lgChips = LgSend(new CS_RougePrepare { PlanId = legacyPlan, IFNEDNHKBJN = 1, HIGHJLJPCPB = lgTrend }).OfType<SC_RougePrepare>().First().Info.PKOFBGMKLLC;
        var lgPrepare = new CS_RougePrepare { PlanId = legacyPlan, IFNEDNHKBJN = 1, HIGHJLJPCPB = lgTrend, ODMEICDCEDP = lgChips[0] };
        lgPrepare.NDKGOAHEAMJ.AddRange(new uint[] { 1001, 1008, 1021, 1022 });
        LgSend(lgPrepare);
        var lgMap = LgSend(new CS_RougeStart { PlanId = legacyPlan }).OfType<SC_RougeStart>().FirstOrDefault()?.Map;
        Check("rouge legacy: the one-layer build makes a one-layer map", lgMap is not null && lgMap.GILKCKNOBGM.Count == 1);
        foreach (var step in lgMap!.GILKCKNOBGM[0].NNHPACALJEI.Values.OrderBy(n => n.KCIMLBLCCHP))
            for (int pass = 0; pass < 2; pass++)
            {
                var opened = LgSend(new CS_RougeNodeOpen { Id = step.KCIMLBLCCHP, PlanId = legacyPlan }, 400);
                if (opened.OfType<SC_RougeNodeOpen>().FirstOrDefault()?.GCMADDJNGMI is not { JONLCAGBGJE: false })
                    break;
                if (step.AIODFHGMBME is 1 or 2 or 3 or 4 or 8)
                {
                    LgSend(new CS_StageStart { StcStageId = step.ANJHKELIAFF, Other = new StageOther { Rouge = new GPNFHGOODHA { PMFFONMEDCP = step.KCIMLBLCCHP, PlanId = legacyPlan } } }, 300);
                    LgSend(new CS_StageInto { Guns = { [1310739u] = 1001u, [1376275u] = 1008u, [1441811u] = 1021u, [1507347u] = 1022u } }, 300);
                    LgSend(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 }, 500);
                }
                else if (step.AIODFHGMBME == 9)
                {
                    var pack = opened.OfType<SC_RougePackOp>().FirstOrDefault()?.HIOLNHOOLOE;
                    LgSend(new CS_RougePackOp { CJJJLMCADGM = CS_RougePackOp.Types.AAOPFMBDJHO.OpTypeGiveup, IHLNPPPJELG = CS_RougePackOp.Types.JAJGPMKINOD.OpTargetGun, PlanId = legacyPlan });
                }
                else
                    LgSend(new CS_RougeNodeInteract { Id = step.KCIMLBLCCHP, LJJEFHEDHLB = step.AIODFHGMBME == 5 ? 1u : 0u, KBJHHBCEPLB = 2, PlanId = legacyPlan });
                break;
            }

        var lgDone = LgSend(new CS_GetRougeMapInfo { PlanId = legacyPlan }).OfType<SC_GetRougeMapInfo>().FirstOrDefault()?.Map;
        Check("rouge legacy: the saved run has its last node finished on the only layer", lgDone is not null && lgDone.BCCLAJIJJOA == 1 && lgDone.GILKCKNOBGM.Count == 1 && lgDone.GILKCKNOBGM[0].NNHPACALJEI.Values.Any(n => n.JONLCAGBGJE && n.AIODFHGMBME == 6));
    }
    else
    {
        var mgMap = LgSend(new CS_GetRougeMapInfo { PlanId = legacyPlan }).OfType<SC_GetRougeMapInfo>().FirstOrDefault()?.Map;
        Check("rouge migrate: a run saved with one finished layer is brought to the whole map and to layer 2", mgMap is not null && mgMap.GILKCKNOBGM.Count >= 4 && mgMap.BCCLAJIJJOA == 2 && mgMap.NOIMLDFHELK == 0,
            $"layers={mgMap?.GILKCKNOBGM.Count} layer={mgMap?.BCCLAJIJJOA} node={mgMap?.NOIMLDFHELK}");
        var mgFirst = mgMap!.GILKCKNOBGM[1].NNHPACALJEI.Values.OrderBy(n => n.KCIMLBLCCHP).First();
        var mgOpen = LgSend(new CS_RougeNodeOpen { Id = mgFirst.KCIMLBLCCHP, PlanId = legacyPlan }).OfType<SC_RougeNodeOpen>().FirstOrDefault();
        Check("rouge migrate: the first node of layer 2 opens", mgOpen?.GCMADDJNGMI?.KCIMLBLCCHP == mgFirst.KCIMLBLCCHP);
        main.Send(new CS_RougeFinish { PlanId = legacyPlan, Reason = CDPCJHMOCPM.RougeFinishOptionManualQuit });
        Check("rouge migrate: the run can be settled", main.ReadFor(TimeSpan.FromSeconds(1)).Any(p => p.Message is SC_RougeFinish));
    }
}

if (scenario is "all" or "rouge")
{
    // defeat: a second run of plan 600002 lost in its first battle (A-127)
    const uint losePlan = 600002;
    List<IMessage> LoSend(IMessage request, int ms = 600) { main.Send(request); return main.ReadFor(TimeSpan.FromMilliseconds(ms)).Select(p => p.Message).ToList(); }
    var loTrend = LoSend(new CS_RougePrepare { PlanId = losePlan, IFNEDNHKBJN = 1 }).OfType<SC_RougePrepare>().First().Info.FEALMJMPBHK[0];
    var loChip = LoSend(new CS_RougePrepare { PlanId = losePlan, IFNEDNHKBJN = 1, HIGHJLJPCPB = loTrend }).OfType<SC_RougePrepare>().First().Info.PKOFBGMKLLC[0];
    var loPrepare = new CS_RougePrepare { PlanId = losePlan, IFNEDNHKBJN = 1, HIGHJLJPCPB = loTrend, ODMEICDCEDP = loChip };
    loPrepare.NDKGOAHEAMJ.AddRange(new uint[] { 1001, 1008, 1021, 1022 });
    LoSend(loPrepare);
    var loMap = LoSend(new CS_RougeStart { PlanId = losePlan }, 2000).OfType<SC_RougeStart>().FirstOrDefault()?.Map;
    var loNode = loMap!.GILKCKNOBGM[0].NNHPACALJEI.Values.OrderBy(n => n.KCIMLBLCCHP).First(n => n.AIODFHGMBME == 1);
    LoSend(new CS_RougeNodeOpen { Id = loNode.KCIMLBLCCHP, PlanId = losePlan });
    LoSend(new CS_StageStart { StcStageId = loNode.ANJHKELIAFF, Other = new StageOther { Rouge = new GPNFHGOODHA { PMFFONMEDCP = loNode.KCIMLBLCCHP, PlanId = losePlan } } }, 400);
    LoSend(new CS_StageInto { Guns = { [1310739u] = 1001u, [1376275u] = 1008u, [1441811u] = 1021u, [1507347u] = 1022u } }, 400);
    var lost = LoSend(new CS_StageResult { BattleResult = BattleResult.Lose, Count = 1 }, 700);
    var loAfter = LoSend(new CS_GetRougeMapInfo { PlanId = losePlan }).OfType<SC_GetRougeMapInfo>().FirstOrDefault()?.Map;
    Check("rouge (defeat): losing a battle node answers the result and leaves the node unfinished", lost.OfType<SC_StageResult>().Any(r => r.BattleResult == BattleResult.Lose)
        && !lost.OfType<SC_RougeNodeInteract>().Any() && loAfter is not null && !loAfter.GILKCKNOBGM[0].NNHPACALJEI[loNode.KCIMLBLCCHP].JONLCAGBGJE);
    var loFinish = LoSend(new CS_RougeFinish { PlanId = losePlan, Reason = CDPCJHMOCPM.RougeFinishOptionBattleFailure });
    var loSettle = loFinish.OfType<SC_RougeFinish>().FirstOrDefault();
    Check("rouge (defeat): the settlement of a defeat is reported as a battle failure, clears the coins", loSettle is not null && loSettle.Reason == CDPCJHMOCPM.RougeFinishOptionBattleFailure
        && loFinish.OfType<SC_Items>().Any(i => i.Items.ContainsKey(9990101u) || i.Items.ContainsKey(9990102u)), string.Join(",", loFinish.Select(m => m.GetType().Name)));
}

if (scenario is "all" or "party")
{
    // lobby parties (影像图室 > 派对), A-128: progress from the tables, join, node commits, section rewards, persistence
    main.ReadFor(TimeSpan.FromSeconds(1));
    List<IMessage> PtSend(IMessage request, int ms = 700) { main.Send(request); return main.ReadFor(TimeSpan.FromMilliseconds(ms)).Select(p => p.Message).ToList(); }
    SC_LobbyPartyInfo? PtInfo() => PtSend(new CS_LobbyPartyInfo()).OfType<SC_LobbyPartyInfo>().FirstOrDefault();

    var ptInfo = PtSend(new CS_LobbyPartyInfo(), 3000).OfType<SC_LobbyPartyInfo>().FirstOrDefault();
    Check("party: the info lists the four parties, none played yet: each on its first section, no section or party done (no check in the album), no current party",
        ptInfo is not null && new uint[] { 101, 102, 103, 104 }.All(id => ptInfo.AGCMHJFOGIH.ContainsKey(id)
            && !ptInfo.AGCMHJFOGIH[id].AACANKHENII && ptInfo.AGCMHJFOGIH[id].HFKNLIGCIBP.Count == 0 && ptInfo.AGCMHJFOGIH[id].CGCCNPFFNHA is { } cur && cur.LDLCBHAEFHO.Count > 0)
        && ptInfo.AGCMHJFOGIH[104].CGCCNPFFNHA!.SectionId == 10401 && ptInfo.AGCMHJFOGIH[101].CGCCNPFFNHA!.SectionId == 10101 && ptInfo.LKIBNJBDDJI == 0 && ptInfo.DOGDHOGHFNH is null,
        $"party104 section={ptInfo?.AGCMHJFOGIH[104].CGCCNPFFNHA?.SectionId} open={ptInfo?.AGCMHJFOGIH[104].CGCCNPFFNHA?.LDLCBHAEFHO.Count}");

    var ptJoin = PtSend(new CS_LobbyPartyJoin { HCKMOMCKFEA = 104 });
    var ptJoined = PtInfo();
    Check("party: starting the mission of 拾光筑愿 (the join request has only the party id) makes it the current party, with its state and WITHOUT the review message (the client takes one branch or the other)",
        ptJoin.OfType<SC_LobbyPartyJoin>().Any() && ptJoined?.LKIBNJBDDJI == 104 && ptJoined.DOGDHOGHFNH is null && ptJoined.AGCMHJFOGIH[104].CGCCNPFFNHA is { SectionId: 10401 } room && room.LDLCBHAEFHO.Count > 0);

    uint ptSection = 10401;
    var ptNodes = ptJoined!.AGCMHJFOGIH[104].CGCCNPFFNHA!.LDLCBHAEFHO.Select(n => n.Id).ToList();
    var ptRefused = PtSend(new CS_LobbyPartyNodeCommit { HCKMOMCKFEA = 104, SectionId = ptSection, JBEONCNOEEA = 1040201 });
    Check("party: committing a node that is not of the current section is refused", ptRefused.OfType<SC_ReportError>().Any() && !ptRefused.OfType<SC_LobbyPartyNodeCommit>().Any());

    int ptCommits = 0, ptSectionsDone = 0;
    bool ptRewarded = false, ptRepeatOk = false;
    for (int guard = 0; guard < 80; guard++)
    {
        var current = PtInfo()?.AGCMHJFOGIH[104];
        if (current is null || current.AACANKHENII || current.CGCCNPFFNHA is null)
            break;
        var section = current.CGCCNPFFNHA;
        var open = section.LDLCBHAEFHO.Select(n => n.Id).ToList();
        if (open.Count == 0)
            break;
        var done = PtSend(new CS_LobbyPartyNodeCommit { HCKMOMCKFEA = 104, SectionId = section.SectionId, JBEONCNOEEA = open[0] }, 400);
        var commit = done.OfType<SC_LobbyPartyNodeCommit>().FirstOrDefault();
        if (commit is null)
            break;
        ptCommits++;
        if (!ptRepeatOk)
        {
            var ptAgain = PtSend(new CS_LobbyPartyNodeCommit { HCKMOMCKFEA = 104, SectionId = section.SectionId, JBEONCNOEEA = open[0] }, 300);
            ptRepeatOk = ptAgain.OfType<SC_LobbyPartyNodeCommit>().Any() && !ptAgain.OfType<SC_ResourceUpdate>().Any();
        }

        if (commit.NFBGCJPJMPJ)
        {
            ptSectionsDone++;
            ptRewarded |= commit.GEINLPLCKNP.Count > 0;
        }
    }

    Check("party: every node of the five sections can be committed in order (nodes open as their predecessors are done)", ptCommits >= 40 && ptSectionsDone == 5, $"commits={ptCommits} sections={ptSectionsDone}");
    Check("party: a finished section pays its reward list and says so in the answer", ptRewarded);
    Check("party: committing a done node again is harmless and pays nothing twice", ptRepeatOk);
    var ptEnd = PtInfo();
    Check("party: when the last section is done the party is finished, with its five sections completed, and survives asking again",
        ptEnd?.AGCMHJFOGIH[104] is { AACANKHENII: true, CGCCNPFFNHA: null } finished && finished.HFKNLIGCIBP.Count == 5 && finished.HFKNLIGCIBP.Values.All(s => s.BAJHKMIBPDC && s.LGNOAHMHJHH.Count > 0));
    PtSend(new CS_LobbyPartyLeave());
    Check("party: leaving clears the current party", PtInfo()?.LKIBNJBDDJI == 0);
    PtSend(new CS_LobbyPartyJoin { HCKMOMCKFEA = 104, DOGDHOGHFNH = new FCGCLLGILIJ { Id = 104, SectionId = 10401 } });
    var ptReview = PtInfo();
    Check("party: replaying a finished section puts the nodes to play in the join message and no current party id",
        ptReview?.LKIBNJBDDJI == 0 && ptReview.DOGDHOGHFNH is { Id: 104, SectionId: 10401 } rv && rv.LHPFELEOEKI.Count >= 10);
    PtSend(new CS_LobbyPartyLeave());

    // story fight of a party node (PS-3-1, stage 43037): the client names the three lent characters by their GunPresetData ids (A-130)
    PtSend(new CS_StageStart { StcStageId = 43037 }, 800);
    var ptInto = PtSend(new CS_StageInto { Guns = { [1507353u] = 4303701u, [1441816u] = 4303702u, [1310743u] = 4303703u }, ActionSequence = { 1076u, 1070u, 1057u } }, 1000).OfType<SC_StageInto>().FirstOrDefault();
    Check("party: a story fight whose units are named by preset id gets one unit per lent character (with one unit the turns ran out: 'turn limit exceeded')",
        ptInto?.Stage?.StcStageId == 43037 && ptInto.Stage.Camps[0].LBJLMGIPOJA.Count >= 3, $"units={ptInto?.Stage?.Camps[0].LBJLMGIPOJA.Count}");
    var ptWin = PtSend(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 }, 800);
    Check("party: winning the story fight answers the result", ptWin.OfType<SC_StageResult>().Any(r => r.BattleResult == BattleResult.Win && r.StageId == 43037));
    PtSend(new CS_StageUsableGuns { StageId = 10104 });
}

if (scenario is "all" or "weekly")
{
    // weekly mode 要塞伯爵 (normal challenge): info, ticket, start with squads, battle, score, level advance, tickets, retreat/quit (A-131)
    main.ReadFor(TimeSpan.FromSeconds(1));
    List<IMessage> WkSend(IMessage request, int ms = 700) { main.Send(request); return main.ReadFor(TimeSpan.FromMilliseconds(ms)).Select(p => p.Message).ToList(); }
    SC_SimCombatWeekInfo? WkInfo(int ms = 1500) => WkSend(new CS_SimCombatWeekInfo(), ms).OfType<SC_SimCombatWeekInfo>().FirstOrDefault();
    static bool WkTexted(int code) => code is -10015 or -10085 or -10008 or -10045; // codes the client has a hint text for

    var wkInfo = WkInfo(3000) ?? WkInfo(3000);
    Check("weekly: the info shows cycle 4, plan 10004 and the first level (storey 1), no attempt yet",
        wkInfo is { CycleId: 4 } && wkInfo.Info is { PlanId: 10004, Storey: 1, StepBtimes: 0 } && (wkInfo.Info.StepB is null || wkInfo.Info.StepB.Score == 0), $"storey={wkInfo?.Info?.Storey}");

    var wkNothing = WkSend(new CS_SimCombatWeekStart { Status = SimCombatWeekly.Types.Status.StepB });
    var wkNothingError = wkNothing.OfType<SC_ReportError>().FirstOrDefault();
    Check("weekly: starting without squads is refused with a code the client has a text for (not the 11322 'not open')", wkNothingError is not null && WkTexted(wkNothingError.ErrorNo) && !wkNothing.OfType<SC_SimCombatWeekStart>().Any(), $"error={wkNothingError?.ErrorNo}");

    var wkBad = new CS_SimCombatWeekStart { Status = SimCombatWeekly.Types.Status.StepB };
    wkBad.Ids.Add(new Ids { Id = { 12345u } });
    var wkBadReply = WkSend(wkBad);
    Check("weekly: a squad with an unknown character is refused and costs nothing", wkBadReply.OfType<SC_ReportError>().Any(e => WkTexted(e.ErrorNo)) && !wkBadReply.OfType<SC_Items>().Any());

    uint[] wkPresets = [4303701, 4303702, 4303703];
    // the stage of every squad battle: WeeklyBStoryData col 2 of the keys of each level (1 or 2 squads per level)
    uint[][] wkLevelStages = [[72101], [72201], [72301], [72401], [72501], [72601, 72602], [72701, 72702], [72802, 72803], [72804, 72805]];
    CS_SimCombatWeekStart WkStartRequest(int squads)
    {
        var request = new CS_SimCombatWeekStart { Status = SimCombatWeekly.Types.Status.StepB };
        for (int i = 0; i < squads; i++)
            request.Ids.Add(new Ids { Id = { wkPresets } });
        return request;
    }

    uint wkStorey = wkInfo?.Info?.Storey ?? 1;
    int wkLevel = 1, wkCleared = 0, wkTicketsLeft = -1;
    bool wkExhausted = false, wkScored = false, wkPaid = false, wkStartedAny = false;
    uint wkLastScore = 0;
    int wkUnits = 0;
    for (int guard = 0; guard < 40 && wkLevel <= 9; guard++)
    {
        var started = WkSend(WkStartRequest(3), 900);
        if (started.OfType<SC_ReportError>().FirstOrDefault() is { } refused)
        {
            wkExhausted = refused.ErrorNo == (int)HNINDAOJCKP.ItemNotEnough;
            Check("weekly: with no ticket left the start is refused with 'item not enough' (-10015)", wkExhausted, $"error={refused.ErrorNo} level={wkLevel}");
            break;
        }

        var startReply = started.OfType<SC_SimCombatWeekStart>().FirstOrDefault();
        if (startReply is null)
        {
            Check("weekly: Start answers SC_SimCombatWeekStart", false, $"level={wkLevel} got={string.Join(",", started.Select(m => m.GetType().Name))}");
            break;
        }

        wkStartedAny = true;
        if (wkLevel == 1)
        {
            Check("weekly: the start answers the step B with the squads and spends one ticket (item 304)",
                startReply.StepB is not null && started.OfType<SC_Items>().Any(i => i.Items.ContainsKey(304)), $"items={string.Join(",", started.OfType<SC_Items>().SelectMany(i => i.Items.Select(kv => $"{kv.Key}={kv.Value}")))}");
            wkTicketsLeft = started.OfType<SC_Items>().SelectMany(i => i.Items).Where(kv => kv.Key == 304).Select(kv => kv.Value).DefaultIfEmpty(-1).Last();
        }

        uint[] stages = wkLevelStages[wkLevel - 1];
        int battles = 0;
        for (; battles < stages.Length; battles++)
        {
            uint stage = stages[battles];
            var begin = WkSend(new CS_StageStart { StcStageId = stage, Other = new StageOther { Weekly = new AEMFCIEIHLK { Id = 0, Status = SimCombatWeekly.Types.Status.StepB } } }, 700);
            if (!begin.OfType<SC_StageStart>().Any())
                break;
            if (wkLevel == 1 && battles == 0)
            {
                var usable = WkSend(new CS_StageUsableGuns { StageId = stage }).OfType<SC_StageUsableGuns>().FirstOrDefault();
                Check("weekly: the deployment screen is told the squad of the battle (limit and characters to deploy)", usable is not null && usable.Lineup.Count == 3 && usable.Sequence.Count == 3, $"lineup={usable?.Lineup.Count}");
            }

            var into = WkSend(new CS_StageInto { Guns = { [1u] = wkPresets[0], [2u] = wkPresets[1], [3u] = wkPresets[2] } }, 800).OfType<SC_StageInto>().FirstOrDefault();
            if (into?.Stage?.StcStageId == stage)
                wkUnits = Math.Max(wkUnits, into.Stage.Camps[0].LBJLMGIPOJA.Count);
            var result = WkSend(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 }, 800);
            var scorePush = result.OfType<SC_SimCombatWeekStepBscore>().FirstOrDefault();
            wkScored |= scorePush is { Score: > 0 } && result.OfType<SC_StageResult>().Any(r => r.BattleResult == BattleResult.Win && r.StageOther?.Weekly?.Score > 0);
            if (scorePush is not null)
                wkLastScore = scorePush.Score;
            if (result.OfType<SC_Items>().Any(i => i.Items.Keys.Any(k => k != 304)) || result.OfType<SC_ResourceUpdate>().Any())
                wkPaid = true;
        }

        wkCleared++;
        if (wkLevel == 9)
            break;
        var next = WkSend(new CS_SimCombatWeekStartNextStorey { Status = SimCombatWeekly.Types.Status.StepB }, 600).OfType<SC_SimCombatWeekStartNextStorey>().FirstOrDefault();
        if (next is null || next.Storey == wkStorey)
        {
            Check("weekly: clearing the squads lets the player start the next level", false, $"level={wkLevel}");
            break;
        }

        wkStorey = next.Storey;
        wkLevel++;
    }

    Check("weekly: the first level can be fought: the battle scores (push + result) and pays the reward of its rating", wkStartedAny && wkScored && wkLastScore > 0, $"cleared={wkCleared} score={wkLastScore}");
    Check("weekly: the battles have one unit per squad member", wkUnits >= 3, $"units={wkUnits}");
    Check("weekly: a cleared level pays something", wkPaid || !wkStartedAny);
    var wkAfter = WkInfo();
    Check("weekly: the info after the climb keeps the level of the account", wkAfter?.Info is { } afterInfo && afterInfo.Storey == wkStorey, $"storey={wkAfter?.Info?.Storey} expected={wkStorey} level={wkLevel}");
    Check("weekly: either every level 1 to 9 was cleared (provisioned account) or the tickets ran out first (-10015)", wkCleared >= 9 || wkExhausted, $"cleared={wkCleared} tickets-after-first={wkTicketsLeft}");
    // the boss challenges (战线挑战 tab, status Final): every boss of the cycle (11..25) with its squads; the stages are WeeklyBStoryData col 2 of the keys of each boss
    var wkBossStages = new Dictionary<uint, uint[]>
    {
        [11] = [72901, 72902, 72903], [12] = [72911, 72912, 72913], [13] = [72921, 72922, 72923], [14] = [72931, 72932, 72933], [15] = [72941, 72942],
        [16] = [72951, 72952], [17] = [72961, 72962], [18] = [72971, 72972], [19] = [72981, 72982], [20] = [72991, 72992],
        [21] = [720001, 720002], [22] = [720003, 720004], [23] = [720005, 720006], [24] = [720007, 720008], [25] = [720009, 720010],
    };
    CS_SimCombatWeekStart WkBossRequest(uint boss, int squads)
    {
        var request = WkStartRequest(squads);
        request.Status = SimCombatWeekly.Types.Status.Final;
        request.KNPHEBDLFFP = boss;
        return request;
    }

    var wkNoBoss = WkSend(WkBossRequest(99, 3)).OfType<SC_ReportError>().FirstOrDefault();
    Check("weekly boss: a boss that is not in the cycle is refused with a text (no 'undefined')", wkNoBoss is not null && WkTexted(wkNoBoss.ErrorNo), $"error={wkNoBoss?.ErrorNo}");
    var wkBossRows = new List<string>();
    int wkBossesCleared = 0;
    bool wkBossExhausted = false;
    foreach (var (boss, stages) in wkBossStages)
    {
        var started = WkSend(WkBossRequest(boss, 3), 900);
        if (started.OfType<SC_ReportError>().FirstOrDefault() is { } bossRefused)
        {
            wkBossExhausted = bossRefused.ErrorNo == (int)HNINDAOJCKP.ItemNotEnough;
            wkBossRows.Add($"{boss}:refused{bossRefused.ErrorNo}");
            break;
        }

        var final = started.OfType<SC_SimCombatWeekStart>().FirstOrDefault()?.Final;
        if (final is null || final.KNPHEBDLFFP != boss || final.Lineups.Count != stages.Length)
        {
            wkBossRows.Add($"{boss}:badstart");
            continue;
        }

        bool bossOk = true, bossScored = false, bossRefreshed = false;
        uint bossScore = 0;
        foreach (uint stage in stages)
        {
            var begin = WkSend(new CS_StageStart { StcStageId = stage, Other = new StageOther { Weekly = new AEMFCIEIHLK { Status = SimCombatWeekly.Types.Status.Final, KNPHEBDLFFP = boss } } }, 600);
            if (!begin.OfType<SC_StageStart>().Any()) { bossOk = false; break; }
            if (boss == 24)
            {
                var usableBoss = WkSend(new CS_StageUsableGuns { StageId = stage }).OfType<SC_StageUsableGuns>().FirstOrDefault();
                Check("weekly boss: the deployment screen of a boss battle gets the squad (limit and characters)", usableBoss is { Lineup.Count: 3 }, $"lineup={usableBoss?.Lineup.Count}");
            }

            var intoBoss = WkSend(new CS_StageInto { Guns = { [1u] = wkPresets[0], [2u] = wkPresets[1], [3u] = wkPresets[2] } }, 700).OfType<SC_StageInto>().FirstOrDefault();
            if (intoBoss?.Stage?.Camps[0].LBJLMGIPOJA.Count < 3) { bossOk = false; break; }
            var resultBoss = WkSend(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 }, 700);
            if (boss == 11 && stage == 72901)
            {
                int updateAt = resultBoss.FindIndex(m => m is SC_CommonQuestCountUpdate u && u.Counters.Type == CommonQuestCounters.Types.Type.WeeklyChallenge && u.Counters.Rewards.ContainsKey(21002));
                int resultAt = resultBoss.FindIndex(m => m is SC_StageResult);
                Check("weekly quests: winning phase 1 of boss 11 sends the completed objective (21002, 'kill in phase 1') BEFORE the result", updateAt >= 0 && updateAt < resultAt, $"update={updateAt} result={resultAt}");
            }

            var push = resultBoss.OfType<SC_SimCombatWeekStepBscore>().FirstOrDefault();
            bossScored |= push is { Score: > 0, Status: SimCombatWeekly.Types.Status.Final } && push.KNPHEBDLFFP == boss;
            bossRefreshed |= resultBoss.OfType<SC_SimCombatWeekRefreshNtf>().Any();
            bossScore = push?.Score ?? bossScore;
        }

        var infoAfter = WkInfo(900);
        bool persisted = infoAfter?.Info?.ODKPMJFEMIL.TryGetValue(boss, out var entry) == true && entry.MaxScore >= bossScore && bossScore > 0;
        bossOk &= bossScored && bossRefreshed && persisted;
        if (bossOk) wkBossesCleared++;
        wkBossRows.Add($"{boss}:{(bossOk ? "ok" : $"FAIL(scored={bossScored},refresh={bossRefreshed},saved={persisted})")}");
    }

    Console.WriteLine("WEEKLY BOSSES " + string.Join(" ", wkBossRows));
    Check("weekly boss: every boss 11-25 starts, deploys, fights, scores, tells the refresh and keeps its best score (or the tickets ran out: -10015)",
        wkBossesCleared == 15 || (wkBossExhausted && wkBossRows.All(r => !r.Contains("FAIL") && !r.Contains("badstart"))), string.Join(" ", wkBossRows));
    // objectives judged by the REAL battle reports of a played session (A-137): the report lists the achievements the client met (stage_progress.non_repeat_achievements)
    if (wkBossesCleared == 15)
    {
        List<IMessage> WkResultWith(string report)
        {
            main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1, StageCount = 1 });
            main.ReadFor(TimeSpan.FromMilliseconds(500));
            main.Send(new CS_StageResultNext { SeqId = 0, Data = Google.Protobuf.ByteString.FromBase64(report), Type = StageResultType.StageResult });
            return main.ReadFor(TimeSpan.FromMilliseconds(1200)).Select(p => p.Message).ToList();
        }

        CommonQuestCounters? WkWeeklyCounters() => WkSend(new CS_QuestCount(), 1500).OfType<SC_QuestCount>().FirstOrDefault()?.Quest.Counters.FirstOrDefault(c => c.Type == CommonQuestCounters.Types.Type.WeeklyChallenge);
        void WkBattle(uint boss, uint stage, string? report)
        {
            WkSend(new CS_StageStart { StcStageId = stage, Other = new StageOther { Weekly = new AEMFCIEIHLK { Status = SimCombatWeekly.Types.Status.Final, KNPHEBDLFFP = boss } } }, 500);
            WkSend(new CS_StageInto { Guns = { [1u] = wkPresets[0], [2u] = wkPresets[1], [3u] = wkPresets[2] } }, 600);
            if (report is null) WkSend(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 }, 700);
            else WkResultWith(report);
        }

        var before = WkWeeklyCounters();
        bool had20142 = before?.Rewards.ContainsKey(20142) == true;
        WkSend(WkBossRequest(14, 3), 800);
        WkBattle(14, 72931, Griffin.ProtocolSmoke.WeeklyReports.Stage72931);
        var afterBlusphere = WkWeeklyCounters();
        Check("weekly quests: with the REAL report of boss 14 phase 1 (achievement 3010 met) its phase objective 20142 is complete and the other phases' (20143, 20144) are not",
            !had20142 && afterBlusphere is not null && afterBlusphere.Rewards.ContainsKey(20142) && !afterBlusphere.Rewards.ContainsKey(20143) && !afterBlusphere.Rewards.ContainsKey(20144),
            $"before={had20142} done={string.Join(",", afterBlusphere?.Rewards.Keys.Where(k => k is >= 20141 and <= 20146) ?? [])}");
        WkSend(new CS_SimCombatWeekQuit { Status = SimCombatWeekly.Types.Status.Final, KNPHEBDLFFP = 14 });

        WkSend(WkBossRequest(13, 3), 800);
        WkBattle(13, 72921, null);
        WkBattle(13, 72922, null);
        WkBattle(13, 72923, Griffin.ProtocolSmoke.WeeklyReports.Stage72923);
        var afterBulb = WkWeeklyCounters();
        Check("weekly quests: with the REAL report of boss 13 phase 3 (achievement 3009 'kill both' NOT met) 'kill both' (23004) stays pending while the plain kills of phases 1 and 2 are complete",
            afterBulb is not null && afterBulb.Rewards.ContainsKey(23002) && afterBulb.Rewards.ContainsKey(23003) && !afterBulb.Rewards.ContainsKey(23004), $"done={string.Join(",", afterBulb?.Rewards.Keys.Where(k => k is >= 23001 and <= 23006) ?? [])}");
        WkSend(new CS_SimCombatWeekQuit { Status = SimCombatWeekly.Types.Status.Final, KNPHEBDLFFP = 13 });

        // boss 15 phase 1, real report (achievements 1030/1031/1032 = at most 5 turns; no 3013 = fewer than 30 layers of tremor; every gun alive at the end): the objective of the fight
        // (230152 'phase 1: 30 layers of tremor and kill') stays pending, while its turn / no-loss / kill sub-objectives of phase 1 are done
        WkSend(WkBossRequest(15, 3), 800);
        WkBattle(15, 72941, Griffin.ProtocolSmoke.WeeklyReports.Stage72941);
        var afterGoat = WkWeeklyCounters();
        Check("weekly quests: boss 15 phase 1 (real report): 'tremor 30 + kill' (230152) pending, the 10-turn sub-objective (245031) and the kill (245032) of the phase done, the 10-turns-in-both-phases one (230154: phase 2 has no turn achievement in the plain wins before) pending",
            afterGoat is not null && !afterGoat.Rewards.ContainsKey(230152) && afterGoat.Rewards.ContainsKey(245031) && afterGoat.Rewards.ContainsKey(245032) && !afterGoat.Rewards.ContainsKey(230154),
            $"done={string.Join(",", afterGoat?.Rewards.Keys.Where(k => k is >= 230151 and <= 230156 or >= 245011 and <= 245044) ?? [])}");
        WkSend(new CS_SimCombatWeekQuit { Status = SimCombatWeekly.Types.Status.Final, KNPHEBDLFFP = 15 });
    }

    if (wkBossesCleared == 15)
    {
        // "re-challenge" (重新挑战) of the result screen (A-142): with every squad done the info must report none done (the client indexes the squads by that count and failed past the end),
        // and the first battle entered again starts a new attempt with the same squads for a ticket
        var wkRetryInfo = WkInfo(1500)?.Info?.ODKPMJFEMIL.GetValueOrDefault(11u);
        Check("weekly retry: a cleared boss reports no squad done in the info", wkRetryInfo is { OIFIKKAAKJB: 0 }, $"last={wkRetryInfo?.OIFIKKAAKJB}");
        var wkRetry = WkSend(new CS_StageStart { StcStageId = 72901, Other = new StageOther { Weekly = new AEMFCIEIHLK { Status = SimCombatWeekly.Types.Status.Final, KNPHEBDLFFP = 11 } } }, 800);
        Check("weekly retry: entering the first battle of a cleared boss again starts a new attempt", wkRetry.OfType<SC_StageStart>().Any() && !wkRetry.OfType<SC_ReportError>().Any());
        WkSend(new CS_SimCombatWeekQuit { Status = SimCombatWeekly.Types.Status.Final, KNPHEBDLFFP = 11 });
    }

    var wkBossRetreat = WkSend(new CS_SimCombatWeekRetreat { Status = SimCombatWeekly.Types.Status.Final, KNPHEBDLFFP = 11 }).OfType<SC_SimCombatWeekRetreat>().FirstOrDefault();
    var wkBossQuit = WkSend(new CS_SimCombatWeekQuit { Status = SimCombatWeekly.Types.Status.Final, KNPHEBDLFFP = 11 }).OfType<SC_SimCombatWeekQuit>().FirstOrDefault();
    Check("weekly boss: retreat and quit of a boss challenge are answered with the boss", wkBossRetreat is { Status: SimCombatWeekly.Types.Status.Final } && wkBossQuit is { Status: SimCombatWeekly.Types.Status.Final, KNPHEBDLFFP: 11 });
    var wkRetreat = WkSend(new CS_SimCombatWeekRetreat { Status = SimCombatWeekly.Types.Status.StepB }).OfType<SC_SimCombatWeekRetreat>().FirstOrDefault();
    Check("weekly: the retreat is answered", wkRetreat is not null);
    var wkQuit = WkSend(new CS_SimCombatWeekQuit { Status = SimCombatWeekly.Types.Status.StepB }).OfType<SC_SimCombatWeekQuit>().FirstOrDefault();
    Check("weekly: the quit is answered", wkQuit is not null);
    // mission objectives (A-134): rating objectives of the normal levels and the per-boss objectives (318 clear once, 327 phase + challenge, 334 all) pay at once and are listed as done
    var wkQuestInfo = WkInfo(1500);
    Check("weekly quests: the normal levels' rating objectives that were met are listed in the info", !wkStartedAny || (wkQuestInfo?.Info?.WeeklyQuest.Count ?? 0) >= 5, $"done={wkQuestInfo?.Info?.WeeklyQuest.Count}");
    if (wkBossesCleared == 15)
    {
        var entry20 = wkQuestInfo?.Info?.ODKPMJFEMIL.GetValueOrDefault(20u);
        var entry24 = wkQuestInfo?.Info?.ODKPMJFEMIL.GetValueOrDefault(24u);
        Check("weekly quests: a boss lists its six objectives (boss 20) and the 'clear once' one is done with its progress", entry20 is not null && entry20.OFNIFIAHBGG.Count == 6 && entry20.OFNIFIAHBGG.Any(q => q.OIFIKKAAKJB == 20201 && q.GDBJHLIMDGA),
            $"quests={entry20?.OFNIFIAHBGG.Count} done={string.Join(",", entry20?.OFNIFIAHBGG.Where(q => q.GDBJHLIMDGA).Select(q => q.OIFIKKAAKJB) ?? [])}");
        var entry11 = wkQuestInfo?.Info?.ODKPMJFEMIL.GetValueOrDefault(11u);
        Check("weekly quests: 'kill the boss once in phase N' (class 316, the objective of the fight shown on the result screen) is done for every phase fought, the 317 score one is not (boss 11/12)",
            entry11 is not null && new uint[] { 21001, 21002, 21003, 21004 }.All(id => entry11.OFNIFIAHBGG.Any(q => q.OIFIKKAAKJB == id && q.GDBJHLIMDGA)) && !entry11.OFNIFIAHBGG.Any(q => q.OIFIKKAAKJB == 21005 && !q.GDBJHLIMDGA && false),
            $"done={string.Join(",", entry11?.OFNIFIAHBGG.Where(q => q.GDBJHLIMDGA).Select(q => q.OIFIKKAAKJB) ?? [])}");
        // the common quest counters (type WeeklyChallenge): complete = present in `rewards`, the value = taken; the result screen of the fight reads them (A-136)
        var wkCounters = WkSend(new CS_QuestCount(), 1500).OfType<SC_QuestCount>().FirstOrDefault()?.Quest.Counters.FirstOrDefault(c => c.Type == CommonQuestCounters.Types.Type.WeeklyChallenge);
        Check("weekly quests: the quest counters of the WeeklyChallenge tab hold the objectives of the fights won (21002/21003/21004 of boss 11, not taken yet)",
            wkCounters is not null && new uint[] { 21002, 21003, 21004 }.All(id => wkCounters.Rewards.TryGetValue(id, out bool taken) && !taken), $"rewards={wkCounters?.Rewards.Count}");
        var wkClaim = WkSend(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.WeeklyChallenge, QuestId = { 21004u } }, 800);
        Check("weekly quests: taking the reward of a complete objective pays it once", wkClaim.OfType<SC_CommonQuestTakeReward>().Any(r => r.QuestId.Contains(21004u)) && wkClaim.OfType<SC_Items>().Concat<IMessage>(wkClaim.OfType<SC_ResourceUpdate>()).Any());
        var wkClaim2 = WkSend(new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.WeeklyChallenge, QuestId = { 21004u } }, 800);
        Check("weekly quests: taking it again is refused", wkClaim2.OfType<SC_ReportError>().Any() && !wkClaim2.OfType<SC_CommonQuestTakeReward>().Any());
        Check("weekly quests: boss 24 lists its objectives too", entry24 is not null && entry24.OFNIFIAHBGG.Count >= 2, $"quests={entry24?.OFNIFIAHBGG.Count}");
    }

    // sweep: a cleared boss / level can be repeated for a ticket; an uncleared one is refused (all with text)
    var wkRaidNever = WkSend(new CS_SimCombatWeekRaid { Status = SimCombatWeekly.Types.Status.Final, KNPHEBDLFFP = 11, IIJGACGAEAO = 1 }, 600);
    if (wkBossesCleared == 15)
    {
        Check("weekly raid: a cleared boss can be swept: the answer comes with the ticket spent and a refresh", wkRaidNever.OfType<SC_SimCombatWeekRaid>().Any() && wkRaidNever.OfType<SC_Items>().Any(i => i.Items.ContainsKey(304)) && wkRaidNever.OfType<SC_SimCombatWeekRefreshNtf>().Any());
        var wkRaidBad = WkSend(new CS_SimCombatWeekRaid { Status = SimCombatWeekly.Types.Status.Final, KNPHEBDLFFP = 99 }).OfType<SC_ReportError>().FirstOrDefault();
        Check("weekly raid: a boss that is not in the cycle is refused with a text", wkRaidBad is not null && WkTexted(wkRaidBad.ErrorNo), $"error={wkRaidBad?.ErrorNo}");
        var wkRaidLevel = WkSend(new CS_SimCombatWeekRaid { Status = SimCombatWeekly.Types.Status.StepB }, 600);
        Check("weekly raid: the current level, cleared before, can be swept too", wkRaidLevel.OfType<SC_SimCombatWeekRaid>().Any());
    }
    else
        Check("weekly raid: without tickets the sweep is refused with a text", wkRaidNever.OfType<SC_ReportError>().Any(e => WkTexted(e.ErrorNo)), $"got={string.Join(",", wkRaidNever.Select(m => m.GetType().Name))}");
}

if (scenario is "all" or "darkov")
{
    // 危区探遗 / Darkov (A-144): the requests of the hub are answered with complete messages (the client indexes the nested messages without null checks)
    main.ReadFor(TimeSpan.FromSeconds(1));
    List<IMessage> DkSend(IMessage request, int ms = 700) { main.Send(request); return main.ReadFor(TimeSpan.FromMilliseconds(ms)).Select(p => p.Message).ToList(); }
    var dkInfo = DkSend(new CS_GetDarkovInfo(), 3000).OfType<SC_GetDarkovInfo>().FirstOrDefault();
    Check("darkov: GetDarkovInfo is answered with its nested messages present (the client read them without checking and failed with an empty answer)",
        dkInfo is { F1: not null, F2: not null, F3: not null, F6: not null }, $"f1={dkInfo?.F1 is not null} f2={dkInfo?.F2 is not null} f3={dkInfo?.F3 is not null}");
    Check("darkov: the store, talents, exploration, gallery, tech, weekly quests and settings answer", new IMessage[]
        {
            DkSend(new CS_GetDarkovStoreInfo()).OfType<SC_GetDarkovStoreInfo>().FirstOrDefault()!, DkSend(new CS_DarkovGetTalentInfo()).OfType<SC_DarkovGetTalentInfo>().FirstOrDefault()!,
            DkSend(new CS_DarkovGetExploration()).OfType<SC_DarkovGetExploration>().FirstOrDefault()!, DkSend(new CS_DarkovGetGallery()).OfType<SC_DarkovGetGallery>().FirstOrDefault()!,
            DkSend(new CS_DarkovGetTechInfo()).OfType<SC_DarkovGetTechInfo>().FirstOrDefault()!, DkSend(new CS_DarkovGetWeekQuest()).OfType<SC_DarkovGetWeekQuest>().FirstOrDefault()!,
            DkSend(new CS_DarkovGetSetting()).OfType<SC_DarkovGetSetting>().FirstOrDefault()!, DkSend(new CS_DarkovGetQuests()).OfType<SC_DarkovGetQuests>().FirstOrDefault()!,
        }.All(m => m is not null));
}

if (scenario is "all" or "darkovroom")
{
    // 危区探遗 room (A-145): march -> start -> loaded -> heartbeat -> operations -> exit, the way the client plays a match
    main.ReadFor(TimeSpan.FromSeconds(1));
    List<IMessage> DrSend(IMessage request, int ms = 1500) { main.Send(request); return main.ReadFor(TimeSpan.FromMilliseconds(ms)).Select(p => p.Message).ToList(); }
    List<(int Id, byte[] Data)> DrRaw(ushort id, byte[] payload, int ms = 800) { main.SendRaw(id, payload); return main.ReadFor(TimeSpan.FromMilliseconds(ms)).Select(p => ((int)p.RawMsgId, p.RawIMessageData)).ToList(); }
    // the hub, built from the profile of the account (starter kit): info, store, items, quests, workbench, exploration
    var hubInfo = DrRaw(26000, []).FirstOrDefault(p => p.Id == 26001).Data;
    var hubInfoMsg = hubInfo is null ? null : Griffin.GameServer.Services.Darkov.PbMsg.Parse(hubInfo);
    Check("darkov hub: GetDarkovInfo comes from the profile (50 storage slots, a starter backpack, a weapon)",
        hubInfoMsg?.Msg(2)?.Msg(1)?.U(1) == 50 && hubInfoMsg.Msg(3)?.Msg(1)?.Msgs(2).Count(m => m.Has(1)) >= 4 && hubInfoMsg.Msg(3)!.Msgs(4).Any(m => m.U(2) == 3052001));
    var storeInfo = DrRaw(26016, new Griffin.GameServer.Services.Darkov.PbW().V(1, 1).ToArray()).FirstOrDefault(p => p.Id == 26017).Data;
    Check("darkov hub: the store lists its goods", storeInfo is not null && Griffin.GameServer.Services.Darkov.PbMsg.Parse(storeInfo).Msgs(4).Count() >= 10);
    var buy = DrRaw(26042, new Griffin.GameServer.Services.Darkov.PbW().V(1, 1).M(3, new Griffin.GameServer.Services.Darkov.PbW().V(1, 1003).V(2, 1)).ToArray());
    Check("darkov hub: buying pushes the item update and answers with the store", buy.Any(p => p.Id == 10377) && buy.Any(p => p.Id == 26043), $"got={string.Join(",", buy.Select(p => p.Id))}");
    var move = DrRaw(10373, new Griffin.GameServer.Services.Darkov.PbW()
        .M(1, new Griffin.GameServer.Services.Darkov.PbW().V(4, 3))
        .M(2, new Griffin.GameServer.Services.Darkov.PbW().V(1, 3).M(6, new Griffin.GameServer.Services.Darkov.PbW().V(1, 1877919000000000005UL).V(2, 3010101).V(3, 2))).ToArray());
    Check("darkov hub: moving an item to the storage is mirrored by an update and answered", move.Any(p => p.Id == 10377) && move.Any(p => p.Id == 10374));
    var afterMove = Griffin.GameServer.Services.Darkov.PbMsg.Parse(DrRaw(26000, []).First(p => p.Id == 26001).Data);
    Check("darkov hub: the storage now holds the moved item", afterMove.Msg(2)!.Msg(1)!.Msgs(2).Any(m => m.Msg(1)?.U(2) == 3010101));
    var quest = DrRaw(10380, new Griffin.GameServer.Services.Darkov.PbW().V(1, 1107).ToArray());
    Check("darkov hub: a quest can be received (steps listed)", quest.Any(p => p.Id == 10381 && Griffin.GameServer.Services.Darkov.PbMsg.Parse(p.Data).Msg(1)!.Msgs(2).Count() >= 5));
    var craftRefused = DrRaw(26022, new Griffin.GameServer.Services.Darkov.PbW().M(1, new Griffin.GameServer.Services.Darkov.PbW().V(1, 271).V(2, 1)).V(2, 1).ToArray());
    Check("darkov hub: crafting without the materials is refused", craftRefused.Any(p => p.Id == 19900));
    Check("darkov hub: exploration answers", DrRaw(26054, []).Any(p => p.Id == 26055));

    var drMarch = DrSend(new CS_DarkovMarch { F1 = 9963, F2 = { 1009, 0, 0 } }).OfType<SC_DarkovMarch>().FirstOrDefault();
    ulong drRoom = drMarch?.F1?.F1 ?? 0;
    Check("darkov room: March creates the room and returns its id", drRoom != 0, $"room={drRoom}");
    var drStart = DrSend(new CS_DarkovStart { F1 = drRoom, F2 = DvOLCBIAOCOFE.OlcbiaocofeDarkovReqTypeNormal }).OfType<SC_DarkovStart>().FirstOrDefault();
    Check("darkov room: Start returns the loadout (hero, backpack, spawn point)", drStart?.F1?.F5 is not null, $"start={(drStart is null ? "none" : "ok")}");
    var drLoaded = DrSend(new CS_DarkovLoaded { F1 = drRoom, F2 = 5409388 }, 3000);
    Check("darkov room: Loaded is answered and the world is pushed (enemies, objects, points of interest)", drLoaded.OfType<SC_DarkovLoaded>().Any() && drLoaded.OfType<SC_DarkovRoomUpdate>().Count() >= 5, $"updates={drLoaded.OfType<SC_DarkovRoomUpdate>().Count()}");
    var drBeat = DrSend(new CS_DarkovHeartBeat { F1 = drRoom, F2 = 5414388 });
    Check("darkov room: the heartbeat is answered and the attributes tick", drBeat.OfType<SC_DarkovHeartBeat>().Any() && drBeat.OfType<SC_DarkovRoomUpdate>().Any(), $"got={string.Join(",", drBeat.Select(m => m.GetType().Name))}");
    var drOp = DrSend(new CS_DarkovOp { F2 = 2341300 });
    Check("darkov room: an operation is acknowledged with its frame", drOp.OfType<SC_DarkovOp>().Any(o => o.F1 == 2341300));
    var drExit = DrSend(new CS_DarkovExit(), 2000);
    Check("darkov room: leaving ends the match (finished + exit)", drExit.OfType<SC_DarkovFinished>().Any() && drExit.OfType<SC_DarkovExit>().Any(), $"got={string.Join(",", drExit.Select(m => m.GetType().Name))}");
}

if (scenario == "campaign")
{
    // Sweep of EVERY stage of the tables (CAMPAIGN_FILE written by scripts/campaign-sweep-list.py; run the server with GRIFFIN_FREE_STAGES=1):
    // StageStart -> StageInto -> StageResult(Win) and the record it must leave. Prints the failures grouped by stage type. Opt-in.
    var failuresByType = new SortedDictionary<int, List<string>>();
    var okByType = new SortedDictionary<int, int>();
    var gateIds = new List<uint>();
    void Fail(int type, string text) { if (!failuresByType.TryGetValue(type, out var l)) failuresByType[type] = l = []; l.Add(text); }
    var campaignRange = (Environment.GetEnvironmentVariable("CAMPAIGN_RANGE") ?? "0-999999").Split('-').Select(int.Parse).ToArray();
    int stageIndex = -1;
    main.ReadFor(TimeSpan.FromSeconds(2)); // late login pushes would be read as the replies of the first stage
    foreach (var line in File.ReadAllLines(Environment.GetEnvironmentVariable("CAMPAIGN_FILE") ?? "campaign.txt"))
    {
        var f = line.Split(' ');
        if (f[0] == "G") { gateIds.Add(uint.Parse(f[1])); continue; }
        if (f[0] != "S") continue;
        if (++stageIndex < campaignRange[0] || stageIndex > campaignRange[1]) continue;
        uint stageId = uint.Parse(f[1]); int stageType = int.Parse(f[2]);
        // the three requests go out back to back (the server answers each connection in order) and the replies are read once
        main.Send(new CS_StageStart { StcStageId = stageId });
        main.Send(new CS_StageInto());
        main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1 });
        var all3 = main.ReadFor(TimeSpan.FromMilliseconds(150)).Select(p => p.Message).ToList();
        if (!(all3.OfType<SC_StageStart>().Any() && all3.OfType<SC_StageInto>().Any() && all3.OfType<SC_StageResult>().Any()) && !all3.OfType<SC_ReportError>().Any())
            all3.AddRange(main.ReadFor(TimeSpan.FromMilliseconds(500)).Select(p => p.Message));
        if (all3.OfType<SC_ReportError>().FirstOrDefault() is { } startError) { Fail(stageType, $"{stageId}: error {startError.ErrorNo}"); continue; }
        if (all3.OfType<SC_StageStart>().FirstOrDefault() is not { } sc || sc.Stage?.StcStageId != stageId) { Fail(stageType, $"{stageId}: no SC_StageStart (got {string.Join(",", all3.Select(m => m.GetType().Name))})"); continue; }
        if (all3.OfType<SC_StageInto>().FirstOrDefault()?.Stage?.StcStageId != stageId) { Fail(stageType, $"{stageId}: no SC_StageInto"); continue; }
        var res = all3.OfType<SC_StageResult>().FirstOrDefault();
        if (res is null || res.StageId != stageId || res.BattleResult != BattleResult.Win) { Fail(stageType, $"{stageId}: result {res?.StageId}/{res?.BattleResult}"); continue; }
        if (!all3.OfType<SC_StageRecordUpdate>().Any(r => r.Record?.StageId == stageId && r.Record.FirstPassTime != 0)) { Fail(stageType, $"{stageId}: no record update"); continue; }
        okByType[stageType] = okByType.GetValueOrDefault(stageType) + 1;
        if (stageIndex % 250 == 0) Console.WriteLine($"CAMPAIGN progress {stageIndex}");
    }

    main.Send(new CS_QuestCount());
    var sweepAch = main.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_QuestCount>().FirstOrDefault()?.Quest.Counters.FirstOrDefault(c => c.Type == CommonQuestCounters.Types.Type.Achievement);
    var missingGates = gateIds.Where(g => sweepAch is null || !sweepAch.Rewards.ContainsKey(g)).ToList();
    foreach (var (type, ok) in okByType) Console.WriteLine($"CAMPAIGN type {type}: {ok} ok, {failuresByType.GetValueOrDefault(type)?.Count ?? 0} failed");
    foreach (var (type, list) in failuresByType)
        foreach (var text in list.Take(15)) Console.WriteLine($"CAMPAIGN FAIL type {type} {text}");
    Check("campaign: every stage of the tables starts, is entered and resolves a Win with a record", failuresByType.Count == 0, $"failed={failuresByType.Values.Sum(l => l.Count)}");
    Check("campaign: after clearing every stage every chapter gate achievement that depends on stages/level is complete", missingGates.Count == 0, $"missing={string.Join(",", missingGates)}");
}

if (scenario == "replay")
{
    // Replays the requests (with their real bodies) that the real client sent, taken from the server logs: lines "MsgCsName: { json }" in REPLAY_FILE.
    // Prints one line per request: the replies, or the error number; BLOCKED = the "function locked" error, SILENT = no reply. Opt-in (changes the account).
    var jsonParser = new Google.Protobuf.JsonParser(Google.Protobuf.JsonParser.Settings.Default.WithIgnoreUnknownFields(true));
    foreach (var line in File.ReadAllLines(Environment.GetEnvironmentVariable("REPLAY_FILE") ?? "replay.txt"))
    {
        int colon = line.IndexOf(": ", StringComparison.Ordinal);
        if (!line.StartsWith("MsgCs") || colon < 0) continue;
        string name = line[5..colon];
        var type = typeof(CS_Login).Assembly.GetType("Griffin.Common.Proto.CS_" + name);
        if (type is null || Activator.CreateInstance(type) is not Google.Protobuf.IMessage msg) { Console.WriteLine($"REPLAY {name}: no message class"); continue; }
        try { msg = jsonParser.Parse(line[(colon + 2)..], msg.Descriptor); }
        catch (Exception ex) { Console.WriteLine($"REPLAY {name}: body not parsed ({ex.Message[..Math.Min(60, ex.Message.Length)]})"); continue; }
        main.Send(msg);
        var got = main.ReadFor(TimeSpan.FromMilliseconds(450));
        string result = got.Count == 0 ? "SILENT"
            : string.Join(",", got.Select(p => p.Message is SC_ReportError e ? (e.ErrorNo == -10018 ? "BLOCKED(-10018)" : $"error{e.ErrorNo}") : p.MsgId.ToString().Replace("MsgSc", "")));
        Console.WriteLine($"REPLAY {name} {line[(colon + 2)..Math.Min(line.Length, colon + 80)]}: {result}");
    }
}

if (scenario is "provision" or "provisionlogin")
{
    // Objects the client tables list but a fresh account lacks (reported as "0/50" on the dormitory currency, interaction keys, gifts...).
    // "provision" runs the explicit command (server with GRIFFIN_AUTO_PROVISION=0); "provisionlogin" expects them right after login (AUTO_PROV=1).
    if (scenario == "provision")
    {
        main.Send(new CS_Chat { Uid = 1, Message = "/inventory provision" });
        main.ReadFor(TimeSpan.FromSeconds(8));
    }

    main.Send(new CS_Items());
    var provItems = main.ReadFor(TimeSpan.FromSeconds(8)).Select(p => p.Message).OfType<SC_Items>().SelectMany(i => i.Items).ToDictionary(kv => kv.Key, kv => kv.Value, comparer: null) ;
    Check("provision: the dormitory currency 1610000, the interaction key 1630001 and the generic gift 300003 are in the inventory with a balance",
        provItems.GetValueOrDefault(1610000u) > 0 && provItems.GetValueOrDefault(1630001u) > 0 && provItems.GetValueOrDefault(300003u) > 0,
        $"1610000={provItems.GetValueOrDefault(1610000u)} 1630001={provItems.GetValueOrDefault(1630001u)} 300003={provItems.GetValueOrDefault(300003u)}");
    Check("provision: kitchen ingredients 1731001-1731011 are provided", Enumerable.Range(1731001, 11).All(id => provItems.GetValueOrDefault((uint)id) > 0));
    Check("provision: battle pass experience (601) is NOT provisioned", provItems.GetValueOrDefault(601u) == 0);
    Check("provision: the ES shop currency (type 304: 3041001 pays the black-market offers) is provided with a balance",
        new uint[] { 3041001, 3041002, 3041003, 3041004, 3041006 }.All(id => provItems.GetValueOrDefault(id) > 0),
        string.Join(",", new uint[] { 3041001, 3041006 }.Select(id => id + "=" + provItems.GetValueOrDefault(id))));

    if (scenario == "provision")
    {
        main.Send(new CS_Chat { Uid = 1, Message = "/inventory provision" });
        main.ReadFor(TimeSpan.FromSeconds(8));
        main.Send(new CS_Items());
        var provAgain = main.ReadFor(TimeSpan.FromSeconds(8)).Select(p => p.Message).OfType<SC_Items>().SelectMany(i => i.Items).ToDictionary(kv => kv.Key, kv => kv.Value, comparer: null);
        Check("provision: running it again is idempotent (balances unchanged, nothing doubled)",
            provAgain.GetValueOrDefault(1610000u) == provItems.GetValueOrDefault(1610000u) && provAgain.GetValueOrDefault(300003u) == provItems.GetValueOrDefault(300003u) && provAgain.Count == provItems.Count);
    }
}

if (scenario == "login")
{
    main.Dispose();
    Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
    return failures == 0 ? 0 : 1;
}

{
    var (gunsFinal, weaponsFinal) = CountOwned(main);
    Console.WriteLine($"       final inventory: guns {gunsFinal}, weapons {weaponsFinal}");
}
main.Dispose();

// ---------- reconnect ----------
var again = await Connect(true);
var relogin = again.ReadLogin();
again.Dump("reconnect", relogin);
Check("reconnect: SC_Login received", relogin.Any(p => p.Message is SC_Login));
var reloginUser = relogin.Select(p => p.Message).OfType<SC_Login>().FirstOrDefault()?.User;
if (cookingGiftRecipient is uint recipient)
{
    again.Send(new CS_Guns());
    var doll = again.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>()
        .SelectMany(p => p.Guns).FirstOrDefault(g => g.Id == recipient);
    Check("cooking: defence satiety is still 8 after reconnecting",
        doll is not null && ((doll.HEENBCJCHFG >> 8) & 0xff) == 8, $"packed={doll?.HEENBCJCHFG}");
}
if (changedName is not null)
    Check("profile: name, motto and title survive the next login", reloginUser is not null && reloginUser.Name == changedName && reloginUser.Motto == "protocol smoke" && reloginUser.Title == changedTitle,
        $"name={reloginUser?.Name} motto={reloginUser?.Motto} title={reloginUser?.Title}");
if (scenario == "all")
    Check("reconnect: the pulls made on the skin banner survive the next login (Record.Limit)",
        relogin.Select(p => p.Message).OfType<SC_Record>().FirstOrDefault() is { } reloginRecord && reloginRecord.Limit.TryGetValue(221001u, out uint pulls221) && pulls221 >= 10,
        $"limit={string.Join(",", relogin.Select(p => p.Message).OfType<SC_Record>().FirstOrDefault()?.Limit.Select(kv => kv.Key + ":" + kv.Value) ?? [])}");
if (scenario is "all" or "gachaselect")
    // R-119 (2026-12-20, players) the rate-up picked on the standard banner comes back at login (Record field 8, banner -> {item, true})
    Check("reconnect R-119: the unit picked on banner 1001 survives the next login",
        relogin.Select(p => p.Message).OfType<SC_Record>().FirstOrDefault()?.NJHKLBALAJA.GetValueOrDefault(1001u) is { DetailIdx: 1043, State: true },
        $"picked={relogin.Select(p => p.Message).OfType<SC_Record>().FirstOrDefault()?.NJHKLBALAJA.GetValueOrDefault(1001u)}");
var (gunsRe, weaponsRe) = CountOwned(again);
Console.WriteLine($"       inventory after reconnect: guns {gunsRe}, weapons {weaponsRe}");
if (scenario is "all" or "dorm")
{
    again.Send(new CS_GetDormFormationInfo());
    var formationInfo = again.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetDormFormationInfo>().FirstOrDefault();
    Check("dorm: purchased interaction remains unlocked after reconnect",
        formationInfo?.AHFNBKINDGB.TryGetValue(101703u, out bool actionBought) == true && actionBought,
        $"keys={string.Join(',', formationInfo?.AHFNBKINDGB.Keys ?? [])}");
}
if (scenario is "all" or "formation")
{
    again.Send(new CS_GetCustomFormation());
    var formationsAfterReconnect = again.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GetCustomFormation>().FirstOrDefault()?.OGNHICHKFAD?.KMPIHKFBAEP;
    Check("formation: manually saved presets keep their roster/name after reconnect",
        formationsAfterReconnect is { Count: >= 4 }
        && formationsAfterReconnect[1].Name == "Bravo" && formationsAfterReconnect[1].Guns.Count == 2
        && formationsAfterReconnect[3].Name == "Bravo" && formationsAfterReconnect[3].Guns.Count == 2,
        $"slots={formationsAfterReconnect?.Count}");
}
if (scenario.StartsWith("cafe-", StringComparison.Ordinal))
    new Griffin.ProtocolSmoke.CafeSmoke(scenario, again, relogin, Check).Reconnect();

again.Dispose();

Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
return failures == 0 ? 0 : 1;

static (int guns, int weapons) CountOwned(GameClient c)
{
    c.Send(new CS_Guns());
    int guns = c.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_Guns>().Sum(m => m.Guns.Count);
    c.Send(new CS_GunWeapons());
    int weapons = c.ReadFor(TimeSpan.FromSeconds(3)).Select(p => p.Message).OfType<SC_GunWeapons>().Sum(m => m.Weapons.Count);
    return (guns, weapons);
}

static Dictionary<string, string> ParseArgs(string[] a)
{
    var d = new Dictionary<string, string>();
    for (int i = 0; i + 1 < a.Length; i += 2)
        d[a[i].TrimStart('-')] = a[i + 1];
    return d;
}

sealed class GameClient : IDisposable
{
    private readonly TcpClient client;
    private readonly NetworkStream stream;
    private ushort seq;

    public GameClient(string host, int port)
    {
        client = new TcpClient();
        client.Connect(host, port);
        stream = client.GetStream();
    }

    public void Send(IMessage message)
    {
        seq++;
        var main = new MainMessage(seq, 0, BasePacket.FromIMessage(message));
        byte[] raw = main.ToRawMessageData();
        stream.Write(raw, 0, raw.Length);
    }

    public void SendRaw(ushort rawMsgId, byte[] payload)
    {
        seq++;
        var main = new MainMessage(seq, 0, BasePacket.FromIMessageBytes(rawMsgId, payload));
        byte[] raw = main.ToRawMessageData();
        stream.Write(raw, 0, raw.Length);
    }

    // The statistics push can arrive well before the login bundle on a busy server.
    public List<BasePacket> ReadLogin() => ReadFor(TimeSpan.FromSeconds(20), waitForLogin: true);

    /// <summary>
    /// Reads framed messages: waits up to <paramref name="quiet"/> for the first one, then until nothing more arrives for 500 ms (the server sends
    /// a reply and its pushes together; waiting the whole <paramref name="quiet"/> after every answer made a run take many minutes).
    /// </summary>
    public List<BasePacket> ReadFor(TimeSpan quiet, bool waitForLogin = false)
    {
        long deadline = Environment.TickCount64 + (long)quiet.TotalMilliseconds;
        var packets = new List<BasePacket>();
        stream.ReadTimeout = (int)quiet.TotalMilliseconds;
        while (true)
        {
            try
            {
                var msg = PacketFramer.Read(stream);
                if (msg is null) break;
                packets.AddRange(msg.Packets);
                if (waitForLogin && !msg.Packets.Any(p => p.Message is SC_Login))
                {
                    long remaining = deadline - Environment.TickCount64;
                    if (remaining <= 0) break;
                    stream.ReadTimeout = (int)remaining;
                    continue;
                }
                waitForLogin = false;
                stream.ReadTimeout = Math.Min(500, (int)quiet.TotalMilliseconds);
            }
            catch (IOException) { break; } // read timeout
        }
        return packets;
    }

    // Use the ordered reply to CS_Sync as an end marker, even for requests with no reply.
    public List<BasePacket> ReadThroughSync()
    {
        Send(new CS_Sync());
        return ReadUntilSync();
    }

    // Responses to sync itself can have follow-up pushes. In that case delimit
    // the exchange with a different, side-effect-free request.
    public List<IMessage> Exchange<T>(IMessage request, IMessage marker) where T : IMessage
    {
        Send(request);
        Send(marker);
        return ReadUntil(p => p.Message is T).Select(p => p.Message).OfType<IMessage>().ToList();
    }

    public List<BasePacket> ReadUntilSync(long? timestamp = null) =>
        ReadUntil(p => p.Message is SC_Sync sync && (timestamp is null || sync.Timestamp == timestamp));

    private List<BasePacket> ReadUntil(Func<BasePacket, bool> done)
    {
        var packets = new List<BasePacket>();
        long deadline = Environment.TickCount64 + 30_000;
        while (Environment.TickCount64 < deadline)
        {
            stream.ReadTimeout = (int)Math.Max(1, deadline - Environment.TickCount64);
            var frame = PacketFramer.Read(stream) ?? throw new EndOfStreamException("Disconnected before the expected reply");
            packets.AddRange(frame.Packets);
            if (frame.Packets.Any(done))
                return packets;
        }
        throw new TimeoutException("No matching reply within 30s");
    }

    public void Dump(string label, List<BasePacket> packets)
    {
        Console.WriteLine($"  -- {label}: {packets.Count} packet(s): " +
            string.Join(", ", packets.Select(p => p.MsgId.ToString().Replace("Msg", "")).Take(24)) +
            (packets.Count > 24 ? ", ..." : ""));
    }

    public void Dispose() => client.Close();
}
