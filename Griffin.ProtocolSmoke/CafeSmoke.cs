using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;

namespace Griffin.ProtocolSmoke;

internal sealed class CafeSmoke(string scenario, GameClient client, List<BasePacket> login, Action<string, bool, string> report)
{
    private void Check(string name, bool ok, string detail = "") => report($"cafe: {name}", ok, detail);

    public void Run()
    {
        switch (scenario)
        {
            case "cafe-favorites": Favorites(); break;
            case "cafe-special" or "cafe-unlock": Specials(); break;
            case "cafe-shop": Shop(); break;
            case "cafe-medals": Medals(); break;
            case "cafe-battle" or "cafe-battle-next" or "cafe-battle-late": Battle(); break;
            case "cafe-topics" or "cafe-topics-legacy" or "cafe-topics-next" or "cafe-topics-check": Topics(); break;
            case "cafe-reset": Reset(); break;
            case "cafe-no-guest": NoGuest(); break;
            case "cafe-dialogue" or "cafe-rotation": Dialogue(); break;
            case "cafe-fresh" or "cafe-grow" or "cafe-max": CafeLevel(); break;
            case "cafe-drops" or "cafe-expired": Drops(); break;
            case "cafe-americano" or "cafe-jujube": VariableDrops(); break;
            case "cafe-meter" or "cafe-meter-revisit": LongInterval(); break;
            case "cafe-bedroom" or "cafe-bedroom-next" or "cafe-bedroom-check": Bedroom(); break;
            case "cafe-bedroom-heat" or "cafe-bedroom-heat-check": BedroomHeat(); break;
            case "cafe-bedroom-all": BedroomBatch(); break;
            case "cafe-difficult": Difficult(); break;
            default: throw new ArgumentException($"Unknown cafe scenario: {scenario}");
        }
    }

    public void Reconnect()
    {
        if (scenario == "cafe-favorites")
        {
            Check("only the remaining star survives reconnect", Menu()?.POFLALGADAO.SequenceEqual(new uint[] { 3 }) == true);
        }

        if (scenario is "cafe-special" or "cafe-unlock")
        {
            var reloginUser = login.Select(p => p.Message).OfType<SC_Login>().FirstOrDefault()?.User;
            const HLCNGJHKDDO group = HLCNGJHKDDO.NameCardCollectionGroupLobbyGameplay;
            Check("login restores the drink count in the selected slot", reloginUser?.GAACAOPBGKO?.BAJGPCCGEAK
                .Any(r => r.IMABPMACCPJ == group && r.Id == 5
                    && r.OJHHBMEKGLL == 2 && r.Value == (scenario == "cafe-unlock" ? 9u : 7u)) == true);
            var query = new CS_QueryNameCardCollectionOptions { IMABPMACCPJ = group };
            Check("opening the profile after reconnect restores the saved slots", Ask(query)
                .OfType<SC_SetNameCardCollectionSlots>().SingleOrDefault() is { IMABPMACCPJ: group } restored
                && restored.NNIHIEBCAGA.SequenceEqual(new[] { 0u, 5u }));
            Ask(new CS_SetNameCardCollectionSlots { IMABPMACCPJ = group, NNIHIEBCAGA = { 5u, 4u, 0u } });
            var reordered = Ask(query);
            Check("the PC drink and dish layout keeps its trailing empty slot", reordered
                .OfType<SC_SetNameCardCollectionSlots>().SingleOrDefault() is { IMABPMACCPJ: group } slots
                && slots.NNIHIEBCAGA.SequenceEqual(new[] { 5u, 4u, 0u }));
            Ask(new CS_SetNameCardCollectionSlots { IMABPMACCPJ = group, NNIHIEBCAGA = { 0u, 0u, 0u } });
            var cleared = Ask(query);
            Check("clearing the display does not replay stale slots", !cleared.OfType<SC_SetNameCardCollectionSlots>().Any()
                && cleared.OfType<SC_QueryNameCardCollectionOptions>().SingleOrDefault()?.NNIHIEBCAGA
                    .SequenceEqual(new[] { 0u, 0u, 0u }) == true);

            bool seeded = scenario == "cafe-unlock";
            var info = Menu();
            Check("today's buff, recipes and star survive reconnect", info?.FMICMDLIOJD == (seeded ? 1009u : 1066u)
                && info.FFNCCJADIDB.Count == 7 && info.PMNDAICHKKO.SequenceEqual(seeded ? new[] { 8u, 9u } : Array.Empty<uint>())
                && info.POFLALGADAO.Contains(9u) == seeded);
        }

        if (scenario is "cafe-dialogue" or "cafe-rotation")
        {
            bool rotated = scenario == "cafe-rotation";
            var menu = Menu();
            Check("guest progress remains separate after reconnect", menu?.FMICMDLIOJD == (rotated ? 1u : 1066u)
                && menu.IAOJDFGPGKA.Count == (rotated ? 2 : 1) && menu.IAOJDFGPGKA.GetValueOrDefault(1001u) == 51
                && (!rotated || menu.IAOJDFGPGKA.GetValueOrDefault(1090u) == 49));
        }

        if (scenario == "cafe-battle-late")
            ResumeBeforeDrink();
    }

    // SC_QuestCount or SC_BackgroundInfo can precede its counters by several seconds on a slow VM.
    // Requests are dispatched in order. Wait for a following sync instead of guessing from a quiet socket.
    private List<IMessage> Ask(IMessage request) => Exchange<SC_Sync>(request, new CS_Sync());

    private List<IMessage> Exchange<T>(IMessage request, IMessage marker) where T : IMessage
    {
        client.Send(request);
        client.Send(marker);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var timeout = TimeSpan.FromSeconds(20);
        List<IMessage> reply = [];
        while (true)
        {
            var remaining = timeout - timer.Elapsed;
            if (remaining < TimeSpan.FromMilliseconds(1))
                break;
            var packets = client.ReadFor(remaining);
            if (packets.Count == 0)
                break;
            reply.AddRange(packets.Select(p => p.Message).OfType<IMessage>());
            if (packets.Any(p => p.Message is T))
                return reply;
        }
        throw new TimeoutException($"No {typeof(T).Name} after {request.Descriptor.Name}");
    }

    private SC_LobbyGetCafeInfo? Menu() =>
        Ask(new CS_LobbyGetCafeInfo()).OfType<SC_LobbyGetCafeInfo>().SingleOrDefault();

    private void StartPaid() =>
        Check("paid stage starts", Ask(new CS_StageStart { StcStageId = 26301 }).Any(m => m is SC_StageStart));

    private SC_StageResult? ResolvePaid(BattleResult outcome) =>
        Ask(new CS_StageResult { BattleResult = outcome, Count = 1 }).OfType<SC_StageResult>().SingleOrDefault();

