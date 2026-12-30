using Google.Protobuf;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using static Griffin.GameServer.Services.GuildService;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The guild battle (尘烟前线, R-80). Tickets are available during the active window in
    /// <c>GuildBattleBaseData</c> (columns 2 and 4). Outside the window, the last season can still be viewed.
    /// <c>GuildBattleMissionData</c> (column 2 stage, 5 score grades, 7 best score, 8..12 the reward of each grade). Every battle of a member adds
    /// its score to the member and to the guild; <c>GuildIndividualrewardCData</c> / <c>GuildGuildrewardCData</c> (column 3 score, 4 reward) are
    /// claimed once a season. When the season changes the guild gets the rank supply (804001..804005 by <c>GuildBattleRankData</c>, the top
    /// 5/10/20/50% and the rest) and the scores start again. A battle costs one 参战机会 (800002): two a day (GuildSettingData column 20), more
    /// bought for the price of column 21.
    /// </summary>
    public sealed class GuildBattleService(IGuildService guilds, ITableService tables, IAccountStateService accountState, IItemUseService items,
        IItemService inventory, IRewardService rewards) : IGuildBattleService
    {
        public const uint TicketItem = 800002;
        private const string TicketDayKey = "guild.battle.ticket-day";

        public sealed class MemberBattle
        {
            public uint Season { get; set; }
            public ulong Score { get; set; }
            public HashSet<uint> Individual { get; set; } = [];
            public HashSet<uint> GuildRewards { get; set; } = [];
            public HashSet<uint> Cleared { get; set; } = [];
        }

        public sealed class Record
        {
            public ulong Id { get; set; }
            public uint Uid { get; set; }
            public uint Mission { get; set; }
            public uint Score { get; set; }
            public uint Buff { get; set; }
            public long Time { get; set; }
            public uint Season { get; set; }
            public List<uint> Guns { get; set; } = [];
        }

        /// <summary>The GuildBattle season currently inside its official open window (col 2 start .. col 4 end), or null when between seasons (e.g. during 拓界征途).</summary>
        public GuildBattleBaseData? ActiveSeason()
        {
            ulong now = (ulong)Now();
            return tables.GetTable<GuildBattleBaseData>()
                .OrderBy(r => TableFields.I(r, 2))
                .FirstOrDefault(r => TableFields.U64(r, 2) <= now && now < TableFields.U64(r, 4));
        }

        public uint ActiveSeasonId() => ActiveSeason()?.Id ?? 0;

        public GuildBattleBaseData? Season()
        {
            if (ActiveSeason() is { } active)
                return active;
            long now = Now();
            List<GuildBattleBaseData> rows = tables.GetTable<GuildBattleBaseData>().OrderBy(r => TableFields.I(r, 2)).ToList();
            return rows.LastOrDefault(r => TableFields.U64(r, 2) <= (ulong)now) ?? rows.FirstOrDefault();
        }

        public uint SeasonId() => Season()?.Id ?? 0;

        public GuildBattleMissionData? Mission(uint id) => tables.GetTable<GuildBattleMissionData>().FirstOrDefault(m => m.Id == id);

        public GuildBattleMissionData? MissionOfStage(uint stage) => tables.GetTable<GuildBattleMissionData>().FirstOrDefault(m => TableFields.U(m, 2) == stage);

        /// <summary>Closes the previous season of the guild when a new one began: rank supply by its score, then everything starts again.</summary>
        private void Settle(Guild guild, uint season)
        {
            if (guild.BattleSeason == season)
                return;
            if (guild.BattleSeason != 0 && guild.BattleScore > 0)
            {
                List<Guild> all = guilds.All().Where(g => g.BattleSeason == guild.BattleSeason && g.BattleScore > 0).ToList();
                int rank = all.Count(g => g.BattleScore > guild.BattleScore) + 1;
                double share = all.Count == 0 ? 1 : (double)rank / all.Count;
                // GuildBattleRankData type 1: column 3 = share of guilds in ten-thousandths (500 = the top 5%), column 4 = the supply
                uint supply = 0;
                foreach (GuildBattleRankData row in tables.GetTable<GuildBattleRankData>().Where(r => TableFields.U(r, 2) == 1).OrderBy(r => TableFields.U(r, 3)))
                    if (share * 10000 <= TableFields.U(row, 3))
                    {
                        supply = TableFields.U(row, 4);
                        break;
                    }
                if (supply == 0)
                    supply = tables.GetTable<GuildBattleRankData>().Where(r => TableFields.U(r, 2) == 1).Select(r => TableFields.U(r, 4)).DefaultIfEmpty(804005u).Max();
                if (guilds.SupplyRow(supply) is not null)
                    guilds.AddSupply(guild, supply, 0);
            }
            guild.BattleSeason = season;
            guild.BattleScore = 0;
            guild.BattleMembers.Clear();
            guild.BattleRecords.Clear();
        }

        private static MemberBattle Member(Guild guild, uint uid, uint season)
        {
            if (!guild.BattleMembers.TryGetValue(uid, out MemberBattle? member) || member.Season != season)
                guild.BattleMembers[uid] = member = new MemberBattle { Season = season };
            return member;
        }

        /// <summary>Two battle chances a day (GuildSettingData column 20), given the first time the player looks at the mode that day.</summary>
        public void DailyTickets(uint uid, List<IMessage> push)
        {
            lock (AccountLock.For(uid))
            {
                string today = Today();
                if (accountState.Get<string>(uid, TicketDayKey) == today)
                    return;

                int daily = (int)Math.Max(1, Setting(20));
                int have = inventory.GetBalance(uid, TicketItem);
                if (have >= daily || rewards.Grant(uid, TicketItem, daily - have, push).Granted)
                    accountState.Set(uid, TicketDayKey, today);
            }
        }

        private uint Setting(int column) => tables.GetTable<GuildSettingData>().FirstOrDefault() is { } row ? TableFields.U(row, column) : 0;

        public SC_GetGuildBattleMissionInfo Info(uint uid)
        {
            uint season = ActiveSeasonId();
            if (season == 0)
                return new SC_GetGuildBattleMissionInfo();
            SC_GetGuildBattleMissionInfo reply = new() { SeasonId = season, IOLHEKBEICG = 1 };
            guilds.Edit<bool>((all, _) =>
            {
                Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null)
                    return (false, false);
                Settle(guild, season);
                MemberBattle member = Member(guild, uid, season);
                reply.LOBPPGFMEDH = (uint)Math.Min(member.Score, uint.MaxValue);
                reply.DPLLIJABLHM = guild.BattleScore;
                reply.PDECLNCELBO.AddRange(member.Individual);
                reply.OBGPLFLAPIO.AddRange(member.GuildRewards);
                reply.LCGEFMPENGL.AddRange(member.Cleared);
                return (true, true);
            });
            return reply;
        }

        private HNINDAOJCKP? TicketError(uint uid)
        {
            if (guilds.Of(uid) is null)
                return HNINDAOJCKP.GuildNotJoin;
            return ActiveSeasonId() == 0 ? HNINDAOJCKP.GuildBattleSeasonEnd : null;
        }

        public HNINDAOJCKP? BeginMission(uint uid, List<IMessage> push)
        {
            if (TicketError(uid) is { } error)
                return error;
            lock (AccountLock.For(uid))
            {
                DailyTickets(uid, push);
                return items.Spend(uid, new Dictionary<uint, int> { [TicketItem] = 1 }, push)
                    ? null : HNINDAOJCKP.GuildWarTicketNotEnough;
            }
        }

        /// <summary>The end of a mission battle: the score (capped to the mission's best, column 7), its grade and reward, the member's and the guild's score.</summary>
        public Loot? End(uint uid, uint stage, uint missionHint, uint buff, uint score, IEnumerable<uint> guns, List<IMessage> push)
        {
            GuildBattleMissionData? mission = (missionHint != 0 ? Mission(missionHint) : null) ?? MissionOfStage(stage);
            if (mission is null)
                return null;
            uint best = TableFields.U(mission, 7);
            if (best > 0)
                score = Math.Min(score, best);
            IReadOnlyList<uint> grades = TableFields.List(mission, 5);
            int grade = grades.Count(g => score >= g);
            uint season = SeasonId();
            List<(uint Item, int Count)> granted = [];
            bool ok = guilds.Edit<bool>((all, _) =>
            {
                Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null)
                    return (false, false);
                Settle(guild, season);
                MemberBattle member = Member(guild, uid, season);
                member.Score += score;
                if (grade > 0)
                    member.Cleared.Add(mission.Id);
                guild.BattleScore += score;
                guild.BattleRecords.Add(new Record { Id = (ulong)guild.BattleRecords.Count + 1, Uid = uid, Mission = mission.Id, Score = score, Buff = buff, Time = Now(), Season = season, Guns = [.. guns] });
                if (guild.BattleRecords.Count > 200)
                    guild.BattleRecords.RemoveRange(0, guild.BattleRecords.Count - 200);
                // columns 8..12: the reward of the grade reached (column 8 = no grade, 9..12 = grades 1..4)
                foreach ((uint item, uint count) in TableFields.Map(mission, 8 + Math.Min(grade, 4)))
                {
                    granted.Add((item, (int)count));
                    if (item == 800001)
                    {
                        guilds.AddExp(guild, count);
                        if (guild.Members.TryGetValue(uid, out Member? m))
                            m.Reputation += count;
                    }
                }
                return (true, true);
            });
            if (!ok)
                return null;
            foreach ((uint item, int count) in granted)
                rewards.Grant(uid, item, count, push);
            return new Loot { JGAFCKGBLCM = mission.Id, BuffId = buff, LINAMHCCBPL = score, CHGOHAHGGHJ = (uint)grade };
        }

        /// <summary>Claims a score reward of the season (individual or guild one) once, when the score reached it.</summary>
        public List<uint> Claim(uint uid, uint id, bool all, bool guildReward, List<IMessage> push)
        {
            uint season = SeasonId();
            List<uint> claimed = [];
            List<(uint Item, int Count)> granted = [];
            guilds.Edit<bool>((guildsById, _) =>
            {
                Guild? guild = guildsById.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null)
                    return (false, false);
                Settle(guild, season);
                MemberBattle member = Member(guild, uid, season);
                IEnumerable<IMessage> rows = guildReward
                    ? tables.GetTable<GuildGuildrewardCData>()
                    : tables.GetTable<GuildIndividualrewardCData>();
                ulong score = guildReward ? guild.BattleScore : member.Score;
                HashSet<uint> taken = guildReward ? member.GuildRewards : member.Individual;
                foreach (IMessage row in rows)
                {
                    uint rowId = TableFields.U(row, 1);
                    uint threshold = TableFields.U(row, 3);
                    if ((!all && rowId != id) || taken.Contains(rowId) || score < threshold)
                        continue;
                    taken.Add(rowId);
                    claimed.Add(rowId);
                    if (TableFields.Value(row, 4) is IMessage reward)
                    {
                        IReadOnlyList<uint> ids = TableFields.List(reward, 1), counts = TableFields.List(reward, 2);
                        for (int i = 0; i < Math.Min(ids.Count, counts.Count); i++)
                        {
                            granted.Add((ids[i], (int)counts[i]));
                            if (ids[i] == 800001)
                            {
                                guilds.AddExp(guild, counts[i]);
                                if (guild.Members.TryGetValue(uid, out Member? m))
                                    m.Reputation += counts[i];
                            }
                        }
                    }
                }
                return (claimed.Count > 0, true);
            });
            foreach ((uint item, int count) in granted)
                rewards.Grant(uid, item, count, push);
            return claimed;
        }

        /// <summary>One more battle chance for the price of GuildSettingData column 21.</summary>
        public HNINDAOJCKP? BuyTicket(uint uid, List<IMessage> push)
        {
            if (TicketError(uid) is { } error)
                return error;

            Dictionary<uint, int> price = [];
            if (tables.GetTable<GuildSettingData>().FirstOrDefault() is { } row)
                foreach ((uint item, uint count) in TableFields.Map(row, 21))
                {
                    if (item == 0 || count is 0 or > int.MaxValue)
                        return HNINDAOJCKP.ClientInputInvalid;
                    price[item] = (int)count;
                }
            if (price.Count == 0 || !tables.GetTable<ItemData>().Any(item => item.Id == TicketItem))
                return HNINDAOJCKP.ClientInputInvalid;

            lock (AccountLock.For(uid))
            {
                if (!items.Spend(uid, price, push))
                    return HNINDAOJCKP.ItemNotEnough;
                // A purchase made before the panel opens must add to the daily allowance.
                DailyTickets(uid, push);
                rewards.Grant(uid, TicketItem, 1, push);
                return null;
            }
        }

        public IReadOnlyList<Record> Records(uint uid)
        {
            uint season = SeasonId();
            return guilds.Of(uid) is { } guild && guild.BattleSeason == season ? guild.BattleRecords.AsReadOnly() : [];
        }

        public IReadOnlyList<(uint Uid, ulong Score)> MemberScores(uint uid)
        {
            uint season = SeasonId();
            if (guilds.Of(uid) is not { } guild || guild.BattleSeason != season)
                return [];
            return guild.BattleMembers.Where(m => m.Value.Season == season).Select(m => (m.Key, m.Value.Score)).OrderByDescending(m => m.Score).ToList();
        }
    }

    public interface IGuildBattleService : IGameService
    {
        uint ActiveSeasonId();
        uint SeasonId();
        GuildBattleMissionData? MissionOfStage(uint stage);
        void DailyTickets(uint uid, List<IMessage> push);
        SC_GetGuildBattleMissionInfo Info(uint uid);
        HNINDAOJCKP? BeginMission(uint uid, List<IMessage> push);
        Loot? End(uint uid, uint stage, uint missionHint, uint buff, uint score, IEnumerable<uint> guns, List<IMessage> push);
        List<uint> Claim(uint uid, uint id, bool all, bool guildReward, List<IMessage> push);
        HNINDAOJCKP? BuyTicket(uint uid, List<IMessage> push);
        IReadOnlyList<GuildBattleService.Record> Records(uint uid);
        IReadOnlyList<(uint Uid, ulong Score)> MemberScores(uint uid);
    }
}
