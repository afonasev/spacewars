using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Spacewars.Presentation
{
    // Exactly one active scope owns menu input. World input is gated by the caller.
    public sealed class NativeMenuNavigation : IDisposable
    {
        private readonly VisualElement root;
        private readonly Func<Gamepad> gamepad;
        private readonly Func<bool> worldOwnsInput,keyboardAllowed;
        public Func<bool> Focused;
        public Func<bool> ChatOwnsEnter;
        // Directional world input can stay active while a HUD button retains submit focus.
        public Func<bool> WorldOwnsNavigation;
        private VisualElement scope;
        private Action back;
        private Label hints;
        private bool dispatching,armed;
        private VisualElement dropdownOverlay;
        private DropdownField dropdownAnchor;
        private TextField editingField;
        public Func<bool> ShowGamepadHints;
        private bool PadHints=>ShowGamepadHints?.Invoke()??UsingGamepad;
        private readonly HashSet<KeyCode> pressedKeys=new HashSet<KeyCode>();
        private readonly HashSet<NavigationSubmitEvent> ownedSubmits=new HashSet<NavigationSubmitEvent>();
        private Vector2 held;
        private float repeatAt;
        private string lastFocus;
        public Gamepad CurrentGamepad=>gamepad();
        public bool UsingGamepad { get; private set; }
        public bool Active => scope!=null;
        public VisualElement Scope => scope;
        internal bool EditingText
        {
            get
            {
                var focused=root.focusController?.focusedElement as VisualElement;
                return editingField!=null&&focused!=null&&(focused==editingField||editingField.Contains(focused));
            }
        }
        // A route may consume Start for its own ready action instead of treating it as Back.
        public Func<Gamepad,bool> Start;
        public Func<Gamepad,bool> North;
        public Func<Gamepad,bool> GamepadShortcut;
        public Func<KeyDownEvent,bool> KeyboardShortcut;
        public NativeMenuNavigation(VisualElement root):this(root,null){}
        public NativeMenuNavigation(VisualElement root,Func<Gamepad> gamepad,Func<bool> worldOwnsInput=null,Func<bool> keyboardAllowed=null)
        {
            this.root=root;this.gamepad=gamepad??(()=>Gamepad.current);this.worldOwnsInput=worldOwnsInput;this.keyboardAllowed=keyboardAllowed;
            root.RegisterCallback<KeyDownEvent>(KeyDown,TrickleDown.TrickleDown);
            root.RegisterCallback<KeyUpEvent>(KeyUp,TrickleDown.TrickleDown);root.RegisterCallback<WheelEvent>(Wheel,TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationMoveEvent>(BlockMove,TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationSubmitEvent>(BlockSubmit,TrickleDown.TrickleDown);
            root.RegisterCallback<NavigationCancelEvent>(BlockCancel,TrickleDown.TrickleDown);
            root.RegisterCallback<PointerDownEvent>(PointerDown,TrickleDown.TrickleDown);
        }
        public void UseGamepad(){UsingGamepad=true;UpdateHints();}
        public void UseKeyboardMouse(){UsingGamepad=false;UpdateHints();}
        public void SetScope(VisualElement element,Action onBack=null,VisualElement preferred=null,Label hintLabel=null)
        {
            if(dropdownOverlay!=null)CloseDropdown(false);
            if(scope!=null)foreach(var label in scope.Query<NativeControllerGlyph>(name:"menu-pad-glyph").ToList())label.RemoveFromHierarchy();
            scope=element;back=onBack;hints=hintLabel;armed=false;held=Vector2.zero;editingField=null;
            if(scope==null)return;
            Focus(Visible(preferred)?preferred:Controls().FirstOrDefault());UpdateHints();
        }
        public void Tick()
        {
            if(scope==null||!(Focused?.Invoke()??Application.isFocused))return;
            TickGamepad(gamepad(),Time.unscaledTime);
            if(keyboardAllowed?.Invoke()!=false&&Mouse.current?.delta.ReadValue().sqrMagnitude>0){UsingGamepad=false;UpdateHints();}
        }
        private INativeMenuScope ScopeNavigation=>scope?.userData as INativeMenuScope;
        private bool DropdownOpen=>root.panel?.visualTree.Q(className:"unity-base-dropdown")!=null;
        private void TickGamepad(Gamepad pad,float now)
        {
            // Native popups live outside the menu scope and own their focus/input until closed.
            if(scope==null||DropdownOpen&&dropdownOverlay==null)return;
            if(pad==null){armed=true;return;}
            Vector2 axis=pad.dpad.ReadValue();if(axis.sqrMagnitude<.1f)axis=pad.leftStick.ReadValue();
            axis=axis.magnitude<.55f?Vector2.zero:Mathf.Abs(axis.x)>Mathf.Abs(axis.y)?new Vector2(Mathf.Sign(axis.x),0):new Vector2(0,Mathf.Sign(axis.y));
            bool north=pad.buttonNorth.isPressed;
            bool confirm=pad.buttonSouth.isPressed,cancel=pad.buttonEast.isPressed||pad.startButton.isPressed;
            if(axis!=Vector2.zero||pad.buttonWest.wasPressedThisFrame||pad.buttonNorth.wasPressedThisFrame||pad.buttonSouth.wasPressedThisFrame||pad.buttonEast.wasPressedThisFrame||pad.startButton.wasPressedThisFrame||pad.leftShoulder.wasPressedThisFrame||pad.rightShoulder.wasPressedThisFrame||pad.rightStick.ReadValue().sqrMagnitude>.1f){UseGamepad();}
            if(!armed)
            {
                // A fresh Start can launch the lobby even while a previous submit is still held.
                if(pad.startButton.wasPressedThisFrame&&!pad.buttonEast.isPressed&&Start?.Invoke(pad)==true)return;
                if(axis==Vector2.zero&&!confirm&&!cancel&&!north)armed=true;
                return;
            }
            if (GamepadShortcut?.Invoke(pad) == true) return;
            bool ownsDirection=ScopeNavigation?.ReadGamepad(pad,now)??false;
            if(!ownsDirection&&axis!=Vector2.zero&&(axis!=held||now>=repeatAt))
            {Move(axis);repeatAt=now+(axis!=held?.35f:.10f);}
            held=axis;
            if(pad.buttonEast.wasPressedThisFrame){HandleBack(gamepadBack:true);return;}
            if(pad.startButton.wasPressedThisFrame)
            {
                if(Start?.Invoke(pad)!=true)Back();
                return;
            }
            if(pad.buttonNorth.wasPressedThisFrame&&North?.Invoke(pad)==true)return;
            if(pad.buttonSouth.wasPressedThisFrame)Activate();
            // A submit callback can close the menu and hand focus back to the field.
            if(scope==null)return;
            var focused=root.focusController?.focusedElement as VisualElement;
            if(UsingGamepad&&(!Visible(focused)||!scope.Contains(focused)))Focus(Controls().FirstOrDefault(x=>x.name==lastFocus)??Controls().FirstOrDefault());
        }
        public void Move(Vector2 direction)
        {
            editingField=null;
            if(ScopeNavigation?.Move(direction)==true)return;
            var controls=Controls();if(controls.Count==0)return;
            var focused=Current(controls);
            if(focused is ScrollView scroll&&(scroll.name=="controls-scroll"||scroll.name=="history-scroll"||scroll.ClassListContains("menu-scroll-focus"))&&direction.y!=0)
            {float before=scroll.scrollOffset.y;float after=Mathf.Clamp(before-direction.y*80,0,Mathf.Max(0,scroll.contentContainer.resolvedStyle.height-scroll.contentViewport.resolvedStyle.height));if(Mathf.Abs(after-before)>.5f){scroll.scrollOffset=new Vector2(0,after);return;}}
            if(((scope.name=="premium-lobby"||scope.ClassListContains("lobby-spatial-navigation"))||scope.ClassListContains("orbital-keyboard")||scope.ClassListContains("result-spatial-navigation"))&&focused!=null)
            {
                var axis=new Vector2(direction.x,-direction.y);var origin=focused.worldBound.center;
                var next=controls.Where(x=>x!=focused&&Vector2.Dot(x.worldBound.center-origin,axis)>1)
                    .OrderBy(x=>{var delta=x.worldBound.center-origin;return Vector2.Dot(delta,axis)+4*Mathf.Abs(delta.x*axis.y-delta.y*axis.x);}).FirstOrDefault();
                Focus(next??focused);return;
            }
            if(direction.x!=0&&Adjust(focused,(int)Mathf.Sign(direction.x)))return;
            int index=controls.IndexOf(focused),step=direction.y>0||direction.x<0?-1:1;
            Focus(controls[(index<0?0:(index+step+controls.Count)%controls.Count)]);
        }
        public void Activate()
        {
            var element=Current(Controls());if(!Visible(element))return;
            if(ScopeNavigation?.Submit(element)==true){UpdateHints();return;}
            if(element is LobbyColorField color){ActivateElement(color.Trigger);return;}
            if(element is TextField text){if(UsingGamepad)OpenKeyboard(text);else{editingField=text;text.Focus();text.SelectAll();}return;}
            if(element is Toggle toggle){toggle.value=!toggle.value;return;}
            if(element is DropdownField dropdown){OpenDropdown(dropdown);return;}
            ActivateElement(element);
        }
        public void ActivateElement(VisualElement element)
        {
            if(element is DropdownField dropdown){OpenDropdown(dropdown);return;}
            dispatching=true;
            try{using(var evt=NavigationSubmitEvent.GetPooled()){evt.target=element;ownedSubmits.Add(evt);element.SendEvent(evt);}}
            finally{dispatching=false;}
        }
        public void Back() => HandleBack(gamepadBack: false);

        private void HandleBack(bool gamepadBack)
        {
            armed = false;
            if (ScopeNavigation?.Cancel(gamepadBack) == true)
            {
                UpdateHints();
                return;
            }
            back?.Invoke();
        }
        internal bool Adjust(VisualElement element,int step)
        {
            if(element?.userData is Action<int> custom){custom(step);return true;}
            if(element is Slider slider){slider.value=Mathf.Clamp(slider.value+step*(slider.highValue-slider.lowValue)/20f,slider.lowValue,slider.highValue);return true;}
            if(element is SliderInt integer){integer.value=Mathf.Clamp(integer.value+step,integer.lowValue,integer.highValue);return true;}
            if(element is Toggle toggle){toggle.value=step>0;return true;}
            return false;
        }
        internal VisualElement Current(List<VisualElement> controls)
        {
            var focused=root.focusController?.focusedElement as VisualElement;
            return controls.FirstOrDefault(x=>x==focused)??controls.FirstOrDefault(x=>x.Contains(focused))??controls.FirstOrDefault();
        }
        internal List<VisualElement> Controls()=>scope==null?new List<VisualElement>():scope.Query<VisualElement>().ToList().Where(x=>(x.ClassListContains("result-focusable")||x is LobbyColorField||x is Button&&x.GetFirstAncestorOfType<LobbyColorField>()==null||x is Toggle||x is Slider||x is SliderInt||x is DropdownField||x is TextField||x is ScrollView&&(x.name=="controls-scroll"||x.name=="history-scroll"||x.ClassListContains("menu-scroll-focus")))&&Visible(x)&&(ScopeNavigation?.IncludesControl(x)??true)).ToList();
        public static bool Visible(VisualElement element)
        {
            if(element==null||!element.enabledInHierarchy||!element.focusable)return false;
            for(var e=element;e!=null;e=e.parent)if(e.style.display.value==DisplayStyle.None||e.resolvedStyle.display==DisplayStyle.None||e.resolvedStyle.visibility==Visibility.Hidden)return false;
            return true;
        }
        internal void Focus(VisualElement element)
        {
            if(element==null)return;element.Focus();lastFocus=element.name;
            for(var parent=element.parent;parent!=null;parent=parent.parent)if(parent is ScrollView scroll){scroll.ScrollTo(element);break;}UpdateHints();
        }
        private void KeyUp(KeyUpEvent evt)=>pressedKeys.Remove(evt.keyCode);
        private void Wheel(WheelEvent evt){if(keyboardAllowed?.Invoke()!=false){UsingGamepad=false;UpdateHints();}}
        private void KeyDown(KeyDownEvent evt)
        {
            if(scope==null||dispatching||DropdownOpen&&dropdownOverlay==null)return;if(keyboardAllowed?.Invoke()==false){evt.StopImmediatePropagation();root.focusController?.IgnoreEvent(evt);return;}UsingGamepad=false;UpdateHints();
            if ((evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter) && ChatOwnsEnter?.Invoke() == true)
            {
                evt.StopImmediatePropagation();
                root.focusController?.IgnoreEvent(evt);
                return;
            }
            // Directional focus is distinct from editing: Enter or a pointer enters native text editing.
            var textTarget=evt.target as TextField??(evt.target as VisualElement)?.GetFirstAncestorOfType<TextField>();
            if(textTarget!=null&&evt.character>=32&&!evt.ctrlKey&&!evt.altKey)editingField=textTarget;
            bool typing=editingField!=null&&evt.target is VisualElement target&&(target==editingField||editingField.Contains(target));
            if (!typing && KeyboardShortcut?.Invoke(evt) == true)
            {
                evt.StopImmediatePropagation();
                root.focusController?.IgnoreEvent(evt);
                return;
            }
            if (typing && textTarget.userData is Action submit && (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter))
            {
                if (pressedKeys.Add(evt.keyCode)) submit();
                evt.StopImmediatePropagation();
                root.focusController.IgnoreEvent(evt);
                return;
            }
            bool oneShot=evt.keyCode==KeyCode.Escape||!typing&&(evt.keyCode==KeyCode.Return||evt.keyCode==KeyCode.KeypadEnter||evt.keyCode==KeyCode.Space);
            if(oneShot&&!pressedKeys.Add(evt.keyCode)){evt.StopImmediatePropagation();root.focusController?.IgnoreEvent(evt);return;}
            if(evt.keyCode==KeyCode.Escape)Back();
            else if(evt.keyCode==KeyCode.Tab)
            {
                var controls=Controls();
                if(controls.Count>0)
                {
                    int index=controls.IndexOf(Current(controls));
                    Focus(controls[(index+(evt.shiftKey?-1:1)+controls.Count)%controls.Count]);
                }
            }
            else if(!typing&&evt.keyCode==KeyCode.UpArrow)Move(Vector2.up);
            else if(!typing&&evt.keyCode==KeyCode.DownArrow)Move(Vector2.down);
            else if(!typing&&evt.keyCode==KeyCode.LeftArrow)Move(Vector2.left);
            else if(!typing&&evt.keyCode==KeyCode.RightArrow)Move(Vector2.right);
            else if(!typing&&(evt.keyCode==KeyCode.Return||evt.keyCode==KeyCode.KeypadEnter||evt.keyCode==KeyCode.Space))Activate();
            else return;
            evt.StopImmediatePropagation();root.focusController?.IgnoreEvent(evt);
        }
        private void BlockMove(NavigationMoveEvent evt){if((Active||worldOwnsInput?.Invoke()==true||WorldOwnsNavigation?.Invoke()==true)&&!dispatching&&(!DropdownOpen||dropdownOverlay!=null)){evt.StopImmediatePropagation();root.focusController?.IgnoreEvent(evt);}}
        private void BlockSubmit(NavigationSubmitEvent evt){if(ownedSubmits.Remove(evt))return;if((!DropdownOpen||dropdownOverlay!=null)&&(Active||worldOwnsInput?.Invoke()==true))evt.StopImmediatePropagation();}
        private void BlockCancel(NavigationCancelEvent evt){if((Active||worldOwnsInput?.Invoke()==true)&&!dispatching&&(!DropdownOpen||dropdownOverlay!=null))evt.StopImmediatePropagation();}
        private void PointerDown(PointerDownEvent evt)
        {
            if(keyboardAllowed?.Invoke()==false)return;UseKeyboardMouse();
            var target=evt.target as VisualElement;
            editingField=target as TextField??target?.GetFirstAncestorOfType<TextField>();
            var dropdown=target as DropdownField??target?.GetFirstAncestorOfType<DropdownField>();
            if(scope!=null&&dropdown!=null&&scope.Contains(dropdown)&&evt.button==0)
            {OpenDropdown(dropdown);evt.StopImmediatePropagation();root.focusController?.IgnoreEvent(evt);}
        }
        public void UpdateHints()
        {
            var pad=gamepad();bool show=PadHints&&pad!=null;
            if(scope!=null)
            {
                foreach(var glyph in scope.Query<NativeControllerGlyph>(name:"menu-pad-glyph").ToList())glyph.RemoveFromHierarchy();
                var focused = root.focusController?.focusedElement as VisualElement;
                foreach(var glyph in scope.Query<NativeControllerGlyph>().ToList())
                {
                    bool glyphVisible = show;
                    if (glyph.name == "match-confirm-glyph") glyphVisible &= glyph.parent == focused;
                    glyph.SetMenuVisibility(glyphVisible,pad);
                }
                if(show)foreach(var button in scope.Query<Button>().ToList())
                {
                    if(!Visible(button)||button.Q<NativeControllerGlyph>()!=null)continue;
                    bool isBack=back!=null&&(button.name?.EndsWith("-back")==true||button.name?.EndsWith("-cancel")==true);
                    bool isReset=scope.name=="settings-screen"&&button.name=="settings-reset-all";
                    if(!isReset&&!isBack)continue;
                    var glyph=new NativeControllerGlyph(isReset?"Y":"B",()=>gamepad(),false){name="menu-pad-glyph"};
                    glyph.AttachToButton(button);
                }
            }
            if(ScopeNavigation!=null){if(show)ScopeNavigation.Hints(pad);else if(ScopeNavigation is PostMatchResultsView result)result.HideGamepadHints();}
            if(hints!=null)hints.text="";
        }
        internal const string CompactDropdownClass="menu-dropdown-compact";

        private void OpenDropdown(DropdownField field)
        {
            if(!field.enabledInHierarchy||dropdownAnchor==field||field.choices.Count==0)return;
            var oldScope=scope;var oldBack=back;var oldHints=hints;
            if(dropdownOverlay!=null)CloseDropdown(false);
            var overlay=new VisualElement{name="menu-dropdown-overlay"};
            overlay.style.position=Position.Absolute;overlay.style.left=overlay.style.right=overlay.style.top=overlay.style.bottom=0;
            root.Add(overlay);
            var popup=new VisualElement();popup.AddToClassList("unity-base-dropdown");popup.AddToClassList("menu-dropdown-popup");popup.style.position=Position.Absolute;
            float availableWidth=root.resolvedStyle.width,availableHeight=root.resolvedStyle.height;
            bool alignToInput = field.ClassListContains(CompactDropdownClass) && !string.IsNullOrEmpty(field.label);
            var anchorElement = alignToInput ? field.Q(className: DropdownField.inputUssClassName) ?? field : field;
            var anchor = root.WorldToLocal(anchorElement.worldBound);
            float height=Mathf.Min(field.choices.Count*38,availableHeight-16);
            popup.style.top=Mathf.Clamp(anchor.yMax+height<=availableHeight?anchor.yMax:anchor.yMin-height,0,Mathf.Max(0,availableHeight-height));
            popup.style.width=availableWidth;popup.style.height=height;popup.style.opacity=0;overlay.Add(popup);
            var scroll=OrbitalTheme.Scroll();scroll.style.flexGrow=1;scroll.style.minHeight=0;popup.Add(scroll);
            Button selected=null;
            for(int i=0;i<field.choices.Count;i++)
            {
                int index=i;var option=new Button(){name="menu-dropdown-option-"+i};option.AddToClassList("unity-base-dropdown__item");
                option.EnableInClassList("menu-dropdown-alternate", i % 2 != 0);
                option.style.height=38;option.style.flexShrink=0;option.style.marginLeft=option.style.marginRight=option.style.marginTop=option.style.marginBottom=0;
                var label=new Label(field.choices[i]){pickingMode=PickingMode.Ignore};label.AddToClassList("unity-base-dropdown__label");label.style.whiteSpace=WhiteSpace.Normal;option.Add(label);
                void Apply(){if(dropdownOverlay!=overlay)return;CloseDropdown(true);field.index=index;}
                option.clicked+=Apply;
                if (i == field.index)
                {
                    option.AddToClassList("menu-dropdown-selected");
                    selected = option;
                }
                scroll.Add(option);
            }
            // Measure once the option labels have their panel font and spacing.
            void FitPopup(GeometryChangedEvent evt)
            {
                popup.UnregisterCallback<GeometryChangedEvent>(FitPopup);
                const float minimumOptionWidth = 44;
                float width = Mathf.Max(minimumOptionWidth, alignToInput ? anchor.width : 0);
                foreach (var label in scroll.Query<Label>(className: "unity-base-dropdown__label").ToList())
                {
                    float textWidth = label.MeasureTextSize(label.text, 0, VisualElement.MeasureMode.Undefined,
                        0, VisualElement.MeasureMode.Undefined).x;
                    width = Mathf.Max(width, Mathf.Ceil(textWidth + HorizontalSpace(label.resolvedStyle) +
                        HorizontalSpace(label.parent.resolvedStyle)));
                }
                width = Mathf.Min(width, availableWidth);
                popup.style.left = Mathf.Clamp(anchor.xMin, 0, availableWidth - width);
                popup.style.width = width;
                popup.style.opacity = 1;
            }
            popup.RegisterCallback<GeometryChangedEvent>(FitPopup);
            dropdownRestore=()=>SetScope(oldScope,oldBack,field,oldHints);
            DismissPopupOnOutsidePress(overlay,field,()=>CloseDropdown(true));
            // SetScope cancels an older popup, so establish this popup's identity afterwards.
            SetScope(overlay,()=>CloseDropdown(true),selected);dropdownOverlay=overlay;dropdownAnchor=field;
        }
        private static float HorizontalSpace(IResolvedStyle style) =>
            style.marginLeft + style.marginRight + style.paddingLeft + style.paddingRight +
            style.borderLeftWidth + style.borderRightWidth;
        internal static void DismissPopupOnOutsidePress(VisualElement overlay,VisualElement anchor,Action close)
        {
            overlay.RegisterCallback<PointerDownEvent>(evt=>
            {
                if(evt.target!=overlay)return;
                if(!anchor.worldBound.Contains(evt.position))close();
                evt.StopImmediatePropagation();
            });
        }
        private Action dropdownRestore;
        private void CloseDropdown(bool restore)
        {
            var overlay=dropdownOverlay;var action=dropdownRestore;
            dropdownOverlay=null;dropdownAnchor=null;dropdownRestore=null;overlay?.RemoveFromHierarchy();
            if(restore)action?.Invoke();
        }
        private void OpenKeyboard(TextField field)
        {
            var oldScope=scope;var oldBack=back;var oldHints=hints;string original=field.value;string editing=original;bool numeric=field.userData is Action<int>;
            var curtain = new VisualElement();
            curtain.AddToClassList("orbital-keyboard-curtain");
            root.Add(curtain);
            var keyboard=new VisualElement();keyboard.AddToClassList("orbital-keyboard");curtain.Add(keyboard);
            keyboard.Add(OrbitalTheme.Text(string.IsNullOrEmpty(field.label) ? "Ввод текста" : field.label, "orbital-body"));
            string DisplayValue()=>field.isPasswordField?new string('•',editing.Length):editing;
            var preview=OrbitalTheme.Text(DisplayValue(),"orbital-title");keyboard.Add(preview);
            var keys=new VisualElement();keys.AddToClassList("orbital-keyboard-keys");keyboard.Add(keys);
            bool russian=true, upper=true, symbols=false;
            Action close=()=>{curtain.RemoveFromHierarchy();SetScope(oldScope,oldBack,field,oldHints);};
            void Append(char key)
            {
                if (field.maxLength >= 0 && editing.Length >= field.maxLength) return;
                editing += key;
                preview.text = DisplayValue();
            }
            void Rebuild()
            {
                keys.Clear();
                string letters = numeric ? "" : russian ? "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ" : "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
                string characters = symbols ? "!@#$%^&*()+={}[]:;,.?/|~`<>-_\\\"'" : (upper ? letters : letters.ToLowerInvariant()) + "0123456789-_.";
                foreach (char c in characters) keys.Add(OrbitalTheme.Action(c.ToString(), () => Append(c)));
            }
            Rebuild();var actions=new VisualElement();actions.AddToClassList("orbital-toolbar");keyboard.Add(actions);
            if(!numeric)actions.Add(OrbitalTheme.Action("Пробел",()=>Append(' ')));
            actions.Add(OrbitalTheme.Action("⌫",()=>{if(editing.Length>0)editing=editing.Substring(0,editing.Length-1);preview.text=DisplayValue();}));
            if (!numeric)
            {
                actions.Add(OrbitalTheme.Action("аА", () => { upper = !upper; symbols = false; Rebuild(); }));
                actions.Add(OrbitalTheme.Action("#+=", () => { symbols = !symbols; Rebuild(); }));
                actions.style.flexWrap = Wrap.Wrap;
            }
            if(!numeric)actions.Add(OrbitalTheme.Action("RU / EN",()=>{russian=!russian;symbols=false;Rebuild();SetScope(keyboard,()=>{field.value=original;close();});}));
            actions.Add(OrbitalTheme.Action("Готово",()=>{field.value=editing;close();if(field.userData is Action submit)submit();},primary:true));
            SetScope(keyboard,()=>{field.value=original;close();});
        }
        public void Dispose()
        {
            root.UnregisterCallback<KeyDownEvent>(KeyDown,TrickleDown.TrickleDown);
            root.UnregisterCallback<KeyUpEvent>(KeyUp,TrickleDown.TrickleDown);root.UnregisterCallback<WheelEvent>(Wheel,TrickleDown.TrickleDown);
            root.UnregisterCallback<NavigationMoveEvent>(BlockMove,TrickleDown.TrickleDown);
            root.UnregisterCallback<NavigationSubmitEvent>(BlockSubmit,TrickleDown.TrickleDown);
            root.UnregisterCallback<NavigationCancelEvent>(BlockCancel,TrickleDown.TrickleDown);
            root.UnregisterCallback<PointerDownEvent>(PointerDown,TrickleDown.TrickleDown);CloseDropdown(false);scope=null;
        }
    }
}
