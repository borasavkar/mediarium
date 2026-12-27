using Mediarium.Models;
using Mediarium.Services;

namespace Mediarium.ViewModels;

/// <summary>One entry of the training window's list: a person, or (null name) the faces without a name.</summary>
public sealed record TrainPerson(string? Name, int Faces, int Checked)
{
    /// <summary>The entry for names that are probably wrong (of all people).</summary>
    public bool Suspects { get; init; }
    /// <summary>The entry for the faces the user doesn't want to be asked about.</summary>
    public bool Ignored { get; init; }
    public string Title => Suspects ? "⚡ Şüpheli adlar" : Ignored ? "Yok sayılanlar" : Name ?? "İsimsiz yüzler";
    public string Note => Suspects ? (Faces < 0 ? "toplu düzeltme" : $"{Faces:N0} yüz · toplu düzeltme")
        : Name == null ? $"{Faces:N0} yüz" + (Ignored ? " · sorulmaz" : "")
        : $"{Faces:N0} yüz · " + (Checked >= FaceMatcher.TrainedFrom ? $"{Checked:N0} doğrulandı" : Checked > 0 ? $"yalnız {Checked:N0} doğrulandı" : "eğitilmedi");
    public bool Trained => Name != null && Checked >= FaceMatcher.TrainedFrom;
}

/// <summary>Faces that look alike, shown as one row; the user answers for all of them at once.</summary>
public sealed class FaceGroup
{
    public required string? Name { get; init; }
    /// <summary>The most typical faces first.</summary>
    public required List<PersonSuggestion> Faces { get; init; }
    /// <summary>The leftovers: faces that fit no group. They can only be looked at one by one.</summary>
    public bool Mixed { get; init; }
    public bool Checked { get; init; }
    /// <summary>Faces that are not asked about.</summary>
    public bool Ignored { get; init; }
    /// <summary>Who else this group looks like (or, for unnamed faces, who it may be).</summary>
    public string? LooksLike { get; init; }

    /// <summary>These names are probably wrong; <see cref="MoveTo"/> is the right one, or null when it is nobody known.</summary>
    public bool Suspect { get; init; }
    public string? MoveTo { get; init; }

    /// <summary>The same row with other faces.</summary>
    public FaceGroup With(List<PersonSuggestion> faces) => new()
        { Name = Name, Faces = faces, Mixed = Mixed, Checked = Checked, Ignored = Ignored, LooksLike = LooksLike, Suspect = Suspect, MoveTo = MoveTo };

    private List<PersonSuggestion>? _samples;
    /// <summary>A few faces from the most typical to the least, so that a wrong one among them shows.</summary>
    public List<PersonSuggestion> Samples => _samples ??=
        Faces.Count <= 8 ? Faces : Enumerable.Range(0, 8).Select(i => Faces[i * (Faces.Count - 1) / 7]).ToList();

    public bool CanAnswer => !Mixed;
    public bool CanConfirm => !Mixed && Name != null && !Checked && !Suspect;
    /// <summary>Taking the name off is an extra choice, unless it is already the suggested correction.</summary>
    public bool CanRemove => !Mixed && !(Suspect && MoveTo == null);
    public string FixText => MoveTo != null ? $"✓ {MoveTo} yap" : "✓ Adı kaldır";
    public string KeepText => $"Doğru, {Name}";
    public string Title => Suspect ? (MoveTo != null ? $"{Name} → {MoveTo}" : Name!) + $" · {Faces.Count:N0} yüz"
        : Mixed ? $"Tek tük yüzler ({Faces.Count:N0})" : $"{Faces.Count:N0} yüz" + (Checked ? " · ✓ doğrulandı" : "");
    public string Hint => Suspect ? (MoveTo != null ? $"Adı {Name}, ama {MoveTo} adlı kişiye daha çok benziyor." : $"Doğruladığınız {Name} yüzlerine benzemiyor.")
        : Mixed ? "Hiçbir gruba benzemeyenler. \"Tek tek bak\" ile seçip düzeltebilirsiniz."
        : LooksLike == null ? ""
        : Name == null ? $"{LooksLike} olabilir."
        : $"Dikkat: {LooksLike} adlı kişiye de benziyor; biri yanlış olabilir.";
    public bool Warn => !Mixed && !Suspect && Name != null && LooksLike != null;
    public string YesText => $"✓ Evet, {Name}";
    public string NoText => Ignored ? "Yeniden sor" : Name == null ? "Yok say" : $"✗ {Name} değil";
    public string OtherText => Name == null ? "İsim ver…" : "Başka biri…";
}

