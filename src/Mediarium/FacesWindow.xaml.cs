using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Mediarium.Models;
using Mediarium.Services;
using Shapes = System.Windows.Shapes;

namespace Mediarium;

/// <summary>
/// A photo shown large with its faces: the ones already named and the ones found in it.
/// Clicking a face asks for the person's name; dragging on the picture adds a face that was missed.
/// A face that looks like someone named on another photo gets that name as a suggestion; nothing is
/// named without the user's click. Nothing is written until "Kaydet"; then the caller saves the names
/// and boxes like any other edit, and keeps the named faces' prints for later suggestions.
/// </summary>
public partial class FacesWindow : Window
{
    private sealed class Face
    {
        public FaceBox Box = null!;
        public string Name = "";
        public float[]? Print;
        /// <summary>Who this unnamed face looks like (null: nobody known).</summary>
        public string? Guess;
        /// <summary>The user gave or confirmed the name here.</summary>
        public bool Checked;
        /// <summary>Found by the app (not drawn by the user): it would be found again, so removing it has to be remembered.</summary>
        public bool Found;
    }

    private readonly List<Face> _faces = new();
    private readonly List<string> _people;
    private readonly Func<Task<FaceMatcher>> _getMatcher;
    private FaceMatcher? _matcher;
    private readonly FaceBox? _asked;
    private readonly double _fullW, _fullH;
    private int _far; // faces in the background that are left out
    private readonly Func<FaceBox, float[], FaceMatcher, Func<string, bool>?> _answers;
    private readonly long _id;
    private readonly HashSet<string> _removed = new(TextFold.Names);
    private readonly string _path;
    private int _imgW, _imgH;
    private bool _searching = true;
    private Face? _editing;
    private Point? _dragFrom;
    private Shapes.Rectangle? _dragRect;

    /// <summary>After "Kaydet": everyone in the photo (the people list) and the named boxes.</summary>
    public List<string> ResultPeople { get; private set; } = new();
    public List<FaceBox> ResultFaces { get; private set; } = new();
    /// <summary>After "Kaydet": the prints made here, by the saved box (FaceBox.Serialize()).</summary>
    public Dictionary<string, float[]> ResultPrints { get; private set; } = new();

    /// <summary>After "Kaydet": the boxes whose name the user gave or confirmed here (FaceBox.Serialize()); they teach the recognition.</summary>
    public HashSet<string> ResultChecked { get; private set; } = new();
    /// <summary>Unnamed faces the user removed: not to be asked about again.</summary>
    public List<(FaceBox Box, float[] Print)> ResultIgnored { get; } = new();

    /// <param name="matcher">Knows the people named on other photos, for suggestions.</param>
    /// <param name="asked">The face this photo was opened for: it stands out from the others.</param>
    /// <param name="answers">What the user has said about this photo's faces before (see MainViewModel.AnswersFor).</param>
    public FacesWindow(MediaItem item, IReadOnlyList<FaceBox> faces, IReadOnlyList<string> people, Func<Task<FaceMatcher>> matcher,
        Func<FaceBox, float[], FaceMatcher, Func<string, bool>?> answers, FaceBox? asked = null)
    {
        InitializeComponent();
        _path = item.Path;
        Title = $"Yüzler — {item.FileName}";
        _people = people.ToList();
        _getMatcher = matcher;
        _answers = answers;
        _id = item.Id;
        _asked = asked;
        (_fullW, _fullH) = (item.Width, item.Height);
        foreach (var f in faces.Where(f => f.HasName)) _faces.Add(new Face { Box = f, Name = f.Name.Trim() });
        Suggest.SetField(NameBox, ViewModels.MainViewModel.PhotoPeople);
        Stage.SizeChanged += (_, _) => { Draw(); PlaceEditor(); };
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        StatusText.Text = "Resim yükleniyor…";
        try
        {
            var img = await Task.Run(() => PhotoImaging.Load(_path, 2400));
            Photo.Source = img;
            _imgW = img.PixelWidth;
            _imgH = img.PixelHeight;
        }
        catch (Exception ex)
        {
            StatusText.Text = "Resim açılamadı: " + ex.Message;
            return;
        }
        Draw();
        StatusText.Text = "Yüzler aranıyor…";
        var named = _faces.ToList();
        var matcher = _getMatcher();
        var scan = await FaceAi.ScanAsync(_path, named.Select(f => f.Box).ToList());
        _matcher = await matcher;
        for (int i = 0; i < named.Count && i < scan.Given.Count; i++) named[i].Print = scan.Given[i].Print;
        var far = FaceBox.FarAway(scan.Found.Select(f => f.Box), _fullW > 0 ? _fullW : _imgW, _fullH > 0 ? _fullH : _imgH);
        foreach (var f in scan.Found)
        {
            // A face already named here (by Mediarium or another program) is not offered again.
            if (_faces.Any(x => x.Box.Overlap(f.Box) > 0.3)) continue;
            if (far(f.Box) && !IsAsked(f.Box)) { _far++; continue; }
            _faces.Add(new Face { Box = f.Box, Print = f.Print, Found = true });
        }
        _searching = false;
        Guess();
        Draw();
        ShowStatus();
    }

