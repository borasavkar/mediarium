using System.Windows;
using System.Windows.Controls;

namespace Mediarium;

/// <summary>A small dark-themed Yes/No question (the Windows message box is light and looks out of place).</summary>
public sealed class ConfirmWindow : Window
{
    private ConfirmWindow(string title, string text, string yes, string? no)
    {
        Title = title;
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Mediarium.ico"));
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (System.Windows.Media.Brush)Application.Current.Resources["Panel"];
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 13;

        var yesButton = new Button { Content = yes, IsDefault = true, Margin = new Thickness(8, 0, 0, 0),
            Style = (Style)Application.Current.Resources["AccentButton"] };
        yesButton.Click += (_, _) => DialogResult = true;
        var noButton = new Button { Content = no, IsCancel = true, Visibility = no == null ? Visibility.Collapsed : Visibility.Visible };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 18, 0, 0), Children = { noButton, yesButton },
                },
            },
        };
    }

    /// <summary>Only tells something.</summary>
    public static void Tell(Window owner, string title, string text) => new ConfirmWindow(title, text, "Tamam", null) { Owner = owner }.ShowDialog();

    /// <summary>True when the user chose <paramref name="yes"/>.</summary>
    public static bool Ask(Window owner, string title, string text, string yes = "Evet", string no = "Vazgeç") =>
        new ConfirmWindow(title, text, yes, no) { Owner = owner }.ShowDialog() == true;
}
