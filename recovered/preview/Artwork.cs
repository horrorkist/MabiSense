using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CapturePreview;

static class Artwork
{
    static Color C(string s)=>(Color)ColorConverter.ConvertFromString(s);
    static SolidColorBrush B(string s)=>new(C(s));
    static LinearGradientBrush Fade(string a,string b)=>new(C(a),C(b),new Point(0,0),new Point(.15,1));
    static void Text(DrawingContext d,string text,double x,double y,double size,string color)
    {
        var ft=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI Semibold"),size,B(color),1);
        d.DrawText(ft,new(x,y));
    }
    public static BitmapSource Draw(int w,int h,Action<DrawingContext> paint)
    {
        var v=new DrawingVisual();
        using(var dc=v.RenderOpen()) paint(dc);
        var b=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        b.Render(v); b.Freeze();
        return b;
    }

    // Keep the opening between the two wings legible at notification-area sizes.
    public static BitmapSource Logo(int size)=>Draw(size,size,d=>
    {
        d.PushTransform(new ScaleTransform(size/64d,size/64d));
        bool small=size<=24;
        d.DrawRoundedRectangle(Fade("#183C52","#09162E"),
            new Pen(Fade("#427582","#162B46"),1),new(1,1,62,62),15,15);
        var wings=new LinearGradientBrush(C("#97FFE5"),C("#21CFBD"),new Point(.1,0),new Point(.8,1));
        var arc=Fade("#54EDCF","#2AADE8");
        var left=Geometry.Parse(small
            ? "M6,37 L10,16 Q11,12 15,14 L32,24 L32,31 L17,23 L13,40 Z"
            : "M7,36 L11,15 Q11.6,11.8 14.6,13.5 L32,22.5 L32,29.7 L17,22.7 L12.8,40.9 Z");
        d.DrawGeometry(wings,null,left);
        d.PushTransform(new ScaleTransform(-1,1,32,32));
        d.DrawGeometry(wings,null,left);
        d.Pop();
        // The lower eyelid doubles as the base of the crest.
        d.DrawGeometry(arc,null,Geometry.Parse(small
            ? "M6,37 Q32,56 58,37 Q32,67 6,37Z"
            : "M7,35.7 Q32,56.5 57,35.7 C50,46 40,52 32,52 C24,52 14,46 7,36Z"));
        d.DrawGeometry(B("#F3FFFD"),null,Geometry.Parse(small
            ? "M32,26 L35.5,32.5 L43,35.5 L35.5,38.5 L32,45 L28.5,38.5 L21,35.5 L28.5,32.5Z"
            : "M32,24.5 C33.9,32.6 35,33.8 42.6,35.6 C35.3,37.4 33.8,38.8 32,44.4 C30.2,38.8 28.7,37.4 21.4,35.6 C29,33.8 30.1,32.6 32,24.5Z"));
        d.Pop();
    });

