using System.Diagnostics;
using System.Text;
using System.Xml.Linq;

namespace Mediarium.Services;

/// <summary>
/// Writes tags into MKV files with MKVToolNix (mkvextract + mkvpropedit). Only the file's
/// global tags we manage are replaced (ARTIST, GENRE, KEYWORDS, PUBLISHER, ALBUM, RATING, TITLE);
/// any other tags already in the file are kept. The video and audio are not touched.
/// </summary>
public static class MkvTagWriter
{
    private static readonly string[] Managed = { "ARTIST", "GENRE", "KEYWORDS", "PUBLISHER", "ALBUM", "RATING" };

    // An installed MKVToolNix first; otherwise the copy inside Mediarium.exe (unpacked on first write).
    private static readonly Lazy<(string? PropEdit, string? Extract)> Installed =
        new(() => (ToolLocator.Find("mkvpropedit.exe"), ToolLocator.Find("mkvextract.exe")));

    public static bool UsesInstalled => Installed.Value.PropEdit != null && Installed.Value.Extract != null;
    public static string? InstalledDir => UsesInstalled ? Path.GetDirectoryName(Installed.Value.PropEdit) : null;
    public static bool Available => UsesInstalled || BundledTools.HasMkvToolNix;

    private static (string PropEdit, string Extract) Tools()
    {
        if (UsesInstalled) return (Installed.Value.PropEdit!, Installed.Value.Extract!);
        if (!BundledTools.HasMkvToolNix) throw new IOException("MKVToolNix bulunamadı.");
        var dir = BundledTools.MkvToolNixDir();
        return (Path.Combine(dir, "mkvpropedit.exe"), Path.Combine(dir, "mkvextract.exe"));
    }
    public static bool IsMkv(string path) => Path.GetExtension(path).Equals(".mkv", StringComparison.OrdinalIgnoreCase);

    public static void Write(string path, FileTags t)
    {
        var (propEdit, extract) = Tools();
        var tmp = Path.Combine(Path.GetTempPath(), $"mediarium-tags-{Guid.NewGuid():N}.xml");
        try
        {
            // 1. Current tags (the file may have none: then mkvextract writes nothing).
            Run(extract, path, "tags", tmp);
            XDocument doc;
            try { doc = File.Exists(tmp) && new FileInfo(tmp).Length > 0 ? Load(tmp) : NewDoc(); }
            catch { doc = NewDoc(); }

            // 2. The global tag = a <Tag> whose <Targets> point at nothing specific (or at the whole movie, 50).
            var root = doc.Root ?? throw new IOException("Etiket dosyası okunamadı.");
            var global = root.Elements("Tag").FirstOrDefault(IsGlobal);
            if (global == null)
            {
                global = new XElement("Tag", new XElement("Targets", new XElement("TargetTypeValue", 50)));
                root.Add(global);
            }
            global.Elements("Simple").Where(s => Managed.Contains((string?)s.Element("Name"), StringComparer.OrdinalIgnoreCase)).Remove();

            void Add(string name, string value) => global.Add(new XElement("Simple", new XElement("Name", name), new XElement("String", Clean(value))));
            // One tag with "a; b" rather than repeated tags: FFmpeg-based readers only keep the last of repeated names.
            if (t.Artists.Length > 0) Add("ARTIST", string.Join("; ", t.Artists));
            if (t.Genres.Length > 0) Add("GENRE", string.Join("; ", t.Genres));
            if (t.Tags.Length > 0) Add("KEYWORDS", string.Join(", ", t.Tags));
            if (!string.IsNullOrWhiteSpace(t.Group)) Add("PUBLISHER", t.Group!);
            if (!string.IsNullOrWhiteSpace(t.Album)) Add("ALBUM", t.Album!);
            if (t.Rating > 0) Add("RATING", t.Rating.ToString()); // Matroska: 0-5

            // Send mkvpropedit ONLY the global tag. With track tags in the same file it reads just the first
            // <Tag>, and when that is a track tag the file's global tags are wiped (seen on the second write).
            // Track tags are not touched by "--tags global:" anyway.
            new XDocument(new XElement("Tags", new XElement(global))).Save(tmp);

            // 3. Write them back. Title goes into the segment title, which players show.
            var args = new List<string> { path, "--tags", "global:" + tmp };
            if (t.Title != null) { args.Add("--edit"); args.Add("info"); args.Add("--set"); args.Add("title=" + t.Title); }
            var (code, output) = Run(propEdit, args.ToArray());
            if (code >= 2) throw new IOException("MKV dosyasına yazılamadı: " + FirstError(output));

            // 4. Check: read the tags back and make sure what we wrote is really there.
            File.Delete(tmp);
            Run(extract, path, "tags", tmp);
            var back = File.Exists(tmp) ? Load(tmp).Root?.Elements("Tag").FirstOrDefault(IsGlobal) : null;
            var expected = global.Elements("Simple")
                .Select(s => ((string?)s.Element("Name") ?? "", (string?)s.Element("String") ?? "")).ToList();
            var actual = back?.Elements("Simple")
                .Select(s => ((string?)s.Element("Name") ?? "", (string?)s.Element("String") ?? "")).ToHashSet() ?? new();
            if (expected.Any(e => !actual.Contains(e)))
                throw new IOException("MKV dosyasına yazılan bilgiler doğrulanamadı; dosyadaki etiketler beklenenden farklı.");
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }

    /// <summary>Some files hold control characters in their tags, which XML doesn't allow; mkvextract passes them on as they are.</summary>
    private static XDocument Load(string file) => XDocument.Parse(BadReference.Replace(Clean(File.ReadAllText(file)), ""));

    private static readonly System.Text.RegularExpressions.Regex BadReference =
        new(@"&#(x0*([0-8bcef]|1[0-9a-f])|0*([0-8]|1[124-9]|2[0-9]|3[01]));", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static string Clean(string s) => s.All(c => c >= ' ' || c is '\t' or '\n' or '\r') ? s : new string(s.Where(c => c >= ' ' || c is '\t' or '\n' or '\r').ToArray());

    private static XDocument NewDoc() => new(new XElement("Tags"));

    private static bool IsGlobal(XElement tag)
    {
        var targets = tag.Element("Targets");
        if (targets == null) return true;
        if (targets.Elements().Any(e => e.Name.LocalName.EndsWith("UID"))) return false; // tag for one track/chapter
        var type = (int?)targets.Element("TargetTypeValue");
        return type is null or 50;
    }

    private static string FirstError(string output) =>
        output.Split('\n').FirstOrDefault(l => l.Contains("Error", StringComparison.OrdinalIgnoreCase) || l.Contains("Hata"))?.Trim()
        ?? output.Trim();

    private static (int code, string output) Run(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(120_000)) { try { p.Kill(true); } catch { } throw new IOException("MKVToolNix yanıt vermedi."); }
        return (p.ExitCode, output + err.Result);
    }
}
