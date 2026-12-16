using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using TreesizeKeeper.Models;

namespace TreesizeKeeper.Services
{
    public static class Exporter
    {
        public static string GetNodeTypeName(ScanNode node)
        {
            if (node.IsVirtual) return "多目录汇总";
            if (node.IsFileGroup) return "文件分组";
            if (node.IsDirectory) return "文件夹";
            return "文件";
        }

        public static void ExportCsv(string filePath, IList<RowVM> rows, SizeUnit unit)
        {
            var utf8Bom = new UTF8Encoding(true);
            using (var writer = new StreamWriter(filePath, false, utf8Bom))
            {
                writer.WriteLine("类型,名称,完整路径,大小,大小(字节),已分配,已分配(字节),文件数,文件夹数,占上一层(%),上次修改,层级");
                if (rows != null)
                {
                    for (int i = 0; i < rows.Count; i++)
                    {
                        RowVM row = rows[i];
                        ScanNode n = row.Node;
                        var line = new StringBuilder(256);
                        line.Append(Csv(GetNodeTypeName(n))).Append(',');
                        line.Append(Csv(n.Name)).Append(',');
                        line.Append(Csv(n.FullPath)).Append(',');
                        line.Append(Csv(FormatUtil.FormatSize(n.LogicalSize, unit))).Append(',');
                        line.Append(n.LogicalSize.ToString(CultureInfo.InvariantCulture)).Append(',');
                        line.Append(Csv(FormatUtil.FormatSize(n.AllocatedSize, unit))).Append(',');
                        line.Append(n.AllocatedSize.ToString(CultureInfo.InvariantCulture)).Append(',');
                        line.Append(n.FileCount.ToString(CultureInfo.InvariantCulture)).Append(',');
                        line.Append(n.FolderCount.ToString(CultureInfo.InvariantCulture)).Append(',');
                        line.Append(n.PercentOfParent.ToString("0.0", CultureInfo.InvariantCulture)).Append(',');
                        line.Append(Csv(n.LastModified.Year > 1900 ? n.LastModified.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : "")).Append(',');
                        line.Append(row.Depth.ToString(CultureInfo.InvariantCulture));
                        writer.WriteLine(line.ToString());
                    }
                }
            }
        }

        public static void ExportJson(string filePath, IList<RowVM> rows, SizeUnit unit, ScanResult result)
        {
            using (var writer = new StreamWriter(filePath, false, new UTF8Encoding(false)))
            {
                writer.WriteLine("{");
                writer.WriteLine("  \"generator\": \"TreesizeKeeper 1.2.0\",");
                writer.WriteLine("  \"generatedAt\": " + Json(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)) + ",");
                writer.WriteLine("  \"unit\": " + Json(unit.ToString()) + ",");
                if (result != null)
                {
                    writer.WriteLine("  \"roots\": [" + string.Join(", ", result.RequestedPaths.ConvertAll(p => Json(p)).ToArray()) + "],");
                    writer.WriteLine("  \"totalLogicalBytes\": " + result.TotalLogical.ToString(CultureInfo.InvariantCulture) + ",");
                    writer.WriteLine("  \"totalAllocatedBytes\": " + result.TotalAllocated.ToString(CultureInfo.InvariantCulture) + ",");
                    writer.WriteLine("  \"totalFiles\": " + result.TotalFiles.ToString(CultureInfo.InvariantCulture) + ",");
                    writer.WriteLine("  \"totalFolders\": " + result.TotalFolders.ToString(CultureInfo.InvariantCulture) + ",");
                }
                writer.WriteLine("  \"rows\": [");
                if (rows != null)
                {
                    for (int i = 0; i < rows.Count; i++)
                    {
                        RowVM row = rows[i];
                        ScanNode n = row.Node;
                        var sb = new StringBuilder(256);
                        sb.Append("    {");
                        sb.Append("\"type\":").Append(Json(GetNodeTypeName(n))).Append(',');
                        sb.Append("\"name\":").Append(Json(n.Name)).Append(',');
                        sb.Append("\"path\":").Append(Json(n.FullPath)).Append(',');
                        sb.Append("\"depth\":").Append(row.Depth.ToString(CultureInfo.InvariantCulture)).Append(',');
                        sb.Append("\"logicalBytes\":").Append(n.LogicalSize.ToString(CultureInfo.InvariantCulture)).Append(',');
                        sb.Append("\"logicalText\":").Append(Json(FormatUtil.FormatSize(n.LogicalSize, unit))).Append(',');
                        sb.Append("\"allocatedBytes\":").Append(n.AllocatedSize.ToString(CultureInfo.InvariantCulture)).Append(',');
                        sb.Append("\"allocatedText\":").Append(Json(FormatUtil.FormatSize(n.AllocatedSize, unit))).Append(',');
                        sb.Append("\"files\":").Append(n.FileCount.ToString(CultureInfo.InvariantCulture)).Append(',');
                        sb.Append("\"folders\":").Append(n.FolderCount.ToString(CultureInfo.InvariantCulture)).Append(',');
                        sb.Append("\"percentOfParent\":").Append(n.PercentOfParent.ToString("0.0###", CultureInfo.InvariantCulture)).Append(',');
                        sb.Append("\"modified\":").Append(Json(n.LastModified.Year > 1900 ? n.LastModified.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : string.Empty));
                        sb.Append('}');
                        if (i < rows.Count - 1) sb.Append(',');
                        writer.WriteLine(sb.ToString());
                    }
                }
                writer.WriteLine("  ]");
                writer.WriteLine("}");
            }
        }

        public static string BuildSummary(ScanResult result, SizeUnit unit)
        {
            if (result == null || result.Root == null) return string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine("TreesizeKeeper — 扫描摘要");
            sb.AppendLine("根路径: " + string.Join("; ", result.RequestedPaths.ToArray()));
            sb.AppendLine("总大小: " + FormatUtil.FormatSize(result.Root.LogicalSize, SizeUnit.Auto)
                          + " (" + FormatUtil.FormatExactBytes(result.Root.LogicalSize) + ")");
            sb.AppendLine("已分配: " + FormatUtil.FormatSize(result.Root.AllocatedSize, SizeUnit.Auto)
                          + " (" + FormatUtil.FormatExactBytes(result.Root.AllocatedSize) + ")");
            sb.AppendLine("文件: " + FormatUtil.FormatCount(result.TotalFiles));
            sb.AppendLine("文件夹: " + FormatUtil.FormatCount(result.TotalFolders));
            ulong total = 0, free = 0;
            foreach (VolumeInfo v in result.Volumes)
            {
                total += v.TotalBytes;
                free += v.FreeBytes;
            }
            if (total > 0)
            {
                sb.AppendLine("卷可用空间: " + FormatUtil.FormatFree((long)free) + " (共 " + FormatUtil.FormatCapacity((long)total) + ")");
            }
            sb.AppendLine("扫描用时: " + FormatUtil.FormatDuration(result.Duration) + (result.Cancelled ? " (已停止，部分结果)" : ""));
            sb.AppendLine("已排除: " + FormatUtil.FormatCount(result.ExcludedCount) + " 项");
            if (result.AccessDeniedCount > 0 || result.ErrorCount > 0)
            {
                sb.AppendLine("跳过: " + FormatUtil.FormatCount(result.AccessDeniedCount + result.ErrorCount) + " 项 (无权限/错误)");
            }
            return sb.ToString();
        }

        private static string Csv(string value)
        {
            if (value == null) return string.Empty;
            bool needsQuotes = value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0;
            if (!needsQuotes) return value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private static string Json(string value)
        {
            return JsonUtil.Quote(value);
        }
    }
}
