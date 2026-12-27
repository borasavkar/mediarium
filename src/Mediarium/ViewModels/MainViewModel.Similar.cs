using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Mediarium.Models;
using Mediarium.Services;

namespace Mediarium.ViewModels;

public enum AlikeKind
{
    /// <summary>The same video or photo in another file.</summary>
    Copy,
    /// <summary>One video is a piece of the other.</summary>
    Piece,
    /// <summary>Photos taken one after another.</summary>
    Shot,
}

/// <summary>Two files that show the same. Shift: where A starts in B, in seconds. Not sure: the user should look before deleting one.</summary>
public sealed record AlikePair(MediaItem A, MediaItem B, AlikeKind Kind, double Shift, bool Sure = true);

/// <summary>What the app suggests for a video of which there are copies.</summary>
public enum AlikeAdvice { None, Keep, Delete }

/// <summary>One file of a group.</summary>
public sealed class AlikeFile(MediaItem item, string note, bool spare, AlikeAdvice advice = AlikeAdvice.None, string why = "") : Observable
{
    public MediaItem Item { get; } = item;
    /// <summary>Where a piece is in the longer video.</summary>
    public string Note { get; } = note;
    /// <summary>A better copy of it is in the group.</summary>
    public bool Spare { get; } = spare;
    public AlikeAdvice Advice { get; } = advice;
    public string AdviceText => Advice switch { AlikeAdvice.Keep => "TUT", AlikeAdvice.Delete => "SİLİNEBİLİR", _ => "" };
    /// <summary>It can go, but the user should look first: such a file is never marked for them.</summary>
    public bool LookFirst => Advice == AlikeAdvice.Delete && !Spare;
    /// <summary>The reason for the advice.</summary>
    public string Why { get; } = why;
    public string Details => string.Join(" · ", new[] { Item.DurationText, Item.ResolutionText, Item.Extension.TrimStart('.').ToUpperInvariant() }.Where(t => t.Length > 0));

    private bool _marked;
    public bool Marked { get => _marked; set => Set(ref _marked, value); }
}

/// <summary>Files that show the same: those to keep first, those that can go last.</summary>
public sealed class AlikeGroup
{
    public List<AlikeFile> Files { get; }
    public string Header { get; }
    /// <summary>The place in the list: certain copies first, then what the user has to look at.</summary>
    public int Rank { get; }
    /// <summary>Bytes in copies of which a better one is there.</summary>
    public long Spare => Files.Where(f => f.Spare).Sum(f => f.Item.Size);

