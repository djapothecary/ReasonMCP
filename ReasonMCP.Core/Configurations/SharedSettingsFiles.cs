using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;

namespace ReasonMCP.Core.Configurations
{
    /// <summary>
    /// Finds the settings folder and loads the JSON files the Server and Console share.
    /// </summary>
    public static class SharedSettingsFiles
    {
        /// <summary>Environment variable that names the settings folder, overriding the search.</summary>
        public const string DirectoryVariable = "REASONMCP_SETTINGS_DIR";

        /// <summary>
        /// In a settings value, stands for the folder the settings file is in. It lets the
        /// templates use paths that work wherever the repository was cloned.
        /// </summary>
        public const string DirectoryToken = "{SettingsDir}";

        public static readonly IReadOnlyList<string> FileNames =
        [
            "agentTaskWorkerSettings.json",
            "chatSettings.json",
            "codebaseScanSettings.json",
            "documentScanSettings.json",
            "escapeHatchSettings.json",
            "fileSystemSecuritySettings.json",
            "gatewaySettings.json",
            "playbookSettings.json",
            "referenceScanSettings.json",
            "skillSettings.json",
            "storageConfigSettings.json",
            "testingSettings.json"
        ];

        private static readonly string RepositoryFolder = Path.Combine("ReasonMCP.Core", "SharedConfigurations");

        //  Where the settings were read from before the folder could be configured. Published
        //  copies outside the repository still rely on it when the variable is not set.
        private const string LegacyDirectory = @"C:\Source\ReasonMCP\ReasonMCP.Core\SharedConfigurations";

        /// <summary>Adds every shared settings file, or throws one error that lists what is missing.</summary>
        public static IConfigurationBuilder AddSharedSettingsFiles(this IConfigurationBuilder builder)
        {
            var directory = FindDirectory(
                Environment.GetEnvironmentVariable(DirectoryVariable),
                [AppContext.BaseDirectory, Directory.GetCurrentDirectory()],
                LegacyDirectory
            );

            return builder.AddSharedSettingsFiles(directory);
        }

        public static IConfigurationBuilder AddSharedSettingsFiles(
            this IConfigurationBuilder builder,
            string directory
        )
        {
            var missing = FileNames.Where(name => !File.Exists(Path.Combine(directory, name))).ToList();
            if (missing.Count > 0)
            {
                throw new FileNotFoundException(
                    $"Missing settings file(s) in '{directory}': {string.Join(", ", missing)}. " +
                    "Copy them from ReasonMCP.Core/SharedConfigurations.Templates."
                );
            }

            foreach (var name in FileNames)
            {
                var source = new SettingsFileSource(directory)
                {
                    Path = Path.Combine(directory, name),
                    Optional = false,
                    ReloadOnChange = true
                };
                source.ResolveFileProvider();
                builder.Add(source);
            }

            return builder;
        }

        /// <summary>
        /// Uses <paramref name="configured"/> when given. Otherwise walks up from each start folder to a
        /// repository that has a settings folder, then tries <paramref name="fallback"/>.
        /// </summary>
        public static string FindDirectory(string? configured, IEnumerable<string> startFolders, string? fallback = null)
        {
            if (!string.IsNullOrWhiteSpace(configured))
            {
                //  An explicit choice that is wrong must not silently load some other settings
                return Directory.Exists(configured)
                    ? Path.GetFullPath(configured)
                    : throw new DirectoryNotFoundException(
                        $"{DirectoryVariable} points to a folder that does not exist: '{configured}'."
                    );
            }

            foreach (var start in startFolders)
            {
                for (var folder = new DirectoryInfo(start); folder is not null; folder = folder.Parent)
                {
                    var candidate = Path.Combine(folder.FullName, RepositoryFolder);
                    if (Directory.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            if (Directory.Exists(fallback))
            {
                return fallback;
            }

            throw new DirectoryNotFoundException(
                "No settings folder was found. In the repository, copy ReasonMCP.Core/SharedConfigurations.Templates " +
                $"to ReasonMCP.Core/SharedConfigurations, or set {DirectoryVariable} to your settings folder."
            );
        }

        private sealed class SettingsFileSource(string directory) : JsonConfigurationSource
        {
            public override IConfigurationProvider Build(IConfigurationBuilder builder)
            {
                EnsureDefaults(builder);
                return new SettingsFileProvider(this, directory);
            }
        }

        private sealed class SettingsFileProvider(JsonConfigurationSource source, string directory)
            : JsonConfigurationProvider(source)
        {
            //  Runs on the first load and on every reload, so an edited file is expanded too
            public override void Load(Stream stream)
            {
                base.Load(stream);

                foreach (var (key, value) in Data.ToList())
                {
                    if (value?.Contains(DirectoryToken, StringComparison.Ordinal) == true)
                    {
                        Data[key] = value.Replace(DirectoryToken, directory, StringComparison.Ordinal);
                    }
                }
            }
        }
    }
}
