using System.Numerics;
using Mediarium.Models;

namespace Mediarium.Services;

/// <summary>
/// Decides whose face a print is. Each person is described by a small, varied set of clean examples, and a face is
/// compared with the closest few of them together: one wrong example can then no longer pull in strangers, who would
/// become examples themselves and pull in more. Faces the user said no to count against the person.
/// </summary>
public sealed class FaceMatcher
{
    /// <summary>Ask the user from <see cref="Ask"/> on; add without asking from <see cref="Auto"/> on, if nobody else is nearly as close.
    /// Measured on a real collection: about 1 in 100 strangers reaches Ask, 1 in 1000 reaches Auto.</summary>
    public const double Ask = Edition.Ask, Auto = Edition.Auto, AutoMargin = Edition.AutoMargin;

    /// <summary>Below this a face hardly looks like a trained person any more: about 1 in 70 of their own faces, but 19 in 20 strangers.</summary>
    public const double Not = Edition.Not;

    /// <summary>So many faces checked by the user make a person "trained": only then names are added without asking.</summary>
    public const int TrainedFrom = 5;

    /// <summary>Faces at least this alike (on average) go into one group.</summary>
    public const double SameGroup = Edition.SameGroup;

    /// <summary>Groups whose middles are at least this alike become one (see <see cref="Join"/>).</summary>
    public const double SameMiddle = Edition.SameMiddle;

    /// <summary>A face is the same stranger as ignored ones when it is this alike to one of them, or to two on average. Stricter than
    /// for people: measured on a real collection it finds 8 in 10 repeats and hides about 1 in 40 faces of someone never ignored.</summary>
    public const double SameIgnored = Edition.SameIgnored, SameIgnoredPair = Edition.SameIgnoredPair, IgnoredMargin = Edition.IgnoredMargin;

    private const int MaxExamples = 40;
    private readonly (long MediaId, float[] Print)[] _ignored;

    public sealed record Person(string Name, (long MediaId, float[] Print)[] Examples, float[][] Rejected, bool Trained);

    public IReadOnlyList<Person> People { get; }
    private readonly Dictionary<string, Person> _byName;

    /// <param name="sure">Faces whose name the user has checked.</param>
    /// <param name="named">Other named faces that were kept as examples (may contain mistakes).</param>
    /// <param name="not">Faces the user said are not this person.</param>
    /// <param name="ignored">Faces the user doesn't want to be asked about.</param>
    public FaceMatcher(IEnumerable<(long MediaId, string Name, float[] Print)> sure,
        IEnumerable<(long MediaId, string Name, float[] Print)> named, IEnumerable<(string Name, float[] Print)> not,
        IEnumerable<(long MediaId, float[] Print)>? ignored = null)
    {
        _ignored = ignored?.ToArray() ?? Array.Empty<(long, float[])>();
        var s = sure.ToLookup(x => x.Name.Trim(), x => (x.MediaId, x.Print), TextFold.Names);
        var n = named.ToLookup(x => x.Name.Trim(), x => (x.MediaId, x.Print), TextFold.Names);
        var no = not.ToLookup(x => x.Name.Trim(), x => x.Print, TextFold.Names);
        People = s.Select(g => g.Key).Concat(n.Select(g => g.Key)).Distinct(TextFold.Names).AsParallel()
            .Select(name =>
            {
                var good = s[name].ToList();
                var trained = good.Count >= TrainedFrom;
                if (!trained) good = Cleanest(good, n[name].ToList());
                return new Person(name, Varied(good), no[name].ToArray(), trained);
            }).ToList();
        _byName = People.ToDictionary(p => p.Name, TextFold.Names);
    }

    /// <summary>The unchecked examples that belong together: the group around the checked ones, or else the largest group.</summary>
    private static List<(long, float[])> Cleanest(List<(long MediaId, float[] Print)> sure, List<(long MediaId, float[] Print)> named)
    {
        if (named.Count == 0) return sure;
        var groups = Group(named.Select(x => x.Print).ToList(), SameGroup);
        var pick = sure.Count == 0 ? groups[0]
            : groups.FirstOrDefault(g => g.Average(i => sure.Max(s => FaceAi.Similarity(s.Print, named[i].Print))) >= Ask) ?? Array.Empty<int>();
        return sure.Concat(pick.Select(i => named[i])).ToList();
    }

