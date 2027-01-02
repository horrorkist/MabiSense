using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace GameOverlayCapture.Models;

public enum NoticeShape { Card, Line, Icon, Text }
public enum NoticeMotion { None, Fade, Slide, Zoom }
public enum Flow { Down, Up, Right, Left }
public enum Pin { TopLeft, Top, TopRight, Left, Center, Right, BottomLeft, Bottom, BottomRight }

public sealed record NoticeStyle
{
    public bool Visible { get; init; } = true;
    public NoticeShape Shape { get; init; }
    public int Scale { get; init; } = 100;
    public int Opacity { get; init; } = 90;
    public int Duration { get; init; } = 3200;
    public int FadeIn { get; init; }
    public int FadeOut { get; init; }
    public NoticeMotion Enter { get; init; } = NoticeMotion.Fade;
    public NoticeMotion Exit { get; init; } = NoticeMotion.Fade;
    public int Priority { get; init; } = 1;
    public string Accent { get; init; } = "";
    public string Background { get; init; } = "#151C25";
    public string Foreground { get; init; } = "#FFFFFF";
    public string Template { get; init; } = "";
    public int FontSize { get; init; } = 20;
    public int IconSize { get; init; } = 44;
    public int MaxWidth { get; init; } = 460;
    public int Padding { get; init; } = 12;
    public int Radius { get; init; } = 10;
    public int Border { get; init; } = 1;
    public bool Shadow { get; init; } = true;

    internal static bool ColorValid(string? color) =>
        color is {Length:7} && color[0]=='#' && color.Skip(1).All(Uri.IsHexDigit);

    internal NoticeStyle Normalized()
    {
        int total=Math.Clamp(Duration,1000,8000);
        int enter=Math.Clamp(FadeIn,0,500);
        return this with
        {
            Shape=Enum.IsDefined(Shape)?Shape:NoticeShape.Card,
            Enter=Enum.IsDefined(Enter)?Enter:NoticeMotion.Fade, Exit=Enum.IsDefined(Exit)?Exit:NoticeMotion.Fade,
            Scale=Math.Clamp(Scale,60,160), Opacity=Math.Clamp(Opacity,0,100), Duration=total,
            FadeIn=enter,FadeOut=Math.Clamp(FadeOut,0,Math.Min(1000,total-enter)),Priority=Math.Clamp(Priority,0,2),
            FontSize=Math.Clamp(FontSize,12,40),IconSize=Math.Clamp(IconSize,16,96),MaxWidth=Math.Clamp(MaxWidth,200,900),
            Padding=Math.Clamp(Padding,0,32),Radius=Math.Clamp(Radius,0,40),Border=Math.Clamp(Border,0,6),
            Accent=ColorValid(Accent)?Accent:"", Background=ColorValid(Background)?Background:"#151C25",
            Foreground=ColorValid(Foreground)?Foreground:"#FFFFFF",
            Template=Template is {Length:<=120} ? Template : ""
        };
    }
}

public sealed record Placement(string Target="client", Pin Anchor=Pin.Top, Pin Self=Pin.Top, double X=0, double Y=80)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool AtPivot {get;init;}
}
public sealed record LayoutItem
{
    public Placement Place { get; init; } = new();
    public NoticeStyle Style { get; init; } = new();
    public int Gap { get; init; } = 8;
    public int Limit { get; init; } = 3;
    public Flow Flow { get; init; } = Flow.Down;
    public bool Compact { get; init; }
    public int Columns { get; init; } = 3;
    public int CellSize { get; init; } = 100;
    public bool Locked { get; init; }
}

