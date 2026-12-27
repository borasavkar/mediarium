using System.Globalization;
using System.Windows.Media.Imaging;
using Mediarium.Models;

namespace Mediarium.Services;

/// <summary>
/// The people in a JPEG, written to the three places programs look for them:
/// <list type="bullet">
/// <item>Microsoft Photo regions — Windows Explorer's "People" ("Kişiler")</item>
/// <item>MWG regions — Lightroom, digiKam, Picasa…</item>
/// <item>IPTC Extension "Person In Image" — Adobe Bridge, Photo Mechanic, other photo managers</item>
/// </list>
/// Windows' property system treats these as read-only, so the XMP is written with WIC. The compressed
/// picture is taken over from the original byte for byte (<see cref="KeepPicture"/>); FileTagWriter does all of it on a
/// copy, compares the pixels with the original's, and only replaces the original when they are identical.
/// </summary>
public static class PhotoPeople
{
    public static bool CanWrite(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".jpe";

    // WIC knows Microsoft's prefixes; the others need their namespace URIs spelled out (escaped for the query language).
    private const string MpRegions = "/xmp/MP:RegionInfo/MPRI:Regions";
    private const string Mwg = @"http\:\/\/www.metadataworkinggroup.com\/schemas\/regions\/";
    private const string Area = @"http\:\/\/ns.adobe.com\/xmp\/sType\/Area#";
    private const string Dim = @"http\:\/\/ns.adobe.com\/xap\/1.0\/sType\/Dimensions#";
    private const string Iptc = @"http\:\/\/iptc.org\/std\/Iptc4xmpExt\/2008-02-29\/";

    // Where the picture was taken, in words: the fields Lightroom, Bridge and other programs show as city, state and country.
    private const string Photoshop = @"/xmp/http\:\/\/ns.adobe.com\/photoshop\/1.0\/:";
    private const string Sublocation = @"/xmp/http\:\/\/iptc.org\/std\/Iptc4xmpCore\/1.0\/xmlns\/:Location";
    private const string OldIptc = "/app13/irb/8bimiptc/iptc/"; // the same fields in older JPEG files
    private static readonly string[] OldPlaceFields = { "Sub-location", "City", @"Province\/State", @"Country\/Primary Location Name" };

    public sealed record People(List<string> Microsoft, List<string> Mwg, List<string> Iptc, List<FaceBox> Faces, string? Place)
    {
        /// <summary>Everyone named in any of the three places, once.</summary>
        public List<string> All => Microsoft.Concat(Mwg).Concat(Iptc)
            .Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Reads the people from all three places (also those tagged in other programs).</summary>
    public static People Read(string path)
    {
        using var input = File.OpenRead(path);
        var frame = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.None).Frames[0];
        var meta = frame.Metadata as BitmapMetadata;
        return new People(
            List(meta, MpRegions, "/MPReg:PersonDisplayName"),
            List(meta, $"/xmp/{Mwg}:Regions/{Mwg}:RegionList", $"/{Mwg}:Name"),
            List(meta, $"/xmp/{Iptc}:PersonInImage", ""),
            ReadFaces(meta, Orientation(meta)),
            ReadPlace(meta));
    }

    private static string? ReadPlace(BitmapMetadata? meta)
    {
        if (meta == null) return null;
        string Get(string q) { try { return (meta.GetQuery(q) as string)?.Trim() ?? ""; } catch { return ""; } }
        static string Join(params string[] parts) => string.Join(", ", parts.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));
        static string Country(string c, string state) => state.Length > 0 && Places.IsProvince(state) ? "" : c; // "Çeşme, İzmir", not "…, Türkiye"
        var state = Get(Photoshop + "State");
        var text = Join(Get(Sublocation), Get(Photoshop + "City"), state, Country(Get(Photoshop + "Country"), state));
        if (text.Length == 0)
        {
            var old = OldPlaceFields.Select(f => Get(OldIptc + f)).ToArray();
            text = Join(old[0], old[1], old[2], Country(old[3], old[2]));
        }
        return text.Length > 0 ? text.Replace(';', ',') : null; // ';' separates values in the app
    }

