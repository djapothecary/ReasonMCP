using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Interfaces;

namespace ReasonMCP.Core.Services
{
    public class FileSystemSecurityService : IFileSystemSecurityService
    {
        private readonly IAgentProfileService _agentProfileService;
        private readonly IOptionsMonitor<FileSystemSecuritySettings> _settings;
        private readonly IOptionsMonitor<ChatSettings> _agentChatSettings;

        public FileSystemSecurityService(
            IAgentProfileService agentProfileService,
            IOptionsMonitor<FileSystemSecuritySettings> settings,
            IOptionsMonitor<ChatSettings> agentChatSettings
        )
        {
            _agentProfileService = agentProfileService;
            _settings = settings;
            _agentChatSettings = agentChatSettings;
        }

        public bool IsPathAllowed(string requestedPath)
        {
            //  An empty/missing list in JSON binds to null: treat it as "nothing allowed"
            var allowedRoots = _settings.CurrentValue.AllowedRootDirectories ?? [];

            //  1.  Resolve any "sneaky" directories (e.g. C:\Source\...\Windows\System32)
            string fullPath = Path.GetFullPath(requestedPath);

            //  2.  Ensure it starts with one of the allowed roots
            return allowedRoots.Any(
                root => fullPath.StartsWith(
                    root,
                    StringComparison.OrdinalIgnoreCase
                )
            );
        }

        public async Task<bool> IsAgentAllowedForWriteHereAsync(
            string agentId,
            string absolutePath
        )
        {
            //  1.  Unknown agents (including external MCP callers) have no sandbox: deny
            if (string.IsNullOrWhiteSpace(agentId)
                || !_agentChatSettings.CurrentValue.Agents.TryGetValue(agentId, out var agentSettings))
            {
                return false;
            }

            //  Get the Agent Profile
            var agentProfile = await _agentProfileService.LoadAgentProfileAsync(
                    agentSettings.AgentProfilePath
                );

            //  2. Get the Allowed Working Directories from the Agent Profile
            //  An empty YAML key ("AllowedWorkingDirectories:") deserializes to null
            var allowedWorkingDirectories = agentProfile
                .Permissions?
                .AllowedWorkingDirectories ?? [];

            //  3.  Get the full system path incase the agent tries to be sneaky
            // Check the path against allowed directories with out using any concatonation
            var fullPath = Path.GetFullPath(absolutePath);

            return allowedWorkingDirectories.Any(
                workingDirs => fullPath.StartsWith(
                    workingDirs,
                    StringComparison.OrdinalIgnoreCase
                )
            );
        }
    }
}