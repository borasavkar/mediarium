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
/// picture is copied as-is (no re-compression): the new file is written next to the original, its pixels
/// are compared with the original's, and the original is only replaced when they are identical.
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

    public sealed record People(List<string> Microsoft, List<string> Mwg, List<string> Iptc, List<FaceBox> Faces)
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
            ReadFaces(meta, Orientation(meta)));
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
    /// </summary>
    public static void Write(string path, IReadOnlyList<string> names, IReadOnlyList<FaceBox>? faces = null)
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
        if (Same(current.Microsoft, regionNames) && Same(current.Mwg, regionNames) && Same(current.Iptc, names) &&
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

                var encoder = new JpegBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(frame, frame.Thumbnail, meta, frame.ColorContexts));
                using var output = File.Create(temp);
                encoder.Save(output);
            }

            if (!SamePixels(path, temp))
                throw new IOException("Kişiler fotoğrafın kalitesine dokunmadan yazılamadı; fotoğraf değiştirilmedi.");

            // Swap in the new file; keeps the original's creation date and attributes.
            File.Replace(temp, path, null);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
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
            var d = BitmapDecoder.Create(new Uri(p), BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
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
