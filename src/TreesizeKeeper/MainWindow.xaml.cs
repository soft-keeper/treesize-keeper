using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using TreesizeKeeper.Dialogs;
using TreesizeKeeper.Models;
using TreesizeKeeper.Services;

namespace TreesizeKeeper
{
    public partial class MainWindow : Window
    {
        private const int MaxFilterNodes = 100000;
        private const int MaxFilterRows = 30000;
        private const int MaxExpandAllRows = 50000;
        private const string FilterDefaultHint = "按名称筛选（支持 * 和 ?）";

        private readonly FileScanner _scanner = new FileScanner();
        private readonly RangeObservableCollection<RowVM> _rows = new RangeObservableCollection<RowVM>();
        private readonly TreeSortState _sort = new TreeSortState();
        private readonly HashSet<ScanNode> _filterSet = new HashSet<ScanNode>();
        private readonly List<ToggleButton> _columnToggles = new List<ToggleButton>();
        private readonly List<ToggleButton> _unitToggles = new List<ToggleButton>();
        private readonly List<ToggleButton> _scopeToggles = new List<ToggleButton>();
        private readonly List<ToggleButton> _statusToggles = new List<ToggleButton>();
        private readonly List<string[]> _backStack = new List<string[]>();
        private readonly List<string[]> _forwardStack = new List<string[]>();
        private readonly DispatcherTimer _toastTimer = new DispatcherTimer();

        private AppSettings _settings;
        private SizeUnit _unit = SizeUnit.Auto;
        private ScanResult _result;
        private ScanNode _currentRoot;
        private string[] _currentRoots;
        private bool _isScanning;
        private CancellationTokenSource _scanCts;
        private TaskCompletionSource<bool> _activeScanDone;
        private int _scanVersion;
        private DateTime _scanStartTime;
        private ScanProgress _lastProgress = new ScanProgress();

        private bool _filterActive;
        private string _filterText = string.Empty;
        private int _filterMatchCount;
        private bool _filterTruncated;
        private bool _filterViewTruncated;
        private CancellationTokenSource _filterCts;
        private bool _suppressFilterEvent;

        private sealed class DriveCardVM
        {
            public string RootPath { get; set; }
            public string Title { get; set; }
            public string FileSystem { get; set; }
            public string DetailText { get; set; }
            public double UsedPercent { get; set; }
            public Brush BarBrush { get; set; }
            public ImageSource Icon { get; set; }
        }

        private sealed class FilterOutcome
        {
            public HashSet<ScanNode> Allowed = new HashSet<ScanNode>();
            public int MatchCount;
            public bool Truncated;
        }

        public MainWindow()
        {
            _settings = SettingsService.Load();
            InitializeComponent();

            TreeList.ItemsSource = _rows;

            _toastTimer.Tick += (s, e) =>
            {
                _toastTimer.Stop();
                ToastBorder.Visibility = Visibility.Collapsed;
            };

            StateChanged += (s, e) => UpdateMaximizeGlyph();

            CollectToggles(RibbonTabs, _columnToggles, new[] { "Size", "Allocated", "Files", "Folders", "Percent", "Modified" });
            CollectToggles(RibbonTabs, _unitToggles, new[] { "Auto", "GB", "MB", "KB" });
            CollectToggles(RibbonTabs, _scopeToggles, new[] { "IncludeHidden", "IncludeSystem", "FollowReparse" });
            CollectToggles(RibbonTabs, _statusToggles, new[] { "ShowFreeSpace", "ConfirmDelete" });

            ApplySettingsToUi();
            InitWindowPlacement();
            ShowHomeView();
        }

