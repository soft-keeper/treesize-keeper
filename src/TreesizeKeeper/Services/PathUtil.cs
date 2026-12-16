using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TreesizeKeeper.Services
{
    public static class PathUtil
    {
        public static string ToExtendedPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        public static string StripExtendedPrefix(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + path.Substring(8);
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path.Substring(4);
            return path;
        }

        public static string JoinPath(string directory, string name)
        {
            if (string.IsNullOrEmpty(directory)) return name;
            if (directory[directory.Length - 1] == '\\') return directory + name;
            return directory + "\\" + name;
        }

        /// <summary>Normalizes a user-supplied path; throws ArgumentException for empty input.</summary>
        public static string NormalizeUserPath(string raw)
        {
            if (raw == null) throw new ArgumentException("路径为空");
            string p = raw.Trim().Trim('"').Trim();
            if (p.Length == 0) throw new ArgumentException("路径为空");

            p = Environment.ExpandEnvironmentVariables(p);
            p = StripExtendedPrefix(p);

            if (p.Length == 2 && p[1] == ':') p += "\\";
            if (p.StartsWith(@"\\", StringComparison.Ordinal) && p.Length > 2) p = @"\\" + p.Substring(2).TrimStart('\\');

            string full = Path.GetFullPath(p);
            string root = Path.GetPathRoot(full) ?? string.Empty;

            // Remove a trailing backslash, except for drive roots like D:\
            if (full.Length > root.Length + (root.EndsWith("\\", StringComparison.Ordinal) ? 0 : 1))
            {
                full = full.TrimEnd('\\');
            }
            else if (root.Length == 3 && root[1] == ':' && !full.EndsWith("\\", StringComparison.Ordinal))
            {
                full += "\\";
            }
            else if (full.EndsWith("\\", StringComparison.Ordinal) && full.Length > 3 &&
                     !(Path.GetPathRoot(full.TrimEnd('\\')) ?? string.Empty).Equals(full.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            {
                full = full.TrimEnd('\\');
            }

            return full;
        }

        public static bool IsDriveRoot(string fullPath)
        {
            return !string.IsNullOrEmpty(fullPath) && fullPath.Length == 3 &&
                   char.IsLetter(fullPath[0]) && fullPath[1] == ':' && fullPath[2] == '\\';
        }

        public static bool IsUncRoot(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath) || !fullPath.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            string rest = fullPath.Substring(2).TrimEnd('\\');
            int idx = rest.IndexOf('\\');
            if (idx <= 0) return false;
            return rest.IndexOf('\\', idx + 1) < 0;
        }

        public static bool IsRootPath(string fullPath)
        {
            return IsDriveRoot(fullPath) || IsUncRoot(fullPath);
        }

        public static bool DirectoryExists(string path)
        {
            try
            {
                uint attrs = NativeMethods.GetFileAttributesW(ToExtendedPath(path));
                return attrs != NativeMethods.INVALID_FILE_ATTRIBUTES &&
                       (attrs & NativeMethods.FILE_ATTRIBUTE_DIRECTORY) != 0;
            }
            catch { return false; }
        }

        public static bool FileExists(string path)
        {
            try
            {
                uint attrs = NativeMethods.GetFileAttributesW(ToExtendedPath(path));
                return attrs != NativeMethods.INVALID_FILE_ATTRIBUTES &&
                       (attrs & NativeMethods.FILE_ATTRIBUTE_DIRECTORY) == 0;
            }
            catch { return false; }
        }

        public static bool PathExists(string path)
        {
            try
            {
                return NativeMethods.GetFileAttributesW(ToExtendedPath(path)) != NativeMethods.INVALID_FILE_ATTRIBUTES;
            }
            catch { return false; }
        }

        public static string GetDisplayName(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return string.Empty;
            string trimmed = fullPath.TrimEnd('\\');
            if (IsDriveRoot(fullPath)) return fullPath;
            if (IsUncRoot(fullPath)) return fullPath.TrimEnd('\\');
            string name = Path.GetFileName(trimmed);
            if (!string.IsNullOrEmpty(name)) return name;
            string root = Path.GetPathRoot(fullPath);
            return string.IsNullOrEmpty(root) ? fullPath : root;
        }

        /// <summary>
        /// Cleans, validates and de-duplicates scan roots. Files are mapped to their parent
        /// directory. Nested roots are merged so nothing is counted twice.
        /// </summary>
        public static List<string> NormalizeRoots(IEnumerable<string> rawPaths)
        {
            var candidates = new List<string>();
            if (rawPaths != null)
            {
                foreach (string raw in rawPaths)
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string full;
                    try { full = NormalizeUserPath(raw); }
                    catch (Exception ex) { throw new ArgumentException("无效路径 \"" + raw + "\"：" + ex.Message); }

                    if (DirectoryExists(full))
                    {
                        candidates.Add(full);
                    }
                    else if (FileExists(full))
                    {
                        string parent = Path.GetDirectoryName(full);
                        if (!string.IsNullOrEmpty(parent) && DirectoryExists(parent)) candidates.Add(parent);
                        else throw new DirectoryNotFoundException("无法访问路径：" + raw);
                    }
                    else
                    {
                        throw new DirectoryNotFoundException("路径不存在或无法访问：" + raw);
                    }
                }
            }

            if (candidates.Count == 0) throw new ArgumentException("没有可扫描的目录");

            var unique = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string c in candidates)
            {
                if (seen.Add(c)) unique.Add(c);
            }

            // Drop children whose ancestor is already selected.
            var result = new List<string>();
            foreach (string c in unique.OrderBy(p => p.Length))
            {
                bool covered = false;
                foreach (string kept in result)
                {
                    if (IsSameOrUnder(c, kept)) { covered = true; break; }
                }
                if (!covered) result.Add(c);
            }

            return result.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static bool IsSameOrUnder(string path, string ancestor)
        {
            if (string.Equals(path, ancestor, StringComparison.OrdinalIgnoreCase)) return true;
            string prefix = ancestor.EndsWith("\\", StringComparison.Ordinal) ? ancestor : ancestor + "\\";
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
    }
}
