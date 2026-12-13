using System.Text;
using Mediarium.Models;

namespace Mediarium.Services;

/// <summary>One file the organizer wants to move (plus its side files: subtitles, .nfo…).</summary>
public sealed class MovePlan
{
    public required MediaItem Item { get; init; }
    public required string Root { get; init; }
    public required string From { get; init; }
    public required string To { get; init; }
    public List<(string From, string To)> SideFiles { get; } = new();

    /// <summary>Shortcuts to make in the other artists' folders ("Sanatçı 2\Albüm\Başlık.lnk"), pointing at the file.</summary>
    public List<string> Shortcuts { get; } = new();

    /// <summary>False when the file stays where it is and only shortcuts are added.</summary>
    public bool Moves => !string.Equals(From, To, StringComparison.Ordinal);

    public string FromRelative => Path.GetRelativePath(Root, From);
    public string ToRelative => Moves ? Path.GetRelativePath(Root, To) : "(yerinde kalır)";

    /// <summary>The folders the shortcuts go into, for the lists.</summary>
    public string ShortcutsText => string.Join(", ", Shortcuts.Select(l => Path.GetRelativePath(Root, Path.GetDirectoryName(l)!)));
    public string Name => Item.FileName;
}

/// <summary>A move that really happened (kept so it can be undone).</summary>
public sealed record MoveRecord(long MediaId, string Kind, string OldPath, string NewPath);

/// <summary>
/// iTunes-style folder organizing. Works out where each file belongs from a folder template
/// ("{Sanatçı}\{Grup}\{Albüm}\{Başlık}"), and moves files there. Planning never touches the disk.
/// </summary>
public static class Organizer
{
    /// <summary>A group (when given) is a folder inside the artist's; an empty part is left out.</summary>
    public const string DefaultVideoTemplate = @"{Sanatçı}\{Grup}\{Albüm}\{Başlık}";
    /// <summary>The default before the group level (v0.5–0.6); a library still on it moves to the new default.</summary>
    public const string OldVideoTemplate = @"{Sanatçı}\{Albüm}\{Başlık}";
    public const string DefaultPhotoTemplate = @"{Yıl}\{Albüm}\{Dosya}";
    public const string DefaultMusicTemplate = @"{Sanatçı}\{Albüm}\{Parça} {Başlık}";
    public const string UnknownArtist = "Bilinmeyen Sanatçı";
    public const string UnknownAlbum = "Bilinmeyen Albüm";

    /// <summary>Files next to a video or song with the same name that travel with it (subtitles, .nfo, lyrics).</summary>
    private static readonly HashSet<string> SideExt = new(StringComparer.OrdinalIgnoreCase)
        { ".srt", ".ass", ".ssa", ".sub", ".idx", ".vtt", ".sup", ".nfo", ".lrc" };

