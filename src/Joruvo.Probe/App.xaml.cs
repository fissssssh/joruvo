using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Joruvo.Probe;

/// <summary>
/// Creates the probe window manually so startup failures are logged instead of silently
/// terminating the process (a WinExe has no console).
/// </summary>
public partial class App : Application
{
    private static readonly string LogDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Joruvo");

    private static readonly string CrashLogPath = Path.Combine(LogDirectory, "crash.log");
    private static readonly string ProbeLogPath = Path.Combine(LogDirectory, "probe.log");

    protected override void OnStartup(StartupEventArgs e)
    {
        AppendLog("App.OnStartup");
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            LogCrash("Startup", ex);
            MessageBox.Show(
                "Joruvo Probe 启动失败：\n\n" + ex.Message + "\n\n日志：" + CrashLogPath,
                "Joruvo Probe",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogCrash("Dispatcher", e.Exception);
        MessageBox.Show(
            "Joruvo Probe 发生未处理异常：\n\n" + e.Exception.Message + "\n\n日志：" + CrashLogPath,
            "Joruvo Probe",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
        Shutdown(1);
    }

    private static void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        LogCrash("AppDomain", e.ExceptionObject as Exception);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogCrash("Task", e.Exception);
        e.SetObserved();
    }

    private static void LogCrash(string source, Exception? exception)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var text =
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {source}{Environment.NewLine}" +
                $"{exception}{Environment.NewLine}" +
                $"OS: {Environment.OSVersion}{Environment.NewLine}" +
                $".NET: {Environment.Version}{Environment.NewLine}{Environment.NewLine}";
            File.AppendAllText(CrashLogPath, text);
        }
        catch
        {
            // Best effort.
        }
    }

    private static void AppendLog(string message)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            File.AppendAllText(
                ProbeLogPath,
                $"{DateTime.Now:HH:mm:ss.fff} [app] {message}{Environment.NewLine}");
        }
        catch
        {
            // Best effort.
        }
    }
}
