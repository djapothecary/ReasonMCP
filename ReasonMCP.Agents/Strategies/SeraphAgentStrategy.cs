using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel.ChatCompletion;
using ReasonMCP.Agents.Agents;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.DTOs;
using ReasonMCP.Core.Interfaces;
using ReasonMCP.Core.Records;
using ReasonMCP.Core.Services;

namespace ReasonMCP.Agents.Strategies
{
    public class SeraphAgentStrategy : IChatStrategy
    {
        private readonly ChatHistoryService _chatHistoryService;
        private readonly CurrentChatContextSummarizer _currentContextSummarizer;
        private readonly SeraphAgent _seraphAgent;
        private readonly IAgentProfileService _agentProfileService;
        private readonly SessionContextManager _sessionContextManager;
        private readonly ChatSettings _settings;
        private readonly ILogger<SeraphAgentStrategy> _logger;

        //  File settings
        private readonly string _rootDirectory;
        private readonly string _historyDirectory;
        private readonly string _masterHistoryFilename;
        private readonly string _fileExtension;

        //  variables for tool calling.
        //  when sending to another agent's tool, self should NEVER equal agentId
        private readonly string _self;
        private readonly string _agentId;

        public SeraphAgentStrategy
        (
            ChatHistoryService chatHistoryService,
            CurrentChatContextSummarizer currentContextSummarizer,
            SeraphAgent seraphAgent,
            IAgentProfileService agentProfileService,
            SessionContextManager sessionContextManager,
            IOptionsMonitor<ChatSettings> options,
            ILogger<SeraphAgentStrategy> logger
        )
        {
            _chatHistoryService = chatHistoryService;
            _currentContextSummarizer = currentContextSummarizer;
            _seraphAgent = seraphAgent;
            _agentProfileService = agentProfileService;
            _settings = options.CurrentValue;
            _logger = logger;

            //  Setup files
            _rootDirectory = _settings.RootDirectory;
            _historyDirectory = _settings.ChatHistoryDirectory;
            _masterHistoryFilename = _settings.Agents["seraph"].HistoryFilename;
            _fileExtension = _settings.FileExtension;

            //  Agent Identity
            _self = _settings.Agents["seraph"].ParticipantId;
            _agentId = _settings.Agents["seraph"].ParticipantId;

            //  Initialize session context manager for this strategy instance
            _sessionContextManager = sessionContextManager;
        }

        public string GetMasterHistoryFilePath()
        {
            //  Builds: "masterSeraphHistory.jsonl"
            var masterHistoryFilename = $"{_masterHistoryFilename}{_fileExtension}";

            //  Can't use Path.Combine() because literal paths always return the last path
            // return Path.Combine(_rootDirectory, _historyDirectory, masterHistoryFilename);
            return _rootDirectory + _historyDirectory + masterHistoryFilename;
        }

        public bool GetAgentStrategy(string agent)
        {
            return agent.Equals(_self, StringComparison.OrdinalIgnoreCase);
        }

        public bool ShouldSummarize(int turnCount)
        {
            return turnCount > _settings.ChatSummarizationThreshold;
        }

        public async Task AppendToChathistory(
            ChatMessageRecord record
        )
        {
            var fullPath = GetMasterHistoryFilePath();

            await _chatHistoryService
                    .AppendToHistoryFileAsync(
                        record,
                        fullPath);
        }

        public async Task AppendToCurrentContext(
            ChatMessageRecord record,
            VSCodeChatPayloadDto payload
        )
        {
            var fullPath = _sessionContextManager.GetCurrentContextFilePath(
                payload.AgentId,
                payload.SessionId
            );

            await _chatHistoryService
                    .AppendToHistoryFileAsync(
                        record,
                        fullPath);
        }

        public async Task<List<ChatMessageRecord>> LoadCurrentChatContextAsync()
        {
            throw new NotImplementedException();
        }

        public async Task<List<ChatMessageRecord>> LoadChatHistoryAsync()
        {

            var fullPath = GetMasterHistoryFilePath();

            var chatHistory = await _chatHistoryService.LoadChatHistoryFromFileByAgentAsync(fullPath);

            return await Task.FromResult(chatHistory);
        }

        public async Task<List<ChatMessageRecord>> LoadChatHistoryFromFileAsync()
        {
            var chatHistoryFromFile = new List<ChatMessageRecord>();
            return await Task.FromResult(chatHistoryFromFile);
        }

        public async Task<List<ChatMessageRecord>> RunAgent(
            VSCodeChatPayloadDto payload,
            ChatHistory currentContext,
            string prompt
        )
        {
            var agentProfile = await _agentProfileService.LoadAgentProfileAsync(
                _settings.Agents["seraph"].AgentProfilePath
            );

            return await _seraphAgent.ReviewAsync(
                agentProfile,
                payload,
                await LoadReasonsLastAnswerAsync()
            );
        }

        private async Task<string?> LoadReasonsLastAnswerAsync()
        {
            var fullPath = _rootDirectory + _historyDirectory + _settings.Agents["reason"].HistoryFilename + _fileExtension;
            if (!File.Exists(fullPath))
                return null;

            //  One message per line, oldest first
            string? lastAnswer = null;
            await foreach (var line in File.ReadLinesAsync(fullPath))
            {
                try
                {
                    if (JsonSerializer.Deserialize<ChatMessageRecord>(line) is { Role: "assistant" } answer)
                        lastAnswer = answer.Content;
                }
                catch (JsonException)
                {
                    //  Skip a line that was cut short, such as by a crash
                }
            }

            return lastAnswer;
        }
    }
}