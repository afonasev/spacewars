using System.Collections.Generic;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private readonly Queue<int> remarkHistory = new();
        private double remarkElapsed, nextRemarkAt;
        private double? remarkClock;
        private PlayableProfile remarkProfile;
        private PlayableProfileData remarkSettings;
        private static readonly int[] AttackLines = {6,7};
        private static readonly int[] RetakeLines = {6,7,8};
        private static readonly int[] WinLines = {4,5};
        private static readonly int[] LossLines = {0,1,3};
        private static readonly int[] HelpLines = {0,1,2};

        private void ResetBotRemarks()
        {
            remarkClock=null;
            remarkElapsed=nextRemarkAt=0;
            remarkHistory.Clear();
            remarkProfile=null;
        }

        private void PresentBotRemark() => PresentFreshRemark(runtime?.TakePublicRemark());

        private void PresentFreshRemark(BotRemark pending)
        {
            if (runtime==null || view==null || view.Generation!=runtime.Generation || view.Paused || paused ||
                inLobby || preparing || restarting || returningToLobby || quitting || ResultsVisible ||
                view.Outcome!=PlayableMatchOutcome.Playing || campaignConfiguration!=null)
            { remarkClock=null; return; }
            var profile=view.ActiveProfile??PlayableProfile.Default;
            if (!ReferenceEquals(remarkProfile,profile))
            {
                remarkSettings=profile.CopyData();
                if (remarkProfile==null) nextRemarkAt=remarkSettings.banterInterval;
                remarkProfile=profile;
            }
            double now=Time.unscaledTimeAsDouble;
            if (remarkClock.HasValue) remarkElapsed+=now-remarkClock.Value;
            remarkClock=now;
            if (pending==null || pending.Tick<view.Tick-30 || remarkElapsed<nextRemarkAt ||
                now<defeatReadUntil || gameplayAudio?.VoiceChannelBusy==true) return;
            int index=ChooseRemark(pending.Kind,remarkSettings);
            if (index<0) return;
            var line=BotBanterLines.All[index];
            if (!matchChat.SendAiPublicLine(pending.Speaker,line.Text,now)) return;
            var clip=Resources.Load<AudioClip>("Sfx/Voice/"+line.Key);
            gameplayAudio?.Speech?.PlayBanter(line.Key,now);
            nextRemarkAt=remarkElapsed+(clip?clip.length:0)+remarkSettings.banterInterval;
            remarkHistory.Enqueue(index);
            while(remarkHistory.Count>remarkSettings.banterHistory) remarkHistory.Dequeue();
        }

        private int ChooseRemark(BotRemarkKind kind,PlayableProfileData data)
        {
            bool aggressive=kind==BotRemarkKind.Attack || kind==BotRemarkKind.Retake;
            if (aggressive && data.banterChallenge>0 && !remarkHistory.Contains(9) &&
                greetingRandom.NextDouble()*(100-data.banterEaster+data.banterEaster*data.banterChallenge)<data.banterEaster*data.banterChallenge) return 9;
            var pool=kind switch {
                BotRemarkKind.Attack=>AttackLines, BotRemarkKind.Retake=>RetakeLines,
                BotRemarkKind.Defended=>WinLines, BotRemarkKind.Help=>HelpLines, _=>LossLines
            };
            double Weight(int index)=>remarkHistory.Contains(index)?0:index switch {
                0=>data.banterPlayed,1=>data.banterMove,2=>data.banterCover,3=>data.banterLucky,
                4=>data.banterAll,5=>data.banterRetry,6=>data.banterTurn,7=>data.banterMercy,8=>data.banterTower,_=>0
            };
            double total=0;
            foreach(var index in pool) total+=Weight(index);
            double pick=greetingRandom.NextDouble()*total;
            foreach(var index in pool) { pick-=Weight(index); if(pick<0)return index; }
            return -1;
        }
    }
}
