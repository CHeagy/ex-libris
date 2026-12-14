using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using ExLibris.Core.Api;
using ExLibris.Core.Diagnostics;

namespace ExLibris.Core.Net;

/// <summary>What one Socket.IO packet from the server asks of the connection.</summary>
public abstract record LiveSignal;
/// <summary>Send this text back (a pong, or joining the namespace).</summary>
public sealed record LiveSend(string Text) : LiveSignal;
/// <summary>The connection opened; the server promises a ping at least this often.</summary>
public sealed record LivePingTimeout(TimeSpan Timeout) : LiveSignal;
/// <summary>The default namespace was joined: time to send the token.</summary>
public sealed record LiveJoined : LiveSignal;
/// <summary>The server closed the connection or refused it.</summary>
public sealed record LiveDropped : LiveSignal;
/// <summary>An event: <c>42["name", data]</c>.</summary>
public sealed record LiveEvent(string Name, JsonElement? Data) : LiveSignal;

/// <summary>
/// The little of Socket.IO 4 (over Engine.IO 4) the server's live events need. "0{…}" opens the
/// connection with its ping timing, "2" is the server's ping (answered "3"), "1" closes, "40" joins
/// the default namespace, "41"/"44" leave it or refuse, and events arrive as <c>42["name",data]</c>,
/// possibly with an acknowledgement number before the bracket.
/// </summary>
public static class SocketIo
{
    public static Uri SocketUrl(Uri server)
    {
        var builder = new UriBuilder(server)
        {
            Scheme = server.Scheme == Uri.UriSchemeHttp ? "ws" : "wss",
            Query = "EIO=4&transport=websocket",
            Fragment = "",
        };
        builder.Path = builder.Path.TrimEnd('/') + "/socket.io/";
        return builder.Uri;
    }

    public static string Emit(string name, object value) =>
        "42" + JsonSerializer.Serialize(new[] { name, value });

    public static IEnumerable<LiveSignal> Read(string packet)
    {
        if (packet.Length == 0) yield break;
        var body = packet.AsMemory(1);
        switch (packet[0])
        {
            case '0':
                var timeout = TimeSpan.FromSeconds(50);
                try
                {
                    using var open = JsonDocument.Parse(body);
                    var interval = open.RootElement.TryGetProperty("pingInterval", out var i) && i.TryGetDouble(out var iv) ? iv : 25000;
                    var wait = open.RootElement.TryGetProperty("pingTimeout", out var t) && t.TryGetDouble(out var tv) ? tv : 20000;
                    timeout = TimeSpan.FromMilliseconds(interval + wait) + TimeSpan.FromSeconds(5);
                }
                catch (JsonException) { }
                yield return new LivePingTimeout(timeout);
                yield return new LiveSend("40");
                break;
            case '1':
                yield return new LiveDropped();
                break;
            case '2':
                yield return new LiveSend("3");
                break;
            case '4':
                if (ReadSocketIo(packet[1..]) is { } signal) yield return signal;
                break;
        }
    }

    private static LiveSignal? ReadSocketIo(string body)
    {
        if (body.Length == 0) return null;
        switch (body[0])
        {
            case '0':
                return new LiveJoined();
            case '1' or '4':
                return new LiveDropped();
            case '2':
                var start = body.IndexOf('[');
                if (start < 0) return null;
                try
                {
                    using var doc = JsonDocument.Parse(body.AsMemory(start));
                    if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0
                        || doc.RootElement[0].GetString() is not { } name) return null;
                    JsonElement? data = doc.RootElement.GetArrayLength() > 1 ? doc.RootElement[1].Clone() : null;
                    return new LiveEvent(name, data);
                }
                catch (Exception e) when (e is JsonException or InvalidOperationException)
                {
                    return null;
                }
            default:
                return null;
        }
    }
}

/// <summary>
/// The server's live connection (the one the Audiobookshelf web app uses), so changes made on
/// other devices arrive as they happen. Signs in with the access token (refreshing it once if the
/// server turns it down), answers the server's pings, and treats a connection that has gone quiet
/// for longer than the server promised as dropped. Reconnects by itself after a pause that grows
/// to a minute, or at once after <see cref="ReconnectNow"/>. Events are raised on a background
/// thread. Mirrors ExLibris/App/LiveUpdates.swift.
/// </summary>
public sealed class LiveConnection(AbsClient api)
{
    private readonly SemaphoreSlim _wake = new(0);
    private CancellationTokenSource? _run;
    private bool _hadConnection;

    /// <summary>A server event: its name and data.</summary>
    public event Action<string, JsonElement?>? EventReceived;
    /// <summary>Signed in on the live connection; true when an earlier one dropped, so events may have been missed.</summary>
    public event Action<bool>? Connected;

