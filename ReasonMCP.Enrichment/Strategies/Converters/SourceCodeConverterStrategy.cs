using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Records;
using ReasonMCP.Enrichment.Interfaces;
using ReasonMCP.Enrichment.Processors;
using ReasonMCP.Enrichment.Strategies;

namespace ReasonMCP.Enrichment.Strategies.Converters
{
    public class SourceCodeConverterStrategy : IFileConverterStrategy
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly CSharpRoslynChunkingProcessor _csharpCodeChunkingProcessor;
        private readonly TypeScriptChunkingProcessor _typeScriptChunkingProcessor;
        private readonly CodebaseScanSettings _settings;
        private readonly ILogger<SourceCodeConverterStrategy> _logger;

        public SourceCodeConverterStrategy(
            IServiceScopeFactory scopeFactory,
            CSharpRoslynChunkingProcessor csharpCodeChunkingProcessor,
            TypeScriptChunkingProcessor typeScriptChunkingProcessor,
            IOptionsMonitor<CodebaseScanSettings> options,
            ILogger<SourceCodeConverterStrategy> logger
        )
        {
            _scopeFactory = scopeFactory;
            _csharpCodeChunkingProcessor = csharpCodeChunkingProcessor;
            _typeScriptChunkingProcessor = typeScriptChunkingProcessor;
            _settings = options.CurrentValue;
            _logger = logger;
        }

        public bool CanConvert(string filePath)
        {
            var fileExtension = Path.GetExtension(filePath);
            return _settings.SourceCodeExtensions.Contains(
                fileExtension,
                StringComparer.OrdinalIgnoreCase
            );
        }

        public async Task<bool> ConvertForIngestionAsync(
            string filePath,
            bool writeConvertedOutput,
            CancellationToken cancellationToken = default
        )
        {
            IEnumerable<CodeChunk> chunks = [];
            var fileExtension = Path.GetExtension(filePath);
            using var scope = _scopeFactory.CreateScope();

            if (_settings.CSharpExtensions.Contains(fileExtension, StringComparer.OrdinalIgnoreCase))
            {
                chunks = await _csharpCodeChunkingProcessor.ChunkFileAsync(filePath);
            }
            else if (_settings.TypeScriptExtensions.Contains(fileExtension, StringComparer.OrdinalIgnoreCase))
            {
                chunks = await _typeScriptChunkingProcessor.ChunkFileAsync(filePath);
            }
            else
            {
                //  A configured source extension with no chunker (e.g. ".vb").
                //  Previously these fell through to the TypeScript brace chunker and always failed.
                throw new UnsupportedFileTypeException(filePath);
            }

            var codebaseRecordIngestService = scope
                .ServiceProvider
                .GetRequiredService<ICodebaseRecordIngestionService>();

            return await codebaseRecordIngestService
                .CodebaseChunkUpsertAsync(
                    filePath,
                    chunks,
                    cancellationToken
                );
        }
    }
}