    /// <summary>"Çeşme, İzmir": city and province; "Roma, İtalya": city and country; anything else typed goes to the city.</summary>
    private static void WritePlace(BitmapMetadata meta, string place)
    {
        foreach (var q in new[] { Sublocation, Photoshop + "City", Photoshop + "State", Photoshop + "Country" }.Concat(OldPlaceFields.Select(f => OldIptc + f)))
            Remove(meta, q);
        if (place.Length == 0) return;
        var at = place.IndexOf(", ", StringComparison.Ordinal);
        var rest = at > 0 ? place[(at + 2)..].Trim() : "";
        meta.SetQuery(Photoshop + "City", rest.Length > 0 ? place[..at].Trim() : place);
        if (Places.IsProvince(rest)) { meta.SetQuery(Photoshop + "State", rest); meta.SetQuery(Photoshop + "Country", "Türkiye"); }
        else if (rest.Length > 0) meta.SetQuery(Photoshop + "Country", rest);
    }

    /// <summary>EXIF orientation (1 = upright).</summary>
    private static int Orientation(BitmapMetadata? meta)
    {
        try { return meta?.GetQuery("System.Photo.Orientation") is ushort o ? o : 1; }
        catch { return 1; }
    }

    /// <summary>
    /// The named face boxes, in the picture as it is shown. MWG regions are measured on the stored picture
    /// (before the EXIF rotation), Microsoft's on the shown one; MWG is used when it has boxes.
    /// A region covering the whole picture means "in the photo, place unknown" and is not a box.
    /// </summary>
    private static List<FaceBox> ReadFaces(BitmapMetadata? meta, int orientation)
    {
        var faces = new List<FaceBox>();
        if (meta == null) return faces;
        string? Get(string q) { try { return meta.GetQuery(q) as string; } catch { return null; } }
        static double Num(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN;

        for (int i = 0; i < 1000; i++)
        {
            var region = $"/xmp/{Mwg}:Regions/{Mwg}:RegionList/{{ulong={i}}}";
            var name = Get($"{region}/{Mwg}:Name");
            if (name == null && Get($"{region}/{Mwg}:Type") == null) break;
            var a = $"{region}/{Mwg}:Area/{Area}:";
            double cx = Num(Get(a + "x")), cy = Num(Get(a + "y")), w = Num(Get(a + "w")), h = Num(Get(a + "h"));
            if (string.IsNullOrWhiteSpace(name) || double.IsNaN(cx + cy + w + h) || (w >= 0.999 && h >= 0.999)) continue;
            if (FaceBox.Clamp(name.Trim(), cx - w / 2, cy - h / 2, w, h) is { } box) faces.Add(box.FromStored(orientation));
        }
        if (faces.Count > 0) return faces;

        for (int i = 0; i < 1000; i++)
        {
            var name = Get($"{MpRegions}/{{ulong={i}}}/MPReg:PersonDisplayName");
            var rect = Get($"{MpRegions}/{{ulong={i}}}/MPReg:Rectangle");
            if (name == null && rect == null) break;
            var n = rect?.Split(',').Select(p => Num(p.Trim())).ToArray();
            if (string.IsNullOrWhiteSpace(name) || n is not { Length: 4 } || n.Any(double.IsNaN)) continue;
            if (FaceBox.Clamp(name.Trim(), n[0], n[1], n[2], n[3]) is { } box) faces.Add(box);
        }
        return faces;
    }

    private static List<string> List(BitmapMetadata? meta, string bag, string leaf)
    {
        var list = new List<string>();
        if (meta == null) return list;
        for (int i = 0; i < 1000; i++)
        {
            object? v;
            try { v = meta.GetQuery($"{bag}/{{ulong={i}}}{leaf}"); } catch { break; }
            if (v is not string s) break;
            list.Add(s);
        }
        return list;
    }

    /// <summary>
    /// Writes the names to all three places, unless they are already exactly there. A person with a face box
    /// gets that box (one region per box); a person without one gets a region covering the whole picture.
    /// The place is written in the same go (null = leave what the file has, "" = remove it).
    /// </summary>
    /// <remarks>For a working copy only: the picture itself may suffer, see <see cref="KeepPicture"/>.</remarks>
    public static void Write(string path, IReadOnlyList<string> names, IReadOnlyList<FaceBox>? faces = null, string? place = null)
    {
        // One region per named box of someone in the list, then one for each person without a box.
        var boxed = (faces ?? Array.Empty<FaceBox>())
            .Where(f => names.Contains(f.Name.Trim(), StringComparer.OrdinalIgnoreCase)).ToList();
        var regions = boxed.Select(f => (Name: f.Name.Trim(), Box: (FaceBox?)f))
            .Concat(names.Where(n => !boxed.Any(f => string.Equals(f.Name.Trim(), n, StringComparison.OrdinalIgnoreCase)))
                .Select(n => (Name: n, Box: (FaceBox?)null)))
            .ToList();
        var regionNames = regions.Select(r => r.Name).ToList();

        var current = Read(path);
        bool Same(List<string> l, IReadOnlyList<string> want) => l.SequenceEqual(want, StringComparer.Ordinal);
        static bool Close(FaceBox a, FaceBox b) => a.Name == b.Name &&
            Math.Abs(a.X - b.X) < 1e-4 && Math.Abs(a.Y - b.Y) < 1e-4 && Math.Abs(a.W - b.W) < 1e-4 && Math.Abs(a.H - b.H) < 1e-4;
        if ((place == null || place == (current.Place ?? "")) && Same(current.Microsoft, regionNames) && Same(current.Mwg, regionNames) && Same(current.Iptc, names) &&
            current.Faces.Count == boxed.Count && current.Faces.Zip(boxed).All(p => Close(p.First, p.Second))) return;

        var temp = path + ".mediarium-tmp";
        try
        {
            using (var input = File.OpenRead(path))
            {
                // CacheOption.None keeps the original JPEG data, so the encoder copies it instead of re-compressing.
                var decoder = new JpegBitmapDecoder(input,
                    BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                var frame = decoder.Frames[0];
                var meta = frame.Metadata is BitmapMetadata m ? (BitmapMetadata)m.Clone() : new BitmapMetadata("jpg");
                var orientation = Orientation(meta);

                // Replace the earlier lists with ours (named boxes of other programs were read in and come back here).
                Remove(meta, "/xmp/MP:RegionInfo");
                Remove(meta, $"/xmp/{Mwg}:Regions");
                Remove(meta, $"/xmp/{Iptc}:PersonInImage");

                if (regions.Count > 0)
                {
                    // MWG needs the stored picture's size and an area per region (the whole picture when the
                    // face's place is not known: centre 0.5/0.5, size 1×1).
                    var mwg = $"/xmp/<xmpstruct>{Mwg}:Regions";
                    meta.SetQuery($"{mwg}/<xmpstruct>{Mwg}:AppliedToDimensions/{Dim}:w", frame.PixelWidth.ToString());
                    meta.SetQuery($"{mwg}/<xmpstruct>{Mwg}:AppliedToDimensions/{Dim}:h", frame.PixelHeight.ToString());
                    meta.SetQuery($"{mwg}/<xmpstruct>{Mwg}:AppliedToDimensions/{Dim}:unit", "pixel");
                }
                static string F(double d) => d.ToString("0.######", CultureInfo.InvariantCulture);
                for (int i = 0; i < regions.Count; i++)
                {
                    var (name, box) = regions[i];
                    var mp = $"/xmp/<xmpstruct>MP:RegionInfo/<xmpbag>MPRI:Regions/<xmpstruct>{{ulong={i}}}";
                    meta.SetQuery($"{mp}/MPReg:PersonDisplayName", name);
                    // Microsoft: top-left corner and size, on the picture as shown.
                    if (box != null) meta.SetQuery($"{mp}/MPReg:Rectangle", $"{F(box.X)}, {F(box.Y)}, {F(box.W)}, {F(box.H)}");

                    // MWG: centre and size, on the stored picture (before the EXIF rotation).
                    var s = box?.ToStored(orientation);
                    var region = $"/xmp/<xmpstruct>{Mwg}:Regions/<xmpbag>{Mwg}:RegionList/<xmpstruct>{{ulong={i}}}";
                    meta.SetQuery($"{region}/{Mwg}:Name", name);
                    meta.SetQuery($"{region}/{Mwg}:Type", "Face");
                    meta.SetQuery($"{region}/<xmpstruct>{Mwg}:Area/{Area}:x", s == null ? "0.5" : F(s.X + s.W / 2));
                    meta.SetQuery($"{region}/<xmpstruct>{Mwg}:Area/{Area}:y", s == null ? "0.5" : F(s.Y + s.H / 2));
                    meta.SetQuery($"{region}/<xmpstruct>{Mwg}:Area/{Area}:w", s == null ? "1" : F(s.W));
                    meta.SetQuery($"{region}/<xmpstruct>{Mwg}:Area/{Area}:h", s == null ? "1" : F(s.H));
                    meta.SetQuery($"{region}/<xmpstruct>{Mwg}:Area/{Area}:unit", "normalized");
                }
                for (int i = 0; i < names.Count; i++)
                    meta.SetQuery($"/xmp/<xmpbag>{Iptc}:PersonInImage/{{ulong={i}}}", names[i]);

                if (place != null) WritePlace(meta, place);

                var encoder = new JpegBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(frame, frame.Thumbnail, meta, frame.ColorContexts));
                using var output = File.Create(temp);
                encoder.Save(output);
            }

            // Swap in the new file; keeps the original's creation date and attributes.
            File.Replace(temp, path, null);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    /// <summary>
    /// Gives the written copy everything of the original except its EXIF, XMP and IPTC parts: the compressed picture byte for byte,
    /// and what follows it. Windows leaves that out, or compresses the picture again: iPhones keep the HDR brightness and depth
    /// pictures there, other phones a short film. Throws if one of the files isn't built as expected.
    /// </summary>
    internal static void KeepPicture(string original, string written)
    {
        byte[] a = File.ReadAllBytes(original), n = File.ReadAllBytes(written);
        List<Part> old = Parts(a), now = Parts(n);
        int wasAt = old[^1].Start;
        var kept = old.Where(p => !IsInfo(a, p)).ToList();
        var output = new MemoryStream(a.Length + 65536);
        output.Write(a, 0, 2);
        foreach (var p in kept.Where(p => p.Type == 0xE0)) output.Write(a, p.Start, p.End - p.Start); // JFIF comes first
        foreach (var p in now.Where(p => IsInfo(n, p))) output.Write(n, p.Start, p.End - p.Start);
        int list = -1, listWas = 0;
        foreach (var p in kept.Where(p => p.Type != 0xE0))
        {
            if (p.Type == 0xE2 && Starts(a, p, "MPF\0")) { list = (int)output.Length + 8; listWas = p.Start + 8; }
            if (p.Type == 0xDA)
            {
                var moved = (int)output.Length - wasAt;
                output.Write(a, p.Start, p.End - p.Start);
                if (list > 0) MovePictures(output.GetBuffer().AsSpan(list, listWas < wasAt ? wasAt - listWas : 0), moved, listWas - list + moved, wasAt - listWas);
            }
            else output.Write(a, p.Start, p.End - p.Start);
        }
        using var file = new FileStream(written, FileMode.Truncate, FileAccess.Write);
        output.WriteTo(file);
    }

    private readonly record struct Part(byte Type, int Start, int End);

    /// <summary>A JPEG is a row of marked parts (FF, type, length, data) up to "start of scan" (DA), where the picture itself begins.
    /// That and all that follows is the last part.</summary>
    private static List<Part> Parts(byte[] b)
    {
        var parts = new List<Part>();
        if (b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8)
            for (int i = 2; i + 4 <= b.Length && b[i] == 0xFF;)
            {
                if (b[i + 1] == 0xFF) { i++; continue; } // padding
                if (b[i + 1] == 0xDA) { parts.Add(new(0xDA, i, b.Length)); return parts; }
                var end = i + 2 + (b[i + 2] << 8 | b[i + 3]);
                if (end > b.Length) break;
                parts.Add(new(b[i + 1], i, end));
                i = end;
            }
        throw new IOException("Fotoğrafın yapısı bozuk; fotoğraf değiştirilmedi.");
    }

    private static bool Starts(byte[] b, Part p, string text) =>
        p.End - p.Start >= 4 + text.Length && b.AsSpan(p.Start + 4, text.Length).SequenceEqual(System.Text.Encoding.ASCII.GetBytes(text));

    private static bool IsInfo(byte[] b, Part p) => p.Type == 0xED && Starts(b, p, "Photoshop 3.0")
        || p.Type == 0xE1 && (Starts(b, p, "Exif\0") || Starts(b, p, "http://ns.adobe.com/xap/1.0/\0"));

    /// <summary>The list of extra pictures (MPF) says how far each is from the list itself: corrected when that has changed.</summary>
    /// <param name="list">The list, up to where the parts before the picture end.</param>
    /// <param name="grown">How much longer the first picture has become.</param>
    /// <param name="further">How much further the extra pictures are from the list.</param>
    /// <param name="pictureAt">Where, counted from the list, the first picture's data began: extra pictures come after it.</param>
    private static void MovePictures(Span<byte> list, int grown, int further, int pictureAt)
    {
        if (list.Length < 8) return;
        bool little = list[0] == 'I';
        static uint Get(Span<byte> s, int at, bool little) => little
            ? System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(s[at..]) : System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(s[at..]);
        static void Add(Span<byte> s, int at, int by, bool little)
        {
            var v = (uint)(Get(s, at, little) + by);
            if (little) System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(s[at..], v); else System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(s[at..], v);
        }
        static int Short(Span<byte> s, int at, bool little) => little ? s[at] | s[at + 1] << 8 : s[at] << 8 | s[at + 1];

        long dir = Get(list, 4, little);
        if (dir + 2 > list.Length) return;
        int count = Short(list, (int)dir, little);
        for (int k = 0; k < count && dir + 2 + 12 * (k + 1) <= list.Length; k++)
        {
            int entry = (int)dir + 2 + 12 * k;
            if (Short(list, entry, little) != 0xB002) continue;
            long bytes = Get(list, entry + 4, little), at = Get(list, entry + 8, little);
            if (at + bytes > list.Length) return;
            for (int x = 0; x < bytes / 16; x++)
            {
                int e = (int)at + 16 * x;
                if (x == 0) Add(list, e + 4, grown, little);
                else if (Get(list, e + 8, little) > pictureAt) Add(list, e + 8, further, little);
            }
        }
    }

    private static void Remove(BitmapMetadata meta, string query)
    {
        try { if (meta.ContainsQuery(query)) meta.RemoveQuery(query); } catch { /* not present */ }
    }

    /// <summary>Same size and exactly the same pixels (colour profiles ignored).</summary>
    internal static bool SamePixels(string a, string b)
    {
        static (int w, int h, byte[] px) Load(string p)
        {
            // Without IgnoreImageCache a file that has just been rewritten would be shown as it was before.
            var d = BitmapDecoder.Create(new Uri(p), BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.IgnoreImageCache,
                BitmapCacheOption.OnLoad);
            var f = d.Frames[0];
            var stride = (f.PixelWidth * f.Format.BitsPerPixel + 7) / 8;
            var buf = new byte[stride * f.PixelHeight];
            f.CopyPixels(buf, stride, 0);
            return (f.PixelWidth, f.PixelHeight, buf);
        }
        var x = Load(a);
        var y = Load(b);
        return x.w == y.w && x.h == y.h && x.px.AsSpan().SequenceEqual(y.px);
    }
}
