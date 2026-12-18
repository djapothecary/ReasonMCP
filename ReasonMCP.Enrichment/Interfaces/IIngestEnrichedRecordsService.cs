using ReasonMCP.Core.Models;

namespace ReasonMCP.Enrichment.Interfaces
{
    public interface IIngestEnrichedRecordsService
    {
        Task<bool> IngestEnrichedCodebaseRecordAsync(
            CodebaseVectorModel record,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Deletes every Codebase record stored for <paramref name="filePath"/>, then writes
        /// <paramref name="records"/>. Returns how many old records were removed. Throws on failure.
        /// </summary>
        Task<int> ReplaceCodebaseFileRecordsAsync(
            string filePath,
            IReadOnlyList<CodebaseVectorModel> records,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Deletes every Codebase record stored for <paramref name="filePath"/>. Returns the count removed.
        /// </summary>
        Task<int> DeleteCodebaseFileRecordsAsync(
            string filePath,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Deletes every Documents record stored for <paramref name="filePath"/>, then writes
        /// <paramref name="records"/>. Returns how many old records were removed. Throws on failure.
        /// </summary>
        Task<int> ReplaceDocumentFileRecordsAsync(
            string filePath,
            IReadOnlyList<DocumentVectorModel> records,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Deletes every Documents record stored for <paramref name="filePath"/>. Returns the count removed.
        /// </summary>
        Task<int> DeleteDocumentFileRecordsAsync(
            string filePath,
            CancellationToken cancellationToken = default
        );

        Task<bool> IngestEnrichedDocumentRecordAsync(
            DocumentVectorModel record,
            CancellationToken cancellationToken = default
        );

        Task<bool> IngestEnrichedReferenceRecordAsync(
            ReferenceVectorModel record,
            CancellationToken cancellationToken = default
        );
    }
}