using System.Collections.ObjectModel;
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
        var f = _filter.Trim();
        foreach (var e in _all)
            if (f.Length == 0 || e.IsSelected || e.DisplayName.Contains(f, StringComparison.CurrentCultureIgnoreCase))
                Visible.Add(e);
    }

    public string Header => Selected.Count == 0 ? Title : $"{Title} ({Selected.Count})";
    public void RaiseHeader() => Notify(nameof(Header));
}
