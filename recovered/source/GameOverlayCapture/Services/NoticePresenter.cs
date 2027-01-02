using System;
using System.Collections.Generic;
using System.Linq;
using Entry=GameOverlayCapture.Services.NoticeEntry<GameOverlayCapture.BossNotice>;
using System.Windows.Threading;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;

namespace GameOverlayCapture.Services;

// One presenter per game. Audio and detection history stay in the panels even if
// this layer hides a notice, replaces a low priority event or the game is minimized.
internal sealed partial class NoticePresenter
{
    private readonly List<Entry> active=[];
    private readonly Stack<BossNotice> free=[];
    private readonly Dictionary<(string Lane,string Key),long> lastSample=[];
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(100)};
    private bool Idle=>active.Count==0 && missingRules.Length==0 && partyCount==0 && haloPrediction==null;
    private nint anchor;
    private GameProfile? profile;

    // Alert visibility is independent of the optional capture-overlay setting.
    // Read the current HWND directly: the overlay poll also accepts the settings window.
    internal Func<nint> ReadForeground {get;set;}=NativeMethods.GetForegroundWindow;
    internal bool IsForeground(nint hwnd)=>hwnd!=0 && ReadForeground()==hwnd &&
        NativeMethods.IsWindowVisible(hwnd) && !NativeMethods.IsIconic(hwnd);

    internal NoticePresenter() => timer.Tick+=(_,_)=>Refresh();

    internal void Present(GameProfile game,nint hwnd,BossStage stage,BossPattern pattern,bool demo,
        long? sampledAt=null,string? bossName=null) =>
        Show(game,hwnd,"combat",DisplaySettings.RuleKey(stage,pattern),demo,sampledAt,
            style=>NoticeVisual.ForBoss(style,stage,pattern,demo,bossName));

    internal void PresentPetak(GameProfile game,nint hwnd,long sampledAt) =>
        Show(game,hwnd,"combat","b1/dodge",false,sampledAt,NoticeVisual.ForPetak);

    internal void PresentGlennMessage(GameProfile game,nint hwnd,long sampledAt) =>
        Show(game,hwnd,"combat","g-w2/message",false,sampledAt,NoticeVisual.ForGlennMessage);

    internal void PresentBoost(GameProfile game,nint hwnd,int percent,bool demo) =>
        Show(game,hwnd,"boost","boost",demo,null,style=>NoticeVisual.ForBoost(style!,percent,demo));

    internal void PresentEffect(GameProfile game,nint hwnd,EffectRule rule,bool debuff,bool demo,
        string? remaining=null,long? sampledAt=null) =>
        Show(game,hwnd,debuff?"debuff":"buff",rule.Id,demo,sampledAt,
            style=>NoticeVisual.ForEffect(style,rule,debuff,demo,remaining));

    internal void PresentParty(GameProfile game,nint hwnd,int id,string members,bool demo,long? sampledAt) =>
        Show(game,hwnd,"buff",$"party-{id}",demo,sampledAt,
            style=>NoticeVisual.ForParty(style,id,members,demo));

    private void Show(GameProfile game,nint hwnd,string lane,string key,bool demo,long? sampledAt,
        Func<NoticeStyle?,NoticeVisual> build)
    {
        if(!demo && !IsForeground(hwnd)) return;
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
            var identity=(lane,lane=="combat" && key is not ("g-w2/message" or "b1/dodge") ? "" : key);
            if(lastSample.TryGetValue(identity,out var last) && last>=tick) return;
            lastSample[identity]=tick;
        }
        var display=game.Display;
        bool legacy=display is not {Items.Count:>0};
        string group=display?.GroupKey(lane,key)??lane;
        var style=lane=="boost" ? (display??new()).Get("boost").Style : legacy && display?.Overrides.ContainsKey(key)!=true ? null : display?.Resolve(lane,key);
        if(style is {Visible:false}) return;
        Expire();
        int priority=style?.Priority??1;
        int? slot=Entry.Reserve(active,display,lane,group,key,priority,Release);
        if(slot==null) return;
        var window=free.TryPop(out var reusable)?reusable:new BossNotice();
        var visual=build(style);
        window.Prepare(visual);
        active.Add(new(lane,group,key,slot.Value,Environment.TickCount64+visual.StyleSettings.Duration,
            window,visual.DesiredSize,priority,style==null,demo));
        timer.Start();
        Refresh();
    }

    private void Refresh()
    {
        Expire();
        if(haloPrediction!=null && Environment.TickCount64-haloSample>1500) ClearHalo();
        if(Idle || profile==null) return;
        if(!NativeMethods.IsWindowVisible(anchor) || !DisplayGeometry.TryClient(anchor,out var client))
        {
            Stop();
            return;
        }
        bool foreground=IsForeground(anchor);
        if(!foreground)
        {
            // Drop transient alerts permanently. Keep only current HUD state
            // so missing icons and party rows can follow the next focus change.
            for(int i=active.Count-1;i>=0;i--)
                if(!active[i].Demo) Release(active[i]);
            if(missingWindow?.IsVisible==true) missingWindow.Hide();
            if(partyWindow?.IsVisible==true) partyWindow.Hide();
            ClearHalo();
            if(active.Count==0) return;
        }
        double dpi=CoordinateService.Scale(anchor);
        var occupied=new List<RectData>();
        var display=profile.Display;
        void Reserve(EffectArea? area)
        {
            if(area==null || area.Width!=client.Width || area.Height!=client.Height) return;
            occupied.Add(area.Box with {X=client.X+area.Box.X,Y=client.Y+area.Box.Y});
        }
        RectData? boss=DisplayGeometry.Boss(profile,client);
        if(foreground && missingRules.Length>0) occupied.Add(PlaceMissing(profile,client,dpi));
        if(foreground && partyCount>0) occupied.Add(PlaceParty(profile,client,dpi));
        if(foreground && haloPrediction!=null) occupied.Add(PlaceHalo(profile,client,dpi));
        if(display is {Items.Count:>0})
        {
            if(boss!=null) occupied.Add(boss);
            Reserve(profile.Alerts.DebuffArea);
            Reserve(profile.Alerts.CurrentBuffs);
            if(profile.Alerts.Party is {Enabled:true,Area:{} party} options && options.Fits(client.Width,client.Height))
                occupied.Add(party.Box with {X=client.X+party.Box.X,Y=client.Y+party.Box.Y});
        }
        if(active.Count==0) return;
        Entry.Arrange(active,display,client,dpi,boss,occupied,
            target=>DisplayGeometry.Target(target,profile,client,dpi),
            (window,bounds)=>window.Place(bounds,display?.ReduceMotion==true));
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
        if(Idle) timer.Stop();
    }

    internal void DismissBoss()=>Dismiss(true);
    internal void DismissEffects()
    {
        ClearMissing();
        ClearParty();
        Dismiss(false);
    }
    private void Dismiss(bool boss)
    {
        foreach(var e in active.Where(e=>(e.Lane=="combat")==boss).ToArray()) Release(e);
        foreach(var key in lastSample.Keys.Where(k=>(k.Lane=="combat")==boss).ToArray()) lastSample.Remove(key);
    }

    internal void Stop()
    {
        timer.Stop();
        ClearMissing();
        ClearParty();
        ClearHalo();
        haloWindow?.Close();
        haloWindow=null;
        partyWindow?.Close();
        partyWindow=null;
        missingWindow?.Close();
        missingWindow=null;
        foreach(var e in active.ToArray()) Release(e);
        while(free.TryPop(out var window)) window.Close();
        lastSample.Clear();
        profile=null;
        anchor=0;
    }
}
