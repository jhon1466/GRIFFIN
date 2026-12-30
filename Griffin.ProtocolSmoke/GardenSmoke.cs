using Google.Protobuf;
using Griffin.Common.Proto;

namespace Griffin.ProtocolSmoke;

// Disposable accounts only. /timewarp changes this connection's clock, never the host clock.
internal sealed class GardenSmoke(GameClient client, Action<string, bool, string> check)
{
    private const uint Id = 1001;
    private const long Reset = 1799614800; // 05:00 in China.
    private const CommonQuestCounters.Types.Type Type = CommonQuestCounters.Types.Type.LobbyPlant;
    private static readonly CS_LobbyPlantWater Water = new() { JJGNOPPPPIB = Id };
    private static readonly CS_LobbyPlantNew Sow = new() { JJGNOPPPPIB = Id };
    private static readonly CS_LobbyPlantDig Dig = new() { JJGNOPPPPIB = Id };
    private static readonly CS_LobbyPlantPick Pick = new() { JJGNOPPPPIB = Id };
    private static readonly CS_LobbyPlantAcce Feed = new() { JJGNOPPPPIB = Id };
    private static readonly CS_LobbyPlantRescue Revive = new() { JJGNOPPPPIB = Id };

    private List<IMessage> Ask(IMessage request) => client.Exchange<SC_Sync>(request, new CS_Sync());

    private bool clockReady;

    private void At(int day, int offset = 0)
    {
        if (!clockReady)
        {
            Ask(new CS_Chat { Uid = 1, Message = "/lang en" });
            clockReady = true;
        }
        long stamp = Reset + day * 86400L + offset;
        client.Send(new CS_Chat { Uid = 1, Message = $"/timewarp {stamp}" });
        client.ReadUntilSync(stamp);
    }

    private static bool Denied(List<IMessage> reply) => reply.Any(x => x is SC_ReportError)
        && !reply.Any(x => x is SC_Items or SC_ResourceUpdate or SC_DropCollect or SC_LobbyQuestHeatUpdate
            or SC_LobbyPlantNew or SC_LobbyPlantWater or SC_LobbyPlantAcce or SC_LobbyPlantPick or SC_LobbyPlantRescue);
    private FOMLKMNAKEC Info() => Ask(new CS_LobbyPlantInfo()).OfType<SC_LobbyPlantInfo>().Single().Info;
    private CommonQuestCounters Panel() => Ask(new CS_QuestCount()).OfType<SC_QuestCount>().Single().Quest.Counters.Single(q => q.Type == Type);
    private void Verify(string name, bool ok) => check("garden: " + name, ok, "");

    // Requires at least one unit of item 1610002.
    public void Cycle()
    {
        At(0, -1);
        Verify("invalid seed", Denied(Ask(new CS_LobbyPlantNew { JJGNOPPPPIB = uint.MaxValue })));
        Verify("sow at 04:59:59", Ask(Sow).OfType<SC_LobbyPlantNew>().Single().Info is { Exp: 0, NCINIEDEDFG: 1, APCCCCBNAJC: false });
        Verify("occupied pot", Denied(Ask(Sow)));
        Verify("wrong plant", Denied(Ask(new CS_LobbyPlantWater { JJGNOPPPPIB = Id + 1 })));
        Verify("good growth costs no fertilizer", Denied(Ask(Feed)));
        Verify("water does not award instant growth", Ask(Water).Any(x => x is SC_LobbyPlantWater) && Info() is { Exp: 0, APCCCCBNAJC: true });
        Verify("duplicate has no side effects", Denied(Ask(Water)));
        At(0);
        Verify("05:00 adds four once", Info() is { Exp: 4, NCINIEDEDFG: 2, APCCCCBNAJC: false } && Info().Exp == 4);
        At(2);
        Verify("missed days reduce speed", Info() is { Exp: 11, NPJLLHJBFBP: 2, NCINIEDEDFG: 4 });
        Verify("fertilizer cannot exceed the gap", Ask(Feed).Any(x => x is SC_LobbyPlantAcce { Exp: 12, NPJLLHJBFBP: 3 }) && Denied(Ask(Feed)));
        Verify("watering restores speed", Ask(Water).Any(x => x is SC_LobbyPlantWater { NPJLLHJBFBP: 4 }));
        Verify("not ready", Denied(Ask(Pick)));
        Verify("dig, replant and water", Ask(Dig).Any(x => x is SC_LobbyPlantDig) && Ask(Sow).Any(x => x is SC_LobbyPlantNew)
            && Ask(Water).Any(x => x is SC_LobbyPlantWater));
        Verify("replant cannot farm days", Panel().JGOJBNHMJJH[1] == 2);
        var replies = Ask(new CS_QuestCount());
        var counters = replies.OfType<SC_QuestCount>().Single().Quest.Counters;
        var daily = counters.Single(q => q.Type == CommonQuestCounters.Types.Type.Daily);
        Verify("watering also completes the daily order", daily.JGOJBNHMJJH[13u] == 1);
        const CommonQuestCounters.Types.Type examine = CommonQuestCounters.Types.Type.GunExamine;
        int section = replies.FindIndex(m => m is SC_CountSection c && c.Counters.Any(x => x.Type == examine));
        Verify("control room assessments still precede the shared quest panel",
            section >= 0 && section < replies.FindIndex(m => m is SC_QuestCount)
            && counters.Count(c => c.Type == examine) == 1 && counters.Count(c => c.Type == Type) == 1);
    }

