using System.Diagnostics;
using System.Globalization;
using Mediarium.Data;
using Mediarium.Models;

namespace Mediarium.Services;

/// <summary>
/// Creates thumbnails (and reads duration / resolution) with FFmpeg in the background.
/// Output goes to %LocalAppData%\Mediarium\thumbs; source videos are only read.
/// </summary>
public sealed class ThumbnailService
{
    private readonly LibraryDb _db;
    public string? FfmpegPath { get; private set; }
    public string? FfprobePath { get; private set; }
    public bool Available => FfmpegPath != null;

    public ThumbnailService(LibraryDb db, string? configuredFolder)
    {
        _db = db;
        Locate(configuredFolder);
    }

    public void Locate(string? folder)
    {
        FfmpegPath = Find("ffmpeg.exe", folder);
        FfprobePath = Find("ffprobe.exe", folder);
    }

    private static string? Find(string exe, string? folder)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(folder)) candidates.Add(Path.Combine(folder, exe));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, exe));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "ffmpeg", exe));
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            candidates.Add(Path.Combine(dir.Trim(), exe));
        var found = candidates.FirstOrDefault(File.Exists);
        return found == null ? null : ResolveScoopShim(found);
    }

    /// <summary>Scoop puts a small launcher in "shims"; use the real exe so processes can be stopped cleanly.</summary>
    private static string ResolveScoopShim(string exe)
    {
        try
        {
            var shim = Path.ChangeExtension(exe, ".shim");
            if (!File.Exists(shim)) return exe;
            foreach (var line in File.ReadAllLines(shim))
            {
                var kv = line.Split('=', 2, StringSplitOptions.TrimEntries);
                if (kv.Length == 2 && kv[0] == "path")
                {
                    var real = kv[1].Trim('"');
                    if (File.Exists(real)) return real;
                }
            }
        }
        catch { }
        return exe;
    }

    /// <summary>While false, archived files get no thumbnail on disk (it would show them to anyone looking in the data folder).</summary>
    public static volatile bool ArchiveOpen;

    public static string ThumbPath(MediaItem m) => Path.Combine(LibraryDb.ThumbDir, $"{m.Id}.jpg");

    /// <summary>Processes every item that has no thumbnail yet. Visible items can be pushed to the front.</summary>
    public async Task RunAsync(IReadOnlyList<MediaItem> items, Func<MediaItem?> nextPriority,
        Action<MediaItem> onDone, IProgress<(int done, int total)>? progress, CancellationToken ct)
    {
        // Without FFmpeg only pictures (and songs with a cover picture in their folder) can get thumbnails.
        var queue = new Queue<MediaItem>(items.Where(i => i.ThumbState == 0 && !i.Missing && i.Id > 0
            && (Available || i.Kind == MediaKind.Photo || (i.Kind == MediaKind.Audio && i.CoverPath != null))));
        int total = queue.Count, done = 0;
        var gate = new object();
        var claimed = new HashSet<long>();

        MediaItem? Next()
        {
            lock (gate)
            {
                for (var p = nextPriority(); p != null; p = nextPriority())
                    if (p.ThumbState == 0 && !p.Missing && (!p.Archived || ArchiveOpen) && claimed.Add(p.Id)) return p;
                while (queue.Count > 0)
                {
                    var q = queue.Dequeue();
                    if (q.ThumbState == 0 && (!q.Archived || ArchiveOpen) && claimed.Add(q.Id)) return q;
                }
                return null;
            }
        }

        // Few parallel jobs: on a spinning disk more readers only make every read slower.
        int workers = Math.Clamp(Environment.ProcessorCount / 4, 2, 3);
        var tasks = Enumerable.Range(0, workers).Select(_ => Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested && Next() is { } item)
            {
                await ProcessAsync(item, ct).ConfigureAwait(false);
                _db.SaveProbe(item);
                onDone(item);
                progress?.Report((Interlocked.Increment(ref done), total));
            }
        }, ct)).ToArray();
        try { await Task.WhenAll(tasks).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }

    private async Task ProcessAsync(MediaItem m, CancellationToken ct)
    {
        try
        {
            if (m.Kind == MediaKind.Photo)
            {
                // Pictures: Windows' own decoder (fast, upright). FFmpeg only if Windows can't read the format.
                try
                {
                    (m.Width, m.Height) = PhotoImaging.Size(m.Path);
                    PhotoImaging.SaveJpeg(PhotoImaging.Load(m.Path, 400), ThumbPath(m));
                }
                catch when (FfmpegPath != null)
                {
                    await RunAsync(FfmpegPath, ct, "-hide_banner", "-loglevel", "error", "-nostdin", "-i", m.Path,
                        "-frames:v", "1", "-vf", "scale=400:-2:flags=bilinear,format=yuvj420p", "-q:v", "4", "-y", ThumbPath(m));
                }
            }
            else if (m.Kind == MediaKind.Audio)
            {
                if (FfprobePath != null && m.Duration <= 0)
                {
                    var o = await RunAsync(FfprobePath, ct, "-v", "error", "-show_entries", "format=duration", "-of", "default=nw=1", m.Path);
                    foreach (var line in o.Split('\n', StringSplitOptions.TrimEntries))
                        if (line.StartsWith("duration=") && double.TryParse(line[9..], NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                            m.Duration = d;
                }
                // The cover picture inside the song; otherwise the album's folder.jpg / cover.jpg.
                var outFile = ThumbPath(m);
                if (FfmpegPath != null)
                    await RunAsync(FfmpegPath, ct, "-hide_banner", "-loglevel", "error", "-nostdin", "-i", m.Path,
                        "-an", "-sn", "-frames:v", "1", "-vf", "scale=400:-2:flags=bicubic,format=yuvj420p", "-q:v", "4", "-y", outFile);
                if (!File.Exists(outFile) && m.CoverPath != null && File.Exists(m.CoverPath))
                    PhotoImaging.SaveJpeg(PhotoImaging.Load(m.CoverPath, 400), outFile);
            }
            else if (FfmpegPath == null) return; // no FFmpeg: videos keep waiting
            else
            {
                if (FfprobePath != null && m.Duration <= 0)
                {
                    var o = await RunAsync(FfprobePath, ct, "-v", "error", "-select_streams", "v:0",
                        "-show_entries", "stream=width,height:format=duration", "-of", "default=nw=1", m.Path);
                    foreach (var line in o.Split('\n', StringSplitOptions.TrimEntries))
                    {
                        var kv = line.Split('=', 2);
                        if (kv.Length != 2) continue;
                        if (kv[0] == "width" && int.TryParse(kv[1], out var w)) m.Width = w;
                        else if (kv[0] == "height" && int.TryParse(kv[1], out var h)) m.Height = h;
                        else if (kv[0] == "duration" && double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) m.Duration = d;
                    }
                }
                // Grab a frame about a fifth into the video (skips black intros).
                var at = m.Duration > 0 ? m.Duration * 0.2 : 5;
                var outFile = ThumbPath(m);
                await RunAsync(FfmpegPath!, ct, "-hide_banner", "-loglevel", "error",
                    "-nostdin", "-noaccurate_seek", "-ss", at.ToString("0.###", CultureInfo.InvariantCulture), "-i", m.Path,
                    "-an", "-sn", "-frames:v", "1", "-vf", "scale=320:-2:flags=bilinear,format=yuvj420p", "-q:v", "5", "-y", outFile);
                if (!File.Exists(outFile)) // seeking failed (short or odd file): take the first frame
                    await RunAsync(FfmpegPath!, ct, "-hide_banner", "-loglevel", "error", "-i", m.Path,
                        "-an", "-sn", "-frames:v", "1", "-vf", "scale=320:-2:flags=bilinear,format=yuvj420p", "-q:v", "5", "-y", outFile);
            }
            m.ThumbState = File.Exists(ThumbPath(m)) ? 1 : 2;
        }
        catch (OperationCanceledException) { throw; }
        catch { m.ThumbState = 2; }
    }

    private static async Task<string> RunAsync(string exe, CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardInput.Close(); // FFmpeg must never wait for keyboard input
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        _ = p.StandardError.ReadToEndAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try { await p.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            if (ct.IsCancellationRequested) throw;
        }
        return await stdout;
    }
}
