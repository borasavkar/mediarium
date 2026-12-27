using System.IO;
using System.Text.Json;
using Mediarium.Models;
using Mediarium.Services;

namespace Mediarium.ViewModels;

/// <summary>One folder of the photo archive, with what should happen to the photos directly in it.</summary>
public sealed class FolderRow : System.ComponentModel.INotifyPropertyChanged
{
    public required string Root { get; init; }
    /// <summary>The path inside the photo folder; "" for the photo folder itself.</summary>
    public required string Folder { get; init; }
    public required List<MediaItem> Items { get; init; }
    public string Title => Folder.Length > 0 ? Folder : "(klasörsüz)";
    public int Count => Items.Count;
    /// <summary>Videos that belong to no photo. The app's lists don't know them (videos have folders of their own); they are only moved.</summary>
    public List<MediaItem> Videos { get; init; } = new();
    public string VideoText => Videos.Count > 0 ? Videos.Count.ToString("N0") : "";
    /// <summary>Live photos' videos left behind by an earlier move: where their photos are now.</summary>
    public Dictionary<MediaItem, string> Beside { get; } = new();

    public static string[] UseNames { get; } = { "Albüm (olay)", "Kişilere göre", "Yerinde kalsın" };
    private FolderUse _use;
    private string _name = "", _year = "", _target = "";
    public FolderUse Use { get => _use; set { if (_use == value) return; _use = value; Changed(nameof(Use)); Changed(nameof(UseIndex)); Changed(nameof(NameHint)); Edited?.Invoke(this); } }
    public int UseIndex { get => (int)_use; set { if (value >= 0) Use = (FolderUse)value; } }
    public string Name { get => _name; set { if (_name == value) return; _name = value; Changed(nameof(Name)); Edited?.Invoke(this); } }
    /// <summary>The year of all these photos, or "" when each one's own date counts.</summary>
    public string Year { get => _year; set { if (_year == value) return; _year = value; Changed(nameof(Year)); Edited?.Invoke(this); } }
    public int YearNumber => FolderRoles.YearOfFolder(Year.Trim());
    public string NameHint => Use switch
    {
        FolderUse.Album => "Albümün adı: hepsi \"Yıl\\Ad\" klasörüne gider",
        FolderUse.People => "Yalnız kimsenin adı yazılmamış fotoğraflar ve videolar için: \"Yıl\\Ad\". Boşsa yalnızca \"Yıl\" klasörüne giderler",
        _ => "Bu klasördekiler taşınmaz",
    };
    /// <summary>Where they go, worked out by the window.</summary>
    public string Target { get => _target; set { if (_target == value) return; _target = value; Changed(nameof(Target)); } }

    /// <summary>The user decided about this folder (now or earlier); otherwise the row is only a suggestion.</summary>
    public bool Chosen { get; set; }
    /// <summary>The user changed something in the row.</summary>
    public Action<FolderRow>? Edited;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string p) => PropertyChanged?.Invoke(this, new(p));
}

/// <summary>Arranging the whole photo archive by year, album and people.</summary>
public sealed partial class MainViewModel
{
    private sealed record SavedRow(FolderUse Use, string Name, string Year);
    private Dictionary<string, SavedRow>? _savedRows;

    private readonly Dictionary<(string, long, long), DateTime?> _recorded = new(); // videos' dates: read once while the app is open

