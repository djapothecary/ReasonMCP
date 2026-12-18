using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Enrichment.Interfaces;
using ReasonMCP.Enrichment.Strategies;

namespace ReasonMCP.Enrichment.Workflows
{
    public class ReferenceWorkflow
    {
        private const string TargetStore = "Reference";

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IOptionsMonitor<ReferenceScanSettings> _options;
        private readonly IOptionsMonitor<StorageConfigSettings> _storageOptions;
        private readonly ILogger<ReferenceWorkflow> _logger;

        public ReferenceWorkflow(
            IServiceScopeFactory scopeFactory,
            IOptionsMonitor<ReferenceScanSettings> options,
            IOptionsMonitor<StorageConfigSettings> storageOptions,
            ILogger<ReferenceWorkflow> logger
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

            //  1.  Call service to scan directories
            //  this will also perform upsert to ingestion queue
            if (settings.RunFileScan)
            {
                using var scope = _scopeFactory.CreateScope();
                var referenceScanService = scope
                    .ServiceProvider
                    .GetRequiredService<IReferenceDataScanService>();

                _logger.LogInformation("Starting Reference Data Scan ...");

                await referenceScanService.ScanReferenceDataAsync(
                    cancellationToken
                );
            }

            //  2.  Convert every Pending file until the queue is empty
            if (settings.ProcessFiles)
            {
                using var scope = _scopeFactory.CreateScope();
                var ingestionQueue = scope
                    .ServiceProvider
                    .GetRequiredService<IIngestionQueueService>();

                var refDataProcessor = scope
                    .ServiceProvider
                    .GetRequiredService<IReferenceDataProcessor>();

                var strategies = scope
                    .ServiceProvider
                    .GetRequiredService<IEnumerable<IFileConverterStrategy>>();

                var filesProcessed = 0;

                while (!cancellationToken.IsCancellationRequested)
                {
                    //  Each claim is atomic; null means nothing is left to convert
                    var fileIngestionRecord = await refDataProcessor
                        .GetNextReferenceFileAsync(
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

                        //  perform enrichment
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
                                "Reference file conversion failed",
                                cancellationToken
                            );
                        }

                        filesProcessed++;
                        _logger.LogDebug("[REFERENCE]: Converted {FilePath}", filePath);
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
                            "An error occurred during Reference conversion of {FilePath}",
                            filePath
                        );

                        await ingestionQueue.MarkFailedExceptionAsync(
                            filePath,
                            whileEx.Message,
                            cancellationToken
                        );
                    }
                }

                _logger.LogInformation("[REFERENCE]: Conversion pass finished: {Count} file(s) processed.", filesProcessed);
            }

            //  3.  Embed every converted file until none are left
            if (settings.GenerateEmbeddings)
            {
                using var scope = _scopeFactory.CreateScope();

                var ingestionQueue = scope
                    .ServiceProvider
                    .GetRequiredService<IIngestionQueueService>();

                var refDataProcessor = scope
                    .ServiceProvider
                    .GetRequiredService<IReferenceDataProcessor>();

                var fileConverter = scope
                    .ServiceProvider
                    .GetRequiredService<IFileConverterUtility>();

                var filesEmbedded = 0;

                while (!cancellationToken.IsCancellationRequested)
                {
                    //  ConversionComplete -> PendingIngestion; null means nothing is left to embed
                    var fileToEmbed = await ingestionQueue.DequeueNextFileToEmbedAsync(
                        TargetStore,
                        cancellationToken
                    );

                    if (fileToEmbed is null)
                        break;

                    var filePath = fileToEmbed.FilePath;

                    try
                    {
                        var embedSuccess = await refDataProcessor.IngestReferenceFileRecordAsync(
                            filePath,
                            cancellationToken
                        );

                        //  4.  mark complete
                        if (embedSuccess)
                        {
                            await ingestionQueue.MarkCompleteAsync(
                                filePath,
                                cancellationToken
                            );

                            //  Clear the original (or not), only now that its content is stored
                            if (storageSettings.ClearOriginalFile)
                            {
                                await fileConverter.ClearOriginalFile(filePath);
                            }
                        }
                        else
                        {
                            await ingestionQueue.MarkIngestionFailedAsync(
                                filePath,
                                "Reference FileRecord embedding failed",
                                cancellationToken
                            );
                        }

                        filesEmbedded++;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        //  Leave the claim in place: the lease reclaims it on the next run
                        throw;
                    }
                    catch (Exception whileEx)
                    {
                        _logger.LogError(
                            whileEx,
                            "An error occurred during Reference embedding of {FilePath}",
                            filePath
                        );

                        await ingestionQueue.MarkFailedExceptionAsync(
                            filePath,
                            whileEx.Message,
                            cancellationToken
                        );
                    }
                }

                _logger.LogInformation("[REFERENCE]: Embedding pass finished: {Count} file(s) embedded.", filesEmbedded);
            }
        }
    }
}
