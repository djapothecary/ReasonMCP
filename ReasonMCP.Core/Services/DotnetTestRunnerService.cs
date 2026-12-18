using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Interfaces;

namespace ReasonMCP.Core.Services
{
    /// <summary>
    /// Runs "dotnet test" and reads its results.
    ///
    /// Building and testing a project runs any code it contains, so this only accepts projects inside
    /// TestingSettings.TestDirectories. Being able to read a folder does not allow running its tests.
    /// Pass or fail is decided here from the exit code and result files, never by a model.
    /// </summary>
    public partial class DotnetTestRunnerService : ITestRunnerService
    {
        /// <summary>Tells a model what to do after a failure. Not meant for people.</summary>
        public const string ReadResultsHint = "Use 'read_test_results' for the stack traces.";

        private const int MaxListed = 10;
        private const int MaxDetailLength = 1500;

        private static readonly string[] ProjectExtensions = [".csproj", ".vbproj", ".fsproj", ".sln", ".slnx"];

        //  One run at a time: builds use a lot of memory, and two can fight over the same output files
        private readonly SemaphoreSlim _oneRun = new(1, 1);
        private readonly IOptionsMonitor<TestingSettings> _settings;
        private readonly ILogger<DotnetTestRunnerService> _logger;

        public DotnetTestRunnerService(
            IOptionsMonitor<TestingSettings> settings,
            ILogger<DotnetTestRunnerService> logger
        )
        {
            _settings = settings;
            _logger = logger;
        }

        protected virtual string ResultsRoot => Path.Combine(Path.GetTempPath(), "ReasonMCP", "TestResults");

        protected virtual TimeSpan Timeout => TimeSpan.FromMinutes(10);

        public IReadOnlyList<string> FindTestProjects()
        {
            var options = new EnumerationOptions { IgnoreInaccessible = true };
            var found = new List<string>();

            foreach (var root in (_settings.CurrentValue.TestDirectories ?? []).Where(Directory.Exists))
            {
                found.AddRange(Directory.EnumerateFiles(root, "*", options).Where(IsSolution));

                var folders = new Stack<string>([root]);
                while (folders.TryPop(out var folder))
                {
                    found.AddRange(Directory.EnumerateFiles(folder, "*proj", options).Where(IsTestProject));

                    foreach (var child in Directory.EnumerateDirectories(folder, "*", options).Where(MayHoldProjects))
                        folders.Push(child);
                }
            }

            return found.Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();

            static bool IsSolution(string path) => Path.GetExtension(path).ToLowerInvariant() is ".sln" or ".slnx";

            static bool IsTestProject(string path) =>
                ProjectExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)
                && File.ReadAllText(path).Contains("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase);

            //  Folders such as .git and .reason hold no projects of this code base
            static bool MayHoldProjects(string path) =>
                Path.GetFileName(path) is var name
                && !name.StartsWith('.')
                && name.ToLowerInvariant() is not ("bin" or "obj" or "node_modules");
        }

