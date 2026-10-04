using System.Text.Json.Serialization;

namespace NovaVpn;

public sealed class NovaSettings
{
    public bool Autostart { get; set; }
    public bool StartMinimized { get; set; } = true;
    public bool AutoConnect { get; set; }
    public bool AutoUpdate { get; set; } = true;
    public bool AutoBestServer { get; set; }
    public bool KillSwitch { get; set; }
    public string Dns { get; set; } = "auto";
    public string? LastServerId { get; set; }
    [JsonIgnore] public bool KillSwitchActive { get; set; }
}
