using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Sample=GameOverlayCapture.Services.NoticeEntry<System.Windows.Controls.Viewbox>;

namespace GameOverlayCapture;

internal partial class LayoutEditorWindow
{
    private enum PreviewMode { Empty,One,Series,Maximum,Overflow }
    private PreviewMode Mode=>(PreviewMode)SampleCount.SelectedIndex;
    private readonly List<(string Group,int Index)> sequence=[];
    private readonly List<Sample> playing=[];
    private readonly Stopwatch playbackClock=new();
    private int cursor,spacing;
    private long nextArrival;

    private void StartPlayback(string key)
    {
        var groups=PreviewLanes().Where(g=>(key=="*" || key==g) && Result.Get(g).Style.Visible).ToArray();
        int Count(string group)
        {
            if(Result.Kind(group) is "combat" or "boost") return 1;
            return Mode switch
            {
                PreviewMode.One=>1,
                PreviewMode.Series=>3,
                PreviewMode.Maximum=>Result.Get(group).Limit,
                PreviewMode.Overflow=>Result.Get(group).Limit+1,
                _=>0
            };
        }
        // Interleave groups. Keep the first card alive until the last arrival
        // for ordinary stacks, even with a short display duration.
        int rounds=groups.Select(Count).DefaultIfEmpty().Max();
        int effects=0;
        for(int i=0;i<rounds;i++)
        {
            foreach(string group in groups)
            {
                if(i>=Count(group)) continue;
                if(UseLegacy && group is ("buff" or "debuff") && Mode is (PreviewMode.Maximum or PreviewMode.Overflow) &&
                   effects++>=rounds) continue;
                sequence.Add((group,i));
            }
        }
        int shortest=groups.Select(g=>Result.Get(g).Style.Duration).DefaultIfEmpty(1000).Min();
        spacing=Math.Clamp(shortest*4/5/Math.Max(1,sequence.Count),70,550);
        cursor=0;
        nextArrival=0;
        playbackClock.Restart();
        AdvancePlayback(0);
    }

    internal void AdvancePlayback(long now)
    {
        replay.Stop();
        if(playback==null) return;
        if(cursor==sequence.Count && playing.Count==0)
        {
            Render();
            return;
        }
        foreach(var expired in playing.Where(e=>now>=e.Until).ToArray()) RemoveSample(expired);
        // A delayed dispatcher tick should not start a burst of overdue animations.
        if(cursor<sequence.Count && now>=nextArrival)
        {
            var cue=sequence[cursor++];
            AddSample(cue.Group,cue.Index,now);
            nextArrival=now+spacing;
        }
        Sample.Arrange(playing,UseLegacy ? new(){Boost=Result.Get("boost")} : Result,
            client,dpi,bar,new(occupied),TargetBox,SetBounds);
        PlaybackHint.Text=$"무음  ·  {cursor}/{sequence.Count} 발생  ·  {playing.Count}개 표시";
        long next=cursor<sequence.Count ? nextArrival : long.MaxValue;
        foreach(var sample in playing) next=Math.Min(next,sample.Until);
        // Hold the empty stage briefly before restoring the editable examples.
        replay.Interval=TimeSpan.FromMilliseconds(next==long.MaxValue ? 600 : Math.Max(1,next-now));
        replay.Start();
    }

    private void AddSample(string group,int index,long now)
    {
        string lane=Result.Kind(group);
        string id=$"{group}/{index}";
        var style=UseLegacy && lane!="boost" ? null : Result.Get(group).Style;
        int priority=style?.Priority??1;
        var slot=Sample.Reserve(playing,UseLegacy?null:Result,lane,group,id,priority,RemoveSample);
        if(slot==null) return;
        var visual=Example(lane,index,style);
        visual.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        var box=new Viewbox {Child=visual,Stretch=Stretch.Fill,IsHitTestVisible=false};
        Stage.Children.Add(box);
        playing.Add(new(lane,group,id,slot.Value,now+visual.StyleSettings.Duration,box,visual.DesiredSize,priority,UseLegacy));
        visual.Play(Result.ReduceMotion);
    }

    private void RemoveSample(Sample entry)
    {
        ((Services.NoticeVisual)entry.Window.Child).Stop();
        Stage.Children.Remove(entry.Window);
        playing.Remove(entry);
    }

    private void StopPlayback()
    {
        replay.Stop();
        playbackClock.Reset();
        playback=null;
        sequence.Clear();
        foreach(var sample in playing.ToArray()) RemoveSample(sample);
    }
}
