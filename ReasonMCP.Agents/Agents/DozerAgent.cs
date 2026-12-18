using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using ReasonMCP.Agents.Tools;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Records;

namespace ReasonMCP.Agents.Agents
{
    /// <summary>
    /// This agent is responsible for executing the test suite.
    /// Dozer (The Mechanic) takes the compiled code, runs the test suite, and ensures the ship is structurally sound.
    /// </summary>
    public class DozerAgent
    {
        private readonly Channel<dynamic> _agentTaskChannel;
        private readonly AgentToolRegistry _toolRegistry;
        private readonly IServiceProvider _serviceProvider;
        private readonly ChatSettings _settings;
        private readonly FileSystemSecuritySettings _securitySettings;
        private readonly ILogger<DozerAgent> _logger;

        public DozerAgent
        (
            Channel<dynamic> agentTaskChannel,
            AgentToolRegistry toolRegistry,
            IServiceProvider serviceProvider,
            IOptionsMonitor<ChatSettings> options,
            IOptionsMonitor<FileSystemSecuritySettings> securitySettings,
            ILogger<DozerAgent> logger
        )
        {
            _agentTaskChannel = agentTaskChannel;
            _toolRegistry = toolRegistry;
            _serviceProvider = serviceProvider;
            _settings = options.CurrentValue;
            _securitySettings = securitySettings.CurrentValue;
            _logger = logger;
        }

        /// <summary>
        /// Sends the completed prompt (and attachments if there are any)
        /// to the Reason Agent
        /// </summary>
        /// <param name="agentProfile"></param>
        /// <param name="currentContext"></param>
        /// <param name="prompt"></param>
        /// <returns></returns>
        public async Task<List<ChatMessageRecord>> SendPrompt(
            AgentProfile agentProfile,
            ChatHistory currentContext,
            string prompt,
            string currentContextFilePath
        )
        {
            var dozzerAgent = _settings.Agents["dozer"];

            try
            {
                //  RunUnitTestsTool / ReadTestsResultsTool expose no functions yet, so the
                //  registry logs them as unknown. Building the kernel keeps the wiring in place.
                _ = _toolRegistry.BuildKernel(agentProfile);
            }
            catch (System.Exception)
            {

                throw;
            }

            return [];
        }
    }
}