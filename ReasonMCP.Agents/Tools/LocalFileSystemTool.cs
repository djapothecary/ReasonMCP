using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using ModelContextProtocol.Server;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Interfaces;
using ReasonMCP.Core.Records;

namespace ReasonMCP.Agents.Tools
{
    public class LocalFileSystemTool
    {
        private readonly ILocalFileSystemService _localFileSystemService;
        private readonly IOptionsMonitor<FileSystemSecuritySettings> _securitySettings;
        private readonly string _agentId;

        /// <summary>
        /// Used by the MCP server, which builds tool instances through DI.
        /// </summary>
        [ActivatorUtilitiesConstructor]
        public LocalFileSystemTool(
            ILocalFileSystemService localFileSystemService,
            IOptionsMonitor<FileSystemSecuritySettings> securitySettings
        ) : this(localFileSystemService, securitySettings, WriteFileTool.ExternalMcpClientAgentId)
        {
        }

        /// <summary>
        /// Used by <see cref="AgentToolRegistry"/>, which binds the tool to the calling agent.
        /// The agent id comes from the server, never from the LLM.
        /// </summary>
        public LocalFileSystemTool(
            ILocalFileSystemService localFileSystemService,
            IOptionsMonitor<FileSystemSecuritySettings> securitySettings,
            string agentId
        )
        {
            _localFileSystemService = localFileSystemService;
            _securitySettings = securitySettings;
            _agentId = agentId;
        }

        [McpServerTool(Name = "local_filesystem_tool")]
        [KernelFunction("local_filesystem_tool")]
        [Description("Lists all files and subdirectories within a given absolute directory path.")]
        public async Task<List<FileAttachmentRecord>> ListDirectoryAsync(
            [Description("""
                The absolute path of the directory to inspect (e.g. 'C:\\Source\\ReasonData')
                """)] string absolutePath,
            CancellationToken cancellationToken
        )
        {
            //  Read the live value so a config reload takes effect without a restart
            if (!_securitySettings.CurrentValue.Enabled)
            {
                return
                [
                    new FileAttachmentRecord(
                        string.Empty,
                        string.Empty,
                        absolutePath,
                        0,
                        "Local File System Scanning is not Enabled!",
                        true
                    )
                ];
            }

            return await _localFileSystemService.GenerateDirectoryListAsync(
                _agentId,
                absolutePath,
                cancellationToken
            );
        }
    }
}
