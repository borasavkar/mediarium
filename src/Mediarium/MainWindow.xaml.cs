using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mediarium.Models;
using Mediarium.Services;
using Mediarium.ViewModels;
using Microsoft.Win32;

namespace Mediarium;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();
    public ICommand FocusSearchCommand { get; }

    public MainWindow()
    {
        FocusSearchCommand = new RelayCommand(() => { SearchBox.Focus(); SearchBox.SelectAll(); });
        InitializeComponent();
        Title = $"{Edition.Name} {App.Version}";
        DataContext = _vm;
        Suggest.Provider = _vm.KnownValues;
        Suggest.MoreProvider = _vm.MoreValues;
        // Stars clicked in the list/grid rate that video; the details panel's stars rate the whole selection.
        AddHandler(StarRating.RateRequestedEvent, new EventHandler<RateRequestedEventArgs>((_, e) =>
        {
            if (e.OriginalSource is StarRating { DataContext: MediaItem m }) _vm.RateItems(new List<MediaItem> { m }, e.Value);
            else _vm.Rate(e.Value);
        }));
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.Items) or nameof(MainViewModel.IsGridView)) { SwapItems(); ShowSortArrow(); }
            if (e.PropertyName == nameof(MainViewModel.Kind)) ShowColumnsForKind();
            if (e.PropertyName == nameof(MainViewModel.CurrentDimension)) CheckCurrentTab();
            if (e.PropertyName == nameof(MainViewModel.FolderHits)) ShowFolderHits();
        };
        Loaded += async (_, _) =>
        {
            ShowColumnsForKind();
            await _vm.LoadAsync();
            var args = Environment.GetCommandLineArgs();
            // "--library <folder>" (videos), "--photos <folder>" and "--music <folder>" may each be given several times.
            var added = false;
            for (int i = 1; i + 1 < args.Length; i++)
            {
                if (!Directory.Exists(args[i + 1])) continue;
                if (args[i] == "--library") { _vm.AddLibraryRoot(args[i + 1], MediaKind.Video); added = true; }
                else if (args[i] == "--photos") { _vm.AddLibraryRoot(args[i + 1], MediaKind.Photo); added = true; }
                else if (args[i] == "--music") { _vm.AddLibraryRoot(args[i + 1], MediaKind.Audio); added = true; }
            }
            if (!added && !_vm.HasLibrary) ChooseLibrary_Click(this, new RoutedEventArgs());
        };
        Closed += (_, _) =>
        {
            foreach (var w in Application.Current.Windows.OfType<SimilarWindow>().ToList()) w.Close();
            _vm.Dispose();
        };
        // A popup does not follow the window by itself.
        LocationChanged += (_, _) => FolderPopup.IsOpen = false;
        SizeChanged += (_, _) => FolderPopup.IsOpen = false;
        _vm.ConfirmMoveAfterEdit = AskMoveAfterEdit;
    }

    /// <summary>The list shows only the columns that mean something for the kind on screen (all of them under "Hepsi").</summary>
    private void ShowColumnsForKind()
    {
        var k = _vm.Kind;
        bool all = k == MainViewModel.KindFilter.All;
        foreach (var c in ItemsList.Columns)
        {
            bool show = (c.SortMemberPath) switch
            {
                "Çözünürlük" => all || k is MainViewModel.KindFilter.Video or MainViewModel.KindFilter.Photo,
                "Çekim tarihi" or "Yer" or "Makine" => all || k == MainViewModel.KindFilter.Photo,
                "Parça" => all || k == MainViewModel.KindFilter.Audio,
                "Yıl" => true, // every kind can have a year (typed, from a song, or when a photo was taken)
                "Süre" => k != MainViewModel.KindFilter.Photo,
                _ => true,
            };
            c.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (c.SortMemberPath == "Sanatçı") c.Header = k == MainViewModel.KindFilter.Photo ? "Kişiler" : "Sanatçı";
        }
    }

    // ---------- toolbar ----------
    /// <summary>The toolbar button opens its little menu: video folder or photo folder.</summary>
    private void ChooseLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.HasLibrary || sender != this)
        {
            AddFolderButton.ContextMenu!.PlacementTarget = AddFolderButton;
            AddFolderButton.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            AddFolderButton.ContextMenu.IsOpen = true;
        }
        else AddFolder(this, _vm, MediaKind.Video); // very first start: the video folder
    }

    private void AddVideoFolder_Click(object sender, RoutedEventArgs e) => AddFolder(this, _vm, MediaKind.Video);
    private void AddPhotoFolder_Click(object sender, RoutedEventArgs e) => AddFolder(this, _vm, MediaKind.Photo);
    private void AddMusicFolder_Click(object sender, RoutedEventArgs e) => AddFolder(this, _vm, MediaKind.Audio);

    /// <summary>Asks for a folder and adds it as a video, photo or music folder (used by the toolbar and Settings).</summary>
    public static void AddFolder(Window owner, MainViewModel vm, MediaKind kind)
    {
        var dlg = new OpenFolderDialog
        {
            Title = kind switch { MediaKind.Photo => "Fotoğraf klasörünü seçin", MediaKind.Audio => "Müzik klasörünü seçin", _ => "Video klasörünü seçin" },
        };
        var last = vm.RootsFor(kind).LastOrDefault() ?? vm.AllRootPaths.LastOrDefault();
        if (last != null && Directory.Exists(last)) dlg.InitialDirectory = last;
        if (dlg.ShowDialog(owner) != true) return;
        vm.AddLibraryRoot(dlg.FolderName, kind);
    }

    private void Organize_Click(object sender, RoutedEventArgs e)
    {
        // Photos: the whole archive, folder by folder. Videos and music (and "Hepsi"): the files in the list.
        if (_vm.Kind == MainViewModel.KindFilter.Photo && _vm.PhotoRoots.Count > 0)
            new ArrangeWindow(_vm, OpenSuggestion) { Owner = this }.ShowDialog();
        else new OrganizeWindow(_vm, _vm.VisibleItems, "Listede görünen") { Owner = this }.ShowDialog();
    }

    private void Alike_Click(object sender, RoutedEventArgs e)
    {
        AlikeButton.ContextMenu!.PlacementTarget = AlikeButton;
        AlikeButton.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        AlikeButton.ContextMenu.IsOpen = true;
    }

    private void AlikeVideos_Click(object sender, RoutedEventArgs e) => ShowAlike(MediaKind.Video);
    private void AlikePhotos_Click(object sender, RoutedEventArgs e) => ShowAlike(MediaKind.Photo);

    /// <summary>One window for each kind, beside this one: a long search may go on while the user works here.</summary>
    private void ShowAlike(MediaKind kind)
    {
        if (Application.Current.Windows.OfType<SimilarWindow>().FirstOrDefault(w => w.Kind == kind) is { } open)
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        var w = new SimilarWindow(_vm, kind);
        w.Left = Left + Math.Max(0, (ActualWidth - w.Width) / 2);
        w.Top = Top + Math.Max(0, (ActualHeight - w.Height) / 2);
        w.Show();
    }

    private void AlikeNames_Click(object sender, RoutedEventArgs e)
    {
        _vm.SaveTyped();
        new NamesWindow(_vm) { Owner = this }.ShowDialog();
        _vm.FinishNames();
    }

    /// <summary>After an edit changed where files belong: show old and new places (and new shortcuts) and ask before moving.</summary>
    private bool AskMoveAfterEdit(List<MovePlan> plans)
    {
        const int show = 5;
        var moving = plans.Count(p => p.Moves);
        var links = plans.Sum(p => p.Shortcuts.Count);
        static string Links(MovePlan p) => p.Shortcuts.Count == 0 ? "" : "\n  kısayol: " + p.ShortcutsText;
        var lines = plans.Take(show).Select(p => plans.Count == 1
            ? (p.Moves ? $"Şu anki yeri:\n{p.FromRelative}\n\nYeni yeri:\n{p.ToRelative}" : $"Yeri:\n{p.FromRelative} (yerinde kalır)")
              + (p.Shortcuts.Count > 0 ? $"\n\nDiğer sanatçıların klasörlerine kısayol:\n{string.Join("\n", p.Shortcuts.Select(l => Path.GetRelativePath(p.Root, l)))}" : "")
            : $"• {(p.Moves ? p.ToRelative : p.FromRelative)}{Links(p)}");
        var text = (plans.Count == 1
                       ? $"\"{plans[0].Name}\" dosyasının bilgileri değişti.\n\n"
                       : $"{plans.Count:N0} dosyanın bilgileri değişti. Yerleri:\n\n")
                   + string.Join("\n", lines)
                   + (plans.Count > show ? $"\n… ve {plans.Count - show:N0} dosya daha" : "")
                   + "\n\nBunu sonradan \"🗂 Düzenle…\" penceresindeki \"Son düzenlemeyi geri al\" ile geri alabilirsiniz.";
        var title = moving == 0 ? "Kısayol eklensin mi?" : "Yeni klasörüne taşınsın mı?";
        var yes = moving == 0 ? (links == 1 ? "Kısayolu ekle" : $"{links:N0} kısayolu ekle")
            : plans.Count == 1 ? "Taşı" : $"{moving:N0} dosyayı taşı";
        return ConfirmWindow.Ask(this, title, text, yes, moving == 0 ? "Ekleme" : "Yerinde kalsın");
    }

    private void GridView_Click(object sender, RoutedEventArgs e) => _vm.IsGridView = true;
    private void ListView_Click(object sender, RoutedEventArgs e) => _vm.IsGridView = false;

    private void SuggestAll_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TextBox tb }) Suggest.ToggleAll(tb);
    }

    private void Settings_Click(object sender, RoutedEventArgs e) =>
        new SettingsWindow(_vm) { Owner = this }.ShowDialog();

    // ---------- browse lists ----------
    private void Dimension_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.DataContext == _vm.CurrentDimension) rb.IsChecked = true;
    }

    private void Dimension_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { DataContext: BrowseDimension d }) _vm.CurrentDimension = d;
    }

    // ---------- folders offered under the search box ----------
    private void ShowFolderHits() => FolderPopup.IsOpen = SearchBox.IsKeyboardFocused && _vm.FolderHits.Count > 0;

    private void SearchBox_FocusChanged(object sender, KeyboardFocusChangedEventArgs e) => ShowFolderHits();

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !FolderPopup.IsOpen) return;
        FolderPopup.IsOpen = false;
        e.Handled = true;
    }

    private void FolderHit_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BrowseEntry hit) return;
        FolderPopup.IsOpen = false;
        _vm.PickFolder(hit);
        // Show the folder list with the chosen folder in view.
        CheckCurrentTab();
        if (_vm.CurrentDimension.Visible.FirstOrDefault(x => x.IsSelected) is { } chosen) BrowseList.ScrollIntoView(chosen);
    }

    /// <summary>The app chose another list by itself: mark its tab.</summary>
    private void CheckCurrentTab()
    {
        if (DimTabs.ItemContainerGenerator.ContainerFromItem(_vm.CurrentDimension) is ContentPresenter { } tab
            && VisualTreeHelper.GetChildrenCount(tab) > 0 && VisualTreeHelper.GetChild(tab, 0) is RadioButton rb) rb.IsChecked = true;
    }

    private void BrowseList_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (FindParent<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext is not BrowseEntry entry) return;
        var additive = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;
        _vm.ToggleEntry(_vm.CurrentDimension, entry, additive);
        e.Handled = true;
    }

    private void BrowseList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = BrowseList.ContextMenu!;
        menu.Items.Clear();
        var entry = FindParent<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext as BrowseEntry;
        if (entry?.IsNone == true) { e.Handled = true; return; } // "(… olmayan)" has no menu
        if (entry != null && !_vm.CurrentDimension.IsFolder)
        {
            // Artist/genre/group/tag lists: values read from files (e.g. a converter's name) can be hidden.
            if (_vm.KindOf(entry) is not { } kind || !_vm.ComesFromFiles(_vm.CurrentDimension.Key, entry.Value, kind)) { e.Handled = true; return; }
            var hide = new MenuItem { Header = $"\"{entry.Value}\" değerini dosyalardan gelen bilgilerde gösterme" };
            hide.Click += (_, _) => _vm.IgnoreFileValue(entry.Value, kind);
            menu.Items.Add(hide);
            return;
        }
        if (entry == null || FolderRoles.IsRatingFolder(entry.FolderName))
        {
            e.Handled = true;
            return;
        }
        menu.Items.Add(new MenuItem { Header = $"\"{entry.FolderName}\" klasörü ne anlama geliyor?", IsEnabled = false });
        menu.Items.Add(new Separator());
        foreach (var role in new[] { FolderRole.Artist, FolderRole.Genre, FolderRole.Group, FolderRole.Album, FolderRole.Tag, FolderRole.Ignore, FolderRole.Auto })
        {
            var item = new MenuItem
            {
                Header = Capitalize(MainViewModel.RoleName(role)),
                IsChecked = _vm.RoleOf(entry.FolderName) == role, // shows the folder's current meaning
            };
            item.Click += (_, _) => _vm.SetRole(entry.FolderName, role);
            menu.Items.Add(item);
        }
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0], new System.Globalization.CultureInfo("tr-TR")) + s[1..];

    // ---------- items ----------
    private bool _swapping;

    /// <summary>Puts the new item list into the visible view and keeps the user's selection.</summary>
    private void SwapItems()
    {
        var keep = _vm.Edit.Items.Take(2000).ToList();
        // Replacing the list jumps to the top; remember where the user was and go back there.
        var view = _vm.IsGridView ? (Control)ItemsGrid : ItemsList;
        var scroller = FindChild<ScrollViewer>(view);
        var offset = scroller?.VerticalOffset ?? 0;
        _swapping = true;
        try
        {
            ItemsGrid.ItemsSource = _vm.IsGridView ? _vm.Items : null;
            ItemsList.ItemsSource = _vm.IsGridView ? null : _vm.Items;
            if (scroller != null && offset > 0)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                    () => scroller.ScrollToVerticalOffset(offset));
            if (keep.Count == 0) return;
            var present = new HashSet<MediaItem>(_vm.Items);
            var still = keep.Where(present.Contains).ToList();
            if (_vm.IsGridView) { foreach (var m in still) ItemsGrid.SelectedItems.Add(m); }
            else { foreach (var m in still) ItemsList.SelectedItems.Add(m); }
            if (still.Count > 0 && !_vm.BackgroundRefresh && offset == 0)
            {
                if (_vm.IsGridView) ItemsGrid.ScrollIntoView(still[0]); else ItemsList.ScrollIntoView(still[0]);
            }
            if (still.Count != keep.Count) _vm.SetSelection(still);
        }
        finally { _swapping = false; }
    }

    private void Items_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_swapping) return;
        var selected = sender switch
        {
            ListBox lb => lb.SelectedItems.Cast<MediaItem>(),
            DataGrid dg => dg.SelectedItems.Cast<MediaItem>(),
            _ => Enumerable.Empty<MediaItem>(),
        };
        _vm.SetSelection(selected);
    }

    private void Items_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        var container = (DependencyObject?)FindParent<ListBoxItem>(e.OriginalSource as DependencyObject)
                        ?? FindParent<DataGridRow>(e.OriginalSource as DependencyObject);
        if (container is FrameworkElement { DataContext: MediaItem m }) _vm.Play(m);
    }

    private void Items_KeyDown(object sender, KeyEventArgs e)
    {
        int? stars = e.Key switch
        {
            >= Key.D0 and <= Key.D5 => e.Key - Key.D0,
            >= Key.NumPad0 and <= Key.NumPad5 => e.Key - Key.NumPad0,
            _ => null,
        };
        if (stars is { } s && Keyboard.Modifiers == ModifierKeys.None) { _vm.Rate(s); e.Handled = true; }
        else if (e.Key == Key.Enter) { _vm.Play(_vm.Edit.First); e.Handled = true; }
        else if (e.Key == Key.F2) { Rename(); e.Handled = true; }
        else if (e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; }
    }

    // ---------- list view column sorting ----------
    private void ItemsList_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true; // we sort the whole library ourselves, not just the visible rows
        var option = _vm.SortOptions.FirstOrDefault(o => o.Title == e.Column.SortMemberPath);
        if (option == null) return;
        if (_vm.Sort == option) _vm.SortDescending = !_vm.SortDescending;
        else { _vm.SortDescending = false; _vm.Sort = option; }
        ShowSortArrow();
    }

    /// <summary>Puts the ▲/▼ arrow on the column that matches the current sort.</summary>
    private void ShowSortArrow()
    {
        foreach (var c in ItemsList.Columns)
            c.SortDirection = c.SortMemberPath == _vm.Sort.Title
                ? (_vm.SortDescending ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending)
                : null;
    }

    // ---------- right-click menu ----------
    private void Items_RightButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Right-clicking an unselected item selects it (like Explorer); a selected one keeps the multi-selection.
        var container = (FrameworkElement?)FindParent<ListBoxItem>(e.OriginalSource as DependencyObject)
                        ?? FindParent<DataGridRow>(e.OriginalSource as DependencyObject);
        if (container?.DataContext is not MediaItem m) return;
        if (sender is ListBox lb && !lb.SelectedItems.Contains(m)) { lb.SelectedItems.Clear(); lb.SelectedItems.Add(m); }
        else if (sender is DataGrid dg && !dg.SelectedItems.Contains(m)) { dg.SelectedItems.Clear(); dg.SelectedItems.Add(m); }
        container.Focus();
    }

    private void Items_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement { ContextMenu: { } menu }) return;
        menu.Items.Clear();
        var items = _vm.Edit.Items;
        if (items.Count == 0) { e.Handled = true; return; }
        bool single = items.Count == 1;

        MenuItem Item(string header, Action run, string? key = null, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, InputGestureText = key ?? "", IsEnabled = enabled };
            mi.Click += (_, _) => run();
            menu.Items.Add(mi);
            return mi;
        }

        Item(single ? "▶ Oynat" : $"▶ {items.Count} videoyu oynat", () => _vm.Play(_vm.Edit.First), "Enter");
        Item("Klasörde göster", () => _vm.ShowInFolderCommand.Execute(null), enabled: single);
        menu.Items.Add(new Separator());

        var rate = new MenuItem { Header = "Puan ver" };
        for (int i = 5; i >= 0; i--)
        {
            int s = i;
            var mi = new MenuItem
            {
                Header = s == 0 ? "Puanı kaldır" : new string('★', s) + new string('☆', 5 - s),
                InputGestureText = s.ToString(),
            };
            mi.Click += (_, _) => _vm.Rate(s);
            rate.Items.Add(mi);
        }
        menu.Items.Add(rate);
        Item("Yeniden adlandır…", Rename, "F2", single);
        Item(single ? "Klasörüne yerleştir…" : $"{items.Count} dosyayı klasörlerine yerleştir…",
            () => new OrganizeWindow(_vm, items.ToList(), "Seçili") { Owner = this }.ShowDialog());
        menu.Items.Add(new Separator());
        Item("Dosya yolunu kopyala", () => Clipboard.SetText(string.Join(Environment.NewLine, items.Select(m => m.Path))));
        Item("Windows özellikleri", () => Services.FileOps.ShowWindowsProperties(items[0].Path), enabled: single);
        menu.Items.Add(new Separator());
        if (_vm.ArchiveOpen) Item(single ? "Arşivden çıkar" : $"{items.Count} dosyayı arşivden çıkar", () => _vm.SetArchived(items.ToList(), false));
        else Item(single ? "Arşive kaldır" : $"{items.Count} dosyayı arşive kaldır", ArchiveSelected);
        Item(single ? "Sil (Geri Dönüşüm Kutusu'na)" : $"{items.Count} dosyayı sil (Geri Dönüşüm Kutusu'na)", DeleteSelected, "Del");
    }

    // ---------- archive ----------
    /// <summary>Puts the selection in the archive; the first time, the PIN is set first.</summary>
    private void ArchiveSelected()
    {
        var items = _vm.Edit.Items.ToList();
        if (items.Count == 0) return;
        if (!_vm.HasArchivePin)
        {
            if (PinWindow.Create(this) is not { } pin) return;
            _vm.SetArchivePin(pin);
        }
        _vm.SetArchived(items, true);
    }

    private void Archive_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.ArchiveOpen) { _vm.CloseArchive(); return; }
        if (!_vm.HasArchivePin)
        {
            if (PinWindow.Create(this) is not { } pin) return;
            _vm.SetArchivePin(pin);
        }
        else if (!PinWindow.Verify(this, _vm.CheckArchivePin)) return;
        _vm.OpenArchive();
    }

    /// <summary>Moves the selected files to the Recycle Bin without asking (they can be restored from there).</summary>
    private void DeleteSelected()
    {
        var items = _vm.Edit.Items.ToList();
        if (items.Count == 0) return;
        _ = _vm.DeleteAsync(items, new System.Windows.Interop.WindowInteropHelper(this).Handle);
    }

    private void Rename_Click(object sender, RoutedEventArgs e) => Rename();

    private void People_Click(object sender, RoutedEventArgs e)
    {
        new PeopleWindow(_vm, OpenSuggestion) { Owner = this }.ShowDialog();
    }

    /// <summary>The photo of a suggestion, in the faces window (it becomes the selection, so the panel shows it too).</summary>
    private void OpenSuggestion(PersonSuggestion s)
    {
        _vm.SetSelection(new[] { s.Item });
        OpenFaces(s.Item, Application.Current.Windows.OfType<TrainWindow>().FirstOrDefault() ?? Application.Current.Windows.OfType<PeopleWindow>().FirstOrDefault() ?? (Window)this, s.Box);
    }

    private void Faces_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Edit.Items.Count != 1 || _vm.Edit.First is not { IsPhoto: true } m) return;
        OpenFaces(m, this);
    }

    private void OpenFaces(MediaItem m, Window owner, FaceBox? asked = null)
    {
        // The people box as it is now (a name typed but not yet saved counts too).
        var people = EditModel.Split(_vm.Edit.Artist == EditModel.Mixed ? "" : _vm.Edit.Artist);
        var w = new FacesWindow(m, m.Faces, people, () => _vm.MatcherAsync(), _vm.AnswersFor(m), asked) { Owner = owner };
        if (w.ShowDialog() != true) return;
        _vm.SaveFaces(w.ResultPeople, w.ResultFaces, w.ResultPrints, w.ResultChecked);
        if (w.ResultIgnored.Count > 0)
            _vm.IgnoreFaces(w.ResultIgnored.Select(f => new PersonSuggestion(m, f.Box, "", 0, true, f.Print)).ToList(), compare: true);
    }

    /// <summary>Text boxes swallow the mouse wheel even when they have nothing to scroll; scroll the panel instead.</summary>
    private void Details_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer sv) return;
        sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta / 3.0);
        e.Handled = true;
    }

    private void Rename()
    {
        if (_vm.Edit.Items.Count != 1) return;
        new RenameWindow(_vm, _vm.Edit.Items[0]) { Owner = this }.ShowDialog();
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var c = VisualTreeHelper.GetChild(parent, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } found) return found;
        }
        return null;
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T)
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }
}
