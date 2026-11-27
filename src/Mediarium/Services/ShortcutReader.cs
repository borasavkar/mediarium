using System.Text;

namespace Mediarium.Services;

/// <summary>
/// Reads the target path of a Windows .lnk file without COM, following the
/// documented [MS-SHLLINK] layout. Returns null if the target can't be read.
/// </summary>
public static class ShortcutReader
{
    public static string? GetTarget(string lnkPath)
    {
        try
        {
            var b = File.ReadAllBytes(lnkPath);
            if (b.Length < 0x4C || BitConverter.ToInt32(b, 0) != 0x4C) return null;
            uint flags = BitConverter.ToUInt32(b, 0x14);
            int pos = 0x4C;
            if ((flags & 0x1) != 0) // HasLinkTargetIDList
                pos += 2 + BitConverter.ToUInt16(b, pos);
            if ((flags & 0x2) == 0) return null; // no LinkInfo
            int li = pos;
            int headerSize = BitConverter.ToInt32(b, li + 4);
            uint liFlags = BitConverter.ToUInt32(b, li + 8);
            if ((liFlags & 0x1) == 0) return null; // not a local volume path

            string? basePath = null, suffix = null;
            if (headerSize >= 0x24)
            {
                int uBase = BitConverter.ToInt32(b, li + 0x1C);
                int uSuffix = BitConverter.ToInt32(b, li + 0x20);
                if (uBase > 0) basePath = ReadUnicode(b, li + uBase);
                if (uSuffix > 0) suffix = ReadUnicode(b, li + uSuffix);
            }
            if (basePath == null)
            {
                int aBase = BitConverter.ToInt32(b, li + 0x10);
                int aSuffix = BitConverter.ToInt32(b, li + 0x18);
                var ansi = AnsiEncoding();
                basePath = ReadAnsi(b, li + aBase, ansi);
                if (aSuffix > 0) suffix = ReadAnsi(b, li + aSuffix, ansi);
            }
            var full = basePath + (suffix ?? "");
            return string.IsNullOrWhiteSpace(full) ? null : full;
        }
        catch
        {
            return null;
        }
    }

    private static Encoding? _ansi;
    private static Encoding AnsiEncoding()
    {
        if (_ansi != null) return _ansi;
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _ansi = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage);
        }
        catch { _ansi = Encoding.Latin1; }
        return _ansi;
    }

    private static string ReadAnsi(byte[] b, int start, Encoding enc)
    {
        int end = start;
        while (end < b.Length && b[end] != 0) end++;
        return enc.GetString(b, start, end - start);
    }

    private static string ReadUnicode(byte[] b, int start)
    {
        int end = start;
        while (end + 1 < b.Length && (b[end] != 0 || b[end + 1] != 0)) end += 2;
        return Encoding.Unicode.GetString(b, start, end - start);
    }
}
