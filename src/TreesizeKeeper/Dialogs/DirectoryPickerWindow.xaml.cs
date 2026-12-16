using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TreesizeKeeper.Services;

namespace TreesizeKeeper.Dialogs
{
    public sealed class PickerNode : INotifyPropertyChanged
    {
        private bool _isExpanded;
        private bool _isChecked;
        private bool _isSelected;

        public string Name { get; set; }
        public string FullPath { get; set; }
        public bool IsDrive { get; set; }
        public bool IsDummy { get; set; }
        public bool IsSynthetic { get; set; }
        public ImageSource Icon { get; set; }
        public ObservableCollection<PickerNode> Children { get; private set; }

        public bool Loaded { get; set; }
        public bool Loading { get; set; }
        public bool HasDummy { get; set; }
        public Task LoadingTask { get; set; }

        public PickerNode(string name, string fullPath, ImageSource icon, bool isDrive = false)
        {
            Name = name;
            FullPath = fullPath;
            Icon = icon;
            IsDrive = isDrive;
            Children = new ObservableCollection<PickerNode>();
        }

        public void AddDummy()
        {
            if (HasDummy) return;
            var dummy = new PickerNode("正在读取…", string.Empty, Icon) { IsDummy = true };
            Children.Add(dummy);
            HasDummy = true;
        }

        public bool IsExpanded
        {
            get { return _isExpanded; }
            set
            {
                if (_isExpanded == value) return;
                _isExpanded = value;
                OnPropertyChanged("IsExpanded");
            }
        }

        public bool IsChecked
        {
            get { return _isChecked; }
            set
            {
                if (_isChecked == value) return;
                _isChecked = value;
                OnPropertyChanged("IsChecked");
            }
        }

        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged("IsSelected");
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }

    public partial class DirectoryPickerWindow : Window
    {
        private sealed class DrivePickerVM
        {
            public string RootPath { get; set; }
            public string Title { get; set; }
            public string Detail { get; set; }
            public double UsedPercent { get; set; }
            public Brush BarBrush { get; set; }
            public ImageSource Icon { get; set; }
            public PickerNode Node { get; set; }
        }

        private sealed class SubdirEntry
        {
            public string Name;
            public string Path;
        }

        private readonly string _initialPath;
        private readonly ObservableCollection<PickerNode> _treeRoots = new ObservableCollection<PickerNode>();
        private readonly List<DrivePickerVM> _driveVMs = new List<DrivePickerVM>();
        private readonly List<PickerNode> _driveNodes = new List<PickerNode>();
        private bool _suppressDriveSelection;
        private bool _pathUpdateFromDialog;

        public List<string> SelectedPaths { get; private set; }

        public DirectoryPickerWindow(string initialPath)
        {
            _initialPath = initialPath;
            InitializeComponent();
            FolderTree.ItemsSource = _treeRoots;
            FolderTree.AddHandler(TreeViewItem.ExpandedEvent, new RoutedEventHandler(FolderTree_ItemExpanded));
            Loaded += async (s, e) => await InitializeAsync();
        }

        private async Task InitializeAsync()
        {
            LoadDrives();

            string target = _initialPath;
            if (!string.IsNullOrWhiteSpace(target) && PathUtil.DirectoryExists(SafeNormalize(target)))
            {
                target = SafeNormalize(target);
            }
            else
            {
                target = _driveNodes.Count > 0 ? _driveNodes[0].FullPath : null;
            }

            if (!string.IsNullOrEmpty(target))
            {
                await NavigateToAsync(target);
            }
            else
            {
                SetMessage("未检测到可用驱动器，请直接在上方输入文件夹路径。", false);
            }

            if (string.IsNullOrWhiteSpace(TxtPath.Text) && _driveNodes.Count > 0)
            {
                TxtPath.Text = _driveNodes[0].FullPath;
            }
        }

        private static string SafeNormalize(string raw)
        {
            try { return PathUtil.NormalizeUserPath(raw); }
            catch { return string.Empty; }
        }

        private void LoadDrives()
        {
            _driveVMs.Clear();
            _driveNodes.Clear();
            _treeRoots.Clear();

            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!d.IsReady) continue;
                        if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable && d.DriveType != DriveType.Network) continue;

                        string root = d.RootDirectory.FullName;
                        VolumeInfo vol = VolumeInfo.Query(root);
                        if (vol.TotalBytes == 0) continue;

                        string letter = root.TrimEnd('\\');
                        string kind = d.DriveType == DriveType.Removable ? "可移动磁盘"
                            : d.DriveType == DriveType.Network ? "网络驱动器"
                            : "本地磁盘";
                        string label = string.IsNullOrWhiteSpace(d.VolumeLabel) || d.VolumeLabel == kind ? kind : d.VolumeLabel;
                        string title = label + " (" + letter + ")";
                        double used = vol.UsedPercent;

