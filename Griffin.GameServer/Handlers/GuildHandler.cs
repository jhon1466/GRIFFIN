using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;
using static Griffin.GameServer.Services.GuildService;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// Guilds shared by the accounts of the server (R-78): create, list, search, apply (or join at once when the guild approves automatically),
    /// accept or refuse applications, leave, kick, set jobs and hand over the leadership, disband and edit the guild. Every change that concerns
    /// another player is pushed to them when they are online (<c>SC_GuildSync</c>, <c>SC_GuildKick</c>).
    /// </summary>
    public sealed class GuildHandler(IGuildService guilds, IPlayerLevelService playerLevel) : GuildHandlerBase
    {
        private const int Leader = (int)BLPACHOMKPJ.JobLeader;
        private const int Manager = (int)BLPACHOMKPJ.JobManager;
        private const int Normal = (int)BLPACHOMKPJ.JobNormal;

        private static bool CanManage(Guild guild, uint uid) => guild.Members.TryGetValue(uid, out Member? m) && m.Job is Leader or Manager;

        public override void HandleGuildInfo(CS_GuildInfo request, Connection connection)
        {
            Guild? guild = connection.Account is null ? null : guilds.Of(connection.Account.Uid);
            SC_GuildInfo reply = new() { QuestId = 10004, SeasonId = 10032, ONBCNAAHJMA = 60 };
            if (guild is not null)
                reply.EGACCPJBFAD = guilds.Info(guild);
            connection.Send(reply);
        }

        public override void HandleGuildList(CS_GuildList request, Connection connection)
        {
            uint uid = connection.Account?.Uid ?? 0;
            SC_GuildList reply = new();
            reply.ONPCHCOHNPD.AddRange(guilds.All().Where(g => !g.Members.ContainsKey(uid))
                .OrderByDescending(g => g.Members.Count).ThenBy(g => g.Id).Take(50).Select(guilds.Brief));
            connection.Send(reply);
        }

        public override void HandleSearchGuild(CS_SearchGuild request, Connection connection)
        {
            string name = request.GuildName?.Trim() ?? string.Empty;
            SC_SearchGuild reply = new();
            reply.ONPCHCOHNPD.AddRange(guilds.All()
                .Where(g => (request.GuildId != 0 && g.Id == request.GuildId)
                    || (name.Length > 0 && (g.Name.Contains(name, StringComparison.OrdinalIgnoreCase) || g.Id.ToString() == name)))
                .Take(50).Select(guilds.Brief));
            connection.Send(reply);
        }

        public override void HandleCreateGuild(CS_CreateGuild request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            string name = request.Name?.Trim() ?? string.Empty;
            if (name.Length is < 2 or > 12)
            {
                connection.Refuse(MsgId.MsgCsCreateGuild, HNINDAOJCKP.GuildNameLengthNotMatch);
                return;
            }
            if (name.All(char.IsDigit))
            {
                connection.Refuse(MsgId.MsgCsCreateGuild, HNINDAOJCKP.GuildNameAllNumber);
                return;
            }

            HNINDAOJCKP error = HNINDAOJCKP.None;
            ulong id = guilds.Edit<ulong>((all, nextId) =>
            {
                if (all.Values.Any(g => g.Members.ContainsKey(uid)))
                {
                    error = HNINDAOJCKP.GuildHasJoined;
                    return (false, 0);
                }
                if (all.Values.Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    error = HNINDAOJCKP.GuildNameRepeat;
                    return (false, 0);
                }

                Guild guild = new()
                {
                    Id = nextId(),
                    Name = name,
                    Declaration = request.GBJBCGBOMAC ?? string.Empty,
                    AutoApprove = request.FFFHMCINLBK,
                    FlagBg = request.CPAHOGDFLFH,
                    FlagMark = request.NDIFIFKGALK,
                    Tags = request.IDBBNMIDLAE.ToList(),
                    CreatedAt = Now(),
                };
                guild.Members[uid] = new Member { Job = Leader, JoinedAt = guild.CreatedAt };
                foreach (Guild other in all.Values)
                    other.Applies.Remove(uid);
                all[guild.Id] = guild;
                return (true, guild.Id);
            });

            if (error != HNINDAOJCKP.None)
            {
                connection.Refuse(MsgId.MsgCsCreateGuild, error);
                return;
            }
            connection.Send(new SC_CreateGuild { GuildId = id });
            guilds.Sync(uid);
        }

        public override void HandleJoinGuild(CS_JoinGuild request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            uint level = playerLevel.GetLevel(uid);
            HNINDAOJCKP error = HNINDAOJCKP.None;
            bool joined = guilds.Edit<bool>((all, _) =>
            {
                if (all.Values.Any(g => g.Members.ContainsKey(uid)))
                {
                    error = HNINDAOJCKP.GuildHasJoined;
                    return (false, false);
                }
                if (!all.TryGetValue(request.GuildId, out Guild? guild))
                {
                    error = HNINDAOJCKP.GuildNotFound;
                    return (false, false);
                }
                if (guild.JoinLevel > 0 && level < guild.JoinLevel)
                {
                    error = HNINDAOJCKP.GuildJoinLevelNotArrived;
                    return (false, false);
                }
                if (guild.Members.Count >= guilds.MaxMembers(guild))
                {
                    error = HNINDAOJCKP.GuildMemberFull;
                    return (false, false);
                }
                if (!guild.AutoApprove)
                {
                    guild.Applies[uid] = Now();
                    return (true, false);
                }

                guild.Members[uid] = new Member { Job = Normal, JoinedAt = Now() };
                foreach (Guild other in all.Values)
                    other.Applies.Remove(uid);
                return (true, true);
            });

            if (error != HNINDAOJCKP.None)
            {
                connection.Refuse(MsgId.MsgCsJoinGuild, error);
                return;
            }
            connection.Send(new SC_JoinGuild { GuildId = request.GuildId, PJPAAFKCOKM = joined });
            if (joined)
                guilds.Sync(uid);
        }

        public override void HandleGuildSelfApplyList(CS_GuildSelfApplyList request, Connection connection)
        {
            uint uid = connection.Account?.Uid ?? 0;
            SC_GuildSelfApplyList reply = new();
            foreach (Guild guild in guilds.All().Where(g => g.Applies.ContainsKey(uid)))
                reply.LHAKJLJMOHJ.Add(new GGCKPFKGOGO
                {
                    GuildId = guild.Id,
                    Name = guild.Name,
                    Level = guild.Level,
                    CPAHOGDFLFH = guild.FlagBg,
                    NDIFIFKGALK = guild.FlagMark,
                    MMCECBFIGPC = guild.Applies[uid],
                });
            connection.Send(reply);
        }

        public override void HandleGuildCancelSelfApply(CS_GuildCancelSelfApply request, Connection connection)
        {
            uint uid = connection.Account?.Uid ?? 0;
            guilds.Edit<bool>((all, _) => all.TryGetValue(request.GuildId, out Guild? g) && g.Applies.Remove(uid) ? (true, true) : (false, false));
            connection.Send(new SC_GuildCancelSelfApply());
        }

        public override void HandleGuildApplyList(CS_GuildApplyList request, Connection connection)
        {
            SC_GuildApplyList reply = new();
            if (connection.Account is not null && guilds.Of(connection.Account.Uid) is { } guild && CanManage(guild, connection.Account.Uid))
                foreach ((uint applicant, long at) in guild.Applies.OrderBy(a => a.Value))
                    reply.LHAKJLJMOHJ.Add(new IFKJMCFENBL { PBJAABKNKAP = guilds.Binary(applicant), MMCECBFIGPC = at });
            connection.Send(reply);
        }

        public override void HandleHandleGuildApply(CS_HandleGuildApply request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            HNINDAOJCKP error = HNINDAOJCKP.None;
            List<uint> accepted = guilds.Edit<List<uint>>((all, _) =>
            {
                Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null || !CanManage(guild, uid))
                {
                    error = guild is null ? HNINDAOJCKP.GuildNotJoin : HNINDAOJCKP.GuildNoAccess;
                    return (false, []);
                }

                // HGCKENAHNCI: the "accept all / refuse all" buttons
                List<uint> targets = request.HGCKENAHNCI ? guild.Applies.Keys.ToList() : [(uint)request.HFLNPNDPGFF];
                List<uint> done = [];
                foreach (uint applicant in targets)
                {
                    if (!guild.Applies.Remove(applicant) || !request.JKDOGOBKLCJ)
                        continue;
                    if (all.Values.Any(g => g.Members.ContainsKey(applicant)))
                        continue;
                    if (guild.Members.Count >= guilds.MaxMembers(guild))
                    {
                        error = HNINDAOJCKP.GuildMemberFull;
                        break;
                    }
                    guild.Members[applicant] = new Member { Job = Normal, JoinedAt = Now() };
                    foreach (Guild other in all.Values)
                        other.Applies.Remove(applicant);
                    done.Add(applicant);
                }
                return (true, done);
            });

            if (error is HNINDAOJCKP.GuildNotJoin or HNINDAOJCKP.GuildNoAccess)
            {
                connection.Refuse(MsgId.MsgCsHandleGuildApply, error);
                return;
            }
            connection.Send(new SC_HandleGuildApply());
            foreach (uint member in accepted)
                guilds.Sync(member);
        }

        public override void HandleGuildMemberList(CS_GuildMemberList request, Connection connection)
        {
            SC_GuildMemberList reply = new();
            if (connection.Account is not null && guilds.Of(connection.Account.Uid) is { } guild)
            {
                reply.PEFCJOKNJCN = guild.Id;
                foreach ((uint member, Member state) in guild.Members.OrderBy(m => m.Value.Job).ThenBy(m => m.Value.JoinedAt))
                    reply.LLEPAHIHEBE.Add(new IOFPLLMGFNF
                    {
                        PBJAABKNKAP = guilds.Binary(member),
                        DAGBCMOABEA = (BLPACHOMKPJ)state.Job,
                        Uid = member,
                        BJDMOBCMDAB = state.JoinedAt,
                    });
            }
            connection.Send(reply);
        }

        public override void HandleLeaveGuild(CS_LeaveGuild request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            HNINDAOJCKP error = HNINDAOJCKP.None;
            guilds.Edit<bool>((all, _) =>
            {
                Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null)
                {
                    error = HNINDAOJCKP.GuildNotJoin;
                    return (false, false);
                }
                // the leader hands over the guild first; alone, leaving disbands it
                if (guild.Members[uid].Job == Leader && guild.Members.Count > 1)
                {
                    error = HNINDAOJCKP.GuildNoAccess;
                    return (false, false);
                }
                guild.Members.Remove(uid);
                if (guild.Members.Count == 0)
                    all.Remove(guild.Id);
                return (true, true);
            });

            if (error != HNINDAOJCKP.None)
            {
                connection.Refuse(MsgId.MsgCsLeaveGuild, error);
                return;
            }
            connection.Send(new SC_LeaveGuild());
            guilds.Sync(uid);
        }

        public override void HandleKickGuildMember(CS_KickGuildMember request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            uint target = (uint)request.EMNOOJHHNKB;
            HNINDAOJCKP error = HNINDAOJCKP.None;
            guilds.Edit<bool>((all, _) =>
            {
                Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null || !guild.Members.TryGetValue(target, out Member? victim))
                {
                    error = guild is null ? HNINDAOJCKP.GuildNotJoin : HNINDAOJCKP.GuildNoMember;
                    return (false, false);
                }
                // a manager kicks only ordinary members; nobody kicks the leader
                int job = guild.Members[uid].Job;
                if (target == uid || victim.Job == Leader || job == Normal || (job == Manager && victim.Job != Normal))
                {
                    error = HNINDAOJCKP.GuildNoAccess;
                    return (false, false);
                }
                guild.Members.Remove(target);
                return (true, true);
            });

            if (error != HNINDAOJCKP.None)
            {
                connection.Refuse(MsgId.MsgCsKickGuildMember, error);
                return;
            }
            connection.Send(new SC_KickGuildMember());
            guilds.SendTo(target, new SC_GuildKick { IPKDJOONEDD = true });
            guilds.Sync(target);
        }

        public override void HandleSetGuildJob(CS_SetGuildJob request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            uint target = (uint)request.PHHIPKJNOAP;
            int job = (int)request.DAGBCMOABEA;
            HNINDAOJCKP error = HNINDAOJCKP.None;
            guilds.Edit<bool>((all, _) =>
            {
                Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null || !guild.Members.TryGetValue(target, out Member? member) || target == uid)
                {
                    error = guild is null ? HNINDAOJCKP.GuildNotJoin : HNINDAOJCKP.GuildNoMember;
                    return (false, false);
                }
                if (guild.Members[uid].Job != Leader || job is not (Leader or Manager or Normal))
                {
                    error = HNINDAOJCKP.GuildNoAccess;
                    return (false, false);
                }
                if (job == Manager && member.Job != Manager && guild.Members.Values.Count(m => m.Job == Manager) >= guilds.MaxManagers(guild))
                {
                    error = HNINDAOJCKP.GuildSubLeaderFull;
                    return (false, false);
                }
                if (job == Leader)
                    guild.Members[uid].Job = Normal;
                member.Job = job;
                return (true, true);
            });

            if (error != HNINDAOJCKP.None)
            {
                connection.Refuse(MsgId.MsgCsSetGuildJob, error);
                return;
            }
            connection.Send(new SC_SetGuildJob());
            guilds.Sync(target);
            guilds.Sync(uid);
        }

        public override void HandleDisbandGuild(CS_DisbandGuild request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            List<uint>? members = guilds.Edit<List<uint>?>((all, _) =>
            {
                Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null || guild.Members[uid].Job != Leader)
                    return (false, null);
                all.Remove(guild.Id);
                return (true, guild.Members.Keys.ToList());
            });

            if (members is null)
            {
                connection.Refuse(MsgId.MsgCsDisbandGuild, HNINDAOJCKP.GuildNoAccess);
                return;
            }
            connection.Send(new SC_DisbandGuild());
            foreach (uint member in members)
                guilds.Sync(member);
        }

        /// <summary>Applies a change of the leader or a manager to the guild; refused for an ordinary member.</summary>
        private bool EditOwn(Connection connection, MsgId request, Action<Guild> change, bool leaderOnly = false)
        {
            if (connection.Account is null)
                return false;
            uint uid = connection.Account.Uid;
            bool ok = guilds.Edit<bool>((all, _) =>
            {
                Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null || !(leaderOnly ? guild.Members[uid].Job == Leader : CanManage(guild, uid)))
                    return (false, false);
                change(guild);
                return (true, true);
            });
            if (!ok)
                connection.Refuse(request, HNINDAOJCKP.GuildNoAccess);
            return ok;
        }

        public override void HandleChangeGuildAnnouncement(CS_ChangeGuildAnnouncement request, Connection connection)
        {
            if (EditOwn(connection, MsgId.MsgCsChangeGuildAnnouncement, g => g.Announcement = request.NLDDNFLPMNI ?? string.Empty))
                connection.Send(new SC_ChangeGuildAnnouncement { NLDDNFLPMNI = request.NLDDNFLPMNI ?? string.Empty });
        }

        public override void HandleChangeGuildDeclaration(CS_ChangeGuildDeclaration request, Connection connection)
        {
            if (EditOwn(connection, MsgId.MsgCsChangeGuildDeclaration, g => g.Declaration = request.GBJBCGBOMAC ?? string.Empty))
                connection.Send(new SC_ChangeGuildDeclaration { GBJBCGBOMAC = request.GBJBCGBOMAC ?? string.Empty });
        }

        public override void HandleSetGuildAutoApprove(CS_SetGuildAutoApprove request, Connection connection)
        {
            if (EditOwn(connection, MsgId.MsgCsSetGuildAutoApprove, g => g.AutoApprove = request.FFFHMCINLBK))
                connection.Send(new SC_SetGuildAutoApprove());
        }

        public override void HandleChangeGuildFlag(CS_ChangeGuildFlag request, Connection connection)
        {
            if (EditOwn(connection, MsgId.MsgCsChangeGuildFlag, g => { g.FlagBg = request.CPAHOGDFLFH; g.FlagMark = request.NDIFIFKGALK; }))
                connection.Send(new SC_ChangeGuildFlag());
        }

        public override void HandleChangeGuildSign(CS_ChangeGuildSign request, Connection connection)
        {
            if (EditOwn(connection, MsgId.MsgCsChangeGuildSign, g => g.Signs = request.ICABJJNBMCN.ToList()))
                connection.Send(new SC_ChangeGuildSign());
        }

        public override void HandleChangeGuildName(CS_ChangeGuildName request, Connection connection)
        {
            string name = request.Name?.Trim() ?? string.Empty;
            if (name.Length is < 2 or > 12)
            {
                connection.Refuse(MsgId.MsgCsChangeGuildName, HNINDAOJCKP.GuildNameLengthNotMatch);
                return;
            }
            if (guilds.All().Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                connection.Refuse(MsgId.MsgCsChangeGuildName, HNINDAOJCKP.GuildNameRepeat);
                return;
            }
            if (!EditOwn(connection, MsgId.MsgCsChangeGuildName, g => g.Name = name, leaderOnly: true))
                return;
            connection.Send(new SC_ChangeGuildName());
            if (guilds.Of(connection.Account!.Uid) is { } guild)
                foreach (uint member in guild.Members.Keys)
                    guilds.Sync(member);
        }

        public override void HandleGetGuildTrends(CS_GetGuildTrends request, Connection connection) => connection.Send(new SC_GetGuildTrends());

        public override void HandleGetGuildBattleMissionInfo(CS_GetGuildBattleMissionInfo request, Connection connection) =>
            // guild-war missions need a season that this server does not run yet
            connection.Send(new SC_GetGuildBattleMissionInfo());

        public override void HandleGetGuildSupplyList(CS_GetGuildSupplyList request, Connection connection) => connection.Send(new SC_GetGuildSupplyList());

        public override void HandleGetGuildScoreRank(CS_GetGuildScoreRank request, Connection connection) => connection.Send(new SC_GetGuildScoreRank());
    }
}
