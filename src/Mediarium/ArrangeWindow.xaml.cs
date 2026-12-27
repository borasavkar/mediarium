using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Mediarium.Models;
using Mediarium.Services;
using Mediarium.ViewModels;

namespace Mediarium;

/// <summary>
/// Arranges the whole photo archive by year, album and people: one row per folder with a suggestion the user can change,
/// the new folders next to it, and nothing moves before "Taşı".
/// </summary>
public partial class ArrangeWindow : Window
{
    public sealed record NewFolder(string Folder, int Count);

    private readonly MainViewModel _vm;
    private readonly Action<PersonSuggestion> _openFaces;
    private readonly DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private List<FolderRow> _rows = new();
    private List<MovePlan> _plans = new();
    private Dictionary<MediaItem, FolderRow> _rowOf = new();
    private bool _busy, _loading;
    private int _turn;
    private CancellationTokenSource _closed = new();

    public ArrangeWindow(MainViewModel vm, Action<PersonSuggestion> openFaces)
    {
        InitializeComponent();
        _vm = vm;
        _openFaces = openFaces;
        _wait.Tick += async (_, _) => { _wait.Stop(); await PlanAsync(); };
        _vm.RowEdited = _ => { Ready(false); _wait.Stop(); _wait.Start(); };
        _vm.PropertyChanged += Vm_PropertyChanged;
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
        Closed += (_, _) => { _wait.Stop(); _turn++; _closed.Cancel(); _vm.RowEdited = null; _vm.PropertyChanged -= Vm_PropertyChanged; };
        Loaded += async (_, _) => { await FillAsync(); await CountSuspectsAsync(); };
    }

