const { test } = require('node:test');
const assert = require('node:assert/strict');

test('standard gamepad to little-endian XInput, excluding Guide', async () => {
    const { encode } = await import('../RemotePlay/Web/pad.js');
    const pad = {
        axes: [0.04, -0.04, -1, 1],
        buttons: Array.from({ length: 17 }, () => ({ pressed: false, value: 0 }))
    };
    const view = new DataView(new ArrayBuffer(12));
    const expected = [4096, 8192, 16384, 32768, 256, 512, 0, 0, 32, 16, 64, 128, 1, 2, 4, 8, 0];
    for (let i = 0; i < expected.length; i++) {
        pad.buttons[i].pressed = true;
        encode(pad, view);
        assert.equal(view.getUint16(0, true), expected[i], 'button ' + i);
        pad.buttons[i].pressed = false;
    }
    pad.buttons[6].value = 0.5;
    pad.buttons[7].value = 1;
    encode(pad, view);
    assert.equal(view.getUint8(2), 128);
    assert.equal(view.getUint8(3), 255);
    assert.equal(view.getInt32(4, true), 0); // center drift
    assert.equal(view.getInt16(8, true), -32736);
    assert.equal(view.getInt16(10, true), -32736);
});
