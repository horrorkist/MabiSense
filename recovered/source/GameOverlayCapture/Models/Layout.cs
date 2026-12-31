using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace GameOverlayCapture.Models;

public sealed class Library
{
    public int Version { get; set; } = 2;
    public List<GameProfile> Profiles { get; set; } = [new()];
    public int Selected { get; set; }
    public bool AutoSave { get; set; }
    public string ThemeColor { get; set; } = InterfacePalette.DefaultHex;
    private int wheelLines=1;
    public int WheelLines
    {
        get => wheelLines;
        set => wheelLines=Math.Clamp(value,1,5);
    }
    public bool HideInactive { get; set; } = true;
    [JsonIgnore] public GameProfile Current => Profiles[Selected];
}

public sealed class GameProfile
{
    // Only seed newly created profiles. Deserialization, imports and copies keep their own layout.
    internal static GameProfile Create(string name="기본")
    {
        var main=new Layer
        {
            IsGroup=true, Label="메인", Locked=true, Columns=10, CellSize=50, Gap=0,
            Layout=new() { Place=new("client",Pin.Center,Pin.Center,0,0), Flow=Flow.Right }
        };
        main.Layout=DisplaySettings.Capture(main);
        var profile=new GameProfile {Name=name,Display=DisplaySettings.Recommended(),Layers=[main]};
        var settings=profile.Alerts;
        foreach(var dungeon in settings.Dungeons) dungeon.Enabled=true;
        settings.TuairimEnabled=true;
        foreach(var group in new[]{settings.Buffs,settings.Debuffs})
        {
            group.Enabled=true;
            // Override optional catalog defaults only on this profile's initial rules.
            for(int i=0;i<group.Rules.Count;i++)
            {
                var rule=group.Rules[i];
                if(!rule.Alert.Enabled) group.Rules[i]=rule with { Alert=rule.Alert with {Enabled=true} };
            }
        }
        return profile;
    }

    public string Name { get; set; } = "기본";
    public string GamePath { get; set; } = "";
    private AlertSettings? alerts;
    public AlertSettings Alerts
    {
        get
        {
            if(alerts==null)
            {
                alerts=new();
                alerts.Normalize();
            }
            return alerts;
        }
        set=>alerts=value;
    }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public DisplaySettings? Display { get; set; }
    public List<Layer> Layers { get; set; } = [];
    [JsonIgnore] public IEnumerable<Layer> All => Layers.SelectMany(l => l.Members.Prepend(l));
    public override string ToString() => Name;

    // Reserve names across roots and group members, without changing existing or imported layers.
    public void AddLayer(Layer layer, bool isCopy = false)
    {
        var used = All.Select(x => x.Label.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in layer.Members.Prepend(layer))
        {
            string name = item.Label.Trim();
            if (name.Length == 0) name = item.IsGroup ? "새 그룹" : "오버레이";
            for (int i = 1; ; i++)
            {
                string suffix = (isCopy ? " 복사본" : "") + (i == 1 ? "" : $" {i}");
                int length = Math.Min(name.Length, 80 - suffix.Length); // Match the name editor's MaxLength.
                if (char.IsHighSurrogate(name[length - 1])) length--;
                string candidate = name[..length].TrimEnd() + suffix;
                if (!used.Add(candidate)) continue;
                item.Label = candidate;
                break;
            }
        }
        Layers.Add(layer);
    }
}

// A group owns its ordered children. Only root layers have native windows.
public sealed class Layer
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = "오버레이";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public LayoutItem? Layout { get; set; }
    public bool IsGroup { get; set; }
    public List<Layer> Members { get; set; } = [];
    public int Columns { get; set; } = 3;
    public int CellSize { get; set; } = 100;
    public int Gap { get; set; } = 6;
    public bool Locked { get; set; } = true;
    public bool Hidden { get; set; }
    public bool TopMost { get; set; } = true;
    public bool ClickThrough { get; set; } = true;
    public double Opacity { get; set; } = 1;
    public RectData WindowRect { get; set; } = new(100,100,120,120);
    public RectData SourceRect { get; set; } = new(0,0,120,120);
    public string TargetWindowTitle { get; set; } = "";
    public string TargetWindowClass { get; set; } = "";
    public string GamePath { get; set; } = "";
    public string ProcessName { get; set; } = "";
    [JsonIgnore] public nint Handle { get; set; }
    [JsonIgnore] public uint Pid { get; set; }
    [JsonIgnore] public Layer? Source => IsGroup ? Members.FirstOrDefault() : this;
    [JsonIgnore] public IEnumerable<Layer> Tiles => IsGroup ? Members : [this];
}