public sealed partial class MainViewModel
{
    /// <summary>Called before the training window opens: half-finished edits are saved, so they don't get lost or in the way.</summary>
    public void PrepareTraining()
    {
        if (Edit.IsDirty) SaveEdit(offerMove: false);
    }

    /// <summary>Every face found in the photos with the name it has now ("" = none).</summary>
    /// <param name="ignored">Instead, the unnamed faces that are not asked about: those the user ignored and others that look like them.</param>
    private List<PersonSuggestion> AllFaces(bool ignored = false)
    {
        var list = new List<PersonSuggestion>();
        if (_found == null) return list;
        var marks = _db.FaceMarks("reject").Where(r => r.Name == Nobody).ToLookup(r => r.MediaId, r => FaceBox.Parse(r.Box));
        foreach (var m in FacePhotos())
        {
            if (!_found.TryGetValue(m.Id, out var faces) || faces.Count == 0) continue;
            var named = m.Faces;
            var far = FaceBox.FarAway(faces.Select(f => f.Box), m.Width, m.Height);
            foreach (var (box, print) in faces)
            {
                var name = named.Where(n => n.HasName && n.Overlap(box) > 0.3).OrderByDescending(n => n.Overlap(box)).FirstOrDefault()?.Name.Trim() ?? "";
                if (name.Length > 0 ? ignored
                    : far(box) || ignored != (_alike.Contains(print) || marks[m.Id].Any(b => b != null && b.Overlap(box) > 0.5))) continue;
                list.Add(new PersonSuggestion(m, box, name, 0, true, print));
            }
        }
        return list;
    }

    /// <summary>Looks again which unnamed faces are like the ignored ones (answers given since the last comparison count).</summary>
    private async Task FindAlikeAsync(FaceMatcher matcher)
    {
        var before = _alike.ToList();
        _alike.Clear();
        var open = AllFaces();
        _alike.UnionWith(before); // the lists stay as they are until the answer is there
        var asked = _db.FaceMarks("reject").Where(r => r.Name == Asked).ToLookup(r => r.MediaId, r => FaceBox.Parse(r.Box));
        var people = open.Where(f => f.Name.Length == 0).Select(f => f.Item).Distinct().ToDictionary(m => m, m => m.Get(Fields.Artist).ToList());
        var alike = await Task.Run(() => open.Where(f => f.Name.Length == 0 && !asked[f.Item.Id].Any(b => b != null && b.Overlap(f.Box) > 0.5)).AsParallel()
            .Where(f => matcher.LooksIgnored(f.Print!, f.Item.Id, matcher.Best(f.Print!, f.Item.Id, n => people[f.Item].Contains(n, TextFold.Names))?.Score ?? 0))
            .Select(f => f.Print!).ToList());
        _alike.Clear();
        _alike.UnionWith(alike);
    }

    /// <summary>Tells which faces of a list shown earlier still belong there: not named, renamed or ignored since.</summary>
    /// <param name="ignored">The list is the one of the ignored faces.</param>
    /// <param name="alike">Look first for faces that are like the ones just ignored.</param>
    public async Task<Func<PersonSuggestion, bool>> StillThereAsync(bool ignored, bool alike)
    {
        if (alike) await FindAlikeAsync(await MatcherAsync());
        var now = AllFaces(ignored).ToLookup(f => f.Item.Id, f => (f.Box, f.Name));
        return f => _found?.ContainsKey(f.Item.Id) != true // being looked at again: unknown for the moment
                    || now[f.Item.Id].Any(n => TextFold.Same(n.Name, f.Name) && n.Box.Overlap(f.Box) > 0.5);
    }

