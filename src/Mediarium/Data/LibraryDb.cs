using Mediarium.Models;
using Mediarium.Services;

namespace Mediarium.Data;

/// <summary>
/// Everything the app remembers. Videos, photos and music are kept in separate databases, so their people, groups,
/// folder meanings and so on can't get mixed up; a fourth one holds the app's own settings.
/// </summary>
public sealed class LibraryDb : IDisposable
{
    /// <summary>%LocalAppData%\Mediarium (the edition's name), or MEDIARIUM_DATA if set (used for tests with a separate library).</summary>
    public static string AppDataDir { get; } = Environment.GetEnvironmentVariable("MEDIARIUM_DATA") is { Length: > 0 } custom
        ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Edition.Name);
    public static string ThumbDir { get; } = Path.Combine(AppDataDir, "thumbs");

    /// <summary>The files by kind; null = the settings. The settings come last: once they are there, the old library is split.</summary>
    private static readonly (MediaKind? Kind, string File)[] Files =
        { (MediaKind.Video, "videos.db"), (MediaKind.Photo, "photos.db"), (MediaKind.Audio, "music.db"), (null, "settings.db") };

    /// <summary>One row of the face tables (Print and At only where the table has them).</summary>
    public sealed record FaceRow(string Table, long MediaId, string Name, string Box, byte[]? Print = null, long At = 0);

    private readonly Dictionary<MediaKind, LibraryFile> _media;
    private readonly LibraryFile _settings;
    /// <summary>Which kind a file number belongs to (the numbers differ between the databases too).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, MediaKind> _kindOf = new();

    public LibraryDb()
    {
        Directory.CreateDirectory(AppDataDir);
        Directory.CreateDirectory(ThumbDir);
        SplitOldLibrary();
        _media = Files.Where(f => f.Kind != null).ToDictionary(f => f.Kind!.Value, f => new LibraryFile(InData(f.File), f.Kind));
        _settings = new LibraryFile(InData("settings.db"), null);
    }

    private static string InData(string file) => Path.Combine(AppDataDir, file);

    private LibraryFile Photos => _media[MediaKind.Photo];
    private LibraryFile For(string path) => _media[LibraryScanner.KindOf(Path.GetExtension(path))];

    /// <summary>Does something in the database each item belongs to.</summary>
    private void Each<T>(IEnumerable<T> list, Func<T, MediaKind> kind, Action<LibraryFile, List<T>> save)
    {
        foreach (var g in list.GroupBy(kind).ToList()) save(_media[g.Key], g.ToList());
    }

    private void EachId(IEnumerable<long> ids, Action<LibraryFile, List<long>> save) =>
        Each(ids.Where(_kindOf.ContainsKey), id => _kindOf[id], save);

    // ---------- the single database of older versions ----------
    /// <summary>
    /// Up to 0.6 everything was in library.db. It is split once: copies are made, each copy keeps its own kind, the numbers
    /// are checked, and only then do the new files take over. The old file stays next to them as library-old.db.
    /// </summary>
    public static void SplitOldLibrary()
    {
        var old = InData("library.db");
        static string New(string file) => InData(file + ".new");
        void TakeOver()
        {
            foreach (var (_, file) in Files)
                if (File.Exists(New(file)) && !File.Exists(InData(file))) File.Move(New(file), InData(file));
        }
        if (File.Exists(InData("settings.db"))) return;
        // The app was stopped right between the last two steps: everything is ready, only the names are missing.
        if (File.Exists(InData("library-old.db")) && File.Exists(New("settings.db"))) { TakeOver(); return; }
        if (!File.Exists(old)) return;

        void DropNew()
        {
            foreach (var (_, file) in Files)
                foreach (var end in new[] { "", "-wal", "-shm" }) File.Delete(New(file) + end);
        }
        DropNew();
        try
        {
            var before = new Dictionary<string, long>();
            using (var whole = new LibraryFile(old, null))
                foreach (var (_, file) in Files) whole.CopyTo(New(file));
            foreach (var (kind, file) in Files)
            {
                using var part = new LibraryFile(New(file), kind);
                if (kind is { } k)
                    foreach (var t in SplitTables.Where(part.HasTable)) before[$"{kind} {t}"] = part.Count(CountOf(t, k));
                part.KeepOnly(kind);
                if (kind != null) part.SaveShortcuts(part.AllShortcuts().Where(l => LibraryScanner.KindOf(Path.GetExtension(l.Target)) == kind).Select(l => (l.Lnk, l.Target)).ToList());
                if (kind is { } k2)
                    foreach (var t in SplitTables.Where(part.HasTable))
                        if (part.Count($"SELECT COUNT(*) FROM {t}") != before[$"{kind} {t}"])
                            throw new InvalidDataException($"Kitaplık türlere ayrılamadı ({file}, {t}). Eski veritabanı olduğu gibi duruyor.");
            }
            File.Move(old, InData("library-old.db"));
        }
        catch { DropNew(); throw; }
        foreach (var end in new[] { "-wal", "-shm" }) File.Delete(old + end);
        TakeOver();
    }

    private static readonly string[] SplitTables =
        { "media", "segment", "user_field", "user_value", "file_value", "archive", "unwritten", "face_print", "face_found", "face_scan", "face_auto", "face_reject", "face_sure" };

    private static string CountOf(string table, MediaKind kind) => table == "media"
        ? $"SELECT COUNT(*) FROM media WHERE kind={(int)kind}"
        : $"SELECT COUNT(*) FROM {table} WHERE media_id IN (SELECT id FROM media WHERE kind={(int)kind})";

    // ---------- settings ----------
    public string? GetSetting(string key) => _settings.GetSetting(key);
    public void SetSetting(string key, string? value) => _settings.SetSetting(key, value);
    /// <summary>Something remembered about one kind of files, kept in that kind's own database.</summary>
    public string? GetSetting(MediaKind kind, string key) => _media[kind].GetSetting(key);
    public void SetSetting(MediaKind kind, string key, string? value) => _media[kind].SetSetting(key, value);

    // ---------- media ----------
    public List<MediaItem> LoadAll()
    {
        var all = new List<MediaItem>();
        foreach (var file in _media.Values) all.AddRange(file.LoadAll());
        foreach (var m in all) _kindOf[m.Id] = m.Kind;
        return all;
    }

    /// <summary>Inserts or updates file facts and folder segments for many items; new items get their number here.</summary>
    public void SaveScanned(IEnumerable<MediaItem> items) => Each(items, m => m.Kind, (file, list) =>
    {
        file.SaveScanned(list);
        foreach (var m in list) if (m.Id > 0) _kindOf[m.Id] = m.Kind;
    });

    public void SaveProbe(MediaItem m) => _media[m.Kind].SaveProbe(m);
    public void SaveUserEdits(IEnumerable<MediaItem> items) => Each(items, m => m.Kind, (file, list) => file.SaveUserEdits(list));
    public void SaveFileTags(IEnumerable<MediaItem> items) => Each(items, m => m.Kind, (file, list) => file.SaveFileTags(list));

    // ---------- the archive, and files still to be written ----------
    public HashSet<long> ArchivedIds() => _media.Values.SelectMany(f => f.ArchivedIds()).ToHashSet();
    public void SetArchived(IEnumerable<long> ids, bool archived) => EachId(ids, (file, list) => file.SetArchived(list, archived));
    public HashSet<long> Unwritten() => _media.Values.SelectMany(f => f.Unwritten()).ToHashSet();
    public void AddUnwritten(IEnumerable<long> ids) => EachId(ids, (file, list) => file.AddUnwritten(list));
    public void RemoveUnwritten(long id) { if (_kindOf.TryGetValue(id, out var k)) _media[k].RemoveUnwritten(id); }

    // ---------- similar files ----------
    public Dictionary<long, (double Duration, byte[] Data)> Looks() => _media[MediaKind.Video].Looks();
    public void SaveLook(long mediaId, double duration, byte[] data) => _media[MediaKind.Video].SaveLook(mediaId, duration, data);
    public List<AlikeRow> AlikeRows(MediaKind kind) => _media[kind].AlikeRows();
    public void SaveAlike(MediaKind kind, IEnumerable<AlikeRow> rows) => _media[kind].SaveAlike(rows);

    // ---------- values hidden from file tags, folder meanings ----------
    public HashSet<string> LoadIgnoredValues(MediaKind kind) => _media[kind].LoadIgnoredValues();
    public void SetIgnoredValues(MediaKind kind, IEnumerable<string> values) => _media[kind].SetIgnoredValues(values);

    /// <summary>The meanings the user picked for folder names, by <see cref="FolderRoles.Key"/>.</summary>
    public Dictionary<string, FolderRole> LoadFolderRoles()
    {
        var d = new Dictionary<string, FolderRole>(StringComparer.OrdinalIgnoreCase);
        foreach (var (kind, file) in _media)
            foreach (var (name, role) in file.LoadFolderRoles()) d[FolderRoles.Key(kind, name)] = role;
        return d;
    }

    public void SetFolderRole(string name, MediaKind kind, FolderRole role) => _media[kind].SetFolderRole(name, role);

    // ---------- shortcuts (.lnk files and what they point to) ----------
    /// <summary>Replaces the stored shortcut list with the one found by the latest scan.</summary>
    public void SaveShortcuts(IEnumerable<(string Lnk, string Target)> links)
    {
        var byFile = links.ToLookup(l => For(l.Target));
        foreach (var file in _media.Values) file.SaveShortcuts(byFile[file]);
        SetSetting("shortcut_index", "1");
    }

    /// <summary>True once a scan has stored the shortcut list (older databases don't have it yet).</summary>
    public bool HasShortcutIndex => GetSetting("shortcut_index") == "1";
    /// <summary>Every shortcut found by the last scan: the file it points to and the .lnk file.</summary>
    public List<(string Target, string Lnk)> AllShortcuts() => _media.Values.SelectMany(f => f.AllShortcuts()).ToList();
    public List<string> ShortcutsTo(string target) => For(target).ShortcutsTo(target);
    public void DeleteShortcutRows(IEnumerable<string> lnkPaths)
    {
        var list = lnkPaths.ToList();
        foreach (var file in _media.Values) file.DeleteShortcutRows(list);
    }
    public void RetargetShortcuts(string oldTarget, string newTarget) => For(oldTarget).RetargetShortcuts(oldTarget, newTarget);

    // ---------- organizing (to undo it) ----------
    /// <summary>One organize may move files of several kinds: the parts have the same number in each database.</summary>
    /// <param name="batch">The number an earlier call gave back, to add to that organize; 0 = a new one.</param>
    public long SaveMoveBatch(IEnumerable<MoveRecord> records, long batch = 0)
    {
        if (batch == 0) batch = _media.Values.Max(f => f.Count("SELECT COALESCE(MAX(batch),0) FROM move_log")) + 1;
        Each(records, r => r.MediaId == 0 ? MediaKind.Photo // a video of the photo archive, moved with the photos
            : _kindOf.TryGetValue(r.MediaId, out var k) ? k : MediaKind.Video, (file, list) => file.SaveMoveBatch(batch, list));
        return batch;
    }

    /// <summary>The most recent organize: its number, time and moves (in the order they were made).</summary>
    public (long batch, DateTime at, List<MoveRecord> records)? LastMoveBatch()
    {
        var parts = _media.Values.Select(f => f.LastMoveBatch()).Where(p => p != null).Select(p => p!.Value).ToList();
        if (parts.Count == 0) return null;
        var last = parts.Max(p => p.batch);
        parts = parts.Where(p => p.batch == last).ToList();
        return (last, parts.Max(p => p.at), parts.SelectMany(p => p.records).ToList());
    }

    public List<(string OldPath, long MediaId)> MovedPhotos() => Photos.MovedFiles();
    public HashSet<string> MovedVideos() => Photos.MovedVideos();
    public void DeleteMoveBatch(long batch) { foreach (var file in _media.Values) file.DeleteMoveBatch(batch); }

    // ---------- faces (only photos have them) ----------
    public List<(long MediaId, string Name, string Box, float[] Print)> FacePrints() => Photos.FacePrints();
    public List<(long MediaId, string Name, string Box, float[] Print)> SureFaces() => Photos.SureFaces();
    public void RenewFacePrint(string table, long mediaId, string box, float[] print) => Photos.RenewFacePrint(table, mediaId, box, print);
    public void AddSureFaces(IEnumerable<(long MediaId, string Name, string Box, float[] Print)> faces) => Photos.AddSureFaces(faces);
    public void SaveFacePrints(long mediaId, IEnumerable<(string Name, string Box, float[] Print)> prints) => Photos.SaveFacePrints(mediaId, prints);
    public void AddFacePrints(IEnumerable<(long MediaId, string Name, string Box, float[] Print)> prints) => Photos.AddFacePrints(prints);
    public Dictionary<long, List<(string Box, float[] Print)>> FoundFaces() => Photos.FoundFaces();
    public void ForgetFoundFaces(IEnumerable<long> mediaIds) => Photos.ForgetFoundFaces(mediaIds);
    public void SaveFoundFaces(long mediaId, IEnumerable<(string Box, float[] Print)> faces) => Photos.SaveFoundFaces(mediaId, faces);
    public List<(long MediaId, string Name, string Box)> FaceMarks(string table) => Photos.FaceMarks(table);
    public void AddFaceMark(string table, long mediaId, string name, string box) => Photos.AddFaceMark(table, mediaId, name, box);
    public void AddFaceMarks(string table, IEnumerable<(long MediaId, string Name, string Box)> marks) => Photos.AddFaceMarks(table, marks);
    public void RemoveFaceAuto(long mediaId, string? name) => Photos.RemoveFaceAuto(mediaId, name);
    public void RemoveFaceAutos(IEnumerable<(long MediaId, string? Name)> marks) => Photos.RemoveFaceAutos(marks);
    public List<FaceRow> FaceRows(IReadOnlySet<long> mediaIds) => Photos.FaceRows(mediaIds);
    public void RestoreFaceRows(IEnumerable<FaceRow> added, IEnumerable<FaceRow> before) => Photos.RestoreFaceRows(added, before);
    public void SaveFaceUndo(string what, string data) => Photos.SaveFaceUndo(what, data);
    public (long At, string What)? LastFaceUndo() => Photos.LastFaceUndo();
    public string FaceUndoData(long at) => Photos.FaceUndoData(at);
    public void DropFaceUndo(long at) => Photos.DropFaceUndo(at);
    public void KeepFacePrints(IEnumerable<(long MediaId, IReadOnlyCollection<string> Boxes)> photos) => Photos.KeepFacePrints(photos);

    public void Dispose()
    {
        foreach (var file in _media.Values) file.Dispose();
        _settings.Dispose();
    }
}
