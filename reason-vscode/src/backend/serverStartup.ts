import * as vscode from 'vscode';
import { ServerProcess } from './serverProcess';

const chooseServer = 'Choose Server File';
const showLog = 'Show Log';

const server = new ServerProcess();
let output: vscode.OutputChannel;

export function registerServer(context: vscode.ExtensionContext): void {
    output = vscode.window.createOutputChannel('ReasonMCP Server');

    context.subscriptions.push(
        output,
        { dispose: () => server.stop() },
        vscode.commands.registerCommand('reason-vscode.startServer', async () => {
            if (await startServer()) {
                vscode.window.showInformationMessage('The ReasonMCP server is running.');
            }
        })
    );

    //  Do not make the chat participants wait for the server
    void startServer();
}

async function startServer(): Promise<boolean> {
    const result = await server.start({
        serverPath: vscode.workspace.getConfiguration('reasonmcp').get<string>('serverPath', ''),
        log: text => output.append(text)
    });

    if (result.status !== 'failed') {
        output.appendLine(result.status === 'started'
            ? 'Started the ReasonMCP server.'
            : 'Connected to a ReasonMCP server that was already running.');
        return true;
    }

    output.appendLine(result.message);

    const choice = await vscode.window.showErrorMessage(result.message, result.needsPath ? chooseServer : showLog);
    if (choice === showLog) {
        output.show();
    }

    return choice === chooseServer && await chooseServerFile() && startServer();
}

async function chooseServerFile(): Promise<boolean> {
    const files = await vscode.window.showOpenDialog({
        title: 'Choose the ReasonMCP server program',
        openLabel: 'Use This Server',
        filters: process.platform === 'win32' ? { Programs: ['exe'] } : undefined
    });
    if (!files?.length) {
        return false;
    }

    await vscode.workspace.getConfiguration('reasonmcp')
        .update('serverPath', files[0].fsPath, vscode.ConfigurationTarget.Global);
    return true;
}
