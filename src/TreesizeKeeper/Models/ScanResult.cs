using System;
using System.Collections.Generic;
using TreesizeKeeper.Services;

namespace TreesizeKeeper.Models
{
    public sealed class ScanResult
    {
        public ScanNode Root;
        public List<string> RequestedPaths = new List<string>();
        public List<VolumeInfo> Volumes = new List<VolumeInfo>();
        public TimeSpan Duration;
        public DateTime StartTime;
        public DateTime EndTime;
        public bool Cancelled;
        public long ErrorCount;
        public long AccessDeniedCount;
        public long ExcludedCount;

        public long TotalLogical { get { return Root != null ? Root.LogicalSize : 0; } }
        public long TotalAllocated { get { return Root != null ? Root.AllocatedSize : 0; } }
        public long TotalFiles { get { return Root != null ? Root.FileCount : 0; } }
        public long TotalFolders { get { return Root != null ? Root.FolderCount : 0; } }
    }
}
