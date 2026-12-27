using Mediarium.Models;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using WinImg = Windows.Graphics.Imaging;

namespace Mediarium.Services;

/// <summary>A face found in a photo, with its "face print" (null when it could not be made).</summary>
public sealed record FoundFace(FaceBox Box, float[]? Print);

/// <summary>
/// Face finding and face prints with two small models that ship inside the exe (see Tools\FaceModels):
/// YuNet finds faces and their eyes, nose and mouth corners; SFace turns an upright, aligned face into
/// 128 numbers ("face print"). Two prints of the same person are close; <see cref="Similarity"/> compares them.
/// Everything runs on this computer.
/// </summary>
public static class FaceAi
{
    private const int N = 640;      // YuNet's fixed input size
    private const int MaxSide = 3000;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Lazy<(InferenceSession Detect, FacePrinter Print)?> Sessions = new(Open);

    public static bool Available => Sessions.Value != null;

    private static (InferenceSession, FacePrinter)? Open()
    {
        try
        {
            // One thread: the models are small (some 5 ms a look), more threads gain next to nothing and cost far more processor time.
            // Without this, threads of the runtime also keep a core busy each while they wait for the next picture.
            var opt = new SessionOptions
            {
                LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR,
                IntraOpNumThreads = 1,
            };
            opt.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
            return (new InferenceSession(Resource("yunet.onnx"), opt), new FacePrinter(opt));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return null;
        }
    }

