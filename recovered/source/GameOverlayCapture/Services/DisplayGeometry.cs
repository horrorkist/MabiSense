using System;
using System.Collections.Generic;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;

namespace GameOverlayCapture.Services;

internal static class DisplayGeometry
{
    internal static bool TryClient(nint hwnd,out RectData client)
    {
        client=new();
        POINT origin=new();
        if(hwnd==0 || NativeMethods.IsIconic(hwnd) || !NativeMethods.GetClientRect(hwnd,out var size) ||
            size.Width<=0 || size.Height<=0 || !NativeMethods.ClientToScreen(hwnd,ref origin)) return false;
        client=new(origin.X,origin.Y,size.Width,size.Height);
        return true;
    }

    // Pins are row-major. Keep fractional physical pixels until the last step.
    internal static RectData Place(Placement place,RectData target,int width,int height,double dpi)
    {
        double x=target.X+(int)place.Anchor%3*target.Width*.5+place.X*dpi-(int)place.Self%3*width*.5;
        double y=target.Y+(int)place.Anchor/3*target.Height*.5+place.Y*dpi-(int)place.Self/3*height*.5;
        return new((int)Math.Round(x),(int)Math.Round(y),width,height);
    }

    internal static RectData Clamp(RectData rect,RectData client) => rect with
    {
        X=Math.Clamp(rect.X,client.X,client.X+Math.Max(0,client.Width-rect.Width)),
        Y=Math.Clamp(rect.Y,client.Y,client.Y+Math.Max(0,client.Height-rect.Height))
    };

    internal static RectData? Boss(GameProfile profile,RectData client)
    {
        if(profile.Alerts.CurrentHealth is not {NameArea:{} name,Area:{} hp,ClientWidth:>0,ClientHeight:>0} area ||
            hp.X<name.X || name.X<0 || name.Y<0 || hp.Y<0 ||
            (long)hp.X+hp.Width>area.ClientWidth || (long)hp.Y+hp.Height>area.ClientHeight) return null;
        // The bar is a fixed-size HUD element. Keep its centre and bottom offsets
        // on the closest client anchors, without ever rewriting OCR coordinates.
        int w=hp.X+hp.Width-name.X;
        int y=Math.Min(hp.Y,name.Y),h=Math.Max(hp.Y+hp.Height,name.Y+name.Height)-y;
        if(w is <=0 or >4096 || h is <=0 or >512) return null;
        static int Offset(int p,int extent,int oldSize,int newSize)
        {
            double fraction=(p+extent*.5)/oldSize;
            return p+(int)Math.Round((newSize-oldSize)*(fraction<.25 ? 0 : fraction>.75 ? 1 : .5));
        }
        return Clamp(new(client.X+Offset(name.X,w,area.ClientWidth,client.Width),
            client.Y+Offset(y,h,area.ClientHeight,client.Height),w,h),client);
    }

    internal static RectData Target(string target,GameProfile profile,RectData client,double dpi,
        IReadOnlyDictionary<string,LayoutItem>? draft=null)
    {
        if(target=="client" || target=="absolute") return client;
        var boss=Boss(profile,client);
        if(target=="boss") return boss??client;
        return CaptureLayout.Project(profile,client,dpi,boss,draft).GetValueOrDefault(target,client);
    }
}
