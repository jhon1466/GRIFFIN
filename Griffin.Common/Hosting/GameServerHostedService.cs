using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Griffin.Common.Networking;
using Griffin.Common.Packets;
using Griffin.Common.Protocol;

namespace Griffin.Common.Hosting
{
    public sealed class GameServerHostedService(
           PacketDispatcher dispatcher,
           ConnectionManager connections,
           IConfiguration config,
           ILoggerFactory loggerFactory) : IHostedService
    {
        private readonly ILogger<GameServerHostedService> _logger = loggerFactory.CreateLogger<GameServerHostedService>();
        private readonly IPAddress _address = IPAddress.Parse(
            ReadEnvironmentOverride("GRIFFIN_BIND_HOST") ?? config.GetValue("GameServer:BindHost", "0.0.0.0") ?? "0.0.0.0");
        private readonly int _port = int.TryParse(ReadEnvironmentOverride("GRIFFIN_GAME_SERVER_PORT"), out int envPort)
            ? envPort
            : config.GetValue("GameServer:Port", 7001);

        private TcpListener? _listener;
        private Thread? _acceptThread;
        private volatile bool _stopping;

        private static string? ReadEnvironmentOverride(string name)
        {
            string? value = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _listener = new TcpListener(_address, _port);
            try
            {
                _listener.Start();
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressNotAvailable)
            {
                // The configured host is not on this PC right now (e.g. the Windows hotspot address
                // 192.168.137.1 while the hotspot is off). Listen on every interface instead of dying.
                _logger.LogWarning("GameServer host {Address} is not available on this PC; listening on all interfaces instead.", _address);
                _listener = new TcpListener(IPAddress.Any, _port);
                _listener.Start();
            }
            _logger.LogInformation("GameServer listening on {Address}:{Port}", _address, _port);

            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "GameServer-Accept" };
            _acceptThread.Start();
            return Task.CompletedTask;
        }

        private void AcceptLoop()
        {
            var connectionLogger = loggerFactory.CreateLogger<Connection>();

            while (!_stopping)
            {
                TcpClient? client = null;
                try
                {
                    client = _listener!.AcceptTcpClient();
                    try
                    {
                        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
                        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
                        client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "Could not configure TCP KeepAlive options on accepted client");
                    }

                    var connection = new Connection(
                        client, dispatcher, connections, connectionLogger);

                    var thread = new Thread(connection.Run) { IsBackground = true };
                    thread.Start();
                }
                catch (SocketException) when (_stopping)
                {
                    break;
                }
                catch (ObjectDisposedException) when (_stopping)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Transient error accepting TCP client; continuing accept loop");
                    try { client?.Close(); } catch { }
                }
            }
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            _stopping = true;

            _logger.LogInformation("GameServer stopping; closing {Count} connection(s)", connections.Count);
            foreach (var connection in connections.Connections)
                connection.Close();

            _listener?.Stop();
            return Task.CompletedTask;
        }
    }
}
