using System.Runtime.InteropServices;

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
    public string[] Tags = Array.Empty<string>();
    public int Rating; // 0..5 stars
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

    public static bool CanWrite(string path) => WritableExt.Contains(Path.GetExtension(path));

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

    /// <summary>Windows stores stars as 1..99.</summary>
    public static uint StarsToWindows(int stars) => stars switch { 1 => 1, 2 => 25, 3 => 50, 4 => 75, 5 => 99, _ => 0 };

    /// <summary>Writes the tags. Throws with a readable message if Windows refuses.</summary>
    public static void Write(string path, FileTags t)
    {
        var iid = typeof(IPropertyStore).GUID;
        int hr = SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, GPS_READWRITE, ref iid, out var store);
        if (hr != 0) throw new IOException($"Dosya yazmak için açılamadı (0x{hr:X8}). Başka bir programda açık olabilir.");
        try
        {
            if (t.Title != null) SetString(store, Title, t.Title); // null = keep the file's own title
            SetVector(store, Artist, t.Artists);
            // MP4 holds a single genre; Windows rejects the save if given several, so join them.
            SetVector(store, Genre, t.Genres.Length > 1 ? new[] { string.Join("; ", t.Genres) } : t.Genres);
            SetString(store, Publisher, t.Group);
            SetString(store, AlbumTitle, t.Album);
            SetVector(store, Keywords, t.Tags);
            SetUInt(store, Rating, StarsToWindows(t.Rating));
            hr = store.Commit();
            if (hr != 0) throw new IOException($"Windows bilgileri dosyaya kaydedemedi (0x{hr:X8}).");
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
            var r = new FileTags
            {
                Title = GetString(store, Title),
                Artists = GetVector(store, Artist),
                Genres = GetVector(store, Genre),
                Group = GetString(store, Publisher),
                Album = GetString(store, AlbumTitle),
                Tags = GetVector(store, Keywords),
            };
            var raw = GetUInt(store, Rating);
            r.Rating = raw == 0 ? 0 : raw < 13 ? 1 : raw < 38 ? 2 : raw < 63 ? 3 : raw < 88 ? 4 : 5;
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

    private static void Check(int hr)
    {
        if (hr != 0) Marshal.ThrowExceptionForHR(hr);
    }

    // ---------- interop ----------
    private const int GPS_DEFAULT = 0, GPS_READWRITE = 2;
    private const ushort VT_UI4 = 19, VT_LPWSTR = 31, VT_VECTOR = 0x1000;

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
