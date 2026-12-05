using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Mediarium.Services;

/// <summary>
/// Opens the file's folder in Explorer with the file selected.
/// "explorer /select" often opens the folder without selecting anything on Windows 11
/// (folder already open, tabs, long paths); the shell function below does not.
/// </summary>
public static class ShellSelect
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr bindCtx, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr[]? apidl, uint flags);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr pv);

    public static void Show(string path)
    {
        if (File.Exists(path) && TrySelect(path)) return;
        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
            return;
        }
        // The file is gone: open the nearest folder that still exists.
        var dir = Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) dir = Path.GetDirectoryName(dir);
        if (!string.IsNullOrEmpty(dir))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = false });
    }

    /// <summary>Selects the item in its folder window (reuses an open window of that folder).</summary>
    internal static bool TrySelect(string path)
    {
        if (SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) != 0 || pidl == IntPtr.Zero) return false;
        try { return SHOpenFolderAndSelectItems(pidl, 0, null, 0) == 0; }
        finally { CoTaskMemFree(pidl); }
    }

    /// <summary>For tests: can the shell resolve this path to an item?</summary>
    public static bool CanResolve(string path)
    {
        if (SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) != 0 || pidl == IntPtr.Zero) return false;
        CoTaskMemFree(pidl);
        return true;
    }
}
