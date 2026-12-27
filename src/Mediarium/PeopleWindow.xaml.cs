using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Mediarium.Models;
using Mediarium.Services;
using Mediarium.ViewModels;

namespace Mediarium;

/// <summary>The background face scan's results: faces it is unsure about (asked here) and names it added by itself (to check).</summary>
public partial class PeopleWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly Action<PersonSuggestion> _openFaces;
    /// <summary>A few faces are cut out at a time, so scrolling through thousands doesn't start thousands of reads.</summary>
    private readonly SemaphoreSlim _crops = new(3, 3);
    private bool _filling;

    private sealed record PersonEntry(string? Name, int Count)
    {
        public override string ToString() => (Name ?? "Herkes") + $" ({Count:N0})";
    }

    public PeopleWindow(MainViewModel vm, Action<PersonSuggestion> openFaces)
    {
        InitializeComponent();
        _vm = vm;
        _openFaces = openFaces;
        _vm.PropertyChanged += Vm_PropertyChanged;
        Closed += (_, _) => _vm.PropertyChanged -= Vm_PropertyChanged;
        // Start on the tab that has something in it.
        if (_vm.Suggestions.Count == 0 && _vm.AutoAdded.Count > 0) ShowAuto.IsChecked = true;
        Show_();
    }

    private void Vm_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.Suggestions) or nameof(MainViewModel.AutoAdded)) Show_();
        else if (e.PropertyName == nameof(MainViewModel.FaceStatus)) ShowTexts(); // the list itself hasn't changed
    }

    private bool AutoTab => ShowAuto.IsChecked == true;
    private List<PersonSuggestion> Tab => AutoTab ? _vm.AutoAdded : _vm.Suggestions;
    private string? Person => (PersonFilter.SelectedItem as PersonEntry)?.Name;
    private List<PersonSuggestion> Current =>
        Person is { } p ? Tab.Where(s => TextFold.Same(s.Name, p)).ToList() : Tab;

    private void Train_Click(object sender, RoutedEventArgs e)
    {
        _vm.PrepareTraining();
        new TrainWindow(_vm, _openFaces) { Owner = this }.ShowDialog();
    }

    private void Show_()
    {
        ShowSuggested.Content = $"Önerilenler ({_vm.Suggestions.Count:N0})";
        ShowAuto.Content = $"Otomatik eklenenler ({_vm.AutoAdded.Count:N0})";

        // The people in this tab, with how many faces each; the chosen one stays chosen while it has any.
        var keep = Person;
        var people = Tab.GroupBy(s => s.Name, TextFold.Names)
            .Select(g => new PersonEntry(g.Key, g.Count())).OrderBy(e => e.Name!, NaturalComparer.Instance).ToList();
        _filling = true;
        PersonFilter.Items.Clear();
        PersonFilter.Items.Add(new PersonEntry(null, Tab.Count));
        foreach (var e in people) PersonFilter.Items.Add(e);
        PersonFilter.SelectedItem = PersonFilter.Items.OfType<PersonEntry>()
            .FirstOrDefault(e => keep != null && TextFold.Same(e.Name, keep)) ?? PersonFilter.Items[0];
        _filling = false;

        var list = Current;
        // Keep the pictures already cut out when the list is rebuilt.
        var old = (Cards.ItemsSource as IEnumerable<PersonSuggestion>)?.Where(s => s.Crop != null)
            .GroupBy(s => (s.Item.Id, s.Name, s.Box.Serialize())).ToDictionary(g => g.Key, g => g.First().Crop) ?? new();
        foreach (var s in list)
            if (s.Crop == null && old.TryGetValue((s.Item.Id, s.Name, s.Box.Serialize()), out var crop)) s.Crop = crop;
        Cards.ItemsSource = list;
        Cards.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowTexts();
    }

    private void ShowTexts()
    {
        var count = (Cards.ItemsSource as List<PersonSuggestion>)?.Count ?? 0;
        Empty.Text = count > 0 ? ""
            : AutoTab ? "Kontrol bekleyen otomatik eklenmiş kişi yok."
            : _vm.FaceStatus.Length > 0 ? "Henüz öneri yok. " + _vm.FaceStatus + "…"
            : "Şu an öneri yok. Bir fotoğrafta \"👤 Yüzler…\" ile birkaç kişiye isim verdiğinizde, diğer fotoğraflarda o kişiler aranır.";
        var who = Person is { } p ? p + ": " : "";
        AllYes.Content = AutoTab ? who + "Hepsi doğru" : who + "Hepsine evet";
        AllYes.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        var status = _vm.FaceStatus.Length > 0 ? " · " + _vm.FaceStatus : "";
        Info.Text = AutoTab
            ? "Bunlar sorulmadan eklendi ve dosyaya yazıldı. Her kişide en az benzeyenler en üstte. \"Yanlış\" derseniz isim fotoğraftan kaldırılır." + status
            : count > 0 ? "Emin olmadığı yüzler. Benzerliği yüksek olandan düşüğe sıralı." + status : _vm.FaceStatus;
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        Show_();
        ToTop();
    }

    private void ToTop()
    {
        if (Cards.Items.Count > 0) Cards.ScrollIntoView(Cards.Items[0]);
    }

    private void PersonFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || !IsLoaded) return;
        Cards.ItemsSource = Current;
        Cards.Visibility = Current.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowTexts();
        ToTop();
    }

    private async void Card_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.DataContext is not PersonSuggestion { Crop: null } s) return;
        await _crops.WaitAsync();
        try
        {
            // Scrolled past while waiting: no need to read it.
            if (!el.IsLoaded || el.DataContext != s || s.Crop != null) return;
            s.Crop = await MainViewModel.FaceCropAsync(s, 200);
        }
        finally { _crops.Release(); }
    }

    private void Card_Unloaded(object sender, RoutedEventArgs e)
    {
        // Off screen: let the picture go (thousands of them would fill the memory); it is cut out again when needed.
        if ((sender as FrameworkElement)?.DataContext is PersonSuggestion s) s.Crop = null;
    }

    private void Card_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && (sender as FrameworkElement)?.DataContext is PersonSuggestion s) _openFaces(s);
    }

    private static PersonSuggestion? Of(object sender) => (sender as FrameworkElement)?.DataContext as PersonSuggestion;

    private void Yes_Click(object sender, RoutedEventArgs e)
    {
        if (Of(sender) is { } s) _vm.AcceptSuggestions(new[] { s }, teach: true);
    }

    private void No_Click(object sender, RoutedEventArgs e)
    {
        if (Of(sender) is { } s) _vm.RejectSuggestions(new[] { s });
    }

    private void Ignore_Click(object sender, RoutedEventArgs e)
    {
        if (Of(sender) is { } s) _vm.IgnoreFaces(new[] { s }, compare: true);
    }

    private void Other_Click(object sender, RoutedEventArgs e)
    {
        if (Of(sender) is not { } s || NamePrompt.Ask(this, "Bu yüz kimin? İsim fotoğrafa eklenir ve dosyaya da yazılır.", null) is not { } name) return;
        if (_vm.CorrectSuggestion(s, name)) return;
        if (ConfirmWindow.Ask(this, "Kişiler", $"Bu fotoğrafta başka bir yüzde zaten \"{name}\" adı var. Fotoğrafı açıp yüzlere birlikte bakmak ister misiniz?", "Fotoğrafı aç"))
            _openFaces(s);
    }

    private void AllYes_Click(object sender, RoutedEventArgs e)
    {
        var list = Current.ToList();
        var whose = Person is { } p ? $"{p} için " : "";
        var text = AutoTab
            ? $"{whose}otomatik eklenen {list.Count:N0} yüzün hepsi doğru olarak işaretlensin mi?"
            : $"{whose}{list.Count:N0} önerinin hepsi kabul edilsin mi? İsimler fotoğraflara eklenir ve dosyalara yazılır. Toplu onaylananlar tanımaya örnek olmaz.";
        if (ConfirmWindow.Ask(this, "Kişiler", text, "Evet")) _vm.AcceptSuggestions(list, teach: false);
    }
}
