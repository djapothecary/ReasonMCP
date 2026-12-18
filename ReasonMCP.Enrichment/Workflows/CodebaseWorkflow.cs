using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Enrichment.Interfaces;
using ReasonMCP.Enrichment.Strategies;

namespace ReasonMCP.Enrichment.Workflows
{
    public class CodebaseWorkflow
    {
        private const string TargetStore = "Codebase";

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IOptionsMonitor<CodebaseScanSettings> _options;
        private readonly ILogger<CodebaseWorkflow> _logger;

        public CodebaseWorkflow(
            IServiceScopeFactory scopeFactory,
            IOptionsMonitor<CodebaseScanSettings> options,
            ILogger<CodebaseWorkflow> logger
        )
        {
            _scopeFactory = scopeFactory;
            _options = options;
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
                //  Source extensions the SourceCodeConverterStrategy accepts but has no chunker for
                //  (e.g. ".vb"). Remove one from this set by adding a chunker + its extension list.
                var chunkable = settings.CSharpExtensions
                    .Concat(settings.TypeScriptExtensions)
                    .Concat(settings.MarkupExtensions)
                    .Concat(settings.ConfigExtensions)
                    .Concat(settings.SqlExtensions)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                var unsupported = settings.SourceCodeExtensions
                    .Where(e => !chunkable.Contains(e))
                    .ToList();

                await IngestionQueuePolicy.PrepareQueueAsync(
                    prepScope.ServiceProvider.GetRequiredService<IIngestionQueueService>(),
                    TargetStore,
                    _logger,
                    cancellationToken,
                    chunkableExtensions: chunkable,
                    unsupportedExtensions: unsupported
                );
            }

            //  1.  Call service to scan directories
            //  this will also perform upsert to ingestion queue
            if (settings.RunFileScan)
            {
                using var scope = _scopeFactory.CreateScope();
                var codebaseScanService = scope
                    .ServiceProvider
                    .GetRequiredService<ICodebaseScanService>();

                _logger.LogInformation("Starting Codebase Scan ...");

                await codebaseScanService.ScanCodebaseAsync(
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

                var codebaseProcessor = scope
                    .ServiceProvider
                    .GetRequiredService<ICodebaseProcessor>();

                var strategies = scope
                    .ServiceProvider
                    .GetRequiredService<IEnumerable<IFileConverterStrategy>>();

                var filesProcessed = 0;

                while (!cancellationToken.IsCancellationRequested)
                {
                    //  Each claim is atomic; null means nothing is left to convert
                    var fileIngestionRecord = await codebaseProcessor
                        .GetNextCodebaseFileAsync(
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

                        var convertSuccess = await strategy
                            .ConvertForIngestionAsync(
                                filePath,
                                settings.WriteConvertedOutput,
                                cancellationToken
                            );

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
                                "Codebase conversion failed",
                                cancellationToken
                            );
                        }

                        filesProcessed++;
                        _logger.LogDebug("[CODEBASE]: Processed {FilePath}", filePath);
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
                            "An error occurred during Codebase ingestion of {FilePath}",
                            filePath
                        );

                        await ingestionQueue.MarkFailedExceptionAsync(
                            filePath,
                            whileEx.Message,
                            cancellationToken
                        );
                    }
                }

                _logger.LogInformation("[CODEBASE]: Conversion pass finished: {Count} file(s) processed.", filesProcessed);
            }
        }
    }
}
