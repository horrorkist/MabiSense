namespace GameOverlayCapture.Services;

// One search window and at most one dodge cue per confirmed sword/spear phase.
// Keep the consumed phase on the encounter so reconnecting capture cannot
// reinterpret a lingering message as a new start.
internal sealed class GlennWindow
{
    private const int SearchMs=20000;
    private const int FlightStartMs=4700;
    // Approximate fade-in to readable strokes plus half a capture interval.
    private const int DetectionLagMs=150+BossSampling.IntervalMs/2;
    private int phase;
    private long opened,searchFrom,deadline;
    private bool consumed;
    internal long? Due {get; private set;}

    internal void Cancel()
    {
        Due=null;
        searchFrom=long.MaxValue;
    }

    internal bool Update(decimal? confirmed,long now,bool visible)
    {
        int next=confirmed switch
        {
            >=65m and <=70.1m => 70,
            >=25m and <=30.1m => 30,
            _ => 0
        };
        if(next!=phase)
        {
            Cancel();
            phase=next;
            opened=now;
            consumed=false;
        }
        if(!visible || phase==0)
        {
            Cancel();
            return false;
        }
        if(consumed || now-opened>=SearchMs) return false;
        if(searchFrom==long.MaxValue) searchFrom=now;
        return true;
    }

    internal bool Schedule(long sampledAt,long now,int leadMs)
    {
        if(phase==0 || consumed || sampledAt<searchFrom || sampledAt>now ||
            now-opened>=SearchMs || now-sampledAt>1200) return false;
        deadline=sampledAt+FlightStartMs-DetectionLagMs;
        Due=deadline-System.Math.Clamp(leadMs,500,2000);
        consumed=true;
        return true;
    }

    internal bool Take(long now,bool visible)
    {
        if(Due is not long due) return false;
        if(!visible || now>=deadline || now-due>300) { Cancel(); return false; }
        if(now<due) return false;
        Due=null;
        return true;
    }
}
