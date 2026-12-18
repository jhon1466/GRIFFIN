using System.Collections.Concurrent;
using Google.Protobuf;
using Griffin.Common.Networking;
using Griffin.Common.Packets;
using Serilog;

namespace Griffin.GameServer.Services
{
    /// <summary>
    /// The chat node of the guild channel (R-85), from the official capture and client 4.0.5171. The official server tells the client, on its
    /// main connection, where the chat node is (SC_ChatNodeNotifyAddr 11719 = {1: {1: 2 (guild channel), 2: "host:port", 3: channel id, 4: token}});
    /// the client opens a second connection there (its "Chat" channel, with its own ids 1201..1208) and logs in with
    /// CnChannelLogin 1201 {1: uid, 2: type, 3: channel, 4: token}; the node answers NcChannelLogin 1202 {1: channel, 2: the last messages}.
    /// A message is sent on the MAIN connection (CS_ChatNodeChat 11723 {1: {1: channel, 2: content}}, answered by an empty 11724) and the node
    /// pushes it to everyone in the channel (NcChannelBatchMsgs 1205 {1: channel, 2: message}). A message is
    /// {1: id, 2: sender {1: uid, 2: name, 3: portrait, 4: frame, 6: sex}, 3: time, 4: content (2 = text, 4 = sticker)}.
    /// Griffin is its own chat node: same host and port as the game (like the Darkov room), one channel per guild (its id).
    /// </summary>
    public sealed class ChatNodeRawHandler(IGuildService guilds, IServerStateStore store) : IRawPacketHandler
    {
        private const ushort NotifyAddr = 11719, FetchAddr = 11720, FetchAddrReply = 11721, NodeChat = 11723, NodeChatReply = 11724;
        private const ushort CnLogin = 1201, NcLogin = 1202, CnFetch = 1203, NcFetch = 1204, NcBatch = 1205, CnTakeDetail = 1207, NcTakeDetail = 1208;
        private const uint GuildChannelType = 2;
        private const int Keep = 100;

        private static readonly ConcurrentDictionary<string, uint> Tokens = new();
        private static readonly ConcurrentDictionary<ulong, ConcurrentDictionary<Connection, uint>> Channels = new();
        private static readonly object HistoryGate = new();
        private static long lastId;

        /// <summary>Tells a guild member where the chat node is (sent with the guild info at login and when they join a guild).</summary>
        public static void Announce(Connection connection, ulong channel)
        {
            if (connection.Account is null || channel == 0)
                return;
            string token = Convert.ToBase64String(Guid.NewGuid().ToByteArray())[..16];
            Tokens[token] = connection.Account.Uid;
            using MemoryStream inner = new();
            CodedOutputStream o = new(inner);
            o.WriteTag(1, WireFormat.WireType.Varint); o.WriteUInt32(GuildChannelType);
            o.WriteTag(2, WireFormat.WireType.LengthDelimited); o.WriteString(connection.LocalAddress);
            o.WriteTag(3, WireFormat.WireType.Varint); o.WriteUInt64(channel);
            o.WriteTag(4, WireFormat.WireType.LengthDelimited); o.WriteString(token);
            o.Flush();
            connection.SendRawPacket(NotifyAddr, Wrap(1, inner.ToArray()));
        }

        public bool TryHandle(Connection connection, ushort rawMsgId, byte[] payload)
        {
            switch (rawMsgId)
            {
                case CnLogin:
                    Login(connection, payload);
                    return true;
                case CnFetch:
                    {
                        ulong channel = Fields(payload).GetValueOrDefault(1).Varint;
                        connection.SendRawPacket(NcFetch, History(channel));
                        return true;
                    }
                case CnTakeDetail:
                    connection.SendRawPacket(NcTakeDetail, []);
                    return true;
                case NodeChat:
                    Chat(connection, payload);
                    return true;
                case FetchAddr:
                    // the client asks where the chat node is again (after a lost node connection): answer, then announce it (R-90)
                    connection.SendRawPacket(FetchAddrReply, []);
                    if (connection.Account is not null && guilds.Of(connection.Account.Uid) is { } own)
                        Announce(connection, own.Id);
                    return true;
                default:
                    return false;
            }
        }

        private void Login(Connection connection, byte[] payload)
        {
            Dictionary<int, (ulong Varint, byte[] Bytes)> f = Fields(payload);
            uint uid = (uint)f.GetValueOrDefault(1).Varint;
            ulong channel = f.GetValueOrDefault(3).Varint;
            string token = System.Text.Encoding.UTF8.GetString(f.GetValueOrDefault(4).Bytes ?? []);
            // only a member of the guild with the token the main connection handed out joins its channel
            if (!Tokens.TryGetValue(token, out uint owner) || owner != uid || guilds.Of(uid)?.Id != channel)
            {
                Log.Warning("Chat node: refused login of {Uid} to channel {Channel}.", uid, channel);
                return;
            }
            foreach (var members in Channels.Values)
                foreach (Connection old in members.Keys.Where(c => members[c] == uid && c != connection).ToList())
                    members.TryRemove(old, out _);
            Channels.GetOrAdd(channel, _ => new())[connection] = uid;
            connection.SendRawPacket(NcLogin, History(channel));
            Log.Information("Chat node: {Uid} joined channel {Channel}.", uid, channel);
        }

