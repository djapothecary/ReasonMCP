using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.SemanticKernel.ChatCompletion;
using ReasonMCP.Agents.Agents;
using ReasonMCP.Agents.Tools;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Handlers;
using ReasonMCP.Core.Interfaces;

namespace ReasonMCP.Agents.Tests;

/// <summary>Runs Dozer with the real tool registry and tool calling. Only the model and "dotnet test" are stand-ins.</summary>
public class DozerAgentTests
{
    private const string RunCore = """{"name": "run_unit_tests", "arguments": {"projectPath": "Core"}}""";
    private const string ReadCore = """{"name": "read_test_results", "arguments": {"projectPath": "Core"}}""";

    private readonly FakeTests _tests = new();

    [Fact]
    public async Task A_pass_is_reported_without_the_models_words()
    {
        var reply = await Ask("ALL TESTS PASSED: 5 passed", RunCore, "Sadly, 3 tests failed.");

        Assert.Contains("ALL TESTS PASSED: 5 passed", reply);
        Assert.Contains("She'll fly.", reply);
        Assert.DoesNotContain("Sadly", reply);
    }

    [Fact]
    public async Task A_failure_is_shown_even_when_the_model_claims_a_pass()
    {
        var reply = await Ask("TESTS FAILED: 4 passed, 1 failed\nUse 'read_test_results' for the stack traces.", RunCore, "Everything passed!");

        Assert.StartsWith("```text\nTESTS FAILED: 4 passed, 1 failed\n```", reply);
        Assert.DoesNotContain("She'll fly.", reply);
    }

    [Fact]
    public async Task A_claim_without_a_run_says_that_nothing_ran()
    {
        var reply = await Ask("unused", "All 112 tests passed.");

        Assert.Contains("No tests were run for this answer.", reply);
        Assert.Empty(_tests.Runs);
    }

    [Fact]
    public async Task Asking_again_for_the_same_run_does_not_repeat_it()
    {
        var reply = await Ask("TESTS FAILED: 1 failed", RunCore, RunCore, RunCore, "The engine is broken.");

        Assert.Equal(["Core"], _tests.Runs);
        Assert.Single(reply.Split("TESTS FAILED").Skip(1));
        Assert.EndsWith("The engine is broken.", reply);
    }

    [Fact]
    public async Task Results_can_be_read_after_a_failed_run()
    {
        var reply = await Ask("TESTS FAILED: 1 failed", RunCore, ReadCore, "Engine.cs divides by zero.");

        Assert.Contains("TESTS FAILED", reply);
        Assert.Contains("stack trace of Core", reply);
    }

    [Fact]
    public async Task A_tool_request_that_cannot_run_is_not_shown_as_an_answer()
    {
        var reply = await Ask("unused", """{"name": "fly_the_ship", "arguments": {}}""");

        Assert.DoesNotContain("fly_the_ship", reply);
        Assert.Contains("- App.Tests.csproj", reply);
    }

    private async Task<string> Ask(string testResult, params string[] modelReplies)
    {
        _tests.Result = testResult;

        var services = new ServiceCollection()
            .AddSingleton<ITestRunnerService>(_tests)
            .AddScoped<RunUnitTestsTool>()
            .AddScoped<ReadTestResultsTool>()
            .BuildServiceProvider();

        var model = new ChatClientBuilder(new ScriptedModel(modelReplies))
            .UseFunctionInvocation()
            .Use(inner => new TextToolCallChatClient(inner, NullLogger<TextToolCallChatClient>.Instance))
            .Build();

        var dozer = new DozerAgent(
            new AgentToolRegistry(services, NullLogger<AgentToolRegistry>.Instance),
            model.AsChatCompletionService(),
            _tests,
            NullLogger<DozerAgent>.Instance
        );

        var profile = new AgentProfile { Name = "Dozer", SystemPrompt = "You are Dozer." };
        profile.Permissions.AllowToolCalling = true;
        profile.Permissions.AllowedTools = ["ReadTestsResultsTool", "RunUnitTestsTool"];

        return Assert.Single(await dozer.SendPrompt(profile, new ChatHistory(), "Run the Core tests")).Content;
    }

    private sealed class FakeTests : ITestRunnerService
    {
        public string Result { get; set; } = string.Empty;
        public List<string> Runs { get; } = [];

        public IReadOnlyList<string> FindTestProjects() => [Path.Combine("C:", "App", "App.Tests.csproj")];

        public Task<string> RunTestsAsync(string path, string? filter = null, CancellationToken cancellationToken = default)
        {
            Runs.Add(path);
            return Task.FromResult(Result);
        }

        public Task<string> ReadLastResultsAsync(string path, string? testName = null, CancellationToken cancellationToken = default) =>
            Task.FromResult($"stack trace of {path}");
    }

    private sealed class ScriptedModel(string[] replies) : IChatClient
    {
        private int _next;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, replies[_next++])));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
