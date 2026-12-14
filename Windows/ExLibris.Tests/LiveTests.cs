using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using ExLibris.Core.Net;

namespace ExLibris.Tests;

public class SocketIoTests
{
    [Fact]
    public void The_socket_address_keeps_the_servers_path_and_scheme()
    {
        Assert.Equal("wss://abs.example.com/socket.io/?EIO=4&transport=websocket",
            SocketIo.SocketUrl(new Uri("https://abs.example.com/")).ToString());
        Assert.Equal("ws://192.168.1.5:13378/abs/socket.io/?EIO=4&transport=websocket",
            SocketIo.SocketUrl(new Uri("http://192.168.1.5:13378/abs")).ToString());
    }

    [Fact]
    public void Opening_learns_the_ping_timing_and_joins()
    {
        var signals = SocketIo.Read("""0{"sid":"x","upgrades":[],"pingInterval":25000,"pingTimeout":20000,"maxPayload":1000000}""").ToList();
        Assert.Equal(new LiveSignal[] { new LivePingTimeout(TimeSpan.FromSeconds(50)), new LiveSend("40") }, signals);
    }

    [Fact]
    public void Pings_are_answered_and_closes_drop()
    {
        Assert.Equal([new LiveSend("3")], SocketIo.Read("2"));
        Assert.IsType<LiveDropped>(Assert.Single(SocketIo.Read("1")));
        Assert.IsType<LiveDropped>(Assert.Single(SocketIo.Read("41")));
        Assert.IsType<LiveDropped>(Assert.Single(SocketIo.Read("""44{"message":"nope"}""")));
        Assert.IsType<LiveJoined>(Assert.Single(SocketIo.Read("""40{"sid":"y"}""")));
    }

    [Fact]
    public void Events_are_read_with_their_data_and_an_acknowledgement_number_is_skipped()
    {
        var e = Assert.IsType<LiveEvent>(Assert.Single(SocketIo.Read("""42["item_updated",{"id":"b1","media":{}}]""")));
        Assert.Equal("item_updated", e.Name);
        Assert.Equal("b1", e.Data!.Value.GetProperty("id").GetString());

        var acked = Assert.IsType<LiveEvent>(Assert.Single(SocketIo.Read("""4212["auth_failed"]""")));
        Assert.Equal("auth_failed", acked.Name);
        Assert.Null(acked.Data);
    }

    [Fact]
    public void Nonsense_is_ignored()
    {
        Assert.Empty(SocketIo.Read(""));
        Assert.Empty(SocketIo.Read("42not json"));
        Assert.Empty(SocketIo.Read("""42[]"""));
        Assert.Empty(SocketIo.Read("6"));
    }

    [Fact]
    public void Emitting_writes_an_event_packet()
    {
        var packet = SocketIo.Emit("auth", "tok\"en");
        Assert.StartsWith("42[", packet);
        Assert.Equal(["auth", "tok\"en"], JsonSerializer.Deserialize<string[]>(packet[2..]));
    }
}

/// <summary>The live connection against a stand-in server on this PC.</summary>
public sealed class LiveConnectionTests : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly BlockingCollection<WebSocket> _sockets = new();
    private readonly int _port;

    public LiveConnectionTests()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        _port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _listener.Prefixes.Add($"http://localhost:{_port}/");
        _listener.Start();
        _ = AcceptAsync();
    }

    public void Dispose()
    {
        _listener.Close();
    }

    private async Task AcceptAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync(); }
            catch (Exception) { return; }
            if (context.Request.Url?.AbsolutePath != "/socket.io/" || context.Request.QueryString["EIO"] != "4" || !context.Request.IsWebSocketRequest)
            {
                context.Response.StatusCode = 400;
                context.Response.Close();
                continue;
            }
            var ws = await context.AcceptWebSocketAsync(null);
            _sockets.Add(ws.WebSocket);
        }
    }

    private WebSocket NextSocket() =>
        _sockets.TryTake(out var socket, TimeSpan.FromSeconds(10)) ? socket : throw new TimeoutException("The app never connected");

    private static Task Send(WebSocket socket, string text) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<string> Receive(WebSocket socket)
    {
        var buffer = new byte[8192];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var result = await socket.ReceiveAsync(buffer, cts.Token);
        return Encoding.UTF8.GetString(buffer, 0, result.Count);
    }

    private async Task<(LiveConnection Live, FakeServer Http)> SignedIn(Func<FakeServer.Seen, HttpResponseMessage>? answer = null)
    {
        var http = new FakeServer(s => s.Url.AbsolutePath == "/login"
            ? FakeServer.Json(FakeServer.LoginJson())
            : answer?.Invoke(s) ?? FakeServer.Status(HttpStatusCode.NotFound));
        var t = new TestClient(http);
        await t.Client.LoginAsync($"http://localhost:{_port}", "claire", "pw");
        return (new LiveConnection(t.Client), http);
    }

    private static async Task Handshake(WebSocket socket, string expectedToken)
    {
        await Send(socket, """0{"sid":"a","upgrades":[],"pingInterval":25000,"pingTimeout":20000}""");
        Assert.Equal("40", await Receive(socket));
        await Send(socket, """40{"sid":"b"}""");
        Assert.Equal($"""42["auth","{expectedToken}"]""", await Receive(socket));
    }

    [Fact]
    public async Task Joins_signs_in_answers_pings_passes_events_on_and_reconnects_after_a_drop()
    {
        var (live, _) = await SignedIn();
        var events = new BlockingCollection<(string Name, string? Json)>();
        var connected = new BlockingCollection<bool>();
        live.EventReceived += (name, data) => events.Add((name, data?.GetRawText()));
        live.Connected += gap => connected.Add(gap);
        live.Start();
        try
        {
            var socket = NextSocket();
            await Handshake(socket, "access-1");
            await Send(socket, """42["init",{"userId":"u1","username":"claire"}]""");
            Assert.True(connected.TryTake(out var firstGap, TimeSpan.FromSeconds(10)));
            Assert.False(firstGap);

            await Send(socket, "2");
            Assert.Equal("3", await Receive(socket));

            await Send(socket, """42["user_item_progress_updated",{"id":"p1","sessionId":"s9","data":{"libraryItemId":"b1","progress":0.25}}]""");
            Assert.True(events.TryTake(out var e, TimeSpan.FromSeconds(10)));
            Assert.Equal("user_item_progress_updated", e.Name);
            Assert.Contains("\"sessionId\":\"s9\"", e.Json);

            // The server goes away; the app comes back (at once, as the network returning would ask)
            // and says it may have missed something.
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            await Task.Delay(300);
            live.ReconnectNow();
            var again = NextSocket();
            await Handshake(again, "access-1");
            await Send(again, """42["init",{"userId":"u1"}]""");
            Assert.True(connected.TryTake(out var secondGap, TimeSpan.FromSeconds(10)));
            Assert.True(secondGap);
        }
        finally
        {
            live.Stop();
        }
    }

    [Fact]
    public async Task A_refused_token_is_refreshed_and_sent_once_more()
    {
        var (live, http) = await SignedIn(s => s.Url.AbsolutePath == "/auth/refresh"
            ? FakeServer.Json(FakeServer.LoginJson("access-2", "refresh-2"))
            : null!);
        live.Start();
        try
        {
            var socket = NextSocket();
            await Handshake(socket, "access-1");
            await Send(socket, """42["auth_failed"]""");
            Assert.Equal("""42["auth","access-2"]""", await Receive(socket));
            Assert.Contains(http.Requests, r => r.Url.AbsolutePath == "/auth/refresh");
        }
        finally
        {
            live.Stop();
        }
    }
}