    private void ResumeBeforeDrink()
    {
        Check("new cup after resuming", Ask(new CS_LobbyCafeMakeCoffee { Type = 1 })
            .OfType<SC_LobbyCafeMakeCoffee>().SingleOrDefault()?.FMICMDLIOJD == 1);
        var resumed = ResolvePaid(BattleResult.Win);
        Check("a later drink cannot reward an earlier payment",
            resumed?.BattleResult == BattleResult.Win && !resumed.OtherDrop.Any(d => d.ItemId is 25 or 2));
        StartPaid();
        var current = ResolvePaid(BattleResult.Win);
        Check("newly paid battle counts once", current?.OtherDrop.Any(d => d.ItemId == 25 && d.ItemNum == 95) == true
            && current.OtherDrop.Any(d => d.ItemId == 2 && d.ItemNum == 315));
        Check("repeated battle result gives no bonus", ResolvePaid(BattleResult.Win)?.OtherDrop.Count == 0);
    }

    // Use a disposable account. A star sends just the group; field 2 means remove.
    private void Favorites()
    {
        void Star(uint kind, bool remove = false)
        {
            var ack = Ask(new CS_LobbyCafeFavourite { NLCBMKPBHFE = kind, OLPHDKCGFIG = remove }).OfType<SC_LobbyCafeFavourite>().SingleOrDefault();
            Check($"echo kind {kind}, remove={remove}", ack?.NLCBMKPBHFE == kind && ack.OLPHDKCGFIG == remove);
        }

        var initial = Menu();
        Check("fresh list is empty", initial?.POFLALGADAO.Count == 0);
        Star(1);
        Check("an omitted remove flag adds the star", Menu()?.POFLALGADAO.SequenceEqual(new uint[] { 1 }) == true);
        Star(1);
        Star(52); // the free guest drink
        Check("free guest drink can be starred", Menu()?.POFLALGADAO.Contains(52u) == true);
        Star(52, true);
        Check("locked recipe refused", Ask(new CS_LobbyCafeFavourite { NLCBMKPBHFE = 7 }).Any(m => m is SC_ReportError));
        Star(3);
        Check("two distinct favorites, no duplicate", Menu()?.POFLALGADAO.Order().SequenceEqual(new uint[] { 1, 3 }) == true);
        Star(1, true);
        Star(1, true);
        var failed = Ask(new CS_LobbyCafeFavourite { NLCBMKPBHFE = uint.MaxValue });
        Check("unknown drink refused", failed.Any(m => m is SC_ReportError) && !failed.Any(m => m is SC_LobbyCafeFavourite));
        var after = Menu();
        Check("remove is idempotent and keeps the other drink", after?.POFLALGADAO.SequenceEqual(new uint[] { 3 }) == true);
        Check("no coffee consumed or upgraded", initial != null && after != null &&
            initial.FMICMDLIOJD == after.FMICMDLIOJD && initial.FFNCCJADIDB.Equals(after.FFNCCJADIDB)
            && initial.PMNDAICHKKO.SequenceEqual(after.PMNDAICHKKO));
    }

    // Use separate disposable accounts. For cafe-unlock run during plan 200086 (clock 1797195700)
    // with 2 universal recipes (1541000) and 2 personal recipes (1541008). Leave kind 7 without a personal recipe.
    private void Specials()
    {
        void UnlockDrink(uint kind, bool universal, bool accept, uint spent = 0)
        {
            var reply = Ask(new CS_LobbyCafeUnlockSpCoffee { NLCBMKPBHFE = kind, BGDEDDJDOOF = universal });
            var ack = reply.OfType<SC_LobbyCafeUnlockSpCoffee>().SingleOrDefault();
            // The first heat award can grant other items in the same response.
            var updates = reply.OfType<SC_Items>().SelectMany(i => i.Items)
                .Where(item => item.Key is 1541000 or 1541001 or 1541008 or 1541009).ToList();
            Check($"unlock {kind} changes drink progress only on a new recipe",
                reply.OfType<SC_PlayerStatusCounterSync>().Count(m => m.Watchers.Any(w => w.SystemId == 63 && w.UniqueId == 40011))
                    == (spent == 0 ? 0 : 1));
            Check($"heat only for a new unlock {kind}", reply.OfType<SC_LobbyQuestHeatUpdate>()
                .Count(u => u.EKMDGLKBILM == 99011 && u.MODEFLLOFOL == 20) == (spent == 0 ? 0 : 1));
            Check($"unlock {kind}, universal={universal}, accepted={accept}", accept
                ? ack?.NLCBMKPBHFE == kind && ack.BGDEDDJDOOF == universal && !reply.OfType<SC_ReportError>().Any()
                : ack == null && reply.OfType<SC_ReportError>().Any(e => e.ErrorNo != -10018));
            Check($"inventory after unlock {kind}, expected debit item {spent}", spent == 0
                ? updates.Count == 0 : updates.Count == 1 && updates[0].Key == spent && updates[0].Value == 1);
        }

        bool seeded = scenario == "cafe-unlock";
        uint kind = seeded ? 9u : 52u;
        uint buff = seeded ? 1009u : 1066u;
        Check("locked special cannot be brewed", Ask(new CS_LobbyCafeMakeCoffee { Type = 7 })
            .OfType<SC_ReportError>().Any(e => e.ErrorNo == (int)HNINDAOJCKP.LobbyCoffeeLocked));
        UnlockDrink(1, false, false);
        UnlockDrink(1, true, false);
        UnlockDrink(uint.MaxValue, true, false);
        UnlockDrink(uint.MaxValue, false, false);
        UnlockDrink(52, false, true);
        UnlockDrink(7, false, false);
        if (seeded)
        {
            UnlockDrink(8, false, true, 1541008);
            UnlockDrink(8, false, true);
            UnlockDrink(8, true, true);
            // Guest 1001 is visiting. Drink 9 belongs to 1009 and is selectable in the same tab.
            UnlockDrink(9, false, false);
            UnlockDrink(9, true, true, 1541000);
            UnlockDrink(9, true, true);
            Check("learned recipe can be starred", Ask(new CS_LobbyCafeFavourite { NLCBMKPBHFE = kind })
                .OfType<SC_LobbyCafeFavourite>().Any(a => a.NLCBMKPBHFE == kind));
        }
        else
        {
            UnlockDrink(7, true, false);
            UnlockDrink(9, true, false);
        }

        var panel = Menu();
        Check("unlock keeps basic levels and does not spend the daily cup", panel?.FMICMDLIOJD == 0
            && panel.FFNCCJADIDB.GetValueOrDefault(1u) == 1 && panel.FFNCCJADIDB.GetValueOrDefault(67u) == 1
            && panel.FFNCCJADIDB.Count == 7 && panel.PMNDAICHKKO.SequenceEqual(seeded ? new[] { 8u, 9u } : Array.Empty<uint>()));
        const HLCNGJHKDDO group = HLCNGJHKDDO.NameCardCollectionGroupLobbyGameplay;
        var challengePanel = Ask(new CS_QuestCount()).OfType<SC_QuestCount>().SingleOrDefault()?.Quest.Counters
            .SingleOrDefault(c => c.Type == CommonQuestCounters.Types.Type.AchievementChallenge);
        Check("challenge counts free special and distinct learned recipes only",
            challengePanel?.JGOJBNHMJJH.GetValueOrDefault(40011u) == (seeded ? 10 : 8)
            && challengePanel.Rewards.ContainsKey(40011u) == seeded && !challengePanel.Rewards.ContainsKey(40012u));
        uint known = seeded ? 9u : 7u;
        Ask(new CS_SetNameCardCollectionSlots { IMABPMACCPJ = group, NNIHIEBCAGA = { 0u, 5u } });
        var query = new CS_QueryNameCardCollectionOptions { IMABPMACCPJ = group };
        var cardPackets = Ask(query);
        var options = cardPackets.OfType<SC_QueryNameCardCollectionOptions>().SingleOrDefault();
        Check("lobby options precede the saved slot sync with its leading gap", options != null
            && cardPackets.SkipWhile(m => m != options).OfType<SC_SetNameCardCollectionSlots>().SingleOrDefault()
                is { IMABPMACCPJ: group } selection && selection.NNIHIEBCAGA.SequenceEqual(new[] { 0u, 5u }));
        Check("name card counts learned drinks once and keeps slot positions", options != null
            && options.NNIHIEBCAGA.SequenceEqual(new[] { 0u, 5u })
            && options.EABFOMIKCDM.Any(r => r.IMABPMACCPJ == group && r.Id == 5 && r.Value == known)
            && options.EABFOMIKCDM.Any(r => r.IMABPMACCPJ == group && r.Id == 4 && r.Value == 0));
        var uid = login.Select(p => p.Message).OfType<SC_Login>().FirstOrDefault()?.User?.Uid ?? 0;
        var board = Ask(new CS_OtherUserDisplayBoard { Uid = uid }).OfType<SC_OtherUserDisplayBoard>().SingleOrDefault();
        Check("profile shows the selected drink count only", board?.OANKLPINLFB?.GAACAOPBGKO?.BAJGPCCGEAK
            .SingleOrDefault() is { IMABPMACCPJ: group, OJHHBMEKGLL: 2, Id: 5 } count && count.Value == known);
        Check("special brew returns the buff row", Ask(new CS_LobbyCafeMakeCoffee { Type = kind })
            .OfType<SC_LobbyCafeMakeCoffee>().Any(r => r.Type == kind && r.FMICMDLIOJD == buff));
        Check("second coffee denied", Ask(new CS_LobbyCafeMakeCoffee { Type = 1 })
            .OfType<SC_ReportError>().Any(e => e.ErrorNo == (int)HNINDAOJCKP.LobbyCoffeeBuffAlreadyExist));
    }

