using Mediarium.Models;
using Mediarium.Services;

namespace Mediarium.ViewModels;

/// <summary>Two values of one field that look like the same name spelled in two ways. The more common one comes first.</summary>
public sealed record NamePair(MediaKind Kind, string Field, string FieldTitle, string A, int CountA, string B, int CountB, double Difference)
{
    private string Noun => MainViewModel.KindNoun(Kind);
    public string Where => $"{FieldTitle} · {Noun}";
    public string CountTextA => $"{CountA:N0} {Noun}";
    public string CountTextB => $"{CountB:N0} {Noun}";
}

/// <summary>Names that differ by a letter or two: found, joined into one, or kept apart for good.</summary>
public sealed partial class MainViewModel
{
    private const string ApartKey = "names_apart";
    private static string PairKey(string field, string a, string b)
    {
        var (x, y) = (TextFold.Fold(a), TextFold.Fold(b));
        return string.CompareOrdinal(x, y) <= 0 ? $"{field}|{x}|{y}" : $"{field}|{y}|{x}";
    }

    private HashSet<string> Apart(MediaKind kind) =>
        (_db.GetSetting(kind, ApartKey) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet();

    /// <summary>The close pairs in what is shown now (one kind, or each kind by itself), the closest first. Kinds are never compared with each other.</summary>
    public async Task<List<NamePair>> AlikeNamesAsync()
    {
        var kinds = KindShown is { } one ? new[] { one } : Enum.GetValues<MediaKind>();
        var work = new List<(MediaKind Kind, string Field, string Title, Dictionary<string, int> Counts, HashSet<string> Apart)>();
        foreach (var kind in kinds)
        {
            var items = _all.Where(m => m.Kind == kind && !m.Missing && Visible(m) && InLibrary(m)).ToList();
            var apart = Apart(kind);
            foreach (var field in Fields.All)
            {
                var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var m in items)
                    foreach (var v in m.Get(field).Distinct(StringComparer.OrdinalIgnoreCase)) counts[v] = counts.GetValueOrDefault(v) + 1;
                if (counts.Count > 1) work.Add((kind, field, FieldTitle(field, kind), counts, apart));
            }
        }
        return await Task.Run(() => work.SelectMany(w =>
        {
            var names = w.Counts.Select(c => (Name: c.Key, Count: c.Value, Key: NameLikeness.Key(c.Key))).ToList();
            var found = new List<NamePair>();
            for (var i = 0; i < names.Count; i++)
                for (var j = i + 1; j < names.Count; j++)
                {
                    if (NameLikeness.Difference(names[i].Key, names[j].Key) is not { } d) continue;
                    if (w.Apart.Contains(PairKey(w.Field, names[i].Name, names[j].Name))) continue;
                    var (a, b) = names[i].Count >= names[j].Count ? (names[i], names[j]) : (names[j], names[i]);
                    found.Add(new NamePair(w.Kind, w.Field, w.Title, a.Name, a.Count, b.Name, b.Count, d));
                }
            return found;
        }).OrderBy(p => p.Difference).ThenByDescending(p => p.CountA + p.CountB).ToList());
    }

    private static string FieldTitle(string field, MediaKind kind) => field switch
    {
        Fields.Artist => kind == MediaKind.Photo ? "Kişi" : "Sanatçı",
        Fields.Genre => "Tür", Fields.Group => "Grup", Fields.Album => "Albüm", _ => "Etiket",
    };

    /// <summary>These two really are different: the pair is not shown again.</summary>
    public void KeepApart(NamePair p) => SetApart(p, true);

    private void SetApart(NamePair p, bool apart)
    {
        var set = Apart(p.Kind);
        if (apart) set.Add(PairKey(p.Field, p.A, p.B)); else set.Remove(PairKey(p.Field, p.A, p.B));
        _db.SetSetting(p.Kind, ApartKey, string.Join('\n', set));
    }

