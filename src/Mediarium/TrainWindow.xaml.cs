using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Mediarium.Models;
using Mediarium.ViewModels;

namespace Mediarium;

/// <summary>
/// Teaches the face recognition: a person's faces (or the ones without a name) are shown in groups that look alike,
/// and the user says for a whole group at once whether it is them, someone else, or nobody.
/// </summary>
public partial class TrainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly Action<PersonSuggestion> _openFaces;
    private readonly SemaphoreSlim _crops = new(3, 3);
    private bool _filling, _changed;
    private int _turn;
    private FaceGroup? _open;
    private int _suspects = -1; // how many doubtful names there were when last counted
    private string _fits = "";

    public TrainWindow(MainViewModel vm, Action<PersonSuggestion> openFaces)
    {
        InitializeComponent();
        _vm = vm;
        _openFaces = openFaces;
        _vm.PropertyChanged += Vm_PropertyChanged;
        Closed += (_, _) =>
        {
            _vm.PropertyChanged -= Vm_PropertyChanged;
            if (_changed) _vm.TrainingDone();
        };
        Loaded += async (_, _) => { ShowUndo(); FillPeople(null, first: true); await ShowPersonAsync(); };
    }

    private void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Status)) Info.Text = _vm.Status; // e.g. how far writing into the files is
        if (e.PropertyName == nameof(MainViewModel.FaceUndoText)) ShowUndo();
    }

    private TrainPerson? Person => People.SelectedItem as TrainPerson;

    private void FillPeople(TrainPerson? keep, bool first = false)
    {
        _filling = true;
        var list = _vm.TrainPeople().Select(p => p.Suspects ? p with { Faces = _suspects } : p).ToList();
        People.ItemsSource = list;
        // Start with the doubtful names, or else with the person who has the most faces and hasn't been trained.
        People.SelectedItem = first
            ? list.FirstOrDefault(p => p.Suspects) ?? list.FirstOrDefault(p => p is { Name: not null, Trained: false }) ?? list.FirstOrDefault()
            : list.FirstOrDefault(p => p.Suspects == (keep?.Suspects == true) && p.Ignored == (keep?.Ignored == true) && TextFold.Same(p.Name, keep?.Name));
        _filling = false;
    }

    private async void People_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling) await ShowPersonAsync();
    }

    private async Task ShowPersonAsync()
    {
        CloseGroup();
        Groups.ItemsSource = null;
        FixBar.Visibility = Visibility.Collapsed;
        PersonBar.Visibility = Person?.Name != null ? Visibility.Visible : Visibility.Collapsed;
        PersonTitle.Text = Person?.Name;
        if (Person is not { } p)
        {
            Wait.Text = "Henüz taranmış yüz yok. Bir fotoğrafta \"👤 Yüzler…\" ile birine isim verince fotoğraflar arka planda taranır.";
            return;
        }
        Wait.Text = p.Suspects ? "Adlar, doğruladığınız yüzlerle karşılaştırılıyor…" : "Yüzler gruplanıyor…";
        var turn = ++_turn;
        if (p.Suspects)
        {
            var (wrong, fit, unclear) = await _vm.SuspectsAsync();
            if (turn != _turn) return;
            _fits = $"{fit:N0} ad doğruladığınız yüzlerle uyuşuyor; onlara bakmanız gerekmez." + (unclear > 0 ? $" {unclear:N0} adda emin olunamıyor; onlar kişilerin kendi listesinde durur." : "");
            Groups.ItemsSource = wrong;
            Wait.Text = wrong.Count == 0 ? "Şüpheli ad kalmadı. " + _fits : "";
            ShowFixes();
            return;
        }
        var groups = await _vm.GroupFacesAsync(p.Name, p.Ignored);
        if (turn != _turn) return; // someone else was chosen meanwhile
        if (p.Name == null) FillPeople(p); // others may have turned out to look like ignored ones
        Wait.Text = groups.Count == 0 ? "Gösterilecek yüz yok." : "";
        Groups.ItemsSource = groups;
    }

    /// <summary>After an answer the answered faces leave the list at once; regrouping everything each time would be slow and would jump.</summary>
    private void Answered(FaceGroup group, IReadOnlyList<PersonSuggestion> faces, bool confirmed)
    {
        _changed = true;
        var done = faces.ToHashSet();
        var list = (Groups.ItemsSource as List<FaceGroup>)?.ToList() ?? new();
        var at = list.IndexOf(group);
        var left = group.Faces.Where(f => !done.Contains(f)).ToList();
        var rest = left.Count == 0 ? null
            : group.With(left);
        if (at >= 0)
        {
            list.RemoveAt(at);
            if (rest != null) list.Insert(at, rest);
        }
        if (confirmed && !group.Suspect)
        {
            // One row for all checked faces, at the end.
            var known = list.FirstOrDefault(g => g.Checked);
            if (known != null) list.Remove(known);
            list.Add(new FaceGroup { Name = group.Name, Faces = faces.Concat(known?.Faces ?? new()).ToList(), Checked = true });
        }
        Groups.ItemsSource = list;
        Wait.Text = list.Count == 0 ? "Burada bakılacak yüz kalmadı." : "";
        if (_open != null && rest != null) OpenGroup(rest); else CloseGroup();
        if (group.Suspect) ShowFixes(); else FillPeople(Person);
    }

    /// <summary>The photo of a face in its own window; what was changed there shows in this list too.</summary>
    private async Task OpenPhotoAsync(PersonSuggestion f)
    {
        _openFaces(f);
        _changed = true;
        await RefreshAsync(alike: true);
    }

    /// <summary>Takes the faces out of the list that no longer belong there, without regrouping or losing what is selected.</summary>
    /// <returns>How many left.</returns>
    private async Task<int> RefreshAsync(bool alike)
    {
        var turn = _turn;
        var there = await _vm.StillThereAsync(Person?.Ignored == true, alike);
        if (turn != _turn || !IsLoaded) return 0; // another list is shown now
        var gone = 0;
        FaceGroup? open = null;
        var list = new List<FaceGroup>();
        foreach (var g in (Groups.ItemsSource as List<FaceGroup>) ?? new())
        {
            var left = g.Faces.Where(there).ToList();
            gone += g.Faces.Count - left.Count;
            if (left.Count == 0) continue;
            var now = left.Count == g.Faces.Count ? g : g.With(left);
            if (g == _open) open = now;
            list.Add(now);
        }
        if (gone > 0)
        {
            Groups.ItemsSource = list;
            Wait.Text = list.Count == 0 ? "Burada bakılacak yüz kalmadı." : "";
            if (_open != null && open == null) CloseGroup();
            else if (_open != open)
            {
                var picked = Picked;
                OpenGroup(open!);
                foreach (var f in picked) f.IsSelected = true;
                ShowPicked();
            }
        }
        if (Person?.Suspects == true) { if (_open == null) ShowFixes(); } else FillPeople(Person);
        return gone;
    }

    // ---------- names that are probably wrong ----------
    /// <summary>What "Hepsini düzelt" would do with the rows that are left.</summary>
    private void ShowFixes()
    {
        var list = Groups.ItemsSource as List<FaceGroup> ?? new();
        int move = list.Where(g => g.MoveTo != null).Sum(g => g.Faces.Count), drop = list.Where(g => g.MoveTo == null).Sum(g => g.Faces.Count);
        _suspects = move + drop;
        FillPeople(Person);
        FixBar.Visibility = list.Count > 0 && _open == null ? Visibility.Visible : Visibility.Collapsed;
        FixText.Text = $"{move:N0} yüzün adı başka kişiyle değişecek, {drop:N0} yüzden ad kaldırılacak. Satırlara göz atın: doğru olan grupta \"Doğru\" deyin, " +
                       "istisnaları \"Tek tek bak\" ile ayırın, sonra kalanların hepsini düzeltin. Her düzeltme geri alınabilir.\n" + _fits;
    }

    private void Fix_Click(object sender, RoutedEventArgs e)
    {
        if (GroupOf(sender) is not { } g) return;
        _vm.FixSuspects(new[] { g });
        Answered(g, g.Faces, confirmed: false);
    }

    private async void FixAll_Click(object sender, RoutedEventArgs e)
    {
        if (Groups.ItemsSource is not List<FaceGroup> { Count: > 0 } list) return;
        int move = list.Where(g => g.MoveTo != null).Sum(g => g.Faces.Count), drop = list.Where(g => g.MoveTo == null).Sum(g => g.Faces.Count);
        if (!ConfirmWindow.Ask(this, "Şüpheli adlar", $"{move:N0} yüzün adı başka kişiyle değiştirilsin, {drop:N0} yüzden ad kaldırılsın mı? " +
                "Fotoğrafların kişi bilgisi değişir ve dosyalara da yazılır; fotoğraflar silinmez. \"Geri al\" ile eski haline dönebilirsiniz.", "Hepsini düzelt")) return;
        _changed = true;
        _vm.FixSuspects(list);
        await ShowPersonAsync();
    }

    private async void RenamePerson_Click(object sender, RoutedEventArgs e)
    {
        if (Person is not { Name: { } old }) return;
        if (NamePrompt.Ask(this, $"\"{old}\" adı bütün fotoğraflarda ne olsun? Listede olan başka bir kişiyi yazarsanız ikisi birleşir.", old) is not { } name || name == old) return;
        var other = _vm.TrainPeople().FirstOrDefault(p => p.Name != null && TextFold.Same(p.Name, name) && !TextFold.Same(p.Name, old));
        if (other != null) name = other.Name!; // the spelling already in use
        var text = other != null
            ? $"\"{old}\" ile \"{name}\" aynı kişi olarak birleştirilsin mi? Bütün fotoğraflarda ad \"{name}\" olur."
            : $"\"{old}\" adı bütün fotoğraflarda \"{name}\" olarak değiştirilsin mi?";
        if (!ConfirmWindow.Ask(this, "Kişinin adı", text + " Dosyalara da yazılır; \"Geri al\" ile eski haline dönebilirsiniz.", other != null ? "Birleştir" : "Değiştir")) return;
        _changed = true;
        var (_, skipped) = _vm.RenamePerson(old, name);
        FillPeople(new TrainPerson(name, 0, 0));
        await ShowPersonAsync();
        if (skipped > 0)
            ConfirmWindow.Tell(this, "Kişinin adı", $"{skipped:N0} fotoğrafta iki ad ayrı yüzlerde duruyor; aynı fotoğrafta iki farklı kişi olduğu için onlara dokunulmadı. \"{old}\" listesinde görebilirsiniz.");
    }

    private async void DeletePerson_Click(object sender, RoutedEventArgs e)
    {
        if (Person is not { Name: { } name }) return;
        if (!ConfirmWindow.Ask(this, "Kişiyi sil", $"\"{name}\" silinsin mi?\n\nAdı {_vm.PhotosOf(name):N0} fotoğraftan kaldırılır" +
                (_vm.WriteToFiles ? " (dosyaların içinden de)" : "") + " ve uygulama bu kişinin yüzünü unutur; artık kimseye bu adı önermez. " +
                "Fotoğraflar silinmez, yüzler \"İsimsiz yüzler\" listesine döner. \"Geri al\" ile eski haline dönebilirsiniz.", "Kişiyi sil")) return;
        _changed = true;
        // Go on with the next one in the list: there may be more to delete.
        var list = People.Items.Cast<TrainPerson>().ToList();
        var at = People.SelectedIndex;
        var next = list.Skip(at + 1).FirstOrDefault() ?? list.Take(at).LastOrDefault();
        _vm.DeletePerson(name);
        FillPeople(next);
        await ShowPersonAsync();
    }

    private void ShowUndo()
    {
        var what = _vm.FaceUndoText;
        Undo.Visibility = what != null ? Visibility.Visible : Visibility.Collapsed;
        Undo.ToolTip = what == null ? null : "Geri alınacak: " + what;
    }

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.FaceUndoText is not { } what || !ConfirmWindow.Ask(this, "Geri al", $"Son değişiklik geri alınsın mı?\n\n{what}", "Geri al")) return;
        _changed = true;
        _vm.UndoFaces();
        FillPeople(Person);
        await ShowPersonAsync();
    }

    // ---------- answers for a whole group ----------
    private static FaceGroup? GroupOf(object sender) => (sender as FrameworkElement)?.DataContext as FaceGroup;

    private void Yes_Click(object sender, RoutedEventArgs e) { if (GroupOf(sender) is { } g) Confirm(g, g.Faces); }
    private void No_Click(object sender, RoutedEventArgs e) { if (GroupOf(sender) is { } g) Remove(g, g.Faces); }
    private void Other_Click(object sender, RoutedEventArgs e) { if (GroupOf(sender) is { } g) Rename(g, g.Faces); }
    private void Open_Click(object sender, RoutedEventArgs e) { if (GroupOf(sender) is { } g) OpenGroup(g); }

    private void Confirm(FaceGroup g, List<PersonSuggestion> faces)
    {
        _vm.ConfirmFaces(faces);
        Info.Text = $"{faces.Count:N0} yüz {g.Name} olarak doğrulandı.";
        Answered(g, faces, confirmed: true);
    }

    private async void Remove(FaceGroup g, List<PersonSuggestion> faces)
    {
        if (g.Ignored)
        {
            _vm.AskAgain(faces);
            Info.Text = $"{faces.Count:N0} yüz \"İsimsiz yüzler\" listesine döndü.";
        }
        else if (g.Name == null)
        {
            _vm.IgnoreFaces(faces);
            Answered(g, faces, confirmed: false);
            var text = $"{faces.Count:N0} yüz bir daha önerilmeyecek";
            Info.Text = text + "; çok benzeyenler aranıyor…";
            var more = await RefreshAsync(alike: true);
            Info.Text = text + (more > 0 ? $"; çok benzeyen {more:N0} yüz de listeden çıktı" : "") + ". Geri almak için \"Yok sayılanlar\".";
            return;
        }
        else
        {
            if (!ConfirmWindow.Ask(this, "Kişileri eğit",
                    $"\"{g.Name}\" adı {faces.Count:N0} yüzden kaldırılsın mı? Fotoğrafların kişi bilgisi değişir ve dosyalara da yazılır; fotoğraflar silinmez.", "Kaldır")) return;
            _vm.RenameFaces(faces, "");
        }
        Answered(g, faces, confirmed: false);
    }

    private void Rename(FaceGroup g, List<PersonSuggestion> faces)
    {
        var text = $"{faces.Count:N0} yüz kimin? İsim fotoğraflara eklenir ve dosyalara da yazılır.";
        if (NamePrompt.Ask(this, text, g.LooksLike) is not { } name) return;
        if (TextFold.Same(name, g.Name))
        {
            if (!g.Checked) Confirm(g, faces);
            return;
        }
        _vm.RenameFaces(faces, name);
        Answered(g, faces, confirmed: false);
    }

    // ---------- one group, face by face ----------
    private void OpenGroup(FaceGroup g)
    {
        _open = g;
        foreach (var f in g.Faces) f.IsSelected = false;
        Faces.ItemsSource = g.Faces;
        Groups.Visibility = FixBar.Visibility = Visibility.Collapsed;
        Detail.Visibility = Visibility.Visible;
        ShowPicked();
    }

    private void CloseGroup()
    {
        _open = null;
        Faces.ItemsSource = null;
        Detail.Visibility = Visibility.Collapsed;
        Groups.Visibility = Visibility.Visible;
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        var suspect = _open?.Suspect == true;
        CloseGroup();
        if (suspect) ShowFixes();
    }

    private List<PersonSuggestion> Picked => _open?.Faces.Where(f => f.IsSelected).ToList() ?? new();

    private void ShowPicked()
    {
        if (_open is not { } g) return;
        var n = Picked.Count;
        DetailTitle.Text = $"{g.Name ?? (g.Ignored ? "Yok sayılanlar" : "İsimsiz yüzler")}: {g.Faces.Count:N0} yüz" +
                           (n > 0 ? $", {n:N0} seçili" : " · seçmek için tıklayın, fotoğrafı açmak için çift tıklayın");
        PickedYes.Visibility = g.Name != null && !g.Checked ? Visibility.Visible : Visibility.Collapsed;
        PickedYes.Content = $"✓ Seçilenler {g.Name}";
        PickedOther.Content = g.Name == null ? "Seçilenlere isim ver…" : "Seçilenler başka biri…";
        PickedNo.Content = g.Ignored ? "Seçilenleri yeniden sor" : g.Name == null ? "Seçilenleri yok say" : $"✗ Seçilenler {g.Name} değil";
        PickAll.Content = n == g.Faces.Count ? "Seçimi kaldır" : "Hepsini seç";
        PickedYes.IsEnabled = PickedOther.IsEnabled = PickedNo.IsEnabled = n > 0;
    }

    private void PickedYes_Click(object sender, RoutedEventArgs e) { if (_open is { } g) Confirm(g, Picked); }
    private void PickedOther_Click(object sender, RoutedEventArgs e) { if (_open is { } g) Rename(g, Picked); }
    private void PickedNo_Click(object sender, RoutedEventArgs e) { if (_open is { } g) Remove(g, Picked); }

    private void PickAll_Click(object sender, RoutedEventArgs e)
    {
        if (_open is not { } g) return;
        var all = Picked.Count == g.Faces.Count;
        foreach (var f in g.Faces) f.IsSelected = !all;
        ShowPicked();
    }

    private async void Face_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PersonSuggestion f) return;
        f.IsSelected = !f.IsSelected; // a double click changes it twice: back to what it was
        ShowPicked();
        if (e.ClickCount == 2) await OpenPhotoAsync(f);
    }

    private async void Sample_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && (sender as FrameworkElement)?.DataContext is PersonSuggestion f) await OpenPhotoAsync(f);
    }

    // ---------- pictures: cut out when shown, let go when scrolled away ----------
    private async void Face_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.DataContext is not PersonSuggestion { Crop: null } s) return;
        // Tried again a few times: the app may just be writing names into the photo.
        for (var i = 0; i < 4; i++)
        {
            if (i > 0) await Task.Delay(2000);
            await _crops.WaitAsync();
            try
            {
                if (!el.IsLoaded || el.DataContext != s || s.Crop != null) return;
                s.Crop = await MainViewModel.FaceCropAsync(s, 160);
            }
            finally { _crops.Release(); }
        }
    }

    private void Face_Unloaded(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PersonSuggestion s) s.Crop = null;
    }
}

