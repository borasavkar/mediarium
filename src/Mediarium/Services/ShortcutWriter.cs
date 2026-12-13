using System.Runtime.InteropServices;

namespace Mediarium.Services;

/// <summary>
/// Points a .lnk shortcut at a new file. A shortcut stores its target twice (the shell item list and the
/// "link info" block). Changing TargetPath on an existing shortcut updates only the first one; the second keeps
/// the old path, which other programs (and this app's own reader) still see. So the shortcut is written anew
/// with the same name and settings instead.
/// </summary>
public static class ShortcutWriter
{
    /// <summary>A new shortcut to a file (which must exist, so Windows writes both copies of the target). STA thread.</summary>
    public static void Create(string lnk, string target)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        try
        {
            dynamic sc = shell.CreateShortcut(lnk);
            sc.TargetPath = target;
            sc.WorkingDirectory = Path.GetDirectoryName(target)!;
            sc.Save();
            Marshal.FinalReleaseComObject(sc);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    /// <summary>Call on an STA thread (the file-operations thread).</summary>
    public static void Retarget(string lnk, string newTarget)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        var tmp = Path.Combine(Path.GetDirectoryName(lnk)!, $"~mediarium-{Guid.NewGuid():N}.lnk");
        try
        {
            dynamic old = shell.CreateShortcut(lnk);
            string oldTarget = old.TargetPath ?? "";
            string args = old.Arguments ?? "", desc = old.Description ?? "", workDir = old.WorkingDirectory ?? "",
                   icon = old.IconLocation ?? "", hotkey = old.Hotkey ?? "";
            int style = old.WindowStyle;
            Marshal.FinalReleaseComObject(old);

            dynamic sc = shell.CreateShortcut(tmp);
            sc.TargetPath = newTarget;
            sc.Arguments = args;
            sc.Description = desc;
            // A start folder or icon that was the old file's folder or the old file itself follows the file.
            var oldDir = oldTarget.Length > 0 ? Path.GetDirectoryName(oldTarget) ?? "" : "";
            sc.WorkingDirectory = workDir.Length > 0 && string.Equals(workDir.TrimEnd('\\'), oldDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(newTarget)! : workDir;
            if (icon.Length > 0 && !icon.StartsWith(",", StringComparison.Ordinal))
                sc.IconLocation = oldTarget.Length > 0 && icon.StartsWith(oldTarget, StringComparison.OrdinalIgnoreCase)
                    ? newTarget + icon[oldTarget.Length..] : icon;
            if (style is 1 or 3 or 7) sc.WindowStyle = style;
            if (hotkey.Length > 0) { try { sc.Hotkey = hotkey; } catch (COMException) { } }
            sc.Save();
            Marshal.FinalReleaseComObject(sc);
            File.Move(tmp, lnk, overwrite: true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { }
        }
    }
}
