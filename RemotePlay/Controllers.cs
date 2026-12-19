using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;

namespace RemotePlay;

// Same layout as XINPUT_GAMEPAD. The network never specifies a controller index.
internal readonly record struct PadState(ushort Buttons, byte LT, byte RT, short LX, short LY, short RX, short RY)
{
    public const int Size = 12;

    public static PadState Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != Size || (bytes[1] & 0x0c) != 0) // no Guide or reserved system buttons
            throw new InvalidDataException("Invalid gamepad report");

        return new(BinaryPrimitives.ReadUInt16LittleEndian(bytes), bytes[2], bytes[3],
            BinaryPrimitives.ReadInt16LittleEndian(bytes[4..]), BinaryPrimitives.ReadInt16LittleEndian(bytes[6..]),
            BinaryPrimitives.ReadInt16LittleEndian(bytes[8..]), BinaryPrimitives.ReadInt16LittleEndian(bytes[10..]));
    }
}

internal interface IControllers : IDisposable
{
    void Submit(int player, PadState state);
}

internal sealed class SimulatedControllers : IControllers
{
    public void Submit(int player, PadState state) => Console.WriteLine($"P{player} {state}");
    public void Dispose() { }
}

// Keep all ViGEm references outside the simulation path. Its assembly initializer
// loads native Windows libraries as soon as the first method using it is compiled.
internal sealed class WindowsControllers : IControllers
{
    private readonly ViGEmClient bus;
    private readonly IXbox360Controller?[] pads = new IXbox360Controller?[3];

    public WindowsControllers()
    {
        if (Connected(1) || Connected(2))
            throw new InvalidOperationException("Free XInput slots 2 and 3 first. Keep only the host gamepad connected.");

        bus = new ViGEmClient();
        try
        {
            // Reserve P1 for a keyboard host if no physical gamepad owns it. Keep
            // both guests attached across reconnects so Unreal never renumbers them.
            for (int index = Connected(0) ? 1 : 0; index < pads.Length; ++index)
            {
                var device = bus.CreateXbox360Controller();
                device.AutoSubmitReport = false;
                device.Connect();
                pads[index] = device;

                if (!SpinWait.SpinUntil(() => Connected(index), TimeSpan.FromSeconds(5)))
                    throw new InvalidOperationException($"XInput did not register player {index + 1}.");
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Submit(int player, PadState state)
    {
        var pad = pads[player - 1]!;
        pad.ButtonState = state.Buttons;
        pad.LeftTrigger = state.LT;
        pad.RightTrigger = state.RT;
        pad.LeftThumbX = state.LX;
        pad.LeftThumbY = state.LY;
        pad.RightThumbX = state.RX;
        pad.RightThumbY = state.RY;
        pad.SubmitReport();
    }

    public void Dispose()
    {
        for (int i = pads.Length - 1; i >= 0; --i)
            pads[i]?.Disconnect();
        bus.Dispose();
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint index, out XInputState state);

    [StructLayout(LayoutKind.Sequential, Size = 16)]
    private struct XInputState { }

    private static bool Connected(int index) => XInputGetState((uint)index, out _) == 0;
}
