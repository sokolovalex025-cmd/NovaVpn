using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace NovaVpn;

public partial class MainWindow : Window
{
    private readonly string _dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NOVA VPN");
    private readonly string _configDirectory;
    private readonly string _serversFile;
    private readonly List<ServerProfile> _servers = new();
    private ServerProfile? _selectedServer;
    private string? _tunnelName;
    private bool _connected;
    private readonly Forms.NotifyIcon _trayIcon;
    private readonly DispatcherTimer _statusTimer;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public MainWindow()
    {
        InitializeComponent();
        _configDirectory = Path.Combine(_dataDirectory, "configs");
        _serversFile = Path.Combine(_dataDirectory, "servers.json");
        Directory.CreateDirectory(_configDirectory);
        ConfigFolderText.Text = _configDirectory;

        LoadServers();
        LoadConfigs();
        CheckEngine(false);
        AutostartBox.IsChecked = IsAutostartEnabled();

        _trayIcon = new Forms.NotifyIcon
        {
            Text = "NOVA VPN",
            Icon = LoadTrayIcon(),
            Visible = true
        };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Открыть NOVA VPN", null, (_, _) => Dispatcher.Invoke(ShowWindow));
        menu.Items.Add("Подключить выбранный", null, (_, _) => Dispatcher.Invoke(() => ConnectSelectedServer()));
        menu.Items.Add("Отключить", null, (_, _) => Dispatcher.Invoke(Disconnect));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Dispatcher.Invoke(Close));
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowWindow);

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _statusTimer.Tick += (_, _) => RefreshConnectionState();
        _statusTimer.Start();
    }

    private static System.Drawing.Icon LoadTrayIcon()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "nova.ico");
        return File.Exists(path) ? new System.Drawing.Icon(path) : System.Drawing.SystemIcons.Shield;
    }

    private void ShowWindow()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void RefreshConnectionState()
    {
        if (_selectedServer is null) return;
        if (_connected)
        {
            StatusText.Text = "ПОДКЛЮЧЕНО";
            SideConnectionText.Text = $"Подключено: {_selectedServer.Name}";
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
        ConnectSelectedServer();
    }

    private void ConnectSelectedServer_Click(object sender, RoutedEventArgs e) => ConnectSelectedServer();

    private void ConnectSelectedServer()
    {
        if (_selectedServer is null)
        {
            ShowPanel(ServersPanel);
            System.Windows.MessageBox.Show("Сначала добавьте или выберите сервер.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ConnectServer(_selectedServer);
    }

    private void ConnectServer(ServerProfile server)
    {
        try
        {
            var engine = FindEngine();
            if (engine is null)
                throw new InvalidOperationException("Не найден AmneziaWG/WireGuard. Установите VPN-движок.");

            if (string.IsNullOrWhiteSpace(server.ConfigPath) || !File.Exists(server.ConfigPath))
                throw new InvalidOperationException("У этого сервера нет привязанной .conf конфигурации. Нажмите «Импортировать .conf» и выберите файл для этого сервера.");

            _selectedServer = server;
            _tunnelName = Path.GetFileNameWithoutExtension(server.ConfigPath);
            ServerName.Text = $"{server.Flag}  {server.Name}";
            ServerPath.Text = $"{server.Location} • {server.Endpoint} • {server.Protocol}";
            HomeServerLocation.Text = $"{server.Flag}  {server.Name}";
            HomeEndpoint.Text = server.Endpoint;
            HomeProvider.Text = $"Провайдер: {(string.IsNullOrWhiteSpace(server.Provider) ? "—" : server.Provider)}";
            HomePing.Text = $"Ping: {server.LatencyText}";
            StatusText.Text = "ПОДКЛЮЧЕНИЕ…";

            Run(engine, $"/installtunnelservice \"{server.ConfigPath}\"");
            _connected = true;
            server.LastConnected = DateTime.Now;
            SaveServers();

            StatusText.Text = "ПОДКЛЮЧЕНО";
            SideConnectionText.Text = $"Подключено: {server.Name}";
            ConnectButton.Content = "ОТКЛЮЧИТЬ";
        }
        catch (Exception ex)
        {
            _connected = false;
            StatusText.Text = "ОШИБКА";
            SideConnectionText.Text = "Ошибка подключения";
            System.Windows.MessageBox.Show(ex.Message, "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Error);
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
            System.Windows.MessageBox.Show(ex.Message, "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _tunnelName = null;
            _connected = false;
            StatusText.Text = "ОТКЛЮЧЕНО";
            SideConnectionText.Text = "Отключено";
            ConnectButton.Content = "ПОДКЛЮЧИТЬ";
        }
    }

    private void AddServer_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ServerEditorWindow();
        dialog.Owner = this;
        if (dialog.ShowDialog() == true)
        {
            _servers.Add(dialog.Server);
            _selectedServer = dialog.Server;
            SaveServers();
            RefreshServerList();
            UpdateSelectedServerUi();
        }
    }

    private void EditServer_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedServer is null)
        {
            System.Windows.MessageBox.Show("Выберите сервер.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var copy = CloneServer(_selectedServer);
        var dialog = new ServerEditorWindow(copy);
        dialog.Owner = this;
        if (dialog.ShowDialog() == true)
        {
            var index = _servers.FindIndex(s => s.Id == _selectedServer.Id);
            if (index >= 0)
            {
                _servers[index] = dialog.Server;
                _selectedServer = dialog.Server;
                SaveServers();
                RefreshServerList();
                UpdateSelectedServerUi();
            }
        }
    }

    private void DeleteServer_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedServer is null) return;
        if (_connected && _tunnelName == Path.GetFileNameWithoutExtension(_selectedServer.ConfigPath))
            Disconnect();

        if (System.Windows.MessageBox.Show($"Удалить сервер «{_selectedServer.Name}»?", "NOVA VPN", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        _servers.RemoveAll(s => s.Id == _selectedServer.Id);
        _selectedServer = _servers.FirstOrDefault();
        SaveServers();
        RefreshServerList();
        UpdateSelectedServerUi();
    }

    private void Import_Click(object sender, RoutedEventArgs e) => ImportConfig();

    private void ImportConfig()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "VPN config (*.conf)|*.conf|All files (*.*)|*.*",
            Title = "Выберите конфигурацию AmneziaWG / WireGuard"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var selected = _selectedServer;
            if (selected is null)
            {
                var baseName = Path.GetFileNameWithoutExtension(dlg.FileName);
                selected = new ServerProfile { Name = baseName, Protocol = "AmneziaWG" };
                _servers.Add(selected);
                _selectedServer = selected;
            }

            var safeName = selected.Id + ".conf";
            var target = Path.Combine(_configDirectory, safeName);
            File.Copy(dlg.FileName, target, true);
            selected.ConfigPath = target;

            TryReadEndpointFromConfig(selected, target);
            SaveServers();
            RefreshServerList();
            UpdateSelectedServerUi();
            ShowPanel(HomePanel);

            if (System.Windows.MessageBox.Show($"Конфигурация привязана к серверу «{selected.Name}». Подключиться сейчас?", "NOVA VPN", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                ConnectServer(selected);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(ex.Message, "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void TryReadEndpointFromConfig(ServerProfile server, string configPath)
    {
        foreach (var raw in File.ReadAllLines(configPath))
        {
            var line = raw.Trim();
            if (!line.StartsWith("Endpoint", StringComparison.OrdinalIgnoreCase) || !line.Contains('=')) continue;
            var endpoint = line[(line.IndexOf('=') + 1)..].Trim();
            var parts = endpoint.Split(':', 2);
            if (parts.Length > 0)
            {
                server.Host = parts[0].Trim();
                if (parts.Length == 2 && int.TryParse(parts[1], out var port))
                    server.Port = port;
            }
            break;
        }
    }

    private void LoadServers()
    {
        _servers.Clear();
        try
        {
            if (File.Exists(_serversFile))
            {
                var loaded = JsonSerializer.Deserialize<List<ServerProfile>>(File.ReadAllText(_serversFile), JsonOptions);
                if (loaded is not null) _servers.AddRange(loaded);
            }
        }
        catch
        {
            // Keep an empty list and allow the user to continue.
        }

        // One-time migration of old .conf files into real server profiles.
        foreach (var file in Directory.GetFiles(_configDirectory, "*.conf"))
        {
            if (_servers.Any(s => string.Equals(s.ConfigPath, file, StringComparison.OrdinalIgnoreCase)))
                continue;

            var server = new ServerProfile
            {
                Name = Path.GetFileNameWithoutExtension(file),
                Protocol = "AmneziaWG",
                ConfigPath = file
            };
            TryReadEndpointFromConfig(server, file);
            _servers.Add(server);
        }

        SaveServers();
        RefreshServerList();
    }

    private void SaveServers()
    {
        Directory.CreateDirectory(_dataDirectory);
        File.WriteAllText(_serversFile, JsonSerializer.Serialize(_servers, JsonOptions));
    }

    private void RefreshServerList()
    {
        var selectedId = _selectedServer?.Id;
        ServerList.ItemsSource = null;
        ServerList.ItemsSource = _servers.OrderByDescending(s => s.Favorite).ThenBy(s => s.Name).ToList();

        if (selectedId is not null)
        {
            var match = _servers.FirstOrDefault(s => s.Id == selectedId);
            if (match is not null) ServerList.SelectedItem = match;
        }
    }

    private void ServerList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ServerList.SelectedItem is ServerProfile server)
        {
            _selectedServer = server;
            UpdateSelectedServerUi();
        }
    }

    private void UpdateSelectedServerUi()
    {
        if (_selectedServer is null)
        {
            ServerName.Text = "Сервер не выбран";
            ServerPath.Text = "Добавьте сервер в разделе «Серверы»";
            HomeServerLocation.Text = "—";
            HomeEndpoint.Text = "—";
            HomeProvider.Text = "Провайдер: —";
            HomePing.Text = "Ping: —";
            return;
        }

        ServerName.Text = $"{_selectedServer.Flag}  {_selectedServer.Name}";
        ServerPath.Text = $"{_selectedServer.Location} • {_selectedServer.Endpoint} • {_selectedServer.Protocol}";
        HomeServerLocation.Text = $"{_selectedServer.Flag}  {_selectedServer.Name}";
        HomeEndpoint.Text = _selectedServer.Endpoint;
        HomeProvider.Text = $"Провайдер: {(string.IsNullOrWhiteSpace(_selectedServer.Provider) ? "—" : _selectedServer.Provider)}";
        HomePing.Text = $"Ping: {_selectedServer.LatencyText}";
    }

    private async void PingServers_Click(object sender, RoutedEventArgs e)
    {
        if (_servers.Count == 0)
        {
            System.Windows.MessageBox.Show("Сначала добавьте сервер.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        foreach (var server in _servers)
        {
            server.LatencyMs = -1;
            if (string.IsNullOrWhiteSpace(server.Host)) continue;
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(server.Host, 1800);
                if (reply.Status == IPStatus.Success) server.LatencyMs = (int)reply.RoundtripTime;
            }
            catch { }
        }

        SaveServers();
        RefreshServerList();
        UpdateSelectedServerUi();
        DiagnosticsText.Text = $"Проверено серверов: {_servers.Count}\n" +
                              $"Доступных: {_servers.Count(s => s.LatencyMs >= 0)}\n" +
                              $"Время проверки: {DateTime.Now:HH:mm:ss}";
    }

    private void LoadConfigs()
    {
        ConfigList.Items.Clear();
        foreach (var server in _servers.OrderBy(s => s.Name))
            ConfigList.Items.Add($"{server.Flag}  {server.Name}  —  {server.ConfigText}");
    }

    private static ServerProfile CloneServer(ServerProfile s) => new()
    {
        Id = s.Id, Name = s.Name, Country = s.Country, City = s.City, Host = s.Host,
        Port = s.Port, Protocol = s.Protocol, Provider = s.Provider, ConfigPath = s.ConfigPath,
        Favorite = s.Favorite, LatencyMs = s.LatencyMs, LastConnected = s.LastConnected
    };

    private void CheckEngine_Click(object sender, RoutedEventArgs e) => CheckEngine(true);

    private void CheckEngine(bool showDialog)
    {
        var engine = FindEngine();
        EngineText.Text = engine is null ? "Движок: НЕ НАЙДЕН" : $"Движок: {Path.GetFileName(engine)}";
        DiagnosticsText.Text = engine is null
            ? "VPN-движок не найден. NOVA управляет установленным AmneziaWG/WireGuard."
            : $"VPN-движок найден:\n{engine}\n\nСерверов: {_servers.Count}\nКонфигураций: {_servers.Count(s => !string.IsNullOrWhiteSpace(s.ConfigPath))}\nАрхитектура процесса: x64";

        if (showDialog)
            System.Windows.MessageBox.Show(DiagnosticsText.Text, "Диагностика NOVA", MessageBoxButton.OK,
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
