using Dapper;
using ReasonMCP.Core.Enums;
using ReasonMCP.Core.Interfaces;
using ReasonMCP.Core.Models;
using IIngestionQueueService = ReasonMCP.Enrichment.Interfaces.IIngestionQueueService;

namespace ReasonMCP.Enrichment.Services
{
    /// <summary>
    /// SQLite-backed ingestion queue. See <see cref="IngestionStatus"/> for the state machine.
    ///
    /// Every claim is a single atomic <c>UPDATE ... RETURNING</c> statement, so two workers can never
    /// claim the same row. (SQLite still takes its database-wide write lock for the statement:
    /// this is atomic, not lock-free.)
    /// </summary>
    public class DapperIngestionQueueService : IIngestionQueueService
    {
        private readonly IIngestionQueueDbConnectionFactory _connectionFactory;

        public DapperIngestionQueueService(IIngestionQueueDbConnectionFactory connectionFactory)
        {
            _connectionFactory = connectionFactory;
        }

        //  The SQLite "UPSERT": a new file is inserted as Pending.
        //  An existing file is reset to Pending ONLY if its LastModified is strictly newer,
        //  which also clears its retry count, error and claim.
        private const string UpsertSql = @"
            INSERT INTO IngestionQueue (
                FilePath,
                TargetStore,
                Status,
                LastModified,
                RetryCount
            ) VALUES (
                @FilePath,
                @TargetStore,
                @Pending,
                @LastModified,
                0
            ) ON CONFLICT(FilePath) DO UPDATE SET
                TargetStore  = excluded.TargetStore,
                Status       = CASE WHEN excluded.LastModified > IngestionQueue.LastModified THEN @Pending ELSE IngestionQueue.Status END,
                RetryCount   = CASE WHEN excluded.LastModified > IngestionQueue.LastModified THEN 0 ELSE IngestionQueue.RetryCount END,
                ErrorMessage = CASE WHEN excluded.LastModified > IngestionQueue.LastModified THEN NULL ELSE IngestionQueue.ErrorMessage END,
                ClaimedAt    = CASE WHEN excluded.LastModified > IngestionQueue.LastModified THEN NULL ELSE IngestionQueue.ClaimedAt END,
                LastModified = CASE WHEN excluded.LastModified > IngestionQueue.LastModified THEN excluded.LastModified ELSE IngestionQueue.LastModified END;";

        public async Task UpsertToQueueAsync(
            string filePath,
            string targetStore,
            DateTime lastModified,
            CancellationToken cancellationToken = default
        )
        {
            await ExecuteAsync(UpsertSql, new
            {
                FilePath = filePath,
                TargetStore = targetStore,
                Pending = (int)IngestionStatus.Pending,
                LastModified = lastModified.ToString("O") //    Store as ISO 8601 string
            }, cancellationToken);
        }

        public async Task<int> UpsertManyToQueueAsync(
            IEnumerable<(string FilePath, DateTime LastModified)> files,
            string targetStore,
            CancellationToken cancellationToken = default
        )
        {
            var rows = files
                .Select(f => new
                {
                    f.FilePath,
                    TargetStore = targetStore,
                    Pending = (int)IngestionStatus.Pending,
                    LastModified = f.LastModified.ToString("O")
                })
                .ToList();

            if (rows.Count == 0)
                return 0;

            //  One transaction for the whole batch: one disk sync instead of one per file
            using var connection = _connectionFactory.CreateConnection();
            using var transaction = connection.BeginTransaction();

            var affected = await connection.ExecuteAsync(
                new CommandDefinition(UpsertSql, rows, transaction, cancellationToken: cancellationToken)
            );

            transaction.Commit();
            return affected;
        }

        public async Task<IReadOnlyList<string>> RemoveMissingFromQueueAsync(
            string targetStore,
            IReadOnlySet<string> presentFilePaths,
            CancellationToken cancellationToken = default
        )
        {
            using var connection = _connectionFactory.CreateConnection();

            var queued = await connection.QueryAsync<string>(
                new CommandDefinition(
                    "SELECT FilePath FROM IngestionQueue WHERE TargetStore = @TargetStore;",
                    new { TargetStore = targetStore },
                    cancellationToken: cancellationToken
                )
            );

            var missing = queued.Where(path => !presentFilePaths.Contains(path)).ToList();
            if (missing.Count == 0)
                return missing;

            using var transaction = connection.BeginTransaction();
            await connection.ExecuteAsync(
                new CommandDefinition(
                    "DELETE FROM IngestionQueue WHERE FilePath = @FilePath AND TargetStore = @TargetStore;",
                    missing.Select(path => new { FilePath = path, TargetStore = targetStore }),
                    transaction,
                    cancellationToken: cancellationToken
                )
            );

            transaction.Commit();
            return missing;
        }

