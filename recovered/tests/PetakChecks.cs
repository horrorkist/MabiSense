using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

internal static class PetakChecks
{
    private sealed record Row(int Clip,int Ms,int Label,byte[] Features);

    private static void Check(bool ok,string message)
    {
        if(!ok) throw new Exception("Petak: "+message);
    }

    internal static void Run()
    {
        var settings=new AlertSettings();
        var panel=new BossPanel();
        panel.Initialize(Environment.CurrentDirectory,()=>{},(_,_)=>null,()=>{});
        var stages=BossPresets.Stages.Where(s=>s.Id.StartsWith("b")).ToArray();
        settings.Bri.Boss.Stage="b1";
        panel.UseDungeon(settings,stages);
        Check((panel.PetakDodge.Visibility==Visibility.Visible)==UpdateRelease.Preview,"preview toggle");
        settings.Bri.Boss.Stage="b2";
        panel.UseDungeon(settings,stages);
        Check(panel.PetakDodge.Visibility==Visibility.Collapsed,"only in first gate");
        if(!UpdateRelease.Preview) return;
        Check(NoticeVisual.ForPetak(null).Pattern.Text.Contains("무적기"),"dodge text");
        CheckPixels();
        var encounter=new Encounter();
        var b1=stages.Single(s=>s.Id=="b1");
        encounter.Observe(b1,85,100);
        Check(!encounter.Petak.Searching(100),"one frame cannot arm");
        encounter.Observe(b1,85,300);
        var gate=encounter.Petak;
        Check(gate.Searching(301) && !gate.Searching(16300),"bounded scan");
        Check(!gate.Observe(1,500,510,true) && !gate.Observe(1,500,540,true),"duplicate sample");
        Check(!gate.Observe(1,700,710,false) && !gate.Observe(1,900,910,true),"focus loss");
        Check(!gate.Observe(-1,1100,1110,true) && !gate.Observe(1,1300,1330,true),"ordinary movement");
        Check(!gate.Observe(1,1500,2100,true) && !gate.Observe(1,2200,2210,true),"stale sample");
        Check(!gate.Observe(null,2400,2410,true) && gate.Observe(1,2600,2610,true),"brief occlusion");
        Check(!gate.Searching(2700) && !gate.Observe(1,2800,2810,true),"consumed");
        encounter.Reset("b1");
        Check(!encounter.Petak.Searching(2900),"reset on reentry");
        encounter.Petak.Confirm(85,3000);
        encounter.Petak.Confirm(80,3300);
        Check(!encounter.Petak.Searching(3500),"leave health range");

        var rows=ReadRows();
        for(int clip=0;clip<6;clip++)
        {
            var frames=rows.Where(r=>r.Clip==clip).ToArray();
            var model=Train(rows.Where(r=>r.Clip!=clip).ToArray());
            int onset=frames.First(r=>r.Label==1).Ms;
            foreach(int parity in new[]{0,100})
            {
                var samples=frames.Where(r=>r.Ms%200==parity).ToArray();
                int? cue=Replay(samples,x=>PetakModel.Score(x));
                Check(cue>=onset && cue<=onset+800,"clip "+clip+" at phase "+parity+" got "+cue);
                int? held=Replay(samples,x=>Score(model,x));
                Console.WriteLine($"Petak clip {clip} offset {parity} onset {onset} model {cue} held-out {held?.ToString()??"miss"}");
                if(clip==3) Check(held==cue,"held-out rear clip");
            }
            if(clip==3)
                foreach(var row in rows)
                    Check(Math.Abs(Score(model,row.Features)-PetakModel.Score(row.Features))<.001,"packaged model reproducibility");
        }
        Console.WriteLine("PASS Petak name, pose gate, reentry, six feature traces and held-out rear view");
    }

    private static void CheckPixels()
    {
        const int w=960,h=600;
        var area=new Int32Rect(15,30,w-25,h-40);
        var pixels=new byte[w*h*4];
        var scan=new PetakScan { Enabled=true };
        var boss=new BossReading(null,"",85m,"",0,PetakScan.Boss);
        void Pixel(int x,int y,byte r,byte g,byte b)
        {
            int p=4*(y*w+x);
            pixels[p]=b; pixels[p+1]=g; pixels[p+2]=r;
        }
        foreach(var (x,y) in new[]{(200,91),(673,132),(407,239)})
        {
            Array.Clear(pixels);
            for(int j=-3;j<=3;j++)
            for(int i=-39;i<29;i++) Pixel(x+i,y+j,163,52,114);
            Check(PetakScan.Locate(pixels,w,area)==null,"reject unrelated strip");
            foreach(var point in PetakScan.Strokes) Pixel(x+point.X,y+point.Y,230,230,230);
            Check(PetakScan.Locate(pixels,w,area)==(x,y),"follow moving plate");
            Check(scan.Read(pixels,w,area,boss,true)==null,"plate without body");
            for(int j=8;j<208;j++)
            for(int i=-23;i<23;i++) Pixel(x+i,y+j,28,43,76);
            Check(scan.Read(pixels,w,area,boss,true) is double value && double.IsFinite(value),"sample at new origin");
            Check(scan.Read(pixels,w,area,boss,false)==null &&
                scan.Read(pixels,w,area,boss with {Percent=35},true)==null &&
                scan.Read(pixels,w,area,boss with {BossName="브론타나스"},true)==null,"scope");
        }
    }

    private static Row[] ReadRows()
    {
        using var file=typeof(PetakChecks).Assembly.GetManifestResourceStream("PetakFeatures.tsv")!;
        using var reader=new StreamReader(file);
        return reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries)
            .Select(line=>line.Split('\t')).Select(p=>new Row(int.Parse(p[0]),int.Parse(p[1]),
                int.Parse(p[2]),Convert.FromBase64String(p[3]))).ToArray();
    }

    private static int? Replay(Row[] rows,Func<byte[],double> score)
    {
        var gate=new PetakWindow();
        gate.Confirm(85,rows[0].Ms);
        foreach(var row in rows)
            if(gate.Observe(score(row.Features),row.Ms,row.Ms+50,true)) return row.Ms;
        return null;
    }

    // Deterministic dual coordinate descent with a regularized bias.
    // Clip 3 is reserved for the rear-view check and excluded from shipping weights.
    private static (double Weight,byte[] Data)[] Train(Row[] rows)
    {
        int n=rows.Length;
        var matrix=rows.Select(r=>rows.Select(t=>PetakModel.Kernel(r.Features,t.Features)).ToArray()).ToArray();
        var weights=new double[n];
        var scores=new double[n];
        for(int epoch=0;epoch<80;epoch++)
        for(int k=0;k<n;k++)
        {
            int i=(k+epoch*73)%n;
            int label=rows[i].Label;
            double a=Math.Clamp(weights[i]+(1-label*scores[i])/1.2,0,4);
            double delta=(a-weights[i])*label;
            weights[i]=a;
            if(delta==0) continue;
            for(int j=0;j<n;j++) scores[j]+=delta*matrix[i][j];
        }
        return rows.Select((r,i)=>(Weight:weights[i]*r.Label,Data:r.Features))
            .Where(pair=>Math.Abs(pair.Weight)>.001).ToArray();
    }

    private static double Score((double Weight,byte[] Data)[] model,byte[] data) =>
        model.Sum(v=>v.Weight*PetakModel.Kernel(data,v.Data));
}