    // 1238494, plan 200089. Use a clean account with 600 units of 1610000 and no recipes.
    private void Shop()
    {
        const uint special = 108073, universal = 108006;
        var store = Ask(new CS_Store()).OfType<SC_Store>().Single();
        var ids = store.Tags[1008].Goods.Select(g => g.Id).ToHashSet();
        Check("current special, monthly recipe and ordinary supplies are listed",
            ids.Contains(special) && ids.Contains(universal) && ids.Contains(108001));
        Check("expired and future recipes are not advertised", !ids.Contains(108032) && !ids.Contains(108033));

        CS_StoreBuy Order(uint id) => new() { GoodsId = id, PriceType = 1610000, Hope = 1 };
        static bool Rejected(List<IMessage> reply, uint id, MANKAOBLPBJ.Types.Code code) =>
            reply.OfType<SC_StoreBuy>().Concat(reply.OfType<SC_StoreBatchBuy>().SelectMany(b => b.HDNGMDLJHGJ))
                .SingleOrDefault() is { } buy && buy.GoodsId == id && buy.Code == code
                && !reply.Any(m => m is SC_StoreHistoryUp or SC_Items or SC_DropCollect or SC_UpdateItem);
        Check("previous guest's recipe is unavailable",
            Rejected(Ask(Order(108032)), 108032, MANKAOBLPBJ.Types.Code.Locked));
        Check("future recipe cannot be bought in a batch",
            Rejected(Ask(new CS_StoreBatchBuy { HDNGMDLJHGJ = { Order(108033) } }),
                108033, MANKAOBLPBJ.Types.Code.Locked));

        // Buy both first. The first unlock of the day awards extra currency.
        var purchases = new[] { (special, 1541062u, 480, 55u), (universal, 1541000u, 330, 9u) };
        foreach (var (id, item, balance, _) in purchases)
        {
            var paid = Ask(Order(id));
            Check($"buy {id} exactly once", paid.OfType<SC_StoreHistoryUp>().Any(h => h.Id == id && h.History.Count == 1)
                && paid.OfType<SC_Items>().Any(i => i.Items.GetValueOrDefault(item) == 1));
            Check($"{id} leaves {balance} after payment", paid.OfType<SC_Items>()
                .Any(i => i.Items.GetValueOrDefault(1610000u) == balance));
            Check($"{id} cannot be purchased twice", Rejected(Ask(Order(id)), id, MANKAOBLPBJ.Types.Code.LimitAgain));
        }
        foreach (var (id, item, _, kind) in purchases)
        {
            var learn = Ask(new CS_LobbyCafeUnlockSpCoffee { NLCBMKPBHFE = kind, BGDEDDJDOOF = id == universal });
            Check($"recipe purchased from the store teaches {kind}", learn.Any(m => m is SC_LobbyCafeUnlockSpCoffee)
                && learn.OfType<SC_Items>().Any(i => i.Items.GetValueOrDefault(item, -1) == 0));
            Check($"a balance update accompanies the unlock of {kind}",
                learn.OfType<SC_UpdateItem>().Any(i => i.ItemId == item && i.ItemNum == 0));
        }
        var panel = Ask(new CS_LobbyGetCafeInfo()).OfType<SC_LobbyGetCafeInfo>().Single();
        Check("store recipes persist without spending the daily drink",
            panel.PMNDAICHKKO.SequenceEqual(new[] { 9u, 55u }) && panel.FMICMDLIOJD == 0);
        var upgrade = Ask(new CS_LobbyCafeCoffeeUpgrade { Type = 2 });
        Check("the balance notification matches the upgrade debit",
            upgrade.OfType<SC_Items>().Any(i => i.Items.TryGetValue(1610000, out int left)
                && upgrade.OfType<SC_UpdateItem>().Any(u => u.ItemId == 1610000 && u.ItemNum == left)));
    }

    // A separate account with 32 completed guests, no claims, no medals and no item 9012.
    private void Medals()
    {
        var order = new CS_StoreBuy { GoodsId = 100102, PriceType = 501, Hope = 1 };
        bool Paid(List<IMessage> reply) => reply.OfType<SC_StoreHistoryUp>().Any(h => h.Id == order.GoodsId);
        Check("insufficient medals cannot buy the shop reward", !Paid(Ask(order)));
        var all = new CS_MultiQuestTypeTakeReward { Types_ = { CommonQuestCounters.Types.Type.AchievementChallenge } };
        var claim = Ask(all);
        var earned = claim.OfType<SC_DropCollect>().SelectMany(m => m.Drops)
            .Where(d => d.ItemId == 501).Sum(d => (long)d.ItemNum);
        Check("guest challenges fund the honor shop", earned >= 420);
        var store = Ask(new CS_Store()).OfType<SC_Store>().Single();
        Check("store offers one reward for 400 medals",
            store.Tags[1001].Goods.Any(g => g.Id == order.GoodsId && g.Num == 1 && g.PriceType == 501 && g.Price == 400));
        var bought = Ask(order);
        Check("shop debits only the 400 medals due", Paid(bought)
            && bought.OfType<SC_Items>().Any(i => i.Items.GetValueOrDefault(501u) == earned - 400)
            && bought.OfType<SC_Items>().Any(i => i.Items.GetValueOrDefault(9012u) == 1));
        Check("repeat order and repeat claim cannot pay again",
            !Paid(Ask(order)) && !Ask(all).Any(m => m is SC_DropCollect or SC_Items));
    }

