using ReasonMCP.Enrichment.Utilities;

namespace ReasonMCP.Enrichment.Tests;

public class RAGChunkingUtilityTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  \n\t ")]
    public async Task Blank_text_yields_no_chunks(string text)
    {
        Assert.Empty(await ChunkAsync(text, 100, 20));
    }

    [Fact]
    public async Task Short_text_is_one_chunk()
    {
        Assert.Equal(["Hello Reason."], await ChunkAsync("Hello Reason.", 100, 20));
    }

    [Fact]
    public async Task Chunks_overlap_and_cover_all_the_text()
    {
        //  No break characters or spaces, so chunk boundaries are exact
        var text = string.Concat(Enumerable.Range(0, 100).Select(i => i.ToString("D3")));

        var chunks = await ChunkAsync(text, 100, 20);

        Assert.All(chunks, c => Assert.True(c.Length <= 100));
        Assert.Equal(text, chunks[0] + string.Concat(chunks.Skip(1).Select(c => c[20..])));
    }

    [Fact]
    public async Task Prefers_to_end_a_chunk_at_a_sentence()
    {
        var text = new string('a', 79) + "." + new string('b', 100);

        var chunks = await ChunkAsync(text, 100, 20);

        Assert.Equal(text[..80], chunks[0]);
    }

    [Fact]
    public async Task Overlap_as_large_as_the_chunk_still_finishes()
    {
        var chunks = await ChunkAsync(new string('a', 50), 10, 10);

        Assert.Equal(5, chunks.Count);
    }

    private static async Task<List<string>> ChunkAsync(string text, int size, int overlap)
    {
        var chunks = new List<string>();
        await foreach (var chunk in new RAGChunkingUtility(size, overlap).CreateChunks(text))
        {
            chunks.Add(chunk);
        }
        return chunks;
    }
}
