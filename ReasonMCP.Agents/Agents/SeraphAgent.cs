using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.Ollama;
using ReasonMCP.Agents.Review;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.DTOs;
using ReasonMCP.Core.Records;

namespace ReasonMCP.Agents.Agents
{
    /// <summary>
    /// This agent is responsible for Grading Reason's code
    /// Seraph (The Gatekeeper) challenges Reason's code, fighting it against the enterprise rubrics to test its alignment.
    ///
    /// <see cref="CSharpReviewer"/> decides what is wrong and the score. Small local models failed good
    /// code when they were tested as judges, so the model only explains problems that are already confirmed.
    /// </summary>
    public class SeraphAgent
    {
        private const string Scope =
            "Checked: captive dependencies, constructor injection, and async/await. " +
            "Not checked: whether the code does what you want, or whether statements in the text are true.";

        private readonly IChatCompletionService _chatCompletionService;
        private readonly ILogger<SeraphAgent> _logger;

        public SeraphAgent
        (
            [FromKeyedServices("Seraph")] IChatCompletionService chatCompletionService,
            ILogger<SeraphAgent> logger
        )
        {
            _chatCompletionService = chatCompletionService;
            _logger = logger;
        }

        /// <summary>
        /// Reviews the C# in the message, or in Reason's last answer when the message has none
        /// </summary>
        public async Task<List<ChatMessageRecord>> ReviewAsync(
            AgentProfile agentProfile,
            VSCodeChatPayloadDto payload,
            string? reasonsLastAnswer,
            CancellationToken cancellationToken = default
        )
        {
            var subject = "your code";
            var files = ReviewSources.FromPayload(payload);

            if (files.Count == 0)
            {
                subject = "Reason's last answer";
                files = ReviewSources.FromText(reasonsLastAnswer);
            }

            if (files.Count == 0)
            {
                return Reply(string.IsNullOrWhiteSpace(reasonsLastAnswer)
                    ? "There is no C# to review. Attach a .cs file, paste some code, or ask Reason for code first."
                    : "There is no C# in your message or in Reason's last answer, so there is nothing to review. I cannot check whether statements in text are true.");
            }

            var result = CSharpReviewer.Review(files);

            _logger.LogInformation(
                "[SERAPH]: Reviewed {Files} file(s): score {Score}, {Findings} finding(s)",
                result.FileCount, result.Score, result.Findings.Count
            );

            var text = new StringBuilder()
                .Append($"**{(result.Passed ? "PASS" : "FAIL")}: {result.Score}/100** for {subject}. ")
                .Append(result.Findings.Count switch
                {
                    0 => "Nothing breaks the rules I check.",
                    1 => "1 problem.",
                    _ => $"{result.Findings.Count} problems."
                })
                .Append('\n');

            foreach (var group in result.Findings.GroupBy(finding => finding.Rule))
            {
                text.Append($"\n**{group.Key.Name}**\n");
                foreach (var finding in group)
                    text.Append($"- {finding.FileName}, line {finding.Line}: {finding.Problem}\n");

                text.Append($"\nFix: {group.Key.Fix}\n");

                if (await ExplainAsync(agentProfile, group.First(), cancellationToken) is { } explanation)
                    text.Append($"\n> {explanation}\n");
            }

            if (result.HasSyntaxErrors)
                text.Append("\nSome of the code is incomplete or does not parse, so I may have missed problems there.\n");

            return Reply(text.Append($"\n*{Scope}*").ToString());
        }

        /// <summary>Returns null when the model is not available: the review is complete without it</summary>
        private async Task<string?> ExplainAsync(
            AgentProfile agentProfile,
            ReviewFinding finding,
            CancellationToken cancellationToken
        )
        {
            var history = new ChatHistory();
            history.AddSystemMessage(agentProfile.SystemPrompt);
            history.AddUserMessage($"Finding: {finding.Rule.Name}. {finding.Problem}.\nCorrect fix: {finding.Rule.Fix}\n\nCode:\n{finding.Code}");

            try
            {
                var response = await _chatCompletionService.GetChatMessageContentAsync(
                    history,
                    new OllamaPromptExecutionSettings
                    {
                        Temperature = agentProfile.ExecutionSettings.Temperature,
                        TopP = agentProfile.ExecutionSettings.TopP
                    },
                    cancellationToken: cancellationToken
                );

                var text = string.Join(' ', (response.Content ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

                //  The length limit can cut the last sentence short
                var end = text.LastIndexOf(". ", StringComparison.Ordinal);
                if (text.Length > 0 && text[^1] is not ('.' or '!' or '?'))
                    text = end > 0 ? text[..(end + 1)] : string.Empty;

                return text.Length > 0 ? text : null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "[SERAPH]: The model could not explain a finding. Is 'Seraph' created in Ollama?");
                return null;
            }
        }

        private static List<ChatMessageRecord> Reply(string text) => [new("assistant", text)];
    }
}
