using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Mediarium.Services;

/// <summary>
/// What a video looks like over time: for each of its key frames the moment and a 128-bit outline of the picture. Small enough
/// to compare a video with thousands of others, and it does not care about size, codec, brightness or black borders.
/// </summary>
public sealed class VideoLook
{
    public float[] Times { get; private init; } = Array.Empty<float>();
    private UInt128[] Bits { get; init; } = Array.Empty<UInt128>();
    public int Count => Times.Length;

    /// <summary>Of 128 bits: two frames this close may show the same moment.</summary>
    private const int Near = 21;
    /// <summary>Copies made by other encoders have their key frames at other moments, a few seconds apart.</summary>
    private const float Slack = 4;
    /// <summary>Guesses below this are not worth reading the files for.</summary>
    private const double Worth = 0.3;

    public static VideoLook From(List<float> times, List<byte[]> frames)
    {
        var box = Picture.Inside(frames);
        var (t, b) = (new List<float>(), new List<UInt128>());
        for (var i = 0; i < frames.Count; i++)
            if (Picture.Outline(frames[i], box) is { } bits) { t.Add(times[i]); b.Add(bits); }
        return new VideoLook { Times = t.ToArray(), Bits = b.ToArray() };
    }

    public byte[] ToBytes()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        for (var i = 0; i < Count; i++) { w.Write(Times[i]); w.Write((ulong)Bits[i]); w.Write((ulong)(Bits[i] >> 64)); }
        return ms.ToArray();
    }

    public static VideoLook FromBytes(byte[] data)
    {
        var n = data.Length / 20;
        var (t, b) = (new float[n], new UInt128[n]);
        for (var i = 0; i < n; i++)
        {
            t[i] = BitConverter.ToSingle(data, i * 20);
            b[i] = new UInt128(BitConverter.ToUInt64(data, i * 20 + 12), BitConverter.ToUInt64(data, i * 20 + 4));
        }
        return new VideoLook { Times = t, Bits = b };
    }

    private static int Apart(UInt128 a, UInt128 b)
    {
        var x = a ^ b;
        return BitOperations.PopCount((ulong)x) + BitOperations.PopCount((ulong)(x >> 64));
    }

    /// <summary>
    /// Looks for the moment at which <paramref name="part"/> starts inside <paramref name="whole"/> (0 for a copy of the same length):
    /// up to three guesses, the best first. The score says how well the key frames agree from there on (1 = all the same); it is only
    /// a hint, <see cref="VideoCompare"/> decides.
    /// </summary>
    public static List<(double Score, double Offset)> Find(VideoLook part, VideoLook whole)
    {
        var found = new List<(double Score, double Offset)>();
        if (part.Count < 3 || whole.Count < 3) return found;
        // Every pair of like frames votes for its time difference; a real copy gets its votes for one and the same.
        Dictionary<int, double>? votes = null;
        for (var i = 0; i < part.Count; i++)
        {
            var (bits, time) = (part.Bits[i], part.Times[i]);
            for (var j = 0; j < whole.Bits.Length; j++)
            {
                var d = Apart(bits, whole.Bits[j]);
                if (d > Near) continue;
                var slot = (int)MathF.Floor((whole.Times[j] - time) / 2);
                votes ??= new();
                votes[slot] = votes.GetValueOrDefault(slot) + 1 + Near - d;
            }
        }
        if (votes == null) return found;
        foreach (var slot in votes.Keys.OrderByDescending(k => votes[k] + votes.GetValueOrDefault(k + 1)).Take(6))
        {
            var middle = slot * 2 + 2.0;
            double sum = 0, weight = 0;
            for (var i = 0; i < part.Count; i++)
                for (var j = whole.FirstAt(part.Times[i] + middle - 3); j < whole.Count && whole.Times[j] <= part.Times[i] + middle + 3; j++)
                    if (Apart(part.Bits[i], whole.Bits[j]) is var d && d <= Near)
                    {
                        double w = (1 + Near - d) * (1 + Near - d);
                        sum += w * (whole.Times[j] - part.Times[i]); weight += w;
                    }
            if (weight == 0) continue;
            var offset = sum / weight;
            var (total, n) = (0.0, 0);
            for (var i = 0; i < part.Count; i++)
            {
                var at = part.Times[i] + offset;
                if (at < whole.Times[0] - 3 || at > whole.Times[^1] + 3) continue;
                // The key frame nearest to that moment, and any other within a few seconds of it.
                var next = whole.FirstAt(at);
                var least = 128;
                if (next < whole.Count) least = Apart(part.Bits[i], whole.Bits[next]);
                if (next > 0) least = Math.Min(least, Apart(part.Bits[i], whole.Bits[next - 1]));
                for (var j = whole.FirstAt(at - Slack); j < whole.Count && whole.Times[j] <= at + Slack; j++) least = Math.Min(least, Apart(part.Bits[i], whole.Bits[j]));
                total += 1 - least / 64.0;
                n++;
            }
            if (n >= 3) found.Add((total / n, offset));
        }
        var best = new List<(double Score, double Offset)>();
        foreach (var f in found.OrderByDescending(f => f.Score))
            if (f.Score >= Worth && best.Count < 3 && best.All(b => Math.Abs(b.Offset - f.Offset) > 3)) best.Add(f);
        return best;
    }

    /// <summary>The first frame at or after a moment.</summary>
    private int FirstAt(double time)
    {
        var i = Array.BinarySearch(Times, (float)time);
        if (i < 0) return ~i;
        while (i > 0 && Times[i - 1] == Times[i]) i--;
        return i;
    }
}

