using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

internal sealed record BossPattern(decimal Hp, string Pattern, string Action, string? CustomId=null)
{
    // Preserve the nominal pattern label. Compare unrounded readings in percentage points.
    public decimal TriggerHp => Hp + 0.1m;
    public bool Custom=>CustomId!=null;
}
internal sealed record BossStage(string Id, string Dungeon, string Stage, string Boss, bool PreviewOnly, BossPattern[] Events)
{
    public override string ToString() => Stage + "  ·  " + Boss;
    public DungeonAlert Alert(AlertSettings settings) => Dungeon switch
    {
        "글렌 베르나" => settings.Glenn,
        "브리 레흐" => settings.Bri,
        "탈라 가흐" => settings.Tala,
        _ => throw new InvalidOperationException("지원하지 않는 던전입니다.")
    };

}

internal static class BossPresets
{
    internal const string Muir="레넨의 미이르";
    internal const string MuirRegret=Muir+" 회한";
    public static readonly BossStage[] Stages = Load();
    private static readonly ILookup<string,BossStage> ByName=Stages
        .SelectMany(stage=>stage.Boss.Split('→',StringSplitOptions.TrimEntries)
            .Select(name=>(name,stage)))
        .ToLookup(pair=>pair.name,pair=>pair.stage);
    private static readonly (string Name,string Key)[] Labels=ByName
        .Select(group=>(group.Key,Compact(group.Key))).ToArray();

    private static string Compact(string text)=>string.Concat(text.Where(c=>!char.IsWhiteSpace(c))).Normalize();

    // Compare fixed initial, medial and final slots. A missing final is index
    // zero, so a misread batchim never moves the next syllable out of alignment.
    internal static int JamoDistance(string key,string label)
    {
        const int finals=28, perInitial=21*finals;
        int distance=0;
        for(int i=0;i<key.Length;i++)
        {
            if(key[i]==label[i]) continue;
            if(key[i] is <'가' or >'힣' || label[i] is <'가' or >'힣') return int.MaxValue;
            int a=key[i]-'가', b=label[i]-'가';
            if(a/perInitial!=b/perInitial) distance++;
            if(a%perInitial/finals!=b%perInitial/finals) distance++;
            if(a%finals!=b%finals) distance++;
        }
        return distance;
    }

    // Some stages share a boss. A recognized label identifies the boss, not the difficulty.
    public static string? Identify(string text)
    {
        string key=Compact(text);
        // The fourth gate prints "레넨의 미이르 : 회한". Only allow the
        // separator in this position and still require both suffix syllables.
        if(key.Length==9 && key[6] is ':' or '：' or '∶' or '·')
        {
            string joined=key.Remove(6,1);
            return JamoDistance(joined,Compact(MuirRegret))<=2 ? MuirRegret : null;
        }
        // The substitution budget applies to the entire name, not each syllable.
        int best=Math.Min(2,key.Length/3)+1;
        string? match=null;
        foreach(var (name,label) in Labels)
        {
            if(key.Length!=label.Length) continue;
            int distance=JamoDistance(key,label);
            if(distance==0) return name;
            if(distance<best)
            {
                match=name;
                best=distance;
            }
            else if(distance==best) match=null;
        }
        return match;
    }

    public static IEnumerable<BossStage> ForName(string name)=>ByName[name];

    private static BossStage[] Load()
    {
        using var stream = typeof(BossPresets).Assembly.GetManifestResourceStream("MabiSense.BossPresets.json")!;
        using var doc = JsonDocument.Parse(stream);
        var stages = doc.RootElement.GetProperty("profiles").Deserialize<BossStage[]>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        foreach(var stage in stages)
            Array.Sort(stage.Events,(a,b) => b.Hp.CompareTo(a.Hp));
        return stages;
    }
}

// Track the fight separately from the settings page the user is browsing.
internal sealed class BossRoute
{
    public BossStage? Current {get;private set;}
    private decimal? lastHp;
    private string? lastName;

    public void Choose(BossStage stage)
    {
        if(lastName!=null && BossPresets.ForName(lastName).Contains(stage))
        {
            Current=stage;
            lastHp=null;
        }
    }

    public BossStage? Resolve(string name,AlertSettings settings,decimal? hp=null,bool restart=false,bool returned=false)
    {
        var matches=BossPresets.ForName(name);
        var first=matches.FirstOrDefault();
        if(first==null) return null;
        string preferred=first.Alert(settings).Boss.Stage;
        if(name=="불완전한 공상")
        {
            // Both bars start with the same name. Either endpoint can fall
            // between frames. Crossing 90% alone is not evidence of a new bar.
            if(Current?.Id=="g-w1" && lastHp is decimal before && hp is decimal after &&
                (before==0 && after>0 ||
                 before<=10 && after>=60 ||
                 (returned || restart) && before<=Current.Events[0].TriggerHp && after>=before+5))
                preferred="g-w2";
            else if(!restart && lastName==name && Current!=null) preferred=Current.Id;
            else if(hp==100 || lastName=="겨울의 찬탈자") preferred="g-w1";
        }
        Current=matches.FirstOrDefault(s=>s.Id==preferred)??first;
        lastHp=hp;
        lastName=name;
        return Current;
    }
}

internal static class BossSampling
{
    public const int IntervalMs=200;
    public const int MaxGapMs=3*IntervalMs;
}

// Discard a single implausible frame before it can affect the gauge, phase or low-water mark.
internal sealed class HpGuard
{
    private const decimal LargeDrop=40m, ConfirmationTolerance=3m;
    private string? boss;
    private decimal last;
    private decimal? pending;

