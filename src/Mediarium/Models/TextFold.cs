namespace Mediarium.Models;

/// <summary>Makes text comparable for searching: case does not matter, and neither does the Turkish dotted/dotless i,
/// so "rimini" also finds "RİMİNİ" and "RIMINI".</summary>
public static class TextFold
{
    public static string Fold(string s) =>
        s.ToLowerInvariant().Replace("i\u0307", "i").Replace('İ', 'i').Replace('ı', 'i');
}
