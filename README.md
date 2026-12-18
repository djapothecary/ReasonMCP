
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
| `ReasonMCP.Core.Tests` | Tests for the folder sandbox |
| `ReasonMCP.Enrichment` | Scanning, text extraction, chunking, embedding and the ingestion queue |
| `ReasonMCP.Enrichment.Tests` | Tests for the ingestion pipeline |
| `ReasonMCP.Agents` | Agents, their strategies and their tools |
| `ReasonMCP.Skills` | Tools for browsing a library of .NET skills |
| `ReasonMCP.Console` | Console host |
| `reason-vscode` | VS Code extension (TypeScript, as VS Code requires) with chat participants for the agents |

## ⚙️ Tech Stack
* **Language:** C# on .NET 10
* **AI:** Microsoft Semantic Kernel, Microsoft.Extensions.AI, OllamaSharp
* **Protocol:** Model Context Protocol over HTTP
* **Data:** SQLite, sqlite-vec, Dapper

## 🚀 Getting Started

> **Beta.** The code builds and its tests run from a fresh clone, but running the server still takes manual setup. It is Windows-only for now, because it loads the native `vec0.dll`.

### 1. Build and test
You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). The tests do not need Ollama.

```powershell
git clone -c core.longpaths=true https://github.com/djapothecary/ReasonMCP.git
cd ReasonMCP
dotnet build
dotnet test
```

### 2. Set up the models
The server asks Ollama for three models by name:

| Model | Used for |
| --- | --- |
| `nomic-embed-text:v1.5` | Embeddings (`ollama pull nomic-embed-text:v1.5`) |
| `Reason` | Agent chat |
| `Mnemosyne` | Conversation summaries |

`Reason` and `Mnemosyne` are custom names. Create them from a base model of your choice with [`ollama create`](https://docs.ollama.com/modelfile). `Reason` needs a model that supports tool calling.

### 3. Add the settings files
The server reads 12 JSON files from `C:\Source\ReasonMCP\ReasonMCP.Core\SharedConfigurations`. That path is currently fixed in [`Program.cs`](ReasonMCP.Server/Program.cs), and the files are not in the repository because they hold machine-specific paths. Each one has a root section named after a class in [`ReasonMCP.Core/Configurations`](ReasonMCP.Core/Configurations), which shows the available settings. For example, `fileSystemSecuritySettings.json`:

```json
{
  "FileSystemSecuritySettings": {
    "Enabled": true,
    "AllowedRootDirectories": [ "C:\\Source\\MyProject\\" ]
  }
}
```

### 4. Run the server
```powershell
dotnet run --project ReasonMCP.Server
```

It listens on `http://127.0.0.1:5000` and has no authentication, so keep it bound to your own machine.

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

## 🤝 Contributing
As a champion of Clean Architecture and "Adult in the Room" engineering, contributions, pull requests, and discussions regarding C# design patterns are highly encouraged.

## 📄 License
Licensed under the [Apache License 2.0](LICENSE). Bundled third-party content keeps its own license; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