    /// <summary>Where the faces are that the user has checked, by photo and name.</summary>
    private static ILookup<(long, string), FaceBox> CheckedFaces(List<(long MediaId, string Name, string Box, float[] Print)> sure) =>
        sure.Select(s => (Key: (s.MediaId, TextFold.Fold(s.Name.Trim())), Box: FaceBox.Parse(s.Box))).Where(s => s.Box != null).ToLookup(s => s.Key, s => s.Box!);

    private static bool IsChecked(ILookup<(long, string), FaceBox> known, long id, string name, FaceBox box) =>
        known[(id, TextFold.Fold(name.Trim()))].Any(b => b.Overlap(box) > 0.3);

    private static bool IsChecked(ILookup<(long, string), FaceBox> known, PersonSuggestion f) => IsChecked(known, f.Item.Id, f.Name, f.Box);

    private static (long, string) KeyOf(PersonSuggestion s) => (s.Item.Id, TextFold.Fold(s.Name));

    public List<TrainPerson> TrainPeople()
    {
        var known = CheckedFaces(_db.SureFaces());
        var faces = AllFaces();
        var list = faces.Where(f => f.Name.Length > 0).GroupBy(f => f.Name, TextFold.Names)
            .Select(g => new TrainPerson(g.Key, g.Count(), g.Count(f => IsChecked(known, f))))
            .OrderByDescending(p => p.Faces).ToList();
        var open = faces.Count(f => f.Name.Length == 0);
        var ignored = AllFaces(ignored: true).Count;
        if (ignored > 0) list.Insert(0, new TrainPerson(null, ignored, 0) { Ignored = true });
        if (open > 0) list.Insert(0, new TrainPerson(null, open, 0));
        if (list.Any(p => p.Trained)) list.Insert(0, new TrainPerson(null, -1, 0) { Suspects = true });
        return list;
    }

    /// <summary>One person's faces (or the unnamed ones) in groups of faces that look alike.</summary>
    public async Task<List<FaceGroup>> GroupFacesAsync(string? name, bool ignored = false)
    {
        var matcher = await MatcherAsync();
        if (name == null) await FindAlikeAsync(matcher);
        var faces = AllFaces(ignored).Where(f => TextFold.Same(f.Name, name ?? "")).ToList();
        var known = CheckedFaces(_db.SureFaces());
        return await Task.Run(() =>
        {
            var groups = new List<FaceGroup>();
            var rest = new List<PersonSuggestion>();
            // Faces already checked stay out of the grouping: an answered group must not come back because of a new face.
            var done = faces.Where(f => name != null && IsChecked(known, f)).ToList();
            var open = faces.Except(done).ToList();
            var prints = open.Select(f => f.Print!).ToList();
            foreach (var g in FaceMatcher.Join(prints, FaceMatcher.Group(prints, FaceMatcher.SameGroup), FaceMatcher.SameMiddle))
            {
                var members = g.Select(i => open[i]).ToList();
                if (members.Count < 3) { rest.AddRange(members); continue; }
                // Who else do they look like? Asked for a few faces; most of them have to agree.
                var some = members.Count <= 9 ? members : Enumerable.Range(0, 9).Select(i => members[i * (members.Count - 1) / 8]).ToList();
                var like = some
                    .Select(f => matcher.Best(f.Print!, f.Item.Id, n => TextFold.Same(n, name))?.Person.Name)
                    .Where(n => n != null).GroupBy(n => n).Where(x => x.Count() * 2 > some.Count)
                    .OrderByDescending(x => x.Count()).FirstOrDefault()?.Key;
                groups.Add(new FaceGroup { Name = name, Faces = members, LooksLike = like, Ignored = ignored });
            }
            var result = groups.OrderByDescending(g => g.Faces.Count).ToList();
            if (rest.Count > 0)
            {
                // The least like the person first: those are the ones worth looking at.
                if (name != null) rest = rest.OrderBy(f => matcher.Score(name, f.Print!, f.Item.Id)).ToList();
                result.Add(new FaceGroup { Name = name, Faces = rest, Mixed = true, Ignored = ignored });
            }
            // The checked ones last, the least typical first: a wrong one can still be picked out.
            if (done.Count > 0)
                result.Add(new FaceGroup { Name = name, Checked = true, Faces = done.OrderBy(f => matcher.Score(name!, f.Print!, f.Item.Id)).ToList() });
            return result;
        });
    }

