using System.Collections.ObjectModel;
using System.IO;
using Mediarium.Models;

namespace Mediarium.ViewModels;

public sealed class BrowseEntry : Observable
{
    public BrowseEntry(string name, int count, string? note, string? display = null)
    {
        Name = name; Count = count; Note = note; DisplayName = display ?? name;
    }
    /// <summary>The value used for filtering (<see cref="BrowseDimension.NoneKey"/> for "no value").</summary>
    public string Name { get; }
    /// <summary>What the list shows.</summary>
    public string DisplayName { get; }
    /// <summary>One particular folder (its full path); a plain folder name covers every folder with that name.</summary>
    public bool IsPath => BrowseDimension.IsPath(Name);
    /// <summary>The folder's own name, also for a particular folder.</summary>
    public string FolderName => IsPath ? Path.GetFileName(Name) : Name;
    /// <summary>The "(… olmayan)" entry: items with no value in this list.</summary>
    public bool IsNone => Name == BrowseDimension.NoneKey;
    public int Count { get; }
    /// <summary>Extra text (e.g. the folder's role).</summary>
    public string? Note { get; }
    private bool _sel;
    public bool IsSelected { get => _sel; set => Set(ref _sel, value); }
}

/// <summary>One "browse by" list on the left: artists, genres, folders…</summary>
public sealed class BrowseDimension : Observable
{
    public const string FolderKey = "folder";
    public const string RatingKey = "rating";

    /// <summary>Selection key of the entry that matches items with no value at all.</summary>
    public const string NoneKey = "\u0001none";

    public BrowseDimension(string key, string title, string noneTitle, string? photoTitle = null, string? photoNoneTitle = null)
    {
        Key = key; _title = title; _noneTitle = noneTitle; _photoTitle = photoTitle; _photoNoneTitle = photoNoneTitle;
    }
    private readonly string _title, _noneTitle;
    private readonly string? _photoTitle, _photoNoneTitle;
    public string Key { get; }

    /// <summary>True while only photos are shown: the artist list is then the list of people in the photos.</summary>
    public bool ForPhotos { get; set; }
    public string Title => ForPhotos && _photoTitle != null ? _photoTitle : _title;
    /// <summary>"(Sanatçısı olmayan)" and so on.</summary>
    public string NoneTitle => ForPhotos && _photoNoneTitle != null ? _photoNoneTitle : _noneTitle;
    public bool IsFolder => Key == FolderKey;
    /// <summary>The list of stars ("★★★"): exactly that many, unlike the toolbar's "Puan ≥".</summary>
    public bool IsRating => Key == RatingKey;

    /// <summary>Folder names cannot contain a backslash, so one means a full path: that folder only.</summary>
    public static bool IsPath(string name) => name.Contains('\\');

    public HashSet<string> Selected { get; } = new(StringComparer.OrdinalIgnoreCase);

    private string _filter = "";
    public string FilterText
    {
        get => _filter;
        set { if (Set(ref _filter, value)) ApplyListFilter(); }
    }

    private List<BrowseEntry> _all = new();
    public ObservableCollection<BrowseEntry> Visible { get; } = new();

    public IEnumerable<string> ValuesOf(MediaItem m) =>
        IsFolder ? m.Segments.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase)
        : IsRating ? (m.Rating > 0 ? new[] { new string('★', m.Rating) } : Array.Empty<string>())
        : m.Get(Key);

    public bool Matches(MediaItem m)
    {
        if (Selected.Count == 0) return true;
        if (IsFolder && Selected.Any(IsPath) && m.FolderPaths.Any(Selected.Contains)) return true;
        var any = false;
        foreach (var v in ValuesOf(m))
        {
            any = true;
            if (Selected.Contains(v)) return true;
        }
        return !any && Selected.Contains(NoneKey);
    }

    public void SetEntries(List<BrowseEntry> entries)
    {
        _all = entries;
        foreach (var e in _all) e.IsSelected = Selected.Contains(e.Name);
        ApplyListFilter();
    }

    private void ApplyListFilter()
    {
        Visible.Clear();
        var f = TextFold.Fold(_filter.Trim());
        if (f.Length == 0)
        {
            // Folders that share a name are listed one by one only while searching; otherwise the list would be too long.
            foreach (var e in _all) if (!e.IsPath || e.IsSelected) Visible.Add(e);
            return;
        }
        // The best match first: "Rock" before "Rock Ballads", and that before "Hard Rock".
        foreach (var e in _all.Where(e => e.IsSelected || MatchRank(e.DisplayName, f) < NoMatch).OrderBy(e => MatchRank(e.DisplayName, f)))
            Visible.Add(e);
    }

    public const int NoMatch = 3;
    /// <summary>0 = the same text, 1 = starts with it, 2 = contains it, <see cref="NoMatch"/> = does not.</summary>
    public static int MatchRank(string name, string folded)
    {
        var n = TextFold.Fold(name);
        return n == folded ? 0 : n.StartsWith(folded, StringComparison.Ordinal) ? 1 : n.Contains(folded, StringComparison.Ordinal) ? 2 : NoMatch;
    }

    public string Header => Selected.Count == 0 ? Title : $"{Title} ({Selected.Count})";
    public void RaiseHeader() => Notify(nameof(Header));
}
