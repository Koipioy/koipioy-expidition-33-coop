const assert = require('node:assert/strict');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const { createInterface } = require('node:readline');
const { setTimeout: delay } = require('node:timers/promises');


async function until(check, timeout = 5000) {
    const deadline = performance.now() + timeout;
    while (!await check()) {
        assert.ok(performance.now() < deadline, 'Condition timed out: ' + check);
        await delay(20);
    }
}

async function startServer(t) {
    const port = process.env.TEST_PORT || '13333';
    const proc = spawn('dotnet', [
        '../RemotePlay/bin/Release/net10.0/RemotePlay.dll', '--simulate', '--port', port
    ], { cwd: __dirname, stdio: ['ignore', 'pipe', 'inherit'] });
    t.after(async () => {
        if (proc.exitCode === null && proc.signalCode === null) {
            proc.kill('SIGTERM');
            await once(proc, 'exit');
        }
    });

    const reports = [], times = [], errors = [];
    let url;
    createInterface({ input: proc.stdout }).on('line', line => {
        if (line.startsWith('Private host link')) url = line.split(' ').at(-1);
        else if (/^P[23] /.test(line)) {
            times.push(performance.now());
            reports.push(line);
        }
        else if (/fail:|exception/i.test(line)) errors.push(line);
    });
    await until(() => url, 10000);

    return { url, reports, times, errors };
}

module.exports = { startServer, until };
