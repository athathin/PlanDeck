using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using PlanDeck.Services;

namespace PlanDeck.Phone;

/// <summary>
/// The small server PlanDeck's phone app talks to (like PlanDeck's): TLS only (PlanDeck's own pinned certificate), home-network
/// addresses only, and everything except /api/info and /api/pair only for paired phones.
///
///   GET  /api/info                            → { app, api, pc, version, port, fingerprint }
///   POST /api/pair  { device, secret | code } → { token, pc }   (only while "Pair a phone" is open)
///   GET  /api/plan[?wait=&lt;revision&gt;]        → <see cref="Snapshot.PlanView"/> (with wait: answers when it changes, or after 25 s)
///   POST /api/changes { ops: [...] }          → the plan after them (<see cref="Snapshot.Apply"/>)
///   POST /api/unpair
/// UDP: "PlanDeck-Discover-1" on the same port is answered with the /api/info JSON.
/// </summary>
internal sealed class Server : IDisposable
{
    private const int MaxConnections = 48;
    private static readonly TimeSpan LongPoll = TimeSpan.FromSeconds(25);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static Server? _running;
    private readonly TcpListener _listener;
    private readonly UdpClient? _discovery;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _slots = new(MaxConnections);

    // long polls wait for the next change of anything the phone shows
    private static TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Starts the server (once); a taken port is logged and the phone app just can't connect.</summary>
    public static void Start()
    {
        if (_running is not null) return;
        try
        {
            _running = new Server();
            Services.Plan.Touched += WakeWaiters;
        }
        catch (Exception e) { Log.Write(e, "Phone server"); }
    }

    public static void Stop()
    {
        _running?.Dispose();
        _running = null;
    }

    public static bool Running => _running is not null;

    /// <summary>Answers the waiting long polls (something changed, or a phone was removed).</summary>
    public static void WakeWaiters() => Interlocked.Exchange(ref _changed, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();

    private Server()
    {
        _listener = new TcpListener(IPAddress.IPv6Any, Protocol.Port);
        _listener.Server.DualMode = true;
        _listener.Start();   // throws when the port is taken
        try { _discovery = new UdpClient(new IPEndPoint(IPAddress.Any, Protocol.Port)); }
        catch (SocketException) { _discovery = null; }   // the QR code still gives the address
        _ = AcceptLoopAsync();
        if (_discovery is not null) _ = DiscoveryLoopAsync(_discovery);
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _listener.Stop(); } catch { }
        _discovery?.Dispose();
    }

