using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

internal sealed record CatalogEffect(bool Boss, int Id, string Category, EffectRule Rule, string Keywords, string? Duration, bool LegacyDefault)
{
    public string Name => Rule.Name;
    public string Detail => $"{Category}  ·  {Duration??$"#{Id}"}  ·  {Rule.Condition}";
    public BitmapSource Icon { get; } = Rule.Icon;
    private readonly string searchText = Normalize($"{Rule.Name} {Keywords} {Category} {(Rule.Arcana!=null?"아르카나":"")}");
    internal static string Normalize(string text) => new(text.Where(char.IsLetterOrDigit).ToArray());

    internal bool Matches(string query)
    {
        string key = Normalize(query);
        return key.Length == 0 || (key.All(char.IsDigit)
            ? Id.ToString().StartsWith(key,StringComparison.Ordinal)
            : searchText.Contains(key,StringComparison.OrdinalIgnoreCase));
    }
}

internal static class EffectCatalog
{
    internal static readonly string[] Arcanas=["엘레멘탈 나이트","세인트 바드","다크 메이지","알케믹 스팅어",
        "세이크리드 가드","블래스트 랜서","배리어블 거너","포비든 알케미스트","멜로딕 퍼피티어","퓨리 파이터"];
    internal const string Common="공통 버프";
    internal static CatalogEffect? Lookup(EffectRule rule)=>rule.CatalogId==0 ? null : All.FirstOrDefault(e=>e.Id==rule.CatalogId);

    private static readonly Lazy<CatalogEffect[]> entries = new(Load);
    internal static IReadOnlyList<CatalogEffect> All => entries.Value;

    // The name beside a buff icon is independent of a user's display name.
    // The boss strip only contains icons and timers, so it cannot disambiguate names.
    internal static string GameName(EffectRule rule) => Lookup(rule)?.Name ?? rule.Name;
    internal static bool SameEffect(EffectRule left,EffectRule right,bool boss) =>
        EffectScan.SameIcon(left,right) && (boss || string.Equals(
            CatalogEffect.Normalize(GameName(left)),CatalogEffect.Normalize(GameName(right)),StringComparison.OrdinalIgnoreCase));

    private static readonly Lazy<EffectRule[]> selfDefaults=new(()=>Defaults(false,
        [192,193,680,511,177,63,1150,435,1040,1160,1186,1225,645,406,407,408,59]));
    private static readonly Lazy<EffectRule[]> bossDefaults=new(()=>Defaults(true,
        [1164,1165,1166,1176,392,912,211,598,1138,1026,1093,1094]));

    private static EffectRule[] Defaults(bool boss,int[] ids)
    {
        var entries=All.Where(e=>e.Boss==boss).ToDictionary(e=>e.Id);
        var selection=ids.Select(id=>entries[id]);
        if(!boss) selection=selection.Concat(All.Where(e=>!e.Boss && e.Rule.Arcana!=null));
        var rules=new List<EffectRule>();
        foreach(var e in selection)
        {
            if(rules.Any(r=>SameEffect(r,e.Rule,boss))) continue;
            string name=e.Id switch
            {
                1093 or 1094=>"프라가라흐 · "+e.Name,
                392=>"미르·케라우노스 방어/보호 감소",
                912=>"야옹 · 방어/보호 감소",
                211=>"본드래곤 · 방어/보호 감소",
                _=>e.Name
            };
            rules.Add(e.Rule with {Name=name});
        }
        return rules.ToArray();
    }

