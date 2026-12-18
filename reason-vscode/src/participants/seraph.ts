import * as vscode from 'vscode';
import * as crypto from 'crypto';
import { dispatchToAgentAsync } from '../components/agentDispatcher';

export function registerSeraphParticipant(context: vscode.ExtensionContext) {
    console.log('Seraph is now available');

    //  1.  Hold the active session ID in memory on the client
    let activeSessionId = crypto.randomUUID();

    const seraphParticipant = vscode.chat.createChatParticipant(
        'seraph.chat',
        async (
            request: vscode.ChatRequest,
            context: vscode.ChatContext,
            response: vscode.ChatResponseStream
        ) => {

            //  Handle sessions resets
            if (context.history.length === 0) {
                activeSessionId = crypto.randomUUID();
            }

            //  Handle empty prompt instructions
            if (request.prompt === "") {
                response.markdown(`Attach a .cs file or paste some C#. Or say "review", and I will test the last answer from Reason.`);
                return;
            }

            response.progress('Seraph is testing the code ...');

            try {
                const answer = await dispatchToAgentAsync(
                    request,
                    context,
                    activeSessionId,
                    'seraph',
                    'http://127.0.0.1:5000/api/v1/chat'
                );

                response.markdown(answer);
            } catch (error: any) {
                response.markdown(`Seraph could not finish. Is the ReasonMCP server running? \n\nError: ${error.message}`);
            }
        }
    );

    context.subscriptions.push(seraphParticipant);
}
