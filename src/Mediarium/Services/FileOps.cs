using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Mediarium.Models;

namespace Mediarium.Services;

/// <summary>
/// Everything that changes files on disk lives here: writing tags, renaming,
/// fixing shortcuts. All work runs one job at a time on a single STA thread
/// (Windows shell objects want that).
/// </summary>
public static class FileOps
{
    private static readonly BlockingCollection<Action> Queue = new();

    static FileOps()
    {
        var t = new Thread(() => { foreach (var job in Queue.GetConsumingEnumerable()) job(); })
        { IsBackground = true, Name = "FileOps" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    /// <summary>Runs work on the file-operations thread (one job at a time).</summary>
    public static Task<T> RunAsync<T>(Func<T> f) => Run(f);

    private static Task<T> Run<T>(Func<T> f)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue.Add(() =>
        {
            try { tcs.SetResult(f()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    /// <summary>MP4/MOV/WMV through Windows; MKV through MKVToolNix when it is installed.</summary>
    public static bool CanWriteTags(string path) =>
        FileTagWriter.CanWrite(path) || (MkvTagWriter.IsMkv(path) && MkvTagWriter.Available);

    /// <summary>Busy: open in another program (a player, for example), to be tried again when it is closed.</summary>
    public sealed record WriteResult(int Written, int NotSupported, List<string> Errors, List<MediaItem> Busy);

    private static bool IsSharing(int hr) => hr is unchecked((int)0x80070020) or unchecked((int)0x80070021) or unchecked((int)0x80030020) or unchecked((int)0x80030021);

    /// <summary>Another program has the file open.</summary>
    public static bool InUse(string path)
    {
        try { using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 1); return false; }
        catch (IOException ex) { return IsSharing(ex.HResult); }
        catch { return false; }
    }

    public static FileTags TagsFor(MediaItem m) => new()
    {
        Title = m.RawTitle, // only a title the user typed; otherwise keep the file's own
        Artists = m.Get(Fields.Artist).ToArray(),
        Genres = m.Get(Fields.Genre).ToArray(),
        Group = m.Get(Fields.Group).Count > 0 ? string.Join("; ", m.Get(Fields.Group)) : "",
        Album = m.Get(Fields.Album).Count > 0 ? string.Join("; ", m.Get(Fields.Album)) : "",
        Tags = TagsForFile(m),
        Rating = m.Rating,
        Year = m.IsAudio ? m.Year : 0, // only songs have a year field Windows can write
        // A place the app worked out from the position stays in the app; one the user typed or changed goes into the file.
        Place = m.IsPhoto && m.UserFields.Contains(Fields.Place) ? m.Get(Fields.Place).FirstOrDefault() ?? "" : null,
        Faces = m.IsPhoto ? m.Faces.Where(f => f.HasName).ToArray() : Array.Empty<FaceBox>(),
    };

    /// <summary>
    /// Photos: the people, the album and a typed place are written as keywords too, because Apple Photos, Lightroom and most
    /// other programs read keywords but not people/album fields. (Hidden again when the file is read back.)
    /// </summary>
    private static string[] TagsForFile(MediaItem m)
    {
        if (!m.IsPhoto) return m.Get(Fields.Tag).ToArray();
        return m.Get(Fields.Tag).Concat(m.Get(Fields.Artist)).Concat(m.Get(Fields.Album))
            .Concat(m.PlaceIsOwn ? m.Get(Fields.Place) : Array.Empty<string>())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>Writes app data into the files' Windows properties. Updates size/date on the items afterwards.</summary>
    /// <param name="done">Called for each file that needs no other try: not for those open elsewhere or not found.</param>
    /// <param name="missingOnly">Only files that don't hold the user's values yet; what they held before is noted in <see cref="OldValues"/>.</param>
    /// <param name="keepDate">The files keep their modification date (writes the user didn't start file by file).</param>
    public static Task<WriteResult> WriteTagsAsync(IReadOnlyList<MediaItem> items, IProgress<string>? progress, Action<MediaItem>? done = null,
        bool missingOnly = false, bool keepDate = false, string? ffprobe = null) => Run(() =>
    {
        int written = 0, unsupported = 0, i = 0;
        var errors = new List<string>();
        var busy = new List<MediaItem>();
        foreach (var m in items)
        {
            i++;
            if (!CanWriteTags(m.Path)) { unsupported++; done?.Invoke(m); continue; }
            if (items.Count > 1) progress?.Report($"Dosyalara yazılıyor… {i:N0} / {items.Count:N0}");
            var date = File.GetLastWriteTimeUtc(m.Path);
            void KeepDate() { if (keepDate && File.Exists(m.Path)) try { File.SetLastWriteTimeUtc(m.Path, date); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
            try
            {
                if (missingOnly)
                {
                    var now = MkvTagWriter.IsMkv(m.Path) ? ffprobe == null ? null : FileTagReader.ReadWithFfprobe(m.Path, ffprobe, false) : FileTagWriter.Read(m.Path);
                    if (now != null && HasUserValues(m, now)) { done?.Invoke(m); continue; }
                    if (now != null) File.AppendAllText(OldValues, System.Text.Json.JsonSerializer.Serialize(new { At = DateTime.Now, m.Path, Tags = now }, WithFields) + "\n");
                }
                if (MkvTagWriter.IsMkv(m.Path)) MkvTagWriter.Write(m.Path, TagsFor(m));
                else FileTagWriter.Write(m.Path, TagsFor(m));
                KeepDate();
                m.TagsRead = false; // read back what is now in the file
                var fi = new FileInfo(m.Path);
                m.Size = fi.Length;
                m.Modified = fi.LastWriteTimeUtc;
                written++;
            }
            catch (Exception ex)
            {
                if (IsSharing(ex.HResult) || InUse(m.Path)) { busy.Add(m); continue; }
                KeepDate(); // part of it may have been written
                errors.Add($"{m.FileName}: {ex.Message}");
                if (!File.Exists(m.Path)) continue; // moved meanwhile, or its disk is gone: tried again at the next start
            }
            done?.Invoke(m);
        }
        return new WriteResult(written, unsupported, errors, busy);
    });

    /// <summary>What files held before their missing values were filled in: one JSON line per file.</summary>
    public static string OldValues => Path.Combine(Data.LibraryDb.AppDataDir, "dosyalardaki-eski-bilgiler.jsonl");
    private static readonly System.Text.Json.JsonSerializerOptions WithFields = new()
    { IncludeFields = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Whether everything the user typed or chose for this item is in the file (values that only come from folder names don't count).</summary>
    public static bool HasUserValues(MediaItem m, FileTags file)
    {
        static HashSet<string> Set(IEnumerable<string?> v) => v.SelectMany(x => (x ?? "").Split(';', ',')).Select(x => x.Trim())
            .Where(x => x.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var want = TagsFor(m);
        if (m.RatingFrom == RatingSource.User && file.Rating != m.Rating) return false;
        if (m.RawTitle != null && !MkvTagWriter.IsMkv(m.Path) && (file.Title ?? "") != m.RawTitle) return false;
        bool Differs(string field, IEnumerable<string?> wanted, IEnumerable<string?> there) => m.UserFields.Contains(field) && !Set(wanted).SetEquals(Set(there));
        if (m.IsPhoto)
        {
            var words = Set(file.Tags);
            if (m.UserFields.Contains(Fields.Tag) ? !words.SetEquals(Set(want.Tags))
                : new[] { Fields.Artist, Fields.Album, Fields.Place }.Any(f => m.UserFields.Contains(f) && !Set(m.Get(f)).IsSubsetOf(words))) return false;
            // Only JPEG has a place for people and places; elsewhere they are keywords.
            return !PhotoPeople.CanWrite(m.Path)
                || !Differs(Fields.Artist, want.Artists, file.Artists) && !Differs(Fields.Place, new[] { want.Place }, new[] { file.Place });
        }
        return !Differs(Fields.Artist, want.Artists, file.Artists) && !Differs(Fields.Genre, want.Genres, file.Genres)
            && !Differs(Fields.Group, new[] { want.Group }, new[] { file.Group }) && !Differs(Fields.Album, new[] { want.Album }, new[] { file.Album })
            && !Differs(Fields.Tag, want.Tags, file.Tags) && !(m.IsAudio && m.UserFields.Contains(Fields.Year) && file.Year != m.Year);
    }

    /// <summary>Characters Windows doesn't allow in file names.</summary>
    public static string? ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Ad boş olamaz.";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "Ad şu karakterleri içeremez: \\ / : * ? \" < > |";
        if (name.EndsWith('.') || name.EndsWith(' ')) return "Ad nokta ya da boşlukla bitemez.";
        return null;
    }

    /// <summary>
    /// Renames the file (extension kept) and repoints every .lnk shortcut in the library that targeted it.
    /// Returns the number of shortcuts fixed.
    /// </summary>
    /// <param name="knownShortcuts">Shortcut files recorded by the last scan; null = search the whole library (slow on big disks).</param>
    public static Task<int> RenameAsync(MediaItem m, string newBaseName, string libraryRoot, IReadOnlyList<string>? knownShortcuts) => Run(() =>
    {
        var err = ValidateName(newBaseName);
        if (err != null) throw new IOException(err);
        var oldPath = m.Path;
        var newPath = Path.Combine(Path.GetDirectoryName(oldPath)!, newBaseName.Trim() + Path.GetExtension(oldPath));
        if (string.Equals(oldPath, newPath, StringComparison.Ordinal)) return 0;
        if (!string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase) && File.Exists(newPath))
            throw new IOException("Bu klasörde aynı adlı bir dosya zaten var.");

        File.Move(oldPath, newPath);
        m.Path = newPath;
        m.FileName = Path.GetFileName(newPath);

        int fixedLinks = 0;
        IEnumerable<string>? candidates = knownShortcuts;
        if (candidates == null && Directory.Exists(libraryRoot))
            candidates = Directory.EnumerateFiles(libraryRoot, "*.lnk",
                new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true });
        if (candidates != null)
        {
            foreach (var lnk in candidates)
            {
                if (!File.Exists(lnk)) continue;
                if (!string.Equals(ShortcutReader.GetTarget(lnk), oldPath, StringComparison.OrdinalIgnoreCase)) continue;
                ShortcutWriter.Retarget(lnk, newPath);
                fixedLinks++;
            }
        }
        return fixedLinks;
    });

    /// <summary>
    /// Sends files to the Recycle Bin (never a permanent delete without Windows asking first:
    /// if a file is too big for the bin, Windows shows its own warning). Returns the files that are really gone.
    /// </summary>
    public static Task<List<string>> RecycleAsync(IReadOnlyList<string> paths, IntPtr owner) => Run(() =>
    {
        var existing = paths.Where(File.Exists).ToList();
        if (existing.Count == 0) return new List<string>();
        var op = new SHFILEOPSTRUCT
        {
            hwnd = owner,
            wFunc = FO_DELETE,
            pFrom = string.Join("\0", existing) + "\0", // list must end with two NULs; the marshaler adds one
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING,
        };
        SHFileOperation(ref op);
        return existing.Where(p => !File.Exists(p)).ToList();
    });

    private const uint FO_DELETE = 3;
    private const ushort FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    /// <summary>Opens the Windows "Properties" dialog for a file.</summary>
    public static void ShowWindowsProperties(string path) => SHObjectProperties(IntPtr.Zero, SHOP_FILEPATH, path, null);

    private const uint SHOP_FILEPATH = 2;
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SHObjectProperties(IntPtr hwnd, uint type, string name, string? page);
}
