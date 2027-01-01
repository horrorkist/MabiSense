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

        // Captured column masks. 공격력 and 증가 come from separate visible
        // labels, 급소 관통 from the duration bonus, and 마나실드 from a second scene.
        int[] attackLabel=[
            0x80,0xc84,0x1284,0x12e4,0x1284,0x1284,0xcbc,0x88,0x80,0x0,
            0x84,0x244,0x264,0x23c,0x25c,0x250,0x250,0x1efc,0x0,0x0,
            0xf4,0x294,0x294,0x29c,0x280,0x228,0x228,0x1efc,0x0,0x0,
            0x0,0x0,0x0,0xa0,0xca4,0x1294,0x1294,0x1294,0x129c,0xca4,
            0xa0,0x80,0x0,0x304,0x184,0xc4,0x7c,0xc,0x0,0x0,
            0x1ffc,0x40];
        int[] pierceLabel=[
            0x40,0x1f44,0x1444,0x1444,0x1444,0x1444,0x1f7c,0xf58,0x40,0x0,
            0x480,0x440,0x460,0x63c,0x71c,0x420,0x440,0x480,0x400,0x0,
            0x0,0x0,0x0,0x104,0x1d04,0x11e4,0x1104,0x117c,0x1100,0x13fc,
            0x13fc,0x40,0x0,0x100,0x1d7c,0x1554,0x1554,0x15d4,0x1554,0x1d54,
            0x900,0x100];
        int[] shieldLabel=[
            0x3fc,0x204,0x204,0x204,0x3fc,0x0,0x1ffc,0x1ffc,0x40,0x0,
            0x3fc,0x200,0x200,0x200,0x200,0x200,0x1ffc,0x1ffc,0x40,0x0,
            0x60,0x30,0x1d1c,0x1530,0x1560,0x1500,0x1500,0x177c,0x0,0x0,
            0x400,0x47c,0x444,0x444,0x444,0x444,0x444,0x444,0x400];
        var shield=EffectCatalog.All.Single(e=>e.Id==59).Rule;
        var other=EffectCatalog.All.Single(e=>e.Id==676).Rule;
        settings.Buffs.Rules=[attack,pierce,shield,other];
        scan=new(settings,w,h,(_,_,_)=>throw new Exception("native buff labels must not depend on OCR"));
        void Native(int top,EffectRule rule,int[] columns)
        {
            for(int y=0;y<16;y++) Array.Copy(rule.Pixels,y*64,pixels,Offset(29,top+y),64);
            for(int x=0;x<columns.Length;x++) for(int y=0;y<16;y++)
                if((columns[x]&(1<<y))!=0)
                    Array.Fill(pixels,(byte)(x%10 is 6 or 7 ? 165 : 255),Offset(48+x,top+y),3);
        }
        Clear();
        Stamp(44,0,true);
        Native(20,pierce,pierceLabel);
        Native(44,attack,attackLabel);
        Native(68,shield,shieldLabel);
        rows=Read();
        Require(rows[0].Present==true && rows[0].Seconds==30 && rows[1].Present==true && rows[1].Seconds==null &&
            rows[2].Present==true && rows[3].Present==false,"native Korean labels identify Mana Shield, Attack and Piercing before OCR");
        Clear();
        Native(20,pierce,pierceLabel);
        rows=Read();
        Require(rows[0].Present==false && rows[1].Present==true,"native Piercing alone never matches Attack");
        // Both active rows from the 2027-01-01 frame. Keep the blank top
        // scanlines: advancing by one pixel instead of a row loses both labels.
        Clear();
        Native(20,shield,[
            0x3fc,0x204,0x204,0x204,0x3fc,0x0,0x1ffc,0x1ffc,0x40,0x0,
            0x3fc,0x200,0x200,0x200,0x200,0x200,0x1ffc,0x1ffc,0x40,0x0,
            0x40,0x20,0x1d1c,0x1530,0x1560,0x1500,0x1500,0x177c,0x0,0x0,
            0x400,0x47c,0x444,0x444,0x444,0x444,0x444,0x444,0x400]);
        Native(68,pierce,[
            0x40,0x1f44,0x1444,0x1444,0x1444,0x1444,0x1f7c,0x48,0x40,0x0,
            0x480,0x440,0x460,0x438,0x71c,0x420,0x440,0x480,0x400,0x0,
            0x0,0x0,0x0,0x104,0x1d04,0x11e4,0x1104,0x117c,0x1100,0x11fc,
            0x13fc,0x40,0x0,0x100,0x97c,0x1554,0x1554,0x15d4,0x1554,0x1d54,
            0x100,0x100]);
        rows=Read();
        Require(rows[0].Present==false && rows[1].Present==true &&
            rows[2].Present==true && rows[3].Present==false,
            "BGRA stride and nonzero client offset preserve the Mana Shield and Piercing rows together");
        Require(BuffGlyphs.Identify(new string(attackLabel.Take(42).Select(v=>(char)v).ToArray()),
            ["공격력 증가","급소 관통"])==null,"truncated attack text is not piercing despite equal width");
    }
}
