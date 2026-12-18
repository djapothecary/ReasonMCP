using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using ReasonMCP.Core.Models;
using ReasonMCP.Enrichment.Interfaces;
using ReasonMCP.Enrichment.Utilities;

namespace ReasonMCP.Enrichment.Services
{
    /// <summary>
    /// The Documents pipeline in one pass: extract text in memory, chunk, embed in batches and
    /// replace the file's chunks in the Documents store. Replaces the old route of writing an
    /// enriched Markdown file to disk and parsing it back, which nothing ever completed.
    /// </summary>
    public partial class DocumentRecordIngestionService : IDocumentRecordIngestionService
    {
        private const int DefaultEmbeddingBatchSize = 16;

        private readonly IDocumentTextExtractor _extractor;
        private readonly IIngestEnrichedRecordsService _records;
        private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator;
        private readonly ILogger<DocumentRecordIngestionService> _logger;

        public DocumentRecordIngestionService(
            IDocumentTextExtractor extractor,
            IIngestEnrichedRecordsService records,
            IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
            ILogger<DocumentRecordIngestionService> logger
        )
        {
            _extractor = extractor;
            _records = records;
            _embeddingGenerator = embeddingGenerator;
            _logger = logger;
        }

        public async Task<int> IngestFileAsync(
            string filePath,
            int embeddingBatchSize,
            string? debugOutputDirectory = null,
            CancellationToken cancellationToken = default
        )
        {
            var fileInfo = new FileInfo(filePath);
            var text = await _extractor.ExtractAsync(filePath, cancellationToken);

            //  1.  Chunk in memory (an empty or whitespace-only file yields no chunks)
            var chunks = new List<string>();
            await foreach (var chunk in new RAGChunkingUtility().CreateChunks(text))
            {
                chunks.Add(chunk);
            }

            var records = BuildRecords(fileInfo, chunks);

            //  2.  Embed in batches: one request per batch instead of one per chunk
            var batchSize = embeddingBatchSize > 0 ? embeddingBatchSize : DefaultEmbeddingBatchSize;
            for (var start = 0; start < records.Count; start += batchSize)
            {
                var batch = records.Skip(start).Take(batchSize).ToList();

                var embeddings = await _embeddingGenerator.GenerateAsync(
                    batch.Select(r => r.Text),
                    cancellationToken: cancellationToken
                );

                if (embeddings.Count != batch.Count)
                {
                    throw new InvalidOperationException(
                        $"The embedding model returned {embeddings.Count} vector(s) for {batch.Count} chunk(s)."
                    );
                }

                for (var i = 0; i < batch.Count; i++)
                {
                    batch[i].Vector = embeddings[i].Vector;
                }
            }

            //  3.  Everything is embedded: now swap the file's old chunks for the new ones
            var removed = await _records.ReplaceDocumentFileRecordsAsync(filePath, records, cancellationToken);

            if (!string.IsNullOrWhiteSpace(debugOutputDirectory))
            {
                await WriteDebugMarkdownAsync(debugOutputDirectory, fileInfo, records, cancellationToken);
            }

            _logger.LogInformation(
                "[DOCUMENTS]: {FilePath}: {Count} chunk(s) written, {Removed} replaced",
                filePath,
                records.Count,
                removed
            );

            return records.Count;
        }

        private static List<DocumentVectorModel> BuildRecords(FileInfo fileInfo, IReadOnlyList<string> chunks)
        {
            var topic = fileInfo.Directory?.Name ?? string.Empty;
            var lastModified = fileInfo.LastWriteTimeUtc.ToString("O", CultureInfo.InvariantCulture);
            var generated = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            var versionMatch = VersionPattern().Match(fileInfo.Name);
            var version = versionMatch.Success ? versionMatch.Groups["version"].Value : "1.0";

            var records = new List<DocumentVectorModel>(chunks.Count);
            var currentHeader = "General Content";

            for (var i = 0; i < chunks.Count; i++)
            {
                //  Carry the most recent Markdown heading forward as the chunk's context
                var headers = HeaderPattern().Matches(chunks[i]);
                if (headers.Count > 0)
                {
                    currentHeader = headers[^1].Groups[1].Value.Trim();
                }

                records.Add(new DocumentVectorModel
                {
                    Id = Guid.NewGuid().ToString(),
                    Source = fileInfo.Name,
                    Topic = topic,
                    HeaderContext = currentHeader,
                    ChunkIndex = i + 1,
                    Text = chunks[i],
                    FilePath = fileInfo.FullName,
                    LastModified = lastModified,
                    GeneratedDate = generated,
                    Version = version
                });
            }

            return records;
        }

        private static async Task WriteDebugMarkdownAsync(
            string directory,
            FileInfo fileInfo,
            IReadOnlyList<DocumentVectorModel> records,
            CancellationToken cancellationToken
        )
        {
            Directory.CreateDirectory(directory);

            //  A short hash of the full path keeps same-named files from different folders apart
            var pathHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fileInfo.FullName)))[..8];
            var target = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(fileInfo.Name)}.{pathHash}.md");

            var builder = new StringBuilder()
                .AppendLine($"> **Source:** {fileInfo.FullName}")
                .AppendLine($"> **Chunks:** {records.Count}")
                .AppendLine();

            foreach (var record in records)
            {
                builder.AppendLine($"## Chunk {record.ChunkIndex} ({record.HeaderContext})")
                    .AppendLine("````text")
                    .AppendLine(record.Text)
                    .AppendLine("````")
                    .AppendLine();
            }

            await File.WriteAllTextAsync(target, builder.ToString(), cancellationToken);
        }

        [GeneratedRegex(@"(?<version>\d\d+\.\d\d+)")]
        private static partial Regex VersionPattern();

        [GeneratedRegex(@"^#{1,6}\s+(.+)$", RegexOptions.Multiline)]
        private static partial Regex HeaderPattern();
    }
}
