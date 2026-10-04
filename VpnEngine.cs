using System.Diagnostics;
using Windows.Storage.Pickers;
using WinRT.Interop;
namespace NovaVpn;
public sealed class VpnEngine
{
    private string? _tunnelName;
    public async Task<string?> SelectConfigAsync(object window)
    {
        var picker=new FileOpenPicker(); picker.FileTypeFilter.Add(".conf");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle((Microsoft.UI.Xaml.Window)window));
        var file=await picker.PickSingleFileAsync(); return file?.Path;
    }
    public Task ConnectAsync(string configPath)
    {
        if(!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var engine=FindExecutable("amneziawg.exe","wireguard.exe");
        if(engine is null) throw new FileNotFoundException("Не найден VPN-движок. Поместите amneziawg.exe или wireguard.exe рядом с NOVA VPN.");
        _tunnelName=Path.GetFileNameWithoutExtension(configPath); Run(engine,$"/installtunnelservice \"{configPath}\""); return Task.CompletedTask;
    }
    public Task DisconnectAsync()
    {
        if(_tunnelName is null)return Task.CompletedTask;
        var engine=FindExecutable("amneziawg.exe","wireguard.exe");
        if(engine is not null) Run(engine,$"/uninstalltunnelservice \"{_tunnelName}\"");
        _tunnelName=null; return Task.CompletedTask;
    }
    private static string? FindExecutable(params string[] names)
    {
        foreach(var n in names) {
            var local=Path.Combine(AppContext.BaseDirectory,n); if(File.Exists(local)) return local;
            var pf=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WireGuard",n); if(File.Exists(pf)) return pf;
        }
        return null;
    }
    private static void Run(string exe,string args)
    {
        using var p=Process.Start(new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true});
        p?.WaitForExit(15000); if(p is null||p.ExitCode!=0) throw new InvalidOperationException($"VPN-движок вернул код {p?.ExitCode??-1}.");
    }
}