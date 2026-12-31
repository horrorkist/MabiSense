using System;
using System.Text.Json.Serialization;

namespace GameOverlayCapture.Models;

public sealed class AlertSettings
{
    public int Volume { get; set; } = 25;
    public DungeonAlert Glenn { get; set; } = new() { Sound = "tone/1" };
    public DungeonAlert Bri { get; set; } = new() { Sound = "tone/2" };
    public DungeonAlert Tala { get; set; } = new() { Sound = "tone/3" };

    [JsonIgnore] public DungeonAlert[] Dungeons => [Glenn, Bri, Tala];

    public void Normalize()
    {
        Volume = Math.Clamp(Volume, 0, 100);
        var defaults = new AlertSettings();
        if (string.IsNullOrWhiteSpace(Glenn?.Sound)) Glenn = defaults.Glenn;
        if (string.IsNullOrWhiteSpace(Bri?.Sound)) Bri = defaults.Bri;
        if (string.IsNullOrWhiteSpace(Tala?.Sound)) Tala = defaults.Tala;
    }
}

public sealed class DungeonAlert
{
    public bool Enabled { get; set; }
    public string Sound { get; set; } = "";
}