    /// <summary>The videos in the photo folders that belong to no photo and to no video folder of the library, with their dates.</summary>
    private List<(string Root, string Folder, MediaItem Video)> LooseVideos(List<string> photoRoots, List<string> videoRoots, IProgress<string> progress, CancellationToken ct)
    {
        var found = new List<(string Root, string Folder, FileInfo File)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
        foreach (var root in photoRoots.Where(Directory.Exists))
            foreach (var dir in Directory.EnumerateFiles(root, "*", opts).GroupBy(f => Path.GetDirectoryName(f)!, StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                if (!seen.Add(dir.Key) || videoRoots.Any(v => SameOrInside(dir.Key, v))) continue;
                var photos = dir.Where(f => LibraryScanner.PhotoExt.Contains(Path.GetExtension(f))).Select(f => Path.GetFileNameWithoutExtension(f)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var rel = Path.GetRelativePath(root, dir.Key);
                foreach (var f in dir.Where(f => (LibraryScanner.VideoExt.Contains(Path.GetExtension(f)) || Path.GetExtension(f).Equals(".3gp", StringComparison.OrdinalIgnoreCase))
                             && !photos.Contains(Path.GetFileNameWithoutExtension(f))))
                    found.Add((root, rel == "." ? "" : rel, new FileInfo(f)));
            }

        (string, long, long) Key(FileInfo f) => (f.FullName, f.Length, f.LastWriteTimeUtc.Ticks);
        List<FileInfo> todo;
        lock (_recorded) todo = found.Select(f => f.File).Where(f => !_recorded.ContainsKey(Key(f))).ToList();
        int done = 0;
        Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, f =>
        {
            DateTime? date = null;
            try { date = FileTagWriter.Recorded(f.FullName); } catch (Exception ex) { App.Log(ex); }
            lock (_recorded) _recorded[Key(f)] = date;
            if (Interlocked.Increment(ref done) is var n && n % 25 == 0) progress.Report($"Videoların tarihi okunuyor… {n:N0} / {todo.Count:N0}");
        });
        // They go by the photos' rules (the year folders are the photos'), so they are described like photos here.
        return found.Select(f => (f.Root, f.Folder, new MediaItem
        {
            Kind = MediaKind.Photo, Path = f.File.FullName, FileName = f.File.Name, RelativeDir = f.Folder,
            Taken = _recorded[Key(f.File)], FolderYear = FolderRoles.YearOfFolder(f.Folder.Split('\\')[0]),
        })).ToList();
    }

    /// <summary>Every folder that has photos or videos, with a suggestion from its name — or with what the user chose for it last time. The biggest first.</summary>
    public async Task<List<FolderRow>> ArchiveFoldersAsync(IProgress<string> progress, CancellationToken ct = default)
    {
        var photoRoots = PhotoRoots.ToList();
        var videoRoots = VideoRoots.ToList();
        var videos = await Task.Run(() => LooseVideos(photoRoots, videoRoots, progress, ct), ct);
        var photos = FacePhotos().ToList();
        var people = FolderSorter.PeopleNames(photos.SelectMany(m => m.Faces.Where(f => f.HasName).Select(f => f.Name)).Distinct(TextFold.Names));
        try { _savedRows ??= JsonSerializer.Deserialize<Dictionary<string, SavedRow>>(_db.GetSetting("arrange_folders") ?? "{}"); }
        catch (JsonException) { }
        _savedRows ??= new();
        // Where the photo is now that once stood next to such a video.
        var byId = photos.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
        var photoNow = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (old, id) in _db.MovedPhotos())
            if (byId.TryGetValue(id, out var m) && !m.Path.Equals(old, StringComparison.OrdinalIgnoreCase)) photoNow[WithoutExtension(old)] = m.Path;

        var folders = photos.Select(m => (Root: RootOf(m)!, Folder: m.RelativeDir, Item: m, Video: false))
            .Concat(videos.Select(v => (v.Root, v.Folder, Item: v.Video, Video: true)));
        return folders.GroupBy(x => (Root: x.Root.TrimEnd('\\').ToLowerInvariant(), Folder: x.Folder.ToLowerInvariant())).Select(g =>
        {
            var first = g.First();
            var row = new FolderRow { Root = first.Root, Folder = first.Folder, Items = g.Where(x => !x.Video).Select(x => x.Item).ToList(), Videos = g.Where(x => x.Video).Select(x => x.Item).ToList() };
            foreach (var v in row.Videos)
                if (photoNow.TryGetValue(WithoutExtension(v.Path), out var photo)) row.Beside[v] = photo;
            if (_savedRows.TryGetValue(Path.Combine(row.Root, row.Folder), out var s)) { row.Use = s.Use; row.Name = s.Name; row.Year = s.Year; row.Chosen = true; }
            else
            {
                var (use, name, year) = FolderSorter.Guess(row.Folder, people);
                row.Use = use; row.Name = name; row.Year = year > 0 ? year.ToString() : "";
            }
            row.Edited = Remember;
            return row;
        }).OrderByDescending(r => r.Count + r.Videos.Count).ThenBy(r => r.Folder, NaturalComparer.Instance).ToList();
    }

