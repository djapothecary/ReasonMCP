using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Data;
using ReasonMCP.Core.Enums;
using ReasonMCP.Enrichment.Services;
using ReasonMCP.Enrichment.Workflows;

namespace ReasonMCP.Enrichment.Tests;

/// <summary>
/// The queue's state machine, run against a real SQLite file created by the production initializer.
/// </summary>
public sealed class IngestionQueueTests : IAsyncLifetime
{
    private const string Store = "Documents";
    private static readonly DateTime Modified = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly TempDirectory _temp = new();
    private readonly IngestionQueueDbConnectionFactory _factory;
    private readonly DapperIngestionQueueService _queue;

    public IngestionQueueTests()
    {
        //  The folder does not exist yet: the factory is expected to create it
        var settings = new StorageConfigSettings
        {
            IngestionQueueDbPath = Path.Combine(_temp.Root, "new-folder", "queue.db")
        };

        _factory = new IngestionQueueDbConnectionFactory(
            new FixedOptions<StorageConfigSettings>(settings),
            NullLogger<IngestionQueueDbConnectionFactory>.Instance
        );
        _queue = new DapperIngestionQueueService(_factory);
    }

    public Task InitializeAsync() =>
        new IngestionQueueDbInitializer(_factory, NullLogger<IngestionQueueDbInitializer>.Instance)
            .InitializeIngestionQueueDbAsync();

