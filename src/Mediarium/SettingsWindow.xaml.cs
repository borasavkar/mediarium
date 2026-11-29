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

    private void BrowseViewer_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Fotoğraf görüntüleyiciyi seçin", Filter = "Programlar (*.exe)|*.exe" };
        if (dlg.ShowDialog(this) == true) _vm.PhotoViewerPath = dlg.FileName;
    }

    private void ClearViewer_Click(object sender, RoutedEventArgs e) => _vm.PhotoViewerPath = "";

    private void AddVideoRoot_Click(object sender, RoutedEventArgs e) => MainWindow.AddFolder(this, _vm, Models.MediaKind.Video);
    private void AddPhotoRoot_Click(object sender, RoutedEventArgs e) => MainWindow.AddFolder(this, _vm, Models.MediaKind.Photo);

    private void RemoveVideoRoot_Click(object sender, RoutedEventArgs e)
    {
        if (VideoRootsList.SelectedItem is string root) _vm.RemoveLibraryRoot(root, Models.MediaKind.Video);
    }

    private void RemovePhotoRoot_Click(object sender, RoutedEventArgs e)
    {
        if (PhotoRootsList.SelectedItem is string root) _vm.RemoveLibraryRoot(root, Models.MediaKind.Photo);
    }

    private void BrowseFfmpeg_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "ffmpeg.exe ve ffprobe.exe bulunan klasörü seçin" };
        if (dlg.ShowDialog(this) == true) _vm.SetFfmpegFolder(dlg.FolderName);
    }
}
