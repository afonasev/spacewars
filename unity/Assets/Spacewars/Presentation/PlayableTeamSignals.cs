using System;
using System.Collections.Generic;
using System.Linq;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private bool signalWheelOpen,signalWheelPad,signalStickReady;
        private long signalAudioBaselineTick=-1;
        private long signalGeneration=-1,signalObservedTick=-1;private double signalObservedAt;
        private NavPoint signalPoint;private Vector2 signalWheelCentre;
        private VisualElement signalWorldLayer,signalModalPanel,signalHints;
        private TeamSignalWheel signalWheel;
        private readonly HashSet<long> heardTeamSignals=new HashSet<long>();
        private bool CanSignal=>!scanTargeting&&!orbitalOpen&&view!=null&&!view.OwnerEliminated&&!spectatorMode&&matchSetup?.Spectator!=true&&!paused&&!chatOpen&&!MenuOwnsInput&&!ProvingPreparation&&input?.CommandInputEnabled==true&&view.Outcome==PlayableMatchOutcome.Playing&&localInputFocused;
        private void EnsureTeamSignalUi()
        {
            if(signalWorldLayer!=null)return;
            signalWorldLayer=new VisualElement{name="team-signal-world",pickingMode=PickingMode.Ignore};signalWorldLayer.style.position=Position.Absolute;signalWorldLayer.style.left=signalWorldLayer.style.right=signalWorldLayer.style.top=signalWorldLayer.style.bottom=0;
            signalWorldLayer.generateVisualContent+=DrawTeamSignals;root.Add(signalWorldLayer);
            signalModalPanel=new VisualElement{name="team-signal-modal"};signalModalPanel.style.position=Position.Absolute;signalModalPanel.style.left=signalModalPanel.style.right=signalModalPanel.style.top=signalModalPanel.style.bottom=0;signalModalPanel.style.display=DisplayStyle.None;
            signalModalPanel.RegisterCallback<PointerDownEvent>(e=>e.StopPropagation());signalModalPanel.RegisterCallback<PointerUpEvent>(e=>e.StopPropagation());signalModalPanel.RegisterCallback<KeyDownEvent>(e=>e.StopPropagation());
            signalWheel=new TeamSignalWheel();signalModalPanel.Add(signalWheel);
            signalHints=new VisualElement{name="team-signal-hints",pickingMode=PickingMode.Ignore};signalHints.style.position=Position.Absolute;signalHints.style.flexDirection=FlexDirection.Row;signalHints.style.justifyContent=Justify.SpaceBetween;
            var surface=OrbitalTheme.Panel;surface.a=1;signalHints.style.backgroundColor=surface;
            signalHints.style.paddingLeft=signalHints.style.paddingRight=RadialCardProfile.Load().padding;
            signalHints.style.borderTopLeftRadius=signalHints.style.borderTopRightRadius=signalHints.style.borderBottomLeftRadius=signalHints.style.borderBottomRightRadius=8;
            signalHints.style.borderTopWidth=signalHints.style.borderBottomWidth=signalHints.style.borderLeftWidth=signalHints.style.borderRightWidth=1;
            signalHints.style.borderTopColor=signalHints.style.borderBottomColor=signalHints.style.borderLeftColor=signalHints.style.borderRightColor=OrbitalTheme.Line;
            signalModalPanel.Add(signalHints);root.Add(signalModalPanel);
        }
        private bool OpenTeamSignal(Vector2 screen,bool pad)
        {
            if(!CanSignal||TacticalRosterOnly||!cameraView.pixelRect.Contains(screen))return false;
            int map=pad&&mapOpen?2:MapAt(screen);if(map==3||map==0&&!pad&&OverUi(screen))return false;
            signalPoint=pad&&mapOpen?padCursorGround:map>0?MapGround(map,screen):Ground(screen);
            var at=pad&&mapOpen?tacticalMap.LocalToWorld(tacticalMap.Point(padCursorGround))-root.worldBound.position:PanelPoint(screen);
            BeginSignalWheel(at,pad);
            ShowSignalStage(SignalStage.Kind);
            return true;
        }

        private void BeginSignalWheel(Vector2 at, bool pad)
        {
            EnsureTeamSignalUi();signalWheelPad=pad;signalStickReady=false;
            float size=(float)profile.TeamSignalWheelPixels;var bounds=root.contentRect;
            float hintHeight=RadialCardProfile.Load().actionHeight+8,hintWidth=Mathf.Min(RadialCardProfile.Load().width+40,bounds.width-24);
            signalHints.style.width=hintWidth;signalHints.style.height=hintHeight;
            var placed=RadialViewportLayout.Fit(new Rect(at.x-hintWidth/2,at.y-size/2,hintWidth,size+hintHeight+RadialViewportLayout.Gap),bounds.size,AuxiliaryMapObstacle());
            signalWheelCentre=new Vector2(placed.center.x,placed.y+size/2);
            signalWheel.style.width=signalWheel.style.height=size;signalWheel.style.left=signalWheelCentre.x-size/2;signalWheel.style.top=placed.y;
            signalHints.style.left=placed.x;signalHints.style.top=placed.y+size+RadialViewportLayout.Gap;
            battleGestures.SetMode(battleGestures.Mode); // Drop pending holds; restoring input requires neutral release.
            signalWheelOpen=true;signalModalPanel.style.display=DisplayStyle.Flex;signalModalPanel.BringToFront();root.Focus();input.ClearMode();
        }

        private bool CancelTeamSignal()
        {
            if(!signalWheelOpen)return false;
            signalWheelOpen=false;
            signalModalPanel.style.display=DisplayStyle.None;
            signalWheel.style.display=DisplayStyle.Flex;
            signalOrderChoices=Array.Empty<PlayableAlliedOrder>();
            signalEditing=null;
            signalTransferPreview=null;
            signalStage=SignalStage.Kind;
            root.Focus();
            return true;
        }

        private void SendOrdinarySignal(TeamSignalKind kind)
        {
            var command=kind==TeamSignalKind.Attack?PlayableCommandKind.SignalAttack:kind==TeamSignalKind.Defend?PlayableCommandKind.SignalDefend:PlayableCommandKind.SignalRecon;
            // Positional communication carries no selected entity IDs.
            if (!SendInternetTeamSignal(command, signalPoint)) Submit(command,Array.Empty<int>(),signalPoint);
            CancelTeamSignal();
        }

        private bool SendInternetTeamSignal(PlayableCommandKind command, NavPoint point)
        {
            var host = (localCoordinator ?? this).lanHost;
            var guest = LanGuest;
            if (host?.InternetMode != true && guest?.InternetMode != true) return false;
            var order = new PlayableCommand(generation, 0, LocalOwnerId, command, Array.Empty<int>(), point);
            bool sent = host != null
                ? host.SendInternetSignal(order, (int)view.Owner, view.Team)
                : guest.Submit(order).Status == PlayableCommandStatus.Accepted;
            if (!sent) notice = "Не удалось отправить сигнал.";
            return true;
        }

        private bool SignalPointer(Vector2 at,bool left,bool down,bool alt)
        {
            if(signalWheelOpen)
            {
                if(!signalWheelPad)
                {
                    if(signalStage==SignalStage.Transfer)
                    {
                        signalTransferPreview=MapAt(at)==2?MapGround(2,at):(NavPoint?)null;
                        if(down){if(left)ConfirmSignalTransfer();else SignalBack();}
                    }
                    else
                    {
                        signalWheel.Choose(PanelPoint(at)-signalWheelCentre,(float)profile.TeamSignalWheelPixels*.20f);
                        if(down){if(left)ConfirmSignalStage();else SignalBack();}
                    }
                }
                return true;
            }
            if(left&&down&&!alt&&TryOpenAlliedOrder(at,false))return true;
            if(!alt||!left||!down)return false;
            if(CanSignal){battleController=false;OpenTeamSignal(at,false);return true;}return false;
        }
        private bool PollTeamSignalPad(Gamepad pad)
        {
            if(signalWheelOpen){
                if(pad.startButton.wasPressedThisFrame){CancelTeamSignal();(localCoordinator??this).PauseFrom(this,true);return true;}
                if(!signalWheelPad)return true;
                var stick=pad.leftStick.ReadValue();if(stick.magnitude<=NativeDevicePreferences.Deadzone)signalStickReady=true;
                if(signalStage==SignalStage.Transfer)
                {
                    MovePadMapCursor(signalStickReady?stick:Vector2.zero);
                    var rect=tacticalMap.contentRect;
                    var point=tacticalMap.Point(padCursorGround);
                    padCursorGround=tacticalMap.Ground(new Vector2(Mathf.Clamp(point.x,0,rect.width),Mathf.Clamp(point.y,0,rect.height)));
                    RenderOrdinaryPadCursor();
                    signalTransferPreview=padCursorGround;
                    if(pad.buttonEast.wasPressedThisFrame)SignalBack();
                    else if(pad.buttonSouth.wasPressedThisFrame)ConfirmSignalTransfer();
                    return true;
                }
                signalWheel.Choose(signalStickReady?new Vector2(stick.x,-stick.y):Vector2.zero,NativeDevicePreferences.Deadzone);
                if(pad.buttonEast.wasPressedThisFrame)SignalBack();else if(pad.buttonSouth.wasPressedThisFrame)ConfirmSignalStage();
                return true;
            }
            if(!CanSignal)return false;
            Vector2 at=padCursorInitialized?battleCursor:SeatScreenCenter;
            if(pad.buttonSouth.wasPressedThisFrame&&TryOpenAlliedOrder(at,true)){battleController=true;return true;}
            if(!pad.dpad.down.wasPressedThisFrame)return false;
            battleController=true;
            return OpenTeamSignal(at,true);
        }
        private double TeamSignalTick=>view.Tick+(paused?0:Math.Min(1,Math.Max(0,Time.unscaledTimeAsDouble-signalObservedAt)*30));
        private IEnumerable<PlayableTeamSignal> ProjectLocalTeamSignals()
        {
            if (!SignalPerspectiveActive || view.OwnerEliminated) return Array.Empty<PlayableTeamSignal>();
            var confirmed = view.TeamSignals;
            var host = (localCoordinator ?? this).lanHost;
            if (host?.InternetMode == true) return confirmed.Concat(host.InternetSignals(generation, view.Team, view.Tick));
            if (LanGuest == null) return confirmed;
            if (LanGuest.InternetMode) return confirmed.Concat(LanGuest.InternetSignals(generation, view.Team, view.Tick));
            var lifetime = (long)Math.Round(profile.TeamSignalLifetimeSeconds * 30);
            var direct = LanGuest.DirectSignals(view.Team, view.Tick, lifetime);
            return confirmed.Concat(direct.Where(signal => !confirmed.Any(marker =>
                marker.Author == signal.Author && marker.Kind == signal.Kind && marker.Point.Equals(signal.Point))));
        }
        private void UpdateTeamSignalPresentation()
        {
            if(root==null||view==null)return;EnsureTeamSignalUi();
            if(signalGeneration!=view.Generation){signalGeneration=view.Generation;heardTeamSignals.Clear();CancelTeamSignal();}
            if(signalObservedTick!=view.Tick){signalObservedTick=view.Tick;signalObservedAt=Time.unscaledTimeAsDouble;}
            if(!CanSignal||signalWheelPad&&(SeatPad==null||!SeatPad.added))CancelTeamSignal();
            if(signalWheelOpen&&!signalWheelPad)
            {
                var mouse=input.AssignedMouse??Mouse.current;
                if(mouse!=null)
                {
                    Vector2 at=mouse.position.ReadValue();
                    if(signalStage==SignalStage.Transfer)
                        signalTransferPreview=MapAt(at)==2?MapGround(2,at):(NavPoint?)null;
                    else signalWheel.Choose(PanelPoint(at)-signalWheelCentre,(float)profile.TeamSignalWheelPixels*.20f);
                }
            }
            UpdateAlliedOrderMaps();
            var manual=ProjectLocalTeamSignals();
            var signals=manual.Concat(VisibleAiSignals).ToArray();
            // Union minimaps have no private layer: only each seat's own compact/tactical surfaces are updated.
            compactMap?.SetTeamSignals(signals,TeamSignalTick);tacticalMap?.SetTeamSignals(signals,TeamSignalTick);
            signalWorldLayer.style.display=!mapOpen&&!MenuOwnsInput&&!inLobby&&!preparing&&!ResultsVisible?DisplayStyle.Flex:DisplayStyle.None;signalWorldLayer.MarkDirtyRepaint();
            bool sound=false;foreach(var signal in signals)if(heardTeamSignals.Add(signal.Id)&&(!IsChatSpectator||signal.CreatedTick>signalAudioBaselineTick))sound=true;
            heardTeamSignals.RemoveWhere(id=>!signals.Any(s=>s.Id==id));
            if(sound&&!paused)(localCoordinator??this).gameplayAudio?.TeamSignal();
        }
        private void DrawTeamSignals(MeshGenerationContext ctx)
        {
            if(view==null||world==null||cameraView==null)return;
            var manual=ProjectLocalTeamSignals();
            foreach(var signal in manual.Concat(VisibleAiSignals))
            {
                // Viewport-relative drawing keeps local seats and RenderTexture captures aligned.
                var viewport=cameraView.WorldToViewportPoint(world.Point(signal.Point));
                if(viewport.z<=0||viewport.x<0||viewport.x>1||viewport.y<0||viewport.y>1)continue;
                var at=new Vector2(viewport.x*root.contentRect.width,(1-viewport.y)*root.contentRect.height);
                TeamSignalArtwork.Mark(ctx.painter2D,at,signal.Kind,(float)profile.TeamSignalGlyphPixels,(float)signal.Alpha(TeamSignalTick,profile),false,SignalAuthorPaint(signal.Author));
            }
        }
    }
}
