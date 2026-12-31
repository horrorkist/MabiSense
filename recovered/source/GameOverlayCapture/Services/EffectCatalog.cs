using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

internal sealed record CatalogEffect(bool Boss, int Id, string Category, EffectRule Rule, string Keywords)
{
    public string Name => Rule.Name;
    public string Detail => $"{Category}  ·  #{Id}  ·  {Rule.Condition}";
    public BitmapSource Icon { get; } = Rule.Icon;
    private readonly string searchText = Normalize($"{Rule.Name} {Keywords} {Category}");
    private static string Normalize(string text) => new(text.Where(char.IsLetterOrDigit).ToArray());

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
    private static readonly Lazy<CatalogEffect[]> entries = new(Load);
    internal static IReadOnlyList<CatalogEffect> All => entries.Value;

    internal static EffectTiming Recommend(EffectRule rule,bool boss)
    {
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
            result.Add(new(row[0]=="boss",id,row[2],new(row[3],16,16,pixels,new(),Timing:Enum.Parse<EffectTiming>(row[6])),row[5]));
        }
        return result.ToArray();
    }
}