    public Task DisposeAsync()
    {
        using (var connection = _factory.CreateConnection())
        {
            SqliteConnection.ClearPool(connection);
        }

        _temp.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task File_moves_through_conversion_and_embedding_once()
    {
        await _queue.UpsertToQueueAsync("a.md", Store, Modified);

        var converting = await _queue.DequeueNextFileAsync(Store);
        Assert.Equal("a.md", converting?.FilePath);
        Assert.Equal(IngestionStatus.Converting, converting?.Status);
        Assert.Null(await _queue.DequeueNextFileAsync(Store));

        await _queue.MarkConversionCompleteAsync("a.md");
        var embedding = await _queue.DequeueNextFileToEmbedAsync(Store);
        Assert.Equal(IngestionStatus.PendingIngestion, embedding?.Status);

        await _queue.MarkCompleteAsync("a.md");
        Assert.Null(await _queue.DequeueNextFileToEmbedAsync(Store));
        Assert.Equal(1, await _queue.GetCountDocumentsIngestedRecordsAsync(Store));
    }

    [Fact]
    public async Task Concurrent_workers_never_claim_the_same_file()
    {
        const int fileCount = 40;
        await _queue.UpsertManyToQueueAsync(
            Enumerable.Range(0, fileCount).Select(i => ($"{i}.md", Modified)),
            Store
        );

        var claims = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            var claimed = new List<string>();
            while (await _queue.DequeueNextFileAsync(Store) is { } file)
            {
                claimed.Add(file.FilePath);
            }
            return claimed;
        })));

        var all = claims.SelectMany(c => c).ToList();
        Assert.Equal(fileCount, all.Count);
        Assert.Equal(fileCount, all.Distinct().Count());
    }

    [Fact]
    public async Task Stores_do_not_claim_each_others_files()
    {
        await _queue.UpsertToQueueAsync("a.cs", "Codebase", Modified);

        Assert.Null(await _queue.DequeueNextFileAsync(Store));
        Assert.NotNull(await _queue.DequeueNextFileAsync("Codebase"));
    }

    [Fact]
    public async Task Rescanning_requeues_a_file_only_when_it_is_newer()
    {
        await _queue.UpsertToQueueAsync("a.md", Store, Modified);
        await _queue.DequeueNextFileAsync(Store);
        await _queue.MarkCompleteAsync("a.md");

        await _queue.UpsertToQueueAsync("a.md", Store, Modified);
        Assert.Null(await _queue.DequeueNextFileAsync(Store));

        await _queue.UpsertToQueueAsync("a.md", Store, Modified.AddSeconds(1));
        Assert.NotNull(await _queue.DequeueNextFileAsync(Store));
    }

    [Fact]
    public async Task Failing_file_stops_at_the_retry_limit_until_it_changes()
    {
        await _queue.UpsertToQueueAsync("bad.pdf", Store, Modified);

        for (var attempt = 1; attempt <= IngestionQueuePolicy.MaxRetries; attempt++)
        {
            Assert.NotNull(await _queue.DequeueNextFileAsync(Store));
            await _queue.MarkFailedExceptionAsync("bad.pdf", "broken");
            await PrepareAsync();
        }

        Assert.Null(await _queue.DequeueNextFileAsync(Store));

        await _queue.UpsertToQueueAsync("bad.pdf", Store, Modified.AddDays(1));
        var retried = await _queue.DequeueNextFileAsync(Store);
        Assert.Equal(0, retried?.RetryCount);
        Assert.Null(retried?.ErrorMessage);
    }

    [Fact]
    public async Task Failed_embedding_is_retried_without_converting_again()
    {
        await _queue.UpsertToQueueAsync("a.md", Store, Modified);
        await _queue.DequeueNextFileAsync(Store);
        await _queue.MarkIngestionFailedAsync("a.md", "model offline");

        await PrepareAsync();

        Assert.Null(await _queue.DequeueNextFileAsync(Store));
        Assert.NotNull(await _queue.DequeueNextFileToEmbedAsync(Store));
    }

    [Fact]
    public async Task Only_abandoned_claims_are_reclaimed()
    {
        await _queue.UpsertToQueueAsync("a.md", Store, Modified);
        await _queue.DequeueNextFileAsync(Store);

        //  A live worker's claim is inside the lease
        Assert.Equal(0, await _queue.ReclaimStaleClaimsAsync(Store, IngestionQueuePolicy.ClaimLease));

        //  Age the claim past the lease, as if its worker had crashed
        using (var connection = _factory.CreateConnection())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE IngestionQueue SET ClaimedAt = $claimed;";
            command.Parameters.AddWithValue(
                "$claimed",
                DateTime.UtcNow.Subtract(IngestionQueuePolicy.ClaimLease).AddMinutes(-1).ToString("O")
            );
            command.ExecuteNonQuery();
        }

        Assert.Equal(1, await _queue.ReclaimStaleClaimsAsync(Store, IngestionQueuePolicy.ClaimLease));
        Assert.NotNull(await _queue.DequeueNextFileAsync(Store));
    }

    [Fact]
    public async Task Unsupported_type_is_parked_then_revived_when_a_chunker_exists()
    {
        await _queue.UpsertToQueueAsync("Module.VB", Store, Modified);

        await PrepareAsync(unsupported: [".vb"]);
        Assert.Null(await _queue.DequeueNextFileAsync(Store));

        await PrepareAsync(chunkable: ["vb"]);
        Assert.NotNull(await _queue.DequeueNextFileAsync(Store));
    }

    [Fact]
    public async Task Files_gone_from_disk_are_removed_from_their_store_only()
    {
        await _queue.UpsertToQueueAsync("kept.md", Store, Modified);
        await _queue.UpsertToQueueAsync("gone.md", Store, Modified);
        await _queue.UpsertToQueueAsync("other.cs", "Codebase", Modified);

        var removed = await _queue.RemoveMissingFromQueueAsync(Store, new HashSet<string> { "kept.md" });

        Assert.Equal(["gone.md"], removed);
        Assert.Equal(1, await _queue.GetCountIngestedRecordsAsync(Store));
        Assert.Equal(1, await _queue.GetCountIngestedRecordsAsync("Codebase"));
    }

    private Task PrepareAsync(string[]? chunkable = null, string[]? unsupported = null) =>
        IngestionQueuePolicy.PrepareQueueAsync(
            _queue, Store, NullLogger.Instance, CancellationToken.None, chunkable, unsupported
        );

    private sealed class FixedOptions<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
