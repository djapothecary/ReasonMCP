using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Interfaces;
using ReasonMCP.Skills.Tools;

namespace ReasonMCP.Agents.Tools
{
    /// <summary>
    /// The single source of truth for which Semantic Kernel tools an agent receives.
    ///
    /// Every call to <see cref="BuildKernel"/> returns a NEW <see cref="Kernel"/> with its own
    /// <see cref="KernelPluginCollection"/>. The DI-registered Kernel (AddKernel) shares one
    /// singleton plugin collection across every resolution, so adding tools to it leaked one
    /// agent's tools (and its WriteFileTool identity) into every other agent.
    ///
    /// An agent's YAML <c>AllowedTools</c> entry may name either:
    ///   - a plugin (e.g. <c>CodebaseSearchTool</c>), which loads all of that plugin's functions, or
    ///   - a single function (e.g. <c>codebase_context_search</c>), which loads only that function.
    /// Unknown names are logged and ignored, so a typo can no longer silently pass a check.
    /// </summary>
    public sealed class AgentToolRegistry
    {
        private sealed record ToolDefinition(
            string PluginName,
            Type ToolType,
            string[] Aliases,
            Func<IServiceProvider, string, object> Factory
        );

        private sealed record ToolLookupEntry(
            ToolDefinition Tool,
            string? FunctionName
        );

        private static readonly ToolDefinition[] Definitions =
        [
            new(
                "WriteFileTool",
                typeof(WriteFileTool),
                [],
                (sp, agentId) => new WriteFileTool(
                    sp.GetRequiredService<ILocalFileSystemService>(),
                    agentId
                )
            ),
            new(
                "LocalFileSystemTool",
                typeof(LocalFileSystemTool),
                ["LocalFileTool"],
                (sp, agentId) => new LocalFileSystemTool(
                    sp.GetRequiredService<ILocalFileSystemService>(),
                    sp.GetRequiredService<IOptionsMonitor<FileSystemSecuritySettings>>(),
                    agentId
                )
            ),
            new(
                "MicrosoftSkillsTool",
                typeof(MicrosoftSkillsTools),
                ["MicrosoftSkillTool", "MicrosoftSkillsTools"],
                (sp, _) => sp.GetRequiredService<MicrosoftSkillsTools>()
            ),
            new(
                "CodebaseSearchTool",
                typeof(CodebaseContextSearchTool),
                ["CodebaseContextSearchTool"],
                (sp, _) => sp.GetRequiredService<CodebaseContextSearchTool>()
            ),
            new(
                "DocumentSearchTool",
                typeof(DocumentContextSearchTool),
                ["DocumentContextSearchTool"],
                (sp, _) => sp.GetRequiredService<DocumentContextSearchTool>()
            ),
            new(
                "ReferenceSearchTool",
                typeof(ReferenceContextSearchTool),
                ["ReferenceContextSearchTool"],
                (sp, _) => sp.GetRequiredService<ReferenceContextSearchTool>()
            ),
            new(
                "RandomNumberTool",
                typeof(RandomNumberTools),
                ["RandomNumberTools"],
                (sp, _) => sp.GetRequiredService<RandomNumberTools>()
            ),
            new(
                "RunUnitTestsTool",
                typeof(RunUnitTestsTool),
                [],
                (sp, _) => sp.GetRequiredService<RunUnitTestsTool>()
            ),
            new(
                "ReadTestResultsTool",
                typeof(ReadTestResultsTool),
                ["ReadTestsResultsTool"],
                (sp, _) => sp.GetRequiredService<ReadTestResultsTool>()
            ),
        ];

        //  Plugin names, aliases and [KernelFunction] names -> tool (+ function when a function was named)
        private static readonly Dictionary<string, ToolLookupEntry> Lookup = BuildLookup();

        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<AgentToolRegistry> _logger;

        public AgentToolRegistry(
            IServiceProvider serviceProvider,
            ILogger<AgentToolRegistry> logger
        )
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
        }

        /// <summary>
        /// Builds a request-scoped Kernel that holds exactly the tools the profile allows.
        /// </summary>
        /// <param name="profile">The agent profile loaded from YAML.</param>
        /// <param name="agentId">
        /// The identity used for sandboxed tools (WriteFileTool, LocalFileSystemTool).
        /// Defaults to the profile name in lower case, which matches the ChatSettings agent keys.
        /// </param>
        public Kernel BuildKernel(
            AgentProfile profile,
            string? agentId = null
        )
        {
            var plugins = new KernelPluginCollection();
            var kernel = new Kernel(_serviceProvider, plugins);

            var allowedTools = profile.Permissions?.AllowedTools;
            if (profile.Permissions?.AllowToolCalling != true || allowedTools is not { Count: > 0 })
                return kernel;

            var identity = agentId ?? profile.Name.ToLowerInvariant();

            //  null function set = the whole plugin was requested
            var requested = new Dictionary<ToolDefinition, HashSet<string>?>();

            foreach (var rawName in allowedTools)
            {
                var name = rawName?.Trim();
                if (string.IsNullOrEmpty(name))
                    continue;

                if (!Lookup.TryGetValue(name, out var entry))
                {
                    _logger.LogWarning(
                        "[TOOLS]: Agent '{Agent}' lists unknown tool '{Tool}'. It was not loaded.",
                        identity,
                        name
                    );
                    continue;
                }

                if (entry.FunctionName is null)
                {
                    requested[entry.Tool] = null;
                }
                else if (!requested.TryGetValue(entry.Tool, out var functions))
                {
                    requested[entry.Tool] = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    {
                        entry.FunctionName
                    };
                }
                else
                {
                    functions?.Add(entry.FunctionName);
                }
            }

            foreach (var (tool, functions) in requested)
            {
                var instance = tool.Factory(_serviceProvider, identity);
                var plugin = KernelPluginFactory.CreateFromObject(instance, tool.PluginName);

                if (functions is not null)
                {
                    plugin = KernelPluginFactory.CreateFromFunctions(
                        tool.PluginName,
                        plugin.Where(f => functions.Contains(f.Name))
                    );
                }

                plugins.Add(plugin);
            }

            _logger.LogDebug(
                "[TOOLS]: Agent '{Agent}' loaded tools: {Tools}",
                identity,
                string.Join(", ", plugins.SelectMany(p => p.Select(f => $"{p.Name}.{f.Name}")))
            );

            return kernel;
        }

        private static Dictionary<string, ToolLookupEntry> BuildLookup()
        {
            var lookup = new Dictionary<string, ToolLookupEntry>(StringComparer.OrdinalIgnoreCase);

            foreach (var tool in Definitions)
            {
                lookup[tool.PluginName] = new ToolLookupEntry(tool, null);

                foreach (var alias in tool.Aliases)
                    lookup[alias] = new ToolLookupEntry(tool, null);

                foreach (var method in tool.ToolType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
                {
                    var attribute = method.GetCustomAttribute<KernelFunctionAttribute>();
                    if (attribute is null)
                        continue;

                    var functionName = attribute.Name ?? method.Name;
                    lookup.TryAdd(functionName, new ToolLookupEntry(tool, functionName));
                }
            }

            return lookup;
        }
    }
}
