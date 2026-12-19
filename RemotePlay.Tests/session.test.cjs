const test = require('node:test');
const assert = require('node:assert/strict');
const { setTimeout: delay } = require('node:timers/promises');
const { chromium } = require('playwright');
const { startServer, until } = require('./server.cjs');

test('one host, two browser guests and independent pads', { timeout: 60000 }, async t => {
    const { url, reports, errors } = await startServer(t);
    const browser = await chromium.launch({
        executablePath: process.env.CHROMIUM,
        args: ['--use-fake-device-for-media-stream', '--use-fake-ui-for-media-stream']
    });

    t.after(() => browser.close());

    async function open(link) {
        const page = await browser.newPage({ permissions: ['clipboard-read', 'clipboard-write'] });
        page.on('pageerror', e => errors.push(e.message));
        page.setDefaultTimeout(15000);
        await page.addInitScript(() => {
            // Synthetic screen source, but real WebRTC encoding, ICE, transport and decoding.
            navigator.mediaDevices.getDisplayMedia = options =>
                navigator.mediaDevices.getUserMedia({ ...options, audio: true });
            window.pad = {
                mapping: 'standard', connected: true, axes: [0, 0, 0, 0],
                buttons: Array.from({ length: 17 }, () => ({ pressed: false, value: 0 }))
            };
            navigator.getGamepads = () => [window.pad];
            window.sent = 0;
            const send = WebSocket.prototype.send;
            WebSocket.prototype.send = function (data) {
                if (ArrayBuffer.isView(data)) window.sent++;
                return send.call(this, data);
            };
        });
        await page.goto(link);
        await page.click('#action');
        return page;
    }

    const host = await open(url);
    await host.waitForFunction(() => !document.querySelector('#copy2').disabled);
    async function invite(player) {
        await host.click('#copy' + player);
        return host.evaluate(() => navigator.clipboard.readText());
    }
    const link2 = await invite(2);
    const link3 = await invite(3);
    const p2 = await open(link2);
    const p3 = await open(link3);
    async function live(page) {
        await page.waitForFunction(() => {
            const video = document.querySelector('#feed');
            return video.videoHeight && video.currentTime > 0 && video.srcObject.getAudioTracks().length
                && document.querySelector('#status').textContent === 'Live';
        });
    }
    await Promise.all([live(p2), live(p3)]);
    assert.deepEqual(reports, []);
    assert.equal(await p2.evaluate(() => window.sent), 0);
    await p2.evaluate(() => {
        window.pad.buttons[9].pressed = true; // START
        window.pad.axes = [1, -1, 0, 0];
    });
    await until(() => reports.length === 1);
    assert.match(reports[0], /^P2 .*Buttons = 16, .*LX = 32736, LY = 32736/);
    await p3.evaluate(() => {
        window.pad.buttons[0].pressed = true;
        window.pad.buttons[6].value = 0.5;
    });
    await until(() => reports.length === 2);
    assert.match(reports[1], /^P3 .*Buttons = 4096, LT = 128/);

    await delay(700);
    assert.equal(reports.length, 2, 'No duplicate driver submissions while held');
    const count = await p2.evaluate(() => window.sent);
    assert.ok(count > 1 && count < 12, 'Held reports are compact keepalives');

    await p2.evaluate(() => window.pad.connected = false);
    await until(() => reports.length === 3);
    assert.match(reports[2], /^P2 .*Buttons = 0, .*LX = 0, LY = 0/);
    await p2.evaluate(() => window.pad.connected = true);
    await until(() => reports.length === 4);
    await p2.close();
    await until(() => reports.length === 5);
    assert.match(reports[4], /^P2 .*Buttons = 0, .*LX = 0, LY = 0/);
    await host.waitForFunction(() => document.querySelector('#state2').textContent === 'Ready');
    const rejoined = await open(link2);
    await live(rejoined);
    assert.equal(await p3.textContent('#status'), 'Live');

    await host.click('#action');
    await until(() => reports.length === 6);
    assert.match(reports[5], /^P3 .*Buttons = 0, LT = 0/);
    assert.deepEqual(errors, []);
});
