using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableWorld
    {
        private Transform rallyPreview;
        public Transform RallyPreview=>rallyPreview;
        private readonly Dictionary<int,Transform> rallyFlags=new Dictionary<int,Transform>();
        public IReadOnlyDictionary<int,Transform> RallyFlags=>rallyFlags;
        private readonly Dictionary<int,Transform> pendingFlags=new Dictionary<int,Transform>();
        private readonly Dictionary<int,PlayableCommand> submittedRallies=new Dictionary<int,PlayableCommand>();
        public IReadOnlyDictionary<int,Transform> PendingRallyFlags=>pendingFlags;

        internal void RallySubmitted(PlayableCommand command)
        {
            if(command.EntityIds.Count==1)submittedRallies[command.EntityIds[0]]=command;
        }

        internal void ObserveRallyReceipts(PlayableCommandReceipt[] receipts)
        {
            if(submittedRallies.Count==0||receipts.Length==0)return;
            foreach(var pair in submittedRallies.ToArray())
                if(receipts.Any(r=>r.OwnerId==pair.Value.PlayerId&&r.Sequence==pair.Value.Sequence&&
                    r.Status!=PlayableCommandStatus.Accepted))submittedRallies.Remove(pair.Key);
        }

        public void RenderRallyFlags(PlayableSnapshot view,ISet<int> selected,bool spectator=false)
        {
            var visible=new HashSet<int>();
            var pendingVisible=new HashSet<int>();
            if(!spectator&&view!=null)
            foreach(var building in view.Buildings)
            {
                if(!PlayableMenuDescriptions.RallyProducer(building.Kind)||!selected.Contains(building.Id)||building.Owner!=view.Owner||building.Health<=0||
                   building.Phase!=ConstructionPhase.Ready||building.PrivateState==null||
                   building.PrivateState.Lifecycle?.Selling==true)continue;
                if(building.PrivateState.HasRally){
                    visible.Add(building.Id);
                    DrawRallyFlag(rallyFlags,building,building.Rally,false,building.PrivateState.RallySurface);
                }
                var target=building.PrivateState.PendingRally;
                string surface=building.PrivateState.PendingRallySurface;
                if(submittedRallies.TryGetValue(building.Id,out var intent)&&intent.Generation==view.Generation&&intent.PlayerId==view.OwnerId){
                    if(target.HasValue&&target.Value.Equals(intent.Target)&&surface==intent.TargetLocation?.SurfaceId)submittedRallies.Remove(building.Id);
                    else {target=intent.Target;surface=intent.TargetLocation?.SurfaceId;}
                }
                if(target.HasValue){
                    pendingVisible.Add(building.Id);
                    DrawRallyFlag(pendingFlags,building,target.Value,true,surface);
                }
            }
            foreach(var id in rallyFlags.Keys.ToArray())if(!visible.Contains(id))RemoveFlag(rallyFlags,id);
            foreach(var id in pendingFlags.Keys.ToArray())if(!pendingVisible.Contains(id))RemoveFlag(pendingFlags,id);
        }

        private void DrawRallyFlag(Dictionary<int,Transform> flags,PlayableBuildingSnapshot building,NavPoint point,bool pending,string surface)
        {
            if(!flags.TryGetValue(building.Id,out var flag)){
                flag=Model("rallyFlag",root,true);flag.name=(pending?"Pending rally ":"Rally flag ")+building.Id;flags.Add(building.Id,flag);
            }
            flag.localScale=Vector3.one*(float)(profile.RallyFlagHeight/2.1077218055725098)*(pending?.75f:1f);
            flag.position=SurfacePoint(point,surface)+Vector3.up*.03f;
            var slope=SurfaceSlope(point,surface);
            flag.rotation=Quaternion.FromToRotation(Vector3.up,new Vector3((float)-slope.X,1,(float)-slope.Z).normalized);
            var team=OwnerPaint?.Invoke(building.Owner)??Ally;
            var color=pending?Color.Lerp(team,Color.white,.65f):team;
            foreach(var renderer in flag.GetComponentsInChildren<Renderer>(true))
            for(int slot=0;slot<renderer.sharedMaterials.Length;slot++){
                var role=renderer.sharedMaterials[slot].name;
                if(!role.EndsWith("team-primary")&&!role.EndsWith("team-emissive"))continue;
                var block=new MaterialPropertyBlock();block.SetColor("_BaseColor",color);
                if(role.EndsWith("team-emissive"))block.SetColor("_EmissionColor",color*2.2f);
                renderer.SetPropertyBlock(block,slot);
            }
        }
        private void RemoveFlag(Dictionary<int,Transform> flags,int id)
        {
            if(!flags.TryGetValue(id,out var flag))return;
            flag.gameObject.SetActive(false);ReleaseWorldObject(flag.gameObject);flags.Remove(id);
        }
        private void RemoveRallyFlag(int id)
        {
            submittedRallies.Remove(id);RemoveFlag(pendingFlags,id);RemoveFlag(rallyFlags,id);
        }
        public void RenderRallyPreview(NavPoint? point,PlayableOwner owner,string surface=null)
        {
            if(!point.HasValue){if(rallyPreview)rallyPreview.gameObject.SetActive(false);return;}
            if(!rallyPreview){rallyPreview=Model("rallyFlag",root,true);rallyPreview.name="Rally placement preview";}
            rallyPreview.gameObject.SetActive(true);rallyPreview.localScale=Vector3.one*(float)(profile.RallyFlagHeight/2.1077218055725098);
            rallyPreview.position=SurfacePoint(point.Value,surface)+Vector3.up*.03f;
            var slope=SurfaceSlope(point.Value,surface);
            rallyPreview.rotation=Quaternion.FromToRotation(Vector3.up,new Vector3((float)-slope.X,1,(float)-slope.Z).normalized);
            var color=OwnerPaint?.Invoke(owner)??Ally;
            foreach(var renderer in rallyPreview.GetComponentsInChildren<Renderer>(true))for(int slot=0;slot<renderer.sharedMaterials.Length;slot++)
            {
                var role=renderer.sharedMaterials[slot].name;if(!role.EndsWith("team-primary")&&!role.EndsWith("team-emissive"))continue;
                var block=new MaterialPropertyBlock();block.SetColor("_BaseColor",color);if(role.EndsWith("team-emissive"))block.SetColor("_EmissionColor",color*2.2f);renderer.SetPropertyBlock(block,slot);
            }
        }
        private void ClearRallyFlags(){if(rallyPreview){rallyPreview.gameObject.SetActive(false);ReleaseWorldObject(rallyPreview.gameObject);rallyPreview=null;}submittedRallies.Clear();foreach(var id in pendingFlags.Keys.ToArray())RemoveFlag(pendingFlags,id);foreach(var id in rallyFlags.Keys.ToArray())RemoveFlag(rallyFlags,id);}
    }
}
