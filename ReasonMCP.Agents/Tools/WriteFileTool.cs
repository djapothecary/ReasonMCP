using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.SemanticKernel;
using ModelContextProtocol.Server;
using ReasonMCP.Core.Interfaces;

namespace ReasonMCP.Agents.Tools
{
    public class WriteFileTool
    {
        /// <summary>
        /// Identity given to callers that reach this tool over MCP (not through a ReasonMCP agent).
        /// It has no entry in ChatSettings.Agents, so the write sandbox denies it by default.
        /// </summary>
        public const string ExternalMcpClientAgentId = "mcp-client";

        private readonly ILocalFileSystemService _localFileSystemService;
        private readonly string _agentId;

        /// <summary>
        /// Used by the MCP server, which builds tool instances through DI.
        /// </summary>
        [ActivatorUtilitiesConstructor]
        public WriteFileTool(
            ILocalFileSystemService localFileSystemService
        ) : this(localFileSystemService, ExternalMcpClientAgentId)
        {
        }

        /// <summary>
        /// Used by <see cref="AgentToolRegistry"/>, which binds the tool to the calling agent.
        /// </summary>
        public WriteFileTool(
            ILocalFileSystemService localFileSystemService,
            string agentId
        )
        {
            _localFileSystemService = localFileSystemService;
            _agentId = agentId;
        }

        [McpServerTool(Name = "write_file_tool")]
        [KernelFunction("write_file_tool")]
        [Description("Provides agents the ability to write files generated from context")]
        public async Task<string> WriteFileAsync(
            [Description("The absolute file path where the content should be written.")] string absolutePath,
            [Description("The complete string content to write into the file.")] string content,
            CancellationToken cancellationToken = default
        )
        {
            // The Tool simply acts as a trigger. The Service handles the security and I/O.
            return await _localFileSystemService.WriteFileAsync(
                _agentId,
                absolutePath,
                content,
                cancellationToken
            );
        }
    }
}
