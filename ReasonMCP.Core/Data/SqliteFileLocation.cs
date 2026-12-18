namespace ReasonMCP.Core.Data
{
    /// <summary>
    /// SQLite creates a missing database file but not a missing folder, so a fresh
    /// location (e.g. a new drive) needs its directory created before the first open.
    /// </summary>
    internal static class SqliteFileLocation
    {
        public static string EnsureDirectoryFor(string databasePath)
        {
            if (string.IsNullOrWhiteSpace(databasePath))
            {
                throw new InvalidOperationException(
                    "A database path is missing from StorageConfigSettings (storageConfigSettings.json)."
                );
            }

            var directory = Path.GetDirectoryName(Path.GetFullPath(databasePath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            return databasePath;
        }
    }
}
