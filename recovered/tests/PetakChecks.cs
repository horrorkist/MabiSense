using System;
using System.IO;
using System.Linq;
using System.Windows;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

internal static class PetakChecks
{
    private sealed record Row(int Clip,int Ms,int Label,byte[] Features,int X,int Y,int Height);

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
        CheckPracticeSequence();
        var encounter=new Encounter();
        var b1=stages.Single(s=>s.Id=="b1");
        encounter.Observe(b1,85,100);
        Check(!encounter.Petak.Searching(100),"one frame cannot arm");
        encounter.Observe(b1,85,300);
        var gate=encounter.Petak;
        Check(gate.Searching(301) && !gate.Searching(16300),"bounded scan");
        var hit=new PetakPose(1,300,500,200,.6,.1,.7,.25);
        var rest=hit with {Score=-1,Fraction=.3,Lower=.6};
        Check(!gate.Observe(hit,500,510,true) && !gate.Observe(hit,500,540,true),"duplicate sample");
        Check(!gate.Observe(hit,700,710,false) && !gate.Observe(hit,900,910,true),"focus loss");
        Check(!gate.Observe(rest,1100,1110,true) && !gate.Observe(hit,1300,1330,true),"ordinary movement");
        Check(!gate.Observe(hit,1500,2100,true) && !gate.Observe(hit,2200,2210,true),"stale sample");
        Check(!gate.Observe(null,2400,2410,true) && gate.Observe(hit,2600,2610,true),"brief occlusion");
        Check(!gate.Searching(2700) && !gate.Observe(hit,2800,2810,true),"consumed");
        encounter.Reset("b1");
        Check(!encounter.Petak.Searching(2900),"reset on reentry");
        encounter.Petak.Confirm(85,3000);
        encounter.Petak.Confirm(80,3300);
        Check(!encounter.Petak.Searching(3500),"leave health range");

