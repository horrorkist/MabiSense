using System;
using System.Numerics;
using System.Windows.Media.Imaging;

namespace GameOverlayCapture.Services;

// Native 17px lettering from the Muir nameplate. Each column encodes the
// white strokes only, independent of the fill colour and screen position.
internal static class BossHudMuir
{
    private static readonly int[] Name =
    [
        0xf82,0x1fc2,0x1042,0x1042,0x1042,0x107e,0x1000,0x1040,0x40,0xffff,0xffff,0,
        0,0x1ffff,0,0,0,0,0x3fe,0x3fe,0xfa00,0x1fa00,0x10210,0x10210,
        0x10210,0x10010,0x10fff,0x10fff,0x10000,0x10000,0x10fff,0x10000,0,0,0x1000,0x1078,
        0x10fc,0x1186,0x1102,0x1102,0x1102,0x10fc,0x78,0x800,0x800,0,0x1ffff,0x1ffff,
        0,0,0,0,0,0,0,0,0,0,0xffe,0xffe,
        0x802,0x802,0x802,0x802,0xffe,0xffe,0,0,0,0x1ffff,0x1ffff,0,
        0,0,0,0x7f8,0xf3c,0x1806,0x1002,0x1002,0x1806,0xffc,0x7f8,0,
        0,0,0x1ffff,0x1ffff,0,0,0,0x2000,0x2000,0x23e2,0x23e2,0x2222,
        0x2222,0x2222,0x2222,0x2222,0x2222,0x2222,0x223e,0x223e,0x2000,0x2000
    ];
    private static readonly int[] Regret =
    [
        0x2008,0x2008,0x23c8,0x264a,0x3c2a,0x3c2a,0x242a,0x23ca,0x23c8,0x2008,0x2000,0,
        0x1ffff,0x1ffff,0,0,0,0x8,0x388,0x7ca,0x1ec6a,0x1e82a,0x1082a,0x10c6a,
        0x107c8,0x10388,0x10008,0x10000,0x13fff,0x13fff,0x10040,0x40,0x40
    ];

    private static bool Matches(ReadOnlySpan<int> ink,ReadOnlySpan<int> pattern,int tolerance)
    {
        if(ink.Length<pattern.Length) return false;
        for(int i=0;i<pattern.Length;i++)
        {
            tolerance-=BitOperations.PopCount((uint)(ink[i]^pattern[i]));
            if(tolerance<0) return false;
        }
        return true;
    }

    // The OCR mask is Gray8. Never infer gate 4 from a colon or bar colour.
    // If only part of the suffix survives, veto a truncated gate 3 OCR result.
    internal static string? Read(BitmapSource mask,out bool hasSuffix)
    {
        hasSuffix=false;
        int width=mask.PixelWidth,height=mask.PixelHeight;
        if(width<Name.Length || width>512 || height<17 || height>64) return null;
        var pixels=new byte[width*height];
        mask.CopyPixels(pixels,width,0);
        int left=width,top=height,bottom=-1,right=-1;
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
        {
            if(pixels[y*width+x]==0) continue;
            left=Math.Min(left,x);
            top=Math.Min(top,y);
            right=Math.Max(right,x);
            bottom=y;
        }
        if(bottom-top!=16 || right-left+1<Name.Length) return null;
        Span<int> ink=stackalloc int[right-left+1];
        ink.Clear();
        for(int y=0;y<17;y++)
        for(int x=0;x<ink.Length;x++)
            if(pixels[(top+y)*width+left+x]!=0) ink[x]|=1<<y;
        if(!Matches(ink,Name,20)) return null;
        hasSuffix=ink.Length>Name.Length;
        const int suffixStart=125; // spacing and colon after 레넨의 미이르
        if(!hasSuffix)
            return width-left>=suffixStart+Regret.Length ? BossPresets.Muir : null;
        int start=ink.Length-Regret.Length;
        if(Math.Abs(start-suffixStart)>3 || !Matches(ink[start..],Regret,7)) return null;
        return BossPresets.MuirRegret;
    }
}
