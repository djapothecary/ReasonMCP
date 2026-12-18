
# Reason MCP 🧠

**A high-performance, locally-hosted Model Context Protocol (MCP) server built in C# and .NET**

## 📖 The Story of "Reason"

In Neal Stephenson’s foundational cyberpunk novel *Snow Crash*, the protagonists are given an experimental, nuclear-powered, water-cooled gatling gun. Printed on the side of the weapon is the Latin phrase *Ultima Ratio Regum*—"The Last Argument of Kings." When diplomacy, hacking, and standard negotiations fail, the characters simply say: *"Let's listen to Reason."*

In the modern software engineering landscape, we are currently living through an AI hype cycle dominated by "vibe-coding." Developers are rushing brittle, unarchitected prototypes to production, relying on non-deterministic LLMs to write logic they don't fully understand.

I operate my career as the **"Adult in the Room"**. I believe that AI is an incredible productivity multiplier, but it must be governed by strict, deterministic architectural boundaries, type safety, and enterprise rigor.

When your AI coding assistant starts hallucinating bad architecture or forgetting your codebase's design patterns, it needs to be constrained by hard data, local RAG pipelines, and strict rules. It is time to make the AI listen to *Reason*.

## 🛠️ What is Reason MCP?

While much of the current Model Context Protocol (MCP) ecosystem is heavily dominated by Python and Node.js/TypeScript reference implementations, **Reason MCP** brings the protocol to the robust, strongly-typed world of the modern Microsoft ecosystem.

It is an ASP.NET Core server that runs on your own machine. It indexes your code and documents into local SQLite vector databases, exposes them to AI tools over MCP, and hosts a set of agents that run on local [Ollama](https://ollama.com) models. No Azure subscription and no Python or Node.js backend.

### Key Features
* **Local models:** chat and embeddings both go to Ollama at `http://127.0.0.1:11434`.
* **Local vector RAG:** separate codebase, document and reference stores, using Microsoft Semantic Kernel and [sqlite-vec](https://github.com/asg017/sqlite-vec).
* **Code-aware chunking:** C# is split along its syntax tree with Roslyn; TypeScript, SQL, config and markup files have their own chunkers.
* **Recoverable ingestion:** a SQLite-backed queue with atomic claims, retry limits and recovery of work abandoned by a crash.
* **MCP over HTTP:** any MCP client that supports HTTP can call the search, file and skill tools.
* **Agents with limited tools:** each agent's YAML profile in [`.reason/agents`](.reason/agents) lists the tools it may use.

## 🧱 Project Layout

| Project | Purpose |
| --- | --- |
| `ReasonMCP.Server` | ASP.NET Core host: MCP endpoint, HTTP API and background workers |
| `ReasonMCP.Core` | Settings, data access, security and AI service registration |
| `ReasonMCP.Core.Tests` | Tests for the folder sandbox and settings files |
| `ReasonMCP.Enrichment` | Scanning, text extraction, chunking, embedding and the ingestion queue |
| `ReasonMCP.Enrichment.Tests` | Tests for the ingestion pipeline |
| `ReasonMCP.Agents` | Agents, their strategies and their tools |
| `ReasonMCP.Agents.Tests` | Tests for the agents |
| `ReasonMCP.Skills` | Tools for browsing a library of .NET skills |
| `ReasonMCP.Skills.Tests` | Tests for the skill library |
| `ReasonMCP.Console` | Console host |
| `reason-vscode` | VS Code extension (TypeScript, as VS Code requires) with chat participants for the agents |

## ⚙️ Tech Stack
* **Language:** C# on .NET 10
* **AI:** Microsoft Semantic Kernel, Microsoft.Extensions.AI, OllamaSharp
* **Protocol:** Model Context Protocol over HTTP
* **Data:** SQLite, sqlite-vec, Dapper

## 🚀 Getting Started

> **Beta.** Windows-only for now, because it loads the native `vec0.dll`.

### 1. Build and test
You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). The tests do not need Ollama.

```powershell
git clone -c core.longpaths=true https://github.com/djapothecary/ReasonMCP.git
cd ReasonMCP
dotnet build
dotnet test
```

### 2. Create your settings
```powershell
Copy-Item ReasonMCP.Core/SharedConfigurations.Templates ReasonMCP.Core/SharedConfigurations -Recurse
```

Your copy is ignored by git. The defaults scan nothing, only let tools list files inside the repository, and keep databases and chat history in `ReasonData` at the repository root. `{SettingsDir}` in a value stands for the settings folder.

To index your own files, set `Enabled` to `true` and add folders to `RootDirectories` in `codebaseScanSettings.json` or `documentScanSettings.json`. To let the file tools see other folders, add them to `fileSystemSecuritySettings.json`.

To let agents and MCP clients run tests, add folders to `TestDirectories` in `testingSettings.json`. Running tests runs any code in those projects, so only add folders you trust. The list is empty by default, which turns the test tools off.

To keep your settings somewhere else, set the `REASONMCP_SETTINGS_DIR` environment variable to that folder.

### 3. Run the server
```powershell
dotnet run --project ReasonMCP.Server
```

It listens on `http://127.0.0.1:5000`, and `http://127.0.0.1:5000/health` shows whether it is up. It has no authentication, so keep it bound to your own machine.

To stop it in an emergency, create any file in `ReasonData/EscapeHatch`.

### 4. Set up the models
The server starts without Ollama, but search, ingestion and agent chat need it. It asks Ollama for these models by name:

| Model | Used for |
| --- | --- |
| `nomic-embed-text:v1.5` | Embeddings (`ollama pull nomic-embed-text:v1.5`) |
| `Reason` | Agent chat |
| `Mnemosyne` | Conversation summaries |
| `Seraph` | Explaining review findings (optional) |

`Reason`, `Mnemosyne` and `Seraph` are custom names. Create them from a base model of your choice with [`ollama create`](https://docs.ollama.com/modelfile). `Reason` needs a model that supports tool calling.

### 5. Connect an MCP client
For VS Code, add this to `.vscode/mcp.json`:

```json
{
  "servers": {
    "ReasonMCPServer": {
      "type": "http",
      "url": "http://127.0.0.1:5000/"
    }
  }
}
```

### 6. Use the VS Code extension (optional)
The extension in `reason-vscode` adds the agents to VS Code chat. Publish the server, then build and install the extension:

```powershell
dotnet publish ReasonMCP.Server -c Release -r win-x64 -o C:\Tools\ReasonMCPServer
```
```powershell
cd reason-vscode; npm install; npx @vscode/vsce package; code --install-extension reason-vscode-0.0.5.vsix
```

Set `reasonmcp.serverPath` in VS Code to the published program, such as `C:\Tools\ReasonMCPServer\ReasonMCP.Server.exe`. The extension starts it when needed, unless a ReasonMCP server is already running. If it fails to start, see **ReasonMCP Server** in the Output panel, and use **ReasonMCP: Start Server** to try again.

A published server outside the repository needs `REASONMCP_SETTINGS_DIR` to find your settings.

## 🤝 Contributing
As a champion of Clean Architecture and "Adult in the Room" engineering, contributions, pull requests, and discussions regarding C# design patterns are highly encouraged.

## 📄 License
Licensed under the [Apache License 2.0](LICENSE). Bundled third-party content keeps its own license; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