    /// <summary>Up to <see cref="MaxExamples"/> faces that differ from each other: near-copies teach nothing and only cost time.</summary>
    private static (long, float[])[] Varied(List<(long MediaId, float[] Print)> faces)
    {
        foreach (var limit in new[] { 0.6, 0.75, 0.95 })
        {
            var keep = new List<(long, float[] Print)>();
            foreach (var f in faces)
            {
                if (keep.Count >= MaxExamples) break;
                if (keep.All(k => FaceAi.Similarity(k.Print, f.Print) < limit)) keep.Add(f);
            }
            if (keep.Count >= 15 || limit > 0.9) return keep.ToArray();
        }
        return Array.Empty<(long, float[])>();
    }

    /// <summary>How much a face looks like a person: the average of the three closest examples (of other photos).</summary>
    public static double Score(Person p, float[] print, long mediaId)
    {
        double a = -1, b = -1, c = -1;
        int n = 0;
        foreach (var (id, ex) in p.Examples)
        {
            if (id == mediaId) continue;
            n++;
            var s = FaceAi.Similarity(ex, print);
            if (s > a) { c = b; b = a; a = s; }
            else if (s > b) { c = b; b = s; }
            else if (s > c) c = s;
        }
        if (n == 0) return 0;
        // Closer to a face the user said no to than to the person: no.
        foreach (var no in p.Rejected)
            if (FaceAi.Similarity(no, print) is var s && s >= Edition.Rejected && s > a) return 0;
        return n == 1 ? a : n == 2 ? (a + b) / 2 : (a + b + c) / 3;
    }

    public double Score(string name, float[] print, long mediaId) =>
        _byName.TryGetValue(name.Trim(), out var p) ? Score(p, print, mediaId) : 0;

    /// <summary>Someone the user has already ignored in another photo, and not rather a person they named.</summary>
    /// <param name="person">How much the face looks like the closest person (0 = nobody).</param>
    public bool LooksIgnored(float[] print, long mediaId, double person)
    {
        double a = -1, b = -1;
        foreach (var (id, ex) in _ignored)
        {
            if (id == mediaId) continue;
            var s = FaceAi.Similarity(ex, print);
            if (s > a) { b = a; a = s; }
            else if (s > b) b = s;
        }
        return a > person + IgnoredMargin && (a >= SameIgnored || (a + b) / 2 >= SameIgnoredPair);
    }

    /// <summary>The person a face looks most like, and how far ahead of the next one. Null below <see cref="Ask"/>.</summary>
    public (Person Person, double Score, bool Sure)? Best(float[] print, long mediaId, Func<string, bool> skip)
    {
        Person? who = null;
        double best = 0, second = 0;
        foreach (var p in People)
        {
            if (skip(p.Name)) continue;
            var s = Score(p, print, mediaId);
            if (s > best) { second = best; best = s; who = p; }
            else if (s > second) second = s;
        }
        if (who == null || best < Ask) return null;
        return (who, best, who.Trained && best >= Auto && best - second >= AutoMargin);
    }

    /// <summary>
    /// Puts faces that look alike together (average-link clustering). Returns the groups, largest first; in each, the most
    /// typical faces first. Works on the groups' sums, so thousands of faces need no big table.
    /// </summary>
    public static List<int[]> Group(IReadOnlyList<float[]> prints, double same)
    {
        var result = new List<int[]>();
        int n = prints.Count;
        if (n == 0) return result;
        int dim = prints[0].Length;
        var sum = new float[n * dim];
        for (int i = 0; i < n; i++) prints[i].CopyTo(sum, i * dim);
        var members = Enumerable.Range(0, n).Select(i => new List<int> { i }).ToArray();
        var active = Enumerable.Range(0, n).ToList();
        var place = Enumerable.Range(0, n).ToArray(); // where each group sits in "active"
        void Drop(int g)
        {
            var last = active[^1];
            active[place[g]] = last;
            place[last] = place[g];
            active.RemoveAt(active.Count - 1);
        }
        // Follow "most similar group" links until two point at each other; merging those never makes another pair more similar,
        // so a group whose best match is below the limit is finished.
        var chain = new List<int>();
        while (active.Count > 0)
        {
            if (chain.Count == 0) chain.Add(active[^1]);
            var a = chain[^1];
            var before = chain.Count > 1 ? chain[^2] : -1;
            (double S, int B) Closest(int from, int to)
            {
                (double S, int B) top = (double.MinValue, -1);
                var sa = sum.AsSpan(a * dim, dim);
                for (int i = from; i < to; i++)
                {
                    var b = active[i];
                    if (b == a) continue;
                    var s = Dot(sa, sum.AsSpan(b * dim, dim)) / members[b].Count;
                    if (s > top.S || (s == top.S && b == before)) top = (s, b);
                }
                return top;
            }
            var (bs, best) = (double.MinValue, -1);
            if (active.Count < 1000) (bs, best) = Closest(0, active.Count);
            else
            {
                int parts = Math.Max(1, Environment.ProcessorCount / 2), size = active.Count / parts + 1;
                var tops = new (double S, int B)[parts];
                Parallel.For(0, parts, p => tops[p] = Closest(Math.Min(p * size, active.Count), Math.Min((p + 1) * size, active.Count)));
                foreach (var t in tops)
                    if (t.B >= 0 && (t.S > bs || (t.S == bs && t.B == before))) (bs, best) = t;
            }
            if (best < 0 || bs / members[a].Count < same)
            {
                result.Add(members[a].ToArray());
                Drop(a);
                chain.RemoveAt(chain.Count - 1);
            }
            else if (best == before)
            {
                for (int i = 0; i < dim; i++) sum[best * dim + i] += sum[a * dim + i];
                members[best].AddRange(members[a]);
                Drop(a);
                chain.RemoveRange(chain.Count - 2, 2);
            }
            else chain.Add(best);
        }
        for (int g = 0; g < result.Count; g++)
        {
            var mid = new float[dim];
            foreach (var i in result[g]) for (int k = 0; k < dim; k++) mid[k] += prints[i][k];
            result[g] = result[g].OrderByDescending(i => Dot(mid, prints[i])).ToArray();
        }
        return result.OrderByDescending(g => g.Length).ToList();
    }

