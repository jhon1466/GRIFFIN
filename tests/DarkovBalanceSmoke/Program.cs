using Griffin.Common.Table;
using Griffin.GameServer.Services.Darkov;

// Standalone checks using the same tables as the running server. No database or listener.
if (args.Length != 1 || !File.Exists(Path.Combine(args[0], "Tables", "EsDropItemData.bytes")))
    throw new ArgumentException("Pass the Resources directory as the only argument.");
TableService.ResourceDir = Path.GetFullPath(args[0]);
var rows = RawTables.ById("ItemData");
var es = RawTables.ById("EsItemData");
var profile = new DarkovProfile();
profile.Normalize();
int rolls = 0;
static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}
static bool IsEquipment(uint c) => c / 10000 is 305 or 316 or 319 || c / 1000000 == 306;
int Quality(DItem it) => (int)rows[it.Cfg].U(9);
uint[] single = [3072];
uint[] mixed = [3071, 3072];
int[] bossRed = [0, 0, 0, 10, 35, 70];
int[] maxRed = [0, 0, 0, 20, 55, 90];
int[] supply = [0, 0, 10, 20, 30, 40];
uint[] kinds = [401, 144, 146, 141, 143, 189, 190, 404, 152, 153, 159, 405, 142, 150];
foreach (uint wl in Enumerable.Range(1, 6).Select(x => (uint)x))
{
    profile.WorldLevel = wl;
    for (int risk = 0; risk <= 2; risk++)
    foreach (uint kind in kinds)
    {
        int[] highest = new int[7];
        for (int pick = 0; pick < 100; pick++)
        {
            uint stage = risk switch { 0 => 1001u, 1 => 1002u, _ => 1201u };
            uint rank = kind switch { 405 => 3u, 404 => 2u, _ => 1u };
            var loot = DarkovLoot.Roll(new Percentile(pick), profile, stage, 10001, 4,
                corpse: kind >= 400, kind: kind, worldLevel: wl, dangerLevel: wl * 5 - 2, enemyRank: rank,
                entryCalibers: single).OfType<DItem>().ToList();
            Check(loot.Count >= 2 && loot.All(i => i.Count > 0 && es.ContainsKey(i.Cfg)), $"invalid {wl}/{kind}/{pick}");
            var gear = loot.Where(i => IsEquipment(i.Cfg)).ToList();
            Check(gear.Count(i => Quality(i) >= 5) <= 1, "multiple premium slots");
            highest[gear.Select(Quality).DefaultIfEmpty(0).Max()]++;
            if (kind is 141 or 143 or 189 or 405) Check(gear.Count > 0, "lost guarantee");
            if (kind is 144 or 142 or 150) Check(gear.Count == 0, "gear in supply crate");
            if (kind is 152 or 153)
                Check(loot[0].Cfg / 10000 == 313 && loot[1].Cfg / 1000 == 3072, "vault slots");
            if (kind == 150)
                Check(loot.Count(i => i.Cfg / 10000 == 307) == 2 &&
                    loot.Take(2).All(i => i.Cfg / 1000 == 3072 && i.Count <= es[i.Cfg].U(5)), "single caliber");
            rolls++;
        }
        Check(highest.All(n => n % 5 == 0), $"unexpected equipment band at {wl}/{risk}/{kind}");
        if (kind == 405)
        {
            int expected = bossRed[wl - 1] + risk * (maxRed[wl - 1] - bossRed[wl - 1]) / 2;
            Check(highest[6] == expected, $"boss WL{wl}/risk{risk} {highest[6]} != {expected}");
        }
    }

    // A fixed seed also exercises the unforced category and material draws.
    int bundles = 0, same = 0;
    var rng = new Random(730 + (int)wl);
    for (int i = 0; i < 2000; i++)
    {
        var ammo = DarkovLoot.Roll(rng, profile, 1001, 10001, 4, kind: 150, worldLevel: wl, entryCalibers: mixed);
        if (ammo[1]?.Cfg / 1000 == 3071) same++;
        var box = DarkovLoot.Roll(rng, profile, 1001, 10001, 2, kind: 142, worldLevel: wl, entryCalibers: mixed);
        if (box[^2]?.Cfg == 3022003 && box[^2]?.Count == 30 && box[^1]?.Cfg == 3021903 && box[^1]?.Count == 1)
            bundles++;
    }
    int[] expectedRepeat = [0, 0, 50, 60, 70, 75];
    Check(Math.Abs(same / 20.0 - expectedRepeat[wl - 1]) < 5, "caliber odds");
    Check(Math.Abs(bundles / 20.0 - supply[wl - 1]) < 5, "material odds");
}
var starter = DarkovLoot.Roll(new Random(1), profile, 1001, 10001, 2, kind: 109, worldLevel: 6, entryCalibers: single);
Check(starter[0]?.Cfg == 3071001 && starter[1]?.Cfg == 3072001, "fixed starter loot changed");
var pair = DarkovLoot.Roll(new Random(2), profile, 1001, 10001, 2, kind: 150, worldLevel: 2, entryCalibers: mixed);
Check(pair[0]?.Cfg / 1000 == 3071 && pair[1]?.Cfg / 1000 == 3072, "early mixed calibers");

