using System.Windows;
using Mediarium.Models;
using Mediarium.Services;
using Mediarium.ViewModels;

namespace Mediarium;

/// <summary>Shows where each file would go, and moves them only after the user confirms.</summary>
public partial class OrganizeWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly List<MediaItem> _items;
    private readonly string _scope;
    private List<MovePlan> _plans = new();
    private bool _busy;

    public OrganizeWindow(MainViewModel vm, IEnumerable<MediaItem> items, string scope)
    {
        InitializeComponent();
        _vm = vm;
        _items = items.ToList();
        _scope = scope;
        VideoTemplateBox.Text = vm.VideoTemplate;
        PhotoTemplateBox.Text = vm.PhotoTemplate;
        MusicTemplateBox.Text = vm.MusicTemplate;
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
        Loaded += (_, _) => BuildPlan();
    }

    private void BuildPlan()
    {
        _vm.VideoTemplate = VideoTemplateBox.Text;
        _vm.PhotoTemplate = PhotoTemplateBox.Text;
        _vm.MusicTemplate = MusicTemplateBox.Text;
        _plans = _vm.PlanOrganize(_items);
        PlanGrid.ItemsSource = _plans;
        var moving = _plans.Count(p => p.Moves);
        var links = _plans.Sum(p => p.Shortcuts.Count);
        var inPlace = _items.Count(m => !m.Missing) - moving;
        Summary.Text = _plans.Count == 0
            ? $"{_scope}: {_items.Count:N0} dosyanın hepsi zaten yerinde."
            : $"{_scope}: {_items.Count:N0} dosyadan {moving:N0} tanesi taşınacak, {inPlace:N0} tanesi zaten yerinde."
              + (links > 0 ? $" Diğer sanatçıların klasörlerine {links:N0} kısayol eklenecek." : "");
        MoveButton.Content = ButtonText(moving, links);
        MoveButton.IsEnabled = _plans.Count > 0;
        UndoInfo.Text = _vm.UndoText ?? "";
        UndoButton.IsEnabled = _vm.UndoText != null;
    }

    private static string ButtonText(int moving, int links) =>
        moving > 0 ? $"{moving:N0} dosyayı taşı" : links > 0 ? $"{links:N0} kısayolu ekle" : "Taşı";

    private void Refresh_Click(object sender, RoutedEventArgs e) => BuildPlan();

    private async void Move_Click(object sender, RoutedEventArgs e)
    {
        if (_plans.Count == 0) return;
        var moving = _plans.Count(p => p.Moves);
        var links = _plans.Sum(p => p.Shortcuts.Count);
        var what = (moving > 0 ? $"{moving:N0} dosya yeni klasörlerine taşınacak." : "")
                   + (links > 0 ? (moving > 0 ? " " : "") + $"Diğer sanatçıların klasörlerine {links:N0} kısayol eklenecek." : "");
        if (!ConfirmWindow.Ask(this, "Klasörleri düzenle",
                what + "\n\nBu işlemi daha sonra \"Son düzenlemeyi geri al\" ile geri alabilirsiniz.",
                ButtonText(moving, links)))
            return;
        await RunAsync(() => _vm.OrganizeAsync(_plans));
    }

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (!ConfirmWindow.Ask(this, "Geri al", $"{_vm.UndoText}\n\nBu düzenlemede taşınan dosyalar eski yerlerine geri taşınsın, eklenen kısayollar silinsin mi?", "Geri al"))
            return;
        await RunAsync(_vm.UndoOrganizeAsync);
    }

    private async Task RunAsync(Func<Task<string>> work)
    {
        _busy = true;
        MoveButton.IsEnabled = UndoButton.IsEnabled = CloseButton.IsEnabled = false;
        Summary.Text = "Çalışıyor…";
        try
        {
            var msg = await work();
            BuildPlan();
            Summary.Text = msg + "  " + Summary.Text;
        }
        finally
        {
            _busy = false;
            CloseButton.IsEnabled = true;
        }
    }
}
