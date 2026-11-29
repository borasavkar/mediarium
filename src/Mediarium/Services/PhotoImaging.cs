using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mediarium.Services;

/// <summary>
/// Decodes pictures with Windows' own imaging (WIC): fast, no FFmpeg needed, and the
/// EXIF orientation is applied so phone photos are not shown on their side.
/// </summary>
public static class PhotoImaging
{
    /// <summary>Loads a picture scaled to about <paramref name="maxSide"/> pixels on its long side, upright. Frozen (thread-safe).</summary>
    public static BitmapSource Load(string path, int maxSide)
    {
        var (w, h, orientation) = Probe(path);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        // Decode at reduced size; the stored (unrotated) width is the one WIC scales.
        if (w >= h) bmp.DecodePixelWidth = Math.Min(maxSide, Math.Max(1, w));
        else bmp.DecodePixelHeight = Math.Min(maxSide, Math.Max(1, h));
        bmp.UriSource = new Uri(path);
        bmp.EndInit();
        BitmapSource result = bmp;
        var transform = TransformFor(orientation);
        if (transform != null) result = new TransformedBitmap(bmp, transform);
        result.Freeze();
        return result;
    }

    /// <summary>Width and height as the picture is meant to be seen (after EXIF rotation).</summary>
    public static (int width, int height) Size(string path)
    {
        var (w, h, o) = Probe(path);
        return o is 5 or 6 or 7 or 8 ? (h, w) : (w, h);
    }

    public static void SaveJpeg(BitmapSource image, string path, int quality = 82)
    {
        var enc = new JpegBitmapEncoder { QualityLevel = quality };
        enc.Frames.Add(BitmapFrame.Create(image));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static (int w, int h, int orientation) Probe(string path)
    {
        using var fs = File.OpenRead(path);
        var frame = BitmapFrame.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        int orientation = 1;
        try
        {
            if (frame.Metadata is BitmapMetadata meta && meta.GetQuery("System.Photo.Orientation") is ushort o) orientation = o;
        }
        catch { /* no or unreadable metadata */ }
        return (frame.PixelWidth, frame.PixelHeight, orientation);
    }

    /// <summary>EXIF orientation 1-8 to a WPF transform (null = already upright).</summary>
    private static Transform? TransformFor(int orientation) => orientation switch
    {
        2 => new ScaleTransform(-1, 1),
        3 => new RotateTransform(180),
        4 => new ScaleTransform(1, -1),
        5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
        6 => new RotateTransform(90),
        7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
        8 => new RotateTransform(270),
        _ => null,
    };
}
