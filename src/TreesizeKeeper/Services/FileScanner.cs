using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TreesizeKeeper.Models;

namespace TreesizeKeeper.Services
{
    public sealed class ScanProgress
    {
        public long Files;
        public long Folders;
        public long LogicalSize;
        public long AllocatedSize;
        public string CurrentPath;
        public bool IsComplete;
        public double ElapsedSeconds;
    }

    /// <summary>
    /// High-throughput disk scanner. Directories are enumerated with FindFirstFileExW
    /// (basic info + large fetch) and processed by a small pool of workers. Folder totals
    /// are rolled up bottom-up after enumeration, using parent-before-child ordering.
    /// </summary>
    public sealed class FileScanner
    {
        private sealed class DirJob
        {
            public ScanNode Node;
            public string Path;
            public uint ClusterSize;
        }

        private const int ERROR_CANT_ACCESS_FILE = 1920;
        private static readonly IntPtr InvalidHandle = new IntPtr(-1);

        private ScanOptions _options;
        private ExclusionMatcher _matcher;
        private IProgress<ScanProgress> _progress;
        private CancellationToken _ct;
        private BlockingCollection<DirJob> _queue;
        private TaskCompletionSource<bool> _done;
        private ConcurrentQueue<ScanNode> _dirOrder;
        private HashSet<string> _visitedTargets;
        private int _pending;
        private long _files;
        private long _folders;
        private long _logical;
        private long _allocated;
        private long _excluded;
        private long _errors;
        private long _denied;
        private long _lastReportMs;
        private readonly Stopwatch _reportWatch = new Stopwatch();

