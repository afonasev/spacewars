using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using System.Linq;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
public sealed class NativeWreckLabTests
{
    [UnityTest] public IEnumerator LifetimeSavesReloadsAppliesAndMigratesOldRevisions()
    {
        var host=new GameObject("Wreck lab controls");var panel=ScriptableObject.CreateInstance<PanelSettings>();panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");
        var doc=host.AddComponent<UIDocument>();doc.panelSettings=panel;var root=doc.rootVisualElement;OrbitalTheme.Install(root);root.style.width=1280;root.style.height=900;
        var navigation=new NativeMenuNavigation(root);var directory=Path.Combine(Path.GetTempPath(),"spacewars-wreck-lab-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        var texture=new RenderTexture(1280,900,24);texture.Create();panel.targetTexture=texture;OrbitalTheme.ConfigurePanel(panel,root);
        try{
            var baseline=PlayableProfile.Default;var path=Path.Combine(directory,"balance.json");var store=new NativeBalanceStore(baseline,path);var initial=store.Active;bool closed=false;
            var view=new NativeBalanceView(root,navigation,store,()=>closed=true);
            yield return null;view.Page.Q<TextField>("lab-search").value="Время жизни остова";yield return null;
            var lifetime=view.Page.Q<TextField>("lab-field-unitWreckLifetimeSeconds");Assert.NotNull(lifetime);
            view.Page.Q<TextField>("lab-search").value="Неуязвимость нового остова";yield return null;
            var protection=view.Page.Q<TextField>("lab-field-wreckSpawnProtectionSeconds");Assert.NotNull(protection);Assert.AreEqual("2",protection.value);protection.value="1.5";
            view.Page.Q<TextField>("lab-search").value="Время жизни остова";yield return null;
            lifetime=view.Page.Q<TextField>("lab-field-unitWreckLifetimeSeconds");Assert.NotNull(lifetime);
            Assert.Greater(lifetime.worldBound.width,150);Assert.Greater(lifetime.worldBound.height,0);Assert.LessOrEqual(lifetime.worldBound.xMax,1280);
            Assert.AreEqual("30",lifetime.value);lifetime.value="2.5";
            view.Page.Q<Button>("lab-save").Focus();navigation.Activate();yield return null;
            int revision=(int)store.State["revisions"][store.State["revisions"].Count()-1]["revision"];
            var saved=new NativeBalanceStore(baseline,path).Resolve(revision);Assert.That(saved.UnitWreckLifetimeSeconds,Is.EqualTo(2.5));Assert.That(saved.WreckSpawnProtectionSeconds,Is.EqualTo(1.5));
            store.Select(revision);var reopened=new NativeBalanceStore(baseline,path);Assert.That(reopened.Selected.UnitWreckLifetimeSeconds,Is.EqualTo(2.5),"Reopening preserves the selected saved revision.");reopened.ResetRelease();Assert.That(reopened.Selected.UnitWreckLifetimeSeconds,Is.EqualTo(30),"Explicit release reset restores the packaged default without deleting the experiment.");
            var old=(Newtonsoft.Json.Linq.JObject)store.State["revisions"][0];((Newtonsoft.Json.Linq.JObject)old["data"]).Remove("unitWreckLifetimeSeconds");Assert.AreEqual(30,store.Compile(old).UnitWreckLifetimeSeconds,"Rows without an explicit value use the current initial profile.");
            ((Newtonsoft.Json.Linq.JObject)old["data"]).Remove("wreckSpawnProtectionSeconds");Assert.AreEqual(1,store.Compile(old).WreckSpawnProtectionSeconds,"Missing protection uses current initial profile");
            Assert.AreEqual(revision,store.Active.Revision);
            view.Page.Q<TextField>("lab-search").value="Неуязвимость нового остова";
            yield return null;yield return null;
            var folder=Path.Combine(Environment.GetEnvironmentVariable("SPACEWARS_LAB_EVIDENCE")??directory,"wreck");Directory.CreateDirectory(folder);
            var previous=RenderTexture.active;var pixels=new Texture2D(texture.width,texture.height,TextureFormat.RGB24,false);
            try{RenderTexture.active=texture;pixels.ReadPixels(new Rect(0,0,texture.width,texture.height),0,0);pixels.Apply();File.WriteAllBytes(Path.Combine(folder,"wreck-protection-controls.png"),pixels.EncodeToPNG());}finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(pixels);}
            view.Page.Q<Button>("lab-back").Focus();navigation.Activate();Assert.True(closed);Assert.AreEqual(revision,store.Active.Revision);Assert.IsNull(NativeBalanceFields.ValidateLiveDifference(initial,store.Active));
        }finally{navigation.Dispose();panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(panel);Directory.Delete(directory,true);}
    }
    [UnityTest] public IEnumerator RepairDroneChanceSavesReloadsAndKeepsHawkIndependent()
    {
        var host=new GameObject("Drone wreck lab");var panel=ScriptableObject.CreateInstance<PanelSettings>();panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");
        var doc=host.AddComponent<UIDocument>();doc.panelSettings=panel;var root=doc.rootVisualElement;OrbitalTheme.Install(root);root.style.width=1280;root.style.height=900;
        var navigation=new NativeMenuNavigation(root);var directory=Path.Combine(Path.GetTempPath(),"spacewars-drone-wreck-lab-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        var texture=new RenderTexture(1280,900,24);texture.Create();panel.targetTexture=texture;OrbitalTheme.ConfigurePanel(panel,root);
        try{
            var path=Path.Combine(directory,"balance.json");var store=new NativeBalanceStore(PlayableProfile.Default,path);double hawk=store.Active.HawkWreckChancePercent;
            var previousRelease=store.Resolve(27);
            Assert.AreEqual(30,previousRelease.HawkWreckChancePercent);Assert.AreEqual(30,previousRelease.SkatWreckChancePercent);
            var view=new NativeBalanceView(root,navigation,store,()=>{});
            yield return null;view.Page.Q<TextField>("lab-search").value="Вероятность падения Ската";yield return null;
            var chance=view.Page.Q<TextField>("lab-field-skatWreckChancePercent");Assert.NotNull(chance);Assert.AreEqual(50,hawk);Assert.AreEqual("50",chance.value);chance.value="51";
            var field=PlayableProfileMetadata.WreckFields.Single(f=>f.FieldName=="skatWreckChancePercent");Assert.True(NativeBalanceFields.LabEditable(field));Assert.AreEqual("%",field.Unit);Assert.AreEqual(1,field.Step);Assert.AreEqual("Остовы",NativeBalanceLabels.Entity(field));
            view.Page.Q<Button>("lab-save").Focus();navigation.Activate();yield return null;
            int revision=(int)store.State["revisions"][store.State["revisions"].Count()-1]["revision"];var saved=new NativeBalanceStore(PlayableProfile.Default,path).Resolve(revision);
            Assert.AreEqual(51,saved.SkatWreckChancePercent);Assert.AreEqual(hawk,saved.HawkWreckChancePercent);store.Select(revision);
            Assert.AreEqual(51,new NativeBalanceStore(PlayableProfile.Default,path).Selected.SkatWreckChancePercent);
            var old=(Newtonsoft.Json.Linq.JObject)store.State["revisions"][0];((Newtonsoft.Json.Linq.JObject)old["data"]).Remove("skatWreckChancePercent");Assert.AreEqual(30,store.Compile(old).SkatWreckChancePercent);
            var folder=Environment.GetEnvironmentVariable("SPACEWARS_LAB_EVIDENCE")??directory;Directory.CreateDirectory(folder);
            var previous=RenderTexture.active;var pixels=new Texture2D(texture.width,texture.height,TextureFormat.RGB24,false);
            try{RenderTexture.active=texture;pixels.ReadPixels(new Rect(0,0,texture.width,texture.height),0,0);pixels.Apply();File.WriteAllBytes(Path.Combine(folder,"skat-wreck-chance.png"),pixels.EncodeToPNG());}finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(pixels);}
        }finally{navigation.Dispose();panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(panel);Directory.Delete(directory,true);}
    }
}
