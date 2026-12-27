using Mediarium.Models;

namespace Mediarium.Services;

public sealed record ScanResult(int Total, int Added, int Changed, int Missing, int Relinked, int Shortcuts,
    IReadOnlyList<(string Lnk, string Target)> Links, IReadOnlyList<MediaItem> Dirty)
{
    /// <summary>True when the scan changed nothing that the user would see.</summary>
    public bool NothingChanged => Dirty.Count == 0;
    /// <summary>Videos that were missing (deleted, moved away) and are back at the same place.</summary>
    public int Restored { get; init; }
    public int Videos { get; init; }
    public int Photos { get; init; }
    public int Songs { get; init; }
    /// <summary>Cover pictures found (front.jpg, cover.jpg…), used for the videos next to them.</summary>
    public int Covers { get; init; }
    /// <summary>Photos changed by another program (cropped, turned…): their faces may be somewhere else now.</summary>
    public IReadOnlyList<MediaItem> EditedPhotos { get; init; } = Array.Empty<MediaItem>();

    /// <summary>Adds up the results of several library folders.</summary>
    public ScanResult Merge(ScanResult o) => new(Total + o.Total, Added + o.Added, Changed + o.Changed, Missing + o.Missing,
        Relinked + o.Relinked, Shortcuts + o.Shortcuts, Links.Concat(o.Links).ToList(), Dirty.Concat(o.Dirty).ToList())
    {
        Restored = Restored + o.Restored, Videos = Videos + o.Videos, Photos = Photos + o.Photos, Songs = Songs + o.Songs, Covers = Covers + o.Covers,
        EditedPhotos = EditedPhotos.Concat(o.EditedPhotos).ToList(),
    };
}

