using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

internal enum PartyLife { Alive, Dead, Unknown }

internal sealed record PartySample(int Row,int? MusicId,bool March,bool IsSelf=false)
{
    internal PartyLife Life {get;init;}=PartyLife.Alive;
    internal int[] MusicIds {get;init;}=[];
    internal int[] DimIds {get;init;}=[];
    // Only a coarse row fingerprint is needed to prevent two players' frames
    // from forming a blink when party order changes.
    internal ulong NameBits {get;init;}
}

internal readonly record struct PartyAlert(int Row,int CatalogId,bool IsSelf);
internal readonly record struct PartyNeed(int Row,bool Song,bool March)
{
    internal string Label=>$"{Row}번";
}

internal static class PartyScan
{
    private static readonly Lazy<Dictionary<int,CatalogEffect>> effects=new(()=>EffectCatalog.All
        .Where(e=>e.Id is 192 or 193 or 680).ToDictionary(e=>e.Id));
    internal static string Name(int id)=>effects.Value.TryGetValue(id,out var entry) ? entry.Name : "";
    internal static System.Windows.Media.Imaging.BitmapSource Icon(int id)=>effects.Value[id].Icon;

    // The title "파티" is fixed. The next line is the party name, then a
    // numbered list with 100px health strips and 16px icons at an 18px pitch.
    private static readonly int[] Title=[129,255,129,255,129,128,2047,16,16,0,255,137,137,137,137,128,0,2047];

    private static bool IsTitle(byte[] pixels,int pitch,int i)
    {
        bool White(int at)=>pixels[at]>=165 && pixels[at+1]>=165 && pixels[at+2]>=165;
        if(!White(i) || !White(i+4) || White(i+20) || !White(i+24) ||
            !White(i+68) || !White(i+68+10*pitch) || !White(i+4+7*pitch)) return false;
        int missed=0;
        for(int col=0;col<Title.Length;col++)
            for(int row=0;row<11;row++)
                if((row<8 || (Title[col]&(1<<row))!=0) &&
                    White(i+col*4+row*pitch)!=((Title[col]&(1<<row))!=0) && ++missed>5) return false;
        return true;
    }

    internal static RectData? Locate(byte[] pixels,int stride,Int32Rect client,RectData? prior,System.Threading.CancellationToken token)
    {
        int top=prior?.Y??0,left=prior?.X??0;
        int lastY=prior==null ? client.Height-45 : top+4;
        int lastX=prior==null ? client.Width-239 : left+4;
        for(int y=top;y<=Math.Min(lastY,client.Height-45);y++)
        {
            token.ThrowIfCancellationRequested();
            for(int x=left+1;x<=Math.Min(lastX,client.Width-239);x++)
            {
                int at=((client.Y+y)*stride+client.X+x)*4;
                if(pixels[at]<165 || pixels[at+4]<165 || (pixels[at+20]>=165 && pixels[at+21]>=165 && pixels[at+22]>=165) ||
                   !IsTitle(pixels,stride*4,at)) continue;
                int l=Math.Max(0,x-4),t=Math.Max(0,y-4);
                var box=new RectData(l,t,Math.Min(320,client.Width-l),Math.Min(600,client.Height-t));
                int count=Read(pixels,stride,client,box,true).Length;
                if(count>0) return box with {Height=Math.Min(box.Height,54+34*(count-1))};
            }
        }
        return null;
    }