                        ImageSource icon = ShellIcons.GetDriveIcon(root);
                        var node = new PickerNode(title, root, icon, true);
                        node.AddDummy();

                        var vm = new DrivePickerVM
                        {
                            RootPath = root,
                            Title = title,
                            Detail = "可用 " + FormatUtil.FormatFree((long)vol.FreeBytes) + " / 共 " + FormatUtil.FormatCapacity((long)vol.TotalBytes),
                            UsedPercent = used,
                            BarBrush = new SolidColorBrush(used >= 90 ? Color.FromRgb(205, 68, 68) : used >= 75 ? Color.FromRgb(224, 136, 38) : Color.FromRgb(11, 102, 195)),
                            Icon = icon,
                            Node = node
                        };

                        _driveVMs.Add(vm);
                        _driveNodes.Add(node);
                        _treeRoots.Add(node);
                    }
                    catch
                    {
                        // ignore unavailable drives
                    }
                }
            }
            catch { }

            _suppressDriveSelection = true;
            DriveList.ItemsSource = _driveVMs;
            if (_driveVMs.Count > 0) DriveList.SelectedIndex = 0;
            _suppressDriveSelection = false;
        }

        private async Task<bool> EnsureChildrenLoadedAsync(PickerNode node)
        {
            if (node == null || node.IsDummy) return false;
            if (node.Loaded) return true;
            if (node.LoadingTask != null)
            {
                try { await node.LoadingTask; } catch { }
                return node.Loaded;
            }

            var tcs = new TaskCompletionSource<bool>();
            node.LoadingTask = tcs.Task;
            node.Loading = true;
            try
            {
                string path = node.FullPath;
                List<SubdirEntry> entries = null;
                try
                {
                    entries = await Task.Run(() => EnumerateSubdirectories(path));
                }
                catch
                {
                    entries = new List<SubdirEntry>();
                }

                node.Children.Clear();
                node.HasDummy = false;
                if (entries != null)
                {
                    ImageSource folderIcon = ShellIcons.GetFolderIcon();
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var child = new PickerNode(entries[i].Name, entries[i].Path, folderIcon);
                        child.AddDummy();
                        node.Children.Add(child);
                    }
                }
                node.Loaded = true;
                tcs.TrySetResult(true);
                return true;
            }
            finally
            {
                node.Loading = false;
                node.LoadingTask = null;
            }
        }

        private static List<SubdirEntry> EnumerateSubdirectories(string path)
        {
            var list = new List<SubdirEntry>();
            IEnumerator<string> enumerator = null;
            try
            {
                enumerator = Directory.EnumerateDirectories(path).GetEnumerator();
                while (true)
                {
                    string dir;
                    try
                    {
                        if (!enumerator.MoveNext()) break;
                        dir = enumerator.Current;
                    }
                    catch
                    {
                        break;
                    }

                    string trimmed = dir.TrimEnd('\\');
                    string name = Path.GetFileName(trimmed);
                    if (string.IsNullOrEmpty(name)) name = trimmed;
                    list.Add(new SubdirEntry { Name = name, Path = dir });
                }
            }
            catch
            {
                // access denied or invalid path: return whatever was enumerated so far
            }
            finally
            {
                if (enumerator != null)
                {
                    try { enumerator.Dispose(); } catch { }
                }
            }

            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        private void FolderTree_ItemExpanded(object sender, RoutedEventArgs e)
        {
            var item = e.OriginalSource as TreeViewItem;
            var node = item != null ? item.DataContext as PickerNode : null;
            if (node != null && node.HasDummy)
            {
                _ = EnsureChildrenLoadedAsync(node);
            }
        }

        private void FolderTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var dep = e.OriginalSource as DependencyObject;
            while (dep != null)
            {
                var item = dep as TreeViewItem;
                if (item != null)
                {
                    item.IsExpanded = !item.IsExpanded;
                    e.Handled = true;
                    return;
                }
                dep = VisualTreeHelper.GetParent(dep);
            }
        }

        private void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (_pathUpdateFromDialog) return;
            var node = e.NewValue as PickerNode;
            if (node == null || node.IsDummy) return;
            TxtPath.Text = node.FullPath;
            ClearMessage();
        }

        private async void DriveList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressDriveSelection) return;
            int idx = DriveList.SelectedIndex;
            if (idx < 0 || idx >= _driveVMs.Count) return;
            string root = _driveVMs[idx].RootPath;
            await NavigateToAsync(root);
        }

        private async Task<bool> NavigateToAsync(string rawPath)
        {
            string full;
            try { full = PathUtil.NormalizeUserPath(rawPath); }
            catch (Exception ex)
            {
                SetMessage("无效路径：" + ex.Message, true);
                return false;
            }

            if (!PathUtil.DirectoryExists(full))
            {
                SetMessage("路径不存在或无法访问：" + full, true);
                return false;
            }

            TxtPath.Text = full;
            ClearMessage();

            PickerNode root = _treeRoots.FirstOrDefault(r => PathUtil.IsSameOrUnder(full, r.FullPath));
            if (root == null)
            {
                string volRoot = VolumeInfo.GetVolumeRoot(full);
                string normVol = SafeNormalize(volRoot);
                if (!string.IsNullOrEmpty(normVol) && PathUtil.DirectoryExists(normVol))
                {
                    root = _treeRoots.FirstOrDefault(r => string.Equals(r.FullPath, normVol, StringComparison.OrdinalIgnoreCase));
                    if (root == null)
                    {
                        ImageSource icon = ShellIcons.GetFolderIcon();
                        root = new PickerNode(normVol, normVol, icon) { IsSynthetic = true };
                        root.AddDummy();
                        _treeRoots.Add(root);
                    }
                }
            }

            if (root == null)
            {
                SetMessage("该位置不在驱动器列表中；可直接点击“确定”扫描路径框中的位置。", false);
                return false;
            }

            int driveIndex = _driveNodes.IndexOf(root);
            if (driveIndex >= 0 && DriveList.SelectedIndex != driveIndex)
            {
                _suppressDriveSelection = true;
                DriveList.SelectedIndex = driveIndex;
                _suppressDriveSelection = false;
            }

            var chain = new List<PickerNode> { root };
            _pathUpdateFromDialog = true;
            try
            {
                PickerNode cur = root;
                if (cur.HasDummy) await EnsureChildrenLoadedAsync(cur);
                cur.IsExpanded = true;

                string[] segments = GetRelativeSegments(full, cur.FullPath);
                for (int i = 0; i < segments.Length; i++)
                {
                    if (cur.HasDummy) await EnsureChildrenLoadedAsync(cur);
                    PickerNode next = null;
                    for (int c = 0; c < cur.Children.Count; c++)
                    {
                        PickerNode child = cur.Children[c];
                        if (!child.IsDummy && string.Equals(child.Name, segments[i], StringComparison.OrdinalIgnoreCase))
                        {
                            next = child;
                            break;
                        }
                    }
                    if (next == null) break;
                    cur = next;
                    chain.Add(cur);
                    if (cur.HasDummy) await EnsureChildrenLoadedAsync(cur);
                    if (i < segments.Length - 1) cur.IsExpanded = true;
                }
            }
            finally
            {
                _pathUpdateFromDialog = false;
            }

            await BringChainIntoViewAsync(chain);
            UpdateSelectionMessage();
            return true;
        }

        private async Task BringChainIntoViewAsync(IList<PickerNode> chain)
        {
            if (chain == null || chain.Count == 0) return;
            for (int i = 0; i < chain.Count - 1; i++)
            {
                chain[i].IsExpanded = true;
            }

            await Dispatcher.Yield(DispatcherPriority.Loaded);
            try { FolderTree.UpdateLayout(); } catch { }

            int rowsBefore = ComputeRowsBefore(chain);
            ScrollViewer sv = FindScrollViewer(FolderTree);
            if (sv != null)
            {
                double rowHeight = 28.0;
                double offset = Math.Max(0, rowsBefore * rowHeight - 56);
                sv.ScrollToVerticalOffset(offset);
                await Dispatcher.Yield(DispatcherPriority.Loaded);
                try { FolderTree.UpdateLayout(); } catch { }
            }

            PickerNode target = chain[chain.Count - 1];
            target.IsSelected = true;
            await Dispatcher.Yield(DispatcherPriority.Loaded);
            try { FolderTree.UpdateLayout(); } catch { }
        }

        private int ComputeRowsBefore(IList<PickerNode> chain)
        {
            int rows = 0;
            for (int i = 0; i < chain.Count; i++)
            {
                if (i == chain.Count - 1)
                {
                    // rows before the target itself
                    break;
                }

                if (i == 0)
                {
                    for (int r = 0; r < _treeRoots.Count; r++)
                    {
                        if (ReferenceEquals(_treeRoots[r], chain[0])) break;
                        rows += VisibleRows(_treeRoots[r]);
                    }
                }

                rows += 1; // the ancestor row or target's parent chain node
                PickerNode parent = chain[i];
                PickerNode next = chain[i + 1];
                for (int c = 0; c < parent.Children.Count; c++)
                {
                    PickerNode child = parent.Children[c];
                    if (child.IsDummy) continue;
                    if (ReferenceEquals(child, next)) break;
                    rows += VisibleRows(child);
                }
            }
            return rows;
        }

        private static int VisibleRows(PickerNode node)
        {
            if (node == null || node.IsDummy) return 0;
            int count = 1;
            if (node.IsExpanded)
            {
                for (int i = 0; i < node.Children.Count; i++)
                {
                    count += VisibleRows(node.Children[i]);
                }
            }
            return count;
        }

        private static ScrollViewer FindScrollViewer(DependencyObject root)
        {
            if (root == null) return null;
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                var sv = child as ScrollViewer;
                if (sv != null) return sv;
                ScrollViewer found = FindScrollViewer(child);
                if (found != null) return found;
            }
            return null;
        }

        private static string[] GetRelativeSegments(string full, string root)
        {
            string r = (root ?? string.Empty).TrimEnd('\\');
            if (r.Length == 0 || !full.StartsWith(r, StringComparison.OrdinalIgnoreCase)) return new string[0];
            string rest = full.Substring(r.Length).TrimStart('\\');
            if (rest.Length == 0) return new string[0];
            return rest.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private void ClearMessage()
        {
            UpdateSelectionMessage();
        }

        private void SetMessage(string text, bool isError)
        {
            TxtMessage.Text = text;
            TxtMessage.Foreground = new SolidColorBrush(isError ? Color.FromRgb(180, 62, 62) : Color.FromRgb(92, 107, 122));
        }

        private void UpdateSelectionMessage()
        {
            List<string> checkedPaths = CollectCheckedPaths();
            if (checkedPaths.Count > 0)
            {
                TxtMessage.Text = "已勾选 " + checkedPaths.Count + " 个目录，点击“确定”后将一起扫描（嵌套目录会自动合并）。";
                TxtMessage.Foreground = new SolidColorBrush(Color.FromRgb(26, 104, 180));
            }
            else
            {
                TxtMessage.Text = "未勾选目录时，将扫描上方路径框中的文件夹；也可以在右侧直接勾选多个目录。";
                TxtMessage.Foreground = new SolidColorBrush(Color.FromRgb(92, 107, 122));
            }
        }

        private List<string> CollectCheckedPaths()
        {
            var list = new List<string>();
            Action<PickerNode> visit = null;
            visit = n =>
            {
                if (n == null || n.IsDummy) return;
                if (n.IsChecked)
                {
                    list.Add(n.FullPath);
                    return;
                }
                for (int i = 0; i < n.Children.Count; i++) visit(n.Children[i]);
            };
            for (int i = 0; i < _treeRoots.Count; i++) visit(_treeRoots[i]);
            return list;
        }

        private void NodeCheck_Click(object sender, RoutedEventArgs e)
        {
            UpdateSelectionMessage();
        }

        private void UncheckAll_Click(object sender, RoutedEventArgs e)
        {
            Action<PickerNode> visit = null;
            visit = n =>
            {
                if (n == null || n.IsDummy) return;
                n.IsChecked = false;
                for (int i = 0; i < n.Children.Count; i++) visit(n.Children[i]);
            };
            for (int i = 0; i < _treeRoots.Count; i++) visit(_treeRoots[i]);
            UpdateSelectionMessage();
        }

        private async void Go_Click(object sender, RoutedEventArgs e)
        {
            await NavigateToAsync(TxtPath.Text);
        }

        private async void TxtPath_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await NavigateToAsync(TxtPath.Text);
            }
        }

        private async void Up_Click(object sender, RoutedEventArgs e)
        {
            string full = SafeNormalize(TxtPath.Text);
            if (string.IsNullOrEmpty(full) || !PathUtil.DirectoryExists(full))
            {
                SetMessage("当前路径无效，无法返回上一级。", true);
                return;
            }
            if (PathUtil.IsRootPath(full)) return;
            string parent = null;
            try
            {
                string trimmed = full.TrimEnd('\\');
                parent = Path.GetDirectoryName(trimmed);
            }
            catch { }
            if (string.IsNullOrEmpty(parent)) parent = VolumeInfo.GetVolumeRoot(full);
            await NavigateToAsync(parent);
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            List<string> checkedPaths = CollectCheckedPaths();
            if (checkedPaths.Count > 0)
            {
                try
                {
                    SelectedPaths = PathUtil.NormalizeRoots(checkedPaths);
                    DialogResult = true;
                }
                catch (Exception ex)
                {
                    SetMessage("所选目录无效：" + ex.Message, true);
                }
                return;
            }

            string raw = TxtPath.Text;
            if (string.IsNullOrWhiteSpace(raw))
            {
                SetMessage("请先选择一个文件夹，或在上方输入路径。", true);
                return;
            }
            try
            {
                string full = PathUtil.NormalizeUserPath(raw);
                if (!PathUtil.DirectoryExists(full))
                {
                    SetMessage("路径不存在或无法访问：" + full, true);
                    return;
                }
                SelectedPaths = new List<string> { full };
                DialogResult = true;
            }
            catch (Exception ex)
            {
                SetMessage("无效路径：" + ex.Message, true);
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                DialogResult = false;
            }
        }
    }
}
