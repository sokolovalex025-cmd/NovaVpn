using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace NovaVpn;

public partial class ServerEditorWindow : Window
{
    public ServerProfile Server { get; }

    public ServerEditorWindow() : this(new ServerProfile()) { }

    public ServerEditorWindow(ServerProfile server)
    {
        InitializeComponent();
        Server = server;
        NameBox.Text = server.Name;
        CountryBox.Text = server.Country;
        CityBox.Text = server.City;
        HostBox.Text = server.Host;
        PortBox.Text = server.Port.ToString();
        ProviderBox.Text = server.Provider;
        FavoriteBox.IsChecked = server.Favorite;

        foreach (ComboBoxItem item in ProtocolBox.Items)
            if (string.Equals(item.Content?.ToString(), server.Protocol, StringComparison.OrdinalIgnoreCase))
            {
                ProtocolBox.SelectedItem = item;
                break;
            }
        ProtocolBox.SelectedIndex = ProtocolBox.SelectedIndex < 0 ? 0 : ProtocolBox.SelectedIndex;
        UpdateConfigText();
    }

    private void ConfigButton_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "VPN config (*.conf)|*.conf|All files (*.*)|*.*",
            Title = "Выберите конфигурацию сервера"
        };
        if (dlg.ShowDialog() != true) return;

        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NOVA VPN", "configs");
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, Server.Id + ".conf");
        File.Copy(dlg.FileName, target, true);
        Server.ConfigPath = target;
        UpdateConfigText();
    }

    private void UpdateConfigText()
    {
        ConfigText.Text = string.IsNullOrWhiteSpace(Server.ConfigPath)
            ? "Конфигурация не выбрана"
            : $"Привязано: {Path.GetFileName(Server.ConfigPath)}";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            System.Windows.MessageBox.Show("Введите название сервера.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (string.IsNullOrWhiteSpace(HostBox.Text))
        {
            System.Windows.MessageBox.Show("Введите IP или домен сервера.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!int.TryParse(PortBox.Text, out var port) || port is < 1 or > 65535)
        {
            System.Windows.MessageBox.Show("Укажите корректный порт от 1 до 65535.", "NOVA VPN", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Server.Name = NameBox.Text.Trim();
        Server.Country = CountryBox.Text.Trim().ToUpperInvariant();
        Server.City = CityBox.Text.Trim();
        Server.Host = HostBox.Text.Trim();
        Server.Port = port;
        Server.Protocol = (ProtocolBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "AmneziaWG";
        Server.Provider = ProviderBox.Text.Trim();
        Server.Favorite = FavoriteBox.IsChecked == true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
