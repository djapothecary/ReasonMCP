using System.Text.Json.Serialization;

namespace ReasonMCP.Core.Configurations
{
    public class DocumentScanSettings
    {
        public bool Enabled { get; set; } = false;
        public int BatchSize { get; set; }
        public bool RunFileScan { get; set; } = false;
        public bool ProcessFiles { get; set; } = false;
        public bool GenerateEmbeddings { get; set; } = false;
        public bool WriteConvertedOutput { get; set; } = false;
        public List<string> RootDirectories { get; set; } = [];
        public List<string> SubDirectories { get; set; } = [];
        public List<string> ExcludedDirectories { get; set; } = [];

        /// <summary>
        /// Folders skipped by name wherever they appear. The defaults cover the Markdowns\, Processed\ and
        /// Temp\ folders the old document pipeline wrote next to source files, the debug output folder,
        /// the database folder and tool/build folders. Entries in the JSON are added to these.
        /// </summary>
        public List<string> ExcludedDirectoryNames { get; set; } =
        [
            "Markdowns", "Processed", "Temp", "ConvertedMarkdown", "VectorDb",
            ".git", ".vs", "node_modules", "bin", "obj"
        ];
        public List<string> ExcludeFilesContaining { get; set; } = [];
        public List<string> ReferenceExtensions { get; set; } = [];

        //  Generated flat list
        [JsonIgnore]
        public IEnumerable<string> AllReferenceExtensions =>
            ReferenceExtensions.Distinct(StringComparer.OrdinalIgnoreCase);
    }
}