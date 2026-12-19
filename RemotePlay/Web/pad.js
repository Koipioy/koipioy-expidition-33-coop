// Standard Gamepad API order -> XInput. Triggers have their own analog fields.
// Never forward the Guide button or arbitrary keyboard/mouse events.
const masks = [
    0x1000, 0x2000, 0x4000, 0x8000, 0x0100, 0x0200, 0, 0,
    0x0020, 0x0010, 0x0040, 0x0080, 0x0001, 0x0002, 0x0004, 0x0008
];

function axis(value) {
    // Ignore center drift and sub-pixel sensor noise. Keep full stick travel.
    return Math.abs(value) < 0.08 ? 0 : Math.round(value * 1023) * 32;
}

export function encode(pad, view) {
    let buttons = 0;
    for (let i = 0; i < masks.length; i++)
        if (pad.buttons[i].pressed) buttons |= masks[i];

    view.setUint16(0, buttons, true);
    view.setUint8(2, Math.round(pad.buttons[6].value * 255));
    view.setUint8(3, Math.round(pad.buttons[7].value * 255));
    view.setInt16(4, axis(pad.axes[0]), true);
    view.setInt16(6, axis(-pad.axes[1]), true);
    view.setInt16(8, axis(pad.axes[2]), true);
    view.setInt16(10, axis(-pad.axes[3]), true);
}

export function streamPad(socket, onConnection) {
    const report = new Uint32Array(3);
    const previous = new Uint32Array(3);
    const view = new DataView(report.buffer);
    let connected, lastSent = 0;

    function send(now) {
        const changed = report[0] !== previous[0] || report[1] !== previous[1] || report[2] !== previous[2];
        const held = report[0] | report[1] | report[2];
        if (!changed && (!held || now - lastSent < 125)) return;

        // Do not build an unbounded queue of old movement on a stalled link.
        if (socket.readyState !== WebSocket.OPEN || (held && socket.bufferedAmount >= 4 * report.byteLength))
            return;
        socket.send(report);
        previous.set(report);
        lastSent = now;
    }

    function neutral() {
        report.fill(0);
        send(performance.now());
    }

    function poll() {
        if (document.hidden || !document.hasFocus()) return;
        const pads = navigator.getGamepads();
        let pad;
        for (let i = 0; i < pads.length; i++) {
            if (pads[i]?.connected && pads[i].mapping === 'standard') {
                pad = pads[i];
                break;
            }
        }
        if (!!pad !== connected) {
            connected = !!pad;
            onConnection(connected);
        }
        if (!pad) return neutral();
        encode(pad, view);
        send(performance.now());
    }

    const timer = setInterval(poll, 8);
    window.addEventListener('blur', neutral);
    document.addEventListener('visibilitychange', neutral);
    return () => {
        clearInterval(timer);
        window.removeEventListener('blur', neutral);
        document.removeEventListener('visibilitychange', neutral);
        neutral();
    };
}