        encounter.ResumePetakPractice(85,22000);
        encounter.Observe(b1,85,22000);
        Check(!encounter.Petak.Searching(22000),"practice needs two frames");
        encounter.Observe(b1,85,22200);
        Check(encounter.Petak.Searching(22200),"practice can restart directly at 85%");
        var traces=ReadRows();
        // Eight practice attempts from two recordings. Keep all
        // of these out of training and test both sampling phases at 5 Hz.
        int practicePasses=0;
        foreach(var group in traces.Where(r=>r.Clip>=6).GroupBy(r=>r.Clip))
        {
            int onset=group.First(r=>r.Label==1).Ms;
            foreach(int parity in new[]{0,100})
            {
                var sequence=group.Where(r=>r.Ms%200==parity).ToArray();
                int? cue=Replay(sequence,x=>PetakModel.Score(x));
                Console.WriteLine($"Petak practice {group.Key} offset {parity} onset {onset} cue {cue?.ToString()??"miss"}");
                if(cue>=onset && cue<=onset+800) practicePasses++;
            }
        }
        var rows=traces.Where(r=>r.Clip<6).ToArray();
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
                if(clip is 0 or 3 or 4 or 5) Check(held>=onset && held<=onset+800,"stationary camera holdout "+clip);
                if(held!=null) Check(held>=onset,"early alert on held-out clip "+clip);
            }
            if(clip==3)
                foreach(var row in rows)
                    Check(Math.Abs(Score(model,row.Features)-PetakModel.Score(row.Features))<.001,"packaged model reproducibility");
        }
        Check(practicePasses==16,"eight practice clips at both sampling offsets");
        CheckExtension();
        Console.WriteLine("PASS Petak name, pose gate, reentry, six feature traces, rear view and eight practice attempts");
    }

    private static void CheckExtension()
    {
        var rest=new PetakPose(-2,1100,800,240,.33,0,.8,.3,.35,.2,.2);
        var spread=rest with {Height=216,AxeReach=.53,ArmSpread=.65,Upper=.55};
        bool Sequence(PetakPose pose,bool gap=false)
        {
            var gate=new PetakWindow();
            gate.Confirm(85,0);
            Check(!gate.Observe(rest,0,0,true) &&
                !gate.Observe(rest with {X=850},200,215,true),"pan at rest");
            if(gap) gate.Interrupt();
            Check(!gate.Observe(pose with {X=600},400,430,true),"one extension sample");
            return gate.Observe(pose with {X=400},600,620,true);
        }
        Check(Sequence(spread),"moving camera and outward axe");
        Check(!Sequence(rest) && !Sequence(spread with {ArmSpread=.2}) &&
            !Sequence(spread with {AxeReach=.2}) && !Sequence(spread with {Height=240}) &&
            !Sequence(spread,true),"pan, single feature change or lost focus");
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
            Check(scan.Read(pixels,w,area,boss,true) is {} pose && double.IsFinite(pose.Score),"sample at new origin");
            Check(scan.Read(pixels,w,area,boss,false)==null &&
                scan.Read(pixels,w,area,boss with {Percent=35},true)==null &&
                scan.Read(pixels,w,area,boss with {BossName="브론타나스"},true)==null,"scope");
        }
    }

    // Exercise the raw-pixel path, unlike the feature-only cross-validation.
    // The mast and marker represent the measured height and axe-colour bands.
    private static void CheckPracticeSequence()
    {
        const int w=720,h=480,x=350;
        var area=new Int32Rect(0,0,w,h);
        var frame=new byte[w*h*4];
        var scan=new PetakScan {Enabled=true};
        var reading=new BossReading(null,"",85m,"",0,PetakScan.Boss);
        var fight=new Encounter();
        var stage=BossPresets.Stages.Single(s=>s.Id=="b1");
        fight.Observe(stage,85,100);
        fight.Observe(stage,85,300);
        void Pixel(int u,int v,byte r,byte g,byte b)
        {
            int p=4*(v*w+u);
            frame[p]=b; frame[p+1]=g; frame[p+2]=r;
        }
        void Draw(bool raised)
        {
            Array.Fill(frame,(byte)220);
            int y=raised ? 128 : 92;
            // A dark tail that also passes the pink colour test used to
            // extend the measured strip past the hard cutoff of 76px.
            for(int j=-3;j<=3;j++)
            for(int i=-39;i<39;i++)
                if(i<27) Pixel(x+i,y+j,163,51,114);
                else Pixel(x+i,y+j,107,32,70);
            foreach(var s in PetakScan.Strokes) Pixel(x+s.X+s.Dx,y+s.Y+s.Dy,25,25,25);
            for(int j=y+8;j<=332;j++)
            for(int i=-17;i<=17;i++) Pixel(x+i,j,28,43,76);
            int marker=raised ? y+40 : y+176;
            for(int j=0;j<32;j++)
            for(int i=0;i<28;i++) Pixel(x+72+i,marker+j,221,104,58);
        }
        bool Sample(long time,bool missing)
        {
            var hud=reading with {SampledAt=time};
            if(missing)
            {
                hud=hud with {BossName=null,Percent=null};
                fight.Interrupt(keepPetak:true);
            }
            var pose=scan.Read(frame,w,area,hud,true);
            fight.Petak.RecordScan(scan);
            return fight.Petak.Observe(pose,time,time+70,true);
        }
        Draw(false);
        Check(!Sample(500,false) && !Sample(700,false),"resting axe");
        Draw(true);
        Check(!Sample(900,false) && Sample(1100,true),"confirmed pose across missing HUD frame");
        Check(fight.Petak.Fired && fight.Petak.Bodies==4 && fight.Petak.Names==4,"practice trace");
        Check(!Sample(1400,false),"only one practice cue");
        var missing=reading with {Percent=null,BossName=null,SampledAt=2300};
        Check(scan.Read(frame,w,area,missing,true)==null && !scan.HasBar,"expired OCR grace");
        scan.Read(frame,w,area,reading with {SampledAt=2400},true);
        scan.Enabled=false;
        scan.Enabled=true;
        Check(scan.Read(frame,w,area,missing with {SampledAt=2600},true)==null,"no grace after disable");
    }

    private static Row[] ReadRows()
    {
        using var file=typeof(PetakChecks).Assembly.GetManifestResourceStream("PetakFeatures.tsv")!;
        using var reader=new StreamReader(file);
        return reader.ReadToEnd().Split('\n',StringSplitOptions.RemoveEmptyEntries)
            .Select(line=>line.Split('\t')).Select(p=>new Row(int.Parse(p[0]),int.Parse(p[1]),
                int.Parse(p[2]),Convert.FromBase64String(p[3]),int.Parse(p[4]),int.Parse(p[5]),int.Parse(p[6]))).ToArray();
    }

    private static int? Replay(Row[] rows,Func<byte[],double> score)
    {
        var gate=new PetakWindow();
        gate.Confirm(85,rows[0].Ms);
        foreach(var row in rows)
        {
            var pose=PetakPose.From(score(row.Features),row.X,row.Y,row.Height,row.Features);
            if(gate.Observe(pose,row.Ms,row.Ms+50,true)) return row.Ms;
        }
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
