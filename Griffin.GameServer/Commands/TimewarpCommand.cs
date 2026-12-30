using Griffin.Command;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using System.Globalization;

namespace Griffin.GameServer.Commands;

[Command(
    "timewarp",
    "[Prueba] Cambia temporalmente el reloj del servidor para probar banners, eventos o reinicios diarios (usa 'reset' o 0 para restaurar)",
    "timewarp <unixMs|reset> [uid]",
    CommandSource.All,
    DescriptionEn = "[Test] Override server clock for testing past/future banners, events, or daily resets (pass Unix ms or 'reset'/0)",
    DescriptionZh = "[测试功能] 时间穿越：临时修改当前连接的服务器时钟，用于测试过去/未来的限时卡池、活动或每日刷新（填 Unix 毫秒时间戳，填 reset 或 0 恢复真实时间）",
    DescriptionJa = "[テスト機能] サーバー時刻を一時変更し、過去/未来のガチャ・イベント・日次更新をテスト（Unix ミリ秒、reset または 0 で実時刻復帰）")]
public sealed class TimewarpCommand(ConnectionManager connectionManager) : ICommand
{
    [Argument(
        "serverTime",
        "Timestamp Unix en milisegundos (ej. 1798600000000) o 'reset'/0 para volver a la hora real",
        flags: ArgumentFlags.Optional,
        DescriptionEn = "Unix timestamp in milliseconds (e.g. 1798600000000), or 'reset' / 0 to restore real time",
        DescriptionZh = "目标时间的 Unix 毫秒时间戳（例如 1798600000000），或输入 reset / 0 恢复当前真实时间",
        DescriptionJa = "目標時刻の Unix ミリ秒（例：1798600000000）、または reset / 0 で実時刻へ戻す")]
    public string? ServerTime { get; set; }

    [Argument(
        "uid",
        "UID del jugador (solo obligatorio si se ejecuta desde la consola del servidor)",
        flags: ArgumentFlags.Optional,
        DescriptionEn = "Target player UID (only required when run from server console)",
        DescriptionZh = "目标玩家 UID（仅在服务端控制台执行时需要填写，游戏内聊天可省略）",
        DescriptionJa = "対象プレイヤーの UID（サーバーコンソール実行時のみ必須、ゲーム内チャットでは不要）")]
    public uint Uid { get; set; }

    public void Execute(CommandContext ctx)
    {
        CommandLanguage lang = ctx.Language;

        if (!TryResolveArguments(ctx.RawArgs, lang, out bool reset, out long requestedServerTime, out uint requestedUid, out string? argumentError))
        {
            ctx.Reply(argumentError!);
            return;
        }

        Connection? targetConnection = null;
        uint targetUid;

        if (ctx.Connection is not null)
        {
            if (ctx.Connection.Account is null)
            {
                ctx.Reply(CommandLang.Format(
                    lang,
                    "当前连接尚未登录任何账号。",
                    "This connection does not have an authenticated account yet.",
                    "この接続にはまだ認証済みアカウントがありません。",
                    "Esta conexión aún no tiene una cuenta autenticada."));
                return;
            }

            targetConnection = ctx.Connection;
            targetUid = ctx.Connection.Account.Uid;
        }
        else
        {
            if (requestedUid == 0)
            {
                ctx.Reply(CommandLang.Format(
                    lang,
                    "在控制台使用时必须提供玩家 UID。用法：timewarp <unixMs|reset> <uid>",
                    "Player uid is required from console. Usage: timewarp <unixMs|reset> <uid>",
                    "コンソール実行時はプレイヤー UID が必要です。使用法：timewarp <unixMs|reset> <uid>",
                    "Desde la consola hace falta el uid del jugador. Uso: timewarp <unixMs|reset> <uid>"));
                return;
            }

            targetUid = requestedUid;
            foreach (Connection connection in connectionManager.Connections)
            {
                if (connection.Account?.Uid == targetUid)
                {
                    targetConnection = connection;
                    break;
                }
            }

            if (targetConnection is null)
            {
                ctx.Reply(CommandLang.Format(
                    lang,
                    $"未找到 UID {targetUid} 的在线连接。",
                    $"No active connection found for uid {targetUid}.",
                    $"UID {targetUid} のアクティブな接続が見つかりません。",
                    $"No hay ninguna conexión activa para el uid {targetUid}."));
                return;
            }
        }

        targetConnection.ServerTimeOverride = reset ? null : requestedServerTime;
        long syncedSec = targetConnection.GameClockSeconds();
        targetConnection.Send(new SC_Sync
        {
            Timestamp = syncedSec,
            ActiveTime = 0
        });

        string formattedTime = DateTimeOffset.FromUnixTimeSeconds(syncedSec).ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm:ss 'UTC+8'");
        if (reset)
        {
            ctx.Reply(CommandLang.Format(
                lang,
                $"已恢复 UID {targetUid} 的真实服务器时间（当前：{formattedTime}）。",
                $"Restored real server clock for uid {targetUid} (now: {formattedTime}).",
                $"UID {targetUid} のサーバー時刻を実時刻へ戻しました（現在：{formattedTime}）。",
                $"Reloj real restaurado para el uid {targetUid} (actual: {formattedTime})."));
        }
        else
        {
            ctx.Reply(CommandLang.Format(
                lang,
                $"已将 UID {targetUid} 的服务器时间设为 {formattedTime}（时间戳 {requestedServerTime}）。\n⚠️ 提示：此命令属于测试功能，改时间可能影响每日签到/任务/限时活动状态，测试完请输入 /timewarp reset 恢复真实时间。",
                $"Server clock set to {formattedTime} (raw {requestedServerTime}) for uid {targetUid}.\n⚠ Note: test command; altering server time may affect daily check-ins, quests, or event timers. Run /timewarp reset when done.",
                $"UID {targetUid} のサーバー時刻を {formattedTime}（{requestedServerTime}）に設定しました。\n⚠ 注意：テスト機能です。時刻変更はログインボーナス・任務・イベント期限に影響する場合があります。終了時は /timewarp reset で戻してください。",
                $"Reloj fijado en {formattedTime} ({requestedServerTime}) para el uid {targetUid}.\n⚠ Aviso: función de prueba; cambiar la hora puede afectar misiones diarias o eventos. Usa /timewarp reset al terminar."));
        }
    }

