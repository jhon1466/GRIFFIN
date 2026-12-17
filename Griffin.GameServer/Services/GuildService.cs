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
        ConnectionManager connections) : IGuildService
    {
        private const string Key = "guilds.v1";
        private static readonly object Gate = new();

        public sealed class Member
        {
            public int Job { get; set; } = (int)BLPACHOMKPJ.JobNormal;
            public long JoinedAt { get; set; }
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

            public uint Leader => Members.FirstOrDefault(m => m.Value.Job == (int)BLPACHOMKPJ.JobLeader).Key;
        }

        private sealed class Data
        {
            public ulong NextId { get; set; } = 100001;
            public Dictionary<ulong, Guild> Guilds { get; set; } = [];
        }

        private Data Load() => store.Get<Data>(Key) ?? new Data();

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
                if (row.Level == guild.Level && TableFields.U(row, column) is var value and not 0)
                    return value;
            return fallback;
        }

        public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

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
            User user = new()
            {
                Uid = uid,
                Name = string.IsNullOrWhiteSpace(profile.Name) ? "griffin" : profile.Name,
                Level = 60,
                Sex = Sex.Female,
                Birthday = profile.Birthday ?? 101,
                Portrait = profile.Portrait ?? 21089,
                PortraitFrame = profile.PortraitFrame ?? 24164,
                Motto = profile.Motto ?? string.Empty,
                GunNum = (uint)(account?.Guns.Count ?? 0),
                GuildId = guild?.Id ?? 0,
                GuildName = guild?.Name ?? string.Empty,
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
            PBMLPPJBCHN = guild.CreatedAt,
            GBJBCGBOMAC = guild.Declaration,
            FFFHMCINLBK = guild.AutoApprove,
            IDBBNMIDLAE = { guild.Tags },
            DMBCJBNCGPE = { guild.Signs },
            FKMGNLFONKO = guild.JoinType,
            LBCCLINKDMP = guild.JoinLevel,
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
            LBCCLINKDMP = guild.JoinLevel,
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
    }
}
