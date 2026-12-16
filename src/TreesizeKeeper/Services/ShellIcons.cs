using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TreesizeKeeper.Models;

namespace TreesizeKeeper.Services
{
    /// <summary>Loads and caches Windows shell icons (folder, drive, file-type specific).</summary>
    public static class ShellIcons
    {
        private static readonly Dictionary<string, ImageSource> Cache =
            new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        private static readonly object Gate = new object();
        private static ImageSource _folderFallback;
        private static ImageSource _fileFallback;

        public static ImageSource GetIcon(ScanNode node)
        {
            if (node == null) return GetFolderFallback();
            if (node.IsVirtual) return GetFolderIcon();
            if (node.IsFileGroup) return GetGenericFileIcon();
            if (node.IsDirectory)
            {
                if (node.IsDriveRoot) return GetDriveIcon(node.FullPath);
                return GetFolderIcon();
            }

            string ext = string.Empty;
            try { ext = Path.GetExtension(node.Name) ?? string.Empty; } catch { }
            return GetFileIcon(ext);
        }

        public static ImageSource GetFolderIcon()
        {
            return Resolve("folder", "folder", NativeMethods.FILE_ATTRIBUTE_DIRECTORY, true, true);
        }

        public static ImageSource GetDriveIcon(string rootPath)
        {
            return Resolve("drive:" + rootPath, rootPath, 0, false, true);
        }

        public static ImageSource GetGenericFileIcon()
        {
            return Resolve("filegroup", "file.", NativeMethods.FILE_ATTRIBUTE_NORMAL, true, false);
        }

        public static ImageSource GetFileIcon(string extension)
        {
            string ext = (extension ?? string.Empty).ToLowerInvariant();
            if (ext.Length > 0 && ext[0] != '.') ext = "." + ext;
            return Resolve("file:" + ext, "file" + ext, NativeMethods.FILE_ATTRIBUTE_NORMAL, true, false);
        }

        private static ImageSource Resolve(string key, string shellPath, uint attributes, bool useFileAttributes, bool isFolder)
        {
            lock (Gate)
            {
                ImageSource cached;
                if (Cache.TryGetValue(key, out cached)) return cached;
            }

            ImageSource result = LoadFromShell(shellPath, attributes, useFileAttributes, isFolder);
            lock (Gate)
            {
                Cache[key] = result;
            }
            return result;
        }

        private static ImageSource LoadFromShell(string shellPath, uint attributes, bool useFileAttributes, bool isFolder)
        {
            try
            {
                var info = new NativeMethods.SHFILEINFO();
                uint flags = NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON;
                if (useFileAttributes) flags |= NativeMethods.SHGFI_USEFILEATTRIBUTES;

                IntPtr r = NativeMethods.SHGetFileInfoW(
                    shellPath, attributes, ref info,
                    (uint)Marshal.SizeOf(typeof(NativeMethods.SHFILEINFO)), flags);

                if (r != IntPtr.Zero && info.hIcon != IntPtr.Zero)
                {
                    try
                    {
                        BitmapSource source = Imaging.CreateBitmapSourceFromHIcon(
                            info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        source.Freeze();
                        return source;
                    }
                    finally
                    {
                        NativeMethods.DestroyIcon(info.hIcon);
                    }
                }
            }
            catch
            {
                // fall through to drawn fallback
            }

            return isFolder ? GetFolderFallback() : GetFileFallback();
        }

        private static ImageSource GetFolderFallback()
        {
            if (_folderFallback != null) return _folderFallback;
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                var back = new SolidColorBrush(Color.FromRgb(222, 158, 24));
                var front = new SolidColorBrush(Color.FromRgb(255, 210, 74));
                var edge = new Pen(new SolidColorBrush(Color.FromRgb(196, 136, 16)), 1);
                dc.DrawRoundedRectangle(back, null, new Rect(2, 6, 14, 10), 2, 2);
                dc.DrawRoundedRectangle(back, edge, new Rect(2, 8, 28, 20), 2.5, 2.5);
                dc.DrawRoundedRectangle(front, edge, new Rect(2, 11, 28, 17), 2.5, 2.5);
            }
            var bmp = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            bmp.Freeze();
            _folderFallback = bmp;
            return bmp;
        }

        private static ImageSource GetFileFallback()
        {
            if (_fileFallback != null) return _fileFallback;
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                var border = new Pen(new SolidColorBrush(Color.FromRgb(160, 172, 186)), 1.3);
                var paper = new SolidColorBrush(Color.FromRgb(250, 252, 255));
                var fold = new SolidColorBrush(Color.FromRgb(219, 228, 238));
                var lines = new Pen(new SolidColorBrush(Color.FromRgb(130, 160, 195)), 1.4);

                var geo = new StreamGeometry();
                using (StreamGeometryContext g = geo.Open())
                {
                    g.BeginFigure(new Point(6, 3), true, true);
                    g.LineTo(new Point(19, 3), true, false);
                    g.LineTo(new Point(26, 10), true, false);
                    g.LineTo(new Point(26, 29), true, false);
                    g.LineTo(new Point(6, 29), true, false);
                }
                geo.Freeze();
                dc.DrawGeometry(paper, border, geo);

                var foldGeo = new StreamGeometry();
                using (StreamGeometryContext g = foldGeo.Open())
                {
                    g.BeginFigure(new Point(19, 3), true, true);
                    g.LineTo(new Point(19, 10), true, false);
                    g.LineTo(new Point(26, 10), true, false);
                }
                foldGeo.Freeze();
                dc.DrawGeometry(fold, border, foldGeo);

                dc.DrawLine(lines, new Point(10, 15), new Point(22, 15));
                dc.DrawLine(lines, new Point(10, 19), new Point(22, 19));
                dc.DrawLine(lines, new Point(10, 23), new Point(18, 23));
            }
            var bmp = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            bmp.Freeze();
            _fileFallback = bmp;
            return bmp;
        }
    }
}
