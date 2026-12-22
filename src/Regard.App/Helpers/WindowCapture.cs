using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace Regard.App.Helpers;

/// <summary>
/// Start parameter <c>--capture file.png</c>: the app saves a picture of its window to a PNG and exits.
/// <see cref="SaveWindowAsync"/> is tried first: it asks Windows for the real window (title bar, caption buttons, Mica backdrop) with PrintWindow.
/// Without a desktop attached (disconnected session) that returns a blank picture; then <see cref="SaveAsync"/> renders the XAML tree
/// (RenderTargetBitmap) instead: only the app's own visuals, the background is the theme color.
/// </summary>
public static class WindowCapture
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPels, YPels;
        public uint ClrUsed, ClrImportant;
    }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hwnd, nint hdc, uint flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint hdc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint hdc, int w, int h);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint hdc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint hdc, nint bmp, uint start, uint lines, byte[]? bits, ref BitmapInfoHeader info, uint usage);

    /// <summary>
    /// The real window as pixels (BGRA, top-down), or null when Windows returns a blank picture.
    /// <paramref name="width"/> and <paramref name="height"/> are physical pixels.
    /// </summary>
    public static byte[]? GrabWindow(nint hwnd, out int width, out int height)
    {
        width = height = 0;
        if (!GetWindowRect(hwnd, out var r)) return null;
        width = r.Right - r.Left;
        height = r.Bottom - r.Top;
        if (width <= 0 || height <= 0) return null;
        var screen = GetDC(0);
        var dc = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, width, height);
        var old = SelectObject(dc, bmp);
        try
        {
            if (!PrintWindow(hwnd, dc, 2)) return null;   // 2 = PW_RENDERFULLCONTENT (composed WinUI content)
            SelectObject(dc, old);                        // GetDIBits needs the bitmap not selected into the DC
            var info = new BitmapInfoHeader { Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32 };
            var pixels = new byte[width * height * 4];
            if (GetDIBits(dc, bmp, 0, (uint)height, pixels, ref info, 0) == 0) return null;
            // A window that was not composed comes back as one flat color: not a usable picture.
            var first = BitConverter.ToUInt32(pixels, 0);
            var different = 0;
            for (var i = 0; i < pixels.Length; i += 4 * 97)
                if (BitConverter.ToUInt32(pixels, i) != first) different++;
            if (different < 50) return null;
            for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return pixels;
        }
        finally
        {
            DeleteObject(bmp);
            DeleteDC(dc);
            ReleaseDC(0, screen);
        }
    }

    /// <summary>Saves the real window (see <see cref="GrabWindow"/>) as PNG; false when only a blank picture was available.</summary>
    public static async Task<bool> SaveWindowAsync(nint hwnd, double scale, string path)
    {
        var pixels = GrabWindow(hwnd, out var width, out var height);
        if (pixels is null) return false;
        await WritePngAsync(pixels, width, height, scale, path);
        return true;
    }

    /// <summary>Renders the XAML tree of the window content (no title bar, no Mica).</summary>
    public static async Task SaveAsync(FrameworkElement root, string path)
    {
        var scale = root.XamlRoot.RasterizationScale;
        var rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(root);
        int width = rtb.PixelWidth, height = rtb.PixelHeight;
        var xaml = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(await rtb.GetPixelsAsync());   // BGRA8, premultiplied

        var dark = root.ActualTheme == ElementTheme.Dark;
        byte bg = dark ? (byte)0x20 : (byte)0xF3;
        var pixels = new byte[xaml.Length];
        for (var i = 0; i < xaml.Length; i += 4)
        {
            var inv = 255 - xaml[i + 3];   // blend the premultiplied source over the background
            pixels[i] = (byte)Math.Min(255, xaml[i] + bg * inv / 255);
            pixels[i + 1] = (byte)Math.Min(255, xaml[i + 1] + bg * inv / 255);
            pixels[i + 2] = (byte)Math.Min(255, xaml[i + 2] + bg * inv / 255);
            pixels[i + 3] = 255;
        }
        await WritePngAsync(pixels, width, height, scale, path);
    }

    private static async Task WritePngAsync(byte[] pixels, int width, int height, double scale, string path)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        if (!File.Exists(full)) File.WriteAllBytes(full, []);
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(full);
        using var stream = await file.OpenAsync(Windows.Storage.FileAccessMode.ReadWrite);
        stream.Size = 0;
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)width, (uint)height, 96 * scale, 96 * scale, pixels);
        await encoder.FlushAsync();
    }
}
