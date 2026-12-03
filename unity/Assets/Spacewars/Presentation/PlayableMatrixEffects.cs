using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private bool MatrixTargeting => scanTargetAbility==OrbitalAbilities.ProtectiveMatrix;
        private NavLocation? confirmedMatrixCenter;
        private Material matrixMaterial, matrixContactMaterial;
        private Mesh matrixContactQuad;
        private MaterialPropertyBlock matrixProperties;
        private static readonly int MatrixCenter=Shader.PropertyToID("_MatrixCenter");
        private static readonly int MatrixPhase=Shader.PropertyToID("_MatrixPhase");
        private static readonly int MatrixContactAge=Shader.PropertyToID("_MatrixContactAge");
        private IEnumerable<PlayableEntitySnapshot> MatrixPreview(NavLocation center) =>
            view.Entities.Where(unit=>unit.Health>0 && !view.IsHostile(unit.Owner) && view.Vision.IsVisible(unit.Position) &&
                OrbitalRepairNanobots.Contains(profile,center,ScanData.orbitalNuclearRadius,unit));

        private void UpdateMatrixModels()
        {
            if(view.Orbital.MatrixUnits.Count==0 || world==null || !cameraView)return;
            if(!matrixMaterial)
            {
                var shader=Resources.Load<Shader>("ProtectiveMatrix");
                matrixMaterial=new Material(shader);
                matrixContactMaterial=new Material(shader);
                matrixContactMaterial.EnableKeyword("MATRIX_CONTACT");
                matrixContactMaterial.SetFloat("_Cull",(float)CullMode.Off);
                matrixContactQuad=Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            }
            matrixProperties??=new MaterialPropertyBlock();
            foreach(var shield in view.Orbital.MatrixUnits)
            {
                if(!world.Actors.TryGetValue(shield.Id,out var actor)||!actor.Hull)continue;
                if(actor.MatrixHull!=actor.Hull || actor.MatrixMeshes==null)
                {
                    actor.MatrixHull=actor.Hull;
                    actor.MatrixMeshes=actor.Hull.GetComponentsInChildren<MeshFilter>(true)
                        .Select(f=>(f,f.GetComponent<MeshRenderer>())).Where(pair=>pair.Item2).ToArray();
                }
                Bounds hull=new Bounds();
                bool found=false;
                foreach(var (filter,renderer) in actor.MatrixMeshes)
                {
                    if(!renderer||!renderer.enabled||!renderer.gameObject.activeInHierarchy||!filter.sharedMesh)continue;
                    if(found)hull.Encapsulate(renderer.bounds);
                    else {hull=renderer.bounds;found=true;}
                }
                if(!found)continue;
                matrixProperties.SetVector(MatrixCenter,hull.center);
                matrixProperties.SetFloat(MatrixPhase,(float)(ScanData.orbitalMatrixSeconds-shield.Remaining)*2.8f);
                var rp=new RenderParams(matrixMaterial){camera=cameraView,matProps=matrixProperties,
                    layer=actor.Root.gameObject.layer,shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false};
                foreach(var (filter,renderer) in actor.MatrixMeshes)
                {
                    if(!filter||!renderer||!renderer.enabled||!filter.gameObject.activeInHierarchy||!filter.sharedMesh)continue;
                    var mesh=filter.sharedMesh;
                    for(int i=0;i<mesh.subMeshCount;i++)Graphics.RenderMesh(rp,mesh,i,filter.transform.localToWorldMatrix);
                }
                // Project the contact on the struck side of the visible hull. A small depth
                // offset keeps the facets readable over the vehicle while terrain can occlude them.
                float radius=Mathf.Max(hull.extents.x,hull.extents.z);
                foreach(var impact in shield.Impacts)
                {
                    var direction=new Vector3((float)impact.Direction.X,(float)impact.Direction.Y,(float)impact.Direction.Z);
                    Vector3 anchor=hull.center+Vector3.Scale(hull.extents,direction)*.86f;
                    anchor-=cameraView.transform.forward*(radius+.03f);
                    float diameter=Mathf.Clamp(radius*.92f,.27f,1.3f);
                    matrixProperties.SetFloat(MatrixContactAge,(float)impact.Age);
                    rp.material=matrixContactMaterial;
                    Graphics.RenderMesh(rp,matrixContactQuad,0,Matrix4x4.TRS(anchor,cameraView.transform.rotation,Vector3.one*diameter));
                }
            }
        }

        private void DrawMatrixPreview(Painter2D painter,NavPoint point)
        {
            NavLocation center;
            if(confirmedMatrixCenter.HasValue)center=confirmedMatrixCenter.Value;
            else if(!TryRepairTarget(point,out center))return;
            bool valid=view.Vision.IsVisible(point);
            DrawMatrixRing(painter,center,.65f,valid?OrbitalTheme.Cyan:InvalidOrbitalPreview,2);
            if(!valid)return;
            painter.lineWidth=2;
            painter.strokeColor=new Color(.8f,1,1);
            foreach(var unit in MatrixPreview(center))
            {
                if(!world.Actors.TryGetValue(unit.Id,out var actor))continue;
                var middle=actor.Root.position;
                var origin=RepairPixel(middle);
                float size=Mathf.Max(6,Vector2.Distance(origin,RepairPixel(middle+cameraView.transform.right*(float)PlayableUnitRules.Radius(profile,unit.Kind)))*1.3f);
                for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)
                {
                    var corner=origin+new Vector2(x*size,y*size);
                    painter.BeginPath();
                    painter.MoveTo(corner-new Vector2(x*size*.48f,0));
                    painter.LineTo(corner);
                    painter.LineTo(corner-new Vector2(0,y*size*.48f));
                    painter.Stroke();
                }
            }
        }
        private void DrawMatrixEffects(Painter2D painter)
        {
            foreach(var pulse in view.Orbital.MatrixPulses)
            {
                // Close the gaps in the original perimeter, then fade it in place.
                float charge=pulse.Fired?1:Mathf.SmoothStep(0,1,(float)pulse.Progress);
                DrawMatrixRing(painter,pulse.Center,Mathf.Lerp(.65f,1,charge),
                    MatrixRingColor(pulse),Mathf.Lerp(2,2.7f,charge));
            }
        }

        internal static Color MatrixRingColor(MatrixPulseView pulse)
        {
            float t=Mathf.SmoothStep(0,1,(float)pulse.Progress);
            var charged=Color.Lerp(OrbitalTheme.Cyan,Color.white,.36f);
            var color=pulse.Fired?charged:Color.Lerp(OrbitalTheme.Cyan,charged,t);
            if(pulse.Fired)color.a=1-t;
            return color;
        }

        private void DrawMatrixRing(Painter2D painter,NavLocation center,float dashFraction,Color color,float width)
        {
            var origin=NuclearGround(center);
            float radius=(float)ScanData.orbitalNuclearRadius;
            Vector2 At(float i)
            {
                float a=i*Mathf.PI/32;
                return RepairPixel(origin+new Vector3(Mathf.Cos(a)*radius,.05f,Mathf.Sin(a)*radius));
            }
            painter.strokeColor=color;
            painter.lineWidth=width;
            painter.BeginPath();
            for(int i=0;i<64;i++)
            {
                if(dashFraction<1 || i==0)painter.MoveTo(At(i));
                painter.LineTo(At(i+dashFraction));
            }
            painter.Stroke();
        }
    }
}
