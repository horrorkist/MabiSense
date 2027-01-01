using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

// Live windows and editor samples use the same eviction and reflow rules.
internal sealed record NoticeEntry<T>(string Lane,string Group,string Key,int Slot,long Until,T Window,Size Size,
    int Priority,bool LegacyCard,bool Demo=false)
{
    internal static int? Reserve(List<NoticeEntry<T>> active,DisplaySettings? display,string lane,string group,
        string key,int priority,Action<NoticeEntry<T>> release)
    {
        bool legacy=display is not {Items.Count:>0};
        var previous=active.FirstOrDefault(e=>e.Lane==lane && e.Key==key);
        int? slot=previous?.Slot;
        if(previous!=null) release(previous);

        int limit=lane is "combat" or "boost" ? 1 : legacy ? 3 : display!.Get(group).Limit;
        var peers=active.Where(e=>e.Group==group || (lane=="combat" && e.Lane=="combat") ||
            (legacy && lane is ("buff" or "debuff") && e.Lane is ("buff" or "debuff"))).ToList();
        while(peers.Count>=limit)
        {
            // Stable order makes the oldest member of the lowest priority the victim.
            var victim=peers.MinBy(e=>e.Priority)!;
            if(lane!="combat" && priority<victim.Priority) return null;
            slot??=victim.Slot;
            peers.Remove(victim);
            release(victim);
        }
        return slot??Enumerable.Range(0,peers.Count+1).First(i=>!peers.Any(e=>e.Slot==i));
    }

    internal static void Arrange(List<NoticeEntry<T>> active,DisplaySettings? display,RectData client,double dpi,
        RectData? boss,List<RectData> occupied,Func<string,RectData> target,Action<T,RectData> place)
    {
        void ArrangeBoost()
        {
            var entry=active.FirstOrDefault(e=>e.Lane=="boost");
            if(entry==null) return;
            var item=(display??new()).Get("boost");
            if(item.Place.Target=="boss" && boss==null) item=item with {Place=NoticeLayout.Fallback};
            var r=NoticeLayout.Stack(item,client,target(item.Place.Target),[entry.Size],dpi,occupied)[0];
            place(entry.Window,r);
            occupied.Add(r);
        }
        if(display is not {Items.Count:>0})
        {
            int w=CoordinateService.Pixels(460,dpi),h=CoordinateService.Pixels(122,dpi);
            // Preserve the original shared slots even when a single rule has a custom style.
            foreach(var e in active.Where(e=>e.Lane!="boost").OrderByDescending(e=>e.LegacyCard))
            {
                int y=client.Height/7;
                if(e.Lane!="combat") y=Math.Min(Math.Max(0,client.Height-h),y+(e.Slot+1)*(h+8));
                var bounds=new RectData(client.X+(client.Width-w)/2,client.Y+y,w,h);
                if(!e.LegacyCard)
                    bounds=NoticeLayout.Stack(new(){Place=new(Y:0)},client,bounds,[e.Size],dpi,occupied)[0];
                occupied.Add(bounds);
                place(e.Window,bounds);
            }
            ArrangeBoost();
            return;
        }
        foreach(string lane in display.Lanes())
        {
            var entries=active.Where(e=>e.Group==lane).OrderBy(e=>e.Slot).ToArray();
            if(entries.Length==0) continue;
            var item=display.Get(lane);
            if(item.Place.Target=="boss" && boss==null) item=item with {Place=NoticeLayout.Fallback};
            var bounds=NoticeLayout.Stack(item,client,target(item.Place.Target),entries.Select(e=>e.Size).ToArray(),dpi,occupied);
            for(int i=0;i<bounds.Length;i++)
            {
                place(entries[i].Window,bounds[i]);
                occupied.Add(bounds[i]);
            }
        }
        ArrangeBoost();
    }
}
