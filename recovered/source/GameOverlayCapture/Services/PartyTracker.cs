using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace GameOverlayCapture.Services;

// Blink evidence belongs to a single effect and player. Never count a whole
// missing row, a skipped frame sequence or a different song as an off pulse.
internal sealed class PartyTracker
{
    private sealed class Pulse
    {
        private const int HoldMs=1500,DoubleBlinkMs=3200,RefreshedMs=4500;
        private long? lastSeen,firstBlink;
        private bool interrupted;
        private bool wasDim;
        private long? brightSince;
        internal bool Expiring {get;private set;}
        internal bool Active=>lastSeen.HasValue;
        internal void Break()
        {
            interrupted=false;
            wasDim=false;
            firstBlink=null;
            brightSince=null;
        }
        internal bool Observe(bool visible,bool dim,long now)
        {
            if(!visible)
            {
                if(lastSeen is not long previous) return false;
                if(now-previous>HoldMs)
                {
                    lastSeen=null;
                    Expiring=false;
                    Break();
                }
                else interrupted=true;
                return false;
            }
            bool blink=(interrupted || wasDim && !dim) && lastSeen.HasValue && now-lastSeen.Value<=HoldMs;
            if(interrupted || wasDim!=dim || brightSince==null) brightSince=now;
            wasDim=dim;
            interrupted=false;
            lastSeen=now;
            if(!blink)
            {
                if(now-brightSince>=RefreshedMs) Expiring=false;
                return false;
            }
            if(!Expiring && firstBlink is long earlier && now-earlier<=DoubleBlinkMs)
            {
                Expiring=true;
                firstBlink=null;
                return true;
            }
            firstBlink=now;
            return false;
        }
    }

    // Loss of a required music slot is distinct from expiration. A slot
    // already warned by a blink stays silent until refreshed or replaced.
    private sealed class Required
    {
        private long? absentSince;
        private bool suppress;
        internal bool Missing {get;private set;}
        internal void Break()=>absentSince=null;
        internal void Rearm()
        {
            absentSince=null;
            Missing=suppress=false;
        }
        internal bool Observe(bool active,bool expiring,long now)
        {
            if(active)
            {
                absentSince=null;
                Missing=false;
                suppress=expiring;
                return false;
            }
            absentSince??=now;
            if(Missing || now-absentSince<1500) return false;
            Missing=true;
            return !suppress;
        }
    }

    private sealed class Member(PartySample sample)
    {
        internal PartySample Row=sample;
        internal long Last;
        internal readonly Dictionary<int,Pulse> Effects=[];
        internal readonly Required Song=new(),March=new();
    }
    private readonly Dictionary<int,Member> members=[];
    private long? last;
    internal PartySample[] Rows {get;private set;}=[];
    internal void RecheckMusic(bool song,bool march,bool includeSelf)
    {
        foreach(var member in members.Values)
        {
            bool self=includeSelf && member.Row.IsSelf;
            if(song || self) member.Song.Rearm();
            if(march || self) member.March.Rearm();
        }
    }

    internal void Reset()
    {
        members.Clear();
        last=null;
        Rows=[];
    }

    internal PartyAlert[] Observe(PartySample[] samples,long nowMs)
    {
        if(last is long prior && nowMs<=prior) return [];
        last=nowMs;
        var alerts=new List<PartyAlert>();
        foreach(var (id,member) in members)
            if(!samples.Any(s=>s.Row==id) || nowMs-member.Last>BossSampling.MaxGapMs)
            {
                member.Song.Break();
                member.March.Break();
                foreach(var pulse in member.Effects.Values) pulse.Break();
            }
        foreach(var sample in samples)
        {
            if(!members.TryGetValue(sample.Row,out var member) || member.Row.Life!=sample.Life || member.Row.IsSelf!=sample.IsSelf ||
                BitOperations.PopCount(member.Row.NameBits^sample.NameBits)>6)
                members[sample.Row]=member=new(sample);
            member.Last=nowMs;
            if(sample.Life!=PartyLife.Alive)
            {
                member.Row=sample with { MusicId=null, March=false, SupportIds=[], MusicIds=[], DimIds=[], ExpiringIds=[], MissingIds=[] };
                continue;
            }
            // Vivace and Battlefield occupy a single logical slot. Keep the
            // existing song while both appear during a switch.
            int? song=sample.MusicId;
            if(member.Row.MusicId is int previous && sample.MusicIds.Contains(previous)) song=previous;
            if(song!=null && member.Row.MusicId is int old && song!=old) member.Effects.Remove(old);
            void Update(int id,bool visible)
            {
                if(!member.Effects.TryGetValue(id,out var pulse))
                {
                    if(!visible) return;
                    member.Effects[id]=pulse=new();
                }
                if(pulse.Observe(visible,visible && sample.DimIds.Contains(id),nowMs))
                    alerts.Add(new(sample.Row,id,sample.IsSelf));
                if(!pulse.Active) member.Effects.Remove(id);
            }
            Update(192,song==192);
            Update(680,song==680);
            Update(193,sample.March);
            foreach(int support in PartyScan.SupportIds) Update(support,sample.SupportIds.Contains(support));
            bool Active(int id)=>member.Effects.ContainsKey(id);
            var music=Active(192)?192:Active(680)?680:(int?)null;
            var missing=new List<int>();
            void CheckSlot(int id,Required slot,int? actual)
            {
                bool expiring=actual is int key && member.Effects[key].Expiring;
                if(slot.Observe(actual.HasValue,expiring,nowMs))
                    alerts.Add(new(sample.Row,id,sample.IsSelf,true));
                if(slot.Missing) missing.Add(id);
            }
            CheckSlot(680,member.Song,music);
            CheckSlot(193,member.March,Active(193)?193:null);
            member.Row=sample with
            {
                MusicId=music,March=Active(193),SupportIds=PartyScan.SupportIds.Where(Active).ToArray(),
                MissingIds=missing.ToArray(),
                ExpiringIds=member.Effects.Where(e=>e.Value.Expiring).Select(e=>e.Key).ToArray()
            };
        }
        Rows=members.Values.Where(m=>nowMs-m.Last<=1500).Select(m=>m.Row).OrderBy(r=>r.Row).ToArray();
        return alerts.ToArray();
    }
}
