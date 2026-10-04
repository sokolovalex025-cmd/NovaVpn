using Microsoft.UI.Xaml;
namespace NovaVpn;
public sealed partial class MainWindow : Window
{
    private readonly VpnEngine _vpn = new();
    private bool _connected;
    public MainWindow(){InitializeComponent(); ServerName.Text="Импортируйте конфигурацию";}
    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        try {
            if (_connected) {
                await _vpn.DisconnectAsync(); _connected=false; StatusText.Text="ОТКЛЮЧЕНО"; ConnectButton.Content="ПОДКЛЮЧИТЬ"; return;
            }
            var config=await _vpn.SelectConfigAsync(this); if(config is null) return;
            ServerName.Text=System.IO.Path.GetFileNameWithoutExtension(config); StatusText.Text="ПОДКЛЮЧЕНИЕ…";
            await _vpn.ConnectAsync(config); _connected=true; StatusText.Text="ПОДКЛЮЧЕНО"; ConnectButton.Content="ОТКЛЮЧИТЬ";
        } catch(Exception ex) {
            StatusText.Text="ОШИБКА";
            await new Microsoft.UI.Xaml.Controls.ContentDialog {Title="NOVA VPN",Content=ex.Message,CloseButtonText="OK",XamlRoot=Content.XamlRoot}.ShowAsync();
        }
    }
}