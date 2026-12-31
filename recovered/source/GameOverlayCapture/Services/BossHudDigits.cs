using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameOverlayCapture.Services;

// The native boss HUD uses fixed 11px cells with a 14px digit height.
// Each column is a vertical foreground bitset, starting at the top.
// Match the full format exactly. Other fonts and scales go to Windows OCR.
internal static class BossHudDigits
{
    private static readonly ushort[][] Digits =
    [
        [0x3f0,0xffc,0x1806,0x2001,0x2001,0x2001,0x1806,0x1ffc,0x3f0],
        [0x0,0x0,0xc,0x6,0x3fff,0x3fff,0x0,0x0,0x0],
        [0x2000,0x3002,0x3801,0x2e01,0x2301,0x21c3,0x20fe,0x203c,0x0],
        [0x2000,0x2002,0x2041,0x2041,0x2041,0x30e3,0x1ffe,0xf3e,0x0],
        [0x600,0x780,0x4e0,0x430,0x40c,0x407,0x3fff,0x400,0x400],
        [0x0,0x103f,0x203f,0x2021,0x2021,0x2021,0x18c1,0xfc1,0x300],
        [0x3e0,0xffc,0x184e,0x2022,0x2021,0x2021,0x1061,0x1fc1,0x780],
        [0x1,0x1,0x3801,0x3e01,0x7c1,0xf9,0x3f,0x7,0x0],
        [0xe08,0x1f3e,0x11f6,0x20e1,0x20c1,0x20e1,0x31f2,0x1f3e,0xe08],
        [0x38,0x20fe,0x2082,0x2101,0x2101,0x1101,0x1c86,0xffe,0x1f0]
    ];
    private static readonly ushort[] Percent =
        [28,62,65,8257,14463,3646,1792,448,112,1084,7950,12675,8320,12672,7936];

    private static int Digit(ReadOnlySpan<ushort> cell)
    {
        for(int d=0;d<Digits.Length;d++)
            if(cell.SequenceEqual(Digits[d])) return d;
        return -1;
    }

    internal static decimal? Read(BitmapSource image)
    {
        int w=image.PixelWidth,h=image.PixelHeight;
        if(w<82 || w>360 || h<15 || h>64) return null;
        var pixels=new byte[w*h*4];
        if(image.Format!=PixelFormats.Bgr32 && image.Format!=PixelFormats.Bgra32)
            image=new FormatConvertedBitmap(image,PixelFormats.Bgr32,null,0);
        image.CopyPixels(pixels,w*4,0);
        Span<ulong> ink=stackalloc ulong[w];
        ink.Clear();
        for(int i=0;i<w*h;i++)
            if(pixels[i*4]>=160 && pixels[i*4+1]>=160 && pixels[i*4+2]>=160)
                ink[i%w]|=1UL<<(i/w);

        Span<ushort> line=stackalloc ushort[82];
        for(int x=w-Percent.Length;x>=67;x--)
        {
            if(ink[x]==0 || ink[x-33]!=ink[x-32]) continue;
            for(int y=0;y<=h-15;y++)
            {
                if(((ink[x]>>y)&0x7fff)!=Percent[0] || ((ink[x-33]>>y)&0x7fff)!=0x7000) continue;
                for(int j=0;j<line.Length;j++) line[j]=(ushort)((ink[x-67+j]>>y)&0x7fff);
                if(!line[67..].SequenceEqual(Percent)) continue;
                // [hundreds] [tens] units . tenths hundredths %
                int ones=Digit(line.Slice(22,9)),tenths=Digit(line.Slice(38,9)),hundredths=Digit(line.Slice(49,9));
                if(ones<0 || tenths<0 || hundredths<0) continue;
                var tensCell=line.Slice(11,9);
                var hundredsCell=line[..9];
                int tens=tensCell.IndexOfAnyExcept((ushort)0)<0 ? 0 : Digit(tensCell);
                if(tens<0) continue;
                int value=tens*1000+ones*100+tenths*10+hundredths;
                if(hundredsCell.IndexOfAnyExcept((ushort)0)<0) return value/100m;
                if(Digit(hundredsCell)==1 && Digit(tensCell)==0 && value==0) return 100m;
            }
        }
        return null;
    }
}