    // Use a clean veteran. Resume after a game day reset (-next) or after reconnecting
    // on the same day with no drink at the time of payment (-late).
    private void Battle()
    {
        if (scenario == "cafe-battle-next")
        {
            ResumeBeforeDrink();
            return;
        }
        if (scenario == "cafe-battle-late")
        {
            Check("no active cup when paying", Menu()?.FMICMDLIOJD == 0);
            StartPaid();
            return;
        }

        Check("drink before starting", Ask(new CS_LobbyCafeMakeCoffee { Type = 2 }).Any(m => m is SC_LobbyCafeMakeCoffee));
        foreach (var outcome in new[] { BattleResult.Lose, BattleResult.Exit })
        {
            StartPaid();
            var ended = ResolvePaid(outcome);
            Check($"{outcome} earns no drink drops", ended?.BattleResult == outcome && ended.OtherDrop.Count == 0);
        }
        StartPaid();
    }

    // Plans 200086 (1001) and 200087 (1090). Start clean, advance a week for -next,
    // then reconnect with -check. For -legacy use a save with all six 1001 topics and no claim.
    private void Topics()
    {
        const CommonQuestCounters.Types.Type challenge = CommonQuestCounters.Types.Type.AchievementChallenge;
        bool next = scenario is "cafe-topics-next" or "cafe-topics-check";
        bool legacy = scenario == "cafe-topics-legacy";
        bool checkOnly = scenario == "cafe-topics-check";
        var (guest, id, reward) = next ? (1090u, 40260u, 20u) : (1001u, 40014u, 10u);
        var single = new CS_CommonQuestTakeReward { Type = challenge, QuestId = { id, id, 40058u, 1u } };
        var batch = new CS_MultiQuestTypeTakeReward { Types_ = { challenge, challenge } };
        CommonQuestCounters? TopicsPanel() => Ask(new CS_QuestCount()).OfType<SC_QuestCount>()
            .SingleOrDefault()?.Quest.Counters.SingleOrDefault(c => c.Type == challenge);
        bool Awarded(List<IMessage> result) => result.Any(m => m is SC_DropCollect or SC_CommonQuestTakeReward
            || m is SC_Items items && items.Items.ContainsKey(501u));

        var initial = TopicsPanel();
        var background = Ask(new CS_BackgroundInfo());
        if (next || legacy)
            Check("completed guest survives login and synchronizes after the background",
                initial?.Rewards.TryGetValue(40014, out bool previous) == true && previous == next
                && background.OfType<SC_PlayerStatusCounterSync>().Any(s => s.Num == 1
                    && s.Watchers.Any(w => w.SystemId == 63 && w.UniqueId == 40014)));
        if (!checkOnly && !legacy)
        {
            bool seen = false;
            foreach (uint topic in new[] { 6u, 2u, 4u, 1u, 3u, 6u, 5u, 5u })
            {
                var events = Ask(new CS_LobbyCoffeetalkChoice { GunId = guest, IAOJDFGPGKA = topic });
                bool unlock = topic == 5 && !seen;
                Check($"guest {guest} topic {topic} completion={unlock}",
                    events.OfType<SC_LobbyCoffeetalkChoice>().Any(m => m.GunId == guest && m.IAOJDFGPGKA == topic)
                    && events.OfType<SC_CommonQuestCountUpdate>().Count(m => m.Counters?.Type == challenge
                        && m.Counters.Rewards.TryGetValue(id, out bool taken) && !taken) == (unlock ? 1 : 0)
                    && events.OfType<SC_PlayerStatusCounterSync>().Count(s => s.Num == 1
                        && s.Watchers.Any(w => w.SystemId == 63 && w.UniqueId == id)) == (unlock ? 1 : 0));
                if (topic == 5) seen = true;
                if (topic == 3)
                    Check("no early single or bulk claim with five topics",
                        !Awarded(Ask(single)) && !Awarded(Ask(batch)));
            }
        }
        var saved = Menu();
        Check("six distinct topic bits, no daily drink spent",
            saved?.IAOJDFGPGKA.GetValueOrDefault(guest) == 63 && saved.FMICMDLIOJD == 0);
        var ready = TopicsPanel();
        Check("count each guest once toward the topic milestones", ready?.Rewards.ContainsKey(40065) == true
            && !ready.Rewards.ContainsKey(40066) && ready.JGOJBNHMJJH.GetValueOrDefault(40066u) == (next ? 2 : 1));
        Check("individual and cumulative rewards share the panel", ready?.Rewards.Count == (next ? 3 : 2)
            && ready.Rewards.TryGetValue(id, out bool claimed) && claimed == checkOnly && ready.JGOJBNHMJJH.GetValueOrDefault(id) == 1);
        if (!checkOnly)
        {
            var result = next ? Ask(batch) : Ask(single);
            var update = result.OfType<SC_CommonQuestCountUpdate>().SingleOrDefault(m => m.Counters?.Type == challenge)?.Counters;
            Check("only newly claimed challenges trigger completion notifications",
                update?.Rewards.Count == 1 && update.Rewards.GetValueOrDefault(id)
                && update.JGOJBNHMJJH.Count == 1 && update.JGOJBNHMJJH.GetValueOrDefault(id) == 1);
            var medals = result.OfType<SC_DropCollect>().SelectMany(m => m.Drops).Where(d => d.ItemId == 501).ToList();
            Check("configured medal award and source, exactly once", medals.Count == 1 && medals[0].ItemNum == reward
                && medals[0].CIPFHAHNMBM == FMMNODBGEJC.AchievementChallengeQuestReward
                && (next ? result.Any(m => m is SC_MultiQuestTypeTakeReward)
                    : result.OfType<SC_CommonQuestTakeReward>().Any(m => m.Type == challenge && m.QuestId.SequenceEqual(new[] { id }))));
        }
        if (!next)
            Check("first full guest also earns the separate 20-medal milestone",
                Ask(batch).OfType<SC_DropCollect>().SelectMany(m => m.Drops)
                    .Any(d => d.ItemId == 501 && d.ItemNum == 20 && d.CIPFHAHNMBM == FMMNODBGEJC.AchievementChallengeQuestReward));
        Check("single and bulk claims cannot pay twice", !Awarded(Ask(single)) && !Awarded(Ask(batch)));
        Check("claimed topic status persists", TopicsPanel()?.Rewards.GetValueOrDefault(id) == true);
        var section = Ask(new CS_PlayerCounterSync()).OfType<SC_CountSection>().SelectMany(s => s.Counters)
            .SingleOrDefault(c => c.Type == challenge);
        Check("player counter section preserves both claims", section?.Rewards.GetValueOrDefault(id) == true
            && section.Rewards.GetValueOrDefault(40065u));
    }

