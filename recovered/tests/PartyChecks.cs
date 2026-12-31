using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

internal static class PartyChecks
{
    private static void Check(bool ok,string message)
    {
        if(!ok) throw new Exception(message);
        Console.WriteLine("PASS party "+message);
    }

    internal static void Run()
    {
        var tracker=new PartyTracker();
        long clock=0;
        var player=new PartySample(2,192,true,[511]);
        var silent=player with {MusicId=null,March=false,SupportIds=[]};
        PartyAlert[] See(params PartySample[] rows)=>tracker.Observe(rows,clock+=200);
        PartyAlert[] Hold(PartySample row,int n)=>
            Enumerable.Range(0,n).SelectMany(_=>See(row)).ToArray();
        Check(Hold(silent,7).Length==0 && Hold(silent,7) is
            [{Row:2,CatalogId:680,Missing:true},{Row:2,CatalogId:193,Missing:true}] &&
            tracker.Rows.Single().MissingIds.SequenceEqual(new[]{680,193}),"initial missing pair after a stable visible row");
        See(); clock+=3000;
        Check(Hold(silent,16).Length==0,"no repeat on panel return");
        tracker.RecheckMusic(true,false,false);
        Check(Hold(silent,10) is [{CatalogId:680,Missing:true}],"only newly enabled missing music alerts again");
        Check(Hold(player,12).Length==0 && tracker.Rows.Single().MissingIds.Length==0,"rearm on music application");
        var battle=player with {MusicId=680};
        Check(See(battle).Length+See(player).Length+See(battle).Length+See(player).Length==0 &&
            tracker.Rows.Single().MusicId==192,"replacement song is not a blink");
        Check(See(silent).Length==0 && tracker.Rows.Single() is {MusicId:192,March:true,SupportIds:[511]},
            "row remains stable through one dark frame");
        Check(See(player).Length==0 && See(silent).Length==0 && See(player) is
            [{CatalogId:192,Missing:false},{CatalogId:193,Missing:false},{CatalogId:511,Missing:false}],
            "second pulse warns once per icon");
        Check(See(silent).Length+See(player).Length+Hold(silent,18).Length==0 &&
            tracker.Rows.Single().MissingIds.Length==2,"no second warning on loss after blink");
        Check(Hold(battle,15).Length==0 && Hold(battle with {March=false},18) is [{CatalogId:193,Missing:true}],
            "March missing independently");
        tracker.Reset();
        var dim=player with {DimIds=[511]};
        Check(Hold(dim,12).Length==0 && See(player).Length==0 && See(dim).Length==0 &&
            See(player) is [{CatalogId:511}] && tracker.Rows.Single().ExpiringIds.SequenceEqual(new[]{511}),
            "dim is not absent, alternating brightness can blink");
        tracker.Reset();
        Check(See(player).Length+See(silent).Length+See(player).Length+See().Length+See(silent).Length+See(player).Length==0,
            "whole panel interruption cannot create a blink");
        clock+=2000;
        Check(See().Length==0 && tracker.Rows.Length==0,"hide stale rows");
        tracker.Reset();
        Check(Hold(silent,6).Length==0 && Hold(silent with {NameBits=ulong.MaxValue},6).Length==0,
            "a replacement member has a fresh confirmation interval");
        tracker.Reset();
        var dead=silent with {Life=PartyLife.Dead};
        Check(Hold(silent,7).Length==0 && Hold(dead,20).Length==0 &&
            tracker.Rows.Single() is {Life:PartyLife.Dead,MissingIds:[],ExpiringIds:[]},
            "death cancels a pending initial missing alert");
        Check(Enumerable.Range(0,16).SelectMany(i=>See(i%2==0?dead:player with {Life=PartyLife.Dead})).Count()==0,
            "residual music and support icons cannot trigger a warning on a black bar");
        Check(Hold(silent,7).Length==0 && Hold(silent,6).Length==2 && Hold(silent,12).Length==0,
            "revival starts a fresh confirmation and alerts only once");
        Check(Hold(silent with {Life=PartyLife.Unknown},16).Length==0,
            "an unreadable bar does not alert");
        Synthetic();
    }

