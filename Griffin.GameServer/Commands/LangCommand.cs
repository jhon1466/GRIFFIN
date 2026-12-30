using Griffin.Command;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Commands;

[Command(
    "lang",
    "Cambia el idioma de respuesta del bot (zh / en / ja / es)",
    "lang <zh|en|ja|es>",
    CommandSource.Client,
    DescriptionEn = "Switch bot reply language (zh / en / ja / es)",
    DescriptionZh = "切换机器人回复语言（zh 中文 / en 英文 / ja 日文 / es 西语）",
    DescriptionJa = "ボットの返信言語を切替（zh 中国語 / en 英語 / ja 日本語 / es スペイン語）")]
public sealed class LangCommand(IAccountStateService accountState) : ICommand
{
    internal const string StateKey = "chat.lang";

    [Argument(
        "language",
        "Código de idioma: zh (chino), en (inglés), ja (japonés), es (español)",
        flags: ArgumentFlags.Optional | ArgumentFlags.IgnoreCase,
        DescriptionEn = "Language code: zh (Chinese), en (English), ja (Japanese), es (Spanish)",
        DescriptionZh = "语言代码：zh（中文）、en（英文）、ja（日文）、es（西班牙语）",
        DescriptionJa = "言語コード：zh（中国語）、en（英語）、ja（日本語）、es（スペイン語）")]
    public string? Language { get; set; }

    public void Execute(CommandContext ctx)
    {
        if (ctx.Connection?.Account is null)
        {
            ctx.Reply(CommandLang.Format(
                ctx.Language,
                "必须先登录账号才能切换语言。",
                "You must be logged in to change language.",
                "言語を切り替えるにはログインが必要です。",
                "Debes haber iniciado sesión para cambiar el idioma."));
            return;
        }

        string? requested = ResolveRequested(ctx.RawArgs, Language);
        if (string.IsNullOrWhiteSpace(requested))
        {
            uint uid0 = ctx.Connection.Account.Uid;
            bool chosen = CommandLang.TryParse(accountState.Get<string>(uid0, StateKey), out CommandLanguage current);
            if (!chosen)
            {
                ctx.Reply(
                    "【中文】请选择语言：/lang zh | /lang en | /lang ja | /lang es\n"
                    + "【EN】Choose a language: /lang zh | /lang en | /lang ja | /lang es\n"
                    + "【日本語】言語を選択してください：/lang zh | /lang en | /lang ja | /lang es\n"
                    + "【ES】Elige un idioma: /lang zh | /lang en | /lang ja | /lang es");
            }
            else
            {
                string code = CommandLang.Code(current);
                ctx.Reply(CommandLang.Format(
                    current,
                    $"当前语言：{code}。切换用法：/lang zh（中文）| /lang en（英文）| /lang ja（日文）| /lang es（西语）",
                    $"Current language: {code}. Switch with: /lang zh | /lang en | /lang ja | /lang es",
                    $"現在の言語：{code}。切替：/lang zh | /lang en | /lang ja | /lang es",
                    $"Idioma actual: {code}. Cambia con: /lang zh | /lang en | /lang ja | /lang es"));
            }
            return;
        }

        if (!CommandLang.TryParse(requested, out CommandLanguage next))
        {
            ctx.Reply(CommandLang.Format(
                ctx.Language,
                $"不支持的语言 '{requested}'。请使用：/lang zh | /lang en | /lang ja | /lang es",
                $"Unsupported language '{requested}'. Use: /lang zh | /lang en | /lang ja | /lang es",
                $"未対応の言語 '{requested}' です。使用可能：/lang zh | /lang en | /lang ja | /lang es",
                $"Idioma no válido '{requested}'. Usa: /lang zh | /lang en | /lang ja | /lang es"));
            return;
        }

        uint uid = ctx.Connection.Account.Uid;
        lock (AccountLock.For(uid))
            accountState.Set(uid, StateKey, CommandLang.Code(next));

        ctx.Reply(next switch
        {
            CommandLanguage.Zh => "已设为简体中文。输入 /help 查看全部命令与说明，随时可用 /lang zh|en|ja|es 切换语言。",
            CommandLanguage.En => "Language set to English. Type /help to see all commands, or /lang zh|en|ja|es anytime to switch.",
            CommandLanguage.Ja => "日本語に設定しました。/help で全コマンドを確認でき、いつでも /lang zh|en|ja|es で変更できます。",
            _ => "Idioma configurado en español. Escribe /help para ver todos los comandos, o /lang zh|en|ja|es para cambiar.",
        });
    }

    private static string? ResolveRequested(IReadOnlyDictionary<string, string> rawArgs, string? named)
    {
        if (!string.IsNullOrWhiteSpace(named))
            return named;

        foreach (var (key, value) in rawArgs)
        {
            if (key.Equals("language", StringComparison.OrdinalIgnoreCase)
                || key.Equals("lang", StringComparison.OrdinalIgnoreCase))
                return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ? null : value;

            if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                return key;

            return value;
        }

        return null;
    }
}
