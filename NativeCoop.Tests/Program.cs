using System.Net;
using System.Security.Authentication;
using MoonSharp.Interpreter;
using NativeCoop;
using RemotePlay;

int count = 0;
void Check(bool value, string name)
{
    if (!value) throw new Exception($"Failed: {name}");
    Console.WriteLine($"ok  {++count,2}  {name}");
}
void Bad(Action fn, string name)
{
    try { fn(); }
    catch (Exception ex) when (ex is InvalidDataException or FormatException or ArgumentException)
    { Check(true, name); return; }
    throw new Exception("Unexpected success: " + name);
}
static State World(int x) => State.Parse($"Lumiere W Verso_C {x} 0 0 0 45 0 0 46");
var fight = State.Parse("Arena B 4 Goblu_C.0:530.5:0:0:4.25 Lune_C.2:120:4.5:1:50");
var drift = State.Parse("Arena B 4 Goblu_C.0:501:0:0:3.75 Lune_C.2:90:3:1:50");
var other = State.Parse("Arena B 4 Goblu_C.0:501:0:1:4 Lune_C.2:90:3:0:50");
Check(World(0).Matches(World(100)), "small position drift allowed");
Check(!World(0).Matches(World(2501)), "large displacement stops sync");
Check(!World(0).Matches(State.Parse("Other W Verso_C 0 0 0 0 45 0 0 46")), "map mismatch");
Check(!World(0).Matches(fight), "different phases");
Check(fight.Matches(drift) && !fight.Matches(other), "match actor IDs and turn, reconcile HP and AP");
Check(!fight.Matches(State.Parse("Arena B 4 Goblu_C.0:0:0:0:4 Lune_C.2:90:3:1:50")), "KO mismatch");
Check(!fight.Matches(State.Parse(fight.Text.Replace("B 4", "B 6"))), "turn count mismatch");
Bad(() => State.Parse("Arena B 4 Goblu_C.0:1:2:0:0 Goblu_C.0:2:1:0:0"), "duplicate slot");
Bad(() => State.Parse("World W Pawn NaN 1 2 3 4 5 6 7"), "invalid coordinates");
Bad(() => State.Parse("Arena B 1 None:-1:4:1:0"), "invalid HP");
Bad(() => State.Parse("Arena B 1 None:1:4:1:NaN"), "invalid initiative");
Bad(() => State.Parse("Arena B 1 bad;input:1:4:0:0"), "unsupported ID");
Bad(() => Invite.Parse("e33-v1/8.8.8.8:3334/" + new string('a', 64) + "/" + new string('b', 64)), "public endpoint denied");
Bad(() => new Server(new(IPAddress.Any, 3334)), "wildcard listener denied");
var predictor = new Prediction();
predictor.Ahead(World(0), 100, 100);
Check(predictor.Ahead(World(50), 150, 100).Position![0] == 100, "predict half an RTT");
Check(predictor.Ahead(World(100), 200, 400).Position![0] == 175, "bound prediction");
Check(predictor.Ahead(World(500), 250, 40).Position![0] == 500, "do not extrapolate teleports");
var p1 = new PadState(0x1000, 1, 2, 13, -30, short.MinValue, short.MaxValue);
var p2 = new PadState(0x0010, 60, 20, -120, 50, 1, -1);
var encoded = new Packet(210, 54, p1, fight).Encode();
var decoded = await Packet.Read(new MemoryStream(encoded), default);
Check(decoded.Pad == p1 && decoded.Tick == 210 && decoded.Echo == 54 && decoded.State == fight, "wire round trip");
encoded[19] = 0x04;
Bad(() => Packet.Read(new MemoryStream(encoded), default).GetAwaiter().GetResult(), "reserved gamepad bits rejected");
encoded[1] = 0xff;
Bad(() => Packet.Read(new MemoryStream(encoded), default).GetAwaiter().GetResult(), "oversized packet rejected before allocation");

var fake = new Fake(drift, p2);
var guest = new Session(false, fake, _ => {});
guest.Step(1000, new(1, 950, p1, fight));
Check(fake.Output == p1 && fake.Update == fight, "guest receives host state and pad");
guest.Step(1251);
Check(fake.Output == default && fake.Update == null, "stale input released after 250 ms");
guest.Step(1300, new(2, 950, p1, other));
Check(fake.Output == default && fake.Update == null, "turn mismatch neutralizes pad and state");
Bad(() => guest.Step(1310, new(2, 960, p1, fight)), "duplicate packet rejected");
guest.Step(1510, new(3, 980, p1, fight));
Check(fake.Output == default, "old queued input rejected by RTT limit");

