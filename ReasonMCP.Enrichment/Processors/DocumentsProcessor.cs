using ReasonMCP.Core.Models;
using ReasonMCP.Enrichment.Interfaces;

namespace ReasonMCP.Enrichment.Processors
{
    public class DocumentsProcessor : IDocumentsProcessor
    {
        private readonly IIngestionQueueService _ingestionQueue;

        public DocumentsProcessor(IIngestionQueueService ingestionQueue)
        {
            _ingestionQueue = ingestionQueue;
        }

        /// <summary>
        /// Claims the next Pending Documents file from the IngestionQueue, or returns null when none is left.
        /// </summary>
        public Task<FileIngestionRecord?> GetNextDocumentFileAsync(
            CancellationToken cancellationToken
        )
        {
            return _ingestionQueue.DequeueNextFileAsync("Documents", cancellationToken);
        }
    }
}