        public async Task<string> RunTestsAsync(
            string path,
            string? filter = null,
            CancellationToken cancellationToken = default
        )
        {
            if (FindProject(ref path) is { } pathError)
                return pathError;

            filter = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
            if (filter is not null && !SafeFilter().IsMatch(filter))
                return "[ERROR]: The filter has characters that are not allowed. Use a form such as 'FullyQualifiedName~ChunkingTests'.";

            if (!await _oneRun.WaitAsync(TimeSpan.Zero, cancellationToken))
                return "[ERROR]: A test run is already in progress. Try again when it has finished.";

            try
            {
                var project = Path.GetFullPath(path);
                var results = PrepareResultsFolder(project);

                _logger.LogInformation("[TESTS]: Running the tests in '{Project}'", project);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(Timeout);

                int exitCode;
                string output;
                try
                {
                    (exitCode, output) = await RunDotnetAsync(CreateStartInfo(project, filter, results), timeout.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    return $"TESTS DID NOT FINISH: stopped after {Timeout.TotalMinutes:0.#} minutes.";
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    return $"[ERROR]: Could not run 'dotnet'. Is the .NET SDK installed? {ex.Message}";
                }

                return Summarize(exitCode, output, ReadResults(results));
            }
            finally
            {
                _oneRun.Release();
            }
        }

        public Task<string> ReadLastResultsAsync(
            string path,
            string? testName = null,
            CancellationToken cancellationToken = default
        )
        {
            if (FindProject(ref path) is { } pathError)
                return Task.FromResult(pathError);

            if (_oneRun.CurrentCount == 0)
                return Task.FromResult("[ERROR]: A test run is in progress. Try again when it has finished.");

            var folder = ResultsFolder(Path.GetFullPath(path));
            var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.trx") : [];
            if (files.Length == 0)
                return Task.FromResult("There are no test results for this project. Use 'run_unit_tests' first.");

            var results = ReadResults(folder);
            var text = new StringBuilder($"Results from {files.Max(File.GetLastWriteTime):yyyy-MM-dd HH:mm}: {Counts(results)}\n");

            var wanted = string.IsNullOrWhiteSpace(testName)
                ? results.Where(r => r.Outcome == TestOutcome.Failed).ToList()
                : results.Where(r => r.Name.Contains(testName.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

            if (wanted.Count == 0)
            {
                text.Append(string.IsNullOrWhiteSpace(testName)
                    ? "No test failed."
                    : $"No test has a name containing '{testName}'.");
            }

            foreach (var result in wanted.Take(MaxListed))
            {
                text.Append($"\n{result.Outcome.ToString().ToUpperInvariant()}: {result.Name}\n");
                AppendDetail(text, result.Message);
                AppendDetail(text, result.StackTrace);
            }

            AppendMore(text, wanted.Count);
            return Task.FromResult(text.ToString().TrimEnd());
        }

        /// <summary>Runs the process and returns its exit code and output. Stops it when cancelled.</summary>
        protected virtual async Task<(int ExitCode, string Output)> RunDotnetAsync(
            ProcessStartInfo startInfo,
            CancellationToken cancellationToken
        )
        {
            using var process = new Process { StartInfo = startInfo };
            process.Start();

            try
            {
                var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
                var errors = process.StandardError.ReadToEndAsync(cancellationToken);
                await process.WaitForExitAsync(cancellationToken);

                return (process.ExitCode, await output + await errors);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
        }

        /// <summary>
        /// Turns a name such as "Core tests" into the path of the project it means, then checks the path.
        /// Returns an error message, or null when the path may be used.
        /// </summary>
        private string? FindProject(ref string path)
        {
            if (string.IsNullOrWhiteSpace(path) || Path.IsPathFullyQualified(path) || _settings.CurrentValue.TestDirectories is not { Count: > 0 })
                return CheckPath(path);

            var projects = FindTestProjects();
            var wanted = NameKey(Path.GetFileName(path.Trim()));

            var matches = projects.Where(project => NameKey(Path.GetFileName(project)) == wanted).ToList();
            if (matches.Count == 0 && wanted.Length > 0)
                matches = projects.Where(project => NameKey(Path.GetFileName(project)).Contains(wanted)).ToList();

            if (matches.Count != 1)
            {
                return $"[ERROR]: '{path}' {(matches.Count == 0 ? "does not match a test project" : "matches more than one test project")}. " +
                    $"Use one of these names: {string.Join(", ", projects.Select(Path.GetFileName))}";
            }

            path = matches[0];
            return CheckPath(path);
        }

        /// <summary>"ReasonMCP.Core.Tests.csproj", "reasonmcp core" and "ReasonMCP.Core.Tests" all give "reasonmcpcore"</summary>
        private static string NameKey(string name)
        {
            if (ProjectExtensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase))
                name = Path.GetFileNameWithoutExtension(name);

            return string.Concat(NameWord().Matches(name)
                .Select(word => word.Value.ToLowerInvariant())
                .Where(word => word is not ("the" or "test" or "tests" or "unit" or "project" or "solution")));
        }

        private string? CheckPath(string path)
        {
            //  Read the live value so a config reload takes effect without a restart
            var allowed = _settings.CurrentValue.TestDirectories ?? [];
            if (allowed.Count == 0)
                return "[ERROR]: Running tests is turned off. Add the folders that may be tested to TestDirectories in testingSettings.json.";

            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                return "[ERROR]: Give the full path of a project or solution file.";

            if (!allowed.Any(folder => FileSystemSecurityService.IsSameOrInside(folder, path)))
                return $"[ERROR]: Tests may not be run in that folder. The allowed folders are: {string.Join(", ", allowed)}";

            if (!ProjectExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) || !File.Exists(path))
                return $"[ERROR]: '{path}' is not an existing project or solution file ({string.Join(", ", ProjectExtensions)}).";

            return null;
        }

        private static ProcessStartInfo CreateStartInfo(string project, string? filter, string results)
        {
            var startInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = Path.GetDirectoryName(project)!,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            string[] arguments =
            [
                "test", project, "--nologo", "--logger", "trx", "--results-directory", results,
                //  An unreachable package source must not stop a project whose packages are already here
                "-p:RestoreIgnoreFailedSources=true",
                //  Build helpers that stay running would keep the output open, and this would never return
                "-nodeReuse:false", "-p:UseSharedCompilation=false"
            ];

            foreach (var argument in arguments)
                startInfo.ArgumentList.Add(argument);

            if (filter is not null)
            {
                startInfo.ArgumentList.Add("--filter");
                startInfo.ArgumentList.Add(filter);
            }

            startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
            startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";

            return startInfo;
        }

        private string ResultsFolder(string project)
        {
            var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(project.ToUpperInvariant())))[..12];
            return Path.Combine(ResultsRoot, $"{Path.GetFileNameWithoutExtension(project)}-{id}");
        }