    // Use a fresh account. Only the test connection's clock changes. A sync marker would
    // itself trigger the refresh, so use a different reply to delimit each step.
    private void Reset()
    {
        const long gap = 1799614800; // First second of plan 200090, missing its guest in 1238494.
        List<IMessage> Step(IMessage request) => Exchange<SC_LobbyBuffInfo>(request, new CS_LobbyBuffInfo());
        void At(long time) => Check($"clock set to {time}", Step(new CS_Chat { Uid = 1, Message = $"/timewarp {time}" })
            .OfType<SC_Sync>().Any(s => s.Timestamp == time));
        IEnumerable<SC_LobbyGetCafeInfo> Beat() => Step(new CS_Sync()).OfType<SC_LobbyGetCafeInfo>();

        At(gap - 1);
        uint guest = Ask(new CS_Plan { Type = 20 }).OfType<SC_Plan>().Single().Plans.Single().Args.Single();
        List<IMessage> Topic(uint topic) => Ask(new CS_LobbyCoffeetalkChoice { GunId = guest, IAOJDFGPGKA = topic });
        Check("guest seen and first topic recorded", Menu()?.FMICMDLIOJD == 0 && Topic(1).OfType<SC_LobbyCoffeetalkChoice>().Any());
        Check("drink before reset", Ask(new CS_LobbyCafeMakeCoffee { Type = 1 }).OfType<SC_LobbyCafeMakeCoffee>().Any());
        Check("no refresh before reset", !Beat().Any());

        At(gap);
        Check("first heartbeat clears the drink exactly once", Beat().SingleOrDefault()?.FMICMDLIOJD == 0 && !Beat().Any());
        var stale = Topic(2);
        Check("stale scene closes without credit", stale.OfType<SC_LobbyCoffeetalkChoice>().Any()
            && !stale.Any(m => m is SC_ReportError or SC_CommonQuestCountUpdate)
            && stale.OfType<SC_LobbyGetCafeInfo>().SingleOrDefault()?.IAOJDFGPGKA.GetValueOrDefault(guest) == 1);
        Check("invalid stale topic rejected", Topic(7).OfType<SC_ReportError>().Any());
        Check("new daily cup available", Ask(new CS_LobbyCafeMakeCoffee { Type = 1 }).OfType<SC_LobbyCafeMakeCoffee>().Any());

        At(gap + 86400);
        Check("opening the menu first clears the drink", Step(new CS_LobbyGetCafeInfo()).OfType<SC_LobbyGetCafeInfo>().SingleOrDefault()?.FMICMDLIOJD == 0);
        Check("no duplicate menu on the next heartbeat", !Beat().Any());
        Check("drink before stale scene", Ask(new CS_LobbyCafeMakeCoffee { Type = 1 }).OfType<SC_LobbyCafeMakeCoffee>().Any());
        At(gap + 2 * 86400);
        var restored = Step(new CS_LobbyCoffeetalkChoice { GunId = guest, IAOJDFGPGKA = 2 });
        Check("closing a stale scene also refreshes just once",
            restored.OfType<SC_LobbyGetCafeInfo>().SingleOrDefault()?.FMICMDLIOJD == 0 && !Beat().Any());
        At(gap + 7 * 86400 - 1);
        Check("last second of stale scene", Topic(2).OfType<SC_LobbyCoffeetalkChoice>().Any());
        At(gap + 7 * 86400);
        Check("old scene expires and saved progress stays unchanged", Topic(2).OfType<SC_ReportError>().Any()
            && Menu()?.IAOJDFGPGKA.GetValueOrDefault(guest) == 1);
    }

    // On tables 1238494 plans 200090 and 200093 have no guest data. Use a clean account per week.
    private void NoGuest()
    {
        var plans = Ask(new CS_Plan { Type = 20 }).OfType<SC_Plan>().SingleOrDefault();
        var activity = Ask(new CS_PlanActivity { Type = 20 }).OfType<SC_PlanActivity>().SingleOrDefault();
        Check("both calendars omit the unavailable guest", plans is { Type: 20, Id: 0 } && plans.Plans.Count == 0
            && activity?.Type == 20 && activity.ActiveIds.Count == 0);
        foreach (uint gun in new[] { 1091u, 1092u, 1066u })
            Check($"unavailable or substitute guest {gun} cannot earn a topic",
                Ask(new CS_LobbyCoffeetalkChoice { GunId = gun, IAOJDFGPGKA = 1 })
                    .OfType<SC_ReportError>().Any(e => e.ErrorNo == (int)HNINDAOJCKP.ClientInputInvalid));
        Check("free special still works without a guest", Ask(new CS_LobbyCafeMakeCoffee { Type = 52 })
            .OfType<SC_LobbyCafeMakeCoffee>().SingleOrDefault()?.FMICMDLIOJD == 1066);
        var panel = Menu();
        Check("drinking did not add a topic", panel?.FMICMDLIOJD == 1066 && panel.IAOJDFGPGKA.Count == 0);
    }

    // Run cafe-dialogue on a new account in guest plan 200086 (game clock 1797195700).
    // Restart on plan 200087 (1797800500) and run cafe-rotation on that same account.
    private void Dialogue()
    {
        bool rotated = scenario == "cafe-rotation";
        uint guest = rotated ? 1090u : 1001u;
        void Topic(uint gun, uint topic, bool accepted)
        {
            var replies = Ask(new CS_LobbyCoffeetalkChoice { GunId = gun, IAOJDFGPGKA = topic });
            var ack = replies.OfType<SC_LobbyCoffeetalkChoice>().SingleOrDefault();
            Check($"guest {gun}, topic {topic}, accepted={accepted}", accepted
                ? ack?.GunId == gun && ack.IAOJDFGPGKA == topic && !replies.OfType<SC_ReportError>().Any()
                : ack == null && replies.OfType<SC_ReportError>().Any(e => e.ErrorNo == (int)HNINDAOJCKP.ClientInputInvalid));
        }

        var calendar = Ask(new CS_Plan { Type = 20 }).OfType<SC_Plan>().SingleOrDefault();
        var shift = calendar?.Plans.SingleOrDefault();
        long clock = login.Select(p => p.Message).OfType<SC_Sync>().FirstOrDefault()?.Timestamp ?? 0;
        Check("the calendar shows the serving guest in the current week", shift != null && shift.Type == 20
            && shift.Id == (rotated ? 200087u : 200086u) && calendar!.Id == shift.Id && shift.Args.SequenceEqual(new[] { guest })
            && shift.OpenTime <= clock && clock <= shift.CloseTime && shift.CloseTime - shift.OpenTime == 7 * 86400 - 1);
        var activities = Ask(new CS_PlanActivity { Type = 20 }).OfType<SC_PlanActivity>().SingleOrDefault();
        Check("activity list and calendar agree", shift != null && activities?.ActiveIds.SequenceEqual(new[] { shift.Id }) == true);
        var before = Menu();
        Check("no sample topics and no carried-over daily cup", before?.FMICMDLIOJD == 0
            && before.IAOJDFGPGKA.Count == (rotated ? 1 : 0) && (!rotated || before.IAOJDFGPGKA.GetValueOrDefault(1001u) == 51));
        Topic(rotated ? 1001u : 1090u, 2, false);
        Topic(guest, 0, false);
        Topic(guest, 7, false);
        Topic(guest, 1, true);
        Topic(guest, 5, true);
        Topic(guest, 6, true);
        Topic(guest, 6, true);
        var progress = Menu();
        Check("unique choices accumulate before brewing without spending the cup", progress?.FMICMDLIOJD == 0
            && progress.IAOJDFGPGKA.GetValueOrDefault(guest) == 49 && progress.IAOJDFGPGKA.Count == (rotated ? 2 : 1));

        Check("can still make the daily cup after dialogue", Ask(new CS_LobbyCafeMakeCoffee { Type = rotated ? 1u : 52u })
            .OfType<SC_LobbyCafeMakeCoffee>().Any(r => r.FMICMDLIOJD == (rotated ? 1u : 1066u)));
        // A special can be served by the scheduled guest even when the recipe belongs to a different gun.
        Topic(guest, 2, !rotated);
    }

