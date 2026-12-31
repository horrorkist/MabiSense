using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using GameOverlayCapture.Services;

namespace GameOverlayCapture.Models;

public sealed class AlertSettings
{
    // v0.9.1 stored one shared OCR configuration. Move it to its original dungeon on load.
    [JsonPropertyName("Boss"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BossSettings? LegacyBoss { get; set; }
    public EffectGroup Buffs {get;set;}=new();
    public EffectGroup Debuffs {get;set;}=new();
    internal EffectArea? DebuffArea=>Debuffs.Area??EffectArea.Above(Health);
    public bool ShowMissingDebuffs {get;set;}=true;
    public int TuairimThreshold {get;set;}=90;
    public bool TuairimEnabled {get;set;}
    public EffectArea? TuairimArea {get;set;}
    internal bool ScanTuairim=>TuairimEnabled && TuairimArea!=null;
    public string TuairimSound {get;set;}=SoundCatalog.TuairimId;
    public bool TuairimSoundChosen {get;set;}
    public HealthRegion? Health { get; set; }
    public string SelectedDungeon { get; set; } = "글렌 베르나";
    public int Volume { get; set; } = 25;
    public DungeonAlert Glenn { get; set; } = new();
    public DungeonAlert Bri { get; set; } = new();
    public DungeonAlert Tala { get; set; } = new();

    // Stage IDs include the difficulty. Repeated pattern titles within a fight
    // are distinguished by the nominal threshold, independent of OCR offsets.
    public Dictionary<string,PatternAlert> Patterns { get; set; } = new();

    internal PatternAlert Pattern(BossStage stage,BossPattern pattern) =>
        Patterns.GetValueOrDefault($"{stage.Id}/{pattern.Hp}") ?? PatternAlert.Default;

    internal void SetPattern(BossStage stage,BossPattern pattern,PatternAlert value)
    {
        string key=$"{stage.Id}/{pattern.Hp}";
        if(value==PatternAlert.Default) Patterns.Remove(key);
        else Patterns[key]=value;
    }

    [JsonIgnore] public DungeonAlert[] Dungeons => [Glenn, Bri, Tala];

    public void Normalize()
    {
        Volume = Math.Clamp(Volume, 0, 100);
        Patterns ??= new();
        TuairimThreshold=Math.Clamp(TuairimThreshold,1,99);
        if(TuairimArea is {} gauge && !TuairimGauge.Valid(gauge))
            throw new System.IO.InvalidDataException("투아림 감지 영역을 확인하세요.");
        // Older profiles always persisted tone/1, even without a user selection.
        if(string.IsNullOrWhiteSpace(TuairimSound) || (!TuairimSoundChosen && TuairimSound=="tone/1"))
            TuairimSound=SoundCatalog.TuairimId;
        (Buffs??=new()).Normalize(false);
        (Debuffs??=new()).Normalize(true);
        (Glenn??=new()).Normalize("tone/1");
        (Bri??=new()).Normalize("tone/2");
        (Tala??=new()).Normalize("tone/3");
        if (LegacyBoss is { } legacy)
        {
            legacy.Stage = CurrentStage(legacy.Stage);
            var stage = BossPresets.Stages.FirstOrDefault(s => s.Id == legacy.Stage)
                ?? BossPresets.Stages.First(s => s.Id == "b2");
            legacy.Stage = stage.Id;
            stage.Alert(this).Boss = legacy;
            SelectedDungeon = stage.Dungeon;
            LegacyBoss = null;
        }
        Glenn.Boss.Stage = CurrentStage(Glenn.Boss.Stage)=="g-w2" ? "g-w2" : "g-w1";
        if(Tala.Boss.Stage!="t-h") Tala.Boss.Stage="t-n";
        // Prefer the last active dungeon when older profiles contain several HP crops.
        var selected = BossPresets.Stages.FirstOrDefault(s => s.Dungeon == SelectedDungeon)?.Alert(this);
        foreach (var dungeon in Dungeons.OrderByDescending(d => d == selected))
        {
            var boss = dungeon.Boss;
            if (boss.LegacyHpArea is {} area) Health ??= new(area,boss.ClientWidth,boss.ClientHeight);
            boss.LegacyHpArea = null;
            boss.ClientWidth = boss.ClientHeight = 0;
        }
    }

    private static string CurrentStage(string stage) => stage switch
    {
        "g-e1" or "g-n1" => "g-w1",
        "g-e2" or "g-n2" => "g-w2",
        _ => stage
    };
}

public sealed record PatternAlert(bool Enabled=true,string? Sound=null,string? Message=null)
{
    public static readonly PatternAlert Default=new();
    public const string Silent="silent";
    public string SoundId(DungeonAlert dungeon)=>string.IsNullOrEmpty(Sound) ? dungeon.Sound : Sound;
    internal string Action(BossPattern pattern)=>string.IsNullOrWhiteSpace(Message) ? pattern.Action : Message;
}

public sealed record HealthRegion(RectData Area,int ClientWidth,int ClientHeight,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] RectData? NameArea=null);

public sealed class BossSettings
{
    public string Stage { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ClientWidth { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ClientHeight { get; set; }
    [JsonPropertyName("HpArea"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RectData? LegacyHpArea { get; set; }
}

public sealed class DungeonAlert : System.ComponentModel.INotifyPropertyChanged
{
    public BossSettings Boss { get; set; } = new();
    private bool enabled;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public bool Enabled
    {
        get => enabled;
        set
        {
            if (enabled == value) return;
            enabled=value;
            PropertyChanged?.Invoke(this,new(nameof(Enabled)));
        }
    }
    public string Sound { get; set; } = SoundCatalog.CombatId;
    public bool SoundChosen { get; set; }

    internal void Normalize(string previousDefault)
    {
        Boss ??= new();
        // Older profiles persisted a different built-in tone for each dungeon.
        if(string.IsNullOrWhiteSpace(Sound) || (!SoundChosen && Sound==previousDefault))
            Sound=SoundCatalog.CombatId;
    }
}
