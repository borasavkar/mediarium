using System.Windows;
using System.Windows.Controls;

namespace Mediarium;

/// <summary>
/// The toolbar's layout: groups flow left to right and go on to a new line when the window is too narrow, so no button
/// is ever cut off. Groups marked <see cref="RightProperty"/> sit at the right end of whatever line they land on.
/// </summary>
public sealed class ToolbarPanel : Panel
{
    public static readonly DependencyProperty RightProperty = DependencyProperty.RegisterAttached(
        "Right", typeof(bool), typeof(ToolbarPanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public static bool GetRight(UIElement e) => (bool)e.GetValue(RightProperty);
    public static void SetRight(UIElement e, bool v) => e.SetValue(RightProperty, v);

    /// <summary>Takes the room left over on its line (up to its MaxWidth); it needs only its MinWidth to fit on a line.</summary>
    public static readonly DependencyProperty FillProperty = DependencyProperty.RegisterAttached(
        "Fill", typeof(bool), typeof(ToolbarPanel), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentArrange));

    public static bool GetFill(UIElement e) => (bool)e.GetValue(FillProperty);
    public static void SetFill(UIElement e, bool v) => e.SetValue(FillProperty, v);

    /// <summary>Room between two lines.</summary>
    public double LineGap { get; set; } = 6;

    private List<List<UIElement>> Lines(double width)
    {
        var lines = new List<List<UIElement>> { new() };
        double x = 0;
        foreach (UIElement c in InternalChildren)
        {
            if (c.Visibility == Visibility.Collapsed) continue;
            var w = c.DesiredSize.Width;
            if (x > 0 && x + w > width) { lines.Add(new()); x = 0; }
            lines[^1].Add(c);
            x += w;
        }
        return lines;
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement c in InternalChildren) c.Measure(new Size(available.Width, double.PositiveInfinity));
        var lines = Lines(available.Width);
        double width = 0, height = 0;
        foreach (var line in lines)
        {
            width = Math.Max(width, line.Sum(c => c.DesiredSize.Width));
            height += (line.Count == 0 ? 0 : line.Max(c => c.DesiredSize.Height));
        }
        height += LineGap * Math.Max(0, lines.Count(l => l.Count > 0) - 1);
        return new Size(double.IsInfinity(available.Width) ? width : Math.Min(width, available.Width), height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0;
        var first = true;
        foreach (var line in Lines(final.Width))
        {
            if (line.Count == 0) continue;
            var h = line.Max(c => c.DesiredSize.Height);
            var lefts = line.Where(c => !GetRight(c)).ToList();
            var rights = line.Where(GetRight).ToList();

            // A group that starts a new line doesn't keep the gap it has after the group before it.
            double x = !first && lefts.Count > 0 && lefts[0] == line[0] && line[0] is FrameworkElement fe0 ? -fe0.Margin.Left : 0;
            first = false;

            // What is left on the line goes to the stretching element (the search box), up to its MaxWidth.
            double grow = 0;
            var fill = lefts.FirstOrDefault(GetFill) as FrameworkElement;
            if (fill != null)
            {
                var room = final.Width - x - line.Sum(c => c.DesiredSize.Width);
                var most = fill.MaxWidth - (fill.DesiredSize.Width - fill.Margin.Left - fill.Margin.Right);
                grow = Math.Max(0, Math.Min(room, most));
            }

            foreach (var c in lefts)
            {
                var w = c.DesiredSize.Width + (c == fill ? grow : 0);
                c.Arrange(new Rect(x, y + (h - c.DesiredSize.Height) / 2, w, c.DesiredSize.Height));
                x += w;
            }
            double rx = Math.Max(x, final.Width - rights.Sum(c => c.DesiredSize.Width));
            foreach (var c in rights)
            {
                c.Arrange(new Rect(rx, y + (h - c.DesiredSize.Height) / 2, c.DesiredSize.Width, c.DesiredSize.Height));
                rx += c.DesiredSize.Width;
            }
            y += h + LineGap;
        }
        return final;
    }
}
