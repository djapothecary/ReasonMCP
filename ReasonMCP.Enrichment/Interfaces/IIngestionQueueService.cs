using ReasonMCP.Core.Enums;
using ReasonMCP.Core.Models;

namespace ReasonMCP.Enrichment.Interfaces
{
    public interface IIngestionQueueService
    {
        /// <summary>
        /// Inserts the file into the queue. If it already exists, updates it ONLY IF
        /// the LastModified date is newer than what is in the database.
        /// </summary>
        Task UpsertToQueueAsync(
            string filePath,
            string TargetStore,
            DateTime lastModified,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Claims the next 'ConversionComplete' file and moves it to 'PendingIngestion' (embedding in progress).
        /// Returns null when there is nothing left to embed.
        /// </summary>
        /// <param name="targetStore"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task<FileIngestionRecord?> DequeueNextFileToEmbedAsync(
            string targetStore,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Claims the next 'Pending' file and moves it to 'Converting' in one atomic statement.
        /// Returns null when the queue has nothing pending.
        /// </summary>
        /// <summary>
        /// Upserts many files in one transaction, with the same rules as <see cref="UpsertToQueueAsync"/>.
        /// </summary>
        Task<int> UpsertManyToQueueAsync(
            IEnumerable<(string FilePath, DateTime LastModified)> files,
            string targetStore,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Deletes the store's queue rows whose file is not in <paramref name="presentFilePaths"/>
        /// (deleted, moved or now excluded) and returns their paths.
        /// </summary>
        Task<IReadOnlyList<string>> RemoveMissingFromQueueAsync(
            string targetStore,
            IReadOnlySet<string> presentFilePaths,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Moves the store's rows in any of <paramref name="fromStatuses"/> back to Pending with a clean retry count.
        /// </summary>
        Task<int> ResetToPendingAsync(
            string targetStore,
            IEnumerable<IngestionStatus> fromStatuses,
            CancellationToken cancellationToken = default
        );

        Task<FileIngestionRecord?> DequeueNextFileAsync(
            string targetStore,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Marks the file as converted and ready to embed ('ConversionComplete').
        /// </summary>
        Task MarkConversionCompleteAsync(
            string filePath,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Marks the file as successfully vector-embedded and complete.
        /// </summary>
        Task MarkCompleteAsync(
            string filePath,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Marks the file as Conversion failed, increments retry count, and saves the error message.
        /// </summary>
        Task MarkConversionFailedAsync(
            string filePath,
            string errorMessage,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Marks the file as failed Ingestion, increments retry count, and saves the error message.
        /// </summary>
        Task MarkIngestionFailedAsync(
            string filePath,
            string errorMessage,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Marks the file as failed due to an exception, increments retry count, and saves the error message.
        /// </summary>
        Task MarkFailedExceptionAsync(
            string filePath,
            string errorMessage,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Parks the file as 'Unsupported': no chunker exists for its type yet.
        /// Not a failure: the retry count is unchanged and the row is never retried automatically.
        /// </summary>
        Task MarkUnsupportedAsync(
            string filePath,
            string reason,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Parks waiting or failed rows whose file extension is in <paramref name="extensions"/>.
        /// </summary>
        /// <returns>The number of rows parked.</returns>
        Task<int> ParkByExtensionAsync(
            string targetStore,
            IEnumerable<string> extensions,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Returns parked rows whose extension is in <paramref name="extensions"/> to 'Pending'
        /// with a fresh retry count (used once a chunker for that type exists).
        /// </summary>
        /// <returns>The number of rows revived.</returns>
        Task<int> ReviveParkedByExtensionAsync(
            string targetStore,
            IEnumerable<string> extensions,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Returns any claim ('Converting' or 'PendingIngestion') older than <paramref name="leaseTimeout"/>
        /// (or with no claim time) to the state before it. Recovers rows left behind by a crash or stop.
        /// </summary>
        /// <returns>The number of rows reclaimed.</returns>
        Task<int> ReclaimStaleClaimsAsync(
            string targetStore,
            TimeSpan leaseTimeout,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Re-queues failed rows whose RetryCount is below <paramref name="maxRetries"/>:
        /// 'IngestionFailed' goes back to 'ConversionComplete', other failures back to 'Pending'.
        /// </summary>
        /// <returns>The number of rows re-queued.</returns>
        Task<int> RequeueFailedAsync(
            string targetStore,
            int maxRetries,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Returns the count of records that are fully ingested ('Complete')
        /// </summary>
        /// <param name="targetStore"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task<int> GetCountDocumentsIngestedRecordsAsync(
            string targetStore,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Returns the count of files waiting to be converted ('Pending')
        /// </summary>
        /// <param name="targetStore"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task<int> GetCountIngestedRecordsAsync(
            string targetStore,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Returns the count of files converted and waiting to be embedded ('ConversionComplete')
        /// </summary>
        /// <param name="targetStore"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        Task<int> GetCountConvertedRecordsAsync(
            string targetStore,
            CancellationToken cancellationToken = default
        );
    }
}