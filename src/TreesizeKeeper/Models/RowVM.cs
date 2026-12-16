using System;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Media;
using TreesizeKeeper.Services;

namespace TreesizeKeeper.Models
{
    /// <summary>Flattened row displayed by the virtualized tree table.</summary>
    public sealed class RowVM : INotifyPropertyChanged
    {
        private bool _isExpanded;

        public ScanNode Node { get; private set; }
        public int Depth { get; private set; }
        public ImageSource Icon { get; private set; }
        public string Name { get; private set; }
        public string SizeText { get; private set; }
        public string AllocatedText { get; private set; }
        public string FilesText { get; private set; }
        public string FoldersText { get; private set; }
        public string PercentText { get; private set; }
        public string ModifiedText { get; private set; }
        public string ToolTipText { get; private set; }
        public string TypeName { get; private set; }
        public double PercentValue { get; private set; }
        public bool HasChildren { get; private set; }
        public Visibility ExpandVisibility { get { return HasChildren ? Visibility.Visible : Visibility.Hidden; } }

        public Thickness Indent { get { return new Thickness(Depth * 20, 0, 0, 0); } }
        public Thickness NameBarMargin { get { return new Thickness(Depth * 20 + 40, 0, 0, 0); } }

        public bool IsExpanded
        {
            get { return _isExpanded; }
            set
            {
                if (_isExpanded == value) return;
                _isExpanded = value;
                OnPropertyChanged("IsExpanded");
                OnPropertyChanged("ChevronGlyph");
            }
        }

        public string ChevronGlyph
        {
            get
            {
                if (!HasChildren) return string.Empty;
                return _isExpanded ? "\uE70D" : "\uE76C";
            }
        }

        public RowVM(ScanNode node, int depth, SizeUnit unit)
        {
            Node = node;
            Depth = depth;
            Name = node.Name ?? string.Empty;
            SizeUnit u = unit;
            SizeText = FormatUtil.FormatSize(node.LogicalSize, u);
            AllocatedText = FormatUtil.FormatSize(node.AllocatedSize, u);
            FilesText = FormatUtil.FormatCount(node.FileCount);
            FoldersText = node.IsDirectory || node.IsFileGroup || node.IsVirtual
                ? FormatUtil.FormatCount(node.FolderCount)
                : string.Empty;
            PercentText = FormatUtil.FormatPercent(node.PercentOfParent);
            PercentValue = Math.Max(0, Math.Min(100, node.PercentOfParent));
            ModifiedText = FormatUtil.FormatModified(node.LastModified);
            HasChildren = node.HasChildren;
            _isExpanded = node.IsExpanded;
            Icon = ShellIcons.GetIcon(node);
            TypeName = Exporter.GetNodeTypeName(node);
            ToolTipText = BuildToolTip(node, TypeName, u);
        }

        /// <summary>Refreshes cached values after unit changes while preserving expansion.</summary>
        public void UpdateUnit(SizeUnit unit)
        {
            SizeText = FormatUtil.FormatSize(Node.LogicalSize, unit);
            AllocatedText = FormatUtil.FormatSize(Node.AllocatedSize, unit);
            ToolTipText = BuildToolTip(Node, TypeName, unit);
            OnPropertyChanged("SizeText");
            OnPropertyChanged("AllocatedText");
            OnPropertyChanged("ToolTipText");
        }

        private static string BuildToolTip(ScanNode node, string typeName, SizeUnit unit)
        {
            var sb = new StringBuilder();
            sb.AppendLine("名称: " + (node.Name ?? string.Empty));
            sb.AppendLine("类型: " + typeName);
            if (node.IsVirtual)
            {
                sb.AppendLine("路径: （多个目录汇总）");
            }
            else
            {
                sb.AppendLine("路径: " + node.FullPath);
            }
            sb.AppendLine("大小: " + FormatUtil.FormatSize(node.LogicalSize, unit) + " (" + FormatUtil.FormatExactBytes(node.LogicalSize) + ")");
            sb.AppendLine("已分配: " + FormatUtil.FormatSize(node.AllocatedSize, unit) + " (" + FormatUtil.FormatExactBytes(node.AllocatedSize) + ")");
            sb.Append("文件: " + FormatUtil.FormatCount(node.FileCount) + "    文件夹: " + FormatUtil.FormatCount(node.FolderCount));
            if (node.LastModified.Year > 1900)
            {
                sb.AppendLine();
                sb.Append("上次修改: " + node.LastModified.ToString("yyyy/M/d HH:mm:ss"));
            }
            if (node.IsDirectory && !node.IsVirtual)
            {
                sb.AppendLine();
                sb.Append("占上一层: " + FormatUtil.FormatPercent(node.PercentOfParent));
            }
            if (node.IsReparsePoint)
            {
                sb.AppendLine();
                sb.Append(node.IsFollowedReparse ? "重解析点（已跟随）" : "重解析点（未展开）");
            }
            if (node.AccessDenied)
            {
                sb.AppendLine();
                sb.Append("无法访问：权限不足");
            }
            return sb.ToString();
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
