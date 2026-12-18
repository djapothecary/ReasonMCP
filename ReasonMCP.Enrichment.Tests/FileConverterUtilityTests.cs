using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Enrichment.Interfaces;
using ReasonMCP.Enrichment.Utilities;

namespace ReasonMCP.Enrichment.Tests;

public sealed class FileConverterUtilityTests : IDisposable
{
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Chunked_markdown_keeps_the_text_and_is_marked_complete()
    {
        Directory.CreateDirectory(_folder.File("Markdowns"));
        var source = _folder.Write("guide.txt", "The quick brown fox.");
        var (converter, queue) = Create();

        Assert.True(await converter.ChunkExistingMarkdown(source));

        var output = await File.ReadAllTextAsync(_folder.File(@"Markdowns\guide.md"));
        Assert.Contains("> **Header Context:** General Content", output);
        Assert.Contains("## Chunk 1", output);
        Assert.Contains("The quick brown fox.", output);
        Assert.Contains(queue.Calls, call => call.Method == nameof(IIngestionQueueService.MarkConversionCompleteAsync));
    }

    private static (FileConverterUtility Converter, Stub<IIngestionQueueService> Queue) Create()
    {
        var (queue, queueStub) = Stub<IIngestionQueueService>.Of();
        var (options, optionsStub) = Stub<IOptionsMonitor<StorageConfigSettings>>.Of();
        optionsStub.Returns("get_CurrentValue", _ => new StorageConfigSettings());

        var converter = new FileConverterUtility(
            Stub<IServiceScopeFactory>.Of().Object, queue, options, NullLogger<FileConverterUtility>.Instance);

        return (converter, queueStub);
    }
}
