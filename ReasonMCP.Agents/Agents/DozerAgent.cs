using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.Ollama;
using ReasonMCP.Agents.Tools;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Interfaces;
using ReasonMCP.Core.Records;
using ReasonMCP.Core.Services;

namespace ReasonMCP.Agents.Agents
{
    /// <summary>
    /// This agent is responsible for executing the test suite.
    /// Dozer (The Mechanic) takes the compiled code, runs the test suite, and ensures the ship is structurally sound.
    ///
    /// The model chooses which tests to run and explains failures. What ran and what passed is
    /// written by this class from the tool results, so the model cannot report a result that is not real.
    /// </summary>
    public class DozerAgent
    {
        private const string AllPassed = "ALL TESTS PASSED";

        private readonly AgentToolRegistry _toolRegistry;
        private readonly IChatCompletionService _chatCompletionService;
        private readonly ITestRunnerService _testRunnerService;
        private readonly ILogger<DozerAgent> _logger;

        public DozerAgent
        (
            AgentToolRegistry toolRegistry,
            [FromKeyedServices("Reason")] IChatCompletionService chatCompletionService,
            ITestRunnerService testRunnerService,
            ILogger<DozerAgent> logger
        )
        {
            _toolRegistry = toolRegistry;
            _chatCompletionService = chatCompletionService;
            _testRunnerService = testRunnerService;
            _logger = logger;
        }

        /// <summary>
        /// Sends the prompt to Dozer, who runs or reads the tests it asks for
        /// </summary>
        public async Task<List<ChatMessageRecord>> SendPrompt(
            AgentProfile agentProfile,
            ChatHistory currentContext,
            string prompt
        )
        {
            //  A fresh Kernel holding only the tools this agent's YAML allows
            var kernel = _toolRegistry.BuildKernel(agentProfile);
            var recorder = new ToolResultRecorder();
            recorder.Attach(kernel);

            var projects = _testRunnerService.FindTestProjects();

            var executionHistory = new ChatHistory();
            executionHistory.AddSystemMessage($"{agentProfile.SystemPrompt}\n\n[TEST PROJECTS]\n{List(projects)}");
            executionHistory.AddRange(currentContext);
            executionHistory.AddUserMessage(prompt);

            var executionSettings = new OllamaPromptExecutionSettings
            {
                Temperature = agentProfile.ExecutionSettings.Temperature,
                TopP = agentProfile.ExecutionSettings.TopP,
                FunctionChoiceBehavior = agentProfile.Permissions?.AllowToolCalling == true
                    ? FunctionChoiceBehavior.Auto()
                    : FunctionChoiceBehavior.None(),
                ServiceId = agentProfile.ExecutionSettings.ServiceId
            };

            var agentResponse = await _chatCompletionService.GetChatMessageContentAsync(
                executionHistory,
                executionSettings,
                kernel
            );

            _logger.LogInformation("[DOZER]: Replied after {Count} tool result(s)", recorder.Results.Count);

            return [new ChatMessageRecord("assistant", BuildReply(recorder.Results, agentResponse.Content, projects))];
        }

        private static string BuildReply(IReadOnlyList<string> results, string? comment, IReadOnlyList<string> projects)
        {
            comment = comment?.Trim() ?? string.Empty;

            //  A tool request that could not be run is not an answer
            if (comment.StartsWith('{') || comment.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
                comment = string.Empty;

            if (results.Count == 0)
            {
                return comment.Length > 0
                    ? $"{comment}\n\n*No tests were run for this answer.*"
                    : $"No tests were run. Tell me which project to test:\n{List(projects)}";
            }

            var reply = new StringBuilder();
            foreach (var result in results)
            {
                var shown = result.Replace(DotnetTestRunnerService.ReadResultsHint, string.Empty).Replace("```", "'''").TrimEnd();
                reply.Append($"```text\n{shown}\n```\n\n");
            }

            //  Nothing needs explaining after a clean run, so leave no room for a wrong explanation
            if (results.All(result => result.StartsWith(AllPassed, StringComparison.Ordinal)))
                reply.Append("She'll fly.");
            else
                reply.Append(comment);

            return reply.ToString().TrimEnd();
        }

        private static string List(IReadOnlyList<string> projects) =>
            projects.Count == 0
                ? "None. The folders that may be tested are set in TestDirectories in testingSettings.json."
                : string.Join('\n', projects.Select(project => $"- {Path.GetFileName(project)}"));

        /// <summary>
        /// Keeps what each tool returned. Asking for the same thing again in one reply
        /// returns the first result, so a confused model cannot run the tests over and over.
        ///
        /// The tools are wrapped because kernel function filters are not called when
        /// Microsoft.Extensions.AI invokes the functions, which is how this chat service does it.
        /// </summary>
        private sealed class ToolResultRecorder
        {
            private readonly Dictionary<string, string> _finished = [];

            public List<string> Results { get; } = [];

            public void Attach(Kernel kernel)
            {
                var plugins = kernel.Plugins.ToList();
                kernel.Plugins.Clear();

                foreach (var plugin in plugins)
                {
                    kernel.Plugins.Add(KernelPluginFactory.CreateFromFunctions(
                        plugin.Name,
                        plugin.Select(function => Wrap(function, kernel))
                    ));
                }
            }

            private KernelFunction Wrap(KernelFunction function, Kernel kernel) =>
                KernelFunctionFactory.CreateFromMethod(
                    (KernelArguments arguments, CancellationToken cancellationToken) =>
                        InvokeOnceAsync(function, kernel, arguments, cancellationToken),
                    new KernelFunctionFromMethodOptions
                    {
                        FunctionName = function.Name,
                        Description = function.Description,
                        Parameters = function.Metadata.Parameters,
                        ReturnParameter = function.Metadata.ReturnParameter
                    }
                );

            private async Task<string> InvokeOnceAsync(
                KernelFunction function,
                Kernel kernel,
                KernelArguments arguments,
                CancellationToken cancellationToken
            )
            {
                var request = function.Name + string.Concat(
                    arguments.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => $"\n{a.Key}={a.Value}")
                );

                if (_finished.TryGetValue(request, out var earlier))
                    return earlier;

                var result = (await function.InvokeAsync(kernel, arguments, cancellationToken)).ToString();

                _finished[request] = result;
                Results.Add(result);
                return result;
            }
        }
    }
}
