using System.Linq;
using Spacewars.Input;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private int rallyPlacementBuilding;
        private VisualElement rallyHints;
        private Label mouseRallyHints;
        private (long Generation, long Sequence) sharedRallyNotice;

        private bool IsRallyProducer(PlayableBuildingSnapshot building)
            => building.Owner == view.Owner && building.Health > 0 && building.Phase == ConstructionPhase.Ready &&
                building.PrivateState != null && building.PrivateState.Lifecycle?.Selling != true &&
                PlayableMenuDescriptions.RallyProducer(building.Kind);

        private PlayableBuildingSnapshot SelectedRallyProducer()
            => view == null || selection.Count != 1 ? null :
                view.Buildings.FirstOrDefault(b => selection.Contains(b.Id) && IsRallyProducer(b));

        private bool TryMouseSharedRally(int map, Vector2 screen)
        {
            if (scanTargeting || !CanSubmitHumanCommand()) return false;
            var producer = SelectedRallyProducer();
            if (producer == null) return false;
            battleController = false;
            if (map > 0)
            {
                var point=MapGround(map,screen);
                SubmitSharedRally(point,BattlefieldSurface.Overhead(profile.AuthoredMap,point));
            }
            else
                SubmitSharedRallyOnField(screen);
            if (battleRally) EndRallyPlacement(producer, false);
            root.Focus();
            return true;
        }

        private void SubmitSharedRallyOnField(Vector2 screen)
        {
            var target = GroundFromRay(cameraView.ScreenPointToRay(screen), out _, out var location);
            if (!(profile.AuthoredMap is ILayeredPlayableTerrain) || location.HasValue)
                SubmitSharedRally(target, location);
        }

        private void SubmitSharedRally(NavPoint target, NavLocation? location = null)
        {
            if (!CanSubmitHumanCommand()) return;
            foreach (var building in view.Buildings)
            {
                if (!IsRallyProducer(building)) continue;
                var intent = new PlayableCommand(generation, 0, LocalOwnerId, PlayableCommandKind.SetRally,
                    new[] { building.Id }, target);
                if (location.HasValue) intent = intent.WithResolvedLocation(location.Value);
                QueueHumanIntent(intent, SharedRallySubmitted);
            }
        }

        private void SharedRallySubmitted(PlayableCommand command, PlayableCommandSubmitResult result)
        {
            if (command.Sequence == 0) return;
            // The individual receipts still drive the flags. A rejection by one
            // producer should not show a failure notice for the whole command.
            noticeSequence = command.Sequence;
            sharedRallyNotice = (command.Generation, command.Sequence);
            notice = result.Accepted ? "" : "Не удалось отправить приказ: " + Friendly(result.Status);
        }
        private void BeginRallyPlacement(bool controller)
        {
            var producer=SelectedRallyProducer();if(producer==null)return;
            rallyPlacementBuilding=producer.Id;padRememberedBuilding=producer.Id;battleRally=true;battleDismissed=false;battleController=controller;notice="";
            if(controller){padCursorGround=producer.PrivateState.HasRally?producer.Rally:new NavPoint(producer.Position.X+profile.DefaultRallyDistance,producer.Position.Z);padCursorInitialized=true;FocusPadPoint(padCursorGround);battleGestures.SetMode(mapOpen?"rallyMap":"rallyTarget");}
            root.Focus();
        }
        private void CompleteRallyPlacement(NavPoint point, bool returnToProducer, bool shared = false, NavLocation? location = null, bool fromMap = false)
        {
            var producer = view?.Buildings.FirstOrDefault(b => b.Id == rallyPlacementBuilding && IsRallyProducer(b))
                ?? SelectedRallyProducer();
            if (producer != null)
            {
                if (mapOpen || fromMap || returnToProducer && MapAt(battleCursor)!=0) location=BattlefieldSurface.Overhead(profile.AuthoredMap,point);
                else if (returnToProducer && !location.HasValue)
                    point=GroundFromRay(cameraView.ScreenPointToRay(battleCursor),out _,out location);
                if (profile.AuthoredMap is ILayeredPlayableTerrain && !location.HasValue) return;
                if (shared) SubmitSharedRally(point,location);
                else Submit(PlayableCommandKind.SetRally,new[] { producer.Id },point,location:location);
            }
            EndRallyPlacement(producer, returnToProducer);
        }
        private void CancelRallyPlacement(bool returnToProducer)
        {
            var producer=view?.Buildings.FirstOrDefault(b=>b.Id==rallyPlacementBuilding&&b.Owner==view.Owner&&b.Health>0);
            EndRallyPlacement(producer,returnToProducer);
        }
        private void EndRallyPlacement(PlayableBuildingSnapshot producer,bool returnToProducer)
        {
            battleRally=false;rallyPlacementBuilding=0;battleDismissed=false;world?.RenderRallyPreview(null,view?.Owner??PlayableOwner.Player);
            if(returnToProducer)
            {
                CloseMap();
                if(producer!=null){SetPadSelection(new[]{producer.Id});FocusPadPoint(producer.Position);padRememberedBuilding=producer.Id;}
                battleGestures.SetMode(producer!=null?"buildingWheel":"world");
            }
            root?.Focus();
        }
        private bool MouseBuildingMenuVisible(Vector2 building,Rect menu)
        {
            if(battleController||!SeatUsesKeyboard||input?.AssignedMouse==null)return true;
            var pointer=PanelPoint(input.AssignedMouse.position.ReadValue());
            // Reuse the authored radial interaction radius; rendered controls/details stay reachable.
            return Vector2.Distance(pointer,building)<=battleInputProfile.radialRadius||menu.Contains(pointer)||battleRing.ContainsPanelPoint(pointer+root.worldBound.position);
        }
        private void UpdateMouseRallyHints()
        {
            bool visible = SeatUsesKeyboard && !battleController && !inLobby && !preparing &&
                !scanTargeting && !signalWheelOpen && !TacticalRosterOnly && CanSubmitHumanCommand() &&
                input?.CommandInputEnabled == true &&
                view?.Outcome == PlayableMatchOutcome.Playing && SelectedRallyProducer() != null;
            if (!visible)
            {
                if (mouseRallyHints != null) mouseRallyHints.style.display = DisplayStyle.None;
                return;
            }

            if (mouseRallyHints == null)
            {
                mouseRallyHints = new Label("ПКМ — точка сбора выбранного здания\nAlt + ПКМ — точка сбора для всех")
                {
                    name = "mouse-rally-hints",
                    pickingMode = PickingMode.Ignore
                };
                mouseRallyHints.style.fontSize = 12;
                mouseRallyHints.style.whiteSpace = WhiteSpace.Normal;
                mouseRallyHints.style.color = OrbitalTheme.Ink;
            }

            var parent = mapOpen ? tacticalOverlay : armyRegion;
            if (mouseRallyHints.parent != parent)
            {
                mouseRallyHints.style.position = mapOpen ? Position.Absolute : Position.Relative;
                mouseRallyHints.style.left = mapOpen ? new StyleLength(8) : new StyleLength(StyleKeyword.Auto);
                mouseRallyHints.style.bottom = mapOpen ? new StyleLength(24) : new StyleLength(StyleKeyword.Auto);
                if (mapOpen) parent.Add(mouseRallyHints);
                else parent.Insert(parent.IndexOf(selectionLabel) + 1, mouseRallyHints);
            }
            mouseRallyHints.style.display = DisplayStyle.Flex;
        }

        private VisualElement CreatePadRallyHints()
        {
            var hints = new VisualElement { name = "rally-placement-hints", pickingMode = PickingMode.Ignore };
            hints.style.position = Position.Absolute;
            hints.style.left = hints.style.right = 8;
            hints.style.alignItems = Align.Center;
            var frame = new VisualElement { pickingMode = PickingMode.Ignore };
            frame.style.flexDirection = FlexDirection.Row;
            frame.style.flexWrap = Wrap.Wrap;
            frame.style.justifyContent = Justify.Center;
            frame.style.maxWidth = Length.Percent(100);
            frame.style.paddingLeft = frame.style.paddingRight = 8;
            OrbitalPrecision.Frame(frame);

            foreach (var (button, caption) in new[] { ("A", "Точка для выбранного"), ("X", "Точка для всех"), ("B", "Отмена") })
            {
                var hint = new VisualElement { pickingMode = PickingMode.Ignore };
                hint.style.flexDirection = FlexDirection.Row;
                hint.style.alignItems = Align.Center;
                hint.style.marginRight = 8;
                var glyph = new NativeControllerGlyph(button, () => SeatPad, false);
                glyph.style.marginRight = 3;
                hint.Add(glyph);
                var label = new Label(caption) { pickingMode = PickingMode.Ignore };
                label.style.fontSize = 12;
                label.style.color = OrbitalTheme.Ink;
                hint.Add(label);
                frame.Add(hint);
            }
            hints.Add(frame);
            root.Add(hints);
            return hints;
        }

        private void UpdateRallyPreview()
        {
            var producer = view?.Buildings.FirstOrDefault(b => b.Id == rallyPlacementBuilding && IsRallyProducer(b));
            bool active = battleRally && !TacticalRosterOnly && battleController && !paused && !restarting &&
                view?.Outcome == PlayableMatchOutcome.Playing && producer != null;
            if (battleRally && producer == null) EndRallyPlacement(null, battleController);
            if (active && rallyHints == null) rallyHints = CreatePadRallyHints();
            if (rallyHints != null)
            {
                rallyHints.style.display = active ? DisplayStyle.Flex : DisplayStyle.None;
                if (active)
                {
                    rallyHints.style.top = mapOpen ? 77 : 54;
                    rallyHints.BringToFront();
                }
            }
            NavPoint? preview=null;
            NavLocation? location=null;
            if(active && !mapOpen){
                var point=GroundFromRay(cameraView.ScreenPointToRay(battleCursor),out _,out location);
                if(!(profile.AuthoredMap is ILayeredPlayableTerrain)||location.HasValue)preview=point;
            }
            world?.RenderRallyPreview(preview,view?.Owner??PlayableOwner.Player,location?.SurfaceId);
        }
    }
}
