using ReasonMCP.Agents.Review;

namespace ReasonMCP.Agents.Tests;

public class CSharpReviewerTests
{
    private const string Scoped = "services.AddScoped<AppDbContext>();\n";

    [Theory]
    [InlineData("services.AddSingleton<Reports>(); public class Reports(AppDbContext db) { }")]
    [InlineData("services.AddSingleton<IReports, Reports>(); public class Reports { public Reports(AppDbContext db) { } }")]
    [InlineData("services.AddSingleton(typeof(IReports), typeof(Reports)); public class Reports(Data.AppDbContext? db) { }")]
    [InlineData("services.AddHostedService<Reports>(); public class Reports(AppDbContext db) { }")]
    [InlineData("services.AddSingleton<Reports>(sp => new Reports(sp.GetRequiredService<AppDbContext>()));")]
    [InlineData("services.AddSingleton<Reports>(); services.AddTransient<IRepo, Repo>(); public class Reports(IRepo repo) { } public class Repo(AppDbContext db) { }")]
    public void Finds_captive_dependencies(string code) => AssertOnly(ReviewRule.CaptiveDependency, Scoped + code);

    [Theory]
    [InlineData("services.AddScoped<Reports>(); public class Reports(AppDbContext db) { }")]
    [InlineData("services.AddSingleton<Reports>(); public class Reports(IServiceScopeFactory scopes) { }")]
    [InlineData("services.AddSingleton<Reports>(); public class Reports(Unknown thing) { }")]
    [InlineData("services.AddSingleton<Reports>(sp => { using var scope = sp.CreateScope(); return new Reports(scope.ServiceProvider.GetRequiredService<AppDbContext>().Name); });")]
    [InlineData("services.AddSingleton<A>(); services.AddTransient<B>(); public class A(B b) { } public class B(A a) { }")]
    public void Accepts_valid_lifetimes(string code) => AssertPasses(Scoped + code);

    [Fact]
    public void Finds_a_captive_dependency_across_files()
    {
        var result = CSharpReviewer.Review(
        [
            new("Program.cs", "builder.Services.AddDbContext<AppDb>(o => { });\nbuilder.Services.AddSingleton<Reports>();"),
            new("Reports.cs", "namespace App;\npublic sealed class Reports(AppDb db);"),
        ]);

        var finding = Assert.Single(result.Findings);
        Assert.Equal(("Program.cs", 2, "Singleton Reports keeps scoped AppDb"), (finding.FileName, finding.Line, finding.Problem));
        Assert.Equal(60, result.Score);
    }

    [Theory]
    [InlineData("public class Mailer { public ISmtpClient Client { get; set; } }")]
    [InlineData("public class Mailer { private ISmtpClient _client; public Mailer(ISmtpClient client) { _client = client; } }")]
    public void Finds_dependencies_that_can_be_replaced(string code) => AssertOnly(ReviewRule.MutableDependency, code);

    [Theory]
    [InlineData("public class Mailer(ISmtpClient client) { }")]
    [InlineData("public class Mailer { private readonly ISmtpClient _client; public Mailer(ISmtpClient client) { _client = client; } }")]
    [InlineData("public class Mailer { public ISmtpClient Client { get; init; } public ISmtpClient Other { get; private set; } }")]
    [InlineData("public class Order { public string Name { get; set; } public IList<int> Items { get; set; } public int Id { get; set; } }")]
    [InlineData("public class Page { [Inject] public ISmtpClient Client { get; set; } }")]
    [InlineData("public class Cache { private IClock _clock; public Cache(IClock clock) { _clock = clock; } public void Use(IClock other) { _clock = other; } }")]
    public void Accepts_immutable_dependencies_and_plain_data(string code) => AssertPasses(code);

    [Theory]
    [InlineData("""string Load(HttpClient http) { return http.GetStringAsync("x").Result; }""")]
    [InlineData("""string Load(HttpClient http) { return http.GetStringAsync("x").GetAwaiter().GetResult(); }""")]
    [InlineData("""string Load(HttpClient http) { var text = http.GetStringAsync("x"); return text.Result; }""")]
    [InlineData("void Run(Task work) { work.Wait(); }")]
    [InlineData("void Run(Task a, Task b) { Task.WaitAll(a, b); }")]
    public void Finds_blocking_calls(string code) => AssertOnly(ReviewRule.BlockingCall, code);

    [Theory]
    [InlineData("public async void SaveAsync(Order order) { await _repository.SaveAsync(order); }")]
    [InlineData("public class A { async void Save() { await Task.Delay(1); } }")]
    public void Finds_async_void(string code) => AssertOnly(ReviewRule.AsyncVoid, code);

    [Theory]
    [InlineData("async Task Run() { SaveAsync(); await Task.Delay(1); }")]
    [InlineData("async Task Run() { _db?.SaveAsync().ConfigureAwait(false); await Task.Delay(1); }")]
    public void Finds_calls_that_are_not_awaited(string code) => AssertOnly(ReviewRule.MissingAwait, code);

    [Theory]
    [InlineData("async Task<string> Load(HttpClient http, CancellationToken ct) => await http.GetStringAsync(\"x\", ct);")]
    [InlineData("string Show(ActionContext context) { return context.Result.ToString(); }")]
    [InlineData("async Task<int> Add(Task<int> a, Task<int> b) { await Task.WhenAll(a, b); return a.Result + b.Result; }")]
    [InlineData("async void OnClick(object? sender, RoutedEventArgs e) { await Task.Delay(1); }")]
    [InlineData("void Start() { _ = RunAsync(); }")]
    [InlineData("Task Start() { return RunAsync(); }")]
    [InlineData("void Pause(Gate gate) { gate.Wait(); }")]
    public void Accepts_correct_async_code(string code) => AssertPasses(code);

    [Fact]
    public void Repeats_cost_less_and_the_score_never_drops_below_one()
    {
        string Repeat(int count) =>
            string.Join('\n', Enumerable.Range(0, count).Select(i => $"async void Save{i}() {{ await Task.Delay(1); }}"));

        Assert.Equal(65, Review(Repeat(3)).Score);
        Assert.Equal(1, Review(Repeat(30)).Score);

        var code = Repeat(3);
        Assert.Equal(Review(code).Findings, Review(code).Findings);
    }

    [Fact]
    public void Incomplete_code_is_reviewed_and_reported_as_incomplete()
    {
        var result = Review("public class A { async void Save() { await Task.Delay(1); ");

        Assert.True(result.HasSyntaxErrors);
        Assert.Single(result.Findings);
    }

    private static void AssertOnly(ReviewRule rule, string code)
    {
        var result = Review(code);
        Assert.Equal(rule, Assert.Single(result.Findings).Rule);
        Assert.False(result.HasSyntaxErrors);
        Assert.Equal(100 - rule.Penalty, result.Score);
    }

    private static void AssertPasses(string code)
    {
        var result = Review(code);
        Assert.Empty(result.Findings);
        Assert.False(result.HasSyntaxErrors);
        Assert.Equal(100, result.Score);
    }

    private static ReviewResult Review(string code) => CSharpReviewer.Review([new SourceFile("Test.cs", code)]);
}