    private void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_busy && e.PropertyName == nameof(MainViewModel.Status)) Summary.Text = _vm.Status; // how far the moving is
    }

    private async Task FillAsync()
    {
        var turn = ++_turn;
        _loading = true;
        Ready(false);
        Summary.Text = "Klasörler ve videolar okunuyor…";
        var said = new Progress<string>(s => { if (turn == _turn && _loading) Summary.Text = s; });
        try
        {
            var rows = await _vm.ArchiveFoldersAsync(said, _closed.Token);
            if (turn != _turn) return;
            _rows = rows;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { App.Log(ex); Summary.Text = "Klasörler okunamadı: " + ex.Message; return; }
        finally { if (turn == _turn) { _loading = false; Ready(false); } }
        _rowOf = _rows.SelectMany(r => r.Items.Concat(r.Videos).Select(m => (m, r))).ToDictionary(x => x.m, x => x.r);
        Folders.ItemsSource = _rows;
        await PlanAsync();
    }

    private void Ready(bool yes)
    {
        AllButton.IsEnabled = yes && _plans.Count > 0;
        SomeButton.IsEnabled = yes && Picked().Count > 0;
        UndoButton.IsEnabled = !_busy && !_loading && _vm.UndoText != null;
        CloseButton.IsEnabled = !_busy;
        ListButton.IsEnabled = SuspectButton.IsEnabled = Folders.IsEnabled = !_busy && !_loading;
        UndoInfo.Text = _vm.UndoText ?? "";
    }

    private async Task PlanAsync()
    {
        var turn = ++_turn;
        Ready(false);
        Summary.Text = "Yeni yerler hesaplanıyor…";
        List<MovePlan> plans;
        try { plans = await _vm.PlanArchiveAsync(_rows); }
        catch (Exception ex) { App.Log(ex); if (turn == _turn) Summary.Text = "Hesaplanamadı: " + ex.Message; return; }
        if (turn != _turn) return; // changed again meanwhile
        _plans = plans;

        var byRow = plans.ToLookup(p => _rowOf[p.Item]);
        foreach (var r in _rows)
        {
            var to = Grouped(byRow[r]);
            var stay = r.Count + r.Videos.Count - byRow[r].Count();
            r.Target = r.Use == FolderUse.Stay ? "yerinde kalır"
                : to.Count == 0 ? (r.Folder.Length == 0 ? "yerinde kalır (yılı ve kişisi bilinmiyor)" : "yerinde kalır")
                : (to.Count == 1 ? to[0].Folder : $"{to.Count:N0} klasör: " + string.Join(", ", to.Take(3).Select(t => t.Folder)) + (to.Count > 3 ? "…" : ""))
                  + (stay > 0 ? $" ({stay:N0} tanesi yerinde kalır)" : "");
        }
        Describe();
        ShowTargets();
        Ready(true);
    }

    private static List<NewFolder> Grouped(IEnumerable<MovePlan> plans) =>
        plans.GroupBy(p => Path.GetDirectoryName(p.ToRelative) ?? "", StringComparer.OrdinalIgnoreCase)
            .Select(g => new NewFolder(g.Key, g.Count())).OrderByDescending(f => f.Count).ToList();

    /// <summary>"12 fotoğraf ve 3 video"; what there is none of is left out.</summary>
    private static string Counted(int photos, int videos) =>
        videos == 0 ? $"{photos:N0} fotoğraf" : photos == 0 ? $"{videos:N0} video" : $"{photos:N0} fotoğraf ve {videos:N0} video";
    private static string Counted(IReadOnlyCollection<MovePlan> plans) => Counted(plans.Count(p => !p.Loose), plans.Count(p => p.Loose));

    private void Describe()
    {
        var total = Counted(_rows.Sum(r => r.Count), _rows.Sum(r => r.Videos.Count));
        var stay = _rows.Where(r => r.Use == FolderUse.Stay).ToList();
        var left = stay.Sum(r => r.Count + r.Videos.Count);
        var noYear = _plans.Count(p => (p.Change?.Year ?? p.Item.Year) == 0);
        Summary.Text = _plans.Count == 0 ? $"{total}: hepsi yerinde."
            : $"Toplam {total}. {Counted(_plans)} {Grouped(_plans).Count:N0} klasöre taşınacak."
              + (left > 0 ? $" {Counted(stay.Sum(r => r.Count), stay.Sum(r => r.Videos.Count))} seçiminize göre yerinde kalacak." : "")
              + (noYear > 0 ? $" {noYear:N0} tanesinin yılı bilinmiyor; onlar \"{Organizer.UnknownYear}\" klasöründe toplanır." : "");
        AllButton.Content = _plans.Count > 0 ? $"Hepsini taşı ({_plans.Count:N0})" : "Hepsini taşı";
    }

    private List<MovePlan> Picked()
    {
        var rows = Folders.SelectedItems.OfType<FolderRow>().ToHashSet();
        return rows.Count == 0 ? new() : _plans.Where(p => _rowOf.TryGetValue(p.Item, out var r) && rows.Contains(r)).ToList();
    }

    /// <summary>The new folders of the selected rows, or of the whole archive.</summary>
    private void ShowTargets()
    {
        var picked = Folders.SelectedItems.Count > 0;
        var plans = picked ? Picked() : _plans;
        TargetHeader.Header = picked ? "Seçilenlerin yeni yeri" : "Yeni klasörler";
        Targets.ItemsSource = Grouped(plans).OrderBy(f => f.Folder, NaturalComparer.Instance).ToList();
        SomeButton.Content = picked && plans.Count > 0 ? $"Seçilenleri taşı ({plans.Count:N0})" : "Seçilenleri taşı";
        SomeButton.IsEnabled = !_busy && !_wait.IsEnabled && picked && plans.Count > 0;
    }

    private void Folders_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, Folders)) ShowTargets(); // not the lists inside the rows
    }

    private async Task CountSuspectsAsync()
    {
        try
        {
            if (!_vm.TrainPeople().Any(p => p.Suspects)) { SuspectBar.Visibility = Visibility.Collapsed; return; }
            var count = (await _vm.SuspectsAsync()).Groups.Sum(g => g.Faces.Count);
            SuspectText.Text = $"Yüz tanımanın verdiği adlardan {count:N0} tanesi yanlış olabilir. Yanlış ad, fotoğrafı yanlış kişinin klasörüne götürür.";
            SuspectBar.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { App.Log(ex); }
    }

    private async void Suspects_Click(object sender, RoutedEventArgs e)
    {
        new TrainWindow(_vm, _openFaces) { Owner = this }.ShowDialog();
        await FillAsync(); // the names decide the folders
        await CountSuspectsAsync();
    }

    private async void List_Click(object sender, RoutedEventArgs e)
    {
        new OrganizeWindow(_vm, _vm.VisibleItems, "Listede görünen") { Owner = this }.ShowDialog();
        await FillAsync();
    }

    private async void All_Click(object sender, RoutedEventArgs e) => await MoveAsync(_plans);
    private async void Some_Click(object sender, RoutedEventArgs e) => await MoveAsync(Picked());

    private async Task MoveAsync(List<MovePlan> plans)
    {
        if (plans.Count == 0) return;
        var side = plans.Sum(p => p.SideFiles.Count);
        if (!ConfirmWindow.Ask(this, "Fotoğraf arşivini düzenle",
                $"{Counted(plans)} {Grouped(plans).Count:N0} klasöre taşınacak." + (side > 0 ? $" Aynı adlı {side:N0} dosya (canlı fotoğraf videoları gibi) yanlarında gidecek." : "")
                + "\n\nHiçbir dosya silinmez ve üzerine yazılmaz; boşalan klasörler kaldırılır. Bu pencerede \"Son düzenlemeyi geri al\" ile eski yerlerine döndürebilirsiniz.",
                $"{plans.Count:N0} dosyayı taşı")) return;
        var rows = plans.Select(p => _rowOf[p.Item]).Distinct().ToList();
        await RunAsync(async () => { var msg = await _vm.OrganizeAsync(plans); _vm.ForgetArranged(rows); return msg; });
    }

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmWindow.Ask(this, "Geri al", $"{_vm.UndoText}\n\nBu düzenlemede taşınan dosyalar eski yerlerine geri taşınsın mı?", "Geri al")) return;
        await RunAsync(_vm.UndoOrganizeAsync);
    }

    private async Task RunAsync(Func<Task<string>> work)
    {
        _busy = true;
        Ready(false);
        string msg;
        try { msg = await work(); }
        catch (Exception ex) { App.Log(ex); msg = "Tamamlanamadı: " + ex.Message; }
        finally { _busy = false; }
        await FillAsync();
        Summary.Text = msg + "  " + Summary.Text;
    }
}
