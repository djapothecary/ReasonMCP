import * as assert from 'assert';
import * as http from 'http';
import { AddressInfo } from 'net';
import * as path from 'path';
import { getServerState, ServerProcess, StartOptions, StartResult } from '../backend/serverProcess';

const health = JSON.stringify({ server: 'ReasonMCP Neural Terminal', status: 'Online' });

//  Stands in for the C# server: Node running a few lines of script
const fakeServer = (port: number) =>
    `console.log('hello from server'); require('http').createServer((q, r) => r.end('${health}')).listen(${port}, '127.0.0.1')`;

suite('Server process', () => {
    const listeners: http.Server[] = [];
    const servers: ServerProcess[] = [];
    let log = '';

    setup(() => log = '');
    teardown(() => {
        servers.splice(0).forEach(s => s.stop());
        listeners.splice(0).forEach(l => l.close());
    });

    async function listen(body: string): Promise<number> {
        const listener = http.createServer((_, response) => response.end(body));
        listeners.push(listener);
        await new Promise<void>(resolve => listener.listen(0, '127.0.0.1', resolve));
        return (listener.address() as AddressInfo).port;
    }

    async function freePort(): Promise<number> {
        const port = await listen('');
        await new Promise(resolve => listeners.pop()!.close(resolve));
        return port;
    }

    function start(port: number, options: Partial<StartOptions> = {}, server = new ServerProcess()): Promise<StartResult> {
        servers.push(server);
        return server.start({
            serverPath: process.execPath,
            address: `http://127.0.0.1:${port}`,
            log: text => log += text,
            timeoutMs: 10_000,
            ...options
        });
    }

    function assertFailed(result: StartResult, message: RegExp, needsPath: boolean): void {
        assert.ok(result.status === 'failed', result.status);
        assert.match(result.message, message);
        assert.strictEqual(result.needsPath, needsPath);
    }

    test('uses a server that is already running, even with no path set', async () => {
        assert.deepStrictEqual(await start(await listen(health), { serverPath: '' }), { status: 'alreadyRunning' });
    });

    test('does not mistake another program for the server', async () => {
        for (const body of ['<html>', 'null', '{"server":"Other"}']) {
            assertFailed(await start(await listen(body)), /Another program/, false);
        }
    });

    test('asks for a location when none is set or it is wrong', async () => {
        const port = await freePort();
        assertFailed(await start(port, { serverPath: ' ' }), /not set/, true);
        assertFailed(await start(port, { serverPath: path.join(__dirname, 'missing.exe') }), /not found at .*missing\.exe/, true);
        assertFailed(await start(port, { serverPath: __dirname }), /not found/, true);
    });

    test('starts the server, passes on its output, and stops it', async () => {
        const port = await freePort();
        const server = new ServerProcess();
        const options = { args: ['-e', fakeServer(port)] };

        const results = await Promise.all([start(port, options, server), start(port, options, server)]);

        assert.deepStrictEqual(results, [{ status: 'started' }, { status: 'started' }]);
        assert.strictEqual(log.match(/hello from server/g)?.length, 1);

        server.stop();
        const address = `http://127.0.0.1:${port}`;
        for (let i = 0; i < 50 && await getServerState(address) !== 'offline'; i++) {
            await new Promise(resolve => setTimeout(resolve, 100));
        }
        assert.strictEqual(await getServerState(address), 'offline');
    });

    test('reports a server that stops while starting', async () => {
        const result = await start(await freePort(), { args: ['-e', 'console.error("settings missing"); process.exit(3)'] });
        assertFailed(result, /exit code 3/, false);
        assert.match(log, /settings missing/);
    });

    test('reports a file that cannot be run', async () => {
        assertFailed(await start(await freePort(), { serverPath: __filename }), /could not be started/, true);
    });

    test('gives up on a server that never responds', async () => {
        const result = await start(await freePort(), { args: ['-e', 'setInterval(() => {}, 1000)'], timeoutMs: 600 });
        assertFailed(result, /did not respond in time/, false);
    });
});
