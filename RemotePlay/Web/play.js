import { streamPad } from './pad.js';

const byId = id => document.getElementById(id);
const feed = byId('feed');
const action = byId('action');
const quality = byId('quality');
const [, role, key] = location.hash.match(/^#(host|2|3)\.([0-9A-F]{48})$/) ?? [];
const hosting = role === 'host';
const links = new Map();
let capture;

function status(text, live = false) {
    byId('status').textContent = text;
    byId('status').classList.toggle('live', live);
}

function show(stream) {
    feed.srcObject = stream;
    feed.hidden = !stream;
    byId('playback').hidden = hosting || !stream;
    if (stream) feed.play().catch(() => status('Use Unmute to play'));
}

function closeSession(message) {
    for (const link of links.values()) link.stop();
    links.clear();
    capture?.getTracks().forEach(track => track.stop());
    capture = null;
    show(null);
    quality.disabled = false;
    action.textContent = hosting ? 'Share game window' : 'Join session';
    byId('pad').hidden = true;
    byId('seats').hidden = true;
    byId('stats').textContent = '';
    status('Offline');
    byId('error').textContent = message || '';
}

async function start() {
    action.disabled = true;
    byId('error').textContent = '';
    try {
        if (hosting) {
            const height = quality.value === '10' ? 1080 : 720;
            const fps = quality.value === '2.5' ? 30 : 60;
            capture = await navigator.mediaDevices.getDisplayMedia({
                video: { height: { max: height }, width: { max: height * 16 / 9 }, frameRate: { ideal: fps, max: fps } },
                audio: true, windowAudio: 'window', selfBrowserSurface: 'exclude'
            });
            const [track] = capture.getVideoTracks();
            track.contentHint = 'motion';
            track.onended = () => closeSession();
            quality.disabled = true;
            show(capture);
            status(capture.getAudioTracks().length ? 'Sharing video and audio' : 'Sharing video only', true);
            byId('seats').hidden = false;
        }
        for (const player of hosting ? [2, 3] : [Number(role)]) {
            links.set(player, new Link(player));
        }
        action.textContent = hosting ? 'Stop sharing' : 'Leave session';
    } catch (error) {
        closeSession(error.message);
    } finally {
        action.disabled = false;
    }
}

class Link {
    constructor(player) {
        this.player = player;
        this.copy = byId('copy' + player);
        this.connect();
    }

    state(message, live = false) {
        if (hosting) byId('state' + this.player).textContent = message;
        else status(message, live);
    }

    connect() {
        this.state('Connecting…');
        const socket = this.socket = new WebSocket('/seat/' + this.player);
        socket.onopen = () => socket.send(key);
        // Apply descriptions before later ICE candidates, even across awaits.
        let pending = Promise.resolve();
        socket.onmessage = event => {
            pending = pending.then(() => this.receive(socket, event.data)).catch(error => {
                if (socket !== this.socket) return;
                byId('error').textContent = 'WebRTC negotiation failed. Check the host ICE settings.';
                socket.close();
            });
        };
        socket.onclose = event => {
            if (socket !== this.socket) return;
            this.reset();
            if (event.code === 4001) return closeSession('Invitation expired. Ask for a new link.');
            if (event.code === 4003) return closeSession('This seat is already in use.');
            this.state(event.code === 4002 ? 'Waiting for host…' : 'Reconnecting…');
            this.retry = setTimeout(() => this.connect(), hosting ? 300 : 1600);
        };
    }

    async receive(socket, data) {
        if (socket !== this.socket) return;
        if (!this.hello) {
            this.hello = JSON.parse(data);
            if (hosting) {
                const invite = this.hello.invite;
                byId('access').textContent = invite.startsWith('http:')
                    ? 'Local test only. Configure an HTTPS guest URL for remote play.'
                    : 'Share each link privately. Restart the server to revoke links.';
                this.copy.onclick = async () => {
                    try {
                        await navigator.clipboard.writeText(invite);
                        this.copy.textContent = 'Copied';
                        setTimeout(() => this.copy.textContent = 'Copy invite', 1800);
                    } catch {
                        window.prompt('Copy this private link', invite);
                    }
                };
                this.copy.disabled = false;
                this.state('Ready');
            } else {
                this.state('Waiting for game…');
            }
            return;
        }

        const offering = hosting && data === 'joined';
        const signal = offering ? {} : JSON.parse(data);
        const pc = this.pc ??= this.createPeer(socket);
        if (signal.candidate) {
            await pc.addIceCandidate(signal.candidate);
            return;
        }
        if (!offering) {
            if (signal.description?.type !== (hosting ? 'answer' : 'offer')) throw new Error('Unexpected SDP');
            await pc.setRemoteDescription(signal.description);
            if (hosting) return;
        }
        await pc.setLocalDescription();
        socket.send(JSON.stringify({ description: pc.localDescription }));
    }

    createPeer(socket) {
        this.state('Linking video…');
        const pc = new RTCPeerConnection({ iceServers: this.hello.iceServers, bundlePolicy: 'max-bundle' });
        pc.onicecandidate = ({ candidate }) => {
            if (candidate && socket.readyState === WebSocket.OPEN) socket.send(JSON.stringify({ candidate }));
        };
        pc.onconnectionstatechange = () => {
            if (this.pc !== pc) return;
            if (pc.connectionState === 'connected') {
                this.state('Live', true);
                byId('error').textContent = '';
                clearTimeout(this.timeout);
                if (!hosting && !this.stopPad) {
                    byId('pad').hidden = false;
                    this.stopPad = streamPad(socket, connected => {
                        byId('pad').textContent = connected ? 'Controller connected' : 'Connect a controller and press a button.';
                    });
                    this.stopStats = monitor(pc);
                }
            } else if (['failed', 'disconnected'].includes(pc.connectionState)) {
                socket.close();
            }
        };
        this.timeout = setTimeout(() => {
            byId('error').textContent = 'Video unreachable. The host may need a STUN or TURN server.';
            socket.close();
        }, 20000);

        if (hosting) {
            for (const track of capture.getTracks()) {
                if (track.kind === 'video') {
                    pc.addTransceiver(track, {
                        direction: 'sendonly', streams: [capture],
                        sendEncodings: [{ maxBitrate: Number(quality.value) * 1_000_000 }]
                    });
                } else {
                    pc.addTransceiver(track, { direction: 'sendonly', streams: [capture] });
                }
            }
        } else {
            pc.ontrack = event => {
                if (this.pc !== pc) return;
                if ('jitterBufferTarget' in event.receiver) event.receiver.jitterBufferTarget = 0;
                if (event.track.kind === 'video') show(event.streams[0]);
            };
        }
        return pc;
    }

    reset() {
        clearTimeout(this.timeout);
        this.stopPad?.();
        this.stopStats?.();
        this.stopPad = this.stopStats = null;
        this.pc?.close();
        this.pc = this.socket = this.hello = null;
        if (hosting) this.copy.disabled = true;
        else {
            show(null);
            byId('pad').hidden = true;
            byId('stats').textContent = '';
        }
    }

    stop() {
        clearTimeout(this.retry);
        this.socket?.close();
        this.reset();
    }
}

function monitor(pc) {
    let previous;
    const timer = setInterval(async () => {
        const stats = await pc.getStats();
        if (pc.connectionState !== 'connected') return;
        for (const stat of stats.values()) {
            if (stat.type !== 'inbound-rtp' || stat.kind !== 'video') continue;
            if (previous && stat.timestamp > previous.timestamp) {
                const mbps = (stat.bytesReceived - previous.bytesReceived) * 0.008 / (stat.timestamp - previous.timestamp);
                byId('stats').textContent = [stat.frameHeight + 'p', (stat.framesPerSecond ?? 0) + ' fps',
                    mbps.toFixed(1) + ' Mbps'].join('  ·  ');
            }
            previous = stat;
        }
    }, 2000);
    return () => clearInterval(timer);
}

if (key) {
    history.replaceState(null, '', '/');
    byId('role').textContent = hosting ? 'Host  /  Player 1' : 'Guest  /  Player ' + role;
    byId('title').textContent = hosting ? 'Host a session' : 'Join the party';
    byId('hint').textContent = hosting
        ? 'Share only the game window. Send one private invite to each friend, then return to the game.'
        : 'Use a standard gamepad. Keep this tab focused while playing. Press START to take over exploration.';
    byId('settings').hidden = !hosting;
    action.hidden = false;
    action.onclick = () => links.size ? closeSession() : start();
    closeSession();
    window.addEventListener('pagehide', () => closeSession());
}

byId('sound').onclick = () => {
    feed.muted = !feed.muted;
    byId('sound').textContent = feed.muted ? 'Unmute' : 'Mute';
    feed.play();
};
byId('full').onclick = () => feed.requestFullscreen();
