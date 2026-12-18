namespace ReasonMCP.Core.Enums
{
    /// <summary>
    /// Lifecycle of a row in the IngestionQueue table.
    /// The numeric values are persisted in SQLite: never renumber them.
    ///
    ///   Pending ──claim──► Converting ──► ConversionComplete ──claim──► PendingIngestion ──► Complete
    ///                          │                                              │
    ///                          └──► ConversionFailed / Failed                 └──► IngestionFailed / Failed
    ///
    /// Claimed rows (Converting, PendingIngestion) carry a ClaimedAt timestamp. A claim older than
    /// the lease timeout is returned to the state before it (crash recovery). Failed rows are
    /// re-queued until they reach the retry limit.
    ///
    /// Unsupported rows are parked: there is no chunker for their file type yet. They are never
    /// retried and do not count as failures, but stay queued so they can be revived later.
    /// </summary>
    public enum IngestionStatus
    {
        Pending = 0,               //   Waiting to be converted
        Converting = 1,            //   Claimed: currently reading/parsing/chunking
        ConversionFailed = 2,      //   Conversion failed (retried until the retry limit)
        ConversionComplete = 3,    //   Converted successfully, waiting to be embedded
        PendingIngestion = 4,      //   Claimed: currently generating embeddings and writing to SQLite
        IngestionFailed = 5,       //   Embedding/upsert failed (retried until the retry limit)
        Complete = 6,              //   100% Done
        Failed = 7,                //   Crashed with an exception (Check ErrorMessage column)
        Unsupported = 8            //   Parked: no chunker for this file type (not retried, kept for later)
    }
}
