using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using ReasonMCP.Core.Models;
using ReasonMCP.Enrichment.Interfaces;
using ReasonMCP.Enrichment.Services;

namespace ReasonMCP.Enrichment.Tests;

/// <summary>Runs the document pipeline with the embedding model and vector store faked.</summary>
public sealed class DocumentRecordIngestionServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeEmbeddings _embeddings = new();
    private readonly RecordingStore _store = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Embeds_in_batches_and_stores_every_chunk_with_its_own_vector()
    {
        var path = _temp.Write("guide.md", "# Setup\n" + new string('a', 4000));

        var count = await IngestAsync(path, batchSize: 2);

        var records = Assert.Single(_store.Replacements).Records;
        Assert.True(count > 2);
        Assert.Equal(count, records.Count);
        Assert.Equal((count + 1) / 2, _embeddings.BatchSizes.Count);
        Assert.All(_embeddings.BatchSizes, size => Assert.InRange(size, 1, 2));
        Assert.Equal(Enumerable.Range(1, count), records.Select(r => r.ChunkIndex));
        Assert.Equal(Enumerable.Range(1, count).Select(i => (float)i), records.Select(r => r.Vector.Span[0]));
        Assert.All(records, r => Assert.Equal("Setup", r.HeaderContext));
        Assert.All(records, r => Assert.Equal(path, r.FilePath));
    }

    [Fact]
    public async Task Empty_file_clears_old_chunks_without_calling_the_model()
    {
        var path = _temp.Write("empty.md", "");

        Assert.Equal(0, await IngestAsync(path));

        Assert.Empty(_embeddings.BatchSizes);
        Assert.Empty(Assert.Single(_store.Replacements).Records);
    }

    [Fact]
    public async Task Failed_embedding_leaves_stored_chunks_alone()
    {
        var path = _temp.Write("guide.md", new string('a', 4000));
        _embeddings.FailOnBatch = 2;

        await Assert.ThrowsAsync<HttpRequestException>(() => IngestAsync(path, batchSize: 1));

        Assert.Empty(_store.Replacements);
    }

    [Fact]
    public async Task Missing_vectors_are_an_error_not_a_partial_write()
    {
        var path = _temp.Write("guide.md", "Some text.");
        _embeddings.DropLast = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => IngestAsync(path));

        Assert.Empty(_store.Replacements);
    }

    private Task<int> IngestAsync(string path, int batchSize = 16) =>
        new DocumentRecordIngestionService(
            new PlainTextExtractor(),
            _store,
            _embeddings,
            NullLogger<DocumentRecordIngestionService>.Instance
        ).IngestFileAsync(path, batchSize);

    private sealed class PlainTextExtractor : IDocumentTextExtractor
    {
        public bool CanExtract(string filePath) => true;

        public Task<string> ExtractAsync(string filePath, CancellationToken cancellationToken = default) =>
            File.ReadAllTextAsync(filePath, cancellationToken);
    }

    /// <summary>Returns the vectors [1], [2], [3] ... in request order.</summary>
    private sealed class FakeEmbeddings : IEmbeddingGenerator<string, Embedding<float>>
    {
        private int _next = 1;

        public List<int> BatchSizes { get; } = [];
        public int FailOnBatch { get; set; }
        public bool DropLast { get; set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default
        )
        {
            var count = values.Count();
            BatchSizes.Add(count);

            if (BatchSizes.Count == FailOnBatch)
            {
                throw new HttpRequestException("Ollama is not running");
            }

            var vectors = Enumerable.Range(0, DropLast ? count - 1 : count)
                .Select(_ => new Embedding<float>(new float[] { _next++ }));
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(vectors));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }

    private sealed class RecordingStore : IIngestEnrichedRecordsService
    {
        public List<(string Path, IReadOnlyList<DocumentVectorModel> Records)> Replacements { get; } = [];

        public Task<int> ReplaceDocumentFileRecordsAsync(
            string filePath,
            IReadOnlyList<DocumentVectorModel> records,
            CancellationToken cancellationToken = default
        )
        {
            Replacements.Add((filePath, records));
            return Task.FromResult(0);
        }

        //  The document pipeline must not touch anything else
        public Task<int> DeleteDocumentFileRecordsAsync(string filePath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IngestEnrichedDocumentRecordAsync(DocumentVectorModel record, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IngestEnrichedCodebaseRecordAsync(CodebaseVectorModel record, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> ReplaceCodebaseFileRecordsAsync(string filePath, IReadOnlyList<CodebaseVectorModel> records, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> DeleteCodebaseFileRecordsAsync(string filePath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IngestEnrichedReferenceRecordAsync(ReferenceVectorModel record, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
