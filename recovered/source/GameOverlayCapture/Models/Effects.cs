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

public sealed record EffectRule(string Name,int Width,int Height,byte[] Pixels,
    PatternAlert Alert,bool OnGain=false)
{
    internal bool Valid => !string.IsNullOrWhiteSpace(Name) && Name.Length<=24 && Alert!=null &&
        Width is >=8 and <=80 && Height is >=8 and <=80 && Pixels?.Length==Width*Height*4;
    [JsonIgnore] public BitmapSource Icon
    {
        get
        {
            var image=BitmapSource.Create(Width,Height,96,96,PixelFormats.Bgr32,null,Pixels,Width*4);
            image.Freeze();
            return image;
        }
    }
    [JsonIgnore] public string Condition => OnGain ? "적용 시" : "해제 시";
    [JsonIgnore] public string Message => string.IsNullOrWhiteSpace(Alert.Message) ?
        (OnGain ? "효과가 적용되었습니다" : "다시 적용하세요") : Alert.Message;
}

public sealed class EffectGroup
{
    public bool Enabled {get;set;}
    public EffectArea? Area {get;set;}
    public List<EffectRule> Rules {get;set;}=[];
    internal bool Active => Enabled && Rules.Any(r=>r.Alert.Enabled);
    internal void Normalize()
    {
        Rules??=[];
        if(Rules.Count>24 || Rules.Any(r=>r==null || !r.Valid) || Area is {Valid:false})
            throw new System.IO.InvalidDataException("등록된 버프 또는 디버프 영역과 아이콘을 확인하세요.");
    }
}