    /// <summary>"Yes, all of these are them": they become the examples of the person. Nothing changes in the photos.</summary>
    public void ConfirmFaces(IReadOnlyList<PersonSuggestion> faces)
    {
        Teach(faces);
        _db.RemoveFaceAutos(faces.Select(f => (f.Item.Id, (string?)f.Name)));
    }

    /// <summary>Takes the name off faces and, if given, puts another one on them. The old name is remembered as wrong for
    /// these faces; with a new name they become examples of that person.</summary>
    public void RenameFaces(IReadOnlyList<PersonSuggestion> faces, string newName)
    {
        newName = newName.Replace(";", ",").Trim();
        ChangeNames(faces.Select(f => (f, newName)).ToList(), teach: true,
            newName.Length > 0 ? $"{faces.Count:N0} yüze \"{newName}\" adı verildi" : $"{faces.Count:N0} yüzden isim kaldırıldı");
    }

    /// <summary>Corrects doubtful names the way their groups say. The faces were not looked at one by one, so nothing is learnt
    /// from them, and a name given here counts as added by the app.</summary>
    public void FixSuspects(IEnumerable<FaceGroup> groups)
    {
        var changes = groups.Where(g => g.Suspect).SelectMany(g => g.Faces.Select(f => (f, g.MoveTo ?? ""))).ToList();
        ChangeNames(changes, teach: false, $"{changes.Count:N0} yüzün adı düzeltildi");
    }

    private sealed record NamesBefore(long Id, List<string>? Artist, List<string>? Faces, List<string> ArtistAfter, List<string> FacesAfter);
    private sealed record FaceUndo(List<NamesBefore> Items, List<Data.LibraryDb.FaceRow> Removed, List<Data.LibraryDb.FaceRow> Added);

    /// <summary>The user's own values for a field, or null when they never edited it.</summary>
    private static List<string>? UserList(MediaItem m, string field) =>
        m.UserFields.Contains(field) ? m.UserValues.GetValueOrDefault(field)?.ToList() ?? new() : null;