    /// <summary>
    /// Average-link groups split one person into several when the faces vary a lot: the average of all pairs is then low,
    /// although the middles of the groups point the same way. This joins such groups. Measured on a real collection:
    /// about a quarter fewer groups, hardly more faces in a wrong group.
    /// </summary>
    public static List<int[]> Join(IReadOnlyList<float[]> prints, List<int[]> groups, double same)
    {
        int n = groups.Count;
        if (n < 2) return groups;
        var sum = groups.Select(g => Sum(g)).ToArray();
        var mid = sum.Select(Unit).ToArray();
        var alive = Enumerable.Repeat(true, n).ToArray();
        var members = groups.Select(g => g.ToList()).ToArray();
        var near = new (double S, int B)[n];
        (double, int) Nearest(int a)
        {
            (double S, int B) top = (double.MinValue, -1);
            for (int b = 0; b < n; b++)
                if (b != a && alive[b] && Dot(mid[a], mid[b]) is var s && s > top.S) top = (s, b);
            return top;
        }
        Parallel.For(0, n, i => near[i] = Nearest(i));
        while (true)
        {
            int a = -1;
            for (int i = 0; i < n; i++) if (alive[i] && near[i].B >= 0 && (a < 0 || near[i].S > near[a].S)) a = i;
            if (a < 0 || near[a].S < same) break;
            var b = near[a].B;
            for (int k = 0; k < sum[a].Length; k++) sum[a][k] += sum[b][k];
            mid[a] = Unit(sum[a]);
            members[a].AddRange(members[b]);
            alive[b] = false;
            near[a] = Nearest(a);
            for (int i = 0; i < n; i++)
            {
                if (!alive[i] || i == a) continue;
                if (near[i].B == a || near[i].B == b) near[i] = Nearest(i);
                else if (Dot(mid[i], mid[a]) is var s && s > near[i].S) near[i] = (s, a);
            }
        }
        return Enumerable.Range(0, n).Where(i => alive[i])
            .Select(i => members[i].OrderByDescending(x => Dot(mid[i], prints[x])).ToArray()).OrderByDescending(g => g.Length).ToList();

        float[] Sum(int[] g)
        {
            var v = new float[prints[0].Length];
            foreach (var i in g) for (int k = 0; k < v.Length; k++) v[k] += prints[i][k];
            return v;
        }
    }

    private static float[] Unit(float[] v)
    {
        var len = (float)Math.Sqrt(Dot(v, v));
        return len < 1e-9f ? v : v.Select(x => x / len).ToArray();
    }

    public static double Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        int n = Math.Min(a.Length, b.Length), i = 0;
        var v = Vector<float>.Zero;
        for (; i <= n - Vector<float>.Count; i += Vector<float>.Count)
            v += new Vector<float>(a.Slice(i)) * new Vector<float>(b.Slice(i));
        double s = Vector.Sum(v);
        for (; i < n; i++) s += a[i] * b[i];
        return s;
    }
}
