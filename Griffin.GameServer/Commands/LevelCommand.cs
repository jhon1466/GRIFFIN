using System.Globalization;
using Google.Protobuf;
using Griffin.Command;
using Griffin.GameServer.Services;

namespace Griffin.GameServer.Commands;

[Command(
    "level",
    "[Prueba] Ajusta el nivel del comandante (1-60); puede afectar el ritmo de la historia principal y misiones de novato",
    "level <1-60>",
    CommandSource.Client,
    DescriptionEn = "[Test] Set Commander level (1-60); grants level rewards & unlocks (may affect main story / beginner pacing)",
    DescriptionZh = "[测试功能] 修改指挥官等级（1-60），自动领升级奖励并解锁玩法（可能影响主线与新手引导进度）",
    DescriptionJa = "[テスト機能] 指揮官レベルを変更（1-60）。報酬付与＆機能解放（メインストーリー・初心者進行に影響する可能性あり）")]
public sealed class LevelCommand(
    IAccountStateService accountState,
    IPlayerLevelService playerLevel,
    IRewardService rewards,
    ISystemUnlockService systemUnlocks) : ICommand
{
    [Argument(
        "level",
        "Nivel objetivo del comandante (entre 1 y 60)",
        flags: ArgumentFlags.Optional,
        DescriptionEn = "Target Commander level (1 to 60, e.g. /level 60)",
        DescriptionZh = "目标指挥官等级（1 到 60 的整数，例如 /level 30 或 /level 60）",
        DescriptionJa = "目標の指揮官レベル（1〜60 の整数、例：/level 30・/level 60）")]
    public string? Level { get; set; }

    public void Execute(CommandContext ctx)
    {
        CommandLanguage lang = ctx.Language;
        if (ctx.Connection?.Account is null)
        {
            ctx.Reply(CommandLang.Format(
                lang,
                "必须先登录账号才能使用此命令。",
                "You must be logged in to use this command.",
                "このコマンドを使用するにはログインが必要です。",
                "Debes haber iniciado sesión para usar este comando."));
            return;
        }

        string? raw = ResolveRawLevel(ctx.RawArgs, Level);
        if (string.IsNullOrWhiteSpace(raw)
            || !uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint target)
            || target is < 1 or > 60)
        {
            ctx.Reply(CommandLang.Format(
                lang,
                "参数无效。用法：/level <1-60>（例如 /level 30 或 /level 60）。",
                "Invalid level. Usage: /level <1-60> (e.g. /level 30 or /level 60).",
                "レベル指定が無効です。使用法：/level <1-60>（例：/level 30 または /level 60）。",
                "Nivel no válido. Uso: /level <1-60> (ej. /level 30 o /level 60)."));
            return;
        }

        uint uid = ctx.Connection.Account.Uid;
        bool isFresh = accountState.Get<bool?>(uid, FreshStartOptions.StateKey) ?? FreshStartOptions.IsFresh(uid);
        if (!isFresh)
        {
            ctx.Reply(CommandLang.Format(
                lang,
                "未修改：当前账号是老号（Veteran 模式），指挥官等级已固定为满级 Lv.60。",
                "Unchanged: this is a veteran account; Commander level is already fixed at Lv.60.",
                "変更なし：ベテランアカウントのため、指揮官レベルは既に最大 Lv.60 固定です。",
                "Sin cambios: esta es una cuenta veterana y su nivel ya es Nv.60 fijo."));
            return;
        }

        uint before = playerLevel.GetLevel(uid);
        if (before == target)
        {
            ctx.Reply(CommandLang.Format(
                lang,
                $"指挥官等级未变化：当前已经是 Lv.{before}。",
                $"Commander level unchanged: already Lv.{before}.",
                $"指揮官レベルに変更はありません：既に Lv.{before} です。",
                $"El nivel de comandante no cambió: ya es Nv.{before}."));
            return;
        }

        HashSet<uint> unlocksBefore = systemUnlocks.UnlockedSet(uid);
        List<IMessage> messages = [];
        uint exp = playerLevel.ExpToReach(uid, target);
        if (exp > 0)
            rewards.Grant(uid, 200, checked((int)exp), messages);
        else
            playerLevel.SetLevel(uid, target, messages);

        IReadOnlyList<uint> newlyUnlocked = systemUnlocks.NewlyUnlocked(uid, unlocksBefore);
        if (messages.Count > 0)
            ctx.Connection.SendAutoEncrypted(messages.ToArray());

        uint after = playerLevel.GetLevel(uid);
        ctx.Reply(CommandLang.Format(
            lang,
            $"指挥官等级已修改：Lv.{before} -> Lv.{after}（本次新解锁 {newlyUnlocked.Count} 项系统功能）。\n⚠️ 提示：此命令属于测试功能，强行调整等级可能影响主线剧情/新手引导及等级任务节奏；如个别玩法入口未立即刷新，重新登录即可。",
            $"Commander level changed: Lv.{before} -> Lv.{after} ({newlyUnlocked.Count} system(s) newly unlocked).\n⚠ Note: this is a test command; forcing Commander level may affect main story / beginner quest pacing. Relogin if any menu does not refresh immediately.",
            $"指揮官レベルを変更しました：Lv.{before} -> Lv.{after}（新規機能 {newlyUnlocked.Count} 件解放）。\n⚠ 注意：本コマンドはテスト機能です。レベルを強制変更するとメインストーリーや初心者任務の進行に影響する場合があります。画面が更新されない場合は再ログインしてください。",
            $"Nivel de comandante cambiado: Nv.{before} -> Nv.{after} ({newlyUnlocked.Count} función(es) desbloqueada(s)).\n⚠ Aviso: función de prueba; alterar el nivel puede afectar el ritmo de la historia principal o misiones de novato. Vuelve a iniciar sesión si algún menú no se actualiza."));
    }

    private static string? ResolveRawLevel(IReadOnlyDictionary<string, string> rawArgs, string? named)
    {
        if (!string.IsNullOrWhiteSpace(named))
            return named;

        foreach (var (key, value) in rawArgs)
        {
            if (key.Equals("level", StringComparison.OrdinalIgnoreCase))
                return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ? null : value;

            if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                return key;

            return value;
        }

        return null;
    }
}
