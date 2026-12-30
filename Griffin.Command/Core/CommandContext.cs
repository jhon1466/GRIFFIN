using Microsoft.Extensions.Logging;
using Griffin.Common.Networking;

namespace Griffin.Command;

public sealed class CommandContext
{
    public required CommandSource Source { get; init; }
    public Connection? Connection { get; init; }
    public required ILogger Logger { get; init; }
    public Action<string>? ClientReplyCallback { get; init; }
    public IReadOnlyDictionary<string, string> RawArgs { get; init; } = new Dictionary<string, string>();
    public CommandLanguage Language { get; init; } = CommandLanguage.En;

    public void Reply(string message)
    {
        ClientReplyCallback?.Invoke(message);
        Logger.LogInformation("[Cmd] {Message}", message);
    }
}
