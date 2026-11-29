using System.Diagnostics;
using System.Globalization;
using System.Text;
using Mediarium.Models;

namespace Mediarium.Services;

/// <summary>
/// Reads the tags already stored inside video files, so information entered elsewhere
/// (Windows Explorer, other taggers, converters) shows up in the app. Only reads.
/// The file's title is not used: in real libraries it is mostly recorder or website junk.
/// </summary>
public static class FileTagReader
{
    /// <summary>Reads tags into the item's FileValues/FileRating. Returns false if the file could not be read.</summary>
    public static bool Read(MediaItem m, string? ffprobe)
    {
        FileTags? t = null;
        try
        {
            if (FileTagWriter.CanWrite(m.Path) || m.Kind == MediaKind.Photo) t = FileTagWriter.Read(m.Path); // MP4/MOV/WMV and pictures: Windows properties
            else if (ffprobe != null) t = ReadWithFfprobe(m.Path, ffprobe);              // MKV and others
        }
        catch { return false; }

        m.FileValues.Clear();
        m.FileRating = 0;
        if (t != null)
        {
            var folders = new HashSet<string>(m.Segments.Select(s => FolderRoles.CleanName(s.Name)), StringComparer.OrdinalIgnoreCase);
            Put(m, Fields.Artist, t.Artists, folders);
            Put(m, Fields.Genre, t.Genres, folders);
            Put(m, Fields.Group, string.IsNullOrWhiteSpace(t.Group) ? Array.Empty<string>() : t.Group!.Split(';'), folders);
            // Photos: people and album are also stored as keywords (for other programs); they are not real tags here.
            var tags = m.IsPhoto
                ? t.Tags.Where(k => !t.Artists.Contains(k, StringComparer.OrdinalIgnoreCase)
                                    && !m.Get(Fields.Album).Contains(k, StringComparer.OrdinalIgnoreCase)).ToArray()
                : t.Tags;
            Put(m, Fields.Tag, tags, folders);
            Put(m, Fields.Album, string.IsNullOrWhiteSpace(t.Album) ? Array.Empty<string>() : t.Album!.Split(';'), folders);
            m.FileRating = Math.Clamp(t.Rating, 0, 5);
            m.Taken = t.Taken;
            m.Camera = t.Camera;
        }
        m.TagsRead = true;
        return true;
    }

    private static void Put(MediaItem m, string field, IEnumerable<string> values, HashSet<string> folders)
    {
        var list = new List<string>();
        foreach (var raw in values)
        {
            var v = raw.Trim();
            // A value equal to one of the item's folder names already comes from the folder (and follows its role).
            if (IsJunk(v) || folders.Contains(v) || list.Contains(v, StringComparer.OrdinalIgnoreCase)) continue;
            list.Add(v);
        }
        if (list.Count > 0) m.FileValues[field] = list;
    }

    /// <summary>Values that are clearly not artist/genre/tag names: empty, punctuation only, software or website names.</summary>
    public static bool IsJunk(string v)
    {
        if (v.Length < 2 || !v.Any(char.IsLetter)) return true;
        var l = v.ToLowerInvariant();
        string[] junk = { "converter", "encoder", "encoded", "lavf", "handbrake", "ffmpeg", "bandicam", "www.", "http", ".com", ".net", ".org", "video downloader", "recorder" };
        return junk.Any(l.Contains);
    }

    private static FileTags ReadWithFfprobe(string path, string ffprobe)
    {
        var psi = new ProcessStartInfo(ffprobe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "-v", "error", "-show_entries", "format_tags", "-of", "default=nw=1", path }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardInput.Close();
        _ = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(60_000)) { try { p.Kill(true); } catch { } }

        var t = new FileTags();
        List<string> artists = new(), genres = new(), keywords = new();
        foreach (var line in output.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith("TAG:")) continue;
            var kv = line[4..].Split('=', 2);
            if (kv.Length != 2) continue;
            var key = kv[0].ToLowerInvariant(); // invariant: "ARTIST" must not become "artıst" on Turkish Windows
            var val = kv[1];
            switch (key)
            {
                case "artist": artists.AddRange(SplitMulti(val)); break;
                case "genre": genres.AddRange(SplitMulti(val)); break;
                case "keywords": keywords.AddRange(val.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                case "publisher": t.Group = val; break;
                case "album": t.Album = val; break;
                case "rating":
                    if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var r))
                        t.Rating = (int)Math.Round(r <= 5 ? r : r <= 10 ? r / 2 : r / 20); // 0-5, 0-10 or 0-100 scales
                    break;
            }
        }
        t.Artists = artists.ToArray();
        t.Genres = genres.ToArray();
        t.Tags = keywords.ToArray();
        return t;
    }

    /// <summary>FFmpeg joins repeated tags with ";".</summary>
    private static IEnumerable<string> SplitMulti(string v) =>
        v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
