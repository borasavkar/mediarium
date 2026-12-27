using System.Diagnostics;
using System.Globalization;
using System.Text;
using Mediarium.Models;

namespace Mediarium.Services;

/// <summary>
/// Reads the tags already stored inside media files, so information entered elsewhere
/// (Windows Explorer, other taggers, converters) shows up in the app. Only reads.
/// A video's title is not used: in real libraries it is mostly recorder or website junk.
/// Music files are different: their title, track number and year are taken.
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
            else if (ffprobe != null) t = ReadWithFfprobe(m.Path, ffprobe, m.IsAudio);   // MKV, OGG, WAV and others
        }
        catch { return false; }

        // Put in place all at once at the end: the list may be reading the old values right now.
        var values = new Dictionary<string, List<string>>();
        var rating = 0;
        if (t != null)
        {
            // Music: the file's own values replace the folder's, so they are all kept (even one equal to a folder name).
            var folders = m.IsAudio ? new HashSet<string>()
                : new HashSet<string>(m.Segments.Select(s => FolderRoles.CleanName(s.Name)), StringComparer.OrdinalIgnoreCase);
            // A song without an artist of its own: the album artist.
            var artists = m.IsAudio && t.Artists.Length == 0 ? t.AlbumArtists : t.Artists;
            Put(values, Fields.Artist, artists, folders);
            Put(values, Fields.Genre, t.Genres, folders);
            Put(values, Fields.Group, string.IsNullOrWhiteSpace(t.Group) ? Array.Empty<string>() : t.Group!.Split(';'), folders);
            m.Position = t.Position;
            // The place written in the file, otherwise the one its position is in.
            var near = t.Position is { } p ? Places.NameOf(p.Lat, p.Lon) : null;
            if (m.IsPhoto && (t.Place ?? near) is { Length: > 0 } place) values[Fields.Place] = new() { place };
            // The place that is written as a keyword too (see MediaItem.PlaceIsOwn).
            var ownPlace = m.UserFields.Contains(Fields.Place) ? m.Get(Fields.Place)
                : t.Place != null && !string.Equals(t.Place, near, StringComparison.OrdinalIgnoreCase) ? new[] { t.Place } : Array.Empty<string>();
            // Photos: people, album and place are also stored as keywords (for other programs); they are not real tags here.
            // PNG/HEIC keep their people only as keywords, so the app's own people for the photo count too.
            var tags = m.IsPhoto
                ? t.Tags.Where(k => !t.Artists.Contains(k, StringComparer.OrdinalIgnoreCase)
                                    && !m.Get(Fields.Artist).Contains(k, StringComparer.OrdinalIgnoreCase)
                                    && !m.Get(Fields.Album).Contains(k, StringComparer.OrdinalIgnoreCase)
                                    && !ownPlace.Contains(k, StringComparer.OrdinalIgnoreCase)).ToArray()
                : t.Tags;
            Put(values, Fields.Tag, tags, folders);
            Put(values, Fields.Album, string.IsNullOrWhiteSpace(t.Album) ? Array.Empty<string>() : t.Album!.Split(';'), folders);
            rating = Math.Clamp(t.Rating, 0, 5);
            m.Taken = t.Taken;
            m.Camera = t.Camera;
            if (t.Faces.Length > 0) values[Fields.Faces] = t.Faces.Select(f => f.Serialize()).ToList();
            if (m.IsAudio)
            {
                if (!string.IsNullOrWhiteSpace(t.Title) && !IsJunk(t.Title.Trim())) values[Fields.FileTitle] = new() { t.Title.Trim() };
                if (t.Track > 0) values[Fields.Track] = new() { t.Track.ToString(CultureInfo.InvariantCulture) };
                if (t.Year is > 0 and < 10000) values[Fields.Year] = new() { t.Year.ToString(CultureInfo.InvariantCulture) };
            }
        }
        m.FileValues.Replace(values);
        m.FileRating = rating;
        m.TagsRead = true;
        return true;
    }

    private static void Put(Dictionary<string, List<string>> into, string field, IEnumerable<string> values, HashSet<string> folders)
    {
        var list = new List<string>();
        foreach (var raw in values)
        {
            var v = raw.Trim();
            // A value equal to one of the item's folder names already comes from the folder (and follows its role).
            if (IsJunk(v) || folders.Contains(v) || list.Contains(v, StringComparer.OrdinalIgnoreCase)) continue;
            list.Add(v);
        }
        if (list.Count > 0) into[field] = list;
    }

    /// <summary>Values that are clearly not artist/genre/tag names: empty, punctuation only, software or website names.</summary>
    public static bool IsJunk(string v)
    {
        if (v.Length < 2 || !v.Any(char.IsLetter)) return true;
        var l = v.ToLowerInvariant();
        string[] junk = { "converter", "encoder", "encoded", "lavf", "handbrake", "ffmpeg", "bandicam", "www.", "http", ".com", ".net", ".org", "video downloader", "recorder" };
        return junk.Any(l.Contains);
    }

    internal static FileTags ReadWithFfprobe(string path, string ffprobe, bool audio)
    {
        var psi = new ProcessStartInfo(ffprobe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        // OGG/Opus keep their tags on the audio stream rather than the file.
        foreach (var a in new[] { "-v", "error", "-show_entries", audio ? "format_tags:stream_tags" : "format_tags", "-of", "default=nw=1", path })
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardInput.Close();
        _ = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(60_000)) { try { p.Kill(true); } catch { } }

        var t = new FileTags();
        List<string> artists = new(), genres = new(), keywords = new(), albumArtists = new();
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
                case "title" when audio: t.Title ??= val; break;
                case "album_artist" or "albumartist" when audio: albumArtists.AddRange(SplitMulti(val)); break;
                case "track" or "tracknumber" when audio:
                    if (t.Track == 0 && int.TryParse(val.Split('/')[0].Trim(), out var tr)) t.Track = tr; // "3/12"
                    break;
                case "date" or "year" when audio:
                    if (t.Year == 0 && val.Trim().Length >= 4 && int.TryParse(val.Trim()[..4], out var y)) t.Year = y; // "2001-05-01"
                    break;
                case "rating":
                    if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var r))
                        t.Rating = (int)Math.Round(r <= 5 ? r : r <= 10 ? r / 2 : r / 20); // 0-5, 0-10 or 0-100 scales
                    break;
            }
        }
        t.Artists = artists.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        t.AlbumArtists = albumArtists.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        t.Genres = genres.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        t.Tags = keywords.ToArray();
        return t;
    }

    /// <summary>FFmpeg joins repeated tags with ";".</summary>
    private static IEnumerable<string> SplitMulti(string v) =>
        v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
