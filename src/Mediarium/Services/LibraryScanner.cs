using Mediarium.Models;

namespace Mediarium.Services;

public sealed record ScanResult(int Total, int Added, int Changed, int Missing, int Relinked, int Shortcuts,
    IReadOnlyList<(string Lnk, string Target)> Links, IReadOnlyList<MediaItem> Dirty)
{
    /// <summary>True when the scan changed nothing that the user would see.</summary>
    public bool NothingChanged => Dirty.Count == 0;
    /// <summary>Videos that were missing (deleted, moved away) and are back at the same place.</summary>
    public int Restored { get; init; }
}

/// <summary>
/// Walks the library folder. It only reads: no file is ever moved, renamed or written here.
/// </summary>
public static class LibraryScanner
{
    public static readonly HashSet<string> VideoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".m4v", ".mov", ".avi", ".wmv", ".webm", ".mpg", ".mpeg", ".ts", ".flv" };
    public static readonly HashSet<string> PhotoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".heic" };

    public static ScanResult Scan(string root, List<MediaItem> library, IReadOnlyDictionary<string, FolderRole> roles,
        bool includePhotos, IProgress<string>? progress, CancellationToken ct)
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
        int seen = 0;
        foreach (var path in Directory.EnumerateFiles(root, "*", opts))
        {
            ct.ThrowIfCancellationRequested();
            var ext = Path.GetExtension(path);
            if (VideoExt.Contains(ext) || (includePhotos && PhotoExt.Contains(ext))) media.Add(new FileInfo(path));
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
                    Kind = VideoExt.Contains(fi.Extension) ? MediaKind.Video : MediaKind.Photo,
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

            item.Segments.Clear();
            AddSegments(item, item.RelativeDir, false);
            if (linkDirs.TryGetValue(fi.FullName, out var dirs))
            {
                shortcutHits++;
                foreach (var d in dirs)
                {
                    var r = Path.GetRelativePath(root, d);
                    if (r.StartsWith("..")) continue;
                    AddSegments(item, r == "." ? "" : r, true);
                }
            }
            FolderRoles.Apply(item, roles);
            found.Add(item);
            if (before == null || before != Signature(item)) dirty.Add(item);
        }

        int missing = 0;
        foreach (var m in library)
            if (!found.Contains(m) && m.Path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
            {
                if (!m.Missing) { missing++; dirty.Add(m); }
                m.Missing = true;
            }

        return new ScanResult(media.Count, added, changed, missing, relinked, shortcutHits, linkList, dirty) { Restored = restored };
    }

    /// <summary>Everything the scan can change about an item, as one string.</summary>
    private static string Signature(MediaItem m) =>
        string.Join("|", m.Path, m.Size, m.Modified.Ticks, m.Added.Ticks, m.Missing, m.FileName, m.RelativeDir,
            string.Join("/", m.Segments.Select(s => $"{s.Name}:{s.Depth}:{s.ViaShortcut}")));

    private static void AddSegments(MediaItem item, string relDir, bool viaShortcut)
    {
        if (relDir.Length == 0) return;
        var parts = relDir.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            var seg = new FolderSegment(parts[i], i + 1, viaShortcut);
            if (!item.Segments.Any(s => s.Name.Equals(seg.Name, StringComparison.OrdinalIgnoreCase) && s.Depth == seg.Depth))
                item.Segments.Add(seg);
        }
    }
}
