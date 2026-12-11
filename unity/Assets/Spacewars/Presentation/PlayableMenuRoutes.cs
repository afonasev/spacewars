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
            },LocalControlSettings,true);
        }
        private VisualElement CreateMatchMenuCard(string name)
        {
            var card = new VisualElement { name = name };
            card.AddToClassList("orbital-match-menu");
            card.style.width = 440;
            card.style.maxWidth = Length.Percent(92);
            card.style.paddingLeft = card.style.paddingRight = 0;
            card.style.paddingTop = card.style.paddingBottom = 0;
            return card;
        }

        private void StyleMatchMenuAction(Button action)
        {
            action.AddToClassList("orbital-command-post-action");
            if (action.Q<NativeControllerGlyph>("match-confirm-glyph") == null)
            {
                var hint = new NativeControllerGlyph("A", () => MenuPad, false) { name = "match-confirm-glyph" };
                hint.style.position = Position.Absolute;
                hint.style.right = 12;
                hint.style.top = Length.Percent(50);
                hint.style.marginTop = -14;
                hint.style.marginRight = 0;
                action.style.position = Position.Relative;
                action.style.paddingRight = 50;
                action.Add(hint);
            }
            action.style.marginRight = 0;
            action.style.alignSelf = Align.Stretch;
            action.style.height = action.style.minHeight = 54;
            action.style.fontSize = 22;
            action.style.unityFontStyleAndWeight = FontStyle.Bold;
            action.style.marginBottom = 4;
            action.style.backgroundColor = Color.clear;
            action.style.color = Ink;
            action.style.borderLeftWidth = 4;
            action.style.borderRightWidth = action.style.borderTopWidth = action.style.borderBottomWidth = 0;
            action.style.borderLeftColor = action.style.borderRightColor = action.style.borderTopColor = action.style.borderBottomColor = Color.clear;
            action.RegisterCallback<FocusInEvent>(_ => FocusMatchMenuAction(action, true));
            action.RegisterCallback<FocusOutEvent>(_ => FocusMatchMenuAction(action, false));
            action.RegisterCallback<PointerEnterEvent>(_ => FocusMatchMenuAction(action, true));
            action.RegisterCallback<PointerLeaveEvent>(_ => FocusMatchMenuAction(action, action.focusController?.focusedElement == action));
            FocusMatchMenuAction(action, false);
        }

        private static void FocusMatchMenuAction(Button action, bool active)
        {
            Color fill = active ? new Color(.015f,.29f,.27f,.92f) : Color.clear;
            Color edge = active ? Cyan : Color.clear;
            action.style.backgroundColor = fill;
            action.style.color = active ? Color.white : Ink;
            action.style.borderLeftColor = edge;
            action.style.borderRightColor = action.style.borderTopColor = action.style.borderBottomColor = Color.clear;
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
