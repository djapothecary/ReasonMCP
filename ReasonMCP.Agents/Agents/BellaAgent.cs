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
    public class BellaAgent
    {
        private readonly Channel<dynamic> _agentTaskChannel;
        private readonly AgentToolRegistry _toolRegistry;
        private readonly IServiceProvider _serviceProvider;
        private readonly IChatCompletionService _chatCompletionService;
        private readonly ChatSettings _settings;
        private readonly FileSystemSecuritySettings _securitySettings;
        private readonly ILogger<BellaAgent> _logger;

        public BellaAgent
        (
            Channel<dynamic> agentTaskChannel,
            AgentToolRegistry toolRegistry,
            IServiceProvider serviceProvider,
            [FromKeyedServices("Reason")] IChatCompletionService chatCompletionService,
            IOptionsMonitor<ChatSettings> options,
            IOptionsMonitor<FileSystemSecuritySettings> securitySettings,
            ILogger<BellaAgent> logger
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
        /// to the Bella Agent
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
            var agentResponseChatMessageRecord = new List<ChatMessageRecord>();
            try
            {
                var bellaAgent = _settings.Agents["bella"];

                //  1.  Get available tools
                //  A fresh Kernel holding only the tools this agent's YAML allows
                var kernel = _toolRegistry.BuildKernel(agentProfile);

                currentContext.AddUserMessage(prompt);
                currentContext.AddSystemMessage(agentProfile.SystemPrompt);

                var executionSettings = new OllamaPromptExecutionSettings
                {
                    Temperature = agentProfile.ExecutionSettings.Temperature,
                    TopP = agentProfile.ExecutionSettings.TopP,
                    FunctionChoiceBehavior = agentProfile.Permissions.AllowToolCalling
                        ? FunctionChoiceBehavior.Auto()
                        : FunctionChoiceBehavior.None(),
                    ServiceId = agentProfile.ExecutionSettings.ServiceId,   //  This refers to the named connection "Alpaca" or "Vicuna" (used for grading)
                    ExtensionData = new Dictionary<string, object> { { "raw", true } }
                };


                var agentResponse = await _chatCompletionService.GetChatMessageContentAsync(
                    currentContext,
                    executionSettings,
                    kernel
                );

                var cleandedAgentResponse = ProcessJsonResponseUtility.TryParseChatMessageContent(agentResponse);

                agentResponseChatMessageRecord.Add(
                    new ChatMessageRecord("assistant",
                        cleandedAgentResponse
                        ?? "Bella's chasing squirrels ..."));

                var turnCount = currentContext.Count(m => m.Role == AuthorRole.User);
                if (turnCount > _settings.ChatSummarizationThreshold)
                {
                    _agentTaskChannel.Writer.TryWrite(new AgentTask(
                        "PlayFetch",
                        currentContextFilePath
                    ));
                }
            }
            catch (Exception ex)
            {
                throw;
            }

            return agentResponseChatMessageRecord;
        }
    }
}