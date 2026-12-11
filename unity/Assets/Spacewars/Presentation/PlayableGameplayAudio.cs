using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using Spacewars.Runtime;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private GameplayAudioPlayer gameplayAudio;
        private PlayableRuntime audioRuntime;
        private readonly List<GameplayAudioScreen> audioScreens=new List<GameplayAudioScreen>();
        private GameplayAudioPlayer SharedAudio=>(localCoordinator??this).gameplayAudio;
        private void InitializeGameplayAudio()
        {
            if(NativeSilentStartup.SuppressPlayback||localCoordinator!=null||gameplayAudio)return;
            gameplayAudio=gameObject.AddComponent<GameplayAudioPlayer>();gameplayAudio.Initialize();
        }
        private void AudioCommand(PlayableCommand command,bool accepted,GameplayAudioPlayer.RadioOrder order)=>SharedAudio?.Command(command,accepted,order);
        private void UpdateGameplayAudio()
        {
            if(localCoordinator!=null||!gameplayAudio)return;
            BindGameplayAudioRuntime();
            if(inLobby||preparing||returningToLobby||restarting||quitting||ResultsVisible)
            {
                if(gameplayAudio.Speech?.FarewellPlaying(Time.unscaledTimeAsDouble)==true)
                    gameplayAudio.Speech.ResetSpeech();
            }
            bool active=!inLobby&&!preparing&&!returningToLobby&&!restarting&&!quitting&&!paused&&(replayPlayback!=null||RemoteMatch||runtime!=null&&!runtime.IsStopped&&runtime.Result==null)&&view!=null&&!view.Paused&&string.IsNullOrEmpty(view.Failure);
            audioScreens.Clear();
            if(active)
            {
                if(localPresentations.Count==0)AddAudioScreen(this);
                else foreach(var seat in localPresentations)AddAudioScreen(seat);
            }
            gameplayAudio.Tick(audioScreens,active,Time.unscaledDeltaTime);
            gameplayAudio.PresentationState(view?.Generation??generation,active,paused||view?.Paused==true,
                runtime?.Result!=null&&(campaignConfiguration!=null||ResultsVisible||resultOverview));
        }
        private void BindGameplayAudioRuntime()
        {
            if(!gameplayAudio||ReferenceEquals(audioRuntime,runtime))return;
            gameplayAudio.ResetAudio();
            audioRuntime=runtime;
        }

        private readonly List<AiCommunication> lanAlliedSpeech = new List<AiCommunication>();

        private void ReceiveLanAiCommunications()
        {
            foreach (var phrase in lanGuest.DrainAiChat())
            {
                if (view != null) PresentAiCommunication(phrase);
                if (phrase.AlliedOrder && phrase.VoiceKey != null) lanAlliedSpeech.Add(phrase);
            }
            var frames = lanGuest.Frames;
            if (frames == null || frames.Length == 0) return;
            var frame = frames[0];
            lanAlliedSpeech.RemoveAll(phrase => phrase.Generation != frame.Generation ||
                phrase.Tick < frame.Tick && !frames.Any(seat => seat.AlliedOrders != null &&
                    seat.AlliedOrders.Any(order => order.Id == phrase.AlliedOrderId)));
        }

        private void AddAudioScreen(PlayableBootstrap seat)
        {
            if(seat.view==null||!seat.cameraView)return;
            var right=seat.cameraView.transform.right;
            IReadOnlyList<AiCommunication> communications = Array.Empty<AiCommunication>();
            if (!seat.IsChatSpectator || !LanMatch && seat.spectatorPerspective.HasValue)
            {
                if (runtime != null) communications = runtime.AiCommunications(seat.view.OwnerId);
                else if (LanGuest != null) communications = lanAlliedSpeech;
            }
            audioScreens.Add(new GameplayAudioScreen(seat.view,seat.Ground(seat.SeatScreenCenter),
                new NavPoint(right.x,right.z),seat.selection,communications,
                seat.spectatorMode&&!seat.spectatorPerspective.HasValue));
        }
    }
    public sealed partial class OfflineTwoLocalBootstrap
    {
        private GameplayAudioPlayer gameplayAudio;
        private PlayableRuntime audioRuntime;
        private readonly List<GameplayAudioScreen> audioScreens=new List<GameplayAudioScreen>();
        private void UpdateGameplayAudio()
        {
            if(!gameplayAudio)return;
            if(!ReferenceEquals(audioRuntime,runtime)){gameplayAudio.ResetAudio();audioRuntime=runtime;}
            bool active=session!=null&&!session.Paused&&runtime!=null&&!runtime.IsStopped&&runtime.Result==null;
            audioScreens.Clear();
            if(active)for(int i=0;i<views.Length;i++)
            {
                var v=views[i];if(v?.View==null||!v.Camera)continue;
                var right=v.Camera.transform.right;
                audioScreens.Add(new GameplayAudioScreen(v.View,Ground(i,v.Camera.pixelRect.center),new NavPoint(right.x,right.z),v.Selection,runtime.AiCommunications(v.View.OwnerId)));
            }
            gameplayAudio.Tick(audioScreens,active,Time.unscaledDeltaTime);
            gameplayAudio.PresentationState(views.Length>0?views[0]?.View?.Generation??0:0,active,session?.Paused==true,runtime?.Result!=null);
        }
    }
}
