using System;
using System.IO;
using System.Text;

namespace TreesizeKeeper.Services
{
    public sealed class VolumeInfo
    {
        public string RootPath;
        public string Label;
        public string FileSystem;
        public ulong TotalBytes;
        public ulong FreeBytes;
        public ulong AvailableBytes;
        public uint BytesPerCluster;

        public double UsedPercent
        {
            get
            {
                if (TotalBytes == 0) return 0;
                ulong used = TotalBytes > FreeBytes ? TotalBytes - FreeBytes : 0;
                return Math.Min(100.0, used * 100.0 / TotalBytes);
            }
        }

        public long UsedBytes
        {
            get { return TotalBytes > FreeBytes ? (long)(TotalBytes - FreeBytes) : 0; }
        }

        public static string GetVolumeRoot(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return string.Empty;
            try
            {
                string full = Path.GetFullPath(fullPath);
                if (full.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    // UNC volume root: \\server\share\
                    string rest = full.Substring(2);
                    string[] parts = rest.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2) return @"\\" + parts[0] + "\\" + parts[1] + "\\";
                    return full;
                }
                string root = Path.GetPathRoot(full);
                if (!string.IsNullOrEmpty(root) && !root.EndsWith("\\", StringComparison.Ordinal)) root += "\\";
                return root;
            }
            catch
            {
                return string.Empty;
            }
        }

        public static VolumeInfo Query(string path)
        {
            var info = new VolumeInfo
            {
                RootPath = GetVolumeRoot(path),
                BytesPerCluster = 4096
            };

            try
            {
                ulong freeAvail, total, totalFree;
                string queryPath = string.IsNullOrEmpty(info.RootPath) ? path : info.RootPath;
                if (NativeMethods.GetDiskFreeSpaceExW(queryPath, out freeAvail, out total, out totalFree))
                {
                    info.AvailableBytes = freeAvail;
                    info.TotalBytes = total;
                    info.FreeBytes = totalFree;
                }
            }
            catch { }

            try
            {
                uint sectors, bytesPerSector, freeClusters, totalClusters;
                if (!string.IsNullOrEmpty(info.RootPath) &&
                    NativeMethods.GetDiskFreeSpaceW(info.RootPath, out sectors, out bytesPerSector, out freeClusters, out totalClusters))
                {
                    long cluster = (long)sectors * bytesPerSector;
                    if (cluster > 0 && cluster <= 16L * 1024 * 1024) info.BytesPerCluster = (uint)cluster;
                }
            }
            catch { }

            try
            {
                var label = new StringBuilder(261);
                var fs = new StringBuilder(261);
                uint serial, maxComp, flags;
                if (!string.IsNullOrEmpty(info.RootPath) &&
                    NativeMethods.GetVolumeInformationW(info.RootPath, label, (uint)label.Capacity, out serial, out maxComp, out flags, fs, (uint)fs.Capacity))
                {
                    info.Label = label.ToString().Trim();
                    info.FileSystem = fs.ToString().Trim();
                }
            }
            catch { }

            if (string.IsNullOrEmpty(info.FileSystem))
            {
                try
                {
                    var di = new DriveInfo(Path.GetPathRoot(path));
                    info.FileSystem = di.DriveFormat ?? string.Empty;
                }
                catch { }
            }

            return info;
        }

        public string ClusterDescription
        {
            get
            {
                string cluster = FormatUtil.FormatCount(BytesPerCluster) + " 字节/簇";
                return string.IsNullOrEmpty(FileSystem) ? cluster : cluster + " (" + FileSystem + ")";
            }
        }
    }
}