    // cafe-fresh starts with a new fresh account. Grant 10,400 lobby experience (201) to that
    // test account before cafe-grow. Run cafe-max after restarting with the same database.
    private void CafeLevel()
    {
        Check("initial level", Menu()?.CMADKJPJPHF == (scenario == "cafe-max" ? 5u : 1u));
        if (scenario == "cafe-grow")
        {
            for (uint target = 2; target <= 5; target++)
            {
                var reply = Ask(new CS_LobbyCafeUpgrade());
                Check($"level {target} saved and heat credited", reply.OfType<SC_LobbyCafeUpgrade>().SingleOrDefault()?.JOMLDNKALNP == target
                    && reply.OfType<SC_LobbyQuestHeatUpdate>().Any(h => h.EKMDGLKBILM == 99012 && h.MODEFLLOFOL == 20)
                    && Menu()?.CMADKJPJPHF == target);
            }
        }
        var error = scenario == "cafe-fresh" ? HNINDAOJCKP.LobbyLevelNotEnough : HNINDAOJCKP.LobbyCafeBuffLevelMax;
        var refused = Ask(new CS_LobbyCafeUpgrade());
        Check("level gate or cap prevents an extra upgrade", refused.OfType<SC_ReportError>().Any(r => r.ErrorNo == (int)error)
            && !refused.Any(m => m is SC_LobbyCafeUpgrade or SC_LobbyQuestHeatUpdate));
    }

    // Use a clean veteran account. Stage 26301 costs 10 stamina. Beverage 1 adds 95 experience,
    // the level-5 cafe adds 315 credits. The regular stage reward (8301) is independent of both.
    private void Drops()
    {
        if (scenario == "cafe-drops")
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                var cup = Ask(new CS_LobbyCafeMakeCoffee { Type = 1 });
                Check($"order {attempt + 1} returns the same cup, heat once",
                    cup.OfType<SC_LobbyCafeMakeCoffee>().Any(r => r.FMICMDLIOJD == 1)
                    && cup.OfType<SC_LobbyQuestHeatUpdate>().Count(h => h.EKMDGLKBILM == 605 && h.MODEFLLOFOL == 40) == (attempt == 0 ? 1 : 0));
            }
            var free = Ask(new CS_Raid { StcStageId = 10103, RaidTimes = 1 }).OfType<SC_Raid>().SingleOrDefault();
            Check("free sweep pays no drink bonus", free != null && !free.Drops.Drop.DropCache.SelectMany(d => d.Cache).Any(i => i.ItemId == 25 && i.ItemNum == 95));

