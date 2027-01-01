using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using GameOverlayCapture.Native;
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

    private static byte[] Frame(int size,string text="",bool otherPage=false,bool stroke=true,
        int topShade=0,byte? maxChannel=null)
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
            byte high=maxChannel??(byte)(175+(sx+sy)%78);
            if(sy<topShade) high=(byte)((high*94+127)/255);
            else if(shade) high=(byte)(high/3);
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
            var mounted=Frame(size,topShade:18);
            var sliver=Frame(size,topShade:3);
            Check(!See(four) && !See(two) && !See(mounted) && !See(mounted) && !See(mounted)
                && !See(sliver) && !See(sliver) && !tracker.IsReady,
                "mounting hides digits but remaining top shade blocks readiness");
            Check(!See(ready) && !See(one) && !See(one) && !See(ready) && See(ready) && !See(ready),
                "mount blink and returning digits preserve exactly one completion");
            Check(!See(four) && !See(two) && !See(mounted) && !See(mounted) &&
                !See(ready) && See(ready) && !See(ready),
                "cooldown can finish while riding without digits returning");
            Check(!See(mounted) && !See(mounted) && !tracker.IsReady && !See(ready)
                && !See(ready) && tracker.IsReady,"shade alone never arms a sound");
            tracker.Reset();
            Check(!See(four) && !See(two) && !See(mounted) && !See(mounted) && !tracker.IsReady &&
                !See(ready) && See(ready),"monitoring started during cooldown waits for the shaded band to clear");
            tracker.Reset();
            var nativeShadow=Frame(size,topShade:40,maxChannel:255);
            Check(!See(nativeShadow) && !See(nativeShadow) && !tracker.IsReady &&
                !See(ready) && !See(ready) && tracker.IsReady,"native 94/255 shading is not a ready icon at startup");
            tracker.Reset();
            var darkArt=Frame(size,maxChannel:81);
            Check(!See(darkArt) && !See(darkArt) && tracker.IsReady,
                "naturally dark unshaded icons can still be ready");
        }
        CheckCapture();
        CheckHighlights();
    }

    private static void CheckHighlights()
    {
        var first=new Layer {ReadyBorder=true,WindowRect=new(-150,70,50,50)};
        var outer=CaptureLayout.Bounds(first);
        var destination=CaptureLayout.Tiles(first).Single();
        Check(outer==first.WindowRect && destination==new RectData(0,0,50,50),
            "standalone window and thumbnail retain original dimensions");
        var group=new Layer {IsGroup=true,Columns=2,CellSize=50,Gap=0,Members=[first,new(),new()]};
        var cells=CaptureLayout.Tiles(group);
        var bounds=CaptureLayout.Bounds(group);
        Check(bounds.Width==100 && bounds.Height==100 && cells[0]==destination &&
            cells[1]==new RectData(50,0,50,50) && cells[2]==new RectData(25,50,50,50),
            "zero-gap group keeps original bounds, touching tiles and centered last row");
        var frames=new System.Collections.Generic.List<byte[]>();
        foreach(var style in Enum.GetValues<ReadyStyle>())
        {
            first.HighlightStyle=style;
            first.Highlighted=true;
            Check(CaptureLayout.Tiles(first).Single()==destination && CaptureLayout.Bounds(first)==outer &&
                CaptureLayout.Tiles(group).SequenceEqual(cells) && CaptureLayout.Bounds(group)==bounds,
                style+" never changes DWM geometry");
            first.Highlighted=false;
            var glow=new Canvas();
            SkillGlow.Add(glow,style,new(5,5,50,50),true,1);
            glow.Measure(new(60,60));
            glow.Arrange(new(0,0,60,60));
            var image=new RenderTargetBitmap(60,60,96,96,PixelFormats.Pbgra32);
            image.Render(glow);
            var pixels=new byte[60*60*4];
            image.CopyPixels(pixels,240,0);
            bool inside=true;
            for(int y=0;y<60;y++)
            for(int x=0;x<60;x++)
                if((x<5 || x>=55 || y<5 || y>=55) && pixels[4*(y*60+x)+3]!=0) inside=false;
            Check(inside && pixels[4*(30*60+30)+3]==0 && pixels.Any(b=>b!=0) && !frames.Any(f=>f.SequenceEqual(pixels)),
                style+" draws only inside the icon and keeps the center transparent");
            frames.Add(pixels);
        }
        foreach(int gap in new[]{0,1,3,16})
        {
            group.Gap=gap;
            first.ReadyBorder=false;
            var original=CaptureLayout.Tiles(group);
            var originalBounds=CaptureLayout.Bounds(group);
            first.ReadyBorder=true;
            Check(originalBounds==CaptureLayout.Bounds(group) && CaptureLayout.Tiles(group).SequenceEqual(original)
                && original[1].X-original[0].X==50+gap,"enabling a border keeps "+gap+" px spacing");
        }
        group.Gap=0;
        first.Highlighted=true;
        var owner=new OverlayWindow(group);
        try
        {
            var surface=new SkillGlowWindow(owner);
            surface.Render(group,bounds,true);
            var hwnd=new WindowInteropHelper(surface).Handle;
            long flags=NativeMethods.GetWindowLongPtr(hwnd,NativeMethods.GWL_EXSTYLE).ToInt64();
            const int pass=NativeMethods.WS_EX_TRANSPARENT|NativeMethods.WS_EX_NOACTIVATE;
            Check((flags&pass)==pass && surface.Owner==owner && surface.IsVisible,
                "highlight surface belongs to overlay and passes through input");
            surface.Place(bounds with {X=60,Y=80});
            Check(NativeMethods.GetWindowRect(hwnd,out var frame) && frame.Left==60 && frame.Top==80 &&
                frame.Width==100 && frame.Height==100,"highlight surface follows exact physical bounds");
            surface.Dismiss();
            Check(!surface.IsVisible,"highlight surface disappears on cooldown");
        }
        finally { owner.Destroy(); }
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