        public Task<int> ResetToPendingAsync(
            string targetStore,
            IEnumerable<IngestionStatus> fromStatuses,
            CancellationToken cancellationToken = default
        )
        {
            const string sql = @"
                UPDATE IngestionQueue
                SET Status       = @Pending,
                    RetryCount   = 0,
                    ErrorMessage = NULL,
                    ClaimedAt    = NULL
                WHERE TargetStore = @TargetStore
                  AND Status IN @FromStatuses;";

            return ExecuteAsync(sql, new
            {
                TargetStore = targetStore,
                Pending = (int)IngestionStatus.Pending,
                FromStatuses = fromStatuses.Select(s => (int)s).ToArray()
            }, cancellationToken);
        }

        public Task<FileIngestionRecord?> DequeueNextFileAsync(
            string targetStore,
            CancellationToken cancellationToken = default
        )
        {
            //  Pending -> Converting
            return ClaimNextAsync(
                targetStore,
                IngestionStatus.Pending,
                IngestionStatus.Converting,
                cancellationToken
            );
        }

        public Task<FileIngestionRecord?> DequeueNextFileToEmbedAsync(
            string targetStore,
            CancellationToken cancellationToken = default
        )
        {
            //  ConversionComplete -> PendingIngestion (embedding in progress)
            return ClaimNextAsync(
                targetStore,
                IngestionStatus.ConversionComplete,
                IngestionStatus.PendingIngestion,
                cancellationToken
            );
        }

        public Task MarkConversionCompleteAsync(
            string filePath,
            CancellationToken cancellationToken = default
        )
        {
            return SetStatusAsync(filePath, IngestionStatus.ConversionComplete, cancellationToken);
        }

        public Task MarkCompleteAsync(
            string filePath,
            CancellationToken cancellationToken = default
        )
        {
            return SetStatusAsync(filePath, IngestionStatus.Complete, cancellationToken);
        }

        public Task MarkConversionFailedAsync(
            string filePath,
            string errorMessage,
            CancellationToken cancellationToken = default
        )
        {
            return SetFailedAsync(filePath, IngestionStatus.ConversionFailed, errorMessage, cancellationToken);
        }

        public Task MarkIngestionFailedAsync(
            string filePath,
            string errorMessage,
            CancellationToken cancellationToken = default
        )
        {
            return SetFailedAsync(filePath, IngestionStatus.IngestionFailed, errorMessage, cancellationToken);
        }

        public Task MarkFailedExceptionAsync(
            string filePath,
            string errorMessage,
            CancellationToken cancellationToken = default
        )
        {
            return SetFailedAsync(filePath, IngestionStatus.Failed, errorMessage, cancellationToken);
        }

        public async Task MarkUnsupportedAsync(
            string filePath,
            string reason,
            CancellationToken cancellationToken = default
        )
        {
            //  Parked, not failed: the retry count is left alone
            const string sql = @"
                UPDATE IngestionQueue
                SET Status = @Unsupported,
                    ErrorMessage = @Reason,
                    ClaimedAt = NULL
                WHERE FilePath = @FilePath;";

            await ExecuteAsync(sql, new
            {
                FilePath = filePath,
                Reason = reason,
                Unsupported = (int)IngestionStatus.Unsupported
            }, cancellationToken);
        }

