namespace ReasonMCP.Enrichment.Strategies
{
    /// <summary>
    /// Thrown by a converter strategy that accepts a file extension but has no chunker for it
    /// (e.g. ".vb" is a configured source extension, but only C# and TypeScript/JavaScript have chunkers).
    /// The workflows park such files as 'Unsupported' instead of counting them as failures.
    /// </summary>
    public sealed class UnsupportedFileTypeException : Exception
    {
        public UnsupportedFileTypeException(string filePath)
            : base($"No chunker for '{Path.GetExtension(filePath)}' files yet (parked)")
        {
            FilePath = filePath;
        }

        public string FilePath { get; }
    }
}
