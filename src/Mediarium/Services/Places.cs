using System.Globalization;
using System.IO.Compression;

namespace Mediarium.Services;

/// <summary>
/// Turns a photo's GPS position into a place name with a list that ships inside the exe (GeoNames, see Tools\Places).
/// Nothing is sent anywhere. In Turkey a place is "district, province" ("Çeşme, İzmir"), elsewhere "city, country".
/// </summary>
public static class Places
{
    /// <summary>Farther than this from any place in the list: no name (the sea, empty land), rather than a wrong one.</summary>
    private const double MaxKm = 50;
    private const double KmPerDegree = 111.2;

    private sealed record Place(string Name, double Lat, double Lon);
    private sealed record Data(Dictionary<(int Lat, int Lon), List<Place>> Cells, List<string> Turkish, HashSet<string> Provinces);

    private static readonly Lazy<Data> All = new(Load);

    private static Data Load()
    {
        using var s = typeof(Places).Assembly.GetManifestResourceStream("places/places.txt.gz")
            ?? throw new FileNotFoundException("Yer listesi exe'de yok.");
        using var r = new StreamReader(new GZipStream(s, CompressionMode.Decompress));
        var provinces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var regions = new List<(string Name, List<(string Place, int Lat, int Lon)> Places)>();
        while (r.ReadLine() is { } line)
        {
            // "#country" or "##province of Turkey", then its places.
            if (line.StartsWith("##")) provinces.Add(line[2..]);
            if (line.StartsWith('#')) { regions.Add((line.TrimStart('#'), new())); continue; }
            var p = line.Split('\t');
            regions[^1].Places.Add((p[0], int.Parse(p[1], CultureInfo.InvariantCulture), int.Parse(p[2], CultureInfo.InvariantCulture)));
        }
        var cells = new Dictionary<(int, int), List<Place>>();
        var turkish = new SortedSet<string>(NaturalComparer.Instance);
        foreach (var (region, places) in regions)
        {
            foreach (var p in places)
            {
                var name = p.Place == region ? region : $"{p.Place}, {region}";
                var place = new Place(name, p.Lat / 1000.0, p.Lon / 1000.0);
                var key = Cell(place.Lat, place.Lon);
                if (!cells.TryGetValue(key, out var list)) cells[key] = list = new();
                list.Add(place);
                if (provinces.Contains(region)) turkish.Add(name);
            }
        }
        return new Data(cells, turkish.ToList(), provinces);
    }

    private static (int, int) Cell(double lat, double lon) => ((int)Math.Floor(lat), (int)Math.Floor(lon));

    /// <summary>Districts and provinces of Turkey, to choose from while typing.</summary>
    public static IReadOnlyList<string> Turkish => All.Value.Turkish;
    public static bool IsProvince(string name) => All.Value.Provinces.Contains(name.Trim());

    /// <summary>The name of the nearest place, or null when there is none near.</summary>
    public static string? NameOf(double lat, double lon)
    {
        Place? best = null;
        double bestKm = MaxKm;
        var cos = Math.Max(0.01, Math.Cos(lat * Math.PI / 180));
        var across = Math.Min(180, (int)Math.Ceiling(MaxKm / KmPerDegree / cos)); // a degree of longitude is short in the north
        var (cy, cx) = Cell(lat, lon);
        for (int y = cy - 1; y <= cy + 1; y++)
            for (int x = cx - across; x <= cx + across; x++)
            {
                if (!All.Value.Cells.TryGetValue((y, (x + 540) % 360 - 180), out var list)) continue;
                foreach (var p in list)
                {
                    var dx = Math.Abs(p.Lon - lon);
                    if (dx > 180) dx = 360 - dx;
                    var km = KmPerDegree * Math.Sqrt((p.Lat - lat) * (p.Lat - lat) + dx * cos * dx * cos);
                    if (km < bestKm) { bestKm = km; best = p; }
                }
            }
        return best?.Name;
    }
}