        private string PrepareResultsFolder(string project)
        {
            var folder = ResultsFolder(project);
            Directory.CreateDirectory(folder);

            //  Only result files from earlier runs: old ones must not be counted with the new ones
            foreach (var file in Directory.GetFiles(folder, "*.trx"))
                File.Delete(file);

            return folder;
        }

        private List<TestResult> ReadResults(string folder)
        {
            var results = new List<TestResult>();

            foreach (var file in Directory.GetFiles(folder, "*.trx"))
            {
                try
                {
                    results.AddRange(XDocument.Load(file)
                        .Descendants()
                        .Where(e => e.Name.LocalName == "UnitTestResult")
                        .Select(ReadResult));
                }
                catch (XmlException ex)
                {
                    //  A run that crashed can leave a partial file. Its exit code still reports the failure.
                    _logger.LogWarning(ex, "[TESTS]: Could not read the results in '{File}'", file);
                }
            }

            return results;
        }

        private static TestResult ReadResult(XElement element)
        {
            var outcome = element.Attribute("outcome")?.Value switch
            {
                "Passed" => TestOutcome.Passed,
                "NotExecuted" => TestOutcome.Skipped,
                _ => TestOutcome.Failed
            };

            return new TestResult(
                element.Attribute("testName")?.Value ?? "(unnamed test)",
                outcome,
                Text("Message"),
                Text("StackTrace")
            );

            string Text(string name) =>
                element.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? string.Empty;
        }

        private static string Summarize(int exitCode, string output, List<TestResult> results)
        {
            var failed = results.Where(r => r.Outcome == TestOutcome.Failed).ToList();

            if (failed.Count > 0)
            {
                var text = new StringBuilder($"TESTS FAILED: {Counts(results)}\n");
                foreach (var result in failed.Take(MaxListed))
                {
                    text.Append($"- {result.Name}: {Shorten(result.Message.ReplaceLineEndings(" "), 300)}\n");
                }

                AppendMore(text, failed.Count);
                return text.Append(ReadResultsHint).ToString();
            }

            if (exitCode != 0)
            {
                //  Errors are repeated at the end of a build, with the project name after them
                var errors = output.Split('\n').Select(line => line.Trim())
                    .Where(line => ErrorLine().IsMatch(line)).Distinct().ToList();

                var text = new StringBuilder(results.Count == 0
                    ? "THE TESTS DID NOT RUN: the build or the test run failed.\n"
                    : $"THE TEST RUN FAILED before it finished: {Counts(results)}\n");

                foreach (var error in errors.Take(MaxListed))
                    text.Append($"- {Shorten(error, 400)}\n");

                if (errors.Count == 0)
                    text.Append(output.Length <= MaxDetailLength ? output : output[^MaxDetailLength..]);

                AppendMore(text, errors.Count);
                return text.ToString().TrimEnd();
            }

            return results.Any(r => r.Outcome == TestOutcome.Passed)
                ? $"ALL TESTS PASSED: {Counts(results)}"
                : $"NO TESTS RAN: {Counts(results)}. Check the path and the filter.";
        }

        private static string Counts(List<TestResult> results) =>
            $"{results.Count(r => r.Outcome == TestOutcome.Passed)} passed, " +
            $"{results.Count(r => r.Outcome == TestOutcome.Failed)} failed, " +
            $"{results.Count(r => r.Outcome == TestOutcome.Skipped)} skipped";

        private static void AppendDetail(StringBuilder text, string detail)
        {
            if (detail.Length > 0)
                text.Append(Shorten(detail, MaxDetailLength)).Append('\n');
        }

        private static void AppendMore(StringBuilder text, int count)
        {
            if (count > MaxListed)
                text.Append($"...and {count - MaxListed} more.\n");
        }

        private static string Shorten(string text, int length) =>
            text.Length <= length ? text : text[..length].TrimEnd() + "...";

        private enum TestOutcome { Passed, Failed, Skipped }

        private sealed record TestResult(string Name, TestOutcome Outcome, string Message, string StackTrace);

        //  The filter becomes part of an MSBuild property. Leave out ; % $ and @, which mean something there.
        [GeneratedRegex(@"\A[\w.=!~&|(),+` ""-]{1,300}\z")]
        private static partial Regex SafeFilter();

        [GeneratedRegex("[A-Za-z0-9]+")]
        private static partial Regex NameWord();

        [GeneratedRegex(@"\berror\s+[A-Z]+\d+\s*:|^error\s*:|\[FATAL ERROR\]|Test Run Aborted", RegexOptions.IgnoreCase)]
        private static partial Regex ErrorLine();
    }
}
