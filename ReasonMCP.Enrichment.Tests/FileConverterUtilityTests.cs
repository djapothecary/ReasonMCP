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
        var source = _folder.Write("guide.txt", "The quick brown fox.");
        var (converter, queue) = Create();

        Assert.True(await converter.ChunkExistingMarkdown(source));

        var output = await File.ReadAllTextAsync(_folder.File(@"Markdowns\guide.md"));
        Assert.Contains("> **Header Context:** General Content", output);
        Assert.Contains("## Chunk 1", output);
        Assert.Contains("The quick brown fox.", output);
        Assert.Contains(queue.Calls, call => call.Method == nameof(IIngestionQueueService.MarkConversionCompleteAsync));
    }

    [Fact]
    public async Task Converted_text_is_saved_in_the_markdowns_folder()
    {
        var source = _folder.Write("guide.txt", "The quick brown fox.");
        var (converter, queue) = Create();

        Assert.True(await converter.ConvertToMarkdown(source, writeConvertedOutput: true));

        Assert.Contains("The quick brown fox.", await File.ReadAllTextAsync(_folder.File(@"Markdowns\guide.md")));
        Assert.True(File.Exists(source));
        Assert.Contains(queue.Calls, call => call.Method == nameof(IIngestionQueueService.MarkConversionCompleteAsync));
    }

    [Fact]
    public async Task Nothing_is_saved_when_saving_is_off()
    {
        var source = _folder.Write("guide.txt", "The quick brown fox.");

        Assert.True(await Create().Converter.ConvertToMarkdown(source, writeConvertedOutput: false));

        Assert.False(Directory.Exists(_folder.File("Markdowns")));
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