    internal static void AddDefaults(EffectGroup group,bool boss)
    {
        // Never re-add a deleted effect or reapply an old default after a user opted in.
        int revision=boss ? 4 : 1;
        if(group.DefaultsAdded && group.DefaultRevision>=revision) return;
        var defaults=(boss ? bossDefaults : selfDefaults).Value;
        if(!boss && group.DefaultRevision<1) MigrateBuffNames(group,defaults);
        foreach(var rule in defaults)
        {
            int introduced=rule.CatalogId switch {1176=>1,598=>3,1093 or 1094=>4,_=>0};
            bool add=!group.DefaultsAdded || group.DefaultRevision<introduced;
            bool disable=boss && group.DefaultRevision<2 && !rule.Alert.Enabled;
            if(!add && !disable) continue;
            int index=group.Rules.FindIndex(r=>r.CatalogId==rule.CatalogId ||
                SameEffect(r,rule,boss));
            if(index>=0)
            {
                var saved=group.Rules[index];
                // Only the unmodified v0.12.1 defaults are changed. Older rules
                // may predate CatalogId, so also verify the original name and icon.
                if(disable && saved.Alert==PatternAlert.Default &&
                   saved.Name==rule.Name && saved.When==rule.When && saved.Pixels.AsSpan().SequenceEqual(rule.Pixels))
                    group.Rules[index]=saved with {CatalogId=rule.CatalogId,Alert=rule.Alert};
                continue;
            }
            if(add && group.Rules.Count<EffectGroup.MaxRules)
                group.Rules.Add(rule with {Pixels=rule.Pixels.ToArray()});
        }
        group.DefaultsAdded=true;
        group.DefaultRevision=revision;
    }

    private static void MigrateBuffNames(EffectGroup group,EffectRule[] defaults)
    {
        var rules=group.Rules;
        for(int i=0;i<rules.Count;i++)
        {
            var saved=rules[i];
            int id=saved.Name switch
            {
                "물리 공격력 강화"=>63,
                "엘레멘탈 인젝션"=>1120,
                "라데카 · 브레스/비전/마이트"=>406,
                "대 축복의 코르플레 나팔"=>1040,
                "흐름 / 격류"=>1224,
                "파이어 엘레멘탈 부여 / 전투의 의지"=>793,
                "구원의 메아리 / 전장의 함성"=>801,
                _=>0
            };
            if(id==0) continue;
            var original=All.Single(e=>!e.Boss && e.Id==id).Rule;
            if(saved.CatalogId==id || (saved.CatalogId==0 && saved.Pixels.AsSpan().SequenceEqual(original.Pixels)))
                rules[i]=saved with {Name=original.Name,CatalogId=id};
        }

        // A deleted combined entry must stay deleted. A surviving one shares
        // its original settings with each new sibling, including mute and opt-out.
        if(!group.DefaultsAdded) return;
        Split(406,407,408);
        Split(1040,1160);
        Split(1224,1204);
        void Split(int sourceId,params int[] ids)
        {
            int index=rules.FindIndex(r=>r.CatalogId==sourceId);
            if(index<0) return;
            var source=rules[index];
            foreach(int id in ids)
            {
                if(rules.Count>=EffectGroup.MaxRules) break;
                var sibling=defaults.Single(r=>r.CatalogId==id);
                if(rules.Any(r=>r.CatalogId==id || SameEffect(r,sibling,false))) continue;
                rules.Insert(++index,sibling with {Id=Guid.NewGuid().ToString("N"),Pixels=sibling.Pixels.ToArray(),
                    Alert=source.Alert,Timing=source.When,OnGain=source.OnGain,Arcana=source.Arcana});
            }
        }
    }