    // ---------- joining ----------
    private sealed record NamesStep(string What, NamePair Pair, List<(MediaItem Item, List<string>? Before, List<string> After)>? Items, bool People);
    private readonly Stack<NamesStep> _nameSteps = new();
    /// <summary>Where the changed files belonged before the names were joined (moving them is offered once, when the window closes).</summary>
    private readonly Dictionary<MediaItem, string> _placesBefore = new();

    /// <summary>What "Geri al" would undo, or null.</summary>
    public string? NamesUndoText => _nameSteps.TryPeek(out var s) ? s.What : null;

    /// <summary>Every file with the wrong spelling gets the right one.</summary>
    public void JoinNames(NamePair pair, string right)
    {
        var wrong = pair.A == right ? pair.B : pair.A;
        var what = $"\"{wrong}\" → \"{right}\"";
        if (pair.Kind == MediaKind.Photo && pair.Field == Fields.Artist)
        {
            RenamePerson(wrong, right); // what is known about the faces goes with the name
            _nameSteps.Push(new NamesStep(what, pair, null, People: true));
        }
        else
        {
            var done = new List<(MediaItem, List<string>?, List<string>)>();
            // Files that are archived or missing just now too: the wrong spelling would come back with them.
            foreach (var m in _all.Where(m => m.Kind == pair.Kind && m.Id > 0 && InLibrary(m)))
            {
                var now = m.Get(pair.Field);
                if (!now.Contains(wrong, StringComparer.OrdinalIgnoreCase)) continue;
                var after = now.Select(v => v.Equals(wrong, StringComparison.OrdinalIgnoreCase) ? right : v).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                _placesBefore.TryAdd(m, TargetOf(m));
                done.Add((m, UserList(m, pair.Field), after));
                SetOwn(m, pair.Field, after);
            }
            _nameSteps.Push(new NamesStep(what, pair, done, People: false));
            SaveNames(done.Select(d => d.Item1).ToList(), what);
        }
        var chosen = Dimensions.First(d => d.Key == pair.Field).Selected;
        if (chosen.Remove(wrong)) chosen.Add(right);
        Refresh();
        ReloadSelection();
    }

    /// <summary>Puts back the spelling the last join changed. Files edited since then keep their newer values.</summary>
    public void UndoNames()
    {
        if (!_nameSteps.TryPop(out var step)) return;
        if (step.People) UndoFaces();
        else
        {
            var back = step.Items!.Where(x => x.Item.Get(step.Pair.Field).SequenceEqual(x.After)).ToList();
            foreach (var (m, before, _) in back) SetOwn(m, step.Pair.Field, before);
            SaveNames(back.Select(b => b.Item).ToList(), $"Geri alındı: {step.What}");
        }
        Refresh();
        ReloadSelection();
    }

    private static void SetOwn(MediaItem m, string field, List<string>? values)
    {
        if (values == null) { m.UserFields.Remove(field); m.UserValues.Remove(field); }
        else { m.UserFields.Add(field); m.UserValues[field] = values.ToList(); }
        m.RefreshComputed();
    }

    private void SaveNames(List<MediaItem> items, string what)
    {
        _db.SaveUserEdits(items);
        var there = items.Where(m => !m.Missing).ToList();
        var shown = there.Count(Visible);
        Status = $"{what} ({shown:N0} dosya)";
        _ = WriteToFilesAsync(there, $"{what} ({shown:N0} dosya)");
    }

    /// <summary>The names window is opening: what was typed but not saved yet is saved; if that moves files, it is asked together with the rest.</summary>
    public void SaveTyped()
    {
        if (!Edit.IsDirty) return;
        foreach (var m in Edit.Items) _placesBefore.TryAdd(m, TargetOf(m));
        SaveEdit(offerMove: false);
    }

    /// <summary>The names window is closing: files whose folder changes with the name are offered to be moved, all in one question.</summary>
    public void FinishNames()
    {
        var moved = _placesBefore.Where(p => !p.Key.Missing && Visible(p.Key) && p.Value != TargetOf(p.Key)).Select(p => p.Key).ToList();
        _placesBefore.Clear();
        _nameSteps.Clear();
        if (moved.Count > 0) OfferMove(moved);
    }
}