        public async Task<ScanResult> ScanAsync(
            IEnumerable<string> requestedRawPaths,
            ScanOptions options,
            IProgress<ScanProgress> progress,
            CancellationToken ct)
        {
            DateTime started = DateTime.Now;
            List<string> roots = PathUtil.NormalizeRoots(requestedRawPaths);

            _options = options != null ? options.Clone() : new ScanOptions();
            _matcher = new ExclusionMatcher(_options.Exclusions);
            _progress = progress;
            _ct = ct;
            _dirOrder = new ConcurrentQueue<ScanNode>();
            _visitedTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _queue = new BlockingCollection<DirJob>(new ConcurrentQueue<DirJob>());
            _done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending = 0;
            _files = _folders = _logical = _allocated = _excluded = _errors = _denied = 0;
            _lastReportMs = 0;
            _reportWatch.Restart();

            var volumes = new List<VolumeInfo>();
            var seenVolumes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rootNodes = new List<ScanNode>();
            var rootJobs = new List<DirJob>();

            foreach (string rootPath in roots)
            {
                VolumeInfo vol = VolumeInfo.Query(rootPath);
                if (!string.IsNullOrEmpty(vol.RootPath) && seenVolumes.Add(vol.RootPath)) volumes.Add(vol);

                ScanNode node = CreateRootNode(rootPath);
                rootNodes.Add(node);
                _dirOrder.Enqueue(node);
                _visitedTargets.Add(rootPath.TrimEnd('\\'));
                rootJobs.Add(new DirJob { Node = node, Path = rootPath, ClusterSize = vol.BytesPerCluster });
            }

            bool isVirtual = rootNodes.Count > 1;
            ScanNode root;
            if (isVirtual)
            {
                root = new ScanNode
                {
                    Name = "已选择 " + rootNodes.Count.ToString(CultureInfo.InvariantCulture) + " 个目录",
                    IsVirtual = true,
                    IsDirectory = true,
                    Folders = new List<ScanNode>(),
                    LastModified = DateTime.Now
                };
                foreach (ScanNode n in rootNodes)
                {
                    n.Parent = root;
                    root.Folders.Add(n);
                }
            }
            else
            {
                root = rootNodes[0];
            }

            _pending = rootJobs.Count;
            foreach (DirJob j in rootJobs) _queue.Add(j);

            bool cancelled = false;
            using (ct.Register(() => _done.TrySetCanceled()))
            {
                int workers = Math.Max(2, Math.Min(Environment.ProcessorCount, 8));
                var tasks = new Task[workers];
                for (int i = 0; i < workers; i++)
                {
                    tasks[i] = Task.Run(() => WorkerLoop());
                }

                try
                {
                    await _done.Task.ConfigureAwait(false);
                }
                catch (TaskCanceledException) { cancelled = true; }
                catch (OperationCanceledException) { cancelled = true; }

                try { _queue.CompleteAdding(); } catch { }
                try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { }
            }

            if (ct.IsCancellationRequested) cancelled = true;
            try { _queue.Dispose(); } catch { }

            // Bottom-up roll-up. _dirOrder is strictly parent-before-child because a child
            // is enqueued before its own children can ever be discovered.
            ScanNode[] dirs = _dirOrder.ToArray();
            for (int i = dirs.Length - 1; i >= 0; i--)
            {
                ScanNode n = dirs[i];
                if (n.Parent == null || n.Parent.IsVirtual) continue;
                ScanNode p = n.Parent;
                p.LogicalSize += n.LogicalSize;
                p.AllocatedSize += n.AllocatedSize;
                p.FileCount += n.FileCount;
                p.FolderCount += n.FolderCount + 1;
                if (n.LastModified > p.LastModified) p.LastModified = n.LastModified;
            }

            if (isVirtual)
            {
                root.LogicalSize = 0;
                root.AllocatedSize = 0;
                root.FileCount = 0;
                root.FolderCount = 0;
                root.LastModified = DateTime.MinValue;
                foreach (ScanNode n in rootNodes)
                {
                    root.LogicalSize += n.LogicalSize;
                    root.AllocatedSize += n.AllocatedSize;
                    root.FileCount += n.FileCount;
                    root.FolderCount += n.FolderCount + 1;
                    if (n.LastModified > root.LastModified) root.LastModified = n.LastModified;
                }
            }

            // Build the synthetic "[N 个文件]" groups and compute percentages.
            CultureInfo inv = CultureInfo.InvariantCulture;
            foreach (ScanNode dir in dirs)
            {
                if (dir.Files != null && dir.Files.Count > 0)
                {
                    long groupLogical = 0;
                    long groupAllocated = 0;
                    DateTime groupModified = DateTime.MinValue;
                    var group = new ScanNode
                    {
                        Name = "[" + dir.Files.Count.ToString(inv) + " 个文件]",
                        IsFileGroup = true,
                        IsDirectory = false,
                        Parent = dir,
                        Files = dir.Files,
                        FileCount = dir.Files.Count
                    };
                    foreach (ScanNode f in dir.Files)
                    {
                        groupLogical += f.LogicalSize;
                        groupAllocated += f.AllocatedSize;
                        if (f.LastModified > groupModified) groupModified = f.LastModified;
                        f.Parent = group;
                    }
                    group.LogicalSize = groupLogical;
                    group.AllocatedSize = groupAllocated;
                    group.LastModified = groupModified;
                    dir.FileGroup = group;
                    group.PercentOfParent = dir.LogicalSize > 0 ? groupLogical * 100.0 / dir.LogicalSize : 0;
                    foreach (ScanNode f in dir.Files)
                    {
                        f.PercentOfParent = groupLogical > 0 ? f.LogicalSize * 100.0 / groupLogical : 0;
                    }
                }

                if (dir.Parent != null)
                {
                    dir.PercentOfParent = dir.Parent.LogicalSize > 0
                        ? dir.LogicalSize * 100.0 / dir.Parent.LogicalSize
                        : 0;
                }
                else
                {
                    dir.PercentOfParent = 100;
                }
            }
            root.PercentOfParent = 100;

            _reportWatch.Stop();

            var result = new ScanResult
            {
                Root = root,
                RequestedPaths = roots,
                Volumes = volumes,
                Duration = _reportWatch.Elapsed,
                StartTime = started,
                EndTime = DateTime.Now,
                Cancelled = cancelled,
                ErrorCount = Interlocked.Read(ref _errors),
                AccessDeniedCount = Interlocked.Read(ref _denied),
                ExcludedCount = Interlocked.Read(ref _excluded)
            };

            Report(progress, new ScanProgress
            {
                Files = root.FileCount,
                Folders = root.FolderCount,
                LogicalSize = root.LogicalSize,
                AllocatedSize = root.AllocatedSize,
                CurrentPath = string.Empty,
                IsComplete = true,
                ElapsedSeconds = _reportWatch.Elapsed.TotalSeconds
            });

            return result;
        }

