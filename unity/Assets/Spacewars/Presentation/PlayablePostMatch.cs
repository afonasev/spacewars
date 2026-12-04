using System.Linq;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private PostMatchResultsView postMatch;
        private bool resultOverview,finishConfirmation;
        private Button finishMatch,surrenderMatch;
        private string surrenderOwner, pendingLanSurrender;
        private MatchResult personalSurrenderResult;
        private double? finalDepartureReadDeadline;
        private PlayableBootstrap SurrenderSeat => (LanMatch ? lanMenuSeat : localPauseOwner) ?? this;
        private bool CanSurrender => (LanMatch || matchSetup?.Participants?.Count(participant => participant.Human) > 1) &&
            !spectatorMode && pendingLanSurrender == null && paused && !restarting && provingGround == null &&
            matchSetup?.Spectator == false && SurrenderSeat.view is { Outcome: PlayableMatchOutcome.Playing, OwnerEliminated: false };
        private bool ViewingField => spectatorMode || view?.OwnerEliminated == true || (localCoordinator ?? this).resultOverview;
        private bool ResultsVisible=>postMatch!=null&&postMatch.Root.style.display.value==DisplayStyle.Flex;
        private void CreatePostMatchActions()
        {
            finishMatch=OrbitalTheme.Action("Завершить матч",()=>{if(!finishConfirmation){finishConfirmation=true;finishMatch.text="Подтвердить завершение";return;}runtime?.RequestFinish();},"pause-finish");modalCard.Add(finishMatch);
            surrenderMatch=OrbitalTheme.Action("Сдаться",()=>{
                var seat=SurrenderSeat;
                if(!CanSurrender)return;
                if(surrenderOwner!=seat.view.OwnerId){surrenderOwner=seat.view.OwnerId;surrenderMatch.text="Подтвердить сдачу";return;}
                if((RemoteMatch?LanGuest.Surrender(surrenderOwner):runtime?.RequestSurrender(surrenderOwner))==true){
                    if (LanMatch) pendingLanSurrender = surrenderOwner;
                    surrenderOwner=null;Pause(false);
                }
            },"pause-surrender");
            modalCard.Add(surrenderMatch);
            surrenderMatch.style.display=DisplayStyle.None;
        }
        private void ResetPostMatch(){surrenderOwner=pendingLanSurrender=null;personalSurrenderResult=null;finalDepartureReadDeadline=null;postMatch?.Root.RemoveFromHierarchy();postMatch=null;resultOverview=finishConfirmation=false;if(finishMatch!=null)finishMatch.text="Завершить матч";}
        private void UpdatePostMatch()
        {
            if(localCoordinator!=null)return;
            if(campaignConfiguration!=null){finishMatch.style.display=surrenderMatch.style.display=DisplayStyle.None;return;}
            bool canSurrender=CanSurrender;
            surrenderMatch.style.display=canSurrender?DisplayStyle.Flex:DisplayStyle.None;
            if(!canSurrender||surrenderOwner!=SurrenderSeat.view.OwnerId){surrenderOwner=null;surrenderMatch.text="Сдаться";}
            finishMatch.style.display=!LanMatch&&view.Outcome==PlayableMatchOutcome.Playing&&paused&&!restarting?DisplayStyle.Flex:DisplayStyle.None;
            if (pendingLanSurrender != null && personalSurrenderResult == null)
            {
                personalSurrenderResult = runtime?.SurrenderResult(pendingLanSurrender);
                if (RemoteMatch && LanGuest.SurrenderResults.TryGetValue(
                    System.Array.FindIndex(lanParticipants, participant => participant.Id == pendingLanSurrender), out var snapshot))
                    personalSurrenderResult = snapshot.Materialize(profile, matchSetup);
            }
            var matchResult = CurrentMatchResult;
            // A terminal surrender report can be published just ahead of the common result.
            if (matchResult == null && personalSurrenderResult?.WinnerTeam != null) return;
            var result=personalSurrenderResult ?? matchResult;
            if(result==null||restarting||returningToLobby)return;
            if(postMatch==null)
            {
                if (WaitingForFinalDepartureLine(matchResult) ||
                    matchResult != null && !RemoteMatch && WaitingForAiDefeatLine(matchResult)) return;
                postMatch=new PostMatchResultsView(result,()=>{ClosePostMatchOverview();},()=>{if(pendingLanSurrender!=null)LeaveSurrenderResults();else ReturnToMainMenu();},Restart,
                    p=>matchSetup?.Participants!=null||matchSetup?.Foundry==true?matchSetup.ParticipantName(p.Slot):matchSetup!=null?(p.IsAi?matchSetup.MatchAiName:matchSetup.MatchHumanName):p.IsAi?"ИИ":"Игрок",
                    p=>matchSetup!=null?MatchPaint(p.Owner):PostMatchResultsView.Palette[p.Slot],
                    f=>f.Kind==MatchFactKind.AiDecision||f.Kind==MatchFactKind.ResearchOrdered||f.Kind==MatchFactKind.RefineryUpgradeOrdered?PostMatchResultsView.FactLabel(f):f.Kind==MatchFactKind.UnitOrdered?UnitName((PlayableEntityKind)f.EntityKind):BuildingName((PlayableBuildingKind)f.EntityKind),
                    f=>f.Kind==MatchFactKind.AiDecision||f.Kind==MatchFactKind.ResearchOrdered||f.Kind==MatchFactKind.RefineryUpgradeOrdered?"◆":f.Kind==MatchFactKind.UnitOrdered?UnitSymbol((PlayableEntityKind)f.EntityKind):"⬡");
                if(LanMatch)
                {
                    postMatch.Root.Q<Button>("result-menu").text=pendingLanSurrender!=null?SurrenderResultExitLabel():"В комнату";
                    if (pendingLanSurrender != null)
                    {
                        postMatch.Root.Q<Button>("result-overview").style.display = DisplayStyle.None;
                        postMatch.Root.Q<Button>("result-menu").style.width = 180;
                        if (!result.WinnerTeam.HasValue)
                            postMatch.Root.Q<Label>("result-title").text = "Результаты на момент сдачи";
                    }
                    postMatch.Root.Q<Button>("result-repeat").style.display=DisplayStyle.None;
                }
                AddSaveReplayButton(postMatch);
                root.Add(postMatch.Root);ShowPostMatch();
            }
        }
        private bool WaitingForFinalDepartureLine(MatchResult result)
        {
            if (result?.WinnerTeam == null || result.VictoryReason is not
                (MatchVictoryReason.Surrender or MatchVictoryReason.Disconnected or MatchVictoryReason.Destruction) ||
                matchChat == null) return false;

            double now = Time.unscaledTimeAsDouble;
            if (!finalDepartureReadDeadline.HasValue)
            {
                double deadline = now;
                foreach (var fact in result.Facts)
                {
                    if (fact.Tick != result.Tick || fact.Kind is not
                        (MatchFactKind.PlayerDefeated or MatchFactKind.PlayerLeft or MatchFactKind.PlayerDisconnected)) continue;
                    int slot = (int)fact.Owner;
                    // The frozen result can reach the local HUD before its matching field frame.
                    if (!RemoteMatch) matchChat.AnnounceDeparture(slot, now);
                    deadline = System.Math.Max(deadline, matchChat.DepartureReadDeadline(slot));
                }
                finalDepartureReadDeadline = deadline;
            }
            return now < finalDepartureReadDeadline.Value;
        }

        private bool ReturnFromResultOverview()
        {
            var coordinator = localCoordinator ?? this;
            if (!coordinator.resultOverview) return false;
            coordinator.CloseMap();
            coordinator.ShowPostMatch();
            return true;
        }

        private void ClosePostMatchOverview(){resultOverview=true;paused=menuPaused=false;postMatch.Root.style.display=DisplayStyle.None;foreach(var seat in localPresentations){seat.root.style.display=DisplayStyle.Flex;seat.ExpandLocalMenu(false);}menuNavigation.SetScope(null);root.Focus();}
        private void ShowPostMatch(){if(postMatch==null)return;resultOverview=false;foreach(var seat in localPresentations)seat.root.style.display=seat==this?DisplayStyle.Flex:DisplayStyle.None;ExpandLocalMenu(true);postMatch.Root.style.display=DisplayStyle.Flex;menuNavigation.SetScope(postMatch.Root,()=>{if(pendingLanSurrender!=null)LeaveSurrenderResults();else ClosePostMatchOverview();},postMatch.FirstTab);}
    }
}
