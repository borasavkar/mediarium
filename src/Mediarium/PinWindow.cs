using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Mediarium.Services;

namespace Mediarium;

/// <summary>Asks for the archive PIN (dark, like the rest of the app): to open the archive, to set it the first time, or to change it.</summary>
public sealed class PinWindow : Window
{
    private enum Mode { Create, Verify, Change }

    private readonly Mode _mode;
    private readonly Func<string, bool>? _check;
    private readonly PasswordBox? _old;
    private readonly PasswordBox _pin, _again;
    private readonly TextBlock _error;
    private int _wrong;

    /// <summary>The new PIN (Create / Change).</summary>
    public string? NewPin { get; private set; }

    private PinWindow(Mode mode, Func<string, bool>? check)
    {
        _mode = mode;
        _check = check;
        Title = "Arşiv";
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Mediarium.ico"));
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["Panel"];
        Foreground = (Brush)Application.Current.Resources["Text"];
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var panel = new StackPanel { Margin = new Thickness(20) };
        var intro = mode switch
        {
            Mode.Create => "Arşivi açmak için bir PIN belirleyin (4–12 rakam). Arşive kaldırdığınız dosyalar listede, sayılarda ve aramada görünmez; " +
                           "yalnızca bu PIN ile \"Arşiv\" açıldığında görünür.\n\nPIN unutulursa sıfırlanamaz. Dosyalar silinmez, diskte yerinde durur; " +
                           "yalnızca uygulamada gizli kalır.",
            Mode.Change => "Önce şimdiki PIN'i, sonra yenisini iki kez yazın.",
            _ => "PIN:",
        };
        panel.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });

        if (mode == Mode.Change) _old = Box(panel, "Şimdiki PIN");
        _pin = Box(panel, mode == Mode.Verify ? null : "Yeni PIN");
        _again = mode == Mode.Verify ? new PasswordBox() : Box(panel, "Yeni PIN (tekrar)");

        _error = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0x8B, 0x82)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(_error);

        var ok = new Button
        {
            Content = mode == Mode.Verify ? "Aç" : "Kaydet", IsDefault = true, Margin = new Thickness(8, 0, 0, 0), MinWidth = 80,
            Style = (Style)Application.Current.Resources["AccentButton"],
        };
        ok.Click += Ok_Click;
        var cancel = new Button { Content = "Vazgeç", IsCancel = true, MinWidth = 80 };
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0), Children = { cancel, ok },
        });
        Content = panel;
        Loaded += (_, _) => (_old ?? _pin).Focus();
    }

    private static PasswordBox Box(Panel panel, string? label)
    {
        if (label != null)
            panel.Children.Add(new TextBlock { Text = label, Foreground = (Brush)Application.Current.Resources["Muted"], Margin = new Thickness(0, 4, 0, 3) });
        var box = new PasswordBox
        {
            Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x1B, 0x1E)),
            Foreground = (Brush)Application.Current.Resources["Text"],
            BorderBrush = (Brush)Application.Current.Resources["Line"],
            CaretBrush = (Brush)Application.Current.Resources["Text"],
            Padding = new Thickness(5, 4, 5, 4), FontSize = 16, MaxLength = 12,
        };
        panel.Children.Add(box);
        return box;
    }

    private async void Ok_Click(object sender, RoutedEventArgs e)
    {
        _error.Text = "";
        if (_mode == Mode.Verify)
        {
            if (_check!(_pin.Password)) { DialogResult = true; return; }
            _pin.Clear();
            _error.Text = "PIN yanlış.";
            // A short wait after each wrong try, longer after several (guessing gets slow).
            if (sender is Button b)
            {
                b.IsEnabled = false;
                await Task.Delay(Math.Min(++_wrong, 10) * 1000);
                b.IsEnabled = true;
            }
            _pin.Focus();
            return;
        }
        if (_mode == Mode.Change && !_check!(_old!.Password)) { _old.Clear(); _error.Text = "Şimdiki PIN yanlış."; _old.Focus(); return; }
        if (!PinHash.IsValid(_pin.Password)) { _error.Text = "PIN 4 ile 12 arasında rakam olmalı."; _pin.Focus(); return; }
        if (_pin.Password != _again.Password) { _again.Clear(); _error.Text = "İki PIN aynı değil."; _again.Focus(); return; }
        NewPin = _pin.Password;
        DialogResult = true;
    }

    /// <summary>The first PIN, or null if the user gave up.</summary>
    public static string? Create(Window owner)
    {
        var w = new PinWindow(Mode.Create, null) { Owner = owner };
        return w.ShowDialog() == true ? w.NewPin : null;
    }

    public static bool Verify(Window owner, Func<string, bool> check) =>
        new PinWindow(Mode.Verify, check) { Owner = owner }.ShowDialog() == true;

    /// <summary>The new PIN after the current one was given, or null.</summary>
    public static string? Change(Window owner, Func<string, bool> check)
    {
        var w = new PinWindow(Mode.Change, check) { Owner = owner };
        return w.ShowDialog() == true ? w.NewPin : null;
    }
}
