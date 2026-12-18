using ReasonMCP.Core.Models;
using ReasonMCP.Core.Records;

namespace ReasonMCP.Enrichment.Interfaces
{
    public interface ICodebaseRecordIngestionService
    {
        /// <summary>
        /// Embeds a file's chunks and replaces everything previously stored for that file.
        /// Re-ingesting a file (retry, change on disk, crash recovery) never duplicates chunks.
        /// </summary>
        Task<bool> CodebaseChunkUpsertAsync(
            string filePath,
            IEnumerable<CodeChunk> chunks,
            CancellationToken cancellationToken = default
        );
    }
}