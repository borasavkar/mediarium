using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Mediarium.Models;
using Mediarium.ViewModels;

namespace Mediarium;

/// <summary>
/// Files that show the same, in groups: the user looks, compares the sizes and decides what goes to the Recycle Bin. Stays open
/// beside the main window, because reading all videos takes long.
/// </summary>
public partial class SimilarWindow : Window
{
    private readonly MainViewModel _vm;
    public MediaKind Kind { get; }
    private readonly bool _video;
    private List<AlikePair> _pairs = new();
    private readonly HashSet<MediaItem> _marked = new();
    private CancellationTokenSource? _search;
    private readonly DispatcherTimer _soon = new();
    private Dictionary<MediaItem, int> _places = new();
    private bool _searched, _closed, _filling;

    public SimilarWindow(MainViewModel vm, MediaKind kind)
    {
        InitializeComponent();
        (_vm, Kind, _video) = (vm, kind, kind == MediaKind.Video);
        Title = _video ? "Benzer videolar" : "Benzer fotoğraflar";
        Intro.Text = _video
            ? "En az bir sanatçısı ortak olan videolar birbiriyle karşılaştırılır; sanatçısı yazılmamış olanlar aranmaz. Boyutu, kalitesi ya da biçimi farklı kopyalar da bulunur. Siz silmeden hiçbir dosyaya dokunulmaz."
            : "Bütün fotoğraflar birbiriyle karşılaştırılır. Boyutu ya da kalitesi farklı kopyalar da bulunur; döndürülmüş ya da kırpılmış olanlar bulunmaz. Siz silmeden hiçbir dosyaya dokunulmaz.";
        More.Content = _video ? "Kesilmiş, kısaltılmış kopyaları da ara (uzun sürer)" : "Art arda çekilmiş benzer kareleri de göster";
        More.ToolTip = _video
            ? "Her video bir kez baştan sona okunur. İstediğiniz an durdurabilirsiniz; okunanlar saklanır, sonraki arama kaldığı yerden sürer."
            : "Aynı anın birkaç karesi: hangisinin kalacağına siz karar verirsiniz.";
        MarkButton.ToolTip = _video
            ? "Her kopya grubunda çözünürlüğü en yüksek olan kalır; çözünürlük aynıysa boyutu küçük olan. Ötekiler işaretlenir. Parçalar, kesin olmayanlar ve kalandan uzun olanlar işaretlenmez."
            : "Her kopya grubunda en iyisi (çözünürlüğü, sonra dosyası en büyük olan) kalır, ötekiler işaretlenir. Benzer kareler işaretlenmez.";
        var (list, all) = (vm.AlikeScope(kind, onlyList: true).Count, vm.AlikeScope(kind, onlyList: false).Count);
        var noun = _video ? "video" : "fotoğraf";
        Scope.Items.Add($"Bütün {noun}lar ({all:N0})");
        // Only when the list shows a part of them.
        if (list > 1 && list < all) Scope.Items.Add($"Listede görünenler ({list:N0})");
        Scope.SelectedIndex = Scope.Items.Count - 1;
        Scope.SelectionChanged += (_, _) => ShowKnown();
        _soon.Tick += (_, _) => { _soon.Stop(); Fill(); };
        vm.PropertyChanged += LibraryChanged;
        Closed += (_, _) => { _closed = true; _soon.Stop(); _search?.Cancel(); vm.PropertyChanged -= LibraryChanged; };
        Loaded += (_, _) => ShowKnown();
    }

    private List<MediaItem> Files => _vm.AlikeScope(Kind, onlyList: Scope.SelectedIndex == 1);

    /// <summary>What earlier searches found; photos are quick, so they are simply compared.</summary>
    private void ShowKnown()
    {
        if (_search != null) return;
        if (!_video) { _ = SearchAsync(); return; }
        _pairs = _vm.KnownAlikeVideos(Files);
        _searched = false;
        Info.Text = "";
        Fill();
    }

