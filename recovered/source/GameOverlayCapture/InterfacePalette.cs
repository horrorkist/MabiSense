using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace GameOverlayCapture;

// The first color of each entry is sampled from the game settings, in display order.
// The remaining colors are MabiSense's dark header, accessible accent and light accent.
internal sealed record InterfacePalette(string Name, string Hex, string Header, string Accent, string Glow)
{
    internal const string DefaultHex = "#D6CCB9";
    internal static readonly InterfacePalette[] All =
    [
        new("하늘유리",    "#4C92AD", "#142E42", "#23647F", "#8DD9F5"),
        new("전자제품",    "#353535", "#1E2024", "#383B42", "#DADDE5"),
        new("인형핑크",    "#DB8AA0", "#422337", "#993E60", "#FFB7CB"),
        new("투명회색",    "#888888", "#2B3037", "#525C69", "#CDD5E0"),
        new("불꽃개발",    "#9C3232", "#3B1F25", "#9C3232", "#FFAEA2"),
        new("아이보리",    DefaultHex, "#372C24", "#785631", "#EBD4AA"),
        new("딸기우유",    "#EBD1CD", "#412B2A", "#914F45", "#FFD1C5"),
        new("네온그린",    "#1A6464", "#102D34", "#146561", "#71E1CE"),
        new("네온핑크",    "#842559", "#381B33", "#842559", "#F8ACD5"),
        new("라임오렌지",  "#DFE671", "#28321B", "#536510", "#DFE671"),
        new("샌드핑크",    "#E5CFAD", "#382A1D", "#80531D", "#FFD18C"),
        new("도시남자",    "#DEE5E0", "#25352F", "#446655", "#C5E4D1"),
        new("머스타드",    "#EAE28A", "#352F18", "#715A06", "#F9E887"),
        new("라데카블루",  "#CDE5E5", "#19333C", "#296672", "#B0ECEB")
    ];

    internal static InterfacePalette Find(string? hex) =>
        All.FirstOrDefault(p=>string.Equals(p.Hex,hex,StringComparison.OrdinalIgnoreCase))
        ?? All.First(p=>p.Hex==DefaultHex);

    private static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    public string Tick => Luminance(Parse(Hex)) > .18 ? "#101318" : "#FFFFFF";
    public string Caption => $"{Name}   {Hex}";

    internal static double Luminance(Color color)
    {
        static double Linear(byte value)
        {
            double c=value/255d;
            return c<=.04045 ? c/12.92 : Math.Pow((c+.055)/1.055,2.4);
        }
        return .2126*Linear(color.R)+.7152*Linear(color.G)+.0722*Linear(color.B);
    }

    internal void Apply(ResourceDictionary resources)
    {
        static Color Mix(Color a,Color b,double amount)
        {
            byte Channel(byte x,byte y)=>(byte)Math.Round(x+(y-x)*amount);
            return Color.FromRgb(Channel(a.R,b.R),Channel(a.G,b.G),Channel(a.B,b.B));
        }
        void Set(string key,Color color)
        {
            var brush=new SolidColorBrush(color);
            brush.Freeze();
            resources[key]=brush;
        }
        Color header=Parse(Header),accent=Parse(Accent),glow=Parse(Glow);
        var hue=Mix(Parse(Hex),accent,.38);
        Set("Header",header);
        Set("HeaderTab",Mix(header,glow,.17));
        Set("PanelDark",Mix(header,glow,.05));
        Set("Inset",Mix(header,Colors.Black,.32));
        Set("Notice",Color.FromArgb(244,header.R,header.G,header.B));
        Set("Glow",glow);
        Set("OnDark",Mix(glow,Colors.White,.67));
        Set("Ink",Mix(header,Colors.Black,.13));
        var muted=Mix(header,Colors.SlateGray,.60);
        Set("Muted",muted);
        Set("MutedControl",Mix(muted,Colors.White,.45));
        Set("Accent",accent);
        Set("AccentText",Mix(accent,header,.23));
        Set("Outline",Mix(accent,Colors.White,.38));
        Set("Selection",Mix(Colors.White,hue,.17));
        Set("Hover",Mix(Colors.White,hue,.09));
        Set("Canvas",Mix(Colors.White,hue,.065));
        Set("Control",Mix(Colors.White,hue,.11));
        Set("Divider",Mix(Colors.White,hue,.22));
    }
}
