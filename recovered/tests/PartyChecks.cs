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
        var player=new PartySample(2,192,true);
        var options=new PartyBuffSettings{Enabled=true};
        PartyNeed[] Needs()=>tracker.Needs(options);
        var silent=player with {MusicId=null,March=false};
        PartyAlert[] See(params PartySample[] rows)=>tracker.Observe(rows,clock+=200);
        PartyAlert[] Hold(PartySample row,int n)=>
            Enumerable.Range(0,n).SelectMany(_=>See(row)).ToArray();
        Check(Hold(silent,7).Length==0 && Needs().Length==0 && Hold(silent,7).Length==0 &&
            Needs() is [{Row:2,Song:true,March:true}],"initial missing pair appears silently after confirmation");
        options.Music=false;
        Check(Needs() is [{Song:false,March:true}],"unchecked song is excluded from status");
        options.March=false;
        Check(Needs().Length==0,"no music selected hides the overlay");
        options.Music=options.March=true;
        See(); clock+=3000;
        Check(Hold(silent,16).Length==0,"no warning on panel return");
        Check(Hold(player,12).Length==0 && Needs().Length==0,"hide when music is applied");
        var battle=player with {MusicId=680};
        Check(See(battle).Length+See(player).Length+See(battle).Length+See(player).Length==0 &&
            tracker.Rows.Single().MusicId==192,"replacement song is not a blink");
        Check(See(silent).Length==0 && tracker.Rows.Single() is {MusicId:192,March:true},
            "row remains stable through one dark frame");
        Check(See(player).Length==0 && See(silent).Length==0 && See(player) is
            [{CatalogId:192},{CatalogId:193}] && Needs().Length==0,
            "second pulse warns once per icon");
        Check(See(silent).Length+See(player).Length+Hold(silent,18).Length==0 &&
            Needs() is [{Song:true,March:true}],"no second warning on loss after blink");
        Check(Hold(battle,15).Length==0 && Hold(battle with {March=false},18).Length==0 && Needs() is [{Song:false,March:true}],
            "March missing independently");
        tracker.Reset();
        var dim=player with {DimIds=[192]};
        Check(Hold(dim,12).Length==0 && See(player).Length==0 && See(dim).Length==0 &&
            See(player) is [{CatalogId:192}] && Needs().Length==0,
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
            tracker.Rows.Single().Life==PartyLife.Dead && Needs().Length==0,
            "death cancels a pending initial missing alert");
        Check(Enumerable.Range(0,16).SelectMany(i=>See(i%2==0?dead:player with {Life=PartyLife.Dead})).Count()==0,
            "residual music icons cannot trigger a warning on a black bar");
        Check(Hold(silent,7).Length==0 && Needs().Length==0 && Hold(silent,6).Length==0 && Needs().Length==1,
            "revival starts a fresh confirmation without an alert");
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
        Check(rows is [{Row:1,IsSelf:true,March:true},{Row:2,IsSelf:false,MusicId:680,March:true},
            {Row:3,MusicId:192,March:false}],"independent numbered rows at nonzero client offset");
        Check(PartyScan.Read(p,stride,client).Length==0 && PartyScan.Read(p,stride,client,area with {Width=150}).Length==0,
            "auto requires party title and clipped columns cannot look missing");
        var normal=(byte[])p.Clone();
        for(int y=4;y<70;y+=22)
            for(int j=0;j<16;j++) Array.Clear(p,At(123,y+j),176*4);
        for(int shade=0;shade<=12;shade++)
        {
            void Shaded(int x,int y,int id)
            {
                Stamp(x,y,id);
                for(int j=2;j<2+shade;j++)
                    for(int i=2;i<14;i++)
                        for(int c=0;c<3;c++)
                        {
                            int at=At(x+i,y+j)+c;
                            p[at]=(byte)(p[at]/2+18);
                        }
            }
            Shaded(143,4,192);
            Shaded(161,4,193);
            Shaded(143,26,516);
            Shaded(161,48,680);
            var shifted=PartyScan.Read(p,stride,client,area);
            Check(shifted is [{MusicId:192,March:true},{MusicId:null,March:false},{MusicId:680,March:false}] &&
                (shade==12 || shifted.All(r=>r.DimIds.Length==0)),
                $"ready check offset and shading across {shade} scanlines");
        }
        normal.CopyTo(p,0);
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
        Check(alerts.Length==0 && tracker.Needs(settings.Party) is [{Row:3,March:true}],
            "no alerts for missing music, dead and excluded self absent from the HUD");
        settings.Party.IncludeSelf=true;
        Check(tracker.Needs(settings.Party) is [{Row:1,Label:"1번",Song:true},{Row:3,Label:"3번",March:true}],
            "self opt-in uses the same numbered label as other party members");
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
        bool missingSecond=path.EndsWith("_211503.png",StringComparison.OrdinalIgnoreCase);
        if(missingSecond || path.EndsWith("_204248.png",StringComparison.OrdinalIgnoreCase))
        {
            var client=new Int32Rect(0,0,w,h);
            var auto=PartyScan.Locate(pixels,w,client,null,default);
            Check(auto!=null,"four-player party heading");
            foreach(var area in new[]{auto,new RectData(5,168,280,90)})
            {
                var rows=PartyScan.Read(pixels,w,client,area,area==auto);
                Check(rows.Length==4 && rows.All(r=>r.Life==PartyLife.Alive && r.DimIds.Length==0 &&
                    r.IsSelf==(r.Row==(missingSecond?4:1)) &&
                    (missingSecond && r.Row==2 ? r.MusicId==null && !r.March :
                        r.MusicIds is [192] && r.March)),"ready checks, partial shade and row identities");
                var tracker=new PartyTracker();
                var options=new PartyBuffSettings{Enabled=true,IncludeSelf=true};
                Check(Enumerable.Range(0,12).SelectMany(i=>tracker.Observe(rows,i*200)).Count()==0 &&
                    (missingSecond ? tracker.Needs(options) is [{Row:2,Song:true,March:true}] :
                        tracker.Needs(options).Length==0),"only the empty row appears in missing music");
            }
            return;
        }
        bool music=path.EndsWith("_204842.png",StringComparison.OrdinalIgnoreCase);
        foreach(var area in new RectData?[]{null,new(5,168,280,60)})
        {
            var rows=PartyScan.Read(pixels,w,new(0,0,w,h),area);
            Check(rows is [{IsSelf:true,Row:1,Life:PartyLife.Alive}] && rows[0].March==music && (music
                ? rows[0].MusicIds.SequenceEqual(new[]{192,680}) && rows[0].DimIds.Length==0
                : rows[0].MusicId==null && rows[0].MusicIds.Length==0),
                (area==null?"auto":"manual")+" "+Path.GetFileName(path));
        }
        for(int y=182;y<=184;y++) Array.Clear(pixels,(y*w+18)*4,100*4);
        foreach(var area in new RectData?[]{null,new(5,168,280,60)})
            Check(PartyScan.Read(pixels,w,new(0,0,w,h),area) is [{Life:PartyLife.Dead,Row:1}],
                (area==null?"auto":"manual")+" simulated black bar "+Path.GetFileName(path));
    }
}