    /// <summary>Deleted, archived or moved meanwhile: the list follows.</summary>
    private void LibraryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CountText) && _pairs.Any(p => !_vm.StillShown(p.A) || !_vm.StillShown(p.B))) FillSoon();
    }

    private void FillSoon()
    {
        if (_closed || _soon.IsEnabled) return;
        // Not too often while the user is already looking through the first finds.
        _soon.Interval = TimeSpan.FromSeconds(_search != null && Rows.HasItems ? 3 : 0.4);
        _soon.Start();
    }

    // ---------- search ----------
    private void Search_Click(object sender, RoutedEventArgs e)
    {
        if (_search != null) { _search.Cancel(); SearchButton.IsEnabled = false; Info.Text = "Durduruluyor…"; }
        else _ = SearchAsync();
    }

    private void More_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && !_video && _search == null) _ = SearchAsync();
    }

    private async Task SearchAsync()
    {
        var files = Files;
        using var stop = _search = new CancellationTokenSource();
        SearchButton.Content = "Durdur";
        Scope.IsEnabled = More.IsEnabled = false;
        var said = new Progress<string>(t => { if (_search == stop && !stop.IsCancellationRequested) Info.Text = t; });
        string end;
        try
        {
            if (_video)
            {
                _pairs = _vm.KnownAlikeVideos(files);
                Fill();
                await _vm.FindAlikeVideosAsync(files, More.IsChecked == true, said, new Progress<AlikePair>(p => { _pairs.Add(p); FillSoon(); }), stop.Token);
            }
            else
            {
                _pairs = new();
                Fill();
                await _vm.FindAlikePhotosAsync(files, More.IsChecked == true, said, new Progress<AlikePair>(p => { _pairs.Add(p); FillSoon(); }), stop.Token);
            }
            end = "Arama bitti.";
            _searched = true;
        }
        catch (OperationCanceledException) { end = "Durduruldu."; }
        catch (Exception ex)
        {
            if (!_closed) App.Log(ex);
            end = "Arama yarım kaldı: " + ex.Message;
        }
        _search = null;
        if (_closed) return;
        SearchButton.Content = "Ara";
        SearchButton.IsEnabled = Scope.IsEnabled = More.IsEnabled = true;
        Info.Text = end;
        await Dispatcher.InvokeAsync(Fill, DispatcherPriority.Background); // after the last finds have come in
    }

    // ---------- list ----------
    private void Fill()
    {
        if (_closed) return;
        _pairs = _pairs.Where(p => _vm.StillShown(p.A) && _vm.StillShown(p.B)).ToList();
        // Groups already shown keep their order, new finds go to the end.
        int Place(AlikeGroup g) => g.Files.Min(f => _places.GetValueOrDefault(f.Item, int.MaxValue));
        var groups = MainViewModel.GroupAlike(_pairs).OrderBy(Place).ToList();
        _places = groups.SelectMany((g, i) => g.Files.Select(f => (f.Item, i))).ToDictionary(x => x.Item, x => x.i);
        _filling = true;
        foreach (var f in groups.SelectMany(g => g.Files))
        {
            f.Marked = _marked.Contains(f.Item);
            f.PropertyChanged += (s, _) => { if (s is AlikeFile a) Mark(a); };
        }
        _filling = false;
        _marked.IntersectWith(groups.SelectMany(g => g.Files).Select(f => f.Item));
        var rows = groups.SelectMany(g => new object[] { g }.Concat(g.Files)).ToList();
        // The list keeps its place while finds come in and files go.
        var scroller = NamesWindow.FindScroller(Rows);
        var at = scroller?.VerticalOffset ?? 0;
        Rows.ItemsSource = rows;
        scroller?.ScrollToVerticalOffset(at);
        Empty.Text = rows.Count > 0 ? "" : _search != null ? "Aranıyor…" : _searched ? "Benzer dosya bulunamadı." : _video ? "Başlamak için \"Ara\"ya basın." : "";
        MarkButton.IsEnabled = groups.Any(g => g.Spare > 0);
        MarkButton.Content = groups.Sum(g => g.Spare) is > 0 and var spare ? $"Fazla kopyaları işaretle ({MediaItem.SizeOf(spare)})" : "Fazla kopyaları işaretle";
        ShowMarked();
    }

    private IEnumerable<AlikeGroup> Groups => (Rows.ItemsSource as IEnumerable<object> ?? Array.Empty<object>()).OfType<AlikeGroup>();

    private void Mark(AlikeFile f)
    {
        if (_filling) return;
        if (f.Marked) _marked.Add(f.Item); else _marked.Remove(f.Item);
        ShowMarked();
    }

    private void ShowMarked()
    {
        DeleteButton.IsEnabled = _marked.Count > 0;
        DeleteButton.Content = _marked.Count > 0 ? $"İşaretli {_marked.Count:N0} dosyayı sil ({MediaItem.SizeOf(_marked.Sum(m => m.Size))})" : "İşaretlileri sil";
    }

    private void Mark_Click(object sender, RoutedEventArgs e)
    {
        foreach (var f in Groups.SelectMany(g => g.Files).Where(f => f.Spare)) f.Marked = true;
    }

    // ---------- files ----------
    private static MediaItem? ItemOf(object sender) => ((sender as FrameworkElement)?.DataContext as AlikeFile)?.Item;

    private void Open_Click(object sender, RoutedEventArgs e) => Open(ItemOf(sender));
    private void Picture_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => Open(ItemOf(sender));
    private void Open(MediaItem? m) => _vm.PlayOne(m);

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } m) _vm.ShowFile(m);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } m) await DeleteAsync(new[] { m });
    }

    private async void DeleteMarked_Click(object sender, RoutedEventArgs e)
    {
        var whole = Groups.Count(g => g.Files.All(f => f.Marked));
        if (whole > 0 && !ConfirmWindow.Ask(this, "Hiç kopya kalmayacak", $"{whole:N0} grubun bütün dosyaları işaretli: silerseniz bunların hiçbir kopyası kalmaz.", "Yine de sil")) return;
        await DeleteAsync(_marked.ToList());
    }

    private async Task DeleteAsync(IReadOnlyList<MediaItem> items)
    {
        await _vm.DeleteAlikeAsync(items, new WindowInteropHelper(this).Handle);
        if (_closed) return;
        if (_search == null) Info.Text = _vm.Status;
        Fill();
    }

    private void Apart_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not AlikeGroup group) return;
        var items = group.Files.Select(f => f.Item).ToList();
        _vm.KeepAlikeApart(items);
        _pairs.RemoveAll(p => items.Contains(p.A) && items.Contains(p.B));
        Fill();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
