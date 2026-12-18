using System.Text;
using ElBruno.MarkItDotNet.Converters;
using ReasonMCP.Enrichment.Interfaces;
using ReasonMCP.Enrichment.Strategies;

namespace ReasonMCP.Enrichment.Utilities
{
    /// <summary>
    /// Turns a document into Markdown/plain text in memory. Nothing is written to disk:
    /// the old pipeline wrote Temp\ and Markdowns\ files next to the source, inside the
    /// scanned folders, which the next scan then queued as new documents.
    /// </summary>
    public class DocumentTextExtractor : IDocumentTextExtractor
    {
        //  Above this size a PDF is converted as a stream instead of in one pass
        private const long MaxNonStreamingPdfBytes = 100L * 1024 * 1024;

        private readonly IMhtmlConverterUtility _mhtmlConverter;

        public DocumentTextExtractor(IMhtmlConverterUtility mhtmlConverter)
        {
            _mhtmlConverter = mhtmlConverter;
        }

        public bool CanExtract(string filePath) =>
            Path.GetExtension(filePath).ToLowerInvariant() is
                ".md" or ".markdown" or ".txt" or ".pdf" or ".html" or ".htm" or ".mhtml";

        public async Task<string> ExtractAsync(
            string filePath,
            CancellationToken cancellationToken = default
        )
        {
            switch (Path.GetExtension(filePath).ToLowerInvariant())
            {
                case ".md":
                case ".markdown":
                case ".txt":
                    return await File.ReadAllTextAsync(filePath, cancellationToken);

                case ".pdf":
                    return PdfMarkupSanitizer.SanitizePdfMarkdown(
                        await ConvertPdfAsync(filePath, cancellationToken)
                    );

                case ".html":
                case ".htm":
                    await using (var stream = File.OpenRead(filePath))
                    {
                        return await new HtmlConverter().ConvertAsync(
                            stream,
                            Path.GetExtension(filePath),
                            cancellationToken
                        );
                    }

                case ".mhtml":
                    return await _mhtmlConverter.ConvertToTextAsync(filePath);

                default:
                    throw new UnsupportedFileTypeException(filePath);
            }
        }

        private static async Task<string> ConvertPdfAsync(
            string filePath,
            CancellationToken cancellationToken
        )
        {
            var converter = new PdfConverter();
            await using var stream = File.OpenRead(filePath);

            if (stream.Length <= MaxNonStreamingPdfBytes)
            {
                return await converter.ConvertAsync(stream, ".pdf", cancellationToken);
            }

            var builder = new StringBuilder();
            await foreach (var part in converter.ConvertStreamingAsync(stream, ".pdf", cancellationToken))
            {
                builder.Append(part);
            }

            return builder.ToString();
        }
    }
}