            foreach (var outcome in new[] { BattleResult.Lose, BattleResult.Win })
            {
                StartPaid();
                var result = ResolvePaid(outcome);
                Check($"bonus only for a win ({outcome})", result != null && result.BattleResult == outcome
                    && result.OtherDrop.Any(d => d.ItemId == 25 && d.ItemNum == 95) == (outcome == BattleResult.Win)
                    && result.OtherDrop.Any(d => d.ItemId == 2 && d.ItemNum == 315) == (outcome == BattleResult.Win));
            }
        }
        var cafe = Menu();
        Check("veteran level preserved and drink expires on its game day", cafe?.CMADKJPJPHF == 5 && cafe.FMICMDLIOJD == (scenario == "cafe-drops" ? 1u : 0u));
        var sweep = Ask(new CS_Raid { StcStageId = 26301, RaidTimes = 2 }).OfType<SC_Raid>().SingleOrDefault();
        var loot = sweep?.Drops.Drop.DropCache.SelectMany(d => d.Cache).ToList();
        Check("two sweeps pay the ordinary drops plus only active bonuses", loot != null && loot.Any(d => d.ItemId == 8301 && d.ItemNum == 2400)
            && loot.Any(d => d.ItemId == 25 && d.ItemNum == 190) == (scenario == "cafe-drops")
            && loot.Any(d => d.ItemId == 2 && d.ItemNum == 630) == (scenario == "cafe-drops"));
    }

    // Run each on a veteran with 900 units of item 1610000 or the maxed drink. Check totals without
    // requiring a particular random outcome. Stage 26301 normally drops neither of these items.
    private void VariableDrops()
    {
        var (kind, buff, item, min) = scenario == "cafe-americano" ? (3u, 12u, 8328u, 1u) : (6u, 24u, 49u, 2u);
        var cafe = Ask(new CS_LobbyGetCafeInfo()).OfType<SC_LobbyGetCafeInfo>().Single();
        for (uint level = cafe.FFNCCJADIDB[kind] + 1; level <= 4; level++)
            Check($"upgrade drink {kind} to {level}", Ask(new CS_LobbyCafeCoffeeUpgrade { Type = kind })
                .Any(m => m is SC_LobbyCafeCoffeeUpgrade));
        Check($"brewed max-level drink {kind}", Ask(new CS_LobbyCafeMakeCoffee { Type = kind })
            .OfType<SC_LobbyCafeMakeCoffee>().SingleOrDefault()?.FMICMDLIOJD == buff);

        // A new account cannot sweep this stage until its first victory.
        StartPaid();
        var win = ResolvePaid(BattleResult.Win);
        Check($"paid victory grants item {item} in range", win?.BattleResult == BattleResult.Win
            && win.OtherDrop.Any(d => d.ItemId == item && d.ItemNum >= min && d.ItemNum <= min + 1)
            && win.OtherDrop.Any(d => d.ItemId == 2 && d.ItemNum == 315));

        foreach (uint runs in new[] { 1u, 9u })
        {
            var raid = Ask(new CS_Raid { StcStageId = 26301, RaidTimes = runs }).OfType<SC_Raid>().SingleOrDefault();
            var loot = raid?.Drops.Drop.DropCache.SelectMany(d => d.Cache).ToList();
            var bonus = loot?.Where(d => d.ItemId == item).ToArray();
            Check($"{runs} sweeps, item {item} x{bonus?.FirstOrDefault()?.ItemNum} within range, credits separate",
                bonus is { Length: 1 } && bonus[0].ItemNum >= runs * min && bonus[0].ItemNum <= runs * (min + 1)
                && loot!.Any(d => d.ItemId == 2 && d.ItemNum == 315 * runs));
        }
    }

    // Kind 67 has a 60-stamina threshold. Check the guaranteed level bonus separately from its chance roll.
    private void LongInterval()
    {
        if (scenario == "cafe-meter")
        {
            Check("order long-interval beverage", Ask(new CS_LobbyCafeMakeCoffee { Type = 67 }).Any(m => m is SC_LobbyCafeMakeCoffee { FMICMDLIOJD: 25 }));
            StartPaid();
            var victory = ResolvePaid(BattleResult.Win);
            Check("first 10 pay credits only", victory != null && victory.OtherDrop.Any(d => d.ItemId == 2 && d.ItemNum == 315)
                && !victory.OtherDrop.Any(d => d.ItemId == 228));
        }
        uint runs = scenario == "cafe-meter" ? 4u : 1u;
        var sweep = Ask(new CS_Raid { StcStageId = 26301, RaidTimes = runs }).OfType<SC_Raid>().SingleOrDefault();
        var items = sweep?.Drops.Drop.DropCache.SelectMany(d => d.Cache).ToList();
        Check("credits once per ten, at most one 228 after sixty", items != null
            && items.Any(d => d.ItemId == 2 && d.ItemNum == runs * 315)
            && items.Where(d => d.ItemId == 228).Sum(d => (long)d.ItemNum) <= (runs == 4 ? 0 : 1));
    }

    // Start with a clean veteran account. Advance one game day for -next, then reconnect for -check.
    private void Bedroom()
    {
        const CommonQuestCounters.Types.Type bedroom = CommonQuestCounters.Types.Type.LobbyBedRoom;
        CommonQuestCounters? DrinkPanel(bool firstRead = false)
        {
            var reply = Ask(new CS_QuestCount());
            var counters = reply.OfType<SC_QuestCount>().FirstOrDefault()?.Quest.Counters;
            var panel = counters?.SingleOrDefault(c => c.Type == bedroom);
            var season = counters?.SingleOrDefault(c => c.Type == CommonQuestCounters.Types.Type.DarkovSeason);
            // On login the client needs its background before the counter syncs (R-55).
            if (firstRead)
            {
                var background = Ask(new CS_BackgroundInfo());
                int index = background.FindIndex(m => m is SC_BackgroundInfo);
                Check("bedroom counters wait for the login background", index >= 0
                    && !reply.Concat(background.Take(index)).OfType<SC_PlayerStatusCounterSync>()
                        .Any(s => s.Watchers.Any(w => w.SystemId == 90)));
                reply = background;
            }
            Check("season counters still sync alongside bedroom tasks", season != null
                && reply.OfType<SC_PlayerStatusCounterSync>().Any(s => s.Watchers.Any(w => w.SystemId == 92)));
            var progress = reply.OfType<SC_PlayerStatusCounterSync>()
                .SelectMany(s => s.Watchers.Where(w => w.SystemId == 90 && w.UniqueId is (>= 58 and <= 71) or (>= 75 and <= 78))
                    .Select(w => (w.UniqueId, s.Num))).ToArray();
            Check("all drink and heat bedroom counters match the reward panel", panel != null
                && progress.Length == 18 && panel.JGOJBNHMJJH.Count == 18
                && panel.JGOJBNHMJJH.All(task => progress.Any(p => p.UniqueId == task.Key && p.Num == task.Value)));
            return panel;
        }
        var single = new CS_CommonQuestTakeReward { Type = bedroom, QuestId = { 58u, 58u, 59u, 1u } };
        var batch = new CS_MultiQuestTypeTakeReward { Types_ = { bedroom } };
        var initial = DrinkPanel(firstRead: true);
        int claimed = scenario == "cafe-bedroom" ? 0 : scenario == "cafe-bedroom-next" ? 1 : 2;
        Check("bedroom drink milestones survive login", initial?.JGOJBNHMJJH.Count == 18 && initial.Rewards.Count == claimed
            && initial.Rewards.Count(kv => kv.Value) == claimed
            && initial.JGOJBNHMJJH.GetValueOrDefault(71u, -1L) == claimed);
        if (claimed == 0)
            Check("cannot claim before brewing", !Ask(single).Any(m => m is SC_CommonQuestTakeReward or SC_DropCollect));

        if (claimed < 2)
        {
            var cup = new CS_LobbyCafeMakeCoffee { Type = 1 };
            var first = Ask(cup);
            Check("brewing refreshes the bedroom watcher", first.OfType<SC_PlayerStatusCounterSync>()
                .Any(c => c.Num == claimed + 1 && c.Watchers.Any(w => w.SystemId == 90 && w.UniqueId == 59)));
            Check("only the newly completed bedroom reward becomes available live",
                first.OfType<SC_CommonQuestCountUpdate>().Any(m => m.Counters?.Type == bedroom
                    && m.Counters.Rewards.Count == 1 && m.Counters.Rewards.TryGetValue(58u + (uint)claimed, out var taken) && !taken));
            var retry = Ask(cup);
            Check("retry returns the drink without another reward update", retry.Any(m => m is SC_LobbyCafeMakeCoffee)
                && !retry.OfType<SC_CommonQuestCountUpdate>().Any(m => m.Counters?.Type == bedroom));
            var panel = DrinkPanel();
            Check("one progress per day, capped at each target", panel?.JGOJBNHMJJH.GetValueOrDefault(58u) == 1
                && panel.JGOJBNHMJJH.GetValueOrDefault(59u) == claimed + 1 && panel.Rewards.Count(kv => kv.Value) == claimed
                && panel.Rewards.Count == claimed + 1 && !panel.Rewards.ContainsKey(60u));
            var take = claimed == 0 ? Ask(single) : Ask(batch);
            Check("take only completed drink milestones", (claimed == 0
                ? take.OfType<SC_CommonQuestTakeReward>().Any(r => r.Type == bedroom && r.QuestId.SequenceEqual(new[] { 58u }))
                : take.OfType<SC_MultiQuestTypeTakeReward>().Any(r => r.Types_.Contains(bedroom)))
                && take.OfType<SC_Items>().Any(m => m.Items.GetValueOrDefault(91074u) == (claimed + 1) * 5)
                && take.OfType<SC_DropCollect>().Any());
        }
        Check("single and batch retries never double pay", !Ask(single).Any(m => m is SC_CommonQuestTakeReward or SC_DropCollect)
            && !Ask(batch).Any(m => m is SC_DropCollect || m is SC_Items items && items.Items.ContainsKey(91074u)));
        var finalPanel = DrinkPanel();
        Check("persist only eligible claims", finalPanel?.Rewards.GetValueOrDefault(58u) == true
            && finalPanel.Rewards.GetValueOrDefault(59u) == (claimed > 0) && !finalPanel.Rewards.ContainsKey(60u));
    }

    // A clean veteran with 1,200 units of 1610000. Reconnect for -check after advancing the heat week.
    private void BedroomHeat()
    {
        const CommonQuestCounters.Types.Type bedroom = CommonQuestCounters.Types.Type.LobbyBedRoom;
        var claim = new CS_CommonQuestTakeReward { Type = bedroom, QuestId = { 75u, 75u, 76u } };
        var batch = new CS_MultiQuestTypeTakeReward { Types_ = { bedroom, bedroom } };
        if (scenario == "cafe-bedroom-heat")
        {
            Check("cannot collect heat early", !Ask(claim).Any(m => m is SC_CommonQuestTakeReward or SC_DropCollect));
            var cup = Ask(new CS_LobbyCafeMakeCoffee { Type = 1 });
            Check("first cup grants 40 heat", cup.OfType<SC_LobbyQuestHeatUpdate>().Any(h => h.MODEFLLOFOL == 40));
            for (uint kind = 1; kind <= 4; kind++)
            {
                var reply = Ask(new CS_LobbyCafeCoffeeUpgrade { Type = kind });
                uint total = Math.Min(100u, 40 + 20 * kind);
                Check($"upgrade {kind} credits only actual heat", reply.Any(m => m is SC_LobbyCafeCoffeeUpgrade)
                    && reply.OfType<SC_LobbyQuestHeatUpdate>().Sum(h => (long)h.MODEFLLOFOL) == (kind == 4 ? 0 : 20));
                if (kind <= 3)
                    Check($"live heat watchers reach {total}", reply.OfType<SC_PlayerStatusCounterSync>()
                        .Any(s => s.Num == total && s.Watchers.Count(w => w.SystemId == 90 && w.UniqueId is >= 75 and <= 78) == 4));
                Check($"first heat reward ready exactly at threshold {kind}",
                    reply.OfType<SC_CommonQuestCountUpdate>().Any(m => m.Counters?.Type == bedroom
                        && m.Counters.Rewards.TryGetValue(75u, out bool taken) && !taken) == (kind == 3));
            }
            var result = Ask(claim);
            Check("claim 100 heat once and leave 200 locked", result.OfType<SC_CommonQuestTakeReward>()
                .Any(r => r.Type == bedroom && r.QuestId.SequenceEqual(new[] { 75u }))
                && result.OfType<SC_Items>().Any(m => m.Items.GetValueOrDefault(91074u) == 5));
            Check("batch takes only the remaining drink reward", Ask(batch).OfType<SC_Items>()
                .Any(m => m.Items.GetValueOrDefault(91074u) == 10));
        }
        var panel = Ask(new CS_QuestCount()).OfType<SC_QuestCount>().FirstOrDefault()?.Quest.Counters.SingleOrDefault(c => c.Type == bedroom);
        Check("heat is cumulative and distinct from drinks", panel != null
            && panel.Rewards.GetValueOrDefault(75u) && panel.Rewards.GetValueOrDefault(58u) && !panel.Rewards.ContainsKey(76u)
            && Enumerable.Range(75, 4).All(id => panel.JGOJBNHMJJH.GetValueOrDefault((uint)id) == 100)
            && panel.JGOJBNHMJJH.GetValueOrDefault(71u) == 1, panel?.ToString() ?? "missing bedroom panel");
        Check("heat retries do not grant materials", !Ask(claim).Concat(Ask(batch))
            .Any(m => m is SC_DropCollect || m is SC_Items items && items.Items.ContainsKey(91074u)));
    }

    // Precondition for -all: thirteen prior drinks, no claims, fresh game day.
    private void BedroomBatch()
    {
        const CommonQuestCounters.Types.Type bedroom = CommonQuestCounters.Types.Type.LobbyBedRoom;
        var cup = Ask(new CS_LobbyCafeMakeCoffee { Type = 1 });
        Check("fourteenth cup updates the last watcher", cup.OfType<SC_PlayerStatusCounterSync>()
            .Any(c => c.Num == 14 && c.Watchers.Any(w => w.SystemId == 90 && w.UniqueId == 71)));
        var paid = Ask(new CS_MultiQuestTypeTakeReward { Types_ = { bedroom, bedroom } });
        Check("fourteen distinct rewards despite a repeated tab", paid.OfType<SC_Items>()
            .Any(m => m.Items.GetValueOrDefault(91074u) == 70) && paid.OfType<SC_DropCollect>().Any());
        var panel = Ask(new CS_QuestCount()).OfType<SC_QuestCount>()
            .FirstOrDefault()?.Quest.Counters.SingleOrDefault(c => c.Type == bedroom);
        Check("all drink milestones paid and capped", panel != null && Enumerable.Range(58, 14)
            .All(id => panel.Rewards.GetValueOrDefault((uint)id) && panel.JGOJBNHMJJH.GetValueOrDefault((uint)id) == id - 57));
    }

    private void Difficult()
    {
        Check("active drink for difficult sweeps", Ask(new CS_LobbyCafeMakeCoffee { Type = 1 }).Any(m => m is SC_LobbyCafeMakeCoffee { FMICMDLIOJD: 1 }));
        var empty = Ask(new CS_DifficultChapterRaid { Chapter = 101, Num = 0 });
        Check("no bonus on an empty sweep", empty.OfType<SC_DifficultChapterRaid>().Any(r => r.TotalNum == 0)
            && !empty.OfType<SC_ResourceUpdate>().Any(u => u.ResourceEx.ContainsKey(25u) || u.ResourceEx.ContainsKey(2u)));
        var loginResource = login.Select(p => p.Message).OfType<SC_Resource>().FirstOrDefault();
        var chapter = Ask(new CS_DifficultChapterRaid { Chapter = 101, Num = 1 });
        int Balance(uint id) => chapter.OfType<SC_ResourceUpdate>().Where(u => u.ResourceEx.ContainsKey(id))
            .Select(u => u.ResourceEx[id]).LastOrDefault(-1);
        Check("chapter sweep adds both bonuses for 20 stamina", chapter.OfType<SC_DifficultChapterRaid>().Any(r => r.TotalNum == 1)
            && loginResource != null && Balance(25) == loginResource.Res.ResourceEx[25] + 190
            && Balance(2) == loginResource.Res.ResourceEx[2] + 630, $"25={Balance(25)} 2={Balance(2)}");
        Ask(new CS_DifficultUnlockStory { StoryId = 24101 });
        var story = Ask(new CS_DifficultStoryRaid { StageId = 24101, Num = 2 }).OfType<SC_DifficultStoryRaid>().FirstOrDefault();
        var loot = story?.Drop?.Drop?.DropCache.SelectMany(d => d.Cache).ToList();
        Check("two story sweeps include both bonuses for 40 stamina", story?.Num == 2 && loot != null
            && loot.Any(d => d.ItemId == 25 && d.ItemNum == 380) && loot.Any(d => d.ItemId == 2 && d.ItemNum == 1260));
    }
}
