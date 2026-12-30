using Microsoft.Extensions.Logging;
using Griffin.Command;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Handlers
{
    public sealed class ChatHandler(ILogger<ChatHandler> logger, CommandDispatcher commandDispatcher, IAccountStateService accountState) : ChatHandlerBase
    {
        private const string HistoryKey = "social.chat.v1";
        private const string FreeNoticeKey = "chat.free-notice.v1";
        private const int MaxHistoryPerConversation = 100;
        private static long _messageSequence;

        public override void HandleChat(CS_Chat request, Connection connection)
        {
            logger.LogInformation("Chat: {Request}", request);
            ChatMessage message = CreateMessage(request.Message ?? string.Empty, request.Emoji, active: true);
            SaveMessage(connection, request.Uid, message);

            bool isBotChat = request.Uid == BuiltInContactUid;
            string? savedLang = connection.Account is not null
                ? accountState.Get<string>(connection.Account.Uid, Commands.LangCommand.StateKey)
                : null;
            bool hasLang = CommandLang.TryParse(savedLang, out CommandLanguage lang);

            // Intercept commands prefixed with '/'
            if (request.Message is { Length: > 1 } text && text.StartsWith('/'))
            {
                connection.Send(new SC_Chat { Uid = request.Uid, Message = message });

                string cmdToken = text[1..].TrimStart().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
                bool isLangCommand = cmdToken.Equals("lang", StringComparison.OrdinalIgnoreCase);

                // Require choosing a language once before running any other command in bot chat.
                if (isBotChat && !hasLang && !isLangCommand)
                {
                    ChatMessage prompt = CreateMessage(LanguagePickerText, emoji: 0, active: false);
                    SaveMessage(connection, request.Uid, prompt);
                    connection.Send(new SC_Chat { Uid = request.Uid, Message = prompt });
                    return;
                }

                commandDispatcher.Dispatch(
                    text[1..],
                    CommandSource.Client,
                    connection,
                    clientReplyCallback: reply =>
                    {
                        ChatMessage answer = CreateMessage(reply, emoji: 0, active: false);
                        SaveMessage(connection, request.Uid, answer);
                        connection.Send(new SC_Chat { Uid = request.Uid, Message = answer });
                    },
                    language: hasLang ? lang : CommandLanguage.En);
                return;
            }

            connection.Send(new SC_Chat { Uid = request.Uid, Message = message });

            // When chatting with the built-in GM bot using plain text, ask for language first or show the command cheat sheet.
            if (isBotChat)
            {
                string reply = hasLang ? BuildUsageGuide(lang) : LanguagePickerText;
                ChatMessage answer = CreateMessage(reply, emoji: 0, active: false);
                SaveMessage(connection, request.Uid, answer);
                connection.Send(new SC_Chat { Uid = request.Uid, Message = answer });
            }
        }

        private const string LanguagePickerText =
            "【中文】请先选择语言：/lang zh（中文）| /lang en（English）| /lang ja（日本語）| /lang es（Español）\n"
            + "【EN】Please choose a language first: /lang zh | /lang en | /lang ja | /lang es\n"
            + "【日本語】先に言語を選択してください：/lang zh | /lang en | /lang ja | /lang es\n"
            + "【ES】Primero elige un idioma: /lang zh | /lang en | /lang ja | /lang es";

        private static string BuildUsageGuide(CommandLanguage lang) => lang switch
        {
            CommandLanguage.Zh =>
                "GM 命令必须以「/」开头（命令名统一使用英文）。常用命令：\n"
                + "• /help — 查看所有命令与详细用法\n"
                + "• /lang zh|en|ja|es — 切换机器人语言\n"
                + "• /level <1-60> — 设置指挥官等级（自动领升级奖励并解锁玩法）\n"
                + "• /give dolls [max] — 发放全部角色（加 max 直接升至 60 级 6 椎）\n"
                + "• /give sigweapons [max] — 为已拥有的全部角色发放并装备专属武器\n"
                + "• /give collapse [数量] — 发放坍塌晶条（默认 50000）\n"
                + "• /give gacha [数量] — 发放全部抽卡券（常驻/限定角色与武器/时装池，默认各 100）\n"
                + "• /inventory addall — 一键解锁全图鉴并补满所有材料货币\n"
                + "• /evento search <词> | open <ID> [天数] — 搜索并强制开启任意活动\n"
                + "• /timewarp <毫秒时间戳|reset> — 临时修改服务器时间以测试限时内容",
            CommandLanguage.En =>
                "GM commands must start with '/'. Common commands:\n"
                + "• /help — View all commands & detailed help\n"
                + "• /lang zh|en|ja|es — Switch bot language\n"
                + "• /level <1-60> — Set Commander level (with level rewards & system unlocks)\n"
                + "• /give dolls [max] — Grant all dolls (add 'max' for Lv.60 V6)\n"
                + "• /give sigweapons [max] — Grant & equip every owned doll's signature weapon\n"
                + "• /give collapse [amount] — Grant Collapse Pieces (default 50000)\n"
                + "• /give gacha [amount] — Grant all gacha tickets (standard/limited/weapon/outfit, default 100 each)\n"
                + "• /inventory addall — Unlock everything (dolls, weapons, mods, skins, items, resources)\n"
                + "• /evento search <text> | open <id> [days] — Search & force-open any event\n"
                + "• /timewarp <unixMs|reset> — Override server clock for testing timed content",
            CommandLanguage.Ja =>
                "GM コマンドは「/」から入力してください（コマンド名は英語）。主なコマンド：\n"
                + "• /help — 全コマンド一覧と詳細説明\n"
                + "• /lang zh|en|ja|es — ボットの言語切替\n"
                + "• /level <1-60> — 指揮官レベルを変更（報酬付与＆機能解放）\n"
                + "• /give dolls [max] — 全人形を配布（max 付きで Lv.60・6 凸）\n"
                + "• /give sigweapons [max] — 所持中の全人形に専用武器を配布＆装備\n"
                + "• /give collapse [数量] — コーラップスピースを配布（既定 50000）\n"
                + "• /give gacha [数量] — 全ガチャ券を配布（恒常/限定キャラ・武器/衣装、既定各 100）\n"
                + "• /inventory addall — 全キャラ・武器・アイテム・資源を一括配布\n"
                + "• /evento search <語句> | open <ID> [日数] — 任意イベントを検索・強制開放\n"
                + "• /timewarp <unixMs|reset> — サーバー時刻を一時変更（reset で実時刻へ復帰）",
            _ =>
                "Los comandos GM deben empezar con '/'. Comandos principales:\n"
                + "• /help — Ver todos los comandos y ayuda detallada\n"
                + "• /lang zh|en|ja|es — Cambiar idioma del bot\n"
                + "• /level <1-60> — Ajustar nivel de comandante (con recompensas y desbloqueos)\n"
                + "• /give dolls [max] — Dar todas las muñecas (añade 'max' para Nv.60 V6)\n"
                + "• /give sigweapons [max] — Dar y equipar el arma insignia de cada muñeca\n"
                + "• /give collapse [cantidad] — Dar Piezas de Colapso (por defecto 50000)\n"
                + "• /give gacha [cantidad] — Dar todos los boletos de gacha (estándar/limitado/arma/traje, 100 c/u)\n"
                + "• /inventory addall — Desbloquear todo y rellenar materiales y monedas\n"
                + "• /evento search <texto> | open <id> [dias] — Buscar y abrir cualquier evento\n"
                + "• /timewarp <unixMs|reset> — Cambiar reloj del servidor (reset para restaurar)",
        };

        public override void HandleChatRead(CS_ChatRead request, Connection connection)
        {
            connection.Send(new SC_ChatRead
            {
                Uid = request.Uid,
            });
        }

        /// <summary>The built-in contact (UID 1) greets the commander the first time the conversation is opened.</summary>
        private const ulong BuiltInContactUid = 1;

        private static readonly string[] LegacyWelcomeTexts =
        [
            "¡Bienvenido a Griffin! Escribe /help para ver los comandos disponibles.",
            "【欢迎】欢迎来到 Griffin！输入 /help 查看可用命令，输入 /lang zh|en|es|all 可切换回复语言。\n"
            + "【Welcome】Welcome to Griffin! Type /help for available commands, or /lang zh|en|es|all to switch reply language.\n"
            + "【Bienvenido】¡Bienvenido a Griffin! Escribe /help para ver los comandos disponibles, o /lang zh|en|es|all para cambiar el idioma.",
            "【中文】欢迎来到 Griffin！输入 /help 查看命令，/lang zh 切换纯中文（支持 zh / en / ja / es / all）。\n"
            + "【EN】Welcome to Griffin! Type /help for commands, /lang en for English (zh / en / ja / es / all).\n"
            + "【日本語】Griffin へようこそ！/help でコマンド一覧、/lang ja で日本語に切替（zh / en / ja / es / all）。\n"
            + "【ES】¡Bienvenido a Griffin! Escribe /help para comandos, /lang es para español (zh / en / ja / es / all).",
        ];

        private const string WelcomeText =
            "【中文】欢迎来到 Griffin！请先输入 /lang zh 设为中文，再输入 /help 查看全部命令。\n"
            + "【EN】Welcome to Griffin! Run /lang en first, then /help to view all commands.\n"
            + "【日本語】Griffin へようこそ！まず /lang ja で日本語を選び、/help でコマンド一覧を確認してください。\n"
            + "【ES】¡Bienvenido a Griffin! Primero escribe /lang es y luego /help para ver los comandos.";

        public override void HandleChatDetail(CS_ChatDetail request, Connection connection)
        {
            if (request.Uid == BuiltInContactUid)
                EnsureWelcome(connection);

            List<ChatMessage> messages = LoadMessages(connection, request.Uid);
            connection.Send(new SC_ChatDetail
            {
                Uid = request.Uid,
                Chat = new Chat
                {
                    CounterType = JCODPDKNMBI.CounterDefault,
                    LastId = DPKCGBBDMAM.ResetNone,
                    PJBOAGJCMKK = KCCBHFPHCPD.Default,
                    AJNAPNNKIFC = false,
                },
                History = new FNMCGHAOALB
                {
                    KCBKEINNPGK = { messages },
                },
            });
        }

        private static ChatMessage CreateMessage(string text, uint emoji, bool active)
        {
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return new ChatMessage
            {
                Id = nowMs * 1000 + Interlocked.Increment(ref _messageSequence) % 1000,
                Active = active,
                Message = text,
                Emoji = emoji,
                Ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            };
        }

        /// <summary>
        /// The free-server notice (the server was resold on second-hand markets): sent once per account on first login so the player sees it
        /// without being spammed on every subsequent login.
        /// </summary>
        internal static ChatMessage? PushFreeNotice(Connection connection, IAccountStateService accountState)
        {
            if (connection.Account is null)
                return null;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                if (accountState.Get<bool?>(uid, FreeNoticeKey) == true)
                    return null;

                Dictionary<string, List<StoredChatMessage>> conversations =
                    accountState.Get<Dictionary<string, List<StoredChatMessage>>>(uid, HistoryKey) ?? [];
                string peer = BuiltInContactUid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!conversations.TryGetValue(peer, out List<StoredChatMessage>? history))
                    conversations[peer] = history = [];

                if (history.Any(m => m.Text == FreeNoticeText || m.Text == LegacyFreeNoticeText))
                {
                    accountState.Set<bool?>(uid, FreeNoticeKey, true);
                    return null;
                }

                ChatMessage notice = CreateMessage(FreeNoticeText, emoji: 0, active: false);
                history.Add(new StoredChatMessage(notice.Id, false, FreeNoticeText, 0, notice.Ts));
                accountState.Set(uid, HistoryKey, conversations);
                accountState.Set<bool?>(uid, FreeNoticeKey, true);
                return notice;
            }
        }

        internal const ulong FreeNoticeSender = BuiltInContactUid;

        private const string LegacyFreeNoticeText =
            "【免费声明】本服务器免费，禁止倒卖。如果你是花钱买的，你被骗了，请退款并举报卖家。官方免费下载：github.com/jhon1466/GRIFFIN\n"
            + "【Aviso】Este servidor es GRATIS. Si pagaste por él, te estafaron: pide el reembolso y denuncia al vendedor. Descarga oficial: github.com/jhon1466/GRIFFIN\n"
            + "【Notice】This server is FREE. If you paid for it, you were scammed: ask for a refund and report the seller. Official download: github.com/jhon1466/GRIFFIN";

        private const string FreeNoticeText =
            "【免费声明】本服务器免费，禁止倒卖。如果你是花钱买的，你被骗了，请退款并举报卖家。官方免费下载：github.com/jhon1466/GRIFFIN\n"
            + "【Notice】This server is FREE. If you paid for it, you were scammed: ask for a refund and report the seller. Official download: github.com/jhon1466/GRIFFIN\n"
            + "【無料のお知らせ】本サーバーは無料です。転売品を購入された場合は返金を申請し出品者を報告してください。公式ダウンロード：github.com/jhon1466/GRIFFIN\n"
            + "【Aviso】Este servidor es GRATIS. Si pagaste por él, te estafaron: pide el reembolso y denuncia al vendedor. Descarga oficial: github.com/jhon1466/GRIFFIN";

        /// <summary>Puts the greeting at the top of the conversation with the built-in contact when it is not there yet (also for accounts that already chatted).</summary>
        private void EnsureWelcome(Connection connection)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                Dictionary<string, List<StoredChatMessage>> conversations =
                    accountState.Get<Dictionary<string, List<StoredChatMessage>>>(uid, HistoryKey) ?? [];
                string peer = BuiltInContactUid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!conversations.TryGetValue(peer, out List<StoredChatMessage>? history))
                    conversations[peer] = history = [];

                if (history.Any(m => m.Text == WelcomeText))
                    return;

                int legacyIndex = history.FindIndex(m => LegacyWelcomeTexts.Contains(m.Text));
                if (legacyIndex >= 0)
                {
                    StoredChatMessage old = history[legacyIndex];
                    history[legacyIndex] = old with { Text = WelcomeText };
                    accountState.Set(uid, HistoryKey, conversations);
                    return;
                }

                ChatMessage welcome = CreateMessage(WelcomeText, emoji: 0, active: false);
                long first = history.Count > 0 ? history.Min(m => m.Timestamp) : welcome.Ts;
                history.Insert(0, new StoredChatMessage(welcome.Id, false, WelcomeText, 0, Math.Min(first, welcome.Ts) - 1));
                accountState.Set(uid, HistoryKey, conversations);
            }
        }

        private void SaveMessage(Connection connection, ulong peerUid, ChatMessage message)
        {
            if (connection.Account is null)
                return;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                Dictionary<string, List<StoredChatMessage>> conversations =
                    accountState.Get<Dictionary<string, List<StoredChatMessage>>>(uid, HistoryKey) ?? [];
                string peer = peerUid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!conversations.TryGetValue(peer, out List<StoredChatMessage>? history))
                    conversations[peer] = history = [];

                history.Add(new StoredChatMessage(message.Id, message.Active, message.Message, message.Emoji, message.Ts));
                if (history.Count > MaxHistoryPerConversation)
                    history.RemoveRange(0, history.Count - MaxHistoryPerConversation);

                accountState.Set(uid, HistoryKey, conversations);
            }
        }

        private List<ChatMessage> LoadMessages(Connection connection, ulong peerUid)
        {
            if (connection.Account is null)
                return [];

            string peer = peerUid.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Dictionary<string, List<StoredChatMessage>> conversations =
                accountState.Get<Dictionary<string, List<StoredChatMessage>>>(connection.Account.Uid, HistoryKey) ?? [];
            return conversations.GetValueOrDefault(peer, []).Select(stored => new ChatMessage
            {
                Id = stored.Id,
                Active = stored.Active,
                Message = stored.Text,
                Emoji = stored.Emoji,
                Ts = stored.Timestamp,
            }).ToList();
        }

        private sealed record StoredChatMessage(long Id, bool Active, string Text, uint Emoji, long Timestamp);
    }
}
