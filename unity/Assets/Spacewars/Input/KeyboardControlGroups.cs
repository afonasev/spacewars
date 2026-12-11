using System;
using System.Collections.Generic;
using System.Linq;

namespace Spacewars.Input
{
    public readonly struct KeyboardSelectable
    {
        public readonly int Id, Kind;
        public readonly bool Own, Building;
        public readonly double X, Z;
        public KeyboardSelectable(int id, int kind, bool own, bool building, double x, double z)
        { Id=id; Kind=kind; Own=own; Building=building; X=x; Z=z; }
    }

    // Local presentation state. Never serialized into a match or shared between seats.
    public sealed class KeyboardControlGroups
    {
        private readonly Dictionary<int,int[]> groups = new Dictionary<int,int[]>();
        private HashSet<int> observed = new HashSet<int>();
        private int lastIndex;
        private double lastTime = double.NegativeInfinity;
        public int? Active { get; private set; }
        public void Reset() { groups.Clear(); observed.Clear(); Active=null; lastIndex=0; lastTime=double.NegativeInfinity; }
        public static int[] Normalize(IEnumerable<int> ids, IReadOnlyList<KeyboardSelectable> entities)
        {
            var wanted = new HashSet<int>(ids);
            var own = entities.Where(e=>e.Own && wanted.Contains(e.Id)).OrderBy(e=>e.Id).ToArray();
            var units = own.Where(e=>!e.Building).Select(e=>e.Id).ToArray();
            return units.Length>0 ? units : own.Take(1).Select(e=>e.Id).ToArray();
        }
        public void Observe(IEnumerable<int> selection)
        { var next=new HashSet<int>(selection); if(!observed.SetEquals(next))Active=null; observed=next; }
        public void Prune(IReadOnlyList<KeyboardSelectable> entities)
        { foreach(var index in groups.Keys.ToArray())groups[index]=Normalize(groups[index],entities); }
        // Inspect a wheel sector without recalling it or changing active-group/focus state.
        public int[] Members(int index,IReadOnlyList<KeyboardSelectable> entities)
        { return groups.TryGetValue(index,out var ids)?Normalize(ids,entities):Array.Empty<int>(); }
        public int[] Apply(int index, bool assign, double time, IEnumerable<int> selection, IReadOnlyList<KeyboardSelectable> entities, double doubleTapMs, out bool focus)
        {
            focus=false;
            if(index==0) { Active=null; lastIndex=0; lastTime=double.NegativeInfinity; var army=entities.Where(e=>e.Own&&!e.Building).Select(e=>e.Id).ToArray(); observed=new HashSet<int>(army); return army; }
            if(index<1||index>9)throw new ArgumentOutOfRangeException(nameof(index));
            var result=assign?Normalize(selection,entities):groups.TryGetValue(index,out var ids)?Normalize(ids,entities):Array.Empty<int>();
            groups[index]=result;
            focus=!assign&&lastIndex==index&&time>=lastTime&&time-lastTime<=doubleTapMs/1000d;
            lastIndex=assign?0:index; lastTime=assign?double.NegativeInfinity:time;
            Active=index; observed=new HashSet<int>(result); return result;
        }
        public int[] VisibleSlots(IReadOnlyList<KeyboardSelectable> entities,int minimum,int spare)
        {
            Prune(entities);var occupied=groups.Where(g=>g.Value.Length>0).Select(g=>g.Key).ToArray();
            // Nine is the existing keyboard slot identity limit, not a visual tuning parameter.
            int count=Math.Min(9,Math.Max(minimum,occupied.Length+spare));
            return occupied.Concat(Enumerable.Range(1,9).Except(occupied).Take(count-occupied.Length)).OrderBy(i=>i).ToArray();
        }
        public OfflinePadSector[] PadActions(IEnumerable<int> selection,IReadOnlyList<KeyboardSelectable> entities,bool assign,IReadOnlyList<int> slots)
        {
            Prune(entities);var selectedUnits=Normalize(selection,entities).Where(id=>entities.Any(e=>e.Id==id&&!e.Building)).ToArray();
            return slots.Select(index=>
            {
                bool occupied=groups.TryGetValue(index,out var ids)&&ids.Length>0;
                bool hasAdditions=occupied?selectedUnits.Except(ids).Any():selectedUnits.Length>0;
                return new OfflinePadSector(index.ToString(),hasAdditions||occupied){RecallEnabled=occupied,CanAssign=hasAdditions,
                    CanRemove=occupied&&selectedUnits.Intersect(ids).Any()};
            }).ToArray();
        }
        public int[] RecallPad(int index,IReadOnlyList<KeyboardSelectable> entities)
        {
            if(index<1||index>9)return null;var result=groups.TryGetValue(index,out var stored)?Normalize(stored,entities):Array.Empty<int>();groups[index]=result;Active=index;observed=new HashSet<int>(result);return result;
        }
        public int[] Cycle(IEnumerable<int> selection,IReadOnlyList<KeyboardSelectable> entities)
        {
            Prune(entities);var occupied=groups.Where(g=>g.Value.Length>0).Select(g=>g.Key).OrderBy(i=>i).ToArray();if(occupied.Length==0)return null;
            var selected=new HashSet<int>(Normalize(selection,entities));bool Match(int index)=>selected.SetEquals(groups[index]);
            int current=Active.HasValue?Array.FindIndex(occupied,i=>i==Active.Value&&Match(i)):-1;if(current<0)current=Array.FindIndex(occupied,Match);
            int next=occupied[(current+1)%occupied.Length];
            return RecallPad(next,entities);
        }
        public bool Add(int slot,IEnumerable<int> selection,IReadOnlyList<KeyboardSelectable> entities,bool activateIfSelected=false)
        {
            if(slot<1||slot>9)return false;var additions=Normalize(selection,entities);if(!additions.Any(id=>entities.Any(e=>e.Id==id&&!e.Building)))return false;
            groups.TryGetValue(slot,out var prior);groups[slot]=Normalize((prior??Array.Empty<int>()).Concat(additions),entities);
            var selected=new HashSet<int>(additions);
            if(!selected.SetEquals(groups[slot]))Active=null;
            else if(activateIfSelected)Active=slot;
            observed=selected;return true;
        }
        public bool Remove(int slot,IEnumerable<int> selection,IReadOnlyList<KeyboardSelectable> entities)
        {
            var prior=Members(slot,entities);
            var selected=Normalize(selection,entities).Where(id=>entities.Any(e=>e.Id==id&&!e.Building));
            var remaining=prior.Except(selected).ToArray();
            if(remaining.Length==prior.Length)return false;
            if(remaining.Length==0)groups.Remove(slot);else groups[slot]=remaining;
            if(Active==slot)Active=null;
            if(lastIndex==slot){lastIndex=0;lastTime=double.NegativeInfinity;}
            return true;
        }
        public static OfflinePadBase? Focus(IEnumerable<int> selection,IReadOnlyList<KeyboardSelectable> entities,double cameraX,double cameraZ,double radius)
        {
            var ids=new HashSet<int>(selection); var building=entities.FirstOrDefault(e=>e.Own&&e.Building&&ids.Contains(e.Id));
            if(building.Id!=0)return new OfflinePadBase(building.Id,building.X,building.Z);
            return OfflinePadGroups.Focus(ids,entities.Where(e=>!e.Building).Select(e=>new OfflinePadSelectable(e.Id,e.Kind,e.Own,e.X,e.Z,0,true)).ToArray(),cameraX,cameraZ,radius);
        }
    }
}
