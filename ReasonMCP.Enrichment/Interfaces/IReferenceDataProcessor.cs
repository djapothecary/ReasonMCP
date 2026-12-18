using ReasonMCP.Core.Models;

namespace ReasonMCP.Enrichment.Interfaces
{
    public interface IReferenceDataProcessor
    {
        Task<FileIngestionRecord?> GetNextReferenceFileAsync(
            CancellationToken cancellationToken
        );

        Task<bool> IngestReferenceFileRecordAsync(
            string filePath,
            CancellationToken cancellationToken = default
        );

        Task GetFileForUpsertAsync(
            string filePath,
            CancellationToken cancellationToken = default
        );

        Task<string> ConvertToMarkdownPathAsync(
            string filePath
        );
    }
}