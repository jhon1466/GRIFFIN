using Google.Protobuf;
using Microsoft.Extensions.Logging;
using Griffin.Common.Manager;
using Griffin.Common.Packets;
using Griffin.Common.Protocol;
using Griffin.Common.Utils;
using Griffin.Database.Entities;
using System.Net.Sockets;

namespace Griffin.Common.Networking
{
    public class Connection(
        TcpClient client,
        PacketDispatcher dispatcher,
        ConnectionManager connectionManager,
        ILogger logger)
    {
        public PlayerSession? Session { get; set; }
        public AccountEntity? Account { get; set; }
        public long? ServerTimeOverride { get; set; }

        /// <summary>When the connection was accepted: the in-game clock sent by <c>SC_Sync</c> advances from the login time with it.</summary>
        public DateTime ConnectedAtUtc { get; } = DateTime.UtcNow;

        /// <summary>
        /// The in-game server time in <b>seconds</b>, as the client reads <c>SC_Sync.timestamp</c> (it adds its own elapsed time to it).
        /// Starts at <see cref="GameClockBase"/> (the time of the login bundle, which keeps the events and banners of this client version
        /// open) and advances with the real time of the connection; <see cref="ServerTimeOverride"/> (timewarp, milliseconds or seconds) replaces it.
        /// Milliseconds here made the client's date jump ~8 hours at every 30 s heartbeat, so its "new day" popups opened at every return to the lobby.
        /// </summary>
        public long GameClockSeconds()
        {
            if (ServerTimeOverride is { } forced)
                return forced >= 100_000_000_000L ? forced / 1000 : forced;

            // The REAL time by default (A-99): the clock was frozen at 2026-05-23 (GameClockBase), so the client, which decides what is open from its own tables
            // and this clock, showed the events and banners of that date instead of the current ones. GRIFFIN_GAME_CLOCK_BASE (unix seconds) restores a frozen start.
            if (long.TryParse(Environment.GetEnvironmentVariable("GRIFFIN_GAME_CLOCK_BASE"), out long frozen) && frozen > 0)
                return frozen + (long)(DateTime.UtcNow - ConnectedAtUtc).TotalSeconds;

            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        /// <summary>The old frozen start of the clock (2026-05-23); only the initial stamina refresh time still uses it.</summary>
        public const long GameClockBase = 1779518860;

        private readonly NetworkStream _stream = client.GetStream();

        private ushort sendSequence = 0;
        private static readonly HashSet<MsgId> DeferredMsgIds =
        [
            MsgId.MsgCsSync,
            MsgId.MsgScSync,
            MsgId.MsgScRecordStatisticUpdate
        ];

        public string Id { get; } = client.Client.RemoteEndPoint!.ToString()!;

        /// <summary>The address the client connected to (<c>ipv4:port</c>), as the Darkov room tells the client where its room server is.</summary>
        public string LocalAddress
        {
            get
            {
                try
                {
                    if (client.Client.LocalEndPoint is not System.Net.IPEndPoint endpoint)
                        return "";
                    System.Net.IPAddress address = endpoint.Address.IsIPv4MappedToIPv6 ? endpoint.Address.MapToIPv4() : endpoint.Address;
                    if (System.Net.IPAddress.IsLoopback(address))
                    {
                        // behind a tunnel (frp on the Pixel) every client arrives on 127.0.0.1: announce the public address the gatelist uses,
                        // or the phone was told to open its chat node / Darkov room on its own 127.0.0.1 (R-90)
                        if (!System.Net.IPAddress.TryParse(Utils.StaticConfig.GameServerHost, out var publicAddress)
                            ? !Utils.StaticConfig.GameServerHost.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                            : !System.Net.IPAddress.IsLoopback(publicAddress) && !publicAddress.Equals(System.Net.IPAddress.Any))
                            return Utils.StaticConfig.GameServerAddress;
                        address = System.Net.IPAddress.Loopback;
                    }
                    return $"{address}:{endpoint.Port}";
                }
                catch (ObjectDisposedException)
                {
                    return "";
                }
            }
        }

        private int sentMessageCount;

        /// <summary>Raised when a client TCP connection closes (safe per-subscriber exception isolation).</summary>
        public static event Action<Connection>? Disconnected;

        /// <summary>Set by the dispatcher while a request is handled on this thread: may add messages to what is sent (the reward window).</summary>
        [ThreadStatic] public static Func<Connection, IMessage[], IMessage[]>? OutgoingFilter;

        /// <summary>Number of main messages written to this connection (lets the dispatcher detect handlers that stay silent).</summary>
        public int SentMessageCount => Volatile.Read(ref sentMessageCount);

        public void Run()
        {
            connectionManager.Add(this);
            logger.LogInformation("{Id} connected", Id);

            try
            {
                while (client.Connected)
                {
                    MainMessage? mainMessage = PacketFramer.Read(_stream);
                    if (mainMessage is null)
                    {
                        break;
                    }

                    PacketUtils.LogBasePackets(
                        "Received",
                        "Receiving",
                        mainMessage.Packets,
                        mainMessage.SequenceId,
                        mainMessage.Header.EncryptionByte,
                        mainMessage.ToRawMessageData(),
                        logger);

                    if (mainMessage.Packets.Count > 0
                        && (mainMessage.Packets.Count > 1
                            || !DeferredMsgIds.Contains(mainMessage.Packets[0].MsgId)))
                    {
                        sendSequence = mainMessage.SequenceId;
                    }

                    dispatcher.Dispatch(this, mainMessage);
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error handling TCP client");
            }
            finally
            {
                connectionManager.Remove(this);
                if (Disconnected is { } handlers)
                {
                    foreach (Action<Connection> handler in handlers.GetInvocationList().Cast<Action<Connection>>())
                    {
                        try { handler(this); }
                        catch (Exception ex) { logger.LogWarning(ex, "Disconnect hook failed for {Id}", Id); }
                    }
                }
                client.Close();
                logger.LogInformation("{Id} disconnected", Id);
            }
        }

        private readonly List<IMessage> kept = [];
        private DateTime keptUntil;
        private DateTime keptLast;

        /// <summary>
        /// Messages that the screen of the client may have missed while it was hidden (a plot plays in another scene and the map does not
        /// redraw from its data when it comes back): they are sent again after the next requests of the client, at most once per 1.5 s, until
        /// <paramref name="duration"/> passes. Used for the stage record updates of dialogue-only stages (A-64).
        /// </summary>
        public void KeepSending(IEnumerable<IMessage> messages, TimeSpan duration)
        {
            lock (kept)
            {
                if (DateTime.UtcNow > keptUntil)
                    kept.Clear();
                kept.AddRange(messages);
                if (kept.Count > 40)
                    kept.RemoveRange(0, kept.Count - 40);
                keptUntil = DateTime.UtcNow + duration;
                keptLast = DateTime.UtcNow;
            }
        }

        private readonly object writeLock = new();

        /// <summary>Sends the kept messages again when the window is open (called by the dispatcher after each request).</summary>
        public void SendKept()
        {
            IMessage[] again;
            lock (kept)
            {
                DateTime now = DateTime.UtcNow;
                if (kept.Count == 0 || now > keptUntil)
                {
                    kept.Clear();
                    return;
                }

                if (now - keptLast < TimeSpan.FromSeconds(1.5))
                    return;

                keptLast = now;
                again = kept.ToArray();
            }

            this.SendAutoEncrypted(again);
        }

        public void Send(params object[] messages)
        {
            IMessage[] imessages = new IMessage[messages.Length];
            for (int i = 0; i < messages.Length; i++)
            {
                if (messages[i] is not IMessage message)
                {
                    throw new ArgumentException(
                        $"Send argument at index {i} is not a protobuf IMessage (runtime type: {messages[i]?.GetType().FullName ?? "null"}).",
                        nameof(messages)
                    );
                }

                imessages[i] = message;
            }

            this.SendPacketList(sendSequence, 0, imessages);
        }

        public void Send<T>(params T[] messages) where T : IMessage
        {
            this.SendPacketList(sendSequence, 0, messages.Cast<IMessage>().ToArray());
        }

        public void Send<T>(byte encryptionByte, params T[] messages)
            where T : IMessage
        {
            this.SendPacketList(sendSequence, encryptionByte, messages.Cast<IMessage>().ToArray());
        }

        public void SendEncrypted(byte encryptionByte, params IMessage[] messages)
        {
            this.SendPacketList(sendSequence, encryptionByte, messages);
        }

        /// <summary>
        /// Sends with encryptionByte = bodyLength / 255 (XOR length masking when non-zero).
        /// </summary>
        public void SendAutoEncrypted<T>(params T[] messages) where T : IMessage
        {
            ArgumentNullException.ThrowIfNull(messages);

            IEnumerable<IMessage> outgoing = messages.Cast<IMessage>();
            if (OutgoingFilter is { } filter)
                outgoing = filter(this, outgoing.ToArray());
            BasePacket[] basePackets = BuildBasePackets(outgoing);
            if (basePackets.Length == 0)
            {
                return;
            }

            ushort bodyLength = checked((ushort)basePackets.Sum(
                packet => BasePacketHeader.HeaderLength + packet.Header.IMessageLength));
            byte encryptionByte = MainMessageHeader.ComputeEncryptionByte(bodyLength);

            ushort resolvedSequenceId = basePackets.Length == 1 && DeferredMsgIds.Contains(basePackets[0].MsgId)
                ? (ushort)0
                : sendSequence;

            Send(new MainMessage(resolvedSequenceId, encryptionByte, basePackets));
        }

        /// <summary>Sends a packet whose proto type is unknown to the server (raw id + raw payload).</summary>
        public void SendRawPacket(ushort rawMsgId, byte[] payload)
        {
            BasePacket packet = BasePacket.FromIMessageBytes(rawMsgId, payload);
            ushort bodyLength = checked((ushort)(BasePacketHeader.HeaderLength + packet.Header.IMessageLength));
            Send(new MainMessage(sendSequence, MainMessageHeader.ComputeEncryptionByte(bodyLength), packet));
        }

        /// <summary>
        /// One reply made of packets whose proto types are not usable by the server (raw id + raw payload, written by hand where the checked-in proto is stale)
        /// followed by ordinary messages, all in the same message of the stream like <see cref="SendAutoEncrypted{T}"/> does.
        /// </summary>
        public void SendRawPacketsWith(IReadOnlyList<(ushort MsgId, byte[] Payload)> raw, params IMessage[] messages)
        {
            var packets = new List<BasePacket>();
            foreach ((ushort msgId, byte[] payload) in raw)
                packets.Add(BasePacket.FromIMessageBytes(msgId, payload));
            packets.AddRange(BuildBasePackets(messages));
            if (packets.Count == 0)
                return;

            ushort bodyLength = checked((ushort)packets.Sum(packet => BasePacketHeader.HeaderLength + packet.Header.IMessageLength));
            Send(new MainMessage(sendSequence, MainMessageHeader.ComputeEncryptionByte(bodyLength), packets.ToArray()));
        }

        public void SendPacketList(ushort sequenceId, byte encryptionByte, params IMessage[] messages)
        {
            ArgumentNullException.ThrowIfNull(messages);

            //BasePacket[] basePackets = BuildBasePackets(messages);
            //if (basePackets.Length == 0)
            //{
            //    return;
            //}

            //ushort resolvedSequenceId = basePackets.Length == 1 && DeferredMsgIds.Contains(basePackets[0].MsgId)
            //    ? (ushort)0
            //    : sequenceId;

            //Send(new MainMessage(resolvedSequenceId, encryptionByte, basePackets));
            this.SendAutoEncrypted(messages);
        }

        /// <summary>
        /// Sends unsolicited background pushes (e.g. from <c>DeferredConditions</c>) with <c>sequenceId = 0</c>
        /// and without incrementing <see cref="SentMessageCount"/> so an in-flight main request is neither hijacked
        /// nor deprived of its fallback/error reply.
        /// </summary>
        public void SendBackgroundPush(params IMessage[] messages)
        {
            ArgumentNullException.ThrowIfNull(messages);
            BasePacket[] basePackets = BuildBasePackets(messages);
            if (basePackets.Length == 0)
                return;

            ushort bodyLength = checked((ushort)basePackets.Sum(
                packet => BasePacketHeader.HeaderLength + packet.Header.IMessageLength));
            byte encryptionByte = MainMessageHeader.ComputeEncryptionByte(bodyLength);
            var main = new MainMessage(0, encryptionByte, basePackets);
            byte[] raw = main.ToRawMessageData();
            PacketUtils.LogBasePackets("Sending", "Sending", main.Packets, main.SequenceId, main.Header.EncryptionByte, raw, logger);
            lock (writeLock)
                PacketFramer.WriteClientSizedChunks(_stream, raw);
        }

        private void Send(params MainMessage[] messages)
        {
            if (_stream is null)
            {
                throw new InvalidOperationException("Cannot send before the client loop starts.");
            }

            foreach (MainMessage message in messages)
            {
                Interlocked.Increment(ref sentMessageCount);
                byte[] raw = message.ToRawMessageData();
                PacketUtils.LogBasePackets("Sending", "Sending", message.Packets, message.SequenceId, message.Header.EncryptionByte, raw, logger);

                lock (writeLock)
                    PacketFramer.WriteClientSizedChunks(_stream, raw);
            }
        }

        public void SendUnsequenced<T>(params T[] messages)
            where T : IMessage
        {
            SendUnsequenced(messages.Cast<IMessage>().ToArray());
        }

        public void SendUnsequenced<T>(byte encryptionFlag, params T[] messages)
            where T : IMessage
        {
            SendUnsequenced(encryptionFlag, messages.Cast<IMessage>().ToArray());
        }

        public void SendUnsequenced(params IMessage[] messages)
        {
            SendWithSequence(0, 0, messages);
        }

        public void SendUnsequenced(byte encryptionFlag, params IMessage[] messages)
        {
            SendWithSequence(0, encryptionFlag, messages);
        }

        private void SendWithSequence(ushort sequenceId, byte encryptionByte, params IMessage[] messages)
        {
            ArgumentNullException.ThrowIfNull(messages);

            if (messages.Length == 0)
            {
                return;
            }

            this.SendPacketList(sequenceId, encryptionByte, messages);
        }

        public void SendRawMainMessageHexStream(string hexStream)
        {
            SendRawMainMessageHexStream(HexUtils.ParseHexStream(hexStream));
        }

        public void SendRawMainMessageHexStream(byte[] rawMainMessage)
        {
            SendRawMainMessageHexStream(rawMainMessage, logSummary: true);
        }

        public void SendRawMainMessageHexStream(byte[] rawMainMessage, bool logSummary)
        {
            if (_stream is null)
            {
                throw new InvalidOperationException("Cannot send before the client loop starts.");
            }

            if (rawMainMessage.Length < MainMessageHeader.HeaderLength)
            {
                throw new ArgumentException("Raw main message must include the 5-byte main message header.", nameof(rawMainMessage));
            }

            lock (writeLock)
                PacketFramer.WriteClientSizedChunks(_stream, rawMainMessage);
        }

        public void Close()
        {
            client.Close();
        }

        private BasePacket[] BuildBasePackets(IEnumerable<IMessage> messages)
        {
            return messages
                .Select((message, index) =>
                {
                    if (message is null)
                    {
                        throw new ArgumentException(
                            $"Cannot send null protobuf message at index {index}.",
                            nameof(messages)
                        );
                    }

                    if (!MsgIdResolver.TryGetRawMsgId(message, out ushort rawMsgId))
                    {
                        throw new InvalidOperationException(
                            $"Unable to resolve MsgId for protobuf type '{message.Descriptor.Name}' at index {index}."
                        );
                    }

                    return BasePacket.FromIMessageBytes(rawMsgId, ProtobufGameWireSerializer.ToByteArray(message), message);
                })
                .ToArray();
        }
    }
}
