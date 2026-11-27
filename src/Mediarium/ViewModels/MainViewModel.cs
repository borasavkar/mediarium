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
        _thumbs = new ThumbnailService(_db, _db.GetSetting("ffmpeg_dir"));

        Dimensions = new List<BrowseDimension>
        {
            new(Fields.Artist, "Sanatçı"),
            new(Fields.Genre, "Tür"),
            new(Fields.Group, "Grup"),
            new(Fields.Tag, "Etiket"),
            new(BrowseDimension.FolderKey, "Klasör"),
        };
        _currentDimension = Dimensions[0];

        static IOrderedEnumerable<MediaItem> By<T>(IEnumerable<MediaItem> s, bool desc, Func<MediaItem, T> k) =>
            desc ? s.OrderByDescending(k) : s.OrderBy(k);
        var cmp = StringComparer.Create(new System.Globalization.CultureInfo("tr-TR"), true);
        SortOptions = new List<SortOption>
        {
            new("Başlık", (s, d) => d ? s.OrderByDescending(m => m.Title, cmp) : s.OrderBy(m => m.Title, cmp)),
            new("Sanatçı", (s, d) => (d ? s.OrderByDescending(m => m.Artists, cmp) : s.OrderBy(m => m.Artists, cmp)).ThenBy(m => m.Title, cmp)),
            new("Puan", (s, d) => By(s, !d, m => m.Rating).ThenBy(m => m.Title, cmp)),
            new("Eklenme tarihi", (s, d) => By(s, !d, m => m.Added)),
            new("Dosya tarihi", (s, d) => By(s, !d, m => m.Modified)),
            new("Süre", (s, d) => By(s, !d, m => m.Duration)),
            new("Boyut", (s, d) => By(s, !d, m => m.Size)),
            new("Klasör", (s, d) => (d ? s.OrderByDescending(m => m.RelativeDir, cmp) : s.OrderBy(m => m.RelativeDir, cmp)).ThenBy(m => m.Title, cmp)),
            new("Oynatma sayısı", (s, d) => By(s, !d, m => m.PlayCount)),
        };
        _sort = SortOptions[0];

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
        set { if (Set(ref _libraryRoot, value)) _db.SetSetting("library_root", value); }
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
            var list = _db.LoadAll();
            foreach (var m in list) FolderRoles.Apply(m, _roles);
            return list;
        });
        Refresh();
        Status = _all.Count == 0
            ? "Kütüphane boş. Üstten klasörü seçip \"Tara\"ya basın."
            : $"{_all.Count:N0} öğe {sw.ElapsedMilliseconds:N0} ms içinde yüklendi.";
        StartThumbnails();
    }

    public async Task ScanAsync()
    {
        if (IsBusy || !Directory.Exists(LibraryRoot)) return;
        _work?.Cancel();
        _work = new CancellationTokenSource();
        var ct = _work.Token;
        IsBusy = true;
        var sw = Stopwatch.StartNew();
        try
        {
            var progress = new Progress<string>(s => Status = s);
            var root = LibraryRoot;
            var snapshot = _all.ToList();
            var result = await Task.Run(() =>
            {
                var r = LibraryScanner.Scan(root, snapshot, _roles, includePhotos: false, progress, ct);
                ((IProgress<string>)progress).Report("Veritabanına yazılıyor…");
                _db.SaveScanned(snapshot);
                return r;
            }, ct);
            _all = snapshot;
            Refresh();
            Status = $"Tarama bitti ({sw.Elapsed.TotalSeconds:0.0} sn): {result.Total:N0} video, {result.Added:N0} yeni, " +
                     $"{result.Changed:N0} değişmiş, {result.Relinked:N0} taşınmış, {result.Missing:N0} kayıp, " +
                     $"{result.Shortcuts:N0} videoya kısayol bağlı.";
        }
        catch (OperationCanceledException) { Status = "Tarama durduruldu."; }
        catch (Exception ex) { Status = "Tarama hatası: " + ex.Message; }
        finally { IsBusy = false; }
        StartThumbnails();
    }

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
            var cmp = StringComparer.Create(new System.Globalization.CultureInfo("tr-TR"), true);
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

    public static string RoleName(FolderRole r) => r switch
    {
        FolderRole.Artist => "sanatçı", FolderRole.Genre => "tür", FolderRole.Group => "grup",
        FolderRole.Tag => "etiket", FolderRole.Ignore => "yok sayılır", _ => "otomatik",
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
        _db.SaveUserEdits(Edit.Items);
        Status = $"{Edit.Items.Count:N0} öğe kaydedildi.";
        Refresh();
    }

    private void ResetEdit()
    {
        Edit.ResetToFolders();
        foreach (var m in Edit.Items) FolderRoles.Apply(m, _roles);
        _db.SaveUserEdits(Edit.Items);
        Status = "Klasörden gelen bilgilere dönüldü.";
        Refresh();
    }

    public void Rate(int stars)
    {
        foreach (var m in Edit.Items) { m.Rating = stars; m.RatingFrom = stars == 0 ? RatingSource.None : RatingSource.User; }
        if (stars == 0) foreach (var m in Edit.Items) FolderRoles.Apply(m, _roles);
        _db.SaveUserEdits(Edit.Items);
        Status = $"{Edit.Items.Count:N0} öğeye {stars} yıldız verildi.";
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
        _work?.Cancel();
        _thumbCts?.Cancel();
        _db.Dispose();
    }
}
