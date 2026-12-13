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

    public sealed record WriteResult(int Written, int NotSupported, List<string> Errors);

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
        Faces = m.IsPhoto ? m.Faces.Where(f => f.HasName).ToArray() : Array.Empty<FaceBox>(),
    };

    /// <summary>
    /// Photos: the people and the album are written as keywords too, because Apple Photos, Lightroom and most
    /// other programs read keywords but not people/album fields. (Hidden again when the file is read back.)
    /// </summary>
    private static string[] TagsForFile(MediaItem m)
    {
        if (!m.IsPhoto) return m.Get(Fields.Tag).ToArray();
        return m.Get(Fields.Tag).Concat(m.Get(Fields.Artist)).Concat(m.Get(Fields.Album))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>Writes app data into the files' Windows properties. Updates size/date on the items afterwards.</summary>
    public static Task<WriteResult> WriteTagsAsync(IReadOnlyList<MediaItem> items, IProgress<string>? progress) => Run(() =>
    {
        int written = 0, unsupported = 0, i = 0;
        var errors = new List<string>();
        foreach (var m in items)
        {
            i++;
            if (!CanWriteTags(m.Path)) { unsupported++; continue; }
            if (items.Count > 1) progress?.Report($"Dosyalara yazılıyor… {i:N0} / {items.Count:N0}");
            try
            {
                if (MkvTagWriter.IsMkv(m.Path)) MkvTagWriter.Write(m.Path, TagsFor(m));
                else FileTagWriter.Write(m.Path, TagsFor(m));
                m.TagsRead = false; // read back what is now in the file
                var fi = new FileInfo(m.Path);
                m.Size = fi.Length;
                m.Modified = fi.LastWriteTimeUtc;
                written++;
            }
            catch (Exception ex) { errors.Add($"{m.FileName}: {ex.Message}"); }
        }
        return new WriteResult(written, unsupported, errors);
    });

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
