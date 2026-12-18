using Dapper;
using Microsoft.Extensions.Logging;
using ReasonMCP.Core.Interfaces;

namespace ReasonMCP.Core.Data
{
    public class IngestionQueueDbInitializer
    {
        private readonly IIngestionQueueDbConnectionFactory _connectionFactory;
        private readonly ILogger<IngestionQueueDbInitializer> _logger;

        public IngestionQueueDbInitializer(
            IIngestionQueueDbConnectionFactory factory,
            ILogger<IngestionQueueDbInitializer> logger
        )
        {
            _connectionFactory = factory;
            _logger = logger;
        }

        public async Task InitializeIngestionQueueDbAsync()
        {
            _logger.LogInformation("Initializing SQLite Databases ...");

            try
            {
                using var connection = _connectionFactory.CreateConnection();

                //  0.  WAL lets the three workflows read while one of them writes.
                //  journal_mode is stored in the database file, so this only needs to run once.
                var journalMode = await connection.ExecuteScalarAsync<string>("PRAGMA journal_mode = WAL;");
                _logger.LogInformation("IngestionQueue journal mode: {JournalMode}", journalMode);

                //  1.  Create Standard table for FileIngestion queue
                _logger.LogInformation("Creating IngestionQueue for file processing ...");

                await connection.ExecuteAsync(@"
                    CREATE TABLE IF NOT EXISTS IngestionQueue (
                        FilePath TEXT PRIMARY KEY,
                        TargetStore TEXT,
                        Status INTEGER NOT NULL,
                        LastModified TEXT NOT NULL,
                        RetryCount INTEGER DEFAULT 0,
                        ErrorMessage TEXT,
                        ClaimedAt TEXT
                    );");

                //  2.  Migrate databases created before claims were time-stamped.
                //  Existing claimed rows keep ClaimedAt = NULL, which the reclaim step treats as abandoned.
                var columns = await connection.QueryAsync<string>(
                    "SELECT name FROM pragma_table_info('IngestionQueue');");

                if (!columns.Contains("ClaimedAt", StringComparer.OrdinalIgnoreCase))
                {
                    _logger.LogInformation("Migrating IngestionQueue: adding ClaimedAt column ...");
                    await connection.ExecuteAsync("ALTER TABLE IngestionQueue ADD COLUMN ClaimedAt TEXT;");
                }

                //  3.  Every dequeue filters by TargetStore + Status
                await connection.ExecuteAsync(@"
                    CREATE INDEX IF NOT EXISTS IX_IngestionQueue_Store_Status
                    ON IngestionQueue (TargetStore, Status, LastModified);");
            }
            catch (Exception ex)
            {
                //  Safely print to stderr and prevent crashes from a polluted MCP stream
                _logger.LogCritical(ex, "[DATABASE_INIT_ERROR] Failed to initialize the IngestionQueue database.");

                //  Re-throw to crash the app intentionally if the Database is dead.
                throw;
            }
        }
    }
}