    internal static byte[] Resource(string name)
    {
        using var s = typeof(FaceAi).Assembly.GetManifestResourceStream("facemodels/" + name)
            ?? throw new FileNotFoundException("Yüz modeli exe'de yok: " + name);
        using var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    /// <summary>1 = the same picture of a face, around 0 = unrelated faces.</summary>
    public static double Similarity(float[] a, float[] b) => FaceMatcher.Dot(a, b);

    /// <summary>
    /// Finds the faces in a photo and makes a print of each. The given boxes (faces already named, or drawn by hand)
    /// get a print too: <see cref="ScanResult.Given"/> has one entry per given box, in the same order. A box in which no eyes
    /// and mouth can be found (the back of a head, a pet) has none: such a print says nothing about who it is.
    /// Without the models, Windows' own face finder is used and there are no prints.
    /// </summary>
    public static async Task<ScanResult> ScanAsync(string path, IReadOnlyList<FaceBox> given, bool find = true)
    {
        // The first time the models are loaded (a moment): not on the caller's (window's) thread.
        if (!await Task.Run(() => Available))
        {
            var boxes = find ? await FaceFinder.FindAsync(path) : new List<FaceBox>();
            return new ScanResult(boxes.Select(b => new FoundFace(b, null)).ToList(), given.Select(b => new FoundFace(b, null)).ToList());
        }
        var (px, w, h, fullW, fullH) = await LoadAsync(path);
        await Gate.WaitAsync();
        try
        {
            return await Task.Run(() =>
            {
                var (detect, print) = Sessions.Value!.Value;
                var found = new List<(FaceBox Box, double[] Lm)>();
                if (find || given.Count > 0)
                    foreach (var d in Detect(detect, px, w, h))
                    {
                        // A little room around YuNet's tight box, like other photo programs show it.
                        const double pad = 0.08;
                        if (FaceBox.Clamp("", (d.X - d.W * pad) / w, (d.Y - d.H * pad) / h, d.W * (1 + 2 * pad) / w, d.H * (1 + 2 * pad) / h) is { } box)
                            found.Add((box, d.Lm));
                    }
                var faces = find
                    ? found.Select(f => new FoundFace(f.Box, Print(print, px, w, h, f.Lm))).OrderBy(f => f.Box.X).ToList()
                    : new List<FoundFace>();
                var givenFaces = new List<FoundFace>();
                foreach (var g in given)
                {
                    // The found face that is this box, if any; otherwise look for the eyes and mouth inside the box.
                    var match = found.Where(f => f.Box.Overlap(g) > 0.3).OrderByDescending(f => f.Box.Overlap(g)).Select(f => f.Lm).FirstOrDefault()
                                ?? Landmarks(detect, px, w, h, g.X * w, g.Y * h, g.W * w, g.H * h);
                    givenFaces.Add(new FoundFace(g, match != null ? Print(print, px, w, h, match) : null));
                }
                return new ScanResult(faces, givenFaces) { Width = fullW, Height = fullH };
            });
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return new ScanResult(new(), given.Select(b => new FoundFace(b, null)).ToList());
        }
        finally { Gate.Release(); }
    }

    public sealed record ScanResult(List<FoundFace> Found, List<FoundFace> Given)
    {
        /// <summary>The photo's size as it is shown (0 = not known).</summary>
        public int Width { get; init; }
        public int Height { get; init; }
    }

    /// <summary>The face (with some room around it) cut out of the photo, about <paramref name="size"/> pixels square. Null if unreadable.</summary>
    public static async Task<System.Windows.Media.Imaging.BitmapSource?> CropAsync(string path, FaceBox box, int size)
    {
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
            using var st = await file.OpenReadAsync();
            var dec = await WinImg.BitmapDecoder.CreateAsync(st);
            double w = dec.OrientedPixelWidth, h = dec.OrientedPixelHeight;
            // A square around the face, 1.6 times its size, in picture pixels.
            var side = Math.Max(box.W * w, box.H * h) * 1.6;
            double cx = (box.X + box.W / 2) * w, cy = (box.Y + box.H / 2) * h;
            var scale = Math.Min(1.0, size / side);
            uint sw = Math.Max(1, (uint)(w * scale)), sh = Math.Max(1, (uint)(h * scale));
            int x0 = (int)Math.Clamp((cx - side / 2) * scale, 0, sw - 1), y0 = (int)Math.Clamp((cy - side / 2) * scale, 0, sh - 1);
            int cw = (int)Math.Min(side * scale, sw - x0), ch = (int)Math.Min(side * scale, sh - y0);
            if (cw < 2 || ch < 2) return null;
            var turned = IsTurned(dec);
            var tr = new WinImg.BitmapTransform
            {
                ScaledWidth = turned ? sh : sw, ScaledHeight = turned ? sw : sh, InterpolationMode = WinImg.BitmapInterpolationMode.Fant,
                Bounds = new WinImg.BitmapBounds { X = (uint)x0, Y = (uint)y0, Width = (uint)cw, Height = (uint)ch },
            };
            var pd = await dec.GetPixelDataAsync(WinImg.BitmapPixelFormat.Bgra8, WinImg.BitmapAlphaMode.Premultiplied, tr,
                WinImg.ExifOrientationMode.RespectExifOrientation, WinImg.ColorManagementMode.DoNotColorManage);
            var px = pd.DetachPixelData();
            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(cw, ch, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, px, cw * 4);
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    // ---------- picture ----------
    /// <summary>The picture is stored on its side (a phone held upright). Windows scales it as it is stored and turns it afterwards:
    /// the width to scale to is then the height as shown, and the other way round. (Cut-outs are counted in the turned picture.)</summary>
    internal static bool IsTurned(WinImg.BitmapDecoder dec) => dec.OrientedPixelWidth != dec.PixelWidth;

    /// <summary>See <see cref="IsTurned"/>. False if the photo can't be read.</summary>
    public static async Task<bool> IsTurnedAsync(string path)
    {
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
            using var st = await file.OpenReadAsync();
            return IsTurned(await WinImg.BitmapDecoder.CreateAsync(st));
        }
        catch { return false; }
    }

    private static async Task<(byte[] Px, int W, int H, int FullW, int FullH)> LoadAsync(string path)
    {
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
        using var st = await file.OpenReadAsync();
        var dec = await WinImg.BitmapDecoder.CreateAsync(st);
        uint w = dec.OrientedPixelWidth, h = dec.OrientedPixelHeight;
        var s = Math.Min(1.0, (double)MaxSide / Math.Max(w, h));
        uint sw = Math.Max(1, (uint)(w * s)), sh = Math.Max(1, (uint)(h * s));
        var turned = IsTurned(dec);
        var tr = new WinImg.BitmapTransform
        {
            ScaledWidth = turned ? sh : sw, ScaledHeight = turned ? sw : sh,
            InterpolationMode = WinImg.BitmapInterpolationMode.Fant,
        };
        var pd = await dec.GetPixelDataAsync(WinImg.BitmapPixelFormat.Bgra8, WinImg.BitmapAlphaMode.Premultiplied, tr,
            WinImg.ExifOrientationMode.RespectExifOrientation, WinImg.ColorManagementMode.DoNotColorManage);
        return (pd.DetachPixelData(), (int)sw, (int)sh, (int)w, (int)h);
    }

    /// <summary>Colour at (x, y) with bilinear blending: blue, green, red.</summary>
    private static (float B, float G, float R) Sample(byte[] px, int w, int h, double x, double y)
    {
        x = Math.Clamp(x, 0, w - 1.001); y = Math.Clamp(y, 0, h - 1.001);
        int x0 = (int)x, y0 = (int)y, i00 = (y0 * w + x0) * 4, i01 = i00 + w * 4;
        double fx = x - x0, fy = y - y0;
        float L(int c) => (float)((px[i00 + c] * (1 - fx) + px[i00 + 4 + c] * fx) * (1 - fy) + (px[i01 + c] * (1 - fx) + px[i01 + 4 + c] * fx) * fy);
        return (L(0), L(1), L(2));
    }

    // ---------- finding faces (YuNet) ----------
    private sealed record Det(double X, double Y, double W, double H, double Score, double[] Lm);

    /// <summary>One look at the whole picture (big faces) and, for large pictures, overlapping tiles at up to 1920 px (small faces).</summary>
    private static List<Det> Detect(InferenceSession s, byte[] px, int w, int h)
    {
        var all = new List<Det>();
        var big = Math.Max(w, h);
        var scales = new List<double> { (double)N / big };
        var fine = Math.Min(1.0, 1920.0 / big);
        if (big * fine > N * 1.2) scales.Add(fine);
        const int overlap = 160, step = N - overlap;
        foreach (var sc in scales)
        {
            int sw = (int)Math.Ceiling(w * sc), sh = (int)Math.Ceiling(h * sc);
            for (int ty = 0; ty < Math.Max(1, sh - overlap); ty += step)
                for (int tx = 0; tx < Math.Max(1, sw - overlap); tx += step)
                    all.AddRange(RunDetector(s, px, w, h, tx / sc, ty / sc, 1 / sc, 0.75));
        }
        // Tiles overlap: keep the best of boxes that are the same face.
        var keep = new List<Det>();
        foreach (var d in all.OrderByDescending(d => d.Score))
            if (!keep.Any(k => Same(k, d))) keep.Add(d);
        return keep;
    }

    private static bool Same(Det a, Det b)
    {
        double ix = Math.Max(0, Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X));
        double iy = Math.Max(0, Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y));
        var inter = ix * iy;
        return inter / (a.W * a.H + b.W * b.H - inter) > 0.3 || inter > 0.6 * Math.Min(a.W * a.H, b.W * b.H);
    }

    /// <summary>Runs YuNet on a 640×640 window whose top-left is (x0, y0) in picture pixels, k picture pixels per input pixel.</summary>
    private static List<Det> RunDetector(InferenceSession s, byte[] px, int w, int h, double x0, double y0, double k, double minScore)
    {
        var t = new DenseTensor<float>(new[] { 1, 3, N, N });
        var span = t.Buffer.Span;
        for (int v = 0; v < N; v++)
        {
            var iy = y0 + v * k;
            if (iy < 0 || iy >= h) continue; // outside the picture: black
            for (int u = 0; u < N; u++)
            {
                var ix = x0 + u * k;
                if (ix < 0 || ix >= w) continue;
                var (B, G, R) = Sample(px, w, h, ix, iy);
                var o = v * N + u;
                span[o] = B; span[N * N + o] = G; span[2 * N * N + o] = R; // YuNet takes blue, green, red
            }
        }
        using var res = s.Run(new[] { NamedOnnxValue.CreateFromTensor("input", t) });
        var outp = res.ToDictionary(x => x.Name, x => x.AsEnumerable<float>().ToArray());
        var list = new List<Det>();
        foreach (var st in new[] { 8, 16, 32 })
        {
            int cols = N / st;
            float[] cls = outp[$"cls_{st}"], obj = outp[$"obj_{st}"], bb = outp[$"bbox_{st}"], kp = outp[$"kps_{st}"];
            for (int i = 0; i < cls.Length; i++)
            {
                var score = Math.Sqrt(Math.Clamp(cls[i], 0, 1) * Math.Clamp(obj[i], 0, 1));
                if (score < minScore) continue;
                int c = i % cols, r = i / cols;
                double cx = (c + bb[i * 4]) * st, cy = (r + bb[i * 4 + 1]) * st;
                double bw = Math.Exp(bb[i * 4 + 2]) * st, bh = Math.Exp(bb[i * 4 + 3]) * st;
                var lm = new double[10];
                for (int n = 0; n < 5; n++)
                {
                    lm[2 * n] = x0 + (kp[i * 10 + 2 * n] + c) * st * k;
                    lm[2 * n + 1] = y0 + (kp[i * 10 + 2 * n + 1] + r) * st * k;
                }
                list.Add(new Det(x0 + (cx - bw / 2) * k, y0 + (cy - bh / 2) * k, bw * k, bh * k, score, lm));
            }
        }
        return list;
    }

    /// <summary>The eyes, nose and mouth of the face inside a box (drawn by hand, or read from the file).</summary>
    private static double[]? Landmarks(InferenceSession s, byte[] px, int w, int h, double bx, double by, double bw, double bh)
    {
        // The face fills about half of the window, well inside the sizes YuNet finds.
        var side = Math.Max(bw, bh) * 2.2;
        double x0 = bx + bw / 2 - side / 2, y0 = by + bh / 2 - side / 2;
        var box = new FaceBox("", bx, by, bw, bh);
        var best = RunDetector(s, px, w, h, x0, y0, side / N, 0.65)
            .Where(d => new FaceBox("", d.X, d.Y, d.W, d.H).Overlap(box) > 0.25)
            .OrderByDescending(d => d.Score - Math.Sqrt(Math.Pow(d.X + d.W / 2 - (bx + bw / 2), 2) + Math.Pow(d.Y + d.H / 2 - (by + bh / 2), 2)) / side)
            .FirstOrDefault();
        return best?.Lm;
    }

    // ---------- face prints ----------
    // Where the eyes, nose and mouth corners sit in the 112×112 picture the print models expect.
    private static readonly double[] Ref = { 38.2946, 51.6963, 73.5318, 51.5014, 56.0252, 71.7366, 41.5493, 92.3655, 70.7299, 92.2041 };

    /// <summary>Turns, scales and moves the face so its eyes, nose and mouth land on <see cref="Ref"/>, then makes its print.</summary>
    private static float[]? Print(FacePrinter printer, byte[] px, int w, int h, double[] lm)
    {
        double ax = 0, ay = 0, bx = 0, by = 0;
        for (int i = 0; i < 5; i++) { ax += lm[2 * i]; ay += lm[2 * i + 1]; bx += Ref[2 * i]; by += Ref[2 * i + 1]; }
        ax /= 5; ay /= 5; bx /= 5; by /= 5;
        double sxx = 0, sxy = 0, var = 0;
        for (int i = 0; i < 5; i++)
        {
            double px1 = lm[2 * i] - ax, py1 = lm[2 * i + 1] - ay, qx = Ref[2 * i] - bx, qy = Ref[2 * i + 1] - by;
            sxx += px1 * qx + py1 * qy; sxy += px1 * qy - py1 * qx; var += px1 * px1 + py1 * py1;
        }
        if (var < 1e-6) return null;
        double p = sxx / var, q = sxy / var, d = p * p + q * q; // face -> 112 box: [p -q; q p] * point + t
        double tx = bx - (p * ax - q * ay), ty = by - (q * ax + p * ay);
        return printer.Make((x, y) =>
        {
            double ux = x - tx, uy = y - ty;
            return Sample(px, w, h, (p * ux + q * uy) / d, (-q * ux + p * uy) / d);
        }, 1 / Math.Sqrt(d));
    }

    // ---------- storing prints ----------
    public static byte[] ToBytes(float[] v)
    {
        var b = new byte[v.Length * 4];
        Buffer.BlockCopy(v, 0, b, 0, b.Length);
        return b;
    }

    public static float[] FromBytes(byte[] b)
    {
        var v = new float[b.Length / 4];
        Buffer.BlockCopy(b, 0, v, 0, v.Length * 4);
        return v;
    }
}