    public static byte[] Png(BitmapSource image)
    {
        using var stream=new MemoryStream();
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(image)); enc.Save(stream);
        return stream.ToArray();
    }

    public static void WriteIcons()
    {
        int[] sizes=[16,20,24,32,40,48,64,96,128,256];
        var data=sizes.Select(s=>Png(Logo(s))).ToArray();
        using(var writer=new BinaryWriter(File.Create("MabiSense.ico")))
        {
            writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length);
            int offset=6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++)
            {
                writer.Write((byte)sizes[i]);writer.Write((byte)sizes[i]);writer.Write((ushort)0);
                writer.Write((ushort)1);writer.Write((ushort)32);
                writer.Write(data[i].Length);writer.Write(offset);
                offset+=data[i].Length;
            }
            foreach(var bytes in data) writer.Write(bytes);
        }
        File.WriteAllBytes("MabiSense.png",Png(Logo(512)));
        var sheet=Draw(680,238,d=>
        {
            d.DrawRectangle(B("#EEF3F7"),null,new(0,0,680,238));
            d.DrawImage(Logo(192),new(26,23,192,192));
            d.DrawRoundedRectangle(B("#12263D"),null,new(246,24,408,88),14,14);
            d.DrawImage(Logo(52),new(268,42,52,52));
            Text(d,"MabiSense",336,45,32,"#ECFFFA");
            d.DrawRoundedRectangle(B("#FFFFFF"),null,new(246,124,408,90),14,14);
            int x=268;
            foreach(int n in new[]{16,20,24,32,40,48,64})
            {
                d.DrawImage(Logo(n),new(x,169-n/2,n,n));
                x+=n+20;
            }
        });
        File.WriteAllBytes("icons.png",Png(sheet));
    }

    public static BitmapSource Sample()=>Draw(1024,680,d=>
    {
        var rand=new Random(77);
        d.DrawRectangle(Fade("#101A3A","#7585A6"),null,new(0,0,1024,680));
        d.DrawRectangle(new RadialGradientBrush(C("#FFA9C6"),C("#00182137")) { Center=new(.75,.58),GradientOrigin=new(.75,.58),RadiusX=.65,RadiusY=.32 },null,new(0,0,1024,680));
        for(int i=0;i<260;i++)
        {
            double radius=rand.NextDouble()*1.5;
            d.DrawEllipse(B("#AAE0F4FF"),null,new(rand.Next(1024),rand.Next(348)),radius,radius);
        }
        d.DrawEllipse(new RadialGradientBrush(C("#AAFFF6DA"),C("#00FFDD99")),null,new(732,216),174,174);
        d.DrawEllipse(Fade("#FFFCEC","#FFCCB9"),null,new(732,216),65,65);
        string[] ranges=["#596084","#3A466A","#243553","#172B43","#102136"];
        for(int k=0;k<5;k++)
        {
            var mountain=new StreamGeometry();
            using(var g=mountain.Open())
            {
                g.BeginFigure(new(-5,680),true,true);
                for(int x=-5;x<=1040;x+=11)
                {
                    double y=272+k*50+Math.Sin(x*.013+2*k)*47+Math.Sin(x*.046+k)*13+rand.Next(20);
                    g.LineTo(new(x,y),true,false);
                }
                g.LineTo(new(1040,680),true,false);
            }
            d.DrawGeometry(B(ranges[k]),null,mountain);
        }
        for(int i=0;i<115;i++)
        {
            int x=rand.Next(1024),y=530+rand.Next(65);
            double h=rand.Next(34,125)+Math.Abs(x-512)*.22;
            d.PushTransform(new TranslateTransform(x,y));
            d.PushTransform(new ScaleTransform(h/100,h/100));
            d.DrawGeometry(B("#0B1C2E"),null,Geometry.Parse("M0 -100 L-11 -57 -6 -60 -17 -32 -10 -36 -24 0 24 0 10 -36 17 -32 6 -60 11 -57Z"));
            d.Pop();d.Pop();
        }
        d.DrawRectangle(Fade("#00091425","#081729"),null,new(0,422,1024,258));
        // Original mock HUD with two bars and six framed skill glyphs.
        Text(d,"LV. 42     Aster",54,38,19,"#FFFFFF");
        for(int i=0;i<2;i++)
        {
            int y=74+34*i;
            d.DrawRectangle(B("#DDDAE4"),null,new(54,y,276,26));
            d.DrawRectangle(B("#0C1426"),null,new(56,y+2,272,22));
            d.DrawRectangle(i==0?Fade("#FA9A89","#BB4068"):Fade("#75D7FD","#3366BE"),null,new(58,y+4,i==0?211:148,18));
            Text(d,i==0?"1 244 / 1 580":"620 / 1 120",159,y+3,13,"#FFFFFF");
        }
        string[] paths=[
            "M34 7 Q39 24 47 28 Q49 18 47 14 Q69 40 53 56 Q37 70 19 55 Q6 42 27 23 L26 37 Q39 28 34 7",
            "M36 6 L59 16 L56 41 Q52 55 36 64 Q20 55 16 41 L13 16Z M36 15 L22 22 L25 40 L36 54Z",
            "M39 4 L15 41 H31 L26 67 L58 28 H40 L51 4Z",
            "M36 4 L44 27 L65 36 L44 44 L36 67 L28 44 L6 36 L28 27Z",
            "M10 42 Q12 13 62 10 Q55 60 26 57 L52 21 L16 61 L11 59 L21 46Z",
            "M36 5 L57 25 L36 66 L15 25Z M36 15 L25 26 L36 48 L47 26Z"];
        string[] colors=["#FF9C67","#69DAFF","#FFD775","#BC97FF","#63EDCB","#8CB8FF"];
        for(int i=0;i<6;i++)
        {
            int x=266+84*i;
            d.PushTransform(new TranslateTransform(x,528));
            d.DrawRectangle(B("#CFD9F2"),null,new(0,0,72,72));
            d.DrawRectangle(B("#091732"),null,new(2,2,68,68));
            d.DrawRectangle(new RadialGradientBrush(C(colors[i]),C("#14203B")) { RadiusX=.61,RadiusY=.61 },null,new(4,4,64,64));
            d.DrawGeometry(Fade("#FFFFFF",colors[i]),new Pen(B("#BB1A2346"),1.5),Geometry.Parse(paths[i]));
            Text(d,(i+1).ToString(),31,85,16,"#C6D5F0");
            d.Pop();
        }
    });
}
