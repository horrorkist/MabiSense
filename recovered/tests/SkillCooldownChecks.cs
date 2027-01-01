using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

internal static class SkillCooldownChecks
{
    private static void Check(bool ok,string message)
    {
        if(!ok) throw new Exception("Skill cooldown: "+message);
        Console.WriteLine("PASS skill cooldown "+message);
    }

    // Synthetic hotbar artwork. The corner key remains on every frame.
    private static readonly string[] One =
        [".....","..#..","###..","..#..","..#..","..#..","..#..","..#..","..#..","..#..","..#.."];
    private static readonly string[] Two =
        ["####...","#...##.","....##.","....##.","....#..","...##..","..##...","..##...",".##....","##.....","#######"];
    private static readonly string[] Four =
        ["......#.",".....##.",".....##.","...#.##.","..#..##.","..#..##.",".#...##.","########",".....##.",".....##.",".....##."];

    private static byte[] Frame(int size,string text="",bool otherPage=false,bool stroke=true)
    {
        int stride=size+17;
        var pixels=new byte[4*stride*(size+12)];
        var ink=new bool[42,42];
        void Glyph(string[] rows,int left,int top)
        {
            for(int y=0;y<rows.Length;y++)
            for(int x=0;x<rows[y].Length;x++)
                if(rows[y][x]=='#') ink[left+x,top+y]=true;
        }
        Glyph(Two,2,1);
        for(int i=0;i<text.Length;i++)
            Glyph(text[i] switch {'1'=>One,'2'=>Two,_=>Four},17+10*i-5*(text.Length-1),16);
        for(int y=0;y<size;y++)
        for(int x=0;x<size;x++)
        {
            int sx=(2*x+1)*42/(size*2),sy=(2*y+1)*42/(size*2);
            int i=4*((y+5)*stride+x+7);
            bool shade=stroke && text.Length>0 && sx>=21 && sy<=21;
            byte high=(byte)((175+(sx+sy)%78)/(shade ? 3 : 1));
            pixels[i]=otherPage ? (byte)12 : high;
            pixels[i+1]=high;
            pixels[i+2]=otherPage ? high : (byte)12;
            pixels[i+3]=255;
            if(ink[sx,sy]) pixels[i]=pixels[i+1]=pixels[i+2]=255;
            else if(stroke && sx>0 && sx<41 && sy>0 && sy<41 &&
                (ink[sx-1,sy] || ink[sx+1,sy] || ink[sx,sy-1] || ink[sx,sy+1]))
                pixels[i]=pixels[i+1]=pixels[i+2]=0;
        }
        return pixels;
    }

    internal static void Run()
    {
        foreach(int size in new[]{42,63,84})
        {
            var area=new Int32Rect(7,5,size,size);
            var tracker=new SkillCooldownTracker();
            long now=0;
            bool See(byte[] frame,int advance=200)=>tracker.Observe(frame,size+17,area,now+=advance);
            var ready=Frame(size);
            var four=Frame(size,"4");
            var one=Frame(size,"1");
            var two=Frame(size,"2");
            Check(!See(ready) && !tracker.IsReady && !See(ready) && tracker.IsReady &&
                !See(ready),$"{size}px initial ready is silent, ignores shortcut label");
            Check(!See(two) && !See(ready) && !See(ready) && tracker.IsReady,
                "a single spurious countdown never arms");
            Check(!See(Frame(size,"424")) && !See(Frame(size,"24")) && !tracker.IsReady &&
                !See(four) && !See(two) && !See(one) && !See(one) && !tracker.IsReady,
                "three, two and single digits survive the receding shadow");
            Check(!See(ready) && !tracker.IsReady && !See(one) && !See(ready) && See(ready) &&
                tracker.IsReady && !See(ready),"transient blink ignored, stable completion fires once");
            Check(!See(four) && !See(two) && !See(ready) && See(ready),"a new use re-arms the alert");
            tracker.Reset();
            Check(!See(two) && !See(one) && !See(ready,1000) && !See(ready),
                "no completion across a capture gap");
            Check(!See(two) && !See(one) && !See(new byte[ready.Length]) && !See(ready) && !See(ready),
                "a black capture does not complete a cooldown");
            var other=Frame(size,otherPage:true);
            Check(!See(four) && !See(two) && !See(other) && !See(other),
                "changing the hotbar page cancels an armed transition");
            tracker.Reset();
            Check(!See(four) && !See(two) && !See(ready) && !See(ready,0) && !tracker.IsReady &&
                See(ready),"a duplicate sample cannot confirm readiness");
            Check(!See(four) && !See(two) && !See([]) && !See(ready) && !See(ready),
                "an invalid capture cancels the pending sound");
            Check(!See(four) && !See(two) && !tracker.IsReady,"real cooldown before disabling");
            tracker.Reset();
            Check(!See(ready) && !See(ready) && tracker.IsReady,"reenabling starts silently");
            var art=Frame(size,"4",stroke:false);
            Check(!See(art) && !See(art) && tracker.IsReady,"white artwork needs a contrasting outline");
        }
        CheckCapture();
        CheckHighlights();
    }

