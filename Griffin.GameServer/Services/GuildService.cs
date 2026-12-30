using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Table;
using Griffin.Database.Entities;
using Griffin.Database.Services;
using Google.Protobuf;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Real guilds shared by every account of the server (until now each account was shown as a member of one fixed guild "Griffin" and creating or
    /// joining was refused). The guilds live in <see cref="IServerStateStore"/> under one key; a static lock serializes the changes because several
    /// players act on the same guild from different connections. Limits come from <c>GuildLevelData</c> (column 4 members, column 5 managers) (R-78).
    /// </summary>
    public sealed class GuildService(IServerStateStore store, IAccountService accounts, IProfileService profiles, ITableService tables,
        ConnectionManager connections, IAccountStateService accountState, IPlayerLevelService playerLevel) : IGuildService
    {
        private const string Key = "guilds.v1";
        private static readonly object Gate = new();

        public sealed class Member
        {
            public int Job { get; set; } = (int)BLPACHOMKPJ.JobNormal;
            public long JoinedAt { get; set; }
            /// <summary>The 班组声望 the member brought to the guild (member list field 4).</summary>
            public uint Reputation { get; set; }
        }

        public sealed class Guild
        {
            public ulong Id { get; set; }
            public string Name { get; set; } = string.Empty;
            public string Declaration { get; set; } = string.Empty;
            public string Announcement { get; set; } = string.Empty;
            public uint FlagBg { get; set; }
            public uint FlagMark { get; set; }
            public bool AutoApprove { get; set; } = true;
            public uint JoinLevel { get; set; }
            public uint JoinType { get; set; } = 1;
            public List<uint> Tags { get; set; } = [];
            public List<uint> Signs { get; set; } = [];
            public uint Level { get; set; } = 1;
            public uint Exp { get; set; }
            public long CreatedAt { get; set; }
            public Dictionary<uint, Member> Members { get; set; } = [];
            public Dictionary<uint, long> Applies { get; set; } = [];
            public List<Trend> Trends { get; set; } = [];
            public List<Supply> Supplies { get; set; } = [];
            public ulong NextSupply { get; set; } = 1;
            public string LastDaily { get; set; } = string.Empty;
            /// <summary>Members who already triggered today's task supply (one per member and day).</summary>
            public Dictionary<uint, string> TaskSupplyDay { get; set; } = [];
            public uint BattleSeason { get; set; }
            public ulong BattleScore { get; set; }
            public Dictionary<uint, GuildBattleService.MemberBattle> BattleMembers { get; set; } = [];
            public List<GuildBattleService.Record> BattleRecords { get; set; } = [];
            /// <summary>The force chosen for each guild-war season (plan id).</summary>
            public Dictionary<uint, WarChoice> WarForce { get; set; } = [];

            public uint Leader => Members.FirstOrDefault(m => m.Value.Job == (int)BLPACHOMKPJ.JobLeader).Key;
        }

        /// <summary>One line of the guild's activity log (GuildTrendsData: 1 created, 2 renamed, 3 joined, 4 left, 5 kicked, 6/7 manager, 8 task supply, 9 new leader).</summary>
        public sealed class Trend
        {
            public uint Stc { get; set; }
            public List<string> Args { get; set; } = [];
            public long Time { get; set; }
        }

        public sealed class WarChoice
        {
            public uint Force { get; set; }
            public uint Uid { get; set; }
            public long Time { get; set; }
        }

        public sealed class Claim
        {
            public uint Tier { get; set; }
            public long Time { get; set; }
        }

        /// <summary>A supply package of the guild (GuildSupplyCData): every member opens it once and gets one of its three reward tiers.</summary>
        public sealed class Supply
        {
            public ulong Id { get; set; }
            public uint Stc { get; set; }
            public long CreatedAt { get; set; }
            public long Expire { get; set; }
            public uint Trigger { get; set; }
            public Dictionary<uint, Claim> Claims { get; set; } = [];
        }

        private sealed class Data
        {
            public ulong NextId { get; set; } = 100001;
            public Dictionary<ulong, Guild> Guilds { get; set; } = [];
            public bool GriffinMigrated { get; set; }
            public bool GriffinRemoved { get; set; }
        }

        private Data Load()
        {
            Data data = store.Get<Data>(Key) ?? new Data();
            if (!data.GriffinRemoved)
                RemoveAutoGriffin(data);
            return data;
        }

        /// <summary>
        /// A first version created a guild "Griffin" by itself with every existing account in it (the old fixed guild made real). Players want to
        /// create their own guilds and share its code instead, so that automatic guild is removed once (recognised by what the server gave it:
        /// name "Griffin", declaration "griffin", flag 3/4, tags 3/4/10), and nothing is created any more (R-86).
        /// </summary>
        private void RemoveAutoGriffin(Data data)
        {
            data.GriffinRemoved = true;
            foreach (Guild auto in data.Guilds.Values.Where(g => g.Name == "Griffin" && g.Declaration == "griffin" && g.FlagBg == 3 && g.FlagMark == 4
                && g.Tags.SequenceEqual([3u, 4u, 10u])).ToList())
                data.Guilds.Remove(auto.Id);
            store.Set(Key, data);
        }

        /// <summary>Reads and changes the guilds under the lock; the change is saved when <paramref name="change"/> returns true.</summary>
        public T Edit<T>(Func<Dictionary<ulong, Guild>, Func<ulong>, (bool Save, T Result)> change)
        {
            lock (Gate)
            {
                Data data = Load();
                (bool save, T result) = change(data.Guilds, () => data.NextId++);
                if (save)
                    store.Set(Key, data);
                return result;
            }
        }

        public IReadOnlyList<Guild> All()
        {
            lock (Gate)
                return Load().Guilds.Values.ToList();
        }

        public Guild? Get(ulong id)
        {
            lock (Gate)
                return Load().Guilds.GetValueOrDefault(id);
        }

        public Guild? Of(uint uid)
        {
            lock (Gate)
                return Load().Guilds.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
        }

        public uint MaxMembers(Guild guild) => LevelColumn(guild, 4, 24);

        public uint MaxManagers(Guild guild) => LevelColumn(guild, 5, 3);

        private uint LevelColumn(Guild guild, int column, uint fallback)
        {
            foreach (GuildLevelData row in tables.GetTable<GuildLevelData>())
                if (row.Id == guild.Level && TableFields.U(row, column) is var value and not 0)
                    return value;
            return fallback;
        }

        public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        /// <summary>The day of the daily reset (05:00 server time, like the daily quests).</summary>
        public static string Today() => DateTime.Now.AddHours(-5).ToString("yyyy-MM-dd");

        public string Name(uint uid)
        {
            string name = profiles.Get(uid).Name;
            return string.IsNullOrWhiteSpace(name) ? "griffin" : name;
        }

        public static void AddTrend(Guild guild, uint stc, params string[] args)
        {
            guild.Trends.Add(new Trend { Stc = stc, Args = [.. args], Time = Now() });
            if (guild.Trends.Count > 100)
                guild.Trends.RemoveRange(0, guild.Trends.Count - 100);
        }

        /// <summary>
        /// Adds guild experience (the 班组声望 item 800001 the members get from supplies). <c>GuildLevelData</c> is a ladder: row id = the guild's
        /// level stage, column 3 = experience needed to reach it, column 2 = the level shown.
        /// </summary>
        public void AddExp(Guild guild, uint amount)
        {
            guild.Exp += amount;
            List<GuildLevelData> ladder = tables.GetTable<GuildLevelData>().OrderBy(r => r.Id).ToList();
            while (ladder.FirstOrDefault(r => r.Id == guild.Level + 1) is { } next && guild.Exp >= TableFields.U(next, 3))
                guild.Level = next.Id;
        }

        public GuildSupplyCData? SupplyRow(uint stc) => tables.GetTable<GuildSupplyCData>().FirstOrDefault(r => r.Id == stc);

        public void AddSupply(Guild guild, uint stc, uint trigger) => NewSupply(guild, stc, trigger);

        private Supply NewSupply(Guild guild, uint stc, uint trigger)
        {
            GuildSupplyCData? row = SupplyRow(stc);
            uint days = row is null ? 1 : Math.Max(1, TableFields.U(row, 8));
            long now = Now();
            Supply supply = new() { Id = guild.NextSupply++, Stc = stc, CreatedAt = now, Expire = now + days * 86400, Trigger = trigger };
            guild.Supplies.Add(supply);
            guild.Supplies.RemoveAll(s => s.Expire < now - 86400);
            return supply;
        }

        /// <summary>The daily supply of the guild's level (GuildLevelData column 6), once per day: the official server sends it every morning.</summary>
        public bool EnsureDaily(Guild guild)
        {
            string today = Today();
            if (guild.LastDaily == today)
                return false;
            guild.LastDaily = today;
            uint stc = tables.GetTable<GuildLevelData>().FirstOrDefault(r => r.Id == guild.Level) is { } row ? TableFields.U(row, 6) : 801001;
            if (SupplyRow(stc) is not null)
                NewSupply(guild, stc, 0);
            return true;
        }

        /// <summary>A member finished the daily tasks (要务): the guild gets a task supply (802xxx, same step as the daily one) and the log says who.</summary>
        public void TaskSupply(uint uid)
        {
            Edit<bool>((all, _) =>
            {
                Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                string today = Today();
                if (guild is null || guild.TaskSupplyDay.GetValueOrDefault(uid) == today)
                    return (false, false);
                guild.TaskSupplyDay[uid] = today;
                uint daily = tables.GetTable<GuildLevelData>().FirstOrDefault(r => r.Id == guild.Level) is { } row ? TableFields.U(row, 6) : 801001;
                uint stc = 802000 + daily % 1000;
                if (SupplyRow(stc) is null)
                    stc = 802001;
                NewSupply(guild, stc, uid);
                AddTrend(guild, 8, Name(uid));
                return (true, true);
            });
        }

        public bool Online(uint uid) => connections.Connections.Any(c => c.Account?.Uid == uid);

        /// <summary>Sends to every connection of the account (the player may be online from the PC and the phone at once).</summary>
        public void SendTo(uint uid, IMessage message)
        {
            foreach (Connection connection in connections.Connections.Where(c => c.Account?.Uid == uid))
                connection.Send(message);
        }

        public User BuildUser(uint uid)
        {
            AccountEntity? account = accounts.GetByUid(uid);
            ProfileState profile = profiles.Get(uid);
            Guild? guild = Of(uid);
            bool fresh = accountState.Get<bool?>(uid, FreshStartOptions.StateKey) ?? FreshStartOptions.IsFresh(uid);
            uint level = playerLevel.GetLevel(uid);
            User user = new()
            {
                Uid = uid,
                Name = string.IsNullOrWhiteSpace(profile.Name)
                    ? (fresh ? FreshStartOptions.InitialName : "griffin")
                    : profile.Name,
                Level = level,
                Sex = fresh ? FreshStartOptions.InitialSex : Sex.Female,
                Birthday = profile.Birthday ?? 101,
                Portrait = profile.Portrait ?? (fresh ? 21999u : 21089u),
                PortraitFrame = profile.PortraitFrame ?? (fresh ? 0u : 24164u),
                Motto = profile.Motto ?? string.Empty,
                GunNum = (uint)(account?.Guns.Count ?? 0),
                GuildId = guild?.Id ?? 0,
                GuildName = guild?.Name ?? string.Empty,
                // the card of another player (profile, guild members, friends) needs the same fields as the player's own login: without title,
                // medal, stage, achievement level and creation time the client did not open it (official capture of 2026-12-17, R-91)
                Title = fresh ? 25001u : 25000u,
                Medal = fresh ? 22001u : 22010u,
                MaxStage = fresh ? 10106u : 31065u,
                AchievementLevel = fresh ? 1u : 16843009u,
                CreatTime = account is null ? 0 : new DateTimeOffset(DateTime.SpecifyKind(account.TimeCreated, DateTimeKind.Utc)).ToUnixTimeSeconds(),
                NewMedal = { 22081, 22082, 22083, 22084 },
                AchievementNum = { 73, 95, 120, 108, 78 },
                IDMOCOHNLDO = new User.Types.JMMLGEDCIGB { JBMNHBBGAHP = true, OHPHNKCEGCM = 1162, GPJEDMDBIIJ = 40 },
            };
            profiles.ApplyTo(uid, user);
            bool online = Online(uid);
            long last = account is null ? 0 : new DateTimeOffset(DateTime.SpecifyKind(account.TimeLastLogin, DateTimeKind.Utc)).ToUnixTimeSeconds();
            user.Status = new User.Types.LoginStatus { Online = online, LoginTime = last, LogoutTime = online ? 0 : last, SyncTime = last };
            return user;
        }

        public BinaryUser Binary(uint uid) => new()
        {
            Data = BuildUser(uid).ToByteString(),
            IHNCKKDOJLL = new MNCIHOEMEMP { IKDMNOBMIFE = 1 },
            KAEDHCMMJKP = new MPHCOCKNKGA(),
        };

        public OJHDHMDKIEK Info(Guild guild) => new()
        {
            Id = guild.Id,
            Name = guild.Name,
            Level = guild.Level,
            Exp = guild.Exp,
            NLDDNFLPMNI = guild.Announcement,
            ENPCEGHDOGP = (uint)guild.Members.Count,
            CPAHOGDFLFH = guild.FlagBg,
            NDIFIFKGALK = guild.FlagMark,
            // Capture #8 [0025]: PBMLPPJBCHN (field 11) is 0 (omitted) for normal guilds (disband/cooldown timestamp, NOT CreatedAt).
            PBMLPPJBCHN = 0,
            GBJBCGBOMAC = guild.Declaration,
            FFFHMCINLBK = guild.AutoApprove,
            IDBBNMIDLAE = { guild.Tags },
            DMBCJBNCGPE = { guild.Signs },
            FKMGNLFONKO = guild.JoinType,
            // Capture #8 (4.0.5171): field 18 carries the guild's chosen GuildWar force id (e.g. 30001)
            LBCCLINKDMP = guild.WarForce.Count > 0
                ? guild.WarForce.OrderByDescending(p => p.Key).First().Value.Force
                : guild.JoinLevel,
        };

        public DEJFJJEOHHB Brief(Guild guild) => new()
        {
            Id = guild.Id,
            Name = guild.Name,
            Level = guild.Level,
            GBJBCGBOMAC = guild.Declaration,
            ENPCEGHDOGP = (uint)guild.Members.Count,
            CPAHOGDFLFH = guild.FlagBg,
            NDIFIFKGALK = guild.FlagMark,
            FKMGNLFONKO = guild.JoinType,
            Leader = guild.Leader == 0 ? new BinaryUser() : Binary(guild.Leader),
            IDBBNMIDLAE = { guild.Tags },
            LBCCLINKDMP = guild.WarForce.Count > 0
                ? guild.WarForce.OrderByDescending(p => p.Key).First().Value.Force
                : guild.JoinLevel,
        };

        /// <summary>Tells a player that their guild changed (joined, left, kicked, renamed): the lobby and the profile show the new guild at once.</summary>
        public void Sync(uint uid)
        {
            Guild? guild = Of(uid);
            uint job = guild is not null && guild.Members.TryGetValue(uid, out Member? member) ? (uint)member.Job : 0;
            SendTo(uid, new SC_GuildSync { GuildId = guild?.Id ?? 0, GuildName = guild?.Name ?? string.Empty, GFDEDFIPEKH = job });
        }
    }

    public interface IGuildService : IGameService
    {
        T Edit<T>(Func<Dictionary<ulong, GuildService.Guild>, Func<ulong>, (bool Save, T Result)> change);
        IReadOnlyList<GuildService.Guild> All();
        GuildService.Guild? Get(ulong id);
        GuildService.Guild? Of(uint uid);
        uint MaxMembers(GuildService.Guild guild);
        uint MaxManagers(GuildService.Guild guild);
        bool Online(uint uid);
        void SendTo(uint uid, IMessage message);
        User BuildUser(uint uid);
        BinaryUser Binary(uint uid);
        OJHDHMDKIEK Info(GuildService.Guild guild);
        DEJFJJEOHHB Brief(GuildService.Guild guild);
        void Sync(uint uid);
        string Name(uint uid);
        void AddExp(GuildService.Guild guild, uint amount);
        GuildSupplyCData? SupplyRow(uint stc);
        bool EnsureDaily(GuildService.Guild guild);
        void TaskSupply(uint uid);
        void AddSupply(GuildService.Guild guild, uint stc, uint trigger);
    }
}
