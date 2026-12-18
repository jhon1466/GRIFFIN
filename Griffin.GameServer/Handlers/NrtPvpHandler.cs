using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    /// <summary>The NRT PvP arena (R-82): defence teams, rank, opponents from the server's accounts and bots. See NrtPvpService.</summary>
    public sealed class NrtPvpHandler(INrtPvpService pvp, StageHandler stages) : NrtPvpHandlerBase
    {
        public override void HandleNrtPvpStart(CS_NrtPvpStart request, Connection connection) => stages.StartNrtPvp(request, connection);

        public override void HandleNrtPvpOpponentDailyRefresh(CS_NrtPvpOpponentDailyRefresh request, Connection connection) =>
            connection.Send(new SC_NrtPvpOpponentDailyRefresh { PEPGBOMKNCN = false });

        public override void HandleNrtPvpInfo(CS_NrtPvpInfo request, Connection connection)
        {
            // The client builds its defence-team table only from nrt_pvp_defends; with none it stayed null and every panel that asks for the
            // PvP defence team (the AFK assistant's PvP row) threw a NullReferenceException each frame: there is always at least the current map.
            if (connection.Account is null)
            {
                uint map = pvp.DefaultMap();
                connection.Send(new SC_NrtPvpInfo { NrtPvpDefends = { new PvpDefend { MapId = map } }, NrtCurrMapId = map });
                return;
            }
            uint uid = connection.Account.Uid;
            NrtPvpService.State state = pvp.Load(uid);
            Dictionary<long, NrtPvpOpponent> opponents = state.Opponents.Count == 0 ? pvp.Refresh(uid, state) : pvp.Opponents(state);
            pvp.Save(uid, state);
            uint level = pvp.Level(state.Points)?.LevelId ?? 1;
            SC_NrtPvpInfo reply = new()
            {
                NrtPvpDefends = { pvp.Defends(state) },
                NextRefreshTime = state.NextRefresh,
                Rank = pvp.Rank(uid, state),
                CurrLevel = level,
                NrtCurrMapId = state.CurrMap,
                FreeTimes = state.FreeTimes,
                // official capture: the season of the arena (PlanData system 2), the highest level reached and its once-only flags; without the
                // season the map screen showed "TEXT 00:00:00" and the arena could not be entered (R-92)
                NrtPvpSeason = pvp.Season(),
                MaxLevel = Math.Max(level, state.MaxLevel),
            };
            for (uint reached = 1; reached <= Math.Max(level, state.MaxLevel); reached++)
                reply.NrtPvpOnceData[reached] = true;
            foreach ((long id, NrtPvpOpponent opponent) in opponents)
                reply.Opponents[id] = opponent;
            connection.Send(reply);
        }

        /// <summary>Saving the defence of a map (its line-ups, robots and order); the map becomes the current one.</summary>
        public override void HandleNrtPvpDefend(CS_NrtPvpDefend request, Connection connection)
        {
            if (connection.Account is null || request.Used is null)
                return;
            uint uid = connection.Account.Uid;
            NrtPvpService.State state = pvp.Load(uid);
            uint map = request.Used.MapId != 0 ? request.Used.MapId : state.CurrMap;
            request.Used.MapId = map;
            state.Defends[map] = Convert.ToBase64String(Google.Protobuf.MessageExtensions.ToByteArray(request.Used));
            state.CurrMap = map;
            pvp.Save(uid, state);
            connection.Send(new SC_NrtPvpDefend { Used = request.Used });
        }

        public override void HandleNrtPvpDefendSequence(CS_NrtPvpDefendSequence request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            NrtPvpService.State state = pvp.Load(uid);
            uint map = request.MapId != 0 ? request.MapId : state.CurrMap;
            PvpDefend defend = pvp.Defends(state).FirstOrDefault(d => d.MapId == map) ?? new PvpDefend { MapId = map };
            while (defend.NrtPvpDefend.Count <= request.Idx)
                defend.NrtPvpDefend.Add(new PvpDefendLineUp());
            defend.NrtPvpDefend[(int)request.Idx].Sequence.Clear();
            defend.NrtPvpDefend[(int)request.Idx].Sequence.AddRange(request.Queue);
            state.Defends[map] = Convert.ToBase64String(Google.Protobuf.MessageExtensions.ToByteArray(defend));
            pvp.Save(uid, state);
            connection.Send(new SC_NrtPvpDefendSequence { Used = defend });
        }

        public override void HandleNrtPvpUseCurrMap(CS_NrtPvpUseCurrMap request, Connection connection)
        {
            if (connection.Account is null)
                return;
            NrtPvpService.State state = pvp.Load(connection.Account.Uid);
            state.CurrMap = request.MapId;
            pvp.Save(connection.Account.Uid, state);
            connection.Send(new SC_NrtPvpUseCurrMap { MapId = request.MapId });
        }

        /// <summary>Refreshing the opponents: free a few times a day (the diamond refresh costs nothing here either).</summary>
        public override void HandleNrtPvpMatch(CS_NrtPvpMatch request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            NrtPvpService.State state = pvp.Load(uid);
            if (state.FreeTimes > 0 && !request.Diamond)
                state.FreeTimes--;
            Dictionary<long, NrtPvpOpponent> opponents = pvp.Refresh(uid, state);
            pvp.Save(uid, state);
            SC_NrtPvpMatch reply = new() { NextRefreshTime = state.NextRefresh, FreeTimes = state.FreeTimes };
            foreach ((long id, NrtPvpOpponent opponent) in opponents)
                reply.Opponents[id] = opponent;
            connection.Send(reply);
        }

        public override void HandleNrtPvpRandDefend(CS_NrtPvpRandDefend request, Connection connection)
        {
            uint idx = 0;
            if (connection.Account is not null && pvp.Opponents(pvp.Load(connection.Account.Uid)).TryGetValue(request.OpponentId, out NrtPvpOpponent? opponent))
                idx = (uint)Random.Shared.Next(Math.Max(1, opponent.DefendGuns.Count));
            connection.Send(new SC_NrtPvpRandDefend { OpponentId = request.OpponentId, Idx = idx });
        }

        public override void HandleNrtPvpRobots(CS_NrtPvpRobots request, Connection connection) => connection.Send(new SC_NrtPvpRobots());

        /// <summary>The last battles of the player, attacks and defences, newest first.</summary>
        public override void HandleNrtPvpHistory(CS_NrtPvpHistory request, Connection connection)
        {
            SC_NrtPvpHistory reply = new();
            if (connection.Account is not null)
            {
                IEnumerable<NrtPvpHistory> lines = pvp.History(pvp.Load(connection.Account.Uid));
                if (request.BattleId != 0)
                    lines = lines.Where(h => h.BattleId == request.BattleId);
                reply.Histories.AddRange(lines);
            }
            connection.Send(reply);
        }
    }
}
