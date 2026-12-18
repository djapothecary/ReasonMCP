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

        //  Take the per-store collections, each bound to its own database file
        //  (see the Add*VectorStore extensions). A plain VectorStore is registered three times,
        //  so it resolves to whichever store was added last: asking it for "Documents" or
        //  "Reference" would write those records into codebase.db.
        public IngestEnrichedRecordsService(
            VectorStoreCollection<string, CodebaseVectorModel> codebaseCollection,
            VectorStoreCollection<string, DocumentVectorModel> documentCollection,
            VectorStoreCollection<string, ReferenceVectorModel> referenceCollection,
            IIngestionQueueService ingestionQueue,
            ILogger<IngestEnrichedRecordsService> logger
        )
        {
            _codebaseCollection = codebaseCollection;
            _documentCollection = documentCollection;
            _referenfceCollection = referenceCollection;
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
            return await DeleteByFilePathAsync(
                _codebaseCollection,
                r => r.FilePath == filePath,
                r => r.Id,
                cancellationToken
            );
        }

        public async Task<int> ReplaceDocumentFileRecordsAsync(
            string filePath,
            IReadOnlyList<DocumentVectorModel> records,
            CancellationToken cancellationToken = default
        )
        {
            await _documentCollection.EnsureCollectionExistsAsync(cancellationToken);

            var removed = await DeleteDocumentFileRecordsAsync(filePath, cancellationToken);

            if (records.Count > 0)
            {
                await _documentCollection.UpsertAsync(records, cancellationToken);
            }

            return removed;
        }

        public async Task<int> DeleteDocumentFileRecordsAsync(
            string filePath,
            CancellationToken cancellationToken = default
        )
        {
            await _documentCollection.EnsureCollectionExistsAsync(cancellationToken);
            return await DeleteByFilePathAsync(
                _documentCollection,
                r => r.FilePath == filePath,
                r => r.Id,
                cancellationToken
            );
        }

        /// <summary>
        /// Deletes every record matching <paramref name="filter"/>, a page of keys at a time
        /// (a large file can have more chunks than one page). FilePath is indexed, so this is cheap.
        /// </summary>
        private static async Task<int> DeleteByFilePathAsync<TRecord>(
            VectorStoreCollection<string, TRecord> collection,
            System.Linq.Expressions.Expression<Func<TRecord, bool>> filter,
            Func<TRecord, string> keyOf,
            CancellationToken cancellationToken
        )
            where TRecord : class
        {
            const int PageSize = 500;
            var removed = 0;

            while (true)
            {
                var keys = new List<string>(PageSize);

                await foreach (var existing in collection.GetAsync(filter, PageSize, cancellationToken: cancellationToken))
                {
                    keys.Add(keyOf(existing));
                }

                if (keys.Count == 0)
                {
                    return removed;
                }

                await collection.DeleteAsync(keys, cancellationToken);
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