using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using ReasonMCP.Agents.Agents;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.DTOs;

namespace ReasonMCP.Agents.Tests;

public class SeraphAgentTests
{
    private const string Bad = "async void Save() { await Task.Delay(1); }";
    private const string Good = "async Task Save() { await Task.Delay(1); }";

    private readonly FakeModel _model = new();

    [Fact]
    public async Task A_failure_keeps_its_verdict_whatever_the_model_says()
    {
        _model.Reply = "This code is perfect. Score 100.";
        var reply = await Review($"Review this:\n```csharp\n{Bad}\n```");

        Assert.StartsWith("**FAIL: 75/100** for your code. 1 problem.", reply);
        Assert.Contains("code, line 1: Save is async void", reply);
        Assert.Contains("> This code is perfect.", reply);
    }

    [Fact]
    public async Task Clean_code_passes_without_asking_the_model()
    {
        Assert.StartsWith("**PASS: 100/100** for your code.", await Review(Good));
        Assert.Equal(0, _model.Calls);
    }

    [Fact]
    public async Task The_review_is_complete_when_the_model_is_missing()
    {
        _model.Reply = null;
        var reply = await Review(Bad);

        Assert.StartsWith("**FAIL: 75/100**", reply);
        Assert.Contains("Fix: Return Task", reply);
        Assert.DoesNotContain("> ", reply);
    }

    [Fact]
    public async Task A_sentence_that_was_cut_short_is_left_out()
    {
        _model.Reply = "Exceptions are lost. To fix it, return a";

        Assert.Contains("> Exceptions are lost.\n", await Review(Bad));
    }

    [Fact]
    public async Task Reasons_last_answer_is_reviewed_when_the_message_has_no_code()
    {
        var reply = await Review("Review Reason's last answer", $"Here you go:\n\n```csharp\r\n{Bad}\r\n```\nDone.");

        Assert.StartsWith("**FAIL: 75/100** for Reason's last answer.", reply);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("A record is a value type.")]
    [InlineData("```json\n{ \"a\": \"b;(\" }\n```")]
    public async Task Text_without_code_is_never_given_a_verdict(string? lastAnswer)
    {
        var reply = await Review("Is that right?", lastAnswer);

        Assert.StartsWith("There is no C#", reply);
        Assert.DoesNotContain("PASS", reply);
    }

    [Fact]
    public async Task Attached_files_are_reviewed_by_name()
    {
        var reply = await Review("Check this file", null,
            new() { FileName = "Saver.cs", Content = $"// first line\n{Bad}" },
            new() { FileName = "notes.md", Content = Bad });

        Assert.Contains("Saver.cs, line 2:", reply);
        Assert.DoesNotContain("notes.md", reply);
    }

    private async Task<string> Review(string prompt, string? lastAnswer = null, params FileAttachmentDto[] files)
    {
        var seraph = new SeraphAgent(_model, NullLogger<SeraphAgent>.Instance);
        var payload = new VSCodeChatPayloadDto { Prompt = prompt, Attachments = [.. files] };

        return Assert.Single(await seraph.ReviewAsync(new AgentProfile { SystemPrompt = "Explain." }, payload, lastAnswer)).Content;
    }

    private sealed class FakeModel : IChatCompletionService
    {
        public string? Reply { get; set; } = "Exceptions are lost. Return a Task.";
        public int Calls { get; private set; }

        public IReadOnlyDictionary<string, object?> Attributes { get; } = new Dictionary<string, object?>();

        public Task<IReadOnlyList<ChatMessageContent>> GetChatMessageContentsAsync(
            ChatHistory chatHistory, PromptExecutionSettings? executionSettings = null, Kernel? kernel = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Reply is null
                ? throw new HttpRequestException("model not found")
                : Task.FromResult<IReadOnlyList<ChatMessageContent>>([new ChatMessageContent(AuthorRole.Assistant, Reply)]);
        }

        public IAsyncEnumerable<StreamingChatMessageContent> GetStreamingChatMessageContentsAsync(
            ChatHistory chatHistory, PromptExecutionSettings? executionSettings = null, Kernel? kernel = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