/// <summary>Small grey pictures (<see cref="W"/>×<see cref="H"/>) and how alike they are.</summary>
public static class Picture
{
    public const int W = 64, H = 36, Size = W * H;

    /// <summary>The picture without its black borders (the same for all frames of a video).</summary>
    public static (int X0, int Y0, int X1, int Y1) Inside(IReadOnlyList<byte[]> frames)
    {
        var (cols, rows) = (new double[W], new double[H]);
        foreach (var f in frames)
            for (var y = 0; y < H; y++)
                for (var x = 0; x < W; x++) { cols[x] += f[y * W + x]; rows[y] += f[y * W + x]; }
        const double dark = 20;
        var n = Math.Max(1, frames.Count);
        static (int, int) Range(double[] sums, double limit)
        {
            var (a, b) = (0, sums.Length);
            while (a < b && sums[a] < limit) a++;
            while (b > a && sums[b - 1] < limit) b--;
            return b - a < sums.Length * 0.3 ? (0, sums.Length) : (a, b);
        }
        var (x0, x1) = Range(cols, dark * n * H);
        var (y0, y1) = Range(rows, dark * n * W);
        return (x0, y0, x1, y1);
    }

    /// <summary>The inside of a frame as width × height averages.</summary>
    private static float[] Shrink(byte[] f, (int X0, int Y0, int X1, int Y1) box, int width, int height)
    {
        // Average over exact (fractional) areas, first along x, then along y.
        var (bw, bh) = (box.X1 - box.X0, box.Y1 - box.Y0);
        var lines = new float[H * width];
        for (var x = 0; x < width; x++)
        {
            var (a, b) = (box.X0 + (double)x * bw / width, box.X0 + (double)(x + 1) * bw / width);
            for (var s = (int)a; s < b; s++)
            {
                var w = (float)((Math.Min(s + 1, b) - Math.Max(s, a)) / (b - a));
                for (var y = box.Y0; y < box.Y1; y++) lines[y * width + x] += f[y * W + Math.Min(s, W - 1)] * w;
            }
        }
        var r = new float[width * height];
        for (var y = 0; y < height; y++)
        {
            var (a, b) = (box.Y0 + (double)y * bh / height, box.Y0 + (double)(y + 1) * bh / height);
            for (var s = (int)a; s < b; s++)
            {
                var w = (float)((Math.Min(s + 1, b) - Math.Max(s, a)) / (b - a));
                for (var x = 0; x < width; x++) r[y * width + x] += lines[Math.Min(s, H - 1) * width + x] * w;
            }
        }
        return r;
    }

