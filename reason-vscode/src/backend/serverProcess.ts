import { spawn, ChildProcess, ChildProcessWithoutNullStreams } from 'child_process';
import * as fs from 'fs';
import * as path from 'path';

//  Nothing here may import 'vscode': the tests run in plain Node

export const serverAddress = 'http://127.0.0.1:5000';

export type ServerState = 'offline' | 'online' | 'other';

export type StartResult =
    | { status: 'alreadyRunning' }
    | { status: 'started' }
    | { status: 'failed'; message: string; needsPath: boolean };

export interface StartOptions {
    /** Full path to the server program, from the user's settings */
    serverPath: string;
    /** Receives everything the server writes */
    log: (text: string) => void;
    address?: string;
    args?: string[];
    timeoutMs?: number;
}

/** Asks whatever is listening whether it is ReasonMCP */
export async function getServerState(address: string = serverAddress): Promise<ServerState> {
    let response: Response;
    try {
        response = await fetch(`${address}/health`, { signal: AbortSignal.timeout(2000) });
    } catch (error) {
        //  A timeout means something accepted the connection but did not answer
        return error instanceof Error && error.name === 'TimeoutError' ? 'other' : 'offline';
    }

    try {
        const health = await response.json() as { server?: unknown } | null;
        return response.ok && String(health?.server ?? '').startsWith('ReasonMCP') ? 'online' : 'other';
    } catch {
        return 'other';
    }
}

/**
 * Connects to the ReasonMCP server, starting it only when it is not running yet.
 * Only a server started here is ever stopped here.
 */
export class ServerProcess {
    private child: ChildProcess | undefined;
    private starting: Promise<StartResult> | undefined;

    /** Calls made while a start is in progress share its result */
    public start(options: StartOptions): Promise<StartResult> {
        this.starting ??= this.startOnce(options).finally(() => this.starting = undefined);
        return this.starting;
    }

    public stop(): void {
        this.child?.kill();
        this.child = undefined;
    }

    private async startOnce(options: StartOptions): Promise<StartResult> {
        const address = options.address ?? serverAddress;

        switch (await getServerState(address)) {
            case 'online':
                return { status: 'alreadyRunning' };
            case 'other':
                return failed(`Another program is using ${address}, or the ReasonMCP server there is not responding.`);
        }

        const serverPath = options.serverPath.trim();
        if (!serverPath) {
            return failed('The ReasonMCP server is not running, and its location is not set.', true);
        }
        if (!fs.statSync(serverPath, { throwIfNoEntry: false })?.isFile()) {
            return failed(`The ReasonMCP server was not found at '${serverPath}'.`, true);
        }

        //  A server from an earlier attempt that never came online
        this.stop();

        let problem: string | undefined;
        let child: ChildProcessWithoutNullStreams;
        try {
            child = spawn(serverPath, options.args ?? [], { cwd: path.dirname(serverPath), windowsHide: true });
        } catch (error) {
            //  Windows refuses a file that is not a program right here, without an 'error' event
            return failed(`'${serverPath}' could not be started: ${(error as Error).message}`, true);
        }
        this.child = child;

        child.stdout.setEncoding('utf8').on('data', options.log);
        child.stderr.setEncoding('utf8').on('data', options.log);
        child.on('error', error => problem ??= `The ReasonMCP server could not be started: ${error.message}`);
        child.on('exit', code => {
            problem ??= `The ReasonMCP server stopped while starting (exit code ${code}).`;
            options.log(`\nThe ReasonMCP server stopped (exit code ${code}).\n`);
            if (this.child === child) {
                this.child = undefined;
            }
        });

        const deadline = Date.now() + (options.timeoutMs ?? 60_000);
        while (!problem && Date.now() < deadline) {
            if (await getServerState(address) === 'online') {
                return { status: 'started' };
            }
            await new Promise(resolve => setTimeout(resolve, 250));
        }

        if (!problem) {
            this.stop();
        }
        return failed(problem ?? 'The ReasonMCP server started but did not respond in time.');
    }
}

function failed(message: string, needsPath = false): StartResult {
    return { status: 'failed', message, needsPath };
}
