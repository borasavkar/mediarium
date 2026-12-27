using System.Windows;
using Mediarium.Data;
using Mediarium.ViewModels;
using Microsoft.Win32;

namespace Mediarium;

public partial class SettingsWindow : Window
{
    private readonly MainViewModel _vm;

    public SettingsWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        DataPath.Text = LibraryDb.AppDataDir;
        VersionText.Text = $"{Services.Edition.Name} {App.Version}{Services.Edition.Home}";
        var ignored = new[] { (Models.MediaKind.Video, IgnoredVideo), (Models.MediaKind.Photo, IgnoredPhoto), (Models.MediaKind.Audio, IgnoredAudio) };
        foreach (var (kind, box) in ignored) box.Text = MainViewModel.IgnoredValuesText(kind);
        // The lists are applied when the window closes (not on every key press).
        Closing += (_, _) =>
        {
            foreach (var (kind, box) in ignored)
                if (box.Text != MainViewModel.IgnoredValuesText(kind)) _vm.SetIgnoredValues(kind, box.Text);
        };
    }

    private void Link_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch { }
        e.Handled = true;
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

    private void BrowseMusicPlayer_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Müzik çalar programını seçin", Filter = "Programlar (*.exe)|*.exe" };
        if (dlg.ShowDialog(this) == true) _vm.MusicPlayerPath = dlg.FileName;
    }

    private void ClearMusicPlayer_Click(object sender, RoutedEventArgs e) => _vm.MusicPlayerPath = "";

    private void AddVideoRoot_Click(object sender, RoutedEventArgs e) => MainWindow.AddFolder(this, _vm, Models.MediaKind.Video);
    private void AddPhotoRoot_Click(object sender, RoutedEventArgs e) => MainWindow.AddFolder(this, _vm, Models.MediaKind.Photo);
    private void AddMusicRoot_Click(object sender, RoutedEventArgs e) => MainWindow.AddFolder(this, _vm, Models.MediaKind.Audio);

    private void RemoveMusicRoot_Click(object sender, RoutedEventArgs e)
    {
        if (MusicRootsList.SelectedItem is string root) _vm.RemoveLibraryRoot(root, Models.MediaKind.Audio);
    }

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

    private void Complete_Click(object sender, RoutedEventArgs e) => _vm.ToggleComplete();

    private void ChangePin_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasArchivePin)
        {
            if (PinWindow.Create(this) is { } first) { _vm.SetArchivePin(first); if (sender is System.Windows.Controls.Button b0) b0.Content = "PIN belirlendi ✓"; }
            return;
        }
        if (PinWindow.Change(this, _vm.CheckArchivePin) is { } pin)
        {
            _vm.SetArchivePin(pin);
            if (sender is System.Windows.Controls.Button b) b.Content = "PIN değiştirildi ✓";
        }
    }
}
