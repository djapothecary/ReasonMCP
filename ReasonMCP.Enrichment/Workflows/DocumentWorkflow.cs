using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Enrichment.Interfaces;
using ReasonMCP.Enrichment.Strategies;

namespace ReasonMCP.Enrichment.Workflows
{
    public class DocumentWorkflow
    {
        private const string TargetStore = "Documents";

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
            var storageSettings = _storageOptions.CurrentValue;

            if (!settings.Enabled)
                return;

            //  0.  Recover abandoned claims and retry failures from earlier runs
            using (var prepScope = _scopeFactory.CreateScope())
            {
                await IngestionQueuePolicy.PrepareQueueAsync(
                    prepScope.ServiceProvider.GetRequiredService<IIngestionQueueService>(),
                    TargetStore,
                    _logger,
                    cancellationToken
                );
            }

            //  1.  Call the service to scan directories
            //  this will also perform upsert to ingestion queue
            if (settings.RunFileScan)
            {
                using var scope = _scopeFactory.CreateScope();
                var documentScanService = scope
                    .ServiceProvider
                    .GetRequiredService<IDocumentScanService>();

                _logger.LogInformation("Starting Document Scan ...");
                await documentScanService.ScanDocumentsAsync(
                    cancellationToken
                );
            }

            //  2.  Convert every Pending file until the queue is empty
            //  NOTE:   There is no Documents embedding pass yet. IDocumentsProcessor.IngestDocumentRecordAsync
            //          exists but nothing calls it, so converted documents wait in 'ConversionComplete'.
            if (settings.ProcessFiles)
            {
                using var scope = _scopeFactory.CreateScope();
                var ingestionQueue = scope
                    .ServiceProvider
                    .GetRequiredService<IIngestionQueueService>();

                var documentProcessor = scope
                    .ServiceProvider
                    .GetRequiredService<IDocumentsProcessor>();

                var strategies = scope
                    .ServiceProvider
                    .GetRequiredService<IEnumerable<IFileConverterStrategy>>();

                var fileConverter = scope
                    .ServiceProvider
                    .GetRequiredService<IFileConverterUtility>();

                var filesProcessed = 0;

                while (!cancellationToken.IsCancellationRequested)
                {
                    //  Each claim is atomic; null means nothing is left to convert
                    var fileIngestionRecord = await documentProcessor
                        .GetNextDocumentFileAsync(
                            cancellationToken
                        );

                    if (fileIngestionRecord is null)
                        break;

                    var filePath = fileIngestionRecord.FilePath;

                    try
                    {
                        //  Determine file type and what processor to use
                        var strategy = strategies.FirstOrDefault(
                            s => s.CanConvert(
                                filePath
                            )
                        );

                        if (strategy is null)
                        {
                            //  Nothing can convert this type: park it rather than fail and retry it
                            await ingestionQueue.MarkUnsupportedAsync(
                                filePath,
                                $"No converter strategy for '{Path.GetExtension(filePath)}' files (parked)",
                                cancellationToken
                            );
                            continue;
                        }

                        //  perform Enrichment
                        var convertSuccess = await strategy
                            .ConvertForIngestionAsync(
                                filePath,
                                settings.WriteConvertedOutput,
                                cancellationToken
                            );

                        //  update status
                        if (convertSuccess)
                        {
                            await ingestionQueue.MarkConversionCompleteAsync(
                                filePath,
                                cancellationToken
                            );
                        }
                        else
                        {
                            await ingestionQueue.MarkConversionFailedAsync(
                                filePath,
                                "Document record conversion failed",
                                cancellationToken
                            );
                        }

                        //  Clear original files (or not)
                        if (storageSettings.ClearOriginalFile)
                        {
                            await fileConverter.ClearOriginalFile(filePath);
                        }

                        filesProcessed++;
                        _logger.LogDebug("[DOCUMENTS]: Processed {FilePath}", filePath);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        //  Leave the claim in place: the lease reclaims it on the next run
                        throw;
                    }
                    catch (UnsupportedFileTypeException unsupported)
                    {
                        //  A converter accepted the file but has no chunker for it (e.g. ".vb")
                        await ingestionQueue.MarkUnsupportedAsync(
                            filePath,
                            unsupported.Message,
                            cancellationToken
                        );
                    }
                    catch (Exception whileEx)
                    {
                        _logger.LogError(
                            whileEx,
                            "An error occurred during Document ingestion of {FilePath}",
                            filePath
                        );

                        await ingestionQueue.MarkFailedExceptionAsync(
                            filePath,
                            whileEx.Message,
                            cancellationToken
                        );
                    }
                }

                _logger.LogInformation("[DOCUMENTS]: Conversion pass finished: {Count} file(s) processed.", filesProcessed);
            }
        }
    }
}
