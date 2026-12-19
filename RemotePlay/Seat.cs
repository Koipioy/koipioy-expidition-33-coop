using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RemotePlay;

// One host socket and one invited guest per seat. Each socket has a single reader,
// which is also the sole writer to its peer after the initial greeting.
internal sealed class Seat
{
    private readonly Lock sync = new();
    private readonly int player;
    private readonly Action<int, PadState> submit;
    private readonly byte[] hostKey, guestKey, hostHello, guestHello;
    private WebSocket? host, guest;
    private PadState last;
    private long lastInput;

    public static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    public Seat(int player, string hostSecret, string origin, JsonElement iceServers, Action<int, PadState> submit)
    {
        this.player = player;
        this.submit = submit;
        var secret = NewKey();
        hostKey = Encoding.ASCII.GetBytes(hostSecret);
        guestKey = Encoding.ASCII.GetBytes(secret);
        hostHello = JsonSerializer.SerializeToUtf8Bytes(new { iceServers, invite = $"{origin}/#{player}.{secret}" });
        guestHello = JsonSerializer.SerializeToUtf8Bytes(new { iceServers });
    }

    public async Task Serve(WebSocket socket, bool local, CancellationToken cancellation)
    {
        var auth = new byte[hostKey.Length];
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            var first = await Receive(socket, auth, deadline.Token);
            if (first.MessageType != WebSocketMessageType.Text || first.Count != auth.Length)
                throw new InvalidDataException("Missing invitation");
        }

        bool hosting = local && CryptographicOperations.FixedTimeEquals(auth, hostKey);
        if (!hosting && !CryptographicOperations.FixedTimeEquals(auth, guestKey))
        {
            await Reject(socket, 4001, "Invalid invitation", cancellation);
            return;
        }

        await socket.SendAsync(hosting ? hostHello : guestHello, WebSocketMessageType.Text, true, cancellation);
        WebSocket? peer;
        int error = 0;
        lock (sync)
        {
            peer = host;
            if (hosting && host is null)
                host = socket;
            else if (!hosting && host is not null && guest is null)
                guest = socket;
            else
                error = host is null ? 4002 : 4003;
        }

        if (error != 0)
        {
            await Reject(socket, error, "Seat unavailable", cancellation);
            return;
        }

        try
        {
            if (!hosting)
                await peer!.SendAsync("joined"u8.ToArray(), WebSocketMessageType.Text, true, cancellation);

            await Relay(socket, hosting, cancellation);
        }
        finally
        {
            Detach(socket);
        }
    }

    private async Task Relay(WebSocket socket, bool hosting, CancellationToken cancellation)
    {
        // One buffer for the lifetime of this connection, including SDP and ICE.
        var buffer = new byte[32 * 1024];
        long window = Environment.TickCount64;
        int reports = 0, signals = 0;
        while (true)
        {
            var message = await Receive(socket, buffer, cancellation);
            if (message.MessageType == WebSocketMessageType.Close)
                return;

            if (message.MessageType == WebSocketMessageType.Binary)
            {
                long now = Environment.TickCount64;
                if (now - window >= 1000)
                {
                    window = now;
                    reports = 0;
                }
                if (hosting || ++reports > 250)
                    throw new InvalidDataException("Unexpected input or report rate");

                var state = PadState.Decode(buffer.AsSpan(0, message.Count));
                lock (sync)
                {
                    if (guest != socket)
                        return;
                    lastInput = now;
                    Apply(state);
                }
                continue;
            }

            if (++signals > 128 || message.Count == 0 || buffer[0] != '{')
                throw new InvalidDataException("Unexpected signaling message");

            WebSocket? destination;
            lock (sync)
            {
                if ((hosting ? host : guest) != socket)
                    return;
                destination = hosting ? guest : host;
            }
            if (destination is null)
                throw new InvalidDataException("No peer");
            await destination.SendAsync(buffer.AsMemory(0, message.Count), WebSocketMessageType.Text, true, cancellation);
        }
    }

    private static async ValueTask<ValueWebSocketReceiveResult> Receive(WebSocket socket, Memory<byte> buffer, CancellationToken token)
    {
        int count = 0;
        while (true)
        {
            if (count == buffer.Length)
                throw new InvalidDataException("Message too large");
            var part = await socket.ReceiveAsync(buffer[count..], token);
            count += part.Count;
            if (part.EndOfMessage || part.MessageType == WebSocketMessageType.Close)
                return new(count, part.MessageType, true);
        }
    }

    private static Task Reject(WebSocket socket, int code, string reason, CancellationToken token) =>
        socket.CloseOutputAsync((WebSocketCloseStatus)code, reason, token);

    public void ReleaseStale(long now)
    {
        lock (sync)
        {
            if (now - lastInput >= 500)
                Apply(default);
        }
    }

    private void Apply(PadState state)
    {
        if (state == last)
            return;
        submit(player, state);
        last = state;
    }

    private void Detach(WebSocket socket)
    {
        WebSocket? peer;
        lock (sync)
        {
            if (host != socket && guest != socket)
                return;
            peer = host == socket ? guest : host;
            host = guest = null;
            Apply(default);
        }
        // Never reuse a signaling path across guests, even on a fast reconnect.
        peer?.Abort();
    }
}
