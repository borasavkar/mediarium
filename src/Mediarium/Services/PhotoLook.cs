using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Mediarium.Services;

/// <summary>What is known about a pair of files that were compared.</summary>
public enum AlikeState { NotAtFirstSight = 0, Alike = 1, UserSaysDifferent = 2, No = 3 }

/// <summary>A compared pair (A has the lower number). Shift: where the start of A is in B, in seconds (negative: B starts inside A).</summary>
public sealed record AlikeRow(long A, long B, AlikeState State, double Score, double Shift);

/// <summary>
/// What a photo looks like, taken from its small preview: the picture as a whole, and its fine detail. The whole alone can't tell
/// two shots taken a second apart from two copies of one shot; the detail can.
/// </summary>
public sealed class PhotoLook
{
    private const int Whole = 24, Fine = 96;
    private readonly float[] _whole;
    private readonly sbyte[] _detail; // bytes: ten thousand photos would need 400 MB otherwise
    private readonly double _shape, _length;

    private PhotoLook(float[] whole, sbyte[] detail, double length, double shape) { _whole = whole; _detail = detail; _length = length; _shape = shape; }

    public static PhotoLook? From(string preview, double shape)
    {
        try
        {
            var fine = Grey(preview, Fine, Fine);
            const int step = Fine / Whole;
            var whole = new float[Whole * Whole];
            for (var i = 0; i < fine.Length; i++) whole[i / Fine / step * Whole + i % Fine / step] += fine[i] / (float)(step * step);
            var detail = new sbyte[fine.Length];
            for (var y = 0; y < Fine; y++)
                for (var x = 0; x < Fine; x++) detail[y * Fine + x] = (sbyte)Math.Clamp(MathF.Round(fine[y * Fine + x] - Smooth(whole, x, y, step)), -127, 127);
            var length = Math.Sqrt(detail.Sum(v => (double)v * v));
            return Normal(whole) && length > 0 ? new PhotoLook(whole, detail, length, shape) : null;
        }
        catch { return null; } // no preview, or an unreadable one
    }

    /// <summary>The whole, read between its points.</summary>
    private static float Smooth(float[] whole, int x, int y, int step)
    {
        static (int, int, float) At(int v, int step)
        {
            var p = Math.Clamp((v + 0.5f) / step - 0.5f, 0, Whole - 1);
            var a = Math.Min((int)p, Whole - 2);
            return (a, a + 1, p - a);
        }
        var (x0, x1, fx) = At(x, step);
        var (y0, y1, fy) = At(y, step);
        return (whole[y0 * Whole + x0] * (1 - fx) + whole[y0 * Whole + x1] * fx) * (1 - fy) + (whole[y1 * Whole + x0] * (1 - fx) + whole[y1 * Whole + x1] * fx) * fy;
    }

    private static bool Normal(float[] v)
    {
        var mean = v.Average();
        var length = (float)Math.Sqrt(v.Sum(x => (double)(x - mean) * (x - mean)));
        if (length < 0.5 * Math.Sqrt(v.Length)) return false; // an even area: nothing to compare
        for (var i = 0; i < v.Length; i++) v[i] = (v[i] - mean) / length;
        return true;
    }

    /// <summary>A picture file as grey points of the given size.</summary>
    public static byte[] Grey(string file, int width, int height)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bmp.UriSource = new Uri(file);
        bmp.EndInit();
        bmp.Freeze();
        return Grey(bmp, width, height);
    }

    private static byte[] Grey(BitmapSource bmp, int width, int height)
    {
        var grey = new FormatConvertedBitmap(bmp, PixelFormats.Gray8, null, 0);
        var (w, h) = (grey.PixelWidth, grey.PixelHeight);
        var all = new byte[w * h];
        grey.CopyPixels(all, w, 0);
        // Averages of whole areas (the previews are only a few times bigger than what is needed).
        var r = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            var (y0, y1) = (y * h / height, Math.Max(y * h / height + 1, (y + 1) * h / height));
            for (var x = 0; x < width; x++)
            {
                var (x0, x1) = (x * w / width, Math.Max(x * w / width + 1, (x + 1) * w / width));
                int sum = 0, n = 0;
                for (var j = y0; j < y1; j++) for (var i = x0; i < x1; i++) { sum += all[j * w + i]; n++; }
                r[y * width + x] = (byte)(sum / n);
            }
        }
        return r;
    }

    /// <summary>How alike two photos are, as a whole and in detail (1 = the same). Different shapes are never alike.</summary>
    public static (double Whole, double Detail) Compare(PhotoLook a, PhotoLook b)
    {
        if (Math.Abs(Math.Log(a._shape / b._shape)) > 0.03) return default;
        var whole = Picture.Alike(a._whole, b._whole);
        if (whole < ShotWhole) return (whole, 0);
        long sum = 0;
        for (var i = 0; i < a._detail.Length; i++) sum += a._detail[i] * b._detail[i];
        return (whole, sum / (a._length * b._length));
    }

    /// <summary>
    /// How alike the fine detail of the two photos themselves is (1 = one shot). The previews can't tell a copy from the next shot of a
    /// series if nothing much moved; this can. Null if one of them can't be read.
    /// </summary>
    public static double? Closer(string a, string b)
    {
        try
        {
            var (x, y) = (PhotoImaging.Load(a, 1200), PhotoImaging.Load(b, 1200));
            // Points of about 2 pixels of the smaller one: compression hardly touches those, a hand that moved does.
            var side = Math.Clamp(Math.Min(Math.Max(x.PixelWidth, x.PixelHeight), Math.Max(y.PixelWidth, y.PixelHeight)) / 2, 96, 480) / 4 * 4;
            var (p, q) = (Edges(Grey(x, side, side), side), Edges(Grey(y, side, side), side));
            double pq = 0, pp = 0, qq = 0;
            for (var i = 0; i < p.Length; i++) { pq += p[i] * q[i]; pp += p[i] * p[i]; qq += q[i] * q[i]; }
            return pp == 0 || qq == 0 ? null : pq / Math.Sqrt(pp * qq);
        }
        catch { return null; }
    }

    /// <summary>What is left of a picture after its surroundings (5×5) are taken away.</summary>
    private static float[] Edges(byte[] v, int side)
    {
        var r = new float[v.Length];
        for (var y = 2; y < side - 2; y++)
            for (var x = 2; x < side - 2; x++)
            {
                var sum = 0;
                for (var j = -2; j <= 2; j++) for (var i = -2; i <= 2; i++) sum += v[(y + j) * side + x + i];
                r[y * side + x] = v[y * side + x] - sum / 25f;
            }
        return r;
    }

    // Measured on a real archive of 10,651 photos.
    /// <summary>Previews this alike may be copies; <see cref="Closer"/> decides (copies had 0.96 and more, shots of a series 0.2 to 0.93).</summary>
    public const double CopyWhole = 0.99, CopyDetail = 0.9, CopyCloser = 0.95;
    public const double ShotWhole = 0.95, ShotDetail = 0.4;
}
