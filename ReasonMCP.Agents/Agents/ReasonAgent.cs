using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.Ollama;
using ReasonMCP.Agents.Tools;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Interfaces;
using ReasonMCP.Core.Records;
using ReasonMCP.Core.Utilities;
using ReasonMCP.Skills.Interfaces;
using ReasonMCP.Skills.Tools;

namespace ReasonMCP.Agents.Agents
{
    public class ReasonAgent
    {
        private readonly Channel<dynamic> _agentTaskChannel;
        private readonly AgentToolRegistry _toolRegistry;
        private readonly IServiceProvider _serviceProvider;
        private readonly IChatCompletionService _chatCompletionService;
        private readonly ChatSettings _settings;
        private readonly FileSystemSecuritySettings _securitySettings;
        private readonly ILogger<ReasonAgent> _logger;

        public ReasonAgent
        (
            Channel<dynamic> agentTaskChannel,
            AgentToolRegistry toolRegistry,
            IServiceProvider serviceProvider,
            [FromKeyedServices("Reason")] IChatCompletionService chatCompletionService,
            IOptionsMonitor<ChatSettings> options,
            IOptionsMonitor<FileSystemSecuritySettings> securitySettings,
            ILogger<ReasonAgent> logger
        )
        {
            _agentTaskChannel = agentTaskChannel;
            _toolRegistry = toolRegistry;
            _serviceProvider = serviceProvider;
            _chatCompletionService = chatCompletionService;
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
            var reasonAgent = _settings.Agents["reason"];

            var agentResponseChatMessageRecord = new List<ChatMessageRecord>();
            try
            {
                //  1.  Securely load the exact toolbelt authorized by the YAML
                //  A fresh Kernel holding only the tools this agent's YAML allows
                var kernel = _toolRegistry.BuildKernel(agentProfile);

                var executionHistory = new ChatHistory();

                executionHistory.AddSystemMessage(agentProfile.SystemPrompt);
                executionHistory.AddRange(currentContext);
                executionHistory.AddUserMessage(prompt);

                var executionSettings = new OllamaPromptExecutionSettings
                {
                    Temperature = agentProfile.ExecutionSettings.Temperature,
                    TopP = agentProfile.ExecutionSettings.TopP,
                    FunctionChoiceBehavior = agentProfile.Permissions.AllowToolCalling
                        ? FunctionChoiceBehavior.Auto()
                        : FunctionChoiceBehavior.None(),
                    ServiceId = agentProfile.ExecutionSettings.ServiceId,
                    ExtensionData = new Dictionary<string, object> { { "raw", true } }
                };

                // var jsonDebug = System.Text.Json.JsonSerializer.Serialize(executionHistory);
                // Console.WriteLine(jsonDebug);

                var agentResponse = await _chatCompletionService.GetChatMessageContentAsync(
                    executionHistory,
                    executionSettings,
                    kernel
                );

                var cleandedAgentResponse = ProcessJsonResponseUtility.TryParseChatMessageContent(agentResponse);

                agentResponseChatMessageRecord.Add(
                    new ChatMessageRecord("assistant",
                    cleandedAgentResponse
                    ?? "Reason took SnowCrash.  Friend's don't let friends do SnowCrash ..."));

                var turnCount = currentContext.Count(m => m.Role == AuthorRole.User);
                if (turnCount > _settings.ChatSummarizationThreshold)
                {
                    _agentTaskChannel.Writer.TryWrite(new AgentTask(
                        "GradeResponse",
                        currentContextFilePath
                    ));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                throw;
            }

            return agentResponseChatMessageRecord;
        }
    }
}