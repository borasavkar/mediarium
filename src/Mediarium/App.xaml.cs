using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Mediarium.Data;
using Mediarium.Services;

namespace Mediarium;

public partial class App : Application
{
    public static string ErrorLog => Path.Combine(LibraryDb.AppDataDir, "error.log");

    /// <summary>"0.3.0" (from the project's Version; the "+commit" build suffix is cut off).</summary>
    public static string Version { get; } =
        (System.Reflection.Assembly.GetExecutingAssembly()
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "")
        .Split('+')[0];

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, ex) =>
        {
            Log(ex.Exception);
            MessageBox.Show("Beklenmeyen bir hata oldu:\n\n" + ex.Exception.Message + "\n\nAyrıntı: " + ErrorLog,
                Edition.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            ex.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, ex) => { Log(ex.Exception); ex.SetObserved(); };

        // Every window gets a dark title bar to match the rest of the app.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) => UseDarkTitleBar((Window)s)));
        // The library of older versions is split into videos, photos and music before anything opens it.
        try { Edition.Prepare(LibraryDb.AppDataDir); LibraryDb.SplitOldLibrary(); }
        catch (Exception ex)
        {
            Log(ex);
            MessageBox.Show("Kitaplık açılamadı; hiçbir bilgi silinmedi. Mediarium açıksa onu kapatıp yeniden deneyin.\n\n" + ex.Message,
                Edition.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            Environment.Exit(1);
        }
        base.OnStartup(e);
    }

    private static void UseDarkTitleBar(Window w)
    {
        try
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;
            int on = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
            int caption = 0x002C2826; // COLORREF (0x00BBGGRR) of #26282C, the panel colour
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
        }
        catch { /* older Windows: keep the default title bar */ }
    }

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_CAPTION_COLOR = 35;
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(LibraryDb.AppDataDir);
            File.AppendAllText(ErrorLog, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch { }
    }
}
