using System.Globalization;

namespace Mediarium.Models;

/// <summary>
/// A face in a photo: a box in fractions of the picture as it is shown (upright, after the EXIF rotation),
/// top-left corner X/Y plus width/height, all 0..1. Name is empty for a face nobody has named yet.
/// </summary>
public sealed record FaceBox(string Name, double X, double Y, double W, double H)
{
    public bool HasName => Name.Trim().Length > 0;

    /// <summary>"x,y,w,h|Name" (kept in the app's database).</summary>
    public string Serialize() => string.Create(CultureInfo.InvariantCulture, $"{X:0.#####},{Y:0.#####},{W:0.#####},{H:0.#####}|{Name}");

    public static FaceBox? Parse(string s)
    {
        var bar = s.IndexOf('|');
        if (bar < 0) return null;
        var n = s[..bar].Split(',');
        if (n.Length != 4) return null;
        var v = new double[4];
        for (int i = 0; i < 4; i++)
            if (!double.TryParse(n[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
        return Clamp(s[(bar + 1)..], v[0], v[1], v[2], v[3]);
    }

    /// <summary>Keeps the box inside the picture.</summary>
    public static FaceBox? Clamp(string name, double x, double y, double w, double h)
    {
        x = Math.Clamp(x, 0, 1); y = Math.Clamp(y, 0, 1);
        w = Math.Clamp(w, 0, 1 - x); h = Math.Clamp(h, 0, 1 - y);
        return w <= 0.001 || h <= 0.001 ? null : new FaceBox(name, x, y, w, h);
    }

    /// <summary>How much two boxes cover each other (0 = apart, 1 = the same box).</summary>
    public double Overlap(FaceBox o)
    {
        var ix = Math.Max(0, Math.Min(X + W, o.X + o.W) - Math.Max(X, o.X));
        var iy = Math.Max(0, Math.Min(Y + H, o.Y + o.H) - Math.Max(Y, o.Y));
        var inter = ix * iy;
        var union = W * H + o.W * o.H - inter;
        return union <= 0 ? 0 : inter / union;
    }

    /// <summary>Tells which faces of a photo are not worth asking about: too small to recognise, or of people far in the background.
    /// The limits come from a real collection: they cover about half of the faces its owner didn't want to name and 1 in 30 of those they named.</summary>
    /// <param name="all">All faces of the photo: "background" depends on how big the biggest one is.</param>
    /// <param name="width">The photo's size in pixels; 0 = not known (then nothing is left out).</param>
    public static Func<FaceBox, bool> FarAway(IEnumerable<FaceBox> all, double width, double height)
    {
        if (width <= 0 || height <= 0) return _ => false;
        double Size(FaceBox b) => Math.Min(b.W * width, b.H * height);
        double biggest = all.Select(Size).DefaultIfEmpty().Max(), side = Math.Min(width, height);
        return b => Size(b) is var s && (s < 30 || s < side * 0.025 || (s < biggest * 0.5 && s < side * 0.06));
    }

    // ---------- EXIF orientation ----------
    // A point (u, v) of the stored picture is shown at (X, Y). Orientations 6 and 8 undo each other;
    // the others undo themselves.
    private static (double, double) Map(int orientation, double u, double v) => orientation switch
    {
        2 => (1 - u, v),
        3 => (1 - u, 1 - v),
        4 => (u, 1 - v),
        5 => (v, u),
        6 => (1 - v, u),
        7 => (1 - v, 1 - u),
        8 => (v, 1 - u),
        _ => (u, v),
    };

    private FaceBox MapBox(int orientation)
    {
        var (ax, ay) = Map(orientation, X, Y);
        var (bx, by) = Map(orientation, X + W, Y + H);
        return new FaceBox(Name, Math.Min(ax, bx), Math.Min(ay, by), Math.Abs(bx - ax), Math.Abs(by - ay));
    }

    /// <summary>From the stored picture's frame (what MWG regions use) to the shown one.</summary>
    public FaceBox FromStored(int orientation) => MapBox(orientation);

    /// <summary>From the shown picture to the stored one.</summary>
    public FaceBox ToStored(int orientation) => MapBox(orientation switch { 6 => 8, 8 => 6, var o => o });
}
