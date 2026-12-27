using Mediarium.Models;

namespace Mediarium.ViewModels;

/// <summary>
/// Right-hand panel. Works for one or many selected items; with many, only the
/// fields the user actually changes are written to every item.
/// </summary>
/// <summary>One value of a field shown as "(çeşitli)", and in how many of the selected files it is.</summary>
public sealed record MixedValue(string Value, int Count, int Total, bool IsEmpty = false)
{
    public string CountText => Count == Total ? "hepsinde" : $"{Count:N0} / {Total:N0}";
}

public sealed class EditModel : Observable
{
    public const string Mixed = "(çeşitli)";
    private List<MediaItem> _items = new();
    private readonly Dictionary<string, string> _original = new();

    public IReadOnlyList<MediaItem> Items => _items;
    public bool HasItems => _items.Count > 0;
    public bool IsSingle => _items.Count == 1;
    public MediaItem? First => _items.FirstOrDefault();
    public string Caption => _items.Count switch
    {
        0 => "Seçili öğe yok",
        1 => _items[0].FileName,
        var n => $"{n:N0} öğe seçili · {MediaItem.SizeOf(_items.Sum(m => m.Size))}",
    };

    private string _title = "", _artist = "", _genre = "", _group = "", _album = "", _tags = "", _year = "", _place = "";
    public string Title { get => _title; set => Set(ref _title, value); }
    public string Artist { get => _artist; set => Set(ref _artist, value); }
    public string Genre { get => _genre; set => Set(ref _genre, value); }
    public string Group { get => _group; set => Set(ref _group, value); }
    public string Album { get => _album; set => Set(ref _album, value); }
    public string Tags { get => _tags; set => Set(ref _tags, value); }
    /// <summary>Where the photos were taken; the box is there only when every selected file is a photo.</summary>
    public string Place { get => _place; set => Set(ref _place, value); }
    public bool OnlyPhotos => _items.Count > 0 && _items.All(m => m.IsPhoto);
    /// <summary>Four digits, or empty for "no year".</summary>
    public string Year { get => _year; set => Set(ref _year, value); }

    /// <summary>Set by Apply when the typed year is not a year (that change is not saved).</summary>
    public string? YearError { get; private set; }

    // ---------- faces (one photo; set by the faces window) ----------
    private string _faces = "";
    /// <summary>Named face boxes of the selected photo, as chosen in the faces window (saved with the next Apply).</summary>
    public void SetFaces(IEnumerable<FaceBox> faces) => _faces = FacesKey(faces);
    private static string FacesKey(IEnumerable<FaceBox> faces) => string.Join('\n', faces.Select(f => f.Serialize()));

    // ---------- big preview (photos) and cover picture (videos) ----------
    private System.Windows.Media.Imaging.BitmapSource? _preview, _cover;
    /// <summary>A sharper, larger picture of the selected photo (the grid thumbnail is small).</summary>
    public System.Windows.Media.Imaging.BitmapSource? Preview { get => _preview; private set => Set(ref _preview, value); }
    /// <summary>The cover picture (front.jpg…) of the selected video's folder, if there is one.</summary>
    public System.Windows.Media.Imaging.BitmapSource? Cover { get => _cover; private set => Set(ref _cover, value); }
    private int _loadId;

    private void LoadPictures()
    {
        var id = ++_loadId;
        Preview = null; Cover = null;
        if (_items.Count != 1) return;
        var m = _items[0];
        // Songs: the album cover is already the big picture (the thumbnail), no second copy.
        var path = m.IsPhoto ? m.Path : m.IsAudio ? null : m.CoverPath;
        if (path == null) return;
        var ui = System.Windows.Application.Current.Dispatcher;
        Task.Run(() =>
        {
            try
            {
                var img = Mediarium.Services.PhotoImaging.Load(path, m.IsPhoto ? 1100 : 500);
                ui.BeginInvoke(() =>
                {
                    if (id != _loadId) return; // selection changed meanwhile
                    if (m.IsPhoto) Preview = img; else Cover = img;
                });
            }
            catch { /* unreadable picture: keep the thumbnail */ }
        });
    }

    public void Load(IEnumerable<MediaItem> items)
    {
        _items = items.ToList();
        LoadPictures();
        _original.Clear();
        _title = Common(m => m.Title);
        _artist = Common(m => Join(m.Get(Fields.Artist)));
        _genre = Common(m => Join(m.Get(Fields.Genre)));
        _group = Common(m => Join(m.Get(Fields.Group)));
        _album = Common(m => Join(m.Get(Fields.Album)));
        _tags = Common(m => Join(m.Get(Fields.Tag)));
        _year = Common(m => m.YearText);
        _place = OnlyPhotos ? Common(m => Join(m.Get(Fields.Place))) : "";
        _faces = _items.Count == 1 ? FacesKey(_items[0].Faces) : "";
        ArtistValues = MixedValues(Fields.Artist, _artist);
        GenreValues = MixedValues(Fields.Genre, _genre);
        GroupValues = MixedValues(Fields.Group, _group);
        AlbumValues = MixedValues(Fields.Album, _album);
        TagValues = MixedValues(Fields.Tag, _tags);
        PlaceValues = MixedValues(Fields.Place, _place);
        _original["title"] = _title; _original[Fields.Artist] = _artist; _original[Fields.Genre] = _genre;
        _original[Fields.Group] = _group; _original[Fields.Album] = _album; _original[Fields.Tag] = _tags;
        _original[Fields.Year] = _year; _original[Fields.Place] = _place;
        _original[Fields.Faces] = _faces;
        foreach (var n in new[] { nameof(Title), nameof(Artist), nameof(Genre), nameof(Group), nameof(Album), nameof(Tags), nameof(Year), nameof(Place), nameof(OnlyPhotos),
                     nameof(HasItems), nameof(IsSingle), nameof(First), nameof(Caption),
                     nameof(ArtistValues), nameof(GenreValues), nameof(GroupValues), nameof(AlbumValues), nameof(TagValues), nameof(PlaceValues) })
            Notify(n);
    }

