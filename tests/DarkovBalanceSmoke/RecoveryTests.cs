using Griffin.GameServer.Services.Darkov;
using Packets = System.Collections.Generic.List<(ushort, byte[])>;

internal static class RecoveryTests
{
    private static void Check(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException(description);
    }

    private static IEnumerable<PbMsg> Parts(Packets packets, int field) =>
        packets.Where(p => p.Item1 == DarkovRoom.MsgUpdate)
            .Select(p => PbMsg.Parse(p.Item2).Msg(2)).OfType<PbMsg>()
            .SelectMany(delta => delta.Msgs(2)).SelectMany(component => component.Msgs(field));

    private static PbMsg? Timer(Packets packets, uint buff) =>
        Parts(packets, 17).SelectMany(m => m.Msgs(13)).FirstOrDefault(b => b.U(1) == buff)?.Msg(3);

    private static bool Removed(Packets packets, uint buff) =>
        Parts(packets, 18).Any(p => p.Nums(1).Contains((ulong)buff));

    private static bool Sent(Packets packets, uint id, long value) =>
        Parts(packets, 6).SelectMany(m => m.Msgs(1)).Any(a => a.U(1) == id && a.I(2) == value);

    private static Packets Hit(DarkovRoom room, uint at, uint amount)
    {
        // Synthetic damage outside the enemy scaling curve. Test the passive itself.
        var hit = new PbW().M(12, new PbW().V(2, 1001).V(3, amount));
        var op = new PbW().M(10, new PbW().M(1, new PbW().V(1, 7).M(3, hit)));
        return room.Ops(PbMsg.Parse(new PbW().M(1, op).V(2, at).ToArray()));
    }

    public static void Run()
    {
        var profile = DarkovProfiles.Starter();
        profile.LastDeathStage = 1001;
        profile.LastDeathPos = [12000, 300, 14000];
        var (beacon, cost) = DarkovCorpseDeploy.Cost;
        profile.LastDeathLoot = [new DItem { Cfg = beacon, Count = 1, Uid = profile.NewUid() }];
        profile.Ammo[beacon] = cost;
        var now = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.FromHours(8))
            .Add(DarkovCorpseDeploy.ResetTime);

        Check(DarkovCorpseDeploy.IsRecoveryRequest(profile, 1001, 0)
            && !DarkovCorpseDeploy.IsRecoveryRequest(profile, 1001, 10010001)
            && !DarkovCorpseDeploy.IsRecoveryRequest(profile, 1002, 0), "recovery routing");
        for (uint i = 0; i < DarkovCorpseDeploy.FreePerDay; i++)
        {
            Check(DarkovCorpseDeploy.TryUse(profile, 1001, now, out bool paid) && !paid
                && profile.Ammo[beacon] == cost, "free deployment");
            profile = DarkovProfiles.Clone(profile);
        }
        Check(DarkovCorpseDeploy.TryUse(profile, 1001, now, out bool charged) && charged
            && profile.Ammo[beacon] == 0, "beacon cost");
        Check(!DarkovCorpseDeploy.TryUse(profile, 1001, now, out _) && profile.LastDeathLoot.Count == 1,
            "failed recovery must preserve the bag");
        Check(DarkovCorpseDeploy.FreeLeft(profile, now.AddDays(1).AddSeconds(-1)) == 0
            && DarkovCorpseDeploy.FreeLeft(profile, now.AddDays(1)) == DarkovCorpseDeploy.FreePerDay,
            "daily reset boundary");

        var normal = new DarkovRoom(2, 1001, DarkovProfiles.Clone(profile), 10010001, new Random(9));
        uint arrival = DarkovCorpseDeploy.ArrivalBuff;
        Check(!normal.CorpseDeploy && Timer(normal.Loaded(1_000_000), arrival) == null, "normal entry");
        normal.Abandon();
        Check(normal.Finished && !normal.Suspended, "explicit abandonment");

        var room = new DarkovRoom(3, 1001, profile, 0, new Random(9), corpseDeploy: true);
        var pos = PbMsg.Parse(room.March("localhost")[0].Item2).Msg(1)?.Msg(11);
        Check(room.CorpseDeploy && pos?.I(4) == 12000 && pos.I(5) == 300 && pos.I(6) == 14000,
            "deployment coordinates");
        var start = room.Loaded(1_000_000);
        Check(Timer(start, arrival)?.U(2) == DarkovCorpseDeploy.ArrivalBuffMs
            && Sent(start, 8021, 1) && Sent(start, 8027, 7) && Sent(start, 8008, 1)
            && !Sent(start, 8007, 1), "camouflage, aggro and targeting flags");

        uint frame = room.Frame;
        room.Suspend();
        room.Suspend();
        Hit(room, frame + 10, 999999);
        room.Loaded(1_001_000);
        var lobby = PbMsg.Parse(DarkovWire.Info(profile, room.RoomId, room.Stage, room.SquadHeroIds, room.Suspended)).Msg(1);
        Check(room.Suspended && !room.Finished && room.Frame == frame && lobby?.U(4) == 3
            && lobby.U(1) == room.RoomId, "suspended room must ignore late packets");
        var resume = PbMsg.Parse(room.March("localhost", isReconnect: true)[0].Item2);
        Check(resume.U(6) == 2 && resume.Msg(1)?.U(1) == room.RoomId && resume.Msg(1)?.Msg(11) == null,
            "resume must reuse the room without redeployment");
        var reloaded = room.Loaded(1_003_000);
        var shield = Timer(reloaded, 100009);
        var camo = Timer(reloaded, arrival);
        Check(!room.Suspended && !room.Finished && shield?.U(2) == 3000 && camo?.U(2) > 0
            && camo.U(2) < DarkovCorpseDeploy.ArrivalBuffMs, "resume must preserve remaining camouflage");
        var shieldEnd = room.Ops(PbMsg.Parse(new PbW().V(2, shield!.U(5)).ToArray()));
        Check(Removed(shieldEnd, 100009) && !Removed(shieldEnd, arrival)
            && !Sent(shieldEnd, 8008, 0), "resume shield ended before camouflage");
        var camoEnd = room.Ops(PbMsg.Parse(new PbW().V(2, camo!.U(5)).ToArray()));
        Check(Removed(camoEnd, arrival) && Sent(camoEnd, 8021, 0) && Sent(camoEnd, 8027, 0)
            && Sent(camoEnd, 8008, 0), "camouflage cleanup");

        var talent = DarkovProfiles.Starter();
        talent.SeasonTalents[2030401] = 1;
        talent.SeasonTalents[2030101] = 1;
        var combat = new DarkovRoom(4, 1001, talent, 0, new Random(46));
        var initial = combat.Loaded(1_000_000);
        long max = Parts(initial, 6).SelectMany(p => p.Msgs(1)).Last(p => p.U(1) == 3001).I(2);
        var lethal = Hit(combat, combat.Frame + 3, (uint)max + 1000);
        var fatalShield = Timer(lethal, 320030202);
        // 20% base healing, multiplied by the starter squad's +10% recovery.
        Check(!combat.Finished && Sent(lethal, 1001, max * 22 / 100) && Removed(lethal, 320030201)
            && fatalShield?.U(2) == 3000 && Timer(lethal, 100009) == null, "fatal hit recovery");
        uint until = (uint)fatalShield!.U(5);
        Hit(combat, until - 1, (uint)max);
        Check(!combat.Finished, "fatal hit shield duration");
        Hit(combat, until + 1, (uint)max);
        Check(combat.Finished, "one use per raid");
        Console.WriteLine("Passed recovery, temporary leave, camouflage and fatal-hit checks.");
    }
}
