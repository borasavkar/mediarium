using System.Diagnostics;
using System.Windows.Media.Imaging;
using Mediarium.Models;
using Mediarium.Services;

namespace Mediarium.ViewModels;

/// <summary>A face the background scan matched to someone the user has named: either added by itself
/// (sure enough, <see cref="Auto"/>) or waiting for the user's yes/no.</summary>
public sealed class PersonSuggestion : Observable
{
    public PersonSuggestion(MediaItem item, FaceBox box, string name, double score, bool auto, float[]? print)
    {
        Item = item; Box = box; Name = name; Score = score; Auto = auto; Print = print;
    }
    public MediaItem Item { get; }
    /// <summary>The face (without a name).</summary>
    public FaceBox Box { get; }
    public string Name { get; }
    public double Score { get; }
    public bool Auto { get; }
    public float[]? Print { get; }
    public string Question => Auto ? Name : Name + "?";
    public string ScoreText => $"benzerlik %{Score * 100:0}";

    private BitmapSource? _crop;
    /// <summary>The face cut out of the photo (loaded when the list shows it).</summary>
    public BitmapSource? Crop { get => _crop; set => Set(ref _crop, value); }
}

public sealed partial class MainViewModel
{
    /// <summary>From this similarity on, and clearly closer to one person than to anyone else, a name is added without asking.
    /// Matching faces in the tests scored 0.56–0.73, other people at most 0.35.</summary>
    public const double AutoAdd = 0.5, AutoMargin = 0.1;

    /// <summary>A confirmed face becomes a new example of the person only if it isn't almost the same as one they already have:
    /// thousands of near-copies would make matching slow without recognising anyone better.</summary>
    private const double NewExample = 0.7;

    /// <summary>Faces found by the background scan, by photo (a scanned photo without faces has an empty list).</summary>
    private Dictionary<long, List<(FaceBox Box, float[] Print)>>? _found;
    private Task? _faceTask;
    private bool _faceRestart;

    // Matching runs on a background thread; these say what the next run has to look at.
    private readonly HashSet<long> _toMatch = new();
    private bool _matchAll = true;
    private Task? _matchTask;
    private bool _matchAgain;
    private Dictionary<long, List<PersonSuggestion>> _suggestByPhoto = new();

    private bool? _faceScan;
    /// <summary>Scan photos for faces in the background and name the people the user has already named elsewhere.</summary>
    public bool FaceScan
    {
        get => _faceScan ??= _db.GetSetting("face_scan") != "0";
        set
        {
            if (FaceScan == value) return;
            _faceScan = value;
            _db.SetSetting("face_scan", value ? "1" : "0");
            Notify();
            if (value) StartFaceScan();
        }
    }

    private string _faceStatus = "";
    public string FaceStatus { get => _faceStatus; set => Set(ref _faceStatus, value); }

    private List<PersonSuggestion> _suggestions = new(), _autoAdded = new();
    /// <summary>Faces that look like someone, waiting for the user's answer.</summary>
    public List<PersonSuggestion> Suggestions { get => _suggestions; private set { _suggestions = value; NotifyPeople(); } }
    /// <summary>Names the app added by itself and the user hasn't checked yet.</summary>
    public List<PersonSuggestion> AutoAdded { get => _autoAdded; private set { _autoAdded = value; NotifyPeople(); } }
    public bool HasPeopleWork => _suggestions.Count + _autoAdded.Count > 0;
    public string PeopleButtonText => $"👤 Kişi önerileri ({_suggestions.Count + _autoAdded.Count:N0})";

    private void NotifyPeople()
    {
        Notify(nameof(Suggestions)); Notify(nameof(AutoAdded)); Notify(nameof(HasPeopleWork)); Notify(nameof(PeopleButtonText));
    }

    /// <summary>Starts (or restarts) the background face scan. Does nothing until someone has been named on a photo.</summary>
    public void StartFaceScan()
    {
        if (!FaceScan || _closing) return;
        _matchAll = true; // new photos, new names or new answers: compare everything again once
        if (_faceTask is { IsCompleted: false }) { _faceRestart = true; return; }
        _faceTask = FaceScanLoopAsync();
    }