    public void Interrupt() => pending=null;

    public bool Accept(string identity,decimal hp)
    {
        if(identity==boss && last-hp>=LargeDrop &&
           (pending is not decimal candidate || Math.Abs(hp-candidate)>ConfirmationTolerance))
        {
            pending=hp;
            return false;
        }
        boss=identity;
        last=hp;
        pending=null;
        return true;
    }
}

// One entry per stage per encounter. A skipped threshold is consumed without playing a backlog.
internal sealed class Encounter
{
    private readonly Dictionary<string,decimal> lows = new();
    private (string Stage,string? Name,decimal Hp,long Time)? sample;
    internal GlennWindow Glenn {get;}=new();
    internal PetakWindow Petak {get;private set;}=new();
    internal decimal? WinterLow=>lows.TryGetValue("g-w2",out var hp) ? hp : null;
    public void Interrupt(bool keepPetak=false)
    {
        sample=null;
        if(!keepPetak) Petak.Interrupt();
    }
    public void Reset(string stageId)
    {
        lows.Remove(stageId);
        if(stageId=="g-w2") Glenn.Update(null,0,false);
        if(stageId=="b1") Petak=new();
        if(sample?.Stage==stageId) Interrupt();
    }
    // Practice can return directly at 85% after a real HUD gap. Keep the
    // ordinary HP alert history intact and require two fresh samples.
    internal void ResumePetakPractice(decimal hp,long now)
    {
        if(hp!=85 || Petak.Searching(now)) return;
        Petak=new();
        Interrupt();
    }

    public bool Passed(BossStage stage, BossPattern pattern) =>
        lows.TryGetValue(stage.Id,out var low) && low<=pattern.TriggerHp;

    public BossPattern? Observe(BossStage stage,decimal hp,long now,string? name=null,AlertSettings? settings=null)
    {
        if (hp is < 0 or > 100) { Interrupt(); return null; }
        var prior=sample;
        if(prior is {} seen && seen.Time>=now) return null;
        sample=(stage.Id,name,hp,now);
        if(prior is not {} last || last.Stage!=stage.Id || last.Name!=name ||
            now-last.Time>BossSampling.MaxGapMs) return null;
        // Only thresholds crossed by BOTH samples count. This also handles
        // damage between frames without requiring identical OCR values.
        decimal confirmed=Math.Max(last.Hp,hp);
        decimal previous = lows.GetValueOrDefault(stage.Id,101m);
        if(stage.Id=="b1" && UpdateRelease.Preview) Petak.Confirm(confirmed,now);
        if (confirmed >= previous) return null;
        lows[stage.Id] = confirmed;
        if(confirmed==0) return null;
        var events=settings?.Events(stage)??stage.Events;
        return events.LastOrDefault(p => p.TriggerHp < previous && p.TriggerHp >= confirmed &&
            (settings==null || settings.Pattern(stage,p).Enabled));
    }
}

// Only frames from the current capture session can establish a break between fights.
internal sealed class ReentryDetector
{
    public const int GapSeconds = 3;
    private bool seenHp;
    private long? missingSince;

    public bool Waiting(long now) => missingSince is long start && now-start >= GapSeconds*1000;

    public bool Observe(decimal? hp,long now)
    {
        if (hp == null)
        {
            if (seenHp) missingSince ??= now;
            return false;
        }
        bool restart = hp == 100 && Waiting(now);
        missingSince = null;
        seenHp = true;
        return restart;
    }

    public void Interrupt() => missingSince = null;
}

internal static class HpText
{
    private const string Number = @"(?:[0-9]{1,15}|[0-9]{1,3}(?:,[0-9]{3}){1,4})";
    private static readonly Regex Ratio = new(@"^("+Number+@")\s*/\s*("+Number+@")$");
    private static readonly Regex Percent = new(@"^([0-9]{1,3}(?:\.[0-9]{1,6})?)\s*%$");
    // Only trust the extra high-contrast passes when the entire HUD format survived.
    private static readonly Regex HudPercent = new(@"^[0-9]{1,3}[.．]\s*[0-9]{2}\s*[%％]$");
    public static decimal? ParseHud(string text) => HudPercent.IsMatch(text) ? Parse(text) : null;
    // Windows OCR can split the percent glyph into 0/0 or append a
    // zero. Only consider complete decimal labels and require corroboration.
    private static readonly Regex SplitSign = new(@"^([0-9]{1,3}[.．]\s*[0-9]{2})\s*(?:%\s*0|0\s*/\s*0)$");
    public static string? RepairHudSign(string text)
    {
        var match=SplitSign.Match(text);
        return match.Success ? match.Groups[1].Value+"%" : null;
    }
    public static decimal? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length>64) return null;
        string value=text.Trim().Replace('％','%').Replace('／','/').Replace('，',',').Replace('．','.');
        // Windows OCR sometimes inserts spaces immediately after thousands separators.
        value=Regex.Replace(value,@"(?<=[,.])\s+(?=[0-9])","");
        bool fraction = value.Contains('/');
        var match = (fraction ? Ratio : Percent).Match(value);
        if (!match.Success) return null;
        decimal Read(int i) => decimal.Parse(match.Groups[i].Value,CultureInfo.InvariantCulture);
        decimal current = Read(1);
        decimal total = fraction ? Read(2) : 100;
        return total>0 && current<=total ? current*100/total : null;
    }
}