        public async Task<int> ParkByExtensionAsync(
            string targetStore,
            IEnumerable<string> extensions,
            CancellationToken cancellationToken = default
        )
        {
            //  Waiting or failed rows of a type nobody can chunk are parked before they are
            //  claimed, so a run never spends time re-failing them.
            const string sql = @"
                UPDATE IngestionQueue
                SET Status = @Unsupported,
                    ErrorMessage = @Reason,
                    ClaimedAt = NULL
                WHERE TargetStore = @TargetStore
                AND Status IN (@Pending, @ConversionFailed, @Failed)
                AND substr(lower(FilePath), -length(@Extension)) = @Extension;";

            var parked = 0;

            foreach (var extension in NormalizeExtensions(extensions))
            {
                parked += await ExecuteAsync(sql, new
                {
                    TargetStore = targetStore,
                    Extension = extension,
                    Reason = $"No chunker for '{extension}' files yet (parked)",
                    Unsupported = (int)IngestionStatus.Unsupported,
                    Pending = (int)IngestionStatus.Pending,
                    ConversionFailed = (int)IngestionStatus.ConversionFailed,
                    Failed = (int)IngestionStatus.Failed
                }, cancellationToken);
            }

            return parked;
        }

        public async Task<int> ReviveParkedByExtensionAsync(
            string targetStore,
            IEnumerable<string> extensions,
            CancellationToken cancellationToken = default
        )
        {
            //  A chunker now exists for these types: give parked rows a fresh start
            const string sql = @"
                UPDATE IngestionQueue
                SET Status = @Pending,
                    RetryCount = 0,
                    ErrorMessage = NULL,
                    ClaimedAt = NULL
                WHERE TargetStore = @TargetStore
                AND Status = @Unsupported
                AND substr(lower(FilePath), -length(@Extension)) = @Extension;";

            var revived = 0;

            foreach (var extension in NormalizeExtensions(extensions))
            {
                revived += await ExecuteAsync(sql, new
                {
                    TargetStore = targetStore,
                    Extension = extension,
                    Pending = (int)IngestionStatus.Pending,
                    Unsupported = (int)IngestionStatus.Unsupported
                }, cancellationToken);
            }

            return revived;
        }

        public async Task<int> ReclaimStaleClaimsAsync(
            string targetStore,
            TimeSpan leaseTimeout,
            CancellationToken cancellationToken = default
        )
        {
            //  A claim with no timestamp (written before ClaimedAt existed) or an expired one
            //  belongs to a worker that crashed or was stopped: hand the row back.
            //  Converting -> Pending, PendingIngestion -> ConversionComplete
            const string sql = @"
                UPDATE IngestionQueue
                SET Status = CASE Status WHEN @Converting THEN @Pending ELSE @ConversionComplete END,
                    ClaimedAt = NULL
                WHERE TargetStore = @TargetStore
                AND Status IN (@Converting, @PendingIngestion)
                AND (ClaimedAt IS NULL OR ClaimedAt < @Cutoff);";

            return await ExecuteAsync(sql, new
            {
                TargetStore = targetStore,
                Pending = (int)IngestionStatus.Pending,
                Converting = (int)IngestionStatus.Converting,
                ConversionComplete = (int)IngestionStatus.ConversionComplete,
                PendingIngestion = (int)IngestionStatus.PendingIngestion,
                Cutoff = DateTime.UtcNow.Subtract(leaseTimeout).ToString("O")
            }, cancellationToken);
        }

        public async Task<int> RequeueFailedAsync(
            string targetStore,
            int maxRetries,
            CancellationToken cancellationToken = default
        )
        {
            //  IngestionFailed -> ConversionComplete (retry the embedding only)
            //  ConversionFailed / Failed -> Pending (retry from the start)
            //  RetryCount is kept, so a file stops after maxRetries attempts until it changes on disk.
            const string sql = @"
                UPDATE IngestionQueue
                SET Status = CASE Status WHEN @IngestionFailed THEN @ConversionComplete ELSE @Pending END,
                    ClaimedAt = NULL
                WHERE TargetStore = @TargetStore
                AND Status IN (@ConversionFailed, @IngestionFailed, @Failed)
                AND RetryCount < @MaxRetries;";

            return await ExecuteAsync(sql, new
            {
                TargetStore = targetStore,
                MaxRetries = maxRetries,
                Pending = (int)IngestionStatus.Pending,
                ConversionComplete = (int)IngestionStatus.ConversionComplete,
                ConversionFailed = (int)IngestionStatus.ConversionFailed,
                IngestionFailed = (int)IngestionStatus.IngestionFailed,
                Failed = (int)IngestionStatus.Failed
            }, cancellationToken);
        }

