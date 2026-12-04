using System.Collections;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace Spacewars.Input.Tests
{
    public sealed partial class OrdinaryLocalPadTests
    {
        [UnityTest]
        public IEnumerator AlliedOrderCanBeIssuedTransferredAndCancelledWithGamepad()
        {
            yield return StartOrdinary(1, configureRoster: roster =>
            {
                while (roster.Participants.Count > 3) roster.Participants.RemoveAt(roster.Participants.Count - 1);
                for (int i = 0; i < roster.Participants.Count; i++)
                    roster.Participants[i].Team = i <= 1 ? 1 : 2;
            }, mapName: MossHighlandMap.DisplayName);
            var seat = Seats[0];
            var pad = pads[0];
            var initial = Get<PlayableSnapshot>(seat, "view");
            var humanId = initial.OwnerId;
            var bot = initial.Participants.Single(p => p.Control == OfflineControl.Ai && p.Team == initial.Team);
            var botView = Runtime.ParticipantView(bot.Id);
            var scout = botView.Entities.First(unit => unit.Owner == botView.Owner);
            var points = new[] { new NavPoint(4,0), new NavPoint(-4,0), new NavPoint(0,4), new NavPoint(0,-4),
                new NavPoint(3,3), new NavPoint(-3,-3) }.Select(offset => new NavPoint(
                    scout.Position.X + offset.X, scout.Position.Z + offset.Z)).Where(candidate =>
                        Runtime.NavigationGeometry.SegmentFree(scout.Position, candidate,
                            PlayableUnitRules.Radius(initial.ActiveProfile, scout.Kind))).ToArray();
            Assert.GreaterOrEqual(points.Length, 2, "Two supported positions are needed for issue and transfer.");
            var point = points[0];
            var transferPoint = points[1];
            TestContext.WriteLine("Match profile: " + initial.ProfileId + "@" + initial.ProfileRevision);
            var selected = Selection(seat).ToArray();

            Tap(pad, pad.selectButton);
            Assert.True(Get<bool>(seat, "mapOpen"));
            yield return null;
            PadCursor(seat, point);
            Tap(pad, pad.dpad.down);
            Assert.True(Get<bool>(seat, "signalWheelOpen"));

            void Stick(Vector2 value)
            {
                InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = value });
                InputSystem.Update();
                Call(app, "UpdateFrame");
            }

            void Choose(int index, int count)
            {
                Stick(Vector2.zero);
                float angle = index * Mathf.PI * 2 / count;
                Stick(new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * .96f);
                Assert.AreEqual(index, Get<TeamSignalWheel>(seat, "signalWheel").Selected,
                    "wheel sees stick " + pad.leftStick.ReadValue() + ", armed " +
                    Get<bool>(seat, "signalStickReady") + ", pad " + Get<bool>(seat, "signalWheelPad"));
                Tap(pad, pad.buttonSouth);
                Stick(Vector2.zero);
            }

            Choose(2, 3); // Защита
            Choose(1, 3); // Единственный союзный бот
            Choose(0, 3); // Все войска
            Choose(0, 4); // Постоянно
            Assert.False(Get<bool>(seat, "signalWheelOpen"));
            yield return Wait(() => Runtime.ParticipantView(humanId).AlliedOrders.Count == 1, "allied order accepted");
            var order = Runtime.ParticipantView(humanId).AlliedOrders.Single();
            Assert.AreEqual(botView.Owner, order.Bot);
            Assert.AreEqual(point, order.Point);
            yield return Wait(() => Runtime.ParticipantView(bot.Id).Entities.Any(unit => unit.Id == scout.Id &&
                unit.OrderStamp?.Source == "allied-player-order" && !unit.Position.Equals(scout.Position)),
                "bot moves under the accepted order");
            yield return Wait(() => Runtime.AiCommunications(humanId).Any(e => e.AlliedOrder && e.VoiceKey != null),
                "accepted order chat and voice cue");
            yield return Capture("allied-order-map",captureWidth:1280,captureHeight:800,captureChecks:()=>
                Assert.IsNotNull(Get<PlayableMapSurface>(seat,"tacticalMap").Q<UnityEngine.UIElements.VisualElement>("allied-order-map-label")));

            PadCursor(seat, order.Point);
            Tap(pad, pad.buttonSouth);
            Assert.True(Get<bool>(seat, "signalWheelOpen"));
            yield return Capture("allied-order-action-wheel",captureWidth:1280,captureHeight:800,captureChecks:()=>
                Assert.IsNotNull(Get<TeamSignalWheel>(seat,"signalWheel").Q<UnityEngine.UIElements.Label>("team-signal-label-move-order")));
            Choose(0, 2); // Перенести приказ
            PadCursor(seat, transferPoint);
            Tap(pad, pad.buttonSouth);
            yield return Wait(() => Runtime.ParticipantView(humanId).AlliedOrders.SingleOrDefault()?.Id != order.Id &&
                Runtime.ParticipantView(humanId).AlliedOrders.Count == 1, "replacement accepted");
            order = Runtime.ParticipantView(humanId).AlliedOrders.Single();
            Assert.AreEqual(transferPoint, order.Point);

            PadCursor(seat, order.Point);
            Tap(pad, pad.buttonSouth);
            Choose(1, 2); // Отменить приказ
            Assert.AreEqual(1, Runtime.ParticipantView(humanId).AlliedOrders.Count, "Inspecting cancel cannot apply it.");
            Choose(0, 2); // Подтвердить отмену
            yield return Wait(() => Runtime.ParticipantView(humanId).AlliedOrders.Count == 0, "cancel confirmed");
            CollectionAssert.AreEqual(selected, Selection(seat));
        }
        [UnityTest]
        public IEnumerator MouseSignalsStayOpenWithoutGamepadAndAllowAlliedOrderEdits()
        {
            yield return StartOrdinary(1, configureRoster: roster =>
            {
                while (roster.Participants.Count > 3) roster.Participants.RemoveAt(roster.Participants.Count - 1);
                roster.Participants[0].DeviceId = 0;
                for (int i = 0; i < roster.Participants.Count; i++)
                    roster.Participants[i].Team = i <= 1 ? 1 : 2;
            }, mapName: MossHighlandMap.DisplayName);
            foreach (var pad in pads) InputSystem.RemoveDevice(pad);
            Assert.Zero(Gamepad.all.Count);

            var seat = Seats[0];
            var input = Get<Spacewars.Input.PlayableInput>(seat, "input");
            var map = Get<PlayableMapSurface>(seat, "tacticalMap");
            var root = Get<VisualElement>(seat, "root");
            var initial = Get<PlayableSnapshot>(seat, "view");
            var humanId = initial.OwnerId;
            var bot = initial.Participants.Single(p => p.Control == OfflineControl.Ai && p.Team == initial.Team);
            var botView = Runtime.ParticipantView(bot.Id);
            var scout = botView.Entities.First(unit => unit.Owner == botView.Owner);
            var points = new[] { new NavPoint(4,0), new NavPoint(-4,0), new NavPoint(0,4), new NavPoint(0,-4),
                new NavPoint(3,3), new NavPoint(-3,-3) }.Select(offset => new NavPoint(
                    scout.Position.X + offset.X, scout.Position.Z + offset.Z)).Where(candidate =>
                        Runtime.NavigationGeometry.SegmentFree(scout.Position, candidate,
                            PlayableUnitRules.Radius(initial.ActiveProfile, scout.Kind))).ToArray();
            Assert.GreaterOrEqual(points.Length, 2, "Two supported positions are needed for issue and transfer.");
            var selected = Selection(seat).ToArray();
            TestContext.WriteLine("Match profile: " + initial.ProfileId + "@" + initial.ProfileRevision);
            var panel = host.GetComponent<UIDocument>().panelSettings;
            panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            panel.scale = 1;

            void Keys(params Key[] keys)
            {
                InputSystem.QueueStateEvent(input.AssignedKeyboard, new KeyboardState(keys));
                InputSystem.Update();
                input.Poll();
                Call(app, "UpdateFrame");
            }

            void MouseEdge(Vector2 screen, ushort buttons)
            {
                InputSystem.QueueStateEvent(input.AssignedMouse, new MouseState { position=screen, buttons=buttons });
                InputSystem.Update();
                input.Poll();
                Call(app, "UpdateFrame");
            }

            void Click(Vector2 screen, ushort button=1)
            {
                MouseEdge(screen, button);
                MouseEdge(screen, 0);
            }

            Vector2 ScreenPoint(Vector2 panelPoint) => new Vector2(panelPoint.x, Screen.height-panelPoint.y);
            Vector2 OnMap(NavPoint point) => ScreenPoint(map.LocalToWorld(map.Point(point)));
            bool WheelOpen() => Get<bool>(seat, "signalWheelOpen");
            string Stage() => Get<object>(seat, "signalStage").ToString();
            void OpenWheel(Vector2 point)
            {
                Keys(Key.LeftAlt);
                MouseEdge(point, 1);
                Assert.True(WheelOpen(), "Match update must keep the mouse wheel open without a gamepad.");
                MouseEdge(point, 0);
                Keys();
                Assert.True(WheelOpen(), "Releasing LMB and Alt keeps the wheel open.");
            }

            void Choose(int index, int count)
            {
                float angle = index * Mathf.PI * 2 / count;
                float radius = (float)initial.ActiveProfile.TeamSignalWheelPixels / 3;
                var point = root.worldBound.position + Get<Vector2>(seat, "signalWheelCentre") +
                    new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle)) * radius;
                MouseEdge(ScreenPoint(point), 0);
                Assert.AreEqual(index, Get<TeamSignalWheel>(seat, "signalWheel").Selected);
                Click(ScreenPoint(point));
            }

            yield return null;
            var field = Get<Camera>(seat, "cameraView").pixelRect.center;
            Assert.AreEqual(0, Call(seat, "MapAt", field));
            OpenWheel(field);
            Click(field, 2);
            Assert.False(WheelOpen());

            Keys(Key.Tab); Keys();
            Assert.True(Get<bool>(seat, "mapOpen"));
            yield return null;
            var first = OnMap(points[0]);
            var second = OnMap(points[1]);
            Assert.AreEqual(2, Call(seat, "MapAt", first));
            Assert.AreEqual(2, Call(seat, "MapAt", second));
            var issuePoint = (NavPoint)Call(seat, "MapGround", 2, first);
            var transferPoint = (NavPoint)Call(seat, "MapGround", 2, second);

            OpenWheel(first);
            Click(first, 2);
            Assert.False(WheelOpen());
            Assert.True(Get<bool>(seat, "mapOpen"), "RMB cancels the wheel and keeps the map open.");
            Assert.IsEmpty(Runtime.ParticipantView(humanId).TeamSignals);

            OpenWheel(first);
            Keys(Key.Escape); Keys();
            Assert.False(WheelOpen());
            Assert.True(Get<bool>(seat, "mapOpen"), "Escape cancels the wheel and keeps the map open.");

            OpenWheel(first);
            Choose(1, 3); // Разведка
            Assert.False(WheelOpen());
            yield return Wait(() => Runtime.ParticipantView(humanId).TeamSignals.Any(s =>
                s.Kind == TeamSignalKind.Recon && s.Point.Equals(issuePoint)), "mouse reconnaissance signal accepted");

            OpenWheel(first);
            Choose(2, 3); // Защита
            Choose(1, 3); // Единственный союзный бот
            Choose(0, 3); // Все войска
            Choose(0, 4); // Постоянно
            Assert.False(WheelOpen());
            yield return Wait(() => Runtime.ParticipantView(humanId).AlliedOrders.Count == 1, "mouse allied order accepted");
            var order = Runtime.ParticipantView(humanId).AlliedOrders.Single();
            Assert.AreEqual(botView.Owner, order.Bot);
            Assert.AreEqual(issuePoint, order.Point);

            yield return Wait(() => Get<PlayableSnapshot>(seat, "view").AlliedOrders.Any(o => o.Id == order.Id),
                "accepted order reaches the tactical map");
            Assert.AreEqual(2, Call(seat, "MapAt", OnMap(order.Point)));
            Click(OnMap(order.Point));
            Assert.True(WheelOpen());
            Assert.AreEqual("Action", Stage());
            Choose(0, 2);
            Assert.AreEqual("Transfer", Stage());
            Click(second);
            Assert.False(WheelOpen());
            yield return Wait(() => Runtime.ParticipantView(humanId).AlliedOrders.SingleOrDefault()?.Id != order.Id &&
                Runtime.ParticipantView(humanId).AlliedOrders.Count == 1, "mouse transfer accepted");
            order = Runtime.ParticipantView(humanId).AlliedOrders.Single();
            Assert.AreEqual(transferPoint, order.Point);

            yield return Wait(() => Get<PlayableSnapshot>(seat, "view").AlliedOrders.Any(o => o.Id == order.Id),
                "replacement reaches the tactical map");
            Click(OnMap(order.Point));
            Assert.True(WheelOpen());
            Assert.AreEqual("Action", Stage());
            Choose(1, 2);
            Assert.AreEqual("Cancel", Stage());
            Assert.AreEqual(1, Runtime.ParticipantView(humanId).AlliedOrders.Count);
            Choose(0, 2);
            Assert.False(WheelOpen());
            yield return Wait(() => Runtime.ParticipantView(humanId).AlliedOrders.Count == 0, "mouse cancellation confirmed");
            CollectionAssert.AreEqual(selected, Selection(seat));
            Assert.True(Get<bool>(seat, "mapOpen"));
        }
    }
}
