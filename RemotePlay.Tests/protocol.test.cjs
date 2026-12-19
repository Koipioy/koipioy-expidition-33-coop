const test = require('node:test');
const assert = require('node:assert/strict');
const { once } = require('node:events');
const { setTimeout: delay } = require('node:timers/promises');
const WebSocket = require('ws');
const { startServer, until } = require('./server.cjs');

async function connect(link, player) {
    const { origin, hash } = new URL(link);
    const socket = new WebSocket(origin + '/seat/' + player, { origin });
    await once(socket, 'open');
    socket.send(hash.split('.')[1]);
    return socket;
}

async function join(link, player) {
    const socket = await connect(link, player);
    const [message] = await once(socket, 'message');
    return { socket, ...JSON.parse(message) };
}

test('private seats, report validation, timeouts and reconnects', { timeout: 15000 }, async t => {
    const { url, errors, reports, times } = await startServer(t);
    const { origin } = new URL(url);
    await assert.rejects(once(new WebSocket(origin + '/seat/2', { origin: 'https://other.invalid' }), 'open'), /403/);
    await assert.rejects(once(new WebSocket(origin + '/seat/1', { origin }), 'open'), /403/);

    const host = await join(url, 2);
    const wrong = await connect(host.invite, 3);
    assert.equal((await once(wrong, 'close'))[0], 4001);

    const guest = await join(host.invite, 2);
    const duplicate = await connect(host.invite, 2);
    assert.equal((await once(duplicate, 'close'))[0], 4003);

    // A fragmented valid report still produces just one device update.
    const held = Buffer.alloc(12);
    held.writeUInt16LE(0x1000);
    guest.socket.send(held.subarray(0, 4), { fin: false });
    guest.socket.send(held.subarray(4));
    await until(() => reports.length === 2);
    assert.match(reports[0], /^P2 .*Buttons = 4096/);
    assert.match(reports[1], /^P2 .*Buttons = 0/);
    assert.ok(times[1] - times[0] >= 400 && times[1] - times[0] < 900);

    const detached = once(host.socket, 'close');
    guest.socket.send(held);
    guest.socket.send(Buffer.from([0xff]));
    await detached;
    await until(() => reports.length === 4);
    assert.match(reports[3], /^P2 .*Buttons = 0/);
    const waiting = await connect(host.invite, 2);
    assert.equal((await once(waiting, 'close'))[0], 4002);

    for (const invalid of [Buffer.alloc(12, 0xff), Buffer.alloc(32769)]) {
        const next = await join(url, 2);
        const { socket } = await join(next.invite, 2);
        const closed = once(next.socket, 'close');
        socket.send(invalid);
        await closed;
    }
    assert.equal(reports.length, 4);
    assert.deepEqual(errors, []);
});

test('two active controllers at an 8 ms sampling interval', { timeout: 15000 }, async t => {
    const { url, errors, reports, times } = await startServer(t);
    const hosts = await Promise.all([2, 3].map(player => join(url, player)));
    const guests = await Promise.all(hosts.map((host, i) => join(host.invite, i + 2)));
    const starts = [[], []];
    const count = 250;
    const frame = Buffer.alloc(12);

    for (let i = 1; i <= count; i++) {
        frame.writeInt16LE(i, 4);
        for (let j = 0; j < 2; j++) {
            starts[j].push(performance.now());
            guests[j].socket.send(frame);
        }
        await delay(8);
    }

    await until(() => reports.length >= 2 * count);
    const seen = [0, 0];
    const samples = reports.slice(0, 2 * count).map((line, i) => {
        const [, player, axis] = line.match(/^P([23]) .*LX = (\d+),/);
        const slot = Number(player) - 2;
        assert.equal(Number(axis), ++seen[slot]);
        return times[i] - starts[slot][Number(axis) - 1];
    });
    assert.deepEqual(seen, [count, count]);
    samples.sort((a, b) => a - b);
    t.diagnostic('Loopback send to simulated driver log (ms), median ' +
        samples[count].toFixed(2) + ', p95 ' + samples[Math.floor(samples.length * 0.95)].toFixed(2));
    guests.forEach(g => g.socket.close());
    await until(() => reports.length === 2 * count + 2);
    await until(() => hosts.every(h => h.socket.readyState === WebSocket.CLOSED));
    assert.deepEqual(errors, []);
});
