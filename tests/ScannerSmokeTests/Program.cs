using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TreesizeKeeper.Models;
using TreesizeKeeper.Services;

namespace ScannerSmokeTests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static void Check(bool condition, string name, string detail = null)
        {
            if (condition)
            {
                _passed++;
                Console.WriteLine("  PASS  " + name);
            }
            else
            {
                _failed++;
                Console.WriteLine("  FAIL  " + name + (detail != null ? "  [" + detail + "]" : ""));
            }
        }

        private static int ComputeFsTotals(string root, out long bytes, out long files, out long dirs, out long clustersBytes)
        {
            bytes = 0; files = 0; dirs = 0; clustersBytes = 0;
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                foreach (string f in Directory.EnumerateFiles(dir))
                {
                    long len = new FileInfo(f).Length;
                    bytes += len;
                    files++;
                }
                foreach (string d in Directory.EnumerateDirectories(dir))
                {
                    dirs++;
                    stack.Push(d);
                }
            }
            return 0;
        }

        private static void ValidateTree(ScanNode node, string label)
        {
            long sumLogical = 0, sumAlloc = 0, sumFiles = 0, sumFolders = 0;
            if (node.IsDirectory)
            {
                if (node.Folders != null)
                {
                    foreach (ScanNode c in node.Folders)
                    {
                        ValidateTree(c, label);
                        sumLogical += c.LogicalSize;
                        sumAlloc += c.AllocatedSize;
                        sumFiles += c.FileCount;
                        sumFolders += c.FolderCount + 1;
                    }
                }
                if (node.FileGroup != null)
                {
                    ScanNode g = node.FileGroup;
                    ValidateTree(g, label);
                    sumLogical += g.LogicalSize;
                    sumAlloc += g.AllocatedSize;
                    sumFiles += g.FileCount;
                    if (g.LogicalSize != node.Files.Sum(f => f.LogicalSize)) Check(false, label + ": file group size mismatch at " + node.FullPath);
                    if (Math.Abs(g.PercentOfParent - (node.LogicalSize > 0 ? g.LogicalSize * 100.0 / node.LogicalSize : 0)) > 0.001) Check(false, label + ": group percent mismatch");
                    foreach (ScanNode f in g.Files)
                    {
                        if (f.Parent != g) Check(false, label + ": file parent is not group");
                        if (f.PercentOfParent < 0 || f.PercentOfParent > 100.001) Check(false, label + ": file percent out of range");
                    }
                }
            }
            else if (node.IsFileGroup)
            {
                foreach (ScanNode f in node.Files)
                {
                    sumLogical += f.LogicalSize;
                    sumAlloc += f.AllocatedSize;
                    sumFiles += f.FileCount;
                }
            }
            else
            {
                sumLogical = node.LogicalSize;
                sumAlloc = node.AllocatedSize;
                sumFiles = node.FileCount;
            }

            if (node.IsDirectory || node.IsFileGroup)
            {
                if (sumLogical != node.LogicalSize) Check(false, label + ": logical mismatch at " + node.FullPath + " (" + sumLogical + " vs " + node.LogicalSize + ")");
                if (sumAlloc != node.AllocatedSize) Check(false, label + ": allocated mismatch at " + node.FullPath + " (" + sumAlloc + " vs " + node.AllocatedSize + ")");
                if (sumFiles != node.FileCount) Check(false, label + ": file count mismatch at " + node.FullPath + " (" + sumFiles + " vs " + node.FileCount + ")");
                if (node.IsDirectory && sumFolders != node.FolderCount) Check(false, label + ": folder count mismatch at " + node.FullPath + " (" + sumFolders + " vs " + node.FolderCount + ")");
            }
        }

        private static TreeSortState sort2Root(ScanResult result)
        {
            var s = new TreeSortState();
            s.Set(SortField.Allocated, true);
            return s;
        }

        private static ScanNode Find(ScanNode dir, string name)
        {
            if (dir.Folders == null) return null;
            return dir.Folders.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        [STAThread]
        private static async Task<int> Main(string[] args)
        {
            string root = args.Length > 0 ? args[0] : @"D:\code\temp2\ts_testdata";
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.WriteLine("Scanning test tree: " + root);
            if (!Directory.Exists(root))
            {
                Console.WriteLine("Test data directory not found: " + root);
                return 2;
            }

            long fsBytes, fsFiles, fsDirs, unused;
            ComputeFsTotals(root, out fsBytes, out fsFiles, out fsDirs, out unused);
            var scanner = new FileScanner();

            Console.WriteLine("[1] Full scan");
            ScanResult full = await scanner.ScanAsync(new[] { root }, new ScanOptions(), null, CancellationToken.None);
            Check(!full.Cancelled, "scan completes");
            Check(full.Root.IsDirectory && !full.Root.IsVirtual, "single root is a real directory");
            Check(full.TotalLogical == fsBytes, "logical bytes equal filesystem", full.TotalLogical + " vs " + fsBytes);
            Check(full.TotalFiles == fsFiles, "file count equals filesystem", full.TotalFiles + " vs " + fsFiles);
            Check(full.TotalFolders == fsDirs, "folder count equals filesystem", full.TotalFolders + " vs " + fsDirs);
            Check(full.TotalAllocated >= full.TotalLogical, "allocated >= logical");
            Check(full.TotalAllocated % 4096 == 0 || full.Root.AccessDenied, "allocated is cluster aligned");
            Check(Math.Abs(full.Root.PercentOfParent - 100) < 1e-9, "root percent is 100");
            ValidateTree(full.Root, "full");

            ScanNode projects = Find(full.Root, "projects");
            Check(projects != null, "projects folder exists");
            if (projects != null)
            {
                Check(Math.Abs(projects.PercentOfParent - projects.LogicalSize * 100.0 / full.Root.LogicalSize) < 1e-6, "projects percent of parent");
                ValidateTree(projects, "projects");
            }
            Check(full.Root.FileGroup != null && full.Root.FileGroup.FileCount == 72, "root direct files grouped as [72 个文件]", full.Root.FileGroup != null ? full.Root.FileGroup.Name : "null");
            Check(full.Root.FileGroup != null && full.Root.FileGroup.Name == "[72 个文件]", "file group display name");
            Check(full.Volumes.Count == 1 && full.Volumes[0].BytesPerCluster == 4096, "cluster size is 4096");

            Console.WriteLine("[2] Exclusions");
            var exOpts = new ScanOptions { Exclusions = new List<string> { "node_modules", "*.tmp" } };
            ScanResult ex = await scanner.ScanAsync(new[] { root }, exOpts, null, CancellationToken.None);
            Check(ex.TotalFiles == fsFiles - 3, "excluded node_modules (2 files) + build.tmp", ex.TotalFiles + " vs " + (fsFiles - 3));
            Check(ex.ExcludedCount == 2, "excluded counter counts skipped dir and skipped build.tmp", ex.ExcludedCount.ToString());
            Check(Find(ex.Root, "cache") != null && Find(Find(ex.Root, "cache"), "node_modules") == null, "node_modules skipped");
            Check(ex.TotalLogical == fsBytes - 3 * 1024 * 1024 - 600 * 1024, "logical bytes reflect exclusions", ex.TotalLogical + "");
            ValidateTree(ex.Root, "exclusions");
            var matcher = new ExclusionMatcher(new[] { "Windows\\WinSxS", "D:\\Temp\\build", "*.log" });
            Check(matcher.IsExcluded("WinSxS", @"C:\Windows\WinSxS"), "relative path rule matches");
            Check(matcher.IsExcluded("build", @"D:\Temp\build"), "rooted path rule matches dir");
            Check(matcher.IsExcluded("a.log", @"D:\Temp\a.log"), "wildcard file rule matches");
            Check(!matcher.IsExcluded("readme.log.md", @"D:\Temp\readme.log.md"), "wildcard file rule does not overmatch");
            Check(!matcher.IsExcluded("myWinSxS", @"D:\myWinSxS"), "relative path rule respects separators");

            Console.WriteLine("[3] Hidden files");
            var hidOpts = new ScanOptions { IncludeHidden = false };
            ScanResult hid = await scanner.ScanAsync(new[] { root }, hidOpts, null, CancellationToken.None);
            Check(hid.TotalFiles == fsFiles - 2, "hidden file and hidden directory contents excluded", hid.TotalFiles + " vs " + (fsFiles - 2));
            Check(Find(hid.Root, ".hidden") == null, ".hidden folder skipped");
            Check(Find(hid.Root, "projects") != null, "normal folder still present");
            ValidateTree(hid.Root, "hidden");

            Console.WriteLine("[4] Multiple roots / normalization");
            List<string> normalized = PathUtil.NormalizeRoots(new[] { root, Path.Combine(root, "projects") });
            Check(normalized.Count == 1 && string.Equals(normalized[0], root, StringComparison.OrdinalIgnoreCase), "nested root merged");
            ScanResult multi = await scanner.ScanAsync(new[] { Path.Combine(root, "projects"), Path.Combine(root, "media") }, new ScanOptions(), null, CancellationToken.None);
            Check(multi.Root.IsVirtual && multi.Root.Folders.Count == 2, "virtual root with two children");
            long expectMulti = Directory.EnumerateFiles(Path.Combine(root, "projects"), "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length)
                               + Directory.EnumerateFiles(Path.Combine(root, "media"), "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            Check(multi.TotalLogical == expectMulti, "multi-root logical sum", multi.TotalLogical + " vs " + expectMulti);
            Check(Math.Abs(multi.Root.Folders.Sum(f => f.PercentOfParent) - 100) < 0.01, "virtual children percentages sum to 100");
            ValidateTree(multi.Root, "multi");

            Console.WriteLine("[5] Cancellation");
            var cts = new CancellationTokenSource();
            cts.Cancel();
            ScanResult cancelled = await scanner.ScanAsync(new[] { root }, new ScanOptions(), null, cts.Token);
            Check(cancelled.Cancelled, "pre-cancelled scan marked as cancelled");
            Check(cancelled.Root != null, "cancelled scan still yields a root");

            Console.WriteLine("[6] Formatting");
            Check(FormatUtil.FormatSize(0, SizeUnit.Auto) == "0 B", "0 B format", FormatUtil.FormatSize(0, SizeUnit.Auto));
            Check(FormatUtil.FormatSize(1024, SizeUnit.Auto) == "1.0 KB", "1 KB auto format", FormatUtil.FormatSize(1024, SizeUnit.Auto));
            Check(FormatUtil.FormatSize(1536, SizeUnit.Auto) == "1.5 KB", "1.5 KB auto format", FormatUtil.FormatSize(1536, SizeUnit.Auto));
            Check(FormatUtil.FormatSize(3L * 1024 * 1024, SizeUnit.GB) == "0.0 GB", "fixed GB format", FormatUtil.FormatSize(3L * 1024 * 1024, SizeUnit.GB));
            Check(FormatUtil.FormatPercent(19.74) == "19.7 %", "percent format", FormatUtil.FormatPercent(19.74));
            Check(FormatUtil.FormatCount(6155570) == "6,155,570", "count format", FormatUtil.FormatCount(6155570));

            Console.WriteLine("[7] JSON helpers");
            string tricky = "a\"b\\c\n\t中文\u0001";
            string quoted = JsonUtil.Quote(tricky);
            var round = JsonUtil.Parse("{\"v\": " + quoted + ", \"n\": 12.5, \"b\": true, \"arr\": [\"x\", \"y\"]}") as Dictionary<string, object>;
            Check(round != null && (string)round["v"] == tricky, "json quote/parse roundtrip");
            Check(round != null && Math.Abs((double)round["n"] - 12.5) < 1e-9, "json number parse");
            Check(round != null && (bool)round["b"], "json bool parse");
            Check(round != null && ((List<object>)round["arr"]).Count == 2, "json array parse");

            Console.WriteLine("[8] Sort state");
            var sort = new TreeSortState();
            ScanNode a = new ScanNode { Name = "b", LogicalSize = 10, AllocatedSize = 20 };
            ScanNode b = new ScanNode { Name = "a", LogicalSize = 10, AllocatedSize = 10 };
            sort.Set(SortField.Allocated, true);
            Check(sort.Compare(a, b) < 0, "allocated descending sorts larger first");
            sort.Set(SortField.Name, false);
            Check(sort.Compare(a, b) > 0, "name ascending sorts alphabetically");
            Check(sort.Compare(a, a) == 0, "equal compare is zero");

            Console.WriteLine("[9] Export (CSV / JSON)");
            var rows = new List<RowVM> { new RowVM(full.Root, 0, SizeUnit.Auto) };
            ScanNode rootChild = full.Root.GetOrderedChildren(sort2Root(full)).FirstOrDefault();
            if (rootChild != null) rows.Add(new RowVM(rootChild, 1, SizeUnit.Auto));
            string csvPath = Path.Combine(Path.GetTempPath(), "ts_smoke_export.csv");
            string jsonPath = Path.Combine(Path.GetTempPath(), "ts_smoke_export.json");
            Exporter.ExportCsv(csvPath, rows, SizeUnit.Auto);
            string[] csvLines = File.ReadAllLines(csvPath, System.Text.Encoding.UTF8);
            Check(File.Exists(csvPath) && csvLines.Length == rows.Count + 1, "csv row count", csvLines.Length + " vs " + (rows.Count + 1));
            Check(csvLines.Length > 1 && csvLines[0].StartsWith("类型,名称,完整路径,大小"), "csv header");
            Check(csvLines.Length > 1 && csvLines[1].Contains("ts_testdata"), "csv contains root name");
            Exporter.ExportJson(jsonPath, rows, SizeUnit.Auto, full);
            var parsedJson = JsonUtil.Parse(File.ReadAllText(jsonPath, System.Text.Encoding.UTF8)) as Dictionary<string, object>;
            Check(parsedJson != null, "json export parses");
            Check(parsedJson != null && parsedJson.ContainsKey("rows") && ((List<object>)parsedJson["rows"]).Count == rows.Count, "json rows count");
            Check(parsedJson != null && Convert.ToInt64(parsedJson["totalLogicalBytes"]) == full.TotalLogical, "json totals match");
            string summary = Exporter.BuildSummary(full, SizeUnit.Auto);
            Check(summary.Contains("TreesizeKeeper") && summary.Contains("文件: " + FormatUtil.FormatCount(full.TotalFiles)), "text summary");
            try { File.Delete(csvPath); } catch { }
            try { File.Delete(jsonPath); } catch { }

            Console.WriteLine();
            Console.WriteLine("Passed: " + _passed + ", Failed: " + _failed);
            return _failed == 0 ? 0 : 1;
        }
    }
}
