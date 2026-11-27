using System.Collections.ObjectModel;
using Mediarium.Models;

namespace Mediarium.ViewModels;

public sealed class BrowseEntry : Observable
{
    public BrowseEntry(string name, int count, string? note)
    {
        Name = name; Count = count; Note = note;
    }
    public string Name { get; }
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

    public BrowseDimension(string key, string title) { Key = key; Title = title; }
    public string Key { get; }
    public string Title { get; }
    public bool IsFolder => Key == FolderKey;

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
        IsFolder ? m.Segments.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase) : m.Get(Key);

    public bool Matches(MediaItem m)
    {
        if (Selected.Count == 0) return true;
        foreach (var v in ValuesOf(m))
            if (Selected.Contains(v)) return true;
        return false;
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
            if (f.Length == 0 || e.IsSelected || e.Name.Contains(f, StringComparison.CurrentCultureIgnoreCase))
                Visible.Add(e);
    }

    public string Header => Selected.Count == 0 ? Title : $"{Title} ({Selected.Count})";
    public void RaiseHeader() => Notify(nameof(Header));
}
