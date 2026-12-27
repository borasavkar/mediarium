using System.Runtime.InteropServices;
using Mediarium.Models;

namespace Mediarium.Services;

/// <summary>Values to write into a file's Windows properties (Properties &gt; Details).</summary>
public sealed class FileTags
{
    /// <summary>null = leave the title already in the file untouched.</summary>
    public string? Title;
    public string[] Artists = Array.Empty<string>();
    public string[] Genres = Array.Empty<string>();
    public string? Group;
    public string? Album;
    /// <summary>Photos only (read): EXIF date taken and camera.</summary>
    public DateTime? Taken;
    public string? Camera;
    public (double Lat, double Lon)? Position;
    /// <summary>Photos: the place written in the file ("Çeşme, İzmir"). When writing: null = leave what is there, "" = remove it.</summary>
    public string? Place;
    public string[] Tags = Array.Empty<string>();
    public int Rating; // 0..5 stars
    /// <summary>Music only (read): track number, year and album artist.</summary>
    public int Track;
    public int Year;
    public string[] AlbumArtists = Array.Empty<string>();
    /// <summary>Photos: named face boxes (written with the people; read back from MWG/Microsoft regions).</summary>
    public FaceBox[] Faces = Array.Empty<FaceBox>();
}

/// <summary>
/// Writes metadata through the Windows Property System, the same mechanism
/// File Explorer uses. Whatever Explorer can show/edit for a file type, this
/// writes the same way. Windows ships a writable handler for MP4/M4V/MOV/WMV,
/// but not for MKV.
/// </summary>
public static class FileTagWriter
{
    public static readonly HashSet<string> WritableExt = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".m4v", ".mov", ".wmv", ".asf" };

    /// <summary>Pictures whose tags Windows can write (EXIF/XMP). Tested: JPEG, PNG, HEIC.</summary>
    public static readonly HashSet<string> WritablePhotoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".jpe", ".tif", ".tiff", ".png", ".heic", ".heif" };

    /// <summary>
    /// Pictures Windows saves by rewriting the whole file (PNG is re-compressed; HEIC needs Microsoft's HEIF add-on).
    /// These are written to a copy first and only put in place when the copy's pixels are exactly the original's.
    /// </summary>
    private static readonly HashSet<string> CheckedPhotoExt = new(StringComparer.OrdinalIgnoreCase) { ".png", ".heic", ".heif" };

    /// <summary>Music files Windows has a writable property handler for.</summary>
    public static readonly HashSet<string> WritableAudioExt = new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".m4a", ".wma", ".flac" };

    public static bool IsPhoto(string path) => LibraryScanner.PhotoExt.Contains(Path.GetExtension(path));
    public static bool IsAudio(string path) => LibraryScanner.AudioExt.Contains(Path.GetExtension(path));

    public static bool CanWrite(string path) =>
        WritableExt.Contains(Path.GetExtension(path)) || WritablePhotoExt.Contains(Path.GetExtension(path))
        || WritableAudioExt.Contains(Path.GetExtension(path));

    // Property keys (propkey.h)
    private static readonly Guid FmtSummary = new("F29F85E0-4FF9-1068-AB91-08002B27B3D9");
    private static readonly Guid FmtMusic = new("56A3372E-CE9C-11D2-9F0E-006097C686F6");
    private static readonly Guid FmtMedia = new("64440492-4C8B-11D1-8B70-080036B11A03");
    private static PropertyKey Title => new(FmtSummary, 2);        // System.Title          ("Başlık")
    private static PropertyKey Keywords => new(FmtSummary, 5);     // System.Keywords       ("Etiketler")
    private static PropertyKey Artist => new(FmtMusic, 2);         // System.Music.Artist   ("Katkıda bulunan sanatçılar")
    private static PropertyKey Genre => new(FmtMusic, 11);         // System.Music.Genre    ("Tür")
    private static PropertyKey AlbumTitle => new(FmtMusic, 4);     // System.Music.AlbumTitle ("Albüm")
    private static PropertyKey Rating => new(FmtMedia, 9);         // System.Rating         ("Derecelendirme")
    private static PropertyKey Publisher => new(FmtMedia, 30);     // System.Media.Publisher("Yayımcı")
    private static PropertyKey TrackNumber => new(FmtMusic, 7);    // System.Music.TrackNumber ("#")
    private static PropertyKey Year => new(FmtMusic, 5);           // System.Media.Year     ("Yıl")
    private static PropertyKey AlbumArtist => new(FmtMusic, 13);   // System.Music.AlbumArtist ("Albüm sanatçısı")
    private static readonly Guid FmtPhoto = new("14B81DA1-0135-4D31-96D9-6CBFC9671A99");
    private static PropertyKey PeopleNames => new(new Guid("E8309B6E-084C-49B4-B1FC-90A80331B638"), 100); // System.Photo.PeopleNames ("Kişiler"), read-only for Windows: written by PhotoPeople
    private static PropertyKey DateTaken => new(FmtPhoto, 36867);  // System.Photo.DateTaken ("Çekim tarihi")
    private static PropertyKey DateEncoded => new(new Guid("2E4B640D-5019-46D8-8881-55414CC5CAA0"), 100);  // System.Media.DateEncoded ("Ortam oluşturulma tarihi")
    private static PropertyKey Latitude => new(new Guid("8727CFFF-4868-4EC6-AD5B-81B98521D1AB"), 100);     // System.GPS.Latitude (degrees, minutes, seconds)
    private static PropertyKey LatitudeRef => new(new Guid("029C0252-5B86-46C7-ACA0-2769FFC8E3D4"), 100);  // System.GPS.LatitudeRef ("N"/"S")
    private static PropertyKey Longitude => new(new Guid("C4C4DBB2-B593-466B-BBDA-D03D27D5E43A"), 100);    // System.GPS.Longitude
    private static PropertyKey LongitudeRef => new(new Guid("33DCF22B-28D5-464C-8035-1EE9EFD25278"), 100); // System.GPS.LongitudeRef ("E"/"W")
    private static PropertyKey CameraMaker => new(FmtPhoto, 271);  // System.Photo.CameraManufacturer
    private static PropertyKey CameraModel => new(FmtPhoto, 272);  // System.Photo.CameraModel

    /// <summary>Windows stores stars as 1..99.</summary>
    public static uint StarsToWindows(int stars) => stars switch { 1 => 1, 2 => 25, 3 => 50, 4 => 75, 5 => 99, _ => 0 };

    /// <summary>Writes the tags. Throws with a readable message if Windows refuses.</summary>
    public static void Write(string path, FileTags t)
    {
        var ignored = false;
        if (CheckedPhotoExt.Contains(Path.GetExtension(path)) || PhotoPeople.CanWrite(path)) WriteChecked(path, t);
        else WriteWithWindows(path, t, ref ignored);
    }

    /// <summary>Name start of the copy a PNG/HEIC is written to (the scanner skips it).</summary>
    public const string TempPrefix = "~mediarium-";

    /// <summary>
    /// PNG/HEIC: the tags go into a copy next to the original (same extension, so Windows treats it the same);
    /// the original is replaced only if the copy shows exactly the same picture. Otherwise the original is untouched.
    /// Their people are written as keywords only (these formats have no place Windows or other programs read them from).
    /// JPEG: the same, with the people in three standards; the picture's own data is then put back exactly as it was.
    /// </summary>
    private static void WriteChecked(string path, FileTags t)
    {
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $"{TempPrefix}{Guid.NewGuid():N}{Path.GetExtension(path)}");
        try
        {
            File.Copy(path, temp);
            File.SetAttributes(temp, FileAttributes.Hidden);
            var ignored = false;
            WriteWithWindows(temp, t, ref ignored);
            if (PhotoPeople.CanWrite(path))
            {
                PhotoPeople.Write(temp, t.Artists, t.Faces, t.Place);
                PhotoPeople.KeepPicture(path, temp);
            }
            bool same;
            try { same = PhotoPeople.SamePixels(path, temp); }
            catch (Exception ex) { throw new IOException("Fotoğraf yazıldıktan sonra açılıp kontrol edilemedi; fotoğraf değiştirilmedi. " + ex.Message); }
            if (!same) throw new IOException("Fotoğrafın görüntüsü değişecekti; fotoğraf değiştirilmedi.");
            File.SetAttributes(temp, FileAttributes.Normal);
            File.Replace(temp, path, null); // keeps the original's creation date and attributes
        }
        finally
        {
            try { if (File.Exists(temp)) { File.SetAttributes(temp, FileAttributes.Normal); File.Delete(temp); } } catch { }
        }
    }

    private static void WriteWithWindows(string path, FileTags t, ref bool photoPeople)
    {
        var iid = typeof(IPropertyStore).GUID;
        int hr = SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, GPS_READWRITE, ref iid, out var store);
        if (hr != 0) throw new IOException($"Dosya yazmak için açılamadı (0x{hr:X8}). Başka bir programda açık olabilir.", hr);
        try
        {
            if (t.Title != null) SetString(store, Title, t.Title); // null = keep the file's own title
            if (IsPhoto(path))
            {
                // Pictures: tags and rating through Windows; the people are written below (Windows' "People"
                // field is read-only in its property system). Genre/group/album have no place in a picture.
                SetVector(store, Keywords, t.Tags);
                SetUInt(store, Rating, StarsToWindows(t.Rating));
                hr = store.Commit();
                if (hr != 0) throw new IOException($"Windows bilgileri dosyaya kaydedemedi (0x{hr:X8}).", hr);
                photoPeople = true;
                return;
            }
            SetVector(store, Artist, t.Artists);
            // MP4 holds a single genre; Windows rejects the save if given several, so join them.
            SetVector(store, Genre, t.Genres.Length > 1 ? new[] { string.Join("; ", t.Genres) } : t.Genres);
            SetString(store, AlbumTitle, t.Album);
            SetUInt(store, Rating, StarsToWindows(t.Rating));
            if (IsAudio(path))
            {
                // Not every music format has a place for these; the values stay in the app anyway.
                try { SetString(store, Publisher, t.Group); } catch (COMException) { }
                try { SetVector(store, Keywords, t.Tags); } catch (COMException) { }
                try { SetUInt(store, Year, (uint)Math.Max(0, t.Year)); } catch (COMException) { } // 0 removes it
            }
            else
            {
                SetString(store, Publisher, t.Group);
                SetVector(store, Keywords, t.Tags);
            }
            hr = store.Commit();
            if (hr != 0) throw new IOException($"Windows bilgileri dosyaya kaydedemedi (0x{hr:X8}).", hr);
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    /// <summary>Reads the same fields back (used to verify a write).</summary>
    public static FileTags Read(string path)
    {
        var iid = typeof(IPropertyStore).GUID;
        int hr = SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, GPS_DEFAULT, ref iid, out var store);
        if (hr != 0) throw new IOException($"0x{hr:X8}");
        try
        {
            if (IsPhoto(path))
            {
                var p = new FileTags
                {
                    Title = GetString(store, Title),
                    Artists = GetVector(store, PeopleNames),   // the people in the picture ("Kişiler")
                    Tags = GetVector(store, Keywords),
                    Taken = GetFileTime(store, DateTaken),
                    Camera = CameraText(GetString(store, CameraMaker), GetString(store, CameraModel)),
                    Position = PositionFrom(GetDegrees(store, Latitude), GetString(store, LatitudeRef), GetDegrees(store, Longitude), GetString(store, LongitudeRef)),
                };
                p.Rating = StarsFromWindows(GetUInt(store, Rating));
                // Also people tagged in other programs (MWG regions, IPTC Person In Image).
                try
                {
                    var people = PhotoPeople.Read(path);
                    p.Artists = p.Artists.Concat(people.All).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    p.Faces = people.Faces.ToArray();
                    p.Place = people.Place;
                }
                catch { /* not a format WIC reads metadata from */ }
                return p;
            }
            var r = new FileTags
            {
                Title = GetString(store, Title),
                Artists = GetVector(store, Artist),
                Genres = GetVector(store, Genre),
                Group = GetString(store, Publisher),
                Album = GetString(store, AlbumTitle),
                Tags = GetVector(store, Keywords),
            };
            r.Rating = StarsFromWindows(GetUInt(store, Rating));
            if (IsAudio(path))
            {
                r.Track = (int)GetUInt(store, TrackNumber);
                r.Year = (int)GetUInt(store, Year);
                r.AlbumArtists = GetVector(store, AlbumArtist);
            }
            return r;
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    // ---------- helpers ----------
    private static void SetString(IPropertyStore s, PropertyKey k, string? value)
    {
        var pv = new PropVariant();
        if (!string.IsNullOrEmpty(value)) { pv.vt = VT_LPWSTR; pv.p = Marshal.StringToCoTaskMemUni(value); }
        try { Check(s.SetValue(ref k, ref pv)); } finally { PropVariantClear(ref pv); }
    }

    private static void SetVector(IPropertyStore s, PropertyKey k, string[] values)
    {
        var pv = new PropVariant();
        if (values.Length > 0) Check(InitPropVariantFromStringVector(values, (uint)values.Length, out pv));
        try { Check(s.SetValue(ref k, ref pv)); } finally { PropVariantClear(ref pv); }
    }

    private static void SetUInt(IPropertyStore s, PropertyKey k, uint value)
    {
        var pv = new PropVariant();
        if (value != 0) { pv.vt = VT_UI4; pv.p = (IntPtr)value; }
        Check(s.SetValue(ref k, ref pv));
    }

    private static string? GetString(IPropertyStore s, PropertyKey k)
    {
        if (s.GetValue(ref k, out var pv) != 0) return null;
        try { return pv.vt == VT_LPWSTR ? Marshal.PtrToStringUni(pv.p) : null; }
        finally { PropVariantClear(ref pv); }
    }

    private static string[] GetVector(IPropertyStore s, PropertyKey k)
    {
        if (s.GetValue(ref k, out var pv) != 0) return Array.Empty<string>();
        try
        {
            if (pv.vt == VT_LPWSTR) return new[] { Marshal.PtrToStringUni(pv.p)! };
            if (pv.vt != (VT_VECTOR | VT_LPWSTR)) return Array.Empty<string>();
            int n = (int)(uint)pv.p;
            var arr = new string[n];
            for (int i = 0; i < n; i++) arr[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(pv.p2, i * IntPtr.Size))!;
            return arr;
        }
        finally { PropVariantClear(ref pv); }
    }

    private static uint GetUInt(IPropertyStore s, PropertyKey k)
    {
        if (s.GetValue(ref k, out var pv) != 0) return 0;
        try { return pv.vt == VT_UI4 ? (uint)pv.p : 0; }
        finally { PropVariantClear(ref pv); }
    }

    private static int StarsFromWindows(uint raw) => raw == 0 ? 0 : raw < 13 ? 1 : raw < 38 ? 2 : raw < 63 ? 3 : raw < 88 ? 4 : 5;

    /// <summary>"Apple iPhone 13" rather than "Apple Apple iPhone 13".</summary>
    private static string? CameraText(string? maker, string? model)
    {
        maker = maker?.Trim(); model = model?.Trim();
        if (string.IsNullOrEmpty(model)) return string.IsNullOrEmpty(maker) ? null : maker;
        if (string.IsNullOrEmpty(maker) || model.StartsWith(maker, StringComparison.OrdinalIgnoreCase)) return model;
        return maker + " " + model;
    }

    /// <summary>Degrees, minutes and seconds as one number (NaN if there is none).</summary>
    private static double GetDegrees(IPropertyStore s, PropertyKey k)
    {
        if (s.GetValue(ref k, out var pv) != 0) return double.NaN;
        try
        {
            if (pv.vt != (VT_VECTOR | VT_R8)) return double.NaN;
            int n = (int)(uint)pv.p;
            if (n is < 1 or > 3) return double.NaN;
            var v = new double[3];
            Marshal.Copy(pv.p2, v, 0, n);
            return v[0] + v[1] / 60 + v[2] / 3600;
        }
        finally { PropVariantClear(ref pv); }
    }

    /// <summary>Only a complete, possible position counts (0, 0 is what devices write when they do not know).</summary>
    private static (double Lat, double Lon)? PositionFrom(double lat, string? ns, double lon, string? ew)
    {
        ns = ns?.Trim().ToUpperInvariant(); ew = ew?.Trim().ToUpperInvariant();
        if (!(lat is >= 0 and <= 90 && lon is >= 0 and <= 180) || (lat == 0 && lon == 0)) return null;
        if (ns is not ("N" or "S") || ew is not ("E" or "W")) return null;
        return (ns == "S" ? -lat : lat, ew == "W" ? -lon : lon);
    }

    /// <summary>When a video was recorded, as its camera or phone wrote it into the file; null if it says nothing (or something impossible).</summary>
    public static DateTime? Recorded(string path)
    {
        var iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, GPS_DEFAULT, ref iid, out var store) != 0) return null;
        try { return GetFileTime(store, DateEncoded) is { Year: >= 1980 } d && d <= DateTime.UtcNow.AddDays(1) ? d : null; }
        finally { Marshal.ReleaseComObject(store); }
    }

    private static DateTime? GetFileTime(IPropertyStore s, PropertyKey k)
    {
        if (s.GetValue(ref k, out var pv) != 0) return null;
        try { return pv.vt == VT_FILETIME && pv.p != IntPtr.Zero ? DateTime.FromFileTimeUtc((long)pv.p) : null; }
        catch { return null; }
        finally { PropVariantClear(ref pv); }
    }

    private static void Check(int hr)
    {
        if (hr != 0) Marshal.ThrowExceptionForHR(hr);
    }

    // ---------- interop ----------
    private const int GPS_DEFAULT = 0, GPS_READWRITE = 2;
    private const ushort VT_R8 = 5, VT_UI4 = 19, VT_LPWSTR = 31, VT_FILETIME = 64, VT_VECTOR = 0x1000;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct PropertyKey
    {
        public readonly Guid fmtid;
        public readonly uint pid;
        public PropertyKey(Guid g, uint p) { fmtid = g; pid = p; }
    }

    /// <summary>PROPVARIANT (24 bytes on x64). p = first union slot, p2 = second (vector element pointer).</summary>
    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr p;
        [FieldOffset(16)] public IntPtr p2;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant pv);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant pv);
        [PreserveSig] int Commit();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr bindCtx, int flags,
        ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

    [DllImport("propsys.dll", CharSet = CharSet.Unicode)]
    private static extern int InitPropVariantFromStringVector(
        [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] values, uint count, out PropVariant pv);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pv);
}
