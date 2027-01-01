using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using Griffin.Common.Networking;
using Griffin.Common.Proto;
using Griffin.Common.Protocol;
using Griffin.Common.Table;
using Griffin.Common.Utils;
using Griffin.Database.Entities;
using Griffin.GameServer.Handlers;
using Griffin.GameServer.Services.Darkov;
using Griffin.SDKServer.Controllers;
using Griffin.SDKServer.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
}

// Run in a separate process so the host and port are set before StaticConfig is read.
Environment.SetEnvironmentVariable("GRIFFIN_GAME_SERVER_HOST", "127.0.0.1");
Environment.SetEnvironmentVariable("GRIFFIN_GAME_SERVER_PORT", "7001");
const string pathVariable = "GRIFFIN_PLAYER_ADDRESS_FILE";
const string lan = "192.168.23.4", vpn = "100.96.3.4";
var state = Path.GetTempFileName();
try
{
    Environment.SetEnvironmentVariable(pathVariable, state);
    File.WriteAllText(state, """{"publicHost":"127.0.0.1"}""");
    Gate(lan, lan);
    Gate(vpn, vpn);
    Gate("127.0.0.1", "127.0.0.1");
    Gate("::ffff:" + lan, lan);
    Gate("100.63.255.255", "127.0.0.1");
    Gate("100.128.0.1", "127.0.0.1");

    // Change both settings without restarting. A swapped pair must be ignored.
    File.WriteAllText(state, JsonSerializer.Serialize(new { lanHost = vpn, tailscaleHost = lan }));
    Gate(lan, lan);
    Gate(vpn, vpn);
    File.WriteAllText(state, JsonSerializer.Serialize(new { lanHost = lan, tailscaleHost = vpn }));
    Gate(lan, lan);
    Gate(vpn, vpn);
    File.WriteAllText(state, """{"lanHost":null,"tailscaleHost":null}""");
    Gate("10.23.4.5", "10.23.4.5");
    Gate("100.64.1.1", "100.64.1.1");
    File.WriteAllText(state, "{");
    Gate(lan, "127.0.0.1");
    Environment.SetEnvironmentVariable(pathVariable, null);
    Gate(vpn, "127.0.0.1");
}
finally
{
    File.Delete(state);
}

Login(platform: 1, reconnect: false, expected: 10002);
Login(platform: 1, reconnect: true, expected: 10100);
Login(platform: 2, reconnect: true, expected: 10002);
if (args.Length > 0)
{
    TableService.ResourceDir = Path.GetFullPath(args[0]);
    var room = new DarkovRoom(42, 1001, DarkovProfiles.Starter(), 0, new Random(42));
    Login(platform: 1, reconnect: true, expected: 10100, room: room);
}
Console.WriteLine("Player connection checks passed" + (args.Length > 0 ? " (including room resume)." : "."));

static void Gate(string local, string expected)
{
    var http = new DefaultHttpContext();
    http.Request.Host = new HostString("ignored.invalid");
    http.Connection.LocalIpAddress = IPAddress.Parse(local);
    var controller = new ZoneController { ControllerContext = new ControllerContext { HttpContext = http } };
    var result = (IValueHttpResult)controller.GetGatelist();
    var list = (GatelistDto)result.Value!;
    Check(list.Data.Single() == expected + ":7001", "Unexpected gate on " + local);
}

static void Login(uint platform, bool reconnect, int expected, DarkovRoom? room = null)
{
    const ushort sequence = 325;
    const uint uid = 42;
    const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static;
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    using var client = new TcpClient { ReceiveTimeout = 3000 };
    client.Connect((IPEndPoint)listener.LocalEndpoint);
    using var peer = listener.AcceptTcpClient();
    var c = new Connection(peer, null!, new ConnectionManager(), NullLogger.Instance)
    {
        Account = new AccountEntity { Uid = uid }
    };
    typeof(Connection).GetField("sendSequence", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(c, sequence);
    var request = new CS_Login { Platform = platform, Reconnect = reconnect };
    var login = new SC_Login { User = new User { Uid = uid, Level = 21 }, NormalGacha = 4, SimCombat = { 1, 2 } };
    if (room != null) DarkovRooms.Active[uid] = room;
    typeof(LoginHandler).GetMethod("SendLoginResponses", hidden)!.Invoke(null,
        [c, request, login, new SC_Resource(), new SC_Sync { Timestamp = 100 }, new SC_Record(),
         new SC_DarkZoneStep1RoomBasicInfo(), new SC_HotfixNoticeSync(), null]);
    peer.Client.Shutdown(SocketShutdown.Send);
    var replies = new List<MainMessage>();
    while (PacketFramer.Read(client.GetStream()) is { } message) replies.Add(message);

    var bundle = replies.Single(m => m.Packets.Any(p => p.RawMsgId is 10002 or 10100));
    Check(bundle.SequenceId == sequence, "Lost login sequence");
    var packet = bundle.Packets.Single(p => p.RawMsgId is 10002 or 10100);
    Check(packet.RawMsgId == expected, "Wrong login type");
    Check((bool)typeof(PacketUtils).GetMethod("IsAuthenticationPacket", hidden)!.Invoke(null, [packet])!,
        "Login response could be logged");
    var ids = bundle.Packets.Select(p => (int)p.RawMsgId).ToArray();
    if (expected == 10100)
    {
        var resume = SC_ReLogin.Parser.ParseFrom(packet.RawIMessageData);
        Check(resume.User.Equals(login.User) && resume.SimCombat.SequenceEqual(login.SimCombat)
            && resume.NormalGacha == login.NormalGacha, "Lost account fields");
        Check(ids.Contains(20029) == (room == null), "Unexpected room announcement");
        Check(ids.TakeWhile(id => id != 10100).Contains(20071) && !ids.Contains(20063), "Reconnect pushes");
        Check(replies.Last().SequenceId == 0 && replies.Last().Packets.Single().RawMsgId == 11728, "Social push");
    }
    else
    {
        Check(SC_Login.Parser.ParseFrom(packet.RawIMessageData).Equals(login), "Incomplete cold login");
        Check(ids.SequenceEqual(new[] { 10002, 11201, 10106, 20063, 20063, 10102, 20029, 23017 }), "Login order");
    }
}
