using Google.Protobuf;
using Griffin.Common.Proto;

namespace Griffin.ProtocolSmoke;

// Isolated accounts only. Use --scenario cooking-edges with 1731001=1, 1731003=6, 1610000=1300.
// The timewarp command changes this test connection only. No database edits or host clock changes.
internal sealed class CookingSmoke(GameClient client, Action<string, bool, string> check, string scenario)
{
    private List<IMessage> Ask(IMessage request) => client.Exchange<SC_Sync>(request, new CS_Sync());

    private void Check(string label, bool pass) => check(scenario + ": " + label, pass, "");

    public void Run()
    {
        uint gun = Ask(new CS_Guns()).OfType<SC_Guns>().Single().Guns.First().Id;
        List<IMessage> Make(params uint[] ingredients)
        {
            var request = new CS_LobbyDishCook { GunId = gun };
            request.BJIMNEJBOEJ.AddRange(ingredients);
            return Ask(request);
        }

        List<IMessage> Give(IKMBDMBBGMH kind, params uint[] counts)
        {
            var request = new CS_LobbyDishGift { GunId = gun, Type = kind };
            foreach (uint count in counts)
                request.LIMCAHKNPFJ.Add(new CS_LobbyDishGift.Types.MOMMFHIJPBK { ItemId = 1741006, Rank = 4, Num = count });
            return Ask(request);
        }

        List<IMessage> Dinner(uint group) => Ask(new CS_LobbyStartCook { GunId = gun, Type = group });
        List<IMessage> Upgrade() => Ask(new CS_LobbyCookBuffUpgrade { Type = 19 });
        SC_LobbyBuffInfo Buff() => Ask(new CS_LobbyBuffInfo()).OfType<SC_LobbyBuffInfo>().Single();
        uint Heat() => Ask(new CS_LobbyGetQuestInfo()).OfType<SC_LobbyGetQuestInfo>().Single().PAKHJDKPENP;
        uint Skill() => Ask(new CS_LobbyCookingInfo()).OfType<SC_LobbyCookingInfo>().Single().Info.CLLCFMCMONP;
        bool Empty() => Ask(new CS_DishBagInfo()).OfType<SC_DishBagInfo>().Single().Info.DABKAEIBBGA.Count == 0;
        void At(long time)
        {
            client.Send(new CS_Chat { Uid = 1, Message = $"/timewarp {time}" });
            Check($"clock set to {time}", client.ReadUntilSync(time).Any(p => p.Message is SC_Sync s && s.Timestamp == time));
        }

        static bool Award(List<IMessage> messages, uint source, uint points) =>
            messages.OfType<SC_LobbyQuestHeatUpdate>().Any(m => m.EKMDGLKBILM == source && m.MODEFLLOFOL == points);
        static bool Daily(List<IMessage> messages) => messages.OfType<SC_PlayerStatusCounterSync>()
            .Any(m => m.Num == 1 && m.Watchers.Any(w => w.SystemId == 3 && w.UniqueId == 12));
        static bool Refused(List<IMessage> messages) => messages.Any(m => m is SC_ReportError)
            && !messages.Any(m => m is SC_UpdateDishNum or SC_GunDishPropertyExpUp or SC_LobbyQuestHeatUpdate
                or SC_LobbyStartCook or SC_LobbyCookBuffUpgrade);

        const long reset = 1799614800; // Monday at 05:00 in China.
        // New accounts must choose a bot language before /timewarp is accepted.
        Ask(new CS_Chat { Uid = 1, Message = "/lang en" });
        At(reset - 1);
        Check("empty recipe and locked dinner", Refused(Make()) && Refused(Dinner(19)) && Heat() == 0);
        var failure = Make(1731001);
        Check("failed recipe only costs ingredients", failure.Any(m => m is SC_LobbyDishCook { Result: SC_LobbyDishCook.Types.ICIFJHKELNP.Fail })
            && failure.Any(m => m is SC_Items) && !Daily(failure) && Heat() == 0 && Skill() == 0 && Empty());

        bool ClaimOrder()
        {
            var claim = new CS_CommonQuestTakeReward { Type = CommonQuestCounters.Types.Type.Daily, QuestId = { 12u, 12u } };
            return Ask(claim).OfType<SC_CommonQuestTakeReward>().Single().QuestId.SequenceEqual(new[] { 12u });
        }

        Check("nothing to claim after failure", !ClaimOrder());
        var dinner = Dinner(1);
        Check("dinner advances daily order 12 and adds 40 heat", Daily(dinner) && Award(dinner, 604, 40) && Buff().LHGLNJNFIPM);
        Check("order 12 can only be claimed once", ClaimOrder() && !ClaimOrder());
        Ask(new CS_LobbyInteract { ECGAHCPCDDI = 604, GunId = gun });
        Check("interaction cannot double count dinner", Heat() == 40);

        Check("unlock has its own heat source", Award(Upgrade(), 99009, 20));
        Check("level 1 uses row 55", Dinner(19).Any(m => m is SC_LobbyStartCook { KFNCPJPPGEF: 55 }));
        Check("upgrade has a distinct heat source", Award(Upgrade(), 99010, 20) && Buff().KFNCPJPPGEF == 56);
        var dish = Make(1731003, 1731003);
        Check("cooked before reset", dish.Any(m => m is SC_UpdateDishNum { Num: 1 }) && Award(dish, 99019, 20));

        Check("level 3 uses row 57", Upgrade().Any(m => m is SC_LobbyCookBuffUpgrade { JOMLDNKALNP: 3 }) && Buff().KFNCPJPPGEF == 57);
        Check("cap blocks another upgrade", Refused(Upgrade()) && Buff().AJLCMPKKNAA[19u] == 3);

        At(reset);
        List<IMessage> Sync() => client.Exchange<SC_LobbyBuffInfo>(new CS_Sync(), new CS_LobbyBuffInfo());
        Check("one sync clears the stale menu", Sync().OfType<SC_DishBagInfo>()
            .SingleOrDefault()?.Info.DABKAEIBBGA.Count == 0);
        Check("next sync does not resend the empty bag", !Sync().Any(p => p is SC_DishBagInfo));
        const IKMBDMBBGMH property = IKMBDMBBGMH.Property;
        var expired = Give(property, 1);
        Check("stale gift refused before opening bag", Refused(expired) && Empty() && Skill() == 1);
        Check("stale gift refreshes the client bag", expired.OfType<SC_DishBagInfo>().SingleOrDefault()?.Info?.DABKAEIBBGA.Count == 0);
        At(reset - 1);
        Check("previewing the next day preserves the original bag", !Empty());
        At(reset);
        Check("the expired bag stays empty on the new day", Empty());
        Check("dinner reset", !Buff().LHGLNJNFIPM);
        // Dinner charges precede the reply. The first lobby interaction pays 75 leaves afterwards.
        int Leaves() => Ask(new CS_Items()).OfType<SC_Items>().Last(i => i.Items.ContainsKey(1610000u)).Items[1610000u];
        int before = Leaves();
        var fresh = Dinner(2);
        Check("first dinner is free again", fresh.Any(m => m is SC_LobbyStartCook { KFNCPJPPGEF: 4 })
            && !fresh.TakeWhile(m => m is not SC_LobbyStartCook).OfType<SC_Items>().Any(m => m.Items.ContainsKey(1610000u))
            && Leaves() == before + 75);
        Check("new dish starts at one", Make(1731003, 1731003).Any(m => m is SC_UpdateDishNum { Num: 1 }));

        At(reset + 86400);
        Check("cooking before refresh drops old stacks", Make(1731003, 1731003).Any(m => m is SC_UpdateDishNum { Num: 1 }) && Skill() == 3);
        Check("unknown gift type", Refused(Give((IKMBDMBBGMH)2, 1)));
        Check("overflowing duplicate quantities", Refused(Give(property, uint.MaxValue, 2)));
        var tooMany = Give(property, 1, 1);
        Check("duplicate entries are summed", Refused(tooMany));
        var bag = tooMany.OfType<SC_DishBagInfo>().SingleOrDefault()?.Info;
        Check("insufficient quantity keeps the remaining dish in the client bag",
            bag?.DABKAEIBBGA.GetValueOrDefault(1741006u)?.HNGELNIBCMN.GetValueOrDefault(4u)?.PJNFOIALIFH.GetValueOrDefault(0u) == 1);
        Check("valid gift still works", Give(property, 1).Any(m => m is SC_UpdateDishNum { Num: 0 }) && Empty());
        Check("only one reward after repeated meals", !ClaimOrder());
    }

