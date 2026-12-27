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
    private bool _selected;
    /// <summary>Ticked in the training window.</summary>
    public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
    public string ScoreText => $"benzerlik %{Score * 100:0}";

    private BitmapSource? _crop;
    /// <summary>The face cut out of the photo (loaded when the list shows it).</summary>
    public BitmapSource? Crop { get => _crop; set => Set(ref _crop, value); }
}

public sealed partial class MainViewModel
{
    /// <summary>"reject" marks with this name mean: nobody the user wants to name, don't ask about this face again.</summary>
    private const string Nobody = "*";
    /// <summary>"reject" marks with this name mean: do ask about this face, also when it looks like an ignored one.</summary>
    private const string Asked = "?";

    /// <summary>The prints of unnamed faces that look like ones the user ignored in other photos: they are not asked about either.</summary>
    private readonly HashSet<float[]> _alike = new();

    /// <summary>The photos whose faces count: those in the photo folders. Pictures known from a folder that is (now) only
    /// a video folder, such as covers, are not part of it: their faces must not mix with the people in the photos.</summary>
    private IEnumerable<MediaItem> FacePhotos() => _all.Where(m => m.IsPhoto && m.Id > 0 && !m.Missing && !m.Archived && InLibrary(m));

    /// <summary>Photos whose names must not teach the recognition.</summary>
    private HashSet<long> NotExamples(bool archived) =>
        _all.Where(m => m.IsPhoto && (archived && m.Archived || !InLibrary(m))).Select(m => m.Id).ToHashSet();

    /// <summary>Everything known about who looks like what, ready for comparing (made on a background thread).
    /// Names given only on archived photos stay out while the archive is closed (they would show up in lists).</summary>
    public Task<FaceMatcher> MatcherAsync()
    {
        var hidden = NotExamples(archived: !_archiveOpen);
        var (found, fromFiles) = (_found, NamesFromFiles());
        return Task.Run(() => MakeMatcher(hidden, found, fromFiles));
    }

    /// <summary>Named faces that came with the photos (from Picasa, Lightroom, Windows…) and were not edited here.
    /// They are examples like other names nobody checked: enough to ask, never to add a name without asking.</summary>
    private List<(long Id, FaceBox Box)> NamesFromFiles() =>
        FacePhotos().Where(m => !m.UserFields.Contains(Fields.Faces) && m.FileValues.TryGetValue(Fields.Faces, out var f) && f.Count > 0)
            .SelectMany(m => m.Faces.Where(f => f.HasName).Select(f => (m.Id, f))).ToList();

