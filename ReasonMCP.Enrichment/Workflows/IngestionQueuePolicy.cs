using Microsoft.Extensions.Logging;
using ReasonMCP.Enrichment.Interfaces;

namespace ReasonMCP.Enrichment.Workflows
{
    /// <summary>
    /// Queue housekeeping shared by the Codebase, Document and Reference workflows.
    /// </summary>
    public static class IngestionQueuePolicy
    {
        /// <summary>
        /// A claim older than this is treated as abandoned (crashed or stopped worker).
        /// It must be longer than the slowest single file takes to convert or embed.
        /// </summary>
        public static readonly TimeSpan ClaimLease = TimeSpan.FromMinutes(30);

        /// <summary>
        /// A failed file is retried until it has failed this many times.
        /// Changing the file on disk resets its count (see UpsertToQueueAsync).
        /// </summary>
        public const int MaxRetries = 3;

        /// <summary>
        /// Recovers abandoned claims and re-queues retryable failures before a run.
        /// </summary>
        /// <param name="chunkableExtensions">
        /// Extensions that have a chunker: parked rows of these types are revived.
        /// </param>
        /// <param name="unsupportedExtensions">
        /// Extensions that are queued but have no chunker: their waiting/failed rows are parked,
        /// so the run never spends time re-failing them.
        /// </param>
        public static async Task PrepareQueueAsync(
            IIngestionQueueService ingestionQueue,
            string targetStore,
            ILogger logger,
            CancellationToken cancellationToken,
            IEnumerable<string>? chunkableExtensions = null,
            IEnumerable<string>? unsupportedExtensions = null
        )
        {
            //  Revive first, then park: an extension in both lists ends up parked
            var revived = chunkableExtensions is null
                ? 0
                : await ingestionQueue.ReviveParkedByExtensionAsync(targetStore, chunkableExtensions, cancellationToken);

            var parked = unsupportedExtensions is null
                ? 0
                : await ingestionQueue.ParkByExtensionAsync(targetStore, unsupportedExtensions, cancellationToken);

            var reclaimed = await ingestionQueue.ReclaimStaleClaimsAsync(
                targetStore,
                ClaimLease,
                cancellationToken
            );

            var requeued = await ingestionQueue.RequeueFailedAsync(
                targetStore,
                MaxRetries,
                cancellationToken
            );

            if (revived > 0 || parked > 0 || reclaimed > 0 || requeued > 0)
            {
                logger.LogInformation(
                    "[QUEUE]: {Store}: revived {Revived} parked file(s), parked {Parked} unsupported file(s), reclaimed {Reclaimed} abandoned claim(s), re-queued {Requeued} failed file(s).",
                    targetStore,
                    revived,
                    parked,
                    reclaimed,
                    requeued
                );
            }
        }
    }
}