// Overrides store only fields the user changed. Other properties follow the group.
public sealed record StylePatch
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public bool? Visible { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public NoticeShape? Shape { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? Scale { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? Opacity { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? Duration { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? FadeIn { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? FadeOut { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public NoticeMotion? Enter { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public NoticeMotion? Exit { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? Priority { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? Accent { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? Background { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? Foreground { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? Template { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? FontSize { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? IconSize { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? MaxWidth { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? Padding { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? Radius { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public int? Border { get; init; }
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public bool? Shadow { get; init; }

    internal static StylePatch Between(NoticeStyle basis,NoticeStyle value) => new()
    {
        Visible=value.Visible==basis.Visible ? null : value.Visible,
        Shape=value.Shape==basis.Shape ? null : value.Shape,
        Scale=value.Scale==basis.Scale ? null : value.Scale,
        Opacity=value.Opacity==basis.Opacity ? null : value.Opacity,
        Duration=value.Duration==basis.Duration ? null : value.Duration,
        FadeIn=value.FadeIn==basis.FadeIn ? null : value.FadeIn,
        FadeOut=value.FadeOut==basis.FadeOut ? null : value.FadeOut,
        Enter=value.Enter==basis.Enter ? null : value.Enter,
        Exit=value.Exit==basis.Exit ? null : value.Exit,
        Priority=value.Priority==basis.Priority ? null : value.Priority,
        Accent=value.Accent==basis.Accent ? null : value.Accent,
        Background=value.Background==basis.Background ? null : value.Background,
        Foreground=value.Foreground==basis.Foreground ? null : value.Foreground,
        Template=value.Template==basis.Template ? null : value.Template,
        FontSize=value.FontSize==basis.FontSize ? null : value.FontSize,
        IconSize=value.IconSize==basis.IconSize ? null : value.IconSize,
        MaxWidth=value.MaxWidth==basis.MaxWidth ? null : value.MaxWidth,
        Padding=value.Padding==basis.Padding ? null : value.Padding,
        Radius=value.Radius==basis.Radius ? null : value.Radius,
        Border=value.Border==basis.Border ? null : value.Border,
        Shadow=value.Shadow==basis.Shadow ? null : value.Shadow,
    };

    internal NoticeStyle Apply(NoticeStyle basis) => (basis with
    {
        Visible=Visible??basis.Visible,
        Shape=Shape??basis.Shape,
        Scale=Scale??basis.Scale,
        Opacity=Opacity??basis.Opacity,
        Duration=Duration??basis.Duration,
        FadeIn=FadeIn??basis.FadeIn,
        FadeOut=FadeOut??basis.FadeOut,
        Enter=Enter??basis.Enter,
        Exit=Exit??basis.Exit,
        Priority=Priority??basis.Priority,
        Accent=Accent??basis.Accent,
        Background=Background??basis.Background,
        Foreground=Foreground??basis.Foreground,
        Template=Template??basis.Template,
        FontSize=FontSize??basis.FontSize,
        IconSize=IconSize??basis.IconSize,
        MaxWidth=MaxWidth??basis.MaxWidth,
        Padding=Padding??basis.Padding,
        Radius=Radius??basis.Radius,
        Border=Border??basis.Border,
        Shadow=Shadow??basis.Shadow,
    }).Normalized();
}

public sealed record NoticeGroup(string Kind,string Name);

public sealed class DisplaySettings
{
    public int Version { get; set; } = 1;
    public bool ReduceMotion { get; set; }
    // Keep persistent HUD placement separate from the classic notice mode.
    public LayoutItem? Missing {get;set;}
    public LayoutItem? Boost {get;set;}
    public LayoutItem? Party {get;set;}
    public LayoutItem? Halo {get;set;}
    internal static bool Persistent(string key)=>key is "missing" or "party" or "halo";
    internal static bool Hud(string key)=>Persistent(key) || key=="boost";
    public Dictionary<string,LayoutItem> Items { get; set; } = [];
    public Dictionary<string,StylePatch> Overrides { get; set; } = [];
    public Dictionary<string,NoticeGroup> Groups { get; set; } = [];
    public Dictionary<string,string> Routes { get; set; } = [];
    internal string GroupKey(string kind,string ruleId) =>
        Routes.TryGetValue(ruleId,out var group) && Groups.TryGetValue(group,out var info) && info.Kind==kind ? group : kind;
    internal string Kind(string key)=>Groups.TryGetValue(key,out var info) ? info.Kind : key;
    internal IEnumerable<string> Lanes()
    {
        foreach(var kind in new[]{"combat","debuff","buff"})
        {
            yield return kind;
            foreach(var pair in Groups)
                if(pair.Value.Kind==kind) yield return pair.Key;
        }
    }

    internal static readonly string[] Kinds=["combat","buff","debuff"];

    internal static string RuleKey(Services.BossStage stage,Services.BossPattern pattern)=>pattern.Custom
        ? $"{stage.Id}/custom/{pattern.CustomId}" : FormattableString.Invariant($"{stage.Id}/{pattern.Hp:0.##}");

    private static LayoutItem Default(string kind) => kind switch
    {
        "party"=>new() { Place=new("client",Pin.TopRight,Pin.TopRight,-24,110) },
        "halo"=>new() { Place=new("clock",Pin.Bottom,Pin.Top,0,8),Style=new(){Opacity=86} },
        "missing"=>new() { Place=new("boss",Pin.Top,Pin.Bottom,0,-52),Columns=8,CellSize=36,Gap=5 },
        "boost"=>new() { Place=new("client",Pin.Center,Pin.Center,0,-160),
            Style=new(){Duration=2800,FadeOut=400,Accent="#DCB3FF"} },
        "combat"=>new() { Place=new("client",Pin.Top,Pin.Top,0,80), Limit=1,
            Style=new(){Scale=110,Duration=3800,FadeOut=350,Priority=2} },
        "buff"=>new() { Place=new("client",Pin.BottomLeft,Pin.BottomLeft,66,-146), Flow=Flow.Up,
            Style=new(){Shape=NoticeShape.Line,Scale=90,Opacity=85,FadeOut=450,Accent="#83ECDC"} },
        "debuff"=>new() { Place=new("boss",Pin.Right,Pin.Left,14,0), Flow=Flow.Up,
            Style=new(){Shape=NoticeShape.Line,Scale=90,Opacity=85,FadeOut=450,Accent="#EDB1FF"} },
        _=>new()
    };

    internal LayoutItem Get(string key) => Items.TryGetValue(key,out var item) ? item :
        (key switch { "party"=>Party, "missing"=>Missing, "boost"=>Boost, "halo"=>Halo, _=>null }) ?? Default(key);
    internal NoticeStyle Basis(string key) => Items.Count==0
        ? new NoticeStyle {Duration=key=="combat"?3800:3200,FontSize=22,IconSize=48,Shadow=false}
        : Get(key).Style;
    internal NoticeStyle Resolve(string key,string ruleKey)
    {
        var basis=Basis(GroupKey(key,ruleKey));
        return Overrides.TryGetValue(ruleKey,out var patch) ? patch.Apply(basis) : basis;
    }

    // New profiles and explicit resets only. Keep the original fallbacks above for
    // existing profiles where an unchanged HUD position was serialized as null.
    internal static DisplaySettings Recommended()
    {
        var preset=new DisplaySettings();
        void Lane(string key,Placement place,int scale)
        {
            var item=Default(key);
            preset.Items[key]=item with
            {
                Place=place,
                Style=item.Style with {Scale=scale,Opacity=90,FontSize=22,IconSize=48,Shadow=false}
            };
        }
        // Use the nearest vertical anchor so the lower lanes follow window height.
        Lane("combat",new("client",Pin.Top,Pin.Top,5,177),100);
        Lane("buff",new("client",Pin.Center,Pin.Top,-280,107),60);
        Lane("debuff",new("client",Pin.Bottom,Pin.Top,416,-142),70);
        var boost=Default("boost");
        preset.Boost=boost with {Place=new("client",Pin.Center,Pin.Center,261,129),
            Style=boost.Style with {Scale=70,Shape=NoticeShape.Icon}};
        preset.Missing=Default("missing") with {Place=new("boss",Pin.Top,Pin.Bottom,0,-71),CellSize=40};
        return preset;
    }
    internal DisplaySettings Copy() => new(){Missing=Missing,Boost=Boost,Party=Party,Halo=Halo,Items=new(Items),Overrides=new(Overrides),Groups=new(Groups),Routes=new(Routes),ReduceMotion=ReduceMotion};

    internal static LayoutItem Capture(Layer layer) =>
        Services.CaptureLayout.AnchorGroup(layer,(layer.Layout??new LayoutItem
        {
            Place=new("absolute",Pin.TopLeft,Pin.TopLeft,layer.WindowRect.X,layer.WindowRect.Y),
            Flow=Flow.Right
        }) with {Gap=layer.Gap,Columns=layer.Columns,CellSize=layer.CellSize,Locked=layer.Locked});

    internal static DisplaySettings Draft(GameProfile profile)
    {
        var draft=profile.Display?.Copy()??new DisplaySettings();
        foreach(var key in Kinds) draft.Items.TryAdd(key,Default(key));
        draft.Items["missing"]=draft.Get("missing");
        draft.Items["boost"]=draft.Get("boost");
        draft.Items["party"]=draft.Get("party");
        draft.Items["halo"]=draft.Get("halo");
        foreach(var layer in profile.Layers) draft.Items[layer.Id]=Capture(layer);
        return draft;
    }

    internal void ApplyTo(GameProfile profile,bool legacy)
    {
        var display=Copy();
        foreach(var layer in profile.Layers)
        {
            if(!display.Items.Remove(layer.Id,out var item) || item==Capture(layer)) continue;
            layer.Locked=item.Locked;
            if(layer.IsGroup)
            {
                layer.CellSize=item.CellSize;
                layer.Columns=item.Columns;
                layer.Gap=item.Gap;
            }
            layer.Layout=item;
            if(item.Place.Target=="absolute")
                layer.WindowRect=layer.IsGroup ? Services.CaptureLayout.Bounds(layer) :
                    layer.WindowRect with {X=(int)Math.Round(item.Place.X),Y=(int)Math.Round(item.Place.Y)};
        }
        if(display.Items.Remove("missing",out var missing)) display.Missing=missing==Default("missing")?null:missing;
        if(display.Items.Remove("boost",out var boost)) display.Boost=boost==Default("boost")?null:boost;
        if(display.Items.Remove("party",out var party)) display.Party=party==Default("party")?null:party;
        if(display.Items.Remove("halo",out var halo)) display.Halo=halo==Default("halo")?null:halo;
        if(legacy) { display.Items.Clear(); display.Groups.Clear(); display.Routes.Clear(); }
        profile.Display=legacy && display.Overrides.Count==0 && display.Missing==null && display.Boost==null && display.Party==null && display.Halo==null ? null : display;
    }

    internal static void Validate(GameProfile profile)
    {
        static void Invalid()=>throw new System.IO.InvalidDataException("화면 배치 설정 또는 연결 관계를 확인하세요.");
        static void Check(LayoutItem item)
        {
            if(item is not {Place:{Target:{Length:>0 and <=128}},Style:not null} ||
               !Enum.IsDefined(item.Flow) || !Enum.IsDefined(item.Place.Anchor) || !Enum.IsDefined(item.Place.Self) ||
               !double.IsFinite(item.Place.X) || !double.IsFinite(item.Place.Y) ||
               Math.Abs(item.Place.X)>1000000 || Math.Abs(item.Place.Y)>1000000 ||
               item.Columns is <1 or >256 || item.CellSize is <20 or >8192 || item.Gap is <0 or >4096 ||
               item.Limit is <1 or >8 || item.Style!=item.Style.Normalized()) Invalid();
        }
        var ids=new HashSet<string>();
        foreach(var group in new[]{profile.Alerts.Buffs,profile.Alerts.Debuffs})
            for(int i=0;i<group.Rules.Count;i++)
            {
                var rule=group.Rules[i];
                if(!Guid.TryParseExact(rule.Id,"N",out _) || !ids.Add(rule.Id))
                    group.Rules[i]=rule with {Id=Guid.NewGuid().ToString("N")};
            }
        var links=new Dictionary<string,string>();
        foreach(var layer in profile.Layers)
        {
            if(layer.Layout is not {} item) continue;
            Check(item);
            if(layer.Id!=null) links[layer.Id]=item.Place.Target;
        }
        var verified=new HashSet<string>();
        foreach(var id in links.Keys)
        {
            if(verified.Contains(id))continue;
            var chain=new HashSet<string>();
            string p=id;
            while(!verified.Contains(p) && links.TryGetValue(p,out var next))
            {
                if(!chain.Add(p)) Invalid();
                p=next;
            }
            verified.UnionWith(chain);
        }
        if(profile.Display is not {} display) return;
        if(display.Missing is {} strip)
        {
            Check(strip);
            if(strip.CellSize>96 || strip.Columns>24 || strip.Gap>32) Invalid();
        }
        if(display.Boost is {} boost) Check(boost);
        if(display.Party is {} party) Check(party);
        if(display.Halo is {} halo) Check(halo);
        if(display.Version!=1 || display.Items==null || display.Overrides==null ||
           display.Groups==null || display.Routes==null || display.Routes.Count>1024 ||
           display.Overrides.Count>1024 || display.Overrides.Values.Any(x=>x==null))
            throw new System.IO.InvalidDataException("지원하지 않는 화면 배치 설정입니다.");
        foreach(var (id,group) in display.Groups)
            if(!id.StartsWith("group:",StringComparison.Ordinal) || !display.Items.ContainsKey(id) ||
               group==null || !Kinds.Contains(group.Kind) || string.IsNullOrWhiteSpace(group.Name) || group.Name.Length>40) Invalid();
        if(display.Routes.Values.Any(v=>v==null || !display.Groups.ContainsKey(v))) Invalid();
        foreach(var (key,item) in display.Items)
        {
            if(!Kinds.Contains(key) && !display.Groups.ContainsKey(key)) Invalid();
            Check(item);
        }
    }
}