var room = new DarkovRoom(1, 1001, new DarkovProfile { WorldLevel = 6 }, 0, new Random(4));
room.Start();
var loaded = room.Loaded(50000);
var unit = room.World.Units.First(u => u.Enemy && u.Cfg == 611001);

static IEnumerable<PbMsg> Components(List<(ushort, byte[])> packets, int field) =>
    packets.Where(p => p.Item1 == 26015).Select(p => PbMsg.Parse(p.Item2).Msg(2))
        .OfType<PbMsg>().SelectMany(m => m.Msgs(2)).SelectMany(m => m.Msgs(field));

static long Stat(IEnumerable<PbMsg> attributes, uint id) =>
    attributes.Last(m => m.U(1) == id).I(2);

List<(ushort, byte[])> Attack(uint frame, bool skill)
{
    var hit = skill
        ? new PbW().M(16, new PbW().V(1, 1).M(4, new PbW().V(1, 1001).V(2, 999999)))
        : new PbW().M(12, new PbW().V(2, 1001).V(3, 999999).M(6, new PbW().V(1, 1023).S(2, -900)));
    var op = new PbW().M(10, new PbW().M(1, new PbW().V(1, unit.Id).M(3, hit)));
    return room.Ops(PbMsg.Parse(new PbW().V(2, frame).M(1, op).ToArray()));
}

var player = Components(loaded, 6).SelectMany(m => m.Msgs(1)).ToList();
long hp = Stat(player, 1001), maxHp = Stat(player, 3001);
long shield = Stat(player, 1023);
var enemy = Components(loaded, 11).First(m => m.U(1) == unit.Id);
long enemyHp = Stat(enemy.Msgs(3), 3001);
Check(enemyHp > 0 && enemyHp <= 33192 && Stat(enemy.Msgs(3), 1001) == enemyHp, "spawn health");
uint tick = room.Frame + 1;
var first = Components(Attack(tick, false), 6).SelectMany(m => m.Msgs(1)).ToList();
long lost = hp - Stat(first, 1001);
Check(lost == (long)(maxHp * 0.0334m * 0.65m), "bullet ceiling");
Check(shield - Stat(first, 1023) == 57, "shield ceiling");
var burst = Components(Attack(tick, true), 6).SelectMany(m => m.Msgs(1));
Check(hp - Stat(burst, 1001) == maxHp / 5, "skill and bullet must share the window");
var reset = Components(Attack(tick + 20, true), 6).SelectMany(m => m.Msgs(1));
Check(hp - Stat(reset, 1001) == 2 * (maxHp / 5), "window expiry");
Check(!room.Finished, "unexpected death");

RecoveryTests.Run();
SwitchTests.Run();
Console.WriteLine($"Passed {rolls} stratified loot draws, material and room checks.");

// The first percentile draw chooses the entire container's equipment band.
sealed class Percentile(int value) : Random(value + 73)
{
    private bool first = true;
    public override int Next(int maxValue)
    {
        if (first && maxValue == 100)
        {
            first = false;
            return value;
        }
        return base.Next(maxValue);
    }
}