/// <summary>
/// Walks the library folder. It only reads: no file is ever moved, renamed or written here.
/// </summary>
public static class LibraryScanner
{
    public static readonly HashSet<string> VideoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".m4v", ".mov", ".avi", ".wmv", ".webm", ".mpg", ".mpeg", ".ts", ".flv" };
    public static readonly HashSet<string> PhotoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".heic", ".heif", ".tif", ".tiff" };
    public static readonly HashSet<string> AudioExt = new(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".m4a", ".flac", ".wav", ".ogg", ".opus", ".wma", ".aac", ".aif", ".aiff", ".ape", ".wv", ".alac", ".mka" };

    public static MediaKind KindOf(string ext) =>
        VideoExt.Contains(ext) ? MediaKind.Video : AudioExt.Contains(ext) ? MediaKind.Audio : MediaKind.Photo;

    /// <summary>Pictures with these names are a folder's cover art (DVD/scene/album covers), not photos. Earlier = preferred.</summary>
    private static readonly string[] CoverNames = { "front", "cover", "folder", "poster", "back" };

    public static bool IsCoverName(string path) =>
        CoverNames.Contains(Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase);

    public static ScanResult Scan(string root, List<MediaItem> library, IReadOnlyDictionary<string, FolderRole> roles,
        bool includeVideos, bool includePhotos, bool includeAudio, IProgress<string>? progress, CancellationToken ct)
    {
        root = Path.GetFullPath(root).TrimEnd('\\');
        var opts = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System,
        };

        var media = new List<FileInfo>();
        var links = new List<string>();
        var covers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // folder -> cover picture
        int seen = 0;
        foreach (var path in Directory.EnumerateFiles(root, "*", opts))
        {
            ct.ThrowIfCancellationRequested();
            var ext = Path.GetExtension(path);
            if (Path.GetFileName(path).StartsWith(FileTagWriter.TempPrefix, StringComparison.Ordinal)) continue; // a picture being written right now
            if (PhotoExt.Contains(ext) && IsCoverName(path))
            {
                var dir = Path.GetDirectoryName(path)!;
                if (!covers.TryGetValue(dir, out var cur) || CoverRank(path) < CoverRank(cur)) covers[dir] = path;
            }
            else if ((includeVideos && VideoExt.Contains(ext)) || (includePhotos && PhotoExt.Contains(ext))
                     || (includeAudio && AudioExt.Contains(ext))) media.Add(new FileInfo(path));
            else if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) links.Add(path);
            if (++seen % 500 == 0) progress?.Report($"Dosyalar listeleniyor… {seen:N0}");
        }

        // Shortcut folder -> target file. A shortcut in folder X means "this video also belongs to X".
        progress?.Report($"{links.Count:N0} kısayol okunuyor…");
        var linkDirs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var linkList = new List<(string, string)>();
        foreach (var lnk in links)
        {
            var target = ShortcutReader.GetTarget(lnk);
            if (target == null) continue;
            linkList.Add((lnk, target));
            if (!linkDirs.TryGetValue(target, out var l)) linkDirs[target] = l = new List<string>();
            l.Add(Path.GetDirectoryName(lnk)!);
        }

        var byPath = library.ToDictionary(m => m.Path, StringComparer.OrdinalIgnoreCase);
        var missingByKey = library.Where(m => m.Missing || !File.Exists(m.Path))
            .GroupBy(m => (m.FileName.ToLowerInvariant(), m.Size))
            .ToDictionary(g => g.Key, g => g.First());
        // Renamed in Explorer: name differs but size and modified time stay the same.
        var missingBySizeTime = library.Where(m => m.Missing || !File.Exists(m.Path))
            .GroupBy(m => (m.Size, m.Modified))
            .Where(g => g.Count() == 1)
            .ToDictionary(g => g.Key, g => g.First());
        var found = new HashSet<MediaItem>();
        var dirty = new List<MediaItem>();
        int added = 0, changed = 0, relinked = 0, shortcutHits = 0, restored = 0;

        progress?.Report($"{media.Count:N0} dosya işleniyor…");
        var edited = new List<MediaItem>();
        foreach (var fi in media)
        {
            ct.ThrowIfCancellationRequested();
            var mtime = fi.LastWriteTimeUtc;
            string? before = null;
            if (byPath.TryGetValue(fi.FullName, out var item))
            {
                before = Signature(item);
                if (item.Missing) restored++;
                if (item.Size != fi.Length || item.Modified != mtime)
                {
                    item.Size = fi.Length; item.Modified = mtime; item.ThumbState = 0; item.Duration = 0;
                    item.TagsRead = false; // the file changed: read its own tags again
                    changed++;
                    if (item.IsPhoto) edited.Add(item);
                }
            }
            else if (missingByKey.Remove((fi.Name.ToLowerInvariant(), fi.Length), out var moved)
                     || (missingBySizeTime.Remove((fi.Length, mtime), out moved) && !found.Contains(moved)))
            {
                missingByKey.Remove((moved.FileName.ToLowerInvariant(), moved.Size));
                missingBySizeTime.Remove((moved.Size, moved.Modified));
                // Same name and size reappeared elsewhere: treat as moved, keep the user's data.
                byPath.Remove(moved.Path);
                item = moved;
                before = Signature(item);
                item.Path = fi.FullName;
                byPath[item.Path] = item;
                relinked++;
            }
            else
            {
                item = new MediaItem
                {
                    Path = fi.FullName, Size = fi.Length, Modified = mtime, Added = DateTime.UtcNow,
                    Kind = KindOf(fi.Extension),
                };
                library.Add(item);
                byPath[item.Path] = item;
                added++;
            }

            item.Missing = false;
            item.FileName = fi.Name;
            // "Added" = when the file came into the folder: Windows' creation date (a copy gets the copy time).
            // Older entries only have the first-scan time, so the earlier of the two wins.
            var created = fi.CreationTimeUtc;
            if (created.Year > 1980 && (item.Added == default || created < item.Added)) item.Added = created;
            item.Extension = fi.Extension.TrimStart('.').ToLowerInvariant();
            var rel = Path.GetRelativePath(root, fi.DirectoryName!);
            item.RelativeDir = rel == "." ? "" : rel;

            var segments = new List<FolderSegment>();
            AddSegments(segments, item.RelativeDir, false);
            if (linkDirs.TryGetValue(fi.FullName, out var dirs))
            {
                shortcutHits++;
                foreach (var d in dirs)
                {
                    var r = Path.GetRelativePath(root, d);
                    if (r.StartsWith("..")) continue;
                    AddSegments(segments, r == "." ? "" : r, true);
                }
            }
            item.Segments = segments;
            item.CoverPath = item.Kind != MediaKind.Photo && covers.TryGetValue(fi.DirectoryName!, out var cover) ? cover : null;
            FolderRoles.Apply(item, roles);
            found.Add(item);
            if (before == null || before != Signature(item)) dirty.Add(item);
        }

        int missing = 0;
        foreach (var m in library)
            // Only the kinds this folder was scanned for: photos in a video-only folder are not "missing", just not listed.
            if (!found.Contains(m) && m.Path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)
                && m.Kind switch { MediaKind.Photo => includePhotos, MediaKind.Audio => includeAudio, _ => includeVideos })
            {
                if (!m.Missing) { missing++; dirty.Add(m); }
                m.Missing = true;
            }

        return new ScanResult(media.Count, added, changed, missing, relinked, shortcutHits, linkList, dirty)
        {
            Restored = restored,
            Videos = media.Count(f => VideoExt.Contains(f.Extension)),
            Photos = media.Count(f => PhotoExt.Contains(f.Extension)),
            Songs = media.Count(f => AudioExt.Contains(f.Extension)),
            Covers = covers.Count,
            EditedPhotos = edited,
        };
    }

    private static int CoverRank(string path)
    {
        var i = Array.FindIndex(CoverNames, n => n.Equals(Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase));
        return i < 0 ? int.MaxValue : i;
    }

    /// <summary>Everything the scan can change about an item, as one string.</summary>
    private static string Signature(MediaItem m) =>
        string.Join("|", m.Path, m.Size, m.Modified.Ticks, m.Added.Ticks, m.Missing, m.FileName, m.RelativeDir,
            string.Join("/", m.Segments.Select(s => $"{s.Name}:{s.Depth}:{s.ViaShortcut}")));

    private static void AddSegments(List<FolderSegment> segments, string relDir, bool viaShortcut)
    {
        if (relDir.Length == 0) return;
        var parts = relDir.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            var seg = new FolderSegment(parts[i], i + 1, viaShortcut);
            if (!segments.Any(s => s.Name.Equals(seg.Name, StringComparison.OrdinalIgnoreCase) && s.Depth == seg.Depth))
                segments.Add(seg);
        }
    }
}
