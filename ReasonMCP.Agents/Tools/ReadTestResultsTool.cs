using System.ComponentModel;
using Microsoft.SemanticKernel;
using ModelContextProtocol.Server;
using ReasonMCP.Core.Interfaces;

namespace ReasonMCP.Agents.Tools
{
    public class ReadTestResultsTool
    {
        private readonly ITestRunnerService _testRunnerService;

        public ReadTestResultsTool(
            ITestRunnerService testRunnerService
        )
        {
            _testRunnerService = testRunnerService;
        }

        [McpServerTool(Name = "read_test_results")]
        [KernelFunction("read_test_results")]
        [Description("Reads the failures of the last test run of a project or solution, with error messages and stack traces. Does not run anything.")]
        public async Task<string> ReadTestResultsAsync(
            [Description("The same project or solution path that was given to run_unit_tests")] string projectPath,
            [Description("Optional. Part of a test's name, to see only that test")] string? testName = null,
            CancellationToken cancellationToken = default
        )
        {
            return await _testRunnerService.ReadLastResultsAsync(
                projectPath,
                testName,
                cancellationToken
            );
        }
    }
}