    private async Task FaceScanLoopAsync()
    {
        try
        {
            if (_found == null)
            {
                var stored = await Task.Run(() => _db.FoundFaces());
                _found = stored.ToDictionary(kv => kv.Key,
                    kv => kv.Value.Select(f => (FaceBox.Parse(f.Box + "|")!, f.Print)).Where(f => f.Item1 != null).ToList());
            }
            do
            {
                _faceRestart = false;
                // Nobody named yet: there is nobody to look for.
                if (await Task.Run(() => _db.FacePrints().Count) == 0 || !await Task.Run(() => FaceAi.Available)) break;
                var todo = _all.Where(m => m.IsPhoto && !m.Missing && !m.Archived && m.Id > 0 && !_found.ContainsKey(m.Id)).ToList();
                var match = Stopwatch.StartNew();
                var shown = Stopwatch.StartNew();
                for (int i = 0; i < todo.Count; i++)
                {
                    if (_closing || !FaceScan) return;
                    var m = todo[i];
                    if (i == 0 || shown.ElapsedMilliseconds > 500) { FaceStatus = $"Yüzler taranıyor: {i:N0} / {todo.Count:N0}"; shown.Restart(); }
                    var (id, path) = (m.Id, m.Path);
                    // Reading the picture, finding the faces and saving them: all away from the window's thread.
                    var faces = await Task.Run(async () =>
                    {
                        var list = new List<(FaceBox Box, float[] Print)>();
                        try
                        {
                            var r = await FaceAi.ScanAsync(path, Array.Empty<FaceBox>()).ConfigureAwait(false);
                            list = r.Found.Where(f => f.Print != null).Select(f => (f.Box, f.Print!)).ToList();
                        }
                        catch (Exception ex) { App.Log(new IOException($"Yüz taraması: {path}: {ex.Message}")); } // not retried
                        _db.SaveFoundFaces(id, list.Select(f => (Box(f.Box), f.Print)));
                        return list;
                    });
                    _found[id] = faces;
                    if (faces.Count > 0) _toMatch.Add(id);
                    // Only the newly scanned photos are compared, every so often: names appear while the scan goes on.
                    if (match.ElapsedMilliseconds > 20000) { MatchFaces(all: false); match.Restart(); }
                }
                MatchFaces(all: false);
            } while (_faceRestart && !_closing);
        }
        catch (Exception ex) { App.Log(ex); }
        finally { FaceStatus = ""; }
    }

    /// <summary>A found face's box as stored (no name).</summary>
    private static string Box(FaceBox b) => (b with { Name = "" }).Serialize().TrimEnd('|');

    /// <summary>
    /// Compares scanned, still unnamed faces with the faces the user has named (all photos, or only those scanned since
    /// the last time). A person is suggested at most once per photo, never someone already in it, never what the user
    /// said no to. Sure matches are added straight away. The comparing runs on a background thread.
    /// </summary>
    private void MatchFaces(bool all = true)
    {
        if (all) _matchAll = true;
        if (_matchTask is { IsCompleted: false }) { _matchAgain = true; return; }
        _matchTask = MatchLoopAsync();
    }

    /// <summary>One photo's faces as the background comparison needs them (read on the window's thread).</summary>
    private sealed record PhotoFaces(MediaItem Item, long Id, List<(FaceBox Box, float[] Print)> Found, List<FaceBox> Named, List<string> People);

