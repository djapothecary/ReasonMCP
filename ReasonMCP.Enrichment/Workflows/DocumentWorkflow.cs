using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Enums;
using ReasonMCP.Enrichment.Interfaces;
using ReasonMCP.Enrichment.Strategies;

namespace ReasonMCP.Enrichment.Workflows
{
    /// <summary>
    /// Documents: scan the configured folders into the queue, then ingest each queued file
    /// in a single pass (extract, chunk, embed, store). A file goes Pending, Converting, Complete.
    /// </summary>
    public class DocumentWorkflow
    {
        private const string TargetStore = "Documents";

        /// <summary>
        /// Debug Markdown output goes in this folder next to documents.db, never next to the
        /// source files: the scanner skips it, so it is never ingested as a document itself.
        /// </summary>
        public const string ConvertedOutputFolderName = "ConvertedMarkdown";

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IOptionsMonitor<DocumentScanSettings> _options;
        private readonly IOptionsMonitor<StorageConfigSettings> _storageOptions;
        private readonly ILogger<DocumentWorkflow> _logger;

        public DocumentWorkflow(
            IServiceScopeFactory scopeFactory,
            IOptionsMonitor<DocumentScanSettings> options,
            IOptionsMonitor<StorageConfigSettings> storageOptions,
            ILogger<DocumentWorkflow> logger
        )
        {
            _scopeFactory = scopeFactory;
            _options = options;
            _storageOptions = storageOptions;
            _logger = logger;
        }

        public async Task RunAsync(
            CancellationToken cancellationToken = default
        )
        {
            //  Read the live settings each run so config reloads take effect
            var settings = _options.CurrentValue;

            if (!settings.Enabled)
                return;

            //  0.  Recover abandoned claims and retry failures from earlier runs
            using (var prepScope = _scopeFactory.CreateScope())
            {
                var queue = prepScope.ServiceProvider.GetRequiredService<IIngestionQueueService>();

                await IngestionQueuePolicy.PrepareQueueAsync(queue, TargetStore, _logger, cancellationToken);

                //  Documents used to convert to Markdown first and embed in a second step that never
                //  existed, so rows left in these states were never embedded. They are ingested again
                //  in one pass; the new flow never leaves a Documents row in either state.
                var reset = await queue.ResetToPendingAsync(
                    TargetStore,
                    [IngestionStatus.ConversionComplete, IngestionStatus.PendingIngestion],
                    cancellationToken
                );

                if (reset > 0)
                {
                    _logger.LogInformation("[DOCUMENTS]: {Count} previously converted file(s) queued for ingestion.", reset);
                }
            }

            //  1.  Scan the folders into the queue (also removes rows for files that are gone)
            if (settings.RunFileScan)
            {
                using var scope = _scopeFactory.CreateScope();
                _logger.LogInformation("Starting Document Scan ...");
                await scope.ServiceProvider
                    .GetRequiredService<IDocumentScanService>()
                    .ScanDocumentsAsync(cancellationToken);
            }

            //  2.  Ingest every Pending file until the queue is empty
            if (settings.ProcessFiles)
            {
                await IngestQueuedFilesAsync(settings, cancellationToken);
            }
        }

        private async Task IngestQueuedFilesAsync(
            DocumentScanSettings settings,
            CancellationToken cancellationToken
        )
        {
            using var scope = _scopeFactory.CreateScope();
            var ingestionQueue = scope.ServiceProvider.GetRequiredService<IIngestionQueueService>();
            var documentProcessor = scope.ServiceProvider.GetRequiredService<IDocumentsProcessor>();
            var documentIngest = scope.ServiceProvider.GetRequiredService<IDocumentRecordIngestionService>();

            string? debugOutputDirectory = null;
            if (settings.WriteConvertedOutput)
            {
                var dbDirectory = Path.GetDirectoryName(Path.GetFullPath(_storageOptions.CurrentValue.DocumentsDbPath));
                debugOutputDirectory = Path.Combine(dbDirectory ?? ".", ConvertedOutputFolderName);
            }

            var filesProcessed = 0;
            var chunksWritten = 0;

            while (!cancellationToken.IsCancellationRequested)
            {
                //  Each claim is atomic; null means nothing is left to ingest
                var fileIngestionRecord = await documentProcessor.GetNextDocumentFileAsync(cancellationToken);

                if (fileIngestionRecord is null)
                    break;

                var filePath = fileIngestionRecord.FilePath;

                try
                {
                    chunksWritten += await documentIngest.IngestFileAsync(
                        filePath,
                        settings.BatchSize,
                        debugOutputDirectory,
                        cancellationToken
                    );

                    await ingestionQueue.MarkCompleteAsync(filePath, cancellationToken);
                    filesProcessed++;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    //  Leave the claim in place: the lease reclaims it on the next run
                    throw;
                }
                catch (UnsupportedFileTypeException unsupported)
                {
                    //  No extractor for this type: park it rather than fail and retry it
                    await ingestionQueue.MarkUnsupportedAsync(filePath, unsupported.Message, cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "[DOCUMENTS]: Ingestion failed for {FilePath}", filePath);
                    await ingestionQueue.MarkFailedExceptionAsync(filePath, ex.Message, cancellationToken);
                }
            }

            _logger.LogInformation(
                "[DOCUMENTS]: Ingestion pass finished: {Files} file(s), {Chunks} chunk(s).",
                filesProcessed,
                chunksWritten
            );
        }
    }
}