    /// <summary>Changes the names of faces (empty = none) in one go: saved, written into the files like any edit, and undoable.</summary>
    private void ChangeNames(IReadOnlyList<(PersonSuggestion Face, string Name)> changes, bool teach, string what)
    {
        if (changes.Count == 0) return;
        var rowsBefore = _db.FaceRows(changes.Select(c => c.Face.Item.Id).ToHashSet());
        var before = new List<NamesBefore>();
        var items = new List<MediaItem>();
        var sure = new List<(long, string, string, float[])>();
        var auto = new List<(long, string, string)>();
        foreach (var g in changes.GroupBy(c => c.Face.Item))
        {
            var m = g.Key;
            var (oldArtist, oldFaces) = (UserList(m, Fields.Artist), UserList(m, Fields.Faces));
            var boxes = m.Faces.ToList();
            var people = m.Get(Fields.Artist).ToList();
            foreach (var (f, _) in g.Where(c => c.Face.Name.Length > 0))
            {
                boxes.Remove(NamedBox(f));
                // The person stays if another face in this photo has the name.
                if (!boxes.Any(b => TextFold.Same(b.Name.Trim(), f.Name)))
                    people.RemoveAll(p => TextFold.Same(p, f.Name));
            }
            // New names after all old ones are gone: two people may be swapped in one photo.
            foreach (var (f, name) in g.Where(c => c.Name.Length > 0))
            {
                var box = f.Box with { Name = name };
                boxes.Add(box);
                if (!people.Contains(name, TextFold.Names)) people.Add(name);
                if (!teach) auto.Add((m.Id, name, box.Serialize()));
                else if (f.Print != null) sure.Add((m.Id, name, box.Serialize(), f.Print));
            }
            m.UserFields.Add(Fields.Artist);
            m.UserValues[Fields.Artist] = people;
            m.UserFields.Add(Fields.Faces);
            m.UserValues[Fields.Faces] = boxes.Select(b => b.Serialize()).ToList();
            m.RefreshComputed();
            items.Add(m);
            before.Add(new NamesBefore(m.Id, oldArtist, oldFaces, m.UserValues[Fields.Artist].ToList(), m.UserValues[Fields.Faces].ToList()));
        }
        var named = changes.Select(c => c.Face).Where(f => f.Name.Length > 0).ToList();
        var reject = teach ? named.Select(f => (f.Item.Id, f.Name, Box(f.Box) + "|")).ToList() : new();
        _db.AddFaceMarks("reject", reject);
        _db.RemoveFaceAutos(named.Select(f => (f.Item.Id, (string?)f.Name)));
        _db.AddFaceMarks("auto", auto);
        KeepFacePrints(items);
        _db.AddSureFaces(sure);
        var had = rowsBefore.Select(r => (r.Table, r.MediaId, r.Name, r.Box)).ToHashSet();
        var added = reject.Select(r => new Data.LibraryDb.FaceRow("face_reject", r.Item1, r.Item2, r.Item3))
            .Concat(sure.Select(s => new Data.LibraryDb.FaceRow("face_sure", s.Item1, s.Item2, s.Item3)))
            .Concat(auto.Select(s => new Data.LibraryDb.FaceRow("face_auto", s.Item1, s.Item2, s.Item3)))
            .Where(r => !had.Contains((r.Table, r.MediaId, r.Name, r.Box))).ToList();
        _db.SaveFaceUndo(what, System.Text.Json.JsonSerializer.Serialize(new FaceUndo(before, rowsBefore, added)));
        SaveFaceChanges(items, what);
        Notify(nameof(FaceUndoText));
    }

    /// <summary>
    /// Gives a person another name in all photos. When someone already has that name, the two become one person. Everything
    /// learnt about the faces stays. Photos in which both names are on different faces are left alone: those are two people.
    /// </summary>
    public (int Changed, int Skipped) RenamePerson(string oldName, string newName)
    {
        newName = newName.Replace(";", ",").Trim();
        if (newName.Length == 0 || newName == oldName) return (0, 0);
        var join = !TextFold.Same(oldName, newName);
        var before = new List<NamesBefore>();
        var items = new List<MediaItem>();
        var skipped = new HashSet<long>();
        var all = new HashSet<long>();
        foreach (var m in _all.Where(m => m.IsPhoto && m.Id > 0))
        {
            all.Add(m.Id);
            var people = m.Get(Fields.Artist);
            var faces = m.Faces;
            if (!people.Any(p => TextFold.Same(p, oldName)) && !faces.Any(f => TextFold.Same(f.Name, oldName))) continue;
            if (m.Missing || !InLibrary(m)) { skipped.Add(m.Id); continue; }
            if (join && faces.Any(f => TextFold.Same(f.Name, oldName)) && faces.Any(f => TextFold.Same(f.Name, newName))) { skipped.Add(m.Id); continue; }
            var newPeople = people.Select(p => TextFold.Same(p, oldName) ? newName : p).Distinct(TextFold.Names).ToList();
            var newFaces = faces.Select(f => (TextFold.Same(f.Name, oldName) ? f with { Name = newName } : f).Serialize()).ToList();
            if (newPeople.SequenceEqual(people) && newFaces.SequenceEqual(faces.Select(f => f.Serialize()))) continue;
            var (oldArtist, oldFaces) = (UserList(m, Fields.Artist), UserList(m, Fields.Faces));
            m.UserFields.Add(Fields.Artist);
            m.UserValues[Fields.Artist] = newPeople;
            if (faces.Count > 0) { m.UserFields.Add(Fields.Faces); m.UserValues[Fields.Faces] = newFaces; }
            m.RefreshComputed();
            items.Add(m);
            before.Add(new NamesBefore(m.Id, oldArtist, oldFaces, newPeople.ToList(), m.Get(Fields.Faces).ToList()));
        }
        // The examples and answers move to the new name, also those about photos the person isn't in ("that's not X").
        var rows = _db.FaceRows(all).Where(r => TextFold.Same(r.Name, oldName) && !skipped.Contains(r.MediaId)).ToList();
        var renamed = rows.Select(r => r with { Name = newName, Box = r.Box[..(r.Box.IndexOf('|') + 1)] + (r.Table == "face_reject" ? "" : newName) }).ToList();
        _db.RestoreFaceRows(rows, renamed);
        var what = join ? $"\"{oldName}\" adı \"{newName}\" oldu" : $"Ad \"{newName}\" olarak düzeltildi";
        _db.SaveFaceUndo(what, System.Text.Json.JsonSerializer.Serialize(new FaceUndo(before, rows, renamed)));
        var shown = items.Count(m => !m.Archived);
        SaveFaceChanges(items, $"{what} ({shown:N0} fotoğraf)");
        Notify(nameof(FaceUndoText));
        return (shown, _all.Count(m => skipped.Contains(m.Id) && !m.Archived && !m.Missing && InLibrary(m)));
    }