    private bool TryResolveArguments(
        IReadOnlyDictionary<string, string> rawArgs,
        CommandLanguage lang,
        out bool reset,
        out long serverTime,
        out uint uid,
        out string? error)
    {
        reset = false;
        serverTime = 0;
        uid = Uid;
        error = null;
        bool hasServerTime = false;

        if (!string.IsNullOrWhiteSpace(ServerTime))
        {
            if (IsResetToken(ServerTime))
            {
                reset = true;
                hasServerTime = true;
            }
            else if (long.TryParse(ServerTime, NumberStyles.Integer, CultureInfo.InvariantCulture, out serverTime))
            {
                reset = serverTime == 0;
                hasServerTime = true;
            }
            else
            {
                error = CommandLang.Format(
                    lang,
                    $"serverTime 参数无效：'{ServerTime}'。请填 Unix 毫秒时间戳或 reset。",
                    $"Invalid serverTime value: '{ServerTime}'. Pass a Unix ms timestamp or 'reset'.",
                    $"serverTime の値が無効です：'{ServerTime}'。Unix ミリ秒または reset を指定してください。",
                    $"Valor de serverTime no válido: '{ServerTime}'. Usa un timestamp Unix en ms o 'reset'.");
                return false;
            }
        }

        if (rawArgs.TryGetValue("uid", out string? namedUid))
        {
            if (!uint.TryParse(namedUid, NumberStyles.Integer, CultureInfo.InvariantCulture, out uid))
            {
                error = CommandLang.Format(
                    lang,
                    $"uid 参数无效：'{namedUid}'。",
                    $"Invalid uid value: '{namedUid}'.",
                    $"uid の値が無効です：'{namedUid}'。",
                    $"Valor de uid no válido: '{namedUid}'.");
                return false;
            }
        }

        List<string> positional = [];
        foreach (KeyValuePair<string, string> entry in rawArgs)
        {
            if (entry.Key.Equals("serverTime", StringComparison.OrdinalIgnoreCase)
                || entry.Key.Equals("uid", StringComparison.OrdinalIgnoreCase))
                continue;

            if (!string.Equals(entry.Value, "true", StringComparison.OrdinalIgnoreCase))
                continue;

            positional.Add(entry.Key);
        }

        if (!hasServerTime && positional.Count > 0)
        {
            string first = positional[0];
            if (IsResetToken(first))
            {
                reset = true;
                hasServerTime = true;
            }
            else if (long.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out serverTime))
            {
                reset = serverTime == 0;
                hasServerTime = true;
            }
            else
            {
                error = CommandLang.Format(
                    lang,
                    $"serverTime 参数无效：'{first}'。用法：/timewarp <unixMs|reset> [uid]",
                    $"Invalid serverTime value: '{first}'. Usage: /timewarp <unixMs|reset> [uid]",
                    $"serverTime の値が無効です：'{first}'。使用法：/timewarp <unixMs|reset> [uid]",
                    $"Valor de serverTime no válido: '{first}'. Uso: /timewarp <unixMs|reset> [uid]");
                return false;
            }
        }

        if (uid == 0 && positional.Count > 1)
        {
            if (!uint.TryParse(positional[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out uid))
            {
                error = CommandLang.Format(
                    lang,
                    $"uid 参数无效：'{positional[1]}'。",
                    $"Invalid uid value: '{positional[1]}'.",
                    $"uid の値が無効です：'{positional[1]}'.",
                    $"Valor de uid no válido: '{positional[1]}'.");
                return false;
            }
        }

        if (!hasServerTime)
        {
            error = CommandLang.Format(
                lang,
                "缺少时间参数。用法：/timewarp <unixMs|reset> [uid]（例如 /timewarp 1798600000000 或 /timewarp reset）",
                "Missing serverTime argument. Usage: /timewarp <unixMs|reset> [uid] (e.g. /timewarp 1798600000000 or /timewarp reset)",
                "時刻引数が不足しています。使用法：/timewarp <unixMs|reset> [uid]（例：/timewarp 1798600000000 または /timewarp reset）",
                "Falta serverTime. Uso: /timewarp <unixMs|reset> [uid] (ej. /timewarp 1798600000000 o /timewarp reset)");
            return false;
        }

        return true;
    }

    private static bool IsResetToken(string value) =>
        value.Equals("reset", StringComparison.OrdinalIgnoreCase)
        || value.Equals("now", StringComparison.OrdinalIgnoreCase)
        || value.Equals("real", StringComparison.OrdinalIgnoreCase);
}