    internal static PartySample[] Read(byte[] pixels,int stride,Int32Rect client,RectData? area=null,bool requireTitle=false)
    {
        if(client.X<0 || client.Y<0 || client.Width<160 || client.Height<16 ||
            stride<client.X+client.Width || (long)(client.Y+client.Height)*stride*4>pixels.Length) return [];
        int left=area?.X??0,top=area?.Y??0;
        if(left<0 || top<0 || left>=client.Width || top>=client.Height) return [];
        int width=Math.Min(client.Width-left,Math.Min(area?.Width??460,640));
        int height=Math.Min(client.Height-top,Math.Min(area?.Height??720,960));
        if(width<240 || height<16) return [];
        int right=left+width,bottom=top+height,pitch=stride*4;
        int At(int x,int y)=>((y+client.Y)*stride+x+client.X)*4;
        bool Dark(int i)=>pixels[i]<62 && pixels[i+1]<62 && pixels[i+2]<62;
        bool Header(int x,int y)=>IsTitle(pixels,pitch,At(x,y));
        bool Health(int x,int y)
        {
            int i=At(x,y+13);
            return pixels[i+2]>150 && pixels[i+1]<100 && pixels[i]>95 &&
                pixels[i+2]-pixels[i+2+pitch]>=15 && pixels[i+2+pitch]-pixels[i+2+2*pitch]>=20;
        }
        // The party HP strip spans 100 x 3 px. The first and last columns
        // are shaded caps. Check the fill independently of any lingering icons.
        PartyLife Life(int x,int y)
        {
            if(Health(x+1,y)) return PartyLife.Alive;
            int black=0;
            for(int dx=1;dx<99;dx++)
            {
                int i=At(x+dx,y+13);
                if(!Dark(i) || !Dark(i+pitch) || !Dark(i+2*pitch)) continue;
                black++;
            }
            return black>=94 ? PartyLife.Dead : PartyLife.Unknown;
        }
        bool BlackStart(int x,int y)
        {
            int i=At(x,y+13);
            return Dark(i) && !Dark(i-4) && !Dark(i+400) &&
                !Dark(i+200-pitch) && Life(x,y)==PartyLife.Dead;
        }
        bool Label(int x,int y,out bool self,out ulong bits)
        {
            int yellow=0,white=0,number=0;
            bits=0;
            for(int dy=1;dy<=11;dy++)
            {
                int i=At(x-10,y+dy);
                for(int dx=-10;dx<96;dx++,i+=4)
                {
                    if(pixels[i+1]<175 || pixels[i+2]<175 ||
                        !(Dark(i-4)||Dark(i+4)||Dark(i-pitch)||Dark(i+pitch))) continue;
                    if(dx<0) {number++;continue;}
                    if(pixels[i]<90) yellow++; else white++;
                    bits|=1UL<<((dy-1)/3*16+dx/6);
                }
            }
            self=yellow>=12 && yellow>white;
            return number>=3 && yellow+white>=12;
        }

        int origin=-1,start=-1;
        for(int y=top;y<=bottom-45 && origin<0;y++)
            for(int x=left+1;x<=right-239;x++)
                if(Header(x,y))
                {
                    origin=x+9;
                    start=y+29;
                    break;
                }
        // A manually selected rectangle may omit the header. In that case
        // locate the first numbered row using the left edge of its HP strip.
        if(origin<0 && area!=null && !requireTitle)
            for(int y=top;y<=bottom-16 && origin<0;y++)
                for(int x=left+10;x<=right-230;x++)
                    if((Health(x,y) && !Health(x-1,y) || BlackStart(x,y)) && Label(x,y,out _,out _))
                    {
                        // The native HP strip starts with one shaded cap.
                        int cap=At(x-1,y+15);
                        origin=Health(x,y) && x>left+10 && pixels[cap+2] is >100 and <160 &&
                            pixels[cap+1]<65 && pixels[cap]>65 ? x-1 : x;
                        start=y;
                        break;
                    }
        if(origin<0) return [];
        // A black strip can merge into a dark scene. Where its edge is lost,
        // use the next intact strip and the intervening labels to infer pitch.
        int RowPitch()
        {
            for(int distance=1;distance<=3;distance++)
                for(int dy=16;dy<=34 && start+distance*dy<=bottom-16;dy++)
                {
                    int y=start+distance*dy;
                    if(!(Health(origin+1,y) || BlackStart(origin,y)) || !Label(origin,y,out _,out _)) continue;
                    bool valid=true;
                    for(int n=1;n<distance;n++)
                        if(!Label(origin,start+n*dy,out _,out _)) {valid=false;break;}
                    if(valid) return dy;
                }
            return 0;
        }
        var rows=new List<PartySample>();
        int step=RowPitch();
        for(int y=start;y<=bottom-16 && rows.Count<16;)
        {
            if(!Label(origin,y,out bool self,out ulong bits)) break;
            var active=new List<int>();
            var dim=new List<int>();
            // A ready check inserts a 20px badge, not an 18px buff slot.
            // Check both grids per row, including when the first song is absent.
            for(int shift=0;shift<=20;shift+=20)
            for(int x=origin+105+shift,slot=0;slot<9 && x+16<=right;x+=18,slot++)
            {
                int id=Match(pixels,pitch,At(x,y),out bool faint);
                if(id==0 || active.Contains(id)) continue;
                active.Add(id);
                if(faint) dim.Add(id);
            }
            var life=Life(origin,y);
            if(active.Count==0 && life==PartyLife.Unknown && step==0) break;
            int[] music=active.Where(id=>id is 192 or 680).Distinct().ToArray();
            rows.Add(new(rows.Count+1,music.Length>0 ? music[0] : null,active.Contains(193),self)
                {Life=life,NameBits=bits,MusicIds=music,DimIds=dim.ToArray()});
            if(step==0) break;
            y+=step;
        }
        return rows.ToArray();
    }

    private static int Match(byte[] pixels,int pitch,int index,out bool dim)
    {
        dim=false;
        // The frame stays bright even when part of the icon is shaded.
        var frame=effects.Value[192].Rule.Pixels;
        for(int y=0;y<16;y+=5)
            for(int c=0;c<3;c++)
                if(Math.Abs(pixels[index+y*pitch+c]-frame[y*64+c])>42) return 0;
        double best=.95;
        int winner=0;
        foreach(var (id,entry) in effects.Value)
        {
            var icon=entry.Rule.Pixels;
            // The remaining-time shade moves down the 12x12 artwork one
            // scanline at a time. Fit the brightness per line, so a boundary
            // across the artwork does not change its identity or fake a blink.
            double projected=0;
            int source=0,totalDot=0,totalReference=0;
            bool dark=true;
            for(int y=2;y<=13;y++)
            {
                int i=index+y*pitch+8,j=y*64+8;
                int dot=0,reference=0;
                for(int x=2;x<=13;x++,i+=4,j+=4)
                    for(int c=0;c<3;c++)
                    {
                        int a=pixels[i+c],b=icon[j+c];
                        dot+=a*b;
                        source+=a*a;
                        reference+=b*b;
                    }
                if(reference==0) continue;
                projected+=(double)dot*dot/reference;
                totalDot+=dot;
                totalReference+=reference;
                if(dot>=reference*.78) dark=false;
            }
            if(source==0 || totalDot<totalReference*.34 || totalDot>totalReference*1.16) continue;
            double quality=projected/source;
            if(quality<best) continue;
            best=quality;
            winner=id;
            dim=dark;
        }
        return winner;
    }
}