    /// <summary>In how many photos (that are shown) a person is.</summary>
    public int PhotosOf(string name) => _all.Count(m => m.IsPhoto && !m.Archived && !m.Missing && InLibrary(m)
        && (m.Get(Fields.Artist).Any(p => TextFold.Same(p, name)) || m.Faces.Any(f => TextFold.Same(f.Name, name))));

    /// <summary>
    /// Forgets a person: the name leaves every photo, and the examples and answers about the face are dropped, so nobody is
    /// recognised as this person any more. The photos stay; the faces are unnamed again. Can be undone.
    /// </summary>
    public void DeletePerson(string name)
    {
        var before = new List<NamesBefore>();
        var items = new List<MediaItem>();
        var all = new HashSet<long>();
        // Also photos that are missing or whose folder was taken out: the person would come back with them.
        foreach (var m in _all.Where(m => m.IsPhoto && m.Id > 0))
        {
            all.Add(m.Id);
            var people = m.Get(Fields.Artist);
            var faces = m.Faces;
            var hasFace = faces.Any(f => TextFold.Same(f.Name, name));
            if (!hasFace && !people.Any(p => TextFold.Same(p, name))) continue;
            var (oldArtist, oldFaces) = (UserList(m, Fields.Artist), UserList(m, Fields.Faces));
            var left = people.Where(p => !TextFold.Same(p, name)).ToList();
            var leftFaces = faces.Where(f => !TextFold.Same(f.Name, name)).Select(f => f.Serialize()).ToList();
            m.UserFields.Add(Fields.Artist);
            m.UserValues[Fields.Artist] = left;
            if (hasFace) { m.UserFields.Add(Fields.Faces); m.UserValues[Fields.Faces] = leftFaces; }
            m.RefreshComputed();
            items.Add(m);
            before.Add(new NamesBefore(m.Id, oldArtist, oldFaces, left.ToList(), m.Get(Fields.Faces).ToList()));
        }
        var rows = _db.FaceRows(all).Where(r => TextFold.Same(r.Name, name)).ToList();
        _db.RestoreFaceRows(rows, Array.Empty<Data.LibraryDb.FaceRow>());
        var what = $"\"{name}\" kişisi silindi";
        _db.SaveFaceUndo(what, System.Text.Json.JsonSerializer.Serialize(new FaceUndo(before, rows, new())));
        SaveFaceChanges(items, $"{what} ({items.Count(m => !m.Archived && !m.Missing && InLibrary(m)):N0} fotoğraf)");
        Notify(nameof(FaceUndoText));
    }

    /// <summary>What "Geri al" in the training window would undo, or null.</summary>
    public string? FaceUndoText => _db.LastFaceUndo() is { } u
        ? $"{u.What} ({new DateTime(u.At, DateTimeKind.Utc).ToLocalTime():dd.MM.yyyy HH:mm})" : null;

