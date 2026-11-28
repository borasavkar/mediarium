using System.Runtime.InteropServices;

namespace Mediarium.Services;

/// <summary>
/// Sorts like Windows Explorer: "video 2" before "video 10", case-insensitive,
/// using the user's language rules (Turkish ı/i, ş, ğ…).
/// </summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x == null) return -1;
        if (y == null) return 1;
        return StrCmpLogicalW(x, y);
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string a, string b);
}