    /// <summary>
    /// Works out the target of every item; items already in place (with all their shortcuts) are left out.
    /// A file with several artists goes to the first artist's folder; the others get a shortcut to it in theirs.
    /// </summary>
    /// <param name="shortcutsTo">Shortcuts already known to point at a file (from the last scan).</param>
    public static List<MovePlan> Plan(IEnumerable<MediaItem> items, Func<MediaItem, string?> rootOf,
        Func<MediaItem, string> templateOf, Func<string, IReadOnlyList<string>>? shortcutsTo = null)
    {
        var plans = new List<MovePlan>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // targets already handed out in this plan
        var takenLinks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in items)
        {
            if (m.Missing || !File.Exists(m.Path)) continue;
            var root = rootOf(m);
            if (root == null) continue;
            var template = templateOf(m);
            var target = Path.Combine(root, RelativeTarget(m, template));
            var inPlace = string.Equals(target, m.Path, StringComparison.Ordinal); // already exactly there
            if (!inPlace && !string.Equals(target, m.Path, StringComparison.OrdinalIgnoreCase))
                target = FreeName(target, taken);

            var plan = new MovePlan { Item = m, Root = root, From = m.Path, To = target };
            plan.Shortcuts.AddRange(OtherArtistShortcuts(m, root, template, target, shortcutsTo?.Invoke(m.Path) ?? Array.Empty<string>(), takenLinks));
            if (inPlace && plan.Shortcuts.Count == 0) continue;
            taken.Add(target);
            if (!m.IsPhoto && plan.Moves) AddSideFiles(plan);
            plans.Add(plan);
        }
        AddCovers(plans.Where(p => p.Moves).ToList(), items);
        return plans;
    }

    /// <summary>
    /// Where the file belongs, with the folders of its other artists: changes when an artist is added or removed,
    /// so the move (or the new shortcut) is offered after an edit.
    /// </summary>
    public static string PlaceKey(MediaItem m, string template) =>
        string.Join("|", OtherArtists(m, template).Select(a => RelativeTarget(m, template, a)).Prepend(RelativeTarget(m, template)));

    /// <summary>The second and later artists, when the template sorts by artist.</summary>
    private static IEnumerable<string> OtherArtists(MediaItem m, string template) =>
        !template.Contains("{Sanatçı}", StringComparison.OrdinalIgnoreCase) ? Enumerable.Empty<string>()
            : m.Get(Fields.Artist).Select(a => a.Trim()).Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1);

    /// <summary>
    /// A shortcut for each further artist, in the folder the file would have with that artist first
    /// ("Sanatçı 2\Albüm\Başlık.lnk"). None where the folder is the file's own or already has a shortcut to it.
    /// </summary>
    private static List<string> OtherArtistShortcuts(MediaItem m, string root, string template, string target,
        IReadOnlyList<string> existing, HashSet<string> takenLinks)
    {
        var list = new List<string>();
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetDirectoryName(target)! };
        foreach (var artist in OtherArtists(m, template))
        {
            var dir = Path.GetDirectoryName(Path.Combine(root, RelativeTarget(m, template, artist)))!;
            if (!dirs.Add(dir)) continue; // the artist's name only changes the file name, or two names make the same folder
            if (existing.Any(l => string.Equals(Path.GetDirectoryName(l), dir, StringComparison.OrdinalIgnoreCase))) continue;
            var lnk = FreeLink(Path.Combine(dir, Path.GetFileNameWithoutExtension(target) + ".lnk"), m.Path, takenLinks);
            if (lnk == null) continue; // there is one already
            takenLinks.Add(lnk);
            list.Add(lnk);
        }
        return list;
    }

    /// <summary>"Başlık.lnk", or "Başlık (2).lnk" when that name is taken by a shortcut to another file; null if it already points at this file.</summary>
    private static string? FreeLink(string lnk, string file, HashSet<string> taken)
    {
        var dir = Path.GetDirectoryName(lnk)!;
        var name = Path.GetFileNameWithoutExtension(lnk);
        for (int n = 1; ; n++)
        {
            var candidate = n == 1 ? lnk : Path.Combine(dir, $"{name} ({n}).lnk");
            if (taken.Contains(candidate)) continue;
            if (!File.Exists(candidate)) return candidate;
            if (string.Equals(ShortcutReader.GetTarget(candidate), file, StringComparison.OrdinalIgnoreCase)) return null;
        }
    }

    /// <summary>
    /// A folder's cover picture (front.jpg…) moves with its videos (or songs) when all of them go to the same new
    /// folder and nothing else will be in that folder (otherwise it would become the cover of other files too);
    /// otherwise it stays where it is.
    /// </summary>
    private static void AddCovers(List<MovePlan> plans, IEnumerable<MediaItem> items)
    {
        var all = items.ToList();
        var cmp = StringComparer.OrdinalIgnoreCase;
        var moving = new HashSet<string>(plans.Select(p => p.From), cmp);
        var groups = plans.Where(p => !p.Item.IsPhoto).GroupBy(p => (Dir: Path.GetDirectoryName(p.From)!.ToLowerInvariant(), p.Item.Kind)).ToList();
        foreach (var group in groups)
        {
            var dir = Path.GetDirectoryName(group.First().From)!;
            var kind = group.Key.Kind;
            var kindExt = kind == MediaKind.Audio ? LibraryScanner.AudioExt : LibraryScanner.VideoExt;
            var targets = group.Select(p => Path.GetDirectoryName(p.To)!).Distinct(cmp).ToList();
            if (targets.Count != 1) continue;
            var target = targets[0];
            // Every video (song) still in that folder must be part of this move.
            var filesThere = all.Count(m => m.Kind == kind && !m.Missing &&
                string.Equals(Path.GetDirectoryName(m.Path), dir, StringComparison.OrdinalIgnoreCase));
            if (filesThere != group.Count()) continue;
            // The new folder must hold only these files: none staying there, none arriving from elsewhere.
            if (Directory.Exists(target) && Directory.EnumerateFiles(target)
                    .Any(f => kindExt.Contains(Path.GetExtension(f)) && !moving.Contains(f)))
                continue;
            if (plans.Any(p => !cmp.Equals(Path.GetDirectoryName(p.From), dir) &&
                    cmp.Equals(Path.GetDirectoryName(p.To), target)))
                continue;
            // The cover picture, and a release .nfo that isn't named after one video, belong to the whole folder.
            var claimed = new HashSet<string>(group.SelectMany(p => p.SideFiles.Select(s => s.From)), cmp);
            foreach (var f in Directory.EnumerateFiles(dir).Where(f => !claimed.Contains(f) &&
                         ((LibraryScanner.IsCoverName(f) && LibraryScanner.PhotoExt.Contains(Path.GetExtension(f))) ||
                          string.Equals(Path.GetExtension(f), ".nfo", StringComparison.OrdinalIgnoreCase))))
                group.First().SideFiles.Add((f, Path.Combine(target, Path.GetFileName(f))));
        }
    }

    /// <summary>"Sanatçı\Albüm\Başlık.mkv" for one item (empty parts are dropped).</summary>
    /// <param name="artist">Use this artist instead of the first one (for the other artists' shortcuts).</param>
    public static string RelativeTarget(MediaItem m, string template, string? artist = null)
    {
        var ext = Path.GetExtension(m.FileName);
        var parts = template.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        var folders = new List<string>();
        string fileName = m.FileName;
        for (int i = 0; i < parts.Length; i++)
        {
            var isLast = i == parts.Length - 1;
            var text = Fill(parts[i], m, artist);
            if (isLast)
            {
                // The last part names the file; {Dosya} keeps the original name, the rest get the extension added.
                // File names keep their full length (Windows allows 255 characters); only folder names are shortened.
                var baseName = Clean(parts[i].Contains("{Dosya}", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(text) : text, 250 - ext.Length);
                fileName = (baseName.Length > 0 ? baseName : Path.GetFileNameWithoutExtension(m.FileName)) + ext;
            }
            else
            {
                var folder = Clean(text);
                if (folder.Length > 0) folders.Add(folder);
            }
        }
        folders.Add(fileName);
        return Path.Combine(folders.ToArray());
    }

    private static string Fill(string part, MediaItem m, string? artistOverride = null)
    {
        string First(string field) => m.Get(field).FirstOrDefault() ?? "";
        var artist = artistOverride ?? First(Fields.Artist);
        var album = First(Fields.Album);
        // No year: the {Yıl} level is left out (no guessing from the file's date).
        var year = m.Year > 0 ? m.Year.ToString() : "";
        return part
            .Replace("{Sanatçı}", artist.Length > 0 ? artist : (m.IsPhoto ? "" : UnknownArtist), StringComparison.OrdinalIgnoreCase)
            // Like iTunes: a song without an album goes to "Bilinmeyen Albüm" (videos and photos simply skip the level).
            .Replace("{Albüm}", album.Length > 0 ? album : (m.IsAudio ? UnknownAlbum : ""), StringComparison.OrdinalIgnoreCase)
            .Replace("{Parça}", m.Track > 0 ? m.Track.ToString("00") : "", StringComparison.OrdinalIgnoreCase)
            .Replace("{Tür}", First(Fields.Genre), StringComparison.OrdinalIgnoreCase)
            .Replace("{Grup}", First(Fields.Group), StringComparison.OrdinalIgnoreCase)
            .Replace("{Yıl}", year, StringComparison.OrdinalIgnoreCase)
            .Replace("{Başlık}", TitleFor(part, m), StringComparison.OrdinalIgnoreCase)
            .Replace("{Dosya}", m.FileName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A song without a title of its own is named after its file ("01 Şarkı"). Next to {Parça} that number is left
    /// out, otherwise every new organize would add it once more ("01 01 Şarkı").
    /// </summary>
    private static string TitleFor(string part, MediaItem m)
    {
        var title = m.Title;
        if (m.Track <= 0 || !part.Contains("{Parça}", StringComparison.OrdinalIgnoreCase)) return title;
        var match = System.Text.RegularExpressions.Regex.Match(title, @"^0*(\d{1,3})(\s*[-._)]\s*|\s+)(?=\S)");
        return match.Success && int.Parse(match.Groups[1].Value) == m.Track ? title[match.Length..] : title;
    }

    /// <summary>Makes text safe as a Windows file or folder name.</summary>
    public static string Clean(string text, int maxLength = 120)
    {
        var sb = new StringBuilder(text.Length);
        var bad = Path.GetInvalidFileNameChars();
        foreach (var c in text) sb.Append(bad.Contains(c) ? '_' : c);
        var s = sb.ToString().Trim().TrimEnd('.', ' ');
        if (s.Length > maxLength) s = s[..maxLength].TrimEnd('.', ' ');
        // Names Windows reserves for devices.
        if (s.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" or "COM1" or "LPT1") s = "_" + s;
        return s;
    }

    /// <summary>"Ad.mkv" is taken? Then "Ad (2).mkv", "Ad (3).mkv"…</summary>
    private static string FreeName(string target, HashSet<string> taken)
    {
        if (!File.Exists(target) && !taken.Contains(target)) return target;
        var dir = Path.GetDirectoryName(target)!;
        var name = Path.GetFileNameWithoutExtension(target);
        var ext = Path.GetExtension(target);
        for (int n = 2; ; n++)
        {
            var candidate = Path.Combine(dir, $"{name} ({n}){ext}");
            if (!File.Exists(candidate) && !taken.Contains(candidate)) return candidate;
        }
    }

    private static void AddSideFiles(MovePlan plan)
    {
        var dir = Path.GetDirectoryName(plan.From)!;
        var baseName = Path.GetFileNameWithoutExtension(plan.From);
        var newBase = Path.GetFileNameWithoutExtension(plan.To);
        var newDir = Path.GetDirectoryName(plan.To)!;
        foreach (var f in Directory.EnumerateFiles(dir))
        {
            var ext = Path.GetExtension(f);
            if (!SideExt.Contains(ext)) continue;
            var fName = Path.GetFileName(f);
            // "Film.srt", "Film.tr.srt", "Film.eng.srt" go with "Film.mkv" (keeping the language part).
            if (!fName.StartsWith(baseName + ".", StringComparison.OrdinalIgnoreCase)) continue;
            var rest = fName[baseName.Length..];
            plan.SideFiles.Add((f, Path.Combine(newDir, newBase + rest)));
        }
    }

    /// <summary>
    /// Moves the files. Returns what was really moved (for undo) and the errors.
    /// Shortcuts pointing at a moved file are repointed. Folders left empty are removed.
    /// </summary>
    public static (List<MoveRecord> done, List<string> errors) Execute(IReadOnlyList<MovePlan> plans,
        Func<string, IReadOnlyList<string>> shortcutsTo, IProgress<string>? progress)
    {
        var done = new List<MoveRecord>();
        var errors = new List<string>();
        var emptied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int i = 0;
        foreach (var p in plans)
        {
            progress?.Report($"Taşınıyor… {++i:N0} / {plans.Count:N0}");
            try
            {
                if (p.Moves) MoveOne(p, shortcutsTo, done, errors, emptied);
                // The other artists' folders get a shortcut to the file (in its new place).
                foreach (var lnk in p.Shortcuts)
                {
                    try
                    {
                        if (File.Exists(lnk)) continue; // never overwrite
                        Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
                        ShortcutWriter.Create(lnk, p.To);
                        done.Add(new MoveRecord(p.Item.Id, "newlnk", p.To, lnk));
                    }
                    catch (Exception ex) { errors.Add($"{Path.GetFileName(lnk)}: {ex.Message}"); }
                }
            }
            catch (Exception ex) { errors.Add($"{p.Name}: {ex.Message}"); }
        }
        foreach (var dir in emptied) RemoveEmptyFolders(dir, plans.Select(p => p.Root).Distinct());
        return (done, errors);
    }

    private static void MoveOne(MovePlan p, Func<string, IReadOnlyList<string>> shortcutsTo, List<MoveRecord> done,
        List<string> errors, HashSet<string> emptied)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(p.To)!);
        MoveFile(p.From, p.To);
        done.Add(new MoveRecord(p.Item.Id, "file", p.From, p.To));
        foreach (var (from, to) in p.SideFiles)
        {
            try
            {
                if (File.Exists(to)) continue; // never overwrite
                MoveFile(from, to);
                done.Add(new MoveRecord(p.Item.Id, "side", from, to));
            }
            catch (Exception ex) { errors.Add($"{Path.GetFileName(from)}: {ex.Message}"); }
        }
        foreach (var lnk in shortcutsTo(p.From))
        {
            try
            {
                if (ShortcutReader.GetTarget(lnk) is { } t && string.Equals(t, p.From, StringComparison.OrdinalIgnoreCase))
                {
                    SetShortcutTarget(lnk, p.To);
                    done.Add(new MoveRecord(p.Item.Id, "lnk", lnk + "|" + p.From, lnk + "|" + p.To));
                }
            }
            catch (Exception ex) { errors.Add($"{Path.GetFileName(lnk)}: {ex.Message}"); }
        }
        emptied.Add(Path.GetDirectoryName(p.From)!);
    }

    /// <summary>Puts the files of an earlier organize back where they were.</summary>
    public static (int restored, int removedLinks, List<string> errors) Undo(IReadOnlyList<MoveRecord> records, IEnumerable<string> roots)
    {
        var errors = new List<string>();
        int restored = 0, removedLinks = 0;
        var emptied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Files first, shortcuts last: Windows only writes a complete shortcut when the file it points to exists.
        foreach (var r in records.Reverse().OrderBy(r => r.Kind == "lnk" ? 1 : 0))
        {
            try
            {
                if (r.Kind == "newlnk")
                {
                    // A shortcut the organize made: removed, unless it has since been pointed somewhere else.
                    if (File.Exists(r.NewPath) && string.Equals(ShortcutReader.GetTarget(r.NewPath), r.OldPath, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(r.NewPath);
                        removedLinks++;
                        emptied.Add(Path.GetDirectoryName(r.NewPath)!);
                    }
                    continue;
                }
                if (r.Kind == "lnk")
                {
                    var lnk = r.OldPath.Split('|')[0];
                    SetShortcutTarget(lnk, r.OldPath.Split('|')[1]);
                    continue;
                }
                if (!File.Exists(r.NewPath)) { errors.Add($"{Path.GetFileName(r.NewPath)}: dosya artık orada değil"); continue; }
                if (File.Exists(r.OldPath) && !string.Equals(r.OldPath, r.NewPath, StringComparison.OrdinalIgnoreCase))
                { errors.Add($"{Path.GetFileName(r.OldPath)}: eski yerinde aynı adlı bir dosya var"); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(r.OldPath)!);
                MoveFile(r.NewPath, r.OldPath);
                if (r.Kind == "file") restored++;
                emptied.Add(Path.GetDirectoryName(r.NewPath)!);
            }
            catch (Exception ex) { errors.Add($"{Path.GetFileName(r.NewPath)}: {ex.Message}"); }
        }
        foreach (var dir in emptied) RemoveEmptyFolders(dir, roots);
        return (restored, removedLinks, errors);
    }

    /// <summary>Same-volume move; a change only in upper/lower case goes through a temporary name.</summary>
    private static void MoveFile(string from, string to)
    {
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && !string.Equals(from, to, StringComparison.Ordinal))
        {
            var tmp = from + ".mediarium-move";
            File.Move(from, tmp);
            File.Move(tmp, to);
            return;
        }
        File.Move(from, to);
    }

    /// <summary>Deletes the folder and its parents while they are completely empty (never a library folder itself).</summary>
    private static void RemoveEmptyFolders(string dir, IEnumerable<string> roots)
    {
        var rootSet = roots.Select(r => r.TrimEnd('\\')).ToList();
        var d = dir.TrimEnd('\\');
        while (Directory.Exists(d) && !rootSet.Any(r => string.Equals(r, d, StringComparison.OrdinalIgnoreCase))
               && rootSet.Any(r => d.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase)))
        {
            if (Directory.EnumerateFileSystemEntries(d).Any()) break;
            try { Directory.Delete(d); } catch { break; }
            d = Path.GetDirectoryName(d)!;
        }
    }

    private static void SetShortcutTarget(string lnk, string target) => ShortcutWriter.Retarget(lnk, target);
}
