using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Models;
using ReasonMCP.Enrichment.Interfaces;
using ReasonMCP.Enrichment.Processors;
using ReasonMCP.Enrichment.Workflows;

namespace ReasonMCP.Enrichment.Tests;

/// <summary>Reference ingestion may only move its own output, and only delete what it has stored.</summary>
public sealed class ReferenceFileSafetyTests : IDisposable
{
    private const string Generated = "RAG Ingestion Data\n> **Source:**  guide.txt\n";

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task Moves_the_output_generated_for_the_ingested_file()
    {
        var source = Write("topic/guide.txt", "text");
        var output = Write("topic/Markdowns/guide.md", Generated);

        Assert.True(await IngestAsync(source));

        Assert.False(File.Exists(output));
        Assert.Equal(Generated, Read("topic/Processed/guide.md"));
    }

    [Fact]
    public async Task Leaves_markdown_in_other_projects_alone()
    {
        var source = Write("topic/guide.txt", "text");
        var handWritten = Write("OtherProject/Markdowns/notes.md", "# My notes");
        var otherOutput = Write("OtherProject/Markdowns/guide.md", Generated);

        Assert.True(await IngestAsync(source));

        Assert.True(File.Exists(handWritten));
        Assert.True(File.Exists(otherOutput));
        Assert.False(Directory.Exists(_temp.File("OtherProject/Processed")));
    }

    [Fact]
    public async Task Leaves_a_hand_written_file_with_the_same_name_alone()
    {
        var source = Write("topic/guide.txt", "text");
        var handWritten = Write("topic/Markdowns/guide.md", "# My own guide");

        Assert.True(await IngestAsync(source));

        Assert.Equal("# My own guide", File.ReadAllText(handWritten));
    }

    [Fact]
    public async Task Replaces_only_generated_files_in_the_processed_folder()
    {
        var source = Write("topic/guide.txt", "text");
        var output = Write("topic/Markdowns/guide.md", Generated + "new");
        Write("topic/Processed/guide.md", "# Kept by hand");

        Assert.True(await IngestAsync(source));
        Assert.Equal("# Kept by hand", Read("topic/Processed/guide.md"));
        Assert.True(File.Exists(output));

        Write("topic/Processed/guide.md", Generated + "old");
        Assert.True(await IngestAsync(source));
        Assert.Equal(Generated + "new", Read("topic/Processed/guide.md"));
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(true, true, false, false)]  //  stored, but clearing is off
    [InlineData(false, false, true, false)] //  conversion failed
    [InlineData(true, false, true, false)]  //  converted, but never stored
    public async Task Clears_an_original_only_after_its_content_is_stored(
        bool converted, bool stored, bool clearOriginals, bool expectCleared)
    {
        var converter = await RunWorkflowAsync(converted, stored, clearOriginals);

        Assert.Equal(expectCleared, converter.Calls.Any(c => c.Method == nameof(IFileConverterUtility.ClearOriginalFile)));
    }

    private string Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_temp.File(path))!);
        return _temp.Write(path, content);
    }

    private string Read(string path) => File.ReadAllText(_temp.File(path));

    private async Task<bool> IngestAsync(string source)
    {
        var (parser, parserStub) = Stub<IChunkParsingUtility>.Of();
        parserStub.Returns(
            nameof(IChunkParsingUtility.ParseEnrichedReferenceMarkdownAsync),
            _ => Task.FromResult(new List<ReferenceVectorModel> { new() { Text = "text" } })
        );

        var (store, storeStub) = Stub<IIngestEnrichedRecordsService>.Of();
        storeStub.Returns(nameof(IIngestEnrichedRecordsService.IngestEnrichedReferenceRecordAsync), _ => Task.FromResult(true));

        var (embeddings, embeddingsStub) = Stub<IEmbeddingGenerator<string, Embedding<float>>>.Of();
        embeddingsStub.Returns("GenerateAsync", _ => Task.FromResult(
            new GeneratedEmbeddings<Embedding<float>>([new Embedding<float>(new float[] { 1 })])
        ));

        var services = Services()
            .AddSingleton(parser)
            .AddSingleton(store)
            .AddSingleton(embeddings)
            .AddSingleton(Stub<IIngestionQueueService>.Of().Object)
            //  The whole temp folder is configured, as "C:\Source" would be
            .Configure<StorageConfigSettings>(s => s.ReferenceBaseRootDirectories = [_temp.Root]);

        await using var provider = services.BuildServiceProvider();
        return await ActivatorUtilities.CreateInstance<ReferenceDataProcessor>(provider)
            .IngestReferenceFileRecordAsync(source);
    }

    private static async Task<Stub<IFileConverterUtility>> RunWorkflowAsync(bool converted, bool stored, bool clearOriginals)
    {
        var file = new FileIngestionRecord { FilePath = "guide.txt" };
        var toConvert = new Queue<FileIngestionRecord>([file]);
        var toEmbed = new Queue<FileIngestionRecord>(converted ? [file] : []);

        var (queue, queueStub) = Stub<IIngestionQueueService>.Of();
        queueStub.Returns(
            nameof(IIngestionQueueService.DequeueNextFileToEmbedAsync),
            _ => Task.FromResult(toEmbed.TryDequeue(out var next) ? next : null)
        );

        var (processor, processorStub) = Stub<IReferenceDataProcessor>.Of();
        processorStub
            .Returns(
                nameof(IReferenceDataProcessor.GetNextReferenceFileAsync),
                _ => Task.FromResult(toConvert.TryDequeue(out var next) ? next : null)
            )
            .Returns(nameof(IReferenceDataProcessor.IngestReferenceFileRecordAsync), _ => Task.FromResult(stored));

        var (strategy, strategyStub) = Stub<IFileConverterStrategy>.Of();
        strategyStub
            .Returns(nameof(IFileConverterStrategy.CanConvert), _ => true)
            .Returns(nameof(IFileConverterStrategy.ConvertForIngestionAsync), _ => Task.FromResult(converted));

        var (converter, converterStub) = Stub<IFileConverterUtility>.Of();

        var services = Services()
            .AddSingleton(queue)
            .AddSingleton(processor)
            .AddSingleton(strategy)
            .AddSingleton(converter)
            .AddSingleton<ReferenceWorkflow>()
            .Configure<StorageConfigSettings>(s => s.ClearOriginalFile = clearOriginals)
            .Configure<ReferenceScanSettings>(s => s.Enabled = s.ProcessFiles = s.GenerateEmbeddings = true);

        await using var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<ReferenceWorkflow>().RunAsync();
        return converterStub;
    }

    private static IServiceCollection Services() =>
        new ServiceCollection()
            .AddOptions()
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
}
