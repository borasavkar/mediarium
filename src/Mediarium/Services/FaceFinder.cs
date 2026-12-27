using Mediarium.Models;
using Windows.Graphics.Imaging;
using Windows.Media.FaceAnalysis;
using Windows.Storage;

namespace Mediarium.Services;

/// <summary>
/// Finds faces in a photo with Windows' own face detector (no extra download, nothing leaves the computer).
/// It only finds where faces are, not who they are; mostly front-facing faces are found.
/// </summary>
public static class FaceFinder
{
    private static FaceDetector? _detector;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static bool IsSupported
    {
        get { try { return FaceDetector.IsSupported; } catch { return false; } }
    }

    /// <summary>The faces, as boxes on the picture as it is shown (upright). Empty when none are found.</summary>
    public static async Task<List<FaceBox>> FindAsync(string path)
    {
        var result = new List<FaceBox>();
        if (!IsSupported) return result;
        await Gate.WaitAsync();
        try
        {
            _detector ??= await FaceDetector.CreateAsync();
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path)); // WinRT wants back slashes
            using var stream = await file.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            uint w = decoder.OrientedPixelWidth, h = decoder.OrientedPixelHeight;
            if (w == 0 || h == 0) return result;
            // Larger pictures find no more faces (tried up to full size) and take longer.
            var scale = Math.Min(1.0, 1600.0 / Math.Max(w, h));
            uint sw = Math.Max(1, (uint)(w * scale)), sh = Math.Max(1, (uint)(h * scale));
            var turned = FaceAi.IsTurned(decoder);
            var transform = new BitmapTransform
            {
                ScaledWidth = turned ? sh : sw, ScaledHeight = turned ? sw : sh,
                InterpolationMode = BitmapInterpolationMode.Fant,
            };
            using var color = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
            using var gray = SoftwareBitmap.Convert(color, BitmapPixelFormat.Gray8);
            double gw = gray.PixelWidth, gh = gray.PixelHeight;
            foreach (var f in await _detector.DetectFacesAsync(gray))
            {
                // Widen the detector's tight box a little so the whole head is in it, like other photo programs.
                var b = f.FaceBox;
                double pad = 0.15;
                if (FaceBox.Clamp("", (b.X - b.Width * pad) / gw, (b.Y - b.Height * pad) / gh,
                        b.Width * (1 + 2 * pad) / gw, b.Height * (1 + 2 * pad) / gh) is { } box)
                    result.Add(box);
            }
        }
        catch { /* unreadable picture or detector not available: no faces */ }
        finally { Gate.Release(); }
        return result.OrderBy(b => b.X).ToList();
    }
}
