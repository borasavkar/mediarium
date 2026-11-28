using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Mediarium;

/// <summary>
/// iTunes-style rating: five stars, the unset ones shown faint. Hovering previews the rating
/// the click will give; clicking sets it; clicking the current rating again removes it.
/// Raises <see cref="RateRequestedEvent"/>; the window decides which videos it applies to.
/// </summary>
public sealed class StarRating : StackPanel
{
    private static readonly Brush Filled = (Brush)Application.Current.Resources["Star"];
    private static readonly Brush Preview = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xD7, 0x5E)));
    // Semi-transparent white: stays visible on the dark rows and on the blue selected rows/cards alike.
    private static readonly Brush Faint = Freeze(new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)));
    private int _hover; // 0 = not hovering

    public StarRating()
    {
        Orientation = Orientation.Horizontal;
        Background = Brushes.Transparent; // so the gaps between stars still receive the mouse
        Cursor = Cursors.Hand;
        ToolTip = "Puan vermek için bir yıldıza tıklayın";
        for (int i = 1; i <= 5; i++)
            Children.Add(new TextBlock { Text = "★", Padding = new Thickness(1, 0, 1, 0), Tag = i });
        MouseMove += (_, e) => SetHover(StarAt(e));
        MouseLeave += (_, _) => SetHover(0);
        MouseLeftButtonUp += (_, e) =>
        {
            var star = StarAt(e);
            if (star == 0) return;
            var value = star == Value ? 0 : star; // clicking the current rating removes it
            RaiseEvent(new RateRequestedEventArgs(RateRequestedEvent, this, value));
            e.Handled = true;
        };
        Paint();
    }

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(int), typeof(StarRating), new PropertyMetadata(0, (d, _) => ((StarRating)d).Paint()));

    public int Value
    {
        get => (int)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public static readonly DependencyProperty StarSizeProperty = DependencyProperty.Register(
        nameof(StarSize), typeof(double), typeof(StarRating), new PropertyMetadata(13.0, (d, _) => ((StarRating)d).Paint()));

    public double StarSize
    {
        get => (double)GetValue(StarSizeProperty);
        set => SetValue(StarSizeProperty, value);
    }

    public static readonly RoutedEvent RateRequestedEvent = EventManager.RegisterRoutedEvent(
        "RateRequested", RoutingStrategy.Bubble, typeof(EventHandler<RateRequestedEventArgs>), typeof(StarRating));

    private int StarAt(MouseEventArgs e)
    {
        // Pick the star under the mouse by x position, so gaps between stars count too.
        var x = e.GetPosition(this).X;
        double left = 0;
        foreach (TextBlock t in Children)
        {
            left += t.ActualWidth;
            if (x <= left) return (int)t.Tag;
        }
        return x > 0 ? 5 : 0;
    }

    private void SetHover(int star)
    {
        if (_hover == star) return;
        _hover = star;
        Paint();
    }

    private void Paint()
    {
        foreach (TextBlock t in Children)
        {
            var i = (int)t.Tag;
            t.FontSize = StarSize;
            t.Foreground = _hover > 0
                ? (i <= _hover ? Preview : Faint)  // what the click will give
                : (i <= Value ? Filled : Faint);   // the current rating
        }
    }

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }
}

public sealed class RateRequestedEventArgs : RoutedEventArgs
{
    public RateRequestedEventArgs(RoutedEvent e, object source, int value) : base(e, source) { Value = value; }
    public int Value { get; }
}
