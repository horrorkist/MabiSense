using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

// WPF draws only in a fixed gutter around the live DWM thumbnail.
// The picker, layout editor and in-game overlay share this renderer.
internal sealed class SkillGlow : FrameworkElement
{
    private static readonly DependencyProperty PhaseProperty=DependencyProperty.Register(
        "Phase",typeof(double),typeof(SkillGlow),new FrameworkPropertyMetadata(.125,FrameworkPropertyMetadataOptions.AffectsRender));
    private readonly ReadyStyle style;
    private readonly double edge;
    private readonly Pen outline,band,light,core;
    private readonly Brush flare;
    private readonly bool sample;
    private static readonly Geometry Bolt=Geometry.Parse("M24,6 L9,23 18,23 14,34 31,16 22,16 Z");
    private static readonly Brush Icon=new RadialGradientBrush(Color.FromRgb(69,129,185),Color.FromRgb(13,24,50));

    internal SkillGlow(ReadyStyle style,double edge,bool reduce,bool sample=false)
    {
        this.style=style;
        this.edge=edge;
        this.sample=sample;
        ClipToBounds=true;
        IsHitTestVisible=false;
        UseLayoutRounding=false;
        var color=style switch {
            ReadyStyle.March=>Color.FromRgb(0,236,255),
            ReadyStyle.Orbit=>Color.FromRgb(213,95,255),
            ReadyStyle.Corners=>Color.FromRgb(255,57,49),
            _=>Color.FromRgb(255,171,0)
        };
        Pen Stroke(Color c,double thickness)
        {
            var pen=new Pen(new SolidColorBrush(c),edge*thickness);
            pen.Freeze();
            return pen;
        }
        outline=Stroke(Color.FromArgb(235,20,12,31),1);
        band=Stroke(color,.74);
        light=Stroke(Color.FromRgb((byte)(192+color.R/4),(byte)(192+color.G/4),(byte)(192+color.B/4)),.34);
        core=Stroke(Colors.White,.22);
        flare=new RadialGradientBrush(Colors.White,Color.FromArgb(0,color.R,color.G,color.B));
        flare.Freeze();
        if(!reduce && style!=ReadyStyle.Corners)
            IsVisibleChanged+=(_,_)=>Animate(IsVisible);
    }

    private void Animate(bool play)
    {
        if(!play) { BeginAnimation(PhaseProperty,null); return; }
        double period=style switch {ReadyStyle.March=>3.6,ReadyStyle.Orbit=>4.8,_=>1.55};
        var cycle=new DoubleAnimation(0,1,TimeSpan.FromSeconds(period)){RepeatBehavior=RepeatBehavior.Forever};
        Timeline.SetDesiredFrameRate(cycle,24);
        BeginAnimation(PhaseProperty,cycle);
    }

    internal static void Add(Canvas canvas,ReadyStyle style,RectData icon,double scale,bool reduce,double opacity)
    {
        int m=CaptureLayout.Margin(Math.Min(icon.Width,icon.Height));
        var glow=new SkillGlow(style,m/scale,reduce) {
            Width=(icon.Width+2*m)/scale,Height=(icon.Height+2*m)/scale,Opacity=opacity
        };
        Canvas.SetLeft(glow,(icon.X-m)/scale);
        Canvas.SetTop(glow,(icon.Y-m)/scale);
        canvas.Children.Add(glow);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double phase=(double)GetValue(PhaseProperty);
        double w=ActualWidth,h=ActualHeight,m=edge;
        if(w<=2*m || h<=2*m) return;
        var path=new Rect(m/2,m/2,w-m,h-m);
        dc.DrawRectangle(null,outline,path);
        Point Along(double t)
        {
            double p=(t-Math.Floor(t))*4;
            return p switch {
                <1=>new(path.Left+p*path.Width,path.Top),
                <2=>new(path.Right,path.Top+(p-1)*path.Height),
                <3=>new(path.Right-(p-2)*path.Width,path.Bottom),
                _=>new(path.Left,path.Bottom-(p-3)*path.Height)
            };
        }
        // Split a moving segment at a corner instead of cutting across the icon.
        void Segment(Pen pen,double t,double length)
        {
            double next=(Math.Floor(t*4)+1)/4;
            dc.DrawLine(pen,Along(t),Along(Math.Min(t+length,next)));
            if(t+length>next) dc.DrawLine(pen,Along(next),Along(t+length));
        }
        void Star(double t,double size)
        {
            var p=Along(t);
            double r=m*size;
            dc.DrawEllipse(flare,null,p,r,r);
            dc.DrawLine(core,new(p.X-r,p.Y),new(p.X+r,p.Y));
            dc.DrawLine(core,new(p.X,p.Y-r),new(p.X,p.Y+r));
            dc.DrawEllipse(Brushes.White,null,p,r*.26,r*.26);
        }
        switch(style)
        {
            case ReadyStyle.March:
                for(int i=0;i<12;i++)
                {
                    double t=phase+i/12d;
                    Segment(band,t,.055);
                    Segment(light,t+.012,.042);
                }
                break;
            case ReadyStyle.Orbit:
                dc.PushOpacity(.65);
                dc.DrawRectangle(null,band,path);
                dc.Pop();
                for(int i=0;i<4;i++)
                {
                    double t=phase+i*.25;
                    Segment(light,t-.04,.04);
                    Star(t-.075,.45);
                    Star(t,1.55);
                }
                break;
            case ReadyStyle.Corners:
                for(int i=0;i<4;i++)
                {
                    double t=i*.25;
                    Segment(band,t-.083,.166);
                    Segment(core,t-.058,.116);
                    Segment(light,t+.11,.03);
                }
                break;
            default:
                double pulse=.5+.5*Math.Cos(phase*Math.Tau);
                dc.PushOpacity(.68+.32*pulse);
                dc.DrawRectangle(null,band,path);
                dc.Pop();
                dc.PushOpacity(.28+.72*pulse);
                dc.DrawRectangle(null,light,path);
                dc.Pop();
                for(int i=0;i<4;i++) Star(i*.25,.75+pulse*.8);
                break;
        }
        if(sample)
        {
            dc.DrawRectangle(Icon,null,new(m,m,w-2*m,h-2*m));
            dc.PushTransform(new MatrixTransform((w-2*m)/40,0,0,(h-2*m)/40,m,m));
            dc.DrawGeometry(Brushes.AliceBlue,null,Bolt);
            dc.Pop();
        }
    }
}
