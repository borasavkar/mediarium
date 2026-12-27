using System.Globalization;
using System.Text;
using Mediarium.Models;

namespace Mediarium.Services;

/// <summary>
/// Finds names that are probably one name spelled in two ways: "Ada Star" and "Ada Starr", "Eva DeMarco" and
/// "Eva De Marco". Only the letters are compared; it says "look at these two", never which one is right.
/// </summary>
public static class NameLikeness
{
    /// <summary>The bare letters and digits: no case, accents, spaces or punctuation.</summary>
    public static string Key(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in TextFold.Fold(name).Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>How many letters may differ in a name of this length.</summary>
    private static int Allowed(int length) => length < 5 ? 0 : length < 9 ? 1 : 2;

    /// <summary>Share of the letters that differ (0 = the same letters), or null when the two are not alike. Takes <see cref="Key"/>s.</summary>
    public static double? Difference(string a, string b)
    {
        if (a.Length < 4 || b.Length < 4) return null;
        if (a == b) return 0;
        var longer = Math.Max(a.Length, b.Length);
        var allowed = Allowed(longer);
        if (Math.Abs(a.Length - b.Length) > allowed || !SameDigits(a, b)) return null; // "Scene 1" and "Scene 2" are two things
        var d = Edits(a, b, allowed);
        return d <= allowed ? d / (double)longer : null;
    }

    /// <summary>The text typed so far is (nearly) how the name starts. Takes <see cref="Key"/>s.</summary>
    public static bool StartsLike(string name, string typed)
    {
        if (typed.Length < 5) return false;
        for (var n = typed.Length - 1; n <= typed.Length + 1; n++)
            if (n <= name.Length && Difference(name[..n], typed) != null) return true;
        return Difference(name, typed) != null;
    }

    private static bool SameDigits(string a, string b) => a.Where(char.IsDigit).SequenceEqual(b.Where(char.IsDigit));

    /// <summary>Letters added, dropped, changed or swapped with the next one; anything above <paramref name="max"/> is just "too many".</summary>
    private static int Edits(string a, string b, int max)
    {
        var before = new int[b.Length + 1];
        var last = new int[b.Length + 1];
        var now = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) last[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            now[0] = i;
            var least = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var v = Math.Min(Math.Min(last[j], now[j - 1]) + 1, last[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, before[j - 2] + 1);
                now[j] = v;
                least = Math.Min(least, v);
            }
            if (least > max) return max + 1;
            (before, last, now) = (last, now, before);
        }
        return last[b.Length];
    }
}
