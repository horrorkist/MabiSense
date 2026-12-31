using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;

namespace GameOverlayCapture.Services;

// One presenter per game. Audio and detection history stay in the panels even if
// this layer hides a notice, replaces a low priority event or the game is minimized.
internal sealed class NoticePresenter
{
    private sealed record Entry(string Lane,string Group,string Key,int Slot,long Until,BossNotice Window,Size Size,int Priority,bool LegacyCard);
    private readonly List<Entry> active=[];
    private readonly Stack<BossNotice> free=[];
    private readonly Dictionary<(string Lane,string Key),long> lastSample=[];
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(100)};
    private nint anchor;
    private GameProfile? profile;

    internal NoticePresenter() => timer.Tick+=(_,_)=>Refresh();

    internal void Present(GameProfile game,nint hwnd,BossStage stage,BossPattern pattern,bool demo,
        long? sampledAt=null,string? bossName=null) =>
        Show(game,hwnd,"combat",DisplaySettings.RuleKey(stage,pattern),demo,sampledAt,
            style=>NoticeVisual.ForBoss(style,stage,pattern,demo,bossName));

    internal void PresentEffect(GameProfile game,nint hwnd,EffectRule rule,bool debuff,bool demo,
        string? remaining=null,long? sampledAt=null) =>
        Show(game,hwnd,debuff?"debuff":"buff",rule.Id,demo,sampledAt,
            style=>NoticeVisual.ForEffect(style,rule,debuff,demo,remaining));

    private void Show(GameProfile game,nint hwnd,string lane,string key,bool demo,long? sampledAt,
        Func<NoticeStyle?,NoticeVisual> build)
    {
        if(profile!=game || anchor!=hwnd)
        {
            Stop();
            profile=game;
            anchor=hwnd;
        }
        if(!demo && sampledAt is long tick)
        {
            // The two directions of a toggle share a key. Late frames must not undo
            // a newer transition. A refreshed effect will have a new timestamp.
            var identity=(lane,lane=="combat"?"":key);
            if(lastSample.TryGetValue(identity,out var last) && last>=tick) return;
            lastSample[identity]=tick;
        }
        var display=game.Display;
        bool legacy=display is not {Items.Count:>0};
        string group=display?.GroupKey(lane,key)??lane;
        var style=legacy && display?.Overrides.ContainsKey(key)!=true ? null : display?.Resolve(lane,key);
        if(style is {Visible:false}) return;
        Expire();
        var previous=active.FirstOrDefault(e=>e.Lane==lane && e.Key==key);
        int? slot=previous?.Slot;
        if(previous!=null) Release(previous);

        int limit=lane=="combat" ? 1 : legacy ? 3 : display!.Get(group).Limit;
        var peers=active.Where(e=>e.Group==group || (lane=="combat" && e.Lane=="combat") || (legacy && lane!="combat" && e.Lane!="combat")).ToList();
        int priority=style?.Priority??1;
        while(peers.Count>=limit)
        {
            // Stable order makes the oldest member of the lowest priority the victim.
            var victim=peers.MinBy(e=>e.Priority)!;
            if(lane!="combat" && priority<victim.Priority) return;
            slot??=victim.Slot;
            peers.Remove(victim);
            Release(victim);
        }
        slot??=Enumerable.Range(0,peers.Count+1).First(i=>!peers.Any(e=>e.Slot==i));
        var window=free.TryPop(out var reusable)?reusable:new BossNotice();
        var visual=build(style);
        window.Prepare(visual);
        active.Add(new(lane,group,key,slot.Value,Environment.TickCount64+visual.StyleSettings.Duration,
            window,visual.DesiredSize,priority,style==null));
        timer.Start();
        Refresh();
    }

    private void Refresh()
    {
        Expire();
        if(active.Count==0 || profile==null) return;
        if(!NativeMethods.IsWindowVisible(anchor) || !DisplayGeometry.TryClient(anchor,out var client))
        {
            Stop();
            return;
        }
        double dpi=CoordinateService.Scale(anchor);
        var occupied=new List<RectData>();
        var display=profile.Display;
        if(display is not {Items.Count:>0})
        {
            int w=CoordinateService.Pixels(460,dpi),h=CoordinateService.Pixels(122,dpi);
            // A user can customize a single rule while retaining the original
            // three shared slots. Keep unedited cards at their exact old coordinates.
            foreach(var e in active.OrderByDescending(e=>e.LegacyCard))
            {
                int y=client.Height/7;
                if(e.Lane!="combat") y=Math.Min(Math.Max(0,client.Height-h),y+(e.Slot+1)*(h+8));
                var bounds=new RectData(client.X+(client.Width-w)/2,client.Y+y,w,h);
                if(!e.LegacyCard)
                    bounds=NoticeLayout.Stack(new(){Place=new(Y:0)},client,bounds,[e.Size],dpi,occupied)[0];
                occupied.Add(bounds);
                e.Window.Place(bounds,display?.ReduceMotion==true);
            }
            return;
        }
        void Reserve(EffectArea? area)
        {
            if(area==null || area.Width!=client.Width || area.Height!=client.Height) return;
            occupied.Add(area.Box with {X=client.X+area.Box.X,Y=client.Y+area.Box.Y});
        }
        var boss=DisplayGeometry.Boss(profile,client);
        if(boss!=null) occupied.Add(boss);
        Reserve(profile.Alerts.DebuffArea);
        Reserve(profile.Alerts.Buffs.Area);
        foreach(string lane in display.Lanes())
        {
            var entries=active.Where(e=>e.Group==lane).OrderBy(e=>e.Slot).ToArray();
            if(entries.Length==0) continue;
            var item=display.Get(lane);
            if(item.Place.Target=="boss" && boss==null) item=item with {Place=NoticeLayout.Fallback};
            var target=DisplayGeometry.Target(item.Place.Target,profile,client,dpi);
            var bounds=NoticeLayout.Stack(item,client,target,entries.Select(e=>e.Size).ToArray(),dpi,occupied);
            for(int i=0;i<bounds.Length;i++)
            {
                entries[i].Window.Place(bounds[i],display.ReduceMotion);
                occupied.Add(bounds[i]);
            }
        }
    }

    private void Expire()
    {
        long now=Environment.TickCount64;
        for(int i=active.Count-1;i>=0;i--) if(active[i].Until<=now) Release(active[i]);
    }

    private void Release(Entry e)
    {
        active.Remove(e);
        e.Window.Dismiss();
        free.Push(e.Window);
        if(active.Count==0) timer.Stop();
    }

    internal void DismissBoss()=>Dismiss(true);
    internal void DismissEffects()=>Dismiss(false);
    private void Dismiss(bool boss)
    {
        foreach(var e in active.Where(e=>(e.Lane=="combat")==boss).ToArray()) Release(e);
        foreach(var key in lastSample.Keys.Where(k=>(k.Lane=="combat")==boss).ToArray()) lastSample.Remove(key);
    }

    internal void Stop()
    {
        timer.Stop();
        foreach(var e in active.ToArray()) Release(e);
        while(free.TryPop(out var window)) window.Close();
        lastSample.Clear();
        profile=null;
        anchor=0;
    }
}