    /// <summary>Puts the names back as they were before the last change. Photos edited since then keep their newer names.</summary>
    public void UndoFaces()
    {
        if (_db.LastFaceUndo() is not { } last) return;
        var undo = System.Text.Json.JsonSerializer.Deserialize<FaceUndo>(_db.FaceUndoData(last.At))!;
        var byId = _all.Where(m => m.Id > 0).GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
        var items = new List<MediaItem>();
        void Put(MediaItem m, string field, List<string>? values)
        {
            if (values == null) { m.UserFields.Remove(field); m.UserValues.Remove(field); }
            else { m.UserFields.Add(field); m.UserValues[field] = values; }
        }
        foreach (var b in undo.Items)
        {
            if (!byId.TryGetValue(b.Id, out var m) || !m.Get(Fields.Artist).SequenceEqual(b.ArtistAfter) || !m.Get(Fields.Faces).SequenceEqual(b.FacesAfter)) continue;
            Put(m, Fields.Artist, b.Artist);
            Put(m, Fields.Faces, b.Faces);
            m.RefreshComputed();
            items.Add(m);
        }
        // Photos edited since then are left alone (others may only have had an answer kept about them, not a name).
        var left = undo.Items.Select(b => b.Id).Except(items.Select(m => m.Id)).ToHashSet();
        _db.RestoreFaceRows(undo.Added.Where(r => !left.Contains(r.MediaId)), undo.Removed.Where(r => !left.Contains(r.MediaId)));
        _db.DropFaceUndo(last.At);
        var skipped = undo.Items.Count - items.Count;
        if (items.Count == 0) Status = "Geri alınacak fotoğraf kalmamış: adları o zamandan beri değişmiş.";
        else SaveFaceChanges(items, $"{items.Count:N0} fotoğrafta adlar eski haline getirildi" + (skipped > 0 ? $" ({skipped:N0} fotoğraf sonradan değiştiği için bırakıldı)" : ""));
        Notify(nameof(FaceUndoText));
    }

    /// <summary>
    /// Names that are probably wrong, judged by the faces the user has checked: the face looks like another trained person,
    /// or not at all like the (trained) person it is named after. Checked faces are never among them.
    /// </summary>
    /// <returns>The groups by old and new name, how many names fit the checked faces, and how many can't be told.</returns>
    public async Task<(List<FaceGroup> Groups, int Fit, int Unclear)> SuspectsAsync()
    {
        var faces = AllFaces();
        var known = CheckedFaces(_db.SureFaces());
        var matcher = await MatcherAsync();
        return await Task.Run(() =>
        {
            var trained = matcher.People.Where(p => p.Trained).Select(p => p.Name).ToHashSet(TextFold.Names);
            var open = faces.Where(f => f.Name.Length > 0 && !IsChecked(known, f)).ToList();
            var judged = open.AsParallel().AsOrdered().Select(f =>
            {
                var own = matcher.Score(f.Name, f.Print!, f.Item.Id);
                var other = matcher.Best(f.Print!, f.Item.Id, n => TextFold.Same(n, f.Name));
                var to = other is { Sure: true } o && o.Score >= own + FaceMatcher.AutoMargin ? o.Person.Name : null;
                return (Face: f, Own: own, To: to, Other: to == null ? 0 : other!.Value.Score, Wrong: trained.Contains(f.Name) && own < FaceMatcher.Not);
            }).ToList();
            // Nobody is twice in a photo: a name that a better face has, or that stays on another face there, can't be given.
            var moving = judged.Where(j => j.To != null).Select(j => j.Face).ToHashSet();
            var taken = faces.Where(f => f.Name.Length > 0 && !moving.Contains(f)).Select(KeyOf).ToHashSet();
            var move = new Dictionary<PersonSuggestion, string>();
            foreach (var j in judged.Where(j => j.To != null).OrderByDescending(j => j.Other))
                if (taken.Add((j.Face.Item.Id, TextFold.Fold(j.To!)))) move[j.Face] = j.To!;
            var groups = judged.Where(j => move.ContainsKey(j.Face)).GroupBy(j => (From: TextFold.Fold(j.Face.Name), To: move[j.Face]))
                .Select(g => new FaceGroup { Suspect = true, Name = g.First().Face.Name, MoveTo = g.Key.To, LooksLike = g.Key.To,
                    Faces = g.OrderByDescending(j => j.Other).Select(j => j.Face).ToList() })
                .Concat(judged.Where(j => j.Wrong && !move.ContainsKey(j.Face)).GroupBy(j => j.Face.Name, TextFold.Names)
                    .Select(g => new FaceGroup { Suspect = true, Name = g.Key, Faces = g.OrderBy(j => j.Own).Select(j => j.Face).ToList() }))
                .OrderByDescending(g => g.Faces.Count).ToList();
            var rest = judged.Where(j => !move.ContainsKey(j.Face) && !j.Wrong).ToList();
            var fit = rest.Count(j => j.To == null && j.Own >= FaceMatcher.Auto && trained.Contains(j.Face.Name));
            return (groups, fit, rest.Count - fit);
        });
    }

