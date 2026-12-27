using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Mediarium.Services;

/// <summary>Turns an upright, aligned face into its print, with SFace.</summary>
public sealed class FacePrinter
{
    private const int Side = 112;
    private readonly InferenceSession _sface;

    public FacePrinter(SessionOptions options) => _sface = new InferenceSession(FaceAi.Resource("sface_int8.onnx"), options);

    /// <param name="pixel">The colour at a point of the aligned 112×112 face.</param>
    /// <param name="step">How many pixels of the photo lie between two pixels of the aligned face.</param>
    public float[]? Make(Func<double, double, (float B, float G, float R)> pixel, double step) => SFace(_sface, pixel);

    private static float[]? SFace(InferenceSession s, Func<double, double, (float B, float G, float R)> pixel)
    {
        var t = new DenseTensor<float>(new[] { 1, 3, Side, Side });
        var span = t.Buffer.Span;
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                var (b, g, r) = pixel(x, y);
                var o = y * Side + x;
                span[o] = r; span[Side * Side + o] = g; span[2 * Side * Side + o] = b; // SFace takes red, green, blue
            }
        using var res = s.Run(new[] { NamedOnnxValue.CreateFromTensor("data", t) });
        var v = res.First().AsEnumerable<float>().ToArray();
        var n = Math.Sqrt(v.Sum(a => (double)a * a));
        if (n < 1e-9) return null;
        for (int i = 0; i < v.Length; i++) v[i] = (float)(v[i] / n);
        return v;
    }
}
