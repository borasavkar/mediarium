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

public sealed class MainViewModel : Observable, IDisposable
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
        _libraryRoot = _db.GetSetting("library_root") ?? "";
        _playerPath = _db.GetSetting("player_path") ?? "";
        _writeFiles = _db.GetSetting("write_files") != "0"; // on unless the user turned it off
        _watch = _db.GetSetting("watch_folder") != "0";
        _thumbs = new ThumbnailService(_db, _db.GetSetting("ffmpeg_dir"));

        Dimensions = new List<BrowseDimension>
        {
            new(Fields.Artist, "Sanatçı"),
            new(Fields.Genre, "Tür"),
            new(Fields.Group, "Grup"),
            new(Fields.Album, "Albüm"),
            new(Fields.Tag, "Etiket"),
            new(BrowseDimension.FolderKey, "Klasör"),
        };
        _currentDimension = Dimensions[0];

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
            new("Albüm", (s, d) => (d ? s.OrderByDescending(m => m.Albums, cmp) : s.OrderBy(m => m.Albums, cmp)).ThenBy(m => m.Title, cmp)),
            new("Etiket", (s, d) => (d ? s.OrderByDescending(m => m.Tags, cmp) : s.OrderBy(m => m.Tags, cmp)).ThenBy(m => m.Title, cmp)),
            new("Çözünürlük", (s, d) => By(s, !d, m => m.Height).ThenBy(m => m.Title, cmp)),
            new("Dosya türü", (s, d) => (d ? s.OrderByDescending(m => m.Extension) : s.OrderBy(m => m.Extension)).ThenBy(m => m.Title, cmp)),
        };
        _sort = SortOptions.First(o => o.Title == "Eklenme tarihi"); // newest first when the app opens

        ScanCommand = new RelayCommand(() => _ = ScanAsync(), () => !IsBusy && Directory.Exists(LibraryRoot));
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

    private string _libraryRoot;
    public string LibraryRoot
    {
        get => _libraryRoot;
        set { if (Set(ref _libraryRoot, value)) { _db.SetSetting("library_root", value); StartWatching(); } }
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

    public string CountText => $"{Items.Count:N0} / {_all.Count(m => !m.Missing):N0} video";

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
            foreach (var v in _db.LoadIgnoredValues()) MediaItem.IgnoredValues.Add(v);
            var list = _db.LoadAll();
            foreach (var m in list) FolderRoles.Apply(m, _roles);
            return list;
        });
        Refresh();
        Status = _all.Count == 0
            ? "Kütüphane boş. Üstten klasörü seçip \"Tara\"ya basın."
            : $"{_all.Count:N0} öğe {sw.ElapsedMilliseconds:N0} ms içinde yüklendi.";
        StartThumbnails();
        StartWatching();
        if (_all.Count > 0 && Directory.Exists(LibraryRoot)) await ScanAsync(auto: true); // catch changes made while closed
        StartTagReading();
    }

    /// <summary>Serialises folder scans with the app's own file operations (rename, delete, writing tags).</summary>
    private readonly SemaphoreSlim _fileLock = new(1, 1);

    /// <summary>True while the item list is being refreshed by a background (automatic) scan.</summary>
    public bool BackgroundRefresh { get; private set; }

    /// <param name="auto">Started by the folder watcher or at start-up: quiet, and the list is only refreshed if something changed.</param>
    public async Task ScanAsync(bool auto = false)
    {
        if (!Directory.Exists(LibraryRoot)) return;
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
            var root = LibraryRoot;
            var snapshot = _all.ToList();
            result = await Task.Run(() =>
            {
                var r = LibraryScanner.Scan(root, snapshot, _roles, includePhotos: false, progress, ct);
                ((IProgress<string>)progress).Report("Veritabanına yazılıyor…");
                _db.SaveScanned(r.Dirty);
                _db.SaveShortcuts(r.Links);
                return r;
            }, ct);
            // Safety net: if two items ended up on the same database row, keep the one the app already had.
            _all = snapshot.GroupBy(m => m.Id).SelectMany(g => g.Key > 0 ? g.Take(1) : g).ToList();
            if (!auto || !result.NothingChanged)
            {
                BackgroundRefresh = auto;
                try { Refresh(); } finally { BackgroundRefresh = false; }
            }
            if (!auto)
                Status = $"Tarama bitti ({sw.Elapsed.TotalSeconds:0.0} sn): {result.Total:N0} video, {result.Added:N0} yeni, " +
                         $"{result.Changed:N0} değişmiş, {result.Relinked:N0} taşınmış, {result.Missing:N0} kayıp, " +
                         $"{result.Shortcuts:N0} videoya kısayol bağlı.";
            else if (!result.NothingChanged)
            {
                var parts = new List<string>();
                if (result.Added > 0) parts.Add($"{result.Added:N0} yeni video eklendi");
                if (result.Restored > 0) parts.Add($"{result.Restored:N0} video geri geldi");
                if (result.Missing > 0) parts.Add($"{result.Missing:N0} video klasörden kaldırılmış");
                if (result.Relinked > 0) parts.Add($"{result.Relinked:N0} video taşınmış");
                if (result.Changed > 0) parts.Add($"{result.Changed:N0} video değişmiş");
                Status = $"Klasör değişti ({DateTime.Now:HH:mm}): " + (parts.Count > 0 ? string.Join(", ", parts) : "klasör yapısı güncellendi") + ".";
            }
        }
        catch (OperationCanceledException) { if (!auto) Status = "Tarama durduruldu."; }
        catch (Exception ex) { App.Log(ex); Status = "Tarama hatası: " + ex.Message; }
        finally { IsBusy = false; _fileLock.Release(); }
        if (result is { NothingChanged: false } || !auto) StartThumbnails();
        StartTagReading();
        if (_scanPending) { _scanPending = false; Kick(); }
    }

    // ---------- watching the library folder ----------
    private FileSystemWatcher? _watcher;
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
        _watcher?.Dispose();
        _watcher = null;
        if (!WatchFolder || !Directory.Exists(LibraryRoot)) return;
        try
        {
            _watcher = new FileSystemWatcher(LibraryRoot)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
                InternalBufferSize = 64 * 1024,
            };
            FileSystemEventHandler onChange = (_, e) => { if (Relevant(e.FullPath)) Kick(); };
            _watcher.Created += onChange;
            _watcher.Deleted += onChange;
            _watcher.Changed += onChange;
            _watcher.Renamed += (_, e) => { if (Relevant(e.FullPath) || Relevant(e.OldFullPath)) Kick(); };
            _watcher.Error += (_, _) => Kick(); // too many changes at once: just rescan
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Videos, shortcuts and folders matter; anything else (images, subtitles…) is ignored.</summary>
    private static bool Relevant(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Length == 0 // probably a folder
               || LibraryScanner.VideoExt.Contains(ext)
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
            ui.BeginInvoke(() => TagStatus = "");

            void Flush(List<MediaItem> items, bool anyChanged, int done, int total)
            {
                if (items.Count == 0 || _closing) return;
                try { _db.SaveFileTags(items); }
                catch (Exception ex) { App.Log(ex); return; }
                ui.BeginInvoke(() =>
                {
                    TagStatus = done < total ? $"Dosya bilgileri okunuyor: {done:N0} / {total:N0}" : "";
                    if (!anyChanged) return;
                    foreach (var m in items) FolderRoles.Apply(m, _roles);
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
    public void IgnoreFileValue(string value)
    {
        MediaItem.IgnoredValues.Add(value);
        _db.SetIgnoredValues(MediaItem.IgnoredValues);
        foreach (var m in _all) m.RefreshComputed();
        Refresh();
        Status = $"\"{value}\" artık dosyalardan gelen bilgilerde gösterilmeyecek. Ayarlar'dan geri alabilirsiniz.";
    }

    /// <summary>One value per line, for the Settings window.</summary>
    public string IgnoredValuesText
    {
        get => string.Join(Environment.NewLine, MediaItem.IgnoredValues.OrderBy(v => v, NaturalComparer.Instance));
        set
        {
            var set = value.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            MediaItem.IgnoredValues.Clear();
            foreach (var v in set) MediaItem.IgnoredValues.Add(v);
            _db.SetIgnoredValues(MediaItem.IgnoredValues);
            foreach (var m in _all) m.RefreshComputed();
            Refresh();
            Notify();
        }
    }

    /// <summary>True if this value of the field comes only from the files (so ignoring it makes sense).</summary>
    public bool ComesFromFiles(string field, string value) =>
        _all.Any(m => m.FileValues.TryGetValue(field, out var l) && l.Contains(value, StringComparer.OrdinalIgnoreCase));

    public string MkvStatus => MkvTagWriter.Available
        ? $"MKVToolNix: {Path.GetDirectoryName(MkvTagWriter.PropEdit)}"
        : "MKVToolNix bulunamadı — MKV dosyalarına bilgi yazılamaz (okuma FFmpeg ile yapılır).";

    private CancellationTokenSource? _thumbCts;
    private void StartThumbnails()
    {
        if (!_thumbs.Available) { ThumbStatus = "FFmpeg yok"; return; }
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
        if (m.Missing) return false;
        if (m.Rating < _minRating) return false;
        foreach (var w in words)
            if (!m.SearchText.Contains(w)) return false;
        foreach (var d in Dimensions)
            if (d != skip && !d.Matches(m)) return false;
        return true;
    }

    public void Refresh()
    {
        var words = _search.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var list = _all.Where(m => PassesExcept(m, null, words));
        Items = _sort.Apply(list, _desc).ToList();

        // Counts in each list reflect the other active filters (like iTunes' column browser).
        foreach (var d in Dimensions)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in _all)
            {
                if (!PassesExcept(m, d, words)) continue;
                foreach (var v in d.ValuesOf(m))
                    counts[v] = counts.TryGetValue(v, out var c) ? c + 1 : 1;
            }
            foreach (var s in d.Selected) counts.TryAdd(s, 0);
            var cmp = NaturalComparer.Instance;
            d.SetEntries(counts.OrderBy(kv => kv.Key, cmp)
                .Select(kv => new BrowseEntry(kv.Key, kv.Value, d.IsFolder ? RoleNote(kv.Key) : null)).ToList());
            d.RaiseHeader();
        }
        Notify(nameof(CountText));
    }

    private string RoleNote(string folder)
    {
        if (FolderRoles.IsRatingFolder(folder)) return "puan";
        if (_roles.TryGetValue(folder, out var r) && r != FolderRole.Auto) return RoleName(r);
        return "otomatik";
    }

    /// <summary>The meaning the user picked for a folder name, or Auto.</summary>
    public FolderRole RoleOf(string folder) => _roles.TryGetValue(folder, out var r) ? r : FolderRole.Auto;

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
        _db.SetFolderRole(folder, role);
        if (role == FolderRole.Auto) _roles.Remove(folder); else _roles[folder] = role;
        foreach (var m in _all)
            if (m.Segments.Any(s => s.Name.Equals(folder, StringComparison.OrdinalIgnoreCase)))
                FolderRoles.Apply(m, _roles);
        Refresh();
        Status = $"\"{folder}\" klasörü artık: {RoleName(role)}";
    }

    // ---------- selection & editing ----------
    public void SetSelection(IEnumerable<MediaItem> items)
    {
        if (Edit.IsDirty) SaveEdit();
        Edit.Load(items);
    }

    private void SaveEdit()
    {
        if (!Edit.Apply()) return;
        var items = Edit.Items.ToList();
        _db.SaveUserEdits(items);
        Status = $"{items.Count:N0} öğe kaydedildi.";
        Refresh();
        _ = WriteToFilesAsync(items, $"{items.Count:N0} öğe kaydedildi");
    }

    private void ResetEdit()
    {
        Edit.ResetToFolders();
        var items = Edit.Items.ToList();
        foreach (var m in items) FolderRoles.Apply(m, _roles);
        _db.SaveUserEdits(items);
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

    private async Task WriteToFilesAsync(List<MediaItem> items, string what)
    {
        if (!WriteToFiles || items.Count == 0) return;
        try
        {
            FileOps.WriteResult r;
            await _fileLock.WaitAsync();
            try
            {
                r = await FileOps.WriteTagsAsync(items, new Progress<string>(s => Status = s));
                _db.SaveScanned(items.Where(m => FileOps.CanWriteTags(m.Path))); // new size/date, so a rescan doesn't see them as changed
            }
            finally { _fileLock.Release(); }
            StartTagReading(); // read back what is now inside the files
            var parts = new List<string> { what };
            if (r.Written > 0) parts.Add($"{r.Written:N0} dosyaya yazıldı");
            if (r.NotSupported > 0)
                parts.Add(MkvTagWriter.Available
                    ? $"{r.NotSupported:N0} dosyanın türü bilgi yazmayı desteklemiyor; yalnızca uygulamada tutuldu"
                    : $"{r.NotSupported:N0} MKV dosyası yalnızca uygulamada tutuldu (MKV'ye yazmak için MKVToolNix gerekir)");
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
        Status = $"{items.Count:N0} video Geri Dönüşüm Kutusu'na taşınıyor…";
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
                ? $"{deleted.Count:N0} video Geri Dönüşüm Kutusu'na taşındı" + (linkCount > 0 ? $" ({linkCount:N0} kısayoluyla birlikte)." : ".")
                : $"{deleted.Count:N0} / {items.Count:N0} video silindi; diğerleri silinemedi ya da işlem iptal edildi.";
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Status = "Silinemedi: " + ex.Message;
        }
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
                links = await FileOps.RenameAsync(m, newBaseName, LibraryRoot, known);
                if (!string.Equals(oldPath, m.Path, StringComparison.Ordinal)) _db.RetargetShortcuts(oldPath, m.Path);
                FolderRoles.Apply(m, _roles);
                _db.SaveScanned(new[] { m });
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
    public void Play(MediaItem? m)
    {
        if (m == null) return;
        var targets = Edit.Items.Count > 1 && Edit.Items.Contains(m) ? Edit.Items.ToList() : new List<MediaItem> { m };
        try
        {
            if (!string.IsNullOrWhiteSpace(PlayerPath) && File.Exists(PlayerPath))
            {
                var psi = new ProcessStartInfo(PlayerPath) { UseShellExecute = false };
                foreach (var t in targets) psi.ArgumentList.Add(t.Path);
                Process.Start(psi);
            }
            else
            {
                if (targets.Count > 1) Status = "Birden fazla video için Ayarlar'dan bir oynatıcı seçin; ilki açılıyor.";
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
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{m.Path}\"") { UseShellExecute = false });
    }

    public void Dispose()
    {
        if (Edit.IsDirty) SaveEdit();
        _closing = true;
        _watcher?.Dispose();
        _debounce?.Dispose();
        _work?.Cancel();
        _thumbCts?.Cancel();
        _db.Dispose();
    }
}
