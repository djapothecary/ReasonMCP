/******/ (() => { // webpackBootstrap
/******/ 	"use strict";
/******/ 	var __webpack_modules__ = ([
/* 0 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.activate = activate;
exports.deactivate = deactivate;
const vscode = __importStar(__webpack_require__(1));
const serverStartup_1 = __webpack_require__(2);
const reason_1 = __webpack_require__(7);
const bella_1 = __webpack_require__(12);
const mozzie_1 = __webpack_require__(13);
const browseExternalContextExtension_1 = __webpack_require__(14);
const sharedState_1 = __webpack_require__(11);
const esper_1 = __webpack_require__(15);
const tank_1 = __webpack_require__(16);
const glados_1 = __webpack_require__(17);
const dozer_1 = __webpack_require__(18);
const seraph_1 = __webpack_require__(19);
async function activate(context) {
    //  1.  Connect to the C# server, starting it in the background if needed
    (0, serverStartup_1.registerServer)(context);
    console.log('ReasonMCP Extension Suite is now active!');
    let pendingExternalPaths = [];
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
            sharedState_1.ExternalContextState.addPath(selectedPath);
            //  UX Hack: Paste the 'selectedPath' into the text box for the user
            const originalClipboard = await vscode.env.clipboard.readText(); // Save their current clipboard
            await vscode.env.clipboard.writeText(selectedPath); // Put the path in
            await vscode.commands.executeCommand("editor.action.clipboardPasteAction"); // Paste it
            await vscode.env.clipboard.writeText(originalClipboard); // Restore their clipboard
            // Provide visual feedback inside the editor since we can't force a badge into the text box
            vscode.window.showInformationMessage(`📎 Attached external context: ${selectedPath}`);
        }
    });
    //  1. Register your file-browsing tool class via the language model namespace
    context.subscriptions.push(vscode.lm.registerTool('browseExternalContext', new browseExternalContextExtension_1.BrowseExternalContextTool()));
    context.subscriptions.push(browseExternalContext);
    //  Bootstrap the agents
    (0, reason_1.registerReasonParticipant)(context);
    (0, bella_1.registerBellaParticipant)(context);
    (0, mozzie_1.registerMozzieParticipant)(context);
    (0, esper_1.registerEsperParticipant)(context);
    (0, tank_1.registerTankParticipant)(context);
    (0, glados_1.registerGladosParticipant)(context);
    (0, dozer_1.registerDozerParticipant)(context);
    (0, seraph_1.registerSeraphParticipant)(context);
}
async function deactivate() {
    //  Allow VS Code to handle cleanup automatically via context.
    //  That includes stopping the C# server if this window started it.
}


/***/ }),
/* 1 */
/***/ ((module) => {

module.exports = require("vscode");

/***/ }),
/* 2 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.registerServer = registerServer;
const vscode = __importStar(__webpack_require__(1));
const serverProcess_1 = __webpack_require__(3);
const chooseServer = 'Choose Server File';
const showLog = 'Show Log';
const server = new serverProcess_1.ServerProcess();
let output;
function registerServer(context) {
    output = vscode.window.createOutputChannel('ReasonMCP Server');
    context.subscriptions.push(output, { dispose: () => server.stop() }, vscode.commands.registerCommand('reason-vscode.startServer', async () => {
        if (await startServer()) {
            vscode.window.showInformationMessage('The ReasonMCP server is running.');
        }
    }));
    //  Do not make the chat participants wait for the server
    void startServer();
}
async function startServer() {
    const result = await server.start({
        serverPath: vscode.workspace.getConfiguration('reasonmcp').get('serverPath', ''),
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
async function chooseServerFile() {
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


/***/ }),
/* 3 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.ServerProcess = exports.serverAddress = void 0;
exports.getServerState = getServerState;
const child_process_1 = __webpack_require__(4);
const fs = __importStar(__webpack_require__(5));
const path = __importStar(__webpack_require__(6));
//  Nothing here may import 'vscode': the tests run in plain Node
exports.serverAddress = 'http://127.0.0.1:5000';
/** Asks whatever is listening whether it is ReasonMCP */
async function getServerState(address = exports.serverAddress) {
    let response;
    try {
        response = await fetch(`${address}/health`, { signal: AbortSignal.timeout(2000) });
    }
    catch (error) {
        //  A timeout means something accepted the connection but did not answer
        return error instanceof Error && error.name === 'TimeoutError' ? 'other' : 'offline';
    }
    try {
        const health = await response.json();
        return response.ok && String(health?.server ?? '').startsWith('ReasonMCP') ? 'online' : 'other';
    }
    catch {
        return 'other';
    }
}
/**
 * Connects to the ReasonMCP server, starting it only when it is not running yet.
 * Only a server started here is ever stopped here.
 */