    /// <summary>For every unnamed face: the known person it looks most like, if close enough.
    /// Someone already named in this photo is not suggested again (a person is in a photo once).</summary>
    private void Guess()
    {
        var taken = new HashSet<string>(_faces.Where(f => f.Name.Length > 0).Select(f => f.Name), TextFold.Names);
        var guesses = new List<(Face Face, string Name, double Score)>();
        foreach (var f in _faces)
        {
            f.Guess = null;
            if (f.Name.Length > 0 || f.Print == null) continue;
            if (_matcher == null || _answers(f.Box, f.Print, _matcher) is not { } no) continue; // ignored
            if (_matcher.Best(f.Print, _id, n => taken.Contains(n) || no(n)) is { } b) guesses.Add((f, b.Person.Name, b.Score));
        }
        // Two faces in one photo can't both be the same person: the closer one keeps the suggestion.
        foreach (var g in guesses.OrderByDescending(g => g.Score))
            if (!_faces.Any(f => TextFold.Same(f.Guess, g.Name)))
                g.Face.Guess = g.Name;
        var n = _faces.Count(f => f.Guess != null);
        AcceptAllButton.Content = $"Önerileri onayla ({n})";
        AcceptAllButton.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowStatus()
    {
        if (_searching) return;
        int named = _faces.Count(f => f.Name.Length > 0), open = _faces.Count - named, guessed = _faces.Count(f => f.Guess != null);
        var text = _faces.Count == 0
            ? "Bu fotoğrafta yüz bulunamadı. Yüzün üzerine fareyle kutu çizebilirsiniz."
            : $"{_faces.Count} yüz: {named} isimli, {open} isimsiz" + (guessed > 0 ? $", {guessed} öneri." : ".");
        var withoutBox = _people.Where(p => !_removed.Contains(p) &&
            !_faces.Any(f => TextFold.Same(f.Name, p))).ToList();
        if (withoutBox.Count > 0) text += $"  Kutusu olmayan kişiler: {string.Join(", ", withoutBox)}";
        if (_far > 0) text += $"  Arka plandaki {_far} küçük yüz gösterilmiyor; birine isim vermek için üzerine kutu çizin.";
        StatusText.Text = text;
    }

    private bool IsAsked(FaceBox b) => _asked != null && _asked.Overlap(b) > 0.5;

    private void Changed()
    {
        Guess();
        Draw();
        ShowStatus();
    }

    // ---------- drawing ----------
    /// <summary>Where the picture is drawn inside the stage (Stretch=Uniform, centred).</summary>
    private Rect ImageRect()
    {
        if (_imgW == 0 || _imgH == 0) return Rect.Empty;
        double sw = Stage.ActualWidth, sh = Stage.ActualHeight;
        var s = Math.Min(sw / _imgW, sh / _imgH);
        double w = _imgW * s, h = _imgH * s;
        return new Rect((sw - w) / 2, (sh - h) / 2, w, h);
    }

    private Rect ToScreen(FaceBox b)
    {
        var r = ImageRect();
        return new Rect(r.X + b.X * r.Width, r.Y + b.Y * r.Height, b.W * r.Width, b.H * r.Height);
    }

    private void Draw()
    {
        Boxes.Children.Clear();
        if (ImageRect().IsEmpty) return;
        var accent = (Brush)FindResource("Accent");
        var found = (Brush)FindResource("Star");
        foreach (var face in _faces)
        {
            var r = ToScreen(face.Box);
            var named = face.Name.Length > 0;
            var asked = IsAsked(face.Box);
            // The face the photo was opened for is easy to find: thick and bright, the others fainter.
            var opacity = _asked == null || asked || face == _editing ? 1 : 0.45;
            var rect = new Shapes.Rectangle
            {
                Width = Math.Max(4, r.Width), Height = Math.Max(4, r.Height),
                Stroke = named ? accent : found, StrokeThickness = asked ? 4 : face == _editing ? 3 : 2, Opacity = opacity,
                StrokeDashArray = named || asked ? null : new DoubleCollection { 4, 3 },
                Fill = Brushes.Transparent, Cursor = Cursors.Hand, Tag = face,
                ToolTip = named ? face.Name : face.Guess != null ? $"{face.Guess} olabilir — tıklayın" : "İsim vermek için tıklayın",
            };
            rect.MouseLeftButtonDown += Face_MouseDown;
            Canvas.SetLeft(rect, r.X);
            Canvas.SetTop(rect, r.Y);
            Boxes.Children.Add(rect);

            // Named faces and suggestions get a label; plain unnamed ones don't (in a crowd they would cover other faces).
            if (!named && face.Guess == null && !asked) continue;
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock
            {
                Text = (asked ? "➤ " : "") + (named ? face.Name : face.Guess != null ? face.Guess + "?" : "Bu yüz soruldu"), FontSize = asked ? 14 : 12, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = named ? Brushes.White : found, VerticalAlignment = VerticalAlignment.Center,
            });
            if (!named && face.Guess != null)
            {
                var ok = new Button
                {
                    Content = "✓", Tag = face, Margin = new Thickness(5, 0, 0, 0), Padding = new Thickness(5, 0, 5, 0),
                    FontSize = 11, MinWidth = 0, MinHeight = 0, ToolTip = $"Evet, bu {face.Guess}", Cursor = Cursors.Hand,
                };
                ok.Click += AcceptGuess_Click;
                content.Children.Add(ok);
            }
            var label = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x11, 0x12, 0x14)), CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 1, 3, 2), Cursor = Cursors.Hand, Tag = face, MaxWidth = Math.Max(150, r.Width * 2),
                Child = content, Opacity = opacity,
            };
            label.MouseLeftButtonDown += Face_MouseDown;
            Canvas.SetLeft(label, r.X);
            // Below the box; above it when the box touches the bottom.
            Canvas.SetTop(label, r.Bottom + 24 <= Stage.ActualHeight ? r.Bottom + 2 : Math.Max(0, r.Y - 24));
            Boxes.Children.Add(label);
        }
    }

    // ---------- naming ----------
    private void Face_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Face face) OpenEditor(face);
        e.Handled = true;
    }

    private void OpenEditor(Face face)
    {
        _editing = face;
        var ignore = face is { Found: true, Name: "" };
        DeleteButton.Content = ignore ? "Yok say" : "Kutuyu sil";
        DeleteButton.ToolTip = ignore ? "Bu yüz ve başka fotoğraflarda ona çok benzeyenler bir daha önerilmez (\"Kaydet\" deyince geçerli olur)" : null;
        NameBox.Text = face.Name.Length > 0 ? face.Name : face.Guess ?? "";
        Editor.Visibility = Visibility.Visible;
        Draw();
        PlaceEditor();
        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void CloseEditor()
    {
        _editing = null;
        Editor.Visibility = Visibility.Collapsed;
        Draw();
    }

    private void PlaceEditor()
    {
        if (_editing == null) return;
        Editor.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var r = ToScreen(_editing.Box);
        double w = Editor.DesiredSize.Width, h = Editor.DesiredSize.Height;
        var x = Math.Clamp(r.X, 0, Math.Max(0, Stage.ActualWidth - w));
        var y = r.Bottom + 30 + h <= Stage.ActualHeight ? r.Bottom + 30 : Math.Max(0, r.Y - h - 6);
        Canvas.SetLeft(Editor, x);
        Canvas.SetTop(Editor, y);
    }

    private bool HasOther(Face face, string name) =>
        _faces.Any(f => f != face && TextFold.Same(f.Name, name));

    /// <param name="check">The user looked at this very face: it teaches the recognition. Not for "accept all".</param>
    private void SetName(Face face, string name, bool check = true)
    {
        name = name.Replace(";", ",").Trim();
        var old = face.Name;
        if (old.Length > 0 && !TextFold.Same(old, name) && !HasOther(face, old))
            _removed.Add(old);
        // One person, one face per photo: the name moves to this face.
        if (name.Length > 0)
            foreach (var other in _faces.Where(f => f != face && TextFold.Same(f.Name, name)))
                other.Name = "";
        face.Name = name;
        face.Guess = null;
        face.Checked = check && name.Length > 0;
        if (name.Length > 0) _removed.Remove(name);
    }

    private void ApplyName()
    {
        if (_editing is not { } face) return;
        SetName(face, NameBox.Text);
        _editing = null;
        Editor.Visibility = Visibility.Collapsed;
        Changed();
    }

    private void ApplyName_Click(object sender, RoutedEventArgs e) => ApplyName();

    private void AcceptGuess_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Face { Guess: { } name } face) SetName(face, name);
        if (_editing != null) { _editing = null; Editor.Visibility = Visibility.Collapsed; }
        Changed();
        e.Handled = true;
    }

    private void AcceptAll_Click(object sender, RoutedEventArgs e)
    {
        if (_editing != null) { _editing = null; Editor.Visibility = Visibility.Collapsed; }
        foreach (var f in _faces.Where(f => f.Guess != null).ToList()) SetName(f, f.Guess!, check: false);
        Changed();
    }

    private void DeleteFace_Click(object sender, RoutedEventArgs e)
    {
        if (_editing is not { } face) return;
        if (face.Name.Length > 0 && !HasOther(face, face.Name)) _removed.Add(face.Name);
        if (face is { Found: true, Print: not null, Name: "" }) ResultIgnored.Add((face.Box, face.Print));
        _faces.Remove(face);
        _editing = null;
        Editor.Visibility = Visibility.Collapsed;
        Changed();
    }

    private void NameBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // The value list under the box handles its own Enter/Esc first (it marks them handled).
        if (e.Key == Key.Enter) { ApplyName(); e.Handled = true; }
        else if (e.Key == Key.Escape) { CloseEditor(); e.Handled = true; }
    }

    // ---------- drawing a face that was missed ----------
    private void Boxes_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource != Boxes) return; // a box or label handles its own click
        if (_editing != null) { CloseEditor(); return; }
        var p = e.GetPosition(Boxes);
        if (!ImageRect().Contains(p)) return;
        _dragFrom = p;
        _dragRect = new Shapes.Rectangle
        {
            Stroke = (Brush)FindResource("Accent"), StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 2, 2 },
            IsHitTestVisible = false,
        };
        Boxes.Children.Add(_dragRect);
        Boxes.CaptureMouse();
        e.Handled = true;
    }

    private void Boxes_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragFrom is not { } a || _dragRect == null) return;
        var r = ToImage(new Rect(a, e.GetPosition(Boxes)));
        Canvas.SetLeft(_dragRect, r.X);
        Canvas.SetTop(_dragRect, r.Y);
        _dragRect.Width = r.Width;
        _dragRect.Height = r.Height;
    }

    private async void Boxes_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragFrom is not { } a) return;
        Boxes.ReleaseMouseCapture();
        _dragFrom = null;
        var r = ToImage(new Rect(a, e.GetPosition(Boxes)));
        var img = ImageRect();
        _dragRect = null;
        // A click or a tiny drag is not a face.
        if (r.Width < 8 || r.Height < 8) { Draw(); return; }
        var box = FaceBox.Clamp("", (r.X - img.X) / img.Width, (r.Y - img.Y) / img.Height, r.Width / img.Width, r.Height / img.Height);
        if (box == null) { Draw(); return; }
        var face = new Face { Box = box };
        _faces.Add(face);
        OpenEditor(face);
        ShowStatus();
        // Who it looks like, once its print is ready; offered in the empty name box.
        var scan = await FaceAi.ScanAsync(_path, new[] { box }, find: false);
        if (!_faces.Contains(face)) return;
        face.Print = scan.Given.FirstOrDefault()?.Print;
        Guess();
        if (_editing == face && NameBox.Text.Length == 0 && face.Guess != null)
        {
            NameBox.Text = face.Guess;
            NameBox.SelectAll();
        }
        Draw();
        ShowStatus();
    }

    private Rect ToImage(Rect r)
    {
        var img = ImageRect();
        r.Intersect(img);
        return r.IsEmpty ? new Rect(img.X, img.Y, 0, 0) : r;
    }

    // ---------- result ----------
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_editing != null) ApplyName(); // a name typed but not confirmed still counts
        var named = _faces.Where(f => f.Name.Length > 0).ToList();
        ResultFaces = named.Select(f => f.Box with { Name = f.Name }).ToList();
        ResultChecked = named.Where(f => f.Checked).Select(f => (f.Box with { Name = f.Name }).Serialize()).ToHashSet();
        ResultPrints = named.Where(f => f.Print != null)
            .ToDictionary(f => (f.Box with { Name = f.Name }).Serialize(), f => f.Print!);
        var people = _people.Where(p => !_removed.Contains(p)).ToList();
        foreach (var f in named)
        {
            // Already in the list, perhaps in another spelling: the one on the face counts.
            var at = people.FindIndex(p => TextFold.Same(p, f.Name));
            if (at < 0) people.Add(f.Name); else people[at] = f.Name;
        }
        ResultPeople = people;
        DialogResult = true;
    }
}
