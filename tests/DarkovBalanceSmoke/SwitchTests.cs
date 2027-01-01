using System.Reflection;
using Griffin.GameServer.Services.Darkov;
using Packets = System.Collections.Generic.List<(ushort, byte[])>;

static class SwitchTests
{
    const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    static object? Get(DarkovRoom r, string n) => typeof(DarkovRoom).GetField(n, F)!.GetValue(r);
    static void Set(DarkovRoom r, string n, object v) => typeof(DarkovRoom).GetField(n, F)!.SetValue(r, v);
    static long Attr(DarkovRoom r, uint id) => (long)typeof(DarkovRoom).GetMethod("PlayerAttr", F)!.Invoke(r, [id])!;
    static Packets Tick(DarkovRoom r, uint delta = 1, PbW? op = null)
    {
        var q = new PbW().V(2, r.Frame + delta);
        if (op != null) q.M(1, op);
        return r.Ops(PbMsg.Parse(q.ToArray()));
    }
    static IEnumerable<PbMsg> Comps(Packets p, int id) => p.Where(x => x.Item1 == 26015)
        .SelectMany(x => PbMsg.Parse(x.Item2).Msg(2)!.Msgs(2)).SelectMany(c => c.Msgs(id));
    static bool Cam(Packets p) => Comps(p, 17).SelectMany(c => c.Msgs(13)).Any(b => b.U(1) == 100027);
    static bool Lost(Packets p) => Comps(p, 18).Any(c => c.Nums(1).Contains(100027UL));
    static PbW Event(uint actor, PbW e) => new PbW().M(10, new PbW().M(1, new PbW().V(1, actor).M(3, e)));
    static PbW Hurt(uint actor, uint target, long amt, bool skill = false) =>
       Event(actor, skill ? new PbW().M(16, new PbW().V(1, 6141011).M(4, new PbW().V(1, target).S(2, amt))) :
        new PbW().M(12, new PbW().V(2, target).S(3, amt)));
    static DarkovRoom Room(uint uid, uint stage, uint wl, bool recovery = false)
    {
        var p = DarkovProfiles.Starter();
        p.WorldLevel = wl;
        p.Formation = [1009, 1056, 1017];
        if (recovery)
        {
            p.LastDeathStage = stage; p.LastDeathPos = [12000, 300, 14000];
            p.LastDeathLoot = [new DItem { Cfg = 3041004, Uid = 345, Count = 1 }];
        }
        return new DarkovRoom(DarkovRooms.NewRoomId(), stage, p, 0, new Random(132), corpseDeploy: recovery) { Uid = uid };
    }
    static Dictionary<uint, long> Player(DarkovRoom r) => (Dictionary<uint, long>)Get(r, "attrs")!;
    static List<DHero> Squad(DarkovRoom r) => (List<DHero>)Get(r, "roomHeroes")!;
    static PbW Shoot() => Event(1001, new PbW().V(11, 1));
    static PbW Move(uint state) => new PbW().M(10, new PbW().M(10, new PbW().V(2, 1001).V(4, state)));
    static PbW Switch(uint id) => new PbW().M(2, new PbW().Packed(1, [(ulong)id]));
    static ulong[] Counts(Packets ps, uint hid) => Comps(ps, 16).SelectMany(c => c.Msgs(1))
        .Where(x => x.U(1) == hid).Select(x => x.Msg(2)?.U(3) ?? 0UL).ToArray();
    static ulong Capacity(Packets ps, uint hid) => Comps(ps, 12)
        .Where(x => x.U(1) == hid).SelectMany(x => x.Msgs(2)).Where(x => x.U(1) == 7004).Select(x => x.U(2)).FirstOrDefault();
    public static void Run()
    {
        void Test(string name, bool ok, string info = "")
        {
            if (!ok) throw new InvalidOperationException($"GM switch {name} {info}");
        }
        var old = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        var root = Path.Combine(Path.GetTempPath(), "six-" + Guid.NewGuid().ToString("N"));
        string dir = Path.Combine(root, "GriffinServer", "darkov-story");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "77.mode");
        Environment.SetEnvironmentVariable("LOCALAPPDATA", root);
        try
        {
            void Config(int code) => File.WriteAllText(file, $"F{code:00}");
            Packets SetFlags(DarkovRoom r, int code)
            {
                Config(code); Set(r, "nextStoryRead", 0L); return Tick(r);
            }
            Config(2);
            var overlap = Room(77, 1001, 3, recovery: true);
            overlap.Loaded(1_000_000);
            var restored = SetFlags(overlap, 0);
            Test("GM off preserves recovery camouflage", Cam(restored) && !Lost(restored)
                && Attr(overlap, 8021) == 1 && Attr(overlap, 8007) == 0);
            var r = Room(77, 1001, 3);
            r.Loaded(1000000);
            var hp = Attr(r, 1001);
            var inv = SetFlags(r, 1);
            Tick(r, 1, Hurt(2022, 1001, 100));
            Test("immune only is visible, targetable", Attr(r, 1001) == hp && !Cam(inv) && Attr(r, 8021) == 0 && Attr(r, 8027) == 0 && Attr(r, 8008) == 0 && Attr(r, 8007) == 1);
            var stealth = SetFlags(r, 2);
            Tick(r, 1, Hurt(2022, 1001, 100, true));
            Test("stealth only, damage still applies", Cam(stealth) && Attr(r, 1001) == hp - 100 && Attr(r, 8007) == 0 && Attr(r, 8027) == 7 && Attr(r, 8008) == 1 && Attr(r, 8021) == 1);
            var overlay = SetFlags(r, 3);
            Test("add immunity does not restart cloak", !Cam(overlay) && !Lost(overlay) && Attr(r, 8007) == 1 && Attr(r, 8021) == 1);
            var kill = SetFlags(r, 4);
            var foe = r.Units.Values.First(x => x.Enemy);
            r.AdoptAttrs(foe.Id, new Dictionary<uint, long> { { 1001, 50000 }, { 3001, 50000 }, { 8007, 0 } });
            Tick(r, 1, Hurt(1001, foe.Id, 1)); Tick(r, 1, Hurt(2022, 1001, 100));
            Test("KO only has no protection", Lost(kill) && r.Kills == 1 && Attr(r, 1001) == hp - 200 && Attr(r, 8007) == 0 && Attr(r, 8027) == 0);
            Config(0);
            var gun = Room(77, 1001, 3);
            var h = Squad(gun).Single(x => x.HeroId == 1017);
            var other = Squad(gun).Single(x => x.HeroId == 1009);
            foreach (var hero in new[] { h, other })
            {
                hero.WeaponCfg = 1010170; hero.WeaponLevel = 1; hero.Magazine!.Count = 1; hero.AmmoCfg = hero.Magazine.Cfg = 3071001;
                hero.Attachments = [null, null, null, null];
            }
            other.Attachments[0] = new DItem { Cfg = 306201025, Uid = 555, Count = 1 };
            other.Magazine!.Count = 0;
            var load = gun.Loaded(1000000); Tick(gun, 1, Switch(1017));
            Test("capacity from weapon and extended magazine", Capacity(load, 1017) == 30 && Capacity(load, 1009) == 48, $"base={Capacity(load, 1017)} extended={Capacity(load, 1009)}");
            var lockOn = SetFlags(gun, 8);
            Test("enabling fills partial and empty magazines instantly", Counts(lockOn, 1017).SequenceEqual([30UL]) && Counts(lockOn, 1009).SequenceEqual([48UL]));
            var before = gun.Profile.Bag.Select(x => (x?.Uid, x?.Cfg, x?.Count)).ToList();
            uint durability = h.WeaponDurCur;
            var burst = Enumerable.Range(0, 100).Select(_ => Counts(Tick(gun, 1, Shoot()), 1017)).ToList();
            Test("100 shots, every response exactly 30 of 30", burst.All(x => x.SequenceEqual([30UL])) && h.Magazine!.Count == 1 && durability > h.WeaponDurCur);
            Test("no hidden health or aggro modifiers", Attr(gun, 8027) == 0 && Attr(gun, 8007) == 0);
            var reload = Tick(gun, 1, new PbW().M(13, new PbW().Packed(1, [1017, 3071001, 29])));
            Test("reload does not consume reserve ammo", Counts(reload, 1017).SequenceEqual([30UL]) && !Comps(reload, 3).Any() && before.SequenceEqual(gun.Profile.Bag.Select(x => (x?.Uid, x?.Cfg, x?.Count))));
            var next = Tick(gun, 1, Switch(1009));
            Test("switch gun and fire from empty real mag", Counts(next, 1009).SequenceEqual([48UL]) && Counts(Tick(gun, 1, Shoot()), 1009).SequenceEqual([48UL]));
            var join = gun.Loaded(1003000);
            Test("full after reconnect", Counts(join, 1009).SequenceEqual([48UL]) && Counts(join, 1017).SequenceEqual([30UL]));
            var lockOff = SetFlags(gun, 0);
            Test("disable restores real rounds without creating ammo", Counts(lockOff, 1009).SequenceEqual([0UL]) && Counts(lockOff, 1017).SequenceEqual([1UL]) && other.Magazine.Count == 0);
            Tick(gun, 1, Switch(1017));
            Test("normal firing consumes rounds", Counts(Tick(gun, 1, Shoot()), 1017).SequenceEqual([0UL]));
            Config(8);
            var entry = Room(77, 1001, 3); var startHero = Squad(entry)[0]; startHero.Magazine!.Count = 1;
            var start = entry.Start();
            var firstEntry = PbMsg.Parse(start[0].Item2).Msg(1)!.Msg(5)!.Msg(2)!.Msgs(2).First();
            var begin = entry.Loaded(1000000);
            Test("start loadout agrees with weapon before first shot", firstEntry.Msg(9)?.U(3) == Capacity(begin, startHero.HeroId) && startHero.Magazine.Count == 1);
            var run = Room(77, 1001, 3); Config(0); run.Loaded(1000000);
            var stats = Player(run);
            long max = stats[5001]; stats[1002] = 0; Set(run, "staminaExhausted", true);
            var heat = SetFlags(run, 16);
            Test("stamina switch restores exhausted player", stats[1002] == max && !(bool)Get(run, "staminaExhausted")! && Attr(run, 5033) == 0 && Attr(run, 5034) == 0 && Attr(run, 8017) != 0 && Comps(heat, 6).Any());
            bool ok = true;
            for (int i = 0; i < 1200; i++)
            {
                Tick(run, 1, Move(i % 60 == 0 ? 3u : 2u));
                ok &= stats[1002] == max;
            }
            Test("60 seconds sprint and 20 rolls", ok && Attr(run, 8007) == 0 && Attr(run, 8021) == 0);
            SetFlags(run, 0); Tick(run, 1, Move(2)); Tick(run, 1, Move(2));
            Test("unlimited stamina off resumes spending", stats[1002] < max && Attr(run, 8017) == 0);
            var pack = Room(77, 1001, 3);
            pack.Profile.SeasonTalents[2030801] = 1;
            pack.Profile.Bag[0] = new DItem { Cfg = 3071001, Uid = 978, Count = 90 };
            Player(pack)[6001] = 1;
            var initial = pack.Loaded(1000000); var speed = Attr(pack, 5030); var bonus = Attr(pack, 4002);
            Test("overloaded baseline", (uint)Get(pack, "activeWeightBuff")! != 0 && (ulong)Get(pack, "activeWeightLevel")! > 0);
            var light = SetFlags(pack, 32);
            Test("weight slowdown removed but heavy talent retained", Attr(pack, 5030) > speed && (uint)Get(pack, "activeWeightBuff")! == 0 &&
                (ulong)Get(pack, "activeWeightLevel")! == 0 && (uint)Get(pack, "activeWeightBonusBuff")! == 100008 && Attr(pack, 4002) == bonus && Comps(light, 18).Any());
            SetFlags(pack, 0);
            Test("normal weight penalty restored", Attr(pack, 5030) == speed && pack.Profile.Bag[0]?.Count == 90);
            bool all = true;
            for (int i = 0; i < 64; i++)
            {
                int code = i ^ (i >> 1); SetFlags(pack, code);
                bool On(int bit) => (code & bit) != 0;
                all &= Convert.ToInt32(Get(pack, "storyMode")) == code && (Attr(pack, 8007) != 0) == On(1) &&
                    (Attr(pack, 8021) != 0) == On(2) && (Attr(pack, 8027) != 0) == On(2) &&
                    ((uint)Get(pack, "activeWeightBuff")! == 0) == On(32) && (Attr(pack, 8017) != 0) == On(16)
                    && (bool)typeof(DarkovRoom).GetProperty("FullMagazine", F)!.GetValue(pack)! == On(8);
            }
            Test("64 independent flag snapshots", all);
            File.WriteAllText(file, "F64"); Set(pack, "nextStoryRead", 0L); Tick(pack);
            Test("out of range fails closed", Convert.ToInt32(Get(pack, "storyMode")) == 0);
            Console.WriteLine("Passed all 64 GM combinations, live updates, magazine, stamina and load checks.");
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", old);
            if (File.Exists(file)) File.Delete(file);
            Directory.Delete(dir); Directory.Delete(Path.GetDirectoryName(dir)!); Directory.Delete(root);
        }
    }
}
