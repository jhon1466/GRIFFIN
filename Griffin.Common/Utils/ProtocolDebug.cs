using System;
using System.Collections.Generic;

namespace Griffin.Common.Utils
{
    /// <summary>
    /// Opt-in runtime switches for protocol and gameplay diagnostics. All switches default to off so steady-state
    /// traffic incurs only a single boolean check and zero allocations.
    /// <list type="bullet">
    ///   <item><c>GRIFFIN_LOG_HEX=1</c> — dump raw hex and decoded protobuf text for every packet (slow on login bursts).</item>
    ///   <item><c>GRIFFIN_DEBUG_MSGIDS=10373,10377,26012</c> — dump raw hex and decoded protobuf only for listed raw MsgIds.</item>
    ///   <item><c>GRIFFIN_DEBUG_MODULES=Darkov,Rouge2,GuildWar</c> (or <c>*</c>/<c>all</c>) — enable structured state-transition traces for specific subsystems.</item>
    /// </list>
    /// </summary>
    public static class ProtocolDebug
    {
        public static readonly bool LogAllHex = string.Equals(
            Environment.GetEnvironmentVariable("GRIFFIN_LOG_HEX"), "1", StringComparison.Ordinal);

        private static readonly HashSet<int>? TracedMsgIds = ParseIntSet(
            Environment.GetEnvironmentVariable("GRIFFIN_DEBUG_MSGIDS"));

        private static readonly HashSet<string>? EnabledModules = ParseStringSet(
            Environment.GetEnvironmentVariable("GRIFFIN_DEBUG_MODULES"));

        private static readonly bool AllModules = EnabledModules is not null
            && (EnabledModules.Contains("*") || EnabledModules.Contains("all"));

        public static bool HasTargetedMsgIds => TracedMsgIds is { Count: > 0 };

        public static bool ShouldTraceMsgId(int rawMsgId) =>
            LogAllHex || (TracedMsgIds is not null && TracedMsgIds.Contains(rawMsgId));

        public static bool IsModuleEnabled(string module) =>
            AllModules || (EnabledModules is not null && EnabledModules.Contains(module));

        /// <summary>Formats up to <paramref name="maxBytes"/> bytes as uppercase hex, appending <c>...</c> when truncated.</summary>
        public static string HexSnippet(ReadOnlySpan<byte> data, int maxBytes = 128)
        {
            if (data.Length == 0)
                return string.Empty;
            if (data.Length <= maxBytes)
                return Convert.ToHexString(data);
            return Convert.ToHexString(data[..maxBytes]) + $"...({data.Length}B)";
        }

        private static readonly char[] Separators = [',', ';', ' '];

        private static HashSet<int>? ParseIntSet(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;
            var set = new HashSet<int>();
            foreach (string part in raw.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
                if (int.TryParse(part.Trim(), out int id))
                    set.Add(id);
            return set.Count > 0 ? set : null;
        }

        private static HashSet<string>? ParseStringSet(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in raw.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = part.Trim();
                if (trimmed.Length > 0)
                    set.Add(trimmed);
            }
            return set.Count > 0 ? set : null;
        }
    }
}