    public bool IsDirty =>
        _original.Count > 0 && (_title != _original["title"] || _artist != _original[Fields.Artist] ||
        _genre != _original[Fields.Genre] || _group != _original[Fields.Group] || _album != _original[Fields.Album] || _tags != _original[Fields.Tag] ||
        _year != _original[Fields.Year] || _place != _original[Fields.Place] || _faces != _original[Fields.Faces]);

    /// <summary>Writes changed fields into the items. Returns true if anything changed.</summary>
    public bool Apply()
    {
        if (!IsDirty) return false;
        YearError = null;
        var year = _year.Trim();
        var yearChanged = _year != _original[Fields.Year] && _year != Mixed;
        if (yearChanged && year.Length > 0 && !(year.Length == 4 && int.TryParse(year, out var y) && y > 0))
        {
            YearError = $"\"{year}\" bir yıl değil (dört haneli olmalı, örneğin 2024); yıl kaydedilmedi.";
            yearChanged = false;
        }
        var facesChanged = _items.Count == 1 && _faces != _original[Fields.Faces];
        foreach (var m in _items)
        {
            if (_title != _original["title"] && _title != Mixed)
                m.Title = _items.Count == 1 || _title.Length > 0 ? _title : "";
            ApplyField(m, Fields.Artist, _artist);
            ApplyField(m, Fields.Genre, _genre);
            ApplyField(m, Fields.Group, _group);
            ApplyField(m, Fields.Album, _album);
            ApplyField(m, Fields.Tag, _tags);
            if (m.IsPhoto) ApplyField(m, Fields.Place, _place);
            if (yearChanged)
            {
                m.UserFields.Add(Fields.Year);
                m.UserValues[Fields.Year] = year.Length > 0 ? new() { year } : new();
            }
            if (facesChanged)
            {
                m.UserFields.Add(Fields.Faces);
                m.UserValues[Fields.Faces] = _faces.Length > 0 ? _faces.Split('\n').ToList() : new();
            }
            // A face keeps its box only while its person is still in the photo's people list.
            if (m.IsPhoto && m.Faces.Count > 0)
            {
                var people = m.Get(Fields.Artist);
                var kept = m.Faces.Where(f => people.Contains(f.Name.Trim(), StringComparer.OrdinalIgnoreCase)).ToList();
                if (kept.Count != m.Faces.Count)
                {
                    m.UserFields.Add(Fields.Faces);
                    m.UserValues[Fields.Faces] = kept.Select(f => f.Serialize()).ToList();
                }
            }
            m.RefreshComputed();
        }
        Load(_items);
        return true;
    }

    private void ApplyField(MediaItem m, string field, string text)
    {
        if (text == _original[field] || text == Mixed) return;
        m.UserFields.Add(field);
        m.UserValues[field] = Split(text);
    }

    /// <summary>Drops the user's typed values so the folder-derived ones come back.</summary>
    public void ResetToFolders()
    {
        foreach (var m in _items)
        {
            m.UserFields.Clear();
            m.UserValues.Clear();
            m.RefreshComputed();
        }
        Load(_items);
    }

    // ---------- what "(çeşitli)" is made of ----------
    /// <summary>Values of a field that differs between the selected files (empty when it doesn't), most common first.</summary>
    public IReadOnlyList<MixedValue> ArtistValues { get; private set; } = Array.Empty<MixedValue>();
    public IReadOnlyList<MixedValue> GenreValues { get; private set; } = Array.Empty<MixedValue>();
    public IReadOnlyList<MixedValue> GroupValues { get; private set; } = Array.Empty<MixedValue>();
    public IReadOnlyList<MixedValue> AlbumValues { get; private set; } = Array.Empty<MixedValue>();
    public IReadOnlyList<MixedValue> TagValues { get; private set; } = Array.Empty<MixedValue>();

    public IReadOnlyList<MixedValue> PlaceValues { get; private set; } = Array.Empty<MixedValue>();

    private IReadOnlyList<MixedValue> MixedValues(string field, string shown)
    {
        if (shown != Mixed) return Array.Empty<MixedValue>();
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int empty = 0;
        foreach (var m in _items)
        {
            var values = m.Get(field);
            if (values.Count == 0) { empty++; continue; }
            foreach (var v in values.Distinct(StringComparer.OrdinalIgnoreCase))
                counts[v] = counts.TryGetValue(v, out var c) ? c + 1 : 1;
        }
        var list = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, Mediarium.Services.NaturalComparer.Instance)
            .Select(kv => new MixedValue(kv.Key, kv.Value, _items.Count)).ToList();
        if (empty > 0) list.Add(new MixedValue("(boş)", empty, _items.Count, IsEmpty: true));
        return list;
    }

    public static List<string> Split(string text) =>
        text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string Join(IEnumerable<string> v) => string.Join("; ", v);

    private string Common(Func<MediaItem, string> get)
    {
        if (_items.Count == 0) return "";
        var first = get(_items[0]);
        for (int i = 1; i < _items.Count; i++)
            if (get(_items[i]) != first) return Mixed;
        return first;
    }
}
