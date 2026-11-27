using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mediarium.Models;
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
        DataContext = _vm;
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.Items) or nameof(MainViewModel.IsGridView)) SwapItems();
        };
        Loaded += async (_, _) =>
        {
            await _vm.LoadAsync();
            var args = Environment.GetCommandLineArgs();
            var i = Array.IndexOf(args, "--library");
            if (i > 0 && i + 1 < args.Length && Directory.Exists(args[i + 1]))
            {
                _vm.LibraryRoot = args[i + 1];
                await _vm.ScanAsync();
            }
            else if (string.IsNullOrEmpty(_vm.LibraryRoot)) ChooseLibrary_Click(this, new RoutedEventArgs());
        };
        Closed += (_, _) => _vm.Dispose();
    }

    // ---------- toolbar ----------
    private void ChooseLibrary_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Video klasörünü seçin" };
        if (Directory.Exists(_vm.LibraryRoot)) dlg.InitialDirectory = _vm.LibraryRoot;
        if (dlg.ShowDialog(this) != true) return;
        _vm.LibraryRoot = dlg.FolderName;
        _ = _vm.ScanAsync();
    }

    private void GridView_Click(object sender, RoutedEventArgs e) => _vm.IsGridView = true;
    private void ListView_Click(object sender, RoutedEventArgs e) => _vm.IsGridView = false;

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
        if (entry == null || !_vm.CurrentDimension.IsFolder || FolderRoles.IsRatingFolder(entry.Name))
        {
            e.Handled = true;
            return;
        }
        menu.Items.Add(new MenuItem { Header = $"\"{entry.Name}\" klasörü ne anlama geliyor?", IsEnabled = false });
        menu.Items.Add(new Separator());
        foreach (var role in new[] { FolderRole.Artist, FolderRole.Genre, FolderRole.Group, FolderRole.Tag, FolderRole.Ignore, FolderRole.Auto })
        {
            var item = new MenuItem { Header = Capitalize(MainViewModel.RoleName(role)) };
            item.Click += (_, _) => _vm.SetRole(entry.Name, role);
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
        _swapping = true;
        try
        {
            ItemsGrid.ItemsSource = _vm.IsGridView ? _vm.Items : null;
            ItemsList.ItemsSource = _vm.IsGridView ? null : _vm.Items;
            if (keep.Count == 0) return;
            var present = new HashSet<MediaItem>(_vm.Items);
            var still = keep.Where(present.Contains).ToList();
            if (_vm.IsGridView) { foreach (var m in still) ItemsGrid.SelectedItems.Add(m); }
            else { foreach (var m in still) ItemsList.SelectedItems.Add(m); }
            if (still.Count > 0)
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
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T)
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }
}