    private async Task MatchLoopAsync()
    {
        try
        {
            do
            {
                _matchAgain = false;
                if (_found == null || _closing) return;
                var all = _matchAll;
                _matchAll = false;
                var ids = all ? _found.Keys.ToList() : _toMatch.ToList();
                _toMatch.Clear();
                if (ids.Count == 0) continue;
                var byId = _all.Where(m => m.Id > 0 && m.IsPhoto && !m.Missing && !m.Archived).ToDictionary(m => m.Id);
                var editing = Edit.IsDirty ? Edit.Items.ToHashSet() : new HashSet<MediaItem>();
                var photos = new List<PhotoFaces>();
                var done = new HashSet<long>();
                foreach (var id in ids)
                {
                    if (!_found.TryGetValue(id, out var faces) || !byId.TryGetValue(id, out var m)) continue;
                    if (editing.Contains(m)) { _toMatch.Add(id); continue; } // the user is changing it right now: next time
                    done.Add(id);
                    if (faces.Count > 0) photos.Add(new PhotoFaces(m, id, faces, m.Faces.ToList(), m.Get(Fields.Artist).ToList()));
                }

                // Names given only on archived photos are not looked for elsewhere (they would show up in the list).
                var hidden = _all.Where(m => m.Archived).Select(m => m.Id).ToHashSet();
                var (sure, suggest) = await Task.Run(() => Compare(photos, hidden));
                if (_closing) return;

                // The photo may have changed while comparing: add only what still makes sense.
                var adds = sure.Where(a => !editing.Contains(a.Item) && !(Edit.IsDirty && Edit.Items.Contains(a.Item))
                                           && !a.Item.Get(Fields.Artist).Contains(a.Name, StringComparer.OrdinalIgnoreCase)
                                           && !a.Item.Faces.Any(f => f.Overlap(a.Box) > 0.3)).ToList();
                if (adds.Count > 0) AddPeople(adds, auto: true);

                if (all) _suggestByPhoto = suggest;
                else
                {
                    foreach (var id in done) _suggestByPhoto.Remove(id);
                    foreach (var kv in suggest) _suggestByPhoto[kv.Key] = kv.Value;
                }
                Suggestions = _suggestByPhoto.Values.SelectMany(l => l).OrderByDescending(s => s.Score).ToList();
                if (all || adds.Count > 0) await RefreshAutoAddedAsync();
            } while ((_matchAgain || _matchAll) && !_closing);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>The comparing itself (background thread; reads only the snapshot and the database).</summary>
    private (List<(MediaItem Item, FaceBox Box, string Name)> Sure, Dictionary<long, List<PersonSuggestion>> Suggest) Compare(List<PhotoFaces> photos, HashSet<long> hidden)
    {
        var people = _db.FacePrints().Where(e => !hidden.Contains(e.MediaId)).GroupBy(e => e.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Prints: g.Select(e => (e.MediaId, e.Print)).ToArray())).ToArray();
        var rejects = _db.FaceMarks("reject").GroupBy(r => r.MediaId)
            .ToDictionary(g => g.Key, g => g.Select(r => (r.Name, Box: FaceBox.Parse(r.Box))).Where(r => r.Box != null).ToList());
        var sure = new List<(MediaItem, FaceBox, string)>[photos.Count];
        var suggest = new List<PersonSuggestion>[photos.Count];
        Parallel.For(0, photos.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i =>
        {
            var p = photos[i];
            rejects.TryGetValue(p.Id, out var no);
            var found = new List<(FaceBox Box, float[] Print, string Name, double Score, double Margin)>();
            foreach (var (box, print) in p.Found)
            {
                if (p.Named.Any(n => n.Overlap(box) > 0.3)) continue; // already named
                double best = 0, second = 0;
                string? who = null;
                foreach (var person in people)
                {
                    if (p.People.Contains(person.Name, StringComparer.OrdinalIgnoreCase)) continue;
                    if (no != null && no.Any(r => string.Equals(r.Name, person.Name, StringComparison.OrdinalIgnoreCase) && r.Box!.Overlap(box) > 0.5)) continue;
                    double s = 0;
                    foreach (var (mid, pr) in person.Prints)
                        if (mid != p.Id) s = Math.Max(s, FaceAi.Similarity(pr, print));
                    if (s > best) { second = best; best = s; who = person.Name; }
                    else if (s > second) second = s;
                }
                if (who != null && best >= FaceAi.SamePerson) found.Add((box, print, who, best, best - second));
            }
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in found.OrderByDescending(f => f.Score))
            {
                if (!used.Add(f.Name)) continue;
                if (f.Score >= AutoAdd && f.Margin >= AutoMargin) (sure[i] ??= new()).Add((p.Item, f.Box, f.Name));
                else (suggest[i] ??= new()).Add(new PersonSuggestion(p.Item, f.Box, f.Name, f.Score, false, f.Print));
            }
        });
        var byPhoto = new Dictionary<long, List<PersonSuggestion>>();
        for (int i = 0; i < photos.Count; i++)
            if (suggest[i] != null) byPhoto[photos[i].Id] = suggest[i];
        return (sure.Where(l => l != null).SelectMany(l => l).ToList(), byPhoto);
    }

