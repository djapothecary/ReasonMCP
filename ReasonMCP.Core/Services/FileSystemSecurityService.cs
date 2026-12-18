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

            return allowedRoots.Any(root => IsSameOrInside(root, requestedPath));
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

            return allowedWorkingDirectories.Any(directory => IsSameOrInside(directory, absolutePath));
        }

        /// <summary>
        /// True when <paramref name="requestedPath"/> is <paramref name="allowedDirectory"/> or inside it.
        /// A plain prefix check is not enough: "C:\Source\App" is also a prefix of "C:\Source\AppSecrets".
        /// Links are not followed, so a junction inside an allowed folder can still lead out of it.
        /// </summary>
        private static bool IsSameOrInside(string allowedDirectory, string requestedPath)
        {
            //  A blank or relative entry is a configuration mistake: grant nothing rather than everything
            if (string.IsNullOrWhiteSpace(requestedPath) || !Path.IsPathFullyQualified(allowedDirectory ?? string.Empty))
            {
                return false;
            }

            //  GetFullPath resolves any "sneaky" segments (e.g. C:\Source\..\Windows\System32).
            //  Ending both paths with a separator makes the prefix match whole folder names only.
            return WithTrailingSeparator(Path.GetFullPath(requestedPath)).StartsWith(
                WithTrailingSeparator(Path.GetFullPath(allowedDirectory!)),
                StringComparison.OrdinalIgnoreCase
            );
        }

        private static string WithTrailingSeparator(string path) =>
            Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar;
    }
}