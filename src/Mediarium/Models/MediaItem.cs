using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;

namespace Mediarium.Models;

public enum MediaKind { Video = 0, Photo = 1, Audio = 2 }

/// <summary>Where a rating came from. Higher value wins.</summary>
public enum RatingSource { None = 0, Folder = 1, FileName = 2, User = 3, FileTag = 4 }

/// <summary>Multi-valued fields a media item can have.</summary>
public static class Fields
{
    public const string Artist = "artist";
    public const string Genre = "genre";
    public const string Group = "group";
    public const string Tag = "tag";
    public const string Album = "album";
    public static readonly string[] All = { Artist, Genre, Group, Album, Tag };
    /// <summary>Photos only: where the picture was taken. Never comes from folder names, so it is not in <see cref="All"/>.</summary>
    public const string Place = "place";

    // Facts read from music files, kept with the other file values (not shown as browse lists).
    public const string FileTitle = "ftitle";
    public const string Track = "track";
    public const string Year = "year";
    /// <summary>Photos: the face boxes ("x,y,w,h|Name" each), from the file or edited in the app.</summary>
    public const string Faces = "faces";
}

/// <summary>A folder (or shortcut folder) the media item sits in, one entry per path segment.</summary>
public sealed record FolderSegment(string Name, int Depth, bool ViaShortcut);

public sealed class MediaItem : INotifyPropertyChanged
{
    public long Id { get; set; }
    public string Path { get; set; } = "";
    public string RelativeDir { get; set; } = "";

    private string[]? _folders;
    private (string, string) _foldersFor;
    private IReadOnlyList<string> _linkFolders = Array.Empty<string>();
    /// <summary>Full paths of the library folders that hold a shortcut to this item (with their parent folders).</summary>
    public IReadOnlyList<string> LinkFolders { get => _linkFolders; set { _linkFolders = value; _folders = null; } }

