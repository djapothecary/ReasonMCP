using System.Runtime.CompilerServices;
using Microsoft.Extensions.Configuration;
using ReasonMCP.Core.Configurations;

namespace ReasonMCP.Core.Tests;

public sealed class SharedSettingsFilesTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("reason-settings-").FullName;

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    [Fact]
    public void Finds_the_settings_folder_above_the_build_output()
    {
        var settings = CreateFolder("ReasonMCP.Core", "SharedConfigurations");
        var output = CreateFolder("ReasonMCP.Server", "bin", "Debug", "net10.0");

        Assert.Equal(settings, SharedSettingsFiles.FindDirectory(null, [output]));
    }

    [Fact]
    public void Configured_folder_wins_over_the_search()
    {
        CreateFolder("ReasonMCP.Core", "SharedConfigurations");
        var chosen = CreateFolder("my-settings");

        Assert.Equal(chosen, SharedSettingsFiles.FindDirectory(chosen, [_temp]));
    }

    [Fact]
    public void Wrong_configured_folder_is_an_error_not_a_search()
    {
        CreateFolder("ReasonMCP.Core", "SharedConfigurations");

        Assert.Throws<DirectoryNotFoundException>(
            () => SharedSettingsFiles.FindDirectory(Path.Combine(_temp, "typo"), [_temp])
        );
    }

    [Fact]
    public void Fallback_is_used_only_when_the_search_finds_nothing()
    {
        var fallback = CreateFolder("old-location");
        Assert.Equal(fallback, SharedSettingsFiles.FindDirectory(null, [_temp], fallback));

        var settings = CreateFolder("ReasonMCP.Core", "SharedConfigurations");
        Assert.Equal(settings, SharedSettingsFiles.FindDirectory(null, [_temp], fallback));
    }

    [Fact]
    public void Error_explains_how_to_create_the_settings()
    {
        var error = Assert.Throws<DirectoryNotFoundException>(
            () => SharedSettingsFiles.FindDirectory(null, [_temp])
        );

        Assert.Contains("SharedConfigurations.Templates", error.Message);
        Assert.Contains(SharedSettingsFiles.DirectoryVariable, error.Message);
    }

    [Fact]
    public void Missing_files_are_reported_together()
    {
        CopyTemplates();
        File.Delete(Path.Combine(_temp, "chatSettings.json"));
        File.Delete(Path.Combine(_temp, "skillSettings.json"));

        var error = Assert.Throws<FileNotFoundException>(
            () => new ConfigurationBuilder().AddSharedSettingsFiles(_temp)
        );

        Assert.Contains("chatSettings.json, skillSettings.json", error.Message);
    }

    [Fact]
    public void Templates_use_paths_relative_to_wherever_they_are_copied()
    {
        CopyTemplates();

        var values = Load().AsEnumerable().Where(pair => pair.Value is not null).ToList();

        Assert.DoesNotContain(values, pair => pair.Value!.Contains(SharedSettingsFiles.DirectoryToken));
        Assert.All(
            values.Where(pair => Path.IsPathFullyQualified(pair.Value!)),
            pair => Assert.StartsWith(_temp, pair.Value)
        );
    }

    [Fact]
    public void Templates_set_every_path_the_server_needs_and_scan_nothing()
    {
        CopyTemplates();
        var settings = Load();

        //  ErrorOnUnknownConfiguration catches misspelled names, which would otherwise be ignored
        T Bind<T>() where T : new() =>
            settings.GetSection(typeof(T).Name).Get<T>(o => o.ErrorOnUnknownConfiguration = true)!;

        var storage = Bind<StorageConfigSettings>();
        Assert.All(
            [storage.CodebaseDbPath, storage.DocumentsDbPath, storage.ReferenceDbPath, storage.IngestionQueueDbPath],
            path => Assert.StartsWith(_temp, path)
        );

        Assert.False(Bind<CodebaseScanSettings>().Enabled);
        Assert.False(Bind<DocumentScanSettings>().Enabled);
        Assert.False(Bind<ReferenceScanSettings>().Enabled);
        Assert.True(Bind<EscapeHatchSettings>().Enabled);
        Assert.NotEmpty(Bind<FileSystemSecuritySettings>().AllowedRootDirectories);
        Assert.NotEmpty(Bind<SkillSettings>().MicrosoftSkillsDirectory);
        Assert.NotEmpty(Bind<PlaybookSettings>().ReasonMCPRootDirectory);
        Bind<AgentTaskWorkerSettings>();
        Bind<GatewaySettings>();
        Bind<TestingSettings>();
    }

    [Fact]
    public void Every_agent_in_the_templates_has_a_profile_in_the_repository()
    {
        var settings = new ConfigurationBuilder().AddSharedSettingsFiles(TemplatesFolder()).Build();
        using var _ = settings as IDisposable;

        var agents = settings.GetSection("ChatSettings").Get<ChatSettings>()!.Agents;

        Assert.NotEmpty(agents);
        Assert.All(agents.Values, agent => Assert.True(File.Exists(agent.AgentProfilePath), agent.AgentProfilePath));
    }

    private IConfigurationRoot Load()
    {
        var settings = new ConfigurationBuilder().AddSharedSettingsFiles(_temp).Build();
        //  Values stay readable; this stops the file watchers so the folder can be deleted
        (settings as IDisposable)?.Dispose();
        return settings;
    }

    private void CopyTemplates()
    {
        foreach (var name in SharedSettingsFiles.FileNames)
        {
            File.Copy(Path.Combine(TemplatesFolder(), name), Path.Combine(_temp, name));
        }
    }

    private string CreateFolder(params string[] parts) =>
        Directory.CreateDirectory(Path.Combine([_temp, .. parts])).FullName;

    private static string TemplatesFolder([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(thisFile)!, "..", "ReasonMCP.Core", "SharedConfigurations.Templates"
        ));
}