    // Opt-in integration check. A new veteran needs 26 units of 1731003, and no previous kitchen claims.
    public void Bedroom(bool reconnect)
    {
        const CommonQuestCounters.Types.Type bedroom = CommonQuestCounters.Types.Type.LobbyBedRoom;
        CommonQuestCounters Panel() => Ask(new CS_QuestCount()).OfType<SC_QuestCount>().Single().Quest.Counters.Single(c => c.Type == bedroom);
        var first = new CS_CommonQuestTakeReward { Type = bedroom, QuestId = { 44u, 44u, 45u } };
        var batch = new CS_MultiQuestTypeTakeReward { Types_ = { bedroom, bedroom } };
        long Balance() => Ask(new CS_Items()).OfType<SC_Items>().Select(m => m.Items.GetValueOrDefault(91074u)).DefaultIfEmpty().Max();
        static bool Paid(List<IMessage> m) => m.Any(x => x is SC_DropCollect or SC_CommonQuestTakeReward || x is SC_Items i && i.Items.ContainsKey(91074u));
        var initial = Panel();
        var ids = Enumerable.Range(44, 14).Select(i => (uint)i).ToList();
        var starting = Balance();
        if (!reconnect)
        {
            Check("unearned tasks", ids.All(id => initial.JGOJBNHMJJH.GetValueOrDefault(id, -1L) == 0 && !initial.Rewards.ContainsKey(id)) && !Paid(Ask(first)));
            uint gun = Ask(new CS_Guns()).OfType<SC_Guns>().Single().Guns.First().Id;
            Check("invalid meal", !Ask(new CS_LobbyStartCook { GunId = gun, Type = 99 }).Any(m => m is SC_LobbyStartCook) && Panel().JGOJBNHMJJH[44u] == 0);
            var meal = Ask(new CS_LobbyStartCook { GunId = gun, Type = 1 });
            Check("first meal updates panel and watchers", meal.OfType<SC_PlayerStatusCounterSync>().Any(s => s.Num == 1 && s.Watchers.Any(w => w.SystemId == 90 && w.UniqueId == 44))
                && Panel().Rewards.TryGetValue(44u, out bool taken) && !taken);
            var one = Ask(first);
            Check("mixed claim pays only row 44", one.OfType<SC_CommonQuestTakeReward>().Any(m => m.Type == bedroom && m.QuestId.SequenceEqual(new[] { 44u }))
                && Balance() == starting + 5 && !Paid(Ask(first)));
            for (uint n = 2; n <= 14; ++n)
            {
                var cook = new CS_LobbyDishCook { GunId = gun, BJIMNEJBOEJ = { 1731003u, 1731003u } };
                var reply = Ask(cook);
                Check($"milestone {n} syncs even at the heat cap", reply.OfType<SC_PlayerStatusCounterSync>().Any(s => s.Num == n && s.Watchers.Any(w => w.SystemId == 90 && w.UniqueId == 43 + n)));
            }
            var ready = Panel();
            Check("thirteen unclaimed rewards", ids.All(id => ready.Rewards.TryGetValue(id, out bool claimed) && claimed == (id == 44)));
            var heat = new CS_CommonQuestTakeReward { Type = bedroom, QuestId = { 75u } };
            Check("100 heat pays its separate 5", Paid(Ask(heat)) && Balance() == starting + 10 && !Paid(Ask(heat)));
            Check("remaining 13 cooking rows pay exactly 65", Paid(Ask(batch)) && Balance() == starting + 75);
        }
        var end = Panel();
        Check("14 rows capped and claimed", ids.All(id => end.JGOJBNHMJJH.GetValueOrDefault(id) == id - 43 && end.Rewards.GetValueOrDefault(id)));
        Check("drinks remain separate", !end.Rewards.ContainsKey(58u) && end.JGOJBNHMJJH.GetValueOrDefault(58u, -1L) == 0);
        Check("retries cannot pay again", !Paid(Ask(batch)) && !Paid(Ask(first)) && Balance() == starting + (reconnect ? 0 : 75));
    }
}