    public AlikeGroup(List<AlikePair> pairs)
    {
        // The best: most picture points; then the smallest file of videos, the biggest of photos.
        var items = pairs.SelectMany(p => new[] { p.A, p.B }).Distinct()
            .OrderByDescending(Points).ThenBy(m => m.IsPhoto ? -m.Size : m.Size).ThenByDescending(m => m.Rating).ThenBy(m => m.Path.Length).ToList();
        var pieces = pairs.Where(p => p.Kind == AlikeKind.Piece).ToList();
        var kept = new HashSet<MediaItem>();
        var better = new Dictionary<MediaItem, MediaItem>(); // a video that can go -> the copy that stays
        Files = new();
        foreach (var m in items)
        {
            // Spare only if it was compared with a kept file itself, not just with a neighbour of one.
            var stays = pairs.Where(p => p.Kind == AlikeKind.Copy && p.Sure && (p.A == m && kept.Contains(p.B) || p.B == m && kept.Contains(p.A)))
                .Select(p => p.A == m ? p.B : p.A).MinBy(items.IndexOf);
            // A video whose resolution isn't known can't be judged.
            if (stays != null && !m.IsPhoto && Points(m) == 0) stays = null;
            var spare = stays != null;
            if (stays == null) kept.Add(m);
            else if (!m.IsPhoto)
            {
                better[m] = stays;
                spare = m.Duration - stays.Duration <= LongerBy; // has something the other one lacks: the user looks first
            }
            var note = "";
            if (pieces.Where(p => (p.A.Duration <= p.B.Duration ? p.A : p.B) == m).MinBy(p => items.IndexOf(p.A == m ? p.B : p.A)) is { } piece)
            {
                var (whole, start) = piece.A == m ? (piece.B, piece.Shift) : (piece.A, -piece.Shift);
                var (from, to) = (Math.Max(0, start), Math.Min(whole.Duration, start + m.Duration));
                note = $"Parça: {Clock(from)} – {Clock(to)} arası, \"{whole.Title}\" içinde";
            }
            Files.Add(new AlikeFile(m, note, spare));
        }
        var maybe = LessCertain(pairs, items, better);
        Files = Files.Select(f => maybe.TryGetValue(f.Item, out var m) ? new AlikeFile(f.Item, f.Note, false, AlikeAdvice.Delete, m.Why)
            : Advise(f, better) is { Advice: not AlikeAdvice.None } sure ? sure
            : maybe.Values.FirstOrDefault(x => x.Stays == f.Item) is { Stays: not null } k ? new AlikeFile(f.Item, f.Note, false, AlikeAdvice.Keep, k.StaysWhy) : f)
            .OrderBy(f => f.Advice switch { AlikeAdvice.Keep => 0, AlikeAdvice.None => 1, _ => 2 }).ToList(); // what stays above, what can go below
        var noun = items[0].IsPhoto ? "fotoğraf" : "video";
        (Rank, var what) = !pairs.All(p => p.Sure) ? (2, "kopya olabilir, silmeden önce bakın") : pairs.All(p => p.Kind == AlikeKind.Copy) ? (0, "kopya")
            : pairs.Any(p => p.Kind == AlikeKind.Shot) ? (4, "benzer kareler") : pieces.Count == pairs.Count ? (3, "biri ötekinin parçası") : (1, "kopya ve parça");
        Header = $"{items.Count} {noun} · {what}";
        if (items[0].Artists is { Length: > 0 } who) Header += $" · {who}";
    }

    /// <summary>Copies may differ a little in length; from this many seconds on the longer one is not marked for deleting without a look.</summary>
    private const double LongerBy = 3;

    /// <summary>The size of the picture. Of videos in blocks of 16: 1080 and 1088 lines, or 852 and 854 points, are the same resolution.</summary>
    private static long Points(MediaItem m) => m.IsPhoto ? (long)m.Width * m.Height : (long)Math.Round(m.Width / 16.0) * (long)Math.Round(m.Height / 16.0);

    /// <summary>
    /// What could go among videos that are only probably copies, or of which one is a piece of the other. Of a piece nothing is lost
    /// if the longer one is as good; a better picture wins over a little more length. A file that stays for one never goes for another.
    /// </summary>
    private static Dictionary<MediaItem, (MediaItem Stays, string Why, string StaysWhy)> LessCertain(List<AlikePair> pairs, List<MediaItem> items, Dictionary<MediaItem, MediaItem> better)
    {
        var maybe = new Dictionary<MediaItem, (MediaItem Stays, string Why, string StaysWhy)>();
        foreach (var p in pairs.Where(p => p.Kind == AlikeKind.Piece || p.Kind == AlikeKind.Copy && !p.Sure).OrderBy(p => p.Sure ? 0 : 1))
        {
            if (p.A.IsPhoto || Points(p.A) == 0 || Points(p.B) == 0) continue;
            var (stays, goes) = items.IndexOf(p.A) < items.IndexOf(p.B) ? (p.A, p.B) : (p.B, p.A);
            var inside = false;
            if (p.Kind == AlikeKind.Piece)
            {
                var (part, whole, start) = p.A.Duration <= p.B.Duration ? (p.A, p.B, p.Shift) : (p.B, p.A, -p.Shift);
                inside = Points(part) <= Points(whole);
                if (inside ? start < -LongerBy || start + part.Duration > whole.Duration + LongerBy : part.Duration < 0.9 * whole.Duration) continue;
                (stays, goes) = inside ? (whole, part) : (part, whole);
            }
            if (better.ContainsKey(goes) || maybe.ContainsKey(goes) || better.ContainsKey(stays) || maybe.ContainsKey(stays)
                || better.ContainsValue(goes) || maybe.Values.Any(x => x.Stays == goes)) continue;
            var (lower, same) = (Points(goes) < Points(stays), goes.Size == stays.Size);
            var why = lower ? "çözünürlüğü daha düşük" : inside ? "aynı çözünürlükte" : same ? "aynı çözünürlükte, aynı boyutta" : "aynı çözünürlükte, boyutu daha büyük";
            var staysWhy = lower ? "çözünürlüğü daha yüksek" : inside ? "aynı çözünürlükte" : same ? "aynı çözünürlükte, aynı boyutta" : "aynı çözünürlükte, boyutu daha küçük";
            var longer = goes.Duration - stays.Duration;
            maybe[goes] = (stays, "önce bakın · " + (inside ? "uzun olanın içinde var, " : longer > LongerBy ? $"{Clock(longer)} daha uzun ama " : "") + why, (inside ? "daha uzun, " : "") + staysWhy);
        }
        return maybe;
    }

