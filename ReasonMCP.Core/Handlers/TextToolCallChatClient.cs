using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace ReasonMCP.Core.Handlers
{
    /// <summary>
    /// Some local models (Qwen2.5-Coder, for example) ask for a tool by writing its JSON as plain text,
    /// without the tags Ollama needs to recognize a tool call. This turns such a reply into a real tool
    /// call. It must sit between the model and the function-invoking client.
    ///
    /// A reply is only converted when the whole reply is tool requests and every one names a tool that
    /// was offered with this request. All other text, including JSON in an answer, is left alone.
    /// Only whole responses are handled: nothing in ReasonMCP streams.
    /// </summary>
    public sealed partial class TextToolCallChatClient(
        IChatClient innerClient,
        ILogger<TextToolCallChatClient> logger
    ) : DelegatingChatClient(innerClient)
    {
        public override async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default
        )
        {
            var response = await base.GetResponseAsync(messages, options, cancellationToken);

            if (options?.Tools is not { Count: > 0 } tools || options.ToolMode is NoneChatToolMode)
                return response;

            //  The model made a proper call: nothing to repair
            if (response.Messages.Any(m => m.Contents.OfType<FunctionCallContent>().Any()))
                return response;

            var message = response.Messages.LastOrDefault(m => m.Role == ChatRole.Assistant);
            if (message is null || !TryReadToolCalls(message.Text, tools, out var calls))
                return response;

            foreach (var call in calls)
            {
                logger.LogInformation("[TOOLS]: Model asked for '{Tool}' as text. Running it as a tool call.", call.Name);
                logger.LogDebug("[TOOLS]: Arguments for '{Tool}': {Arguments}", call.Name, JsonSerializer.Serialize(call.Arguments));
            }

            message.Contents = [.. message.Contents.Where(c => c is not TextContent), .. calls];
            response.FinishReason = ChatFinishReason.ToolCalls;

            return response;
        }

        private static bool TryReadToolCalls(string text, IList<AITool> tools, out List<FunctionCallContent> calls)
        {
            calls = [];

            var json = Wrapping().Replace(text, " ").Trim();
            if (!json.StartsWith('{'))
                return false;

            try
            {
                //  The model may write several calls one after another
                var reader = new Utf8JsonReader(
                    Encoding.UTF8.GetBytes(json),
                    new JsonReaderOptions { AllowMultipleValues = true, AllowTrailingCommas = true }
                );

                while (reader.Read())
                {
                    using var document = JsonDocument.ParseValue(ref reader);

                    if (ReadToolCall(document.RootElement, tools) is not { } call)
                        return false;

                    calls.Add(call);
                }
            }
            catch (JsonException)
            {
                return false;
            }

            return calls.Count > 0;
        }

        private static FunctionCallContent? ReadToolCall(JsonElement json, IList<AITool> tools)
        {
            if (json.ValueKind != JsonValueKind.Object
                || !json.TryGetProperty("name", out var name)
                || name.ValueKind != JsonValueKind.String
                || FindTool(name.GetString()!, tools) is not { } tool)
                return null;

            //  Models use either word. With neither, this is data that happens to have a name.
            if (!json.TryGetProperty("arguments", out var arguments) && !json.TryGetProperty("parameters", out arguments))
                return null;

            if (arguments.ValueKind != JsonValueKind.Object)
                return null;

            return new FunctionCallContent(
                $"text-{Guid.NewGuid():N}",
                tool.Name,
                arguments.EnumerateObject().ToDictionary(p => p.Name, p => ReadValue(p.Value))
            );
        }

        /// <summary>
        /// Tools are offered as "{Plugin}_{function}", but agent instructions use the function name alone
        /// </summary>
        private static AITool? FindTool(string name, IList<AITool> tools)
        {
            if (tools.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } exact)
                return exact;

            var matches = tools.Where(t => t.Name.EndsWith($"_{name}", StringComparison.OrdinalIgnoreCase)).ToList();
            return matches.Count == 1 ? matches[0] : null;
        }

        private static object? ReadValue(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null => null,
            _ => value.Clone()
        };

        [GeneratedRegex(@"</?tool_call>|^\s*```(?:json)?\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
        private static partial Regex Wrapping();
    }
}
