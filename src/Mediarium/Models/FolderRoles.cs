using System.Text.RegularExpressions;

namespace Mediarium.Models;

/// <summary>What a folder name means for the videos inside it.</summary>
public enum FolderRole { Auto = 0, Artist = 1, Genre = 2, Group = 3, Tag = 4, Ignore = 5, Album = 6 }

public static partial class FolderRoles
{
    [GeneratedRegex(@"\(\s*([0-5])\s*stars?\s*\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    public static partial Regex StarsPattern();

    /// <summary>Rating written into a name like "(4stars)", or 0.</summary>
    public static int RatingFromName(string name)
    {
        var m = StarsPattern().Match(name);
        return m.Success ? m.Groups[1].Value[0] - '0' : 0;
    }

    public static bool IsRatingFolder(string name) =>
        StarsPattern().Match(name) is { Success: true } m && m.Length >= name.Trim().Length - 1;

    /// <summary>"2019" → 2019, anything else 0.</summary>
    public static int YearOfFolder(string name) =>
        name.Length == 4 && int.TryParse(name, System.Globalization.NumberStyles.None, null, out var y) && y is >= 1800 and < 2200 ? y : 0;

    /// <summary>A top folder of photos that stands for a year, or for "the year is not known".</summary>
    public static bool IsYearFolder(string name) =>
        YearOfFolder(name) > 0 || name.Equals(Services.Organizer.UnknownYear, StringComparison.OrdinalIgnoreCase);

    /// <summary>Role used when the user hasn't picked one.</summary>
    /// <param name="inYear">Photos: the folder is directly inside a top folder named after a year.</param>
    public static FolderRole DefaultRole(string name, int depth, MediaKind kind = MediaKind.Video, bool inYear = false)
    {
        if (IsRatingFolder(name)) return FolderRole.Ignore; // handled as rating
        // Photos: "2019\Tatil" is the album "Tatil" of that year, not an album called "2019".
        if (kind == MediaKind.Photo && depth == 1 && IsYearFolder(name)) return FolderRole.Ignore;
        if (kind == MediaKind.Photo && depth == 2 && inYear) return FolderRole.Album;
        // Photos: a top folder is usually an event or album ("Tatil 2024"), not a person.
        if (depth == 1 && kind == MediaKind.Photo) return FolderRole.Album;
        // Music: the usual "Sanatçı\Albüm\şarkı" layout.
        if (depth == 2 && kind == MediaKind.Audio) return FolderRole.Album;
        if (depth == 1) return name.StartsWith('_') ? FolderRole.Group : FolderRole.Artist;
        return FolderRole.Tag;
    }

    public static string? FieldFor(FolderRole role) => role switch
    {
        FolderRole.Artist => Fields.Artist,
        FolderRole.Genre => Fields.Genre,
        FolderRole.Group => Fields.Group,
        FolderRole.Tag => Fields.Tag,
        FolderRole.Album => Fields.Album,
        _ => null,
    };

    /// <summary>How a picked role is looked up: a folder name means something for one kind of files only.</summary>
    public static string Key(MediaKind kind, string folder) => $"{(int)kind}|{folder}";

    public static string CleanName(string name) => name.Trim().TrimStart('_').Trim();

    /// <summary>Rebuilds folder-derived values and folder ratings for one item.</summary>
    public static void Apply(MediaItem item, IReadOnlyDictionary<string, FolderRole> roles)
    {
        var values = new Dictionary<string, List<string>>();
        int folderRating = 0, folderYear = 0;
        bool inYear = false, sorted = false;
        foreach (var seg in item.Segments)
        {
            var r = FolderRole.Auto;
            roles.TryGetValue(Key(item.Kind, seg.Name), out r);
            if (r == FolderRole.Auto) r = DefaultRole(seg.Name, seg.Depth, item.Kind, inYear);
            if (seg.Depth == 1)
            {
                inYear = item.IsPhoto && r == FolderRole.Ignore && IsYearFolder(seg.Name);
                if (inYear && !seg.ViaShortcut) { folderYear = YearOfFolder(seg.Name); sorted = true; }
            }
            if (IsRatingFolder(seg.Name)) folderRating = Math.Max(folderRating, RatingFromName(seg.Name));
            var field = FieldFor(r);
            if (field == null) continue;
            var value = CleanName(seg.Name);
            if (value.Length == 0) continue;
            if (!values.TryGetValue(field, out var list))
                values[field] = list = new List<string>();
            if (!list.Contains(value, StringComparer.OrdinalIgnoreCase)) list.Add(value);
        }

        item.FolderValues.Replace(values);
        item.FolderYear = folderYear;

        // Priority: what the user set in the app > rating stored in the file > "(4stars)" in the name > rating folder.
        if (item.RatingFrom != RatingSource.User)
        {
            var fromName = RatingFromName(item.FileName);
            if (item.FileRating > 0) { item.Rating = item.FileRating; item.RatingFrom = RatingSource.FileTag; }
            else if (fromName > 0) { item.Rating = fromName; item.RatingFrom = RatingSource.FileName; }
            else if (folderRating > 0) { item.Rating = folderRating; item.RatingFrom = RatingSource.Folder; }
            else { item.Rating = 0; item.RatingFrom = RatingSource.None; }
        }
        item.RefreshComputed();
        // "2019\Ayşe" made by organizing (a photo without an album): the folder is the person, not an album.
        if (sorted && item.FolderValues.TryGetValue(Fields.Album, out var albums)
            && Services.Organizer.Clean(Services.Organizer.PeopleFolder(item)) is var people
            && albums.Where(a => !a.Equals(people, StringComparison.OrdinalIgnoreCase)).ToList() is var left && left.Count < albums.Count)
        {
            if (left.Count == 0) item.FolderValues.Remove(Fields.Album); else item.FolderValues[Fields.Album] = left;
            item.RefreshComputed();
        }
    }
}
