using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ReasonMCP.Core.Configurations;
using ReasonMCP.Skills.Interfaces;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace ReasonMCP.Skills.Services
{
    /// <summary>
    /// Reads skills from disk in either of these layouts, below the configured skills folder:
    ///
    ///   {category}\skills\{skill}\SKILL.md     (dotnet/skills plugins)
    ///   {category}\{skill}\SKILL.md
    ///
    /// Names from callers are only ever compared with folders and files that were found on disk.
    /// They are never made into a path, so a name such as "..\secrets" cannot leave the library.
    /// </summary>
    public class LocalSkillLibraryService : ISkillLibraryService
    {
        private const string SkillFileName = "SKILL.md";

        //  Some descriptions run to a thousand characters: too much to list for a small local model
        private const int MaxListedDescription = 200;

        private static readonly IDeserializer FrontMatterReader = new DeserializerBuilder().Build();

        private readonly IOptionsMonitor<SkillSettings> _settings;
        private readonly ILogger<LocalSkillLibraryService> _logger;

        public LocalSkillLibraryService(
            IOptionsMonitor<SkillSettings> options,
            ILogger<LocalSkillLibraryService> logger
        )
        {
            _settings = options;
            _logger = logger;
        }

        /// <summary>
        /// Get the available skill categories, with their descriptions
        /// </summary>
        public async Task<string> GetAvailableCategoriesAsync(
            CancellationToken cancellationToken = default
        )
        {
            var categories = FindCategories();
            if (categories.Count == 0)
            {
                _logger.LogWarning("[SKILLS]: No skills found in '{Directory}'", _settings.CurrentValue.MicrosoftSkillsDirectory);
                return "[ERROR]: No skills were found. Check MicrosoftSkillsDirectory in skillSettings.json.";
            }

            var list = new StringBuilder("Available skill categories:\n");
            foreach (var category in categories)
            {
                AppendItem(list, category.Name, await ReadCategoryDescriptionAsync(category, cancellationToken));
            }

            return list.Append("\nUse 'get_skills_in_category' to see the skills in one of these categories.").ToString();
        }

        /// <summary>
        /// Get the skills in a category, with their descriptions
        /// </summary>
        public async Task<string> GetSkillsInCategoryAsync(
            string categoryName,
            CancellationToken cancellationToken = default
        )
        {
            var category = FindCategory(categoryName);
            if (category is null)
                return UnknownCategory(categoryName);

            var list = new StringBuilder($"Skills in {category.Name}:\n");
            foreach (var folder in FindSkillFolders(category))
            {
                var skill = await ReadSkillAsync(folder, cancellationToken);
                AppendItem(list, skill.Name, skill.Description);
            }

            return list.Append("\nUse 'load_specific_skill' to read one of these skills.").ToString();
        }

        /// <summary>
        /// Get a skill's instructions, followed by the names of its supporting files
        /// </summary>
        public async Task<string> GetSpecificSkillContentAsync(
            string categoryName,
            string skillName,
            CancellationToken cancellationToken = default
        )
        {
            var (skill, error) = await FindSkillAsync(categoryName, skillName, cancellationToken);
            if (skill is null)
                return error;

            var content = new StringBuilder($"### SKILL LOADED: {skill.Name}\n\n{skill.Instructions}");

            var files = FindSupportingFiles(skill.Folder);
            if (files.Count > 0)
            {
                content.Append("\n\n### Supporting files (read with 'load_skill_file')\n");
                content.AppendJoin('\n', files.Select(file => $"- {file}"));
            }

            return content.ToString();
        }

        /// <summary>
        /// Get one of the supporting files listed with a skill
        /// </summary>
        public async Task<string> GetSkillFileAsync(
            string categoryName,
            string skillName,
            string filePath,
            CancellationToken cancellationToken = default
        )
        {
            var (skill, error) = await FindSkillAsync(categoryName, skillName, cancellationToken);
            if (skill is null)
                return error;

            var files = FindSupportingFiles(skill.Folder);
            var requested = filePath?.Trim().Replace('\\', '/');
            if (requested?.StartsWith("./", StringComparison.Ordinal) == true)
                requested = requested[2..];

            var file = FindByName(files, f => f, requested);
            if (file is null)
            {
                return files.Count == 0
                    ? $"[ERROR]: Skill '{skill.Name}' has no supporting files."
                    : $"[ERROR]: '{filePath}' is not a file of skill '{skill.Name}'. Its files are: {string.Join(", ", files)}";
            }

            var text = await File.ReadAllTextAsync(Path.Combine(skill.Folder.FullName, file), cancellationToken);
            return $"### SKILL FILE: {skill.Name}/{file}\n\n{text}";
        }

        private async Task<(Skill? Skill, string Error)> FindSkillAsync(
            string categoryName,
            string skillName,
            CancellationToken cancellationToken
        )
        {
            var category = FindCategory(categoryName);
            if (category is null)
                return (null, UnknownCategory(categoryName));

            //  The folder name and the name inside SKILL.md can differ: accept both. They are nearly
            //  always the same, so try the folder first and only open every file if that fails.
            var folders = FindSkillFolders(category);
            if (FindByName(folders, f => f.Name, skillName) is { } match)
                return (await ReadSkillAsync(match, cancellationToken), string.Empty);

            var skills = new List<Skill>();
            foreach (var folder in folders)
            {
                skills.Add(await ReadSkillAsync(folder, cancellationToken));
            }

            var skill = FindByName(skills, s => s.Name, skillName);

            return skill is null
                ? (null, $"[ERROR]: Skill '{skillName}' was not found in '{category.Name}'. Its skills are: {string.Join(", ", skills.Select(s => s.Name))}")
                : (skill, string.Empty);
        }

        private string UnknownCategory(string categoryName) =>
            $"[ERROR]: Category '{categoryName}' does not exist. The categories are: {string.Join(", ", FindCategories().Select(c => c.Name))}";

        private DirectoryInfo? FindCategory(string name) =>
            FindByName(EnumerateLibrary(), c => c.Name, name) is { } category && FindSkillFolders(category).Count > 0
                ? category
                : null;

        private List<DirectoryInfo> FindCategories() =>
            InNameOrder(EnumerateLibrary().Where(c => FindSkillFolders(c).Count > 0));

        private IEnumerable<DirectoryInfo> EnumerateLibrary()
        {
            //  Read the live value so a config reload takes effect without a restart
            var root = _settings.CurrentValue.MicrosoftSkillsDirectory;
            return Directory.Exists(root) ? new DirectoryInfo(root).EnumerateDirectories() : [];
        }

        private static List<DirectoryInfo> FindSkillFolders(DirectoryInfo category)
        {
            var nested = new DirectoryInfo(Path.Combine(category.FullName, "skills"));
            var folders = nested.Exists
                ? nested.EnumerateDirectories().Concat(category.EnumerateDirectories())
                : category.EnumerateDirectories();

            return InNameOrder(folders.Where(f => File.Exists(Path.Combine(f.FullName, SkillFileName))));
        }

        private static List<string> FindSupportingFiles(DirectoryInfo skillFolder) =>
            skillFolder
                .EnumerateFiles("*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(skillFolder.FullName, file.FullName).Replace('\\', '/'))
                .Where(path => !path.Equals(SkillFileName, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();

        private async Task<Skill> ReadSkillAsync(DirectoryInfo folder, CancellationToken cancellationToken)
        {
            var text = await File.ReadAllTextAsync(Path.Combine(folder.FullName, SkillFileName), cancellationToken);
            var (frontMatter, instructions) = SplitFrontMatter(text);

            Dictionary<string, object?>? values = null;
            try
            {
                values = FrontMatterReader.Deserialize<Dictionary<string, object?>?>(frontMatter);
            }
            catch (YamlException ex)
            {
                //  The instructions are still usable without a description
                _logger.LogWarning(ex, "[SKILLS]: Could not read the header of skill '{Skill}'", folder.Name);
            }

            return new Skill(folder, Value("name") ?? folder.Name, Value("description"), instructions);

            string? Value(string key) =>
                values?.GetValueOrDefault(key) is string value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
        }

        private static (string FrontMatter, string Body) SplitFrontMatter(string text)
        {
            var normalized = text.ReplaceLineEndings("\n");
            if (!normalized.StartsWith("---\n", StringComparison.Ordinal))
                return (string.Empty, normalized);

            var end = normalized.IndexOf("\n---\n", 3, StringComparison.Ordinal);
            return end < 0
                ? (string.Empty, normalized)
                : (normalized[4..Math.Max(4, end)], normalized[(end + 5)..].TrimStart());
        }

        private async Task<string?> ReadCategoryDescriptionAsync(DirectoryInfo category, CancellationToken cancellationToken)
        {
            var path = Path.Combine(category.FullName, "plugin.json");
            if (!File.Exists(path))
                return null;

            try
            {
                await using var stream = File.OpenRead(path);
                using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

                return json.RootElement.ValueKind == JsonValueKind.Object
                    && json.RootElement.TryGetProperty("description", out var description)
                    && description.ValueKind == JsonValueKind.String
                        ? description.GetString()
                        : null;
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "[SKILLS]: Could not read '{Path}'", path);
                return null;
            }
        }

        private static void AppendItem(StringBuilder list, string name, string? description)
        {
            list.Append("- ").Append(name);

            if (!string.IsNullOrWhiteSpace(description))
            {
                var line = string.Join(' ', description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                list.Append(": ").Append(
                    line.Length <= MaxListedDescription ? line : line[..MaxListedDescription].TrimEnd() + "..."
                );
            }

            list.Append('\n');
        }

        private static T? FindByName<T>(IEnumerable<T> items, Func<T, string> name, string? requested) where T : class =>
            items.FirstOrDefault(item => string.Equals(name(item), requested?.Trim(), StringComparison.OrdinalIgnoreCase));

        private static List<DirectoryInfo> InNameOrder(IEnumerable<DirectoryInfo> folders) =>
            folders.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();

        private sealed record Skill(DirectoryInfo Folder, string Name, string? Description, string Instructions);
    }
}