    /// <summary>The names added by the app that are still on their photo, with how sure it was (scored in the background).</summary>
    private async Task RefreshAutoAddedAsync()
    {
        var marks = await Task.Run(() => _db.FaceMarks("auto"));
        var byId = _all.Where(m => m.Id > 0 && m.IsPhoto && !m.Archived).ToDictionary(m => m.Id);
        var still = new List<(MediaItem Item, FaceBox Box, string Name, float[]? Print)>();
        foreach (var a in marks)
        {
            if (!byId.TryGetValue(a.MediaId, out var m) || FaceBox.Parse(a.Box) is not { } box) continue;
            if (!m.Faces.Any(f => string.Equals(f.Name.Trim(), a.Name, StringComparison.OrdinalIgnoreCase) && f.Overlap(box) > 0.5)) continue;
            var print = _found != null && _found.TryGetValue(m.Id, out var fs)
                ? fs.Where(f => f.Box.Overlap(box) > 0.3).OrderByDescending(f => f.Box.Overlap(box)).Select(f => f.Print).FirstOrDefault()
                : null;
            still.Add((m, box with { Name = "" }, a.Name, print));
        }
        var list = await Task.Run(() =>
        {
            var examples = _db.FacePrints().GroupBy(e => e.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
            return still.AsParallel().Select(s =>
            {
                double score = 0;
                if (s.Print != null && examples.TryGetValue(s.Name.Trim(), out var ex))
                    foreach (var e in ex)
                        if (e.MediaId != s.Item.Id) score = Math.Max(score, FaceAi.Similarity(e.Print, s.Print));
                return new PersonSuggestion(s.Item, s.Box, s.Name, score, true, s.Print);
            })
            // Per person, the least similar first: those are the ones worth checking.
            .OrderBy(s => s.Name, NaturalComparer.Instance).ThenBy(s => s.Score).ToList();
        });
        if (!_closing) AutoAdded = list;
    }

    /// <summary>Puts people on photos (each with their face box), saves, and writes the files like any edit.</summary>
    private void AddPeople(List<(MediaItem Item, FaceBox Box, string Name)> adds, bool auto)
    {
        var items = new List<MediaItem>();
        var marks = new List<(long, string, string)>();
        foreach (var g in adds.GroupBy(a => a.Item))
        {
            var m = g.Key;
            var people = m.Get(Fields.Artist).ToList();
            var faces = m.Faces.Select(f => f.Serialize()).ToList();
            foreach (var a in g)
            {
                var named = (a.Box with { Name = a.Name }).Serialize();
                if (!people.Contains(a.Name, StringComparer.OrdinalIgnoreCase)) people.Add(a.Name);
                faces.Add(named);
                if (auto) marks.Add((m.Id, a.Name, named));
            }
            m.UserFields.Add(Fields.Artist);
            m.UserValues[Fields.Artist] = people;
            m.UserFields.Add(Fields.Faces);
            m.UserValues[Fields.Faces] = faces;
            m.RefreshComputed();
            items.Add(m);
        }
        if (marks.Count > 0) _db.AddFaceMarks("auto", marks);
        var names = adds.Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        SaveFaceChanges(items, auto
            ? $"Yüzünden tanınıp eklendi: {string.Join(", ", names.Take(5))}{(names.Count > 5 ? $" ve {names.Count - 5:N0} kişi daha" : "")} ({items.Count:N0} fotoğraf); kontrol etmek için \"👤 Kişi önerileri\""
            : $"{adds.Count:N0} kişi eklendi");
    }

    private void SaveFaceChanges(List<MediaItem> items, string what)
    {
        if (items.Count == 0) return;
        _db.SaveUserEdits(items);
        Status = what + ".";
        Refresh();
        if (Edit.Items.Any(items.Contains) && !Edit.IsDirty) Edit.Load(Edit.Items);
        _ = WriteToFilesAsync(items, what);
    }

    // ---------- the user's answers (Kişi önerileri window) ----------
    /// <summary>"Yes, that's them": the name goes on the photo (if the app hadn't added it already), and the face can become
    /// one more example of the person.</summary>
    public void AcceptSuggestions(IReadOnlyList<PersonSuggestion> list)
    {
        var adds = new List<(MediaItem, FaceBox, string)>();
        var checkedAuto = new List<(long, string?)>();
        var prints = new List<(long, string, string, float[])>();
        var examples = _db.FacePrints().GroupBy(e => e.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Print).ToList(), StringComparer.OrdinalIgnoreCase);
        foreach (var s in list)
        {
            if (s.Auto) checkedAuto.Add((s.Item.Id, s.Name));
            else adds.Add((s.Item, s.Box, s.Name));
            if (s.Print == null) continue;
            if (!examples.TryGetValue(s.Name, out var have)) examples[s.Name] = have = new();
            if (have.Any(p => FaceAi.Similarity(p, s.Print) >= NewExample)) continue; // nothing new to learn from it
            have.Add(s.Print);
            prints.Add((s.Item.Id, s.Name, (s.Box with { Name = s.Name }).Serialize(), s.Print));
        }
        _db.RemoveFaceAutos(checkedAuto);
        _db.AddFacePrints(prints);
        if (adds.Count > 0) AddPeople(adds, auto: false);
        else if (checkedAuto.Count > 0) Status = $"{checkedAuto.Count:N0} otomatik eklenen kişi doğru olarak işaretlendi.";
        // Answered ones leave the lists now; with new examples, other faces may be recognised.
        var answered = list.ToHashSet();
        _suggestByPhoto = _suggestByPhoto.ToDictionary(kv => kv.Key, kv => kv.Value.Where(s => !answered.Contains(s)).ToList());
        Suggestions = _suggestions.Where(s => !answered.Contains(s)).ToList();
        AutoAdded = _autoAdded.Where(s => !answered.Contains(s)).ToList();
        if (prints.Count > 0) MatchFaces();
    }

