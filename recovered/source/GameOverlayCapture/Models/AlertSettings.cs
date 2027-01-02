using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using GameOverlayCapture.Services;

namespace GameOverlayCapture.Models;

public sealed class AlertSettings
{
    public bool HaloPanelEnabled {get;set;}=true;
    public bool HaloSoundEnabled {get;set;}
    public bool GlennMessageEnabled {get;set;}=true;
    public bool PetakDodgeEnabled {get;set;}=true;
    private const int DefaultGlennLeadMs=1300;
    public int GlennLeadMs {get;set;}=DefaultGlennLeadMs;
    public bool GlennLeadChosen {get;set;}
    public string GlennMessageKeyword {get;set;}="";
    // v0.9.1 stored one shared OCR configuration. Move it to its original dungeon on load.
    [JsonPropertyName("Boss"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BossSettings? LegacyBoss { get; set; }
    public EffectGroup Buffs {get;set;}=new();
    public EffectGroup Debuffs {get;set;}=new();
    public PartyBuffSettings Party {get;set;}=new();
    // Session-only coordinates. Never turn an automatic match into a saved manual override.
    internal HudRegions? Live {get;set;}
    internal int? ClockBottom {get;set;}
    internal HealthRegion? CurrentHealth=>Live?.Health??Health;
    internal EffectArea? CurrentBuffs=>Live?.Buffs??Buffs.Area;
    internal EffectArea? CurrentGauge=>Live?.Gauge??TuairimArea;
    internal EffectArea? DebuffArea=>Live?.Debuffs??Debuffs.Area??EffectArea.Above(CurrentHealth);
    public bool ShowMissingDebuffs {get;set;}=true;
    public int TuairimThreshold {get;set;}=90;
    public bool TuairimEnabled {get;set;}
    public EffectArea? TuairimArea {get;set;}
    internal bool ScanTuairim=>TuairimEnabled;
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
    public List<CustomPattern> CustomPatterns { get; set; } = [];

    // Presets stay immutable. In particular, Glenn routing uses its preset transition
    // and must never switch phases based on a reminder the user added above it.
    internal BossPattern[] Events(BossStage stage)
    {
        if(CustomPatterns.Count==0) return stage.Events;
        return stage.Events.Concat(CustomPatterns.Where(p=>p.Stage==stage.Id).Select(p=>p.Event))
            .OrderByDescending(p=>p.Hp).ToArray();
    }

    internal bool HasThreshold(BossStage stage,decimal hp,string id)=>
        stage.Events.Any(p=>p.Hp==hp) || CustomPatterns.Any(p=>p.Stage==stage.Id && p.Hp==hp && p.Id!=id);

    internal void SaveCustom(BossStage stage,BossPattern pattern)
    {
        if(pattern.CustomId is not string id || !Guid.TryParseExact(id,"N",out _) ||
            !CustomPattern.ValidHp(pattern.Hp) || HasThreshold(stage,pattern.Hp,id) ||
            string.IsNullOrWhiteSpace(pattern.Pattern) || pattern.Pattern.Length>24)
            throw new ArgumentException("체력과 패턴 이름을 확인하세요.");
        var value=new CustomPattern(stage.Id,id,pattern.Hp,pattern.Pattern);
        int index=CustomPatterns.FindIndex(p=>p.Stage==stage.Id && p.Id==id);
        if(index<0) CustomPatterns.Add(value);
        else CustomPatterns[index]=value;
    }

    internal void RemoveCustom(BossStage stage,BossPattern pattern,DisplaySettings? display)
    {
        if(!pattern.Custom || CustomPatterns.RemoveAll(p=>p.Stage==stage.Id && p.Id==pattern.CustomId)==0) return;
        string key=DisplaySettings.RuleKey(stage,pattern);
        Patterns.Remove(key);
        display?.Overrides.Remove(key);
        display?.Routes.Remove(key);
    }

    internal PatternAlert Pattern(BossStage stage,BossPattern pattern) =>
        Patterns.GetValueOrDefault(DisplaySettings.RuleKey(stage,pattern)) ?? PatternAlert.Default;

    internal void SetPattern(BossStage stage,BossPattern pattern,PatternAlert value)
    {
        string key=DisplaySettings.RuleKey(stage,pattern);
        if(value==PatternAlert.Default) Patterns.Remove(key);
        else Patterns[key]=value;
    }

    [JsonIgnore] public DungeonAlert[] Dungeons => [Glenn, Bri, Tala];

    public void Normalize()
    {
        Volume = Math.Clamp(Volume, 0, 100);
        Patterns ??= new();
        CustomPatterns ??= [];
        if(CustomPatterns.Count!=0)
        {
            var ids=new HashSet<(string,string)>();
            var used=BossPresets.Stages.SelectMany(s=>s.Events.Select(p=>(s.Id,p.Hp))).ToHashSet();
            foreach(var p in CustomPatterns)
                if(p==null || string.IsNullOrWhiteSpace(p.Stage) || !Guid.TryParseExact(p.Id,"N",out _) ||
                    !CustomPattern.ValidHp(p.Hp) || string.IsNullOrWhiteSpace(p.Name) || p.Name.Length>24 ||
                    !ids.Add((p.Stage,p.Id)) || !used.Add((p.Stage,p.Hp)))
                    throw new System.IO.InvalidDataException("사용자 패턴의 이름과 기준 체력을 확인하세요.");
        }
        TuairimThreshold=Math.Clamp(TuairimThreshold,1,99);
        if(TuairimArea is {} gauge && !TuairimGauge.Valid(gauge))
            throw new System.IO.InvalidDataException("투아림 감지 영역을 확인하세요.");
        // Older profiles always persisted tone/1, even without a user selection.
        if(string.IsNullOrWhiteSpace(TuairimSound) || (!TuairimSoundChosen && TuairimSound=="tone/1"))
            TuairimSound=SoundCatalog.TuairimId;
        (Buffs??=new()).Normalize(false);
        (Debuffs??=new()).Normalize(true);
        (Party??=new()).Normalize();
        (Glenn??=new()).Normalize("tone/1");
        // Earlier previews persisted their default (1.0 or 1.5 s) even without a selection.
        if(GlennLeadMs is <500 or >2000 || GlennLeadMs%100!=0 ||
            (!GlennLeadChosen && GlennLeadMs is 1000 or 1500))
            GlennLeadMs=DefaultGlennLeadMs;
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

public sealed class PartyBuffSettings
{
    public bool Enabled {get;set;}
    public bool ShowOverlay {get;set;}=true;
    public bool IncludeSelf {get;set;}
    public bool Music {get;set;}=true;
    public bool March {get;set;}=true;
    public EffectArea? Area {get;set;}
    public string Sound {get;set;}=SoundCatalog.BuffId;

    internal bool Watches(int id)=>id switch {192 or 680=>Music,193=>March,_=>false};
    internal bool Fits(int width,int height)=>Area==null ||
        (Area.Box.X+Area.Box.Width<=width && Area.Box.Y+Area.Box.Height<=height);

    internal void Normalize()
    {
        if(string.IsNullOrWhiteSpace(Sound)) Sound=SoundCatalog.BuffId;
        if(Area!=null && !Area.Valid) throw new System.IO.InvalidDataException("파티원 목록 영역을 확인하세요.");
    }
}

public sealed record CustomPattern(string Stage,string Id,decimal Hp,string Name)
{
    internal const string DefaultName="사용자 알람";
    internal const string DefaultAction="패턴 준비";
    internal BossPattern Event=>new(Hp,Name,DefaultAction,Id);
    internal static bool ValidHp(decimal hp)=>hp is >0 and <=100 && decimal.Round(hp,2)==hp;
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
