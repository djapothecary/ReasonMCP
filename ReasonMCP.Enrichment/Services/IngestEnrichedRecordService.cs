using Microsoft.Extensions.Logging;
using Microsoft.Extensions.VectorData;
using ReasonMCP.Core.Models;
using ReasonMCP.Enrichment.Interfaces;

namespace ReasonMCP.Enrichment.Services
{
    public class IngestEnrichedRecordsService : IIngestEnrichedRecordsService
    {
        private readonly VectorStoreCollection<string, CodebaseVectorModel> _codebaseCollection;
        private readonly VectorStoreCollection<string, DocumentVectorModel> _documentCollection;
        private readonly VectorStoreCollection<string, ReferenceVectorModel> _referenfceCollection;
        private readonly IIngestionQueueService _ingestionQueue;
        private readonly ILogger<IngestEnrichedRecordsService> _logger;

        public IngestEnrichedRecordsService(
            VectorStore codebaseVectorStore,
            VectorStore documentVectorStore,
            VectorStore referenceVectorStore,
            IIngestionQueueService ingestionQueue,
            ILogger<IngestEnrichedRecordsService> logger
        )
        {
            _codebaseCollection = codebaseVectorStore.GetCollection<string, CodebaseVectorModel>("Codebase");
            _documentCollection = documentVectorStore.GetCollection<string, DocumentVectorModel>("Documents");
            _referenfceCollection = referenceVectorStore.GetCollection<string, ReferenceVectorModel>("Reference");
            _ingestionQueue = ingestionQueue;
            _logger = logger;
        }

        public async Task<bool> IngestEnrichedCodebaseRecordAsync(
            CodebaseVectorModel record,
            CancellationToken cancellationToken = default
        )
        {
            try
            {
                //  1.  Ensure the collection actually existss
                await _codebaseCollection.EnsureCollectionExistsAsync(cancellationToken);

                //  2.  Upsert the record. If it fails, it throws an exception.
                await _codebaseCollection.UpsertAsync(
                    record,
                    cancellationToken: cancellationToken
                );

                return true;
            }
            catch (VectorStoreException vEx)
            {
                // Log specifically that the Vector DB rejected the upsert
                _logger.LogError(vEx, "Vector database error during upsert for File {FilePath}", record?.Metadata?["source"]);
                await _ingestionQueue.MarkFailedExceptionAsync(record!.FilePath!, "Upsert failed: " + vEx.Message, cancellationToken);
                return false;
            }

            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to ingest RagObject for source: {Source}", record?.Metadata?.GetValueOrDefault("source"));
                return false;
            }
        }

        public async Task<int> ReplaceCodebaseFileRecordsAsync(
            string filePath,
            IReadOnlyList<CodebaseVectorModel> records,
            CancellationToken cancellationToken = default
        )
        {
            await _codebaseCollection.EnsureCollectionExistsAsync(cancellationToken);

            var removed = await DeleteCodebaseFileRecordsAsync(filePath, cancellationToken);

            if (records.Count > 0)
            {
                await _codebaseCollection.UpsertAsync(records, cancellationToken);
            }

            return removed;
        }

        public async Task<int> DeleteCodebaseFileRecordsAsync(
            string filePath,
            CancellationToken cancellationToken = default
        )
        {
            await _codebaseCollection.EnsureCollectionExistsAsync(cancellationToken);

            //  FilePath is indexed, so this is a cheap lookup even on a large store.
            //  Page through the keys: a large file can have more chunks than one page.
            const int PageSize = 500;
            var removed = 0;

            while (true)
            {
                var keys = new List<string>(PageSize);

                await foreach (var existing in _codebaseCollection.GetAsync(
                    r => r.FilePath == filePath,
                    PageSize,
                    cancellationToken: cancellationToken))
                {
                    keys.Add(existing.Id);
                }

                if (keys.Count == 0)
                {
                    return removed;
                }

                await _codebaseCollection.DeleteAsync(keys, cancellationToken);
                removed += keys.Count;
            }
        }

        public async Task<bool> IngestEnrichedDocumentRecordAsync(
            DocumentVectorModel record,
            CancellationToken cancellationToken = default
        )
        {
            try
            {
                //  1.  Ensure the collection actually existss
                await _documentCollection.EnsureCollectionExistsAsync(cancellationToken);

                //  2.  Upsert the record. If it fails, it throws an exception.
                await _documentCollection.UpsertAsync(record, cancellationToken: cancellationToken);
                return true;
            }
            catch (VectorStoreException vEx)
            {
                // Log specifically that the Vector DB rejected the upsert
                _logger.LogError(vEx, "Vector database error during upsert for File {FilePath}", record?.Metadata?["source"]);
                await _ingestionQueue.MarkFailedExceptionAsync(record!.FilePath!, "Upsert failed: " + vEx.Message, cancellationToken);
                return false;
            }

            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to ingest RagObject for source: {Source}", record?.Metadata?.GetValueOrDefault("source"));
                return false;
            }
        }

        public async Task<bool> IngestEnrichedReferenceRecordAsync(
            ReferenceVectorModel record,
            CancellationToken cancellationToken = default
        )
        {
            try
            {
                //  1.  Ensure the collection actually existss
                await _referenfceCollection.EnsureCollectionExistsAsync(cancellationToken);

                //  2.  Upsert the record. If it fails, it throws an exception.
                await _referenfceCollection.UpsertAsync(record, cancellationToken: cancellationToken);
                return true;
            }
            catch (VectorStoreException vEx)
            {
                // Log specifically that the Vector DB rejected the upsert
                _logger.LogError(vEx, "Vector database error during upsert for File {FilePath}", record?.Metadata?["source"]);
                await _ingestionQueue.MarkFailedExceptionAsync(record!.FilePath!, "Upsert failed: " + vEx.Message, cancellationToken);
                return false;
            }

            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to ingest RagObject for source: {Source}", record?.Metadata?.GetValueOrDefault("source"));
                return false;
            }
        }
    }
}