    /// <summary>"No, that's not them": never suggested again for that face; a name the app added is taken off the photo.</summary>
    public void RejectSuggestions(IReadOnlyList<PersonSuggestion> list)
    {
        var changed = new List<MediaItem>();
        _db.AddFaceMarks("reject", list.Select(s => (s.Item.Id, s.Name, Box(s.Box) + "|")));
        _db.RemoveFaceAutos(list.Where(s => s.Auto).Select(s => (s.Item.Id, (string?)s.Name)));
        foreach (var s in list.Where(s => s.Auto))
        {
            var m = s.Item;
            m.UserFields.Add(Fields.Artist);
            m.UserValues[Fields.Artist] = m.Get(Fields.Artist).Where(p => !string.Equals(p, s.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            m.UserFields.Add(Fields.Faces);
            m.UserValues[Fields.Faces] = m.Faces.Where(f => !(string.Equals(f.Name.Trim(), s.Name, StringComparison.OrdinalIgnoreCase) && f.Overlap(s.Box) > 0.5))
                .Select(f => f.Serialize()).ToList();
            m.RefreshComputed();
            if (!changed.Contains(m)) changed.Add(m);
        }
        KeepFacePrints(changed);
        if (changed.Count > 0) SaveFaceChanges(changed, $"{changed.Count:N0} fotoğraftan yanlış eklenen kişi kaldırıldı");
        var answered = list.ToHashSet();
        _suggestByPhoto = _suggestByPhoto.ToDictionary(kv => kv.Key, kv => kv.Value.Where(s => !answered.Contains(s)).ToList());
        Suggestions = _suggestions.Where(s => !answered.Contains(s)).ToList();
        AutoAdded = _autoAdded.Where(s => !answered.Contains(s)).ToList();
        // A face taken off one person may be someone else: compare those photos again.
        foreach (var m in changed) _toMatch.Add(m.Id);
        if (changed.Count > 0) MatchFaces(all: false);
    }

    /// <summary>The face cut out of its photo, about <paramref name="size"/> pixels, for the suggestions list.</summary>
    public static Task<BitmapSource?> FaceCropAsync(PersonSuggestion s, int size) => FaceAi.CropAsync(s.Item.Path, s.Box, size);
}
