using System.Windows;
using Mediarium.Models;
using Mediarium.ViewModels;

namespace Mediarium;

public partial class RenameWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly MediaItem _item;
    private bool _busy;

    public RenameWindow(MainViewModel vm, MediaItem item)
    {
        InitializeComponent();
        _vm = vm;
        _item = item;
        NameBox.Text = Path.GetFileNameWithoutExtension(item.FileName);
        Ext.Text = Path.GetExtension(item.FileName);
        Loaded += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
        // While the file is being renamed the window stays open, so the result is never lost.
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
    }

    private async void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        OkButton.IsEnabled = CancelButton.IsEnabled = NameBox.IsEnabled = false;
        OkButton.Content = "Değiştiriliyor…";
        Error.Visibility = Visibility.Collapsed;
        string? error;
        try { error = await _vm.RenameAsync(_item, NameBox.Text); }
        finally
        {
            _busy = false;
            OkButton.IsEnabled = CancelButton.IsEnabled = NameBox.IsEnabled = true;
            OkButton.Content = "Adı değiştir";
        }
        if (error == null)
        {
            if (IsVisible) DialogResult = true;
            return;
        }
        Error.Text = error;
        Error.Visibility = Visibility.Visible;
    }
}