    /// <summary>Full paths of every library folder this item is in, directly or through a shortcut; the library folder itself is not listed.</summary>
    public IReadOnlyList<string> FolderPaths
    {
        get
        {
            if (_folders != null && _foldersFor == (Path, RelativeDir)) return _folders;
            _foldersFor = (Path, RelativeDir);
            var own = RelativeDir.Length == 0 ? Array.Empty<string>()
                : WithParents(System.IO.Path.GetDirectoryName(Path) ?? "", RelativeDir.Count(c => c == '\\') + 1);
            return _folders = own.Concat(LinkFolders).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    /// <summary>The folder and its parents, <paramref name="levels"/> folders in total.</summary>
    public static string[] WithParents(string dir, int levels)
    {
        var list = new List<string>();
        for (string? d = dir; levels > 0 && !string.IsNullOrEmpty(d); levels--, d = System.IO.Path.GetDirectoryName(d)) list.Add(d);
        return list.ToArray();
    }
    public string FileName { get; set; } = "";
    public string Extension { get; set; } = "";
    public MediaKind Kind { get; set; }
    public long Size { get; set; }
    public DateTime Modified { get; set; }
    public DateTime Added { get; set; }
    public double Duration { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Missing { get; set; }
    public int PlayCount { get; set; }
    public DateTime? LastPlayed { get; set; }

    /// <summary>0 = not tried, 1 = ok, 2 = failed.</summary>
    public int ThumbState { get; set; }

    /// <summary>Replaced as a whole (never changed in place): it is read while a scan runs.</summary>
    public IReadOnlyList<FolderSegment> Segments { get; set; } = Array.Empty<FolderSegment>();

    /// <summary>Values that came from folder names (recomputed when folder roles change).</summary>
    public FieldValues FolderValues { get; } = new();

    /// <summary>Values the user typed. When a field has user values, folder values for it are ignored.</summary>
    public FieldValues UserValues { get; } = new();

    /// <summary>Fields the user explicitly edited (even to empty).</summary>
    public FieldSet UserFields { get; } = new();

    private string? _title;
    public string Title
    {
        get => !string.IsNullOrWhiteSpace(_title) ? _title!
            // Music: the song name stored in the file (in videos that field is mostly recorder or website junk).
            : IsAudio && FileFact(Fields.FileTitle) is { Length: > 0 } t ? t
            : System.IO.Path.GetFileNameWithoutExtension(FileName);
        set { _title = value; Notify(); }
    }
    public string? RawTitle => _title;

    private int _rating;
    public RatingSource RatingFrom { get; set; }
    public int Rating
    {
        get => _rating;
        set { _rating = Math.Clamp(value, 0, 5); Notify(); Notify(nameof(Stars)); }
    }
    public string Stars => _rating == 0 ? "" : new string('★', _rating) + new string('☆', 5 - _rating);

    /// <summary>Values read from the file itself (MP4/MKV tags), already cleaned of junk.</summary>
    public FieldValues FileValues { get; } = new();

    /// <summary>Photos: when the picture was taken (EXIF), if known.</summary>
    public DateTime? Taken { get; set; }
    /// <summary>Photos: camera / phone model (EXIF), if known.</summary>
    public string? Camera { get; set; }
    /// <summary>Photos: where the picture was taken (GPS), if the file says so.</summary>
    public (double Lat, double Lon)? Position { get; set; }
    public string PositionInfo => Position is { } p
        ? $"{p.Lat.ToString("0.00000", CultureInfo.InvariantCulture)}, {p.Lon.ToString("0.00000", CultureInfo.InvariantCulture)}" : "dosyada yok";
    /// <summary>The place is the user's or the file's own words, not just worked out from the position: it belongs in the file (also as a keyword).</summary>
    public bool PlaceIsOwn => UserFields.Contains(Fields.Place)
        || Get(Fields.Place) is { Count: > 0 } l && !(Position is { } p && string.Equals(Services.Places.NameOf(p.Lat, p.Lon), l[0], StringComparison.OrdinalIgnoreCase));
    public string TakenText => Taken is { } t ? t.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : "";
    public string TakenInfo => TakenText.Length > 0 ? TakenText : "bilinmiyor";
    public string CameraInfo => string.IsNullOrEmpty(Camera) ? "bilinmiyor" : Camera;

    /// <summary>Videos: a cover picture (front.jpg, cover.jpg…) found in the same folder, if any. Set by the scan.</summary>
    public string? CoverPath { get; set; }

    public bool IsPhoto => Kind == MediaKind.Photo;
    public bool IsAudio => Kind == MediaKind.Audio;
    public bool IsVideo => Kind == MediaKind.Video;

    private string? FileFact(string key) => FileValues.TryGetValue(key, out var l) && l.Count > 0 ? l[0] : null;
    /// <summary>Music: track number on the album (0 = unknown).</summary>
    public int Track => int.TryParse(FileFact(Fields.Track), out var n) ? n : 0;
    public string TrackText => Track > 0 ? Track.ToString() : "";
    /// <summary>
    /// The year: what the user typed (an emptied box means "no year"), otherwise the year stored in a song,
    /// otherwise the year folder a photo is in ("2019\Tatil"), otherwise the year it was taken (see <see cref="PhotoYear"/>). 0 = no year (then no year folder is made when organizing).
    /// </summary>
    public int Year =>
        UserFields.Contains(Fields.Year)
            ? (UserValues.TryGetValue(Fields.Year, out var u) && u.Count > 0 && int.TryParse(u[0], out var uy) ? uy : 0)
            : int.TryParse(FileFact(Fields.Year), out var y) ? y
            : IsPhoto ? (FolderYear > 0 ? FolderYear : PhotoYear) : 0;
    /// <summary>
    /// Photos: the year in the picture's date or in its name ("IMG-20171203-WA0001"), whichever is earlier. Programs that copy
    /// or convert pictures often write a new date into them; a picture that had its name in 2017 was not taken in 2025.
    /// </summary>
    public int PhotoYear
    {
        get
        {
            var taken = Taken?.ToLocalTime().Year ?? 0;
            if (_nameYearOf != FileName) { _nameYear = DateInName.Year(FileName); _nameYearOf = FileName; }
            return taken == 0 || (_nameYear > 0 && _nameYear < taken) ? _nameYear : taken;
        }
    }
    private string? _nameYearOf;
    private int _nameYear;
    /// <summary>Photos: the year of the top folder they are in, 0 if that is not a year. It was put there on purpose, and cameras' clocks can be wrong.</summary>
    public int FolderYear { get; set; }
    public string YearText => Year > 0 ? Year.ToString() : "";
    public string TrackInfo => Track > 0 ? TrackText : "bilinmiyor";
    public string YearInfo => Year > 0 ? YearText : "bilinmiyor";

    /// <summary>Photos: the faces with a box — the ones edited in the app, otherwise the ones stored in the file.</summary>
    public IReadOnlyList<FaceBox> Faces =>
        (UserFields.Contains(Fields.Faces)
            ? UserValues.TryGetValue(Fields.Faces, out var u) ? u : null
            : FileValues.TryGetValue(Fields.Faces, out var f) ? f : null)
        ?.Select(FaceBox.Parse).Where(b => b != null).Select(b => b!).ToList() ?? (IReadOnlyList<FaceBox>)Array.Empty<FaceBox>();

    /// <summary>Stars stored in the file (Windows rating / Matroska RATING), 0 if none.</summary>
    public int FileRating { get; set; }

    /// <summary>False until the file's own tags have been read (and again after the file changes).</summary>
    public bool TagsRead { get; set; }

    /// <summary>Kept in the archive: shown only while the archive is open (with the PIN).</summary>
    public bool Archived { get; set; }

    private readonly FieldValues _merged = new();

    /// <summary>
    /// What the app shows for a field: the user's own values if they edited it,
    /// otherwise folder values plus the file's own values (minus ignored ones).
    /// </summary>
    public IReadOnlyList<string> Get(string field)
    {
        if (UserFields.Contains(field))
            return UserValues.TryGetValue(field, out var u) ? u : Array.Empty<string>();
        if (_merged.TryGetValue(field, out var m)) return m;
        return FolderValues.TryGetValue(field, out var f) ? f : Array.Empty<string>();
    }

    private void RebuildMerged()
    {
        var merged = new Dictionary<string, List<string>>();
        foreach (var field in Fields.All.Append(Fields.Place))
        {
            FileValues.TryGetValue(field, out var fromFile);
            if (fromFile == null || fromFile.Count == 0) continue;
            // Music files are usually tagged with care: their own values replace the folder's.
            var list = !IsAudio && FolderValues.TryGetValue(field, out var fromFolder) ? new List<string>(fromFolder) : new List<string>();
            foreach (var v in fromFile)
                if (!IgnoredValues[Kind].Contains(v) && !list.Contains(v, StringComparer.OrdinalIgnoreCase)) list.Add(v);
            merged[field] = list;
        }
        _merged.Replace(merged);
    }

    /// <summary>Values the user chose to hide when they come from files (e.g. a converter's name as "artist"), for each kind of file.</summary>
    /// <remarks>Read in the background too: a set is replaced, never changed.</remarks>
    public static System.Collections.Concurrent.ConcurrentDictionary<MediaKind, HashSet<string>> IgnoredValues { get; } =
        new(Enum.GetValues<MediaKind>().Select(k => KeyValuePair.Create(k, new HashSet<string>(StringComparer.OrdinalIgnoreCase))));

    public string Artists => string.Join(", ", Get(Fields.Artist));
    public string Genres => string.Join(", ", Get(Fields.Genre));
    public string Groups => string.Join(", ", Get(Fields.Group));
    public string Tags => string.Join(", ", Get(Fields.Tag));
    public string Places => string.Join(" · ", Get(Fields.Place)); // a place has a comma of its own
    public string Albums => string.Join(", ", Get(Fields.Album));

    public string DurationText => Duration <= 0 ? "" :
        TimeSpan.FromSeconds(Duration) is var t && t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    public string ResolutionText => Height > 0 ? $"{Width}×{Height}" : "";
    public string SizeText => SizeOf(Size);

    public static string SizeOf(long size) => size >= 1L << 40 ? $"{size / (double)(1L << 40):0.00} TB"
        : size >= 1L << 30 ? $"{size / (double)(1L << 30):0.00} GB"
        : size >= 10L << 20 ? $"{size / (double)(1L << 20):0} MB"
        : size >= 1L << 20 ? $"{size / (double)(1L << 20):0.0} MB"
        : $"{Math.Max(1, size / 1024):0} KB";

    /// <summary>Lower-case text used by the search box.</summary>
    public string SearchText { get; private set; } = "";

    public void RefreshComputed()
    {
        RebuildMerged();
        SearchText = string.Join(' ', Title, FileName, RelativeDir, Artists, Genres, Groups, Albums, Tags, Places);
        SearchText = TextFold.Fold(SearchText);
        Notify(nameof(Title)); Notify(nameof(Artists)); Notify(nameof(Genres));
        Notify(nameof(Groups)); Notify(nameof(Tags)); Notify(nameof(Albums));
        Notify(nameof(Places)); Notify(nameof(PositionInfo));
        Notify(nameof(TakenText)); Notify(nameof(Camera)); Notify(nameof(TakenInfo)); Notify(nameof(CameraInfo));
        Notify(nameof(TrackText)); Notify(nameof(YearText)); Notify(nameof(TrackInfo)); Notify(nameof(YearInfo)); Notify(nameof(SizeText));
    }

    private BitmapSource? _thumb;
    /// <summary>Loaded lazily by the UI; null until a thumbnail exists.</summary>
    public BitmapSource? Thumbnail
    {
        get
        {
            if (_thumb == null) Services.ThumbnailCache.Request(this);
            return _thumb;
        }
        set { _thumb = value; Notify(); }
    }
    public bool ThumbRequested { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;
    public void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