    private static AlikeFile Advise(AlikeFile f, Dictionary<MediaItem, MediaItem> better)
    {
        var m = f.Item;
        if (better.TryGetValue(m, out var stays))
        {
            var why = Points(m) < Points(stays) ? "çözünürlüğü daha düşük" : m.Size > stays.Size ? "aynı çözünürlükte, boyutu daha büyük" : "aynı çözünürlükte, aynı boyutta";
            if (!f.Spare) why = $"önce bakın · {Clock(m.Duration - stays.Duration)} daha uzun ama {why}";
            return new AlikeFile(m, f.Note, f.Spare, AlikeAdvice.Delete, why);
        }
        var others = better.Where(b => b.Value == m).Select(b => b.Key).ToList();
        if (others.Count == 0) return f;
        var (higher, same) = (others.Any(o => Points(o) < Points(m)), others.Any(o => Points(o) == Points(m)));
        var reason = higher && same ? "çözünürlüğü en yüksek, aynı çözünürlükteki kopyadan küçük" : higher ? "çözünürlüğü daha yüksek"
            : others.Any(o => o.Size > m.Size) ? "aynı çözünürlükte, boyutu daha küçük" : "aynı çözünürlükte, aynı boyutta";
        return new AlikeFile(m, f.Note, f.Spare, AlikeAdvice.Keep, reason);
    }

    private static string Clock(double s) => TimeSpan.FromSeconds(s) is var t && t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
}

