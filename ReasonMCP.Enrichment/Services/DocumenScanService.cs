using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Enrichment.Interfaces;

namespace ReasonMCP.Enrichment.Services
{
    /// <summary>
    /// Finds the documents to ingest, using documentScanSettings.json:
    /// every folder under each root (or only the listed SubDirectories), minus ExcludedDirectories
    /// (paths relative to the root, e.g. "\DotNetDocs") and any folder named in ExcludedDirectoryNames
    /// (e.g. the Markdowns\ and Temp\ folders the old pipeline wrote next to the source files).
    /// </summary>
    public class DocumentScanService : IDocumentScanService
    {
        private const string TargetStore = "Documents";

        //  Queue rows are written in batches of this size, one transaction each
        private const int QueueBatchSize = 500;

        private static readonly EnumerationOptions TopLevelOnly = new()
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
        };

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IOptionsMonitor<DocumentScanSettings> _settings;
        private readonly ILogger<DocumentScanService> _logger;

        public DocumentScanService(
            IServiceScopeFactory scopeFactory,
            IOptionsMonitor<DocumentScanSettings> options,
            ILogger<DocumentScanService> logger
        )
        {
            _scopeFactory = scopeFactory;
            _settings = options;
            _logger = logger;
        }

        public async Task ScanDocumentsAsync(
            CancellationToken cancellationToken = default
        )
        {
            var settings = _settings.CurrentValue;

            using var scope = _scopeFactory.CreateScope();
            var queue = scope.ServiceProvider.GetRequiredService<IIngestionQueueService>();

            var allowedExtensions = new HashSet<string>(settings.AllReferenceExtensions, StringComparer.OrdinalIgnoreCase);
            var excludedNames = new HashSet<string>(settings.ExcludedDirectoryNames, StringComparer.OrdinalIgnoreCase);
            var excludedFileParts = settings.ExcludeFilesContaining ?? [];

            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var batch = new List<(string FilePath, DateTime LastModified)>(QueueBatchSize);
            var complete = true;

            foreach (var root in settings.RootDirectories)
            {
                if (!Directory.Exists(root))
                {
                    //  e.g. the USB drive is not connected. Never treat that as "all its files were deleted".
                    _logger.LogWarning("[DOCUMENTS]: Root folder {Root} not found; skipping it and the clean-up of removed files.", root);
                    complete = false;
                    continue;
                }

                var excludedPaths = new HashSet<string>(
                    settings.ExcludedDirectories.Select(e => NormalizeDirectory(ResolveUnderRoot(root, e))),
                    StringComparer.OrdinalIgnoreCase
                );

                var starts = settings.SubDirectories.Count > 0
                    ? settings.SubDirectories.Select(s => ResolveUnderRoot(root, s)).Where(Directory.Exists)
                    : [root];

                foreach (var start in starts)
                {
                    var pending = new Stack<DirectoryInfo>();
                    pending.Push(new DirectoryInfo(start));

                    while (pending.Count > 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var directory = pending.Pop();

                        try
                        {
                            foreach (var file in directory.EnumerateFiles("*", TopLevelOnly))
                            {
                                if (!allowedExtensions.Contains(file.Extension))
                                    continue;

                                if (excludedFileParts.Any(part => file.Name.Contains(part, StringComparison.OrdinalIgnoreCase)))
                                    continue;

                                if (!found.Add(file.FullName))
                                    continue;

                                batch.Add((file.FullName, file.LastWriteTimeUtc));
                                if (batch.Count >= QueueBatchSize)
                                {
                                    await queue.UpsertManyToQueueAsync(batch, TargetStore, cancellationToken);
                                    batch.Clear();
                                }
                            }

                            foreach (var child in directory.EnumerateDirectories("*", TopLevelOnly))
                            {
                                if (excludedNames.Contains(child.Name) || excludedPaths.Contains(NormalizeDirectory(child.FullName)))
                                    continue;

                                pending.Push(child);
                            }
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            _logger.LogWarning(ex, "[DOCUMENTS]: Could not read {Directory}; skipping it.", directory.FullName);
                            complete = false;
                        }
                    }
                }
            }

            await queue.UpsertManyToQueueAsync(batch, TargetStore, cancellationToken);
            _logger.LogInformation("[DOCUMENTS]: Scan found {Count} document(s).", found.Count);

            if (complete)
            {
                await RemoveVanishedDocumentsAsync(scope.ServiceProvider, queue, found, cancellationToken);
            }
        }

        /// <summary>
        /// Drops queue rows, and their stored chunks, for documents that were deleted, moved or are now excluded.
        /// Only runs after a scan that reached every root and folder.
        /// </summary>
        private async Task RemoveVanishedDocumentsAsync(
            IServiceProvider services,
            IIngestionQueueService queue,
            IReadOnlySet<string> found,
            CancellationToken cancellationToken
        )
        {
            var removed = await queue.RemoveMissingFromQueueAsync(TargetStore, found, cancellationToken);
            if (removed.Count == 0)
                return;

            var records = services.GetRequiredService<IIngestEnrichedRecordsService>();
            var chunks = 0;
            foreach (var path in removed)
            {
                chunks += await records.DeleteDocumentFileRecordsAsync(path, cancellationToken);
            }

            _logger.LogInformation(
                "[DOCUMENTS]: Removed {Files} file(s) that are no longer in the scanned folders ({Chunks} stored chunk(s)).",
                removed.Count,
                chunks
            );
        }

        //  Settings write paths relative to the root with a leading separator (e.g. "\DotNetDocs")
        private static string ResolveUnderRoot(string root, string path) =>
            Path.IsPathFullyQualified(path)
                ? path
                : Path.Combine(root, path.TrimStart('\\', '/'));

        private static string NormalizeDirectory(string path) =>
            Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
