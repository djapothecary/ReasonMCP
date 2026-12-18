using System.ComponentModel;
using Microsoft.SemanticKernel;
using ModelContextProtocol.Server;
using ReasonMCP.Core.Interfaces;

namespace ReasonMCP.Agents.Tools
{
    public class RunUnitTestsTool
    {
        private readonly ITestRunnerService _testRunnerService;

        public RunUnitTestsTool(
            ITestRunnerService testRunnerService
        )
        {
            _testRunnerService = testRunnerService;
        }

        [McpServerTool(Name = "run_unit_tests")]
        [KernelFunction("run_unit_tests")]
        [Description("Builds a .NET project or solution, runs its tests, and reports how many passed and which failed.")]
        public async Task<string> RunUnitTestsAsync(
            [Description("The name of the test project or solution (e.g. 'ReasonMCP.Core.Tests'), or its full path")] string projectPath,
            [Description("Optional. Runs only matching tests, e.g. 'FullyQualifiedName~ChunkingTests'")] string? filter = null,
            CancellationToken cancellationToken = default
        )
        {
            return await _testRunnerService.RunTestsAsync(
                projectPath,
                filter,
                cancellationToken
            );
        }
    }
}
