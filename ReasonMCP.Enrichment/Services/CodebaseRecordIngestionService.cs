using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.VectorData;
using ReasonMCP.Core.Models;
using ReasonMCP.Core.Records;
using ReasonMCP.Enrichment.Interfaces;

namespace ReasonMCP.Enrichment.Services
{
    public class CodebaseRecordIngestionService : ICodebaseRecordIngestionService
    {
        private readonly VectorStoreCollection<string, CodebaseVectorModel> _collection;
        private readonly IIngestionQueueService _ingestionQueue;
        private readonly IIngestEnrichedRecordsService _ingestionService;
        private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator;
        private readonly ILogger<CodebaseRecordIngestionService> _logger;

        //  8000 chars is roughly 2000 tokens.  Extremely safe for Nomic and local LLMs
        private const int MaxCharsPerChunk = 8000;

        public CodebaseRecordIngestionService(
            VectorStore vectorStore,
            IIngestionQueueService ingestionQueue,
            IIngestEnrichedRecordsService ingestionService,
            IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
            ILogger<CodebaseRecordIngestionService> logger
        )
        {
            _collection = vectorStore.GetCollection<string, CodebaseVectorModel>("Codebase");
            _ingestionQueue = ingestionQueue;
            _ingestionService = ingestionService;
            _embeddingGenerator = embeddingGenerator;
            _logger = logger;
        }

        public async Task<bool> CodebaseChunkUpsertAsync(
            string filePath,
            IEnumerable<CodeChunk> chunks,
            CancellationToken cancellationToken = default
        )
        {
            try
            {
                //  1.  Embed every chunk first. If embedding fails partway, nothing has been
                //      touched yet and the file's previous chunks stay searchable.
                var records = new List<CodebaseVectorModel>();

                //  Flattens any sub-chunks directly into the main iteration
                foreach (var chunk in chunks.SelectMany(EnforceTokenLimit))
                {
                    if (string.IsNullOrWhiteSpace(chunk.Content))
                        continue;

                    _logger.LogTrace("Generating embeddings for Code node: {NodeUri}", chunk.NodeUri);

                    var generatedEmbeddings = await _embeddingGenerator.GenerateAsync(
                        new[] { chunk.Content },
                        cancellationToken: cancellationToken
                    );

                    records.Add(new CodebaseVectorModel
                    {
                        Id = Guid.NewGuid().ToString(),
                        Text = chunk.Content,
                        Vector = generatedEmbeddings.First().Vector,
                        //  Always the queue's path: re-ingestion finds and replaces records by it
                        FilePath = filePath,
                        NodeType = chunk.NodeType,
                        NodeUri = chunk.NodeUri
                    });
                }

                //  2.  Swap the file's old chunks for the new ones
                var removed = await _ingestionService.ReplaceCodebaseFileRecordsAsync(
                    filePath,
                    records,
                    cancellationToken
                );

                _logger.LogTrace(
                    "Upserted {Count} chunk(s) for {FilePath}, replacing {Removed}",
                    records.Count,
                    filePath,
                    removed
                );

                Console.WriteLine($"Successfully upserted {filePath}  Chunk Count: {records.Count}  Replaced: {removed}");
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Chunk upsert failed for {FilePath}", filePath);
                await _ingestionQueue.MarkFailedExceptionAsync(
                    filePath,
                    "An error occured during chunk upsert: " + ex.Message,
                    cancellationToken
                );
                return false;
            }
        }

        /// <summary>
        /// Evaluates a chunk's length and streams sub-chunks if it exceeds token safety-limit.
        /// </summary>
        private IEnumerable<CodeChunk> EnforceTokenLimit(CodeChunk originalChunk)
        {
            if (string.IsNullOrWhiteSpace(originalChunk.Content) ||
                originalChunk.Content.Length <= MaxCharsPerChunk)
            {
                //  yield the original untouched if it's safe
                yield return originalChunk;
                yield break;
            }

            //  It's too big.  Slice it by line to avoid cutting words/syntax exactly in half
            var lines = originalChunk.Content.Split('\n');
            var currentContent = new StringBuilder();
            int partNumber = 1;

            foreach (var line in lines)
            {
                if (currentContent.Length + line.Length > MaxCharsPerChunk && currentContent.Length > 0)
                {
                    yield return CreateFragmentedChunk(originalChunk, currentContent.ToString(), partNumber);

                    currentContent.Clear();
                    partNumber++;
                }

                currentContent.AppendLine(line);
            }

            //  flush the remainder
            if (currentContent.Length > 0)
            {
                yield return CreateFragmentedChunk(originalChunk, currentContent.ToString(), partNumber);
            }
        }

        /// <summary>
        /// Creates a clone of the original chunk with updated content and a "_Partx" appended to the NodeUri.
        /// </summary>
        private static CodeChunk CreateFragmentedChunk(
            CodeChunk original,
            string newContent,
            int partNumber
        )
        {
            return new CodeChunk(
                Content: newContent.TrimEnd(),
                FilePath: original.FilePath,
                NodeUri: $"{original.NodeUri}_Part{partNumber}", // Tells Reason it's a fragment!
                NodeType: original.NodeType,
                StartLine: original.StartLine,
                EndLine: original.EndLine,
                Metadata: original.Metadata
            );
        }
    }
}