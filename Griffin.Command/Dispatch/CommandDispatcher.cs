using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Griffin.Common.Networking;

namespace Griffin.Command;

public sealed class CommandDispatcher(
    IServiceProvider rootProvider,
    CommandRegistry registry,
    ILogger<CommandDispatcher> logger)
{
    public void Dispatch(
        string input,
        CommandSource source,
        Connection? connection = null,
        Action<string>? clientReplyCallback = null,
        CommandLanguage language = CommandLanguage.En)
    {
        var (name, rawArgs) = CommandParser.Parse(input);
        if (name is null)
            return;

        if (!registry.TryGet(name, out var reg))
        {
            var msg = CommandLang.Format(
                language,
                $"未知命令：{name}。输入 /help 查看可用命令。",
                $"Unknown command: {name}. Type /help to see available commands.",
                $"不明なコマンドです：{name}。/help で利用可能なコマンドを確認してください。",
                $"Comando desconocido: {name}. Escribe /help para ver los comandos disponibles.");
            logger.LogWarning("{Message}", msg);

            clientReplyCallback?.Invoke(msg);

            return;
        }

        if (!reg.AllowedSources.HasFlag(source))
        {
            var msg = CommandLang.Format(
                language,
                $"命令 '{name}' 无法在 {source} 端使用。",
                $"Command '{name}' is not available from {source}.",
                $"コマンド '{name}' は {source} からは実行できません。",
                $"El comando '{name}' no está disponible desde {source}.");
            logger.LogWarning("{Message}", msg);

            clientReplyCallback?.Invoke(msg);

            return;
        }

        using var scope = rootProvider.CreateScope();
        var command = (ICommand)scope.ServiceProvider.GetRequiredService(reg.CommandType);

        var context = new CommandContext
        {
            Source = source,
            Connection = connection,
            Logger = logger,
            ClientReplyCallback = clientReplyCallback,
            RawArgs = rawArgs,
            Language = language,
        };

        var bindError = TryBindArguments(command, reg, rawArgs, language);
        if (bindError is not null)
        {
            string syntax = CommandUsageFormatter.BuildSyntax(reg);
            string usage = CommandLang.Format(
                language,
                $"用法：{syntax}",
                $"Usage: {syntax}",
                $"使用法：{syntax}",
                $"Uso: {syntax}");
            context.Reply($"{bindError}\n{usage}");
            return;
        }

        try
        {
            command.Execute(context);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Command '{Name}' failed", name);
            context.Reply(CommandLang.Inline(language, $"错误：{ex.Message}", $"Error: {ex.Message}", $"エラー：{ex.Message}", $"Error: {ex.Message}"));
        }
    }

    private static string? TryBindArguments(
        ICommand command,
        CommandRegistration reg,
        Dictionary<string, string> rawArgs,
        CommandLanguage language)
    {
        foreach (var argReg in reg.Arguments)
        {
            if (rawArgs.TryGetValue(argReg.Name, out var rawValue))
            {
                if (!argReg.Pattern.IsMatch(rawValue))
                {
                    return CommandLang.Format(
                        language,
                        $"参数 '{argReg.Name}' 的值 '{rawValue}' 不符合格式 \"{argReg.Pattern}\"。",
                        $"Argument '{argReg.Name}' value '{rawValue}' does not match pattern \"{argReg.Pattern}\".",
                        $"引数 '{argReg.Name}' の値 '{rawValue}' が形式 \"{argReg.Pattern}\" に一致しません。",
                        $"El valor '{rawValue}' del argumento '{argReg.Name}' no coincide con el patrón \"{argReg.Pattern}\".");
                }

                var converter = TypeDescriptor.GetConverter(argReg.Property.PropertyType);
                if (converter.CanConvertFrom(typeof(string)))
                {
                    try
                    {
                        var converted = converter.ConvertFromInvariantString(rawValue);
                        argReg.Property.SetValue(command, converted);
                    }
                    catch (Exception ex)
                    {
                        return CommandLang.Format(
                            language,
                            $"参数 '{argReg.Name}' 的值 '{rawValue}' 无效：{ex.Message}",
                            $"Invalid value '{rawValue}' for argument '{argReg.Name}': {ex.Message}",
                            $"引数 '{argReg.Name}' の値 '{rawValue}' は無効です：{ex.Message}",
                            $"Valor '{rawValue}' no válido para el argumento '{argReg.Name}': {ex.Message}");
                    }
                }
                else
                {
                    return CommandLang.Format(
                        language,
                        $"无法将参数 '{argReg.Name}' 的值 '{rawValue}' 转换为 {argReg.Property.PropertyType.Name}。",
                        $"Cannot convert value '{rawValue}' to type '{argReg.Property.PropertyType.Name}' for argument '{argReg.Name}'.",
                        $"引数 '{argReg.Name}' の値 '{rawValue}' を型 '{argReg.Property.PropertyType.Name}' に変換できません。",
                        $"No se puede convertir '{rawValue}' al tipo '{argReg.Property.PropertyType.Name}' para el argumento '{argReg.Name}'.");
                }
            }
            else if (argReg.Required)
            {
                return CommandLang.Format(
                    language,
                    $"缺少必填参数：{argReg.Name}",
                    $"Missing required argument: {argReg.Name}",
                    $"必須の引数が不足しています：{argReg.Name}",
                    $"Falta el argumento obligatorio: {argReg.Name}");
            }
        }

        return null;
    }
}
