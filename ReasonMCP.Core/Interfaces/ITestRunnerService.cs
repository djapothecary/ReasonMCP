namespace ReasonMCP.Core.Interfaces
{
    public interface ITestRunnerService
    {
        /// <summary>Builds and tests a project or solution, and returns a summary of the results.</summary>
        Task<string> RunTestsAsync(
            string path,
            string? filter = null,
            CancellationToken cancellationToken = default
        );

        /// <summary>Returns the failures of the last run of a project or solution, with stack traces.</summary>
        Task<string> ReadLastResultsAsync(
            string path,
            string? testName = null,
            CancellationToken cancellationToken = default
        );
    }
}
