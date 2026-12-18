using System.Text.RegularExpressions;
using ReasonMCP.Core.DTOs;

namespace ReasonMCP.Agents.Review
{
    /// <summary>Finds the C# in a chat message: attached files, code blocks, or code pasted as plain text</summary>
    public static partial class ReviewSources
    {
        public static List<SourceFile> FromPayload(VSCodeChatPayloadDto payload)
        {
            var files = (payload.Attachments ?? []).Concat(payload.ExternallyAttachedFiles ?? [])
                .Where(file => file.FileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(file.Content))
                .Select(file => new SourceFile(file.FileName, file.Content));

            return [.. files, .. FromText(payload.Prompt, allowUnmarked: true)];
        }

        public static List<SourceFile> FromText(string? text, bool allowUnmarked = false)
        {
            text = (text ?? string.Empty).ReplaceLineEndings("\n");

            var blocks = CodeBlock().Matches(text)
                .Where(block => block.Groups["language"].Value.ToLowerInvariant() is "" or "cs" or "csharp" or "c#")
                .Select(block => block.Groups["code"].Value)
                .Where(LooksLikeCSharp)
                .ToList();

            if (blocks.Count > 0)
                return blocks.Select((code, index) => new SourceFile(blocks.Count == 1 ? "code" : $"code block {index + 1}", code)).ToList();

            if (!allowUnmarked || text.Contains("```") || !LooksLikeCSharp(text))
                return [];

            //  Leave out a request in front of the code, such as "Review this:"
            var lines = text.Split('\n');
            var first = Array.FindIndex(lines, line => CodeLine().IsMatch(line));
            return first < 0 ? [] : [new SourceFile("code", string.Join('\n', lines[first..]))];
        }

        private static bool LooksLikeCSharp(string text) => text.Contains(';') && (text.Contains('(') || text.Contains('{'));

        [GeneratedRegex(@"^[ \t]*```(?<language>[^\s`]*)[^\n]*\n(?<code>.*?)(?:^[ \t]*```|\z)", RegexOptions.Singleline | RegexOptions.Multiline)]
        private static partial Regex CodeBlock();

        [GeneratedRegex(@"^\s*(?:using|namespace|public|private|internal|protected|sealed|static|abstract|async|class|record|interface|struct|var|await|return|\[|//|#)(?![\w:])|[;{]\s*$")]
        private static partial Regex CodeLine();
    }
}
