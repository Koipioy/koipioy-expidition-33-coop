# Remote Play for Expedition 33 co-op

One Windows PC runs the game, mod and save. Players 2 and 3 see the same screen and use their own gamepads through a browser. The existing mod handles character assignments, parries, menus and START for exploration. Its local co-op limitations still apply.

## Before playing

- **Host** — Install the local co-op mod first. Use a Windows x64 PC with a working [ViGEmBus driver](https://github.com/nefarius/ViGEmBus/releases). The project is retired. Use the official signed release if you choose to install it. The companion neither includes nor installs a driver. The NuGet client alone is insufficient.
- **Guests** — Use a current desktop Chrome or Edge browser and a controller with the browser's standard gamepad mapping. No game, Unreal tools or .NET installation is needed on guest machines.
- **Network** — Provide an HTTPS address your guests can reach. Browser gamepads require a secure context. WebRTC must also be able to connect the browsers. See the connection options below.

## Host a session

1. Connect the host controller **before** starting the companion. Leave XInput slots 2 and 3 free. For keyboard play, the companion reserves slot 1. Avoid other virtual controllers, Steam remapping and hot-plugging local pads during the session.
2. Start `RemotePlay.exe` from PowerShell using one of the options below. Keep the console running. It should say **XInput players 2 and 3 ready**. Launch the modded game in borderless or windowed mode.
3. Open the private host link from the console in Chrome or Edge on the host. Select a quality preset, click **Share game window**, and select only the game. Enable audio in the picker if available. Check the preview and audio status. Avoid sharing private windows or system audio unintentionally.
4. Use **Copy invite** for each player. Send each link privately to one trusted friend. Each link grants a virtual controller on your PC while sharing, including outside the game. Keep the game focused and the host tab open. Avoid minimizing the captured window.
5. Guests open their links, click **Join session**, then press a controller button. Keep the page focused. Click **Unmute** for audio, or **Full screen** to play. Press START to take over exploration. A disconnected guest can use the same link again.
6. **Stop sharing** ends the stream and releases both pads. **Ctrl+C** in the server console disconnects the devices and invalidates all invitations. Restart the server before sharing with a different group.

The page removes the key from the address bar. After a reload, reopen the original link. Never send the host link to guests.

## Connection options

### Private HTTPS proxy

For example, with [Tailscale Serve](https://tailscale.com/kb/1312/serve) on a private network your guests can access, run this in one PowerShell window and leave it running.

```powershell
tailscale serve http://127.0.0.1:3333
```

Use the HTTPS origin it prints in a second window. Replace the example host name below. Stop the proxy with Ctrl+C after play.

```powershell
.\RemotePlay.exe --public-url https://game-pc.example.ts.net
```

Other trusted HTTPS reverse proxies work if they serve the site root, preserve the Origin header and forward WebSocket upgrades to the loopback listener. Set `--port` to change the local port. By itself `--public-url` configures invitations and allowed origins only.

### Direct HTTPS

If you have a browser-trusted certificate for the host, Kestrel can serve guests directly. Set the [Kestrel default certificate](https://learn.microsoft.com/aspnet/core/fundamentals/servers/kestrel/endpoints) for the HTTPS listener. For example, use these settings with a PEM certificate and private key outside the checkout.

```powershell
$env:Kestrel__Certificates__Default__Path = 'C:\certs\fullchain.pem'
$env:Kestrel__Certificates__Default__KeyPath = 'C:\certs\private.key'
.\RemotePlay.exe --https-ip 192.168.1.5 --public-url https://game.example.org:8443
```

Replace the address, domain and port. Use DNS that resolves to the host and limit firewall access to trusted players. Only the local loopback page can host.

### WebRTC connectivity and tuning

HTTPS handles signaling and controller input. Video and optional audio go directly over encrypted WebRTC when possible. A reachable website alone does not guarantee a media route. By default no third-party ICE service is contacted. If video stays at **Linking video**, configure STUN for NAT discovery or TURN for relaying through restrictive networks, then restart the server. For example, for a STUN service or a TURN service you control, set the following before launching.

```powershell
$env:COOP_ICE_SERVERS = '[{"urls":"stun:stun.example.org:3478"},{"urls":"turns:turn.example.org:443?transport=tcp","username":"temporary-user","credential":"temporary-password"}]'
```

Replace the examples with real service settings. This JSON array goes to both browsers. Use short-lived TURN credentials and never include a provider master key. Guests can learn the host's network addresses and vice versa.

- Start with 720p at 60 fps. The video cap is 5 Mbps **per guest**. For two guests allow 10 Mbps plus audio and transport overhead. Lower it to 720p30 at 2.5 Mbps if upload is limited, or use 1080p60 at 10 Mbps if there is headroom. Hardware acceleration and a wired connection help. Actual resolution, frame rate and latency depend on capture, encoding and the network.
- Input goes over the ordered WebSocket directly to the .NET server. Each changed snapshot is 12 bytes. The guest samples every 8 ms, skips neutral idle traffic and refreshes held inputs every 125 ms. The server skips identical device writes. A disconnect releases the pad immediately when detected. The watchdog neutralizes stale input after 500 ms, checked every 50 ms.
- If a pad is missing, verify the browser recognizes it, press a face button in the focused tab, and check the Windows game controller panel (`joy.cpl`) on the host. Verify that player 2 and player 3 move separate virtual controllers before entering a fight.

## Build and test

From the repository root with .NET SDK 10, build the companion independently of the Unreal packaging tools.

```powershell
dotnet publish RemotePlay/RemotePlay.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The executable is in `RemotePlay/bin/Release/net10.0/win-x64/publish/`. Without any options the server accepts local tests only. To test capture and log controller changes without a driver or game, run `dotnet run --project RemotePlay -- --simulate`. Use the printed host link and open each invitation in a separate browser window on the same machine. Keep the guest window focused to send input.

For automated tests, use Node.js 22.12+ and Chromium. From the repository root run

```sh
dotnet build RemotePlay -c Release
cd RemotePlay.Tests
npm ci
npx playwright install chromium
npm test
```

Set `CHROMIUM` to an existing Chromium executable to skip the browser download. The browser test uses synthetic video, audio and gamepads with real WebRTC and WebSockets. On networks that block browser UDP, supply a reachable TURN/TCP service in `COOP_ICE_SERVERS`. The timing test reports loopback send to simulated driver log, excluding rendering, internet transit, the Windows driver and game processing.
