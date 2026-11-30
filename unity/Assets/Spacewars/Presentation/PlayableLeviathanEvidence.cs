#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private IEnumerator CaptureLeviathanRange()
        {
            IEnumerator Until(Func<bool> ready,string name)
            {
                float deadline=Time.realtimeSinceStartup+45;
                while(!ready()&&Time.realtimeSinceStartup<deadline){if(runtime.Latest.Failure!=null)throw new InvalidOperationException(runtime.Latest.Failure);yield return null;}
                if(!ready())throw new TimeoutException(name);
            }
            void Place(int side,PlayableEntityKind kind,NavPoint point)
            {
                var button=provingGroundLayer.Q<Button>("proving-unit-"+side+"-"+kind);
                if(button==null)throw new InvalidOperationException("Missing placement control "+kind);
                if(provingSide!=side||provingUnit!=kind)menuNavigation.ActivateElement(button);
                PlaceProvingGround(point);
            }
            void Focus(Vector3 point,float zoom)
            {
                cameraView.orthographicSize=zoom;
                cameraView.transform.position=point+new Vector3((float)profile.CameraOffsetX,(float)profile.CameraHeight,(float)profile.CameraOffsetZ);
                cameraView.transform.LookAt(point);
            }
            IEnumerator Photo(string key)
            {
                yield return new WaitForEndOfFrame();
                var image=ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(evidence,key+".png"),image.EncodeToPNG());Destroy(image);
            }
            Pause(false);
            Place(0,PlayableEntityKind.Leviathan,new NavPoint(-12,-5));
            Place(0,PlayableEntityKind.Cerberus,new NavPoint(-14,-7));
            yield return Until(()=>view.Entities.Count==2&&view.Entities.All(e=>world.Actors.ContainsKey(e.Id)),"comparison");
            provingLeft.style.display=provingRight.style.display=DisplayStyle.None;
            input.enabled=false;ResetKeyboardCamera();
            var bounds=view.Entities.SelectMany(e=>world.Actors[e.Id].Hull.GetComponentsInChildren<MeshRenderer>())
                .Where(r=>r.enabled).Select(r=>r.bounds).Aggregate((left,right)=>{left.Encapsulate(right);return left;});
            var focus=bounds.center;
            cameraView.transform.position=focus+new Vector3(7,4,-6);
            cameraView.transform.LookAt(focus);
            float HalfSize(Vector3 axis)=>Vector3.Dot(bounds.extents,new Vector3(Mathf.Abs(axis.x),Mathf.Abs(axis.y),Mathf.Abs(axis.z)));
            cameraView.orthographicSize=1.15f*Mathf.Max(HalfSize(cameraView.transform.up),HalfSize(cameraView.transform.right)/cameraView.aspect);
            provingGroundLayer.style.visibility=Visibility.Hidden;
            yield return Photo("01-model");
            provingGroundLayer.style.visibility=Visibility.Visible;
            runtime.RemoveProvingGroundUnits(0,true);
            yield return Until(()=>view.Entities.Count==0,"clear comparison");
            provingLeft.style.display=provingRight.style.display=DisplayStyle.Flex;
            Place(1,PlayableEntityKind.Leviathan,new NavPoint(3,0));
            foreach(int z in new[]{-2,0,2})Place(0,PlayableEntityKind.Tank,new NavPoint(-3,z));
            yield return Until(()=>view.Entities.Count==4&&view.Entities.All(e=>world.Actors.ContainsKey(e.Id)),"combat placement");
            var ship=view.Entities.Single(e=>e.Kind==PlayableEntityKind.Leviathan);
            var tanks=view.Entities.Where(e=>e.Kind==PlayableEntityKind.Tank).Select(e=>e.Id).ToArray();
            StartProvingGround();input.enabled=false;
            yield return Until(()=>view.Entities.Any(e=>e.Kind==PlayableEntityKind.Tank&&e.Moving),"opening orders");
            runtime.TrySubmit(new PlayableCommand(generation,++sequence,LocalOwnerId,PlayableCommandKind.Hold,tanks));
            Focus(world.Point(new NavPoint(0,0))+Vector3.up*.8f,6.0f);
            yield return Until(()=>view.Entities.Any(e=>e.Id==ship.Id&&e.Sweep.HasValue),"lock");
            yield return Photo("02-lock");
            yield return Until(()=>view.Projectiles.Any(p=>p.Kind==ship.Kind),"fire");
            yield return Photo("03-fire");
            yield return Until(()=>view.Sounds.Any(e=>e.Kind==PlayableSoundKind.Impact&&e.Weapon==ship.Kind),"impact");
            yield return Photo("04-impact");
            File.WriteAllText(Path.Combine(evidence,"leviathan-result.txt"),"PASS profile="+balanceStore.ActiveIdentity+" seed="+view.Seed+" tick="+view.Tick);
            Quit();
        }
    }
}
#endif
