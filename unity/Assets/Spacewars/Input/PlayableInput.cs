using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Spacewars.Input
{
    public enum DesktopOrderTarget { None, Move, Follow }

    // Physical devices map to game actions here; simulation never polls devices.
    public sealed class PlayableInput : MonoBehaviour
    {
        public Action<Vector2, Vector2, bool> Select;
        public Action<Vector2> SelectSameType;
        // Index zero selects the whole army; other indices assign/recall groups.
        public Action<int, bool, double> SelectionKey;
        public Action ResetCamera, CycleBase;
        public Action DeleteSelection;
        public Action FocusLatestEvent;
        public Action<bool> OpenChat;
        public Func<bool> IsTextEntryActive,ChatOverridesHudFocus;
        public Action SubmitTextEntry,CancelTextEntry;
        private static readonly Key[] Commands =
        {
            Key.Enter, Key.NumpadEnter, Key.Escape, Key.F12, Key.Tab,
            Key.H, Key.S, Key.Space, Key.Delete, Key.Backspace
        };
        private bool waitForNeutral;
        private bool HasHeldInput()
        {
            var mouse = SeatMouse;
            return SeatKeyboard?.anyKey.isPressed == true || mouse?.leftButton.isPressed == true ||
                mouse?.rightButton.isPressed == true || mouse?.middleButton.isPressed == true;
        }
        public void SuppressUntilNeutral()
        {
            ClearMode();
            waitForNeutral = HasHeldInput();
        }
        public float DoubleClickMilliseconds = 450, SelectionDragPixels = 5;
        public bool AttackMode => attackMode;
        private DesktopOrderTarget desktopTarget;
        public Func<DesktopOrderTarget,int,Vector2,bool,bool> PlaceDesktopOrder;
        public void BeginDesktopTarget(DesktopOrderTarget target, bool attack = false)
        {
            ResetMode();
            desktopTarget = target;
            attackMode = attack;
            AttackModeChanged?.Invoke(attack);
        }
        public bool SelectionAppendHeld => SeatKeyboard?.shiftKey.isPressed==true;
        public Action<Vector2, bool, bool> Order;
        public Func<bool> FrozenFieldInput;
        public Action OpenFrozenMap;
        public Action Hold, Stop, TogglePause, Restart, FocusLost, Capture, ToggleMap, CloseMap;
        // 0 world, 1 compact, 2 tactical, 3 tactical backdrop (consumes input).
        public Func<Vector2,int> MapAt;
        public Func<Vector2,bool,bool,bool,bool> SignalPointer;
        public Func<bool> SignalModal;
        public Action CancelSignal;
        public Action<int,Vector2,Vector2,bool> MapSelect;
        public Action<int,Vector2> MapPan;
        public Action<int,Vector2,bool,bool> MapOrder;
        public Func<int,Vector2,bool> TrySharedRally;
        private int mapDrag;
        public Action<Vector2> Pan, EdgePan;
        public Func<Vector2,Vector2> EdgePanAxis;
        public Action<float> Zoom, Rotate;
        private bool orbiting;
        public Action<Vector2, Vector2, bool> Drag;
        public Action<bool> AttackModeChanged;
        public Func<Vector2, bool> IsPointerOverUi;
        public Func<Vector2, bool> IsPointerBlockingCamera;
        public Func<bool> IsKeyboardInUi;
        public Func<bool> IsKeyboardBlockingCamera;
        public Func<bool> CancelContext;
        public Func<bool> CanIssueAttack;
        public bool SourceSeatSemantics;
        public Mouse AssignedMouse;
        public Keyboard AssignedKeyboard;
        private Mouse SeatMouse {get{var device=AssignedMouse??Mouse.current;return device?.added==true?device:null;}}
        private Keyboard SeatKeyboard {get{var device=AssignedKeyboard??Keyboard.current;return device?.added==true?device:null;}}
        public bool TryWorldPointer(out Vector2 point)
        {
            point=default;
            var mouse=SeatMouse;
            if(!HasFocus||!WorldAllowed||mouse==null||SignalModal?.Invoke()==true)return false;
            point=mouse.position.ReadValue();
            return IsPointerOverUi?.Invoke(point)!=true;
        }
        public Func<bool> CanReadWorld;
        private bool WorldAllowed=>WorldInputEnabled&&IsTextEntryActive?.Invoke()!=true&&!waitForNeutral&&(CanReadWorld?.Invoke()!=false);
        private bool CommandAllowed=>WorldAllowed&&CommandInputEnabled;
        public bool WorldInputEnabled = true;
        // Observer viewports retain camera/map navigation while command gestures stay inert.
        public bool CommandInputEnabled = true;
        public bool InspectionInputEnabled;
        // Preparation may select placement targets without permitting battle orders.
        public bool PlacementInputEnabled;
        public bool HasFocus { get; private set; } = true;
        private bool dragging, attackMode;
        private Vector2 origin;
        private Vector2 lastClickPosition;
        private double lastClickTime = double.NegativeInfinity;
        private bool previousMergeSetting;
        private readonly Queue<PointerEdge> pointerEdges = new Queue<PointerEdge>();
        private struct PointerEdge
        {
            public Vector2 Position;
            public bool Left, Down, Shift, Append, AttackAction, Alt;
            public bool OrbitStart, OrbitStop;
            public float OrbitDelta;
            public int Group;
            public bool SelectionAction, Assign, Home;
            public double Time;
            public Key Command;
        }
        private void OnEnable()
        {
            // Each button edge owns its event position; merging loses that ordering.
            previousMergeSetting = InputSystem.settings.disableRedundantEventsMerging;
            InputSystem.settings.disableRedundantEventsMerging = true;
            InputSystem.onEvent += ReadPointerEvent;
        }
        private void OnDisable()
        {
            InputSystem.onEvent -= ReadPointerEvent;
            InputSystem.settings.disableRedundantEventsMerging = previousMergeSetting;
            pointerEdges.Clear();
            ClearMode();
        }
        private void ReadPointerEvent(InputEventPtr evt, InputDevice device)
        {
            if (device is Keyboard keyboardEvent && keyboardEvent == SeatKeyboard &&
                (evt.IsA<StateEvent>() || evt.IsA<DeltaStateEvent>()))
            {
                if (HasFocus)
                {
                    bool Pressed(Key key) => keyboardEvent[key].ReadValueFromEvent(evt, out var value) && value > 0 && !keyboardEvent[key].isPressed;
                    bool Held(Key key) => keyboardEvent[key].ReadValueFromEvent(evt, out var value) ? value > 0 : keyboardEvent[key].isPressed;
                    var layout = PlayableKeyboardLayout.Current;
                    foreach (var command in Commands)
                    {
                        var physicalKey = command == Key.H ? layout.Hold : command == Key.S ? layout.Stop : command;
                        if (Pressed(physicalKey))
                            pointerEdges.Enqueue(new PointerEdge { Command = command, Shift = Held(Key.LeftShift) || Held(Key.RightShift) });
                    }
                    if(WorldAllowed)
                    {
                        bool systemModifier = Held(Key.LeftMeta) || Held(Key.RightMeta);
                        if(CommandAllowed && !systemModifier && Pressed(layout.Attack))
                            pointerEdges.Enqueue(new PointerEdge {AttackAction=true});
                        bool modifier = Held(Key.LeftCtrl) || Held(Key.RightCtrl) || Held(Key.LeftShift) || Held(Key.RightShift);
                        if (!Held(Key.LeftAlt) && !Held(Key.RightAlt) && !systemModifier)
                        {
                            for (int index = 1; index <= 9; index++)
                                if (CommandAllowed&&(Pressed((Key)((int)Key.Digit1 + index - 1)) || Pressed((Key)((int)Key.Numpad1 + index - 1))))
                                    pointerEdges.Enqueue(new PointerEdge { SelectionAction = true, Group = index, Assign = modifier, Time = evt.time });
                            if (CommandAllowed && !modifier && Pressed(Key.R))
                                pointerEdges.Enqueue(new PointerEdge { Command = Key.R });
                            if (CommandAllowed&&!modifier && (Pressed(Key.F2) || Pressed(Key.Digit0) || Pressed(Key.Numpad0)))
                                pointerEdges.Enqueue(new PointerEdge { SelectionAction = true, Time = evt.time });
                        }
                        if (Pressed(Key.Home)) pointerEdges.Enqueue(new PointerEdge { Home = true });
                    }
                }
                return;
            }
            if (!(device is Mouse mouse) || mouse != SeatMouse ||
                (!evt.IsA<StateEvent>() && !evt.IsA<DeltaStateEvent>())) return;
            if (!HasFocus || !WorldAllowed) return;
            Vector2 position = mouse.position.ReadValueFromEvent(evt, out var point) ? point : mouse.position.ReadValue();
            if (Rotate != null)
            {
                bool wasHeld = mouse.middleButton.isPressed;
                bool held = mouse.middleButton.ReadValueFromEvent(evt, out var middle) ? middle > 0 : wasHeld;
                if (held != wasHeld)
                    pointerEdges.Enqueue(new PointerEdge { Position = position, OrbitStart = held, OrbitStop = !held });
                else if (held)
                {
                    float delta = mouse.delta.ReadValueFromEvent(evt, out var motion) && motion.x != 0
                        ? motion.x : position.x - mouse.position.ReadValue().x;
                    if (delta != 0) pointerEdges.Enqueue(new PointerEdge { OrbitDelta = delta });
                }
            }
            var keyboard = SeatKeyboard;
            bool append = keyboard != null && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
            bool shift = append || keyboard != null && (keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed);
            bool alt = keyboard != null && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed);
            // onEvent runs before device state is applied, so the current button is the prior state.
            // Simultaneous edges in one device event use a stable LMB-then-RMB tie break.
            if (mouse.leftButton.ReadValueFromEvent(evt, out var left) && (left > 0) != mouse.leftButton.isPressed)
                pointerEdges.Enqueue(new PointerEdge { Position = position, Left = true, Down = left > 0, Shift = shift, Append = append, Alt = alt, Time = evt.time });
            if (mouse.rightButton.ReadValueFromEvent(evt, out var right) && (right > 0) != mouse.rightButton.isPressed)
                pointerEdges.Enqueue(new PointerEdge { Position = position, Left = false, Down = right > 0, Shift = shift, Append = append, Alt = alt });
        }
        public void ClearMode() { pointerEdges.Clear(); lastClickTime = double.NegativeInfinity; ResetMode(); }
        private void ResetMode() { desktopTarget = DesktopOrderTarget.None; attackMode = false; dragging = false; orbiting = false; mapDrag = 0; AttackModeChanged?.Invoke(false); Drag?.Invoke(origin, origin, false); }
        private void Update() { Poll(); }
        private void OnApplicationFocus(bool focused) { SetFocus(focused); }
        public void SetFocus(bool focused)
        {
            if (HasFocus == focused) return;
            HasFocus = focused;
            if (!focused) { pointerEdges.Clear(); ClearMode(); CloseMap?.Invoke(); FocusLost?.Invoke(); }
        }
        public void Poll()
        {
            if (!HasFocus) { pointerEdges.Clear(); return; }
            var keyboard = SeatKeyboard;
            if(IsTextEntryActive?.Invoke()==true)
            {
                while(pointerEdges.Count>0)
                {
                    var command=pointerEdges.Dequeue().Command;
                    if(command==Key.Enter||command==Key.NumpadEnter){SubmitTextEntry?.Invoke();break;}
                    if(command==Key.Escape){CancelTextEntry?.Invoke();break;}
                }
                ClearMode();
                return;
            }
            if(waitForNeutral)
            {
                ClearMode();
                if(HasHeldInput())return;
                waitForNeutral=false;
            }
            while (pointerEdges.Count > 0)
            {
                var edge=pointerEdges.Dequeue();
                if(!HasFocus){pointerEdges.Clear();ClearMode();return;}
                bool uiFocus=IsKeyboardInUi?.Invoke()==true;
                if(SignalModal?.Invoke()==true&&edge.Command!=Key.None){if(edge.Command==Key.Escape)CancelSignal?.Invoke();continue;}
                if(edge.Command!=Key.None)
                {
                    if(edge.Command==Key.Enter||edge.Command==Key.NumpadEnter)
                    {
                        if(WorldAllowed&&(!uiFocus||ChatOverridesHudFocus?.Invoke()==true)||FrozenFieldInput?.Invoke()==true)
                        {
                            OpenChat?.Invoke(edge.Shift);
                            if(IsTextEntryActive?.Invoke()==true){ClearMode();return;}
                        }
                        continue;
                    }
                    if (FrozenFieldInput?.Invoke() == true)
                    {
                        if (edge.Command == Key.Escape) TogglePause?.Invoke();
                        if (edge.Command == Key.Tab) OpenFrozenMap?.Invoke();
                        continue;
                    }
                    bool observerShortcut = InspectionInputEnabled && (edge.Command == Key.Escape || edge.Command == Key.Tab || edge.Command == Key.Space)
                        && (IsKeyboardBlockingCamera ?? IsKeyboardInUi)?.Invoke() != true;
                    if (uiFocus && !observerShortcut) continue;
                    if(edge.Command==Key.Escape){if(attackMode||desktopTarget!=DesktopOrderTarget.None||dragging||mapDrag>0)ResetMode();else if(CancelContext?.Invoke()!=true)TogglePause?.Invoke();}
                    else if(edge.Command==Key.F12)Capture?.Invoke();
                    else if(WorldAllowed)
                    {
                        if(edge.Command==Key.Delete||edge.Command==Key.Backspace){if(CommandAllowed)DeleteSelection?.Invoke();continue;}
                        if (edge.Command == Key.R) { if (CommandAllowed) CycleBase?.Invoke(); continue; }
                        lastClickTime=double.NegativeInfinity;ResetMode();
                        if(edge.Command==Key.Space)FocusLatestEvent?.Invoke();
                        else if(edge.Command==Key.Tab)ToggleMap?.Invoke();
                        else if(CommandAllowed&&edge.Command==Key.H)Hold?.Invoke();
                        else if(CommandAllowed&&edge.Command==Key.S)Stop?.Invoke();
                    }
                }
                else if(WorldAllowed)DispatchPointerEdge(edge);
            }
            if (!WorldAllowed) { ClearMode(); CloseMap?.Invoke(); return; }
            if(SignalModal?.Invoke()==true)return;
            if (keyboard != null && (IsKeyboardBlockingCamera??IsKeyboardInUi)?.Invoke()!=true)
            {
                var layout = PlayableKeyboardLayout.Current;
                int Held(Key key) => keyboard[key].isPressed ? 1 : 0;
                var axis = new Vector2(Held(layout.Right) - Held(layout.Left), Held(layout.Up) - Held(layout.Down));
                if (axis.sqrMagnitude > 0) Pan?.Invoke(axis.normalized);
            }
            var mouse = SeatMouse;
            if (mouse == null) return;
            Vector2 position = mouse.position.ReadValue();
            if (orbiting) return;
            if (dragging) Drag?.Invoke(origin, position, true);
            if (mapDrag > 0)
            {
                Drag?.Invoke(origin, position, mapDrag == 2);
                if (mapDrag == 1 && mouse.leftButton.isPressed && (MapAt?.Invoke(position) ?? 0) == 1) MapPan?.Invoke(1, position);
            }
            if ((MapAt?.Invoke(position) ?? 0) > 0) return;
            if(IsKeyboardInUi?.Invoke()!=true&&(IsPointerBlockingCamera??IsPointerOverUi)?.Invoke(position)!=true)
            {
                var edgeAxis=EdgePanAxis?.Invoke(position)??Vector2.zero;
                if(edgeAxis.sqrMagnitude>0)EdgePan?.Invoke(edgeAxis);
            }
            if(IsPointerOverUi?.Invoke(position)==true)return;
            float scroll = mouse.scroll.ReadValue().y;
            if (scroll != 0) Zoom?.Invoke(CameraWheelDelta(scroll));
        }
        private static float CameraWheelDelta(float scroll)
        {
            // Balance Lab's camera.zoomSpeed is calibrated in legacy wheel units
            // (120 per notch). Current Input System defaults to one unit per notch.
            // This is a unit conversion, not another camera sensitivity setting.
            bool nativeWindows = InputSystem.settings.scrollDeltaBehavior == InputSettings.ScrollDeltaBehavior.KeepPlatformSpecificInputRange
                && (Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer);
            return nativeWindows ? scroll : scroll * 120f;
        }
        private void DispatchPointerEdge(PointerEdge edge)
        {
            if (edge.OrbitStart || edge.OrbitStop || edge.OrbitDelta != 0)
            {
                if (edge.OrbitStop) orbiting = false;
                else if (SignalModal?.Invoke() == true) orbiting = false;
                else if (edge.OrbitStart)
                {
                    if ((MapAt?.Invoke(edge.Position) ?? 0) == 0 && IsPointerOverUi?.Invoke(edge.Position) != true)
                    {
                        ResetMode();
                        orbiting = true;
                    }
                }
                else if (orbiting) Rotate?.Invoke(edge.OrbitDelta);
                return;
            }
            if (orbiting && !edge.Home) return;
            if(!edge.AttackAction&&!edge.SelectionAction&&!edge.Home&&SignalPointer?.Invoke(edge.Position,edge.Left,edge.Down,edge.Alt)==true){ResetMode();return;}
            if(SignalModal?.Invoke()==true)return;
            if (edge.AttackAction&&CommandAllowed)
            {
                if (IsKeyboardInUi?.Invoke() != true) { BeginDesktopTarget(DesktopOrderTarget.None, true); }
                return;
            }
            if ((edge.SelectionAction&&CommandAllowed) || edge.Home)
            {
                var blocksKeyboard = edge.Home && InspectionInputEnabled ? IsKeyboardBlockingCamera ?? IsKeyboardInUi : IsKeyboardInUi;
                if (blocksKeyboard?.Invoke() != true)
                {
                    if (edge.Home) ResetCamera?.Invoke();
                    else { desktopTarget = DesktopOrderTarget.None; SelectionKey?.Invoke(edge.Group, edge.Assign, edge.Time); }
                }
                return;
            }
            Vector2 position = edge.Position;
            int map = MapAt?.Invoke(position) ?? 0;
            bool overUi = IsPointerOverUi?.Invoke(position) == true;
            if(edge.Down&&(map>0||overUi))lastClickTime=double.NegativeInfinity;
            if (!edge.Left)
            {
                if(!CommandInputEnabled){ResetMode();return;}
                if (!edge.Down) return;
                lastClickTime=double.NegativeInfinity;
                if (map == 0 && overUi) return;
                bool cancel = attackMode || desktopTarget != DesktopOrderTarget.None;
                ResetMode();
                if (map >= 3 || !CommandAllowed) return;
                if (edge.Alt && TrySharedRally?.Invoke(map, position) == true) return;
                if (cancel) return;
                if (map > 0) MapOrder?.Invoke(map, position, false, edge.Append);
                else Order?.Invoke(position, false, edge.Append);
                return;
            }
            if (edge.Down)
            {
                if (desktopTarget != DesktopOrderTarget.None)
                {
                    if (CommandAllowed && (map == 1 || map == 2 || map == 0 && !overUi) &&
                        PlaceDesktopOrder?.Invoke(desktopTarget,map,position,edge.Append) == true)
                        ResetMode();
                    return;
                }
                if (map > 0)
                {
                    if (map < 3)
                    {
                    if (attackMode&&CommandAllowed) { if(CanIssueAttack?.Invoke()!=false){MapOrder?.Invoke(map, position, true, edge.Append); ResetMode();} }
                        else { origin = position; mapDrag = map; if(map==1)MapPan?.Invoke(map,position); }
                    }
                }
                else if (!overUi)
                {
                    if (attackMode&&CommandAllowed) { if(CanIssueAttack?.Invoke()!=false){Order?.Invoke(position, true, edge.Append); ResetMode();} }
                    else { origin = position; dragging = true; }
                }
                return;
            }
            if (mapDrag > 0)
            {
                int source = mapDrag;
                mapDrag = 0;
                Drag?.Invoke(origin, position, false);
                if (map == source) MapSelect?.Invoke(source, origin, position, CommandAllowed&&edge.Shift);
            }
            if (dragging)
            {
                dragging = false;
                Drag?.Invoke(origin, position, false);
                if (map == 0 && !overUi)
                {
                    bool click = (position - origin).magnitude <= SelectionDragPixels;
                    bool doubleClick = click && edge.Time - lastClickTime <= DoubleClickMilliseconds / 1000d && (position - lastClickPosition).magnitude <= SelectionDragPixels;
                    if (InspectionInputEnabled)
                    {
                        if(click)Select?.Invoke(origin,position,false);
                    }
                    else if (doubleClick && SelectSameType != null && !PlacementInputEnabled) { SelectSameType(position); lastClickTime = double.NegativeInfinity; }
                    else if(CommandAllowed||PlacementInputEnabled) { Select?.Invoke(origin, position, edge.Shift); lastClickTime = click ? edge.Time : double.NegativeInfinity; lastClickPosition = position; }
                }
            }
        }
    }
}
