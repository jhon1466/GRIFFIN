using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.GameServer.Extensions;
using Griffin.Common.Table;
using Griffin.GameServer.Services;
using static Griffin.GameServer.Services.GuildService;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// Guilds shared by the accounts of the server (R-78): create, list, search, apply (or join at once when the guild approves automatically),
    /// accept or refuse applications, leave, kick, set jobs and hand over the leadership, disband and edit the guild. Every change that concerns
    /// another player is pushed to them when they are online (<c>SC_GuildSync</c>, <c>SC_GuildKick</c>).
    /// </summary>
    public sealed class GuildHandler(IGuildService guilds, IPlayerLevelService playerLevel, IItemUseService items, IRewardService rewards,
        ITableService tables, IGuildBattleService battle, IGuildWarService war) : GuildHandlerBase
    {
        private const int Leader = (int)BLPACHOMKPJ.JobLeader;
        private const int Manager = (int)BLPACHOMKPJ.JobManager;
        private const int Normal = (int)BLPACHOMKPJ.JobNormal;

        private static bool CanManage(Guild guild, uint uid) => guild.Members.TryGetValue(uid, out Member? m) && m.Job is Leader or Manager;

        public override void HandleGuildInfo(CS_GuildInfo request, Connection connection)
        {
            Guild? guild = connection.Account is null ? null : guilds.Of(connection.Account.Uid);
            uint planId = war.Plan()?.Id ?? 10003u;
            uint battleSeason = battle.ActiveSeasonId();
            if (guild is not null && connection.Account is not null)
                war.ForceOf(connection.Account.Uid, planId); // ensure default force is initialized for solo guilds
            guild = connection.Account is null ? null : guilds.Of(connection.Account.Uid);
            // Capture #8 (4.0.5171): during 拓界征途 (10003), QuestId=10003 and SeasonId=0 (omitted) so the client shows 拓界征途
            // instead of an expired 尘烟前线 season (sending expired SeasonId 10039 hid 拓界征途 and caused a 1s CS_GuildInfo poll loop).
            SC_GuildInfo reply = new() { QuestId = planId, SeasonId = battleSeason, ONBCNAAHJMA = 60 };
            if (guild is not null)
            {
                reply.EGACCPJBFAD = guilds.Info(guild);
                reply.MDDICHKNEPE = battleSeason != 0;
            }
            connection.Send(reply);
            // PC reads the balance before requesting mission info. Prime it on the guild screen
            // so a new guild shows its tickets immediately, keeping SC_GuildInfo first (R-87).
            if (battleSeason != 0 && guild is not null && connection.Account is not null)
            {
                List<Google.Protobuf.IMessage> push = [];
                battle.DailyTickets(connection.Account.Uid, push);
                foreach (Google.Protobuf.IMessage message in push)
                    connection.Send(message);
            }
            // the guild chat channel lives on the chat node: tell the client where it is (R-85)
            if (guild is not null)
                ChatNodeRawHandler.Announce(connection, guild.Id);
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

            if (guilds.All().Any(g => g.Members.ContainsKey(uid)))
            {
                connection.Refuse(MsgId.MsgCsCreateGuild, HNINDAOJCKP.GuildHasJoined);
                return;
            }
            if (guilds.All().Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                connection.Refuse(MsgId.MsgCsCreateGuild, HNINDAOJCKP.GuildNameRepeat);
                return;
            }
            // GuildSettingData column 7: the price of a new guild (200 坍塌晶条)
            List<Google.Protobuf.IMessage> paid = [];
            if (!items.Spend(uid, Setting(7), paid))
            {
                connection.Refuse(MsgId.MsgCsCreateGuild, HNINDAOJCKP.ItemNotEnough);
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
                if (war.Plan() is { } activePlan && war.DefaultForce(activePlan.Id) is var defaultForce and not 0)
                    guild.WarForce[activePlan.Id] = new WarChoice { Force = defaultForce, Uid = uid, Time = guild.CreatedAt };
                AddTrend(guild, 1, guilds.Name(uid), guild.Name);
                guilds.EnsureDaily(guild);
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
            // the reply goes FIRST: the client takes the first message of the request's sequence as the answer; with the resource update first it
            // saw no guild yet and went back to the guild list although the guild was created (R-87)
            connection.Send(new SC_CreateGuild { GuildId = id });
            foreach (Google.Protobuf.IMessage message in paid)
                connection.Send(message);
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
                AddTrend(guild, 3, guilds.Name(uid));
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
                    AddTrend(guild, 3, guilds.Name(applicant));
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
                // Capture #8 [0028]/[0042]: field 2 (PEFCJOKNJCN) is the Leader UID, NOT guild.Id!
                reply.PEFCJOKNJCN = guild.Leader;
                foreach ((uint member, Member state) in guild.Members.OrderBy(m => m.Value.Job).ThenBy(m => m.Value.JoinedAt))
                    reply.LLEPAHIHEBE.Add(new IOFPLLMGFNF
                    {
                        PBJAABKNKAP = guilds.Binary(member),
                        DAGBCMOABEA = (BLPACHOMKPJ)state.Job,
                        Uid = member,
                        // official capture: field 8 is the member's last login, 4 the 班组声望 they brought, 6 their guild-battle score of the
                        // season and 9 the furthest guild-battle mission
                        BJDMOBCMDAB = guilds.BuildUser(member).Status?.LoginTime ?? state.JoinedAt,
                        DPJNCPIHBFF = state.Reputation,
                        GPFONDGMFDM = guild.BattleMembers.TryGetValue(member, out GuildBattleService.MemberBattle? fight) ? (uint)Math.Min(fight.Score, uint.MaxValue) : 0,
                        GDBJIKKMKFD = fight?.Cleared.DefaultIfEmpty(0u).Max() ?? 0,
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
                AddTrend(guild, 4, guilds.Name(uid));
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
                AddTrend(guild, 5, guilds.Name(uid), guilds.Name(target));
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
                {
                    guild.Members[uid].Job = Normal;
                    AddTrend(guild, 9, guilds.Name(target));
                }
                else if (job == Manager && member.Job != Manager)
                    AddTrend(guild, 6, guilds.Name(target));
                else if (job == Normal && member.Job == Manager)
                    AddTrend(guild, 7, guilds.Name(target));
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
            // GuildSettingData column 12: the price of a new name (100 坍塌晶条)
            if (connection.Account is null || guilds.Of(connection.Account.Uid) is not { } own || own.Members[connection.Account.Uid].Job != Leader)
            {
                connection.Refuse(MsgId.MsgCsChangeGuildName, HNINDAOJCKP.GuildNoAccess);
                return;
            }
            List<Google.Protobuf.IMessage> paid = [];
            if (!items.Spend(connection.Account.Uid, Setting(12), paid))
            {
                connection.Refuse(MsgId.MsgCsChangeGuildName, HNINDAOJCKP.ItemNotEnough);
                return;
            }
            string leaderName = guilds.Name(connection.Account.Uid);
            if (!EditOwn(connection, MsgId.MsgCsChangeGuildName, g => { g.Name = name; AddTrend(g, 2, leaderName, name); }, leaderOnly: true))
                return;
            connection.Send(new SC_ChangeGuildName());
            foreach (Google.Protobuf.IMessage message in paid)
                connection.Send(message);
            if (guilds.Of(connection.Account!.Uid) is { } guild)
                foreach (uint member in guild.Members.Keys)
                    guilds.Sync(member);
        }

        /// <summary>
        /// The activity log. Written by hand: since client 4.0.5171 a parameter of a line is <c>{1, 2, 3: text}</c> and the client formats the
        /// line with the text of field 3 (the 4.0.5136 proto has numbers there).
        /// </summary>
        public override void HandleGetGuildTrends(CS_GetGuildTrends request, Connection connection)
        {
            using MemoryStream body = new();
            Google.Protobuf.CodedOutputStream output = new(body);
            if (connection.Account is not null && guilds.Of(connection.Account.Uid) is { } guild)
                foreach (Trend trend in Enumerable.Reverse(guild.Trends))
                {
                    using MemoryStream line = new();
                    Google.Protobuf.CodedOutputStream lineOut = new(line);
                    lineOut.WriteTag(1, Google.Protobuf.WireFormat.WireType.Varint);
                    lineOut.WriteUInt32(trend.Stc);
                    foreach (string arg in trend.Args)
                    {
                        using MemoryStream param = new();
                        Google.Protobuf.CodedOutputStream paramOut = new(param);
                        paramOut.WriteTag(3, Google.Protobuf.WireFormat.WireType.LengthDelimited);
                        paramOut.WriteString(arg);
                        paramOut.Flush();
                        lineOut.WriteTag(2, Google.Protobuf.WireFormat.WireType.LengthDelimited);
                        lineOut.WriteBytes(Google.Protobuf.ByteString.CopyFrom(param.ToArray()));
                    }
                    lineOut.WriteTag(3, Google.Protobuf.WireFormat.WireType.Varint);
                    lineOut.WriteInt64(trend.Time);
                    lineOut.Flush();
                    output.WriteTag(1, Google.Protobuf.WireFormat.WireType.LengthDelimited);
                    output.WriteBytes(Google.Protobuf.ByteString.CopyFrom(line.ToArray()));
                }
            output.Flush();
            connection.SendRawPacket((ushort)MsgId.MsgScGetGuildTrends, body.ToArray());
        }

        public void ChangeLeader(CS_ChangeLeader request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            uint target = (uint)request.ENNGLKNAAOI;
            HNINDAOJCKP error = HNINDAOJCKP.None;
            guilds.Edit<bool>((all, _) =>
            {
                Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null || guild.Members[uid].Job != Leader)
                {
                    error = guild is null ? HNINDAOJCKP.GuildNotJoin : HNINDAOJCKP.GuildNoAccess;
                    return (false, false);
                }
                if (!guild.Members.TryGetValue(target, out Member? member) || target == uid)
                {
                    error = HNINDAOJCKP.GuildNoMember;
                    return (false, false);
                }
                // the official client offers the transfer to a manager only
                if (member.Job != Manager)
                {
                    error = HNINDAOJCKP.GuildTransferLeaderTargetMustSubLeader;
                    return (false, false);
                }
                guild.Members[uid].Job = Manager;
                member.Job = Leader;
                AddTrend(guild, 9, guilds.Name(target));
                return (true, true);
            });
            if (error != HNINDAOJCKP.None)
            {
                connection.Refuse(MsgId.MsgCsChangeLeader, error);
                return;
            }
            connection.Send(new SC_ChangeLeader());
            guilds.Sync(uid);
            guilds.Sync(target);
        }

        /// <summary>The guild's supplies: today's daily one comes when a member opens the list; each member opens each supply once.</summary>
        public override void HandleGetGuildSupplyList(CS_GetGuildSupplyList request, Connection connection)
        {
            SC_GetGuildSupplyList reply = new();
            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;
                Guild? guild = guilds.Edit<Guild?>((all, _) =>
                {
                    Guild? g = all.Values.FirstOrDefault(x => x.Members.ContainsKey(uid));
                    return (g is not null && guilds.EnsureDaily(g), g);
                });
                if (guild is not null)
                {
                    long now = Now();
                    foreach (Supply supply in guild.Supplies.Where(s => s.Expire > now && s.CreatedAt >= guild.Members[uid].JoinedAt - 86400))
                        reply.GIFBPKDGGIP.Add(new INILBFILAEL { Id = supply.Id, StcId = supply.Stc, MLHIMAFLHAP = supply.Expire, MNGOJACDAEN = supply.Claims.ContainsKey(uid) });
                    foreach (Supply supply in guild.Supplies)
                        if (supply.Claims.TryGetValue(uid, out Claim? claim))
                            reply.GHMFCOBBGCF.Add(new NEALGLEGBEK { RewardLevel = claim.Tier, NNLFNANMFLF = claim.Time, StcId = supply.Stc, CHMMBEMPFMF = guilds.Name(uid) });
                }
            }
            connection.Send(reply);
        }

        public override void HandleGetGuildSupplyDetail(CS_GetGuildSupplyDetail request, Connection connection)
        {
            SC_GetGuildSupplyDetail reply = new();
            if (connection.Account is not null && guilds.Of(connection.Account.Uid) is { } guild
                && guild.Supplies.FirstOrDefault(s => s.Id == request.HBJDLKNJMCE) is { } supply)
            {
                OJPBOCKHGKM detail = new() { Id = supply.Id, StcId = supply.Stc, MLHIMAFLHAP = supply.Expire };
                foreach ((uint member, Claim claim) in supply.Claims.OrderBy(c => c.Value.Time))
                {
                    detail.GHMFCOBBGCF.Add(new NEALGLEGBEK { RewardLevel = claim.Tier, NNLFNANMFLF = claim.Time, StcId = supply.Stc, CHMMBEMPFMF = guilds.Name(member) });
                    detail.OLKENCBDLDM.Add(guilds.Binary(member));
                }
                reply.LMMNEABIGNN = detail;
            }
            connection.Send(reply);
        }

        /// <summary>
        /// Opens one supply (or all, JMCPOOICGIF): a reward tier by the weights of column 3 (5/35/60), each tier limited to the count of column 4
        /// (only 3 members get the best one), and the items of that tier (columns 5..7). The 班组声望 (800001) given is also the guild's experience.
        /// </summary>
        public void GainSupply(CS_GainSupply request, Connection connection)
        {
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            List<(Supply Supply, uint Tier)> opened = [];
            List<(uint Item, int Count)> granted = [];
            guilds.Edit<bool>((all, _) =>
            {
                Guild? guild = all.Values.FirstOrDefault(g => g.Members.ContainsKey(uid));
                if (guild is null)
                    return (false, false);
                long now = Now();
                foreach (Supply supply in guild.Supplies.Where(s => s.Expire > now && !s.Claims.ContainsKey(uid)
                    && (request.JMCPOOICGIF || s.Id == request.HBJDLKNJMCE)).ToList())
                {
                    if (guilds.SupplyRow(supply.Stc) is not { } row)
                        continue;
                    IReadOnlyList<uint> weights = TableFields.List(row, 3);
                    IReadOnlyList<uint> limits = TableFields.List(row, 4);
                    List<int> open = Enumerable.Range(0, Math.Min(3, weights.Count))
                        .Where(t => t >= limits.Count || supply.Claims.Values.Count(c => c.Tier == t + 1) < limits[t]).ToList();
                    if (open.Count == 0)
                        continue;
                    int roll = Random.Shared.Next((int)Math.Max(1, open.Sum(t => weights[t])));
                    int tier = open.Last();
                    foreach (int t in open)
                    {
                        if (roll < weights[t]) { tier = t; break; }
                        roll -= (int)weights[t];
                    }
                    supply.Claims[uid] = new Claim { Tier = (uint)tier + 1, Time = now };
                    if (TableFields.Value(row, 5 + tier) is Google.Protobuf.IMessage reward)
                    {
                        IReadOnlyList<uint> ids = TableFields.List(reward, 1), counts = TableFields.List(reward, 2);
                        for (int i = 0; i < Math.Min(ids.Count, counts.Count); i++)
                        {
                            granted.Add((ids[i], (int)counts[i]));
                            if (ids[i] == GuildExpItem)
                            {
                                guilds.AddExp(guild, counts[i]);
                                guild.Members[uid].Reputation += counts[i];
                            }
                        }
                    }
                    opened.Add((supply, (uint)tier + 1));
                }
                return (opened.Count > 0, true);
            });

            List<Google.Protobuf.IMessage> push = [];
            using (RewardDrops drops = RewardDrops.Begin())
            {
                foreach ((uint item, int count) in granted)
                    rewards.Grant(uid, item, count, push);
                drops.Finish(push);
            }
            SC_GainSupply reply = new();
            foreach ((Supply supply, uint tier) in opened)
                reply.JOKLGHEGECD.Add(new IMOIGLKCFPI { HBJDLKNJMCE = supply.Id, StcId = supply.Stc, RewardLevel = tier });
            connection.Send(reply);
            foreach (Google.Protobuf.IMessage message in push)
                connection.Send(message);
        }

        /// <summary>The guild's 班组声望 item: what the supplies give is also experience of the guild.</summary>
        private const uint GuildExpItem = 800001;

        private IReadOnlyDictionary<uint, int> Setting(int column)
        {
            Dictionary<uint, int> cost = [];
            if (tables.GetTable<GuildSettingData>().FirstOrDefault() is { } row)
                foreach ((uint item, uint count) in TableFields.Map(row, column))
                    cost[item] = (int)count;
            return cost;
        }

        public override void HandleGetGuildBattleMissionInfo(CS_GetGuildBattleMissionInfo request, Connection connection)
        {
            if (connection.Account is null || battle.ActiveSeasonId() == 0 || guilds.Of(connection.Account.Uid) is null)
            {
                connection.Send(new SC_GetGuildBattleMissionInfo());
                return;
            }
            List<Google.Protobuf.IMessage> push = [];
            battle.DailyTickets(connection.Account.Uid, push);
            connection.Send(battle.Info(connection.Account.Uid));
            foreach (Google.Protobuf.IMessage message in push)
                connection.Send(message);
        }

        public override void HandleGainGuildScoreReward(CS_GainGuildScoreReward request, Connection connection)
        {
            if (connection.Account is null)
                return;
            List<Google.Protobuf.IMessage> push = [];
            List<uint> claimed;
            using (RewardDrops drops = RewardDrops.Begin())
            {
                claimed = battle.Claim(connection.Account.Uid, request.Id, request.Id == 0, guildReward: true, push);
                drops.Finish(push);
            }
            connection.Send(new SC_GainGuildScoreReward { ILDJDPKPOFE = { claimed } });
            foreach (Google.Protobuf.IMessage message in push)
                connection.Send(message);
        }

        public void GainIndividualScoreReward(CS_GainIndividualScoreReward request, Connection connection)
        {
            if (connection.Account is null)
                return;
            List<Google.Protobuf.IMessage> push = [];
            List<uint> claimed;
            using (RewardDrops drops = RewardDrops.Begin())
            {
                claimed = battle.Claim(connection.Account.Uid, request.Id, request.JMCPOOICGIF, guildReward: false, push);
                drops.Finish(push);
            }
            connection.Send(new SC_GainIndividualScoreReward { ILDJDPKPOFE = { claimed } });
            foreach (Google.Protobuf.IMessage message in push)
                connection.Send(message);
        }

        public override void HandleBuyGuildBattleTicket(CS_BuyGuildBattleTicket request, Connection connection)
        {
            if (connection.Account is null)
                return;
            List<Google.Protobuf.IMessage> push = [];
            if (battle.BuyTicket(connection.Account.Uid, push) is { } error)
            {
                connection.Refuse(MsgId.MsgCsBuyGuildBattleTicket, error);
                return;
            }
            connection.Send(new SC_BuyGuildBattleTicket());
            foreach (Google.Protobuf.IMessage message in push)
                connection.Send(message);
        }

        /// <summary>The battles of the guild's members this season (who, which mission, score, team).</summary>
        public override void HandleGetGuildBattleRecord(CS_GetGuildBattleRecord request, Connection connection)
        {
            SC_GetGuildBattleRecord reply = new();
            if (connection.Account is not null)
                foreach (GuildBattleService.Record record in Enumerable.Reverse(battle.Records(connection.Account.Uid)).Take(100))
                {
                    FPEFFEHNIMG line = new()
                    {
                        BattleId = record.Id, JGAFCKGBLCM = record.Mission, Score = record.Score, BuffId = record.Buff, NNLFNANMFLF = record.Time,
                        Uid = record.Uid, SeasonId = record.Season,
                    };
                    line.NDKGOAHEAMJ.AddRange(record.Guns.Select(gun => new SkillTarget { Id = gun, Level = 1 }));
                    reply.GHMFCOBBGCF.Add(new EOBFAJFICFN { PBJAABKNKAP = guilds.Binary(record.Uid), Record = line });
                }
            connection.Send(reply);
        }

        /// <summary>The ranking of the guild's members by their score of the season (the guild-boss ranking of the mode).</summary>
        public override void HandleGetGuildRecommendRankList(CS_GetGuildRecommendRankList request, Connection connection)
        {
            SC_GetGuildRecommendRankList reply = new() { MMHJJHLFCPA = request.MMHJJHLFCPA, LLJNHLLCBIP = request.LLJNHLLCBIP, Type = request.Type };
            if (connection.Account is not null)
            {
                uint uid = connection.Account.Uid;
                var scores = battle.MemberScores(uid);
                for (int i = 0; i < scores.Count; i++)
                {
                    NFJNKLAHGIK row = new()
                    {
                        User = new KKHILOMKNHJ { Uid = scores[i].Uid, Data = Google.Protobuf.MessageExtensions.ToByteString(guilds.BuildUser(scores[i].Uid)) },
                        Rank = (uint)i + 1,
                        Point = (uint)Math.Min(scores[i].Score, uint.MaxValue),
                    };
                    reply.DNPAFOIANGG.Add(row);
                    if (scores[i].Uid == uid)
                        reply.GCLDHPJODII = row;
                }
                reply.EDNJOLMGLJD = (uint)scores.Count;
            }
            connection.Send(reply);
        }

        public override void HandleGetGuildRankGunDetailList(CS_GetGuildRankGunDetailList request, Connection connection)
        {
            SC_GetGuildRankGunDetailList reply = new() { ECLJJKFNJON = request.ECLJJKFNJON };
            connection.Send(reply);
        }

        /// <summary>The ranking of the server's guilds by experience (their 班组声望), with the player's own guild apart.</summary>
        public override void HandleGetGuildScoreRank(CS_GetGuildScoreRank request, Connection connection)
        {
            uint uid = connection.Account?.Uid ?? 0;
            List<Guild> ranked = guilds.All().OrderByDescending(g => g.Exp).ThenBy(g => g.CreatedAt).ToList();
            HLCFCGEJIIF Row(Guild g, int index) => new()
            {
                Id = g.Id, Name = g.Name, Level = g.Level, CPAHOGDFLFH = g.FlagBg, NDIFIFKGALK = g.FlagMark, Score = g.Exp, Rank = (uint)index + 1,
                PBJAABKNKAP = g.Leader == 0 ? new BinaryUser() : guilds.Binary(g.Leader), OALPNKOAGHO = g.Members.ContainsKey(uid),
            };
            int start = (int)Math.Max(0, request.CLKNBKDMMNL > 0 ? request.CLKNBKDMMNL - 1 : 0);
            int count = request.Num == 0 ? 50 : (int)Math.Min(request.Num, 100u);
            SC_GetGuildScoreRank reply = new() { TotalNum = (uint)ranked.Count };
            for (int i = start; i < Math.Min(ranked.Count, start + count); i++)
                reply.ODBPJJNLGCH.Add(Row(ranked[i], i));
            int mine = ranked.FindIndex(g => g.Members.ContainsKey(uid));
            if (mine >= 0)
                reply.LNJJNHKMCAE = Row(ranked[mine], mine);
            connection.Send(reply);
        }
    }

    /// <summary>CS_ChangeLeader is generated in another handler group: hands it to the guild handler.</summary>
    public sealed class GuildChangeHandler(GuildHandler guild) : ChangeHandlerBase
    {
        public override void HandleChangeLeader(CS_ChangeLeader request, Connection connection) => guild.ChangeLeader(request, connection);
    }

    /// <summary>CS_GainSupply (open a guild supply) is generated in another handler group: hands it to the guild handler.</summary>
    public sealed class GuildGainHandler(GuildHandler guild) : GainHandlerBase
    {
        public override void HandleGainSupply(CS_GainSupply request, Connection connection) => guild.GainSupply(request, connection);
    }

    /// <summary>CS_GainIndividualScoreReward is generated in the reward handler group (implemented by RewardHandler): see RewardHandler.</summary>
}
