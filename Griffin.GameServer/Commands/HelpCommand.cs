using System.Text;
using Griffin.Command;

namespace Griffin.GameServer.Commands;

[Command(
    "help",
    "Muestra la lista de comandos y la ayuda detallada de cada uno",
    "help [command]",
    DescriptionEn = "List all available commands or show detailed usage for one command",
    DescriptionZh = "查看所有可用命令列表，或输入 /help <命令名> 查看某条命令的详细说明",
    DescriptionJa = "全コマンド一覧を表示、または /help <コマンド名> で詳細ヘルプを表示")]
public sealed class HelpCommand(CommandRegistry registry) : ICommand
{
    [Argument(
        "command",
        "Nombre del comando en inglés del que mostrar ayuda (ej. give, level, inventory, timewarp)",
        flags: ArgumentFlags.Optional,
        DescriptionEn = "Command name to inspect (e.g. give, level, inventory, evento, timewarp)",
        DescriptionZh = "要查看详情的英文命令名（例如 give、level、inventory、evento、timewarp）",
        DescriptionJa = "詳細を表示する英語コマンド名（例：give, level, inventory, evento, timewarp）")]
    public string? Command { get; set; }

    public void Execute(CommandContext ctx)
    {
        CommandLanguage lang = ctx.Language;
        var commands = registry.GetAll()
            .Where(r => r.AllowedSources.HasFlag(ctx.Source))
            .ToList();

        var target = ResolveTargetCommand(ctx, commands);
        if (target is not null)
        {
            if (!registry.TryGet(target, out var reg))
            {
                ctx.Reply(CommandLang.Format(
                    lang,
                    $"未知命令：{target}。输入 /help 查看所有可用命令。",
                    $"Unknown command: {target}. Type /help to see all commands.",
                    $"不明なコマンドです：{target}。/help でコマンド一覧を確認してください。",
                    $"Comando desconocido: {target}. Escribe /help para ver todos los comandos."));
                return;
            }

            ctx.Reply(CommandHelpFormatter.FormatDetail(reg, lang));
            return;
        }

        ctx.Reply(CommandHelpFormatter.FormatSummary(commands, lang));
    }

    private string? ResolveTargetCommand(CommandContext ctx, IReadOnlyList<CommandRegistration> commands)
    {
        if (!string.IsNullOrWhiteSpace(Command))
            return Command;

        foreach (var (key, value) in ctx.RawArgs)
        {
            if (value != "true")
                continue;

            if (commands.Any(c => c.Name.Equals(key, StringComparison.OrdinalIgnoreCase)))
                return key;
        }

        return null;
    }

    private static class CommandHelpFormatter
    {
        public static string FormatSummary(IEnumerable<CommandRegistration> commands, CommandLanguage lang)
        {
            var list = commands.OrderBy(c => c.Name).ToList();
            var sb = new StringBuilder();

            switch (lang)
            {
                case CommandLanguage.Zh:
                    sb.AppendLine("Griffin GM 命令列表（所有命令统一英文、以 / 开头）");
                    sb.AppendLine("查看单条详细用法：/help <命令名>");
                    sb.AppendLine("切换回复语言：/lang zh（中文）| /lang en（英文）| /lang ja（日文）| /lang es（西语）");
                    sb.AppendLine();
                    foreach (var reg in list)
                        sb.AppendLine($"/{reg.Name} — {DescZh(reg)}");
                    break;

                case CommandLanguage.Ja:
                    sb.AppendLine("Griffin GM コマンド一覧（コマンド名は英語・先頭に /）");
                    sb.AppendLine("詳細ヘルプ：/help <コマンド名>");
                    sb.AppendLine("言語切替：/lang zh | /lang en | /lang ja | /lang es");
                    sb.AppendLine();
                    foreach (var reg in list)
                        sb.AppendLine($"/{reg.Name} — {DescJa(reg)}");
                    break;

                case CommandLanguage.Es:
                    sb.AppendLine("Comandos GM de Griffin (nombres en inglés, empiezan con /)");
                    sb.AppendLine("Ayuda detallada: /help <comando>");
                    sb.AppendLine("Cambiar idioma: /lang zh | /lang en | /lang ja | /lang es");
                    sb.AppendLine();
                    foreach (var reg in list)
                        sb.AppendLine($"/{reg.Name} — {reg.Description}");
                    break;

                default:
                    sb.AppendLine("Griffin GM Commands (English names, start with /)");
                    sb.AppendLine("Detailed usage: /help <command>");
                    sb.AppendLine("Switch language: /lang zh | /lang en | /lang ja | /lang es");
                    sb.AppendLine();
                    foreach (var reg in list)
                        sb.AppendLine($"/{reg.Name} — {DescEn(reg)}");
                    break;
            }

            return sb.ToString().TrimEnd();
        }

        public static string FormatDetail(CommandRegistration reg, CommandLanguage lang)
        {
            var sb = new StringBuilder();
            string syntax = CommandUsageFormatter.BuildSyntax(reg);

            switch (lang)
            {
                case CommandLanguage.Zh:
                    sb.AppendLine($"/{reg.Name} — {DescZh(reg)}");
                    sb.AppendLine($"用法：/{syntax}");
                    break;

                case CommandLanguage.Ja:
                    sb.AppendLine($"/{reg.Name} — {DescJa(reg)}");
                    sb.AppendLine($"使用法：/{syntax}");
                    break;

                case CommandLanguage.Es:
                    sb.AppendLine($"/{reg.Name} — {reg.Description}");
                    sb.AppendLine($"Uso: /{syntax}");
                    break;

                default:
                    sb.AppendLine($"/{reg.Name} — {DescEn(reg)}");
                    sb.AppendLine($"Usage: /{syntax}");
                    break;
            }

            if (reg.Arguments.Count > 0)
            {
                sb.AppendLine();
                foreach (var arg in reg.Arguments)
                {
                    string desc = lang switch
                    {
                        CommandLanguage.Zh => arg.Required ? $"必填。{DescZh(arg)}" : DescZh(arg),
                        CommandLanguage.Ja => arg.Required ? $"必須。{DescJa(arg)}" : DescJa(arg),
                        CommandLanguage.Es => arg.Required ? $"Obligatorio. {arg.Description}" : arg.Description,
                        _ => arg.Required ? $"Required. {DescEn(arg)}" : DescEn(arg),
                    };
                    sb.AppendLine($"• {arg.Name}: {desc}");
                }
            }

            return sb.ToString().TrimEnd();
        }

        private static string DescEn(CommandRegistration reg) =>
            string.IsNullOrWhiteSpace(reg.DescriptionEn) ? reg.Description : reg.DescriptionEn;

        private static string DescZh(CommandRegistration reg) =>
            string.IsNullOrWhiteSpace(reg.DescriptionZh) ? DescEn(reg) : reg.DescriptionZh;

        private static string DescJa(CommandRegistration reg) =>
            string.IsNullOrWhiteSpace(reg.DescriptionJa) ? DescEn(reg) : reg.DescriptionJa;

        private static string DescEn(ArgumentRegistration arg) =>
            string.IsNullOrWhiteSpace(arg.DescriptionEn) ? arg.Description : arg.DescriptionEn;

        private static string DescZh(ArgumentRegistration arg) =>
            string.IsNullOrWhiteSpace(arg.DescriptionZh) ? DescEn(arg) : arg.DescriptionZh;

        private static string DescJa(ArgumentRegistration arg) =>
            string.IsNullOrWhiteSpace(arg.DescriptionJa) ? DescEn(arg) : arg.DescriptionJa;
    }
}
