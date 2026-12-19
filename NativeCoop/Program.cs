using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using NativeCoop;

if (args.Length == 0 || args.Contains("--help"))
{
    Console.WriteLine("""
        NativeCoop host <game folder> [private IPv4] [port]
        NativeCoop join <game folder>
        NativeCoop check <game folder> host|join
        Defaults to loopback port 3334. Join prompts for the private invite.
        Both machines require the same game, local co-op, UE4SS bridge and ViGEmBus.
        Use a test checkpoint. F8 toggles input and state synchronization.
        """);
    return 0;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
var ct = stop.Token;
try
{
    if (args is ["check", var folder, "host" or "join"])
    {
        var (_, digest) = Bridge.FromGame(folder, args[2] == "host");
        Console.WriteLine($"Game and bridge files found. Match this build ID on both PCs: {Convert.ToHexString(digest)}");
        return 0;
    }
    if (args is not (["join", _] or ["host", _] or ["host", _, _] or ["host", _, _, _]))
        throw new ArgumentException("Run NativeCoop --help for usage.");
    bool host = args[0] == "host";
    var (bridge, build) = Bridge.FromGame(args[1], host);
    if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("XInput requires Windows.");
    using var game = new WindowsGame(host, bridge);
    Console.WriteLine(host ? "P2 virtual pad ready." : "P1 virtual pad ready. Now connect your physical controller as P2.");
    Console.WriteLine("Launch the game and load matching test checkpoints. F8 on both PCs to sync. Ctrl+C to stop.");
    if (host)
    {
        var ip = args.Length > 2 ? IPAddress.Parse(args[2]) : IPAddress.Loopback;
        int port = args.Length > 3 ? int.Parse(args[3]) : 3334;
        using var server = new Server(new(ip, port));
        if (IPAddress.IsLoopback(ip)) Console.WriteLine("Local only. Supply your private LAN or Tailscale IPv4 for another PC.");
        Console.WriteLine($"Private invitation for one trusted friend, valid until exit:\n{server.Invite}");
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var peer = await server.Accept(build, ct);
                await new Session(true, game, Console.WriteLine).Run(peer, ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested &&
                error is IOException or SocketException or InvalidDataException or AuthenticationException or
                OperationCanceledException or TimeoutException)
            {
                Console.WriteLine($"{error.Message} Waiting for a new connection.");
            }
        }
    }
    else
    {
        Console.Write("Paste private invitation: ");
        var invite = Invite.Parse(await Console.In.ReadLineAsync(ct) ?? "");
        using var peer = await Server.Join(invite, build, ct);
        await new Session(false, game, Console.WriteLine).Run(peer, ct);
    }
    return 0;
}
catch (OperationCanceledException) when (ct.IsCancellationRequested) { return 0; }
catch (Exception e)
{
    Console.Error.WriteLine(e.GetBaseException().Message);
    return 1;
}