    private FaceMatcher MakeMatcher(HashSet<long> hidden, Dictionary<long, List<(FaceBox Box, float[] Print)>>? found, List<(long Id, FaceBox Box)> fromFiles)
    {
        float[]? PrintAt(long id, FaceBox box, double overlap)
        {
            if (found == null) return null;
            List<(FaceBox Box, float[] Print)>? faces;
            lock (found) found.TryGetValue(id, out faces);
            return faces?.Where(f => f.Box.Overlap(box) > overlap).OrderByDescending(f => f.Box.Overlap(box)).Select(f => f.Print).FirstOrDefault();
        }

        // What a rejected face looks like: the print of the found face in that place.
        var sure = _db.SureFaces();
        var yes = CheckedFaces(sure);
        var not = new List<(string, float[])>();
        var ignored = new List<(long, float[])>();
        var prints = _db.FacePrints();
        var namedAt = sure.Concat(prints).ToLookup(p => p.MediaId, p => FaceBox.Parse(p.Box));
        foreach (var r in _db.FaceMarks("reject"))
        {
            if (r.Name == Asked || FaceBox.Parse(r.Box) is not { } box) continue;
            if (r.Name == Nobody)
            {
                // Given a name after all: no longer a stranger.
                if (!namedAt[r.MediaId].Any(b => b != null && b.Overlap(box) > 0.3) && PrintAt(r.MediaId, box, 0.5) is { } face) ignored.Add((r.MediaId, face));
                continue;
            }
            if (IsChecked(yes, r.MediaId, r.Name, box)) continue; // the user changed their mind about this very face
            if (PrintAt(r.MediaId, box, 0.5) is { } print) not.Add((r.Name, print));
        }
        // Prints of another model can't be compared; the scan renews them.
        sure = sure.Where(e => e.Print.Length == Edition.PrintSize).ToList();
        prints = prints.Where(e => e.Print.Length == Edition.PrintSize).ToList();
        return new FaceMatcher(sure.Where(e => !hidden.Contains(e.MediaId)).Select(e => (e.MediaId, e.Name, e.Print)),
            prints.Where(e => !hidden.Contains(e.MediaId)).Select(e => (e.MediaId, e.Name, e.Print))
                .Concat(fromFiles.Where(f => !hidden.Contains(f.Id)).Select(f => (MediaId: f.Id, f.Box.Name, Print: PrintAt(f.Id, f.Box, 0.3)!)).Where(f => f.Print != null)), not, ignored);
    }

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
    public bool HasPeopleWork => _suggestions.Count + _autoAdded.Count > 0 || _found?.Values.Any(l => l.Count > 0) == true;
    public string PeopleButtonText => _suggestions.Count + _autoAdded.Count is var n and > 0 ? $"👤 Kişiler ({n:N0})" : "👤 Kişiler";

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
                NotifyPeople();
            }
            var turned = await ForgetTurnedAsync();
            if (_closing || !FaceScan) return;
            do
            {
                _faceRestart = false;
                // Nobody named yet: there is nobody to look for.
                if (NamesFromFiles().Count == 0 && await Task.Run(() => _db.FacePrints().Count) == 0 || !await Task.Run(() => FaceAi.Available)) break;
                // Named faces whose print comes from another model (or from a picture read wrongly): their photos first, so there is something to compare with.
                var old = await Task.Run(() => _db.SureFaces().Select(p => (Table: "face_sure", p.MediaId, p.Box, p.Print))
                    .Concat(_db.FacePrints().Select(p => (Table: "face_print", p.MediaId, p.Box, p.Print)))
                    .Where(p => (p.Print.Length != Edition.PrintSize || turned.Contains(p.MediaId)) && FaceBox.Parse(p.Box) != null).ToLookup(p => p.MediaId));
                var todo = FacePhotos().Where(m => !_found.ContainsKey(m.Id)).OrderByDescending(m => old.Contains(m.Id)).ToList();
                var match = Stopwatch.StartNew();
                var shown = Stopwatch.StartNew();
                for (int i = 0; i < todo.Count; i++)
                {
                    if (_closing || !FaceScan) return;
                    var m = todo[i];
                    if (i == 0 || shown.ElapsedMilliseconds > 500) { FaceStatus = $"Yüzler taranıyor: {i:N0} / {todo.Count:N0}"; shown.Restart(); }
                    var (id, path) = (m.Id, m.Path);
                    // Reading the picture, finding the faces and saving them: all away from the window's thread.
                    var (faces, width, height) = await Task.Run(async () =>
                    {
                        int w = 0, h = 0;
                        var list = new List<(FaceBox Box, float[] Print)>();
                        var named = old[id].ToList();
                        var given = named.Select(p => FaceBox.Parse(p.Box)!).ToList();
                        try
                        {
                            FaceAi.ScanResult r;
                            try { r = await FaceAi.ScanAsync(path, given).ConfigureAwait(false); }
                            catch when (File.Exists(path)) // perhaps the app is just writing tags into it
                            {
                                await Task.Delay(3000).ConfigureAwait(false);
                                r = await FaceAi.ScanAsync(path, given).ConfigureAwait(false);
                            }
                            (w, h) = (r.Width, r.Height);
                            list = r.Found.Where(f => f.Print != null).Select(f => (f.Box, f.Print!)).ToList();
                            for (int n = 0; n < named.Count && n < r.Given.Count; n++)
                                if (r.Given[n].Print is { } renewed) _db.RenewFacePrint(named[n].Table, id, named[n].Box, renewed);
                        }
                        catch (Exception ex) { App.Log(new IOException($"Yüz taraması: {path}: {ex.Message}")); } // not retried
                        _db.SaveFoundFaces(id, list.Select(f => (Box(f.Box), f.Print)));
                        return (list, w, h);
                    });
                    // Without the size, tiny faces can't be told from others (the preview, which also finds it, may not be made yet).
                    if (m.Width == 0 || m.Height == 0) (m.Width, m.Height) = (width, height);
                    lock (_found) _found[id] = faces;
                    if (faces.Count > 0) _toMatch.Add(id);
                    // Only the newly scanned photos are compared, every so often: names appear while the scan goes on.
                    if (match.ElapsedMilliseconds > 20000 && !old.Contains(id)) { MatchFaces(all: false); match.Restart(); }
                }
                MatchFaces(all: false);
                turned.Clear(); // done
            } while (_faceRestart && !_closing);
        }
        catch (Exception ex) { App.Log(ex); }
        finally { FaceStatus = ""; }
    }

    /// <summary>
    /// Up to 0.6.0.13 photos stored on their side were read wrongly and next to no faces were found in them: once, these are
    /// marked to be scanned again. Returns them.
    /// </summary>
    private async Task<HashSet<long>> ForgetTurnedAsync()
    {
        const string done = "faces_turned";
        var turned = new HashSet<long>();
        if (_db.GetSetting(done) == "1") return turned;
        var scanned = FacePhotos().Where(m => _found!.ContainsKey(m.Id) && Path.GetExtension(m.Path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".jpe" or ".tif" or ".tiff")
            .Select(m => (m.Id, m.Path)).ToList();
        var n = 0;
        foreach (var some in scanned.Chunk(40))
        {
            if (_closing || !FaceScan) return turned; // next time from the start
            FaceStatus = $"Yan kaydedilmiş fotoğraflar aranıyor: {n:N0} / {scanned.Count:N0}";
            var found = await Task.Run(async () =>
            {
                var ids = new System.Collections.Concurrent.ConcurrentBag<long>();
                await Parallel.ForEachAsync(some, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (p, _) => { if (await FaceAi.IsTurnedAsync(p.Path).ConfigureAwait(false)) ids.Add(p.Id); });
                return ids;
            });
            turned.UnionWith(found);
            n += some.Length;
        }
        await Task.Run(() => _db.ForgetFoundFaces(turned));
        lock (_found!) foreach (var id in turned) _found.Remove(id);
        _db.SetSetting(done, "1");
        return turned;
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
                var byId = FacePhotos().ToDictionary(m => m.Id);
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
                var hidden = NotExamples(archived: true);
                var fromFiles = NamesFromFiles();
                var matcher = await Task.Run(() => MakeMatcher(hidden, _found, fromFiles));
                var (sure, suggest, alike) = await Task.Run(() => Compare(photos, matcher));
                if (_closing) return;
                foreach (var p in photos) foreach (var (_, print) in p.Found) _alike.Remove(print);
                _alike.UnionWith(alike);

                // The photo may have changed while comparing: add only what still makes sense.
                var adds = sure.Where(a => !editing.Contains(a.Item) && !(Edit.IsDirty && Edit.Items.Contains(a.Item))
                                           && !a.Item.Get(Fields.Artist).Contains(a.Name, TextFold.Names)
                                           && !a.Item.Faces.Any(f => f.Overlap(a.Box) > 0.3)).ToList();
                if (adds.Count > 0) AddPeople(adds, auto: true);

                if (all) _suggestByPhoto = suggest;
                else
                {
                    foreach (var id in done) _suggestByPhoto.Remove(id);
                    foreach (var kv in suggest) _suggestByPhoto[kv.Key] = kv.Value;
                }
                Suggestions = _suggestByPhoto.Values.SelectMany(l => l).OrderByDescending(s => s.Score).ToList();
                if (all || adds.Count > 0) await RefreshAutoAddedAsync(matcher);
            } while ((_matchAgain || _matchAll) && !_closing);
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>The comparing itself (background thread; reads only the snapshot and the database).</summary>
    private (List<(MediaItem Item, FaceBox Box, string Name)> Sure, Dictionary<long, List<PersonSuggestion>> Suggest, List<float[]> Alike) Compare(List<PhotoFaces> photos, FaceMatcher matcher)
    {
        var rejects = _db.FaceMarks("reject").GroupBy(r => r.MediaId)
            .ToDictionary(g => g.Key, g => g.Select(r => (r.Name, Box: FaceBox.Parse(r.Box))).Where(r => r.Box != null).ToList());
        var sure = new List<(MediaItem, FaceBox, string)>[photos.Count];
        var suggest = new List<PersonSuggestion>[photos.Count];
        var alike = new System.Collections.Concurrent.ConcurrentBag<float[]>();
        Parallel.For(0, photos.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, i =>
        {
            var p = photos[i];
            rejects.TryGetValue(p.Id, out var no);
            var found = new List<(FaceBox Box, float[] Print, string Name, double Score, bool Sure)>();
            var far = FaceBox.FarAway(p.Found.Select(f => f.Box), p.Item.Width, p.Item.Height);
            foreach (var (box, print) in p.Found)
            {
                if (p.Named.Any(n => n.Overlap(box) > 0.3) || far(box)) continue; // already named, or in the background
                bool No(string name) => no != null && no.Any(r => TextFold.Same(r.Name, name) && r.Box!.Overlap(box) > 0.5);
                if (No(Nobody)) continue;
                var best = matcher.Best(print, p.Id, n => p.People.Contains(n, TextFold.Names) || No(n));
                if (!No(Asked) && matcher.LooksIgnored(print, p.Id, best?.Score ?? 0)) { alike.Add(print); continue; }
                if (best is { } b)
                    found.Add((box, print, b.Person.Name, b.Score, b.Sure));
            }
            var used = new HashSet<string>(TextFold.Names);
            foreach (var f in found.OrderByDescending(f => f.Score))
            {
                if (!used.Add(f.Name)) continue;
                if (f.Sure) (sure[i] ??= new()).Add((p.Item, f.Box, f.Name));
                else (suggest[i] ??= new()).Add(new PersonSuggestion(p.Item, f.Box, f.Name, f.Score, false, f.Print));
            }
        });
        var byPhoto = new Dictionary<long, List<PersonSuggestion>>();
        for (int i = 0; i < photos.Count; i++)
            if (suggest[i] != null) byPhoto[photos[i].Id] = suggest[i];
        return (sure.Where(l => l != null).SelectMany(l => l).ToList(), byPhoto, alike.ToList());
    }

    /// <summary>The names added by the app that are still on their photo, with how sure it was (scored in the background).</summary>
    private async Task RefreshAutoAddedAsync(FaceMatcher matcher)
    {
        var marks = await Task.Run(() => _db.FaceMarks("auto"));
        var byId = FacePhotos().ToDictionary(m => m.Id);
        var still = new List<(MediaItem Item, FaceBox Box, string Name, float[]? Print)>();
        foreach (var a in marks)
        {
            if (!byId.TryGetValue(a.MediaId, out var m) || FaceBox.Parse(a.Box) is not { } box) continue;
            if (!m.Faces.Any(f => TextFold.Same(f.Name.Trim(), a.Name) && f.Overlap(box) > 0.5)) continue;
            var print = _found != null && _found.TryGetValue(m.Id, out var fs)
                ? fs.Where(f => f.Box.Overlap(box) > 0.3).OrderByDescending(f => f.Box.Overlap(box)).Select(f => f.Print).FirstOrDefault()
                : null;
            still.Add((m, box with { Name = "" }, a.Name, print));
        }
        var list = await Task.Run(() =>
        {
            return still.AsParallel().Select(s =>
                new PersonSuggestion(s.Item, s.Box, s.Name, s.Print == null ? 0 : matcher.Score(s.Name, s.Print, s.Item.Id), true, s.Print))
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
                if (!people.Contains(a.Name, TextFold.Names)) people.Add(a.Name);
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
        var names = adds.Select(a => a.Name).Distinct(TextFold.Names).ToList();
        SaveFaceChanges(items, auto
            ? $"Yüzünden tanınıp eklendi: {string.Join(", ", names.Take(5))}{(names.Count > 5 ? $" ve {names.Count - 5:N0} kişi daha" : "")} ({items.Count:N0} fotoğraf); kontrol etmek için \"👤 Kişiler\""
            : $"{adds.Count:N0} kişi eklendi");
    }

    private void SaveFaceChanges(List<MediaItem> items, string what)
    {
        if (items.Count == 0) return;
        _db.SaveUserEdits(items);
        Status = what + ".";
        Refresh();
        if (Edit.Items.Any(items.Contains) && !Edit.IsDirty) Edit.Load(Edit.Items);
        _ = WriteToFilesAsync(items.Where(m => !m.Missing && InLibrary(m)).ToList(), what);
    }

    // ---------- the user's answers (Kişiler window) ----------
    /// <summary>"Yes, that's them": the name goes on the photo (if the app hadn't added it already).</summary>
    /// <param name="teach">The user looked at these faces one by one: they become examples of the person. Not for "yes to all":
    /// the odd wrong face in a long list would teach the app to recognise the wrong people.</param>
    public void AcceptSuggestions(IReadOnlyList<PersonSuggestion> list, bool teach)
    {
        var adds = list.Where(s => !s.Auto).Select(s => (s.Item, s.Box, s.Name)).ToList();
        var checkedAuto = list.Where(s => s.Auto).Select(s => (s.Item.Id, (string?)s.Name)).ToList();
        _db.RemoveFaceAutos(checkedAuto);
        if (adds.Count > 0) AddPeople(adds, auto: false);
        else if (checkedAuto.Count > 0) Status = $"{checkedAuto.Count:N0} otomatik eklenen kişi doğru olarak işaretlendi.";
        if (teach) Teach(list);
        // Answered ones leave the lists now; with new examples, other faces may be recognised.
        var answered = list.ToHashSet();
        _suggestByPhoto = _suggestByPhoto.ToDictionary(kv => kv.Key, kv => kv.Value.Where(s => !answered.Contains(s)).ToList());
        Suggestions = _suggestions.Where(s => !answered.Contains(s)).ToList();
        AutoAdded = _autoAdded.Where(s => !answered.Contains(s)).ToList();
        if (teach) MatchFaces();
    }

    /// <summary>Keeps faces the user has checked as examples of the person they are named after.</summary>
    private void Teach(IEnumerable<PersonSuggestion> faces) =>
        _db.AddSureFaces(faces.Where(s => s.Print != null).Select(s => (s.Item.Id, s.Name, NamedBox(s).Serialize(), s.Print!)).ToList());

    /// <summary>The photo's named box this face belongs to (a name read from the file can have a slightly different box).</summary>
    private static FaceBox NamedBox(PersonSuggestion s) =>
        s.Item.Faces.Where(f => TextFold.Same(f.Name.Trim(), s.Name) && f.Overlap(s.Box) > 0.3)
            .OrderByDescending(f => f.Overlap(s.Box)).FirstOrDefault() ?? s.Box with { Name = s.Name };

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
            m.UserValues[Fields.Artist] = m.Get(Fields.Artist).Where(p => !TextFold.Same(p, s.Name)).ToList();
            m.UserFields.Add(Fields.Faces);
            m.UserValues[Fields.Faces] = m.Faces.Where(f => !(TextFold.Same(f.Name.Trim(), s.Name) && f.Overlap(s.Box) > 0.5))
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

    /// <summary>"It's someone else": the suggested (or added) name is wrong for this face, and the right one goes on the photo.</summary>
    /// <returns>False when another face in the photo already has that name; nothing is changed then.</returns>
    public bool CorrectSuggestion(PersonSuggestion s, string name)
    {
        name = name.Replace(";", ",").Trim();
        if (TextFold.Same(name, s.Name)) { AcceptSuggestions(new[] { s }, teach: true); return true; }
        if (s.Item.Faces.Any(f => TextFold.Same(f.Name, name) && f.Overlap(s.Box) <= 0.3)) return false;
        if (s.Auto) RenameFaces(new[] { s }, name);
        else
        {
            _db.AddFaceMark("reject", s.Item.Id, s.Name, Box(s.Box) + "|");
            RenameFaces(new[] { new PersonSuggestion(s.Item, s.Box, "", 0, false, s.Print) }, name);
        }
        if (_suggestByPhoto.TryGetValue(s.Item.Id, out var list)) _suggestByPhoto[s.Item.Id] = list.Where(x => x != s).ToList();
        Suggestions = _suggestions.Where(x => x != s).ToList();
        AutoAdded = _autoAdded.Where(x => x != s).ToList();
        MatchFaces();
        return true;
    }

    /// <summary>The face cut out of its photo, about <paramref name="size"/> pixels, for the suggestions list.</summary>
    public static Task<BitmapSource?> FaceCropAsync(PersonSuggestion s, int size) => FaceAi.CropAsync(s.Item.Path, s.Box, size);
}
