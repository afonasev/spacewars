using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Spacewars.Input;
using Spacewars.Presentation;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

public sealed class NativeDisplaySettingsTests
{
    private readonly string[] ints={PlayableKeyboardLayout.PreferenceKey,"spacewars.display.fullscreen","spacewars.display.shadows","spacewars.display.vsync","spacewars.display.width","spacewars.display.height",NativeDevicePreferences.Prefix+"showPing",NativeDevicePreferences.Prefix+"showFps",NativeDevicePreferences.Prefix+"showTps"};
    private readonly string[] floats={"spacewars.controls.mapCursorSpeed","spacewars.controls.cameraSpeed",NativeCameraScrollSettings.EdgeKey,NativeCameraScrollSettings.ArrowKey};
    private readonly Dictionary<string,int> oldInts=new Dictionary<string,int>();
    private readonly Dictionary<string,float> oldFloats=new Dictionary<string,float>();
    private readonly Dictionary<Light,LightShadows> oldLights=new Dictionary<Light,LightShadows>();
    private GameObject host;
    private PanelSettings panel;
    private NativeMenuNavigation navigation;
    private int oldVSyncCount;
    private float oldVolume;
    [SetUp] public void Setup()
    {
        oldInts.Clear();oldFloats.Clear();oldLights.Clear();
        oldVSyncCount=QualitySettings.vSyncCount;oldVolume=AudioListener.volume;
        foreach(var key in ints){if(PlayerPrefs.HasKey(key))oldInts[key]=PlayerPrefs.GetInt(key);PlayerPrefs.DeleteKey(key);}
        foreach(var key in floats){if(PlayerPrefs.HasKey(key))oldFloats[key]=PlayerPrefs.GetFloat(key);PlayerPrefs.DeleteKey(key);}
        foreach(var light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))oldLights[light]=light.shadows;
    }
    [TearDown] public void Cleanup()
    {
        navigation?.Dispose();navigation=null;
        if(host!=null)UnityEngine.Object.DestroyImmediate(host);
        if(panel!=null)UnityEngine.Object.DestroyImmediate(panel);
        foreach(var key in ints){if(oldInts.TryGetValue(key,out int value))PlayerPrefs.SetInt(key,value);else PlayerPrefs.DeleteKey(key);}
        foreach(var key in floats){if(oldFloats.TryGetValue(key,out float value))PlayerPrefs.SetFloat(key,value);else PlayerPrefs.DeleteKey(key);}
        foreach(var pair in oldLights)if(pair.Key!=null)pair.Key.shadows=pair.Value;
        QualitySettings.vSyncCount=oldVSyncCount;AudioListener.volume=oldVolume;
        PlayerPrefs.Save();
    }
    [Test] public void FirstLaunchUsesFullscreenAndMonitorModesHaveSafeFallback()
    {
        Assert.IsTrue(NativeDisplaySettings.Fullscreen);Assert.IsTrue(NativeDisplaySettings.Shadows);
        Assert.IsTrue(NativeDisplaySettings.VSync);
        NativeDisplaySettings.ApplyVSync();
        Assert.AreEqual(1, QualitySettings.vSyncCount);
        Assert.AreEqual(Vector2Int.zero, NativeDisplaySettings.SavedResolution);
        Assert.IsFalse(NativeDevicePreferences.ShowFps);
        Assert.IsFalse(NativeDevicePreferences.ShowTps);
        Assert.IsFalse(NativeDevicePreferences.ShowPing);
        var desktop=new Vector2Int(1920,1080);
        var modes=NativeDisplaySettings.ResolutionOptions(new[]{desktop,new Vector2Int(1280,720),desktop,Vector2Int.zero},desktop);
        CollectionAssert.AreEqual(new[]{new Vector2Int(1280,720),desktop},modes);
        Assert.AreEqual(desktop,NativeDisplaySettings.ResolveResolution(new Vector2Int(3840,2160),modes,desktop));
        Assert.AreEqual(new Vector2Int(1280,720),NativeDisplaySettings.ResolveResolution(new Vector2Int(1280,720),modes,desktop));
        CollectionAssert.AreEqual(new[]{desktop},NativeDisplaySettings.ResolutionOptions(Array.Empty<Vector2Int>(),desktop));
        NativeDisplaySettings.Fullscreen=false;
        Assert.Zero(PlayerPrefs.GetInt("spacewars.display.fullscreen"));Assert.IsFalse(NativeDisplaySettings.Fullscreen);
        NativeDisplaySettings.SetResolution(NativeDisplaySettings.AvailableResolutions[0]);
        Assert.AreEqual(NativeDisplaySettings.AvailableResolutions[0],NativeDisplaySettings.SavedResolution);
    }
    [TestCase(false)] [TestCase(true)] public void VSyncAppliesImmediatelyAndRestoresSavedPreferenceAtStartup(bool enabled)
    {
        NativeDisplaySettings.VSync=enabled;
        Assert.AreEqual(enabled?1:0,QualitySettings.vSyncCount);
        Assert.AreEqual(enabled?1:0,PlayerPrefs.GetInt("spacewars.display.vsync"));
        Assert.AreEqual(enabled,NativeDisplaySettings.VSync);
        QualitySettings.vSyncCount=enabled?0:1;
        typeof(NativeDisplaySettings).GetMethod("Initialize",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
        Assert.AreEqual(enabled?1:0,QualitySettings.vSyncCount,"BeforeSceneLoad initializer restores the saved choice.");
    }
    [Test] public void CameraScrollUsesCameraDirectionsAndFrameIndependentSpeed()
    {
        host=new GameObject("Camera direction test");host.transform.rotation=Quaternion.Euler(48,180,0);
        var right=NativeCameraScrollSettings.Displacement(host.transform,Vector2.right,12,1);
        Assert.Less(right.x,0);Assert.AreEqual(0,right.y);Assert.AreEqual(12,right.magnitude,.001f);
        var up=NativeCameraScrollSettings.Displacement(host.transform,Vector2.up,8,1);Assert.Less(up.z,0);Assert.AreEqual(8,up.magnitude,.001f);
        Assert.AreEqual(NativeCameraScrollSettings.Displacement(host.transform,Vector2.right,12,1f/30),NativeCameraScrollSettings.Displacement(host.transform,Vector2.right,12,1f/60)*2);
        PlayerPrefs.SetFloat(NativeCameraScrollSettings.EdgeKey,20);PlayerPrefs.SetFloat(NativeCameraScrollSettings.ArrowKey,5);
        Assert.AreEqual(20,NativeCameraScrollSettings.EdgeSpeed(8));Assert.AreEqual(5,NativeCameraScrollSettings.ArrowSpeed(12));
        PlayerPrefs.SetFloat(NativeCameraScrollSettings.EdgeKey,float.NaN);Assert.AreEqual(8,NativeCameraScrollSettings.EdgeSpeed(8));
    }
    [Test] public void ShadowsApplyImmediatelyAndNewMatchSunKeepsPreference()
    {
        host=new GameObject("Settings shadow sun");var light=host.AddComponent<Light>();light.type=LightType.Directional;
        NativeDisplaySettings.Shadows=false;Assert.AreEqual(LightShadows.None,light.shadows);
        NativeDisplaySettings.ConfigureSun(light);Assert.AreEqual(LightShadows.None,light.shadows);
        NativeDisplaySettings.Shadows=true;Assert.AreEqual(LightShadows.Soft,light.shadows);
    }
    [UnityTest]
    public IEnumerator DisabledShadowsSkipCoverageUntilReenabled()
    {
        host = new GameObject("Display shadow coverage");
        var light = host.AddComponent<Light>();
        light.type = LightType.Directional;
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.transform.SetParent(host.transform);
        var camera = new GameObject("Display shadow camera").AddComponent<Camera>();
        camera.transform.SetParent(host.transform);
        camera.transform.position = Vector3.back * 4;
        camera.enabled = false;
        var target = new RenderTexture(96, 64, 24);
        camera.targetTexture = target;
        var coverage = camera.gameObject.AddComponent<VisibleShadowCoverage>();
        var profile = IndustrialLightingProfile.Load();
        coverage.Configure(host.transform, profile);
        camera.gameObject.AddComponent<NativeGraphicsBinding>().Configure(null, null, light);
        try
        {
            Assert.True(target.Create());
            yield return null;
            NativeDisplaySettings.Shadows = true;
            camera.Render();
            Assert.AreEqual(1, coverage.LastRendererCount);
            float distance = coverage.LastRequiredDistance;
            Assert.Positive(distance);

            NativeDisplaySettings.Shadows = false;
            camera.Render();
            Assert.AreEqual(LightShadows.None, light.shadows);
            Assert.Zero(coverage.LastRendererCount);
            Assert.Zero(coverage.LastRequiredDistance);
            Assert.Zero(coverage.LastCoverageMilliseconds);

            NativeDisplaySettings.Shadows = true;
            camera.Render();
            Assert.AreEqual(LightShadows.Soft, light.shadows);
            Assert.AreEqual(1, coverage.LastRendererCount);
            Assert.AreEqual(distance, coverage.LastRequiredDistance);
        }
        finally
        {
            camera.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(target);
        }
    }
    [UnityTest] public IEnumerator ControlsPersistAndSettingsRemainNavigableAtSmallViewport()
    {
        host=new GameObject("Settings layout review");panel=ScriptableObject.CreateInstance<PanelSettings>();panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");
        var document=host.AddComponent<UIDocument>();document.panelSettings=panel;var root=document.rootVisualElement;
        var target=new RenderTexture(800,620,0);target.Create();panel.targetTexture=target;OrbitalTheme.ConfigurePanel(panel,root);navigation=new NativeMenuNavigation(root);
        try
        {
            var controls=new NativeLocalControlSettings();var page=NativeSettingsView.Open(root,navigation,()=>{},controls);
            yield return null;yield return null;
            Assert.AreEqual(ScrollerVisibility.Auto,page.Q<ScrollView>("settings-scroll").verticalScrollerVisibility);
            Assert.Greater(page.Q<ScrollView>("settings-scroll").verticalScroller.worldBound.width,0);
            Assert.LessOrEqual(page.Q<ScrollView>("settings-scroll").verticalScroller.worldBound.width,10.5f);
            AssertColumns(page);
            var rail=page.Q("settings-tabs");var pane=page.Q<ScrollView>("settings-scroll");
            Assert.LessOrEqual(rail.worldBound.yMax,pane.worldBound.yMin,"Horizontal tabs stay above the parameters");
            var videoTab=page.Q<Button>("settings-tab-Видео");var audioTab=page.Q<Button>("settings-tab-Звук");
            navigation.SetScope(page,()=>{},videoTab);navigation.Move(Vector2.right);Assert.AreSame(audioTab,root.focusController.focusedElement);
            navigation.Activate();navigation.Move(Vector2.down);
            Assert.IsTrue(pane.Contains(root.focusController.focusedElement as VisualElement),"Down enters the active section.");
            navigation.Move(Vector2.up);Assert.AreSame(audioTab,root.focusController.focusedElement,"Up returns to the active tab.");
            navigation.ActivateElement(videoTab);
            foreach(var name in new[]{"Видео","Звук","Управление","Интерфейс"})
            {
                var tab=page.Q<Button>("settings-tab-"+name);Assert.NotNull(tab);
                Assert.GreaterOrEqual(tab.worldBound.yMin,rail.worldBound.yMin);
                Assert.LessOrEqual(tab.worldBound.yMax,pane.worldBound.yMax,"All tabs remain visible without scrolling");
                navigation.SetScope(page,()=>{},tab);navigation.Activate();yield return null;
                Assert.IsTrue(tab.ClassListContains("settings-tab-selected"));
                foreach(var other in new[]{"Видео","Звук","Управление","Интерфейс"})
                    Assert.AreEqual(other==name?DisplayStyle.Flex:DisplayStyle.None,page.Q("settings-group-"+other).resolvedStyle.display);
                Assert.AreSame(tab,root.focusController.focusedElement,"Activation keeps focus on its tab");
            }
            navigation.ActivateElement(page.Q<Button>("settings-tab-Видео"));
            navigation.SetScope(page,()=>{},page.Q("settings-resolution"));yield return null;
            var vsync=page.Q<Toggle>("settings-vsync");Assert.IsTrue(vsync.value);
            navigation.Move(Vector2.down);navigation.Move(Vector2.down);
            Assert.AreSame(vsync,root.focusController.focusedElement);
            navigation.Activate();Assert.IsFalse(vsync.value);Assert.AreEqual(0,QualitySettings.vSyncCount);
            navigation.Activate();Assert.IsTrue(vsync.value);Assert.AreEqual(1,QualitySettings.vSyncCount);

            string directory = Environment.GetEnvironmentVariable("SPACEWARS_SETTINGS_EVIDENCE");
            var shadowsImpact = page.Q<Label>("settings-shadows-help");
            page.Q<ScrollView>("settings-scroll").ScrollTo(shadowsImpact);
            yield return null;
            yield return null;
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
                Capture(target, Path.Combine(directory, "shadows-impact-800x620.png"));
            }

            navigation.Activate();Assert.IsFalse(vsync.value);
            var edge=page.Q<Slider>("settings-camera-edge");edge.value=edge.highValue;
            var arrows=page.Q<Slider>("settings-camera-arrows");arrows.value=arrows.lowValue;
            Assert.AreEqual(edge.highValue,NativeCameraScrollSettings.EdgeSpeed(8));Assert.AreEqual(arrows.lowValue,NativeCameraScrollSettings.ArrowSpeed(12));
            navigation.ActivateElement(page.Q<Button>("settings-tab-Управление"));
            var keyboardLayout = page.Q<DropdownField>("settings-keyboard-layout");
            Assert.AreEqual(0, keyboardLayout.index);
            keyboardLayout.value = keyboardLayout.choices[1];
            Assert.IsTrue(PlayableKeyboardLayout.IsAlternative);
            Assert.IsNull(page.Q<Slider>("settings-pad-cursorSpeed"));
            Assert.IsNull(page.Q<Slider>("settings-pad-cursorRecenterIdleMs"));
            var mapCursor=page.Q<Slider>("settings-pad-mapCursorSpeed");mapCursor.value=mapCursor.highValue;
            var camera=page.Q<Slider>("settings-pad-cameraSpeed");camera.value=camera.lowValue;
            var reloaded=new NativeLocalControlSettings();Assert.AreEqual(mapCursor.highValue,reloaded.MapCursorSpeed);Assert.AreEqual(controls.CameraSpeed,reloaded.CameraSpeed);
            navigation.ActivateElement(page.Q<Button>("settings-tab-Видео"));
            page.Q<Toggle>("settings-fullscreen").value=false;
            Assert.IsTrue(NativeDisplaySettings.Fullscreen,"Unconfirmed preview must not be saved");
            navigation.ActivateElement(root.Q<Button>("settings-confirm-accept"));
            navigation.ActivateElement(page.Q<Button>("settings-tab-Видео"));
            page.Q<Toggle>("settings-shadows").value=false;
            navigation.Back();page=NativeSettingsView.Open(root,navigation,()=>{},reloaded);
            yield return null;yield return null;
            Assert.AreEqual(1, page.Q<DropdownField>("settings-keyboard-layout").index);
            Assert.AreEqual(edge.highValue,page.Q<Slider>("settings-camera-edge").value);Assert.AreEqual(arrows.lowValue,page.Q<Slider>("settings-camera-arrows").value);
            Assert.IsFalse(page.Q<Toggle>("settings-fullscreen").value);Assert.IsFalse(page.Q<Toggle>("settings-shadows").value);
            Assert.IsFalse(page.Q<Toggle>("settings-vsync").value);Assert.IsFalse(NativeDisplaySettings.VSync);
            Assert.AreSame(page.Q<DropdownField>("settings-resolution"),root.focusController.focusedElement);

            if(!string.IsNullOrEmpty(directory)){Directory.CreateDirectory(directory);Capture(target,Path.Combine(directory,"settings-800x620.png"));}
            var scroll=page.Q<ScrollView>("settings-scroll");
            // Four graphics controls and the cursor recenter slider extend the original focus path.
            navigation.ActivateElement(page.Q<Button>("settings-tab-Управление"));
            navigation.SetScope(page,()=>{},page.Q<Slider>("settings-camera-edge"));
            for(int i=0;i<100&&root.focusController.focusedElement!=page.Q<Button>("settings-controls");i++)navigation.Move(Vector2.down);
            yield return null;yield return null;
            var help=page.Q<Button>("settings-controls");Assert.AreSame(help,root.focusController.focusedElement);
            Assert.GreaterOrEqual(help.worldBound.yMin,scroll.contentViewport.worldBound.yMin-1);
            Assert.LessOrEqual(help.worldBound.yMax,scroll.contentViewport.worldBound.yMax+1);
            var back=page.Q<Button>("settings-back");Assert.GreaterOrEqual(back.worldBound.yMin,root.worldBound.yMin);Assert.LessOrEqual(back.worldBound.yMax,root.worldBound.yMax);
            if(!string.IsNullOrEmpty(directory))Capture(target,Path.Combine(directory,"settings-scrolled-800x620.png"));
            panel.targetTexture=null;target.Release();target.width=1280;target.height=800;target.Create();panel.targetTexture=target;
            navigation.ActivateElement(page.Q<Button>("settings-tab-Видео"));navigation.SetScope(page,()=>{},page.Q<DropdownField>("settings-resolution"));scroll.scrollOffset=Vector2.zero;
            yield return new WaitForSecondsRealtime(.3f);yield return null;
            AssertColumns(page);
            var settingsCard = page.Q(className: "orbital-settings-card");
            Assert.AreEqual(652f, settingsCard.worldBound.width, 1f, "The menu panel keeps the approved compact width.");
            Assert.AreEqual(page.worldBound.xMin+40, settingsCard.worldBound.xMin, 1f, "The panel aligns with the Command Post layout.");
            Assert.GreaterOrEqual(settingsCard.worldBound.height, page.worldBound.height * .9f);
            if(!string.IsNullOrEmpty(directory))Capture(target,Path.Combine(directory,"settings-1280x800.png"));
            scroll.scrollOffset=new Vector2(0,100);yield return null;yield return null;
            if(!string.IsNullOrEmpty(directory))Capture(target,Path.Combine(directory,"settings-camera-scroll-1280x800.png"));
            navigation.ActivateElement(page.Q<Button>("settings-tab-Управление"));
            var layoutField = page.Q<DropdownField>("settings-keyboard-layout");
            navigation.SetScope(page, () => {}, layoutField);
            scroll.scrollOffset = Vector2.zero;
            yield return null;
            yield return null;
            if (!string.IsNullOrEmpty(directory))
                Capture(target, Path.Combine(directory, "settings-keyboard-layout-1280x800.png"));

            navigation.ActivateElement(layoutField);
            yield return null;
            yield return null;
            var layoutInput = layoutField.Q(className: DropdownField.inputUssClassName);
            var popup = root.Q("menu-dropdown-overlay").Q(className: "unity-base-dropdown");
            Assert.LessOrEqual(popup.worldBound.width, 200);
            Assert.AreEqual(layoutInput.worldBound.width, popup.worldBound.width, .5f);
            Assert.AreEqual(layoutInput.worldBound.xMin, popup.worldBound.xMin, .5f);
            if (!string.IsNullOrEmpty(directory))
                Capture(target, Path.Combine(directory, "settings-keyboard-layout-options-1280x800.png"));
            navigation.Back();
            navigation.ActivateElement(page.Q<Button>("settings-tab-Звук"));
            yield return null;
            yield return null;
            var volume = page.Q<Slider>("settings-volume");
            AssertCompactSlider(page,volume);
            if (!string.IsNullOrEmpty(directory))
                Capture(target, Path.Combine(directory, "settings-audio-1280x800.png"));

            var thumb = volume.Q(className: "unity-base-slider__dragger");
            var track = volume.Q(className: "unity-base-slider__tracker");
            var restingThumb = thumb.resolvedStyle.backgroundColor;
            var restingTrack = track.resolvedStyle.backgroundColor;
            navigation.Focus(volume);
            yield return null;
            Assert.AreNotEqual(restingThumb, thumb.resolvedStyle.backgroundColor, "Focus highlights the thumb.");

            navigation.Activate();
            yield return null;
            Assert.IsTrue(volume.ClassListContains("settings-editing"));
            AssertCompactSlider(page,volume);
            Assert.AreNotEqual(restingTrack, track.resolvedStyle.backgroundColor, "Editing highlights the track.");
            if (!string.IsNullOrEmpty(directory))
                Capture(target, Path.Combine(directory, "settings-audio-editing-1280x800.png"));
            navigation.Back();
        }
        finally{panel.targetTexture=null;UnityEngine.Object.DestroyImmediate(target);}
    }
    [UnityTest] public IEnumerator PingCounterIsOptionalAndOnlyVisibleInNetworkMatches()
    {
        host=new GameObject("Network diagnostics test");
        panel=ScriptableObject.CreateInstance<PanelSettings>();
        panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");
        var document=host.AddComponent<UIDocument>();
        document.panelSettings=panel;
        var root=document.rootVisualElement;
        bool networkMatch=false;
        int? milliseconds=null;
        OrbitalTheme.ConfigurePanel(panel,root,pingSource:()=>(networkMatch,milliseconds));
        var ping=root.Q<Label>("device-ping");
        Assert.IsFalse(NativeDevicePreferences.ShowPing);
        NativeDevicePreferences.ShowPing=true;
        yield return new WaitForSecondsRealtime(.6f);
        Assert.AreEqual(DisplayStyle.None,ping.style.display.value);

        networkMatch=true;
        yield return new WaitForSecondsRealtime(.6f);
        Assert.AreEqual(DisplayStyle.Flex,ping.style.display.value);
        Assert.AreEqual("— PING",ping.text);
        Assert.AreEqual(PickingMode.Ignore,ping.pickingMode);

        milliseconds=42;
        yield return new WaitForSecondsRealtime(.6f);
        Assert.AreEqual("42 PING",ping.text);

        milliseconds=0;
        yield return new WaitForSecondsRealtime(.6f);
        Assert.AreEqual("0 PING",ping.text);

        NativeDevicePreferences.ShowPing=false;
        yield return new WaitForSecondsRealtime(.6f);
        Assert.AreEqual(DisplayStyle.None,ping.style.display.value);
    }

    [UnityTest] public IEnumerator SmallWindowAt125PercentFitsCaptionsAndGamepadGlyphs()
    {
        var restore=NativePreferenceWriter.Capture();
        var pad=InputSystem.AddDevice<Gamepad>();
        var target=new RenderTexture(800,620,0);
        target.Create();
        try
        {
            NativeDevicePreferences.UiScale=1.25f;
            NativeDevicePreferences.ShowFps=false;
            NativeDevicePreferences.ShowTps=false;
            host=new GameObject("Small settings window");
            panel=ScriptableObject.CreateInstance<PanelSettings>();
            panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");
            panel.targetTexture=target;
            var document=host.AddComponent<UIDocument>();
            document.panelSettings=panel;
            var root=document.rootVisualElement;
            OrbitalTheme.ConfigurePanel(panel,root);
            navigation=new NativeMenuNavigation(root,()=>pad);
            var page=NativeSettingsView.Open(root,navigation,()=>{});
            yield return null;
            yield return null;
            Assert.AreEqual(1.25f,panel.scale);
            string directory=Environment.GetEnvironmentVariable("SPACEWARS_SETTINGS_EVIDENCE");
            foreach(bool gamepad in new[]{false,true,false,true})
            {
                if(gamepad)navigation.UseGamepad();else navigation.UseKeyboardMouse();
                yield return null;
                yield return null;
                AssertCaptionBounds(page,root,gamepad,pad);
                var body=page.Q("settings-body");
                var viewport=page.Q<ScrollView>("settings-scroll").contentViewport;
                Assert.Greater(viewport.worldBound.height,140,"Room for multiple settings rows");
                foreach(var tab in page.Query<Button>(className:"settings-tab").ToList())
                    Assert.LessOrEqual(tab.worldBound.xMax,page.Q("settings-tabs").worldBound.xMax+1,"All horizontal tabs remain visible");
                Assert.LessOrEqual(viewport.worldBound.yMax,page.Q("settings-status").worldBound.yMin);
                var card = page.Q(className: "orbital-settings-card");
                Assert.GreaterOrEqual(card.worldBound.width, page.worldBound.width * .9f);
                Assert.GreaterOrEqual(card.worldBound.height, page.worldBound.height * .9f);
                Assert.LessOrEqual(page.Q("settings-status").worldBound.yMax,page.Q("settings-actions").worldBound.yMin);
            }
            if(!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
                Capture(target,Path.Combine(directory,"settings-800x620-scale125-gamepad.png"));
            }
            navigation.ActivateElement(page.Q<Button>("settings-reset-all"));
            yield return null;
            yield return null;
            AssertCaptionBounds(root.Q("settings-confirm"),root,true,pad);
            if(!string.IsNullOrEmpty(directory))
                Capture(target,Path.Combine(directory,"settings-800x620-scale125-confirm.png"));
            navigation.Back();
        }
        finally
        {
            if(panel!=null)panel.targetTexture=null;
            UnityEngine.Object.DestroyImmediate(target);
            InputSystem.RemoveDevice(pad);
            restore();
            PlayerPrefs.Save();
        }
    }

    private static void AssertCaptionBounds(VisualElement scope,VisualElement root,bool gamepad,Gamepad pad)
    {
        var buttons=scope.Query<Button>(className:"settings-action").ToList().Where(NativeMenuNavigation.Visible).ToArray();
        Assert.IsNotEmpty(buttons);
        foreach(var button in buttons)
        {
            var caption=button.Q<Label>("settings-action-caption");
            var natural=caption.MeasureTextSize(caption.text,0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined);
            Assert.GreaterOrEqual(caption.worldBound.width,natural.x-1,button.name);
            Assert.That(caption.worldBound.height,Is.InRange(natural.y-1,natural.y+2),button.name);
            Assert.GreaterOrEqual(caption.worldBound.xMin,button.worldBound.xMin,button.name);
            Assert.LessOrEqual(caption.worldBound.xMax,button.worldBound.xMax,button.name);
            Assert.GreaterOrEqual(button.worldBound.yMin,root.worldBound.yMin,button.name);
            Assert.LessOrEqual(button.worldBound.yMax,root.worldBound.yMax,button.name);
            var glyphs=button.Query<NativeControllerGlyph>().ToList();
            var visibleGlyphs=glyphs.Where(g=>g.resolvedStyle.display!=DisplayStyle.None).ToArray();
            Assert.AreEqual(gamepad?1:0,visibleGlyphs.Length,button.name+" visible gamepad glyph count");
            if(gamepad)
            {
                var glyph=visibleGlyphs[0];
                string expected=button.name.EndsWith("-back",StringComparison.Ordinal)||button.name.EndsWith("-cancel",StringComparison.Ordinal)?"B":button.name=="settings-reset-all"?"Y":"A";
                Assert.Greater(glyph.worldBound.width,0,button.name+" glyph has visible bounds");
                Assert.GreaterOrEqual(glyph.worldBound.xMin,button.worldBound.xMin,button.name);
                Assert.LessOrEqual(glyph.worldBound.xMax,button.worldBound.xMax,button.name);
                var symbol=glyph.Q<Label>("controller-glyph-symbol");
                Assert.NotNull(symbol,button.name+" glyph symbol");
                Assert.AreEqual(NativeControllerGlyph.Symbol(expected,pad),symbol.text,button.name+" action glyph");
                Assert.Greater(symbol.worldBound.width,0,button.name+" symbol has bounds");
                Assert.IsFalse(caption.worldBound.Overlaps(symbol.worldBound),button.name+" caption does not overlap its glyph symbol");
            }
        }
    }

    private static void AssertColumns(VisualElement page)
    {
        float left=page.Q<DropdownField>("settings-resolution").Q(className:"unity-base-field__input").worldBound.xMin;
        foreach(string name in new[]{"settings-fullscreen","settings-vsync"})
            Assert.AreEqual(left,page.Q(name).Q(className:"unity-base-field__input").worldBound.xMin,1,name+" control column");
        AssertCompactSlider(page,page.Q<Slider>("settings-graphics-render-scale"));
        foreach(var toggle in page.Query<Toggle>().ToList().Where(t=>t.resolvedStyle.display!=DisplayStyle.None&&t.worldBound.height>0))
        {
            var input=toggle.Q(className:"unity-base-field__input");
            Assert.Zero(input.resolvedStyle.borderLeftWidth,"Checkbox must not have an outer frame");
            Assert.Zero(input.resolvedStyle.backgroundColor.a,"Checkbox must not have an outer background");
        }
    }
    private static void AssertCompactSlider(VisualElement page,Slider slider)
    {
        var input = slider.Q(className: "unity-base-field__input");
        var viewport=page.Q<ScrollView>("settings-scroll").contentViewport;
        Assert.Zero(input.resolvedStyle.borderLeftWidth, slider.name);
        Assert.Zero(input.resolvedStyle.backgroundColor.a, slider.name);
        Assert.Greater(input.worldBound.width, 0, slider.name);
        Assert.GreaterOrEqual(input.worldBound.xMin,viewport.worldBound.xMin-.5f,slider.name+" begins inside the settings viewport");
        Assert.LessOrEqual(input.worldBound.xMax,viewport.worldBound.xMax+.5f,slider.name+" stays inside the settings viewport");
        Assert.LessOrEqual(input.worldBound.width,viewport.worldBound.width+.5f,slider.name+" fits the available settings width");
    }

    private static void Capture(RenderTexture target,string path)
    {
        var previous=RenderTexture.active;var texture=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        try{RenderTexture.active=target;texture.ReadPixels(new Rect(0,0,target.width,target.height),0,0);texture.Apply();File.WriteAllBytes(path,texture.EncodeToPNG());}
        finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(texture);}
    }
}