/// <summary>Asks for a person's name, offering the known ones.</summary>
public sealed class NamePrompt : Window
{
    private readonly TextBox _box = new() { Padding = new Thickness(5, 4, 26, 4), Margin = new Thickness(0, 12, 0, 0) };

    private NamePrompt(string text, string? start)
    {
        Title = "Kişinin adı";
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Mediarium.ico"));
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (System.Windows.Media.Brush)Application.Current.Resources["Panel"];
        Foreground = (System.Windows.Media.Brush)Application.Current.Resources["Text"];
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 13;
        Suggest.SetField(_box, MainViewModel.PhotoPeople);
        _box.Text = start ?? "";
        var ok = new Button
        {
            Content = "Tamam", IsDefault = true, Margin = new Thickness(8, 0, 0, 0),
            Style = (Style)Application.Current.Resources["AccentButton"],
        };
        ok.Click += (_, _) => { if (_box.Text.Trim().Length > 0) DialogResult = true; };
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                _box,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0),
                    Children = { new Button { Content = "Vazgeç", IsCancel = true }, ok },
                },
            },
        };
        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
    }

    /// <summary>The name typed, or null when the user gave up.</summary>
    public static string? Ask(Window owner, string text, string? start)
    {
        var w = new NamePrompt(text, start) { Owner = owner };
        return w.ShowDialog() == true ? w._box.Text.Trim() : null;
    }
}
