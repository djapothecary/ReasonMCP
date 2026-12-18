using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Core.Interfaces;
using ReasonMCP.Core.Services;

namespace ReasonMCP.Core.Tests;

/// <summary>
/// The folder sandbox. Every path case runs against both checks: the global allowed roots
/// and an agent's own working directories. Nothing here touches the disk.
/// </summary>
public class FileSystemSecurityServiceTests
{
    private const string AgentId = "bella";

    [Theory]
    [InlineData(@"C:\Source\App", @"C:\Source\App")]
    [InlineData(@"C:\Source\App", @"C:\Source\App\")]
    [InlineData(@"C:\Source\App", @"C:\Source\App\src\Program.cs")]
    [InlineData(@"C:\Source\App\", @"C:\Source\App")]
    [InlineData(@"C:\Source\App\", @"C:\Source\App\Program.cs")]
    [InlineData(@"C:\Source\App", @"c:\source\app\Program.cs")]
    [InlineData(@"C:/Source/App", @"C:\Source\App\Program.cs")]
    [InlineData(@"C:\Source\App", @"C:\Source\App\src\..\Program.cs")]
    [InlineData(@"C:\", @"C:\Anything\file.txt")]
    public async Task Allows_the_folder_and_everything_inside_it(string allowed, string requested)
    {
        Assert.True(GlobalCheck(allowed, requested));
        Assert.True(await AgentCheck(allowed, requested));
    }

    [Theory]
    [InlineData(@"C:\Source\App", @"C:\Source\AppSecrets\keys.txt")]
    [InlineData(@"C:\Source\App", @"C:\Source\App.txt")]
    [InlineData(@"C:\Source\App", @"C:\Source\App\..\AppSecrets\keys.txt")]
    [InlineData(@"C:\Source\App", @"C:\Source\App\..\..\Windows\System32")]
    [InlineData(@"C:\Source\App", @"C:\Source")]
    [InlineData(@"C:\Source\App", @"D:\Source\App\Program.cs")]
    [InlineData(@"C:\Source\App", "")]
    public async Task Denies_everything_outside_the_folder(string allowed, string requested)
    {
        Assert.False(GlobalCheck(allowed, requested));
        Assert.False(await AgentCheck(allowed, requested));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("C:")]
    [InlineData("Source")]
    public async Task Blank_or_relative_allowed_entries_grant_nothing(string allowed)
    {
        Assert.False(GlobalCheck(allowed, @"C:\Windows\System32"));
        Assert.False(await AgentCheck(allowed, @"C:\Windows\System32"));
    }

    [Fact]
    public async Task Missing_lists_grant_nothing()
    {
        //  An empty JSON list or YAML key binds to null
        Assert.False(Create(null, null).IsPathAllowed(@"C:\Source"));
        Assert.False(await Create(null, null).IsAgentAllowedForWriteHereAsync(AgentId, @"C:\Source"));
    }

    [Theory]
    [InlineData("mcp-client")]
    [InlineData("")]
    public async Task Unknown_agents_cannot_write(string agentId)
    {
        var service = Create([@"C:\Source"], [@"C:\Source"]);

        Assert.False(await service.IsAgentAllowedForWriteHereAsync(agentId, @"C:\Source\a.txt"));
    }

    private static bool GlobalCheck(string allowed, string requested) =>
        Create([allowed], null).IsPathAllowed(requested);

    private static Task<bool> AgentCheck(string allowed, string requested) =>
        Create(null, [allowed]).IsAgentAllowedForWriteHereAsync(AgentId, requested);

    private static FileSystemSecurityService Create(List<string>? roots, List<string>? workingDirectories) =>
        new(
            new FixedProfile(new AgentProfile
            {
                Permissions = new AgentPermissions { AllowedWorkingDirectories = workingDirectories! }
            }),
            new FixedOptions<FileSystemSecuritySettings>(new() { AllowedRootDirectories = roots! }),
            new FixedOptions<ChatSettings>(new() { Agents = { [AgentId] = new AgentFeatureSettings() } })
        );

    private sealed class FixedProfile(AgentProfile profile) : IAgentProfileService
    {
        public Task<AgentProfile> LoadAgentProfileAsync(string filePath) => Task.FromResult(profile);
    }

    private sealed class FixedOptions<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
