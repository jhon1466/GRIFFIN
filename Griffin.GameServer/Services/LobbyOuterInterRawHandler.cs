using System.Runtime.CompilerServices;
using System.Text.Json;
using Griffin.Common.Networking;
using Griffin.Common.Packets;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// Lobby "outer inter" (大厅外景互动 / 一起乘舟) protocol, msg ids 29940-29943, added by the 4.0.5446 client and
    /// missing from this server's protos:
    /// <list type="bullet">
    /// <item>29940 CS_LobbyOuterInterInfo (empty) -> 29941 SC_LobbyOuterInterInfo (list of per-inter read/unlock state)</item>
    /// <item>29942 CS_LobbyOuterInterRead {1: inter_id (1031202 = Boating), 2: slot 1..4} -> 29943 SC_LobbyOuterInterRead</item>
    /// </list>
    /// The client sends 29942 when a route (OutfitInterTimelineData row: 1 全景漫游, 2 亭台锚地, 3 荷池渡口, 4 桥边锚地) has
    /// finished playing and blocks on a network wait dialog until 29943 arrives. Without a reply the next route never
    /// unlocks. Bodies are read from outerinter.json (hot-read) so the wire format can be tuned without rebuilding:
    /// a hex string is sent verbatim, "echo" sends the request body back, a missing key sends an empty body.
    /// <para>
    /// The client only sends 29940 when it fully (re)loads the 3D lobby scene, which does not happen reliably, so the
    /// handler can also push 29941 proactively when a configured trigger message arrives (config key "push_on",
    /// e.g. "10903,29162,10896"); the push body is "push" (hex, defaults to the "29941" reply) and repeated pushes on
    /// the same connection are throttled by "push_dedup_sec" (default 3s). A push does not consume the trigger message:
    /// TryHandle returns false so the normal handler still processes it.
    /// </para>
    /// </summary>
    public sealed class LobbyOuterInterRawHandler(IAccountStateService accountState) : IRawPacketHandler
    {
        public sealed class State
        {
            /// <summary>inter id -> read route slots (1-based, OutfitInterTimelineData.Slot).</summary>
            public Dictionary<uint, List<uint>> Read { get; set; } = new();
        }

        private const string Key = "lobby.outerinter";
        private const ushort InfoReplyId = 29941;

        private static readonly string ConfigPath =
            Environment.GetEnvironmentVariable("GRIFFIN_OUTERINTER_FILE")
            ?? Path.Combine(AppContext.BaseDirectory, "outerinter.json");

        private sealed class Config
        {
            public Dictionary<string, string> Replies { get; } = new();
            public HashSet<ushort> PushOn { get; } = new();
            public string? PushBody { get; set; }
            public int PushDedupMs { get; set; } = 3000;
        }

        /// <summary>Built-in defaults: unlock 1031202 (Boating) slots 1..4, echo 29943, push on lobby background/load messages.</summary>
        private static Config DefaultConfig()
        {
            var cfg = new Config();
            cfg.Replies["29941"] = "0A0E0A0C08A2F83E12060A0401020304";
            cfg.Replies["29943"] = "echo";
            cfg.PushOn.Add(10903);
            cfg.PushOn.Add(29162);
            return cfg;
        }

        private static (DateTime Stamp, Config Config) cache = (DateTime.MinValue, DefaultConfig());

        private static Config LoadConfig()
        {
            try
            {
                if (!File.Exists(ConfigPath)) return DefaultConfig();
                DateTime stamp = File.GetLastWriteTimeUtc(ConfigPath);
                if (stamp == cache.Stamp) return cache.Config;

                var cfg = new Config();
                using var doc = JsonDocument.Parse(File.ReadAllText(ConfigPath));
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    switch (prop.Name)
                    {
                        case "push_on":
                            if (prop.Value.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var item in prop.Value.EnumerateArray())
                                    AddId(cfg.PushOn, item.ToString());
                            }
                            else
                            {
                                foreach (string part in (prop.Value.ToString() ?? "").Split(',', ';', ' '))
                                    AddId(cfg.PushOn, part);
                            }
                            break;
                        case "push":
                            cfg.PushBody = (prop.Value.ToString() ?? "").Trim();
                            break;
                        case "push_dedup_sec":
                            double sec = prop.Value.ValueKind == JsonValueKind.Number
                                ? prop.Value.GetDouble()
                                : (double.TryParse(prop.Value.ToString(), out double parsed) ? parsed : 3);
                            cfg.PushDedupMs = (int)Math.Max(0, sec * 1000);
                            break;
                        default:
                            cfg.Replies[prop.Name] = (prop.Value.ToString() ?? "").Trim();
                            break;
                    }
                }

                cache = (stamp, cfg);
                return cfg;
            }
            catch (Exception ex)
            {
                Console.WriteLine("[DIAG] outerinter.json error: " + ex.Message);
                return cache.Config;
            }
        }

        private static void AddId(HashSet<ushort> set, string? text)
        {
            if (ushort.TryParse((text ?? "").Trim(), out ushort id) && id != 0)
                set.Add(id);
        }

        private static byte[] ResolveBody(string? configured, byte[] requestPayload)
        {
            if (string.IsNullOrEmpty(configured)) return Array.Empty<byte>();
            if (configured.Equals("echo", StringComparison.OrdinalIgnoreCase)) return requestPayload;
            return Convert.FromHexString(configured.Replace(" ", "").Replace("-", ""));
        }

        /// <summary>
        /// Builds the 29941 SC_LobbyOuterInterInfo body from the stored read state (config value "state").
        /// Wire layout (reverse-engineered 2026-12-16, unlocks the three boating routes):
        /// {1: {1: repeated entry}} where entry = {1: inter_id (uint32), 2: {1: repeated slot (packed uint32)}}.
        /// With {1031202: [1,2,3,4]} this yields 0A0E0A0C08A2F83E12060A0401020304 (16 bytes).
        /// </summary>
        private static byte[] BuildStateBody(Dictionary<uint, List<uint>> read)
        {
            var m1 = new List<byte>();
            foreach ((uint interId, List<uint> slots) in read)
            {
                if (slots.Count == 0) continue;

                var packed = new List<byte>();
                foreach (uint slot in slots)
                {
                    uint v = slot;
                    do
                    {
                        byte b = (byte)(v & 0x7F);
                        v >>= 7;
                        if (v != 0) b |= 0x80;
                        packed.Add(b);
                    } while (v != 0);
                }

                var y = new List<byte>();
                y.Add(0x0A);
                WriteVarint(y, (ulong)packed.Count);
                y.AddRange(packed);

                var entry = new List<byte>();
                entry.Add(0x08);
                WriteVarint(entry, interId);
                entry.Add(0x12);
                WriteVarint(entry, (ulong)y.Count);
                entry.AddRange(y);

                m1.Add(0x0A);
                WriteVarint(m1, (ulong)entry.Count);
                m1.AddRange(entry);
            }

            var body = new List<byte>();
            body.Add(0x0A);
            WriteVarint(body, (ulong)m1.Count);
            body.AddRange(m1);
            return body.ToArray();
        }

        private static void WriteVarint(List<byte> buffer, ulong value)
        {
            do
            {
                byte b = (byte)(value & 0x7F);
                value >>= 7;
                if (value != 0) b |= 0x80;
                buffer.Add(b);
            } while (value != 0);
        }

        private sealed class PushBox
        {
            public long LastTicks;
        }

        private static readonly ConditionalWeakTable<Connection, PushBox> PushStates = new();

        public bool TryHandle(Connection connection, ushort rawMsgId, byte[] payload)
        {
            if (connection.Account is null)
                return false;

            Config cfg = LoadConfig();

            // Proactive 29941 push on configured trigger messages (the trigger itself is left for the normal handler).
            if (cfg.PushOn.Contains(rawMsgId))
            {
                PushBox box = PushStates.GetOrCreateValue(connection);
                bool due;
                lock (box)
                {
                    long now = Environment.TickCount64;
                    due = now - box.LastTicks >= cfg.PushDedupMs;
                    if (due) box.LastTicks = now;
                }

                if (due)
                {
                    string? spec = cfg.PushBody ?? cfg.Replies.GetValueOrDefault(InfoReplyId.ToString());
                    byte[] pushBody = ResolveOuterBody(spec, payload, connection.Account.Uid);
                    Console.WriteLine($"[DIAG] outerinter push trigger={rawMsgId} -> {InfoReplyId} ({pushBody.Length} bytes) {Convert.ToHexString(pushBody)}");
                    connection.SendRawPacket(InfoReplyId, pushBody);
                }

                return false;
            }

            if (rawMsgId is not (29940 or 29942))
                return false;

            uint uid = connection.Account.Uid;
            lock (AccountLock.For(uid))
            {
                State state = accountState.Get<State>(uid, Key) ?? new State();
                if (rawMsgId == 29942)
                {
                    uint interId = ReadUInt(payload, 1);
                    uint slot = ReadUInt(payload, 2);
                    if (interId != 0 && slot != 0)
                    {
                        if (!state.Read.TryGetValue(interId, out List<uint>? slots))
                            state.Read[interId] = slots = new List<uint>();
                        if (!slots.Contains(slot))
                            slots.Add(slot);
                        accountState.Set(uid, Key, state);
                    }

                    Console.WriteLine($"[DIAG] outerinter read uid={uid} inter={interId} slot={slot} payload={Convert.ToHexString(payload)} read=[{string.Join(",", state.Read.TryGetValue(interId, out List<uint>? cur) ? cur : new List<uint>())}]");
                }
                else
                {
                    Console.WriteLine($"[DIAG] outerinter info uid={uid} payload={Convert.ToHexString(payload)} read=[{string.Join("; ", state.Read.Select(kv => kv.Key + ":" + string.Join(",", kv.Value)))}]");
                }

                ushort replyId = (ushort)(rawMsgId + 1);
                byte[] body = ResolveOuterBody(cfg.Replies.GetValueOrDefault(replyId.ToString()), payload, uid);

                Console.WriteLine($"[DIAG] outerinter raw {rawMsgId} -> {replyId} ({body.Length} bytes) {Convert.ToHexString(body)}");
                connection.SendRawPacket(replyId, body);
                return true;
            }
        }

        private byte[] ResolveOuterBody(string? spec, byte[] payload, uint uid)
        {
            if (spec is not null && spec.Equals("state", StringComparison.OrdinalIgnoreCase))
            {
                State state = accountState.Get<State>(uid, Key) ?? new State();
                return BuildStateBody(state.Read);
            }

            return ResolveBody(spec, payload);
        }

        private static uint ReadUInt(byte[] b, int field)
        {
            int i = 0;
            while (i < b.Length)
            {
                ulong tag = ReadVarint(b, ref i);
                int wire = (int)(tag & 7);
                if ((int)(tag >> 3) == field && wire == 0)
                    return (uint)ReadVarint(b, ref i);
                if (!Skip(b, ref i, wire))
                    break;
            }

            return 0;
        }

        private static bool Skip(byte[] b, ref int i, int wire)
        {
            switch (wire)
            {
                case 0: ReadVarint(b, ref i); return true;
                case 1: i += 8; return true;
                case 5: i += 4; return true;
                case 2: int len = (int)ReadVarint(b, ref i); i += len; return true;
                default: return false;
            }
        }

        private static ulong ReadVarint(byte[] b, ref int i)
        {
            ulong value = 0;
            for (int shift = 0; i < b.Length && shift < 64; shift += 7)
            {
                byte c = b[i++];
                value |= (ulong)(c & 0x7F) << shift;
                if ((c & 0x80) == 0)
                    break;
            }

            return value;
        }
    }
}
