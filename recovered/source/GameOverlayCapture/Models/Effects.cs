using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameOverlayCapture.Models;

public sealed record EffectArea(RectData Box,int Width,int Height)
{
    internal bool Valid => Box is {X:>=0,Y:>=0,Width:>=8 and <=2048,Height:>=8 and <=1440}
        && Width is >0 and <=32768 && Height is >0 and <=32768 &&
        Box.X<=Width-Box.Width && Box.Y<=Height-Box.Height && Box.Width*Box.Height<=600000;

    internal static EffectArea? Above(HealthRegion? health)
    {
        if(health?.NameArea is not {} name) return null;
        var hp=health.Area;
        int width=hp.X+hp.Width+2-name.X+2;
        if(width<180 || width>1800 || Math.Abs((long)hp.Y-name.Y)>8) return null;
        int bottom=hp.Y-Math.Max(2,hp.Height/6);
        int height=(int)Math.Round(width*36d/522);
        var area=new EffectArea(new(name.X-2,bottom-height,width,height),health.ClientWidth,health.ClientHeight);
        return area.Valid ? area : null;
    }
}

public enum EffectTiming { Loss, Gain, Both, Expiry }

public sealed record EffectRule(string Name,int Width,int Height,byte[] Pixels,
    PatternAlert Alert,bool OnGain=false,EffectTiming? Timing=null,string? Arcana=null,int CatalogId=0)
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    internal bool Valid => !string.IsNullOrWhiteSpace(Name) && Name.Length<=24 && Alert!=null &&
        (Timing==null || Enum.IsDefined(Timing.Value)) && Width is >=8 and <=80 && Height is >=8 and <=80 && Pixels?.Length==Width*Height*4;
    [JsonIgnore] public BitmapSource Icon
    {
        get
        {
            var image=BitmapSource.Create(Width,Height,96,96,PixelFormats.Bgr32,null,Pixels,Width*4);
            image.Freeze();
            return image;
        }
    }
    [JsonIgnore] public EffectTiming When => Timing ?? (OnGain ? EffectTiming.Gain : EffectTiming.Loss);
    // Charge Immunity starts already blinking, even on the first application.
    internal bool BlinksOnGain => CatalogId==1215 && When!=EffectTiming.Expiry;
    [JsonIgnore] public string Condition => When switch
    {
        EffectTiming.Gain=>"적용 시", EffectTiming.Both=>"적용·해제 시", EffectTiming.Expiry=>"만료 30초 전", _=>"해제 시"
    };
    [JsonIgnore] public string Message => !string.IsNullOrWhiteSpace(Alert.Message) ? Alert.Message : When switch
    {
        EffectTiming.Gain=>"효과가 적용되었습니다", EffectTiming.Both=>"적용과 해제를 모두 알립니다",
        EffectTiming.Expiry=>"곧 만료됩니다. 효과를 갱신하세요", _=>"효과가 해제되었습니다"
    };
}

public sealed class EffectGroup
{
    internal const int MaxRules=96;
    public bool DefaultsAdded {get;set;}
    public bool Enabled {get;set;}
    public EffectArea? Area {get;set;}
    public List<EffectRule> Rules {get;set;}=[];
    public int DefaultRevision {get;set;}
    // Keep the v0.12.0 wire format. An absent key identifies pre-arcana profiles.
    [JsonIgnore] public string? SelectedArcana {get;set;}
    public string[]? SelectedArcanas
    {
        get=>SelectedArcana==null ? null : SelectedArcana=="" ? [] : [SelectedArcana];
        set=>SelectedArcana=value==null ? null : value.LastOrDefault(a=>Services.EffectCatalog.Arcanas.Contains(a))??"";
    }
    public bool IncludeCommon {get;set;}=true;
    internal bool Includes(EffectRule rule)=>rule.Arcana is null ? IncludeCommon :
        SelectedArcana==rule.Arcana;
    internal IEnumerable<EffectRule> SelectedRules=>Rules.Where(Includes);
    internal bool Active => Enabled && SelectedRules.Any(r=>r.Alert.Enabled);
    internal void Normalize(bool boss)
    {
        Rules??=[];
        if(Rules.Count>MaxRules || Rules.Any(r=>r==null || !r.Valid) || Area is {Valid:false})
            throw new System.IO.InvalidDataException("등록된 버프 또는 디버프 영역과 아이콘을 확인하세요.");
        // Migrate legacy loss defaults once. Never override explicit selections or legacy gain rules.
        for(int i=0;i<Rules.Count;i++)
        {
            var rule=Rules[i];
            if(rule.Timing==null)
                Rules[i]=rule with { Timing=rule.OnGain ? EffectTiming.Gain : Services.EffectCatalog.Recommend(rule,boss) };
        }
        if(!boss && SelectedArcana==null) Services.EffectCatalog.MigrateArcanas(this);
        if(boss) IncludeCommon=true;
        Services.EffectCatalog.AddDefaults(this,boss);
    }
}
