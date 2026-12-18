namespace ReasonMCP.Core.Configurations
{
    public class TestingSettings
    {
        public bool Enabled { get; set; }
        public bool DebugOutput { get; set; }
        public bool EnableEnrichment { get; set; }

        /// <summary>
        /// Folders whose projects the test tools may build and run. Empty turns the tools off.
        /// </summary>
        public List<string> TestDirectories { get; set; } = [];
    }
}