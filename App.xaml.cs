using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace NovaVpn;

public partial class App : System.Windows.Application
{
    private static readonly string LogDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NOVA VPN");

    private static readonly string LogPath =
        Path.Combine(LogDirectory, "nova-startup.log");

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            Log($"Starting NOVA VPN. OS={Environment.OSVersion}; Runtime={Environment.Version}; 64bit={Environment.Is64BitProcess}");

            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

            base.OnStartup(e);

            MainWindow = new MainWindow();
            MainWindow.Show();

            Log("MainWindow shown successfully.");
        }
        catch (Exception ex)
        {
            HandleException("Startup", ex);
            System.Windows.MessageBox.Show(
                BuildUserMessage(ex),
                "NOVA VPN — ошибка запуска",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        HandleException("Dispatcher", e.Exception);
        System.Windows.MessageBox.Show(
            BuildUserMessage(e.Exception),
            "NOVA VPN — ошибка",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
            HandleException("Unhandled", ex);
        else
            Log($"Unhandled exception: {e.ExceptionObject}");
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        HandleException("Task", e.Exception);
        e.SetObserved();
    }

    private static void HandleException(string source, Exception ex)
    {
        Log($"{source}: {ex}");
    }

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            File.AppendAllText(
                LogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    private static string BuildUserMessage(Exception ex)
    {
        var inner = ex.InnerException;
        var details = inner is null
            ? ex.Message
            : $"{ex.Message}{Environment.NewLine}{Environment.NewLine}Причина: {inner.Message}";

        return $"NOVA VPN не смогла запуститься.{Environment.NewLine}{Environment.NewLine}" +
               $"{details}{Environment.NewLine}{Environment.NewLine}" +
               $"Подробный лог: {LogPath}";
    }
}