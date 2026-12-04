using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        private readonly NativeMatchNotifications matchNotifications=new NativeMatchNotifications();
        private Label matchNotification;
        private void UpdateMatchNotifications()
        {
            if(root==null||view==null)return;
            if(matchNotification==null){
                matchNotification=new Label{name="match-notification",pickingMode=PickingMode.Ignore};
                matchNotification.style.position=Position.Absolute;matchNotification.style.top=StyleKeyword.Auto;
                matchNotification.style.fontSize=14;matchNotification.style.marginLeft=matchNotification.style.marginRight=matchNotification.style.marginTop=matchNotification.style.marginBottom=0;
                matchNotification.style.whiteSpace=WhiteSpace.Normal;root.Add(matchNotification);
                root.RegisterCallback<GeometryChangedEvent>(_=>PositionMatchNotification());
                compactMap?.parent.RegisterCallback<GeometryChangedEvent>(_=>PositionMatchNotification());
                armyRegion?.RegisterCallback<GeometryChangedEvent>(_=>PositionMatchNotification());
            }
            bool visible=SignalPerspectiveActive&&!inLobby&&!preparing&&!MenuOwnsInput&&!ResultsVisible;
            if(!visible){matchNotification.style.display=DisplayStyle.None;if(!SignalPerspectiveActive)matchNotifications.Reset();return;}
            var data=matchNotifications.Settings(profile);matchNotifications.Update(view,spectatorMode&&!spectatorPerspective.HasValue,Time.unscaledTimeAsDouble,profile);
            var entry=matchNotifications.Visible(Time.unscaledTimeAsDouble,profile);
            matchNotification.text=entry?.Text??"";
            PositionMatchNotification();
            matchNotification.style.unityTextOutlineColor=Color.black;matchNotification.style.unityTextOutlineWidth=(float)data.chatOutlineWidth;
            matchNotification.style.textShadow=new TextShadow{color=Color.black,offset=new Vector2(0,(float)data.chatShadowOffset),blurRadius=(float)data.chatShadowBlur};
            matchNotification.style.color=Color.white;
            matchNotification.style.display=entry!=null?DisplayStyle.Flex:DisplayStyle.None;
        }
        private void PositionMatchNotification()
        {
            if (matchNotification == null || root == null) return;
            float gap = (float)matchNotifications.Settings(profile).notificationBottomPixels;
            Rect viewport = root.contentRect;
            if (viewport.width <= 0 || viewport.height <= 0) return;

            float left = gap, right = viewport.width - gap, bottom = 0;
            var frame = compactMap?.parent;
            var mapBounds = VisibleBounds(frame);
            if (!mapOpen && mapBounds == null)
            {
                frame = (localCoordinator ?? this).sharedMapFrame;
                if (VisibleBounds(frame) is Rect shared)
                {
                    bool alongside = (shared.xMax <= 0 || shared.xMin >= viewport.width) &&
                        shared.yMax > 0 && shared.yMin < viewport.height;
                    float lineHeight = matchNotification.resolvedStyle.fontSize + gap;
                    var bottomRow = new Rect(0, viewport.height - lineHeight, viewport.width, lineHeight);
                    if (alongside || shared.Overlaps(bottomRow)) mapBounds = shared;
                }
            }

            bool alignRight = false;
            if (mapBounds is Rect map)
            {
                alignRight = map.center.x > viewport.center.x;
                if (alignRight) right = Mathf.Min(right, map.xMin - gap);
                else left = Mathf.Max(left, map.xMax + gap);
                bottom = Mathf.Max(0, viewport.height - map.yMax + frame.resolvedStyle.borderBottomWidth);
            }

            AvoidObstacle(mapOpen ? mouseRallyHints : armyRegion);
            if (!mapOpen) AvoidObstacle(orbitalPanel);

            matchNotification.style.unityTextAlign = alignRight ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            matchNotification.style.left = left;
            matchNotification.style.right = viewport.width - right;
            matchNotification.style.bottom = bottom;

            void AvoidObstacle(VisualElement obstruction)
            {
                if (VisibleBounds(obstruction) is not Rect panel || left >= panel.xMax || right <= panel.xMin)
                    return;

                Vector2 text = matchNotification.MeasureTextSize(matchNotification.text, 0,
                    VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                float width = Mathf.Min(text.x, Mathf.Max(0, right - left));
                float lineBottom = viewport.height - bottom;
                var line = new Rect(alignRight ? right - width : left, lineBottom - text.y, width, text.y);
                if (!panel.Overlaps(line)) return;

                float leftRoom = panel.xMin - gap - left;
                float rightRoom = right - panel.xMax - gap;
                bool useRight = mapBounds.HasValue ? alignRight : rightRoom >= leftRoom;
                if ((useRight ? rightRoom : leftRoom) >= text.x)
                {
                    if (useRight) left = panel.xMax + gap;
                    else right = panel.xMin - gap;
                }
                else bottom = Mathf.Max(bottom, viewport.height - panel.yMin + gap);
            }
        }

        private Rect? VisibleBounds(VisualElement element)
        {
            if (element == null || element.resolvedStyle.display == DisplayStyle.None ||
                element.worldBound.width <= 0 || element.worldBound.height <= 0)
                return null;
            var bounds = element.worldBound;
            var min = root.WorldToLocal(bounds.min);
            var max = root.WorldToLocal(bounds.max);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }
        private void FocusMatchNotification(bool fromGamepad)
        {
            if(BotSeat)return;
            if(!SignalPerspectiveActive||view==null||cameraView==null||chatOpen||MenuOwnsInput||ResultsVisible||inLobby||preparing||signalWheelOpen||PadAuxiliaryWheel||battleGestures.Mode=="buildingWheel"||!localInputFocused||input?.HasFocus!=true)return;
            var point = fromGamepad
                ? matchNotifications.FocusNextGamepadEvent()
                : matchNotifications.Focus(false,Time.unscaledTimeAsDouble,profile);
            if (!point.HasValue) return;
            var center=Ground(SeatScreenCenter);PanCameraManually(new Vector3((float)(point.Value.X-center.X),0,(float)(point.Value.Z-center.Z)));
            padCursorGround=Ground(SeatScreenCenter);battleCursor=SeatScreenCenter;
        }
    }
}
