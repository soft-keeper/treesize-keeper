using System.ComponentModel;
using System.Windows;

namespace TreesizeKeeper.Models
{
    /// <summary>
    /// Shared column visibility/widths for the table header and rows. A singleton is used
    /// so every recycled row template can bind to it directly via x:Static.
    /// </summary>
    public sealed class ColumnLayout : INotifyPropertyChanged
    {
        public static ColumnLayout Current { get; } = new ColumnLayout();

        private bool _showSize = true;
        private bool _showAllocated = true;
        private bool _showFiles = true;
        private bool _showFolders = true;
        private bool _showPercent = true;
        private bool _showModified = true;

        public bool ShowSize
        {
            get { return _showSize; }
            set { if (_showSize != value) { _showSize = value; Raise("ShowSize"); Raise("SizeColWidth"); } }
        }

        public bool ShowAllocated
        {
            get { return _showAllocated; }
            set { if (_showAllocated != value) { _showAllocated = value; Raise("ShowAllocated"); Raise("AllocatedColWidth"); } }
        }

        public bool ShowFiles
        {
            get { return _showFiles; }
            set { if (_showFiles != value) { _showFiles = value; Raise("ShowFiles"); Raise("FilesColWidth"); } }
        }

        public bool ShowFolders
        {
            get { return _showFolders; }
            set { if (_showFolders != value) { _showFolders = value; Raise("ShowFolders"); Raise("FoldersColWidth"); } }
        }

        public bool ShowPercent
        {
            get { return _showPercent; }
            set { if (_showPercent != value) { _showPercent = value; Raise("ShowPercent"); Raise("PercentColWidth"); } }
        }

        public bool ShowModified
        {
            get { return _showModified; }
            set { if (_showModified != value) { _showModified = value; Raise("ShowModified"); Raise("ModifiedColWidth"); } }
        }

        public GridLength SizeColWidth { get { return _showSize ? new GridLength(100) : new GridLength(0); } }
        public GridLength AllocatedColWidth { get { return _showAllocated ? new GridLength(102) : new GridLength(0); } }
        public GridLength FilesColWidth { get { return _showFiles ? new GridLength(78) : new GridLength(0); } }
        public GridLength FoldersColWidth { get { return _showFolders ? new GridLength(74) : new GridLength(0); } }
        public GridLength PercentColWidth { get { return _showPercent ? new GridLength(110) : new GridLength(0); } }
        public GridLength ModifiedColWidth { get { return _showModified ? new GridLength(108) : new GridLength(0); } }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Raise(string name)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