class ServerProcess {
    child;
    starting;
    /** Calls made while a start is in progress share its result */
    start(options) {
        this.starting ??= this.startOnce(options).finally(() => this.starting = undefined);
        return this.starting;
    }
    stop() {
        this.child?.kill();
        this.child = undefined;
    }
    async startOnce(options) {
        const address = options.address ?? exports.serverAddress;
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
        let problem;
        let child;
        try {
            child = (0, child_process_1.spawn)(serverPath, options.args ?? [], { cwd: path.dirname(serverPath), windowsHide: true });
        }
        catch (error) {
            //  Windows refuses a file that is not a program right here, without an 'error' event
            return failed(`'${serverPath}' could not be started: ${error.message}`, true);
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
exports.ServerProcess = ServerProcess;
function failed(message, needsPath = false) {
    return { status: 'failed', message, needsPath };
}


/***/ }),
/* 4 */
/***/ ((module) => {

module.exports = require("child_process");

/***/ }),
/* 5 */
/***/ ((module) => {

module.exports = require("fs");

/***/ }),
/* 6 */
/***/ ((module) => {

module.exports = require("path");

/***/ }),
/* 7 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.registerReasonParticipant = registerReasonParticipant;
const vscode = __importStar(__webpack_require__(1));
const crypto = __importStar(__webpack_require__(8));
const agentDispatcher_1 = __webpack_require__(9);
function registerReasonParticipant(context) {
    console.log(('ReasonMCP client extension is now active!'));
    let activeSessionId = crypto.randomUUID();
    //	This output provides the VSCode "pop-up" window
    // vscode.window.showInformationMessage('ReasonMCP client extension is now active!');
    //	1.	Create the Chat Participant using the ID from package.json
    const reasonParticipant = vscode.chat.createChatParticipant('reasonmcp.chat', async (request, context, response, token) => {
        if (context.history.length === 0) {
            activeSessionId = crypto.randomUUID();
        }
        //  Handle empty prompt instructions
        if (request.prompt === "") {
            response.markdown(`What are we building today, Apoth?`);
            return;
        }
        //	2.	UI Feedback: Shows a progress indicator
        response.progress('Reason is thinking ...');
        try {
            //  one 'line' to handle all the payload assembly
            //  and API communication
            const answer = await (0, agentDispatcher_1.dispatchToAgentAsync)(request, context, activeSessionId, 'reason', 'http://127.0.0.1:5000/api/v1/chat');
            response.markdown(answer);
        }
        catch (error) {
            response.markdown(`**Architectural Failure:** Unable to reach Reason backend. Is Kestrel running on Port 5000? \n\nError: ${error.message}`);
        }
    });
    //	Register it to the extension context
    context.subscriptions.push(reasonParticipant);
}


/***/ }),
/* 8 */
/***/ ((module) => {

module.exports = require("crypto");

/***/ }),
/* 9 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.dispatchToAgentAsync = dispatchToAgentAsync;
const vscode = __importStar(__webpack_require__(1));
const util_1 = __webpack_require__(10);
const sharedState_1 = __webpack_require__(11);
async function dispatchToAgentAsync(request, context, sessionId, agentId, apiUrl) {
    //  1.  Parse Chat History
    const historyPayload = [];
    for (const turn of context.history) {
        if (turn instanceof vscode.ChatRequestTurn) {
            historyPayload.push({
                role: 'user',
                content: turn.prompt
            });
        }
        else if (turn instanceof vscode.ChatResponseTurn) {
            const responseText = turn.response.map(part => {
                if (part instanceof vscode.ChatResponseMarkdownPart) {
                    return part.value.value;
                }
                return '';
            }).join('');
            historyPayload.push({
                role: 'assistant',
                content: responseText
            });
        }
    }
    //  2.  Process Standard VS Code File References
    const attachedFiles = [];
    for (const reference of request.references) {
        let fileUri;
        if (reference.value instanceof vscode.Uri) {
            fileUri = reference.value;
        }
        else if (reference.value instanceof vscode.Location) {
            fileUri = reference.value.uri;
        }
        if (fileUri) {
            try {
                const fileData = await vscode.workspace.fs.readFile(fileUri);
                const fileContent = new util_1.TextDecoder('utf-8').decode(fileData);
                const fileName = fileUri.path.split('/').pop() || "UnknownFile.txt";
                const fsPath = fileUri.fsPath;
                attachedFiles.push({
                    fileName,
                    fsPath,
                    content: fileContent
                });
            }
            catch (err) {
                console.error(`Failed to read attached file ${fileUri.path}`, err);
            }
        }
    }
    //  3.  Consume External Paths (the custom extension)
    const externallyAttachedFiles = sharedState_1.ExternalContextState.consumePaths();
    //  4.  Build the final flat payload
    const payload = {
        sessionId: sessionId,
        agentId: agentId,
        role: 'user',
        prompt: request.prompt,
        history: historyPayload,
        attachedPaths: externallyAttachedFiles,
        attachments: attachedFiles
    };
    console.log(`[TS PAYLOAD OUT to ${agentId}]: ` + JSON.stringify(payload, null, 2));
    //  5.  Execute the fetch to C#
    const res = await fetch(apiUrl, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
    });
    if (!res.ok) {
        throw new Error(`C# Backend returned Http ${res.status}`);
    }
    const data = await res.json();
    return data.response || "No response received from backend.";
}


/***/ }),
/* 10 */
/***/ ((module) => {

module.exports = require("util");

/***/ }),
/* 11 */
/***/ ((__unused_webpack_module, exports) => {


Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.ExternalContextState = void 0;
exports.ExternalContextState = {
    pendingPaths: [],
    addPath: (path) => {
        if (!exports.ExternalContextState.pendingPaths.includes(path)) {
            exports.ExternalContextState.pendingPaths.push(path);
        }
    },
    consumePaths: () => {
        const paths = [...exports.ExternalContextState.pendingPaths];
        exports.ExternalContextState.pendingPaths = []; //  Clear the path(s) after reading
        return paths;
    }
};


/***/ }),
/* 12 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.registerBellaParticipant = registerBellaParticipant;
const vscode = __importStar(__webpack_require__(1));
const crypto = __importStar(__webpack_require__(8));
const agentDispatcher_1 = __webpack_require__(9);
function registerBellaParticipant(context) {
    console.log('Bella is back from chasing squirrels');
    //	1.	Hold the active session ID in memory on the client
    let activeSessionId = crypto.randomUUID();
    const bellaParticipant = vscode.chat.createChatParticipant('bella.chat', async (request, context, response, token) => {
        //  Handle sessions resets
        if (context.history.length === 0) {
            activeSessionId = crypto.randomUUID();
        }
        //  Handle empty prompt instructions
        if (request.prompt === "") {
            response.markdown(`*barks* Woof! I'm ready to fetch anything!`);
            return;
        }
        response.progress('Bella is sniffing for answers...');
        try {
            //  one 'line' to handle all the payload assembly
            //  and API communication
            const answer = await (0, agentDispatcher_1.dispatchToAgentAsync)(request, context, activeSessionId, 'bella', 'http://127.0.0.1:5000/api/v1/chat');
            response.markdown(answer);
        }
        catch (error) {
            response.markdown(`*whimpers* Woof! I couldn't find the backend ... \n\nError: ${error.message}`);
        }
    });
    // Give Bella a custom icon if you want!
    // bellaParticipant.iconPath = vscode.Uri.joinPath(context.extensionUri, 'images', 'dog.png');
    context.subscriptions.push(bellaParticipant);
}


/***/ }),
/* 13 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.registerMozzieParticipant = registerMozzieParticipant;
const vscode = __importStar(__webpack_require__(1));
const crypto = __importStar(__webpack_require__(8));
const agentDispatcher_1 = __webpack_require__(9);
function registerMozzieParticipant(context) {
    console.log('Mozzie is now avaialble');
    let activeSessionId = crypto.randomUUID();
    const mozzieParticipant = vscode.chat.createChatParticipant('mozzie.chat', async (request, context, response, token) => {
        //  Handle session resets
        if (context.history.length === 0) {
            activeSessionId = crypto.randomUUID();
        }
        if (request.prompt === "") {
            response.markdown(`No prompt was provided. Please provide one of the following options:
                    1. **[Codebase Scan]** This will trigger indexing of the entire codebase.
                    2. **[Documents Scan]** This will trigger indexing of the Documents directories.
                    3. **[Reference Scan]** This will trigger indexing of the References directories.
                    4. **[Attached File]** This will trigger the indexing of a specific attached file.
                    5. Provide a message to chat with Mozzie.

                    --- or ---

                    👉 **[Click Here to Browse an External File/Folder Layout](command:browseExternalContext)**`);
            return; // Exit early so it doesn't fire an empty fetch request
        }
        response.progress('Mozzie is sorting papers...');
        try {
            //  one 'line' to handle all the payload assembly
            //  and API communication
            const answer = await (0, agentDispatcher_1.dispatchToAgentAsync)(request, context, activeSessionId, 'mozzie', 'http://127.0.0.1:5000/api/v1/workspace/queue/scan');
            response.markdown(answer);
        }
        catch (error) {
            response.markdown(`*
                    Mozzie couldn't find and enrichment files to fence ... Error ${error.message}`);
        }
    });
    context.subscriptions.push(mozzieParticipant);
}


/***/ }),
/* 14 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.BrowseExternalContextTool = void 0;
const vscode = __importStar(__webpack_require__(1));
// Global state tracker for paths captured via the UI tool during this session turn
let pendingExternalPaths = [];
// Define the tool class matching the LanguageModelTool interface
class BrowseExternalContextTool {
    async invoke(options, _token) {
        // Trigger the native OS file picker
        const fileUris = await vscode.window.showOpenDialog({
            canSelectFiles: true,
            canSelectFolders: true,
            canSelectMany: false,
            openLabel: 'Attach to ReasonMCP',
            defaultUri: vscode.Uri.file('C:\\Source')
        });
        if (!fileUris || fileUris.length === 0) {
            // FIX: Return the LanguageModelToolResult object directly
            return new vscode.LanguageModelToolResult([
                new vscode.LanguageModelTextPart('No directory selected.')
            ]);
        }
        const selectedPath = fileUris[0].fsPath;
        // Track the path to bundle into your final C# fetch payload
        pendingExternalPaths.push(selectedPath);
        // FIX: Return the LanguageModelToolResult object directly
        // The framework processes TextParts to display them elegantly in the UI row
        return new vscode.LanguageModelToolResult([
            new vscode.LanguageModelTextPart(`Successfully attached: ${selectedPath}`)
        ]);
    }
}
exports.BrowseExternalContextTool = BrowseExternalContextTool;


/***/ }),
/* 15 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.registerEsperParticipant = registerEsperParticipant;
const vscode = __importStar(__webpack_require__(1));
const crypto = __importStar(__webpack_require__(8));
const agentDispatcher_1 = __webpack_require__(9);
function registerEsperParticipant(context) {
    console.log('Esper is now available');
    let activeSessionId = crypto.randomUUID();
    const esperParticipant = vscode.chat.createChatParticipant('esper.chat', async (request, context, response, token) => {
        //  Handle sessions resets
        if (context.history.length === 0) {
            activeSessionId = crypto.randomUUID();
        }
        //  Handle empty prompt instructions
        if (request.prompt === "") {
            response.markdown(`What do you need me to enhance, Apoth?`);
            return;
        }
        response.progress('Esper is extracting context...');
        try {
            //  one 'line' to handle all the payload assembly
            //  and API communication
            const answer = await (0, agentDispatcher_1.dispatchToAgentAsync)(request, context, activeSessionId, 'esper', 'http://127.0.0.1:5000/api/v1/external/scan');
            response.markdown(answer);
        }
        catch (error) {
            //  Agent-specific error message
            response.markdown(`[System Error]: Esper failed to extract the payload.  Details: ${error.message}`);
        }
    });
    context.subscriptions.push(esperParticipant);
}


/***/ }),
/* 16 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.registerTankParticipant = registerTankParticipant;
const vscode = __importStar(__webpack_require__(1));
const crypto = __importStar(__webpack_require__(8));
const agentDispatcher_1 = __webpack_require__(9);
function registerTankParticipant(context) {
    console.log('Tank is now available');
    let activeSessionId = crypto.randomUUID();
    const tankParticipant = vscode.chat.createChatParticipant('tank.chat', async (request, context, response, token) => {
        //  Handle session resets
        if (context.history.length === 0) {
            activeSessionId = crypto.randomUUID();
        }
        if (request.prompt === "") {
            response.markdown(`Tank is ready to load a Playbook...`);
            return;
        }
        response.progress('Tank is patching in... loading playbook...');
        try {
            const answer = await (0, agentDispatcher_1.dispatchToAgentAsync)(request, context, activeSessionId, 'tank', 'http://127.0.0.1:5000/api/v1/playbook/load');
            response.markdown(answer);
        }
        catch (error) {
            response.markdown(`*
                    Tank couldn't patch in ... Error ${error.message}`);
        }
    });
    context.subscriptions.push(tankParticipant);
}


/***/ }),
/* 17 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.registerGladosParticipant = registerGladosParticipant;
const vscode = __importStar(__webpack_require__(1));
const crypto = __importStar(__webpack_require__(8));
const agentDispatcher_1 = __webpack_require__(9);
function registerGladosParticipant(context) {
    console.log('GLaDOS is now available');
    let activeSessionId = crypto.randomUUID();
    const gladosParticipant = vscode.chat.createChatParticipant('glados.chat', async (request, context, response, token) => {
        //  Handle session resets
        if (context.history.length === 0) {
            activeSessionId = crypto.randomUUID();
        }
        if (request.prompt === "") {
            response.markdown(`GLaDOS is for requirement...`);
            return;
        }
        response.progress('GLaDOS is running the prompt through Playbook Portals...');
        try {
            const answer = await (0, agentDispatcher_1.dispatchToAgentAsync)(request, context, activeSessionId, 'glados', 'http://127.0.0.1:5000/api/v1/playbook/create');
            response.markdown(answer);
        }
        catch (error) {
            response.markdown(`*
                    Are you even trying?
                    The Cake is a lie.
                    Error ${error.message}`);
        }
    });
    context.subscriptions.push(gladosParticipant);
}


/***/ }),
/* 18 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.registerDozerParticipant = registerDozerParticipant;
const vscode = __importStar(__webpack_require__(1));
const crypto = __importStar(__webpack_require__(8));
const agentDispatcher_1 = __webpack_require__(9);
function registerDozerParticipant(context) {
    console.log('Dozer is now available');
    //  1.  Hold the active session ID in memory on the client
    let activeSessionId = crypto.randomUUID();
    const dozerParticipant = vscode.chat.createChatParticipant('dozer.chat', async (request, context, response) => {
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
            const answer = await (0, agentDispatcher_1.dispatchToAgentAsync)(request, context, activeSessionId, 'dozer', 'http://127.0.0.1:5000/api/v1/chat');
            response.markdown(answer);
        }
        catch (error) {
            response.markdown(`Dozer could not finish. Is the ReasonMCP server running? \n\nError: ${error.message}`);
        }
    });
    context.subscriptions.push(dozerParticipant);
}


/***/ }),
/* 19 */
/***/ (function(__unused_webpack_module, exports, __webpack_require__) {


var __createBinding = (this && this.__createBinding) || (Object.create ? (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    var desc = Object.getOwnPropertyDescriptor(m, k);
    if (!desc || ("get" in desc ? !m.__esModule : desc.writable || desc.configurable)) {
      desc = { enumerable: true, get: function() { return m[k]; } };
    }
    Object.defineProperty(o, k2, desc);
}) : (function(o, m, k, k2) {
    if (k2 === undefined) k2 = k;
    o[k2] = m[k];
}));
var __setModuleDefault = (this && this.__setModuleDefault) || (Object.create ? (function(o, v) {
    Object.defineProperty(o, "default", { enumerable: true, value: v });
}) : function(o, v) {
    o["default"] = v;
});
var __importStar = (this && this.__importStar) || (function () {
    var ownKeys = function(o) {
        ownKeys = Object.getOwnPropertyNames || function (o) {
            var ar = [];
            for (var k in o) if (Object.prototype.hasOwnProperty.call(o, k)) ar[ar.length] = k;
            return ar;
        };
        return ownKeys(o);
    };
    return function (mod) {
        if (mod && mod.__esModule) return mod;
        var result = {};
        if (mod != null) for (var k = ownKeys(mod), i = 0; i < k.length; i++) if (k[i] !== "default") __createBinding(result, mod, k[i]);
        __setModuleDefault(result, mod);
        return result;
    };
})();
Object.defineProperty(exports, "__esModule", ({ value: true }));
exports.registerSeraphParticipant = registerSeraphParticipant;
const vscode = __importStar(__webpack_require__(1));
const crypto = __importStar(__webpack_require__(8));
const agentDispatcher_1 = __webpack_require__(9);
function registerSeraphParticipant(context) {
    console.log('Seraph is now available');
    //  1.  Hold the active session ID in memory on the client
    let activeSessionId = crypto.randomUUID();
    const seraphParticipant = vscode.chat.createChatParticipant('seraph.chat', async (request, context, response) => {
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
            const answer = await (0, agentDispatcher_1.dispatchToAgentAsync)(request, context, activeSessionId, 'seraph', 'http://127.0.0.1:5000/api/v1/chat');
            response.markdown(answer);
        }
        catch (error) {
            response.markdown(`Seraph could not finish. Is the ReasonMCP server running? \n\nError: ${error.message}`);
        }
    });
    context.subscriptions.push(seraphParticipant);
}