        public Task<int> GetCountDocumentsIngestedRecordsAsync(
            string targetStore,
            CancellationToken cancellationToken = default
        )
        {
            return CountByStatusAsync(targetStore, IngestionStatus.Complete, cancellationToken);
        }

        public Task<int> GetCountIngestedRecordsAsync(
            string targetStore,
            CancellationToken cancellationToken = default
        )
        {
            return CountByStatusAsync(targetStore, IngestionStatus.Pending, cancellationToken);
        }

        public Task<int> GetCountConvertedRecordsAsync(
            string targetStore,
            CancellationToken cancellationToken = default
        )
        {
            return CountByStatusAsync(targetStore, IngestionStatus.ConversionComplete, cancellationToken);
        }

        // ============= Helpers =============

        private async Task<FileIngestionRecord?> ClaimNextAsync(
            string targetStore,
            IngestionStatus from,
            IngestionStatus to,
            CancellationToken cancellationToken
        )
        {
            //  The Atomic Dequeue: finds the next row in 'from', moves it to 'to', stamps the claim
            //  and returns the updated row in a SINGLE statement.
            const string sql = @"
                UPDATE IngestionQueue
                SET Status = @To,
                    ClaimedAt = @Now
                WHERE FilePath = (
                    SELECT
                        FilePath
                    FROM
                        IngestionQueue
                    WHERE
                        Status = @From
                    AND
                        TargetStore = @TargetStore
                    ORDER BY
                        LastModified DESC
                    LIMIT 1
                )
                AND Status = @From
                RETURNING *;";

            using var connection = _connectionFactory.CreateConnection();

            return await connection.QueryFirstOrDefaultAsync<FileIngestionRecord>(
                new CommandDefinition(sql, new
                {
                    TargetStore = targetStore,
                    From = (int)from,
                    To = (int)to,
                    Now = DateTime.UtcNow.ToString("O")
                }, cancellationToken: cancellationToken)
            );
        }

        private Task<int> SetStatusAsync(
            string filePath,
            IngestionStatus status,
            CancellationToken cancellationToken
        )
        {
            const string sql = @"
                UPDATE IngestionQueue
                SET Status = @Status,
                    ClaimedAt = NULL
                WHERE FilePath = @FilePath;";

            return ExecuteAsync(sql, new
            {
                FilePath = filePath,
                Status = (int)status
            }, cancellationToken);
        }

        private Task<int> SetFailedAsync(
            string filePath,
            IngestionStatus status,
            string errorMessage,
            CancellationToken cancellationToken
        )
        {
            const string sql = @"
                UPDATE IngestionQueue
                SET Status = @Status,
                    ErrorMessage = @ErrorMessage,
                    RetryCount = RetryCount + 1,
                    ClaimedAt = NULL
                WHERE FilePath = @FilePath;";

            return ExecuteAsync(sql, new
            {
                FilePath = filePath,
                Status = (int)status,
                ErrorMessage = errorMessage
            }, cancellationToken);
        }

        private async Task<int> CountByStatusAsync(
            string targetStore,
            IngestionStatus status,
            CancellationToken cancellationToken
        )
        {
            const string sql = @"
                SELECT
                    COUNT(*)
                FROM
                    IngestionQueue
                WHERE
                    Status = @Status
                AND
                    TargetStore = @TargetStore;";

            using var connection = _connectionFactory.CreateConnection();
            return await connection.ExecuteScalarAsync<int>(
                new CommandDefinition(sql, new
                {
                    TargetStore = targetStore,
                    Status = (int)status
                }, cancellationToken: cancellationToken)
            );
        }

        private static IEnumerable<string> NormalizeExtensions(IEnumerable<string> extensions)
        {
            //  ".VB" / "vb" -> ".vb" (matched as an exact, case-insensitive suffix)
            return extensions
                .Where(e => !string.IsNullOrWhiteSpace(e))
                .Select(e => e.Trim().ToLowerInvariant())
                .Select(e => e.StartsWith('.') ? e : "." + e)
                .Distinct();
        }

        private async Task<int> ExecuteAsync(
            string sql,
            object parameters,
            CancellationToken cancellationToken
        )
        {
            using var connection = _connectionFactory.CreateConnection();
            return await connection.ExecuteAsync(
                new CommandDefinition(sql, parameters, cancellationToken: cancellationToken)
            );
        }
    }
}
