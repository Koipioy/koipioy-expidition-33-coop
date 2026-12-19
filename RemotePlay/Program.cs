using System.Net;
using System.Net.WebSockets;
using System.Reflection;
using System.Text.Json;
using RemotePlay;

if (args.Contains("--help"))
{
    Console.WriteLine("""
        RemotePlay [--public-url https://guests.example.org] [--https-ip 192.168.1.5] [--port 3333] [--simulate]
        The host page stays on loopback. Use --public-url with an HTTPS reverse proxy
        or add --https-ip and configure a trusted Kestrel certificate for direct access.
        Use --simulate for testing without Windows or a ViGEmBus driver.
        """);
    return 0;
}

var simulate = args.Contains("--simulate");
if (!simulate && !OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("Playing requires a Windows host. Use --simulate to test without devices.");
    return 1;
}
var builder = WebApplication.CreateBuilder(args.Where(arg => arg != "--simulate").ToArray());
builder.Logging.SetMinimumLevel(LogLevel.Warning);
var config = builder.Configuration;
var port = config.GetValue("port", 3333);
if (port is < 1 or > 65535)
    throw new ArgumentOutOfRangeException(nameof(port));
var local = $"http://127.0.0.1:{port}";
var origin = config["public-url"]?.TrimEnd('/') ?? local;
if (origin != local && (!Uri.TryCreate(origin, UriKind.Absolute, out var url)
    || url.Scheme != "https" || url.GetLeftPart(UriPartial.Authority) != origin || url.UserInfo != ""))
    throw new ArgumentException("--public-url must be an HTTPS origin without a path.");

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxConcurrentConnections = 64;
    options.Limits.MaxConcurrentUpgradedConnections = 16;
    options.Listen(IPAddress.Loopback, port);
    if (config["https-ip"] is { } ip)
    {
        if (origin == local)
            throw new ArgumentException("Also specify --public-url for the HTTPS listener.");
        options.Listen(IPAddress.Parse(ip), new Uri(origin).Port, listener => listener.UseHttps());
    }
});

var ice = JsonSerializer.Deserialize<JsonElement>(config["COOP_ICE_SERVERS"] ?? "[]");
if (ice.ValueKind != JsonValueKind.Array)
    throw new ArgumentException("COOP_ICE_SERVERS must be a JSON array.");

IControllers devices;
try
{
    devices = simulate ? new SimulatedControllers() : new WindowsControllers();
}
catch (Exception error)
{
    Console.Error.WriteLine($"Cannot attach controllers. Check ViGEmBus and XInput slots 2 and 3. {error.GetBaseException().Message}");
    return 1;
}
using var controllers = devices;
var key = Seat.NewKey();
Seat[] seats = [new(2, key, origin, ice, controllers.Submit), new(3, key, origin, ice, controllers.Submit)];

await using var app = builder.Build();
app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(10),
    KeepAliveTimeout = TimeSpan.FromSeconds(10)
});

foreach (var (name, type) in new[] {
    ("index.html", "text/html"), ("style.css", "text/css"), ("play.js", "text/javascript"), ("pad.js", "text/javascript")
})
{
    using var file = Assembly.GetExecutingAssembly().GetManifestResourceStream($"RemotePlay.Web.{name}")!;
    using var memory = new MemoryStream();
    file.CopyTo(memory);
    var bytes = memory.ToArray();
    app.MapGet(name == "index.html" ? "/" : "/" + name, (HttpResponse response) =>
    {
        response.Headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; connect-src 'self' ws://127.0.0.1:" + port +
            " wss:; frame-ancestors 'none'; base-uri 'none'; object-src 'none'";
        response.Headers["Referrer-Policy"] = "no-referrer";
        return Results.Bytes(bytes, type + "; charset=utf-8");
    });
}

app.Map("/seat/{player:int}", async (HttpContext context, int player) =>
{
    var requestOrigin = context.Request.Headers.Origin.ToString();
    bool isLocal = requestOrigin == local && context.Connection.LocalPort == port
        && context.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);
    if (!context.WebSockets.IsWebSocketRequest || player is not (2 or 3)
        || (!isLocal && requestOrigin != origin))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, app.Lifetime.ApplicationStopping);
    try
    {
        await seats[player - 2].Serve(socket, isLocal, lifetime.Token);
    }
    catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException or InvalidDataException)
    {
        socket.Abort();
    }
});

await app.StartAsync();
Console.WriteLine(simulate ? "Simulation only. No virtual controllers." : "XInput players 2 and 3 ready.");
Console.WriteLine($"Private host link (do not share): {local}/#host.{key}");
if (origin == local)
    Console.WriteLine("Loopback only. See README for HTTPS guest access.");
Console.WriteLine("Press Ctrl+C to stop.");

using var watchdog = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
try
{
    while (await watchdog.WaitForNextTickAsync(app.Lifetime.ApplicationStopping))
        foreach (var seat in seats)
            seat.ReleaseStale(Environment.TickCount64);
}
catch (OperationCanceledException) when (app.Lifetime.ApplicationStopping.IsCancellationRequested) { }
await app.StopAsync();
return 0;
