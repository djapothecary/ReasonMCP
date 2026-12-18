namespace ReasonMCP.Enrichment.Interfaces
{
    public interface IDocumentRecordIngestionService
    {
        /// <summary>
        /// Extracts, chunks and embeds one document, then replaces everything stored for it in the
        /// Documents store, in one pass. Returns the number of chunks written (0 for an empty file).
        /// Throws on failure, leaving the file's previous chunks in place.
        /// </summary>
        /// <param name="embeddingBatchSize">Chunks sent to the embedding model per request.</param>
        /// <param name="debugOutputDirectory">When set, also writes the chunks as Markdown here.</param>
        Task<int> IngestFileAsync(
            string filePath,
            int embeddingBatchSize,
            string? debugOutputDirectory = null,
            CancellationToken cancellationToken = default
        );
    }
}
