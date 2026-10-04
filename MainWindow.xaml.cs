using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;

namespace NovaVpn;

public partial class MainWindow : Window
{
    private string? _tunnelName;
    private bool _connected;

    public MainWindow()
    {
        InitializeComponent();
    }

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_connected)
            {
                Disconnect();
                return;
            }

            var dlg = new OpenFileDialog
            {
                Filter = "VPN config (*.conf)|*.conf",
                Title = "Выберите конфигурацию AmneziaWG / WireGuard"
            };

            if (dlg.ShowDialog() != true)
                return;

            ServerName.Text = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
            StatusText.Text = "ПОДКЛЮЧЕНИЕ…";

            var engine = FindEngine();
            if (engine is null)
                throw new InvalidOperationException(
                    "Не найден AmneziaWG/WireGuard. Установите AmneziaWG для Windows и повторите попытку.");

            _tunnelName = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
            Run(engine, $"/installtunnelservice \"{dlg.FileName}\"");

            _connected = true;
            StatusText.Text = "ПОДКЛЮЧЕНО";
            ConnectButton.Content = "ОТКЛЮЧИТЬ";
        }
        catch (Exception ex)
        {
            _connected = false;
            StatusText.Text = "ОШИБКА";
            MessageBox.Show(ex.Message, "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Disconnect()
    {
        try
        {
            var engine = FindEngine();
            if (engine is not null && _tunnelName is not null)
                Run(engine, $"/uninstalltunnelservice \"{_tunnelName}\"");
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _tunnelName = null;
            _connected = false;
            StatusText.Text = "ОТКЛЮЧЕНО";
            ConnectButton.Content = "ИМПОРТИРОВАТЬ И ПОДКЛЮЧИТЬ";
        }
    }

    private static string? FindEngine()
    {
        var candidates = new[]
        {
            System.IO.Path.Combine(AppContext.BaseDirectory, "amneziawg.exe"),
            System.IO.Path.Combine(AppContext.BaseDirectory, "wireguard.exe"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AmneziaWG", "amneziawg.exe"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WireGuard", "wireguard.exe"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "AmneziaWG", "amneziawg.exe"),
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "WireGuard", "wireguard.exe")
        };

        return candidates.FirstOrDefault(System.IO.File.Exists);
    }

    private static void Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args,
            UseShellExecute = true,
            WorkingDirectory = System.IO.Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory
        });

        if (p is null)
            throw new InvalidOperationException("Не удалось запустить VPN-движок.");

        if (!p.WaitForExit(15000))
            throw new TimeoutException("VPN-движок не завершил операцию за 15 секунд.");

        if (p.ExitCode != 0)
            throw new InvalidOperationException($"VPN-движок вернул код {p.ExitCode}.");
    }
}
