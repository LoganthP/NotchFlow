#if DEBUG
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;

namespace NotchFlow.UI;

internal static class VisualCheck
{
    internal static string? Folder => Environment.GetEnvironmentVariable("NOTCHFLOW_VISUAL_CHECK");
    internal static async Task CaptureAsync(FrameworkElement element, string name)
    {
        if (Folder is not { Length: > 0 } path) return;
        try
        {
            await Task.Delay(850);
            if (!element.IsLoaded) return;
            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(element);
            var pixels = await bitmap.GetPixelsAsync();
            Directory.CreateDirectory(path);
            using var file = File.Create(Path.Combine(path, name + ".png"));
            using var output = file.AsRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels.ToArray());
            await encoder.FlushAsync();
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine(e); }
    }
}
#endif
