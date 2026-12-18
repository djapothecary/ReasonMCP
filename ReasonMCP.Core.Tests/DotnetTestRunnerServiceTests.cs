using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Services;

namespace ReasonMCP.Core.Tests;

public sealed class DotnetTestRunnerServiceTests : IDisposable
{
    private const string Passed = """<UnitTestResult testName="A.Works" outcome="Passed" />""";
    private const string Skipped = """<UnitTestResult testName="A.Later" outcome="NotExecuted" />""";
    private const string Failed = """
        <UnitTestResult testName="A.Breaks" outcome="Failed"><Output><ErrorInfo>
        <Message>Expected: 1</Message><StackTrace>at A.Breaks() in A.cs:line 7</StackTrace></ErrorInfo></Output></UnitTestResult>
        """;

    private readonly string _temp = Directory.CreateTempSubdirectory("reason-dozer-").FullName;
    private readonly string _project;

    public DotnetTestRunnerServiceTests()
    {
        _project = AddFile("app/App.Tests.csproj");
        AddFile("other/Other.csproj");
        AddFile("app-secrets/Secret.csproj");
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    [Fact]
    public async Task Passing_tests_are_reported()
    {
        Assert.Equal("ALL TESTS PASSED: 1 passed, 0 failed, 1 skipped", await Runner(0, Passed + Skipped).RunTestsAsync(_project));
    }

    [Fact]
    public async Task Failing_tests_are_named_and_their_details_can_be_read_after()
    {
        var runner = Runner(1, Passed + Failed);

        var summary = await runner.RunTestsAsync(_project);
        Assert.StartsWith("TESTS FAILED: 1 passed, 1 failed, 0 skipped", summary);
        Assert.Contains("A.Breaks: Expected: 1", summary);

        var details = await runner.ReadLastResultsAsync(_project);
        Assert.Contains("A.cs:line 7", details);
        Assert.DoesNotContain("A.Works", details);
        Assert.Contains("PASSED: A.Works", await runner.ReadLastResultsAsync(_project, "works"));
    }

    [Theory]
    [InlineData(1, "", "A.cs(3,1): error CS1002: ; expected", "THE TESTS DID NOT RUN", "CS1002")]
    [InlineData(1, "", "Something odd", "THE TESTS DID NOT RUN", "Something odd")]
    [InlineData(1, Passed, "Test Run Aborted.", "THE TEST RUN FAILED before it finished", "Aborted")]
    [InlineData(0, "", "No test matches", "NO TESTS RAN", "filter")]
    [InlineData(0, Skipped, "", "NO TESTS RAN", "1 skipped")]
    [InlineData(0, Failed, "", "TESTS FAILED", "A.Breaks")]
    public async Task Anything_but_a_clean_run_is_never_called_a_pass(int exitCode, string results, string output, string start, string detail)
    {
        var summary = await Runner(exitCode, results, output).RunTestsAsync(_project);

        Assert.StartsWith(start, summary);
        Assert.Contains(detail, summary);
    }

    [Fact]
    public async Task Results_of_an_earlier_run_are_not_counted_again()
    {
        await Runner(1, Failed).RunTestsAsync(_project);

        Assert.StartsWith("ALL TESTS PASSED: 1 passed, 0 failed", await Runner(0, Passed).RunTestsAsync(_project));
    }

    [Theory]
    [InlineData("other/Other.csproj")]
    [InlineData("app-secrets/Secret.csproj")]
    [InlineData("app/../other/Other.csproj")]
    [InlineData("app/Missing.csproj")]
    [InlineData("app")]
    public async Task Only_projects_in_the_test_folders_are_run(string path)
    {
        var runner = Runner(0, Passed);

        Assert.StartsWith("[ERROR]", await runner.RunTestsAsync(Path.Combine(_temp, path)));
        Assert.StartsWith("[ERROR]", await runner.ReadLastResultsAsync(Path.Combine(_temp, path)));
        Assert.StartsWith("[ERROR]", await runner.RunTestsAsync("App.Tests.csproj"));
        Assert.Null(runner.Started);
    }

    [Fact]
    public async Task Nothing_runs_until_a_test_folder_is_set()
    {
        var runner = Runner(0, Passed, folders: []);

        Assert.Contains("TestDirectories", await runner.RunTestsAsync(_project));
        Assert.Null(runner.Started);
    }

    [Theory]
    [InlineData("A;Evil=1")]
    [InlineData("$(Evil)")]
    [InlineData("%3BEvil=1")]
    [InlineData("A\nB")]
    public async Task Filters_cannot_set_build_properties(string filter)
    {
        var runner = Runner(0, Passed);

        Assert.StartsWith("[ERROR]", await runner.RunTestsAsync(_project, filter));
        Assert.Null(runner.Started);
    }

    [Fact]
    public async Task A_filter_is_passed_on_as_one_argument()
    {
        var runner = Runner(0, Passed);
        await runner.RunTestsAsync(_project, "FullyQualifiedName~A&Category!=Slow");

        Assert.Equal(["--filter", "FullyQualifiedName~A&Category!=Slow"], runner.Started!.ArgumentList.TakeLast(2));
    }

    [Fact]
    public async Task A_second_run_is_refused_and_a_stuck_run_is_stopped()
    {
        var runner = Runner(0, Passed);
        runner.Hang = true;

        var first = runner.RunTestsAsync(_project);
        Assert.Contains("already in progress", await runner.RunTestsAsync(_project));
        Assert.StartsWith("TESTS DID NOT FINISH", await first);

        runner.Hang = false;
        Assert.StartsWith("ALL TESTS PASSED", await runner.RunTestsAsync(_project));
    }

    [Fact]
    public async Task Reading_before_any_run_says_so()
    {
        Assert.Contains("run_unit_tests", await Runner(0, "").ReadLastResultsAsync(_project));
    }

    [Theory]
    [InlineData("My.Core.Tests", "My.Core.Tests.csproj")]
    [InlineData("my.core.tests.csproj", "My.Core.Tests.csproj")]
    [InlineData("the Core tests", "My.Core.Tests.csproj")]
    [InlineData("data/My.Data.Tests.csproj", "My.Data.Tests.csproj")]
    [InlineData("My", "My.slnx")]
    [InlineData("My.slnx", "My.slnx")]
    public async Task A_project_can_be_given_by_name(string name, string expected)
    {
        AddNamedProjects();
        var runner = Runner(0, Passed);

        Assert.StartsWith("ALL TESTS PASSED", await runner.RunTestsAsync(name));
        Assert.Equal(expected, Path.GetFileName(runner.Started!.ArgumentList[1]));
        Assert.StartsWith("Results from", await runner.ReadLastResultsAsync(name));
    }

    [Theory]
    [InlineData("Engine", "does not match")]
    [InlineData("Other", "does not match")]
    [InlineData("m", "more than one")]
    [InlineData("tests", "does not match")]
    public async Task An_unclear_name_lists_the_choices(string name, string message)
    {
        AddNamedProjects();
        var runner = Runner(0, Passed);

        var text = await runner.RunTestsAsync(name);

        Assert.Contains(message, text);
        Assert.EndsWith("My.Core.Tests.csproj, My.Data.Tests.csproj, My.slnx", text);
        Assert.Null(runner.Started);
    }

    private void AddNamedProjects()
    {
        const string TestProject = """<Project><PackageReference Include="Microsoft.NET.Test.Sdk" /></Project>""";

        AddFile("app/My.slnx");
        AddFile("app/core/My.Core.Tests.csproj", TestProject);
        AddFile("app/data/My.Data.Tests.csproj", TestProject);
        AddFile("app/core/My.Core.csproj");
        AddFile("app/.hidden/Engine.Tests.csproj", TestProject);
        AddFile("app/core/obj/Engine.Tests.csproj", TestProject);
        AddFile("other/Other.Tests.csproj", TestProject);
    }

    private string AddFile(string path, string content = "<Project />")
    {
        var full = Path.GetFullPath(Path.Combine(_temp, path));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    private FakeRunner Runner(int exitCode, string results, string output = "", List<string>? folders = null) =>
        new(Path.Combine(_temp, "results"), exitCode, results, output, folders ?? [Path.Combine(_temp, "app")]);

    /// <summary>Writes a result file the way dotnet would, without starting it.</summary>
    private sealed class FakeRunner(string root, int exitCode, string results, string output, List<string> folders)
        : DotnetTestRunnerService(
            new FixedOptions(new TestingSettings { TestDirectories = folders }),
            NullLogger<DotnetTestRunnerService>.Instance)
    {
        public ProcessStartInfo? Started { get; private set; }
        public bool Hang { get; set; }

        protected override string ResultsRoot => root;
        protected override TimeSpan Timeout => Hang ? TimeSpan.FromMilliseconds(300) : TimeSpan.FromMinutes(1);

        protected override async Task<(int, string)> RunDotnetAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken)
        {
            Started = startInfo;
            if (Hang)
                await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);

            if (results.Length > 0)
            {
                var folder = startInfo.ArgumentList[startInfo.ArgumentList.IndexOf("--results-directory") + 1];
                await File.WriteAllTextAsync(
                    Path.Combine(folder, $"{Guid.NewGuid():N}.trx"),
                    $"<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results>{results}</Results></TestRun>",
                    cancellationToken);
            }

            return (exitCode, output);
        }
    }

    private sealed class FixedOptions(TestingSettings value) : IOptionsMonitor<TestingSettings>
    {
        public TestingSettings CurrentValue => value;
        public TestingSettings Get(string? name) => value;
        public IDisposable? OnChange(Action<TestingSettings, string?> listener) => null;
    }
}
