using Microsoft.Win32;

namespace Mediarium.Services;

/// <summary>
/// Tells whether Windows Explorer shows MKV tags through Icaros. Windows' own MKV reader shows no
/// rating; with Icaros as the .mkv property handler Explorer shows what Mediarium writes. Only reads the registry.
/// </summary>
public static class IcarosCheck
{
    public enum State { NotInstalled, InstalledNotForMkv, Active }

    public static State Get()
    {
        try
        {
            if (MkvHandlerDll() is { } dll && dll.Contains("Icaros", StringComparison.OrdinalIgnoreCase)) return State.Active;
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (Directory.Exists(Path.Combine(pf, "Icaros"))) return State.InstalledNotForMkv;
        }
        catch { }
        return State.NotInstalled;
    }

    /// <summary>The DLL Explorer uses to read .mkv properties.</summary>
    private static string? MkvHandlerDll()
    {
        using var h = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\PropertySystem\PropertyHandlers\.mkv");
        if (h?.GetValue(null) is not string clsid) return null;
        using var s = Registry.ClassesRoot.OpenSubKey($@"CLSID\{clsid}\InProcServer32");
        return s?.GetValue(null) as string;
    }
}