    /// <summary>Unnamed faces the user doesn't want to name (strangers, pictures on a wall): not shown or suggested again,
    /// and neither are faces in other photos that look like them.</summary>
    /// <param name="compare">Look at once for others like them (otherwise when the training window closes).</param>
    public void IgnoreFaces(IReadOnlyList<PersonSuggestion> faces, bool compare = false)
    {
        DropMarks(faces, Asked);
        _db.AddFaceMarks("reject", faces.Select(f => (f.Item.Id, Nobody, Box(f.Box) + "|")));
        var gone = faces.ToLookup(f => f.Item.Id, f => f.Box);
        bool Open(PersonSuggestion s) => !gone[s.Item.Id].Any(b => b.Overlap(s.Box) > 0.5);
        _suggestByPhoto = _suggestByPhoto.ToDictionary(kv => kv.Key, kv => kv.Value.Where(Open).ToList());
        if (!_suggestions.All(Open)) Suggestions = _suggestions.Where(Open).ToList();
        if (compare) MatchFaces();
    }

    /// <summary>Takes back <see cref="IgnoreFaces"/>: these faces are asked about again, whatever they look like.</summary>
    public void AskAgain(IReadOnlyList<PersonSuggestion> faces)
    {
        DropMarks(faces, Nobody);
        _db.AddFaceMarks("reject", faces.Select(f => (f.Item.Id, Asked, Box(f.Box) + "|")));
        foreach (var f in faces) _alike.Remove(f.Print!);
    }

    private void DropMarks(IReadOnlyList<PersonSuggestion> faces, string name)
    {
        var at = faces.ToLookup(f => f.Item.Id, f => f.Box);
        _db.RestoreFaceRows(_db.FaceMarks("reject").Where(r => r.Name == name && FaceBox.Parse(r.Box) is { } box && at[r.MediaId].Any(b => b.Overlap(box) > 0.5))
            .Select(r => new Data.LibraryDb.FaceRow("face_reject", r.MediaId, r.Name, r.Box)).ToList(), Array.Empty<Data.LibraryDb.FaceRow>());
    }

    /// <summary>What may be suggested for one face of a photo, after the user's earlier answers: null when the face is not asked about,
    /// otherwise whether a name was refused for it.</summary>
    public Func<FaceBox, float[], FaceMatcher, Func<string, bool>?> AnswersFor(MediaItem m)
    {
        var marks = _db.FaceMarks("reject").Where(r => r.MediaId == m.Id).Select(r => (r.Name, Box: FaceBox.Parse(r.Box))).Where(r => r.Box != null).ToList();
        return (box, print, matcher) =>
        {
            bool No(string name) => marks.Any(r => TextFold.Same(r.Name, name) && r.Box!.Overlap(box) > 0.5);
            return No(Nobody) || (!No(Asked) && matcher.LooksIgnored(print, m.Id, matcher.Best(print, m.Id, No)?.Score ?? 0)) ? null : No;
        };
    }

    /// <summary>After training: look at all photos again with the new examples.</summary>
    public void TrainingDone() => StartFaceScan();
}
