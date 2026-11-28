namespace Mediarium.Services;

/// <summary>Finds helper programs (FFmpeg, MKVToolNix): next to the app, in a chosen folder, or on PATH.</summary>
public static class ToolLocator
{
    public static string? Find(string exe, string? folder = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(folder)) candidates.Add(Path.Combine(folder, exe));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, exe));
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            candidates.Add(Path.Combine(dir.Trim(), exe));
        // MKVToolNix's own installer puts it here and does not always add it to PATH.
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "MKVToolNix", exe));
        var found = candidates.FirstOrDefault(File.Exists);
        return found == null ? null : ResolveScoopShim(found);
    }

    /// <summary>Scoop puts a small launcher in "shims"; use the real exe so processes can be stopped cleanly.</summary>
    private static string ResolveScoopShim(string exe)
    {
        try
        {
            var shim = Path.ChangeExtension(exe, ".shim");
            if (!File.Exists(shim)) return exe;
            foreach (var line in File.ReadAllLines(shim))
            {
                var kv = line.Split('=', 2, StringSplitOptions.TrimEntries);
                if (kv.Length == 2 && kv[0] == "path" && File.Exists(kv[1].Trim('"'))) return kv[1].Trim('"');
            }
        }
        catch { }
        return exe;
    }
}