var scratch = Path.Combine(AppContext.BaseDirectory, $"test-{Guid.NewGuid():N}");
Directory.CreateDirectory(scratch);
var box = new Bridge(scratch);
void Write(string body) => File.WriteAllText(Path.Combine(scratch, "state.txt"), body);
Write($"9 {fight.Text} 9\n");
Check(box.Read(1000) == null && box.Read(1020) == null, "no stale data on startup");
Write($"10 {fight.Text} 10\n");
Check(box.Read(1050) == fight, "advancing bridge heartbeat");
box.Correct(drift);
Check(File.ReadAllText(Path.Combine(scratch, "target.txt")).EndsWith($" 10 {drift.Text}\n"), "correction tied to local frame");
Write($"11 {drift.Text} 1");
Check(box.Read(1080) == fight && box.Read(1301) == null, "partial write ignored and last state expires");
Write("12 idle 12\n");
Check(box.Read(1310) == null, "standby disarms");
File.Delete(Path.Combine(scratch, "state.txt"));
File.Delete(Path.Combine(scratch, "target.txt"));
Directory.Delete(scratch);

var lua = new Script();
var sync = lua.DoString(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Bridge", "sync.lua")));
lua.Globals["sync"] = sync;
lua.Globals["battle"] = fight.Text;
lua.Globals["other"] = other.Text;
lua.Globals["world"] = World(50).Text;
lua.DoString("""
    local boss={hp=501,ap=0,turn=0,initiative=3.75,stats={}}
    local hero={hp=90,ap=3,turn=1,initiative=50,stats={}}
    local f={map='Arena', mode='B', round=4, actors={['Lune_C.2']=hero,['Goblu_C.0']=boss}}
    assert(sync.packet(f)=='Arena B 4 Goblu_C.0:501.000000:0.000000:0:3.750000 Lune_C.2:90.000000:3.000000:1:50.000000')
    assert(not sync.correct(f,other))
    assert(not sync.correct(f,'Arena B 4 Goblu_C.0:530:0:0:4 Lune_C.2:0:4:1:50'))
    assert(not sync.correct(f,'Arena B 4 Goblu_C.0:530:0:0:4'))
    assert(not boss.stats.CurrentHP)
    assert(sync.correct(f,battle))
    assert(boss.stats.CurrentHP==530.5 and hero.stats.CurrentHP==120 and hero.stats.CurrentAP==4.5)
    assert(boss.stats.CurrentInitiative==4.25)
    local actor,pc={},{}
    function actor:K2_SetActorLocationAndRotation(pos, rot) self.pos=pos self.rot=rot end
    function pc:SetControlRotation(aim) self.aim=aim end
    local w={map='Lumiere',mode='W',pawn='Verso_C',pos={X=0,Y=0,Z=0},rot={Pitch=0,Yaw=0,Roll=0},
        aim={Pitch=0,Yaw=0},actor=actor,pc=pc}
    assert(not sync.correct(w,'Lumiere W Verso_C 2501 0 0 0 45 0 0 46'))
    assert(not actor.pos)
    assert(sync.correct(w,world))
    assert(actor.pos.X==50 and actor.rot.Yaw==45 and pc.aim.Yaw==46)
    """);
Check(true, "Lua transform, HP and AP correction with mock actors, atomic validation");

foreach (var role in new[] { "host", "join" })
{
    var vm = new Script();
    string dir = AppContext.BaseDirectory;
    vm.Globals["role"] = role;
    vm.Globals["sync"] = vm.DoString(File.ReadAllText(Path.Combine(dir, "Bridge", "sync.lua")));
    vm.DoString(File.ReadAllText(Path.Combine(dir, "BridgeFixture.lua")));
    vm.DoString(File.ReadAllText(Path.Combine(dir, "Bridge", "main.lua")));
    vm.DoString("""
        tick()
        keys[8]()
        tick()
        assert(line=="2 idle 2\n")
        pc.class="BP_jRPG_Controller_World_C"
        tick()
        target="1000 3 Lumiere W Verso_C.Verso 200 1 1 0 20 0 0 46\n"
        tick()
        assert((role=="join" and pawn.location.X==200) or (role=="host" and not pawn.location))
        """);
    State Snapshot()
    {
        var s = vm.Globals.Get("line").String.Trim();
        return State.Parse(s[(s.IndexOf(' ')+1)..s.LastIndexOf(' ')]);
    }
    Check(Snapshot().Context == "Lumiere W Verso_C.Verso", $"{role} Lua controller and exploration handshake");
    vm.DoString("""
        pc.fight=true
        tick()
        target="1000 5 Lumiere B 4 Lune_C.1.Lune:81.25:4.5:1:42\n"
        tick()
        assert(stats.CurrentHP==(role=="join" and 81.25 or 71.25))
        target="1000 5 Lumiere B 4 Lune_C.1.Lune:200:0:1:0\n"
        tick()
        assert(stats.CurrentHP~=200)
        target="900 7 Lumiere B 4 Lune_C.1.Lune:200:0:1:0\n"
        tick()
        assert(stats.CurrentHP~=200)
        """);
    Check(Snapshot().Context == "Lumiere B 4 Lune_C.1.Lune:alive:1", $"{role} Lua battle capture, stale correction and replay guards");
    vm.DoString("keys[8]() assert(line=='9 idle 9\\n')");
    Check(true, $"{role} F8 disarms immediately");
}

using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var ct = deadline.Token;
using var server = new Server(new(IPAddress.Loopback, 0));
var invite = Invite.Parse(server.Invite.ToString());
byte[] build = new byte[32];
async Task Reject(Invite ticket, byte[] version, string name)
{
    var accept = server.Accept(build, ct);
    var join = Server.Join(ticket, version, ct);
    try { await Task.WhenAll(accept, join); }
    catch (Exception ex) when (ex is IOException or AuthenticationException or InvalidDataException)
    {
        Check(accept.IsFaulted && join.IsFaulted, name);
        return;
    }
    throw new Exception("Accepted bad handshake");
}
await Reject(invite with { Pin = new byte[32] }, build, "untrusted TLS certificate rejected");
await Reject(invite with { Secret = new byte[32] }, build, "wrong session secret rejected");
await Reject(invite, Enumerable.Repeat((byte)1, 32).ToArray(), "incompatible game build rejected");

async Task Until(Func<bool> test, string name)
{
    while (!test()) await Task.Delay(8, ct);
    Check(true, name);
}
var accepting = server.Accept(build, ct);
using var guestStream = await Server.Join(invite, build, ct);
using var hostStream = await accepting;
var h = new Fake(World(0), p1);
var g = new Fake(World(25), p2);
using var end = CancellationTokenSource.CreateLinkedTokenSource(ct);
var hostRun = new Session(true, h, _ => {}).Run(hostStream, end.Token);
var joinRun = new Session(false, g, _ => {}).Run(guestStream, end.Token);
await Until(() => h.Output == p2 && g.Output == p1 && g.Update?.Text == h.Scene!.Text, "TLS loopback with two locally simulated worlds and two pads");
Check(h.Update == null, "client never corrects host");
g.Scene = other;
await Until(() => h.Output == default && g.Output == default, "live map transition pauses both peers");
h.Scene = fight;
g.Scene = drift;
await Until(() => h.Output == p2 && g.Update == fight, "battle state automatically resumes on a match");
g.Scene = null;
await Until(() => h.Output == default && g.Update == null, "focus or consent loss stops relay");
g.Scene = drift;
await Until(() => h.Output == p2, "recover without reconnecting");
end.Cancel();
try { await Task.WhenAll(hostRun, joinRun); } catch (OperationCanceledException) { }
Check(h.Output == default && g.Output == default, "shutdown resets both controllers");
Console.WriteLine($"Passed {count} checks.");

sealed class Fake(State state, PadState pad) : IGame
{
    public volatile State? Scene = state;
    sealed record Result(PadState Pad, State? Correction);
    volatile Result last = new(default, null);
    public PadState Output => last.Pad;
    public State? Update => last.Correction;
    public (State?, PadState) Capture(long now) => (Scene, pad);
    public void Apply(PadState p, State? target) => last = new(p, target);
}
