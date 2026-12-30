using Griffin.Common.Proto;

namespace Griffin.ProtocolSmoke;

// Use a new veteran account with paid stage entry and the corresponding test season.
internal sealed class GuildTicketSmoke(GameClient main, Action<string, bool, string> check)
{
    private void Check(string name, bool pass, string detail = "") => check(name, pass, detail);

    public void Run(bool activeSeason)
    {
        main.Send(new CS_GetGuildBattleMissionInfo());
        var visitor = main.ReadThroughSync().Select(p => p.Message).ToList();
        Check("tickets: looking before joining a guild cannot pre-claim the daily refill",
            visitor.OfType<SC_GetGuildBattleMissionInfo>().Any()
            && !visitor.OfType<SC_Items>().Any(m => m.Items.ContainsKey(800002u)));
        main.Send(new CS_BuyGuildBattleTicket());
        var rejected = main.ReadThroughSync().Select(p => p.Message).ToList();
        Check("tickets: a non-member cannot buy a ticket or spend currency",
            rejected.Any(m => m is SC_ReportError) && !rejected.Any(m => m is SC_BuyGuildBattleTicket or SC_Items or SC_ResourceUpdate));

        main.Send(new CS_CreateGuild { Name = "T" + Guid.NewGuid().ToString("N")[..8], CPAHOGDFLFH = 1, NDIFIFKGALK = 1 });
        Check("tickets: created a test guild", main.ReadThroughSync().Any(p => p.Message is SC_CreateGuild { GuildId: > 0 }));
        // A new guild opens the battle panel before the first mission-info reply can update its counter.
        main.Send(new CS_GuildInfo());
        var opening = main.ReadThroughSync().Select(p => p.Message).ToList();
        var grants = opening.OfType<SC_Items>().Where(m => m.Items.ContainsKey(800002u)).ToList();
        int guildIndex = opening.FindIndex(m => m is SC_GuildInfo);
        Check("tickets: guild info first, then the daily balance before entering battle, no grant out of season",
            guildIndex >= 0 && (activeSeason
                ? grants.Count == 1 && grants[0].Items[800002u] == 2 && opening.IndexOf(grants[0]) > guildIndex
                : grants.Count == 0));

        main.Send(new CS_GetGuildBattleMissionInfo());
        var panel = main.ReadThroughSync().Select(p => p.Message).ToList();
        var missionInfo = panel.OfType<SC_GetGuildBattleMissionInfo>().FirstOrDefault();
        Check("tickets: the season matches the fixture", missionInfo is not null && (missionInfo.SeasonId > 0) == activeSeason);
        Check("tickets: mission info does not grant a second balance",
            !panel.OfType<SC_Items>().Any(m => m.Items.ContainsKey(800002u)));

        if (!activeSeason)
        {
            main.Send(new CS_BuyGuildBattleTicket());
            var closed = main.ReadThroughSync().Select(p => p.Message).ToList();
            Check("tickets: a closed season refuses purchases without a charge",
                closed.Any(m => m is SC_ReportError) && !closed.Any(m => m is SC_BuyGuildBattleTicket or SC_Items or SC_ResourceUpdate));
        }

        // Stage 80011 and mission 10001 describe the same one-ticket entry.
        for (int attempt = 0; attempt < (activeSeason ? 3 : 1); attempt++)
        {
            main.Send(new CS_StageStart { StcStageId = 80011, Other = new StageOther { Guild = new Loot { JGAFCKGBLCM = 10001 } } });
            var reply = main.ReadThroughSync().Select(p => p.Message).ToList();
            var tickets = reply.OfType<SC_Items>().Where(m => m.Items.ContainsKey(800002u)).Select(m => m.Items[800002u]).ToList();
            if (!activeSeason || attempt == 2)
            {
                var expectedError = activeSeason ? HNINDAOJCKP.GuildWarTicketNotEnough : HNINDAOJCKP.GuildBattleSeasonEnd;
                Check("tickets: a refused mission costs nothing", !reply.OfType<SC_StageStart>().Any() && tickets.Count == 0
                    && reply.OfType<SC_ReportError>().Any(e => e.ErrorNo == (int)expectedError));
                break;
            }

            // A late status sync from the previous result can precede the new mission.
            int startIndex = reply.FindIndex(m => m is SC_StageStart);
            int debitIndex = reply.FindIndex(m => m is SC_Items items && items.Items.ContainsKey(800002u));
            Check($"tickets: mission {attempt + 1} starts before a single ticket debit",
                startIndex >= 0 && debitIndex > startIndex && reply.OfType<SC_StageStart>().Count() == 1
                    && !reply.OfType<SC_ReportError>().Any() && tickets.Count == 1 && tickets[0] == 1 - attempt,
                $"startIndex={startIndex} debitIndex={debitIndex} remaining={string.Join(',', tickets)}");
            if (!reply.OfType<SC_StageStart>().Any()) return;
            main.Send(new CS_StageResult { BattleResult = BattleResult.Win, Count = 1, StageProgress = new StageProgress { Points = 3000 } });
            Check("tickets: mission result recorded", main.ReadThroughSync().Any(p =>
                p.Message is SC_StageResult { StageOther.Guild.LINAMHCCBPL: 3000 }));
        }
        if (activeSeason)
        {
            main.Send(new CS_BuyGuildBattleTicket());
            var paid = main.ReadThroughSync().Select(p => p.Message).ToList();
            Check("tickets: a member can buy one ticket after spending both",
                paid.Any(m => m is SC_BuyGuildBattleTicket)
                && paid.OfType<SC_Items>().SingleOrDefault(m => m.Items.ContainsKey(800002u))?.Items[800002u] == 1);
        }
    }
}