    /// <summary>One bit for each of 16×8 areas: lighter than the middle one or not. Null for a (nearly) empty picture.</summary>
    public static UInt128? Outline(byte[] frame, (int, int, int, int) box)
    {
        var v = Shrink(frame, box, 16, 8);
        if (Spread(v) < 5) return null;
        var middle = v.Order().Skip(63).Take(2).Average();
        UInt128 bits = 0;
        for (var i = 0; i < 128; i++) if (v[i] > middle) bits |= UInt128.One << i;
        return bits;
    }

    private static double Spread(float[] v)
    {
        var mean = v.Average();
        return Math.Sqrt(v.Average(x => (x - mean) * (x - mean)));
    }

    /// <summary>The inside of a frame in a form that can be compared (see <see cref="Alike"/>). Null for a (nearly) empty picture.</summary>
    public static float[]? Ready(byte[] frame, (int, int, int, int) box, double least = 6)
    {
        var v = Shrink(frame, box, 32, 18);
        if (Spread(v) < least) return null;
        var mean = v.Average();
        var length = (float)Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)));
        for (var i = 0; i < v.Length; i++) v[i] = (v[i] - mean) / length;
        return v;
    }

    /// <summary>1 = the same picture (whatever its brightness and contrast), about 0 = nothing in common.</summary>
    public static double Alike(float[] a, float[] b) => System.Numerics.Tensors.TensorPrimitives.Dot(a, b);
}

