namespace ReasonMCP.Enrichment.Interfaces
{
    /// <summary>
    /// Reads a document from disk as Markdown or plain text, in memory, ready for chunking.
    /// </summary>
    public interface IDocumentTextExtractor
    {
        /// <summary>
        /// True when <paramref name="filePath"/> is a type this extractor can read.
        /// </summary>
        bool CanExtract(string filePath);

        /// <summary>
        /// Returns the document's text. Throws <see cref="Strategies.UnsupportedFileTypeException"/>
        /// for a type it cannot read.
        /// </summary>
        Task<string> ExtractAsync(
            string filePath,
            CancellationToken cancellationToken = default
        );
    }
}
