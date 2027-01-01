using System;
using System.Linq;
using System.Windows;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

// Snapshot layer geometry on the UI thread. The capture worker never reads mutable layers.
internal sealed record SkillSlot(Layer Tile,RectData Area)
{
    internal static bool Supported(RectData r)=>r.Width is >=24 and <=192 && r.Height is >=24 and <=192
        && Math.Abs(r.Width-r.Height)<=Math.Min(r.Width,r.Height)/4;

    internal static SkillSlot[] Select(GameProfile profile,Target target) =>
        profile.Layers.Where(root=>!root.Hidden && root.Source?.Handle==target.Handle && root.Source.Pid==target.Pid)
            .SelectMany(root=>root.Tiles)
            .Where(tile=>!tile.Hidden && (tile.ReadyBorder || tile.ReadySound!=null) && Supported(tile.SourceRect))
            .Select(tile=>new SkillSlot(tile,tile.SourceRect)).ToArray();
}

internal sealed record SkillState(Layer Tile,bool Ready,bool Completed);
internal sealed record SkillFrame(SkillSlot[] Slots,SkillState[] States);

internal sealed class SkillScan
{
    private SkillSlot[] active=[];
    private SkillCooldownTracker[] trackers=[];

    internal SkillFrame? Read(SkillSlot[] slots,byte[] pixels,int stride,Int32Rect client,long now,bool foreground)
    {
        if(!foreground || slots.Length==0)
        {
            active=[];
            trackers=[];
            return null;
        }
        if(!ReferenceEquals(active,slots))
        {
            active=slots;
            trackers=slots.Select(_=>new SkillCooldownTracker()).ToArray();
        }
        var states=new SkillState[slots.Length];
        for(int i=0;i<slots.Length;i++)
        {
            var slot=slots[i];
            var r=slot.Area;
            var tracker=trackers[i];
            bool completed=false;
            if(!SkillSlot.Supported(r) || r.X<0 || r.Y<0 || r.X>client.Width-r.Width || r.Y>client.Height-r.Height)
                tracker.Reset();
            else completed=tracker.Observe(pixels,stride,new(client.X+r.X,client.Y+r.Y,r.Width,r.Height),now);
            states[i]=new(slot.Tile,tracker.IsReady,completed);
        }
        return new(slots,states);
    }
}
