using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media.Imaging;
using NotchFlow.Core.Theming;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace NotchFlow.UI.Island;

/// <summary>
/// Decodes genuine session thumbnails. Accent extraction is optional. Transparent corners alone cannot
/// distinguish rounded covers from application logos.
/// </summary>
public static class ArtworkLoader
{
    public static async Task<(BitmapImage? Image, ColorToken? Accent, bool LooksLikeIcon)> LoadAsync(byte[] bytes)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);

            var image = new BitmapImage { DecodePixelWidth = 384 };
            await image.SetSourceAsync(stream);

            try
            {
            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            var pixels = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                new BitmapTransform { ScaledWidth = 8, ScaledHeight = 8, InterpolationMode = BitmapInterpolationMode.Fant },
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage);

            var data = pixels.DetachPixelData();
            return (image, VibrantAverage(data), HasTransparentCorners(data, 8));
            }
            catch { return (image, null, false); }
        }
        catch (Exception)
        {
            return (null, null, false);
        }
    }

    /// <summary>True when at least two corners of a BGRA image are mostly transparent.</summary>
    internal static bool HasTransparentCorners(byte[] bgra, int size)
    {
        if (bgra.Length < size * size * 4)
        {
            return false;
        }
        int Alpha(int x, int y) => bgra[(((y * size) + x) * 4) + 3];
        var corners = new[] { Alpha(0, 0), Alpha(size - 1, 0), Alpha(0, size - 1), Alpha(size - 1, size - 1) };
        return corners.Count(a => a < 200) >= 2;
    }

    /// <summary>Average of the most saturated half of the pixels, so grey backgrounds do not wash out the accent.</summary>
    internal static ColorToken? VibrantAverage(byte[] bgra)
    {
        var samples = new List<(byte R, byte G, byte B, int Sat)>(bgra.Length / 4);
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            byte b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            samples.Add((r, g, b, max - min));
        }
        if (samples.Count == 0)
        {
            return null;
        }
        var top = samples.OrderByDescending(s => s.Sat).Take(Math.Max(1, samples.Count / 2)).ToList();
        return new ColorToken(255, (byte)top.Average(s => s.R), (byte)top.Average(s => s.G), (byte)top.Average(s => s.B));
    }
}
