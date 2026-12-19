using System.Globalization;
using RemotePlay;

namespace NativeCoop;

internal interface IGame
{
    // Null whenever the window, user consent, controller or bridge is missing.
    (State? State, PadState Pad) Capture(long now);
    void Apply(PadState pad, State? correction);
}

internal sealed class Prediction
{
    State? last;
    long when;
    double vx, vy, vz;

    public State Ahead(State current, long timestamp, long roundTrip)
    {
        if (current.Position is not { } p)
        {
            last = null;
            return current;
        }
        if (current.Text != last?.Text)
        {
            long dt = timestamp - when;
            vx = vy = vz = 0;
            if (last?.Position is { } q && last.Context == current.Context && dt is >= 20 and <= 150)
            {
                vx = (p[0] - q[0]) / dt;
                vy = (p[1] - q[1]) / dt;
                vz = (p[2] - q[2]) / dt;
                // Reject teleports and implausible velocities.
                if (vx*vx + vy*vy + vz*vz > 9) vx = vy = vz = 0;
            }
            when = timestamp;
            last = current;
        }
        if (timestamp - when > 80 || (vx == 0 && vy == 0 && vz == 0)) return current;
        double lead = Math.Clamp(roundTrip / 2.0, 0, 75);
        string[] fields = current.Text.Split(' ');
        var next = new[] { p[0]+vx*lead, p[1]+vy*lead, p[2]+vz*lead };
        if (next.Any(x => Math.Abs(x) > 100_000_000)) return current;
        for (int i = 0; i < 3; i++) fields[3+i] = next[i].ToString("F2", CultureInfo.InvariantCulture);
        return new(string.Join(' ', fields), current.Context, next);
    }
}

internal sealed class Session(bool host, IGame game, Action<string> log)
{
    readonly Lock gate = new();
    Prediction prediction = new();
    Packet? remote;
    long received, lastCapture, lastStatus;
    (State? State, PadState Pad) local;
    string? status;

    internal void Step(long now, Packet? incoming = null)
    {
        lock (gate)
        {
            if (incoming != null)
            {
                if (incoming.Tick <= (remote?.Tick ?? 0) || incoming.Echo < 0 || incoming.Echo > now ||
                    incoming.Echo < (remote?.Echo ?? 0)) throw new InvalidDataException("Invalid peer clock");
                remote = incoming;
                received = now;
            }
            if (now - lastCapture >= 5)
            {
                local = game.Capture(now);
                lastCapture = now;
            }
            string reason;
            if (remote == null || remote.Echo == 0) reason = "Waiting for peer";
            else if (now - received > 250 || now - remote.Echo > 500) reason = "Link stalled";
            else if (local.State == null) reason = "Local standby. Check F8, game focus, pad and UE4SS.log";
            else if (remote.State == null) reason = "Peer in standby";
            else if (!local.State.Matches(remote.State)) reason = "Paused. Check map, position, party, turn and KOs";
            else reason = "Live";

            if (reason == "Live")
            {
                var peer = remote!;
                var target = host ? null : prediction.Ahead(peer.State!, peer.Tick, received-peer.Echo);
                game.Apply(peer.Pad, target);
            }
            else
            {
                if (status == "Live") prediction = new();
                game.Apply(default, null);
            }
            if (reason != status || (reason == "Live" && now - lastStatus > 5000))
            {
                log(reason == "Live" ? $"Live  {local.State!.Context}  RTT ~{received-remote!.Echo} ms" : reason);
                status = reason;
                lastStatus = now;
            }
        }
    }

    public async Task Run(Stream stream, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = stop.Token;
        long start = Environment.TickCount64;
        async Task Receive()
        {
            while (true)
            {
                var frame = await Packet.Read(stream, token);
                Step(Environment.TickCount64, frame);
            }
        }

        async Task Send()
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(8));
            Packet? last = null;
            while (await timer.WaitForNextTickAsync(token))
            {
                Packet frame;
                lock (gate)
                {
                    long now = Environment.TickCount64;
                    if (now - (received == 0 ? start : received) > 8000) throw new TimeoutException("Peer timed out");
                    Step(now);
                    frame = new(now, remote?.Tick ?? 0, local.State == null ? default : local.Pad, local.State);
                }
                if (last != null && (frame.Tick == last.Tick || (frame.Tick - last.Tick < 40 &&
                    frame.Pad == last.Pad && frame.State?.Text == last.State?.Text))) continue;
                await stream.WriteAsync(frame.Encode(), token);
                last = frame;
            }
        }

        // Runs independently of either socket direction, even during backpressure.
        async Task Watchdog()
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
            while (await timer.WaitForNextTickAsync(token)) Step(Environment.TickCount64);
        }

        var tasks = new[] { Receive(), Send(), Watchdog() };
        var first = await Task.WhenAny(tasks);
        await stop.CancelAsync();
        try { await Task.WhenAll(tasks); }
        catch { await first; }
        finally { game.Apply(default, null); }
    }
}
