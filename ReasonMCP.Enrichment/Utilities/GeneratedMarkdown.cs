namespace ReasonMCP.Enrichment.Utilities
{
    /// <summary>
    /// The enriched Markdown files the reference pipeline writes to a "Markdowns" folder beside the
    /// source file. They share that folder name with other projects' files, so ownership is decided
    /// by the first line the pipeline writes, never by location alone.
    /// </summary>
    public static class GeneratedMarkdown
    {
        public const string FirstLine = "RAG Ingestion Data";
        public const string OutputFolder = "Markdowns";
        public const string ProcessedFolder = "Processed";

        /// <summary>
        /// Moves one generated file from its "Markdowns" folder to the "Processed" folder next to it.
        /// Does nothing, and returns false, if the pipeline did not write the file or if the move
        /// would replace a file it did not write.
        /// </summary>
        public static bool TryMoveToProcessed(string filePath)
        {
            var file = new FileInfo(filePath);

            if (!string.Equals(file.Directory?.Name, OutputFolder, StringComparison.OrdinalIgnoreCase)
                || file.Directory!.Parent is null
                || !IsGenerated(filePath))
            {
                return false;
            }

            var processedFolder = Path.Combine(file.Directory.Parent.FullName, ProcessedFolder);
            var target = Path.Combine(processedFolder, file.Name);

            if (File.Exists(target) && !IsGenerated(target))
            {
                return false;
            }

            Directory.CreateDirectory(processedFolder);
            file.MoveTo(target, overwrite: true);
            return true;
        }

        private static bool IsGenerated(string filePath) =>
            File.Exists(filePath) && File.ReadLines(filePath).FirstOrDefault() == FirstLine;
    }
}
