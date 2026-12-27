using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Mediarium.ViewModels;

namespace Mediarium;

/// <summary>
/// A list under an edit box with the values already used in the library for that field.
/// While typing, it shows the values that match what is being typed (the part after the last ';')
/// and picking one replaces that part; anything else can still be typed freely.
/// The ▾ button opens the whole list: clicking a value adds it to the box, or removes it if it is there.
/// </summary>
public static class Suggest
{
    /// <summary>Set by the main window: the values used so far for a field ("artist", "tag"…).</summary>
    public static Func<string, IReadOnlyList<string>>? Provider { get; set; }

    /// <summary>More values for a field, offered only while typing (a long ready-made list, such as place names).</summary>
    public static Func<string, IReadOnlyList<string>>? MoreProvider { get; set; }

    public static readonly DependencyProperty FieldProperty = DependencyProperty.RegisterAttached(
        "Field", typeof(string), typeof(Suggest), new PropertyMetadata(null, OnFieldChanged));
    public static string? GetField(DependencyObject d) => (string?)d.GetValue(FieldProperty);
    public static void SetField(DependencyObject d, string? value) => d.SetValue(FieldProperty, value);

    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached("State", typeof(State), typeof(Suggest));

    private static void OnFieldChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBox tb && e.NewValue != null && tb.GetValue(StateProperty) == null)
            tb.SetValue(StateProperty, new State(tb));
    }

    /// <summary>The ▾ button: opens (or closes) the whole list.</summary>
    public static void ToggleAll(TextBox tb)
    {
        if (tb.GetValue(StateProperty) is not State s) return;
        tb.Focus();
        s.ToggleAll();
    }

    private sealed class State
    {
        private readonly TextBox _tb;
        private readonly Popup _popup;
        private readonly Border _border;
        private readonly ListBox _list;
        private IReadOnlyList<string> _values = Array.Empty<string>();
        private IReadOnlyList<string>? _more;
        private bool _allMode, _changing;

        public State(TextBox tb)
        {
            _tb = tb;
            _list = new ListBox
            {
                MaxHeight = 280, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = (Brush)tb.FindResource("Text"),
                ItemContainerStyle = (Style)tb.FindResource("SuggestItem"),
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            // Handle the press before the list takes the keyboard away from the box.
            _list.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (ItemsControl.ContainerFromElement(_list, (DependencyObject)e.OriginalSource) is ListBoxItem { Tag: string v })
                {
                    Pick(v);
                    e.Handled = true;
                }
            };
            _border = new Border
            {
                Child = _list, Background = (Brush)tb.FindResource("Card"), BorderBrush = (Brush)tb.FindResource("Line"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(3),
            };
            _popup = new Popup
            {
                Child = _border, PlacementTarget = tb, Placement = PlacementMode.Bottom, VerticalOffset = 2,
                AllowsTransparency = true, StaysOpen = true,
            };

            tb.GotKeyboardFocus += (_, _) => _values = Provider?.Invoke(GetField(tb) ?? "") ?? Array.Empty<string>();
            tb.TextChanged += (_, _) =>
            {
                if (_changing || !tb.IsKeyboardFocused) return;
                if (_allMode) Fill(); else ShowMatches();
            };
            tb.PreviewKeyDown += OnKey;
            tb.LostKeyboardFocus += (_, _) => Close();
            tb.IsVisibleChanged += (_, _) => { if (!tb.IsVisible) Close(); };
        }

        public void ToggleAll()
        {
            if (_popup.IsOpen && _allMode) { Close(); return; }
            _values = Provider?.Invoke(GetField(_tb) ?? "") ?? Array.Empty<string>();
            _allMode = true;
            Fill();
        }

        private void Close()
        {
            _popup.IsOpen = false;
            _allMode = false;
        }

        // ---------- what is in the box ----------
        private bool IsMixed => _tb.Text.Trim() == EditModel.Mixed;

        private List<string> BoxValues() => IsMixed ? new() : EditModel.Split(_tb.Text);

        /// <summary>Start and end of the value the caret is in ("a; b|c; d" → "bc").</summary>
        private (int Start, int End) CurrentPart()
        {
            var t = _tb.Text;
            var caret = Math.Clamp(_tb.CaretIndex, 0, t.Length);
            var start = caret == 0 ? 0 : t.LastIndexOf(';', caret - 1) + 1;
            var end = t.IndexOf(';', caret);
            return (start, end < 0 ? t.Length : end);
        }

        // ---------- filling the list ----------
        private void ShowMatches()
        {
            var (s, e) = CurrentPart();
            var typed = IsMixed ? "" : _tb.Text[s..e].Trim();
            if (typed.Length == 0) { Close(); return; }
            _more ??= MoreProvider?.Invoke(GetField(_tb) ?? "") ?? Array.Empty<string>();
            var others = new HashSet<string>(BoxValues(), StringComparer.CurrentCultureIgnoreCase);
            others.Remove(typed);
            var cmp = CultureInfo.CurrentCulture.CompareInfo;
            var pool = _values.Concat(_more.Except(_values, StringComparer.CurrentCultureIgnoreCase)).Where(v => !others.Contains(v)).ToList();
            var matches = pool.Where(v => cmp.IsPrefix(v, typed, CompareOptions.IgnoreCase))
                .Concat(pool.Where(v => !cmp.IsPrefix(v, typed, CompareOptions.IgnoreCase) && cmp.IndexOf(v, typed, CompareOptions.IgnoreCase) >= 0))
                .Take(200).ToList();
            // Names spelled a letter or two differently ("Ada Star" typed, "Ada Starr" in the library).
            var key = Services.NameLikeness.Key(typed);
            var close = matches.Count >= 200 ? new HashSet<string>() : _values.Where(v => !others.Contains(v) && !matches.Contains(v) && Services.NameLikeness.StartsLike(Services.NameLikeness.Key(v), key)).Take(20).ToHashSet();
            matches.AddRange(close);
            // Nothing to offer, or the only match is exactly what was typed.
            if (matches.Count == 0 || (matches.Count == 1 && string.Equals(matches[0], typed, StringComparison.CurrentCultureIgnoreCase)))
            {
                Close();
                return;
            }
            Show(matches, inBox: null, close);
        }

        private void Fill()
        {
            if (_values.Count == 0) { Close(); return; }
            Show(_values, new HashSet<string>(BoxValues(), StringComparer.CurrentCultureIgnoreCase));
        }

        private void Show(IReadOnlyList<string> values, HashSet<string>? inBox, HashSet<string>? close = null)
        {
            var keep = (_list.SelectedItem as ListBoxItem)?.Tag as string;
            _list.Items.Clear();
            foreach (var v in values)
            {
                var row = new DockPanel();
                if (inBox != null)
                {
                    var mark = new TextBlock { Text = inBox.Contains(v) ? "✓" : "", Width = 18, Foreground = (Brush)_tb.FindResource("Accent"), FontWeight = FontWeights.Bold };
                    DockPanel.SetDock(mark, Dock.Left);
                    row.Children.Add(mark);
                }
                if (close?.Contains(v) == true)
                {
                    var note = new TextBlock { Text = "yakın yazılış", FontSize = 11, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)_tb.FindResource("Muted") };
                    DockPanel.SetDock(note, Dock.Right);
                    row.Children.Add(note);
                }
                row.Children.Add(new TextBlock { Text = v, TextTrimming = TextTrimming.CharacterEllipsis });
                var item = new ListBoxItem { Content = row, Tag = v };
                _list.Items.Add(item);
                if (keep != null && v == keep) _list.SelectedItem = item;
            }
            _border.MinWidth = _tb.ActualWidth;
            _border.MaxWidth = Math.Max(_tb.ActualWidth, 360);
            _popup.IsOpen = true;
        }

        // ---------- choosing ----------
        private void Pick(string value)
        {
            _changing = true;
            try
            {
                if (_allMode)
                {
                    // Whole list: add the value, or take it out if it is already in the box.
                    var list = BoxValues();
                    var at = list.FindIndex(v => string.Equals(v, value, StringComparison.CurrentCultureIgnoreCase));
                    if (at >= 0) list.RemoveAt(at); else list.Add(value);
                    _tb.Text = string.Join("; ", list);
                    _tb.CaretIndex = _tb.Text.Length;
                    Fill();
                }
                else
                {
                    // While typing: the value replaces what is being typed.
                    var t = _tb.Text;
                    var (s, e) = IsMixed ? (0, t.Length) : CurrentPart();
                    var before = t[..s];
                    var after = t[e..];
                    var lead = s > 0 ? " " : "";
                    _tb.Text = before + lead + value + after;
                    _tb.CaretIndex = before.Length + lead.Length + value.Length;
                    Close();
                }
            }
            finally { _changing = false; }
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.F4 || (key == Key.Down && Keyboard.Modifiers == ModifierKeys.Alt))
            {
                ToggleAll();
                e.Handled = true;
                return;
            }
            if (!_popup.IsOpen) return;
            switch (key)
            {
                case Key.Down:
                case Key.Up:
                    var n = _list.Items.Count;
                    if (n == 0) break;
                    var i = _list.SelectedIndex + (key == Key.Down ? 1 : -1);
                    _list.SelectedIndex = Math.Clamp(i, 0, n - 1);
                    _list.ScrollIntoView(_list.SelectedItem);
                    e.Handled = true;
                    break;
                case Key.Enter:
                case Key.Tab when !_allMode && _list.SelectedItem != null:
                    if (_list.SelectedItem is ListBoxItem { Tag: string v }) { Pick(v); e.Handled = true; }
                    else if (key == Key.Enter) { Close(); e.Handled = true; }
                    break;
                case Key.Escape:
                    Close();
                    e.Handled = true;
                    break;
            }
        }
    }
}