    // Seed the configured revive cost twice and provide two units of 1610002.
    public void Wilt()
    {
        At(0);
        Ask(Sow);
        Ask(Water);
        At(12, -1);
        Verify("withered since day five", Info() is { Exp: 14, GILBGLLFNEK: true, NPJLLHJBFBP: 0 });
        Verify("dead plant rejects care", Denied(Ask(Water)) && Denied(Ask(Feed)) && Denied(Ask(Pick)));
        Verify("one second before expiry", Ask(Revive).Any(x => x is SC_LobbyPlantRescue { NPJLLHJBFBP: 1 }));
        Verify("fertilizer adds at most ten", Ask(Feed).Any(x => x is SC_LobbyPlantAcce { Exp: 24, NPJLLHJBFBP: 2 }));
        At(13);
        Verify("cannot revive the same flower twice", Info().GILBGLLFNEK && Denied(Ask(Revive)));
        Ask(Dig);
        Ask(Sow);
        Ask(Water);
        At(25);
        Verify("exactly seven days after withering", Denied(Ask(Revive)) && Info().GILBGLLFNEK);
    }

    private void Harvest(uint flower)
    {
        var reply = Ask(Pick);
        Verify("harvest notification", reply.OfType<SC_DropCollect>().SingleOrDefault()?.Drops is [{ ItemId: var id, ItemNum: 1 }]
            && id == flower && reply.FindIndex(x => x is SC_DropCollect) < reply.FindIndex(x => x is SC_LobbyPlantPick));
        Verify("harvest once", Denied(Ask(Pick)));
    }

    public void Milestones(bool reconnect)
    {
        var single = new CS_CommonQuestTakeReward { Type = Type, QuestId = { 1u, 1u, 2u } };
        var batch = new CS_MultiQuestTypeTakeReward { Types_ = { Type, Type } };
        static bool Paid(List<IMessage> list) => list.Any(x => x is SC_DropCollect or SC_CommonQuestTakeReward or SC_Items or SC_ResourceUpdate);
        if (!reconnect)
        {
            Verify("no early payout", !Paid(Ask(single)) && !Paid(Ask(batch)));
            for (int day = 0; day < 60; day++)
            {
                At(day);
                if (day is 23 or 46)
                {
                    Verify("full bloom survives reset", Info().Exp == 90);
                    Harvest(1690201);
                }
                if (day % 23 == 0)
                    Verify("plant next seed", Ask(Sow).Any(x => x is SC_LobbyPlantNew));
                if (day == 19)
                    Verify("last growth stage still needs full bloom", Info().Exp == 76 && Denied(Ask(Pick)));
                var water = Ask(Water);
                Verify($"day {day + 1}", water.Any(x => x is SC_LobbyPlantWater) && water.OfType<SC_PlayerStatusCounterSync>()
                    .Any(s => s.Num == day + 1 && s.Watchers.Any(w => w.SystemId == 85 && w.UniqueId == 3)));
                if (day == 6)
                {
                    Verify("seventh day ready", Panel().Rewards.TryGetValue(1, out bool taken) && !taken);
                    Verify("mixed claim pays only row one", Ask(single).OfType<SC_CommonQuestTakeReward>().Any(r => r.Type == Type
                        && r.QuestId.SequenceEqual(new[] { 1u })) && !Paid(Ask(single)));
                }
                if (day == 29)
                    Verify("thirtieth day ready", Panel().Rewards.TryGetValue(2, out bool taken) && !taken);
            }
            Verify("remaining two rewards", Paid(Ask(batch)));
            // Leave the last plant in full bloom for one extra day before collecting it.
            for (int day = 60; day < 69; day++)
            {
                At(day);
                Verify($"day {day + 1}", Ask(Water).Any(x => x is SC_LobbyPlantWater));
            }
            At(70);
            Verify("late harvest stays at full bloom", Info().Exp == 90);
            Harvest(1690101);
        }
        var end = Panel();
        Verify("all three claimed", end.Rewards.Count == 3 && end.Rewards.Values.All(v => v)
            && end.JGOJBNHMJJH[1] == 7 && end.JGOJBNHMJJH[2] == 30 && end.JGOJBNHMJJH[3] == 60);
        Verify("no repeated payout", !Paid(Ask(single)) && !Paid(Ask(batch)));
    }
}
