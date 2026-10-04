using System;
using System.Linq;
using System.Text.Json.Serialization;

namespace NovaVpn;

public sealed class ServerProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Новый сервер";
    public string Group { get; set; } = "Мои серверы";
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
    public long TotalBytesIn { get; set; }
    public long TotalBytesOut { get; set; }

    [JsonIgnore] public string Flag => Country.ToUpperInvariant() switch
    {
        "NL"=>"🇳🇱","DE"=>"🇩🇪","FI"=>"🇫🇮","FR"=>"🇫🇷","GB" or "UK"=>"🇬🇧","US"=>"🇺🇸",
        "CA"=>"🇨🇦","SG"=>"🇸🇬","JP"=>"🇯🇵","SE"=>"🇸🇪","PL"=>"🇵🇱","CH"=>"🇨🇭",
        "EE"=>"🇪🇪","LT"=>"🇱🇹","LV"=>"🇱🇻","RU"=>"🇷🇺","UA"=>"🇺🇦","TR"=>"🇹🇷",
        "CZ"=>"🇨🇿","NO"=>"🇳🇴",_=>"🌐"
    };
    [JsonIgnore] public string Location => string.Join(", ", new[]{City,Country}.Where(s=>!string.IsNullOrWhiteSpace(s)));
    [JsonIgnore] public string Endpoint => string.IsNullOrWhiteSpace(Host) ? "Адрес не задан" : Port>0 ? $"{Host}:{Port}" : Host;
    [JsonIgnore] public string LatencyText => LatencyMs>=0 ? $"{LatencyMs} мс" : "—";
    [JsonIgnore] public string ConfigText => string.IsNullOrWhiteSpace(ConfigPath) ? "Нет .conf" : System.IO.Path.GetFileName(ConfigPath);
    [JsonIgnore] public string StatusText => LatencyMs>=0 ? "Онлайн" : "Не проверен";
    [JsonIgnore] public string TrafficText => $"{FormatBytes(TotalBytesIn)} ↓  {FormatBytes(TotalBytesOut)} ↑";

    private static string FormatBytes(long bytes)
    {
        if(bytes<1024) return $"{bytes} B";
        if(bytes<1024*1024) return $"{bytes/1024d:0.0} KB";
        if(bytes<1024L*1024*1024) return $"{bytes/1024d/1024d:0.0} MB";
        return $"{bytes/1024d/1024d/1024d:0.00} GB";
    }
}