/// <summary>Reads pictures out of videos with FFmpeg. The files are only read.</summary>
public sealed class VideoCompare(string ffmpeg)
{
    /// <summary>All key frames. The whole file has to be read for this, but hardly anything decoded.</summary>
    public async Task<VideoLook?> LookAsync(string file, CancellationToken ct)
    {
        var (frames, said) = await RunAsync(ct, TimeSpan.FromMinutes(10), "-loglevel", "info", "-nostats", "-skip_frame", "nokey", "-an", "-sn", "-dn", "-threads", "2", "-i", file,
            "-map", "0:v:0", "-vf", $"scale={Picture.W}:{Picture.H}:flags=area,format=gray,showinfo=checksum=0", "-fps_mode", "passthrough", "-f", "rawvideo", "pipe:1");
        var times = new List<float>();
        foreach (var line in said.Split('\n'))
        {
            var at = line.IndexOf("pts_time:", StringComparison.Ordinal);
            if (at < 0) continue;
            var text = line.AsSpan(at + 9).TrimStart();
            var end = text.IndexOf(' ');
            times.Add(float.TryParse(end < 0 ? text : text[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out var t) ? t : times.LastOrDefault());
        }
        var n = Math.Min(times.Count, frames.Count);
        return n == 0 ? null : VideoLook.From(times.Take(n).ToList(), frames.Take(n).ToList());
    }

    /// <summary>How far a copy may be shifted against what the caller expects, in seconds.</summary>
    public const double Reach = 5;
    private const double Step = 0.2;

    /// <summary>
    /// Compares a video with the place in another one where it should be found: five moments of the first, each looked up in a few
    /// seconds of the second. Only one and the same shift for all of them counts, so two scenes in the same room don't pass.
    /// </summary>
    /// <param name="offset">Where the start of <paramref name="part"/> should be in <paramref name="whole"/>, give or take <see cref="Reach"/>.</param>
    /// <returns>How alike they are (1 = the same) and the exact shift, or null if they could not be read.</returns>
    public async Task<(double Alike, double Offset)?> CompareAsync(string part, double partLength, string whole, double wholeLength, double offset, CancellationToken ct)
    {
        var from = Math.Max(0, -offset);
        var to = Math.Min(partLength, wholeLength - offset);
        if (to - from < 3) return null;
        var moments = new[] { .5, .25, .8, .1, .65 }.Select(p => from + (to - from) * p).ToArray();
        var wanted = await StillsAsync(part, moments, ct);
        if (wanted == null) return null;
        var boxA = Picture.Inside(wanted);
        var full = (0, 0, Picture.W, Picture.H);
        var width = (int)(Reach * 2 / Step) + 1;
        var (sum, seen) = (new double[width], 0);
        for (var i = 0; i < moments.Length; i++)
        {
            var start = moments[i] + offset - Reach;
            var skip = start < 0 ? (int)Math.Ceiling(-start / Step) : 0;
            var strip = await StripAsync(whole, Math.Max(0, start + skip * Step), width - skip, ct);
            if (strip.Count == 0) continue;
            var boxB = Picture.Inside(strip);
            // With and without the black borders: on dark scenes the borders can't be told for sure.
            var pairs = new[] { (Picture.Ready(wanted[i], boxA), boxB), (Picture.Ready(wanted[i], full), full) };
            if (pairs[1].Item1 == null) continue; // a black moment says nothing
            var row = new double[width];
            for (var k = 0; k < strip.Count && k + skip < width; k++)
                foreach (var (a, box) in pairs)
                    if (a != null && Picture.Ready(strip[k], box) is { } b) row[k + skip] = Math.Max(row[k + skip], Picture.Alike(a, b));
            for (var k = 0; k < width; k++) // the sampled moments may lie next to each other's
                sum[k] += Math.Max(row[k], Math.Max(k > 0 ? row[k - 1] : 0, k + 1 < width ? row[k + 1] : 0));
            seen++;
            if (seen == 2 && sum.Max() / seen < 0.6) break; // clearly something else: don't read on
        }
        if (seen == 0) return null;
        var best = Array.IndexOf(sum, sum.Max());
        return (sum[best] / seen, offset - Reach + best * Step);
    }

    /// <summary>Single frames at the given moments.</summary>
    private async Task<List<byte[]>?> StillsAsync(string file, double[] moments, CancellationToken ct)
    {
        var args = new List<string> { "-loglevel", "error", "-threads", "1" };
        var chain = new StringBuilder();
        for (var i = 0; i < moments.Length; i++)
        {
            args.AddRange(new[] { "-ss", Sec(moments[i]), "-an", "-sn", "-dn", "-threads", "2", "-i", file });
            chain.Append($"[{i}:v:0]trim=end_frame=1,setpts=0,scale={Picture.W}:{Picture.H}:flags=area,format=gray,setsar=1[v{i}];");
        }
        chain.Append(string.Concat(moments.Select((_, i) => $"[v{i}]"))).Append($"concat=n={moments.Length}:v=1[o]");
        args.AddRange(new[] { "-filter_complex", chain.ToString(), "-map", "[o]", "-fps_mode", "passthrough", "-f", "rawvideo", "pipe:1" });
        var (frames, _) = await RunAsync(ct, TimeSpan.FromMinutes(1), args.ToArray());
        return frames.Count == moments.Length ? frames : null;
    }

    /// <summary>A few seconds, one frame every <see cref="Step"/>.</summary>
    private async Task<List<byte[]>> StripAsync(string file, double start, int count, CancellationToken ct) =>
        (await RunAsync(ct, TimeSpan.FromMinutes(1), "-loglevel", "error", "-ss", Sec(start), "-t", Sec(count * Step + 1), "-an", "-sn", "-dn", "-threads", "2", "-i", file,
            "-map", "0:v:0", "-vf", $"fps={1 / Step:0}:round=near,scale={Picture.W}:{Picture.H}:flags=area,format=gray", "-frames:v", count.ToString(), "-f", "rawvideo", "pipe:1")).Frames;

    private static string Sec(double s) => s.ToString("0.###", CultureInfo.InvariantCulture);

    private async Task<(List<byte[]> Frames, string Said)> RunAsync(CancellationToken ct, TimeSpan limit, params string[] args)
    {
        var psi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false, CreateNoWindow = true, StandardErrorEncoding = Encoding.UTF8,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-nostdin");
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { } // it may be finished already
        p.StandardInput.Close();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(limit);
        var frames = new List<byte[]>();
        try
        {
            var said = p.StandardError.ReadToEndAsync(stop.Token);
            var from = p.StandardOutput.BaseStream;
            while (true)
            {
                var f = new byte[Picture.Size];
                if (await from.ReadAtLeastAsync(f, f.Length, throwOnEndOfStream: false, stop.Token) < f.Length) break;
                frames.Add(f);
            }
            var text = await said;
            await p.WaitForExitAsync(stop.Token);
            return (frames, text);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            ct.ThrowIfCancellationRequested();
            return (new List<byte[]>(), ""); // took too long: treated as unreadable
        }
    }
}
