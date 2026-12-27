using System.Windows;
using System.Windows.Controls;
using Mediarium.ViewModels;

namespace Mediarium;

/// <summary>Names that differ by a letter or two: the user clicks the right spelling, and the other one becomes it everywhere.</summary>
public partial class NamesWindow : Window
{
    private readonly MainViewModel _vm;
    private int _turn;

    public NamesWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        Loaded += async (_, _) => await FillAsync();
        Closed += (_, _) => _turn++;
    }

    private async Task FillAsync(string? said = null)
    {
        var turn = ++_turn;
        var pairs = await _vm.AlikeNamesAsync();
        if (turn != _turn) return;
        // The list keeps its place while the user works down it.
        var scroller = FindScroller(Pairs);
        var at = scroller?.VerticalOffset ?? 0;
        Pairs.ItemsSource = pairs;
        scroller?.ScrollToVerticalOffset(at);
        Empty.Text = pairs.Count == 0 ? "Birbirine yakın yazılmış ad kalmadı." : "";
        UndoButton.IsEnabled = _vm.NamesUndoText != null;
        UndoButton.ToolTip = _vm.NamesUndoText;
        Info.Text = (said != null ? said + " · " : "") + $"{pairs.Count:N0} çift";
    }

    private async void Right_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string right, DataContext: NamePair pair }) return;
        _vm.JoinNames(pair, right);
        await FillAsync(_vm.NamesUndoText);
    }

    private async void Apart_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not NamePair pair) return;
        _vm.KeepApart(pair);
        await FillAsync($"\"{pair.A}\" ve \"{pair.B}\" ayrı kalacak");
    }

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        var what = _vm.NamesUndoText;
        _vm.UndoNames();
        await FillAsync($"Geri alındı: {what}");
    }

    public static ScrollViewer? FindScroller(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if ((c as ScrollViewer ?? FindScroller(c)) is { } found) return found;
        }
        return null;
    }
}
