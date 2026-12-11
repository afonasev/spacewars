using System;
using System.Reflection;
using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using Spacewars.Presentation;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

public sealed class NativeMainMenuTests
{
    private static IEnumerator Capture(NativeMainMenu menu,string name,int width=1280,int height=800,VisualElement screen=null)
    {
        string output=Environment.GetEnvironmentVariable("LOBBY_LAYOUT_EVIDENCE");if(string.IsNullOrEmpty(output))yield break;
        var panel=menu.GetComponent<UIDocument>().panelSettings;var texture=new RenderTexture(width,height,24);texture.Create();panel.targetTexture=texture;
        try
        {
            screen=screen??menu.ScreenRoot;
            // A fresh capture target needs every retained UI element repainted, even if its layout did not change.
            foreach(var element in screen.Query<VisualElement>().ToList())element.MarkDirtyRepaint();
            for(int i=0;i<5;i++)yield return null;
            var copyright=screen.Q<Label>("menu-copyright");
            if (screen == menu.ScreenRoot)
            {
                Assert.That(copyright, Is.Not.Null, name + " main menu copyright");
                Assert.AreEqual(DisplayStyle.Flex,copyright.resolvedStyle.display,name+" copyright display");
                Debug.Log(name+" copyright bounds "+copyright.worldBound+" screen "+screen.worldBound);
                Assert.Greater(copyright.worldBound.height,0,name+" copyright height");
                Assert.LessOrEqual(copyright.worldBound.yMax,screen.worldBound.yMax,name+" copyright viewport");
            }
            else
            {
                Assert.That(copyright, Is.Null, name + " copyright is only shown on the main menu");
            }
            var prior=RenderTexture.active;RenderTexture.active=texture;var png=new Texture2D(width,height,TextureFormat.RGB24,false);
            try{png.ReadPixels(new Rect(0,0,width,height),0,0);png.Apply();System.IO.Directory.CreateDirectory(output);System.IO.File.WriteAllBytes(System.IO.Path.Combine(output,name+".png"),png.EncodeToPNG());}
            finally{RenderTexture.active=prior;UnityEngine.Object.Destroy(png);}
        }
        finally{panel.targetTexture=null;texture.Release();UnityEngine.Object.Destroy(texture);}
    }
    [UnityTest]
    public IEnumerator CommandPostEntranceRunsOnceAndReturnsParked()
    {
        CommandPostBackdrop.BeginSession();
        var host = new GameObject("command post entrance");
        GameObject returned = null;
        try
        {
            var menu = host.AddComponent<NativeMainMenu>();
            menu.Replays = menu.LoadMatch = menu.Network = () => {};
            yield return null;
            var scout = menu.ScreenRoot.Q<Image>("Scout");
            Assert.That(scout.image, Is.Not.Null);
            Assert.That(scout.style.translate.value.x.value, Is.GreaterThan(350));
            Assert.That(menu.ScreenRoot.Q<Button>("main-play").enabledSelf, Is.True);

            string evidence = Environment.GetEnvironmentVariable("COMMAND_POST_CAPTURE");
            if (!string.IsNullOrEmpty(evidence))
                yield return RecordCommandPost(menu, evidence);
            else
                yield return new WaitForSecondsRealtime(4.0f);

            Assert.That(scout.style.translate.value.x.value, Is.Zero.Within(.01));
            float idle = scout.style.translate.value.y.value;
            bool moved = false;
            for (int i = 0; i < 12; i++)
            {
                yield return null;
                float y = scout.style.translate.value.y.value;
                Assert.That(Mathf.Abs(y), Is.LessThanOrEqualTo(.15f));
                moved |= Mathf.Abs(idle - y) > .02f;
            }
            Assert.That(moved, Is.True, "Parked engine idles.");
            menu.Navigation.ActivateElement(menu.ScreenRoot.Q<Button>("main-settings"));
            yield return null;
            Assert.That(menu.ScreenRoot.style.display.value, Is.EqualTo(DisplayStyle.None));
            menu.RestoreFocus();
            Assert.That(scout.style.translate.value.x.value, Is.Zero.Within(.01));
            UnityEngine.Object.DestroyImmediate(host);
            returned = new GameObject("return from match");
            var next = returned.AddComponent<NativeMainMenu>();
            yield return null;
            Assert.That(next.ScreenRoot.Q<Image>("Scout").style.translate.value.x.value, Is.Zero.Within(.01));
        }
        finally
        {
            if (host) UnityEngine.Object.DestroyImmediate(host);
            if (returned) UnityEngine.Object.DestroyImmediate(returned);
        }
    }

