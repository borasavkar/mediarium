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

    /// <summary>Role used when the user hasn't picked one.</summary>
    public static FolderRole DefaultRole(string name, int depth, MediaKind kind = MediaKind.Video)
    {
        if (IsRatingFolder(name)) return FolderRole.Ignore; // handled as rating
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

    public static string CleanName(string name) => name.Trim().TrimStart('_').Trim();

    /// <summary>Rebuilds folder-derived values and folder ratings for one item.</summary>
    public static void Apply(MediaItem item, IReadOnlyDictionary<string, FolderRole> roles)
    {
        item.FolderValues.Clear();
        int folderRating = 0;
        foreach (var seg in item.Segments)
        {
            var r = FolderRole.Auto;
            roles.TryGetValue(seg.Name, out r);
            if (r == FolderRole.Auto) r = DefaultRole(seg.Name, seg.Depth, item.Kind);
            if (IsRatingFolder(seg.Name)) folderRating = Math.Max(folderRating, RatingFromName(seg.Name));
            var field = FieldFor(r);
            if (field == null) continue;
            var value = CleanName(seg.Name);
            if (value.Length == 0) continue;
            if (!item.FolderValues.TryGetValue(field, out var list))
                item.FolderValues[field] = list = new List<string>();
            if (!list.Contains(value, StringComparer.OrdinalIgnoreCase)) list.Add(value);
        }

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
    }
}
