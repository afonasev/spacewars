using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private NativeMenuNavigation menuNavigation;
        private VisualElement childMenu;
        private Button pauseSettings,pauseMain;
        private bool returningToMain;
        private bool MenuOwnsInput=>inLobby||preparing||menuPaused||paused&&replayPlayback==null&&!ProvingPreparation||childMenu!=null||ModalVisible()||ResultsVisible;
        // The coordinator alone owns the OS cursor across all split-screen seats.
        private bool MouseCursorVisible
        {
            get
            {
                var navigation=(localPauseOwner??this).menuNavigation;
                if(navigation?.Active==true)return !navigation.UsingGamepad||navigation.CurrentGamepad?.added!=true;
                if(inLobby||preparing||returningToLobby||matchSetup?.Spectator==true||paused||restarting||quitting)return true;
                if(input!=null)
                {
                    var seats=localPresentations.Count>0?localPresentations.ToArray():new[]{this};
                    bool mousePlayer=seats.Any(seat=>seat.SeatUsesKeyboard&&(seat.input?.AssignedMouse??Mouse.current)?.added==true&&!seat.PadControlsCursor);
                    return !seats.Any(seat=>seat.PadControlsCursor)||mousePlayer;
                }
                var humans=matchSetup?.Participants?.Where(p=>p.Human).ToArray();
                if(humans==null||humans.Length==0)return !battleController;
                if(humans.All(p=>p.DeviceId>0))return false;
                // A solo seat supports switching between keyboard/mouse and gamepad.
                return humans.Length!=1||!battleController;
            }
        }
        private void LateUpdate()
        {
            if(root!=null)SyncSystemCursor();
            UpdateAtmosphere();
        }
        private void OpenPauseSettings()
        {
            if(!paused)return;modal.style.display=DisplayStyle.None;
            childMenu=NativeSettingsView.Open(root,menuNavigation,()=>{
                childMenu=null;modal.style.display=DisplayStyle.Flex;
                if (replayPlayback != null) FocusReplayMenu(replayMenuSettings);
                else menuNavigation.SetScope(modalCard,()=>Pause(false),pauseSettings);
            },LocalControlSettings);
        }
        private VisualElement CreateMatchMenuCard(string name)
        {
            var card = new VisualElement { name = name };
            card.AddToClassList("orbital-match-menu");
            card.style.width = 540;
            card.style.maxWidth = Length.Percent(100);
            card.style.paddingLeft = card.style.paddingRight = 30;
            card.style.paddingTop = card.style.paddingBottom = 28;
            StyleRegion(card);
            return card;
        }

        private static void StyleMatchMenuAction(Button action)
        {
            action.style.marginRight = 0;
            action.style.height = action.style.minHeight = 44;
            action.style.fontSize = 18;
            action.style.marginBottom = 7;
        }

        private void ReturnToMainMenu()
        {
            if(provingGround!=null){ExitProvingGround();return;}
            if(localCoordinator!=null){localCoordinator.ReturnToMainMenu();return;}
            returningToMain=true;ReturnToLobby();
        }
        private void TickMenuInput()
        {
            bool frozenField = LanFieldFrozen && !chatOpen && LanGuest?.LostAt.HasValue != true;
            bool owned=MenuOwnsInput;var owner=localPauseOwner??this;owner.menuNavigation?.Tick();
            if(!owned&&!MenuOwnsInput&&!SeatUsesKeyboard&&localInputFocused&&Keyboard.current?.escapeKey.wasPressedThisFrame==true){if(orbitalOpen){CloseOrbital();return;}PauseFrom(this,true);menuNavigation?.UseKeyboardMouse();return;}
            if(!owned&&!MenuOwnsInput||frozenField&&LanFieldFrozen){var pressed=localPresentations.FirstOrDefault(seat=>(seat==this||frozenField)&&seat.SeatPad?.startButton.wasPressedThisFrame==true);if(pressed!=null){PauseFrom(pressed,true);pressed.menuNavigation?.UseGamepad();}else if(localPresentations.Count==0&&MenuPad?.startButton.wasPressedThisFrame==true){Pause(true);menuNavigation?.UseGamepad();}}
        }
        private NativeBalanceStore balanceStore;
        private void EnsureBalanceStore(){if(balanceStore!=null)return;string path=null;
#if DEVELOPMENT_BUILD || UNITY_EDITOR
            if(earlyScoutOutput!=null)path=System.IO.Path.Combine(earlyScoutOutput,"native-balance.json");
            var detailArgs=System.Environment.GetCommandLineArgs();int detailIndex=System.Array.IndexOf(detailArgs,"-mapModelDetailEvidence");
            int yardIndex=System.Array.IndexOf(detailArgs,"-crossingYardEvidence");
            if(yardIndex>=0&&yardIndex+1<detailArgs.Length)path=System.IO.Path.Combine(detailArgs[yardIndex+1],"native-balance.json");
            if(detailIndex>=0&&detailIndex+1<detailArgs.Length)path=System.IO.Path.Combine(detailArgs[detailIndex+1],"native-balance.json");
            if(evidence!=null&&System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-hawkFlightEvidence")>=0)path=System.IO.Path.Combine(evidence,"native-balance.json");
            if(evidence!=null&&(System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-provingGroundEvidence")>=0||System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-matrixVideo")>=0))path=System.IO.Path.Combine(evidence,"native-balance.json");
            if(evidence!=null&&System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-fleetFinishEvidence")>=0)path=System.IO.Path.Combine(evidence,"native-balance.json");
            if(orbitalEvidence!=null)path=System.IO.Path.Combine(orbitalEvidence,"native-balance.json");
            if(routePerformanceEvidence&&evidence!=null&&System.Array.IndexOf(System.Environment.GetCommandLineArgs(),"-sixPlayerPerformanceEvidence")>=0)path=System.IO.Path.Combine(evidence,"native-balance.json");
#endif
            balanceStore=NativeBalanceStore.ForApplication(profile,path);
        }
        private void OpenLaboratory()
        {
            if(!inLobby||preparing)return;
            try{
                EnsureBalanceStore();nativeMainMenu.ScreenRoot.style.display=DisplayStyle.None;
                laboratoryPage=new NativeBalanceView(root,menuNavigation,balanceStore,()=>{
                    childMenu=null;nativeMainMenu.RestoreFocus(nativeMainMenu.ScreenRoot.Q<Button>("main-laboratory"));
                },openProvingGround:OpenProvingGround);childMenu=laboratoryPage.Page;
            }catch(System.Exception e){Debug.LogException(e);notice="Не удалось открыть лабораторию: "+e.Message;}
        }
        private void RebindPresentation()
        {
            if(view?.ActiveProfile==null||ReferenceEquals(profile,view.ActiveProfile))return;
            profile=view.ActiveProfile;world.Rebind(profile);SharedChat?.Rebind(profile); // Shared route service rebinds its solver cache from authority publication.
        }
        private void CloseChildMenu()
        {childMenu?.RemoveFromHierarchy();childMenu=null;}
    }
}
