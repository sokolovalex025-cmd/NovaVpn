using System.Diagnostics;
using System.Windows;
using Microsoft.Win32;
namespace NovaVpn;
public partial class MainWindow : Window
{
 private string? _tunnelName; private bool _connected;
 public MainWindow(){InitializeComponent();}
 private void Connect_Click(object sender,RoutedEventArgs e){
  try{
   if(_connected){Disconnect();return;}
   var dlg=new OpenFileDialog{Filter="VPN config (*.conf)|*.conf",Title="Выберите конфигурацию AmneziaWG / WireGuard"};
   if(dlg.ShowDialog()!=true)return;
   ServerName.Text=System.IO.Path.GetFileNameWithoutExtension(dlg.FileName); StatusText.Text="ПОДКЛЮЧЕНИЕ…";
   var engine=FindEngine(); if(engine is null)throw new InvalidOperationException("Не найден AmneziaWG/WireGuard. Установите клиент AmneziaWG 3.1 или WireGuard.");
   _tunnelName=System.IO.Path.GetFileNameWithoutExtension(dlg.FileName); Run(engine,$"/installtunnelservice \"{dlg.FileName}\"");
   _connected=true; StatusText.Text="ПОДКЛЮЧЕНО"; ConnectButton.Content="ОТКЛЮЧИТЬ";
  }catch(Exception ex){StatusText.Text="ОШИБКА";MessageBox.Show(ex.Message,"NOVA VPN",MessageBoxButton.OK,MessageBoxImage.Error);}
 }
 private void Disconnect(){var engine=FindEngine();if(engine is not null&&_tunnelName is not null)Run(engine,$"/uninstalltunnelservice \"{_tunnelName}\"");_tunnelName=null;_connected=false;StatusText.Text="ОТКЛЮЧЕНО";ConnectButton.Content="ИМПОРТИРОВАТЬ И ПОДКЛЮЧИТЬ";}
 private static string? FindEngine(){foreach(var n in new[]{"amneziawg.exe","wireguard.exe"}){var local=System.IO.Path.Combine(AppContext.BaseDirectory,n);if(System.IO.File.Exists(local))return local;var pf=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WireGuard",n);if(System.IO.File.Exists(pf))return pf;}return null;}
 private static void Run(string exe,string args){using var p=Process.Start(new ProcessStartInfo(exe,args){UseShellExecute=true});if(p is null)throw new InvalidOperationException("Не удалось запустить VPN-движок.");p.WaitForExit(15000);if(p.ExitCode!=0)throw new InvalidOperationException($"VPN-движок вернул код {p.ExitCode}.");}
}