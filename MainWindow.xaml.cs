using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Microsoft.Win32;

namespace NovaVpn;

public partial class MainWindow : Window
{
    private readonly string _configDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NOVA VPN", "configs");

    private string? _selectedConfig;
    private string? _tunnelName;
    private bool _connected;
    private readonly Forms.NotifyIcon _trayIcon;
    private readonly DispatcherTimer _statusTimer;

    public MainWindow()
    {
        InitializeComponent();
        Directory.CreateDirectory(_configDirectory);
        ConfigFolderText.Text = _configDirectory;
        LoadConfigs();
        CheckEngine(false);
        AutostartBox.IsChecked = IsAutostartEnabled();

        _trayIcon = new Forms.NotifyIcon
        {
            Text = "NOVA VPN",
            Icon = System.Drawing.SystemIcons.Shield,
            Visible = true
        };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Открыть NOVA VPN", null, (_, _) => Dispatcher.Invoke(ShowWindow));
        menu.Items.Add("Подключить", null, (_, _) => Dispatcher.Invoke(() => { if (!_connected && _selectedConfig is not null) ConnectConfig(_selectedConfig); }));
        menu.Items.Add("Отключить", null, (_, _) => Dispatcher.Invoke(() => { if (_connected) Disconnect(); }));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Dispatcher.Invoke(Close));
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowWindow);

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _statusTimer.Tick += (_, _) => RefreshConnectionState();
        _statusTimer.Start();
    }

    private void ShowWindow()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void RefreshConnectionState()
    {
        if (_selectedConfig is null) return;
        if (_connected)
        {
            StatusText.Text = "ПОДКЛЮЧЕНО";
            ConnectButton.Content = "ОТКЛЮЧИТЬ";
        }
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized && MinimizeBox.IsChecked == true)
            Hide();
    }

    protected override void OnClosed(EventArgs e)
    {
        _statusTimer.Stop();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        base.OnClosed(e);
    }

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (_connected) { Disconnect(); return; }
        if (_selectedConfig is null)
        {
            ImportConfig();
            return;
        }
        ConnectConfig(_selectedConfig);
    }

    private void Import_Click(object sender, RoutedEventArgs e) => ImportConfig();

    private void ImportConfig()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "VPN config (*.conf)|*.conf|All files (*.*)|*.*",
            Title = "Выберите конфигурацию AmneziaWG / WireGuard"
        };
        if (dlg.ShowDialog() != true) return;

        var safeName = Path.GetFileName(dlg.FileName);
        var target = Path.Combine(_configDirectory, safeName);
        File.Copy(dlg.FileName, target, true);
        _selectedConfig = target;
        LoadConfigs();
        SelectConfig(target);
        ConnectConfig(target);
    }

    private void ConnectConfig(string config)
    {
        try
        {
            var engine = FindEngine();
            if (engine is null)
                throw new InvalidOperationException("Не найден AmneziaWG/WireGuard. Установите VPN-движок и повторите попытку.");

            _selectedConfig = config;
            _tunnelName = Path.GetFileNameWithoutExtension(config);
            ServerName.Text = _tunnelName;
            ServerPath.Text = config;
            StatusText.Text = "ПОДКЛЮЧЕНИЕ…";

            Run(engine, $"/installtunnelservice \"{config}\"");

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
            ConnectButton.Content = "ПОДКЛЮЧИТЬ";
        }
    }

    private void LoadConfigs()
    {
        var files = Directory.Exists(_configDirectory)
            ? Directory.GetFiles(_configDirectory, "*.conf").OrderBy(Path.GetFileName).ToArray()
            : Array.Empty<string>();

        ConfigList.Items.Clear();
        ServerList.Items.Clear();

        foreach (var file in files)
        {
            ConfigList.Items.Add(file);
            ServerList.Items.Add(Path.GetFileNameWithoutExtension(file));
        }

        if (_selectedConfig is not null)
            SelectConfig(_selectedConfig);
    }

    private void SelectConfig(string path)
    {
        _selectedConfig = path;
        ServerName.Text = Path.GetFileNameWithoutExtension(path);
        ServerPath.Text = path;
        var index = ServerList.Items.IndexOf(Path.GetFileNameWithoutExtension(path));
        if (index >= 0) ServerList.SelectedIndex = index;
    }

    private void ServerList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ServerList.SelectedItem is string name)
        {
            var path = Path.Combine(_configDirectory, name + ".conf");
            if (File.Exists(path)) SelectConfig(path);
        }
    }

    private void DeleteConfig_Click(object sender, RoutedEventArgs e)
    {
        if (ConfigList.SelectedItem is not string path || !File.Exists(path)) return;
        if (MessageBox.Show("Удалить выбранную конфигурацию?", "NOVA VPN", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (_connected && string.Equals(_tunnelName, Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase))
            Disconnect();
        File.Delete(path);
        if (string.Equals(_selectedConfig, path, StringComparison.OrdinalIgnoreCase)) _selectedConfig = null;
        LoadConfigs();
    }

    private void CheckEngine_Click(object sender, RoutedEventArgs e) => CheckEngine(true);

    private void CheckEngine(bool showDialog)
    {
        var engine = FindEngine();
        EngineText.Text = engine is null ? "Движок: НЕ НАЙДЕН" : $"Движок: {Path.GetFileName(engine)}";
        DiagnosticsText.Text = engine is null
            ? "VPN-движок не найден. NOVA сейчас работает как клиент управления AmneziaWG/WireGuard."
            : $"VPN-движок найден:\n{engine}\n\nКонфигураций: {Directory.GetFiles(_configDirectory, "*.conf").Length}\nАрхитектура процесса: x64";

        if (showDialog)
            MessageBox.Show(DiagnosticsText.Text, "Диагностика NOVA", MessageBoxButton.OK,
                engine is null ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    private static string? FindEngine()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "amneziawg.exe"),
            Path.Combine(AppContext.BaseDirectory, "awg.exe"),
            Path.Combine(AppContext.BaseDirectory, "wireguard.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AmneziaWG", "amneziawg.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AmneziaWG", "awg.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WireGuard", "wireguard.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "AmneziaWG", "amneziawg.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "AmneziaWG", "awg.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "WireGuard", "wireguard.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static void Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args,
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory
        }) ?? throw new InvalidOperationException("Не удалось запустить VPN-движок.");

        if (!p.WaitForExit(20000))
            throw new TimeoutException("VPN-движок не завершил операцию за 20 секунд.");
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"VPN-движок вернул код {p.ExitCode}.");
    }

    private void ShowPanel(UIElement panel)
    {
        HomePanel.Visibility = ServersPanel.Visibility = ConfigsPanel.Visibility =
            DiagnosticsPanel.Visibility = SettingsPanel.Visibility = Visibility.Collapsed;
        panel.Visibility = Visibility.Visible;
    }

    private void Home_Click(object sender, RoutedEventArgs e) => ShowPanel(HomePanel);
    private void Servers_Click(object sender, RoutedEventArgs e) => ShowPanel(ServersPanel);
    private void Configs_Click(object sender, RoutedEventArgs e) => ShowPanel(ConfigsPanel);
    private void Diagnostics_Click(object sender, RoutedEventArgs e) { CheckEngine(false); ShowPanel(DiagnosticsPanel); }
    private void Settings_Click(object sender, RoutedEventArgs e) => ShowPanel(SettingsPanel);

    private void OpenConfigs_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_configDirectory);
        Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{_configDirectory}\"", UseShellExecute = true });
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        var log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NOVA VPN", "nova-startup.log");
        if (!File.Exists(log)) File.WriteAllText(log, "NOVA VPN: лог пока пуст.\r\n");
        Process.Start(new ProcessStartInfo { FileName = "notepad.exe", Arguments = $"\"{log}\"", UseShellExecute = true });
    }

    private void Autostart_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
        if (key is null) return;
        if (AutostartBox.IsChecked == true)
            key.SetValue("NOVA VPN", $"\"{Environment.ProcessPath}\"");
        else
            key.DeleteValue("NOVA VPN", false);
    }

    private static bool IsAutostartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        return key?.GetValue("NOVA VPN") is not null;
    }
}