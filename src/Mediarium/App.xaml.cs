using System.Windows;
using Mediarium.Data;

namespace Mediarium;

public partial class App : Application
{
    public static string ErrorLog => Path.Combine(LibraryDb.AppDataDir, "error.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, ex) =>
        {
            Log(ex.Exception);
            MessageBox.Show("Beklenmeyen bir hata oldu:\n\n" + ex.Exception.Message + "\n\nAyrıntı: " + ErrorLog,
                "Mediarium", MessageBoxButton.OK, MessageBoxImage.Warning);
            ex.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, ex) => { Log(ex.Exception); ex.SetObserved(); };
        base.OnStartup(e);
    }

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
