using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableWorld
    {
        private PadView previewPad;
        private PlayableBuildingKind previewKind;
        private GameObject previewRoot;
        private Material previewMaterial, footprintMaterial;
        private readonly List<Mesh> footprintMeshes = new();
        private Color previewPaint;
        private ModelDetailLod previewDetail;
        private void ClearPadPreview()
        {
            HidePadPreview();
            if(previewMaterial) ReleaseWorldObject(previewMaterial);
            if(footprintMaterial) ReleaseWorldObject(footprintMaterial);
            previewMaterial=footprintMaterial=null;
        }

        public void HidePadPreview()
        {
            if(previewRoot){previewRoot.SetActive(false);ReleaseWorldObject(previewRoot);}
            foreach(var mesh in footprintMeshes) ReleaseWorldObject(mesh);
            footprintMeshes.Clear();previewRoot=null;previewPad=null;previewDetail=null;
        }

        private static PlayableBuildingKind ExampleFor(PadView pad)
        {
            if(pad.Slot==0)return pad.Site.Kind;
            if(TerritoryRules.DefenseSlot(pad.Slot))return PlayableBuildingKind.SentryTurret;
            return PlayableBuildingKind.Refinery;
        }

        public void HoverConstruction(NavPoint point,Camera camera)
        {
            if(double.IsNaN(point.X)||double.IsNaN(point.Z)){HidePadPreview();return;}
            foreach(var pad in territoryPads.Values){
                if(!CanPreviewPad(pad))continue;
                var local=Quaternion.Inverse(pad.Facing)*(new Vector3((float)point.X,0,(float)point.Z)-pad.Root.transform.localPosition);
                float x=Mathf.Abs(local.x)/pad.Half.x,z=Mathf.Abs(local.z)/pad.Half.y;
                if(x>1||z>1)continue;
                if(pad.Slot==0 && (pad.Site.Kind==PlayableBuildingKind.Mine && x*x+z*z>1 ||
                    pad.Site.Kind==PlayableBuildingKind.Headquarters && z>1-.5f*x))continue;
                ShowPadPreview(pad,ExampleFor(pad),camera);return;
            }
            HidePadPreview();
        }

        public void HoverConstructionAction(int site,int slot,PlayableBuildingKind kind,Camera camera)
        {
            if(territoryPads.TryGetValue(site+":"+slot,out var pad)&&CanPreviewPad(pad))ShowPadPreview(pad,kind,camera);
            else HidePadPreview();
        }

        private bool CanPreviewPad(PadView pad) =>
            pad.Deck.enabled && (pad.Slot == 0 || pad.Owner == padView.Owner);

        private void ShowPadPreview(PadView pad,PlayableBuildingKind kind,Camera camera)
        {
            var colour=OwnerPaint?.Invoke(padView.Owner)??(padView.Owner==PlayableOwner.Player?Ally:Enemy);
            if(previewPad==pad&&previewKind==kind&&previewPaint==colour){
                if(previewDetail&&camera)previewDetail.Select(camera);
                return;
            }
            HidePadPreview();
            previewPad=pad;previewKind=kind;previewPaint=colour;
            if(!previewMaterial){
                var shader=Resources.Load<Shader>("ConstructionPreview");
                previewMaterial=new Material(shader);
                footprintMaterial=new Material(shader);BindConstructionFog(footprintMaterial);
                footprintMaterial.EnableKeyword("_GROUND_FOOTPRINT");footprintMaterial.SetFloat("_Coverage",1);
            }
            colour.a=.57f;previewMaterial.SetColor("_Tint",colour);
            colour.a=.55f;footprintMaterial.SetColor("_Tint",colour);
            previewRoot=new GameObject("Construction preview "+kind);previewRoot.transform.SetParent(root,false);
            string key=BuildingKey(kind.ToString(),false);
            var model=kind==PlayableBuildingKind.ExperimentalWorkshop?ExperimentalPrinterPresentation.Create(previewRoot.transform,colour).gameObject:
                UnityEngine.Object.Instantiate(ModelPrefab(key),previewRoot.transform,false);
            var point=pad.Root.transform.position;
            model.transform.SetPositionAndRotation(point+Vector3.up*ApronArt.apronHeight,(kind==PlayableBuildingKind.Factory||kind==PlayableBuildingKind.ExperimentalWorkshop)
                ? Quaternion.Euler(0,90-(float)(kind==PlayableBuildingKind.ExperimentalWorkshop?pad.Site.Slots.First(s=>s.Id==pad.Slot).Heading:TerritoryRules.BuildingHeading)*Mathf.Rad2Deg,0)
                : SiteFacing(point,camera,kind==PlayableBuildingKind.Mine));
            model.transform.localScale=Vector3.one*(float)BuildingScale(key);
            foreach(var collider in model.GetComponentsInChildren<Collider>(true))collider.enabled=false;
            var paint=new MaterialPropertyBlock();
            foreach(var renderer in model.GetComponentsInChildren<MeshRenderer>(true)){
                var materials=renderer.sharedMaterials;
                for(int i=0;i<materials.Length;i++){
                    var source=materials[i];
                    var role=source && source.HasProperty("_BaseColor")?source.GetColor("_BaseColor").grayscale:.5f;
                    paint.SetFloat("_Tone",Mathf.Lerp(.5f,1.12f,Mathf.Sqrt(Mathf.Clamp01(role))));
                    renderer.SetPropertyBlock(paint,i);materials[i]=previewMaterial;
                }
                renderer.sharedMaterials=materials;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            }
            previewDetail=model.GetComponent<ModelDetailLod>();if(previewDetail&&camera)previewDetail.Select(camera);
            if(pad.Slot==0 && (kind==PlayableBuildingKind.Headquarters||kind==PlayableBuildingKind.Outpost)){
                foreach(var slot in pad.Site.Slots)AddFootprint(slot,PlayableBuildingKind.Factory);
                if(pad.Site.TryDefenseSlots(profile,out var defense))
                    foreach(var slot in defense)AddFootprint(slot,PlayableBuildingKind.SentryTurret);
            }
            Layer(previewRoot);
        }

        private void AddFootprint(TerritorySlot slot,PlayableBuildingKind kind)
        {
            var half=SiteApronHalf(slot.Position,kind);
            var mesh=ConstructionApronMesh.Footprint(half,kind==PlayableBuildingKind.SentryTurret);footprintMeshes.Add(mesh);
            var child=new GameObject("Future "+kind);child.transform.SetParent(previewRoot.transform,false);
            child.transform.SetPositionAndRotation(Point(slot.Position)+Vector3.up*(ApronArt.apronHeight+.012f),SitePadFacing(slot.Position,null));
            child.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=child.AddComponent<MeshRenderer>();renderer.sharedMaterial=footprintMaterial;
            renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
        }
    }
}
