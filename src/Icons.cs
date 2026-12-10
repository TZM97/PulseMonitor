using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PulseMonitor
{
    /// <summary>
    /// Extracts the real shell icon of an executable (the same logo Explorer shows)
    /// and keeps a small cache so the process table can scroll smoothly.
    /// </summary>
    internal static class AppIcons
    {
        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_LARGEICON = 0x000000000;

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, ImageSource> Cache =
            new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        public static ImageSource GetIcon(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            path = path.Trim().Trim('"');
            if (path.Length == 0) return null;

            lock (Sync)
            {
                ImageSource cached;
                if (Cache.TryGetValue(path, out cached)) return cached;

                ImageSource icon = Load(path);
                Cache[path] = icon;
                return icon;
            }
        }

        private static ImageSource Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;

                // Prefer a 48 px extraction: most modern apps ship 256 px artwork,
                // so the 22 px row icon stays crisp on high-DPI displays.
                var large = new IntPtr[1];
                uint extracted = PrivateExtractIcons(path, 0, 48, 48, large, null, 1, 0);
                if (extracted > 0 && large[0] != IntPtr.Zero)
                {
                    try { return Convert(large[0]); }
                    finally { DestroyIcon(large[0]); }
                }

                var info = new SHFILEINFO();
                uint size = (uint)Marshal.SizeOf(typeof(SHFILEINFO));
                IntPtr result = SHGetFileInfo(path, 0, ref info, size, SHGFI_ICON | SHGFI_LARGEICON);
                if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;

                try { return Convert(info.hIcon); }
                finally { DestroyIcon(info.hIcon); }
            }
            catch
            {
                return null;
            }
        }

        private static ImageSource Convert(IntPtr icon)
        {
            BitmapSource source = Imaging.CreateBitmapSourceFromHIcon(
                icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint PrivateExtractIcons(string fileName, int iconIndex, int cx, int cy,
            IntPtr[] icons, uint[] iconIds, uint iconCount, uint flags);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(string path, uint fileAttributes,
            ref SHFILEINFO fileInfo, uint fileInfoSize, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr hIcon);
    }
}
