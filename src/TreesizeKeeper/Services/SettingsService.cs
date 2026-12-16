using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using TreesizeKeeper.Models;

namespace TreesizeKeeper.Services
{
    public static class SettingsService
    {
        public static string DataDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "TreesizeKeeper");
            }
        }

        public static string SettingsFilePath
        {
            get { return Path.Combine(DataDirectory, "settings.json"); }
        }

        public static string LogFilePath
        {
            get { return Path.Combine(DataDirectory, "error.log"); }
        }

        public static AppSettings Load()
        {
            AppSettings settings = new AppSettings();
            try
            {
                if (!File.Exists(SettingsFilePath)) return settings;
                string json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
                var root = JsonUtil.Parse(json) as Dictionary<string, object>;
                if (root == null) return settings;

                settings.RecentPaths = GetStringList(root, "recentPaths");
                settings.Unit = GetString(root, "unit", "Auto");
                settings.ShowSize = GetBool(root, "showSize", true);
                settings.ShowAllocated = GetBool(root, "showAllocated", true);
                settings.ShowFiles = GetBool(root, "showFiles", true);
                settings.ShowFolders = GetBool(root, "showFolders", true);
                settings.ShowPercent = GetBool(root, "showPercent", true);
                settings.ShowModified = GetBool(root, "showModified", true);
                settings.IncludeHidden = GetBool(root, "includeHidden", true);
                settings.IncludeSystem = GetBool(root, "includeSystem", true);
                settings.FollowReparsePoints = GetBool(root, "followReparsePoints", false);
                settings.Exclusions = GetStringList(root, "exclusions");
                settings.SortField = GetString(root, "sortField", "Allocated");
                settings.SortDescending = GetBool(root, "sortDescending", true);
                settings.WindowLeft = GetNullableDouble(root, "windowLeft");
                settings.WindowTop = GetNullableDouble(root, "windowTop");
                settings.WindowWidth = GetDouble(root, "windowWidth", 1440);
                settings.WindowHeight = GetDouble(root, "windowHeight", 900);
                settings.WindowMaximized = GetBool(root, "windowMaximized", false);
                settings.ConfirmDelete = GetBool(root, "confirmDelete", true);
                settings.ShowFreeSpace = GetBool(root, "showFreeSpace", true);
            }
            catch
            {
                settings = new AppSettings();
            }

            if (settings.RecentPaths == null) settings.RecentPaths = new List<string>();
            if (settings.Exclusions == null) settings.Exclusions = new List<string>();
            if (string.IsNullOrWhiteSpace(settings.Unit)) settings.Unit = "Auto";
            if (string.IsNullOrWhiteSpace(settings.SortField)) settings.SortField = "Allocated";
            if (settings.WindowWidth < 900) settings.WindowWidth = 1440;
            if (settings.WindowHeight < 600) settings.WindowHeight = 900;
            return settings;
        }

        public static void Save(AppSettings settings)
        {
            if (settings == null) return;
            try
            {
                Directory.CreateDirectory(DataDirectory);
                CultureInfo inv = CultureInfo.InvariantCulture;
                var sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"recentPaths\": ").Append(JsonUtil.QuoteArray(settings.RecentPaths)).Append(",\n");
                sb.Append("  \"unit\": ").Append(JsonUtil.Quote(settings.Unit ?? "Auto")).Append(",\n");
                sb.Append("  \"showSize\": ").Append(Bool(settings.ShowSize)).Append(",\n");
                sb.Append("  \"showAllocated\": ").Append(Bool(settings.ShowAllocated)).Append(",\n");
                sb.Append("  \"showFiles\": ").Append(Bool(settings.ShowFiles)).Append(",\n");
                sb.Append("  \"showFolders\": ").Append(Bool(settings.ShowFolders)).Append(",\n");
                sb.Append("  \"showPercent\": ").Append(Bool(settings.ShowPercent)).Append(",\n");
                sb.Append("  \"showModified\": ").Append(Bool(settings.ShowModified)).Append(",\n");
                sb.Append("  \"includeHidden\": ").Append(Bool(settings.IncludeHidden)).Append(",\n");
                sb.Append("  \"includeSystem\": ").Append(Bool(settings.IncludeSystem)).Append(",\n");
                sb.Append("  \"followReparsePoints\": ").Append(Bool(settings.FollowReparsePoints)).Append(",\n");
                sb.Append("  \"exclusions\": ").Append(JsonUtil.QuoteArray(settings.Exclusions)).Append(",\n");
                sb.Append("  \"sortField\": ").Append(JsonUtil.Quote(settings.SortField ?? "Allocated")).Append(",\n");
                sb.Append("  \"sortDescending\": ").Append(Bool(settings.SortDescending)).Append(",\n");
                sb.Append("  \"windowLeft\": ").Append(settings.WindowLeft.HasValue ? settings.WindowLeft.Value.ToString("R", inv) : "null").Append(",\n");
                sb.Append("  \"windowTop\": ").Append(settings.WindowTop.HasValue ? settings.WindowTop.Value.ToString("R", inv) : "null").Append(",\n");
                sb.Append("  \"windowWidth\": ").Append(settings.WindowWidth.ToString("R", inv)).Append(",\n");
                sb.Append("  \"windowHeight\": ").Append(settings.WindowHeight.ToString("R", inv)).Append(",\n");
                sb.Append("  \"windowMaximized\": ").Append(Bool(settings.WindowMaximized)).Append(",\n");
                sb.Append("  \"confirmDelete\": ").Append(Bool(settings.ConfirmDelete)).Append(",\n");
                sb.Append("  \"showFreeSpace\": ").Append(Bool(settings.ShowFreeSpace)).Append("\n");
                sb.Append("}\n");

                string tmp = SettingsFilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(SettingsFilePath)) File.Delete(SettingsFilePath);
                File.Move(tmp, SettingsFilePath);
            }
            catch
            {
                // Preferences are best effort; never interrupt the user for a failed save.
            }
        }

        private static string Bool(bool value)
        {
            return value ? "true" : "false";
        }

        private static string GetString(Dictionary<string, object> root, string key, string fallback)
        {
            object v;
            if (root.TryGetValue(key, out v) && v is string) return (string)v;
            return fallback;
        }

        private static bool GetBool(Dictionary<string, object> root, string key, bool fallback)
        {
            object v;
            if (root.TryGetValue(key, out v) && v is bool) return (bool)v;
            return fallback;
        }

        private static double GetDouble(Dictionary<string, object> root, string key, double fallback)
        {
            object v;
            if (root.TryGetValue(key, out v))
            {
                if (v is double) return (double)v;
                if (v is long) return (long)v;
            }
            return fallback;
        }

        private static double? GetNullableDouble(Dictionary<string, object> root, string key)
        {
            object v;
            if (!root.TryGetValue(key, out v) || v == null) return null;
            if (v is double) return (double)v;
            if (v is long) return (long)v;
            return null;
        }

        private static List<string> GetStringList(Dictionary<string, object> root, string key)
        {
            var result = new List<string>();
            object v;
            if (!root.TryGetValue(key, out v)) return result;
            var arr = v as List<object>;
            if (arr == null) return result;
            foreach (object item in arr)
            {
                if (item is string) result.Add((string)item);
            }
            return result;
        }
    }
}
