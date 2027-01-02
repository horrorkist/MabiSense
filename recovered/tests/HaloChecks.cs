using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

internal static class HaloChecks
{
    private static void Check(bool ok,string message)
    {
        if(!ok) throw new InvalidOperationException("Halo: "+message);
    }

    internal static void Run()
    {
        var timer=new HaloClock();
        Check(timer.Observe(900,0)==null,"first observation");
        Check(timer.Observe(900,200)==new HaloPrediction(893,7,false),"pull");
        Check(timer.Observe(898,2000)==new HaloPrediction(893,5,true),"advance warning");
        Check(timer.Observe(898,2200)==new HaloPrediction(893,5,false),"no repeat");
        Check(timer.Observe(825,2400)==null,"misread");
        Check(timer.Observe(897,2600)==new HaloPrediction(893,4,false),"recover");
        Check(timer.Observe(895,4600)==new HaloPrediction(893,2,false),"same window");
        Check(timer.Observe(893,6900)==new HaloPrediction(893,0,false),"at halo");
        Check(timer.Observe(892,7900)==new HaloPrediction(830,62,false),"next halo");
        Check(timer.Observe(824,75000)==null &&
            timer.Observe(824,75200)==new HaloPrediction(767,57,false),"13:44 sample");
        Check(timer.Observe(898,76000)==null &&
            timer.Observe(898,76200)==new HaloPrediction(893,5,true),"restart");
        for(int i=0;i<15;i++)
        {
            var t=new HaloClock();
            int target=893-i*63;
            t.Observe(target+3,0);
            Check(t.Observe(target+3,200)==new HaloPrediction(target,3,true),"slot "+i);
        }
        var tail=new HaloClock();
        tail.Observe(11,0);
        Check(tail.Observe(11,200)==new HaloPrediction(11,0,false) &&
            tail.Observe(10,1000)==null && tail.Observe(10,1200)==null,"last halo");
        Check(tail.Observe(901,1400)==null && tail.Observe(-1,1600)==null,"invalid clock");
        CheckClock(1);
        CheckClock(2);
        CheckLayout();
        Console.WriteLine("PASS halo clock, schedule, restart and warnings");
    }

    private static void CheckLayout()
    {
        var profile=new GameProfile();
        profile.Alerts.HaloPanelEnabled=false;
        var draft=DisplaySettings.Draft(profile);
        var item=draft.Get("halo");
        var client=new RectData(100,70,1920,1080);
        var clock=HaloWindow.Clock(client,195);
        Check(item.Place.Target=="clock" &&
            HaloWindow.Bounds(item,client,clock,1)==new RectData(959,273,202,36),"default clock attachment");
        var custom=item with {Place=new("client",Pin.TopLeft,Pin.TopLeft,20,45),Locked=true,
            Style=item.Style with {Scale=150,Opacity=60}};
        draft.Items["halo"]=custom;
        draft.ApplyTo(profile,true);
        var copy=ProfileService.Copy(profile);
        ProfileService.Validate(copy);
        Check(copy.Display is {Items.Count:0} && DisplaySettings.Draft(copy).Get("halo")==custom &&
            HaloWindow.Bounds(custom,client,client,1)==new RectData(120,115,303,54),"legacy layout round trip");
        var view=HaloWindow.Panel(custom,new(767,4,true));
        Check(view.Background is SolidColorBrush {Color.A:153} && view.BorderBrush==Brushes.Gold,"panel opacity and imminent state");

        InterfacePalette.Find(InterfacePalette.DefaultHex).Apply(Application.Current.Resources);
        var editor=new LayoutEditorWindow(copy,0,"halo"){ShowActivated=false,ShowInTaskbar=false,Opacity=0};
        try
        {
            editor.Show();
            editor.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            var sample=editor.Stage.Children.OfType<Viewbox>().Single(b=>Equals(b.Tag,"halo"));
            Check(editor.Targets.SelectedItem?.ToString()=="헤일로 패널" && !editor.PlayOne.IsEnabled &&
                sample.Width>0 && editor.Result.Get("halo")==custom,"persistent editor sample even when disabled");
        }
        finally { editor.Close(); }
        Console.WriteLine("PASS halo editor, clock anchor, profile placement and scale");
    }

    // Approximate the supplied 13:44 display with monochrome blocks in an offset client.
    private static void CheckClock(int scale)
    {
        var client=new Int32Rect(11,8,800,540);
        const int stride=840;
        byte[] frame=new byte[stride*570*4];
        int cx=client.X+client.Width/2+7*scale,top=client.Y+96;
        void White(int x,int y)
        {
            for(int j=0;j<scale;j++)
            for(int k=0;k<scale;k++)
                Array.Fill(frame,(byte)255,4*((top+y*scale+j)*stride+cx+x*scale+k),4);
        }
        void Draw(int offset,int[] rows)
        {
            for(int y=0;y<26;y++)
            for(int x=0;x<20;x++)
                if((rows[y/2]&(1<<(x/2)))!=0) White(offset+x,y);
        }
        int[] four=[192,224,224,240,208,200,204,196,1022,1023,192,192,192];
        Draw(-47,[96,112,120,96,96,96,96,96,96,96,96,96,96]);
        Draw(-26,[124,252,384,384,384,120,120,192,384,384,384,236,124]);
        Draw(6,four);
        Draw(27,four);
        Check(RaidClock.Read(frame,stride,client)==null,"missing colon");
        foreach(int dy in new[]{4,20})
        for(int y=-2;y<=2;y++)
        for(int x=-2;x<=2;x++)
            if(Math.Abs(x)+Math.Abs(y)<=2) White(x,dy+y);
        Check(RaidClock.Read(frame,stride,client)==new RaidTime(824,96+26*scale),"read 13:44 at x"+scale);
        Array.Clear(frame);
        Check(RaidClock.Read(frame,stride,client)==null,"covered clock");
    }
}