    private static void Synthetic()
    {
        const int w=300,h=84,stride=312;
        var client=new Int32Rect(4,2,w,h);
        var p=new byte[(h+4)*stride*4];
        int At(int x,int y)=>((client.Y+y)*stride+x+client.X)*4;
        void Fill(int x,int y,int rgb)
        {
            int i=At(x,y);
            p[i]=(byte)rgb;p[i+1]=(byte)(rgb>>8);p[i+2]=(byte)(rgb>>16);
        }
        for(int y=4;y<70;y+=22)
        {
            for(int x=18;x<118;x++)
            {
                Fill(x,y+13,x==18?0x99306c:0xd44295);
                Fill(x,y+14,0xb3387e);
                Fill(x,y+15,0x84295d);
            }
            for(int n=1;n<=10;n++)
                foreach(int x in new[]{11,19,25,30}) Fill(x,y+n,y==4?0xffff00:0xffffff);
        }
        void Stamp(int x,int y,int id)
        {
            var icon=EffectCatalog.All.Single(entry=>entry.Id==id).Rule;
            for(int n=0;n<16;n++) Array.Copy(icon.Pixels,n*64,p,At(x,y+n),64);
        }
        Stamp(123,4,193);
        Stamp(123,26,680);
        Stamp(141,26,193);
        Stamp(159,26,516);
        Stamp(123,48,192);
        Stamp(141,48,59);
        var area=new RectData(0,0,w,h);
        var settings=new AlertSettings();
        var disabled=new EffectScan(settings,w,h);
        Check(!disabled.HasWork && disabled.ReadParty(p,stride,client)==null,"disabled by default without scanning");
        settings.Party.Enabled=true;
        settings.Party.Area=new(area,w,h);
        var enabled=new EffectScan(settings,w,h);
        Check(enabled.HasWork && !enabled.NeedsBoss && enabled.ReadParty(p,stride,client)?.Length==3,
            "standalone scan works without a boss or personal buff area");
        var rows=PartyScan.Read(p,stride,client,area);
        Check(rows is [{Row:1,IsSelf:true,March:true},{Row:2,IsSelf:false,MusicId:680,March:true,SupportIds:[516]},
            {Row:3,MusicId:192,March:false,SupportIds:[]}],"independent numbered rows at nonzero client offset");
        Check(PartyScan.Read(p,stride,client).Length==0 && PartyScan.Read(p,stride,client,area with {Width=150}).Length==0,
            "auto requires party title and clipped columns cannot look missing");
        void EmptyBar(int y)
        {
            for(int x=17;x<=118;x++)
                for(int dy=12;dy<16;dy++)
                    Fill(x,y+dy,dy==12 || x==17 || x==118?0xaaaabb:0x050505);
        }
        EmptyBar(26);
        var down=PartyScan.Read(p,stride,client,area);
        Check(down is [{Life:PartyLife.Alive},{Life:PartyLife.Dead},{Life:PartyLife.Alive,Row:3}],
            "black middle bar does not hide the next player");
        var tracker=new PartyTracker();
        var alerts=Enumerable.Range(0,12).SelectMany(i=>tracker.Observe(down,i*200)).ToArray();
        Check(alerts is [{Row:1,CatalogId:680},{Row:3,CatalogId:193}],
            "only living members trigger missing music");
        for(int x=17;x<=118;x++) Fill(x,26+12,0);
        Check(PartyScan.Read(p,stride,client,area) is [{Life:PartyLife.Alive},{Life:PartyLife.Dead},{Life:PartyLife.Alive,Row:3}],
            "a dark scene behind the middle black bar preserves row numbers");
        EmptyBar(26);
        EmptyBar(4);
        Check(PartyScan.Read(p,stride,client,area) is [{Life:PartyLife.Dead},{Life:PartyLife.Dead},{Row:3,Life:PartyLife.Alive}],
            "manual area keeps the first two rows when both are down");
        Array.Clear(p);
        Check(PartyScan.Read(p,stride,client,area).Length==0,"covered panel is unknown");
    }

    internal static void Reference(string path)
    {
        var image=new FormatConvertedBitmap(new BitmapImage(new Uri(Path.GetFullPath(path))),PixelFormats.Bgr32,null,0);
        int w=image.PixelWidth,h=image.PixelHeight;
        var pixels=new byte[w*h*4];
        image.CopyPixels(pixels,w*4,0);
        bool music=path.EndsWith("_204842.png",StringComparison.OrdinalIgnoreCase);
        foreach(var area in new RectData?[]{null,new(5,168,280,60)})
        {
            var rows=PartyScan.Read(pixels,w,new(0,0,w,h),area);
            Check(rows is [{IsSelf:true,Row:1,Life:PartyLife.Alive}] && rows[0].March==music && (music
                ? rows[0].MusicIds.SequenceEqual(new[]{192,680}) && rows[0].DimIds.SequenceEqual(new[]{511,512,513,515})
                : rows[0].MusicId==null && rows[0].SupportIds.Length==0),
                (area==null?"auto":"manual")+" "+Path.GetFileName(path));
        }
        for(int y=182;y<=184;y++) Array.Clear(pixels,(y*w+18)*4,100*4);
        foreach(var area in new RectData?[]{null,new(5,168,280,60)})
            Check(PartyScan.Read(pixels,w,new(0,0,w,h),area) is [{Life:PartyLife.Dead,Row:1}],
                (area==null?"auto":"manual")+" simulated black bar "+Path.GetFileName(path));
    }
}
