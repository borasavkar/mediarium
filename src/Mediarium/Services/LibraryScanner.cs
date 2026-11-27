using Mediarium.Models;

namespace Mediarium.Services;

public sealed record ScanResult(int Total, int Added, int Changed, int Missing, int Relinked, int Shortcuts);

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
        foreach (var lnk in links)
        {
            var target = ShortcutReader.GetTarget(lnk);
            if (target == null) continue;
            if (!linkDirs.TryGetValue(target, out var l)) linkDirs[target] = l = new List<string>();
            l.Add(Path.GetDirectoryName(lnk)!);
        }

        var byPath = library.ToDictionary(m => m.Path, StringComparer.OrdinalIgnoreCase);
        var missingByKey = library.Where(m => m.Missing || !File.Exists(m.Path))
            .GroupBy(m => (m.FileName.ToLowerInvariant(), m.Size))
            .ToDictionary(g => g.Key, g => g.First());
        var found = new HashSet<MediaItem>();
        int added = 0, changed = 0, relinked = 0, shortcutHits = 0;

        progress?.Report($"{media.Count:N0} dosya işleniyor…");
        foreach (var fi in media)
        {
            ct.ThrowIfCancellationRequested();
            var mtime = fi.LastWriteTimeUtc;
            if (byPath.TryGetValue(fi.FullName, out var item))
            {
                if (item.Size != fi.Length || item.Modified != mtime)
                {
                    item.Size = fi.Length; item.Modified = mtime; item.ThumbState = 0; item.Duration = 0;
                    changed++;
                }
            }
            else if (missingByKey.Remove((fi.Name.ToLowerInvariant(), fi.Length), out var moved))
            {
                // Same name and size reappeared elsewhere: treat as moved, keep the user's data.
                byPath.Remove(moved.Path);
                item = moved;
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
        }

        int missing = 0;
        foreach (var m in library)
            if (!found.Contains(m) && m.Path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
            {
                if (!m.Missing) missing++;
                m.Missing = true;
            }

        return new ScanResult(media.Count, added, changed, missing, relinked, shortcutHits);
    }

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
