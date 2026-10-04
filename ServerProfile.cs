using System;
using System.Text.Json.Serialization;
using System.Linq;

namespace NovaVpn;

public sealed class ServerProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Новый сервер";
    public string Country { get; set; } = "";
    public string City { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 51820;
    public string Protocol { get; set; } = "AmneziaWG";
    public string Provider { get; set; } = "";
    public string ConfigPath { get; set; } = "";
    public bool Favorite { get; set; }
    public int LatencyMs { get; set; } = -1;
    public DateTime? LastConnected { get; set; }

    [JsonIgnore]
    public string Flag => Country.ToUpperInvariant() switch
    {
        "NL" => "🇳🇱", "DE" => "🇩🇪", "FI" => "🇫🇮", "FR" => "🇫🇷",
        "GB" or "UK" => "🇬🇧", "US" => "🇺🇸", "CA" => "🇨🇦", "SG" => "🇸🇬",
        "JP" => "🇯🇵", "SE" => "🇸🇪", "PL" => "🇵🇱", "CH" => "🇨🇭",
        "EE" => "🇪🇪", "LT" => "🇱🇹", "LV" => "🇱🇻", "RU" => "🇷🇺",
        _ => "🌐"
    };

    [JsonIgnore]
    public string Location => string.Join(", ", new[] { City, Country }.Where(s => !string.IsNullOrWhiteSpace(s)));

    [JsonIgnore]
    public string Endpoint => string.IsNullOrWhiteSpace(Host)
        ? "Адрес сервера не задан"
        : Port > 0 ? $"{Host}:{Port}" : Host;

    [JsonIgnore]
    public string LatencyText => LatencyMs >= 0 ? $"{LatencyMs} мс" : "—";

    [JsonIgnore]
    public string ConfigText => string.IsNullOrWhiteSpace(ConfigPath)
        ? "Конфигурация не привязана"
        : System.IO.Path.GetFileName(ConfigPath);
}
