using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Interfaces;

namespace ReasonMCP.Core.Data
{
    public class IngestionQueueDbConnectionFactory : IIngestionQueueDbConnectionFactory
    {
        /// <summary>
        /// How long a statement waits for another writer's lock before failing with SQLITE_BUSY.
        /// The Codebase, Document and Reference workflows write to this queue concurrently.
        /// </summary>
        private const int BusyTimeoutSeconds = 30;

        private readonly string _connectionString;
        private readonly ILogger<IngestionQueueDbConnectionFactory> _logger;

        public IngestionQueueDbConnectionFactory(
            IOptionsMonitor<StorageConfigSettings> config,
            ILogger<IngestionQueueDbConnectionFactory> logger
        )
        {
            //  No "Cache=Shared": shared-cache mode is discouraged by Microsoft.Data.Sqlite and adds
            //  table-level locking on top of SQLite's own. WAL (set by the initializer) gives
            //  concurrent readers alongside a single writer instead.
            _connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = SqliteFileLocation.EnsureDirectoryFor(config.CurrentValue.IngestionQueueDbPath),
                Mode = SqliteOpenMode.ReadWriteCreate,
                DefaultTimeout = BusyTimeoutSeconds
            }.ToString();

            _logger = logger;
        }

        public SqliteConnection CreateConnection()
        {
            //  The queue is plain SQL in its own database file: it does not need the
            //  sqlite-vec extension (which was also loaded from a Windows-only path).
            var connection = new SqliteConnection(_connectionString);
            connection.Open();

            //  busy_timeout is per connection: wait for a competing writer instead of failing at once
            using var pragma = connection.CreateCommand();
            pragma.CommandText = $"PRAGMA busy_timeout = {BusyTimeoutSeconds * 1000};";
            pragma.ExecuteNonQuery();

            return connection;
        }
    }
}
