namespace ReasonMCP.Enrichment.Interfaces
{
    public interface IDocumentScanService
    {
        /// <summary>
        /// Walks every configured root, queues the documents found and, when every root was
        /// reachable, removes queue rows and stored chunks for documents that are gone.
        /// </summary>
        Task ScanDocumentsAsync(
            CancellationToken cancellationToken = default
        );
    }
}
