using System.Diagnostics;
using System.Windows;
using Mediarium.Data;
using Mediarium.Models;
using Mediarium.Services;

namespace Mediarium.ViewModels;

public sealed class SortOption
{
    public SortOption(string title, Func<IEnumerable<MediaItem>, bool, IEnumerable<MediaItem>> apply) { Title = title; Apply = apply; }
    public string Title { get; }
    public Func<IEnumerable<MediaItem>, bool, IEnumerable<MediaItem>> Apply { get; }
    public override string ToString() => Title;
}

public sealed partial class MainViewModel : Observable, IDisposable
{
    private readonly LibraryDb _db;
    private readonly ThumbnailService _thumbs;
    private List<MediaItem> _all = new();
    private Dictionary<string, FolderRole> _roles;
    private CancellationTokenSource? _work;

    public MainViewModel()
    {
        _db = new LibraryDb();
        _roles = _db.LoadFolderRoles();
        // Video folders and photo folders are separate lists. Older versions had one list of folders
        // ("library_roots", or a single "library_root"): those become video folders.
        static string[] Split(string? s) => (s ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var videoSetting = _db.GetSetting("video_roots");
        foreach (var r in videoSetting != null ? Split(videoSetting) : Split(_db.GetSetting("library_roots") ?? _db.GetSetting("library_root")))
            VideoRoots.Add(r);
        foreach (var r in Split(_db.GetSetting("photo_roots"))) PhotoRoots.Add(r);
        foreach (var r in Split(_db.GetSetting("audio_roots"))) AudioRoots.Add(r);
        _kindFilter = Enum.TryParse<KindFilter>(_db.GetSetting("kind_filter"), out var kf) ? kf : KindFilter.Video;
        _photoViewerPath = _db.GetSetting("photo_viewer_path") ?? "";
        _playerPath = _db.GetSetting("player_path") ?? "";
        _musicPlayerPath = _db.GetSetting("music_player_path") ?? "";
        _writeFiles = _db.GetSetting("write_files") != "0"; // on unless the user turned it off
        _watch = _db.GetSetting("watch_folder") != "0";
        _thumbs = new ThumbnailService(_db, _db.GetSetting("ffmpeg_dir"));

        Dimensions = new List<BrowseDimension>
        {
            new(Fields.Artist, "Sanatçı", "(Sanatçısı olmayan)", "Kişi", "(Kişisi olmayan)"),
            new(Fields.Genre, "Tür", "(Türü olmayan)"),
            new(Fields.Group, "Grup", "(Grubu olmayan)"),
            new(Fields.Album, "Albüm", "(Albümü olmayan)"),
            new(Fields.Tag, "Etiket", "(Etiketi olmayan)"),
            new(Fields.Place, "Yer", "(Yeri olmayan)"),
            new(BrowseDimension.FolderKey, "Klasör", "(Ana klasörde olan)"),
            new(BrowseDimension.RatingKey, "Puan", "(Puansız)"),
        };
        _currentDimension = Dimensions[0];
        foreach (var d in Dimensions) d.Scope = KindShown;

        static IOrderedEnumerable<MediaItem> By<T>(IEnumerable<MediaItem> s, bool desc, Func<MediaItem, T> k) =>
            desc ? s.OrderByDescending(k) : s.OrderBy(k);
        var cmp = NaturalComparer.Instance;
        SortOptions = new List<SortOption>
        {
            new("Başlık", (s, d) => d ? s.OrderByDescending(m => m.Title, cmp) : s.OrderBy(m => m.Title, cmp)),
            new("Sanatçı", (s, d) => (d ? s.OrderByDescending(m => m.Artists, cmp) : s.OrderBy(m => m.Artists, cmp)).ThenBy(m => m.Title, cmp)),
            new("Puan", (s, d) => By(s, !d, m => m.Rating).ThenBy(m => m.Title, cmp)),
            new("Eklenme tarihi", (s, d) => By(s, !d, m => m.Added).ThenBy(m => m.Title, cmp)),
            new("Dosya tarihi", (s, d) => By(s, !d, m => m.Modified)),
            new("Süre", (s, d) => By(s, !d, m => m.Duration)),
            new("Boyut", (s, d) => By(s, !d, m => m.Size)),
            new("Klasör", (s, d) => (d ? s.OrderByDescending(m => m.RelativeDir, cmp) : s.OrderBy(m => m.RelativeDir, cmp)).ThenBy(m => m.Title, cmp)),
            new("Oynatma sayısı", (s, d) => By(s, !d, m => m.PlayCount)),
            new("Tür", (s, d) => (d ? s.OrderByDescending(m => m.Genres, cmp) : s.OrderBy(m => m.Genres, cmp)).ThenBy(m => m.Title, cmp)),
            new("Grup", (s, d) => (d ? s.OrderByDescending(m => m.Groups, cmp) : s.OrderBy(m => m.Groups, cmp)).ThenBy(m => m.Title, cmp)),
            // Songs of an album in track order.
            new("Albüm", (s, d) => (d ? s.OrderByDescending(m => m.Albums, cmp) : s.OrderBy(m => m.Albums, cmp)).ThenBy(m => m.Track).ThenBy(m => m.Title, cmp)),
            new("Parça", (s, d) => By(s, d, m => m.Track).ThenBy(m => m.Title, cmp)),
            new("Yıl", (s, d) => By(s, !d, m => m.Year).ThenBy(m => m.Albums, cmp).ThenBy(m => m.Track)),
            new("Etiket", (s, d) => (d ? s.OrderByDescending(m => m.Tags, cmp) : s.OrderBy(m => m.Tags, cmp)).ThenBy(m => m.Title, cmp)),
            new("Çözünürlük", (s, d) => By(s, !d, m => m.Height).ThenBy(m => m.Title, cmp)),
            new("Çekim tarihi", (s, d) => By(s, !d, m => m.Taken ?? DateTime.MinValue).ThenBy(m => m.Title, cmp)),
            new("Yer", (s, d) => (d ? s.OrderByDescending(m => m.Places, cmp) : s.OrderBy(m => m.Places, cmp)).ThenBy(m => m.Taken ?? DateTime.MinValue).ThenBy(m => m.Title, cmp)),
            new("Makine", (s, d) => (d ? s.OrderByDescending(m => m.Camera ?? "", cmp) : s.OrderBy(m => m.Camera ?? "", cmp)).ThenBy(m => m.Title, cmp)),
            new("Dosya türü", (s, d) => (d ? s.OrderByDescending(m => m.Extension) : s.OrderBy(m => m.Extension)).ThenBy(m => m.Title, cmp)),
        };
        _sort = SortOptions.First(o => o.Title == "Eklenme tarihi"); // newest first when the app opens

        ScanCommand = new RelayCommand(() => _ = ScanAsync(), () => !IsBusy && AllRootPaths.Any(Directory.Exists));
        PlayCommand = new RelayCommand(p => Play(p as MediaItem ?? Edit.First), _ => Edit.HasItems);
        ShowInFolderCommand = new RelayCommand(() => ShowInFolder(Edit.First), () => Edit.IsSingle);
        SaveEditCommand = new RelayCommand(SaveEdit, () => Edit.HasItems);
        ResetEditCommand = new RelayCommand(ResetEdit, () => Edit.HasItems);
        RateCommand = new RelayCommand(p => Rate(Convert.ToInt32(p)), _ => Edit.HasItems);
        ClearFiltersCommand = new RelayCommand(ClearFilters);
        SetRoleCommand = new RelayCommand(p => { if (p is object[] a) SetRole((string)a[0], (FolderRole)a[1]); });
        ToggleSortDirCommand = new RelayCommand(() => SortDescending = !SortDescending);
        StopCommand = new RelayCommand(() => _work?.Cancel(), () => IsBusy);
    }

    // ---------- state ----------
    public List<BrowseDimension> Dimensions { get; }
    public List<SortOption> SortOptions { get; }
    public EditModel Edit { get; } = new();

    private BrowseDimension _currentDimension;
    public BrowseDimension CurrentDimension { get => _currentDimension; set => Set(ref _currentDimension, value); }

    private IReadOnlyList<MediaItem> _items = Array.Empty<MediaItem>();
    public IReadOnlyList<MediaItem> Items { get => _items; private set => Set(ref _items, value); }

    private string _search = "";
    public string SearchText { get => _search; set { if (Set(ref _search, value)) Refresh(); } }

    private int _minRating;
    public int MinRating { get => _minRating; set { if (Set(ref _minRating, value)) Refresh(); } }

    private SortOption _sort;
    public SortOption Sort { get => _sort; set { if (Set(ref _sort, value)) Refresh(); } }

    private bool _desc;
    public bool SortDescending { get => _desc; set { if (Set(ref _desc, value)) Refresh(); } }

    private bool _gridView = true;
    public bool IsGridView { get => _gridView; set => Set(ref _gridView, value); }

    // ---------- library folders ----------
    /// <summary>Folders whose videos are in the library (pictures in them are not, except cover art).</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> VideoRoots { get; } = new();
    /// <summary>Folders whose photos are in the library. The same folder can be in several lists.</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> PhotoRoots { get; } = new();
    /// <summary>Folders whose music files are in the library.</summary>
    public System.Collections.ObjectModel.ObservableCollection<string> AudioRoots { get; } = new();

    public System.Collections.ObjectModel.ObservableCollection<string> RootsFor(MediaKind kind) =>
        kind switch { MediaKind.Photo => PhotoRoots, MediaKind.Audio => AudioRoots, _ => VideoRoots };

    public static string KindNoun(MediaKind kind) =>
        kind switch { MediaKind.Photo => "fotoğraf", MediaKind.Audio => "müzik", _ => "video" };

    /// <summary>Every folder to scan or watch, once.</summary>
    public List<string> AllRootPaths => VideoRoots.Concat(PhotoRoots).Concat(AudioRoots).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Short text for the toolbar.</summary>
    public string LibraryRootsText
    {
        get
        {
            var lists = new[] { (MediaKind.Video, VideoRoots), (MediaKind.Photo, PhotoRoots), (MediaKind.Audio, AudioRoots) }
                .Where(x => x.Item2.Count > 0).ToList();
            if (lists.Count == 0) return "Klasör seçilmedi";
            if (lists.Count == 1 && lists[0].Item2.Count == 1)
                return lists[0].Item1 switch { MediaKind.Photo => "Fotoğraf: ", MediaKind.Audio => "Müzik: ", _ => "Video: " } + lists[0].Item2[0];
            return string.Join(", ", lists.Select(x => $"{x.Item2.Count} {KindNoun(x.Item1)}")) + " klasörü";
        }
    }

    public bool HasLibrary => VideoRoots.Count + PhotoRoots.Count + AudioRoots.Count > 0;

    public void AddLibraryRoot(string folder, MediaKind kind)
    {
        folder = Path.GetFullPath(folder).TrimEnd('\\');
        if (folder.Length == 2) folder += "\\"; // a whole drive ("E:\")
        var list = RootsFor(kind);
        var noun = KindNoun(kind);
        // Already covered (same folder, or inside one that is already a folder of this kind)?
        if (list.Any(r => SameOrInside(folder, r))) { Status = $"\"{folder}\" zaten {noun} klasörü."; return; }
        // A new parent replaces the folders of the same kind inside it.
        foreach (var inner in list.Where(r => SameOrInside(r, folder)).ToList()) list.Remove(inner);
        list.Add(folder);
        SaveRoots();
        // Show what was just added (a first music folder would otherwise sit behind "Video").
        if (Kind != KindFilter.All)
            Kind = kind switch { MediaKind.Photo => KindFilter.Photo, MediaKind.Audio => KindFilter.Audio, _ => KindFilter.Video };
        Status = $"\"{folder}\" {noun} klasörü olarak eklendi; taranıyor…";
        _ = ScanAsync(auto: IsBusy); // a scan that is still running would not see it: it is scanned right after
    }

    public void RemoveLibraryRoot(string folder, MediaKind kind)
    {
        if (!RootsFor(kind).Remove(folder)) return;
        SaveRoots();
        Refresh(); // its files are hidden, not deleted: adding the folder again brings everything back
        StartFaceScan(); // faces from that folder no longer count
        var noun = KindNoun(kind);
        Status = $"\"{folder}\" {noun} klasörlerinden çıkarıldı. Dosyalara dokunulmadı; yeniden eklerseniz bilgiler geri gelir.";
    }

    private void SaveRoots()
    {
        _db.SetSetting("video_roots", string.Join("|", VideoRoots));
        _db.SetSetting("photo_roots", string.Join("|", PhotoRoots));
        _db.SetSetting("audio_roots", string.Join("|", AudioRoots));
        _videoPrefixes = _photoPrefixes = _audioPrefixes = null;
        Notify(nameof(LibraryRootsText));
        Notify(nameof(HasLibrary));
        StartWatching();
    }

    private static bool SameOrInside(string path, string root)
    {
        var r = root.TrimEnd('\\') + "\\";
        var p = path.TrimEnd('\\') + "\\";
        return p.StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    private string[]? _videoPrefixes, _photoPrefixes, _audioPrefixes;
    /// <summary>True if the file is inside a folder added for its kind (a video in a video folder, a photo in a photo folder…).</summary>
    private bool InLibrary(MediaItem m)
    {
        _videoPrefixes ??= VideoRoots.Select(r => r.TrimEnd('\\') + "\\").ToArray();
        _photoPrefixes ??= PhotoRoots.Select(r => r.TrimEnd('\\') + "\\").ToArray();
        _audioPrefixes ??= AudioRoots.Select(r => r.TrimEnd('\\') + "\\").ToArray();
        foreach (var p in m.Kind switch { MediaKind.Photo => _photoPrefixes, MediaKind.Audio => _audioPrefixes, _ => _videoPrefixes })
            if (m.Path.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public string? RootOf(MediaItem m) => RootsFor(m.Kind).FirstOrDefault(r => SameOrInside(m.Path, r))
                                          ?? AllRootPaths.FirstOrDefault(r => SameOrInside(m.Path, r));

    // ---------- video / photo / music ----------
    public enum KindFilter { Video, Photo, Audio, All }

    private KindFilter _kindFilter;
    /// <summary>Which kind of files the lists show; remembered between sessions.</summary>
    public KindFilter Kind
    {
        get => _kindFilter;
        set
        {
            if (!Set(ref _kindFilter, value)) return;
            _db.SetSetting("kind_filter", value.ToString());
            foreach (var d in Dimensions) d.Scope = KindShown;
            if (!CurrentDimension.IsShown) CurrentDimension = Dimensions[0];
            Notify(nameof(ShowVideos)); Notify(nameof(ShowPhotos)); Notify(nameof(ShowAudio)); Notify(nameof(ShowAll));
            Refresh();
        }
    }
    public bool ShowVideos { get => _kindFilter == KindFilter.Video; set { if (value) Kind = KindFilter.Video; } }
    public bool ShowPhotos { get => _kindFilter == KindFilter.Photo; set { if (value) Kind = KindFilter.Photo; } }
    public bool ShowAudio { get => _kindFilter == KindFilter.Audio; set { if (value) Kind = KindFilter.Audio; } }
    public bool ShowAll { get => _kindFilter == KindFilter.All; set { if (value) Kind = KindFilter.All; } }

    /// <summary>The one kind the lists show, or null for all.</summary>
    private MediaKind? KindShown => _kindFilter switch
    {
        KindFilter.Video => MediaKind.Video,
        KindFilter.Photo => MediaKind.Photo,
        KindFilter.Audio => MediaKind.Audio,
        _ => null,
    };
    private bool KindMatches(MediaItem m) => KindShown is not { } k || m.Kind == k;

    private string _photoViewerPath;
    /// <summary>Empty = Windows' default program for pictures.</summary>
    public string PhotoViewerPath
    {
        get => _photoViewerPath;
        set { if (Set(ref _photoViewerPath, value)) _db.SetSetting("photo_viewer_path", value); }
    }

    private string _musicPlayerPath;
    /// <summary>Empty = Windows' default program for music (several songs are opened as a playlist).</summary>
    public string MusicPlayerPath
    {
        get => _musicPlayerPath;
        set { if (Set(ref _musicPlayerPath, value)) _db.SetSetting("music_player_path", value); }
    }

    private string _playerPath;
    /// <summary>Empty = use the Windows default program for the file type.</summary>
    public string PlayerPath
    {
        get => _playerPath;
        set { if (Set(ref _playerPath, value)) _db.SetSetting("player_path", value); }
    }

    public string FfmpegStatus => _thumbs.Available ? $"FFmpeg: {_thumbs.FfmpegPath}" : "FFmpeg bulunamadı — küçük resimler oluşturulamaz.";
    public void SetFfmpegFolder(string folder)
    {
        _db.SetSetting("ffmpeg_dir", folder);
        _thumbs.Locate(folder);
        Notify(nameof(FfmpegStatus));
    }

    private string _status = "Hazır";
    public string Status { get => _status; set => Set(ref _status, value); }

    private string _thumbStatus = "";
    public string ThumbStatus { get => _thumbStatus; set => Set(ref _thumbStatus, value); }

    private bool _busy;
    public bool IsBusy { get => _busy; set => Set(ref _busy, value); }

    public string CountText
    {
        get
        {
            var total = _all.Count(m => !m.Missing && Visible(m) && InLibrary(m) && KindMatches(m));
            var noun = _kindFilter switch { KindFilter.Video => "video", KindFilter.Photo => "fotoğraf", KindFilter.Audio => "şarkı", _ => "öğe" };
            return $"{Items.Count:N0} / {total:N0} {noun} · {MediaItem.SizeOf(Items.Sum(m => m.Size))}";
        }
    }

    // ---------- commands ----------
    public RelayCommand ScanCommand { get; }
    public RelayCommand PlayCommand { get; }
    public RelayCommand ShowInFolderCommand { get; }
    public RelayCommand SaveEditCommand { get; }
    public RelayCommand ResetEditCommand { get; }
    public RelayCommand RateCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }
    public RelayCommand SetRoleCommand { get; }
    public RelayCommand ToggleSortDirCommand { get; }
    public RelayCommand StopCommand { get; }

    // ---------- loading & scanning ----------
    public async Task LoadAsync()
    {
        Status = "Kütüphane yükleniyor…";
        var sw = Stopwatch.StartNew();
        _all = await Task.Run(() =>
        {
            foreach (var (kind, hidden) in MediaItem.IgnoredValues) hidden.UnionWith(_db.LoadIgnoredValues(kind));
            var list = _db.LoadAll();
            var archived = _db.ArchivedIds();
            foreach (var m in list)
            {
                FolderRoles.Apply(m, _roles);
                m.Archived = archived.Contains(m.Id);
            }
            return list;
        });
        ApplyShortcutFolders();
        ForgetArchivedThumbs(); // in case the app was not closed properly while the archive was open
        Refresh();
        Status = _all.Count == 0
            ? "Kütüphane boş. Üstten klasörü seçip \"Tara\"ya basın."
            : $"{_all.Count:N0} öğe {sw.ElapsedMilliseconds:N0} ms içinde yüklendi.";
        StartThumbnails();
        StartWatching();
        if (_all.Count > 0 && AllRootPaths.Any(Directory.Exists)) await ScanAsync(auto: true); // catch changes made while closed (also finds cover pictures)
        StartTagReading();
        StartFaceScan();
        // The app was closed while files were still being written: finish that.
        if (WriteToFiles && _db.Unwritten() is { Count: > 0 } left)
            _ = WriteToFilesAsync(_all.Where(m => left.Contains(m.Id) && !m.Missing && InLibrary(m)).ToList(), "Yarım kalan yazma tamamlandı", keepDate: true);
        _ = CompleteFilesAsync();
    }

    /// <summary>Serialises folder scans with the app's own file operations (rename, delete, writing tags).</summary>
    private readonly SemaphoreSlim _fileLock = new(1, 1);

    /// <summary>True while the item list is being refreshed by a background (automatic) scan.</summary>
    public bool BackgroundRefresh { get; private set; }

    /// <param name="auto">Started by the folder watcher or at start-up: quiet, and the list is only refreshed if something changed.</param>
    public async Task ScanAsync(bool auto = false)
    {
        var roots = AllRootPaths.Where(Directory.Exists).ToList();
        var videoRoots = new HashSet<string>(VideoRoots, StringComparer.OrdinalIgnoreCase);
        var photoRoots = new HashSet<string>(PhotoRoots, StringComparer.OrdinalIgnoreCase);
        var audioRoots = new HashSet<string>(AudioRoots, StringComparer.OrdinalIgnoreCase);
        if (roots.Count == 0) return;
        if (IsBusy) { if (auto) _scanPending = true; return; }
        _work?.Cancel();
        _work = new CancellationTokenSource();
        var ct = _work.Token;
        IsBusy = true;
        var sw = Stopwatch.StartNew();
        ScanResult? result = null;
        // Never scan while the app itself is renaming, deleting or writing a file (and vice versa).
        await _fileLock.WaitAsync();
        try
        {
            var progress = new Progress<string>(s => { if (!auto) Status = s; });
            var snapshot = _all.ToList();
            result = await Task.Run(() =>
            {
                // Each library folder is scanned in turn; the results are added up.
                ScanResult? total = null;
                foreach (var root in roots)
                {
                    // A folder only brings in the kind(s) it was added for.
                    var r = LibraryScanner.Scan(root, snapshot, _roles,
                        includeVideos: videoRoots.Contains(root), includePhotos: photoRoots.Contains(root),
                        includeAudio: audioRoots.Contains(root), progress, ct);
                    total = total == null ? r : total.Merge(r);
                }
                ((IProgress<string>)progress).Report("Veritabanına yazılıyor…");
                _db.SaveScanned(total!.Dirty);
                _db.SaveShortcuts(total.Links);
                _db.ForgetFoundFaces(total.EditedPhotos.Where(m => m.Id > 0).Select(m => m.Id));
                return total;
            }, ct);
            // Safety net: if two items ended up on the same database row, keep the one the app already had.
            _all = snapshot.GroupBy(m => m.Id).SelectMany(g => g.Key > 0 ? g.Take(1) : g).ToList();
            ApplyShortcutFolders();
            if (_found is { } found)
                lock (found) foreach (var m in result.EditedPhotos) found.Remove(m.Id);
            if (!auto || !result.NothingChanged)
            {
                BackgroundRefresh = auto;
                try { Refresh(); } finally { BackgroundRefresh = false; }
            }
            if (!auto)
                Status = $"Tarama bitti ({sw.Elapsed.TotalSeconds:0.0} sn): {result.Videos:N0} video, {result.Photos:N0} fotoğraf, {result.Songs:N0} şarkı, {result.Added:N0} yeni, " +
                         $"{result.Changed:N0} değişmiş, {result.Relinked:N0} taşınmış, {result.Missing:N0} kayıp, " +
                         $"{result.Shortcuts:N0} dosyaya kısayol bağlı, {result.Covers:N0} kapak resmi.";
            else if (!result.NothingChanged)
            {
                var parts = new List<string>();
                if (result.Added > 0) parts.Add($"{result.Added:N0} yeni dosya eklendi");
                if (result.Restored > 0) parts.Add($"{result.Restored:N0} dosya geri geldi");
                if (result.Missing > 0) parts.Add($"{result.Missing:N0} dosya klasörden kaldırılmış");
                if (result.Relinked > 0) parts.Add($"{result.Relinked:N0} dosya taşınmış");
                if (result.Changed > 0) parts.Add($"{result.Changed:N0} dosya değişmiş");
                Status = $"Klasör değişti ({DateTime.Now:HH:mm}): " + (parts.Count > 0 ? string.Join(", ", parts) : "klasör yapısı güncellendi") + ".";
            }
        }
        catch (OperationCanceledException) { if (!auto) Status = "Tarama durduruldu."; }
        catch (Exception ex) { App.Log(ex); Status = "Tarama hatası: " + ex.Message; }
        finally { IsBusy = false; _fileLock.Release(); }
        if (result is { NothingChanged: false } || !auto) StartThumbnails();
        StartTagReading();
        if (result is { NothingChanged: false } || !auto) StartFaceScan(); // new photos
        if (_scanPending) { _scanPending = false; Kick(); }
    }

    // ---------- watching the library folder ----------
    private readonly List<FileSystemWatcher> _watchers = new();
    private Timer? _debounce;
    private bool _scanPending;

    private bool _watch;
    /// <summary>Notice files added, removed or renamed in the folder while the app is open.</summary>
    public bool WatchFolder
    {
        get => _watch;
        set { if (Set(ref _watch, value)) { _db.SetSetting("watch_folder", value ? "1" : "0"); StartWatching(); } }
    }

    private void StartWatching()
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
        if (!WatchFolder) return;
        foreach (var root in AllRootPaths.Where(Directory.Exists))
        {
            try
            {
                var w = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
                    InternalBufferSize = 64 * 1024,
                };
                FileSystemEventHandler onChange = (_, e) => { if (Relevant(e.FullPath)) Kick(); };
                w.Created += onChange;
                w.Deleted += onChange;
                w.Changed += onChange;
                w.Renamed += (_, e) => { if (Relevant(e.FullPath) || Relevant(e.OldFullPath)) Kick(); };
                w.Error += (_, _) => Kick(); // too many changes at once: just rescan
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception ex) { App.Log(ex); }
        }
    }

    /// <summary>Videos, photos, shortcuts and folders matter; anything else (subtitles…) is ignored.</summary>
    private static bool Relevant(string path)
    {
        if (Path.GetFileName(path).StartsWith(FileTagWriter.TempPrefix, StringComparison.Ordinal)) return false; // Mediarium's own copy while writing
        var ext = Path.GetExtension(path);
        return ext.Length == 0 // probably a folder
               || LibraryScanner.VideoExt.Contains(ext)
               || LibraryScanner.PhotoExt.Contains(ext)
               || LibraryScanner.AudioExt.Contains(ext)
               || ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Waits until the folder has been quiet for 2 seconds (copies fire many events), then rescans once.</summary>
    private void Kick()
    {
        _debounce ??= new Timer(_ => Application.Current?.Dispatcher.BeginInvoke(() => _ = ScanAsync(auto: true)));
        _debounce.Change(TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
    }

    // ---------- reading the files' own tags ----------
    private string _tagStatus = "";
    public string TagStatus { get => _tagStatus; set => Set(ref _tagStatus, value); }

    private Thread? _tagThread;
    private volatile bool _tagRestart;

    /// <summary>
    /// Reads tags stored inside files that haven't been read yet (new or changed files), one file at a time
    /// on a background thread (gentle on spinning disks), refreshing the list every few seconds.
    /// </summary>
    private bool _tagRefreshPending;
    private readonly Stopwatch _tagRefreshClock = Stopwatch.StartNew();

    private void StartTagReading()
    {
        if (_tagThread is { IsAlive: true }) { _tagRestart = true; return; }
        var ui = Application.Current.Dispatcher;
        var ffprobe = _thumbs.FfprobePath;
        _tagThread = new Thread(() =>
        {
            do
            {
                _tagRestart = false;
                var todo = _all.Where(m => !m.TagsRead && !m.Missing && m.Id > 0).ToList();
                var batch = new List<MediaItem>();
                var last = Stopwatch.StartNew();
                int done = 0, changed = 0;
                foreach (var m in todo)
                {
                    if (_closing) return;
                    if (!File.Exists(m.Path)) continue; // its disk is not connected: try again next time
                    var before = Snapshot(m);
                    if (!FileTagReader.Read(m, ffprobe)) m.TagsRead = true; // unreadable: don't retry until the file changes
                    if (Snapshot(m) != before) changed++;
                    batch.Add(m);
                    done++;
                    if (batch.Count >= 200 || last.ElapsedMilliseconds > 3000)
                    {
                        Flush(batch, changed > 0, done, todo.Count);
                        batch = new List<MediaItem>();
                        changed = 0;
                        last.Restart();
                    }
                }
                Flush(batch, changed > 0, done, todo.Count);
            } while (_tagRestart && !_closing);
            ui.BeginInvoke(() =>
            {
                TagStatus = "";
                // Names that came with the files are examples too: the face scan may have had nobody to look for until now.
                if (_found is null or { Count: 0 }) StartFaceScan();
            });

            void Flush(List<MediaItem> items, bool anyChanged, int done, int total)
            {
                if (items.Count == 0 || _closing) return;
                try { _db.SaveFileTags(items); }
                catch (Exception ex) { App.Log(ex); return; }
                ui.BeginInvoke(() =>
                {
                    TagStatus = done < total ? $"Dosya bilgileri okunuyor: {done:N0} / {total:N0}" : "";
                    if (anyChanged)
                    {
                        foreach (var m in items) FolderRoles.Apply(m, _roles);
                        _tagRefreshPending = true;
                    }
                    // Rebuilding the list is the slow part with many files: at most every few seconds, and once at the end.
                    if (!_tagRefreshPending || (done < total && _tagRefreshClock.ElapsedMilliseconds < 10000)) return;
                    _tagRefreshPending = false;
                    _tagRefreshClock.Restart();
                    BackgroundRefresh = true;
                    try { Refresh(); } finally { BackgroundRefresh = false; }
                });
            }
        })
        { IsBackground = true, Name = "TagReader", Priority = ThreadPriority.BelowNormal };
        _tagThread.SetApartmentState(ApartmentState.STA); // Windows property system
        _tagThread.Start();
    }

    private static string Snapshot(MediaItem m) =>
        m.FileRating + "|" + string.Join("|", m.FileValues.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + string.Join(",", kv.Value)));

    private bool _closing;

    // ---------- values hidden from file tags ----------
    public void IgnoreFileValue(string value, MediaKind kind)
    {
        MediaItem.IgnoredValues[kind] = new(MediaItem.IgnoredValues[kind], StringComparer.OrdinalIgnoreCase) { value };
        _db.SetIgnoredValues(kind, MediaItem.IgnoredValues[kind]);
        foreach (var m in _all.Where(m => m.Kind == kind)) m.RefreshComputed();
        Refresh();
        Status = $"\"{value}\" artık {KindNoun(kind)} dosyalarından gelen bilgilerde gösterilmeyecek. Ayarlar'dan geri alabilirsiniz.";
    }

    /// <summary>One value per line, for the Settings window.</summary>
    public static string IgnoredValuesText(MediaKind kind) =>
        string.Join(Environment.NewLine, MediaItem.IgnoredValues[kind].OrderBy(v => v, NaturalComparer.Instance));

    public void SetIgnoredValues(MediaKind kind, string text)
    {
        var hidden = new HashSet<string>(text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
        MediaItem.IgnoredValues[kind] = hidden;
        _db.SetIgnoredValues(kind, hidden);
        foreach (var m in _all.Where(m => m.Kind == kind)) m.RefreshComputed();
        Refresh();
    }

    /// <summary>True if this value of the field comes only from the files (so ignoring it makes sense).</summary>
    /// <summary>
    /// Values already used for a field (for the list under the edit boxes), from files of the same kind as the
    /// selection: song artists are not offered for videos, nor the videos' artists for people in photos.
    /// </summary>
    public IReadOnlyList<string> KnownValues(string field)
    {
        var kinds = Edit.Items.Select(m => m.Kind).ToHashSet();
        if (field == PhotoPeople) { field = Fields.Artist; kinds = new() { MediaKind.Photo }; } // whatever is selected behind the window
        return _all.Where(m => !m.Missing && (!m.Archived || _archiveOpen) && InLibrary(m) && (kinds.Count == 0 ? KindMatches(m) : kinds.Contains(m.Kind)))
            .SelectMany(m => m.Get(field))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(v => v, NaturalComparer.Instance)
            .ToList();
    }

    /// <summary>Offered only while typing, after the values already used: the districts and provinces of Turkey for a photo's place.</summary>
    public IReadOnlyList<string> MoreValues(string field) => field == Fields.Place ? Places.Turkish : Array.Empty<string>();

    /// <summary>For <see cref="Suggest"/>: the names of people in photos.</summary>
    public const string PhotoPeople = "photo-people";

    /// <summary>The kind of files an entry on the left is about.</summary>
    public MediaKind? KindOf(BrowseEntry entry) => BrowseDimension.KindOf(entry.Name) ?? KindShown;

    public bool ComesFromFiles(string field, string value, MediaKind kind) =>
        _all.Any(m => m.Kind == kind && m.FileValues.TryGetValue(field, out var l) && l.Contains(value, StringComparer.OrdinalIgnoreCase));

    public string MkvStatus => MkvTagWriter.UsesInstalled
        ? $"MKVToolNix: bilgisayarınızda kurulu olan kullanılıyor ({MkvTagWriter.InstalledDir})."
        : MkvTagWriter.Available
            ? "MKVToolNix: Mediarium'un içindeki kopya kullanılıyor; ayrıca kurmanız gerekmez."
            : "MKVToolNix bulunamadı — MKV dosyalarına bilgi yazılamaz (okuma FFmpeg ile yapılır).";

    public bool UsesBundledMkv => !MkvTagWriter.UsesInstalled && MkvTagWriter.Available;

    public IcarosCheck.State IcarosState => IcarosCheck.Get();
    public string IcarosStatus => IcarosState switch
    {
        IcarosCheck.State.Active => "Icaros: kurulu ✓ — Windows Gezgini MKV dosyalarının puanını ve bilgilerini gösterir.",
        IcarosCheck.State.InstalledNotForMkv => "Icaros: kurulu, ama MKV dosyaları için açık değil. Icaros'un ayar programından (IcarosConfig) MKV için açılabilir.",
        _ => "Icaros: kurulu değil. Gezgin'de MKV dosyalarının yıldızlarını görmek isterseniz bu ücretsiz eklentiyi kurabilirsiniz (Mediarium onsuz da çalışır).",
    };
    public bool IcarosMissing => IcarosState == IcarosCheck.State.NotInstalled;

    private CancellationTokenSource? _thumbCts;
    private void StartThumbnails()
    {
        if (!_thumbs.Available) ThumbStatus = "FFmpeg yok: yalnızca fotoğrafların küçük resmi üretilir";
        _thumbCts?.Cancel();
        _thumbCts = new CancellationTokenSource();
        var ct = _thumbCts.Token;
        var list = _all.ToList();
        var ui = Application.Current.Dispatcher;
        var progress = new Progress<(int done, int total)>(p =>
            ThumbStatus = p.done >= p.total ? "" : $"Küçük resimler: {p.done:N0} / {p.total:N0}");
        _ = Task.Run(async () =>
        {
            try
            {
                await _thumbs.RunAsync(list, ThumbnailCache.NextWanted,
                    m => ui.BeginInvoke(() =>
                    {
                        ThumbnailCache.Reload(m);
                        m.Notify(nameof(MediaItem.DurationText));
                        m.Notify(nameof(MediaItem.ResolutionText));
                    }),
                    progress, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                App.Log(ex);
                _ = ui.BeginInvoke(() => ThumbStatus = "Küçük resim hatası: " + ex.Message);
            }
        });
    }

    // ---------- filtering ----------
    private bool PassesExcept(MediaItem m, BrowseDimension? skip, string[] words)
    {
        if (m.Missing || !Visible(m)) return false;
        if (!KindMatches(m) || !InLibrary(m)) return false;
        if (m.Rating < _minRating) return false;
        foreach (var w in words)
            if (!m.SearchText.Contains(w)) return false;
        foreach (var d in Dimensions)
            if (d != skip && !d.Matches(m)) return false;
        return true;
    }

    private string[] SearchWords() => TextFold.Fold(_search).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    public void Refresh()
    {
        var words = SearchWords();
        var list = _all.Where(m => PassesExcept(m, null, words));
        Items = _sort.Apply(list, _desc).ToList();

        // Counts in each list reflect the other active filters (like iTunes' column browser).
        foreach (var d in Dimensions) RefreshList(d, words);
        FolderHits = words.Length == 0 ? new() : FindFolders();
        Notify(nameof(CountText));
    }

    // ---------- folders found by the search box ----------
    private List<BrowseEntry> _folderHits = new();
    /// <summary>Folders whose own name matches the search box, offered under it; best match first.</summary>
    public List<BrowseEntry> FolderHits { get => _folderHits; private set => Set(ref _folderHits, value); }

    private List<BrowseEntry> FindFolders()
    {
        var text = TextFold.Fold(_search.Trim());
        var folders = Dimensions.First(d => d.IsFolder);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in _all)
            if (PassesExcept(m, folders, Array.Empty<string>()))
                foreach (var p in m.FolderPaths) counts[p] = counts.TryGetValue(p, out var c) ? c + 1 : 1;
        var sameName = counts.Keys.GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key!, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        return counts.Select(kv => (Path: kv.Key, Name: Path.GetFileName(kv.Key), Count: kv.Value))
            .Select(f => (f.Path, f.Name, f.Count, Rank: BrowseDimension.MatchRank(f.Name, text)))
            .Where(f => f.Rank < BrowseDimension.NoMatch)
            .OrderBy(f => f.Rank).ThenBy(f => f.Path.Count(c => c == '\\')).ThenByDescending(f => f.Count).ThenBy(f => f.Path, NaturalComparer.Instance)
            .Take(8)
            .Select(f => new BrowseEntry(sameName[f.Name] > 1 ? f.Path : f.Name, f.Count, PlaceOf(f.Path), f.Name))
            .ToList();
    }

    /// <summary>Where a folder is, starting at the library folder: "Videos\Tarkan" for "E:\Videos\Tarkan\Live".</summary>
    private string PlaceOf(string folder)
    {
        var parent = Path.GetDirectoryName(folder) ?? "";
        var above = AllRootPaths.FirstOrDefault(r => SameOrInside(folder, r)) is { } root ? Path.GetDirectoryName(root.TrimEnd('\\')) : null;
        return string.IsNullOrEmpty(above) ? parent : parent[above.Length..].TrimStart('\\');
    }

    /// <summary>Shows only the chosen folder; the search text is dropped, the other filters stay.</summary>
    public void PickFolder(BrowseEntry hit)
    {
        var folders = Dimensions.First(d => d.IsFolder);
        _search = ""; Notify(nameof(SearchText));
        folders.FilterText = "";
        folders.Selected.Clear();
        folders.Selected.Add(hit.Name);
        CurrentDimension = folders;
        Refresh();
    }

    /// <summary>Tells each item which folders hold a shortcut to it (from the last scan).</summary>
    private void ApplyShortcutFolders()
    {
        var roots = AllRootPaths.Select(r => r.TrimEnd('\\')).ToList();
        var byTarget = _db.AllShortcuts().ToLookup(s => s.Target, s => Path.GetDirectoryName(s.Lnk) ?? "", StringComparer.OrdinalIgnoreCase);
        foreach (var m in _all)
        {
            var dirs = byTarget[m.Path].ToList();
            if (dirs.Count == 0) { if (m.LinkFolders.Count > 0) m.LinkFolders = Array.Empty<string>(); continue; }
            m.LinkFolders = dirs.SelectMany(d => roots.FirstOrDefault(r => SameOrInside(d, r)) is { } root
                ? MediaItem.WithParents(d, d.Count(c => c == '\\') - root.Count(c => c == '\\')) : Array.Empty<string>()).ToList();
        }
    }

    private void RefreshList(BrowseDimension d, string[] words)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int none = 0;
        foreach (var m in _all)
        {
            if (!d.IsAbout(m) || !PassesExcept(m, d, words)) continue;
            var any = false;
            foreach (var v in d.ValuesOf(m))
            {
                any = true;
                counts[v] = counts.TryGetValue(v, out var c) ? c + 1 : 1;
            }
            if (!any) none++;
        }
        foreach (var s in d.Selected) if (s != BrowseDimension.NoneKey && !BrowseDimension.IsPath(s)) counts.TryAdd(s, 0);
        var cmp = NaturalComparer.Instance;
        var entries = new List<BrowseEntry>();
        // "(Sanatçısı olmayan)" first, so files with missing information are easy to find.
        if (none > 0 || d.Selected.Contains(BrowseDimension.NoneKey))
            entries.Add(new BrowseEntry(BrowseDimension.NoneKey, none, null, d.NoneTitle));
        if (d.IsFolder) { AddFolders(entries, counts, d, words); d.SetEntries(entries); d.RaiseHeader(); return; }
        entries.AddRange((d.IsRating ? counts.OrderByDescending(kv => kv.Key.Length) : counts.OrderBy(kv => BrowseDimension.Plain(kv.Key), cmp).ThenBy(kv => kv.Key)) // most stars first
            .Select(kv => new BrowseEntry(kv.Key, kv.Value, BrowseDimension.KindOf(kv.Key) is { } k ? KindNoun(k) : null)));
        d.SetEntries(entries);
        d.RaiseHeader();
    }

    /// <summary>The folder list: one entry per name and, where folders in different places share a name, one for each of them too.</summary>
    private void AddFolders(List<BrowseEntry> entries, Dictionary<string, int> names, BrowseDimension d, string[] words)
    {
        var paths = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in _all)
            if (PassesExcept(m, d, words))
                foreach (var p in m.FolderPaths) paths[p] = paths.TryGetValue(p, out var c) ? c + 1 : 1;
        foreach (var s in d.Selected.Where(BrowseDimension.IsPath)) { paths.TryAdd(s, 0); names.TryAdd(Path.GetFileName(s), 0); }
        var places = paths.ToLookup(kv => Path.GetFileName(kv.Key), StringComparer.OrdinalIgnoreCase);
        foreach (var kv in names.OrderBy(kv => kv.Key, NaturalComparer.Instance))
        {
            var here = places[kv.Key].ToList();
            entries.Add(new BrowseEntry(kv.Key, kv.Value, RoleNote(kv.Key) + (here.Count > 1 ? $" · {here.Count:N0} ayrı yerde, hepsi" : "")));
            if (here.Count > 1 || here.Any(p => d.Selected.Contains(p.Key)))
                entries.AddRange(here.OrderBy(p => p.Key.Count(c => c == '\\')).ThenBy(p => p.Key, NaturalComparer.Instance)
                    .Select(p => new BrowseEntry(p.Key, p.Value, PlaceOf(p.Key), Path.GetFileName(p.Key))));
        }
    }

    private string RoleNote(string folder)
    {
        if (FolderRoles.IsRatingFolder(folder)) return "puan";
        return RoleName(RoleOf(folder));
    }

    /// <summary>The meaning the user picked for a folder name, or Auto. Each kind has its own:
    /// "Tatil" can be an album of photos and an artist's folder of videos.</summary>
    public FolderRole RoleOf(string folder) =>
        (KindShown is { } k ? new[] { k } : Enum.GetValues<MediaKind>())
        .Select(x => _roles.GetValueOrDefault(FolderRoles.Key(x, folder))).FirstOrDefault(r => r != FolderRole.Auto);

    public static string RoleName(FolderRole r) => r switch
    {
        FolderRole.Artist => "sanatçı", FolderRole.Genre => "tür", FolderRole.Group => "grup",
        FolderRole.Tag => "etiket", FolderRole.Album => "albüm", FolderRole.Ignore => "yok sayılır", _ => "otomatik",
    };

    public void ToggleEntry(BrowseDimension d, BrowseEntry e, bool additive)
    {
        if (!additive)
        {
            var only = d.Selected.Count == 1 && d.Selected.Contains(e.Name);
            d.Selected.Clear();
            if (!only) d.Selected.Add(e.Name);
        }
        else if (!d.Selected.Remove(e.Name)) d.Selected.Add(e.Name);
        Refresh();
    }

    private void ClearFilters()
    {
        foreach (var d in Dimensions) { d.Selected.Clear(); d.FilterText = ""; }
        _search = ""; Notify(nameof(SearchText));
        _minRating = 0; Notify(nameof(MinRating));
        Refresh();
    }

    // ---------- folder roles ----------
    public void SetRole(string folder, FolderRole role)
    {
        // Only for the kind being looked at (in "Hepsi": the kinds that have such a folder).
        var here = _all.Where(m => KindMatches(m) && m.Segments.Any(s => s.Name.Equals(folder, StringComparison.OrdinalIgnoreCase))).ToList();
        var roles = new Dictionary<string, FolderRole>(_roles, _roles.Comparer); // a scan may be reading the old one
        foreach (var kind in here.Select(m => m.Kind).Distinct())
        {
            _db.SetFolderRole(folder, kind, role);
            if (role == FolderRole.Auto) roles.Remove(FolderRoles.Key(kind, folder)); else roles[FolderRoles.Key(kind, folder)] = role;
        }
        _roles = roles;
        foreach (var m in here) FolderRoles.Apply(m, _roles);
        Refresh();
        Status = $"\"{folder}\" klasörü artık: {RoleName(role)}";
    }

    // ---------- selection & editing ----------
    public void SetSelection(IEnumerable<MediaItem> items)
    {
        if (Edit.IsDirty) SaveEdit();
        Edit.Load(items);
    }

    private void SaveEdit() => SaveEdit(offerMove: true);

    private void SaveEdit(bool offerMove)
    {
        // Where each file belongs before the edit; if that changes, moving it is offered (asked, never automatic).
        var before = Edit.Items.ToDictionary(m => m, TargetOf);
        if (!Edit.Apply()) return;
        var items = Edit.Items.ToList();
        _db.SaveUserEdits(items);
        KeepFacePrints(items);
        Status = Edit.YearError ?? $"{items.Count:N0} öğe kaydedildi.";
        Refresh();
        _ = WriteToFilesAsync(items, Edit.YearError?.TrimEnd('.') ?? $"{items.Count:N0} öğe kaydedildi");
        if (!offerMove || ConfirmMoveAfterEdit == null) return;
        var changed = items.Where(m => before.TryGetValue(m, out var b) && !string.Equals(b, TargetOf(m), StringComparison.Ordinal)).ToList();
        // After the current click (it may be a selection change) has finished.
        if (changed.Count > 0)
            _ = System.Windows.Application.Current.Dispatcher.BeginInvoke(() => OfferMove(changed), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Saves what the faces window chose for the selected photo: its people and their face boxes,
    /// and keeps the named faces' prints (made now if the window had none) for suggestions on other photos.</summary>
    public void SaveFaces(List<string> people, List<FaceBox> faces, Dictionary<string, float[]> prints, HashSet<string> checkedBoxes)
    {
        if (!Edit.IsSingle || Edit.First is not { } m) return;
        Edit.Artist = string.Join("; ", people);
        Edit.SetFaces(faces);
        SaveEdit();
        var saved = m.Faces.ToList();
        _ = Task.Run(async () =>
        {
            try
            {
                var missing = saved.Where(f => !prints.ContainsKey(f.Serialize())).ToList();
                if (missing.Count > 0)
                {
                    var scan = await FaceAi.ScanAsync(m.Path, missing, find: false);
                    foreach (var g in scan.Given.Where(g => g.Print != null)) prints[g.Box.Serialize()] = g.Print!;
                }
                _db.SaveFacePrints(m.Id, saved.Where(f => prints.ContainsKey(f.Serialize()))
                    .Select(f => (f.Name.Trim(), f.Serialize(), prints[f.Serialize()])));
                _db.AddSureFaces(saved.Where(f => checkedBoxes.Contains(f.Serialize()) && prints.ContainsKey(f.Serialize()))
                    .Select(f => (m.Id, f.Name.Trim(), f.Serialize(), prints[f.Serialize()])));
                // The user has looked at this photo's faces: the names the app had added here count as checked.
                _db.RemoveFaceAuto(m.Id, null);
                // New examples: look for these people in the other photos.
                _ = Application.Current.Dispatcher.BeginInvoke(StartFaceScan);
            }
            catch (Exception ex) { App.Log(ex); }
        });
    }

    /// <summary>A face print stays only while its photo still has that named face.</summary>
    private void KeepFacePrints(IEnumerable<MediaItem> items)
    {
        _db.KeepFacePrints(items.Where(m => m.IsPhoto).Select(m => (m.Id, (IReadOnlyCollection<string>)m.Faces.Select(f => f.Serialize()).ToList())));
    }

    /// <summary>Set by the main window: shows the files that would move and returns true when the user agrees.</summary>
    public Func<List<MovePlan>, bool>? ConfirmMoveAfterEdit { get; set; }

    private string TargetOf(MediaItem m) => Organizer.PlaceKey(m, TemplateFor(m.Kind)); // with the other artists' folders

    public string TemplateFor(MediaKind kind) =>
        kind switch { MediaKind.Photo => PhotoTemplate, MediaKind.Audio => MusicTemplate, _ => VideoTemplate };

    private async void OfferMove(List<MediaItem> items)
    {
        if (_closing) return;
        var plans = PlanOrganize(items);
        if (plans.Count == 0 || ConfirmMoveAfterEdit?.Invoke(plans) != true) return;
        try { await OrganizeAsync(plans); }
        catch (Exception ex) { App.Log(ex); Status = "Taşınamadı: " + ex.Message; }
    }

    private void ResetEdit()
    {
        Edit.ResetToFolders();
        var items = Edit.Items.ToList();
        foreach (var m in items) FolderRoles.Apply(m, _roles);
        _db.SaveUserEdits(items);
        KeepFacePrints(items);
        Status = "Klasörden gelen bilgilere dönüldü.";
        Refresh();
        _ = WriteToFilesAsync(items, "Klasörden gelen bilgilere dönüldü");
    }

    /// <summary>Rates the selected videos.</summary>
    public void Rate(int stars) => RateItems(Edit.Items.ToList(), stars);

    /// <summary>Rates the given videos (e.g. the one whose stars were clicked in the list).</summary>
    public void RateItems(List<MediaItem> items, int stars)
    {
        if (items.Count == 0) return;
        // "Remove rating" is also the user's explicit choice: it wins over "(4stars)" in the name or a rating in the file.
        foreach (var m in items) { m.Rating = stars; m.RatingFrom = RatingSource.User; }
        _db.SaveUserEdits(items);
        var what = stars == 0 ? $"{items.Count:N0} öğenin puanı kaldırıldı" : $"{items.Count:N0} öğeye {stars} yıldız verildi";
        Status = what + ".";
        // Only the star counts: the rated files stay in the list for now, even if a star filter no longer fits them.
        RefreshList(Dimensions.First(d => d.IsRating), SearchWords());
        _ = WriteToFilesAsync(items, what);
    }

    // ---------- writing into the files ----------
    private bool _writeFiles;
    /// <summary>When on, edits are also written into the file's Windows properties (MP4 and similar).</summary>
    public bool WriteToFiles
    {
        get => _writeFiles;
        set { if (Set(ref _writeFiles, value)) _db.SetSetting("write_files", value ? "1" : "0"); }
    }

    /// <summary>Files that were open in another program when they should have been written. They also stay in the database's
    /// list of unwritten files, so nothing is lost if the app is closed first.</summary>
    private readonly HashSet<MediaItem> _waiting = new();
    private System.Windows.Threading.DispatcherTimer? _waitTimer;
    private bool _lookingAtWaiting;

    public string WaitingText => _waiting.Count == 0 ? "" : $"✎ {_waiting.Count:N0} dosya yazılmayı bekliyor";
    public string WaitingNames => "Başka bir programda (örneğin oynatıcıda) açık; kapanınca bilgileri kendiliğinden yazılır:\n"
        + string.Join("\n", _waiting.Where(Visible).Take(15).Select(m => m.FileName));

    private void SetWaiting(IEnumerable<MediaItem> tried, List<MediaItem> busy)
    {
        _waiting.ExceptWith(tried);
        _waiting.UnionWith(busy);
        Notify(nameof(WaitingText)); Notify(nameof(WaitingNames));
        if (_waiting.Count == 0) { _waitTimer?.Stop(); return; }
        if (_waitTimer == null)
        {
            _waitTimer = new() { Interval = TimeSpan.FromSeconds(10) };
            _waitTimer.Tick += (_, _) => _ = WriteWaitingAsync();
        }
        if (!_closing) _waitTimer.Start();
    }

    /// <summary>Writes the files that have been closed meanwhile.</summary>
    private async Task WriteWaitingAsync()
    {
        if (_lookingAtWaiting || _closing || !WriteToFiles) return;
        _lookingAtWaiting = true;
        try
        {
            var files = _waiting.ToList();
            var gone = files.Where(m => m.Missing || !_all.Contains(m)).ToList(); // deleted meanwhile
            var free = await Task.Run(() => files.Except(gone).Where(m => !FileOps.InUse(m.Path)).ToList());
            if (_closing) return;
            if (gone.Count > 0) SetWaiting(gone, new());
            if (free.Count > 0) await WriteToFilesAsync(free, "Bekleyen bilgiler", again: true);
        }
        finally { _lookingAtWaiting = false; }
    }

    /// <param name="again">Files that were waiting.</param>
    /// <param name="missingOnly">After organizing: files that already hold the values are left alone.</param>
    /// <param name="keepDate">The files keep their modification date.</param>
    private async Task WriteToFilesAsync(List<MediaItem> items, string what, bool again = false, bool missingOnly = false, bool keepDate = false)
    {
        if (!WriteToFiles || items.Count == 0) return;
        try
        {
            _db.AddUnwritten(items.Select(m => m.Id));
            FileOps.WriteResult r = new(0, 0, new(), new());
            // In parts, so that a long list doesn't keep renaming, deleting and scanning waiting.
            for (int i = 0; i < items.Count && !_closing; i += WritePart)
            {
                var part = items.Skip(i).Take(WritePart).ToList();
                if (items.Count > WritePart) Status = $"Dosyalara yazılıyor… {i:N0} / {items.Count:N0}";
                var p = await WritePartAsync(part, missingOnly, keepDate, items.Count > WritePart ? null : new Progress<string>(s => Status = s));
                r = new(r.Written + p.Written, r.NotSupported + p.NotSupported, r.Errors.Concat(p.Errors).ToList(), r.Busy.Concat(p.Busy).ToList());
            }
            if (_closing) return;
            SetWaiting(items, r.Busy);
            if (again && r.Written == 0 && r.Errors.Count == 0) return; // opened again just now: keep waiting quietly
            if (missingOnly && r.Written + r.Errors.Count + r.Busy.Count == 0) return; // everything was there already
            StartTagReading(); // read back what is now inside the files
            var parts = new List<string> { what };
            if (r.Written > 0) parts.Add($"{r.Written:N0} dosyaya yazıldı");
            if (r.NotSupported > 0)
                parts.Add(MkvTagWriter.Available
                    ? $"{r.NotSupported:N0} dosyanın türü bilgi yazmayı desteklemiyor; yalnızca uygulamada tutuldu"
                    : $"{r.NotSupported:N0} MKV dosyası yalnızca uygulamada tutuldu (MKV'ye yazmak için MKVToolNix gerekir)");
            if (r.Busy.Count > 0) parts.Add($"{r.Busy.Count:N0} dosya başka bir programda açık; kapanınca kendiliğinden yazılacak");
            if (r.Errors.Count > 0)
            {
                parts.Add($"{r.Errors.Count:N0} dosyaya yazılamadı: {r.Errors[0]}");
                foreach (var e in r.Errors) App.Log(new IOException(e));
            }
            Status = string.Join(" · ", parts) + ".";
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Status = "Dosyaya yazma hatası: " + ex.Message;
        }
    }

    private const int WritePart = 25;

    private async Task<FileOps.WriteResult> WritePartAsync(List<MediaItem> part, bool missingOnly, bool keepDate, IProgress<string>? progress = null)
    {
        await _fileLock.WaitAsync();
        try
        {
            var r = await FileOps.WriteTagsAsync(part, progress, m => { if (!_closing) _db.RemoveUnwritten(m.Id); }, missingOnly, keepDate, _thumbs.FfprobePath);
            if (!_closing) _db.SaveScanned(part.Where(m => FileOps.CanWriteTags(m.Path))); // new size/date, so a rescan doesn't see them as changed
            return r;
        }
        finally { _fileLock.Release(); }
    }

    // ---------- values that never reached the files ----------
    private bool _completing, _stopCompleting;
    private string _completeText = "";
    public string CompleteText { get => _completeText; private set => Set(ref _completeText, value); }
    public string CompleteButton => _completing ? "Durdur" : "Eksik bilgileri dosyalara yaz";

    public void ToggleComplete()
    {
        if (_completing) { _stopCompleting = true; return; }
        _db.SetSetting("complete_files", "1");
        _ = CompleteFilesAsync();
    }

    /// <summary>
    /// Compares every edited file with the app and writes what is missing (edited while the file was open or writing was turned off,
    /// organized by an older version…). Goes on after a restart: the setting holds the last file looked at.
    /// </summary>
    private async Task CompleteFilesAsync()
    {
        if (_completing || !WriteToFiles || _db.GetSetting("complete_files") is not { Length: > 0 } from) return;
        _completing = true; _stopCompleting = false;
        Notify(nameof(CompleteButton));
        try
        {
            // Without the files' own values, writing would drop them.
            while (_tagThread is { IsAlive: true } && !_closing && !_stopCompleting) { CompleteText = "Dosya bilgilerinin okunması bekleniyor…"; await Task.Delay(1000); }
            var all = _all.Where(m => (m.UserFields.Count > 0 || m.RatingFrom == RatingSource.User || m.RawTitle != null)
                    && m.TagsRead && !m.Missing && InLibrary(m) && FileOps.CanWriteTags(m.Path))
                .OrderBy(m => m.Path, StringComparer.OrdinalIgnoreCase).ToList();
            var todo = from == "1" ? all : all.Where(m => StringComparer.OrdinalIgnoreCase.Compare(m.Path, from) > 0).ToList();
            int written = 0, failed = 0, away = 0;
            for (int i = 0; i < todo.Count; i += WritePart)
            {
                if (_closing) return;
                if (_stopCompleting || !WriteToFiles) break;
                CompleteText = $"Eksik bilgiler dosyalara yazılıyor: {all.Count - todo.Count + i:N0} / {all.Count:N0} dosyaya bakıldı";
                var part = todo.Skip(i).Take(WritePart).ToList();
                var last = part[^1].Path;
                away += part.RemoveAll(m => m.Missing || !_all.Contains(m) || !File.Exists(m.Path));
                _db.AddUnwritten(part.Select(m => m.Id));
                var r = await WritePartAsync(part, missingOnly: true, keepDate: true);
                if (_closing) return;
                if (r.Busy.Count > 0) SetWaiting(part, r.Busy);
                foreach (var e in r.Errors) App.Log(new IOException(e));
                written += r.Written; failed += r.Errors.Count;
                _db.SetSetting("complete_files", last);
            }
            _db.SetSetting("complete_files", "");
            if (written > 0) StartTagReading();
            CompleteText = (_stopCompleting ? "Durduruldu: " : "Bitti: ") + $"{written:N0} dosyadaki eksik bilgi yazıldı"
                + (failed > 0 ? $", {failed:N0} dosyaya yazılamadı (ayrıntısı error.log dosyasında)" : "")
                + (away > 0 ? $", {away:N0} dosya bulunamadı" : "") + ".";
        }
        catch (Exception ex) { App.Log(ex); CompleteText = "Eksik bilgiler yazılırken hata: " + ex.Message; }
        finally { _completing = false; Notify(nameof(CompleteButton)); }
    }

    // ---------- delete ----------
    /// <summary>Shortcut files in the library that point to these videos (from the last scan).</summary>
    public List<string> ShortcutsFor(IEnumerable<MediaItem> items) =>
        items.SelectMany(m => _db.ShortcutsTo(m.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Moves the videos and their shortcuts to the Recycle Bin. Their ratings/tags stay in the database,
    /// so restoring a file from the bin brings everything back on the next scan.</summary>
    public async Task DeleteAsync(IReadOnlyList<MediaItem> items, IntPtr owner)
    {
        if (items.Count == 0) return;
        var links = ShortcutsFor(items);
        var paths = items.Select(m => m.Path).Concat(links).ToList();
        Status = $"{items.Count:N0} dosya Geri Dönüşüm Kutusu'na taşınıyor…";
        try
        {
            HashSet<string> gone;
            List<MediaItem> deleted;
            await _fileLock.WaitAsync();
            try
            {
                gone = new HashSet<string>(await FileOps.RecycleAsync(paths, owner), StringComparer.OrdinalIgnoreCase);
                deleted = items.Where(m => gone.Contains(m.Path)).ToList();
                foreach (var m in deleted) m.Missing = true;
                _db.SaveScanned(deleted);
            }
            finally { _fileLock.Release(); }
            _db.DeleteShortcutRows(links.Where(gone.Contains));
            Edit.Load(Array.Empty<MediaItem>());
            Refresh();
            var linkCount = links.Count(gone.Contains);
            Status = deleted.Count == items.Count
                ? $"{deleted.Count:N0} dosya Geri Dönüşüm Kutusu'na taşındı" + (linkCount > 0 ? $" ({linkCount:N0} kısayoluyla birlikte)." : ".")
                : $"{deleted.Count:N0} / {items.Count:N0} dosya silindi; diğerleri silinemedi ya da işlem iptal edildi.";
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Status = "Silinemedi: " + ex.Message;
        }
    }

    // ---------- organize folders (iTunes style) ----------
    private string? _videoTemplate, _photoTemplate, _musicTemplate;
    /// <summary>Where videos go inside their video folder, e.g. "{Sanatçı}\{Grup}\{Albüm}\{Başlık}".</summary>
    public string VideoTemplate
    {
        // The old default (no group level) becomes the new one; a template the user wrote is kept.
        get => _videoTemplate ??= _db.GetSetting("organize_video") is { } t && t != Organizer.OldVideoTemplate ? t : Organizer.DefaultVideoTemplate;
        set { _videoTemplate = string.IsNullOrWhiteSpace(value) ? Organizer.DefaultVideoTemplate : value.Trim(); _db.SetSetting("organize_video", _videoTemplate); Notify(); }
    }
    /// <summary>Where photos go inside their photo folder, e.g. "{Yıl}\{Albüm|Kişiler}\{Dosya}".</summary>
    public string PhotoTemplate
    {
        get => _photoTemplate ??= _db.GetSetting("organize_photo") is { } t && t != Organizer.OldPhotoTemplate ? t : Organizer.DefaultPhotoTemplate;
        set { _photoTemplate = string.IsNullOrWhiteSpace(value) ? Organizer.DefaultPhotoTemplate : value.Trim(); _db.SetSetting("organize_photo", _photoTemplate); Notify(); }
    }

    /// <summary>Where songs go inside their music folder, e.g. "{Sanatçı}\{Albüm}\{Parça} {Başlık}".</summary>
    public string MusicTemplate
    {
        get => _musicTemplate ??= _db.GetSetting("organize_audio") ?? Organizer.DefaultMusicTemplate;
        set { _musicTemplate = string.IsNullOrWhiteSpace(value) ? Organizer.DefaultMusicTemplate : value.Trim(); _db.SetSetting("organize_audio", _musicTemplate); Notify(); }
    }

    /// <summary>Works out where the given files belong. Nothing is moved.</summary>
    public List<MovePlan> PlanOrganize(IEnumerable<MediaItem> items) =>
        Organizer.Plan(items, m => RootsFor(m.Kind).FirstOrDefault(r => SameOrInside(m.Path, r)), m => TemplateFor(m.Kind), p => _db.ShortcutsTo(p));

    public IReadOnlyList<MediaItem> VisibleItems => Items;

    /// <summary>
    /// Moves the files of the plan. Their current artist/genre/group/album/tags and rating are first fixed
    /// as the file's own values, so nothing changes when the folder names (which some of it came from) change.
    /// </summary>
    public async Task<string> OrganizeAsync(List<MovePlan> plans)
    {
        if (plans.Count == 0) return "Taşınacak dosya yok.";
        var items = plans.Where(p => !p.Loose).Select(p => p.Item).ToList();
        var before = new List<MoveRecord>(); // what the arranged photos had as their own album and year, for undo
        foreach (var p in plans)
        {
            if (p.Loose) continue; // not in the library: nothing to note about it
            var m = p.Item;
            if (p.Change is { } change)
            {
                FixArranged(m, change, before);
                continue;
            }
            var values = Fields.All.ToDictionary(f => f, f => m.Get(f).ToList());
            foreach (var f in Fields.All)
                if (m.UserFields.Add(f)) m.UserValues[f] = values[f];
            // A year known only from the folder would be lost with it.
            if (m.FolderYear > 0 && m.FolderYear != m.PhotoYear && m.UserFields.Add(Fields.Year))
                m.UserValues[Fields.Year] = new() { m.FolderYear.ToString() };
            if (m.RatingFrom != RatingSource.User && m.Rating > 0) m.RatingFrom = RatingSource.User;
        }

        await _fileLock.WaitAsync();
        List<MoveRecord> done; List<string> errors;
        try
        {
            var progress = new Progress<string>(s => Status = s);
            (done, errors) = await FileOps.RunAsync(() =>
            {
                _db.SaveUserEdits(items);
                var batch = before.Count > 0 ? _db.SaveMoveBatch(before) : 0;
                var result = Organizer.Execute(plans, p => _db.ShortcutsTo(p), progress, moved => batch = _db.SaveMoveBatch(moved, batch));
                foreach (var r in result.done.Where(r => r.IsMain)) _db.RetargetShortcuts(r.OldPath, r.NewPath);
                return result;
            });
            var byId = items.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
            foreach (var r in done.Where(r => r.Kind == "file")) ApplyNewPath(byId[r.MediaId], r.NewPath);
            _db.SaveScanned(items);
            ApplyShortcutFolders();
        }
        finally { _fileLock.Release(); }

        Refresh();
        ReloadSelection();
        Kick(); // rescan: folder lists, covers and shortcut folders follow the new places
        Notify(nameof(UndoText));
        var moved = done.Count(r => r.IsMain);
        var side = done.Count(r => r.Kind == "side");
        var links = done.Count(r => r.Kind == "newlnk");
        var msg = (moved > 0 || links == 0 ? $"{moved:N0} dosya yeni yerine taşındı" + (side > 0 ? $" (yanlarında onlara ait {side:N0} dosya)" : "") : "")
                  + (links > 0 ? (moved > 0 ? "; " : "") + $"diğer sanatçıların klasörlerine {links:N0} kısayol eklendi" : "") + ".";
        if (errors.Count > 0)
        {
            foreach (var e in errors) App.Log(new IOException(e));
            msg += $" {errors.Count:N0} dosya taşınamadı: {errors[0]}";
        }
        Status = msg;
        // The values fixed above came from the old folders: the files should hold them too.
        _ = WriteToFilesAsync(items.Where(m => !m.Missing && FileOps.CanWriteTags(m.Path)).ToList(), msg.TrimEnd('.'), missingOnly: true, keepDate: true);
        return msg;
    }

    /// <summary>The right-hand panel shows the moved files' new names (unless something is being typed there).</summary>
    private void ReloadSelection()
    {
        if (Edit.HasItems && !Edit.IsDirty) Edit.Load(Edit.Items.ToList());
    }

    private void ApplyNewPath(MediaItem m, string path)
    {
        m.Path = path;
        m.FileName = Path.GetFileName(path);
        var root = RootOf(m);
        var rel = root == null ? "" : Path.GetRelativePath(root, Path.GetDirectoryName(path)!);
        m.RelativeDir = rel == "." ? "" : rel;
        m.Notify(nameof(MediaItem.Path));
        m.Notify(nameof(MediaItem.FileName));
        m.RefreshComputed();
    }

    /// <summary>"Son düzenleme: 28.11 14:05, 12 dosya" or null when there is nothing to undo.</summary>
    public string? UndoText
    {
        get
        {
            var last = _db.LastMoveBatch();
            if (last == null) return null;
            var files = last.Value.records.Count(r => r.IsMain);
            var links = last.Value.records.Count(r => r.Kind == "newlnk");
            return $"Son düzenleme: {last.Value.at.ToLocalTime():dd.MM.yyyy HH:mm}, {files:N0} dosya" + (links > 0 ? $", {links:N0} kısayol" : "");
        }
    }

    /// <summary>Puts the files of the last organize back where they were.</summary>
    public async Task<string> UndoOrganizeAsync()
    {
        await _fileLock.WaitAsync();
        int restored, removedLinks; List<string> errors; List<MediaItem> fields;
        try
        {
            // Read under the lock: a second undo started meanwhile must not undo the same batch again.
            var last = _db.LastMoveBatch();
            if (last == null) return "Geri alınacak bir düzenleme yok.";
            var (batch, _, records) = last.Value;
            (restored, removedLinks, errors) = await FileOps.RunAsync(() =>
            {
                var result = Organizer.Undo(records.Where(r => r.Kind != "field").ToList(), AllRootPaths);
                foreach (var r in records.Where(r => r.IsMain && File.Exists(r.OldPath))) _db.RetargetShortcuts(r.NewPath, r.OldPath);
                return result;
            });
            var byId = _all.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
            var changed = new List<MediaItem>();
            foreach (var r in records.Where(r => r.Kind == "file"))
            {
                if (!byId.TryGetValue(r.MediaId, out var m) || !File.Exists(r.OldPath)) continue;
                ApplyNewPath(m, r.OldPath);
                changed.Add(m);
            }
            fields = RestoreArranged(records.Where(r => r.Kind == "field"), byId);
            _db.SaveScanned(changed);
            _db.DeleteMoveBatch(batch);
            ApplyShortcutFolders();
        }
        finally { _fileLock.Release(); }
        Refresh();
        ReloadSelection();
        Kick();
        Notify(nameof(UndoText));
        var msg = restored == 0 && removedLinks > 0 ? $"Eklenen {removedLinks:N0} kısayol silindi."
            : $"{restored:N0} dosya eski yerine geri taşındı" + (removedLinks > 0 ? $", eklenen {removedLinks:N0} kısayol silindi" : "") + ".";
        if (errors.Count > 0)
        {
            foreach (var e in errors) App.Log(new IOException(e));
            msg += $" {errors.Count:N0} dosya geri taşınamadı: {errors[0]}";
        }
        Status = msg;
        _ = WriteToFilesAsync(fields.Where(m => !m.Missing && FileOps.CanWriteTags(m.Path)).ToList(), msg.TrimEnd('.'), keepDate: true);
        return msg;
    }

    // ---------- rename ----------
    public async Task<string?> RenameAsync(MediaItem m, string newBaseName)
    {
        var err = FileOps.ValidateName(newBaseName);
        if (err != null) return err;
        try
        {
            var oldPath = m.Path;
            var known = _db.HasShortcutIndex ? _db.ShortcutsTo(oldPath) : null;
            int links;
            await _fileLock.WaitAsync();
            try
            {
                links = await FileOps.RenameAsync(m, newBaseName, RootOf(m) ?? Path.GetDirectoryName(m.Path)!, known);
                if (!string.Equals(oldPath, m.Path, StringComparison.Ordinal)) _db.RetargetShortcuts(oldPath, m.Path);
                FolderRoles.Apply(m, _roles);
                _db.SaveScanned(new[] { m });
                ApplyShortcutFolders();
            }
            finally { _fileLock.Release(); }
            m.Notify(nameof(MediaItem.FileName));
            m.Notify(nameof(MediaItem.Path));
            Refresh();
            Status = links > 0 ? $"Ad değiştirildi; {links} kısayol yeni adı gösterecek şekilde güncellendi." : "Ad değiştirildi.";
            return null;
        }
        catch (Exception ex)
        {
            const int SharingViolation = unchecked((int)0x80070020);
            return ex.HResult == SharingViolation
                ? "Dosya başka bir programda açık (örneğin oynatıcıda). Kapatıp tekrar deneyin."
                : "Ad değiştirilemedi: " + ex.Message;
        }
    }

    // ---------- playback ----------
    public void Play(MediaItem? m, bool alone = false)
    {
        if (m == null) return;
        var all = !alone && Edit.Items.Count > 1 && Edit.Items.Contains(m) ? Edit.Items.ToList() : new List<MediaItem> { m };
        // The clicked kind decides the program: videos -> video player, photos -> photo viewer, music -> music player.
        var targets = all.Where(t => t.Kind == m.Kind).ToList();
        var program = m.Kind switch { MediaKind.Photo => PhotoViewerPath, MediaKind.Audio => MusicPlayerPath, _ => PlayerPath };
        var noun = KindNoun(m.Kind);
        try
        {
            if (!string.IsNullOrWhiteSpace(program) && File.Exists(program))
            {
                var psi = new ProcessStartInfo(program) { UseShellExecute = false };
                foreach (var t in targets) psi.ArgumentList.Add(t.Path);
                Process.Start(psi);
            }
            else if (m.IsAudio && targets.Count > 1)
            {
                // Several songs: a playlist, opened with Windows' default program for playlists.
                var list = Path.Combine(Path.GetTempPath(), "Mediarium", "Çalma listesi.m3u8");
                Directory.CreateDirectory(Path.GetDirectoryName(list)!);
                File.WriteAllLines(list, new[] { "#EXTM3U" }.Concat(targets.SelectMany(t => new[]
                    { $"#EXTINF:{(int)t.Duration},{t.Artists} - {t.Title}", t.Path })), new System.Text.UTF8Encoding(false));
                Process.Start(new ProcessStartInfo(list) { UseShellExecute = true });
            }
            else
            {
                if (targets.Count > 1) Status = $"Birden fazla {noun} için Ayarlar'dan bir program seçin; ilki açılıyor.";
                Process.Start(new ProcessStartInfo(targets[0].Path) { UseShellExecute = true });
                targets = new List<MediaItem> { targets[0] };
            }
            foreach (var t in targets) { t.PlayCount++; t.LastPlayed = DateTime.UtcNow; }
            _db.SaveUserEdits(targets);
        }
        catch (Exception ex) { Status = "Açılamadı: " + ex.Message; }
    }

    private static void ShowInFolder(MediaItem? m)
    {
        if (m == null) return;
        ShellSelect.Show(m.Path);
    }

    public void Dispose()
    {
        if (Edit.IsDirty) SaveEdit(offerMove: false);
        _closing = true;
        if (_archiveOpen) { ArchiveOpen = false; ForgetArchivedThumbs(); }
        foreach (var w in _watchers) w.Dispose();
        _debounce?.Dispose();
        _waitTimer?.Stop();
        _work?.Cancel();
        _thumbCts?.Cancel();
        _db.Dispose();
    }
}
