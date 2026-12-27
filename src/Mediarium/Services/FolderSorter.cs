using System.Text.RegularExpressions;
using Mediarium.Models;

namespace Mediarium.Services;

/// <summary>What happens to the photos of a folder when the whole archive is arranged.</summary>
public enum FolderUse
{
    /// <summary>The folder is an event or album: "2016\Kapadokya".</summary>
    Album = 0,
    /// <summary>The folder's name says nothing about an event (a phone, a person, a date): "2017\Ayşe".</summary>
    People = 1,
    /// <summary>Leave these photos where they are.</summary>
    Stay = 2,
}

/// <summary>
/// Guesses from a photo folder's name what it is, so that an archive of mixed folders (phones, people, dates, events)
/// can be arranged in one go. Only a suggestion: the user sees and changes it before anything moves.
/// </summary>
public static partial class FolderSorter
{
    private enum Part { Event, Person, Plain, Stay }

    // A folder with one of these anywhere in its name was made by a device or a program.
    private static readonly string[] Device =
        { "icloud", "iphone", "ipad", "android", "samsung", "huawei", "xiaomi", "dcim", "whatsapp", "instagram", "snapchat", "aygitindan", "film rulosu", "camera roll", "google photos", "google fotograflar" };
    // A folder named only with these (and numbers) says nothing about what is in it.
    private static readonly HashSet<string> PlainWords = new()
    {
        "foto", "fotolar", "fotograf", "fotograflar", "fotograflari", "fotos", "photo", "photos", "resim", "resimler", "resimlerim", "picture", "pictures", "image", "images",
        "kamera", "camera", "download", "downloads", "indirilenler", "favoriler", "favori", "favorites", "yeni", "klasor", "new", "folder", "eski", "old", "all", "tum", "diger", "other",
        "karisik", "scan", "scans", "scanned", "taranan", "taranmis", "video", "videos", "videolar", "yedek", "backup", "son", "files",
    };
    private static readonly HashSet<string> Family = new()
    {
        "annem", "babam", "anne", "baba", "abim", "ablam", "kardesim", "esim", "karim", "kocam", "kizim", "oglum", "anneannem", "babaannem", "dedem", "halam", "teyzem", "amcam", "dayim",
        "ben", "mom", "dad", "me",
    };
    private static readonly string[] Papers = { "belge", "evrak", "fatura", "logo", "avatar", "ekran goruntu", "screenshot", "onemli bilgi", "document" };