    private static void CheckHighlights()
    {
        var first=new Layer {ReadyBorder=true,WindowRect=new(-150,70,50,50)};
        var outer=CaptureLayout.WindowBounds(first,first.WindowRect);
        var destination=CaptureLayout.Destinations(first).Single();
        Check(outer==new RectData(-155,65,60,60) && destination==new RectData(5,5,50,50),
            "standalone window grows outside the original 50px icon");
        var group=new Layer {IsGroup=true,Columns=2,CellSize=50,Gap=0,Members=[first,new(),new()]};
        var cells=CaptureLayout.Destinations(group);
        var bounds=CaptureLayout.Bounds(group);
        Check(bounds.Width==120 && bounds.Height==120 && cells[0]==destination &&
            cells[1]==new RectData(65,5,50,50) && cells[2]==new RectData(35,65,50,50),
            "zero-gap group keeps icon size and centered last row with separate gutters");
        var frames=new System.Collections.Generic.List<byte[]>();
        foreach(var style in Enum.GetValues<ReadyStyle>())
        {
            first.HighlightStyle=style;
            first.Highlighted=true;
            Check(CaptureLayout.Destinations(first).Single()==destination && CaptureLayout.WindowBounds(first,first.WindowRect)==outer &&
                CaptureLayout.Destinations(group).SequenceEqual(cells) && CaptureLayout.Bounds(group)==bounds,
                style+" never changes DWM geometry");
            first.Highlighted=false;
            var glow=new SkillGlow(style,5,true);
            glow.Measure(new(60,60));
            glow.Arrange(new(0,0,60,60));
            var image=new RenderTargetBitmap(60,60,96,96,PixelFormats.Pbgra32);
            image.Render(glow);
            var pixels=new byte[60*60*4];
            image.CopyPixels(pixels,240,0);
            Check(pixels[4*(30*60+30)+3]==0 && pixels.Any(b=>b!=0) && !frames.Any(f=>f.SequenceEqual(pixels)),
                style+" renders a distinct static border with a transparent center");
            frames.Add(pixels);
        }
        group.Gap=16;
        Check(CaptureLayout.Tile(group,1).X-CaptureLayout.Tile(group,0).X==66,"larger existing gap is reused");
        first.ReadyBorder=false;
        Check(CaptureLayout.WindowBounds(first,first.WindowRect)==first.WindowRect &&
            CaptureLayout.Bounds(group).Width==116,"disabled styles preserve legacy geometry");
    }

    private static void CheckCapture()
    {
        var target=new Target(11,22,"","","","");
        Layer Slot()=>new(){Handle=11,Pid=22,SourceRect=new(4,3,42,42),ReadyBorder=true};
        var visible=Slot();
        var hidden=Slot();
        hidden.Hidden=true;
        var disabled=Slot();
        disabled.ReadyBorder=false;
        var soundOnly=Slot();
        soundOnly.ReadyBorder=false;
        soundOnly.ReadySound="example.ogg";
        var foreign=Slot();
        foreign.Handle=44;
        var group=new Layer{IsGroup=true,Members=[visible,hidden,disabled]};
        var profile=new GameProfile{Layers=[group,foreign,soundOnly]};
        var slots=SkillSlot.Select(profile,target);
        Check(slots.Length==2 && slots[0].Tile==visible && slots[1].Tile==soundOnly,
            "only enabled tiles from the target and its visible groups are tracked");
        group.Hidden=true;
        Check(SkillSlot.Select(profile,target).Length==1,"hidden group disables monitoring");

        var scan=new SkillScan();
        var client=new Int32Rect(3,2,52,50);
        var ready=Frame(42);
        var cooling=Frame(42,"2");
        Check(SkillCooldown.HasCountdown(cooling,59,new(16,14,24,24)) &&
            !SkillCooldown.HasCountdown(ready,59,new(16,14,24,24)),
            "a tightly cropped slot preserves native centre text");
        long clock=0;
        SkillFrame? Read(byte[] input,bool foreground=true)=>
            scan.Read(slots,input,59,client,clock+=200,foreground);
        Read(cooling);
        Read(cooling);
        Check(Read(ready,false)==null,"background frames cannot sound or highlight");
        Read(ready);
        Check(Read(ready)?.States[0] is {Ready:true,Completed:false},
            "returning to foreground cannot replay a stale completion");
        Read(cooling);
        Read(cooling);
        Read(ready);
        Check(Read(ready)?.States[0] is {Ready:true,Completed:true},
            "offset client and group member reach confirmed ready state");
    }
}
