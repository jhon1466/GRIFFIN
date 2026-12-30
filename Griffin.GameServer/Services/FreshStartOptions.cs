using Griffin.Common.Proto;

namespace Griffin.GameServer.Services;

/// <summary>
/// Configuration and baseline data for fresh-start mode (<c>GRIFFIN_FRESH_START=1</c>).
/// Matches the official CN post-tutorial handoff point (1-5 / BH-1-1, Lv.6 Female Commander,
/// Groza + Krolik + Nemesis, no hardcoded 123456789 resources) when enabled.
/// </summary>
public static class FreshStartOptions
{
    /// <summary>
    /// True when the request being handled belongs to a fresh-start account. The mode is per account (<see cref="StateKey"/>): an account created
    /// by this version starts from zero, an account that existed before keeps the complete endgame account ("veteran"). The account of a request
    /// is set by the packet dispatcher (<see cref="Enter"/>); outside a request (HTTP tools, startup) the answer is false.
    /// </summary>
    public static bool IsEnabled => Current.Value is uint uid && FreshAccounts.TryGetValue(uid, out bool fresh) && fresh;

    /// <summary>Account state key of the mode: true = fresh start, false = veteran.</summary>
    public const string StateKey = "account.fresh-start";

    /// <summary><c>GRIFFIN_FRESH_START=0</c> makes every new account a veteran (the old behaviour); by default new accounts start from zero.</summary>
    public static bool NewAccountsFresh =>
        !string.Equals(Environment.GetEnvironmentVariable("GRIFFIN_FRESH_START"), "0", StringComparison.OrdinalIgnoreCase);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, bool> FreshAccounts = new();
    private static readonly AsyncLocal<uint?> Current = new();

    /// <summary>Records the mode of an account (read from its state at login).</summary>
    public static void Remember(uint uid, bool fresh) => FreshAccounts[uid] = fresh;

    /// <summary>Returns whether a specific account is in fresh-start mode (safe across cross-account lookups).</summary>
    public static bool IsFresh(uint uid) => FreshAccounts.TryGetValue(uid, out bool fresh) && fresh;

    /// <summary>Runs the rest of the request as <paramref name="uid"/> (null = no account yet).</summary>
    public static IDisposable Enter(uint? uid)
    {
        uint? before = Current.Value;
        Current.Value = uid;
        return new Restore(before);
    }

    private sealed class Restore(uint? before) : IDisposable
    {
        public void Dispose() => Current.Value = before;
    }

    public static uint InitialLevel
    {
        get
        {
            string? raw = Environment.GetEnvironmentVariable("GRIFFIN_INITIAL_LEVEL");
            return uint.TryParse(raw, out uint lv) && lv is >= 1 and <= 60 ? lv : 6u;
        }
    }

    public static Sex InitialSex
    {
        get
        {
            string? raw = Environment.GetEnvironmentVariable("GRIFFIN_INITIAL_SEX");
            if (string.Equals(raw, "Male", StringComparison.OrdinalIgnoreCase) || raw == "1")
                return Sex.Male;
            return Sex.Female;
        }
    }

    public static string InitialName
    {
        get
        {
            string? raw = Environment.GetEnvironmentVariable("GRIFFIN_INITIAL_NAME");
            return string.IsNullOrWhiteSpace(raw) ? "griffin" : raw.Trim(); // same default as the normal mode; the player renames it with the pencil
        }
    }

    /// <summary>Default 3 starter dolls at post-tutorial handoff: Groza (1017), Krolik (1001), Nemesis (1008).</summary>
    public static uint[] InitialGunIds
    {
        get
        {
            string? raw = Environment.GetEnvironmentVariable("GRIFFIN_INITIAL_GUNS");
            if (!string.IsNullOrWhiteSpace(raw))
            {
                uint[] parsed = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(s => uint.TryParse(s, out uint id) ? id : 0u)
                    .Where(id => id != 0)
                    .Distinct()
                    .ToArray();
                if (parsed.Length > 0)
                    return parsed;
            }
            return [1017u, 1001u, 1008u];
        }
    }

    /// <summary>
    /// Cleared stages up to 1-4 + SL-1-2 (12 stars) + prologue (10001),
    /// leaving 1-5 (10107) and BH-1-1 (10141) ready for manual play.
    /// </summary>
    public static readonly (uint StageId, long PassedAt, uint Challenges)[] ClearedStages =
    [
        (10001, 1703592371, 0),
        (10101, 1703900194, 0),
        (10102, 1703900349, 0),
        (10103, 1703900704, 7),
        (10104, 1703900906, 7),
        (10105, 1703901048, 7),
        (10106, 1703901190, 7),
        (10183, 1703901077, 0),
        (10184, 1703901217, 0),
    ];

    /// <summary>
    /// Official post-tutorial starting resources:
    /// 1 = Collapse Piece (875), 2 = Sardis Gold (20000), 25 = Combat Report (800).
    /// </summary>
    public static readonly IReadOnlyDictionary<uint, int> InitialResources = new Dictionary<uint, int>
    {
        [1] = 875,
        [2] = 20000,
        [25] = 800,
    };
}