    [UnityTest]
    public IEnumerator RollingTyresStopAndFloodlightsFollowIndependentWorldSweeps()
    {
        CommandPostBackdrop.BeginSession();
        var host = new GameObject("command post running gear and lighting");
        try
        {
            var menu = host.AddComponent<NativeMainMenu>();
            yield return null;
            yield return null;
            var scene = menu.ScreenRoot.Q<CommandPostBackdrop>();
            var wheel = scene.Q<Image>("ScoutTyres");
            var hull = scene.Q<Image>("Scout");
            var lamps = scene.Q<CommandPostWorkLights>();
            Assert.That(wheel.image && lamps.image);
            var firstPhase = wheel.uv;
            var leftFrames = new System.Collections.Generic.HashSet<Quaternion>();
            var rightFrames = new System.Collections.Generic.HashSet<Quaternion>();
            bool turned = false, separateSuspension = false, independent = false;
            for (int i = 0; i < 64; i++)
            {
                scene.Advance(.125f);
                leftFrames.Add(lamps.Rotation(0));
                rightFrames.Add(lamps.Rotation(1));
                independent |= Mathf.Abs(Mathf.DeltaAngle(0, lamps.Rotation(0).eulerAngles.y)) != Mathf.Abs(Mathf.DeltaAngle(0, lamps.Rotation(1).eulerAngles.y));
                turned |= wheel.uv != firstPhase;
                separateSuspension |= Mathf.Abs(hull.style.rotate.value.angle.value) > .3f;
            }
            Assert.That(turned && separateSuspension && independent, Is.True);
            Assert.That(leftFrames.Count, Is.GreaterThan(6));
            Assert.That(rightFrames.Count, Is.GreaterThan(6));
            var parked = wheel.uv;
            var ground = wheel.style.translate.value;
            var panes = scene.Query<Image>("WindowShadows").ToList();
            Assert.That(panes.Count, Is.EqualTo(3));
            Assert.That(panes[0].style.opacity.value, Is.EqualTo(1).Within(.01));
            scene.Advance(6);
            Assert.That(panes[0].style.opacity.value, Is.Zero.Within(.01));
            Assert.That(wheel.uv, Is.EqualTo(parked));
            Assert.That(wheel.style.translate.value, Is.EqualTo(ground));
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }

    [UnityTest]
    public IEnumerator WorkLightLayerKeepsClearSkyAndFiltersTheOpaqueHeads()
    {
        var host = new GameObject("command post light coverage");
        Texture2D pixels = null;
        var previous = RenderTexture.active;
        try
        {
            var menu = host.AddComponent<NativeMainMenu>();
            yield return null;
            yield return null;
            var lamps = menu.ScreenRoot.Q<CommandPostWorkLights>();
            lamps.Present(0);
            var layer = (RenderTexture)lamps.image;
            // Roof-height strip, including clear sky on either side of the left fixture.
            var strip = new Rect(205, 275, 110, 75);
            pixels = new Texture2D((int)strip.width, (int)strip.height, TextureFormat.RGBA32, false);
            RenderTexture.active = layer;
            pixels.ReadPixels(strip, 0, 0);
            pixels.Apply();
            var colours = pixels.GetPixels32();
            Assert.That(System.Array.Exists(colours, p => p.a == 0), "Sky must show through");
            Assert.That(System.Array.Exists(colours, p => p.a == 255), "The lamp head must be visible");
            Assert.That(System.Array.Exists(colours, p => p.a > 32 && p.a < 224), "Filter silhouette coverage");
        }
        finally
        {
            RenderTexture.active = previous;
            if (pixels) UnityEngine.Object.DestroyImmediate(pixels);
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [UnityTest]
    public IEnumerator ParkedChassisHasOnlySubpixelIdleFromTheFirstStoppedFrame()
    {
        CommandPostBackdrop.BeginSession();
        var host = new GameObject("scout settling");
        try
        {
            var menu = host.AddComponent<NativeMainMenu>();
            yield return null;
            yield return null;
            var scene = menu.ScreenRoot.Q<CommandPostBackdrop>();
            var hull = scene.Q<Image>("Scout");
            int parked = 0;
            float peak = 0;
            for (int i = 0; i < 540; i++)
            {
                scene.Advance(1f / 60);
                var offset = hull.style.translate.value;
                if (offset.x.value > .005f) continue;
                peak = Mathf.Max(peak, Mathf.Abs(offset.y.value));
                Assert.That(Mathf.Abs(hull.style.rotate.value.angle.value), Is.LessThan(.012f));
                parked++;
            }
            Assert.That(parked, Is.GreaterThan(300));
            Assert.That(peak, Is.InRange(.08f,.15f));
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }

    private static IEnumerator RecordCommandPost(NativeMainMenu menu, string folder)
    {
        Directory.CreateDirectory(folder);
        var panel = menu.GetComponent<UIDocument>().panelSettings;
        var target = RenderTexture.GetTemporary(1280, 800, 24);
        var oldTarget = panel.targetTexture;
        var frame = new Texture2D(1280, 800, TextureFormat.RGB24, false);
        try
        {
            panel.targetTexture = target;
            yield return null;
            yield return null;
            double start = Time.realtimeSinceStartupAsDouble;
            // Keep presentation timestamps so a slow editor frame cannot speed up the evidence.
            using var timestamps = new StreamWriter(Path.Combine(folder, "frames.tsv"));
            int index = 0;
            double next = 0;
            while (next < 15)
            {
                double time = Time.realtimeSinceStartupAsDouble - start;
                if (time >= next)
                {
                    var previous = RenderTexture.active;
                    try
                    {
                        RenderTexture.active = target;
                        frame.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                        frame.Apply();
                    }
                    finally { RenderTexture.active = previous; }
                    string name = $"frame-{index++:D4}.jpg";
                    File.WriteAllBytes(Path.Combine(folder, name), frame.EncodeToJPG(90));
                    timestamps.WriteLine(FormattableString.Invariant($"{time:F4}\t{name}"));
                    next = time + 1.0 / 30;
                }
                yield return null;
            }
        }
        finally
        {
            panel.targetTexture = oldTarget;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.Destroy(frame);
        }
    }

    [UnityTest] public IEnumerator ReleaseFooterRemainsReadableInStandardAndCompactWindows()
    {
        var saved=Environment.GetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT");Environment.SetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT",null);
        var go=new GameObject("release footer layout");var menu=go.AddComponent<NativeMainMenu>();yield return null;
        try
        {
            // Example metadata exercises the complete release caption without inventing a dev release date.
            menu.ScreenRoot.Q<Label>("menu-copyright").text=OrbitalTheme.FormatFooter("1.2.3","2026-10-13");
            foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(800,620)})
                yield return Capture(menu,"release-footer-example-"+size.x+"x"+size.y,size.x,size.y);
        }
        finally{UnityEngine.Object.DestroyImmediate(go);Environment.SetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT",saved);}
    }
    [UnityTest]
    public IEnumerator ReplaysOpenAboveSettings()
    {
        var host = new GameObject("replay menu route");
        try
        {
            bool opened = false;
            var menu = host.AddComponent<NativeMainMenu>();
            menu.Replays = () => opened = true;
            yield return null;
            var replays = menu.ScreenRoot.Q<Button>("main-replays");
            var settings = menu.ScreenRoot.Q<Button>("main-settings");
            Assert.That(replays, Is.Not.Null);
            Assert.That(replays.parent, Is.SameAs(settings.parent));
            Assert.That(replays.parent.IndexOf(replays) + 1, Is.EqualTo(settings.parent.IndexOf(settings)));
            menu.Navigation.ActivateElement(replays);
            double deadline = Time.realtimeSinceStartupAsDouble + 2;
            while (!opened && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            Assert.That(opened, Is.True);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
        }
    }

    [TestCase(true, true, true)]
    [TestCase(true, null, true)]
    [TestCase(null, true, true)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(null, null, false)]
    public void ConnectionStatusRequiresAllConfiguredServices(bool? telemetry, bool? internet, bool expected)
    {
        Assert.That(NativeMainMenu.ServicesAvailable(telemetry, internet), Is.EqualTo(expected));
    }

    [UnityTest]
    public IEnumerator MainMenuReportsServerResponseAndKeepsNavigation()
    {
        const string telemetryEndpoint = "SPACEWARS_TELEMETRY_ENDPOINT";
        const string internetEndpoint = "SPACEWARS_INTERNET_SERVICE";
        const string enabledKey = "spacewars.telemetry.enabled";
        string oldTelemetry = Environment.GetEnvironmentVariable(telemetryEndpoint);
        string oldInternet = Environment.GetEnvironmentVariable(internetEndpoint);
        bool hadPreference = PlayerPrefs.HasKey(enabledKey);
        int previous = PlayerPrefs.GetInt(enabledKey);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var target = new RenderTexture(800, 620, 0);
        var host = new GameObject("server connection status fixture");
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Environment.SetEnvironmentVariable(telemetryEndpoint, $"http://127.0.0.1:{port}/v1/telemetry");
            Environment.SetEnvironmentVariable(internetEndpoint, "not-configured");
            PlayerPrefs.SetInt(enabledKey, 1);
            var menu = host.AddComponent<NativeMainMenu>();
            menu.Network = () => {};
            yield return null;
            var document = host.GetComponent<UIDocument>();
            var root = document.rootVisualElement;
            document.panelSettings.targetTexture = target;
            var status = root.Q<Label>("main-server-status");
            Assert.That(status.text, Is.EqualTo("Подключение к серверу…"));

            foreach (int code in new[] { 400, 503 })
            {
                double deadline = Time.realtimeSinceStartupAsDouble + 6;
                var response = Task.Run(() =>
                {
                    using var client = listener.AcceptTcpClient();
                    client.ReceiveTimeout = 5000;
                    using var stream = client.GetStream();
                    using var reader = new StreamReader(stream);
                    var path = reader.ReadLine();
                    int length = 0;
                    for(string header=reader.ReadLine();!string.IsNullOrEmpty(header);header=reader.ReadLine())
                        if(header.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))
                            length=int.Parse(header.Substring(15).Trim());
                    var body = new char[length];
                    reader.ReadBlock(body, 0, length);
                    var reply = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} Status\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    stream.Write(reply, 0, reply.Length);
                    return (path, new string(body));
                });
                while(!response.IsCompleted && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Assert.That(response.Status, Is.EqualTo(TaskStatus.RanToCompletion), response.Exception?.ToString());
                Assert.That(response.Result.path, Does.StartWith("POST /v1/telemetry "));
                Assert.That(response.Result.Item2, Is.EqualTo("{}"));
                string expected = code == 400 ? "Подключение установлено" : "Сервер недоступен";
                while (status.text != expected && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;
                Assert.That(status.text, Is.EqualTo(expected));
                Assert.That(status.tooltip, Does.Contain("Интернет-игра: адрес не настроен"));
                Assert.That(status.worldBound.xMax, Is.EqualTo(menu.ScreenRoot.worldBound.xMax-8).Within(1));
                Assert.That(status.worldBound.yMin, Is.EqualTo(menu.ScreenRoot.worldBound.yMin+6).Within(1));
                Assert.That(status.resolvedStyle.backgroundColor.a, Is.Zero);
                Assert.That(status.worldBound.yMax, Is.LessThanOrEqualTo(root.Q<Label>(className:"orbital-logo").worldBound.yMin));
                Assert.That(root.focusController.focusedElement, Is.SameAs(root.Q<Button>("main-play")));
                yield return Capture(menu, code == 400 ? "server-connected" : "server-unavailable", 800, 620);
                document.panelSettings.targetTexture = target;
                if (code == 400)
                    menu.RestoreFocus();
            }
        }
        finally
        {
            listener.Stop();
            UnityEngine.Object.DestroyImmediate(host);
            UnityEngine.Object.DestroyImmediate(target);
            Environment.SetEnvironmentVariable(telemetryEndpoint, oldTelemetry);
            Environment.SetEnvironmentVariable(internetEndpoint, oldInternet);
            if (hadPreference) PlayerPrefs.SetInt(enabledKey, previous);
            else PlayerPrefs.DeleteKey(enabledKey);
        }
    }

    [UnityTest] public IEnumerator MenuHasNoUpdaterAndDoesNotStartMatch()
    {
        string endpoint=Environment.GetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT");Environment.SetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT",null);
        var go=new GameObject("main menu contract");var menu=go.AddComponent<NativeMainMenu>();bool played=false;menu.Play=()=>played=true;menu.Network=()=>{};
        yield return null;
        try
        {
            var root=go.GetComponent<UIDocument>().rootVisualElement;
            var actions=root.Query<Button>().ToList().FindAll(button=>NativeMenuNavigation.Visible(button));
            CollectionAssert.AreEqual(new[]{"В бой!","Сетевая игра","Настройки","Лаборатория геймдизайна","Выйти"},actions.ConvertAll(button => button.Q<Label>("menu-action-caption")?.text ?? button.text));
            foreach (var action in actions)
            {
                var icon = action.Q("menu-action-icon");
                Assert.That(icon, Is.Not.Null, action.name);
                Assert.That(icon.pickingMode, Is.EqualTo(PickingMode.Ignore), action.name);
            }
            Assert.AreEqual(DisplayStyle.None,root.Q<Button>("main-campaign").style.display.value);
            Assert.IsTrue(root.Q<Button>("main-network").enabledInHierarchy);
            Assert.IsNull(root.Q(className:"orbital-hints"));
            foreach(string name in new[]{"main-update-panel","main-update-status","main-update-spinner","main-update-progress","main-update","main-cancel-update","main-restart","main-check"})Assert.IsNull(root.Q(name),name);
            Assert.False(root.Query<Label>().ToList().Exists(l=>l.text.IndexOf("обновлен",StringComparison.OrdinalIgnoreCase)>=0));
            Assert.False(root.Query<Label>().ToList().Exists(l=>l.text.Contains("ТЕРРИТОРИЯ")));
            Assert.That(played,Is.False,"Displaying the main menu must not start a match.");
            Assert.That(actions[0].enabledSelf,Is.True,"Offline installed gameplay remains available.");
            yield return Capture(menu,"main-menu-network-available");
        }
        finally{UnityEngine.Object.DestroyImmediate(go);Environment.SetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT",endpoint);}
    }
    [UnityTest] public IEnumerator CampaignStartUsesInstalledPlayAdmissionAndKeepsBriefingOnRefusal()
    {
        var saved=Environment.GetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT");Environment.SetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT",null);
        var go=new GameObject("campaign installed play gate");var menu=go.AddComponent<NativeMainMenu>();int launched=0;menu.Campaign=()=>launched++;yield return null;
        var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);listener.Start();string requested=null;
        var server=System.Threading.Tasks.Task.Run(()=>{using(var client=listener.AcceptTcpClient())using(var stream=client.GetStream()){var reader=new System.IO.StreamReader(stream);requested=reader.ReadLine();string line;while(!string.IsNullOrEmpty(line=reader.ReadLine())){}var bytes=System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 409 Conflict\r\nContent-Length: 11\r\nConnection: close\r\n\r\nunavailable");stream.Write(bytes,0,bytes.Length);}});
        try
        {
            var root=go.GetComponent<UIDocument>().rootVisualElement;var field=typeof(NativeMainMenu).GetField("endpoint",BindingFlags.Instance|BindingFlags.NonPublic);field.SetValue(menu,"http://127.0.0.1:"+((System.Net.IPEndPoint)listener.LocalEndpoint).Port);
            menu.Navigation.ActivateElement(root.Q<Button>("main-campaign"));menu.Navigation.ActivateElement(root.Q<Button>("campaign-mission-1"));menu.Navigation.ActivateElement(root.Q<Button>("campaign-start"));
            double until=Time.realtimeSinceStartupAsDouble+5;while((!server.IsCompleted||(bool)typeof(NativeMainMenu).GetField("busy",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(menu))&&Time.realtimeSinceStartupAsDouble<until)yield return null;
            Assert.True(server.IsCompleted&&!server.IsFaulted,server.Exception?.ToString());StringAssert.StartsWith("POST /play ",requested);Assert.AreEqual(0,launched);Assert.IsNotNull(root.Q("campaign-briefing"),"denied launch retains the briefing for retry");
            field.SetValue(menu,null);menu.Navigation.ActivateElement(root.Q<Button>("campaign-start"));yield return null;Assert.AreEqual(1,launched);Assert.IsNull(root.Q("campaign-menu"));
        }
        finally{listener.Stop();UnityEngine.Object.DestroyImmediate(go);Environment.SetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT",saved);}
    }




    [UnityTest] public IEnumerator LauncherReadinessDoesNotExposeUpdatesOrPollStatus()
    {
        var saved=Environment.GetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT");var savedToken=Environment.GetEnvironmentVariable("SPACEWARS_UPDATE_TOKEN");
        var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);listener.Start();
        Environment.SetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT","http://127.0.0.1:"+((System.Net.IPEndPoint)listener.LocalEndpoint).Port);Environment.SetEnvironmentVariable("SPACEWARS_UPDATE_TOKEN","fixture-token");
        string first=null,authorization=null;
        var server=System.Threading.Tasks.Task.Run(()=>{using(var client=listener.AcceptTcpClient())using(var stream=client.GetStream()){
            var reader=new System.IO.StreamReader(stream);first=reader.ReadLine();string line;while(!string.IsNullOrEmpty(line=reader.ReadLine()))if(line.StartsWith("Authorization:"))authorization=line;
            var body="{\"state\":\"available\",\"available\":\"99.0\"}";var bytes=System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: "+body.Length+"\r\nConnection: close\r\n\r\n"+body);stream.Write(bytes,0,bytes.Length);
        }});
        var go=new GameObject("launcher readiness without updater UI");var menu=go.AddComponent<NativeMainMenu>();
        try{
            double deadline=Time.realtimeSinceStartupAsDouble+15;while(!server.IsCompleted&&Time.realtimeSinceStartupAsDouble<deadline)yield return null;
            Assert.True(server.IsCompleted&&!server.IsFaulted,server.Exception?.ToString());StringAssert.StartsWith("POST /ready ",first);Assert.AreEqual("Authorization: Bearer fixture-token",authorization);
            yield return new WaitForSecondsRealtime(.65f);
            Assert.False(listener.Pending(),"Game must not poll /status after readiness.");Assert.IsNull(menu.ScreenRoot.Q("main-update-panel"));Assert.True(menu.ScreenRoot.Q<Button>("main-play").enabledSelf);
            Assert.False(menu.ScreenRoot.Query<Label>().ToList().Exists(l=>l.text.Contains("99.0")||l.text.IndexOf("обновлен",StringComparison.OrdinalIgnoreCase)>=0));
        }finally{listener.Stop();UnityEngine.Object.DestroyImmediate(go);Environment.SetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT",saved);Environment.SetEnvironmentVariable("SPACEWARS_UPDATE_TOKEN",savedToken);}
    }

    [UnityTest] public IEnumerator SettingsKeepsControlHelpWithoutReleaseHistory()
    {
        var saved=Environment.GetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT");
        Environment.SetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT",null);
        var go=new GameObject("Settings routes fixture");
        try
        {
            var menu=go.AddComponent<NativeMainMenu>();
            yield return null;
            var root=go.GetComponent<UIDocument>().rootVisualElement;
            Assert.IsNull(root.Q("main-controls"));
            Assert.IsNull(root.Q("main-history"));
            menu.Navigation.ActivateElement(root.Q<Button>("main-settings"));
            var settings=root.Q("settings-screen");
            Assert.NotNull(settings);
            Assert.IsNull(settings.Q("settings-history"));
            Assert.IsNull(root.Q("release-history"));
            menu.Navigation.ActivateElement(settings.Q<Button>("settings-tab-Управление"));
            var controls=settings.Q<Button>("settings-controls");
            menu.Navigation.ActivateElement(controls);
            Assert.AreEqual(DisplayStyle.None,settings.style.display.value);
            menu.Navigation.Back();
            yield return null;
            Assert.AreEqual(DisplayStyle.Flex,settings.style.display.value);
            Assert.AreSame(controls,root.focusController.focusedElement);
            Assert.AreEqual(DisplayStyle.None,menu.ScreenRoot.style.display.value);
            yield return Capture(menu,"settings-without-history-800x620",800,620,settings);
            menu.Navigation.Back();
            Assert.IsNull(root.Q("settings-screen"));
            Assert.AreSame(root.Q<Button>("main-settings"),root.focusController.focusedElement);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
            Environment.SetEnvironmentVariable("SPACEWARS_UPDATE_ENDPOINT",saved);
        }
    }
}
