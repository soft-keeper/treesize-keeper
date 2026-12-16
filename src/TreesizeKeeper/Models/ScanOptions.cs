using System;
using System.Collections.Generic;

namespace TreesizeKeeper.Models
{
    public sealed class ScanOptions
    {
        public bool IncludeHidden = true;
        public bool IncludeSystem = true;
        public bool FollowReparsePoints = false;
        public List<string> Exclusions = new List<string>();

        public ScanOptions Clone()
        {
            return new ScanOptions
            {
                IncludeHidden = IncludeHidden,
                IncludeSystem = IncludeSystem,
                FollowReparsePoints = FollowReparsePoints,
                Exclusions = new List<string>(Exclusions ?? new List<string>())
            };
        }
    }
}
