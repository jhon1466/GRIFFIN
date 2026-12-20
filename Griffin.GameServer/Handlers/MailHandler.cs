using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.GameServer.Extensions;
using Griffin.GameServer.Services;
using Serilog;

namespace Griffin.GameServer.Handlers
{
    /// <summary>
    /// Per-account mailbox stored in <c>AccountStates</c> (key <c>mail.inbox</c>). A new account gets one welcome mail with an
    /// starter-kit attachment (weapon EXP blueprints, class promotion materials and gacha permits, which a new account would otherwise not have). Attachments are delivered once: claiming a mail that is
    /// already claimed never grants anything again. The official mail contents are not available, so none are simulated.
    /// </summary>
    public sealed class MailHandler(IAccountStateService accountState, IRewardService rewardService) : MailHandlerBase
    {
        private const string InboxKey = "mail.inbox";
        private const long MailLifetimeSeconds = 30L * 24 * 3600;

        public sealed class MailRecord
        {
            public uint Id { get; set; }
            public string Title { get; set; } = string.Empty;
            public string Content { get; set; } = string.Empty;
            public Dictionary<uint, uint> Items { get; set; } = [];
            public bool Read { get; set; }
            public bool Attached { get; set; }
            public long ReceiveTime { get; set; }
            public long ExpireTime { get; set; }
        }

        public override void HandleMails(CS_Mails request, Connection connection)
        {
            if (connection.Account is null)
                return;

            SC_Mails response = new() { Active = true };
            foreach (MailRecord mail in Inbox(connection.Account.Uid))
                response.TotalMails.Add(ToProto(mail));

            connection.Send(response);
        }

        public override void HandleMailDetail(CS_MailDetail request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            List<MailRecord> inbox = Inbox(uid);
            MailRecord? mail = inbox.FirstOrDefault(m => m.Id == request.MailId);
            if (mail is null)
            {
                Log.Warning("Mail {MailId} not found for account {Uid}.", request.MailId, uid);
                connection.Refuse(MsgId.MsgCsMailDetail, HNINDAOJCKP.MailNotFound);
                return;
            }

            if (!mail.Read)
            {
                mail.Read = true;
                accountState.Set(uid, InboxKey, inbox);
            }

            connection.Send(new SC_MailDetail { Mail = ToProto(mail), Type = request.Type });
        }

        public override void HandleMailGetAttachment(CS_MailGetAttachment request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            List<MailRecord> inbox = Inbox(uid);
            MailRecord? mail = inbox.FirstOrDefault(m => m.Id == request.Id);
            if (mail is null)
            {
                Log.Warning("Mail attachment {MailId} requested by account {Uid} but the mail does not exist.", request.Id, uid);
                connection.Refuse(MsgId.MsgCsMailGetAttachment, HNINDAOJCKP.MailNotFound);
                return;
            }

            List<IMessage> messages = [];
            using RewardDrops drops = RewardDrops.Begin();
            Claim(uid, mail, messages);
            accountState.Set(uid, InboxKey, inbox);
            drops.Finish(messages);   // the "obtained" window and live counts (A-206)

            messages.Add(new SC_MailGetAttachment { Id = mail.Id, Type = request.Type, Attached = mail.Attached });
            connection.SendAutoEncrypted(messages.ToArray());
        }

        public override void HandleMailGetAttachments(CS_MailGetAttachments request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            List<MailRecord> inbox = Inbox(uid);
            List<IMessage> messages = [];
            SC_MailGetAttachments response = new();
            using RewardDrops drops = RewardDrops.Begin();

            foreach (MailRecord mail in inbox.Where(m => !m.Attached && m.Items.Count > 0))
            {
                Claim(uid, mail, messages);
                response.IdList.Add(mail.Id);
            }

            accountState.Set(uid, InboxKey, inbox);
            drops.Finish(messages);
            messages.Add(response);
            connection.SendAutoEncrypted(messages.ToArray());
        }

        public override void HandleMailDel(CS_MailDel request, Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            List<MailRecord> inbox = Inbox(uid);
            SC_MailDel response = new();

            foreach (uint id in request.IdList)
            {
                MailRecord? mail = inbox.FirstOrDefault(m => m.Id == id);
                if (mail is null)
                    continue;

                // the free-server notice stays: a buyer must always be able to see that the server is free
                if (mail.Id == FreeNoticeMailId)
                    continue;

                // a mail with an unclaimed attachment is kept: deleting it would silently destroy the reward
                if (mail.Items.Count > 0 && !mail.Attached)
                {
                    Log.Information("Mail {MailId} of account {Uid} has an unclaimed attachment; not deleted.", id, uid);
                    continue;
                }

                inbox.Remove(mail);
                response.IdList.Add(id);
            }

            accountState.Set(uid, InboxKey, inbox);
            connection.Send(response);
        }