/// <summary>
/// Finds copies among the videos and among the photos. Videos are compared only with videos that share an artist: that leaves
/// few enough pairs to look at each one properly. What was read and compared is kept, so the next search only does what is new.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Videos this alike (see <see cref="VideoCompare"/>) are shown. Measured on a real library: copies have 0.92 and more, badly
    /// compressed or cropped ones 0.87 to 0.92, other videos with the same people in the same place up to 0.81.</summary>
    private const double SameVideo = 0.85, SureVideo = 0.9;
    private const string ComparedKey = "alike_done";

    /// <summary>The files of one kind that a search can look at: all that are shown, or only those in the list now.</summary>
    public List<MediaItem> AlikeScope(MediaKind kind, bool onlyList) =>
        (onlyList ? Items : _all).Where(m => m.Kind == kind && m.Id > 0 && !m.Missing && Visible(m) && InLibrary(m)).ToList();

    private static AlikeKind KindOfVideos(MediaItem a, MediaItem b) =>
        Math.Abs(a.Duration - b.Duration) <= Math.Max(3, 0.02 * Math.Max(a.Duration, b.Duration)) ? AlikeKind.Copy : AlikeKind.Piece;

    /// <summary>Copies found by earlier searches.</summary>
    public List<AlikePair> KnownAlikeVideos(IEnumerable<MediaItem> scope)
    {
        var byId = scope.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
        return _db.AlikeRows(MediaKind.Video).Where(r => r.State == AlikeState.Alike && byId.ContainsKey(r.A) && byId.ContainsKey(r.B))
            .Select(r => new AlikePair(byId[r.A], byId[r.B], KindOfVideos(byId[r.A], byId[r.B]), r.Shift, r.Score >= SureVideo)).ToList();
    }

    /// <summary>The user says these are not the same: they are not shown together again.</summary>
    public void KeepAlikeApart(IReadOnlyList<MediaItem> items)
    {
        if (items.Count < 2) return;
        _db.SaveAlike(items[0].Kind, items.SelectMany((a, i) => items.Skip(i + 1).Select(b => Row(a, b, AlikeState.UserSaysDifferent, 0, 0))).ToList());
    }

    private static AlikeRow Row(MediaItem a, MediaItem b, AlikeState state, double score, double shift) =>
        a.Id < b.Id ? new(a.Id, b.Id, state, score, shift) : new(b.Id, a.Id, state, score, -shift);

    private static (long, long) IdsOf(MediaItem a, MediaItem b) => a.Id < b.Id ? (a.Id, b.Id) : (b.Id, a.Id);

    // ---------- groups ----------
    /// <summary>Whether a file can still be shown (not deleted, not put in the archive meanwhile).</summary>
    public bool StillShown(MediaItem m) => !m.Missing && Visible(m) && InLibrary(m);

    /// <summary>Puts pairs together: if A is like B and B like C, the three are one group. Certain copies come first, among them the groups that free the most room.</summary>
    public static List<AlikeGroup> GroupAlike(IEnumerable<AlikePair> pairs)
    {
        var all = pairs.ToList();
        var boss = new Dictionary<MediaItem, MediaItem>();
        MediaItem Top(MediaItem m)
        {
            while (boss.TryGetValue(m, out var up) && up != m) m = up;
            return m;
        }
        foreach (var p in all)
        {
            var (a, b) = (Top(p.A), Top(p.B));
            boss.TryAdd(a, a);
            boss.TryAdd(b, b);
            if (a != b) boss[b] = a;
        }
        return all.GroupBy(p => Top(p.A)).Select(g => new AlikeGroup(g.ToList())).OrderBy(g => g.Rank).ThenByDescending(g => g.Spare).ThenBy(g => g.Files[0].Item.Title).ToList();
    }

    /// <summary>To the Recycle Bin, like deleting from the list. What was typed in the main window but not saved yet is saved first.</summary>
    public Task DeleteAlikeAsync(IReadOnlyList<MediaItem> items, IntPtr owner)
    {
        if (Edit.IsDirty) SaveEdit(offerMove: false);
        return DeleteAsync(items, owner);
    }

    public void ShowFile(MediaItem m) => ShowInFolder(m);

    /// <summary>Opens this file only, also when more are selected in the main window.</summary>
    public void PlayOne(MediaItem? m) { if (m != null) Play(m, alone: true); }

    // ---------- photos ----------
    /// <summary>Compares every photo with every other by their previews (seconds for ten thousand); where those are the same,
    /// the photos themselves decide between a copy and the next shot of a series. The answers are kept.</summary>
    /// <param name="shots">Also photos taken one after another, not only copies.</param>
    public async Task FindAlikePhotosAsync(List<MediaItem> scope, bool shots, IProgress<string> said, IProgress<AlikePair> found, CancellationToken ct)
    {
        said.Report("Fotoğraflar karşılaştırılıyor…");
        await Task.Run(async () =>
        {
            var known = _db.AlikeRows(MediaKind.Photo).ToDictionary(r => (r.A, r.B), r => r.State);
            var few = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = ct };
            var looks = new PhotoLook?[scope.Count];
            Parallel.For(0, scope.Count, few, i =>
            {
                var m = scope[i];
                if (m.ThumbState == 1 && m.Width > 0 && m.Height > 0) looks[i] = PhotoLook.From(ThumbnailService.ThumbPath(m), m.Width / (double)m.Height);
            });
            var likely = new ConcurrentBag<(MediaItem A, MediaItem B, double Look)>();
            Parallel.For(0, scope.Count, few, i =>
            {
                if (looks[i] is not { } a) return;
                for (var j = i + 1; j < scope.Count; j++)
                {
                    if (looks[j] is not { } b) continue;
                    var (whole, detail) = PhotoLook.Compare(a, b);
                    if (whole < PhotoLook.ShotWhole) continue;
                    var (x, y) = (scope[i], scope[j]);
                    var state = known.TryGetValue(IdsOf(x, y), out var s) ? s : (AlikeState?)null;
                    if (state == AlikeState.UserSaysDifferent) continue;
                    if (state == AlikeState.Alike) found.Report(new AlikePair(x, y, AlikeKind.Copy, 0));
                    else if (state == null && whole >= PhotoLook.CopyWhole && detail >= PhotoLook.CopyDetail) likely.Add((x, y, detail));
                    else if (shots && (detail >= PhotoLook.ShotDetail || x.Taken is { } t && y.Taken is { } u && (t - u).Duration().TotalSeconds < 10))
                        found.Report(new AlikePair(x, y, AlikeKind.Shot, 0));
                }
            });
            looks = null;
            var n = 0;
            foreach (var some in likely.OrderByDescending(p => p.Look).Chunk(4))
            {
                said.Report($"Aynı görünen fotoğraflar karşılaştırılıyor: {n:N0} / {likely.Count:N0} çift");
                await _fileLock.WaitAsync(ct); // not while tags are being written into them
                try { await Task.WhenAll(some.Select(p => Task.Run(() => Check(p.A, p.B)))); }
                finally { _fileLock.Release(); }
                n += some.Length;
            }

            void Check(MediaItem a, MediaItem b)
            {
                var close = File.Exists(a.Path) && File.Exists(b.Path) ? PhotoLook.Closer(a.Path, b.Path) : null;
                var copy = close >= PhotoLook.CopyCloser;
                if (close is { } c) _db.SaveAlike(MediaKind.Photo, new[] { Row(a, b, copy ? AlikeState.Alike : AlikeState.No, c, 0) });
                if (copy || shots) found.Report(new AlikePair(a, b, copy ? AlikeKind.Copy : AlikeKind.Shot, 0));
            }
        }, ct);
    }

    // ---------- videos ----------
    /// <summary>
    /// First sight: videos of one artist with about the same length and a like preview are compared at five moments. That finds
    /// copies in another size or format within minutes.
    /// With <paramref name="pieces"/>, each video is then read once from start to end, artist by artist, to find pieces cut out of longer ones too.
    /// </summary>
    /// <param name="found">Called for each new find, on the caller's thread.</param>
    public async Task FindAlikeVideosAsync(List<MediaItem> scope, bool pieces, IProgress<string> said, IProgress<AlikePair> found, CancellationToken ct)
    {
        if (_thumbs.FfmpegPath is not { } ffmpeg) throw new InvalidOperationException("FFmpeg bulunamadı; videolar karşılaştırılamaz. Ayarlar'dan yerini gösterebilirsiniz.");
        var compare = new VideoCompare(ffmpeg);
        scope = scope.Where(m => m.Duration > 3).ToList();
        var byArtist = scope.SelectMany(m => m.Get(Fields.Artist).Distinct(StringComparer.OrdinalIgnoreCase).Select(a => (Artist: a, Item: m)))
            .GroupBy(x => x.Artist, x => x.Item, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        await Task.Run(async () =>
        {
            var done = new ConcurrentDictionary<(long, long), AlikeState>(_db.AlikeRows(MediaKind.Video).Select(r => KeyValuePair.Create((r.A, r.B), r.State)));
            await FirstSightAsync(compare, byArtist, done, said, found, ct);
            if (pieces) await PiecesAsync(compare, byArtist, done, said, found, ct);
        }, ct);
    }

    private async Task FirstSightAsync(VideoCompare compare, Dictionary<string, List<MediaItem>> byArtist, ConcurrentDictionary<(long, long), AlikeState> done,
        IProgress<string> said, IProgress<AlikePair> found, CancellationToken ct)
    {
        said.Report("Önizlemeler karşılaştırılıyor…");
        var few = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = ct };
        var looks = new ConcurrentDictionary<MediaItem, float[]>();
        Parallel.ForEach(byArtist.Values.SelectMany(g => g).Distinct().Where(m => m.ThumbState == 1), few, m =>
        {
            try
            {
                var grey = PhotoLook.Grey(ThumbnailService.ThumbPath(m), Picture.W, Picture.H);
                if (Picture.Ready(grey, Picture.Inside(new[] { grey })) is { } look) looks[m] = look;
            }
            catch { } // no preview: found by the thorough search only
        });
        var pairs = new ConcurrentDictionary<(long, long), (MediaItem A, MediaItem B, double Look)>();
        Parallel.ForEach(byArtist.Values, few, group =>
        {
            var list = group.Where(looks.ContainsKey).OrderBy(m => m.Duration).ToList();
            for (var i = 0; i < list.Count; i++)
                for (var j = i + 1; j < list.Count && list[j].Duration - list[i].Duration <= Math.Max(10, 0.05 * list[j].Duration); j++)
                    if (!done.ContainsKey(IdsOf(list[i], list[j])) && Picture.Alike(looks[list[i]], looks[list[j]]) is var like && like >= 0.6)
                        pairs[IdsOf(list[i], list[j])] = (list[i], list[j], like);
        });
        await CheckAsync(compare, pairs.Values.OrderByDescending(p => p.Look).Select(p =>
        {
            // The same start or, if the longer one has something in front, the same end.
            var longer = p.B.Duration - p.A.Duration;
            return (p.A, p.B, longer > VideoCompare.Reach ? new[] { 0, longer } : new[] { 0.0 });
        }).ToList(), AlikeState.NotAtFirstSight, done, (n, of) => said.Report($"Benzer görünenler karşılaştırılıyor: {n:N0} / {of:N0} çift"), found, ct);
    }

    /// <summary>Compares the pairs in the files themselves, two at a time, and remembers the answers. Between them, tags can be written and files moved.</summary>
    private async Task CheckAsync(VideoCompare compare, List<(MediaItem A, MediaItem B, double[] Shifts)> pairs, AlikeState no, ConcurrentDictionary<(long, long), AlikeState> done,
        Action<int, int> progress, IProgress<AlikePair> found, CancellationToken ct)
    {
        var n = 0;
        foreach (var two in pairs.Chunk(2))
        {
            await _fileLock.WaitAsync(ct);
            try { await Task.WhenAll(two.Select(One)); }
            finally { _fileLock.Release(); }
        }

        async Task One((MediaItem A, MediaItem B, double[] Shifts) p)
        {
            var (best, read) = ((Alike: 0.0, Offset: 0.0), false);
            if (File.Exists(p.A.Path) && File.Exists(p.B.Path))
                foreach (var shift in p.Shifts)
                {
                    if (await compare.CompareAsync(p.A.Path, p.A.Duration, p.B.Path, p.B.Duration, shift, ct) is not { } r) continue;
                    read = true;
                    if (r.Alike > best.Alike) best = r;
                    // Nearly the same, but elsewhere than expected: look again around that place.
                    if (r.Alike is > 0.7 and < SureVideo && Math.Abs(r.Offset - shift) > 0.5
                        && await compare.CompareAsync(p.A.Path, p.A.Duration, p.B.Path, p.B.Duration, r.Offset, ct) is { } again && again.Alike > best.Alike) best = again;
                    if (best.Alike >= SameVideo) break;
                }
            if (read)
            {
                var same = best.Alike >= SameVideo;
                done[IdsOf(p.A, p.B)] = same ? AlikeState.Alike : no;
                _db.SaveAlike(MediaKind.Video, new[] { Row(p.A, p.B, same ? AlikeState.Alike : no, best.Alike, best.Offset) });
                if (same) found.Report(new AlikePair(p.A, p.B, KindOfVideos(p.A, p.B), best.Offset, best.Alike >= SureVideo));
            }
            progress(Interlocked.Increment(ref n), pairs.Count);
        }
    }

    private async Task PiecesAsync(VideoCompare compare, Dictionary<string, List<MediaItem>> byArtist, ConcurrentDictionary<(long, long), AlikeState> done,
        IProgress<string> said, IProgress<AlikePair> found, CancellationToken ct)
    {
        said.Report("Daha önce okunan videolar açılıyor…");
        var length = byArtist.Values.SelectMany(g => g).Distinct().ToDictionary(m => m.Id, m => m.Duration);
        var looks = _db.Looks().Where(l => length.TryGetValue(l.Key, out var d) && Math.Abs(d - l.Value.Duration) < 1) // another video took its place
            .ToDictionary(l => l.Key, l => VideoLook.FromBytes(l.Value.Data));
        var compared = _db.GetSetting(MediaKind.Video, ComparedKey) is { Length: > 0 } json
            ? new Dictionary<string, HashSet<long>>(JsonSerializer.Deserialize<Dictionary<string, HashSet<long>>>(json)!, StringComparer.OrdinalIgnoreCase)
            : new(StringComparer.OrdinalIgnoreCase);

        var unread = byArtist.Values.SelectMany(g => g).Distinct().Where(m => !looks.ContainsKey(m.Id)).ToDictionary(m => m.Id, m => m.Size);
        var (total, left, count, read) = (unread.Count, unread.Values.Sum(), 0, 0L);
        var clock = new Stopwatch();
        var (artistNo, artists) = (0, byArtist.Count);
        // The artists with the least to read come first: the first finds are there soon.
        foreach (var (artist, group) in byArtist.OrderBy(g => g.Value.Sum(m => unread.GetValueOrDefault(m.Id))).ThenBy(g => g.Value.Count))
        {
            artistNo++;
            foreach (var m in group.Where(m => unread.ContainsKey(m.Id)))
            {
                ct.ThrowIfCancellationRequested();
                var time = read > 200_000_000 ? TimeSpan.FromSeconds(clock.Elapsed.TotalSeconds * left / read) : (TimeSpan?)null;
                said.Report($"Videolar okunuyor: {count:N0} / {total:N0}" + (time is { } t ? $" · kalan yaklaşık {Roughly(t)}" : "") + $" · {artist}");
                VideoLook? look;
                await _fileLock.WaitAsync(ct); // not while its tags are being written
                try
                {
                    clock.Start();
                    look = File.Exists(m.Path) ? await compare.LookAsync(m.Path, ct) : null;
                    clock.Stop();
                }
                finally { _fileLock.Release(); }
                count++; read += m.Size; left -= m.Size;
                unread.Remove(m.Id);
                if (look == null) continue; // unreadable, or its disk is not connected
                looks[m.Id] = look;
                _db.SaveLook(m.Id, m.Duration, look.ToBytes());
            }
            var before = compared.GetValueOrDefault(artist) ?? new();
            var here = group.Where(m => looks.ContainsKey(m.Id)).OrderBy(m => m.Duration).ToList();
            if (here.All(m => before.Contains(m.Id))) continue;
            said.Report($"Karşılaştırılıyor ({artistNo:N0} / {artists:N0}): {artist}");
            var guesses = new ConcurrentBag<(MediaItem Part, MediaItem Whole, List<(double Score, double Offset)> At)>();
            Parallel.For(0, here.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2), CancellationToken = ct }, i =>
            {
                for (var j = i + 1; j < here.Count; j++)
                {
                    var (a, b) = (here[i], here[j]);
                    if (before.Contains(a.Id) && before.Contains(b.Id)) continue;
                    if (done.TryGetValue(IdsOf(a, b), out var s) && s != AlikeState.NotAtFirstSight) continue;
                    if (VideoLook.Find(looks[a.Id], looks[b.Id]) is { Count: > 0 } at) guesses.Add((a, b, at));
                }
            });
            // A video that resembles very many others (one room, one camera) is only checked against the likeliest.
            var likely = guesses.GroupBy(g => g.Part).SelectMany(g => g.OrderByDescending(x => x.At[0].Score).Take(5)).OrderByDescending(g => g.At[0].Score)
                .Select(g => (g.Part, g.Whole, g.At.Select(x => x.Offset).ToArray())).ToList();
            await CheckAsync(compare, likely, AlikeState.No, done,
                (n, of) => said.Report($"Karşılaştırılıyor ({artistNo:N0} / {artists:N0}): {artist} · {n:N0} / {of:N0} çift"), found, ct);
            // What is kept is a set in which everything was compared with everything; a search in a part of the library doesn't replace a bigger one.
            var now = here.Select(m => m.Id).ToHashSet();
            if (now.Count < before.Count) continue;
            compared[artist] = now;
            _db.SetSetting(MediaKind.Video, ComparedKey, JsonSerializer.Serialize(compared));
        }
    }

    private static string Roughly(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} saat {t.Minutes} dakika" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} dakika" : "1 dakikadan az";
}
