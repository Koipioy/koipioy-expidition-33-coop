# NativeCoop for two Windows PCs

**Experimental. Use disposable saves on both machines.** Each PC runs and renders Expedition 33 locally. The host's game supplies movement and selected battle state. The guest still runs the game's own scripts and can autosave. This build cannot guarantee that campaign progress, random outcomes or combat events agree. Keep your main saves separate.

The Windows companion is independent of the project's browser Remote Play server. Run only one mode at a time. There is one host and one guest. This project includes no game assets, saves or drivers.

**Updating from the first preview** — This build uses protocol v2. Both players need the new executable and Lua scripts. With the game closed, [disable the previous loader](#disable-and-restore), install the new package below and generate a fresh invite.

## What to install

On **both PCs** use the same Steam game build and [local co-op mod](https://www.nexusmods.com/clairobscurexpedition33/mods/318?tab=files). Install the same optional rebind add-on on both or omit it on both. Test local co-op first. The menu test used Steam build 23765773 and co-op v0.9.6.

1. Extract the NativeCoop Windows ZIP outside the game directory. Keep the Bridge folder and Setup.ps1 with the executable.
2. Each PC needs a working [ViGEmBus driver](https://github.com/nefarius/ViGEmBus/releases) for the other player's virtual Xbox controller. The project is retired. The companion does not install it. Use the signed vendor release if you choose to install it. You can skip the driver for local observation and read-only comparisons.
3. Download the [pinned Expedition 33 UE4SS ZIP](https://github.com/KintaroModding/ue4ss/releases/download/v4.0.0/expedition33_ue4ss_v3.0.1-1181-g83330635.zip) into the extracted folder. Leave that ZIP intact. The script checks its SHA-256 digest, installs only the loader, shared helpers and NativeCoop, and refuses to overwrite a pre-existing loader. If another loader is active, disable it in your mod manager before using this installer.
4. Close the game. Open PowerShell in the extracted folder. Set the game path to the directory containing Sandfall. Set the role to `host` on the friend's PC and `join` on the guest PC.

```powershell
$Game = 'F:\SteamLibrary\steamapps\common\Expedition 33'
$Role = 'join'
.\Setup.ps1 -Game $Game -Role $Role -LoaderZip .\expedition33_ue4ss_v3.0.1-1181-g83330635.zip
.\NativeCoop.exe check $Game $Role
```

Compare the printed IDs. The handshake checks the executable, local co-op package, optional rebind files, UE4SS binary and Lua scripts. It cannot check other mods, difficulty, saves, party order or character assignments. Match these manually. Avoid controller remapping and hot-plugging after setup.

## Check one PC before connecting

With the bridge installed, run this in PowerShell. The optional last number limits observation to 120 seconds. Omit it to keep watching until Ctrl+C.

```powershell
.\NativeCoop.exe observe $Game 120
```

Start the game, load a test save, then press **F8 once** while focused on the game. The CLI reads the bridge file locally without a network connection, controller driver or game input. In exploration it shows your leader and position. During combat it shows the turn, character, skill and hit when the game reports them. Standby is expected in the main menu. Press F8 again to disarm when finished. Close the game before starting a multiplayer session so the controllers are in the right order at launch.

## Connect

Use a trusted private LAN or private network such as Tailscale. TCP port 3334 must be reachable from the guest. There is no public discovery, relay, port forwarding or automatic firewall configuration. Keep the invitation private. Each side allows virtual controller input while the game is focused and both players have armed sync. Only play with someone you trust.

### Compare two PCs before enabling controls

Both players can check the link and compare real game state without installing drivers. The host supplies their own private IPv4 address. The guest pastes the host's private invitation at the prompt.

```powershell
# Friend's PC
.\NativeCoop.exe compare host $Game 192.168.1.20

# Your PC
.\NativeCoop.exe compare join $Game
```

Load matching test checkpoints. Press **F8** once in each game. While armed, comparison shares local game state even when you switch windows. Both consoles show distance in exploration, or the turn, skill, hit and count of differing character stat rows in battle. If the games disagree on the current scene or action, the consoles print the reason. You each play independently. Comparison never opens a controller or writes corrections. Both peers must use comparison mode or the handshake will fail.

Press **F8** again, stop both companions with **Ctrl+C** and close both games before trying live play. Use a fresh invitation.

### Play with two controllers

| Host (player 1) | Guest (player 2) |
| --- | --- |
| Plug in only your own XInput controller. | Unplug all controllers. |
| Run the host command below with your own private IPv4 address. | Run the join command below. |
| Send the entire `e33-v2/...` invitation privately. | After the console reports virtual P1 ready, plug in your pad as P2 and paste the invitation. |
| Start the game through Steam after the guest connects. | Start the game through Steam after both slots are ready. Use the keyboard for your own menu if needed. |

Host example using a private LAN IP

```powershell
.\NativeCoop.exe host $Game 192.168.1.20
```

Guest command

```powershell
.\NativeCoop.exe join $Game
```

The host defaults to loopback for local development. A host can add a port after the IP. A restart creates a fresh invitation and invalidates the old one. A guest can rerun the join command with the same invitation while the host session remains open. Disconnect the physical guest pad first so virtual P1 is allocated correctly.

## First two-PC test

1. Load equivalent **test checkpoints** independently. Stand beside the same landmark with the same leader, gear, party order and character assignments. Avoid starting near an encounter or scripted event.
2. Press **F8** once in each focused game. The companion should report `Live`. Switching out of the game suspends input. Watch the console on another display or check the preceding log lines.
3. Walk a short loop on P1, then press **START** on P2 to switch the shared exploration leader. Compare the camera and position on both displays. The existing local mod handles control assignments.
4. Enter the same low-risk battle. Confirm both screens show the same enemies, active actor, turn and HP/AP before choosing an action. Test each assigned player. Watch for different targets, enemy choices, missed parries, repeated actions or divergent UI. Stop the test if the combat timelines split.
5. Press **F8** again on both PCs and stop the companions with **Ctrl+C**. Both games can write their own progress. This tool never copies or restores save files.

## Diagnosing a pause

- **Local standby** means the local game needs focus, F8, both controller slots and a fresh world or battle sample. A menu is always idle. Check `Sandfall\Binaries\Win64\ue4ss\UE4SS.log` for `[NativeCoop]`. With sync off, **F9** prints a compatibility report for the six game classes used during development.
- **Bridge paused** in observation or comparison means F8 is on but no usable frame is available. If the reason names a battle character and property, record that line and the turn you were on. The companion will resume automatically once it receives a valid frame.
- **Peer in standby** means the other PC needs the same checks. If a pad is missing, close the game and the companion. Check Windows Game Controllers and repeat the connection order.
- **Paused** gives the specific difference between the two games. A brief pause at a hit, turn or map transition can clear automatically. If the mismatch persists, disarm both games and return to matching test checkpoints. Never force the session through a map transition.
- **Link stalled** means remote samples are late. The companion releases the virtual pad after 250 ms without a fresh packet or a round trip over 500 ms. An eight-second silence ends the connection.
- **Unable to open the server** means the host should check that the private IP belongs to this PC and that the guest can reach that IP on the selected port. The host invitation is a credential. Redact it from screenshots and logs.

## Disable and restore

Close the game and companion, then run the following in the same folder.

```powershell
.\Setup.ps1 -Game $Game -Remove
```

This moves the managed loader and proxy into an inactive, uniquely named directory beside the game executable. It leaves the original local co-op files alone. Keep this backup if you need the logs. To change roles, disable the old installation before running setup again.

## Architecture and limits

- The server accepts one peer over TCP with TLS, an invitation-pinned certificate and a random session secret. Only private IPv4 or loopback addresses are accepted. Both sides send bounded input and state frames with monotonic timestamps. There is no video stream or remote script execution.
- A local UE4SS Lua bridge samples gameplay on the game thread about every 50 ms. The companion polls XInput on an 8 ms timer and mirrors changes into the other machine's dedicated virtual slot. A separate watchdog releases held controls on stale data. The local physical controller also feeds its own game directly.
- In exploration the guest estimates near-future position from two host samples, capped at 75 ms of lead. It corrects position, orientation and view against the host. It does not rewind or replay movement. Inputs can arrive late, especially over long distances.
- In battle the host supplies current HP, AP and initiative by character class, slot and identity. The companion and Lua bridge both check the roster, turn owner, phase, skill, effect number and KO state before applying a correction. During turn transitions without a known owner, both sides release the virtual pads.
- If a peer is exactly one hit ahead in the same identified skill, the receiver can retain a new face or shoulder tap for up to 120 ms. The tap plays only if the receiving game catches up. A 24 ms minimum press helps the game see a tap even if its press and release arrive together. This cannot reverse a hit already resolved.
- Direct corrections may leave a HUD or a scripted effect out of date. Enemy AI, targeting, RNG, KO/revival events, loot, quests, inventory, cutscenes, load transitions and saves still execute independently. Different outcomes can require a manual reload. The host cannot prevent the guest's game from acting locally.
- **Next work for parries** is to record attack IDs and timing windows on the host, estimate clock offset from several round trips, validate each timestamped dodge or parry against that history, and apply the resulting event once on both PCs. This needs game-side event hooks and two-PC timing tests. Whole-game rollback also requires repeatable state restoration and simulation. See [Epic's networked movement guide](https://dev.epicgames.com/documentation/en-us/unreal-engine/understanding-networked-movement-in-the-character-movement-component-for-unreal-engine) and [GGPO's rollback model](https://github.com/pond3r/ggpo/blob/master/doc/README.md).

## Build and test from the repository root

Use the .NET 10 SDK. The companion builds independently of the Unreal mod project.

```powershell
dotnet run --project NativeCoop.Tests -c Release
dotnet publish NativeCoop -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .local\publish
```

Tests use loopback TLS, simulated devices and Lua fixtures. They do not attach virtual devices or touch game saves.

On Steam build 23765773 with co-op v0.9.6, a single-PC test captured exploration coordinates, the transition into battle, multiple turn owners, HP, AP, initiative and KOs. A dummy character used slot `-1`. The bridge matches it by identity and leaves zero-HP rows untouched. Two local companion processes also compared recorded exploration and battle frames over loopback TLS.

The game sometimes left the action selection flag on through damage events. The bridge now prefers a reported skill over that flag. This change still needs a live skill and hit timing test. Replaying one machine's samples does not verify independent game simulations, movement correction, controller routing or network play on two PCs.