        // =====================================================================
        // Initialization / settings
        // =====================================================================

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (_settings.WindowMaximized)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    WindowState = WindowState.Maximized;
                    UpdateMaximizeGlyph();
                }), DispatcherPriority.ApplicationIdle);
            }

            string[] args = Environment.GetCommandLineArgs();
            if (args.Length > 1)
            {
                var paths = new List<string>();
                for (int i = 1; i < args.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(args[i]) && !args[i].StartsWith("--", StringComparison.Ordinal))
                        paths.Add(args[i]);
                }
                if (paths.Count > 0)
                {
                    Dispatcher.BeginInvoke(new Action(() => { _ = StartScanAsync(paths, true); }), DispatcherPriority.Background);
                }
            }
        }

        private static void CollectToggles(DependencyObject root, List<ToggleButton> target, string[] tags)
        {
            if (root == null) return;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                var dep = child as DependencyObject;
                if (dep == null) continue;
                var tb = dep as ToggleButton;
                if (tb != null && tb.Tag is string && tags.Contains((string)tb.Tag, StringComparer.Ordinal))
                {
                    target.Add(tb);
                }
                CollectToggles(dep, target, tags);
            }
        }

        private void InitWindowPlacement()
        {
            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight;

            Width = _settings.WindowWidth;
            Height = _settings.WindowHeight;

            if (_settings.WindowLeft.HasValue && _settings.WindowTop.HasValue)
            {
                double l = _settings.WindowLeft.Value;
                double t = _settings.WindowTop.Value;
                if (l >= vLeft - 40 && t >= vTop - 20 && l + 200 < vRight && t + 120 < vBottom)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = l;
                    Top = t;
                }
            }
        }

        private void ApplySettingsToUi()
        {
            _unit = FormatUtil.ParseUnit(_settings.Unit);

            ColumnLayout L = ColumnLayout.Current;
            L.ShowSize = _settings.ShowSize;
            L.ShowAllocated = _settings.ShowAllocated;
            L.ShowFiles = _settings.ShowFiles;
            L.ShowFolders = _settings.ShowFolders;
            L.ShowPercent = _settings.ShowPercent;
            L.ShowModified = _settings.ShowModified;

            SortField field;
            if (!Enum.TryParse(_settings.SortField, true, out field)) field = SortField.Allocated;
            _sort.Set(field, _settings.SortDescending);
            UpdateSortArrows();

            SyncAllToggles();
            UpdateClearExclusionsButton();
            TxtFilterInfo.Text = FilterDefaultHint;
        }

        private void SyncAllToggles()
        {
            foreach (ToggleButton tb in _columnToggles)
            {
                string tag = (string)tb.Tag;
                bool val;
                switch (tag)
                {
                    case "Size": val = _settings.ShowSize; break;
                    case "Allocated": val = _settings.ShowAllocated; break;
                    case "Files": val = _settings.ShowFiles; break;
                    case "Folders": val = _settings.ShowFolders; break;
                    case "Percent": val = _settings.ShowPercent; break;
                    default: val = _settings.ShowModified; break;
                }
                tb.IsChecked = val;
            }

            foreach (ToggleButton tb in _unitToggles)
            {
                tb.IsChecked = string.Equals((string)tb.Tag, _unit.ToString(), StringComparison.OrdinalIgnoreCase);
            }

            foreach (ToggleButton tb in _scopeToggles)
            {
                string tag = (string)tb.Tag;
                tb.IsChecked = tag == "IncludeHidden" ? _settings.IncludeHidden
                    : tag == "IncludeSystem" ? _settings.IncludeSystem
                    : _settings.FollowReparsePoints;
            }

            foreach (ToggleButton tb in _statusToggles)
            {
                string tag = (string)tb.Tag;
                tb.IsChecked = tag == "ShowFreeSpace" ? _settings.ShowFreeSpace : _settings.ConfirmDelete;
            }
        }

        private void UpdateClearExclusionsButton()
        {
            if (BtnClearExclusions != null)
            {
                BtnClearExclusions.IsEnabled = _settings.Exclusions != null && _settings.Exclusions.Count > 0;
            }
        }

        private void SaveSettings()
        {
            if (_settings == null) return;
            _settings.Unit = _unit.ToString();
            _settings.SortField = _sort.Field.ToString();
            _settings.SortDescending = _sort.Descending;
            ColumnLayout L = ColumnLayout.Current;
            _settings.ShowSize = L.ShowSize;
            _settings.ShowAllocated = L.ShowAllocated;
            _settings.ShowFiles = L.ShowFiles;
            _settings.ShowFolders = L.ShowFolders;
            _settings.ShowPercent = L.ShowPercent;
            _settings.ShowModified = L.ShowModified;
            SettingsService.Save(_settings);
        }

        private ScanOptions BuildScanOptions()
        {
            return new ScanOptions
            {
                IncludeHidden = _settings.IncludeHidden,
                IncludeSystem = _settings.IncludeSystem,
                FollowReparsePoints = _settings.FollowReparsePoints,
                Exclusions = new List<string>(_settings.Exclusions ?? new List<string>())
            };
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (_scanCts != null)
            {
                try { _scanCts.Cancel(); } catch { }
            }
            try
            {
                Rect r = WindowState == WindowState.Normal
                    ? new Rect(Left, Top, ActualWidth, ActualHeight)
                    : RestoreBounds;
                if (!double.IsNaN(r.Width) && r.Width >= 900)
                {
                    _settings.WindowLeft = r.Left;
                    _settings.WindowTop = r.Top;
                    _settings.WindowWidth = r.Width;
                    _settings.WindowHeight = r.Height;
                }
                _settings.WindowMaximized = WindowState == WindowState.Maximized;
            }
            catch { }
            SaveSettings();
        }

        // =====================================================================
        // Window chrome
        // =====================================================================

        private void Minimize_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Minimized; }

        private void Maximize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            UpdateMaximizeGlyph();
        }

        private void Close_Click(object sender, RoutedEventArgs e) { Close(); }

        private void UpdateMaximizeGlyph()
        {
            if (BtnMaximize == null) return;
            bool max = WindowState == WindowState.Maximized;
            BtnMaximize.Content = max ? "\uE923" : "\uE922";
            BtnMaximize.ToolTip = max ? "向下还原" : "最大化";
        }

        private async void Back_Click(object sender, RoutedEventArgs e) { await NavigateBackAsync(); }
        private async void Forward_Click(object sender, RoutedEventArgs e) { await NavigateForwardAsync(); }

        private async Task NavigateBackAsync()
        {
            if (_isScanning || _backStack.Count == 0) return;
            string[] target = _backStack[_backStack.Count - 1];
            _backStack.RemoveAt(_backStack.Count - 1);
            if (_currentRoots != null && _currentRoots.Length > 0) _forwardStack.Add(_currentRoots);
            UpdateNavButtons();
            await StartScanAsync(target, false);
        }

        private async Task NavigateForwardAsync()
        {
            if (_isScanning || _forwardStack.Count == 0) return;
            string[] target = _forwardStack[_forwardStack.Count - 1];
            _forwardStack.RemoveAt(_forwardStack.Count - 1);
            if (_currentRoots != null && _currentRoots.Length > 0) _backStack.Add(_currentRoots);
            UpdateNavButtons();
            await StartScanAsync(target, false);
        }

        private void UpdateNavButtons()
        {
            if (BtnBack == null) return;
            BtnBack.IsEnabled = !_isScanning && _backStack.Count > 0;
            BtnForward.IsEnabled = !_isScanning && _forwardStack.Count > 0;
        }

        private async void Home_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning)
            {
                MessageBoxResult r = MessageBox.Show(this, "正在扫描中。是否停止扫描并返回主页？", "TreesizeKeeper",
                    MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) return;
                InvalidateAndCancelActiveScan();
                TaskCompletionSource<bool> done = _activeScanDone;
                if (done != null) { try { await done.Task; } catch { } }
                _isScanning = false;
                StopSpinnerAnimation();
            }

            CancelPendingFilter();
            ShowHomeView();
        }

        // =====================================================================
        // Home view
        // =====================================================================

        private void ShowHomeView()
        {
            ScanningView.Visibility = Visibility.Collapsed;
            ResultView.Visibility = Visibility.Collapsed;
            HomeView.Visibility = Visibility.Visible;
            TxtEmptyResult.Visibility = Visibility.Collapsed;
            TxtWindowTitle.Text = "TreesizeKeeper";
            RefreshDriveCards();
            RefreshRecentList();
            UpdateHomeStatusBar();
            UpdateCommandStates();
            UpdateNavButtons();
        }

        private void RefreshDriveCards()
        {
            var cards = new List<DriveCardVM>();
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
                        double used = vol.UsedPercent;

                        cards.Add(new DriveCardVM
                        {
                            RootPath = root,
                            Title = label + " (" + letter + ")",
                            FileSystem = string.IsNullOrWhiteSpace(vol.FileSystem) ? d.DriveFormat : vol.FileSystem,
                            DetailText = "已用 " + FormatUtil.FormatFree(vol.UsedBytes) + " · 可用 " + FormatUtil.FormatFree((long)vol.FreeBytes) + " / 共 " + FormatUtil.FormatCapacity((long)vol.TotalBytes),
                            UsedPercent = used,
                            BarBrush = new SolidColorBrush(used >= 90 ? Color.FromRgb(205, 68, 68) : used >= 75 ? Color.FromRgb(224, 136, 38) : Color.FromRgb(11, 102, 195)),
                            Icon = ShellIcons.GetDriveIcon(root)
                        });
                    }
                    catch
                    {
                        // ignore individual drive errors (disconnected network drives, empty card readers)
                    }
                }
            }
            catch { }

            DriveCardsList.ItemsSource = cards;
            TxtNoDrives.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RefreshRecentList()
        {
            List<string> recent = (_settings.RecentPaths ?? new List<string>()).Where(p => !string.IsNullOrWhiteSpace(p)).Take(6).ToList();
            RecentList.ItemsSource = recent;
            RecentPanel.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void AddRecent(IList<string> roots)
        {
            if (roots == null || roots.Count != 1) return;
            string path = roots[0];
            if (_settings.RecentPaths == null) _settings.RecentPaths = new List<string>();
            _settings.RecentPaths.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            _settings.RecentPaths.Insert(0, path);
            while (_settings.RecentPaths.Count > 10) _settings.RecentPaths.RemoveAt(_settings.RecentPaths.Count - 1);
        }

        private void DriveCard_Click(object sender, RoutedEventArgs e)
        {
            var fe = sender as FrameworkElement;
            string root = fe != null ? fe.Tag as string : null;
            if (!string.IsNullOrEmpty(root)) _ = StartScanAsync(new[] { root }, true);
        }

        private void RecentItem_Click(object sender, RoutedEventArgs e)
        {
            var fe = sender as FrameworkElement;
            string path = fe != null ? fe.Tag as string : null;
            if (!string.IsNullOrEmpty(path)) _ = StartScanAsync(new[] { path }, true);
        }

        private void UpdateHomeStatusBar()
        {
            ulong total = 0, free = 0;
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
                        VolumeInfo v = VolumeInfo.Query(d.RootDirectory.FullName);
                        total += v.TotalBytes;
                        free += v.FreeBytes;
                    }
                    catch { }
                }
            }
            catch { }

            TxtStatusFree.Text = total > 0
                ? "可用空间: " + FormatUtil.FormatFree((long)free) + " (共 " + FormatUtil.FormatCapacity((long)total) + ")"
                : "就绪";
            TxtStatusFiles.Text = "";
            TxtStatusExcluded.Text = "";
            TxtStatusCluster.Text = "";
            TxtStatusRight.Text = "TreesizeKeeper 1.2.0";
            StatusSpinner.Visibility = Visibility.Collapsed;
        }

        // =====================================================================
        // Scanning
        // =====================================================================

        private void InvalidateAndCancelActiveScan()
        {
            _scanVersion++;
            CancellationTokenSource cts = _scanCts;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
            }
        }

        private void PrepareScanningUi(bool preserveResultView, IList<string> roots)
        {
            if (preserveResultView)
            {
                HomeView.Visibility = Visibility.Collapsed;
                ScanningView.Visibility = Visibility.Collapsed;
                ResultView.Visibility = Visibility.Visible;
                TxtEmptyResult.Visibility = Visibility.Collapsed;
                TxtStatusFree.Text = "正在扫描…";
                TxtStatusFiles.Text = "";
                TxtStatusExcluded.Text = "";
                TxtStatusRight.Text = "用时 0:00";
            }
            else
            {
                HomeView.Visibility = Visibility.Collapsed;
                ResultView.Visibility = Visibility.Collapsed;
                ScanningView.Visibility = Visibility.Visible;
                TxtScanPath.Text = string.Join("  ·  ", roots.ToArray());
                TxtScanCounters.Text = "0 个文件 · 0 个文件夹 · 0 B";
                TxtWindowTitle.Text = "TreesizeKeeper — 正在扫描…";
                TxtStatusFree.Text = "正在扫描…";
                TxtStatusFiles.Text = "";
                TxtStatusExcluded.Text = "";
                TxtStatusCluster.Text = "";
                TxtStatusRight.Text = "用时 0:00";
            }
        }

        private async Task StartScanAsync(IList<string> rawPaths, bool recordHistory)
        {
            if (rawPaths == null || rawPaths.Count == 0) return;

            if (_isScanning)
            {
                MessageBoxResult r = MessageBox.Show(this, "当前正在扫描。是否停止当前扫描并开始新的扫描？", "TreesizeKeeper",
                    MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) return;
                InvalidateAndCancelActiveScan();
                TaskCompletionSource<bool> oldDone = _activeScanDone;
                if (oldDone != null) { try { await oldDone.Task; } catch { } }
                _isScanning = false;
                StopSpinnerAnimation();
            }

            List<string> roots;
            try { roots = PathUtil.NormalizeRoots(rawPaths); }
            catch (Exception ex)
            {
                ShowToast("无法扫描：" + ex.Message, 4500);
                return;
            }

            bool sameRoots = _result != null && _result.RequestedPaths != null && SamePathSet(roots, _result.RequestedPaths);

            // A refresh of the same roots (F5, options change, ...) rebuilds the node tree from disk,
            // so remember which branches were open and which row was selected to restore them afterwards.
            HashSet<string> keepExpandedDirs = null;
            HashSet<string> keepExpandedGroups = null;
            ScanNode keepSelection = null;
            if (sameRoots && _result.Root != null)
            {
                keepExpandedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                keepExpandedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                CollectExpandedStates(_result.Root, keepExpandedDirs, keepExpandedGroups);
                var selVm = TreeList.SelectedItem as RowVM;
                keepSelection = selVm != null ? selVm.Node : null;
            }

            if (recordHistory && _currentRoots != null && _currentRoots.Length > 0 && !SamePathSet(_currentRoots, roots))
            {
                _backStack.Add(_currentRoots);
                if (_backStack.Count > 30) _backStack.RemoveAt(0);
                _forwardStack.Clear();
            }
            _currentRoots = roots.ToArray();
            UpdateNavButtons();

            if (!sameRoots)
            {
                CancelPendingFilter();
                _result = null;
                _currentRoot = null;
                _rows.ReplaceAll(new List<RowVM>());
                TxtEmptyResult.Visibility = Visibility.Collapsed;
                ClearFilterInternal(false);
            }

            int version = ++_scanVersion;
            var doneTcs = new TaskCompletionSource<bool>();
            _activeScanDone = doneTcs;
            _isScanning = true;
            _scanStartTime = DateTime.Now;
            _lastProgress = new ScanProgress();
            _scanCts = new CancellationTokenSource();
            CancellationToken token = _scanCts.Token;

            PrepareScanningUi(sameRoots, roots);
            UpdateCommandStates();
            UpdateNavButtons();
            StartSpinnerAnimation();

            ScanOptions options = BuildScanOptions();
            var progress = new Progress<ScanProgress>(OnScanProgress);
            ScanResult result = null;
            Exception error = null;
            bool isCurrent = false;

            try
            {
                result = await _scanner.ScanAsync(roots, options, progress, token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { error = ex; }
            finally
            {
                doneTcs.TrySetResult(true);
                isCurrent = version == _scanVersion;
                if (isCurrent)
                {
                    _isScanning = false;
                    StopSpinnerAnimation();
                    if (ReferenceEquals(_activeScanDone, doneTcs)) _activeScanDone = null;
                    if (_scanCts != null) { try { _scanCts.Dispose(); } catch { } _scanCts = null; }
                    UpdateCommandStates();
                    UpdateNavButtons();
                }
            }

            if (!isCurrent) return;

            if (error != null)
            {
                ShowToast("扫描失败：" + error.Message, 5000);
                if (_result == null) ShowHomeView();
                else UpdateStatusBarFromResult();
                UpdateCommandStates();
                return;
            }

            if (result == null)
            {
                if (_result == null) ShowHomeView();
                UpdateCommandStates();
                return;
            }

            _result = result;
            AddRecent(result.RequestedPaths);

            ScanNode selectNode = null;
            if (keepExpandedDirs != null && result.Root != null)
            {
                result.Root.IsExpanded = true;
                RestoreExpandedStates(result.Root, keepExpandedDirs, keepExpandedGroups);
                if (keepSelection != null)
                    selectNode = FindNodeByFullPath(result.Root, keepSelection.FullPath, keepSelection.IsFileGroup);
            }
            ShowResult(result, selectNode);

            if (result.Cancelled)
            {
                ShowToast("扫描已停止，当前显示部分结果", 3200);
            }

            SaveSettings();
        }

        private void OnScanProgress(ScanProgress p)
        {
            if (p == null) return;
            _lastProgress = p;
            if (p.IsComplete) return;

            if (ScanningView.Visibility == Visibility.Visible)
            {
                if (!string.IsNullOrEmpty(p.CurrentPath)) TxtScanPath.Text = p.CurrentPath;
                TxtScanCounters.Text = FormatUtil.FormatCount(p.Files) + " 个文件 · " +
                                       FormatUtil.FormatCount(p.Folders) + " 个文件夹 · " +
                                       FormatUtil.FormatSize(p.LogicalSize, _unit);
            }

            if (_isScanning)
            {
                TxtStatusFree.Text = "正在扫描…";
                TxtStatusFiles.Text = FormatUtil.FormatCount(p.Files) + " 文件";
                TxtStatusRight.Text = "用时 " + FormatUtil.FormatDuration(TimeSpan.FromSeconds(p.ElapsedSeconds));
                StatusSpinner.Visibility = Visibility.Visible;
            }
        }

        private void StartSpinnerAnimation()
        {
            var anim = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9))
            {
                RepeatBehavior = RepeatBehavior.Forever
            };
            ScanSpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, anim);
            StatusSpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, anim.Clone());
            StatusSpinner.Visibility = Visibility.Visible;
        }

        private void StopSpinnerAnimation()
        {
            ScanSpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            StatusSpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            StatusSpinner.Visibility = Visibility.Collapsed;
        }

        private static bool SamePathSet(IEnumerable<string> a, IEnumerable<string> b)
        {
            var sa = new HashSet<string>(a ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            var sb = new HashSet<string>(b ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            return sa.SetEquals(sb);
        }

        private void StopScan_Click(object sender, RoutedEventArgs e)
        {
            if (!_isScanning || _scanCts == null) return;
            try { _scanCts.Cancel(); } catch { }
            ShowToast("正在停止扫描…", 1500);
            UpdateCommandStates();
        }

        private void Rescan_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning) return;
            if (_currentRoots == null || _currentRoots.Length == 0)
            {
                ShowToast("还没有扫描记录，请先选择要扫描的目录");
                return;
            }
            _ = StartScanAsync(_currentRoots, false);
        }

        private void ShowResult(ScanResult result, ScanNode selectNode = null)
        {
            CancelPendingFilter();
            ClearFilterInternal(false);
            _currentRoot = result.Root;
            if (_currentRoot != null) _currentRoot.IsExpanded = true;

            BuildRows(selectNode, selectNode == null);
            ScanningView.Visibility = Visibility.Collapsed;
            HomeView.Visibility = Visibility.Collapsed;
            ResultView.Visibility = Visibility.Visible;

            UpdateTitle();
            UpdateStatusBarFromResult();
            UpdateFilterInfo();
            UpdateCommandStates();
            UpdateNavButtons();
        }

        private void UpdateTitle()
        {
            if (_result == null || _result.Root == null)
            {
                TxtWindowTitle.Text = "TreesizeKeeper";
                return;
            }
            string label = _result.Root.IsVirtual
                ? "已选择 " + _result.RequestedPaths.Count + " 个目录"
                : _result.RequestedPaths[0];
            TxtWindowTitle.Text = "TreesizeKeeper — " + label;
        }

        private void UpdateStatusBarFromResult()
        {
            if (_result == null || _result.Root == null)
            {
                TxtStatusFree.Text = "可用空间: —";
                TxtStatusFiles.Text = "";
                TxtStatusExcluded.Text = "";
                TxtStatusCluster.Text = "";
                TxtStatusRight.Text = "";
                return;
            }

            ulong total = 0, free = 0;
            foreach (VolumeInfo v in _result.Volumes)
            {
                total += v.TotalBytes;
                free += v.FreeBytes;
            }

            if (total > 0 && _settings.ShowFreeSpace)
            {
                TxtStatusFree.Text = "可用空间: " + FormatUtil.FormatFree((long)free) + " (共 " + FormatUtil.FormatCapacity((long)total) + ")";
            }
            else
            {
                TxtStatusFree.Text = "根目录: " + string.Join("; ", _result.RequestedPaths.ToArray());
            }

            TxtStatusFiles.Text = FormatUtil.FormatCount(_result.TotalFiles) + " 文件";
            TxtStatusExcluded.Text = FormatUtil.FormatCount(_result.ExcludedCount) + " 已排除";

            string clusterText = "";
            if (_result.Volumes.Count > 0)
            {
                var distinct = _result.Volumes.Select(v => v.ClusterDescription).Distinct().ToList();
                clusterText = distinct.Count == 1 ? distinct[0] : "多卷";
            }
            TxtStatusCluster.Text = clusterText;

            string right = "用时 " + FormatUtil.FormatDuration(_result.Duration);
            if (_result.Cancelled) right = "已停止（部分结果）· " + right;
            long skipped = _result.AccessDeniedCount + _result.ErrorCount;
            if (skipped > 0)
            {
                right += " · 跳过 " + FormatUtil.FormatCount(skipped) + " 项";
                TxtStatusRight.ToolTip = "跳过的项目通常是因为权限不足或读取失败。以管理员身份运行可以扫描更多受保护目录。";
            }
            else
            {
                TxtStatusRight.ToolTip = null;
            }
            TxtStatusRight.Text = right;
        }

        // =====================================================================
        // Row model / tree building
        // =====================================================================

        private RowVM MakeRow(ScanNode node, int depth)
        {
            return new RowVM(node, depth, _unit);
        }

        private void BuildRows(ScanNode selectNode, bool selectFirst)
        {
            ScanNode previous = null;
            var selVm = TreeList.SelectedItem as RowVM;
            if (selVm != null) previous = selVm.Node;

            var list = new List<RowVM>();
            _filterViewTruncated = false;

            if (_currentRoot != null)
            {
                int limit = _filterActive ? MaxFilterRows : int.MaxValue;
                RowVM rootVm = MakeRow(_currentRoot, 0);
                if (_filterActive) rootVm.IsExpanded = true;
                list.Add(rootVm);
                AddVisibleChildren(rootVm, list, limit);
            }

            _rows.ReplaceAll(list);

            if (list.Count == 0)
            {
                TreeList.SelectedItem = null;
                TxtEmptyResult.Visibility = _filterActive ? Visibility.Visible : Visibility.Collapsed;
                UpdateCommandStates();
                return;
            }

            TxtEmptyResult.Visibility = Visibility.Collapsed;

            ScanNode wanted = selectNode ?? (selectFirst ? null : previous);
            RowVM target = null;
            if (wanted != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (ReferenceEquals(list[i].Node, wanted)) { target = list[i]; break; }
                }
            }
            if (target == null) target = list[0];

            TreeList.SelectedItem = target;
            TreeList.ScrollIntoView(target);
            UpdateCommandStates();
        }

        private void AddVisibleChildren(RowVM parentVm, List<RowVM> list, int limit)
        {
            ScanNode node = parentVm.Node;
            bool expand = _filterActive || node.IsExpanded;
            if (!expand) return;

            List<ScanNode> children = node.GetOrderedChildren(_sort);
            for (int i = 0; i < children.Count; i++)
            {
                ScanNode child = children[i];
                if (_filterActive && !_filterSet.Contains(child)) continue;
                if (list.Count >= limit)
                {
                    if (_filterActive) _filterViewTruncated = true;
                    return;
                }
                RowVM vm = MakeRow(child, parentVm.Depth + 1);
                if (_filterActive) vm.IsExpanded = true;
                list.Add(vm);
                AddVisibleChildren(vm, list, limit);
            }
        }

        private void RowExpander_Click(object sender, RoutedEventArgs e)
        {
            var fe = sender as FrameworkElement;
            var row = fe != null ? fe.DataContext as RowVM : null;
            if (row == null) return;
            if (_filterActive)
            {
                ShowToast("筛选状态下已自动展开所有匹配项；清除筛选后可手动展开/折叠");
                return;
            }
            TreeList.SelectedItem = row;
            ToggleExpand(row);
        }

        private void ToggleExpand(RowVM row)
        {
            if (row == null || _filterActive) return;
            if (!row.Node.HasChildren) return;
            SetNodeExpanded(row, !row.Node.IsExpanded);
        }

        private void SetNodeExpanded(RowVM row, bool expand)
        {
            ScanNode node = row.Node;
            if (node.IsExpanded == expand) return;
            int idx = _rows.IndexOf(row);
            if (idx < 0)
            {
                node.IsExpanded = expand;
                row.IsExpanded = expand;
                return;
            }

            object previousSelection = TreeList.SelectedItem;
            node.IsExpanded = expand;
            row.IsExpanded = expand;

            if (!expand)
            {
                int end = idx + 1;
                while (end < _rows.Count && _rows[end].Depth > row.Depth) end++;
                int count = end - idx - 1;
                if (count > 0) _rows.RemoveRange(idx + 1, count);
            }
            else
            {
                var newRows = new List<RowVM>();
                CollectDescendantRows(row, newRows);
                if (newRows.Count > 0) _rows.InsertRange(idx + 1, newRows);
            }

            RowVM restore = previousSelection as RowVM;
            if (restore == null || !_rows.Contains(restore)) restore = row;
            TreeList.SelectedItem = restore;
            UpdateCommandStates();
        }

        private void CollectDescendantRows(RowVM parentVm, List<RowVM> list)
        {
            List<ScanNode> children = parentVm.Node.GetOrderedChildren(_sort);
            for (int i = 0; i < children.Count; i++)
            {
                ScanNode child = children[i];
                RowVM vm = MakeRow(child, parentVm.Depth + 1);
                list.Add(vm);
                if (child.IsExpanded && child.HasChildren) CollectDescendantRows(vm, list);
            }
        }

        private void TreeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateCommandStates();
        }

        private void TreeList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            RowVM row = FindRowFromSource(e.OriginalSource);
            if (row != null)
            {
                TreeList.SelectedItem = row;
            }
        }

        private RowVM FindRowFromSource(object source)
        {
            var dep = source as DependencyObject;
            while (dep != null)
            {
                var item = dep as ListBoxItem;
                if (item != null) return item.DataContext as RowVM;
                dep = VisualTreeHelper.GetParent(dep);
            }
            return null;
        }

        private void TreeList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // Ignore double clicks on the expander button (it already handled the click).
            var dep = e.OriginalSource as DependencyObject;
            while (dep != null)
            {
                if (dep is Button) return;
                dep = VisualTreeHelper.GetParent(dep);
            }

            RowVM row = FindRowFromSource(e.OriginalSource) ?? (TreeList.SelectedItem as RowVM);
            if (row == null) return;
            TreeList.SelectedItem = row;
            if (row.Node.HasChildren && !_filterActive)
            {
                ToggleExpand(row);
            }
            else if (!row.Node.HasChildren)
            {
                OpenNode(row.Node);
            }
        }

        // =====================================================================
        // Sorting / columns / units
        // =====================================================================

        private TextBlock ArrowFor(SortField field)
        {
            switch (field)
            {
                case SortField.Name: return SortArrowName;
                case SortField.Size: return SortArrowSize;
                case SortField.Allocated: return SortArrowAllocated;
                case SortField.Files: return SortArrowFiles;
                case SortField.Folders: return SortArrowFolders;
                case SortField.Percent: return SortArrowPercent;
                default: return SortArrowModified;
            }
        }

        private void UpdateSortArrows()
        {
            TextBlock[] all = { SortArrowName, SortArrowSize, SortArrowAllocated, SortArrowFiles, SortArrowFolders, SortArrowPercent, SortArrowModified };
            foreach (TextBlock tb in all)
            {
                if (tb != null) tb.Visibility = Visibility.Collapsed;
            }
            TextBlock active = ArrowFor(_sort.Field);
            if (active != null)
            {
                active.Text = _sort.Descending ? "\uE70D" : "\uE70E";
                active.Visibility = Visibility.Visible;
            }
        }

        private void Header_Click(object sender, RoutedEventArgs e)
        {
            var fe = sender as FrameworkElement;
            string tag = fe != null ? fe.Tag as string : null;
            SortField field;
            if (string.IsNullOrEmpty(tag) || !Enum.TryParse(tag, true, out field)) return;

            if (_sort.Field == field)
            {
                _sort.Descending = !_sort.Descending;
            }
            else
            {
                _sort.Set(field, field != SortField.Name);
            }

            UpdateSortArrows();
            if (_result != null && ResultView.Visibility == Visibility.Visible)
            {
                BuildRows(null, false);
            }
            SaveSettings();
        }

        private void ColumnToggle_Click(object sender, RoutedEventArgs e)
        {
            var tb = sender as ToggleButton;
            if (tb == null) return;
            string tag = tb.Tag as string;
            bool show = tb.IsChecked == true;

            ColumnLayout L = ColumnLayout.Current;
            switch (tag)
            {
                case "Size": L.ShowSize = show; _settings.ShowSize = show; break;
                case "Allocated": L.ShowAllocated = show; _settings.ShowAllocated = show; break;
                case "Files": L.ShowFiles = show; _settings.ShowFiles = show; break;
                case "Folders": L.ShowFolders = show; _settings.ShowFolders = show; break;
                case "Percent": L.ShowPercent = show; _settings.ShowPercent = show; break;
                case "Modified": L.ShowModified = show; _settings.ShowModified = show; break;
            }

            foreach (ToggleButton other in _columnToggles)
            {
                if (string.Equals(other.Tag as string, tag, StringComparison.Ordinal)) other.IsChecked = show;
            }
            SaveSettings();
        }

        private void UnitToggle_Click(object sender, RoutedEventArgs e)
        {
            var tb = sender as ToggleButton;
            if (tb == null) return;
            string tag = tb.Tag as string;
            SizeUnit unit;
            if (string.IsNullOrEmpty(tag) || !Enum.TryParse(tag, true, out unit)) unit = SizeUnit.Auto;
            SetUnit(unit);
            SaveSettings();
        }

        private void SetUnit(SizeUnit unit)
        {
            _unit = unit;
            foreach (ToggleButton tb in _unitToggles)
            {
                tb.IsChecked = string.Equals(tb.Tag as string, unit.ToString(), StringComparison.OrdinalIgnoreCase);
            }
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].UpdateUnit(_unit);
            }
            // Re-apply current filter hint and rebuild nothing else; child rows created later use _unit.
        }

        private void StatusBarToggle_Click(object sender, RoutedEventArgs e)
        {
            var tb = sender as ToggleButton;
            if (tb == null) return;
            string tag = tb.Tag as string;
            if (tag == "ShowFreeSpace")
            {
                bool show = tb.IsChecked == true;
                _settings.ShowFreeSpace = show;
                foreach (ToggleButton other in _statusToggles)
                {
                    if ((other.Tag as string) == "ShowFreeSpace") other.IsChecked = show;
                }
                SaveSettings();
                if (_result != null && ResultView.Visibility == Visibility.Visible)
                {
                    UpdateStatusBarFromResult();
                }
                ShowToast(show ? "状态栏已恢复显示卷空闲空间" : "状态栏已切换为显示根目录路径", 1900);
            }
            else if (tag == "ConfirmDelete")
            {
                bool confirm = tb.IsChecked == true;
                _settings.ConfirmDelete = confirm;
                foreach (ToggleButton other in _statusToggles)
                {
                    if ((other.Tag as string) == "ConfirmDelete") other.IsChecked = confirm;
                }
                SaveSettings();
                ShowToast(confirm ? "删除前会要求确认" : "删除时将不再弹出确认（仍会移到回收站）", 2000);
            }
        }

        private void ScopeToggle_Click(object sender, RoutedEventArgs e)
        {
            var tb = sender as ToggleButton;
            if (tb == null) return;
            string tag = tb.Tag as string;
            bool val = tb.IsChecked == true;
            if (tag == "IncludeHidden") _settings.IncludeHidden = val;
            else if (tag == "IncludeSystem") _settings.IncludeSystem = val;
            else if (tag == "FollowReparse") _settings.FollowReparsePoints = val;
            else return;

            foreach (ToggleButton other in _scopeToggles)
            {
                if (string.Equals(other.Tag as string, tag, StringComparison.Ordinal)) other.IsChecked = val;
            }
            SaveSettings();

            if (_result != null && !_isScanning)
            {
                ShowToast("扫描选项已更新，点击“重新扫描”(F5) 后生效", 2600);
            }
        }

        // =====================================================================
        // Filter
        // =====================================================================

        private void CancelPendingFilter()
        {
            CancellationTokenSource cts = _filterCts;
            _filterCts = null;
            if (cts != null)
            {
                try { cts.Cancel(); } catch { }
                try { cts.Dispose(); } catch { }
            }
        }

        private void ClearFilterInternal(bool updateRows)
        {
            CancelPendingFilter();
            bool changed = _filterActive || !string.IsNullOrEmpty(_filterText) || (TxtFilter.Text ?? "").Length > 0;
            _suppressFilterEvent = true;
            TxtFilter.Text = string.Empty;
            _suppressFilterEvent = false;

            _filterActive = false;
            _filterText = string.Empty;
            _filterSet.Clear();
            _filterMatchCount = 0;
            _filterTruncated = false;
            _filterViewTruncated = false;
            if (BtnClearFilter != null) BtnClearFilter.Visibility = Visibility.Collapsed;

            if (updateRows && _currentRoot != null && ResultView.Visibility == Visibility.Visible)
            {
                BuildRows(null, false);
            }
            UpdateFilterInfo();

            if (!changed) return;
        }

        private void ClearFilter_Click(object sender, RoutedEventArgs e)
        {
            ClearFilterInternal(true);
            TreeList.Focus();
        }

        private async void TxtFilter_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressFilterEvent) return;
            string text = TxtFilter.Text ?? string.Empty;
            BtnClearFilter.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            await RefreshFilterAsync(true, null);
        }

        /// <summary>
        /// Re-evaluates the current filter text against the in-memory tree.
        /// Used both by the filter box and after a local delete refresh.
        /// </summary>
        private async Task RefreshFilterAsync(bool debounce, ScanNode preferredSelection)
        {
            CancelPendingFilter();
            if (_result == null || _currentRoot == null || ResultView.Visibility != Visibility.Visible)
            {
                UpdateFilterInfo();
                return;
            }

            string pattern = (TxtFilter.Text ?? string.Empty).Trim();
            if (pattern.Length == 0)
            {
                ApplyFilter(string.Empty, null, preferredSelection);
                return;
            }

            var cts = new CancellationTokenSource();
            _filterCts = cts;
            CancellationToken ct = cts.Token;
            TxtFilterInfo.Text = "正在筛选…";
            TxtFilterInfo.Foreground = new SolidColorBrush(Color.FromRgb(122, 134, 148));

            ScanNode root = _currentRoot;
            FilterOutcome outcome;
            try
            {
                if (debounce) await Task.Delay(220, ct);
                outcome = await Task.Run(() => BuildFilterSet(root, pattern, ct), ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                if (!ct.IsCancellationRequested)
                {
                    TxtFilterInfo.Text = "筛选失败";
                }
                return;
            }

            if (ct.IsCancellationRequested || !ReferenceEquals(root, _currentRoot) || _result == null) return;
            ApplyFilter(pattern, outcome, preferredSelection);
        }

        private static FilterOutcome BuildFilterSet(ScanNode root, string pattern, CancellationToken ct)
        {
            var outcome = new FilterOutcome();
            bool wildcard = pattern.IndexOf('*') >= 0 || pattern.IndexOf('?') >= 0;
            Regex regex = null;
            if (wildcard)
            {
                regex = new Regex("^" + FilterWildcardToRegex(pattern) + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }

            Func<string, bool> isMatch = name =>
            {
                if (name == null) return false;
                return wildcard ? regex.IsMatch(name) : name.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0;
            };

            Action<ScanNode> addSubtree = null;
            addSubtree = n =>
            {
                if (outcome.Truncated) return;
                if (outcome.Allowed.Count >= MaxFilterNodes) { outcome.Truncated = true; return; }
                outcome.Allowed.Add(n);
                if (n.IsFileGroup)
                {
                    if (n.Files != null)
                    {
                        for (int i = 0; i < n.Files.Count; i++) addSubtree(n.Files[i]);
                    }
                }
                else if (n.IsDirectory)
                {
                    if (n.Folders != null)
                    {
                        for (int i = 0; i < n.Folders.Count; i++) addSubtree(n.Folders[i]);
                    }
                    if (n.FileGroup != null) addSubtree(n.FileGroup);
                }
            };

            Func<ScanNode, bool> visit = null;
            visit = n =>
            {
                if (outcome.Truncated) return false;
                ct.ThrowIfCancellationRequested();

                if (isMatch(n.Name))
                {
                    outcome.MatchCount++;
                    addSubtree(n);
                    return true;
                }

                bool childHit = false;
                if (n.IsFileGroup)
                {
                    if (n.Files != null)
                    {
                        for (int i = 0; i < n.Files.Count; i++)
                        {
                            if ((i & 63) == 0) ct.ThrowIfCancellationRequested();
                            if (outcome.Truncated) break;
                            ScanNode f = n.Files[i];
                            if (isMatch(f.Name))
                            {
                                outcome.MatchCount++;
                                childHit = true;
                                if (outcome.Allowed.Count < MaxFilterNodes) outcome.Allowed.Add(f);
                                else outcome.Truncated = true;
                            }
                        }
                    }
                }
                else if (n.IsDirectory)
                {
                    if (n.Folders != null)
                    {
                        for (int i = 0; i < n.Folders.Count; i++)
                        {
                            if (visit(n.Folders[i])) childHit = true;
                            if (outcome.Truncated) break;
                        }
                    }
                    if (!outcome.Truncated && n.FileGroup != null && visit(n.FileGroup)) childHit = true;
                }

                if (childHit)
                {
                    if (outcome.Allowed.Count < MaxFilterNodes) outcome.Allowed.Add(n);
                    else outcome.Truncated = true;
                }
                return childHit;
            };

            visit(root);
            return outcome;
        }

        private static string FilterWildcardToRegex(string pattern)
        {
            string escaped = Regex.Escape(pattern);
            return escaped.Replace("\\*", ".*").Replace("\\?", ".");
        }

        private void ApplyFilter(string pattern, FilterOutcome outcome, ScanNode preferredSelection = null)
        {
            if (string.IsNullOrEmpty(pattern) || outcome == null)
            {
                _filterActive = false;
                _filterText = string.Empty;
                _filterSet.Clear();
                _filterMatchCount = 0;
                _filterTruncated = false;
                _filterViewTruncated = false;
            }
            else
            {
                _filterActive = true;
                _filterText = pattern;
                _filterSet.Clear();
                foreach (ScanNode n in outcome.Allowed) _filterSet.Add(n);
                _filterMatchCount = outcome.MatchCount;
                _filterTruncated = outcome.Truncated;
            }

            BuildRows(preferredSelection, preferredSelection == null);
            UpdateFilterInfo();
            UpdateCommandStates();
        }

        private void UpdateFilterInfo()
        {
            if (TxtFilterInfo == null) return;
            Color gray = Color.FromRgb(122, 134, 148);
            if (_result == null)
            {
                TxtFilterInfo.Text = FilterDefaultHint;
                TxtFilterInfo.Foreground = new SolidColorBrush(gray);
                return;
            }
            if (!_filterActive)
            {
                TxtFilterInfo.Text = FilterDefaultHint;
                TxtFilterInfo.Foreground = new SolidColorBrush(gray);
                return;
            }
            if (_filterMatchCount == 0)
            {
                string shortText = _filterText.Length > 16 ? _filterText.Substring(0, 16) + "…" : _filterText;
                TxtFilterInfo.Text = "没有名称匹配“" + shortText + "”的项目";
                TxtFilterInfo.Foreground = new SolidColorBrush(Color.FromRgb(180, 70, 70));
                return;
            }

            string info = "匹配 " + FormatUtil.FormatCount(_filterMatchCount) + " 项";
            if (_rows.Count != _filterMatchCount)
            {
                info += " · 显示 " + FormatUtil.FormatCount(_rows.Count) + " 行";
            }
            if (_filterTruncated || _filterViewTruncated)
            {
                info += "（结果过多，已截断）";
            }
            TxtFilterInfo.Text = info;
            TxtFilterInfo.Foreground = new SolidColorBrush(Color.FromRgb(30, 100, 175));
        }

        // =====================================================================
        // Expand / collapse commands
        // =====================================================================

        private void ExpandMenu_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as FrameworkElement;
            var menu = FindResource("ExpandMenu") as ContextMenu;
            if (menu == null || btn == null) return;
            menu.PlacementTarget = btn;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private static void ClearExpansionRecursive(ScanNode n)
        {
            if (n == null) return;
            if (n.Folders != null)
            {
                for (int i = 0; i < n.Folders.Count; i++)
                {
                    n.Folders[i].IsExpanded = false;
                    ClearExpansionRecursive(n.Folders[i]);
                }
            }
            if (n.FileGroup != null) n.FileGroup.IsExpanded = false;
            n.IsExpanded = false;
        }

        private void ExpandAll_Click(object sender, RoutedEventArgs e)
        {
            if (_result == null || _currentRoot == null) { ShowToast("请先完成一次扫描"); return; }
            if (_filterActive) { ShowToast("请先清除筛选，再使用展开/折叠"); return; }

            bool truncated = false;
            var list = new List<RowVM>();
            RowVM rootVm = MakeRow(_currentRoot, 0);
            _currentRoot.IsExpanded = true;
            rootVm.IsExpanded = true;
            list.Add(rootVm);

            Action<ScanNode, int> visit = null;
            visit = (node, depth) =>
            {
                if (truncated) return;
                List<ScanNode> children = node.GetOrderedChildren(_sort);
                for (int i = 0; i < children.Count; i++)
                {
                    if (list.Count >= MaxExpandAllRows) { truncated = true; return; }
                    ScanNode child = children[i];
                    RowVM vm = MakeRow(child, depth + 1);
                    bool expandChild = child.HasChildren;
                    child.IsExpanded = expandChild;
                    vm.IsExpanded = expandChild;
                    list.Add(vm);
                    if (expandChild) visit(child, depth + 1);
                    if (truncated) return;
                }
            };
            visit(_currentRoot, 0);

            _rows.ReplaceAll(list);
            TxtEmptyResult.Visibility = Visibility.Collapsed;
            if (list.Count > 0)
            {
                TreeList.SelectedItem = list[0];
                TreeList.ScrollIntoView(list[0]);
            }
            UpdateCommandStates();
            if (truncated) ShowToast("节点数量很多，已展开前 " + FormatUtil.FormatCount(MaxExpandAllRows) + " 行，其余节点保持折叠", 3400);
        }

        private void CollapseAll_Click(object sender, RoutedEventArgs e)
        {
            if (_result == null || _currentRoot == null) return;
            if (_filterActive) { ShowToast("请先清除筛选，再使用展开/折叠"); return; }
            ClearExpansionRecursive(_currentRoot);
            _currentRoot.IsExpanded = false;
            BuildRows(_currentRoot, true);
        }

        private void CollapseToRoot_Click(object sender, RoutedEventArgs e)
        {
            if (_result == null || _currentRoot == null) return;
            if (_filterActive) { ShowToast("请先清除筛选，再使用展开/折叠"); return; }
            ClearExpansionRecursive(_currentRoot);
            _currentRoot.IsExpanded = true;
            BuildRows(_currentRoot, true);
        }

        private void ExpandOneLevel_Click(object sender, RoutedEventArgs e)
        {
            if (_result == null || _currentRoot == null) return;
            if (_filterActive) { ShowToast("请先清除筛选，再使用展开/折叠"); return; }
            ClearExpansionRecursive(_currentRoot);
            _currentRoot.IsExpanded = true;
            if (_currentRoot.IsDirectory && _currentRoot.Folders != null)
            {
                for (int i = 0; i < _currentRoot.Folders.Count; i++)
                {
                    _currentRoot.Folders[i].IsExpanded = true;
                }
            }
            BuildRows(_currentRoot, true);
        }

        // =====================================================================
        // Selection / commands
        // =====================================================================

        private ScanNode GetSelectedNode()
        {
            var row = TreeList.SelectedItem as RowVM;
            return row != null ? row.Node : null;
        }

        private RowVM GetSelectedRow()
        {
            return TreeList.SelectedItem as RowVM;
        }

        private static bool IsDeletable(ScanNode node)
        {
            return node != null && !node.IsVirtual && !node.IsFileGroup && !node.IsDriveRoot &&
                   node.ExplicitPath == null;
        }

        private void UpdateCommandStates()
        {
            if (BtnHomeOpen == null) return;

            bool resultVisible = ResultView.Visibility == Visibility.Visible && _result != null;
            RowVM selRow = resultVisible ? TreeList.SelectedItem as RowVM : null;
            ScanNode node = selRow != null ? selRow.Node : null;
            bool hasSelection = node != null;
            bool busy = _isScanning;
            bool stopping = busy && _scanCts != null && _scanCts.IsCancellationRequested;
            bool hasRoots = _currentRoots != null && _currentRoots.Length > 0;

            BtnRibbonStop.IsEnabled = busy && !stopping;
            BtnHomeStop.IsEnabled = busy && !stopping;
            BtnRibbonRefresh.IsEnabled = !busy && hasRoots;
            BtnHomeRescan.IsEnabled = !busy && hasRoots;

            bool canOpen = !busy && hasSelection && !node.IsVirtual;
            bool canCopy = !busy && hasSelection;
            bool canDelete = !busy && hasSelection && IsDeletable(node);

            BtnHomeOpen.IsEnabled = canOpen;
            BtnHomeReveal.IsEnabled = canOpen;
            BtnHomeCopyPath.IsEnabled = canCopy;
            BtnHomeProperties.IsEnabled = canOpen;
            BtnHomeDelete.IsEnabled = canDelete;

            bool canExport = !busy && resultVisible && _rows.Count > 0;
            BtnHomeExportCsv.IsEnabled = canExport;
            BtnHomeExportJson.IsEnabled = canExport;
            BtnHomeCopySummary.IsEnabled = !busy && resultVisible;

            if (BtnClearExclusions != null)
            {
                BtnClearExclusions.IsEnabled = _settings.Exclusions != null && _settings.Exclusions.Count > 0;
            }

            UpdateNavButtons();
        }

        private static string TargetPath(ScanNode node)
        {
            if (node == null || node.IsVirtual) return null;
            return node.FullPath;
        }

        // =====================================================================
        // Context menu & actions
        // =====================================================================

        private void RowContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            var cm = sender as ContextMenu;
            if (cm == null) return;
            RowVM row = TreeList.SelectedItem as RowVM;
            ScanNode node = row != null ? row.Node : null;
            bool hasSel = node != null && !_isScanning;
            bool real = hasSel && !node.IsVirtual;

            foreach (object item in cm.Items)
            {
                var mi = item as MenuItem;
                if (mi == null) continue;
                string header = mi.Header as string ?? string.Empty;
                if ((mi.Tag as string) == "ToggleExpand")
                {
                    bool canToggle = hasSel && node.HasChildren && !_filterActive;
                    mi.Header = node != null && node.IsExpanded ? "折叠" : "展开";
                    mi.IsEnabled = canToggle;
                    continue;
                }
                switch (header)
                {
                    case "打开":
                    case "在资源管理器中显示":
                        mi.IsEnabled = real;
                        break;
                    case "仅扫描此文件夹":
                        mi.IsEnabled = real;
                        break;
                    case "复制路径":
                    case "复制完整信息":
                        mi.IsEnabled = hasSel;
                        break;
                    case "属性":
                        mi.IsEnabled = real;
                        break;
                    case "删除…":
                        mi.IsEnabled = hasSel && IsDeletable(node);
                        break;
                }
            }
        }

        private void ContextExpand_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning || _filterActive) return;
            RowVM row = GetSelectedRow();
            if (row == null || !row.Node.HasChildren) return;
            ToggleExpand(row);
        }

        private void Open_Click(object sender, RoutedEventArgs e)
        {
            RowVM row = GetSelectedRow();
            ScanNode node = row != null ? row.Node : null;
            if (node != null) OpenNode(node);
        }

        private void OpenNode(ScanNode node)
        {
            if (_isScanning || node == null || node.IsVirtual) return;
            string path = TargetPath(node);
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (node.IsDirectory || node.IsFileGroup)
                {
                    Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
                }
                else
                {
                    Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                ShowToast("无法打开：" + ex.Message, 3200);
            }
        }

        private void Reveal_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning) return;
            ScanNode node = GetSelectedNode();
            if (node == null || node.IsVirtual) return;
            string path = TargetPath(node);
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string args = node.IsDirectory || node.IsFileGroup
                    ? (PathUtil.IsRootPath(path) ? "\"" + path + "\"" : "/select,\"" + path + "\"")
                    : "/select,\"" + path + "\"";
                if (node.IsFileGroup) args = "\"" + path + "\"";
                Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                ShowToast("无法打开资源管理器：" + ex.Message, 3200);
            }
        }

        private void ScanSelectedOnly_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning) return;
            ScanNode node = GetSelectedNode();
            if (node == null || node.IsVirtual) { ShowToast("请先在表格中选择一个文件夹或文件"); return; }
            string path = TargetPath(node);
            if (string.IsNullOrEmpty(path)) return;
            _ = StartScanAsync(new[] { path }, true);
        }

        private void ScanThisFolder_Click(object sender, RoutedEventArgs e)
        {
            ScanSelectedOnly_Click(sender, e);
        }

        private void CopyPath_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning) return;
            ScanNode node = GetSelectedNode();
            if (node == null) { ShowToast("请先选择一个项目"); return; }
            string text = node.IsVirtual
                ? string.Join(Environment.NewLine, _result.RequestedPaths.ToArray())
                : node.FullPath;
            if (TrySetClipboardText(text)) ShowToast("已复制路径");
            else ShowToast("复制失败：剪贴板正被其他程序占用", 3000);
        }

        private void CopyDetails_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning) return;
            RowVM row = GetSelectedRow();
            if (row == null) { ShowToast("请先选择一个项目"); return; }
            if (TrySetClipboardText(row.ToolTipText)) ShowToast("已复制完整信息");
            else ShowToast("复制失败：剪贴板正被其他程序占用", 3000);
        }

        private static bool TrySetClipboardText(string text)
        {
            for (int i = 0; i < 4; i++)
            {
                try
                {
                    Clipboard.SetText(text ?? string.Empty);
                    return true;
                }
                catch (COMException)
                {
                    Thread.Sleep(45);
                }
                catch
                {
                    return false;
                }
            }
            return false;
        }

        private void Properties_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning) return;
            ScanNode node = GetSelectedNode();
            if (node == null || node.IsVirtual) return;
            string path = TargetPath(node);
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                IntPtr r = NativeMethods.ShellExecuteW(IntPtr.Zero, "properties", path, null, null, 5);
                if (r.ToInt64() <= 32)
                {
                    ShowToast("无法打开属性窗口");
                }
            }
            catch (Exception ex)
            {
                ShowToast("无法打开属性窗口：" + ex.Message, 3200);
            }
        }

        private async void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning) return;
            ScanNode node = GetSelectedNode();
            if (!IsDeletable(node))
            {
                ShowToast("该扫描根目录不能在此删除");
                return;
            }

            string path = node.FullPath;
            if (string.IsNullOrEmpty(path))
            {
                ShowToast("无法解析所选项目的路径");
                return;
            }
            bool isDirectory = node.IsDirectory;
            ScanNode topRealRoot = GetTopRealRoot(node);

            if (_settings.ConfirmDelete)
            {
                string kind = isDirectory ? "文件夹" : "文件";
                string message = "确定要把以下" + kind + "移到回收站吗？\n\n" +
                                 path + "\n\n" +
                                 "大小: " + FormatUtil.FormatSize(node.LogicalSize, SizeUnit.Auto) +
                                 "（已分配 " + FormatUtil.FormatSize(node.AllocatedSize, SizeUnit.Auto) + "）\n\n" +
                                 "项目将进入回收站，之后可以从回收站还原。";
                MessageBoxResult r = MessageBox.Show(this, message, "确认移到回收站",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (r != MessageBoxResult.Yes) return;
            }

            // ---------- 删除前维护：确认目标在磁盘上仍存在且模型上下文完整 ----------
            bool existsBefore = isDirectory ? PathUtil.DirectoryExists(path) : PathUtil.FileExists(path);
            if (!existsBefore)
            {
                ScanNode staleFallback = DetachNodeFromModel(node, out ScanNode staleOwner);
                if (staleFallback != null)
                {
                    RefreshDirectoryModified(staleOwner);
                    await RefreshViewAfterModelChangeAsync(staleFallback);
                    ShowToast("项目已不存在，已从当前视图移除", 2600);
                }
                else
                {
                    await RecoverAfterModelMismatchAsync(topRealRoot);
                }
                return;
            }

            // ---------- 移入回收站 ----------
            string opPath = path.Length >= 240 ? PathUtil.ToExtendedPath(path) : path;
            string deleteError = null;
            bool userCancelled = false;
            try
            {
                if (isDirectory)
                {
                    FileSystem.DeleteDirectory(opPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
                }
                else
                {
                    FileSystem.DeleteFile(opPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.DoNothing);
                }
            }
            catch (OperationCanceledException)
            {
                userCancelled = true;
            }
            catch (Exception ex)
            {
                deleteError = ex.Message;
            }

            // ---------- 删除后确认：以磁盘上的真实状态为准 ----------
            bool existsAfter = isDirectory ? PathUtil.DirectoryExists(path) : PathUtil.FileExists(path);

            if (!existsAfter)
            {
                // 目标已消失：只在内存中摘除该节点并沿父链更新汇总，不重扫根目录、不重建其它分支。
                ScanNode fallback = DetachNodeFromModel(node, out ScanNode ownerDir);
                if (fallback == null)
                {
                    // 极少见：模型与磁盘状态不一致。只重扫目标所在的真实根，并保留展开状态。
                    fallback = await RefreshDirectorySubtreeInPlaceAsync(topRealRoot);
                    if (fallback != null) await RefreshViewAfterModelChangeAsync(fallback);
                }
                else
                {
                    RefreshDirectoryModified(ownerDir);
                    await RefreshViewAfterModelChangeAsync(fallback);
                }

                if (deleteError != null)
                {
                    MessageBox.Show(this, "删除过程中出现错误，但目标已从原位置移除：\n" + deleteError,
                        "TreesizeKeeper", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                else
                {
                    ShowToast("已移到回收站：" + node.Name, 2600);
                }
                return;
            }

            // 目标仍然存在：用户取消、部分删除或删除失败。
            if (userCancelled)
            {
                ShowToast("已取消删除，当前视图保持不变", 2200);
                return;
            }

            // 只刷新这一个分支（原地重扫/重读目标），其余子树与展开状态保持不变。
            ScanNode refreshed;
            if (isDirectory)
            {
                refreshed = await RefreshDirectorySubtreeInPlaceAsync(node);
            }
            else
            {
                refreshed = RefreshFileInPlace(node);
            }

            if (refreshed != null)
            {
                await RefreshViewAfterModelChangeAsync(refreshed);
            }

            if (deleteError != null)
            {
                MessageBox.Show(this, "删除失败：\n" + deleteError, "TreesizeKeeper", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            else
            {
                ShowToast("删除未完成，已刷新该项目及其上级统计", 3000);
            }
        }

        // =====================================================================
        // Delete refresh helpers (in-memory delta + localized verification)
        // =====================================================================

        private static ScanNode GetTopRealRoot(ScanNode node)
        {
            ScanNode cur = node;
            while (cur != null)
            {
                if (cur.Parent == null) return cur.IsVirtual ? null : cur;
                if (cur.Parent.IsVirtual) return cur.IsVirtual ? null : cur;
                cur = cur.Parent;
            }
            return null;
        }

        private async Task RecoverAfterModelMismatchAsync(ScanNode topRealRoot)
        {
            ScanNode refreshed = topRealRoot != null ? await RefreshDirectorySubtreeInPlaceAsync(topRealRoot) : null;
            if (refreshed != null)
            {
                await RefreshViewAfterModelChangeAsync(refreshed);
                ShowToast("已刷新当前根目录并保持展开状态", 2600);
            }
            else if (topRealRoot == null && _result != null && _currentRoots != null)
            {
                ShowToast("当前视图与磁盘状态不一致，请按 F5 重新扫描", 3600);
            }
        }

        private static void RefreshDirectoryModified(ScanNode dir)
        {
            if (dir == null || !dir.IsDirectory || dir.IsVirtual) return;
            string path = dir.FullPath;
            if (string.IsNullOrEmpty(path)) return;
            NativeMethods.WIN32_FILE_ATTRIBUTE_DATA ad;
            if (NativeMethods.GetFileAttributesExW(PathUtil.ToExtendedPath(path), 0, out ad))
            {
                dir.LastModified = NativeMethods.FileTimeToDateTime(ad.ftLastWriteTime);
            }
        }

        /// <summary>Recomputes PercentOfParent for each directory in the chain and all its direct children.</summary>
        private static void RecalculatePercentagesUp(IList<ScanNode> chainUp)
        {
            for (int i = 0; i < chainUp.Count; i++)
            {
                ScanNode dir = chainUp[i];
                if (dir == null || !dir.IsDirectory) continue;

                dir.PercentOfParent = dir.Parent != null
                    ? (dir.Parent.LogicalSize > 0 ? dir.LogicalSize * 100.0 / dir.Parent.LogicalSize : 0)
                    : 100;

                if (dir.Folders != null)
                {
                    for (int f = 0; f < dir.Folders.Count; f++)
                    {
                        ScanNode child = dir.Folders[f];
                        child.PercentOfParent = dir.LogicalSize > 0 ? child.LogicalSize * 100.0 / dir.LogicalSize : 0;
                    }
                }

                ScanNode group = dir.FileGroup;
                if (group != null)
                {
                    group.PercentOfParent = dir.LogicalSize > 0 ? group.LogicalSize * 100.0 / dir.LogicalSize : 0;
                    if (group.Files != null)
                    {
                        for (int f = 0; f < group.Files.Count; f++)
                        {
                            ScanNode file = group.Files[f];
                            file.PercentOfParent = group.LogicalSize > 0 ? file.LogicalSize * 100.0 / group.LogicalSize : 0;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Removes an already-deleted file/folder node from the in-memory model, adjusts all ancestor
        /// aggregates, and returns the best row to select afterwards. No disk scan is performed.
        /// </summary>
        private ScanNode DetachNodeFromModel(ScanNode node, out ScanNode ownerDir)
        {
            ownerDir = null;
            if (node == null || node.Parent == null || node.IsVirtual || node.IsFileGroup || node.ExplicitPath != null)
                return null;

            ScanNode parent = node.Parent;
            if (parent.IsVirtual) return null;

            ScanNode selectionFallback;

            if (node.IsDirectory)
            {
                ownerDir = parent;
                if (parent.Folders == null || !parent.Folders.Remove(node)) return null;
                selectionFallback = parent;
            }
            else
            {
                ScanNode group = parent;
                if (group.IsFileGroup)
                {
                    ownerDir = group.Parent;
                    if (ownerDir == null || group.Files == null || !group.Files.Remove(node)) return null;

                    if (group.Files.Count == 0)
                    {
                        ownerDir.FileGroup = null;
                        ownerDir.Files = null;
                        selectionFallback = ownerDir;
                    }
                    else
                    {
                        long groupLogical = 0;
                        long groupAllocated = 0;
                        DateTime groupModified = DateTime.MinValue;
                        for (int i = 0; i < group.Files.Count; i++)
                        {
                            ScanNode f = group.Files[i];
                            f.Parent = group;
                            groupLogical += f.LogicalSize;
                            groupAllocated += f.AllocatedSize;
                            if (f.LastModified > groupModified) groupModified = f.LastModified;
                        }
                        group.LogicalSize = groupLogical;
                        group.AllocatedSize = groupAllocated;
                        group.FileCount = group.Files.Count;
                        group.LastModified = groupModified;
                        group.Name = "[" + group.Files.Count.ToString(CultureInfo.InvariantCulture) + " 个文件]";
                        group.InvalidateSortCache();
                        selectionFallback = group;
                    }
                }
                else
                {
                    ownerDir = parent;
                    if (parent.Files == null || !parent.Files.Remove(node)) return null;
                    selectionFallback = parent;
                }
            }

            long dLogical = node.LogicalSize;
            long dAllocated = node.AllocatedSize;
            long dFiles = node.FileCount;
            long dFolders = node.IsDirectory ? node.FolderCount + 1 : 0;

            var chain = new List<ScanNode>();
            ScanNode cur = ownerDir;
            while (cur != null)
            {
                cur.LogicalSize = Math.Max(0, cur.LogicalSize - dLogical);
                cur.AllocatedSize = Math.Max(0, cur.AllocatedSize - dAllocated);
                cur.FileCount = Math.Max(0, cur.FileCount - dFiles);
                cur.FolderCount = Math.Max(0, cur.FolderCount - dFolders);
                cur.InvalidateSortCache();
                chain.Add(cur);
                cur = cur.Parent;
            }

            RecalculatePercentagesUp(chain);
            return selectionFallback;
        }

        private static bool TryReadFileSnapshot(string path, out long logical, out long allocated, out DateTime modified)
        {
            logical = 0;
            allocated = 0;
            modified = DateTime.MinValue;
            if (string.IsNullOrEmpty(path)) return false;

            NativeMethods.WIN32_FILE_ATTRIBUTE_DATA ad;
            if (!NativeMethods.GetFileAttributesExW(PathUtil.ToExtendedPath(path), 0, out ad)) return false;

            logical = ((long)ad.nFileSizeHigh << 32) | ad.nFileSizeLow;
            modified = NativeMethods.FileTimeToDateTime(ad.ftLastWriteTime);

            long rawAllocated = logical;
            if ((ad.dwFileAttributes & (NativeMethods.FILE_ATTRIBUTE_SPARSE_FILE |
                                        NativeMethods.FILE_ATTRIBUTE_COMPRESSED |
                                        NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT)) != 0)
            {
                uint high;
                uint low = NativeMethods.GetCompressedFileSizeW(PathUtil.ToExtendedPath(path), out high);
                if (!(low == 0xFFFFFFFF && Marshal.GetLastWin32Error() != 0))
                {
                    long value = ((long)high << 32) | low;
                    if (value >= 0) rawAllocated = value;
                }
            }

            uint cluster = 4096;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    VolumeInfo vol = VolumeInfo.Query(dir);
                    if (vol.BytesPerCluster > 0) cluster = vol.BytesPerCluster;
                }
            }
            catch { }

            if (rawAllocated <= 0) allocated = 0;
            else
            {
                long c = cluster;
                long remainder = rawAllocated % c;
                allocated = remainder == 0 ? rawAllocated : (rawAllocated <= long.MaxValue - (c - remainder) ? rawAllocated + (c - remainder) : rawAllocated);
            }
            return true;
        }

        /// <summary>Re-reads a single locked/leftover file and patches the model in place.</summary>
        private ScanNode RefreshFileInPlace(ScanNode file)
        {
            if (file == null || file.IsDirectory || file.IsFileGroup || file.Parent == null || !file.Parent.IsFileGroup) return null;
            ScanNode group = file.Parent;
            ScanNode ownerDir = group.Parent;
            if (ownerDir == null || group.Files == null) return null;

            long logical, allocated;
            DateTime modified;
            if (!TryReadFileSnapshot(file.FullPath, out logical, out allocated, out modified)) return null;

            long dLogical = logical - file.LogicalSize;
            long dAllocated = allocated - file.AllocatedSize;
            file.LogicalSize = logical;
            file.AllocatedSize = allocated;
            file.LastModified = modified;

            long groupLogical = 0;
            long groupAllocated = 0;
            DateTime groupModified = DateTime.MinValue;
            for (int i = 0; i < group.Files.Count; i++)
            {
                ScanNode f = group.Files[i];
                groupLogical += f.LogicalSize;
                groupAllocated += f.AllocatedSize;
                if (f.LastModified > groupModified) groupModified = f.LastModified;
            }
            group.LogicalSize = groupLogical;
            group.AllocatedSize = groupAllocated;
            group.FileCount = group.Files.Count;
            group.LastModified = groupModified;
            group.InvalidateSortCache();

            var chain = new List<ScanNode>();
            ScanNode cur = ownerDir;
            while (cur != null)
            {
                cur.LogicalSize = Math.Max(0, cur.LogicalSize + dLogical);
                cur.AllocatedSize = Math.Max(0, cur.AllocatedSize + dAllocated);
                cur.InvalidateSortCache();
                chain.Add(cur);
                cur = cur.Parent;
            }

            RefreshDirectoryModified(ownerDir);
            RecalculatePercentagesUp(chain);
            return group;
        }

        private static void CollectExpandedStates(ScanNode root, HashSet<string> expandedDirs, HashSet<string> expandedGroups)
        {
            if (root == null) return;
            var stack = new Stack<ScanNode>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                ScanNode n = stack.Pop();
                if (!n.IsDirectory) continue;

                bool groupExpanded = n.FileGroup != null && n.FileGroup.IsExpanded;
                if (n.IsExpanded || groupExpanded)
                {
                    string full = n.FullPath;
                    if (!string.IsNullOrEmpty(full))
                    {
                        if (n.IsExpanded) expandedDirs.Add(full);
                        if (groupExpanded) expandedGroups.Add(full);
                    }
                }

                if (n.Folders != null)
                {
                    for (int i = 0; i < n.Folders.Count; i++) stack.Push(n.Folders[i]);
                }
            }
        }

        private static void RestoreExpandedStates(ScanNode root, HashSet<string> expandedDirs, HashSet<string> expandedGroups)
        {
            if (root == null) return;
            var stack = new Stack<ScanNode>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                ScanNode n = stack.Pop();
                if (!n.IsDirectory) continue;

                string full = n.FullPath;
                if (expandedDirs.Contains(full)) n.IsExpanded = true;
                if (n.FileGroup != null && expandedGroups.Contains(full)) n.FileGroup.IsExpanded = true;

                if (n.Folders != null)
                {
                    for (int i = 0; i < n.Folders.Count; i++) stack.Push(n.Folders[i]);
                }
            }
        }

        /// <summary>
        /// Resolves a filesystem path to a node in a freshly scanned tree without walking the whole tree.
        /// For a directory path, <paramref name="wantFileGroup"/> picks its synthetic file group instead.
        /// </summary>
        private static ScanNode FindNodeByFullPath(ScanNode root, string fullPath, bool wantFileGroup)
        {
            if (root == null) return null;
            ScanNode node = root;

            if (root.IsVirtual)
            {
                if (string.IsNullOrEmpty(fullPath)) return wantFileGroup ? null : root;
                node = null;
                if (root.Folders != null)
                {
                    for (int i = 0; i < root.Folders.Count; i++)
                    {
                        ScanNode r = root.Folders[i];
                        string rp = r.FullPath;
                        if (string.IsNullOrEmpty(rp)) continue;
                        if (fullPath.Equals(rp, StringComparison.OrdinalIgnoreCase) ||
                            fullPath.StartsWith(rp.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                        {
                            node = r;
                            break;
                        }
                    }
                }
                if (node == null) return null;
            }

            string rootPath = node.FullPath;
            if (string.IsNullOrEmpty(fullPath) || string.IsNullOrEmpty(rootPath)) return null;
            if (fullPath.Equals(rootPath, StringComparison.OrdinalIgnoreCase))
                return wantFileGroup ? node.FileGroup : node;

            string relative;
            if (rootPath[rootPath.Length - 1] == '\\')
            {
                if (!fullPath.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase)) return null;
                relative = fullPath.Substring(rootPath.Length);
            }
            else
            {
                if (fullPath.Length <= rootPath.Length + 1 ||
                    !fullPath.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase) ||
                    fullPath[rootPath.Length] != '\\') return null;
                relative = fullPath.Substring(rootPath.Length + 1);
            }
            if (relative.Length == 0) return null;

            string[] parts = relative.Split('\\');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                bool isLast = i == parts.Length - 1;

                ScanNode child = FindChildByName(node, part);
                if (child != null)
                {
                    node = child;
                    if (isLast) return node;
                    continue;
                }

                // A path that ends in a direct file resolves to the entry inside its directory's file group.
                if (isLast && node.IsDirectory && node.FileGroup != null)
                {
                    ScanNode file = FindChildByName(node.FileGroup, part);
                    if (file != null) return file;
                }
                return null;
            }
            return node;
        }

        private static ScanNode FindChildByName(ScanNode node, string name)
        {
            if (node == null) return null;
            List<ScanNode> list = node.IsFileGroup ? node.Files : node.Folders;
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Name, name, StringComparison.OrdinalIgnoreCase)) return list[i];
            }
            return null;
        }

        /// <summary>
        /// Re-scans a single directory subtree (a leftover target or the containing real root),
        /// splices it into the existing model in place, and restores all previous expansion flags.
        /// </summary>
        private async Task<ScanNode> RefreshDirectorySubtreeInPlaceAsync(ScanNode target)
        {
            if (target == null || target.IsVirtual || target.IsFileGroup || !target.IsDirectory) return null;
            ScanResult current = _result;
            if (current == null) return null;

            bool isSingleRoot = ReferenceEquals(current.Root, target);
            ScanNode oldParent = target.Parent;
            if (!isSingleRoot && (oldParent == null || oldParent.Folders == null || !oldParent.Folders.Contains(target)))
                return null;

            string path = target.FullPath;
            if (string.IsNullOrEmpty(path) || !PathUtil.DirectoryExists(path)) return null;

            var expandedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var expandedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectExpandedStates(target, expandedDirs, expandedGroups);

            var cts = new CancellationTokenSource();
            var doneTcs = new TaskCompletionSource<bool>();
            _scanCts = cts;
            _activeScanDone = doneTcs;
            _isScanning = true;
            StartSpinnerAnimation();
            TxtStatusFree.Text = "正在刷新…";
            TxtStatusFiles.Text = "";
            TxtStatusExcluded.Text = "";
            TxtStatusRight.Text = "正在刷新…";
            UpdateCommandStates();

            ScanResult scanResult = null;
            Exception error = null;
            try
            {
                var progress = new Progress<ScanProgress>(p =>
                {
                    if (p == null || p.IsComplete) return;
                    if (_isScanning && ReferenceEquals(_scanCts, cts))
                    {
                        TxtStatusFree.Text = "正在刷新…";
                        TxtStatusFiles.Text = FormatUtil.FormatCount(p.Files) + " 文件";
                        TxtStatusRight.Text = "正在刷新…";
                    }
                });
                scanResult = await _scanner.ScanAsync(new[] { path }, BuildScanOptions(), progress, cts.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { error = ex; }
            finally
            {
                doneTcs.TrySetResult(true);
                if (ReferenceEquals(_activeScanDone, doneTcs))
                {
                    _activeScanDone = null;
                    _isScanning = false;
                    StopSpinnerAnimation();
                    if (ReferenceEquals(_scanCts, cts)) _scanCts = null;
                    try { cts.Dispose(); } catch { }
                    UpdateCommandStates();
                }
            }

            if (error != null)
            {
                ShowToast("刷新失败：" + error.Message, 3600);
                UpdateStatusBarFromResult();
                return null;
            }
            if (scanResult == null || scanResult.Cancelled || scanResult.Root == null)
            {
                ShowToast("已取消刷新");
                UpdateStatusBarFromResult();
                return null;
            }

            // The tree may have been replaced while the refresh was running; discard then.
            if (!ReferenceEquals(_result, current) || !ReferenceEquals(_currentRoot, current.Root)) return null;
            if (isSingleRoot && !ReferenceEquals(current.Root, target)) return null;
            if (!isSingleRoot && (target.Parent == null || target.Parent.Folders == null || !target.Parent.Folders.Contains(target))) return null;

            ScanNode newRoot = scanResult.Root;
            RestoreExpandedStates(newRoot, expandedDirs, expandedGroups);
            newRoot.Parent = isSingleRoot ? null : target.Parent;

            if (isSingleRoot)
            {
                newRoot.PercentOfParent = 100;
                current.Root = newRoot;
                _currentRoot = newRoot;
            }
            else
            {
                ScanNode parent = target.Parent;
                int idx = parent.Folders.IndexOf(target);
                if (idx < 0) return null;
                // The rescan used 'target' as its scan root, so newRoot carries an ExplicitPath.
                // As a subtree it is an ordinary child again; keeping the marker would make it
                // look like a protected scan root (FullPath already resolves through the parent).
                newRoot.ExplicitPath = null;
                parent.Folders[idx] = newRoot;

                long dLogical = newRoot.LogicalSize - target.LogicalSize;
                long dAllocated = newRoot.AllocatedSize - target.AllocatedSize;
                long dFiles = newRoot.FileCount - target.FileCount;
                long dFolders = newRoot.FolderCount - target.FolderCount;

                var chain = new List<ScanNode>();
                ScanNode cur = parent;
                while (cur != null)
                {
                    cur.LogicalSize = Math.Max(0, cur.LogicalSize + dLogical);
                    cur.AllocatedSize = Math.Max(0, cur.AllocatedSize + dAllocated);
                    cur.FileCount = Math.Max(0, cur.FileCount + dFiles);
                    cur.FolderCount = Math.Max(0, cur.FolderCount + dFolders);
                    cur.InvalidateSortCache();
                    chain.Add(cur);
                    cur = cur.Parent;
                }
                RecalculatePercentagesUp(chain);
            }

            UpdateStatusBarFromResult();
            return newRoot;
        }

        /// <summary>Rebuilds only the visible rows, preserving expansion flags and selecting a sensible row.</summary>
        private async Task RefreshViewAfterModelChangeAsync(ScanNode preferredSelection)
        {
            if (_result == null || ResultView.Visibility != Visibility.Visible) return;

            if (_filterActive)
            {
                await RefreshFilterAsync(false, preferredSelection);
            }
            else
            {
                BuildRows(preferredSelection, preferredSelection == null);
                UpdateFilterInfo();
                UpdateCommandStates();
            }
            UpdateStatusBarFromResult();
        }

        // =====================================================================
        // Directory picker / options dialogs
        // =====================================================================

        private void ChooseFolder_Click(object sender, RoutedEventArgs e)
        {
            string initial = null;
            if (_currentRoots != null && _currentRoots.Length > 0) initial = _currentRoots[0];
            else if (_settings.RecentPaths != null && _settings.RecentPaths.Count > 0) initial = _settings.RecentPaths[0];

            var dlg = new DirectoryPickerWindow(initial) { Owner = this };
            bool ok = dlg.ShowDialog() == true;
            if (ok && dlg.SelectedPaths != null && dlg.SelectedPaths.Count > 0)
            {
                _ = StartScanAsync(dlg.SelectedPaths, true);
            }
        }

        private async void Exclusions_Click(object sender, RoutedEventArgs e)
        {
            var options = BuildScanOptions();
            var dlg = new ExclusionsWindow(options) { Owner = this };
            bool ok = dlg.ShowDialog() == true;
            if (!ok) return;

            _settings.IncludeHidden = dlg.ResultOptions.IncludeHidden;
            _settings.IncludeSystem = dlg.ResultOptions.IncludeSystem;
            _settings.FollowReparsePoints = dlg.ResultOptions.FollowReparsePoints;
            _settings.Exclusions = new List<string>(dlg.ResultOptions.Exclusions ?? new List<string>());
            SyncAllToggles();
            UpdateClearExclusionsButton();
            SaveSettings();

            if (_currentRoots != null && _currentRoots.Length > 0 && !_isScanning)
            {
                await StartScanAsync(_currentRoots, false);
            }
            else
            {
                ShowToast("排除规则与扫描范围已保存，重新扫描后生效", 2400);
            }
        }

        private async void ClearExclusions_Click(object sender, RoutedEventArgs e)
        {
            if (_settings.Exclusions == null || _settings.Exclusions.Count == 0) return;
            _settings.Exclusions.Clear();
            UpdateClearExclusionsButton();
            SaveSettings();
            ShowToast("已清空排除规则", 2000);
            if (_currentRoots != null && _currentRoots.Length > 0 && !_isScanning)
            {
                await StartScanAsync(_currentRoots, false);
            }
        }

        private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(SettingsService.DataDirectory);
                Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + SettingsService.DataDirectory + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                ShowToast("无法打开设置文件夹：" + ex.Message, 3200);
            }
        }

        private void ResetSettings_Click(object sender, RoutedEventArgs e)
        {
            MessageBoxResult r = MessageBox.Show(this,
                "确定要把所有扫描选项、列显示、单位和排序恢复为默认值吗？\n\n最近扫描记录会保留，不会删除任何文件。",
                "重置设置", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (r != MessageBoxResult.Yes) return;

            List<string> recent = new List<string>(_settings.RecentPaths ?? new List<string>());
            _settings = new AppSettings { RecentPaths = recent, WindowLeft = _settings.WindowLeft, WindowTop = _settings.WindowTop, WindowWidth = _settings.WindowWidth, WindowHeight = _settings.WindowHeight, WindowMaximized = _settings.WindowMaximized };
            ApplySettingsToUi();
            SetUnit(_unit);
            UpdateSortArrows();
            SaveSettings();
            if (_result != null && ResultView.Visibility == Visibility.Visible)
            {
                BuildRows(null, false);
                UpdateStatusBarFromResult();
            }
            UpdateHomeStatusBarIfVisible();
            ShowToast("设置已恢复为默认值", 2200);
        }

        private void UpdateHomeStatusBarIfVisible()
        {
            if (HomeView.Visibility == Visibility.Visible) UpdateHomeStatusBar();
        }

        // =====================================================================
        // Export / summary / help
        // =====================================================================

        private string DefaultExportName(string ext)
        {
            string baseName = "scan";
            if (_result != null && _result.RequestedPaths != null && _result.RequestedPaths.Count > 0)
            {
                baseName = _result.RequestedPaths[0].TrimEnd('\\').Replace(":", "").Replace("\\", "_");
                if (string.IsNullOrWhiteSpace(baseName)) baseName = "scan";
                if (baseName.Length > 40) baseName = baseName.Substring(0, 40);
            }
            var sb = new System.Text.StringBuilder();
            foreach (char c in baseName)
            {
                sb.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c);
            }
            return "TreesizeKeeper_" + sb + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "." + ext;
        }

        private async void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning) return;
            if (_result == null || _rows.Count == 0) { ShowToast("没有可导出的数据"); return; }

            var dlg = new SaveFileDialog
            {
                Title = "导出当前视图为 CSV",
                Filter = "CSV 文件 (*.csv)|*.csv|所有文件 (*.*)|*.*",
                DefaultExt = ".csv",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = DefaultExportName("csv")
            };
            if (dlg.ShowDialog(this) != true) return;

            List<RowVM> snapshot = _rows.ToList();
            string file = dlg.FileName;
            SizeUnit unit = _unit;
            try
            {
                await Task.Run(() => Exporter.ExportCsv(file, snapshot, unit));
                ShowToast("已导出 " + FormatUtil.FormatCount(snapshot.Count) + " 行到 " + Path.GetFileName(file), 3000);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出失败：\n" + ex.Message, "TreesizeKeeper", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void ExportJson_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning) return;
            if (_result == null || _rows.Count == 0) { ShowToast("没有可导出的数据"); return; }

            var dlg = new SaveFileDialog
            {
                Title = "导出当前视图为 JSON",
                Filter = "JSON 文件 (*.json)|*.json|所有文件 (*.*)|*.*",
                DefaultExt = ".json",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = DefaultExportName("json")
            };
            if (dlg.ShowDialog(this) != true) return;

            List<RowVM> snapshot = _rows.ToList();
            string file = dlg.FileName;
            SizeUnit unit = _unit;
            ScanResult result = _result;
            try
            {
                await Task.Run(() => Exporter.ExportJson(file, snapshot, unit, result));
                ShowToast("已导出 " + FormatUtil.FormatCount(snapshot.Count) + " 行到 " + Path.GetFileName(file), 3000);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出失败：\n" + ex.Message, "TreesizeKeeper", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CopySummary_Click(object sender, RoutedEventArgs e)
        {
            if (_isScanning) return;
            if (_result == null) { ShowToast("还没有扫描结果"); return; }
            string summary = Exporter.BuildSummary(_result, _unit);
            if (string.IsNullOrEmpty(summary)) { ShowToast("还没有扫描结果"); return; }
            if (TrySetClipboardText(summary)) ShowToast("已复制扫描摘要");
            else ShowToast("复制失败：剪贴板正被其他程序占用", 3000);
        }

        private void Help_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new HelpWindow { Owner = this };
            dlg.ShowDialog();
        }

        private void About_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new AboutWindow { Owner = this };
            dlg.ShowDialog();
        }

        // =====================================================================
        // Toast / drag & drop / keyboard
        // =====================================================================

        private void ShowToast(string text, int durationMs = 2400)
        {
            if (ToastBorder == null) return;
            ToastText.Text = text;
            ToastBorder.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromMilliseconds(durationMs);
            _toastTimer.Start();
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            string[] dropped = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (dropped == null || dropped.Length == 0) return;
            var valid = dropped.Where(p => PathUtil.DirectoryExists(p) || PathUtil.FileExists(p)).ToList();
            if (valid.Count == 0)
            {
                ShowToast("请拖入文件夹或驱动器");
                return;
            }
            _ = StartScanAsync(valid, true);
        }

        private static bool IsTextInputFocused()
        {
            return Keyboard.FocusedElement is TextBoxBase;
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;
            bool inText = IsTextInputFocused();
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;

            if (alt && key == Key.Left) { e.Handled = true; _ = NavigateBackAsync(); return; }
            if (alt && key == Key.Right) { e.Handled = true; _ = NavigateForwardAsync(); return; }

            if (ctrl && key == Key.F)
            {
                e.Handled = true;
                TxtFilter.Focus();
                TxtFilter.SelectAll();
                return;
            }
            if (ctrl && key == Key.O)
            {
                e.Handled = true;
                ChooseFolder_Click(this, null);
                return;
            }
            if (ctrl && key == Key.E)
            {
                e.Handled = true;
                ExportCsv_Click(this, null);
                return;
            }

            if (inText)
            {
                if (key == Key.Escape && ReferenceEquals(Keyboard.FocusedElement, TxtFilter))
                {
                    e.Handled = true;
                    ClearFilterInternal(true);
                    TreeList.Focus();
                }
                return;
            }

            if (key == Key.F5) { e.Handled = true; Rescan_Click(this, null); return; }

            if (key == Key.Escape)
            {
                if (_isScanning) { e.Handled = true; StopScan_Click(this, null); return; }
                if (_filterActive || TxtFilter.Text.Length > 0) { e.Handled = true; ClearFilterInternal(true); return; }
                return;
            }

            if (key == Key.C && ctrl)
            {
                e.Handled = true;
                CopyPath_Click(this, null);
                return;
            }

            if (ResultView.Visibility == Visibility.Visible && _result != null)
            {
                RowVM row = GetSelectedRow();
                if (key == Key.Delete) { e.Handled = true; Delete_Click(this, null); return; }
                if (key == Key.Enter && row != null)
                {
                    e.Handled = true;
                    if (row.Node.HasChildren && !_filterActive) ToggleExpand(row);
                    else if (!row.Node.HasChildren) OpenNode(row.Node);
                    return;
                }
                if (key == Key.Space && row != null)
                {
                    e.Handled = true;
                    if (row.Node.HasChildren && !_filterActive) ToggleExpand(row);
                    return;
                }
                if (key == Key.Right && row != null)
                {
                    e.Handled = true;
                    if (row.Node.HasChildren && !_filterActive)
                    {
                        if (!row.Node.IsExpanded) ToggleExpand(row);
                        else
                        {
                            int idx = _rows.IndexOf(row);
                            if (idx >= 0 && idx + 1 < _rows.Count && _rows[idx + 1].Depth > row.Depth)
                            {
                                TreeList.SelectedItem = _rows[idx + 1];
                                TreeList.ScrollIntoView(_rows[idx + 1]);
                            }
                        }
                    }
                    return;
                }
                if (key == Key.Left && row != null)
                {
                    e.Handled = true;
                    if (!_filterActive && row.Node.HasChildren && row.Node.IsExpanded)
                    {
                        ToggleExpand(row);
                    }
                    else if (row.Node.Parent != null)
                    {
                        for (int i = 0; i < _rows.Count; i++)
                        {
                            if (ReferenceEquals(_rows[i].Node, row.Node.Parent))
                            {
                                TreeList.SelectedItem = _rows[i];
                                TreeList.ScrollIntoView(_rows[i]);
                                break;
                            }
                        }
                    }
                    return;
                }
            }
        }
    }
}
