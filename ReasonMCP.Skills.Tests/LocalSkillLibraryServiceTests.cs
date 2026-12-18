using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Skills.Services;

namespace ReasonMCP.Skills.Tests;

public sealed class LocalSkillLibraryServiceTests : IDisposable
{
    private readonly string _temp = Directory.CreateTempSubdirectory("reason-skills-").FullName;
    private readonly LocalSkillLibraryService _library;

    public LocalSkillLibraryServiceTests()
    {
        Write("library/web/plugin.json", """{ "description": "Web skills" }""");
        Write("library/web/skills/routing/SKILL.md", "---\nname: routing\ndescription: >\n  Map URLs\n  to code.\n---\n\n# Routing\nUse MapGet.");
        Write("library/web/skills/routing/references/advanced.md", "Advanced routing");
        Write("library/web/skills/tpyo-folder/skill.md", "---\r\nname: typo-folder\r\ndescription: \"Fixed: name\"\r\n---\r\nBody");
        Write("library/flat/notes/SKILL.md", "No header here");
        Write("library/empty/README.md", "Not a skill");
        Write("secrets/keys/SKILL.md", "SECRET");
        Write("library/secret.txt", "SECRET");

        _library = Open(Path.Combine(_temp, "library"));
    }

    public void Dispose() => Directory.Delete(_temp, recursive: true);

    [Fact]
    public async Task Lists_categories_that_have_skills()
    {
        var text = await _library.GetAvailableCategoriesAsync();

        Assert.Contains("- web: Web skills\n", text);
        Assert.Contains("- flat\n", text);
        Assert.DoesNotContain("empty", text);
    }

    [Fact]
    public async Task Lists_skills_with_their_descriptions_on_one_line()
    {
        var text = await _library.GetSkillsInCategoryAsync("Web");

        Assert.Contains("- routing: Map URLs to code.\n", text);
        Assert.Contains("- typo-folder: Fixed: name\n", text);
    }

    [Fact]
    public async Task Loads_instructions_without_the_header_and_lists_files()
    {
        var text = await _library.GetSpecificSkillContentAsync("web", "routing");

        Assert.Contains("# Routing\nUse MapGet.", text);
        Assert.Contains("- references/advanced.md", text);
        Assert.DoesNotContain("description:", text);
    }

    [Theory]
    [InlineData("web", "typo-folder", "Body")]
    [InlineData("web", "tpyo-folder", "Body")]
    [InlineData("flat", "notes", "No header here")]
    public async Task Finds_skills_by_either_name_and_in_either_layout(string category, string skill, string expected)
    {
        Assert.Contains(expected, await _library.GetSpecificSkillContentAsync(category, skill));
    }

    [Theory]
    [InlineData("references/advanced.md")]
    [InlineData(@"references\advanced.md")]
    [InlineData("./references/advanced.md")]
    public async Task Loads_a_supporting_file(string path)
    {
        Assert.Contains("Advanced routing", await _library.GetSkillFileAsync("web", "routing", path));
    }

    [Fact]
    public async Task Wrong_names_list_the_valid_ones()
    {
        Assert.Contains("flat, web", await _library.GetSkillsInCategoryAsync("wbe"));
        Assert.Contains("routing, typo-folder", await _library.GetSpecificSkillContentAsync("web", "rooting"));
        Assert.Contains("references/advanced.md", await _library.GetSkillFileAsync("web", "routing", "nope.md"));
    }

    [Fact]
    public async Task Names_cannot_reach_outside_the_library()
    {
        var absolute = Path.Combine(_temp, "library", "secret.txt");

        string[] results =
        [
            await _library.GetSkillsInCategoryAsync("../secrets"),
            await _library.GetSpecificSkillContentAsync("../secrets", "keys"),
            await _library.GetSpecificSkillContentAsync("web", "../../../secrets/keys"),
            await _library.GetSkillFileAsync("web", "routing", "../../../secret.txt"),
            await _library.GetSkillFileAsync("web", "routing", absolute),
            await _library.GetSpecificSkillContentAsync("", ""),
        ];

        Assert.All(results, text => Assert.StartsWith("[ERROR]", text));
        Assert.All(results, text => Assert.DoesNotContain("SECRET", text));
    }

    [Fact]
    public async Task Missing_library_folder_names_the_setting()
    {
        var text = await Open(Path.Combine(_temp, "missing")).GetAvailableCategoriesAsync();

        Assert.Contains("MicrosoftSkillsDirectory", text);
    }

    /// <summary>Every skill in .reason/dotnet, found from disk independently of the library.</summary>
    [Fact]
    public async Task Every_bundled_skill_and_supporting_file_loads()
    {
        var root = BundledSkills();
        var library = Open(root);
        var skillFiles = Directory.GetFiles(root, "SKILL.md", SearchOption.AllDirectories);
        Assert.True(skillFiles.Length > 50);

        foreach (var skillFile in skillFiles)
        {
            var folder = Path.GetDirectoryName(skillFile)!;
            var parts = Path.GetRelativePath(root, folder).Split(Path.DirectorySeparatorChar);
            var (category, skill) = (parts[0], parts[^1]);

            Assert.StartsWith("### SKILL LOADED", await library.GetSpecificSkillContentAsync(category, skill));

            foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(f => f != skillFile))
            {
                var text = await library.GetSkillFileAsync(category, skill, Path.GetRelativePath(folder, file));
                Assert.StartsWith("### SKILL FILE", text);
            }
        }

        foreach (var category in Directory.GetDirectories(root).Select(d => Path.GetFileName(d)!))
        {
            var lines = (await library.GetSkillsInCategoryAsync(category)).Split('\n').Where(l => l.StartsWith("- "));
            Assert.All(lines, line => Assert.Contains(": ", line));
        }
    }

    private void Write(string path, string content)
    {
        var full = Path.Combine(_temp, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private static LocalSkillLibraryService Open(string folder) =>
        new(
            new FixedOptions(new SkillSettings { MicrosoftSkillsDirectory = folder }),
            NullLogger<LocalSkillLibraryService>.Instance
        );

    private static string BundledSkills([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".reason", "dotnet", "plugins"));

    private sealed class FixedOptions(SkillSettings value) : IOptionsMonitor<SkillSettings>
    {
        public SkillSettings CurrentValue => value;
        public SkillSettings Get(string? name) => value;
        public IDisposable? OnChange(Action<SkillSettings, string?> listener) => null;
    }
}