    public bool IsRunning => _run is not null;

    /// <summary>Connects and stays connected until <see cref="Stop"/>. Safe to call often.</summary>
    public void Start()
    {
        if (_run is not null) return;
        _run = new CancellationTokenSource();
        var stop = _run.Token;
        _ = Task.Run(() => RunAsync(stop));
    }

    /// <summary>Disconnects and stays disconnected (on sign-out).</summary>
    public void Stop()
    {
        _run?.Cancel();
        _run = null;
        _hadConnection = false;
    }

    /// <summary>The network is back: try now rather than waiting out the pause.</summary>
    public void ReconnectNow()
    {
        if (_run is not null && _wake.CurrentCount == 0) _wake.Release();
    }

    private async Task RunAsync(CancellationToken stop)
    {
        var attempts = 0;
        while (!stop.IsCancellationRequested)
        {
            while (_wake.CurrentCount > 0) _wake.Wait(0);
            if (api.IsSignedIn && api.ServerUrl is { } server)
            {
                try
                {
                    if (await ConnectOnceAsync(server, stop)) attempts = 0;
                }
                catch (Exception e) when (e is OperationCanceledException && stop.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception e)
                {
                    if (e is not (WebSocketException or OperationCanceledException or HttpRequestException or IOException))
                        Log.Error("Live connection failed", e);
                }
            }
            if (stop.IsCancellationRequested) break;
            attempts++;
            var delay = TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, Math.Min(attempts, 6))));
            Log.Info($"Live updates: disconnected; trying again in {delay.TotalSeconds:0} s");
            try { await _wake.WaitAsync(delay, stop); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>One connection, until it drops. True if it got as far as signing in.</summary>
    private async Task<bool> ConnectOnceAsync(Uri server, CancellationToken stop)
    {
        using var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.Zero; // the server's pings keep it alive
        using (var connecting = CancellationTokenSource.CreateLinkedTokenSource(stop))
        {
            connecting.CancelAfter(TimeSpan.FromSeconds(20));
            await socket.ConnectAsync(SocketIo.SocketUrl(server), connecting.Token);
        }

        var signedIn = false;
        var authRetried = false;
        var quiet = TimeSpan.FromSeconds(50);
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                // Read one whole message, giving up if the server stays silent past its promise.
                message.SetLength(0);
                WebSocketReceiveResult result;
                using (var reading = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    reading.CancelAfter(quiet);
                    do
                    {
                        try { result = await socket.ReceiveAsync(buffer, reading.Token); }
                        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                        {
                            Log.Info("Live updates: no ping from the server");
                            return signedIn;
                        }
                        if (result.MessageType == WebSocketMessageType.Close) return signedIn;
                        message.Write(buffer, 0, result.Count);
                    } while (!result.EndOfMessage);
                }
                if (result.MessageType != WebSocketMessageType.Text) continue; // binary: not used by these events

                foreach (var signal in SocketIo.Read(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length)))
                {
                    switch (signal)
                    {
                        case LiveSend send:
                            await SendAsync(socket, send.Text, stop);
                            break;
                        case LivePingTimeout ping:
                            quiet = ping.Timeout;
                            break;
                        case LiveJoined:
                            if (api.CurrentAccessToken is not { } token) return signedIn;
                            await SendAsync(socket, SocketIo.Emit("auth", token), stop);
                            break;
                        case LiveDropped:
                            return signedIn;
                        case LiveEvent { Name: "init" }:
                            signedIn = true;
                            Log.Info("Live updates: connected");
                            Connected?.Invoke(_hadConnection);
                            _hadConnection = true;
                            break;
                        case LiveEvent { Name: "auth_failed" }:
                            // Usually the hour-long access token ran out: get a new one and try once more.
                            if (authRetried) return signedIn;
                            authRetried = true;
                            try { await api.RefreshAsync(); }
                            catch (Exception e) { Log.Info($"Live updates: couldn't refresh the token ({e.Message})"); return signedIn; }
                            if (api.CurrentAccessToken is not { } fresh) return signedIn;
                            await SendAsync(socket, SocketIo.Emit("auth", fresh), stop);
                            break;
                        case LiveEvent e:
                            try { EventReceived?.Invoke(e.Name, e.Data); }
                            catch (Exception ex) { Log.Error($"Live event {e.Name} failed", ex); }
                            break;
                    }
                }
            }
            return signedIn;
        }
        finally
        {
            // Say goodbye, or answer the server's goodbye.
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var closing = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try { await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, closing.Token); }
                catch (Exception) { /* closing anyway */ }
            }
        }
    }

    private static Task SendAsync(ClientWebSocket socket, string text, CancellationToken ct) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, endOfMessage: true, ct);
}
