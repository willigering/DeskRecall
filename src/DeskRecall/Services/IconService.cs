using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskRecall.Core.Models;
using static DeskRecall.Services.UiNative;

namespace DeskRecall.Services;

/// <summary>Liefert die Originalsymbole der Programme (aus der EXE oder vom Fenster) – zwischengespeichert.</summary>
public sealed class IconService
{
    private readonly ConcurrentDictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ImageSource? ForWindow(long hwnd, string? exePath, string? aumidKey = null)
    {
        var key = !string.IsNullOrEmpty(exePath) && !exePath.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)
            ? exePath : aumidKey ?? ("hwnd:" + hwnd);
        if (_cache.TryGetValue(key, out var cached) && cached is not null) return cached;
        var img = Load(hwnd, exePath, aumidKey);
        if (img is not null || !key.StartsWith("hwnd:", StringComparison.Ordinal)) _cache[key] = img;
        return img;
    }

    public ImageSource? ForPath(string? exePath, string? aumid = null)
    {
        if (string.IsNullOrEmpty(exePath)) return string.IsNullOrEmpty(aumid) ? null : FromAppsFolder(aumid);
        return _cache.GetOrAdd(exePath, p => AppIdentity.IsPackagedPath(p) && !string.IsNullOrEmpty(aumid) ? (FromAppsFolder(aumid) ?? FromFile(p)) : FromFile(p));
    }

    /// <summary>
    /// Store-/MSIX-Apps (z. B. WhatsApp): das EXE-Symbol ist dort oft nur ein Platzhalter. Das echte App-Symbol
    /// kommt über die AppUserModelID aus dem Startmenü-Ordner, danach das Fenstersymbol, zuletzt die EXE.
    /// </summary>
    private static ImageSource? Load(long hwnd, string? exePath, string? aumid)
    {
        if (!string.IsNullOrEmpty(aumid) && (string.IsNullOrEmpty(exePath) || AppIdentity.IsPackagedPath(exePath)))
            return FromAppsFolder(aumid) ?? FromWindow(hwnd) ?? FromFile(exePath);
        return FromFile(exePath) ?? FromWindow(hwnd);
    }

    /// <summary>Lädt Symbole im Hintergrund und legt nur erfolgreiche, eingefrorene Bitmaps ab.</summary>
    public void Prefetch(long hwnd, string? exePath, string? aumidKey = null)
    {
        var key = !string.IsNullOrEmpty(exePath) && !exePath.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)
            ? exePath : aumidKey ?? ("hwnd:" + hwnd);
        if (_cache.TryGetValue(key, out var cached) && cached is not null) return;
        try
        {
            var img = Load(hwnd, exePath, aumidKey);
            if (img is not null) _cache[key] = img;
        }
        catch { }
    }

    private static ImageSource? FromFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return null;
        try
        {
            if (SHDefExtractIcon(path, 0, 0, out var large, out var small, (32u << 16) | 32u) == 0)
            {
                if (small != IntPtr.Zero) DestroyIcon(small);
                if (large != IntPtr.Zero) return FromHIcon(large, destroy: true);
            }
            var info = new SHFILEINFO();
            var r = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), 0x100 /* SHGFI_ICON */);
            if (r != IntPtr.Zero && info.hIcon != IntPtr.Zero) return FromHIcon(info.hIcon, destroy: true);
        }
        catch { }
        return null;
    }

    private static ImageSource? FromAppsFolder(string aumid)
    {
        IShellItemImageFactory? factory = null;
        var hbmp = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName("shell:AppsFolder\\" + aumid, IntPtr.Zero, ref iid, out factory) != 0 || factory is null) return null;
            // SIIGBF_BIGGERSIZEOK (1) | SIIGBF_ICONONLY (4)
            if (factory.GetImage(new ImgSize { cx = 32, cy = 32 }, 0x1 | 0x4, out hbmp) != 0 || hbmp == IntPtr.Zero) return null;
            var src = Imaging.CreateBitmapSourceFromHBitmap(hbmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch { return null; }
        finally
        {
            if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
            if (factory is not null) { try { Marshal.ReleaseComObject(factory); } catch { } }
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct ImgSize { public int cx, cy; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(ImgSize size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);

    private static ImageSource? FromWindow(long hwnd)
    {
        if (hwnd == 0) return null;
        try
        {
            var h = (IntPtr)hwnd;
            // WM_GETICON (ICON_BIG=1, ICON_SMALL2=2) mit Zeitlimit, damit hängende Programme uns nicht blockieren
            SendMessageTimeout(h, 0x007F, (IntPtr)1, IntPtr.Zero, 0x0002 /* SMTO_ABORTIFHUNG */, 100, out var icon);
            if (icon == IntPtr.Zero) SendMessageTimeout(h, 0x007F, (IntPtr)2, IntPtr.Zero, 0x0002, 100, out icon);
            if (icon == IntPtr.Zero) icon = GetClassLongPtr(h, -14 /* GCLP_HICON */);
            if (icon == IntPtr.Zero) icon = GetClassLongPtr(h, -34 /* GCLP_HICONSM */);
            return icon == IntPtr.Zero ? null : FromHIcon(icon, destroy: false);
        }
        catch { return null; }
    }

    private static ImageSource? FromHIcon(IntPtr hIcon, bool destroy)
    {
        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch { return null; }
        finally { if (destroy) DestroyIcon(hIcon); }
    }
}