    private static string WithoutExtension(string path) => Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));

    private void Remember(FolderRow row)
    {
        row.Chosen = true;
        _savedRows![Path.Combine(row.Root, row.Folder)] = new(row.Use, row.Name, row.Year);
        _db.SetSetting("arrange_folders", JsonSerializer.Serialize(_savedRows));
        RowEdited?.Invoke(row);
    }

    /// <summary>After a move: choices for folders that were already arranged ("2021\Tatil") are done. Kept, they would also move what comes there later.</summary>
    public void ForgetArranged(IEnumerable<FolderRow> rows)
    {
        if (_savedRows == null) return;
        var gone = rows.Where(r => r.Folder.Split('\\')[0] is var top && (FolderRoles.YearOfFolder(top) > 0 || top == Organizer.UnknownYear))
            .Count(r => _savedRows.Remove(Path.Combine(r.Root, r.Folder)));
        if (gone > 0) _db.SetSetting("arrange_folders", JsonSerializer.Serialize(_savedRows));
    }

    /// <summary>Set by the open window: a row was changed.</summary>
    public Action<FolderRow>? RowEdited { get; set; }

    /// <summary>Where the photos of these folders belong. Nothing is moved.</summary>
    public async Task<List<MovePlan>> PlanArchiveAsync(IReadOnlyList<FolderRow> rows)
    {
        // The values are read here (they can change while we work); only looking at the disk happens in the background.
        var changes = new Dictionary<MediaItem, (PlaceChange Change, string Root)>();
        var template = PhotoTemplate;
        var put = _db.MovedVideos();
        foreach (var r in rows.Where(r => r.Use != FolderUse.Stay))
            // A video arranged before stays there until the user decides otherwise about its folder.
            foreach (var m in r.Items.Concat(r.Videos.Where(v => r.Chosen || !put.Contains(v.Path))))
                changes[m] = (FolderSorter.Change(m, r.Folder, r.Use, r.Name, r.YearNumber, r.Chosen && InPlace(m)) with { Beside = r.Beside.GetValueOrDefault(m) }, r.Root);
        bool InPlace(MediaItem m) => string.Equals(Path.GetDirectoryName(Organizer.RelativeTarget(m, template)), m.RelativeDir, StringComparison.OrdinalIgnoreCase);
        // Photos choose their names first: a live photo and its video must stay a pair.
        var order = changes.Keys.OrderBy(m => m.Id == 0).ToList();
        return await Task.Run(() => Organizer.Plan(order, m => changes[m].Root, _ => template, p => _db.ShortcutsTo(p), m => changes[m].Change));
    }

    /// <summary>
    /// Gives an arranged photo its album and year as its own values, so that the new place keeps fitting it.
    /// Unlike in a normal organize the old folders' names do not become tags ("DCIM", "Film Rulosu").
    /// </summary>
    private static void FixArranged(MediaItem m, PlaceChange change, List<MoveRecord> before)
    {
        void Set(string field, List<string> value)
        {
            before.Add(new MoveRecord(m.Id, "field", field, UserList(m, field) is { } old ? JsonSerializer.Serialize(old) : ""));
            m.UserFields.Add(field);
            m.UserValues[field] = value;
        }
        var year = change.Year ?? m.Year;
        if (change.Year != null || (m.FolderYear > 0 && m.FolderYear != m.PhotoYear && !m.UserFields.Contains(Fields.Year)))
            Set(Fields.Year, new() { year.ToString() });
        var album = change.Album ?? "";
        if (!m.UserFields.Contains(Fields.Album) || (m.UserValues.GetValueOrDefault(Fields.Album)?.FirstOrDefault() ?? "") != album)
            Set(Fields.Album, album.Length > 0 ? new() { album } : new());
        // Meanings the user gave to folder names would be lost with the folders.
        foreach (var f in new[] { Fields.Artist, Fields.Genre, Fields.Group })
            if (m.FolderValues.ContainsKey(f) && !m.UserFields.Contains(f)) Set(f, m.Get(f).ToList());
        if (m.RatingFrom == RatingSource.Folder && m.Rating > 0) m.RatingFrom = RatingSource.User;
    }

    /// <summary>Undo: the arranged photos get back the album and year they had as their own (or none).</summary>
    private List<MediaItem> RestoreArranged(IEnumerable<MoveRecord> fields, Dictionary<long, MediaItem> byId)
    {
        var changed = new HashSet<MediaItem>();
        foreach (var r in fields)
        {
            if (!byId.TryGetValue(r.MediaId, out var m)) continue;
            if (r.NewPath.Length == 0) { m.UserFields.Remove(r.OldPath); m.UserValues.Remove(r.OldPath); }
            else { m.UserFields.Add(r.OldPath); m.UserValues[r.OldPath] = JsonSerializer.Deserialize<List<string>>(r.NewPath) ?? new(); }
            changed.Add(m);
        }
        foreach (var m in changed) m.RefreshComputed();
        if (changed.Count > 0) _db.SaveUserEdits(changed);
        return changed.ToList();
    }
}