        private void Claim(uint uid, MailRecord mail, List<IMessage> messages)
        {
            if (mail.Attached || mail.Items.Count == 0)
                return;

            foreach ((uint itemId, uint count) in mail.Items)
                rewardService.Grant(uid, itemId, (int)count, messages);

            mail.Attached = true;
            mail.Read = true;
            Log.Information("Account {Uid} claimed mail {MailId}: {Items}", uid, mail.Id,
                string.Join(",", mail.Items.Select(pair => $"{pair.Key}x{pair.Value}")));
        }

        /// <summary>Id of the mail that tells the player the server is free (sellers on second-hand markets charge for it).</summary>
        public const uint FreeNoticeMailId = 900;
        private const string FreeNoticeKey = "mail.free-notice";

        public const string FreeNoticeTitle = "本服务器免费 / Este servidor es gratis / This server is free";

        public const string FreeNoticeContent =
            "【免费声明】Griffin 是免费的非商业私服项目。如果你是花钱买到的，你被骗了，请向平台申请退款并举报卖家。官方免费下载：github.com/jhon1466/GRIFFIN\n\n"
            + "【Aviso】Griffin es un servidor privado gratuito y sin fines comerciales. Si pagaste por él, te estafaron: pide el reembolso y denuncia al vendedor. Descarga oficial gratuita: github.com/jhon1466/GRIFFIN\n\n"
            + "【Notice】Griffin is a free, non-commercial private server. If you paid for it, you were scammed: ask for a refund and report the seller. Free official download: github.com/jhon1466/GRIFFIN";

        private List<MailRecord> Inbox(uint uid)
        {
            List<MailRecord>? inbox = accountState.Get<List<MailRecord>>(uid, InboxKey);
            if (inbox is not null)
            {
                // every account, new or not, receives the free-server notice once (it never expires)
                if (accountState.Get<bool?>(uid, FreeNoticeKey) != true)
                {
                    inbox.Add(FreeNotice(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
                    accountState.Set(uid, InboxKey, inbox);
                    accountState.Set<bool?>(uid, FreeNoticeKey, true);
                }

                return inbox;
            }

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            inbox =
            [
                new MailRecord
                {
                    Id = 1,
                    Title = "Welcome to the private server",
                    Content = "Starter kit: 10 interview permits, 400000 analysis blueprints (weapon EXP) and 100 of each class promotion material so level-ups and promotions can be tried. Claiming it twice does nothing.",
                    Items = new Dictionary<uint, uint> { [45] = 10, [8301] = 400000, [8328] = 100, [8329] = 100, [8330] = 100, [8331] = 100 },
                    ReceiveTime = now,
                    ExpireTime = now + MailLifetimeSeconds,
                },
                FreeNotice(now),
            ];
            accountState.Set(uid, InboxKey, inbox);
            accountState.Set<bool?>(uid, FreeNoticeKey, true);
            return inbox;
        }

        private static MailRecord FreeNotice(long now) => new()
        {
            Id = FreeNoticeMailId,
            Title = FreeNoticeTitle,
            Content = FreeNoticeContent,
            ReceiveTime = now,
            ExpireTime = now + 100L * 365 * 24 * 3600,
        };

        private static Mail ToProto(MailRecord mail)
        {
            Mail proto = new()
            {
                Id = mail.Id,
                Type = MailType.Gm,
                Title = mail.Title,
                Content = mail.Content,
                Read = mail.Read,
                Attached = mail.Attached,
                ReceiveTime = mail.ReceiveTime,
                ExpireTime = mail.ExpireTime,
                // as in the capture: the attachments go as a list (24 = {id, num}) and 16 is how many kinds there are (the client keeps the larger of
                // 16 and the list's length and, when it is not 0, shows the mail as pending until its attachment is taken). R-109
                HEJAAMLHNHH = (uint)mail.Items.Count,
            };

            foreach ((uint itemId, uint count) in mail.Items)
            {
                proto.AttachmentItems[itemId] = count;
                proto.FGKHFCFBHMG.Add(new Item { Id = itemId, Num = count });
            }

            return proto;
        }
    }
}
