#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private IEnumerator CaptureMatrixVideo()
        {
            bool strike=Environment.GetCommandLineArgs().Contains("-matrixImpact");
            var center=new NavPoint(-12,0);
            var unprotected=new NavPoint(-3,1);
            void Require(bool value,string why){if(!value)throw new InvalidOperationException(why);}
            IEnumerator Until(Func<bool> ready,string why)
            {
                float deadline=Time.realtimeSinceStartup+80;
                while(!ready()&&Time.realtimeSinceStartup<deadline)yield return null;
                Require(ready(),why);
            }
            Screen.SetResolution(1280,720,FullScreenMode.Windowed);
            yield return new WaitForSecondsRealtime(.5f);
            OpenLaboratory();
            OpenProvingGround(balanceStore.Selected,balanceStore.SelectedAudio);
            yield return Until(()=>ProvingPreparation&&view!=null,"initial preparation");
            if(Environment.GetCommandLineArgs().Contains("-matrixCombat"))
            {
                yield return CaptureMatrixCrossfire();
                yield break;
            }
            void Place(PlayableEntityKind kind,NavPoint point)
            {
                var error=provingGround.PlaceUnit(0,kind,point);
                Require(error==null,error);
            }
            Place(PlayableEntityKind.Tank,center);
            Place(PlayableEntityKind.Explorer,new NavPoint(-13,-2.5));
            Place(PlayableEntityKind.Tank,unprotected);
            RebuildProvingGround();
            yield return Until(()=>ProvingPreparation&&view.Entities.Count(u=>u.Owner==LocalOwner)==3,"three units prepared");
            StartProvingGround();
            yield return Until(()=>view!=null && !view.Paused && provingGroundBattle,"battle");
            // The proving ground automatically gives each side an opening attack-move.
            // Hold the formation for the paired damage measurement and the targeting preview.
            var hold=runtime.TrySubmit(new PlayableCommand(generation,++sequence,LocalOwnerId,PlayableCommandKind.Hold,
                view.Entities.Where(unit=>unit.Owner==LocalOwner).Select(unit=>unit.Id).ToArray()));
            Require(hold.Accepted,"hold rejected");
            yield return Until(()=>view.Entities.Where(unit=>unit.Owner==LocalOwner).All(unit=>unit.Held),"formation held");
            var control=view.Entities.OrderBy(u=>AiDistance(u.Position,unprotected)).First();
            var tank=view.Entities.OrderBy(u=>AiDistance(u.Position,center)).First();
            double Hp(int id)=>view.Entities.Single(u=>u.Id==id).ExactHealth.Value;
            double initial=Hp(tank.Id),controlInitial=Hp(control.Id);
            var frameCenter=new NavPoint(-9,0);
            void CameraPose()
            {
                // The scripted local seat supplies its own target without taking desktop focus.
                localInputFocused=true;
                cameraView.orthographicSize=8.5f;
                cameraView.transform.position=world.Point(frameCenter)+new Vector3((float)profile.CameraOffsetX,(float)profile.CameraHeight,(float)profile.CameraOffsetZ);
                RememberKeyboardCamera();
            }
            CameraPose();
            var recorder=gameObject.AddComponent<HawkVideoCapture>();
            recorder.Begin(evidence);
            BeginOrbitalTarget(true,OrbitalAbilities.ProtectiveMatrix);
            float previewEnd=Time.realtimeSinceStartup+1.6f;
            while(Time.realtimeSinceStartup<previewEnd){CameraPose();padCursorGround=center;yield return null;}
            Require(CanOrbital && scanTargeting,$"targeting unavailable: input={input.CommandInputEnabled} focused={localInputFocused} menu={MenuOwnsInput} lobby={inLobby} paused={paused} targeting={scanTargeting}");
            ConfirmOrbitalTarget(center,false,0);
            Require(string.IsNullOrEmpty(abilityTargetFailure),abilityTargetFailure);
            yield return Until(()=>view.Orbital.MatrixUnits.Any(s=>s.Id==tank.Id),"pulse shielded the tank");
            var begin=view.Tick;
            Require(!view.Orbital.MatrixUnits.Any(s=>s.Id==control.Id),"late unit received initial pulse");
            void Send(PlayableCommandKind kind,NavPoint point,int[] ids=null,int ability=0)
            {
                var result=runtime.TrySubmit(new PlayableCommand(generation,++sequence,LocalOwnerId,kind,ids,point,targetId:ability));
                Require(result.Accepted,"rejected "+kind+" "+result.Status);
            }
            if(strike)Send(PlayableCommandKind.UseOrbital,new NavPoint(-7.3,.5),ability:OrbitalAbilities.NuclearStrike);
            else
            {
                Send(PlayableCommandKind.Move,new NavPoint(-12,11),new[]{tank.Id});
                Send(PlayableCommandKind.Move,new NavPoint(-11,0),new[]{control.Id});
            }
            bool crossed=false,arrived=false,hit=false;
            var rows=new List<string>{"tick,shieldedTankHP,controlTankHP,shieldedTankDistance,controlTankDistance,shieldedIds"};
            var end=Time.realtimeSinceStartup+45;
            while(view.Tick<begin+172 && Time.realtimeSinceStartup<end)
            {
                CameraPose();
                var leader=view.Entities.Single(u=>u.Id==tank.Id);
                var other=view.Entities.Single(u=>u.Id==control.Id);
                double lead=AiDistance(leader.Position,center),late=AiDistance(other.Position,center);
                bool on=view.Orbital.MatrixUnits.Any(s=>s.Id==tank.Id);
                bool off=!view.Orbital.MatrixUnits.Any(s=>s.Id==control.Id);
                crossed|=lead>ScanData.orbitalNuclearRadius && on;
                arrived|=late<ScanData.orbitalNuclearRadius && off && on;
                hit|=Math.Abs(initial-Hp(tank.Id)-ScanData.orbitalNuclearDamage*.25)<.001 &&
                     Math.Abs(controlInitial-Hp(control.Id)-ScanData.orbitalNuclearDamage)<.001;
                rows.Add(FormattableString.Invariant($"{view.Tick},{Hp(tank.Id):F3},{Hp(control.Id):F3},{lead:F3},{late:F3},{string.Join("/",view.Orbital.MatrixUnits.Select(s=>s.Id))}"));
                yield return null;
            }
            yield return recorder.Finish();
            File.WriteAllLines(Path.Combine(evidence,"timeline.csv"),rows);
            Require(view.Tick>=begin+172 && view.Orbital.MatrixUnits.Count==0,"shield did not expire");
            Require(strike?hit:crossed&&arrived,$"case {strike} damage {hit} crossed {crossed} arrived {arrived}");
            File.WriteAllText(Path.Combine(evidence,"result.txt"),$"PASS {balanceStore.SelectedId}@{balanceStore.SelectedVersion} tick {begin} damage {initial-Hp(tank.Id)} control {controlInitial-Hp(control.Id)} crossed {crossed} late {arrived}");
            Flush();Application.Quit();
        }

        private IEnumerator CaptureMatrixCrossfire()
        {
            var targetPoint=new NavPoint(-1.6,0);
            void Place(int side,NavPoint point)
            {
                var error=provingGround.PlaceUnit(side,PlayableEntityKind.Tank,point);
                if(error!=null)throw new InvalidOperationException(error);
            }
            Place(0,targetPoint);
            Place(1,new NavPoint(1.3,-3.3));
            Place(1,new NavPoint(1.6,3.8));
            RebuildProvingGround();
            float deadline=Time.realtimeSinceStartup+60;
            while((!ProvingPreparation || view.Entities.Count!=3) && Time.realtimeSinceStartup<deadline)yield return null;
            if(!ProvingPreparation || view.Entities.Count!=3)throw new InvalidOperationException("Crossfire formation not ready");
            var tank=view.Entities.Single(u=>u.Owner==LocalOwner);
            StartProvingGround();
            while(view.Paused && Time.realtimeSinceStartup<deadline)yield return null;
            // Both scenario tanks engage through the proving ground's regular opening attack-move.
            var hold=runtime.TrySubmit(new PlayableCommand(generation,++sequence,LocalOwnerId,
                PlayableCommandKind.Hold,new[]{tank.Id}));
            if(!hold.Accepted)throw new InvalidOperationException("Crossfire hold: "+hold.Status);
            void Frame()
            {
                localInputFocused=true;
                cameraView.orthographicSize=3.6f;
                cameraView.transform.position=world.Point(new NavPoint(-.35,0))+
                    new Vector3((float)profile.CameraOffsetX,(float)profile.CameraHeight,(float)profile.CameraOffsetZ);
                RememberKeyboardCamera();
            }
            Frame();
            var recorder=gameObject.AddComponent<HawkVideoCapture>();
            recorder.Begin(evidence);
            BeginOrbitalTarget(true,OrbitalAbilities.ProtectiveMatrix);
            float start=Time.realtimeSinceStartup;
            while(Time.realtimeSinceStartup-start<.8f){Frame();padCursorGround=targetPoint;yield return null;}
            ConfirmOrbitalTarget(targetPoint,false,0);
            bool north=false,south=false,seen=false,expired=false;
            var rows=new List<string>{"seconds,tick,health,remaining,sourceX,sourceY,sourceZ,age"};
            double firstHp=tank.ExactHealth.Value,lastHp=firstHp;
            int endTick=0;
            while(Time.realtimeSinceStartup-start<18)
            {
                Frame();
                var current=view.Entities.FirstOrDefault(u=>u.Id==tank.Id);
                if(current==null)break;
                lastHp=current.ExactHealth.Value;
                var shield=view.Orbital.MatrixUnits.FirstOrDefault(u=>u.Id==tank.Id);
                if(shield.Id==tank.Id)
                {
                    seen=true;
                    foreach(var hit in shield.Impacts)
                    {
                        north|=hit.Direction.Z>.3;
                        south|=hit.Direction.Z<-.3;
                        rows.Add(FormattableString.Invariant($"{Time.realtimeSinceStartup-start:F3},{view.Tick},{lastHp:F3},{shield.Remaining:F3},{hit.Direction.X:F3},{hit.Direction.Y:F3},{hit.Direction.Z:F3},{hit.Age:F3}"));
                    }
                }
                else if(seen)
                {
                    if(!expired){endTick=(int)view.Tick+18;expired=true;}
                    if(view.Tick>=endTick)break;
                }
                yield return null;
            }
            yield return recorder.Finish();
            File.WriteAllLines(Path.Combine(evidence,"contacts.csv"),rows);
            if(!north||!south||!expired||lastHp>=firstHp)throw new InvalidOperationException($"Crossfire north={north}, south={south}, expired={expired}, hp={lastHp}/{firstHp}");
            File.WriteAllText(Path.Combine(evidence,"result.txt"),$"PASS {balanceStore.SelectedId}@{balanceStore.SelectedVersion} crossfire north/south, shield expired, HP {firstHp} -> {lastHp}");
            Flush();Application.Quit();
        }

        private static double AiDistance(NavPoint a,NavPoint b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));
    }
}
#endif