        private void WorkerLoop()
        {
            CancellationToken ct = _ct;
            while (!ct.IsCancellationRequested)
            {
                DirJob job;
                try
                {
                    if (!_queue.TryTake(out job, 40, ct))
                    {
                        if (Volatile.Read(ref _pending) == 0) break;
                        continue;
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (InvalidOperationException) { break; }

                List<DirJob> children = null;
                try
                {
                    children = ScanSingleDirectory(job);
                }
                catch (OperationCanceledException)
                {
                    // Cancellation is observed by the coordinator; partial totals were saved in finally.
                }
                catch (Exception)
                {
                    Interlocked.Increment(ref _errors);
                }

                if (children != null && !ct.IsCancellationRequested)
                {
                    for (int i = 0; i < children.Count; i++)
                    {
                        DirJob child = children[i];
                        Interlocked.Increment(ref _pending);
                        try
                        {
                            _queue.Add(child, ct);
                        }
                        catch (OperationCanceledException) { Interlocked.Decrement(ref _pending); }
                        catch (InvalidOperationException) { Interlocked.Decrement(ref _pending); }
                    }
                }

                if (ct.IsCancellationRequested) break;

                if (Interlocked.Decrement(ref _pending) == 0)
                {
                    _done.TrySetResult(true);
                    break;
                }
            }
        }

        private List<DirJob> ScanSingleDirectory(DirJob job)
        {
            ScanNode node = job.Node;
            string dirPath = job.Path;
            uint cluster = job.ClusterSize > 0 ? job.ClusterSize : 4096;
            CancellationToken ct = _ct;

            string pattern = PathUtil.ToExtendedPath(dirPath);
            pattern = pattern.EndsWith("\\", StringComparison.Ordinal) ? pattern + "*" : pattern + "\\*";

            NativeMethods.WIN32_FIND_DATAW data;
            IntPtr handle = NativeMethods.FindFirstFileExW(
                pattern, NativeMethods.FindExInfoBasic, out data,
                NativeMethods.FindExSearchNameMatch, IntPtr.Zero, NativeMethods.FindFirstExLargeFetch);

            if (handle == InvalidHandle || handle == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                if (err == NativeMethods.ERROR_INVALID_PARAMETER)
                {
                    handle = NativeMethods.FindFirstFileW(pattern, out data);
                    err = handle == InvalidHandle || handle == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
                }
                if (handle == InvalidHandle || handle == IntPtr.Zero)
                {
                    if (err == NativeMethods.ERROR_ACCESS_DENIED || err == ERROR_CANT_ACCESS_FILE)
                    {
                        node.AccessDenied = true;
                        Interlocked.Increment(ref _denied);
                    }
                    else if (err != NativeMethods.ERROR_FILE_NOT_FOUND && err != NativeMethods.ERROR_NO_MORE_FILES)
                    {
                        Interlocked.Increment(ref _errors);
                    }
                    return null;
                }
            }

            long localLogical = 0;
            long localAllocated = 0;
            long localFiles = 0;
            long localFolders = 0;
            long localExcluded = 0;
            List<DirJob> childJobs = null;
            List<ScanNode> folders = node.Folders;
            List<ScanNode> files = null;
            int entries = 0;
            IntPtr h = handle;

            try
            {
                while (true)
                {
                    if ((entries & 255) == 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        ReportProgress(dirPath, false);
                    }
                    entries++;

                    uint attr = data.dwFileAttributes;
                    string name = NativeMethods.GetFindFileName(ref data);
                    if (name != "." && name != "..")
                    {
                        bool isDir = (attr & NativeMethods.FILE_ATTRIBUTE_DIRECTORY) != 0;
                        bool excludedByAttribute =
                            ((attr & NativeMethods.FILE_ATTRIBUTE_HIDDEN) != 0 && !_options.IncludeHidden) ||
                            ((attr & NativeMethods.FILE_ATTRIBUTE_SYSTEM) != 0 && !_options.IncludeSystem);

                        if (excludedByAttribute)
                        {
                            localExcluded++;
                        }
                        else
                        {
                            string childPath = PathUtil.JoinPath(dirPath, name);
                            if (_matcher.IsExcluded(name, childPath))
                            {
                                localExcluded++;
                            }
                            else if (isDir)
                            {
                                bool reparse = (attr & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0;
                                bool follow = !reparse;
                                if (reparse && _options.FollowReparsePoints)
                                {
                                    follow = TryClaimReparseTarget(childPath);
                                }

                                var child = new ScanNode
                                {
                                    Name = name,
                                    Parent = node,
                                    IsDirectory = true,
                                    IsReparsePoint = reparse,
                                    IsFollowedReparse = reparse && follow,
                                    LastModified = NativeMethods.FileTimeToDateTime(data.ftLastWriteTime),
                                    Folders = new List<ScanNode>()
                                };
                                if (folders == null)
                                {
                                    folders = new List<ScanNode>();
                                    node.Folders = folders;
                                }
                                folders.Add(child);
                                _dirOrder.Enqueue(child);
                                localFolders++;

                                if (follow)
                                {
                                    if (childJobs == null) childJobs = new List<DirJob>();
                                    childJobs.Add(new DirJob { Node = child, Path = childPath, ClusterSize = cluster });
                                }
                            }
                            else
                            {
                                long size = ((long)data.nFileSizeHigh << 32) | data.nFileSizeLow;
                                long rawAllocated = size;
                                if ((attr & (NativeMethods.FILE_ATTRIBUTE_SPARSE_FILE |
                                             NativeMethods.FILE_ATTRIBUTE_COMPRESSED |
                                             NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT)) != 0)
                                {
                                    rawAllocated = GetCompressedSize(childPath, size);
                                }
                                long allocated = RoundUp(rawAllocated, cluster);

                                var file = new ScanNode
                                {
                                    Name = name,
                                    Parent = node,
                                    IsDirectory = false,
                                    IsReparsePoint = (attr & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0,
                                    LogicalSize = size,
                                    AllocatedSize = allocated,
                                    FileCount = 1,
                                    LastModified = NativeMethods.FileTimeToDateTime(data.ftLastWriteTime)
                                };
                                if (files == null) files = new List<ScanNode>(8);
                                files.Add(file);
                                localLogical += size;
                                localAllocated += allocated;
                                localFiles++;
                            }
                        }
                    }

                    if (!NativeMethods.FindNextFileW(h, out data)) break;
                }
            }
            finally
            {
                NativeMethods.FindClose(h);
                node.Files = files;
                node.LogicalSize += localLogical;
                node.AllocatedSize += localAllocated;
                node.FileCount += localFiles;
                if (localLogical != 0) Interlocked.Add(ref _logical, localLogical);
                if (localAllocated != 0) Interlocked.Add(ref _allocated, localAllocated);
                if (localFiles != 0) Interlocked.Add(ref _files, localFiles);
                if (localFolders != 0) Interlocked.Add(ref _folders, localFolders);
                if (localExcluded != 0) Interlocked.Add(ref _excluded, localExcluded);
            }

            return childJobs;
        }

        private ScanNode CreateRootNode(string rootPath)
        {
            var node = new ScanNode
            {
                Name = PathUtil.GetDisplayName(rootPath),
                ExplicitPath = rootPath,
                IsDirectory = true,
                IsDriveRoot = PathUtil.IsRootPath(rootPath),
                Folders = new List<ScanNode>()
            };
            NativeMethods.WIN32_FILE_ATTRIBUTE_DATA ad;
            if (NativeMethods.GetFileAttributesExW(PathUtil.ToExtendedPath(rootPath), 0, out ad))
            {
                node.LastModified = NativeMethods.FileTimeToDateTime(ad.ftLastWriteTime);
                node.IsReparsePoint = (ad.dwFileAttributes & NativeMethods.FILE_ATTRIBUTE_REPARSE_POINT) != 0;
            }
            return node;
        }

        private static long RoundUp(long size, uint cluster)
        {
            if (size <= 0) return 0;
            long c = cluster > 0 ? cluster : 4096;
            long remainder = size % c;
            if (remainder == 0) return size;
            long add = c - remainder;
            if (size > long.MaxValue - add) return size;
            return size + add;
        }

        private static long GetCompressedSize(string childPath, long fallback)
        {
            uint high;
            uint low = NativeMethods.GetCompressedFileSizeW(PathUtil.ToExtendedPath(childPath), out high);
            if (low == 0xFFFFFFFF && Marshal.GetLastWin32Error() != 0) return fallback;
            long value = ((long)high << 32) | low;
            return value >= 0 ? value : fallback;
        }

        private bool TryClaimReparseTarget(string path)
        {
            string target = ResolveFinalDirectoryPath(path);
            if (target == null) return false;
            lock (_visitedTargets)
            {
                return _visitedTargets.Add(target);
            }
        }

        /// <summary>Resolves the real path of a directory (used only for reparse targets).</summary>
        private static string ResolveFinalDirectoryPath(string path)
        {
            IntPtr handle = NativeMethods.CreateFileW(
                PathUtil.ToExtendedPath(path),
                0,
                NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE | NativeMethods.FILE_SHARE_DELETE,
                IntPtr.Zero,
                NativeMethods.OPEN_EXISTING,
                NativeMethods.FILE_FLAG_BACKUP_SEMANTICS,
                IntPtr.Zero);
            if (handle == InvalidHandle || handle == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(2048);
                uint len = NativeMethods.GetFinalPathNameByHandleW(handle, sb, (uint)sb.Capacity,
                    NativeMethods.FILE_NAME_NORMALIZED | NativeMethods.VOLUME_NAME_DOS);
                if (len == 0) return null;
                if (len >= sb.Capacity)
                {
                    sb = new StringBuilder((int)len + 2);
                    len = NativeMethods.GetFinalPathNameByHandleW(handle, sb, (uint)sb.Capacity,
                        NativeMethods.FILE_NAME_NORMALIZED | NativeMethods.VOLUME_NAME_DOS);
                    if (len == 0) return null;
                }
                string resolved = PathUtil.StripExtendedPrefix(sb.ToString());
                return resolved.TrimEnd('\\');
            }
            catch
            {
                return null;
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        private void ReportProgress(string currentPath, bool force)
        {
            long now = _reportWatch.ElapsedMilliseconds;
            if (!force && now - Interlocked.Read(ref _lastReportMs) < 120) return;
            Interlocked.Exchange(ref _lastReportMs, now);
            var p = _progress;
            if (p == null) return;
            p.Report(new ScanProgress
            {
                Files = Interlocked.Read(ref _files),
                Folders = Interlocked.Read(ref _folders),
                LogicalSize = Interlocked.Read(ref _logical),
                AllocatedSize = Interlocked.Read(ref _allocated),
                CurrentPath = currentPath,
                IsComplete = false,
                ElapsedSeconds = _reportWatch.Elapsed.TotalSeconds
            });
        }

        private static void Report(IProgress<ScanProgress> progress, ScanProgress value)
        {
            if (progress != null) progress.Report(value);
        }
    }
}
