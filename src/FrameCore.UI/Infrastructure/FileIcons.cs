using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FrameCore.UI.Infrastructure;

/// <summary>Small icon of a program file (process list), read once per file through the Windows shell.</summary>
public static class FileIcons
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon; public int iIcon; public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SHGetFileInfoW(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);

    public static ImageSource? Of(string? path)
    {
        if (string.IsNullOrEmpty(path) || !OperatingSystem.IsWindows()) return null;
        if (Cache.TryGetValue(path, out var cached)) return cached;
        ImageSource? img = null;
        try
        {
            var info = new SHFILEINFO();
            const uint SHGFI_ICON = 0x100, SHGFI_SMALLICON = 0x1;
            if (SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | SHGFI_SMALLICON) != IntPtr.Zero && info.hIcon != IntPtr.Zero)
            {
                try
                {
                    var b = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    b.Freeze();
                    img = b;
                }
                finally { DestroyIcon(info.hIcon); }
            }
        }
        catch { img = null; }
        if (Cache.Count > 2000) Cache.Clear();
        Cache[path] = img;
        return img;
    }
}
