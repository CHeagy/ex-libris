using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ExLibris.Core.Net;

public sealed class Connectivity
{
    private readonly object _lock = new();
    private CancellationTokenSource? _probe;

    public Func<Task<bool>>? Ping { get; set; }

    public static bool SimulateOffline { get; } = Environment.GetEnvironmentVariable("EXLIBRIS_SIMULATE_OFFLINE") == "1";

    public bool HasNetwork { get; private set; } = !SimulateOffline && NetworkInterface.GetIsNetworkAvailable();
    public bool ServerReachable { get; private set; } = true;
    public bool IsOnline => HasNetwork && ServerReachable;

    public event Action? Changed;
    public event Action? Restored;

    public Connectivity()
    {
        NetworkChange.NetworkAvailabilityChanged += (_, e) =>
        {
            var wasOnline = IsOnline;
            HasNetwork = e.IsAvailable && !SimulateOffline;
            if (HasNetwork && !ServerReachable) StartProbing();
            Announce(wasOnline);
        };
    }

    public void NoteServerAnswered()
    {
        if (ServerReachable) return;
        var wasOnline = IsOnline;
        ServerReachable = true;
        lock (_lock) { _probe?.Cancel(); _probe = null; }
        Announce(wasOnline);
    }

    public void NoteServerUnreachable()
    {
        if (!ServerReachable) return;
        var wasOnline = IsOnline;
        ServerReachable = false;
        StartProbing();
        Announce(wasOnline);
    }

    private void Announce(bool wasOnline)
    {
        Changed?.Invoke();
        if (!wasOnline && IsOnline) Restored?.Invoke();
    }

    private void StartProbing()
    {
        CancellationTokenSource cts;
        lock (_lock)
        {
            if (_probe is not null || !HasNetwork) return;
            cts = _probe = new CancellationTokenSource();
        }
        _ = Task.Run(async () =>
        {
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), cts.Token);
                    if (!HasNetwork || ServerReachable) break;
                    if (Ping is { } ping && await ping()) { NoteServerAnswered(); break; }
                }
            }
            catch (OperationCanceledException) { }
            lock (_lock) { if (_probe == cts) _probe = null; }
        });
    }

    public static bool IsConnectivityError(Exception error) => error switch
    {
        TimeoutException => true,
        HttpRequestException h => h.HttpRequestError is HttpRequestError.ConnectionError
            or HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError
            or HttpRequestError.ProxyTunnelError or HttpRequestError.ResponseEnded
            or HttpRequestError.InvalidResponse
            || h.InnerException is SocketException or IOException,
        SocketException or IOException => true,
        _ => false,
    };
}
