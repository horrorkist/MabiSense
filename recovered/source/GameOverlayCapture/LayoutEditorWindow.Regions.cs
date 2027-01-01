using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

internal partial class LayoutEditorWindow
{
    // These are read-only guides in game-client pixels. They must never
    // participate in drag selection or replace the saved recognition boxes.
    private void DrawRegions()
    {
        RegionHint.Visibility=Visibility.Collapsed;
        if(ShowRegions.IsChecked!=true) return;
        var settings=profile.Alerts;
        var hints=new List<string>();
        bool estimated=false;
        bool Changed(int width,int height)=>width!=client.Width || height!=client.Height;

        RectData Project(RectData box,int width,int height,bool onBar)
        {
            int x=client.X+box.X,y=client.Y+box.Y;
            if(Changed(width,height))
            {
                estimated=true;
                if(onBar && bar!=null && settings.CurrentHealth is {NameArea:{} name} hp)
                {
                    x=bar.X+box.X-name.X;
                    y=bar.Y+box.Y-Math.Min(name.Y,hp.Area.Y);
                }
                else
                {
                    // Keep the dimensions of fixed-size UI panels. Only their
                    // relative centres can be estimated after a resize.
                    x=client.X+(int)Math.Round((box.X+box.Width*.5)*client.Width/width-box.Width*.5);
                    y=client.Y+(int)Math.Round((box.Y+box.Height*.5)*client.Height/height-box.Height*.5);
                }
            }
            return DisplayGeometry.Clamp(new(x,y,Math.Min(client.Width,box.Width),Math.Min(client.Height,box.Height)),client);
        }

        if(settings.CurrentHealth is {Area:{} hp,ClientWidth:>0,ClientHeight:>0} health)
        {
            bool moved=Changed(health.ClientWidth,health.ClientHeight);
            if(health.NameArea is {} name)
                Guide("보스 이름",Project(name,health.ClientWidth,health.ClientHeight,true),Brushes.LightSkyBlue,moved,true);
            Guide("보스 체력",Project(hp,health.ClientWidth,health.ClientHeight,true),Brushes.Gold,moved,true,true);
        }
        else hints.Add("보스 체력 자동 탐색");
        if(settings.CurrentBuffs is {Valid:true} buffs)
            Guide("내 버프",Project(buffs.Box,buffs.Width,buffs.Height,false),Brushes.Aquamarine,Changed(buffs.Width,buffs.Height));
        else hints.Add("버프 목록 자동 탐색");
        if(settings.Party.Enabled && (settings.Live?.Party??settings.Party.Area) is {Valid:true} party)
        {
            if(party.Box.X+party.Box.Width<=client.Width && party.Box.Y+party.Box.Height<=client.Height)
                Guide("파티원 버프",party.Box with {X=client.X+party.Box.X,Y=client.Y+party.Box.Y},Brushes.PeachPuff,false);
            else hints.Add("파티원 목록 자동 탐색");
        }
        if(settings.DebuffArea is {Valid:true} debuffs)
            Guide("보스 디버프",Project(debuffs.Box,debuffs.Width,debuffs.Height,settings.Debuffs.Area==null),
                Brushes.Plum,Changed(debuffs.Width,debuffs.Height));
        else hints.Add("디버프 자동 탐색");

        if(Services.TuairimGauge.Region(settings.CurrentGauge,client.Width,client.Height) is {} gauge)
            // The scan rectangle is already resized in client pixels. Guide takes screen pixels.
            Guide("투아림",gauge with {X=client.X+gauge.X,Y=client.Y+gauge.Y},Brushes.Orchid,false);
        else hints.Add("투아림 자동 탐색");
        if(estimated) hints.Add("점선은 이전 위치이며 새 영역을 자동으로 찾습니다.");
        RegionHint.Text=string.Join("  ·  ",hints);
        if(hints.Count>0)RegionHint.Visibility=Visibility.Visible;
    }

    private void Guide(string title,RectData rect,Brush color,bool estimated,bool below=false,bool right=false)
    {
        if(rect.Width<=0 || rect.Height<=0)return;
        var outline=new Rectangle{Stroke=color,StrokeThickness=Math.Max(1,Math.Round(1.5*dpi)),
            SnapsToDevicePixels=true,Tag=title};
        if(estimated)outline.StrokeDashArray=new DoubleCollection{4,3};
        Panel.SetZIndex(outline,3);
        Put(outline,rect);

        var label=new Border
        {
            Background=new SolidColorBrush(Color.FromArgb(235,16,26,36)),CornerRadius=new(4*dpi),
            Padding=new(7*dpi,2*dpi,7*dpi,3*dpi),
            Child=new TextBlock{Text=title+(estimated?" · 예상":""),FontSize=12*dpi,Foreground=color,
                FontWeight=FontWeights.SemiBold}
        };
        label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        int w=(int)Math.Ceiling(label.DesiredSize.Width),h=(int)Math.Ceiling(label.DesiredSize.Height);
        int gap=(int)Math.Ceiling(2*dpi);
        int top=rect.Y-gap-h,bottom=rect.Y+rect.Height+gap;
        int y=below ? (bottom+h<=client.Y+client.Height?bottom:top) : (top>=client.Y?top:bottom);
        Panel.SetZIndex(label,4);
        Put(label,DisplayGeometry.Clamp(new(right?rect.X+rect.Width-w:rect.X,y,w,h),client));
    }
}
