using System;
using System.Globalization;

namespace TreesizeKeeper.Services
{
    public enum SizeUnit
    {
        Auto,
        B,
        KB,
        MB,
        GB,
        TB
    }

    public static class FormatUtil
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string UnitSuffix(SizeUnit unit)
        {
            switch (unit)
            {
                case SizeUnit.B: return "B";
                case SizeUnit.KB: return "KB";
                case SizeUnit.MB: return "MB";
                case SizeUnit.GB: return "GB";
                case SizeUnit.TB: return "TB";
                default: return string.Empty;
            }
        }

        public static string UnitLabel(SizeUnit unit)
        {
            return unit == SizeUnit.Auto ? "自动" : unit.ToString();
        }

        public static SizeUnit ParseUnit(string value)
        {
            SizeUnit u;
            if (!string.IsNullOrWhiteSpace(value) &&
                Enum.TryParse(value, true, out u))
            {
                return u;
            }
            return SizeUnit.Auto;
        }

        /// <summary>Primary size format used across the tree view (one decimal, binary units).</summary>
        public static string FormatSize(long bytes, SizeUnit unit)
        {
            if (bytes < 0) bytes = 0;
            if (unit == SizeUnit.Auto)
            {
                if (bytes >= 1024L * 1024 * 1024 * 1024) unit = SizeUnit.TB;
                else if (bytes >= 1024L * 1024 * 1024) unit = SizeUnit.GB;
                else if (bytes >= 1024L * 1024) unit = SizeUnit.MB;
                else if (bytes >= 1024L) unit = SizeUnit.KB;
                else return bytes.ToString("N0", Inv) + " B";
            }
            if (unit == SizeUnit.B) return bytes.ToString("N0", Inv) + " B";

            double divisor = Divisor(unit);
            double v = bytes / divisor;
            return v.ToString("0.0", Inv) + " " + UnitSuffix(unit);
        }

        /// <summary>Free-space format: two decimals for small values, trimmed otherwise.</summary>
        public static string FormatFree(long bytes)
        {
            if (bytes < 0) bytes = 0;
            SizeUnit unit;
            if (bytes >= 1024L * 1024 * 1024 * 1024) unit = SizeUnit.TB;
            else if (bytes >= 1024L * 1024 * 1024) unit = SizeUnit.GB;
            else if (bytes >= 1024L * 1024) unit = SizeUnit.MB;
            else if (bytes >= 1024L) unit = SizeUnit.KB;
            else return bytes.ToString("N0", Inv) + " B";

            double v = bytes / Divisor(unit);
            return v.ToString("0.00", Inv) + " " + UnitSuffix(unit);
        }

        /// <summary>Total capacity format (e.g. "931 GB", "1.0 TB").</summary>
        public static string FormatCapacity(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes < 1024L) return bytes.ToString("N0", Inv) + " B";
            SizeUnit unit;
            if (bytes >= 1024L * 1024 * 1024 * 1024) unit = SizeUnit.TB;
            else if (bytes >= 1024L * 1024 * 1024) unit = SizeUnit.GB;
            else if (bytes >= 1024L * 1024) unit = SizeUnit.MB;
            else unit = SizeUnit.KB;
            double v = bytes / Divisor(unit);
            return v.ToString("0.##", Inv) + " " + UnitSuffix(unit);
        }

        public static double Divisor(SizeUnit unit)
        {
            switch (unit)
            {
                case SizeUnit.KB: return 1024d;
                case SizeUnit.MB: return 1024d * 1024;
                case SizeUnit.GB: return 1024d * 1024 * 1024;
                case SizeUnit.TB: return 1024d * 1024 * 1024 * 1024;
                default: return 1d;
            }
        }

        public static string FormatCount(long n)
        {
            return n.ToString("N0", Inv);
        }

        public static string FormatPercent(double percent)
        {
            if (double.IsNaN(percent) || double.IsInfinity(percent) || percent < 0) percent = 0;
            return percent.ToString("0.0", Inv) + " %";
        }

        public static string FormatExactBytes(long bytes)
        {
            return bytes.ToString("N0", Inv) + " 字节";
        }

        public static string FormatDuration(TimeSpan t)
        {
            if (t.TotalHours >= 1) return string.Format(Inv, "{0}:{1:00}:{2:00}", (int)t.TotalHours, t.Minutes, t.Seconds);
            return string.Format(Inv, "{0}:{1:00}", (int)t.TotalMinutes, t.Seconds);
        }

        public static string FormatModified(DateTime date)
        {
            return date.Year > 1900 ? date.ToString("yyyy/M/d", Inv) : string.Empty;
        }
    }
}
