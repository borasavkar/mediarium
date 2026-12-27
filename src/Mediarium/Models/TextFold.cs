namespace Mediarium.Models;

/// <summary>Makes text comparable for searching: case does not matter, and neither does the Turkish dotted/dotless i,
/// so "rimini" also finds "RİMİNİ" and "RIMINI".</summary>
public static class TextFold
{
    public static string Fold(string s) =>
        s.ToLowerInvariant().Replace("i\u0307", "i").Replace('İ', 'i').Replace('ı', 'i');

    /// <summary>Two spellings of one person's name: "İREM" and "irem", "IŞIK" and "Işık".</summary>
    public static bool Same(string? a, string? b) => a == null || b == null ? a == b : a == b || Fold(a.Trim()) == Fold(b.Trim());

    /// <summary>For lists of people's names, where <see cref="Same"/> decides.</summary>
    public static readonly IEqualityComparer<string> Names = new NameComparer();

    private sealed class NameComparer : IEqualityComparer<string>
    {
        public bool Equals(string? a, string? b) => Same(a, b);
        public int GetHashCode(string s) => Fold(s.Trim()).GetHashCode();
    }
}
