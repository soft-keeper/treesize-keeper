using System.Collections.Generic;

namespace TreesizeKeeper.Models
{
    /// <summary>Persisted user preferences (serialized as JSON).</summary>
    public sealed class AppSettings
    {
        public List<string> RecentPaths { get; set; } = new List<string>();

        public string Unit { get; set; } = "Auto";

        public bool ShowSize { get; set; } = true;
        public bool ShowAllocated { get; set; } = true;
        public bool ShowFiles { get; set; } = true;
        public bool ShowFolders { get; set; } = true;
        public bool ShowPercent { get; set; } = true;
        public bool ShowModified { get; set; } = true;

        public bool IncludeHidden { get; set; } = true;
        public bool IncludeSystem { get; set; } = true;
        public bool FollowReparsePoints { get; set; } = false;
        public List<string> Exclusions { get; set; } = new List<string>();

        public string SortField { get; set; } = "Allocated";
        public bool SortDescending { get; set; } = true;

        public double? WindowLeft { get; set; }
        public double? WindowTop { get; set; }
        public double WindowWidth { get; set; } = 1440;
        public double WindowHeight { get; set; } = 900;
        public bool WindowMaximized { get; set; } = false;

        public bool ConfirmDelete { get; set; } = true;
        public bool ShowFreeSpace { get; set; } = true;
    }
}
