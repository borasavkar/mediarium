using System.Windows;
using Mediarium.Data;
using Mediarium.ViewModels;
using Microsoft.Win32;

namespace Mediarium;

public partial class SettingsWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly string _ignoredAtStart;

    public SettingsWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        DataPath.Text = LibraryDb.AppDataDir;
        VersionText.Text = $"Mediarium {App.Version} · github.com/borasavkar/mediarium";
        IgnoredBox.Text = _ignoredAtStart = vm.IgnoredValuesText;
        // The list is applied when the window closes (not on every key press).
        Closing += (_, _) =>
        {
            if (IgnoredBox.Text != _ignoredAtStart) _vm.IgnoredValuesText = IgnoredBox.Text;
        };
    }

    private void BrowsePlayer_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Oynatıcı programı seçin", Filter = "Programlar (*.exe)|*.exe" };
        if (dlg.ShowDialog(this) == true) _vm.PlayerPath = dlg.FileName;
    }

    private void ClearPlayer_Click(object sender, RoutedEventArgs e) => _vm.PlayerPath = "";

    private void BrowseFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "ffmpeg.exe ve ffprobe.exe bulunan klasörü seçin" };
        if (dlg.ShowDialog(this) == true) _vm.SetFfmpegFolder(dlg.FolderName);
    }
}