    // v0.11.1 populated every former arcana entry with Expiry, including
    // targets, obsolete skills and unrelated conditions. Only retire unchanged defaults.
    internal static void MigrateArcanas(EffectGroup group)
    {
        group.SelectedArcana="";
        if(group.Rules.Count==0) return;
        var candidates=All.Where(e=>e.LegacyDefault || e.Rule.Arcana!=null).ToArray();
        for(int i=group.Rules.Count-1;i>=0;i--)
        {
            var rule=group.Rules[i];
            if(rule.CatalogId!=0 || rule.Arcana!=null) continue;
            var entry=candidates.FirstOrDefault(e=>e.Rule.Pixels.AsSpan().SequenceEqual(rule.Pixels) &&
                (e.Name==rule.Name || rule.Name==LegacyName(e.Id)));
            entry??=ArcanaMatch(rule);
            if(entry==null) continue;
            if(entry.LegacyDefault)
            {
                if(group.DefaultsAdded && rule.When==EffectTiming.Expiry && rule.Alert==PatternAlert.Default)
                    group.Rules.RemoveAt(i);
                continue;
            }
            var timing=rule.When==EffectTiming.Expiry ? entry.Rule.When : rule.When;
            group.Rules[i]=rule with {CatalogId=entry.Id, Arcana=entry.Rule.Arcana, Timing=timing};
        }
        static string? LegacyName(int id)=>id switch
        {
            793=>"파이어 엘레멘탈 부여 / 전투의 의지",
            801=>"구원의 메아리 / 전장의 함성",
            1224=>"흐름 / 격류",
            _=>null
        };
    }

    internal static CatalogEffect? ArcanaMatch(EffectRule rule)
    {
        var matches=All.Where(e=>!e.Boss && EffectScan.SameIcon(rule,e.Rule)).ToArray();
        var named=matches.FirstOrDefault(e=>SameEffect(e.Rule,rule,false));
        if(named!=null) return named.Rule.Arcana!=null ? named : null;
        return matches.Length>0 && matches[0].Rule.Arcana!=null &&
            matches.All(e=>e.Rule.Arcana==matches[0].Rule.Arcana && e.Name==matches[0].Name) ? matches[0] : null;
    }

    internal static EffectTiming Recommend(EffectRule rule,bool boss)
    {
        if(Lookup(rule) is {} known && known.Boss==boss) return known.Rule.When;
        string name=rule.Name.Replace(" ","");
        var match=All.FirstOrDefault(e=>e.Boss==boss && e.Name.Replace(" ","")==name);
        if(match!=null) return match.Rule.When;
        var candidates=All.Where(e=>e.Boss==boss && EffectScan.SameIcon(e.Rule,rule)).Select(e=>e.Rule.When).Distinct().ToArray();
        return candidates.Length==1 ? candidates[0] : EffectTiming.Loss;
    }

    private static Stream Open(string name) =>
        typeof(EffectCatalog).Assembly.GetManifestResourceStream("MabiSense.Conditions."+name)
        ?? throw new InvalidDataException($"아이콘 자료를 찾지 못했습니다 ({name}).");

    private static CatalogEffect[] Load()
    {
        using var reader = new StreamReader(Open("tsv"));
        reader.ReadLine();
        var images = new Dictionary<int,byte[]>();
        var result = new List<CatalogEffect>();
        while (reader.ReadLine() is string line)
        {
            var row = line.Split('\t');
            int id = int.Parse(row[1]), imageId = int.Parse(row[4]);
            if (!images.TryGetValue(imageId,out var pixels))
            {
                using var stream = Open($"{imageId}.png");
                var png = new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                var icon = new FormatConvertedBitmap(png.Frames[0],PixelFormats.Bgra32,null,0);
                if (icon.PixelWidth != 16 || icon.PixelHeight != 16)
                    throw new InvalidDataException($"아이콘 크기를 확인하세요 (#{id}).");
                pixels = new byte[16*16*4];
                icon.CopyPixels(pixels,64,0);
                images.Add(imageId,pixels);
            }
            bool boss=row[0]=="boss";
            string? arcana=!boss && Arcanas.Contains(row[2]) ? row[2] : null;
            var alert=boss && id is 1026 or 1176 ? new PatternAlert(false) : PatternAlert.Default;
            var rule=new EffectRule(row[3],16,16,pixels,alert,Timing:Enum.Parse<EffectTiming>(row[6]),Arcana:arcana,CatalogId:id);
            result.Add(new(boss,id,row[2],rule,row[5],arcana==null ? null : row[7],row.ElementAtOrDefault(7)=="legacy"));
        }
        return result.ToArray();
    }
}
