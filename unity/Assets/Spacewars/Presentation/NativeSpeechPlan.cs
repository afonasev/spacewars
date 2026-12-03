using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
namespace Spacewars.Presentation
{
    public sealed class SpokenSignalCue
    {
        public string Key{get;} public string Identity{get;} public string MineCause{get;}
        public double Created{get;} public int Priority{get;} internal long Sequence{get;} internal long AlliedOrderId{get;}
        internal bool AlliedOrder=>AlliedOrderId>0;
        public SpokenSignalCue(string key,string identity,double created,int priority,string mineCause=null,long sequence=0,long alliedOrderId=0)
        {Key=key;Identity=identity;Created=created;Priority=priority;MineCause=mineCause;Sequence=sequence;AlliedOrderId=alliedOrderId;}
    }
    // One detached planner for the device. Reads permitted screen records only, never world authority.
    public sealed class NativeSpeechPlan
    {
        readonly GameplayAudioProfile profile;
        readonly Dictionary<string,NativeMatchNotifications> projectors=new Dictionary<string,NativeMatchNotifications>();
        readonly Dictionary<string,long> aiIds=new Dictionary<string,long>();
        readonly List<SpokenSignalCue> queue=new List<SpokenSignalCue>();
        readonly Dictionary<string,double> repeats=new Dictionary<string,double>(),victimCauses=new Dictionary<string,double>();
        string context;long tick=-1;
        public int Pending=>queue.Count;
        public int Epoch{get;private set;}
        public NativeSpeechPlan(GameplayAudioProfile profile){profile.Validate();this.profile=profile;}
        public void Reset(){Epoch++;projectors.Clear();aiIds.Clear();queue.Clear();repeats.Clear();victimCauses.Clear();context=null;tick=-1;}
        public void Discard()=>queue.Clear();
        public void Observe(IReadOnlyList<GameplayAudioScreen> screens,double now,bool active,bool enabled=true,bool? botEnabled=null)
        {
            if(!active||screens.Count==0){Reset();return;}
            var valid=screens.Where(s=>s.View!=null&&(!s.Overview||s.View.Domination.HasValue)).GroupBy(s=>s.View.OwnerId+":"+s.Overview).Select(g=>g.First()).ToArray();
            if(valid.Length==0){Reset();return;}
            string next=string.Join("|",valid.Select(s=>s.View.Generation+":"+s.View.OwnerId+":"+s.Overview).OrderBy(s=>s));
            long current=valid.Max(s=>s.View.Tick);bool baseline=context!=next||current<tick;
            if(baseline)Reset();context=next;tick=current;
            var fresh=new List<SpokenSignalCue>();
            foreach(var screen in valid)
            {
                var view=screen.View;string owner=view.OwnerId+":"+screen.Overview;
                if(!projectors.TryGetValue(owner,out var notifications))projectors.Add(owner,notifications=new NativeMatchNotifications());
                notifications.Update(view,screen.Overview,now,view.ActiveProfile??PlayableProfile.Default);
                if(enabled&&!baseline)foreach(var entry in notifications.NewEntries)
                {
                    if(entry.VoiceKey==null||view.Tick-entry.Tick>profile.speechMaxAgeSeconds*30)continue;
                    string cause=entry.CauseId>0?view.Generation+":"+entry.Tick+":"+entry.CauseId:null;
                    long sequence=entry.Identity.StartsWith("fact:",StringComparison.Ordinal)&&long.TryParse(entry.Identity.Substring(5),out var id)?id:0;
                    fresh.Add(new SpokenSignalCue(entry.VoiceKey,entry.Identity,now,entry.Priority,cause,sequence));
                }
                aiIds.TryGetValue(owner,out long last);
                foreach(var message in screen.Communications.OrderBy(e=>e.Id))
                {
                    if(message.Generation!=view.Generation||message.Id<=last)continue;
                    if(message.AlliedOrder&&message.Tick>view.Tick)break;
                    last=message.Id;
                    if(!(botEnabled??enabled)||baseline||message.Author==view.OwnerId&&!screen.Overview||!screen.Overview&&message.Team!=view.Team||message.Tick>view.Tick||message.VoiceKey==null)continue;
                    if(message.AlliedOrder)
                    {
                        if(screen.Overview||view.OwnerEliminated||!view.AlliedOrders.Any(order=>order.Id==message.AlliedOrderId))continue;
                    }
                    else if(view.Tick-message.Tick>profile.speechMaxAgeSeconds*30)continue;
                    fresh.Add(new SpokenSignalCue(message.VoiceKey,"ai:"+message.Id,now,
                        message.Critical?3:2,sequence:message.Id,alliedOrderId:message.AlliedOrderId));
                }
                aiIds[owner]=last;
            }
            foreach(var cause in fresh.Where(c=>c.Key=="system-mine-hit"&&c.MineCause!=null).Select(c=>c.MineCause))victimCauses[cause]=now;
            foreach(var cue in fresh.GroupBy(c=>c.Identity).Select(g=>g.OrderByDescending(c=>c.Priority).First()))
            {
                if(!SpokenSignalCatalog.Phrases.ContainsKey(cue.Key)||cue.Key=="system-mine-triggered"&&cue.MineCause!=null&&victimCauses.ContainsKey(cue.MineCause))continue;
                if(queue.Any(c=>c.Identity==cue.Identity||!cue.AlliedOrder&&!c.AlliedOrder&&c.Key==cue.Key&&cue.Key!=SpokenSignalCatalog.NuclearLaunchKey))continue;
                if(!cue.AlliedOrder&&!SpokenSignalCatalog.IsUrgent(cue.Key)&&!SpokenSignalCatalog.IsDomination(cue.Key)&&repeats.TryGetValue(cue.Key,out double at)&&now-at<profile.speechRepeatSeconds)continue;
                queue.Add(cue);
            }
            // Directed confirmations remain eligible while their commands are active.
            // One order to several bots can legitimately exceed the ambient queue.
            if(queue.Any(c=>c.AlliedOrder))
            {
                var activeOrders=new HashSet<long>(valid.SelectMany(screen=>screen.View.AlliedOrders).Select(order=>order.Id));
                queue.RemoveAll(c=>c.AlliedOrder&&!activeOrders.Contains(c.AlliedOrderId));
            }
            queue.RemoveAll(c=>!c.AlliedOrder&&now-c.Created>=profile.speechMaxAgeSeconds||c.Key=="system-mine-triggered"&&c.MineCause!=null&&victimCauses.ContainsKey(c.MineCause));
            var ordered=queue.OrderByDescending(c=>c.Priority).ThenByDescending(c=>c.AlliedOrder)
                .ThenBy(c=>c.Created).ThenBy(c=>c.Sequence).ToArray();
            queue.Clear();
            int ordinary=0;
            foreach(var cue in ordered)
                if(cue.AlliedOrder||ordinary++<profile.speechQueueLimit)queue.Add(cue);
            foreach(var key in repeats.Where(p=>now-p.Value>profile.speechRepeatSeconds+profile.speechMaxAgeSeconds).Select(p=>p.Key).ToArray())repeats.Remove(key);
            foreach(var key in victimCauses.Where(p=>now-p.Value>profile.speechMaxAgeSeconds).Select(p=>p.Key).ToArray())victimCauses.Remove(key);
            // Consume disabled/silent events; enabling voice later cannot replay them.
            queue.RemoveAll(c=>c.Identity.StartsWith("ai:",StringComparison.Ordinal)?!(botEnabled??enabled):!enabled);
        }
        public SpokenSignalCue Next(double now,bool busy)
        {
            queue.RemoveAll(c=>!c.AlliedOrder&&now-c.Created>=profile.speechMaxAgeSeconds);
            // Allied action speech is immediate or discarded; it must not describe a
            // cancelled operation after waiting behind another spoken line. Text remains.
            if(busy)
            {
                queue.RemoveAll(c=>!c.AlliedOrder&&c.Identity.StartsWith("ai:",StringComparison.Ordinal));
                if(queue.Count==0||!SpokenSignalCatalog.IsUrgent(queue[0].Key))return null;
            }
            if(queue.Count==0)return null;
            var cue=queue[0];queue.RemoveAt(0);repeats[cue.Key]=now;return cue;
        }
    }
}