    [GeneratedRegex(@"\s*[&+,;]\s*|\s+(?:ve|and|ile)\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Between();
    [GeneratedRegex(@"(?<!\d)((?:19|20)\d\d)(?!\d)")] private static partial Regex AnyYear();
    [GeneratedRegex(@"^\d{3}[A-Z0-9_]{5}$")] private static partial Regex CameraFolder(); // "100CASIO", "102APPLE"
    [GeneratedRegex(@"[^\p{L}]+")] private static partial Regex NotLetters();

    /// <summary>Lower case without accents, so "Fotoğraflar" and "FOTOĞRAFLARI" are found by one word.</summary>
    private static string Plain(string s)
    {
        var d = TextFold.Fold(s).Normalize(System.Text.NormalizationForm.FormD);
        return string.Concat(d.Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark));
    }

    /// <summary>Names a folder can be recognised by — each person's full name and first name — with the person's name ("" when several share it).</summary>
    public static Dictionary<string, string> PeopleNames(IEnumerable<string> people)
    {
        var all = people.Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        var known = new Dictionary<string, string>();
        foreach (var p in all) known[Plain(p)] = p;
        foreach (var g in all.Where(p => p.Contains(' ')).GroupBy(p => Plain(p).Split(' ')[0]).Where(g => g.Key.Length >= 3))
            known.TryAdd(g.Key, g.Count() == 1 ? g.First() : "");
        return known;
    }

    private static List<string> Who(string name) =>
        Between().Split(name).Select(w => string.Join(" ", NotLetters().Split(w).Where(x => x.Length > 0))).Where(w => w.Length > 0).ToList();

    /// <summary>"Veli &amp; Ayşe" → "Ayşe Ak &amp; Veli Ak", the folder of these people's other photos; unchanged when one of them is not known for sure.</summary>
    private static string FullNames(string folder, Dictionary<string, string> people)
    {
        var full = Who(folder).Select(w => people.GetValueOrDefault(Plain(w)) ?? "").ToList();
        return full.Count == 0 || full.Contains("") ? folder : Organizer.PeopleFolder(full);
    }

    private static Part Kind(string name, Dictionary<string, string> people)
    {
        var s = Plain(name).Trim();
        if (s.StartsWith('.')) return Part.Stay;
        if (Papers.Any(p => s.Contains(p))) return Part.Stay;
        if (CameraFolder().IsMatch(name) || Device.Any(d => s.Contains(d))) return Part.Plain;
        var words = NotLetters().Split(s).Where(w => w.Length > 0).ToList();
        if (words.Count == 0 || words.All(PlainWords.Contains)) return Part.Plain;
        var who = Who(s);
        return who.Count > 0 && who.All(w => Family.Contains(w) || people.ContainsKey(w)) ? Part.Person : Part.Event;
    }

    /// <summary>The suggestion for one folder (its path inside the photo folder).</summary>
    /// <returns>What to do; the album's name — or, for <see cref="FolderUse.People"/>, the folder for photos with nobody named in them — and the event's year (0 = each photo's own).</returns>
    public static (FolderUse Use, string Name, int Year) Guess(string folder, Dictionary<string, string> people)
    {
        var parts = folder.Split('\\', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count > 0 && FolderRoles.IsYearFolder(parts[0])) parts.RemoveAt(0);
        var kinds = parts.Select(p => (Name: FolderRoles.CleanName(p), Kind: Kind(p, people))).ToList();
        if (kinds.Any(k => k.Kind == Part.Stay)) return (FolderUse.Stay, "", 0);
        if (kinds.Any(k => k.Kind == Part.Event))
        {
            // "Yayla\Aile" is the album "Yayla - Aile"; a person's folder above the event ("Ayşe\Kampta") is left out.
            var from = kinds.FindIndex(k => k.Kind == Part.Event);
            var named = kinds.Skip(from).Where(k => k.Kind != Part.Plain).Select(k => k.Name).ToList();
            var year = named.SelectMany(n => AnyYear().Matches(n)).Select(x => int.Parse(x.Value)).Where(y => y <= DateTime.Now.Year).Distinct().ToList();
            if (year.Count != 1) return (FolderUse.Album, string.Join(" - ", named), 0);
            // "2016 Kapadokya" goes to "2016\Kapadokya", not "2016\2016 Kapadokya".
            named = named.Select(n => Regex.Replace(n, $@"^{year[0]}[\s\-_.,]+(?=\p{{L}})|(?<=\p{{L}})[\s\-_.,]*{year[0]}$", "")).ToList();
            return (FolderUse.Album, string.Join(" - ", named), year[0]);
        }
        return (FolderUse.People, kinds.LastOrDefault(k => k.Kind == Part.Person).Name is { } who ? FullNames(who, people) : "", 0);
    }

    /// <summary>The year one of the folders is named after ("Telefon\2016\01"), or 0.</summary>
    public static int YearInPath(string folder) => folder.Split('\\').Select(FolderRoles.YearOfFolder).LastOrDefault(y => y > 0);

    /// <summary>What one photo of the folder gets. Its own album and year (typed by the user or stored in the file) are kept.</summary>
    /// <param name="over">The user changed the row of a folder this photo was put in because of those values: the row counts, not they.</param>
    public static PlaceChange Change(MediaItem m, string folder, FolderUse use, string name, int year, bool over = false)
    {
        // An emptied album box is an answer too: "this one has no album".
        var emptied = m.UserFields.Contains(Fields.Album) && m.UserValues.GetValueOrDefault(Fields.Album) is not { Count: > 0 };
        var own = m.UserFields.Contains(Fields.Album) ? m.UserValues.GetValueOrDefault(Fields.Album)
            : m.FileValues.GetValueOrDefault(Fields.Album)?.Where(a => !MediaItem.IgnoredValues[m.Kind].Contains(a)).ToList();
        var album = !over && own is { Count: > 0 } ? own[0] : !over && emptied ? ""
            : use == FolderUse.Album ? name.Trim()
            : Organizer.PeopleFolder(m).Length > 0 ? "" : name.Trim();
        int? y = !over && m.UserFields.Contains(Fields.Year) ? null : year > 0 && use == FolderUse.Album ? year
            : m.Year == 0 && YearInPath(folder) is > 0 and var hint ? hint : null;
        return new PlaceChange(album, y);
    }
}
