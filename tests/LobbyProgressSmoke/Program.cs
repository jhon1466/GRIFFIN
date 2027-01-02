using Google.Protobuf;
using Griffin.Common.Table;
using Griffin.Common.Proto;
using Griffin.Database.Entities;
using Griffin.Database.Services;
using Griffin.GameServer.Services;
using Griffin.GameServer.Handlers;
using Microsoft.Extensions.Logging.Abstractions;
using System.Reflection;
using System.Text.Json;
using System.Collections.Concurrent;

// Synthetic accounts, isolated inventory and real local tables. No network or database.
if (args.Length != 1 || !File.Exists(Path.Combine(args[0], "Tables", "LobbyLevelExpData.bytes")))
{
    Console.Error.WriteLine("Usage: dotnet run --project tests/LobbyProgressSmoke -- <Resources>");
    Environment.ExitCode = 2;
    return;
}
TableService.ResourceDir = Path.GetFullPath(args[0]);
var tables = new TableService(NullLogger<TableService>.Instance);
var db = new State();
var items = DispatchProxy.Create<IItemService, Stub>();
var money = DispatchProxy.Create<IResourceService, Stub>();
var costs = DispatchProxy.Create<IItemUseService, Stub>();
var accounts = DispatchProxy.Create<IAccountService, Stub>();
var serviceProvider = new Provider();
var rewards = new RewardService(null!, accounts, tables, money, items, null!, null!, db, null!, null!, null!, serviceProvider);
var progress = new LobbyProgressService(tables, db, items, rewards);
serviceProvider.P = progress;
var heat = new LobbyHeatService(tables, db, rewards);
var store = new StoreHandler(tables, money, rewards, costs, items, db, null!);
var paidStore = new StorePayService(tables, db, rewards);
var constructionType = typeof(LobbyProgressService).Assembly.GetType("Griffin.GameServer.Services.LobbyConstruction")!;
object NewBuilding() => Activator.CreateInstance(constructionType, [tables, db, progress, costs, rewards, heat])!;
object build = NewBuilding();
uint uid = 1;
long clock = new DateTimeOffset(2025, 6, 4, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
var messages = new List<IMessage>();
int count = 0;
void Check(bool b, string why)
{
    if (!b)
        throw new Exception($"FAIL {why}, test={count} xp={progress.Get(uid).Exp}");
    count++;
}
void Init(uint u, int xp, int coins = 5000)
{
    uid = u;
    FreshStartOptions.Remember(u, true);
    db.Set<bool?>(u, FreshStartOptions.StateKey, true);
    Stub.Bag[(u, 201)] = xp;
    Stub.Bag[(u, 202)] = coins;
    messages.Clear();
}
SC_LobbyGetBuildInfo Info() => (SC_LobbyGetBuildInfo)constructionType.GetMethod("Build")!.Invoke(build, [uid])!;
HNINDAOJCKP Unlock(string name, uint key, List<IMessage>? own = null)
{
    object[] arguments = name == "Rebuild"
        ? [uid, key, own ?? messages]
        : [uid, key, clock, own ?? messages];
    return (HNINDAOJCKP)constructionType.GetMethod(name)!.Invoke(build, arguments)!;
}
void Cap(int daily = 100, int week = 300, bool first = true)
{
    long day = GameDay.Number(clock);
    db.Set(uid, "lobby.heat", new LobbyHeatService.HeatState
    {
        Day = day,
        Week = day - (day + 3) % 7,
        Today = (uint)daily,
        WeekHeat = (uint)week,
        FirstClaimed = first
    });
}
void Expect(uint lvl, ulong xp)
{
    var p = progress.Get(uid);
    var u = messages.OfType<SC_LobbyUpGrade>().LastOrDefault();
    Check(p.Level == lvl && p.Exp == xp && u != null && u.JLHFICPMAEI == lvl && u.JKGBIKEDACK == xp, "client/server level " + lvl + " xp " + xp);
}
Init(1, 0, 0);
progress.InitializeNew(uid);
progress.InitializeNew(uid);
var initial = Info();
Check(initial.Level == 3 && initial.Exp == 770 && initial.CFOCLIHKKJL.SequenceEqual(new uint[] { 2, 3 }), "baseline");
Check(initial.CPJOGIOCNMM.Count == 8 && initial.CPJOGIOCNMM.Values.Sum(v => v.KICFGBGNDGF.Count) == 10, "starter count");
Check(items.GetBalance(uid, 202) == 10 && items.GetBalance(uid, 1610000) == 360 && items.GetBalance(uid, 1620064) == 1, "starter inventory");
// Check the stable fields of the tutorial handoff without requiring a player trace.
var expectedRooms = new Dictionary<uint, uint[]>
{
    [101] = [10101, 10115, 10122, 10123, 10131],
    [102] = [10204, 10205, 10212, 10226],
    [103] = [],
    [106] = [],
    [109] = [],
    [110] = [],
    [201] = [],
    [202] = [20202]
};
foreach (var (id, parts) in expectedRooms)
    Check(initial.CPJOGIOCNMM.TryGetValue(id, out var room) && room.KICFGBGNDGF.Order().SequenceEqual(parts), "starter room " + id);
Check(initial.KAFLIJKLBKO.DAAAANLMKAA == 166, "starter tutorial state");

// Two short sessions exercise cumulative XP, heat and weekly claims.
Cap(0, 200, false);
messages.AddRange(heat.Add(uid, 99007, clock));
Expect(3, 870);
messages.Clear();
var reply = store.BuyFor(uid, 106107, messages, clock);
Console.WriteLine($"shop 106107 {reply.Code}, exp={progress.Get(uid).Exp}");
Expect(3, 885);
Check(items.GetBalance(uid, 1620119) == 1, "chair acquired");
Check(messages.OfType<SC_UpdateItem>().Any(m => m.ItemId == 1620119 && m.ItemNum == 1), "push item");
messages.AddRange(heat.Add(uid, 99006, clock));
void Event(uint id)
{
    foreach (var (item, n) in TableFields.Map(tables.GetTable<LobbyEventData>().Single(r => TableFields.U(r, 1) == id), 17))
        rewards.Grant(uid, item, (int)n, messages);
    messages.AddRange(heat.Add(uid, 503, clock));
}
Event(30100);
Expect(4, 985);
Check(items.GetBalance(uid, 202) == 90 && progress.Get(uid).ClaimedLevels.Contains(4u), "free level 4");
Check(progress.Claim(uid, [4u, 4u], messages, out _).Count == 0, "reclaim");
Event(31000);
Expect(4, 1085);
Event(31501);
Check(heat.Get(uid, clock).Today == 75, "first heat values");
Check(Unlock("UnlockPart", 10231) == HNINDAOJCKP.None, "open 10231");
Expect(4, 1145);
Check(heat.Get(uid, clock).Today == 95 && items.GetBalance(uid, 202) == 60, "heat +20 and currency -30");
messages.AddRange(heat.Add(uid, 99006, clock)); // A second, different edit fills the daily cap.
Check(heat.Get(uid, clock).Today == 100 && heat.Get(uid, clock).Week == 300, "second edit fills cap");
Check(Unlock("UnlockPart", 20203) == HNINDAOJCKP.None, "open 20203");
Expect(4, 1205);
Check(items.GetBalance(uid, 202) == 30, "coins 30");
Check(Unlock("UnlockPart", 20203) == HNINDAOJCKP.LobbyPartAlreadyUnlocked && items.GetBalance(uid, 202) == 30 && Info().Exp == 1205, "duplicate part");
Check(heat.ClaimWeekly(uid, clock, [2, 3], messages, out _).Count == 2, "weekly");
Expect(5, 1405);
Check(heat.ClaimWeekly(uid, clock, [2, 3], messages, out _).Count == 0, "weekly retry");
Check(items.GetBalance(uid, 202) == 110 && progress.Get(uid).ClaimedLevels.SequenceEqual(new uint[] { 2, 3, 4, 5 }), "level 5 rewards");
var ups = messages.OfType<SC_LobbyUpGrade>().Select(m => m.JKGBIKEDACK).ToList();
var snap = LobbyHeatService.QuestInfo(heat.Get(uid, clock));
Check(snap.PAKHJDKPENP == 300 && snap.LNJNKGNGBAC == 100 &&
      snap.KCABBIEIGCJ[99006] == 2 && snap.KCABBIEIGCJ[99016] == 2 &&
      snap.KCABBIEIGCJ[503] == 3 && snap.KCABBIEIGCJ[99007] == 1,
      "snapshot from next session");
Console.WriteLine("XP replay: 770 870 " + string.Join(' ', ups));
Check(ups.SequenceEqual(new ulong[] { 885, 985, 1085, 1145, 1205, 1305, 1405 }), "all replay upgrades");
build = NewBuilding();
Check(Info().CPJOGIOCNMM[102].KICFGBGNDGF.Contains(10231u) && Info().Exp == 1405, "reload");

// Previously established floor. Reject locked rooms and duplicate clears.
Init(2, 2000, 5000);
Cap();
Check(Info().Level == 6 && Info().Exp == 2000 && Info().CPJOGIOCNMM.Values.Sum(v => v.KICFGBGNDGF.Count) == 10, "preserve 6, no old freebies");
Check(Unlock("UnlockPart", 10131) == HNINDAOJCKP.LobbyPartAlreadyUnlocked, "no starter twice");
Check(Unlock("UnlockRoom", 104) == HNINDAOJCKP.LobbyRoomLocked && Unlock("UnlockPart", 10410) == HNINDAOJCKP.LobbyPartLocked, "locked room");
Check(Unlock("UnlockPart", 10231) == HNINDAOJCKP.None && Unlock("UnlockPart", 20203) == HNINDAOJCKP.None, "both parts");
Expect(7, 2120);
Check(progress.Get(uid).ClaimedLevels.SequenceEqual(new uint[] { 7 }), "new levels only");
Check(Unlock("UnlockRoom", 104) == HNINDAOJCKP.None && Unlock("UnlockRoom", 104) == HNINDAOJCKP.LobbyRoomAlreadyUnlocked, "room once");
Init(3, 2000, 29);
Cap();
Check(Unlock("UnlockPart", 10231) == HNINDAOJCKP.ItemNotEnough && Info().Exp == 2000 && messages.Count == 0, "no money");
Init(4, 2000);
Cap();
int successes = 0;
Parallel.For(0, 12, _ => { if (Unlock("UnlockPart", 10231, new()) == HNINDAOJCKP.None) Interlocked.Increment(ref successes); });
Check(successes == 1 && Info().Exp == 2060 && items.GetBalance(uid, 202) == 4970, "concurrent retries");
db.Set(uid, "lobby.parts", new List<uint> { 10410, 10231, 10101 });
Check(Info().CPJOGIOCNMM.ContainsKey(104) && Unlock("UnlockRoom", 104) == HNINDAOJCKP.LobbyRoomAlreadyUnlocked, "legacy parts");
Init(5, 2000);
Cap(0, 0, false);
Check(Unlock("UnlockPart", 10231) == HNINDAOJCKP.None, "first day heat");
Expect(7, 2160);
Console.WriteLine("Old balance, new level rewards, no funds, reload, concurrent retries PASS");

// All configured parts, including the two that also unlock a bonus item.
Init(6, 40000, 99999);
Cap();
foreach (uint id in new uint[] { 104, 107, 108 })
    Check(Unlock("UnlockRoom", id) == HNINDAOJCKP.None, "room " + id);
var known = Info().CPJOGIOCNMM.Values.SelectMany(v => v.KICFGBGNDGF).ToHashSet();
int charged = 0, newXP = 0;
foreach (var p in tables.GetTable<LobbyPartData>())
{
    var part = TableFields.U(p, 1);
    uint xp = TableFields.U(p, 8);
    var before = Info().Exp;
    int old = items.GetBalance(uid, 202);
    var e = Unlock("UnlockPart", part);
    if (known.Contains(part))
    {
        Check(e == HNINDAOJCKP.LobbyPartAlreadyUnlocked, "starter " + part);
        continue;
    }
    Check(e == HNINDAOJCKP.None, "new part " + part + " " + e);
    Check(Info().Exp == before + xp, "part xp " + part);
    int price = (int)TableFields.Map(p, 6).Where(z => z.Key == 202).Sum(k => k.Value);
    Check(old - price == items.GetBalance(uid, 202), "price " + part);
    Check(Unlock("UnlockPart", part) == HNINDAOJCKP.LobbyPartAlreadyUnlocked && Info().Exp == before + xp, "one-time " + part);
    foreach (var (item, n) in TableFields.Map(p, 12))
        Check(items.GetBalance(uid, item) == n, "extra item " + item);
    if (xp > 0)
        charged++;
    newXP += (int)xp;
}
Check(Info().CPJOGIOCNMM.Values.Sum(v => v.KICFGBGNDGF.Count) == 65 && charged == 54 && newXP == 2320, "parts map");
Console.WriteLine($"All 65 parts, {charged} new XP sources, {newXP} XP");
Init(7, 16000);
var bedroom = tables.GetTable<LobbyBedroomUnlockData>().OrderBy(a => TableFields.U(a, 1)).ToList();
foreach (var b in bedroom) foreach (var (k, q) in TableFields.Map(b, 7)) Stub.Bag[(uid, k)] = 99999;
foreach (var b in bedroom)
{
    uint id = TableFields.U(b, 1);
    var before = Info().Exp;
    var e = Unlock("Rebuild", id);
    Check(e == HNINDAOJCKP.None && Info().Exp == before + TableFields.U(b, 14), "bedroom " + id + " " + e);
    Check(Unlock("Rebuild", id) == HNINDAOJCKP.LobbyBedroomUnlockRepeat, "bedroom single " + id);
}
Check(Info().Exp == 16315, "bedroom total");
// Check all items against the typed table columns where available.
// For combo rows the generated schema disagrees with the numeric wire type.
var catalog = new Dictionary<uint, uint>();
void Read(IEnumerable<IMessage> rows, int col, int val)
{
    foreach (var row in rows)
    {
        uint id = TableFields.U(row, col);
        if (id == 0)
            continue;
        if (row is not LobbyOutfitComboData)
        {
            catalog.Add(id, TableFields.U(row, val));
            continue;
        }
        var data = row.ToByteArray();
        using var input = new CodedInputStream(data);
        uint xp = 0;
        uint tag;
        while ((tag = input.ReadTag()) != 0)
        {
            if (tag == WireFormat.MakeTag(val, WireFormat.WireType.Varint))
                xp = input.ReadUInt32();
            else
                input.SkipLastField();
        }
        catalog.Add(id, xp);
    }
}
Read(tables.GetTable<LobbyFurnitureData>(), 4, 34);
Read(tables.GetTable<LobbyOutfitData>(), 2, 16);
Read(tables.GetTable<LobbyOutfitComboData>(), 2, 14);
Check(catalog.Count == 420 && catalog.Values.Count(v => v > 0) == 332 && catalog.Values.Sum(v => (long)v) == 8067, "catalog");
Init(8, 16000);
Cap();
foreach (var (id, xp) in catalog)
{
    var before = Info().Exp;
    messages.Clear();
    Check(rewards.Grant(uid, id, 1, messages).Granted && Info().Exp == before + xp, "grant " + id + " xp " + xp);
    Check(messages.OfType<SC_LobbyUpGrade>().Count() == (xp > 0 ? 1 : 0), "notify " + id);
    rewards.Grant(uid, id, 2, messages);
    Check(Info().Exp == before + xp, "duplicate " + id);
}
Console.WriteLine("All 420 furniture items, 332 positive XP, 88 zero, 18 bedroom stages PASS");
int paid = 0, regular = 0;
var payData = tables.GetTable<StorePayData>();
foreach (var g in tables.GetTable<StoreGoodData>())
{
    var loot = rewards.ParseRewards(g.Reward);
    uint xp = (uint)loot.Select(p => p.ItemId).Distinct().Sum(i => (long)catalog.GetValueOrDefault(i));
    if (xp == 0)
        continue;
    Init(200 + g.Id, 16000);
    Cap();
    if (g.PriceType == 0)
    {
        var sku = payData.First(p => p.MNAIKLPNEIN == g.Id);
        var order = paidStore.CreateOrder(uid, sku.NDBHJAMGEDF);
        Check(order != null && order.GoodsId == g.Id, "mock order " + g.Id);
        var shipped = paidStore.Confirm(uid, order!.OrderId);
        Check(shipped != null && !shipped.AlreadyDelivered, "mock claim");
        messages.AddRange(shipped!.Messages);
        Check(paidStore.Confirm(uid, order.OrderId)?.AlreadyDelivered == true, "duplicate confirm");
        paid++;
    }
    else
    {
        Stub.Bag[(uid, g.PriceType)] = 99999999;
        var result = store.BuyFor(uid, g.Id, messages, clock);
        Check(result.Code == MANKAOBLPBJ.Types.Code.Normal, "buy " + g.Id + " " + result.Code);
        regular++;
    }
    Check(Shown(messages, 201) == xp, "displayed ambience for " + g.Id);
    Check(Info().Exp == 16000 + xp, "store " + g.Id + " expected " + xp);
    Check(messages.OfType<SC_LobbyUpGrade>().Last().JKGBIKEDACK == 16000 + xp, "live notification " + g.Id);
    if (g.Id is 105001 or 105009)
        Console.WriteLine($"Bundle {g.Id} +{xp}");
}
Console.WriteLine($"offline store inventory: {paid} paid SKU groups, {regular} currency, duplicate delivery and XP PASS");
Check(paid == 33 && regular == 168, "store");

int products = 0, empty = 0;
var supported = new HashSet<uint>();
var goods = tables.GetTable<StoreGoodData>().ToDictionary(g => g.Id);
foreach (var sku in payData)
{
    if (!goods.TryGetValue(sku.MNAIKLPNEIN, out var g))
        continue;
    var ids = rewards.ParseRewards(g.Reward).Select(z => z.ItemId).Distinct().Where(catalog.ContainsKey).ToList();
    if (ids.Count == 0)
        continue;
    uint xp = (uint)ids.Sum(i => (long)catalog[i]);
    Init((uint)(8000000 + products), 16000);
    Cap();
    var order = paidStore.CreateOrder(uid, sku.NDBHJAMGEDF)!;
    Check(order != null && order.GoodsId == g.Id, "catalog product " + g.Id);
    var delivered = paidStore.Confirm(uid, order!.OrderId)!;
    Check(delivered != null && !delivered.AlreadyDelivered && progress.Get(uid).Exp == 16000 + xp && Shown(delivered.Messages, 201) == xp, "full catalog " + g.Id);
    Check(paidStore.Confirm(uid, order.OrderId)?.AlreadyDelivered == true && progress.Get(uid).Exp == 16000 + xp, "repeat confirm " + g.Id);
    supported.Add(g.Id);
    products++;
}
foreach (var g in goods.Values)
{
    var ids = rewards.ParseRewards(g.Reward).Select(z => z.ItemId).Distinct().Where(catalog.ContainsKey).ToList();
    if (g.PriceType == 0 || ids.Count == 0 || ids.Any(i => catalog[i] != 0))
        continue;
    Init(400000 + g.Id, 16000);
    Cap();
    Stub.Bag[(uid, g.PriceType)] = 99999999;
    Check(store.BuyFor(uid, g.Id, messages, clock).Code == MANKAOBLPBJ.Types.Code.Normal &&
          progress.Get(uid).Exp == 16000 && !messages.OfType<SC_LobbyUpGrade>().Any() &&
          Shown(messages, 201) == 0, "zero XP " + g.Id);
    empty++;
}
Check(products == 41 && supported.Count == 36 && empty == 14, "all SKUs including overlaps and zero-XP goods");
Console.WriteLine($"All store variants: {products} product IDs, {supported.Count} distinct groups, {regular + empty} currency paths ({empty} zero XP)");
Init(50, 16000);
// Repeated orders and two bundles with identical contents must not stack XP.
var paidOne = payData.First(x => x.MNAIKLPNEIN == 105009);
var paidTwo = payData.First(x => x.MNAIKLPNEIN == 13565);
foreach (var option in new[] { paidOne, paidTwo })
{
    var order = paidStore.CreateOrder(uid, option.NDBHJAMGEDF)!;
    Check(order != null && paidStore.Confirm(uid, order.OrderId) != null, "overlapping bundle");
}
Check(progress.Get(uid).Exp == 16390, "shared items only award once");
Init(60, 2490);
rewards.Grant(uid, 201, 400, messages);
Check(progress.Get(uid).Level == 9 && progress.Get(uid).Exp == 2900 && progress.Get(uid).ClaimedLevels.SequenceEqual(new uint[] { 8, 9 }), "nested level furniture payout");
Check(items.GetBalance(uid, 1620014) == 1, "reward item");
Init(61, 16000);
var xpItem = catalog.First(i => i.Value == 60).Key;
Parallel.For(0, 8, _ => rewards.Grant(61, xpItem, 1, new()));
Check(progress.Get(61).Exp == 16060, "concurrent first ownership");


uint Shown(IEnumerable<IMessage> items, uint id) => (uint)items.OfType<SC_DropCollect>().SelectMany(m => m.Drops).Where(z => z.ItemId == id).Sum(v => (long)v.ItemNum);

// Two observed purchases on a clean inventory.
Init(70, 1405);
Cap();
Stub.Bag[(uid, 1610000)] = 535;
var seat = store.BuyFor(uid, 106056, messages, clock);
Check(seat.Code == MANKAOBLPBJ.Types.Code.Normal && seat.GoodsId == 106056, "captured currency store");
Expect(5, 1415);
Check(Shown(messages, 201) == 10 && Shown(messages, 1620056) == 1 && items.GetBalance(uid, 1610000) == 435, "chair drop window");
Check(messages.OfType<SC_UpdateItem>().Any(i => i.ItemId == 1620056 && i.ItemNum == 1), "chair inventory");
var product = payData.First(x => x.MNAIKLPNEIN == 121003);
var paidOrder = paidStore.CreateOrder(uid, product.NDBHJAMGEDF)!;
var sent = paidStore.Confirm(uid, paidOrder.OrderId)!;
messages.Clear();
messages.AddRange(sent.Messages);
Expect(5, 1475);
Check(Shown(messages, 201) == 60 && Shown(messages, 1650142) == 1 && items.GetBalance(uid, 1650142) == 1, "paid seat drop window");
Check(messages.OfType<SC_StoreBuy>().Single().GoodsId == 121003 && messages.OfType<SC_StoreHistoryUp>().Single().Id == 121003, "paid response");
Check(messages.OfType<SC_UpdateItem>().Any(i => i.ItemId == 1650142 && i.ItemNum == 1) && messages.OfType<SC_DropCollect>().Count() == 1, "paid item update");
Check(paidStore.Confirm(uid, paidOrder.OrderId)!.Messages.Count == 0 && Info().Exp == 1475, "pay retry");
Console.WriteLine("Two store receipts: 1405 -> 1415 -> 1475, inventory + drop + level + retries PASS");
Init(71, 5650);
Cap(0, 0, false);
Check(Info().Level == 17 && Info().Exp == 5650, "existing floor near the next level");
messages.Clear();
var daily = heat.Add(uid, 99007, clock);
messages.AddRange(daily);
Expect(18, 5750);
Check(Shown(daily, 201) == 100 && Shown(daily, 1610000) == 75, "daily presentation");
Check(daily.OfType<SC_LobbyQuestHeatUpdate>().Select(x => x.IHGKOKKEKDJ).SequenceEqual(new uint[] { 0, 10 }), "daily before and after");
Check(heat.Add(uid, 99007, clock).Count == 0 && Info().Exp == 5750, "no duplicate daily");
foreach (uint id in new uint[] { 99006, 99006, 99016, 99016, 503, 503 })
{
    var updates = heat.Add(uid, id, clock).OfType<SC_LobbyQuestHeatUpdate>().ToArray();
    Check(updates.Length == 1 && updates[0].MODEFLLOFOL == id && updates[0].EKMDGLKBILM == 0, "source id wire field 4");
}
Check(heat.Get(uid, clock).Today == 100, "daily cap");
var atCap = Unlock("UnlockPart", 20203);
Check(atCap == HNINDAOJCKP.None && Info().Exp == 5810 && Shown(messages, 201) == 160, "capped heat still shows part experience");
Check(heat.Get(uid, clock).Counts[99016] == 3, "clear at cap");
var quiz = LobbyHeatService.QuestInfo(heat.Get(uid, clock + 86400));
Check(quiz.PAKHJDKPENP == 100 && quiz.LNJNKGNGBAC == 0 && quiz.KCABBIEIGCJ.Count == 0, "new day preserves week");
var save = typeof(LobbyHandler).GetMethod("SaveScheme", BindingFlags.Static | BindingFlags.NonPublic)!;
var roomScheme = new AFHDBEJPOHJ();
roomScheme.PKDLBOBNCBJ[102] = new AGGNMOGPNDI { PPKDIKDPBIG = { { 10204, 113204 } } };
bool Save() => (bool)save.Invoke(null, new object[] { db, uid, roomScheme })!;
Check(!Save(), "unchanged default");
roomScheme.PKDLBOBNCBJ[101] = new AGGNMOGPNDI { PPKDIKDPBIG = { { 10111, 2094 } } };
Check(Save() && !Save(), "first official scheme changed exactly once");
roomScheme.PKDLBOBNCBJ[101].PPKDIKDPBIG[10111] = 0;
Check(Save() && !Save(), "remove existing furniture only once");
Console.WriteLine("Heat sources, snapshot, stale retries, reset, daily payout and scheme PASS");

// Prefilled inventories are opt-in. Neither normal grants nor retries consume a second credit.
const string pendingKey = "lobby.uncredited-store-furniture.v1";
Init(72, 5650);
Cap();
Stub.Bag[(uid, 1610000)] = 10000;
foreach (var k in catalog.Keys) Stub.Bag[(uid, k)] = 1;
db.Set(uid, pendingKey, new HashSet<uint> { 1620056 });
rewards.Grant(uid, 1620056, 1, messages);
Check(Info().Exp == 5650, "non-shop grants do not spend prefilled credit");
messages.Clear();
Check(store.BuyFor(uid, 106056, messages, clock).Code == MANKAOBLPBJ.Types.Code.Normal && Shown(messages, 201) == 10 && Info().Exp == 5660, "first actual purchase");
Check(!db.Get<HashSet<uint>>(uid, pendingKey)!.Contains(1620056), "credit removed");
Check(rewards.GrantPurchase(uid, 1620056, 1, messages).LobbyExperience == 0 && Info().Exp == 5660, "no repeated credit");
var prePaid = paidStore.CreateOrder(uid, product.NDBHJAMGEDF)!;
var repeatPurchase = paidStore.Confirm(uid, prePaid.OrderId)!;
Check(Shown(repeatPurchase.Messages, 201) == 0 && Info().Exp == 5660, "already compensated paid");
Init(73, 5650);
Cap();
Stub.Bag[(uid, 1650142)] = 1;
db.Set(uid, pendingKey, new HashSet<uint> { 1650142 });
var newPaid = paidStore.CreateOrder(uid, product.NDBHJAMGEDF)!;
var firstPaid = paidStore.Confirm(uid, newPaid.OrderId)!;
Check(Shown(firstPaid.Messages, 201) == 60 && Info().Exp == 5710 && Info().Level == 18, "first paid previously only prefilled");
Check(paidStore.Confirm(uid, newPaid.OrderId)!.Messages.Count == 0 && Info().Exp == 5710, "paid replay");
Init(74, 5650);
Cap();
Stub.Bag[(uid, 1650142)] = 1;
Check(rewards.GrantPurchase(uid, 1650142, 1, messages).LobbyExperience == 0 && Info().Exp == 5650, "untouched regular account");
Init(75, 16000);
Cap();
Stub.Bag[(uid, 1650142)] = 1;
db.Set(uid, pendingKey, new HashSet<uint> { 1650142 });
Parallel.For(0, 10, _ => rewards.GrantPurchase(75, 1650142, 1, new()));
Check(Info().Exp == 16060, "concurrent prefilled credits");
Console.WriteLine("Paid and regular prefilled inventory, compensated overlaps, concurrency and isolation PASS");

Init(76, 5650);
Cap();
var legacyLayout = new AFHDBEJPOHJ();
legacyLayout.PKDLBOBNCBJ[102] = new AGGNMOGPNDI { PPKDIKDPBIG = { { 10204, 113204 }, { 10201, 44 }, { 10202, 45 }, { 10231, 46 } } };
legacyLayout.PKDLBOBNCBJ[101] = new AGGNMOGPNDI { PPKDIKDPBIG = { { 10111, 2094 }, { 10108, 33 } } };
var hide = constructionType.GetMethod("HideLockedSlots", BindingFlags.NonPublic | BindingFlags.Instance)!;
var wire = legacyLayout.Clone();
hide.Invoke(build, [uid, wire]);
Check(wire.PKDLBOBNCBJ[102].PPKDIKDPBIG.Count == 1 && wire.PKDLBOBNCBJ[102].PPKDIKDPBIG[10204] == 113204, "masked both slots without removing starter");
Check(wire.PKDLBOBNCBJ[101].PPKDIKDPBIG.Count == 1 && wire.PKDLBOBNCBJ[101].PPKDIKDPBIG[10111] == 2094, "unconditional slot");
Check(legacyLayout.PKDLBOBNCBJ[102].PPKDIKDPBIG.Count == 4, "saved layout unchanged");
Check(Unlock("UnlockPart", 10231) == HNINDAOJCKP.None && Info().Level == 18 && Info().Exp == 5710, "actual sofa with capped heat");
wire = legacyLayout.Clone();
hide.Invoke(build, [uid, wire]);
Check(wire.PKDLBOBNCBJ[102].PPKDIKDPBIG[10231] == 46, "restored layout after part unlock");
Console.WriteLine("Legacy layout, multi-slot masks, unlock and restore PASS");

// A veteran account keeps every room and part it has always had; a fresh one still has to clean them.
Init(77, 0);
FreshStartOptions.Remember(uid, false);
db.Set<bool?>(uid, FreshStartOptions.StateKey, false);
Check(Info().Level == 49 && new uint[] { 101, 102, 103, 104, 106, 107, 109, 110, 201, 202 }.All(Info().CPJOGIOCNMM.ContainsKey), "veteran rooms stay open");
Check(Info().CPJOGIOCNMM[101].KICFGBGNDGF.Count == 15 && Info().CPJOGIOCNMM[104].KICFGBGNDGF.Count == 2, "veteran parts stay open");
Check(Unlock("UnlockPart", 10231) == HNINDAOJCKP.LobbyPartAlreadyUnlocked && Stub.Bag[(uid, 202)] == 5000, "veteran is not charged again");
wire = legacyLayout.Clone();
hide.Invoke(build, [uid, wire]);
Check(wire.Equals(legacyLayout), "veteran layout fully shown");
Init(78, 5650);
Check(!Info().CPJOGIOCNMM.ContainsKey(104) && Info().CPJOGIOCNMM[101].KICFGBGNDGF.Count == 5, "fresh account unchanged");
Console.WriteLine("Veteran accounts keep their rooms PASS");

Console.WriteLine("PASS " + count);

// Serialize as the store would, so updates cannot leak through shared references.
sealed class State : IAccountStateService
{
    ConcurrentDictionary<(uint, string), string> d = new();
    public T? Get<T>(uint u, string k) => d.TryGetValue((u, k), out var s) ? JsonSerializer.Deserialize<T>(s) : default;
    public void Set<T>(uint u, string k, T v) => d[(u, k)] = JsonSerializer.Serialize(v);
    public bool Delete(uint u, string k) => d.TryRemove((u, k), out _);
}
public class Provider : IServiceProvider
{
    public ILobbyProgressService? P;
    public object? GetService(Type t) => t == typeof(ILobbyProgressService) ? P : null;
}
public class Stub : DispatchProxy
{
    public static ConcurrentDictionary<(uint, uint), int> Bag = new();
    protected override object? Invoke(MethodInfo? m, object?[]? a)
    {
        uint u = (uint)a![0]!;
        switch (m!.Name)
        {
            case "GetByUid":
                return new AccountEntity { Uid = u };
            case "Grant":
                Bag.AddOrUpdate((u, (uint)a[1]!), (int)a[3]!, (_, b) => b + (int)a[3]!);
                return null;
            case "GetBalance":
                return Bag.GetValueOrDefault((u, (uint)a[1]!));
            case "Add":
                return new SC_ResourceUpdate();
            case "Spend":
            case "TrySpend":
            case "CanAfford":
                {
                    var costs = (IReadOnlyDictionary<uint, int>)a[1]!;
                    if (costs.Any(kv => Bag.GetValueOrDefault((u, kv.Key)) < kv.Value))
                        return false;
                    if (m.Name == "CanAfford")
                        return true;
                    var delta = new SC_Items();
                    foreach (var (i, c) in costs)
                        delta.Items[i] = Bag[(u, i)] -= c;
                    if (m.Name == "Spend")
                        ((List<IMessage>)a[2]!).Add(delta);
                    else
                        a[2] = m.DeclaringType == typeof(IResourceService) ? new SC_ResourceUpdate() : delta;
                    return true;
                }
            default:
                throw new Exception(m.Name);
        }
    }
}
