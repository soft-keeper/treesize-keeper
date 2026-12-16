using System;

namespace TreesizeKeeper.Models
{
    public enum SortField
    {
        Name,
        Size,
        Allocated,
        Files,
        Folders,
        Percent,
        Modified
    }

    /// <summary>
    /// Global sort settings. Children of every folder are ordered lazily using this state,
    /// so switching the sort column never has to sort the whole disk up front.
    /// </summary>
    public sealed class TreeSortState
    {
        private SortField _field = SortField.Allocated;
        private bool _descending = true;

        public int Stamp { get; private set; } = 1;

        public SortField Field
        {
            get { return _field; }
            set
            {
                if (_field == value) return;
                _field = value;
                Stamp++;
            }
        }

        public bool Descending
        {
            get { return _descending; }
            set
            {
                if (_descending == value) return;
                _descending = value;
                Stamp++;
            }
        }

        public void Set(SortField field, bool descending)
        {
            bool changed = _field != field || _descending != descending;
            _field = field;
            _descending = descending;
            if (changed) Stamp++;
        }

        public int Compare(ScanNode a, ScanNode b)
        {
            int c;
            switch (_field)
            {
                case SortField.Name:
                    return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
                case SortField.Size:
                    c = Cmp(a.LogicalSize, b.LogicalSize);
                    break;
                case SortField.Allocated:
                    c = Cmp(a.AllocatedSize, b.AllocatedSize);
                    break;
                case SortField.Files:
                    c = Cmp(a.FileCount, b.FileCount);
                    break;
                case SortField.Folders:
                    c = Cmp(a.FolderCount, b.FolderCount);
                    break;
                case SortField.Percent:
                    c = a.PercentOfParent.CompareTo(b.PercentOfParent);
                    if (c < 0) c = -1; else if (c > 0) c = 1;
                    break;
                case SortField.Modified:
                    c = DateTime.Compare(a.LastModified, b.LastModified);
                    if (c < 0) c = -1; else if (c > 0) c = 1;
                    break;
                default:
                    c = 0;
                    break;
            }

            if (c != 0)
            {
                if (_descending) c = -c;
                return c;
            }

            // Stable, predictable tie breaker: name ascending regardless of direction.
            return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        }

        private static int Cmp(long a, long b)
        {
            return a < b ? -1 : (a > b ? 1 : 0);
        }
    }
}
