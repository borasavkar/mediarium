using System.Reflection;
using Mediarium.Data;

namespace Mediarium.Services;

/// <summary>
/// Helper programs that ship inside Mediarium.exe (MKVToolNix's mkvextract and mkvpropedit, with their
/// license). They are unpacked into the data folder the first time they are needed, so a computer without
/// MKVToolNix can still write MKV tags. An installed MKVToolNix is preferred (see MkvTagWriter).
/// </summary>
public static class BundledTools
{
    private const string MkvPrefix = "mkvtoolnix/";
    private static readonly Assembly Asm = typeof(BundledTools).Assembly;
    private static readonly object Gate = new();
    private static string? _mkvDir;

    public static bool HasMkvToolNix =>
        Asm.GetManifestResourceInfo(MkvPrefix + "mkvpropedit.exe") != null &&
        Asm.GetManifestResourceInfo(MkvPrefix + "mkvextract.exe") != null;

    /// <summary>Unpacks the bundled MKVToolNix (once) and returns its folder.</summary>
    public static string MkvToolNixDir()
    {
        lock (Gate)
        {
            if (_mkvDir != null && File.Exists(Path.Combine(_mkvDir, "mkvpropedit.exe"))) return _mkvDir;
            var names = Asm.GetManifestResourceNames().Where(n => n.StartsWith(MkvPrefix, StringComparison.Ordinal)).ToList();
            long total = 0;
            foreach (var n in names) { using var s = Asm.GetManifestResourceStream(n)!; total += s.Length; }

            // The folder name changes when a Mediarium update brings other MKVToolNix files.
            var root = Path.Combine(LibraryDb.AppDataDir, "tools");
            var dir = Path.Combine(root, $"mkvtoolnix-{total}");
            Directory.CreateDirectory(dir);
            foreach (var n in names)
            {
                using var s = Asm.GetManifestResourceStream(n)!;
                var target = Path.Combine(dir, n[MkvPrefix.Length..]);
                if (File.Exists(target) && new FileInfo(target).Length == s.Length) continue;
                var tmp = target + ".tmp";
                using (var f = File.Create(tmp)) s.CopyTo(f);
                File.Move(tmp, target, true);
            }

            // Copies left by older Mediarium versions (skipped if another Mediarium is using them).
            foreach (var old in Directory.EnumerateDirectories(root, "mkvtoolnix-*"))
                if (!old.Equals(dir, StringComparison.OrdinalIgnoreCase))
                    try { Directory.Delete(old, true); } catch { }

            return _mkvDir = dir;
        }
    }
}