        private void Chat(Connection connection, byte[] payload)
        {
            connection.SendRawPacket(NodeChatReply, []);
            if (connection.Account is null)
                return;
            uint uid = connection.Account.Uid;
            Dictionary<int, (ulong Varint, byte[] Bytes)> request = Fields(Fields(payload).GetValueOrDefault(1).Bytes ?? []);
            ulong channel = request.GetValueOrDefault(1).Varint;
            byte[] content = request.GetValueOrDefault(2).Bytes ?? [];
            if (channel == 0 || guilds.Of(uid)?.Id != channel || content.Length == 0)
                return;

            Common.Proto.User user = guilds.BuildUser(uid);
            using MemoryStream sender = new();
            CodedOutputStream s = new(sender);
            s.WriteTag(1, WireFormat.WireType.Varint); s.WriteUInt64(uid);
            s.WriteTag(2, WireFormat.WireType.LengthDelimited); s.WriteString(user.Name);
            s.WriteTag(3, WireFormat.WireType.Varint); s.WriteUInt32(user.Portrait);
            s.WriteTag(4, WireFormat.WireType.Varint); s.WriteUInt32(user.PortraitFrame);
            s.WriteTag(6, WireFormat.WireType.Varint); s.WriteInt32((int)user.Sex);
            s.Flush();
            long id = Math.Max(Interlocked.Increment(ref lastId), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000);
            Interlocked.Exchange(ref lastId, id);
            using MemoryStream message = new();
            CodedOutputStream m = new(message);
            m.WriteTag(1, WireFormat.WireType.Varint); m.WriteUInt64((ulong)id);
            m.WriteTag(2, WireFormat.WireType.LengthDelimited); m.WriteBytes(ByteString.CopyFrom(sender.ToArray()));
            m.WriteTag(3, WireFormat.WireType.Varint); m.WriteInt64(GuildService.Now());
            m.WriteTag(4, WireFormat.WireType.LengthDelimited); m.WriteBytes(ByteString.CopyFrom(content));
            m.Flush();
            byte[] line = message.ToArray();

            lock (HistoryGate)
            {
                List<string> history = store.Get<List<string>>(Key(channel)) ?? [];
                history.Add(Convert.ToBase64String(line));
                if (history.Count > Keep)
                    history.RemoveRange(0, history.Count - Keep);
                store.Set(Key(channel), history);
            }

            byte[] batch = Channel(channel, [line]);
            if (Channels.TryGetValue(channel, out var members))
                foreach (Connection member in members.Keys.ToList())
                {
                    try { member.SendRawPacket(NcBatch, batch); }
                    catch (Exception) { members.TryRemove(member, out _); }
                }
        }

        private static string Key(ulong channel) => $"chat.channel.{channel}";

        private byte[] History(ulong channel)
        {
            List<string> history;
            lock (HistoryGate)
                history = store.Get<List<string>>(Key(channel)) ?? [];
            return Channel(channel, history.Select(Convert.FromBase64String));
        }

        private static byte[] Channel(ulong channel, IEnumerable<byte[]> messages)
        {
            using MemoryStream body = new();
            CodedOutputStream o = new(body);
            o.WriteTag(1, WireFormat.WireType.Varint); o.WriteUInt64(channel);
            foreach (byte[] message in messages)
            {
                o.WriteTag(2, WireFormat.WireType.LengthDelimited);
                o.WriteBytes(ByteString.CopyFrom(message));
            }
            o.Flush();
            return body.ToArray();
        }

        private static byte[] Wrap(int field, byte[] inner)
        {
            using MemoryStream body = new();
            CodedOutputStream o = new(body);
            o.WriteTag(field, WireFormat.WireType.LengthDelimited);
            o.WriteBytes(ByteString.CopyFrom(inner));
            o.Flush();
            return body.ToArray();
        }

        /// <summary>The top-level fields of a message: a varint or the bytes of a length-delimited field (the first of each number).</summary>
        private static Dictionary<int, (ulong Varint, byte[] Bytes)> Fields(byte[] payload)
        {
            Dictionary<int, (ulong, byte[])> fields = [];
            CodedInputStream input = new(payload);
            try
            {
                uint tag;
                while ((tag = input.ReadTag()) != 0)
                {
                    int number = (int)(tag >> 3);
                    switch (tag & 7)
                    {
                        case 0: { ulong v = input.ReadUInt64(); fields.TryAdd(number, (v, [])); break; }
                        case 2: { byte[] b = input.ReadBytes().ToByteArray(); fields.TryAdd(number, (0, b)); break; }
                        case 1: input.ReadFixed64(); break;
                        case 5: input.ReadFixed32(); break;
                        default: return fields;
                    }
                }
            }
            catch (InvalidProtocolBufferException) { }
            return fields;
        }
    }
}
