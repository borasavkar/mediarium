using System.Windows.Media.Imaging;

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

    public sealed record People(List<string> Microsoft, List<string> Mwg, List<string> Iptc)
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
            List(meta, $"/xmp/{Iptc}:PersonInImage", ""));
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

    /// <summary>Writes the names to all three places, unless they are already exactly there.</summary>
    public static void Write(string path, IReadOnlyList<string> names)
    {
        var current = Read(path);
        bool Same(List<string> l) => l.SequenceEqual(names, StringComparer.Ordinal);
        if (Same(current.Microsoft) && Same(current.Mwg) && Same(current.Iptc)) return;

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

                // Replace the earlier lists with ours (names only; face boxes made by other programs are not kept).
                Remove(meta, "/xmp/MP:RegionInfo");
                Remove(meta, $"/xmp/{Mwg}:Regions");
                Remove(meta, $"/xmp/{Iptc}:PersonInImage");

                if (names.Count > 0)
                {
                    // MWG needs the picture size and an area per region; we have no face positions,
                    // so each person's area is the whole picture (centre 0.5/0.5, size 1×1).
                    var mwg = $"/xmp/<xmpstruct>{Mwg}:Regions";
                    meta.SetQuery($"{mwg}/<xmpstruct>{Mwg}:AppliedToDimensions/{Dim}:w", frame.PixelWidth.ToString());
                    meta.SetQuery($"{mwg}/<xmpstruct>{Mwg}:AppliedToDimensions/{Dim}:h", frame.PixelHeight.ToString());
                    meta.SetQuery($"{mwg}/<xmpstruct>{Mwg}:AppliedToDimensions/{Dim}:unit", "pixel");
                }
                for (int i = 0; i < names.Count; i++)
                {
                    meta.SetQuery($"/xmp/<xmpstruct>MP:RegionInfo/<xmpbag>MPRI:Regions/<xmpstruct>{{ulong={i}}}/MPReg:PersonDisplayName", names[i]);

                    var region = $"/xmp/<xmpstruct>{Mwg}:Regions/<xmpbag>{Mwg}:RegionList/<xmpstruct>{{ulong={i}}}";
                    meta.SetQuery($"{region}/{Mwg}:Name", names[i]);
                    meta.SetQuery($"{region}/{Mwg}:Type", "Face");
                    meta.SetQuery($"{region}/<xmpstruct>{Mwg}:Area/{Area}:x", "0.5");
                    meta.SetQuery($"{region}/<xmpstruct>{Mwg}:Area/{Area}:y", "0.5");
                    meta.SetQuery($"{region}/<xmpstruct>{Mwg}:Area/{Area}:w", "1");
                    meta.SetQuery($"{region}/<xmpstruct>{Mwg}:Area/{Area}:h", "1");
                    meta.SetQuery($"{region}/<xmpstruct>{Mwg}:Area/{Area}:unit", "normalized");

                    meta.SetQuery($"/xmp/<xmpbag>{Iptc}:PersonInImage/{{ulong={i}}}", names[i]);
                }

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

    private static bool SamePixels(string a, string b)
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
