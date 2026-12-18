using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using ReasonMCP.Core.Handlers;

namespace ReasonMCP.Core.Tests;

public class TextToolCallChatClientTests
{
    private static readonly AITool[] Tools =
    [
        AIFunctionFactory.Create((string categoryName) => $"skills of {categoryName}", "Skills_get_skills"),
        AIFunctionFactory.Create(() => "categories", "Skills_list_categories"),
    ];

    [Theory]
    [InlineData("""{"name": "Skills_get_skills", "arguments": {"categoryName": "web"}}""")]
    [InlineData("""{"name": "get_skills", "arguments": {"categoryName": "web"}}""")]
    [InlineData("""{"name": "Skills_get_skills", "parameters": {"categoryName": "web"}}""")]
    [InlineData("```json\r\n{\"name\": \"Skills_get_skills\", \"arguments\": {\"categoryName\": \"web\"}}\r\n```")]
    [InlineData("<tool_call>\n{\"name\": \"Skills_get_skills\", \"arguments\": {\"categoryName\": \"web\"}}")]
    public async Task A_tool_request_written_as_text_becomes_a_call(string reply)
    {
        var response = await Ask(reply);

        var call = Assert.IsType<FunctionCallContent>(Assert.Single(response.Messages[0].Contents));
        Assert.Equal("Skills_get_skills", call.Name);
        Assert.Equal("web", call.Arguments!["categoryName"]);
        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);
    }

    [Fact]
    public async Task Several_requests_become_several_calls()
    {
        var response = await Ask(
            "{\"name\": \"list_categories\", \"arguments\": {}}\n{\"name\": \"get_skills\", \"arguments\": {\"categoryName\": \"web\"}}"
        );

        Assert.Equal(2, response.Messages[0].Contents.OfType<FunctionCallContent>().Count());
    }

    [Theory]
    [InlineData("Just an answer.")]
    [InlineData("""{"name": "delete_everything", "arguments": {}}""")]
    [InlineData("""{"name": "list_categories"}""")]
    [InlineData("""{"name": "list_categories", "arguments": "none"}""")]
    [InlineData("""{"name": "Ada", "role": "admin"}""")]
    [InlineData("""{"name": "list_categories", "arguments": {}""")]
    [InlineData("Call it like this:\n{\"name\": \"list_categories\", \"arguments\": {}}")]
    [InlineData("{\"name\": \"list_categories\", \"arguments\": {}}\nThat lists them.")]
    [InlineData("{\"name\": \"list_categories\", \"arguments\": {}}\n{\"name\": \"delete_everything\", \"arguments\": {}}")]
    [InlineData("")]
    public async Task Anything_else_stays_as_text(string reply)
    {
        var response = await Ask(reply);

        Assert.Equal(reply, response.Text);
        Assert.Empty(response.Messages[0].Contents.OfType<FunctionCallContent>());
    }

    [Fact]
    public async Task Nothing_is_called_when_no_tools_were_offered_or_tools_are_off()
    {
        const string Reply = """{"name": "Skills_list_categories", "arguments": {}}""";

        Assert.Equal(Reply, (await Ask(Reply, new ChatOptions())).Text);
        Assert.Equal(Reply, (await Ask(Reply, new ChatOptions { Tools = Tools, ToolMode = ChatToolMode.None })).Text);
    }

    [Fact]
    public async Task The_tool_runs_and_the_model_gets_its_result()
    {
        var model = new ScriptedModel("""{"name": "get_skills", "arguments": {"categoryName": "web"}}""", "Use routing.");
        using var client = new ChatClientBuilder(model)
            .UseFunctionInvocation()
            .Use(inner => new TextToolCallChatClient(inner, NullLogger<TextToolCallChatClient>.Instance))
            .Build();

        var response = await client.GetResponseAsync("Which skill?", new ChatOptions { Tools = Tools });

        Assert.Equal("Use routing.", response.Messages[^1].Text);
        var result = Assert.Single(model.LastMessages.SelectMany(m => m.Contents).OfType<FunctionResultContent>());
        Assert.Equal("skills of web", result.Result?.ToString());
    }

    private static Task<ChatResponse> Ask(string reply, ChatOptions? options = null) =>
        new TextToolCallChatClient(new ScriptedModel(reply), NullLogger<TextToolCallChatClient>.Instance)
            .GetResponseAsync([new(ChatRole.User, "Hi")], options ?? new ChatOptions { Tools = Tools });

    private sealed class ScriptedModel(params string[] replies) : IChatClient
    {
        private int _next;

        public List<ChatMessage> LastMessages { get; private set; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            LastMessages = [.. messages];
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, replies[_next++])));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
