using ReasonMCP.Core.Models;

namespace ReasonMCP.Enrichment.Interfaces
{
    public interface IDocumentsProcessor
    {
        Task<FileIngestionRecord?> GetNextDocumentFileAsync(
            CancellationToken cancellationToken
        );
    }
}
