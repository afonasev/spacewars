#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        // Direct the ordinary proving ground through player commands. Camera and frame export are opt-in.
        private IEnumerator CaptureLeviathanFilm()
        {
            var folder=Path.Combine(evidence,"frames"); Directory.CreateDirectory(folder);
            Screen.SetResolution(1280,720,FullScreenMode.Windowed);
            Pause(false);
            bool formation=Array.IndexOf(Environment.GetCommandLineArgs(),"-leviathanFormation")>=0;
            var spawn=formation?new NavPoint(3,0):new NavPoint(-2,7);
            if(formation)foreach(int z in new[]{-2,0,2})
                if(!runtime.PlaceProvingGroundUnit(0,PlayableEntityKind.Tank,new NavPoint(-3,z)))
                    throw new InvalidOperationException("Target placement was rejected.");
            if(!runtime.PlaceProvingGroundUnit(formation?1:0,PlayableEntityKind.Leviathan,spawn))
                throw new InvalidOperationException("Cruiser placement was rejected.");
            float deadline=Time.realtimeSinceStartup+30;
            while(!view.Entities.Any(e=>e.Kind==PlayableEntityKind.Leviathan))
            {
                if(Time.realtimeSinceStartup>deadline)throw new TimeoutException("Cruiser placement: "+runtime.ProvingGroundEditStatus);
                yield return null;
            }
            var ship=view.Entities.Single(e=>e.Kind==PlayableEntityKind.Leviathan);
            StartProvingGround();input.enabled=false;ResetKeyboardCamera();
            yield return null;
            void Move(NavPoint destination)
            {
                var order=new PlayableCommand(generation,++sequence,LocalOwnerId,PlayableCommandKind.Move,new[]{ship.Id},destination);
                if(!runtime.TrySubmit(order).Accepted)throw new InvalidOperationException("Cruiser movement rejected.");
            }
            if(formation)
            {
                while(!view.Entities.Any(e=>e.Kind==PlayableEntityKind.Tank&&e.Moving))
                {
                    if(Time.realtimeSinceStartup>deadline)throw new TimeoutException("Opening movement");
                    yield return null;
                }
                var tanks=view.Entities.Where(e=>e.Kind==PlayableEntityKind.Tank).Select(e=>e.Id).ToArray();
                if(!runtime.TrySubmit(new PlayableCommand(generation,++sequence,LocalOwnerId,PlayableCommandKind.Hold,tanks)).Accepted)
                    throw new InvalidOperationException("Hold position was rejected.");
            }
            else Move(new NavPoint(34,-2));
            var endOfFrame=new WaitForEndOfFrame();
            var events=new HashSet<long>();
            var pairTicks=new HashSet<long>();
            var target=formation?new Vector3(-3,0,0):new Vector3(40,0,0);
            var look=Vector3.zero;
            int stage=0,frame=0,impacts=0;bool sawBurst=false;
            double start=-1,lastFrame=-1,lastCamera=Time.realtimeSinceStartupAsDouble;
            long lastShot=-1;
            int height=720;
            var pixels=new Texture2D(1280,height,TextureFormat.RGB24,false);
            var output=RenderTexture.GetTemporary(1280,height,0,RenderTextureFormat.ARGB32);
            RenderTexture screen=null;
            using var log=new StreamWriter(Path.Combine(evidence,"volley.csv")){AutoFlush=true};
            log.WriteLine("frame_time,tick,event,side,x,z,heading");
            deadline=Time.realtimeSinceStartup+100;
            try
            {
                while(Time.realtimeSinceStartup<deadline)
                {
                    yield return endOfFrame;
                    if(view.Failure!=null)throw new InvalidOperationException(view.Failure);
                    ship=view.Entities.Single(e=>e.Id==ship.Id);
                    double now=Time.realtimeSinceStartupAsDouble;
                    if(!formation&&start<0&&ship.Position.X<21)continue;
                    var pos=world.Point(ship.Position)+Vector3.up*(float)ship.Altitude;
                    float distance=Vector3.Distance(pos,target);
                    // Lead slightly during the approach, then hold the hull and the impact strip in one shot.
                    float showTarget=Mathf.SmoothStep(0,.47f,Mathf.InverseLerp(15,7,distance));
                    var aim=Vector3.Lerp(pos,target,showTarget);
                    if(start<0){start=lastCamera=now;look=aim;}
                    float damping=1-Mathf.Exp(-6*(float)(now-lastCamera));lastCamera=now;
                    look=Vector3.Lerp(look,aim,damping);
                    cameraView.orthographicSize=Mathf.Lerp(3.35f,5.5f,showTarget/.47f);
                    cameraView.transform.position=look+new Vector3(-2.4f,10,-10);
                    cameraView.transform.LookAt(look);
                    string Stamp(string tag,int side=-1)=>FormattableString.Invariant($"{now-start:F4},{view.Tick},{tag},{side},{ship.Position.X:F3},{ship.Position.Z:F3},{ship.HullHeading:F3}");
                    foreach(var sound in view.Sounds)
                    {
                        if(sound.Weapon!=PlayableEntityKind.Leviathan||!events.Add(sound.Id))continue;
                        if(sound.Kind==PlayableSoundKind.Shot){pairTicks.Add(sound.Tick);lastShot=sound.Tick;log.WriteLine(Stamp("shot",sound.ShotSide));}
                        if(sound.Kind==PlayableSoundKind.Impact){impacts++;log.WriteLine(Stamp("impact"));}
                    }
                    if(!formation&&stage<2&&pairTicks.Count>=(stage+1)*4&&view.Tick-lastShot>=16)
                    {
                        Move(stage==0?new NavPoint(38,6):new NavPoint(33,2));
                        stage++;log.WriteLine(Stamp("move"));
                    }
                    if(!sawBurst&&cruiserBlasts.Count>0){sawBurst=true;log.WriteLine(Stamp("visible-burst"));}
                    if(now-lastFrame>=1.0/30)
                    {
                        if(screen==null||screen.width!=Screen.width||screen.height!=Screen.height)
                        {
                            if(screen!=null)RenderTexture.ReleaseTemporary(screen);
                            screen=RenderTexture.GetTemporary(Screen.width,Screen.height,0,RenderTextureFormat.ARGB32);
                        }
                        ScreenCapture.CaptureScreenshotIntoRenderTexture(screen);
                        float aspect=(float)screen.width/screen.height;
                        var crop=new Vector2(Mathf.Min(1,(16f/9)/aspect),Mathf.Min(1,aspect/(16f/9)));
                        var offset=(Vector2.one-crop)*.5f;
                        if(SystemInfo.graphicsUVStartsAtTop){offset.y+=crop.y;crop.y=-crop.y;}
                        Graphics.Blit(screen,output,crop,offset);
                        var previous=RenderTexture.active;
                        try{RenderTexture.active=output;pixels.ReadPixels(new Rect(0,0,1280,height),0,0,false);}
                        finally{RenderTexture.active=previous;}
                        File.WriteAllBytes(Path.Combine(folder,frame.ToString("D5")+".jpg"),pixels.EncodeToJPG(86));
                        log.WriteLine(Stamp("frame",frame++));lastFrame=now;
                    }
                    if(pairTicks.Count>=(formation?4:12)&&impacts>=(formation?8:24)&&view.Tick-lastShot>=38)
                    {
                        File.WriteAllText(Path.Combine(evidence,"film-result.txt"),"PASS "+balanceStore.ActiveIdentity+" pairs="+pairTicks.Count+" impacts="+impacts+" frames="+frame+" visibleBurst="+sawBurst);
                        break;
                    }
                }
                if(!File.Exists(Path.Combine(evidence,"film-result.txt")))throw new TimeoutException("Cruiser film: pairs="+pairTicks.Count+" impacts="+impacts+" x="+ship.Position.X+" z="+ship.Position.Z+" tick="+view.Tick);
            }
            finally{if(screen!=null)RenderTexture.ReleaseTemporary(screen);RenderTexture.ReleaseTemporary(output);Destroy(pixels);}
            Quit();
        }
    }
}
#endif
