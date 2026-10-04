using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.ServiceProcess;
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
    private readonly string _settingsFile;
    private readonly List<ServerProfile> _servers = new();
    private NovaSettings _settings = new();
    private ServerProfile? _selectedServer;
    private string? _tunnelName;
    private bool _connected;
    private DateTime _connectedAt;
    private long _baselineIn;
    private long _baselineOut;
    private readonly Forms.NotifyIcon _trayIcon;
    private readonly DispatcherTimer _statusTimer;
    private bool _loadingSettings;
    private NovaUpdateInfo? _latestUpdate;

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
        _settingsFile = Path.Combine(_dataDirectory, "settings.json");
        Directory.CreateDirectory(_configDirectory);

        LoadSettings();
        LoadServers();
        LoadConfigs();
        ConfigFolderText.Text = _configDirectory;
        ApplySettingsToUi();
        CheckEngine(false);
        CurrentVersionText.Text = $"Версия: {NovaUpdateService.CurrentVersion}";

        _trayIcon = new Forms.NotifyIcon { Text = "NOVA VPN", Icon = LoadTrayIcon(), Visible = true };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Открыть NOVA VPN", null, (_, _) => Dispatcher.Invoke(ShowWindow));
        menu.Items.Add("Подключиться к лучшему", null, (_, _) => Dispatcher.Invoke(ConnectBest_Click));
        menu.Items.Add("Отключить", null, (_, _) => Dispatcher.Invoke(Disconnect));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Dispatcher.Invoke(Close));
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowWindow);

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statusTimer.Tick += (_, _) => RefreshConnectionState();
        _statusTimer.Start();

        Dispatcher.BeginInvoke(new Action(async () =>
        {
            await Task.Delay(1200);
            await AutoConnectIfNeeded();
            if (_settings.AutoUpdate) await CheckForUpdatesAsync(false);
        }));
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

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized && MinimizeBox.IsChecked == true) Hide();
    }

    protected override void OnClosed(EventArgs e)
    {
        try
        {
            if (_connected) Disconnect();
            else if (_settings.KillSwitchActive) DisableKillSwitch();
        }
        catch { }
        _statusTimer.Stop();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        base.OnClosed(e);
    }

    private async Task AutoConnectIfNeeded()
    {
        if (!_settings.AutoConnect || _connected || _servers.Count == 0) return;

        ServerProfile? server = null;
        if (_settings.AutoBestServer)
        {
            await PingServersInternal();
            server = _servers.Where(s => !string.IsNullOrWhiteSpace(s.ConfigPath) && s.LatencyMs >= 0)
                .OrderBy(s => s.LatencyMs).FirstOrDefault();
        }
        else if (!string.IsNullOrWhiteSpace(_settings.LastServerId))
        {
            server = _servers.FirstOrDefault(s => s.Id == _settings.LastServerId);
        }

        server ??= _servers.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.ConfigPath));
        if (server is not null)
        {
            _selectedServer = server;
            UpdateSelectedServerUi();
            ConnectServer(server, false);
        }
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
            System.Windows.MessageBox.Show("Сначала выберите сервер.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ConnectServer(_selectedServer);
    }

    private async void ConnectBest_Click(object sender, RoutedEventArgs e)
    {
        if (_servers.Count == 0)
        {
            System.Windows.MessageBox.Show("Добавьте хотя бы один сервер.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        StatusText.Text = "ПОИСК ЛУЧШЕГО…";
        await PingServersInternal();
        var best = _servers.Where(s => !string.IsNullOrWhiteSpace(s.ConfigPath) && s.LatencyMs >= 0)
            .OrderBy(s => s.LatencyMs).ThenByDescending(s => s.Favorite).FirstOrDefault();

        if (best is null)
        {
            StatusText.Text = "ОТКЛЮЧЕНО";
            System.Windows.MessageBox.Show("Не найден доступный сервер с конфигурацией.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _selectedServer = best;
        UpdateSelectedServerUi();
        ConnectServer(best);
    }

    private void ConnectServer(ServerProfile server, bool showErrors = true)
    {
        try
        {
            var engine = FindEngine();
            if (engine is null) throw new InvalidOperationException("Не найден AmneziaWG/WireGuard. Установите VPN-движок.");
            if (string.IsNullOrWhiteSpace(server.ConfigPath) || !File.Exists(server.ConfigPath))
                throw new InvalidOperationException("У сервера нет .conf. Откройте «Изменить» и привяжите конфигурацию.");

            _selectedServer = server;
            _tunnelName = Path.GetFileNameWithoutExtension(server.ConfigPath);
            ApplySelectedDns(server);
            UpdateSelectedServerUi();
            StatusText.Text = "ПОДКЛЮЧЕНИЕ…";

            Run(engine, $@"/installtunnelservice ""{server.ConfigPath}""");
            _connectedAt = DateTime.Now;
            _baselineIn = 0;
            _baselineOut = 0;
            _connected = true;
            server.LastConnected = DateTime.Now;
            _settings.LastServerId = server.Id;
            SaveSettings();
            SaveServers();

            if (_settings.KillSwitch)
            {
                try { EnableKillSwitch(server); }
                catch
                {
                    Disconnect();
                    throw new InvalidOperationException("Kill Switch не удалось безопасно включить. VPN отключён.");
                }
            }

            StatusText.Text = "ПОДКЛЮЧЕНО";
            ConnectionBadge.Text = "● Защищено";
            SideConnectionText.Text = $@"Подключено: {server.Name}";
            ConnectButton.Content = "ОТКЛЮЧИТЬ";
        }
        catch (Exception ex)
        {
            _connected = false;
            StatusText.Text = "ОШИБКА";
            ConnectionBadge.Text = "";
            SideConnectionText.Text = "Ошибка подключения";
            if (showErrors) System.Windows.MessageBox.Show(ex.Message, "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Disconnect()
    {
        try
        {
            if (_settings.KillSwitchActive) DisableKillSwitch();
            var engine = FindEngine();
            if (engine is not null && _tunnelName is not null)
                Run(engine, $@"/uninstalltunnelservice ""{_tunnelName}""");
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
            ConnectionBadge.Text = "";
            SideConnectionText.Text = "Отключено";
            ConnectButton.Content = "ПОДКЛЮЧИТЬ";
            TrafficText.Text = "↓ 0 B   ↑ 0 B";
            DurationText.Text = "00:00:00";
        }
    }

    private void RefreshConnectionState()
    {
        if (!_connected || _selectedServer is null || string.IsNullOrWhiteSpace(_tunnelName)) return;

        if (!IsTunnelServiceRunning(_tunnelName))
        {
            _connected = false;
            if (_settings.KillSwitchActive) DisableKillSwitch();
            StatusText.Text = "СОЕДИНЕНИЕ ПОТЕРЯНО";
            ConnectionBadge.Text = "";
            SideConnectionText.Text = "VPN отключён";
            ConnectButton.Content = "ПОДКЛЮЧИТЬ";
            return;
        }

        StatusText.Text = "ПОДКЛЮЧЕНО";
        ConnectionBadge.Text = "● Защищено";
        SideConnectionText.Text = $@"Подключено: {_selectedServer.Name}";
        ConnectButton.Content = "ОТКЛЮЧИТЬ";

        var bytes = GetTunnelBytes(_tunnelName);
        if (_baselineIn == 0 && _baselineOut == 0) { _baselineIn = bytes.Incoming; _baselineOut = bytes.Outgoing; }

        var incoming = Math.Max(0, bytes.Incoming - _baselineIn);
        var outgoing = Math.Max(0, bytes.Outgoing - _baselineOut);
        _selectedServer.TotalBytesIn = incoming;
        _selectedServer.TotalBytesOut = outgoing;
        TrafficText.Text = $@"↓ {FormatBytes(incoming)}   ↑ {FormatBytes(outgoing)}";
        DurationText.Text = (DateTime.Now - _connectedAt).ToString(@"hh:mm:ss");
        HomeStats.Text = $@"Серверов: {_servers.Count} • Групп: {_servers.Select(s => s.Group).Distinct(StringComparer.OrdinalIgnoreCase).Count()}";
    }

    private static bool IsTunnelServiceRunning(string tunnelName)
    {
        foreach (var name in new[] { "WireGuardTunnel$" + tunnelName, tunnelName })
        {
            try
            {
                using var sc = new ServiceController(name);
                return sc.Status == ServiceControllerStatus.Running;
            }
            catch { }
        }
        return false;
    }

    private static (long Incoming, long Outgoing) GetTunnelBytes(string tunnelName)
    {
        try
        {
            var adapters = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.Name.Contains(tunnelName, StringComparison.OrdinalIgnoreCase) ||
                            n.Description.Contains(tunnelName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (adapters.Count == 0)
                adapters = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.Name.Contains("WireGuard", StringComparison.OrdinalIgnoreCase) ||
                                n.Description.Contains("WireGuard", StringComparison.OrdinalIgnoreCase) ||
                                n.Description.Contains("Amnezia", StringComparison.OrdinalIgnoreCase))
                    .ToList();

            long input = 0, output = 0;
            foreach (var n in adapters)
            {
                try
                {
                    var s = n.GetIPv4Statistics();
                    input += s.BytesReceived;
                    output += s.BytesSent;
                }
                catch { }
            }
            return (input, output);
        }
        catch { return (0, 0); }
    }

    private void AddServer_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ServerEditorWindow { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _servers.Add(dialog.Server);
            _selectedServer = dialog.Server;
            SaveServers();
            RefreshGroupFilter();
            RefreshServerList();
            UpdateSelectedServerUi();
            LoadConfigs();
        }
    }

    private void EditServer_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedServer is null)
        {
            System.Windows.MessageBox.Show("Выберите сервер.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new ServerEditorWindow(CloneServer(_selectedServer)) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            var index = _servers.FindIndex(s => s.Id == _selectedServer.Id);
            if (index >= 0)
            {
                _servers[index] = dialog.Server;
                _selectedServer = dialog.Server;
                SaveServers();
                RefreshGroupFilter();
                RefreshServerList();
                UpdateSelectedServerUi();
                LoadConfigs();
            }
        }
    }

    private void DeleteServer_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedServer is null) return;
        if (System.Windows.MessageBox.Show($@"Удалить сервер «{_selectedServer.Name}»?", "NOVA VPN", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (_connected) Disconnect();
        _servers.RemoveAll(s => s.Id == _selectedServer.Id);
        _selectedServer = _servers.FirstOrDefault();
        SaveServers();
        RefreshGroupFilter();
        RefreshServerList();
        UpdateSelectedServerUi();
        LoadConfigs();
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "VPN config (*.conf)|*.conf|All files (*.*)|*.*", Title = "Выберите конфигурацию AmneziaWG / WireGuard" };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var selected = _selectedServer;
            if (selected is null)
            {
                selected = new ServerProfile { Name = Path.GetFileNameWithoutExtension(dlg.FileName), Protocol = "AmneziaWG" };
                _servers.Add(selected);
                _selectedServer = selected;
            }

            var target = Path.Combine(_configDirectory, selected.Id + ".conf");
            File.Copy(dlg.FileName, target, true);
            selected.ConfigPath = target;
            TryReadEndpointFromConfig(selected, target);
            SaveServers();
            RefreshGroupFilter();
            RefreshServerList();
            UpdateSelectedServerUi();
            LoadConfigs();
            ShowPanel(HomePanel);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(ex.Message, "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ExportConfig_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedServer is null || string.IsNullOrWhiteSpace(_selectedServer.ConfigPath) || !File.Exists(_selectedServer.ConfigPath))
        {
            System.Windows.MessageBox.Show("У выбранного сервера нет конфигурации.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "WireGuard config (*.conf)|*.conf", FileName = _selectedServer.Name + ".conf" };
        if (dlg.ShowDialog() == true) File.Copy(_selectedServer.ConfigPath, dlg.FileName, true);
    }

    private static void TryReadEndpointFromConfig(ServerProfile server, string path)
    {
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (!line.StartsWith("Endpoint", StringComparison.OrdinalIgnoreCase) || !line.Contains('=')) continue;

            var endpoint = line[(line.IndexOf('=') + 1)..].Trim();
            if (endpoint.StartsWith("[") && endpoint.Contains("]"))
            {
                var close = endpoint.IndexOf(']');
                server.Host = endpoint[1..close];
                if (endpoint.Length > close + 1 && endpoint[close + 1] == ':' && int.TryParse(endpoint[(close + 2)..], out var p6)) server.Port = p6;
            }
            else
            {
                var idx = endpoint.LastIndexOf(':');
                if (idx > 0 && int.TryParse(endpoint[(idx + 1)..], out var p))
                {
                    server.Host = endpoint[..idx];
                    server.Port = p;
                }
                else server.Host = endpoint;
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
        catch { }

        foreach (var file in Directory.GetFiles(_configDirectory, "*.conf"))
        {
            if (_servers.Any(s => string.Equals(s.ConfigPath, file, StringComparison.OrdinalIgnoreCase))) continue;
            var server = new ServerProfile { Name = Path.GetFileNameWithoutExtension(file), Protocol = "AmneziaWG", ConfigPath = file };
            TryReadEndpointFromConfig(server, file);
            _servers.Add(server);
        }

        SaveServers();
        RefreshGroupFilter();
        RefreshServerList();
    }

    private void SaveServers()
    {
        Directory.CreateDirectory(_dataDirectory);
        File.WriteAllText(_serversFile, JsonSerializer.Serialize(_servers, JsonOptions));
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsFile))
                _settings = JsonSerializer.Deserialize<NovaSettings>(File.ReadAllText(_settingsFile), JsonOptions) ?? new NovaSettings();
        }
        catch { _settings = new NovaSettings(); }
    }

    private void SaveSettings()
    {
        Directory.CreateDirectory(_dataDirectory);
        File.WriteAllText(_settingsFile, JsonSerializer.Serialize(_settings, JsonOptions));
    }

    private void ApplySettingsToUi()
    {
        _loadingSettings = true;
        AutostartBox.IsChecked = IsAutostartEnabled();
        AutoConnectBox.IsChecked = _settings.AutoConnect;
        AutoBestBox.IsChecked = _settings.AutoBestServer;
        MinimizeBox.IsChecked = _settings.StartMinimized;
        KillSwitchBox.IsChecked = _settings.KillSwitch;
        AutoUpdateBox.IsChecked = _settings.AutoUpdate;
        CurrentVersionText.Text = $"Версия: {NovaUpdateService.CurrentVersion}";
        KillSwitchStatus.Text = _settings.KillSwitchActive ? "Kill Switch: АКТИВЕН" : _settings.KillSwitch ? "Kill Switch: включён" : "Kill Switch: выключен";

        for (var i = 0; i < DnsBox.Items.Count; i++)
            if ((DnsBox.Items[i] as ComboBoxItem)?.Tag?.ToString() == _settings.Dns) { DnsBox.SelectedIndex = i; break; }

        if (DnsBox.SelectedIndex < 0) DnsBox.SelectedIndex = 0;
        _loadingSettings = false;
        RefreshGroupFilter();
        UpdateSelectedServerUi();
    }

    private void Settings_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        _settings.AutoConnect = AutoConnectBox.IsChecked == true;
        _settings.AutoBestServer = AutoBestBox.IsChecked == true;
        _settings.KillSwitch = KillSwitchBox.IsChecked == true;
        SaveSettings();
        KillSwitchStatus.Text = _settings.KillSwitch ? "Kill Switch: включён" : "Kill Switch: выключен";
    }

    private void AutoUpdate_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        _settings.AutoUpdate = AutoUpdateBox.IsChecked == true;
        SaveSettings();
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync(true);

    private async Task CheckForUpdatesAsync(bool showResult)
    {
        try
        {
            UpdateStatusText.Text = "Проверяю наличие новой версии…";
            var update = await NovaUpdateService.CheckAsync();
            _latestUpdate = update;

            if (update is null)
            {
                UpdateStatusText.Text = "Канал обновлений пока недоступен. Для полностью автоматических обновлений релиз должен быть опубликован в доступном пользователю репозитории.";
                InstallUpdateButton.IsEnabled = false;
                if (showResult)
                    System.Windows.MessageBox.Show(UpdateStatusText.Text, "Обновление NOVA", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!NovaUpdateService.IsNewer(update))
            {
                UpdateStatusText.Text = $"Установлена последняя версия {NovaUpdateService.CurrentVersion}.";
                InstallUpdateButton.IsEnabled = false;
                if (showResult)
                    System.Windows.MessageBox.Show(UpdateStatusText.Text, "Обновление NOVA", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            UpdateStatusText.Text = $"Доступна новая версия {update.Version}.";
            InstallUpdateButton.IsEnabled = true;
            if (showResult)
                System.Windows.MessageBox.Show($"Доступна NOVA {update.Version}. Нажмите «Скачать и установить обновление».", "Обновление NOVA", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _latestUpdate = null;
            InstallUpdateButton.IsEnabled = false;
            UpdateStatusText.Text = "Не удалось проверить обновления: " + ex.Message;
            if (showResult)
                System.Windows.MessageBox.Show(UpdateStatusText.Text, "Обновление NOVA", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_latestUpdate is null || !NovaUpdateService.IsNewer(_latestUpdate))
        {
            await CheckForUpdatesAsync(true);
            return;
        }

        try
        {
            InstallUpdateButton.IsEnabled = false;
            UpdateProgress.Visibility = Visibility.Visible;
            UpdateProgress.Value = 0;
            UpdateStatusText.Text = $"Скачиваю NOVA {_latestUpdate.Version}…";

            var progress = new Progress<double>(value => UpdateProgress.Value = value);
            var installer = await NovaUpdateService.DownloadInstallerAsync(_latestUpdate, progress);

            UpdateStatusText.Text = "Обновление скачано. Сейчас NOVA закроется и запустит установщик.";
            if (_connected) Disconnect();
            await Task.Delay(500);
            NovaUpdateService.LaunchInstaller(installer);
            Close();
        }
        catch (Exception ex)
        {
            UpdateProgress.Visibility = Visibility.Collapsed;
            InstallUpdateButton.IsEnabled = true;
            UpdateStatusText.Text = "Ошибка обновления: " + ex.Message;
            System.Windows.MessageBox.Show(UpdateStatusText.Text, "Обновление NOVA", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Dns_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || DnsBox.SelectedItem is not ComboBoxItem item) return;
        _settings.Dns = item.Tag?.ToString() ?? "auto";
        SaveSettings();
        HomeDns.Text = $@"DNS: {DnsDisplay(_settings.Dns)}";
    }

    private static string DnsDisplay(string dns) => dns switch
    {
        "cloudflare" => "Cloudflare 1.1.1.1",
        "google" => "Google 8.8.8.8",
        "opendns" => "OpenDNS 208.67.222.222",
        "quad9" => "Quad9 9.9.9.9",
        _ => "автоматически"
    };

    private static bool IsAutostartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            var value = key?.GetValue("NOVA VPN")?.ToString();
            var processPath = Environment.ProcessPath;
            return !string.IsNullOrWhiteSpace(value) && !string.IsNullOrWhiteSpace(processPath) && value.Contains(processPath, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private void Autostart_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _settings.Autostart = AutostartBox.IsChecked == true;
        SaveSettings();

        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
        if (key is null) return;
        if (_settings.Autostart) key.SetValue("NOVA VPN", $@"""{Environment.ProcessPath}""");
        else key.DeleteValue("NOVA VPN", false);
    }

    private void ApplySelectedDns(ServerProfile server)
    {
        var dns = _settings.Dns switch
        {
            "cloudflare" => "1.1.1.1",
            "google" => "8.8.8.8",
            "opendns" => "208.67.222.222",
            "quad9" => "9.9.9.9",
            _ => null
        };

        if (dns is null || string.IsNullOrWhiteSpace(server.ConfigPath)) return;

        var lines = File.ReadAllLines(server.ConfigPath).ToList();
        var start = lines.FindIndex(x => x.Trim().Equals("[Interface]", StringComparison.OrdinalIgnoreCase));
        if (start < 0) return;

        var end = lines.FindIndex(start + 1, x => x.TrimStart().StartsWith("[", StringComparison.Ordinal));
        if (end < 0) end = lines.Count;

        var dnsIndex = -1;
        for (var i = start + 1; i < end; i++)
            if (lines[i].TrimStart().StartsWith("DNS", StringComparison.OrdinalIgnoreCase) && lines[i].Contains("=")) { dnsIndex = i; break; }

        if (dnsIndex >= 0) lines[dnsIndex] = $@"DNS = {dns}";
        else lines.Insert(end, $@"DNS = {dns}");

        File.WriteAllLines(server.ConfigPath, lines);
    }

    private async Task PingServersInternal()
    {
        foreach (var server in _servers)
        {
            server.LatencyMs = -1;
            if (string.IsNullOrWhiteSpace(server.Host)) continue;

            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(server.Host, 1600);
                if (reply.Status == IPStatus.Success) server.LatencyMs = (int)reply.RoundtripTime;
            }
            catch { }
        }

        SaveServers();
        RefreshServerList();
        UpdateSelectedServerUi();
    }

    private async void PingServers_Click(object sender, RoutedEventArgs e)
    {
        if (_servers.Count == 0)
        {
            System.Windows.MessageBox.Show("Добавьте сервер.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await PingServersInternal();
        var best = _servers.Where(s => s.LatencyMs >= 0).Select(s => s.LatencyMs).DefaultIfEmpty(-1).Min();
        DiagnosticsText.Text = $@"Проверено: {_servers.Count}
Доступны: {_servers.Count(s => s.LatencyMs >= 0)}
Лучший ping: {best} мс";
    }

    private void RefreshServerList()
    {
        if (!IsInitialized) return;

        var selectedId = _selectedServer?.Id;
        var filter = (GroupFilterBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";

        var items = _servers
            .Where(s => filter == "all" || string.Equals(s.Group, filter, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.Favorite)
            .ThenBy(s => s.LatencyMs < 0)
            .ThenBy(s => s.LatencyMs)
            .ThenBy(s => s.Name)
            .ToList();

        ServerList.ItemsSource = null;
        ServerList.ItemsSource = items;

        if (selectedId is not null)
        {
            var match = items.FirstOrDefault(s => s.Id == selectedId);
            if (match is not null) ServerList.SelectedItem = match;
        }

        HomeStats.Text = $@"Серверов: {_servers.Count} • Групп: {_servers.Select(s => s.Group).Distinct(StringComparer.OrdinalIgnoreCase).Count()}";
    }

    private void RefreshGroupFilter()
    {
        if (!IsInitialized) return;

        var selected = (GroupFilterBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
        GroupFilterBox.Items.Clear();
        GroupFilterBox.Items.Add(new ComboBoxItem { Content = "Все серверы", Tag = "all" });

        foreach (var group in _servers.Select(s => string.IsNullOrWhiteSpace(s.Group) ? "Мои серверы" : s.Group)
                                      .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x))
            GroupFilterBox.Items.Add(new ComboBoxItem { Content = group, Tag = group });

        GroupFilterBox.SelectedIndex = 0;
        for (var i = 0; i < GroupFilterBox.Items.Count; i++)
            if ((GroupFilterBox.Items[i] as ComboBoxItem)?.Tag?.ToString() == selected) GroupFilterBox.SelectedIndex = i;

        RefreshServerList();
    }

    private void GroupFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) RefreshServerList();
    }

    private void ServerList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ServerList.SelectedItem is ServerProfile server)
        {
            _selectedServer = server;
            _settings.LastServerId = server.Id;
            SaveSettings();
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
            HomeProtocol.Text = "Протокол: —";
            HomeDns.Text = "DNS: автоматически";
            return;
        }

        ServerName.Text = $@"{_selectedServer.Flag}  {_selectedServer.Name}";
        ServerPath.Text = $@"{_selectedServer.Location} • {_selectedServer.Endpoint} • {_selectedServer.Protocol}";
        HomeServerLocation.Text = $@"{_selectedServer.Flag}  {_selectedServer.Name}";
        HomeEndpoint.Text = _selectedServer.Endpoint;
        HomeProvider.Text = $@"Провайдер: {(string.IsNullOrWhiteSpace(_selectedServer.Provider) ? "—" : _selectedServer.Provider)}";
        HomePing.Text = $@"Ping: {_selectedServer.LatencyText}";
        HomeProtocol.Text = $@"Протокол: {_selectedServer.Protocol}";
        HomeDns.Text = $@"DNS: {DnsDisplay(_settings.Dns)}";
    }

    private void LoadConfigs()
    {
        ConfigList.Items.Clear();
        foreach (var server in _servers.OrderBy(s => s.Name))
            ConfigList.Items.Add($@"{server.Flag}  {server.Name}  [{server.Group}]  —  {server.ConfigText}");
    }

    private static ServerProfile CloneServer(ServerProfile s) => new()
    {
        Id=s.Id, Name=s.Name, Group=s.Group, Country=s.Country, City=s.City, Host=s.Host,
        Port=s.Port, Protocol=s.Protocol, Provider=s.Provider, ConfigPath=s.ConfigPath,
        Favorite=s.Favorite, LatencyMs=s.LatencyMs, LastConnected=s.LastConnected,
        TotalBytesIn=s.TotalBytesIn, TotalBytesOut=s.TotalBytesOut
    };

    private void CheckEngine_Click(object sender, RoutedEventArgs e) => CheckEngine(true);

    private void CheckEngine(bool showDialog)
    {
        var engine = FindEngine();
        EngineText.Text = engine is null ? "Движок: НЕ НАЙДЕН" : $@"Движок: {Path.GetFileName(engine)}";
        DiagnosticsText.Text = engine is null
            ? "VPN-движок не найден. NOVA управляет установленным AmneziaWG/WireGuard."
            : $@"VPN-движок найден:
{engine}

Серверов: {_servers.Count}
Конфигураций: {_servers.Count(s => !string.IsNullOrWhiteSpace(s.ConfigPath))}
Архитектура: x64";

        if (showDialog)
            System.Windows.MessageBox.Show(DiagnosticsText.Text, "Диагностика NOVA", MessageBoxButton.OK, engine is null ? MessageBoxImage.Warning : MessageBoxImage.Information);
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
            FileName=exe, Arguments=args, UseShellExecute=true,
            WorkingDirectory=Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory,
            CreateNoWindow=true
        }) ?? throw new InvalidOperationException("Не удалось запустить VPN-движок.");

        if (!p.WaitForExit(20000)) throw new System.TimeoutException("VPN-движок не завершил операцию за 20 секунд.");
        if (p.ExitCode != 0) throw new InvalidOperationException($@"VPN-движок вернул код {p.ExitCode}.");
    }

    private void EnableKillSwitch(ServerProfile server)
    {
        if (_settings.KillSwitchActive) return;

        var addresses = Dns.GetHostAddresses(server.Host)
            .Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork || a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            .Select(a => a.ToString()).Distinct().ToArray();

        if (addresses.Length == 0) throw new InvalidOperationException("Не удалось определить IP сервера для Kill Switch.");

        var tunnel = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
            n.Name.Contains(_tunnelName ?? "", StringComparison.OrdinalIgnoreCase) ||
            n.Description.Contains(_tunnelName ?? "", StringComparison.OrdinalIgnoreCase));

        if (tunnel is null) throw new InvalidOperationException("VPN-интерфейс ещё не появился. Повторите подключение.");

        RemoveKillSwitchRules();
        var remote = EscapePs(string.Join(",", addresses));
        var alias = EscapePs(tunnel.Name);

        RunPowerShell($@"New-NetFirewallRule -DisplayName 'NOVA VPN - Allow Tunnel' -Direction Outbound -Action Allow -InterfaceAlias '{alias}' -Profile Any -ErrorAction Stop; New-NetFirewallRule -DisplayName 'NOVA VPN - Allow Endpoint UDP' -Direction Outbound -Action Allow -RemoteAddress '{remote}' -Protocol UDP -RemotePort {server.Port} -Profile Any -ErrorAction Stop; New-NetFirewallRule -DisplayName 'NOVA VPN - Allow Endpoint TCP' -Direction Outbound -Action Allow -RemoteAddress '{remote}' -Protocol TCP -RemotePort {server.Port} -Profile Any -ErrorAction Stop; Set-NetFirewallProfile -Profile Domain,Public,Private -DefaultOutboundAction Block -ErrorAction Stop");

        _settings.KillSwitchActive = true;
        SaveSettings();
        KillSwitchStatus.Text = "Kill Switch: АКТИВЕН";
    }

    private void DisableKillSwitch()
    {
        try
        {
            RemoveKillSwitchRules();
            RunPowerShell("Set-NetFirewallProfile -Profile Domain,Public,Private -DefaultOutboundAction Allow -ErrorAction Stop");
        }
        finally
        {
            _settings.KillSwitchActive = false;
            SaveSettings();
            KillSwitchStatus.Text = _settings.KillSwitch ? "Kill Switch: включён" : "Kill Switch: выключен";
        }
    }

    private void EmergencyDisableKillSwitch_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            DisableKillSwitch();
            System.Windows.MessageBox.Show("Kill Switch отключён.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(ex.Message, "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void RemoveKillSwitchRules()
    {
        RunPowerShell("Remove-NetFirewallRule -DisplayName 'NOVA VPN - Allow Tunnel' -ErrorAction SilentlyContinue; Remove-NetFirewallRule -DisplayName 'NOVA VPN - Allow Endpoint UDP' -ErrorAction SilentlyContinue; Remove-NetFirewallRule -DisplayName 'NOVA VPN - Allow Endpoint TCP' -ErrorAction SilentlyContinue");
    }

    private static string EscapePs(string value) => value.Replace("'", "''");

    private static string QuotePowerShellArgument(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static void RunPowerShell(string command)
    {
        using var p = Process.Start(new ProcessStartInfo
        {
            FileName="powershell.exe",
            Arguments="-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command " + QuotePowerShellArgument(command),
            UseShellExecute=false,
            CreateNoWindow=true,
            RedirectStandardError=true,
            RedirectStandardOutput=true
        }) ?? throw new InvalidOperationException("Не удалось запустить PowerShell.");

        if (!p.WaitForExit(15000)) throw new System.TimeoutException("PowerShell не завершил операцию.");
        if (p.ExitCode != 0) throw new InvalidOperationException(p.StandardError.ReadToEnd().Trim());
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes<1024) return $@"{bytes} B";
        if (bytes<1024*1024) return $@"{bytes/1024d:0.0} KB";
        if (bytes<1024L*1024*1024) return $@"{bytes/1024d/1024d:0.0} MB";
        return $@"{bytes/1024d/1024d/1024d:0.00} GB";
    }

    private void ShowPanel(UIElement panel)
    {
        HomePanel.Visibility=ServersPanel.Visibility=ConfigsPanel.Visibility=DiagnosticsPanel.Visibility=SettingsPanel.Visibility=Visibility.Collapsed;
        panel.Visibility=Visibility.Visible;
    }

    private void Home_Click(object sender, RoutedEventArgs e) => ShowPanel(HomePanel);
    private void Servers_Click(object sender, RoutedEventArgs e) => ShowPanel(ServersPanel);
    private void Configs_Click(object sender, RoutedEventArgs e) => ShowPanel(ConfigsPanel);
    private void Diagnostics_Click(object sender, RoutedEventArgs e) { CheckEngine(false); ShowPanel(DiagnosticsPanel); }
    private void Settings_Click(object sender, RoutedEventArgs e) => ShowPanel(SettingsPanel);

    private void OpenConfigs_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_configDirectory);
        Process.Start(new ProcessStartInfo { FileName="explorer.exe", Arguments=$@"""{_configDirectory}""", UseShellExecute=true });
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        var log=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NOVA VPN","nova-startup.log");
        if(!File.Exists(log)) File.WriteAllText(log,"NOVA VPN: лог пока пуст.\r\n");
        Process.Start(new ProcessStartInfo { FileName="notepad.exe", Arguments=$@"""{log}""", UseShellExecute=true });
    }
}