/***/ })
/******/ 	]);
/************************************************************************/
/******/ 	// The module cache
/******/ 	const __webpack_module_cache__ = {};
/******/ 	
/******/ 	// The require function
/******/ 	function __webpack_require__(moduleId) {
/******/ 		// Check if module is in cache
/******/ 		const cachedModule = __webpack_module_cache__[moduleId];
/******/ 		if (cachedModule !== undefined) {
/******/ 			return cachedModule.exports;
/******/ 		}
/******/ 		// Create a new module (and put it into the cache)
/******/ 		const module = __webpack_module_cache__[moduleId] = {
/******/ 			// no module.id needed
/******/ 			// no module.loaded needed
/******/ 			exports: {}
/******/ 		};
/******/ 	
/******/ 		// Execute the module function
/******/ 		__webpack_modules__[moduleId].call(module.exports, module, module.exports, __webpack_require__);
/******/ 	
/******/ 		// Return the exports of the module
/******/ 		return module.exports;
/******/ 	}
/******/ 	
/************************************************************************/
/******/ 	
/******/ 	// startup
/******/ 	// Load entry module and return exports
/******/ 	// This entry module is referenced by other modules so it can't be inlined
/******/ 	let __webpack_exports__ = __webpack_require__(0);
/******/ 	module.exports = __webpack_exports__;
/******/ 	
/******/ })()
;
//# sourceMappingURL=extension.js.map