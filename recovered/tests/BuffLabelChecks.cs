using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

internal static class BuffLabelChecks
{
    internal static void Run()
    {
        static void Require(bool ok,string name)
        {
            if(!ok) throw new Exception(name);
            Console.WriteLine("PASS "+name);
        }
        string[] names=["공격력증가","급소관통","펫공격력강화"];
        Require(BuffLabelReader.Identify(" 공격력 증가 ",names)==names[0] &&
            BuffLabelReader.Identify("급소관통",names)==names[1] &&
            BuffLabelReader.Identify("급소",names)==null &&
            BuffLabelReader.Identify("공격력증가",["공격력증각","공격력증강"])==null,
            "compact labels, no partial or ambiguous matching");
        const int w=336,h=108,stride=352;
        var client=new Int32Rect(6,4,w,h);
        var pixels=new byte[stride*(h+10)*4];
        int Offset(int x,int y)=>((client.Y+y)*stride+client.X+x)*4;
        var attack=EffectCatalog.All.Single(e=>e.Id==63).Rule with {Name="내 물공포"};
        var pierce=EffectCatalog.All.Single(e=>e.Id==476).Rule with {Timing=EffectTiming.Expiry};
        var settings=new AlertSettings();
        settings.Buffs.Enabled=true;
        settings.Buffs.Area=new(new(16,12,300,84),w,h);
        settings.Buffs.Rules=[attack,pierce];
        int calls=0;
        Task<string> Recognize(BitmapSource image,double scale,CancellationToken token)
        {
            calls++;
            return Task.FromResult(image.PixelWidth switch {24=>"급소 관통",34=>"공격력 증가",_=>"판독 불가"});
        }
        var scan=new EffectScan(settings,w,h,Recognize);
        void Clear()
        {
            Array.Fill(pixels,(byte)140);
            for(int y=12;y<96;y++) Array.Clear(pixels,Offset(16,y),300*4);
        }
        // Simulate two distinct label shapes. The real OCR engine is exercised
        // separately by the reference screenshots. The timer mask spells 30초.
        void Stamp(int top,int labelWidth,bool timer=false)
        {
            for(int y=0;y<16;y++) Array.Copy(attack.Pixels,y*64,pixels,Offset(29,top+y),64);
            for(int y=3;y<13;y++) Array.Fill(pixels,(byte)255,Offset(48,top+y),labelWidth*4);
            if(!timer) return;
            int[] digits=[0x404,0x444,0x444,0x3fc,0x190,0,0x3f8,0x404,0x404,0x404,0x3f8,0,
                0x240,0x248,0x22a,0x3aa,0x3aa,0x23a,0x248,0x240,0x200];
            for(int x=0;x<digits.Length;x++) for(int y=0;y<12;y++)
                if((digits[x]&(1<<y))!=0) pixels[Offset(274+x,top+1+y)+2]=255;
        }
        EffectSample[] Read()=>scan.Read(pixels,stride,client,new(null,"",null,"",0),default);
        Clear();
        Stamp(20,20);
        Stamp(44,30,true);
        var rows=Read();
        Require(rows[0].Present==true && rows[0].Seconds==30 && rows[1].Present==true && rows[1].Seconds==null &&
            calls==2,"second identical icon owns its timer and custom display name");
        Clear();
        Stamp(20,30);
        Stamp(44,20,true);
        rows=Read();
        Require(rows[0].Seconds==null && rows[1].Seconds==30 && calls==2,"cached labels follow row changes independently of timers");
        settings.Buffs.Rules=[attack];
        scan=new(settings,w,h,Recognize);
        Clear();
        Stamp(44,20,true);
        Require(Read().Single().Present==false,"unregistered piercing does not trigger attack");
        Clear();
        Stamp(44,0,true);
        Require(Read().Single().Present==null,"covered label cannot prove removal");
        Clear();
        Stamp(44,23,true);
        Require(Read().Single().Present==null,"unreadable same-icon label cannot trigger the timer");
    }
}
