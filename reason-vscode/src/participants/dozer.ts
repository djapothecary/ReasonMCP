import * as vscode from 'vscode';
import * as crypto from 'crypto';
import { dispatchToAgentAsync } from '../components/agentDispatcher';

export function registerDozerParticipant(context: vscode.ExtensionContext) {
    console.log('Dozer is now available');

    //  1.  Hold the active session ID in memory on the client
    let activeSessionId = crypto.randomUUID();

    const dozerParticipant = vscode.chat.createChatParticipant(
        'dozer.chat',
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
                response.markdown(`Which tests do you want run?`);
                return;
            }

            response.progress('Dozer is checking the hull ...');

            try {
                const answer = await dispatchToAgentAsync(
                    request,
                    context,
                    activeSessionId,
                    'dozer',
                    'http://127.0.0.1:5000/api/v1/chat'
                );

                response.markdown(answer);
            } catch (error: any) {
                response.markdown(`Dozer could not finish. Is the ReasonMCP server running? \n\nError: ${error.message}`);
            }
        }
    );

    context.subscriptions.push(dozerParticipant);
}
