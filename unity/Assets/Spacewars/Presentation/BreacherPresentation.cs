using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    internal sealed class BreacherPresentation : MonoBehaviour
    {
        internal const float Scale=.4f;
        internal const string Asset="Breacher/Breacher";
        private static Dictionary<string,AnimationClip> clips;
        private GameObject model;
        private string current;
        private int sequence;
        private double start,lastTime=-1;
        private bool attack;
        private static readonly string[] Strikes={"Ram","BodyShove","ShoulderLeft","ShoulderRight"};

        internal static GameObject Create(GameObject prefab,Transform parent)
        {
            var hull=new GameObject("Breacher");hull.transform.SetParent(parent,false);
            var view=hull.AddComponent<BreacherPresentation>();
            view.model=Instantiate(prefab,hull.transform,false);
            var rig=view.model.GetComponentsInChildren<Transform>();
            Vector3 Hip(string name)=>rig.First(b=>b.name==name).position;
            var forward=Hip("L1.upper")+Hip("R1.upper")-Hip("L3.upper")-Hip("R3.upper");
            forward=Vector3.ProjectOnPlane(hull.transform.InverseTransformDirection(forward),Vector3.up);
            view.model.transform.localRotation=Quaternion.AngleAxis(-Vector3.SignedAngle(Vector3.forward,forward,Vector3.up),Vector3.up)*view.model.transform.localRotation;
            var animation=view.model.GetComponentInChildren<Animation>();
            if(animation)animation.enabled=false;
            clips??=Resources.LoadAll<AnimationClip>("StyleA/"+Asset).Where(c=>!c.name.StartsWith("__"))
                .ToDictionary(c=>c.name.Split('|').Last(),StringComparer.Ordinal);
            var skins=view.model.GetComponentsInChildren<SkinnedMeshRenderer>();
            // FBX stores the mesh in centimetres and the rig in metres. Unity's
            // automatic skinned bounds retain the centimetre extent. Express
            // the walking and striking envelope in each renderer's root space.
            var envelope=new Bounds(new Vector3(0,1.30f,.10f),new Vector3(4.8f,3.3f,6.8f));
            foreach(var skin in skins)
            {
                var toBone=skin.rootBone.worldToLocalMatrix*hull.transform.localToWorldMatrix;
                var box=new Bounds(toBone.MultiplyPoint3x4(envelope.center),Vector3.zero);
                for(int corner=0;corner<8;corner++)
                {
                    var sign=new Vector3((corner&1)==0?-1:1,(corner&2)==0?-1:1,(corner&4)==0?-1:1);
                    box.Encapsulate(toBone.MultiplyPoint3x4(envelope.center+Vector3.Scale(sign,envelope.extents)));
                }
                skin.localBounds=box;
            }
            var group=hull.AddComponent<LODGroup>();
            group.SetLODs(new[]{new LOD(.18f,new Renderer[]{skins.Single(r=>r.name=="Armor_close")}),
                new LOD(.07f,new Renderer[]{skins.Single(r=>r.name=="Armor_normal")}),
                new LOD(0,new Renderer[]{skins.Single(r=>r.name=="Armor_far")})});
            group.localReferencePoint=envelope.center;group.size=envelope.size.z;
            return hull;
        }

        internal void Display(PlayableEntitySnapshot entity,double now)
        {
            if(lastTime==now&&current!=null&&sequence==entity.WeaponSequence)return;
            lastTime=now;
            string next;
            if(entity.WeaponSequence!=sequence)
            {
                sequence=entity.WeaponSequence;
                next=Strikes[sequence&3];attack=true;start=now;
            }
            else if(attack&&now-start<clips[current].length)next=current;
            else
            {
                attack=false;
                next=entity.Moving?(entity.Charging?"Accelerate":"Walk"):"Inspect";
            }
            if(next!=current){start=now;current=next;}
            var clip=clips[next];
            clip.SampleAnimation(model,(float)((now-start)%clip.length));
        }
    }
}
