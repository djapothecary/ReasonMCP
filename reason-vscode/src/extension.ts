import * as vscode from 'vscode';
import { registerServer } from './backend/serverStartup';
import { registerReasonParticipant } from './participants/reason';
import { registerBellaParticipant } from './participants/bella';
import { registerMozzieParticipant } from './participants/mozzie';
import { BrowseExternalContextTool } from './extensions/browseExternalContextExtension';
import { ExternalContextState } from './extensions/sharedState';
import { registerEsperParticipant } from './participants/esper';
import { registerTankParticipant } from './participants/tank';
import { registerGladosParticipant } from './participants/glados';
import { registerDozerParticipant } from './participants/dozer';
import { registerSeraphParticipant } from './participants/seraph';

export async function activate(context: vscode.ExtensionContext) {
    //  1.  Connect to the C# server, starting it in the background if needed
    registerServer(context);

    console.log('ReasonMCP Extension Suite is now active!');

    let pendingExternalPaths: string[] = [];

    let browseExternalContext = vscode.commands.registerCommand('browseAndAttachExternal', async () => {
        const fileUris = await vscode.window.showOpenDialog({
            canSelectFiles: true,
            canSelectFolders: true,
            canSelectMany: true,
            openLabel: 'Attach to ReasonMCP',
            defaultUri: vscode.Uri.file('C:\\Source')
        });

        if (fileUris && fileUris.length > 0) {
            const selectedPath = fileUris[0].fsPath;

            //  Save to the shared state for the C# backend payload
            ExternalContextState.addPath(selectedPath);

            //  UX Hack: Paste the 'selectedPath' into the text box for the user
            const originalClipboard = await vscode.env.clipboard.readText(); // Save their current clipboard
            await vscode.env.clipboard.writeText(selectedPath);              // Put the path in
            await vscode.commands.executeCommand("editor.action.clipboardPasteAction"); // Paste it
            await vscode.env.clipboard.writeText(originalClipboard);         // Restore their clipboard

            // Provide visual feedback inside the editor since we can't force a badge into the text box
            vscode.window.showInformationMessage(`📎 Attached external context: ${selectedPath}`);
        }
    });

    //  1. Register your file-browsing tool class via the language model namespace
    context.subscriptions.push(
        vscode.lm.registerTool(
            'browseExternalContext',
            new BrowseExternalContextTool()
        )
    );

    context.subscriptions.push(browseExternalContext);

    //  Bootstrap the agents
    registerReasonParticipant(context);
    registerBellaParticipant(context);
    registerMozzieParticipant(context);
    registerEsperParticipant(context);
    registerTankParticipant(context);
    registerGladosParticipant(context);
    registerDozerParticipant(context);
    registerSeraphParticipant(context);
}

export async function deactivate() {
    //  Allow VS Code to handle cleanup automatically via context.
    //  That includes stopping the C# server if this window started it.
}
