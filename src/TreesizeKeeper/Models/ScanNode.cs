using System;
using System.Collections.Generic;

namespace TreesizeKeeper.Models
{
    /// <summary>
    /// A node in the scanned file-system tree. Directory nodes keep child folders and
    /// direct files in separate lists; direct files are surfaced through a synthetic
    /// "[N 个文件]" group node, like TreeSize does.
    /// </summary>
    public sealed class ScanNode
    {
        private static readonly List<ScanNode> Empty = new List<ScanNode>(0);

        public string Name;
        public ScanNode Parent;
        /// <summary>Set on real scan roots; allows O(1) full path for roots.</summary>
        public string ExplicitPath;

        public bool IsDirectory;
        public bool IsFileGroup;
        public bool IsVirtual;
        public bool IsReparsePoint;
        public bool AccessDenied;
        public bool IsDriveRoot;
        public bool IsFollowedReparse;

        public long LogicalSize;
        public long AllocatedSize;
        public long FileCount;
        public long FolderCount;
        public double PercentOfParent;
        public DateTime LastModified;

        public List<ScanNode> Folders;
        public List<ScanNode> Files;
        public ScanNode FileGroup;

        /// <summary>User expansion state, persisted across sorts and filtering.</summary>
        public bool IsExpanded;

        private int _sortStamp = -1;
        private List<ScanNode> _sortedCache;

        public string FullPath
        {
            get
            {
                if (ExplicitPath != null) return ExplicitPath;
                if (IsVirtual) return string.Empty;
                if (IsFileGroup) return Parent != null ? Parent.FullPath : string.Empty;
                if (Parent == null) return Name ?? string.Empty;
                string parent = Parent.FullPath;
                if (string.IsNullOrEmpty(Name)) return parent;
                if (parent.Length == 0) return Name;
                return parent[parent.Length - 1] == '\\' ? parent + Name : parent + "\\" + Name;
            }
        }

        public bool HasChildren
        {
            get
            {
                if (IsFileGroup) return Files != null && Files.Count > 0;
                if (!IsDirectory) return false;
                return (Folders != null && Folders.Count > 0) || FileGroup != null;
            }
        }

        /// <summary>Drops the cached sorted child list after the tree or a node's totals change.</summary>
        public void InvalidateSortCache()
        {
            _sortStamp = -1;
            _sortedCache = null;
        }

        public List<ScanNode> GetOrderedChildren(TreeSortState sort)
        {
            if (sort.Stamp == _sortStamp && _sortedCache != null) return _sortedCache;

            List<ScanNode> list;
            if (IsFileGroup)
            {
                if (Files == null || Files.Count == 0) return Empty;
                list = new List<ScanNode>(Files);
            }
            else if (IsDirectory)
            {
                int n = (Folders != null ? Folders.Count : 0) + (FileGroup != null ? 1 : 0);
                if (n == 0) return Empty;
                list = new List<ScanNode>(n);
                if (Folders != null) list.AddRange(Folders);
                if (FileGroup != null) list.Add(FileGroup);
            }
            else
            {
                return Empty;
            }

            if (list.Count > 1) list.Sort((a, b) => sort.Compare(a, b));
            _sortedCache = list;
            _sortStamp = sort.Stamp;
            return list;
        }
    }
}
