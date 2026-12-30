using Griffin.Command;
using Griffin.Common.Table;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Commands;

[Command(
    "evento",
    "[Prueba] Busca, abre o cierra a mano cualquier evento pasado o futuro sin depender de la fecha (requiere relogin)",
    "evento search <text> | evento open <id> [days] | evento close <id> | evento list",
    CommandSource.All,
    DescriptionEn = "[Test] Search, force-open, or close any past/upcoming in-game event regardless of date (relogin to apply)",
    DescriptionZh = "[测试功能] 搜索并强制开启/关闭游戏内任意往期或限时活动（无视当前日期限制，重登后生效）",
    DescriptionJa = "[テスト機能] 過去・期間限定イベントを日付に関係なく検索・強制開放・終了（再ログインで反映）")]
public sealed class EventoCommand(ITableService tableService, IEventOverrideService overrides) : ICommand
{
    public void Execute(CommandContext ctx)
    {
        CommandLanguage lang = ctx.Language;
        List<string> words = ctx.RawArgs.Select(p => string.Equals(p.Value, "true", StringComparison.OrdinalIgnoreCase) ? p.Key : $"{p.Key}={p.Value}").ToList();
        string action = words.FirstOrDefault()?.ToLowerInvariant() ?? "list";
        List<EventCatalog.Entry> all = EventCatalog.All(tableService, overrides);

        switch (action)
        {
            case "search":
            case "find":
            case "buscar":
            {
                string text = string.Join(' ', words.Skip(1));
                var found = all.Where(e =>
                    text.Length == 0
                    || e.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                    || e.NameEn.Contains(text, StringComparison.OrdinalIgnoreCase)
                    || e.NameEs.Contains(text, StringComparison.OrdinalIgnoreCase)
                    || e.Id.ToString() == text).TakeLast(15).ToList();
                ctx.Reply(found.Count == 0
                    ? CommandLang.Format(
                        lang,
                        "未找到匹配该关键词的活动。",
                        "No events match that search text.",
                        "該当するイベントが見つかりませんでした。",
                        "No hay eventos con ese texto.")
                    : string.Join('\n', found.Select(e => Line(e, lang))));
                break;
            }
            case "open":
            case "abrir":
            {
                if (words.Count < 2 || !uint.TryParse(words[1], out uint id) || all.All(e => e.Id != id))
                {
                    ctx.Reply(CommandLang.Format(
                        lang,
                        "用法：/evento open <活动ID> [天数]（先用 /evento search <关键词> 查活动 ID）",
                        "Usage: /evento open <id> [days] (find id via: /evento search <text>)",
                        "使用法：/evento open <ID> [日数]（ID は /evento search <語句> で検索）",
                        "Uso: /evento open <id> [dias] (busca el id con: /evento search <texto>)"));
                    return;
                }

                int days = words.Count > 2 && int.TryParse(words[2], out int d) ? d : 14;
                EventOverrideService.Window w = overrides.Open(id, days);
                string until = DateTimeOffset.FromUnixTimeSeconds(w.Close).ToString("yyyy-MM-dd");
                ctx.Reply(CommandLang.Format(
                    lang,
                    $"活动 {id} 已强制开启至 {until}（共 {days} 天），重新登录游戏即可生效。\n⚠️ 提示：属于测试覆盖功能，如需恢复官方排期可输入 /evento close {id}。",
                    $"Event {id} force-opened until {until} ({days} day(s)). Re-enter the game to apply.\n⚠ Note: test override; use /evento close {id} to restore its official schedule.",
                    $"イベント {id} を {until} まで（{days} 日間）強制開放しました。再ログインで反映されます。\n⚠ 注意：テスト用の上書き機能です。公式スケジュールに戻すには /evento close {id} を実行してください。",
                    $"Evento {id} abierto hasta {until} ({days} día(s)). Vuelve a entrar al juego para verlo.\n⚠ Aviso: anulación de prueba; usa /evento close {id} para restaurar las fechas oficiales."));
                break;
            }
            case "close":
            case "cerrar":
            {
                if (words.Count < 2 || !uint.TryParse(words[1], out uint id))
                {
                    ctx.Reply(CommandLang.Format(
                        lang,
                        "用法：/evento close <活动ID>",
                        "Usage: /evento close <id>",
                        "使用法：/evento close <ID>",
                        "Uso: /evento close <id>"));
                    return;
                }

                ctx.Reply(overrides.Close(id)
                    ? CommandLang.Format(
                        lang,
                        $"活动 {id} 已恢复为官方排期。",
                        $"Event {id} restored to its official schedule.",
                        $"イベント {id} を公式スケジュールに戻しました。",
                        $"Evento {id} vuelve a sus fechas oficiales.")
                    : CommandLang.Format(
                        lang,
                        $"活动 {id} 当前并非手动开启状态。",
                        $"Event {id} was not manually opened.",
                        $"イベント {id} は手動開放されていません。",
                        $"El evento {id} no estaba abierto a mano."));
                break;
            }
            default:
            {
                var open = all.Where(e => e.Open is not null).ToList();
                ctx.Reply(open.Count == 0
                    ? CommandLang.Format(
                        lang,
                        "当前没有手动开启的活动。可用 /evento search <关键词> 搜索，再用 /evento open <ID> 开启。",
                        "No events are manually opened. Use /evento search <text> then /evento open <id>.",
                        "現在手動開放中のイベントはありません。/evento search <語句> で検索し /evento open <ID> で開放できます。",
                        "No hay eventos abiertos a mano. Usa /evento search <texto> y luego /evento open <id>.")
                    : string.Join('\n', open.Select(e => Line(e, lang))));
                break;
            }
        }
    }

    private static string Line(EventCatalog.Entry e, CommandLanguage lang)
    {
        string date = DateTimeOffset.FromUnixTimeSeconds(e.OfficialOpen).ToString("yyyy-MM-dd");
        string name = lang switch
        {
            CommandLanguage.Zh => string.IsNullOrWhiteSpace(e.Name) ? e.NameEn : e.Name,
            CommandLanguage.En => string.IsNullOrWhiteSpace(e.NameEn) ? e.Name : e.NameEn,
            CommandLanguage.Ja => !string.IsNullOrWhiteSpace(e.Name) && !string.IsNullOrWhiteSpace(e.NameEn) && !string.Equals(e.Name, e.NameEn, StringComparison.OrdinalIgnoreCase)
                ? $"{e.Name} ({e.NameEn})"
                : (!string.IsNullOrWhiteSpace(e.Name) ? e.Name : e.NameEn),
            _ => string.IsNullOrWhiteSpace(e.NameEs) ? (string.IsNullOrWhiteSpace(e.NameEn) ? e.Name : e.NameEn) : e.NameEs,
        };
        string openTag = e.Open is null ? "" : lang switch
        {
            CommandLanguage.Zh => " [已开启]",
            CommandLanguage.En => " [OPEN]",
            CommandLanguage.Ja => " [開放中]",
            _ => " [ABIERTO]",
        };
        string typeLabel = lang switch
        {
            CommandLanguage.Zh => "类型",
            CommandLanguage.Ja => "種別",
            CommandLanguage.Es => "tipo",
            _ => "type",
        };
        return $"{e.Id} [{typeLabel} {e.Type}] {name} ({date}){openTag}";
    }
}