    /// <summary>This PC's IPv4 addresses on the home network, the network with a router first.</summary>
    public static List<string> HomeAddresses()
    {
        var found = new List<(string Address, bool HasGateway)>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var props = nic.GetIPProperties();
                var hasGateway = props.GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any) && g.Address.AddressFamily == AddressFamily.InterNetwork);
                foreach (var address in props.UnicastAddresses.Select(u => u.Address))
                {
                    if (address.AddressFamily != AddressFamily.InterNetwork || !Protocol.IsHomeNetwork(address)) continue;
                    if (address.GetAddressBytes() is [169, 254, ..]) continue;
                    found.Add((address.ToString(), hasGateway));
                }
            }
        }
        catch (NetworkInformationException) { }
        return [.. found.OrderByDescending(f => f.HasGateway).Select(f => f.Address).Distinct()];
    }

    // ---------- connections ----------

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception) when (_stop.IsCancellationRequested) { return; }
            catch (SocketException) { continue; }
            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            if (client.Client.RemoteEndPoint is not IPEndPoint remote || !Protocol.IsHomeNetwork(remote.Address)) return;
            if (!await _slots.WaitAsync(0)) return;
            SslStream? tls = null;
            try
            {
                client.NoDelay = true;
                Request? request;
                using (var reading = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                {
                    reading.CancelAfter(TimeSpan.FromSeconds(10));
                    var first = new byte[1];
                    if (await client.Client.ReceiveAsync(first, SocketFlags.Peek, reading.Token) == 0) return;
                    if (first[0] != 0x16)
                    {
                        await WriteAsync(client.GetStream(), Error(400, "PlanDeck only talks to its phone app (encrypted connection)."), reading.Token);
                        await HangUpAsync(client, client.GetStream());
                        return;
                    }
                    tls = new SslStream(client.GetStream(), leaveInnerStreamOpen: true);
                    await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificate = Certificate.Get(),
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        ClientCertificateRequired = false
                    }, reading.Token);
                    request = await Protocol.ReadRequestAsync(tls, reading.Token);
                }
                if (request is null) return;

                Response response;
                try { response = await HandleAsync(request); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.Write(ex, $"Phone {request.Method} {request.Path}");
                    response = Error(500, "Something went wrong on the PC.");
                }

                using var writing = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                writing.CancelAfter(TimeSpan.FromSeconds(30));
                await WriteAsync(tls, response, writing.Token);
                await tls.ShutdownAsync();
                await HangUpAsync(client, tls);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException or AuthenticationException)
            {
                // the phone went away, or its handshake failed
            }
            finally
            {
                tls?.Dispose();
                _slots.Release();
            }
        }
    }

    /// <summary>Says "that's all" and lets the phone hang up first, so it never loses the end of the answer.</summary>
    private async Task HangUpAsync(TcpClient client, Stream stream)
    {
        client.Client.Shutdown(SocketShutdown.Send);
        using var closing = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        closing.CancelAfter(TimeSpan.FromSeconds(3));
        var drain = new byte[512];
        while (await stream.ReadAsync(drain, closing.Token) > 0) { }
    }

    private sealed record Response(int Status, byte[] Body);

    private static async Task WriteAsync(Stream stream, Response response, CancellationToken cancel)
    {
        var head = $"HTTP/1.1 {response.Status} {Reason(response.Status)}\r\nContent-Type: application/json; charset=utf-8\r\n" +
                   $"Content-Length: {response.Body.Length}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancel);
        await stream.WriteAsync(response.Body, cancel);
        await stream.FlushAsync(cancel);
    }

    private static string Reason(int status) => status switch
    {
        200 => "OK", 400 => "Bad Request", 401 => "Unauthorized", 404 => "Not Found", 409 => "Conflict", _ => "Internal Server Error"
    };

    private static Response Ok(object value) => new(200, JsonSerializer.SerializeToUtf8Bytes(value, value.GetType(), Snapshot.Json));
    private static Response Error(int status, string message) => new(status, JsonSerializer.SerializeToUtf8Bytes(new { error = message }, Json));

    // ---------- what each address does ----------

    private async Task<Response> HandleAsync(Request request)
    {
        if (!Protocol.IsAcceptableHost(request.Headers.GetValueOrDefault("host"))) return Error(400, "Use this PC's address.");
        var path = request.Path.TrimEnd('/');
        var method = request.Method;

        switch (method, path)
        {
            case ("GET", "/api/info"): return Ok(Info());
            case ("POST", "/api/pair"): return Pair(request);
        }

        var phone = Phones.Find(Protocol.BearerToken(request.Headers));
        if (phone is null) return Error(401, "This phone isn't paired with PlanDeck on this PC.");

        switch (method, path)
        {
            case ("GET", "/api/plan"):
                var plan = await PlanAsync(request.Query.GetValueOrDefault("wait"));
                return Phones.Find(Protocol.BearerToken(request.Headers)) is null ? Error(401, "This phone isn't paired with PlanDeck on this PC.") : Ok(plan);
            case ("POST", "/api/changes"):
                if (Body<Snapshot.Changes>(request) is not { Ops: { } ops }) return Error(400, "Nothing to change.");
                // the plan is changed on the window's thread, like every change made on the PC
                var answer = Ui(() =>
                {
                    Services.Plan.Change(d => Snapshot.Apply(d, ops));
                    return Snapshot.Build(Services.Plan.Data, Environment.MachineName);
                });
                return Ok(answer);
            case ("POST", "/api/unpair"):
                Phones.Remove(phone.Id);
                return Ok(new { ok = true });
        }
        return Error(404, "Not found.");
    }

    /// <summary>Runs on the window's thread (the plan and the pages live there).</summary>
    private static T Ui<T>(Func<T> work) => System.Windows.Application.Current.Dispatcher.Invoke(work);

    private static T? Body<T>(Request request) where T : class
    {
        try { return request.Body.Length == 0 ? null : JsonSerializer.Deserialize<T>(request.Body, Snapshot.Json); }
        catch (JsonException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    private static object Info() => new
    {
        app = "PlanDeck",
        api = 1,
        pc = Environment.MachineName,
        version = typeof(Server).Assembly.GetName().Version?.ToString(3),
        port = Protocol.Port,
        fingerprint = Fingerprint()
    };

    private static string? Fingerprint()
    {
        try { return Certificate.Fingerprint(); }
        catch { return null; }
    }

    private sealed record PairBody(string? Device, string? Secret, string? Code);

    private static Response Pair(Request request)
    {
        if (Body<PairBody>(request) is not { } body) return Error(400, "Send the phone's name and the code.");
        var (token, error) = Pairing.TryPair(body.Device, body.Secret, body.Code);
        return token is null ? Error(401, error ?? "Pairing failed.") : Ok(new { token, pc = Environment.MachineName });
    }

    private async Task<Snapshot.PlanView> PlanAsync(string? wait)
    {
        var changed = Volatile.Read(ref _changed).Task;   // (taken before looking: a change in between still wakes this)
        var now = Now();
        if (wait is null || wait != now.Revision) return now;
        var until = DateTime.UtcNow + LongPoll;
        while (DateTime.UtcNow < until)
        {
            var left = until - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) break;
            await Task.WhenAny(changed, Task.Delay(left, _stop.Token));
            _stop.Token.ThrowIfCancellationRequested();
            changed = Volatile.Read(ref _changed).Task;
            now = Now();
            if (now.Revision != wait) return now;
        }
        return now;
    }

    private static Snapshot.PlanView Now() => Ui(() => Snapshot.Build(Services.Plan.Data, Environment.MachineName));

    // ---------- "where is PlanDeck?" ----------

    private async Task DiscoveryLoopAsync(UdpClient udp)
    {
        var answer = JsonSerializer.SerializeToUtf8Bytes(Info(), Json);
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var received = await udp.ReceiveAsync(_stop.Token);
                if (!Protocol.IsHomeNetwork(received.RemoteEndPoint.Address)) continue;
                if (Encoding.ASCII.GetString(received.Buffer) != Protocol.DiscoverMessage) continue;
                await udp.SendAsync(answer, received.RemoteEndPoint, _stop.Token);
            }
            catch (Exception) when (_stop.IsCancellationRequested) { return; }
            catch (SocketException) { }
        }
    }
}
