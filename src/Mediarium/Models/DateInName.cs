using System.Text.RegularExpressions;

namespace Mediarium.Models;

/// <summary>Finds a whole date in a file name: "IMG-20171203-WA0001", "2019-05-02 12.30", "Ayşe 21.08.2010".</summary>
public static partial class DateInName
{
    [GeneratedRegex(@"(?<![0-9A-Za-z])(?:IMG|VID|PXL|WP|Screenshot)?[-_ ]?((?:19[89]|20\d)\d)([-_. ]?)(0[1-9]|1[0-2])\2(0[1-9]|[12]\d|3[01])(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex YearFirst();

    [GeneratedRegex(@"(?<!\d)(?:0[1-9]|[12]\d|3[01])([-_.])(?:0[1-9]|1[0-2])\1((?:19[89]|20\d)\d)(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex DayFirst();

    /// <summary>The year of that date, or 0.</summary>
    public static int Year(string fileName)
    {
        var a = YearFirst().Match(fileName);
        var text = a.Success ? a.Groups[1].Value : DayFirst().Match(fileName) is { Success: true } b ? b.Groups[2].Value : "";
        return int.TryParse(text, out var y) && y <= DateTime.Now.Year ? y : 0;
    }
}
