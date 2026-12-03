using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Spacewars.Presentation;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

public sealed class NativeCompactLabTests
{
    [UnityTest] public IEnumerator GuardianParametersHaveOwnBranchAndPersist()
    {
        var host=new GameObject("Guardian laboratory");var panel=ScriptableObject.CreateInstance<PanelSettings>();
        panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");
        var doc=host.AddComponent<UIDocument>();doc.panelSettings=panel;
        var target=new RenderTexture(1280,800,24);target.Create();panel.targetTexture=target;
        var root=doc.rootVisualElement;root.style.width=1280;root.style.height=800;OrbitalTheme.ConfigurePanel(panel,root);
        var nav=new NativeMenuNavigation(root);
        var directory=Path.Combine(Path.GetTempPath(),"spacewars-guardian-lab-"+Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var path=Path.Combine(directory,"balance.json");
            var store=new NativeBalanceStore(PlayableProfile.Default,path);
            var view=new NativeBalanceView(root,nav,store,()=>{});
            yield return null;
            if(view.Page.Q("lab-children-Юниты")==null)nav.ActivateElement(view.Page.Q<Button>("lab-section-Юниты"));
            var guardians=view.Page.Q("lab-faction-Юниты-Стражи");
            Assert.NotNull(guardians);var unit=guardians.Q<Button>("lab-object-Проломщик");
            Assert.IsNull(guardians.Q("lab-object-Вепрь"));nav.ActivateElement(unit);
            Assert.NotNull(view.Page.Q("lab-breacher-card").Q<ModelPortrait>().Texture);
            var field=PlayableProfileMetadata.BreacherFields.Single(f=>f.FieldName=="breacherHealth");
            Assert.IsTrue(NativeBalanceFields.LabEditable(field));
            var control=view.Page.Q<TextField>("lab-field-breacherHealth");Assert.NotNull(control);
            view.Page.Q<ScrollView>("lab-tree").ScrollTo(view.Page.Q<Button>("lab-object-Проломщик"));
            for(int i=0;i<4;i++)yield return null;
            if(Environment.GetEnvironmentVariable("SPACEWARS_LAB_EVIDENCE")!=null)Capture(target,"guardian");
            control.value="610";nav.ActivateElement(view.Page.Q<Button>("lab-save"));
            Assert.AreEqual(610,new NativeBalanceStore(PlayableProfile.Default,path).Active.BreacherHealth);
            foreach(string section in new[]{"Здания","Исследования"})
            {
                nav.ActivateElement(view.Page.Q<Button>("lab-section-"+section));Assert.NotNull(view.Page.Q("lab-faction-"+section+"-Федерация"));
            }
            yield return null;
        }
        finally{panel.targetTexture=null;target.Release();UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(panel);Directory.Delete(directory,true);}
    }
    [UnityTest] public IEnumerator CatalogSectionsUpgradesHelpAndResponsiveLayout()
    {
        var host=new GameObject("compact laboratory QA");var panel=ScriptableObject.CreateInstance<PanelSettings>();panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");
        var doc=host.AddComponent<UIDocument>();doc.panelSettings=panel;var root=doc.rootVisualElement;
        var nav=new NativeMenuNavigation(root);var directory=Path.Combine(Path.GetTempPath(),"spacewars-compact-lab-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        RenderTexture texture=null;
        try
        {
            var store=new NativeBalanceStore(PlayableProfile.Default,Path.Combine(directory,"balance.json"));var view=new NativeBalanceView(root,nav,store,()=>{});
            bool ExpectedField(PlayableProfileField field)=>NativeBalanceFields.LabEditable(field)&&
                (!store.Active.UsesCompactOrbitalProgression||field.FieldName!=nameof(PlayableProfileData.orbitalThreshold5));
            foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(800,620)})
            {
                texture=new RenderTexture(size.x,size.y,24);texture.Create();panel.targetTexture=texture;root.style.width=size.x;root.style.height=size.y;OrbitalTheme.ConfigurePanel(panel,root);
                for(int i=0;i<5;i++)yield return null;
                var card=view.Page.Q(className:"orbital-lab-card");Assert.That(card.worldBound.width,Is.EqualTo(size.x).Within(1));
                Assert.LessOrEqual(card.worldBound.yMax,size.y);Assert.Greater(card.worldBound.height,size.y-40);
                foreach(var key in new[]{"lab-save","lab-reset","lab-back","lab-search","lab-tree"})
                {var e=view.Page.Q(key);Assert.Greater(e.worldBound.width,0,key);Assert.LessOrEqual(e.worldBound.xMax,size.x+.5f,key);Assert.LessOrEqual(e.worldBound.yMax,size.y+.5f,key);}
                foreach(var key in new[]{"tankHealth","tankSpeed"})Assert.NotNull(view.Page.Q<TextField>("lab-field-"+key),key);
                Assert.NotNull(view.Page.Q<Button>("lab-object-Вепрь").Q<OrbitalGlyph>());
                Assert.IsNull(view.Page.Q("lab-field-tankChassisCost"));Assert.IsNull(view.Page.Q("lab-field-tankChassisGlowIntensity"));
                Assert.NotNull(view.Page.Q("lab-research-link-Улучшенное-шасси"));
                Assert.AreEqual("Поиск",view.Page.Q<TextField>("lab-search").label);Assert.IsNull(view.Page.Q("lab-help"));Assert.IsNull(view.Page.Q(className:"orbital-hints"));
                CollectionAssert.AreEqual(new[]{"lab-profiles","lab-copy","lab-rename","lab-delete"},view.Page.Q("lab-profile-controls").Children().Select(e=>e.name));
                CollectionAssert.AreEqual(new[]{"lab-revisions","lab-save","lab-reset","lab-release"},view.Page.Q("lab-revision-controls").Children().Select(e=>e.name));
                Assert.GreaterOrEqual(view.Page.Q<Button>("lab-save").worldBound.xMin,view.Page.Q("lab-revisions").worldBound.xMax+6,"Revision and its actions have a visible gap");
                Assert.GreaterOrEqual(view.Page.Q<Button>("lab-copy").worldBound.xMin,view.Page.Q("lab-profiles").worldBound.xMax+6,"Profile and its action have a visible gap");
                Assert.LessOrEqual(view.Page.Q<TextField>("lab-field-tankHealth").worldBound.height,34);
                Assert.LessOrEqual(view.Page.Q<ScrollView>("lab-tree").verticalScroller.worldBound.xMax,view.Page.Q<ScrollView>("lab-parameters").worldBound.xMin+.5f,"Tree scrollbar must not overlap parameter editors");
                var back=view.Page.Q<Button>("lab-back");Assert.AreEqual("lab-actions",back.parent.name);Assert.GreaterOrEqual(back.worldBound.yMin,view.Page.Q("lab-parameters").worldBound.yMax,"Back stays below scrollable content");Assert.That(back.worldBound.xMin,Is.EqualTo(view.Page.Q("lab-profiles").worldBound.xMin).Within(.5f));
                var inputX=view.Page.Q("lab-profiles").Q(className:"unity-base-field__input").worldBound.xMin;
                foreach(var key in new[]{"lab-revisions","lab-search"})Assert.That(view.Page.Q(key).Q(className:"unity-base-field__input").worldBound.xMin,Is.EqualTo(inputX).Within(.5f),key);
                Assert.AreEqual("Сохранить",view.Page.Q<Button>("lab-save").text);Assert.AreEqual("Очистить",view.Page.Q<Button>("lab-reset").text);Assert.IsNull(view.Page.Q("lab-test"));Assert.IsNull(view.Page.Q("lab-default"));Assert.IsNull(view.Page.Q("lab-clear-search"));
                var release=view.Page.Q<Button>("lab-release");bool marked=store.IsMarked;var active=store.Active;
                Assert.AreEqual(marked,release.ClassListContains("lab-release-selected"));
                nav.ActivateElement(release);Assert.AreEqual(!marked,store.IsMarked);Assert.AreEqual(!marked,release.ClassListContains("lab-release-selected"));Assert.AreSame(active,store.Active);
                for(int i=0;i<3;i++)yield return null;
                Capture(texture,"release-off-"+size.x+"x"+size.y);
                nav.ActivateElement(release);Assert.AreEqual(marked,store.IsMarked);Assert.AreEqual(marked,release.ClassListContains("lab-release-selected"));Assert.AreSame(active,store.Active);
                for(int i=0;i<3;i++)yield return null;
                Capture(texture,"tank-"+size.x+"x"+size.y);
                panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);texture=null;
            }
            texture=new RenderTexture(1280,800,24);texture.Create();panel.targetTexture=texture;root.style.width=1280;root.style.height=800;
            foreach(var pair in new[]{new[]{"Исследователь","Штурмовые-орудия","explorerAssaultCost"},new[]{"Шквал","Улучшенное-наведение","shkvalGuidanceCost"},new[]{"Вепрь","Улучшенное-шасси","tankChassisCost"},new[]{"Ястреб","Залповый-огонь","hawkSalvoResearchCost"}})
            {
                if(view.Page.Q("lab-children-Юниты")==null)nav.ActivateElement(view.Page.Q<Button>("lab-section-Юниты"));nav.ActivateElement(view.Page.Q<Button>("lab-object-"+pair[0]));
                Assert.IsNull(view.Page.Q<TextField>("lab-field-"+pair[2]));nav.ActivateElement(view.Page.Q<Button>("lab-research-link-"+pair[1]));
                Assert.NotNull(view.Page.Q<TextField>("lab-field-"+pair[2]));Assert.NotNull(view.Page.Q("lab-children-Исследования"));
                for(int i=0;i<5;i++)yield return null;Capture(texture,"research-"+pair[1]+"-1280x800");
            }
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Здания"));nav.ActivateElement(view.Page.Q<Button>("lab-object-Переработчик"));
            Assert.NotNull(view.Page.Q<TextField>("lab-field-refineryUpgradeCost"));Assert.NotNull(view.Page.Q<Button>("lab-object-Переработчик").Q<OrbitalGlyph>());
            for(int i=0;i<5;i++)yield return null;Capture(texture,"refinery-1280x800");
            // Keep an explicit visual witness for building entries below the first sidebar page.
            nav.ActivateElement(view.Page.Q<Button>("lab-object-Ретранслятор"));
            for(int i=0;i<5;i++)yield return null;
            view.Page.Q<ScrollView>("lab-tree").ScrollTo(view.Page.Q<Button>("lab-object-Ретранслятор"));
            for(int i=0;i<5;i++)yield return null;Capture(texture,"relay-1280x800");
            nav.ActivateElement(view.Page.Q<Button>("lab-object-Научный-центр"));Assert.NotNull(view.Page.Q("lab-field-scienceHealth"));Assert.IsNull(view.Page.Q("lab-field-scientificCenterUpgradeCost"));
            nav.ActivateElement(view.Page.Q<Button>("lab-research-link-Улучшение-научного-центра"));Assert.NotNull(view.Page.Q("lab-field-scientificCenterUpgradeCost"));
            view.Page.Q<TextField>("lab-field-scientificCenterUpgradeCost").value="301";
            Assert.True(view.Page.Q<Button>("lab-section-Исследования").ClassListContains("lab-dirty"));
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Здания"));
            foreach(var pair in new[]{new[]{"Панцирь","gaussDamage"},new[]{"Ремонтная-вышка","repairTowerHealthPerSecond"}})
            {nav.ActivateElement(view.Page.Q<Button>("lab-object-"+pair[0]));Assert.NotNull(view.Page.Q("lab-field-"+pair[1]));}
            nav.ActivateElement(view.Page.Q<Button>("lab-object-Научный-центр"));nav.ActivateElement(view.Page.Q<Button>("lab-research-link-Улучшение-научного-центра"));Assert.AreEqual("301",view.Page.Q<TextField>("lab-field-scientificCenterUpgradeCost").value);
            nav.ActivateElement(view.Page.Q<Button>("lab-section-ИИ"));nav.ActivateElement(view.Page.Q<Button>("lab-object-Исследования"));
            Assert.NotNull(view.Page.Q("lab-field-armySystemsMinimumUnits"));view.Page.Q<TextField>("lab-field-armySystemsMinimumUnits").value="11";
            Assert.True(view.Page.Q<Button>("lab-section-ИИ").ClassListContains("lab-dirty"));Assert.True(view.Page.Q<Button>("lab-object-Исследования").ClassListContains("lab-dirty"));
            for(int i=0;i<5;i++)yield return null;Capture(texture,"ai-research-1280x800");
            foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(800,620)})
            {
                panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);texture=new RenderTexture(size.x,size.y,24);texture.Create();panel.targetTexture=texture;root.style.width=size.x;root.style.height=size.y;
                if(view.Page.Q("lab-children-Исследования")==null)nav.ActivateElement(view.Page.Q<Button>("lab-section-Исследования"));nav.ActivateElement(view.Page.Q<Button>("lab-object-Оружейные-системы"));
                for(int i=0;i<5;i++)yield return null;
                CollectionAssert.AreEqual(new[]{"Уровень I","Уровень II","Уровень III"},view.Page.Query<Label>(className:"lab-subheading").ToList().Select(l=>l.text));
                foreach(int level in new[]{1,2,3})foreach(string term in new[]{"Cost","Seconds","BonusPercent"})Assert.NotNull(view.Page.Q("lab-field-weaponSystemsLevel"+level+term));
                Assert.LessOrEqual(view.Page.Q("lab-parameters").worldBound.xMax,size.x+.5f);Capture(texture,"research-levels-"+size.x+"x"+size.y);
            }
            panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);texture=new RenderTexture(1280,800,24);texture.Create();panel.targetTexture=texture;root.style.width=1280;root.style.height=800;
            foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(800,620)})
            {
                panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);texture=new RenderTexture(size.x,size.y,24);texture.Create();panel.targetTexture=texture;root.style.width=size.x;root.style.height=size.y;
                if(view.Page.Q("lab-children-Эскалация")==null)nav.ActivateElement(view.Page.Q<Button>("lab-section-Эскалация"));
                var orbitalGroups=new[]{
                    (Name:"Пороги уровней",Prefix:"orbitalThreshold"),
                    (Name:"Перезарядка",Prefix:""),
                    (Name:"Сбой систем",Prefix:"orbitalSystemFailure"),
                    (Name:"Мина-ловушка",Prefix:"orbitalMine"),
                    (Name:"Взлом управления",Prefix:"orbitalHack"),
                    (Name:"Сканирование",Prefix:"orbitalScan"),
                    (Name:"Призыв подкрепления",Prefix:"orbitalReinforcement"),
                    (Name:"Стазис",Prefix:"orbitalStasis"),
                    (Name:"Ремонтные нанороботы",Prefix:"orbitalNanobots"),
                    (Name:"Ускоренная выработка",Prefix:"orbitalBoost"),
                    (Name:"Ядерный удар",Prefix:"orbitalNuclear"),
                    (Name:"Защитная матрица",Prefix:"orbitalMatrix")
                };
                CollectionAssert.AreEquivalent(orbitalGroups.Select(g=>"lab-object-"+g.Name.Replace(' ','-')),view.Page.Q("lab-children-Эскалация").Query<Button>().ToList().Select(b=>b.name));
                foreach(var group in orbitalGroups)
                {
                    nav.ActivateElement(view.Page.Q<Button>("lab-object-"+group.Name.Replace(' ','-')));
                    var expected=PlayableProfileMetadata.Fields
                        .Where(f=>f.Path.StartsWith("orbital.")&&ExpectedField(f))
                        .Where(f=>group.Prefix.Length==0
                            ? !orbitalGroups.Any(g=>g.Prefix.Length>0&&f.FieldName.StartsWith(g.Prefix))
                            : f.FieldName.StartsWith(group.Prefix)).Select(f=>"lab-field-"+f.FieldName);
                    CollectionAssert.AreEquivalent(expected,view.Page.Query<TextField>().ToList().Where(f=>f.name!=null&&f.name.StartsWith("lab-field-")).Select(f=>f.name));
                    for(int i=0;i<5;i++)yield return null;
                    Assert.LessOrEqual(view.Page.Q("lab-parameters").worldBound.xMax,size.x+.5f);
                    Capture(texture,"escalation-"+group.Name+"-"+size.x+"x"+size.y);
                }
            }
            nav.ActivateElement(view.Page.Q<Button>("lab-object-Перезарядка"));view.Page.Q<TextField>("lab-field-orbitalCommonSeconds").value="11";
            Assert.True(view.Page.Q<Button>("lab-section-Эскалация").ClassListContains("lab-dirty"));
            nav.ActivateElement(view.Page.Q<Button>("lab-object-Пороги-уровней"));nav.ActivateElement(view.Page.Q<Button>("lab-object-Перезарядка"));Assert.AreEqual("11",view.Page.Q<TextField>("lab-field-orbitalCommonSeconds").value);
            view.Page.Q<TextField>("lab-field-orbitalCommonSeconds").value="10";
            panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);texture=new RenderTexture(1280,800,24);texture.Create();panel.targetTexture=texture;root.style.width=1280;root.style.height=800;
            var seen=new System.Collections.Generic.HashSet<string>();var seenAi=new System.Collections.Generic.HashSet<string>();
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Общие механики"));nav.ActivateElement(view.Page.Q<Button>("lab-object-Армия"));Assert.NotNull(view.Page.Q("lab-field-armyCapacity"));
            nav.ActivateElement(view.Page.Q<Button>("lab-object-Приказы-и-движение"));Assert.NotNull(view.Page.Q("lab-field-unitOrderQueueLimit"));
            foreach(var section in new[]{"Юниты","Здания","Исследования","Экономика","Эскалация","Общие механики","ИИ"})
            {
                nav.ActivateElement(view.Page.Q<Button>("lab-section-"+section));
                var objects=view.Page.Query<Button>().ToList().Where(b=>b.name!=null&&b.name.StartsWith("lab-object-")).Select(b=>b.name).ToArray();
                foreach(var obj in objects)
                {
                    nav.ActivateElement(view.Page.Q<Button>(obj));
                    foreach(var ai in view.Page.Query<TextField>().ToList().Where(f=>f.name.StartsWith("lab-ai-")))Assert.True(seenAi.Add(ai.name),"Duplicated AI field: "+ai.name);
                    foreach(var field in view.Page.Query<TextField>().ToList().Where(f=>f.name.StartsWith("lab-field-")))
                    {
                        Assert.True(seen.Add(field.name),"Duplicated field: "+field.name);Assert.False(string.IsNullOrWhiteSpace(field.tooltip));StringAssert.Contains("Диапазон",field.tooltip);
                        Assert.True(field.tooltip.Split('\n')[0].Any(c=>c>='А'&&c<='я'),field.name);
                        field.Focus();
                        var focused=root.focusController.focusedElement as VisualElement;Assert.True(field==focused||field.Contains(focused),"Parameters remain focusable with native hover help");
                    }
                }
            }
            CollectionAssert.AreEquivalent(NativeBalanceFields.AiLabFields.Select(f=>"lab-ai-"+f.Path.Replace('.','-')),seenAi);
            CollectionAssert.AreEquivalent(PlayableProfileMetadata.Fields.Where(ExpectedField).Select(f=>"lab-field-"+f.FieldName),seen);
            view.Page.Q<TextField>("lab-search").value="tankChassis";Assert.NotNull(view.Page.Q<TextField>("lab-field-tankChassisCost"));
            view.Page.Q<TextField>("lab-search").value="missing-parameter";Assert.AreEqual(0,view.Page.Query<TextField>().ToList().Count(f=>f.name.StartsWith("lab-field-")));
            Assert.IsNull(view.Page.Q<Button>("lab-section-Графика и эффекты"));
            view.Page.Q<TextField>("lab-search").value="";
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Звук"));
            Assert.AreEqual(GameplayAudioMetadata.Fields.Length,view.Page.Query<TextField>().ToList().Count(f=>f.name!=null&&f.name.StartsWith("audio.")));
            foreach(var editor in view.Page.Query<TextField>().ToList().Where(f=>f.name!=null&&f.name.StartsWith("audio."))){Assert.False(string.IsNullOrWhiteSpace(editor.tooltip));editor.Focus();StringAssert.Contains("следующая игра",view.Page.Q<Label>("lab-focus-help").text);}
            for(int i=0;i<5;i++)yield return null;StringAssert.Contains(GameplayAudioMetadata.Fields.Length+" параметров",view.Page.Q<Label>(className:"lab-context").text);Capture(texture,"audio-1280x800");
        }
        finally
        {
            nav.Dispose();panel.targetTexture=null;if(texture!=null){texture.Release();UnityEngine.Object.DestroyImmediate(texture);}UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(panel);Directory.Delete(directory,true);
        }
    }
    [UnityTest] public IEnumerator AccordionGlobalSearchAndExactUnsavedChanges()
    {
        var host=new GameObject("laboratory tree QA");var panel=ScriptableObject.CreateInstance<PanelSettings>();panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");
        var texture=new RenderTexture(1280,800,24);texture.Create();panel.targetTexture=texture;
        var doc=host.AddComponent<UIDocument>();doc.panelSettings=panel;var root=doc.rootVisualElement;root.style.width=1280;root.style.height=800;OrbitalTheme.ConfigurePanel(panel,root);
        var nav=new NativeMenuNavigation(root);var directory=Path.Combine(Path.GetTempPath(),"spacewars-lab-tree-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        try
        {
            var store=new NativeBalanceStore(PlayableProfile.Default,Path.Combine(directory,"balance.json"));
            var baseline=store.Selected;
            var view=new NativeBalanceView(root,nav,store,()=>{});
            for(int i=0;i<5;i++)yield return null;
            Assert.IsNull(view.Page.Q("lab-sections"),"No horizontal section toolbar");
            Assert.AreEqual("lab-section-Изменения",view.Page.Q("lab-tree").Query<Button>().First().name);
            Assert.AreEqual(1,view.Page.Query(className:"lab-tree-children").ToList().Count);
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Юниты"));Assert.AreEqual(0,view.Page.Query(className:"lab-tree-children").ToList().Count,"Clicking the open branch collapses it");
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Здания"));Assert.NotNull(view.Page.Q("lab-children-Здания"));Assert.IsNull(view.Page.Q("lab-children-Юниты"));
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Юниты"));Assert.NotNull(view.Page.Q("lab-children-Юниты"));Assert.IsNull(view.Page.Q("lab-children-Здания"));
            nav.ActivateElement(view.Page.Q<Button>("lab-object-Вепрь"));view.Page.Q<TextField>("lab-field-tankSpeed").value=(baseline.TankSpeed+1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Здания"));nav.ActivateElement(view.Page.Q<Button>("lab-object-Штаб"));
            view.Page.Q<TextField>("lab-field-headquartersHealth").value=(baseline.HeadquartersHealth+10).ToString();
            Assert.True(view.Page.Q<Button>("lab-section-Юниты").ClassListContains("lab-dirty"));Assert.True(view.Page.Q<Button>("lab-section-Здания").ClassListContains("lab-dirty"));Assert.False(view.Page.Q<Button>("lab-section-Экономика").ClassListContains("lab-dirty"));
            Assert.True(view.Page.Q<Button>("lab-object-Штаб").ClassListContains("lab-dirty"));Assert.False(view.Page.Q<Button>("lab-object-Фабрика").ClassListContains("lab-dirty"));
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Юниты"));
            for(int i=0;i<5;i++)yield return null;
            Assert.True(view.Page.Q<Button>("lab-object-Вепрь").ClassListContains("lab-dirty"));
            Assert.That(view.Page.Q<Button>("lab-section-Здания").resolvedStyle.color.r,Is.EqualTo(1f).Within(.01));
            Assert.That(view.Page.Q<Button>("lab-object-Вепрь").Q<Label>(className:"lab-tree-label").resolvedStyle.color.g,Is.EqualTo(197f/255).Within(.01));
            Capture(texture,"dirty-tree-1280x800");
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Изменения"));
            for(int i=0;i<5;i++)yield return null;
            StringAssert.Contains("2",view.Page.Q<Button>("lab-section-Изменения").text);
            Assert.AreEqual(2,view.Page.Query<TextField>().ToList().Count(f=>f.name.StartsWith("lab-field-")));Assert.NotNull(view.Page.Q("lab-before-tankSpeed"));Assert.NotNull(view.Page.Q("lab-before-headquartersHealth"));
            Assert.True(view.Page.Q<Button>("lab-save").enabledSelf);Assert.True(view.Page.Q<Button>("lab-back").enabledSelf,"Return must guard a dirty draft");
            Assert.AreEqual(DisplayStyle.None,view.Page.Q(className:"lab-context").style.display.value,"Unsaved section title is already in the sidebar; do not repeat it above the tree");Capture(texture,"unsaved-1280x800");
            view.Page.Q<TextField>("lab-search").value="здоровье";
            for(int i=0;i<5;i++)yield return null;
            foreach(var key in new[]{"tankHealth","explorerHealth","shkvalHealth","headquartersHealth","scienceHealth"})Assert.NotNull(view.Page.Q<TextField>("lab-field-"+key),key);
            Assert.Greater(view.Page.Query(className:"lab-subheading").ToList().Count,2);Assert.AreEqual(DisplayStyle.Flex,view.Page.Q(className:"lab-context").style.display.value,"Search result summary remains useful");Capture(texture,"global-search-1280x800");
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Экономика"));Assert.AreEqual("здоровье",view.Page.Q<TextField>("lab-search").value);Assert.NotNull(view.Page.Q("lab-field-tankHealth"),"Tree selection never restricts active search");
            view.Page.Q<TextField>("lab-search").value="";nav.ActivateElement(view.Page.Q<Button>("lab-section-Изменения"));
            view.Page.Q<TextField>("lab-field-tankSpeed").value=baseline.TankSpeed.ToString(System.Globalization.CultureInfo.InvariantCulture);yield return null;yield return null;
            Assert.IsNull(view.Page.Q("lab-field-tankSpeed"));StringAssert.Contains("1",view.Page.Q<Button>("lab-section-Изменения").text);
            view.Page.Q<TextField>("lab-field-headquartersHealth").value=baseline.HeadquartersHealth.ToString();
            yield return null;yield return null;
            StringAssert.Contains("0",view.Page.Q<Button>("lab-section-Изменения").text);Assert.False(view.Page.Q<Button>("lab-save").enabledSelf);Assert.IsNull(view.Page.Q("lab-test"));Assert.IsNull(view.Page.Q("lab-default"));Assert.IsNull(view.Page.Q("lab-clear-search"));Assert.IsNull(view.Page.Q("lab-name-change"));Assert.False(view.Page.Q<Button>("lab-section-Юниты").ClassListContains("lab-dirty"));Assert.False(view.Page.Q<Button>("lab-section-Здания").ClassListContains("lab-dirty"));
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Юниты"));nav.ActivateElement(view.Page.Q<Button>("lab-object-Вепрь"));view.Page.Q<TextField>("lab-field-tankSpeed").value=(baseline.TankSpeed+1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            StringAssert.Contains("1",view.Page.Q<Button>("lab-section-Изменения").text);
            nav.ActivateElement(view.Page.Q<Button>("lab-save"));nav.ActivateElement(view.Page.Q<Button>("lab-section-Изменения"));
            StringAssert.Contains("0",view.Page.Q<Button>("lab-section-Изменения").text);Assert.AreEqual(0,view.Page.Query<TextField>().ToList().Count(f=>f.name.StartsWith("lab-field-")));
            nav.ActivateElement(view.Page.Q<Button>("lab-section-Юниты"));nav.ActivateElement(view.Page.Q<Button>("lab-object-Вепрь"));view.Page.Q<TextField>("lab-field-tankSpeed").value=(baseline.TankSpeed+2).ToString(System.Globalization.CultureInfo.InvariantCulture);
            nav.ActivateElement(view.Page.Q<Button>("lab-reset"));Assert.NotNull(root.Q("lab-confirm"));nav.ActivateElement(root.Q<Button>("lab-confirm-cancel"));Assert.True(view.Page.Q<Button>("lab-save").enabledSelf);nav.ActivateElement(view.Page.Q<Button>("lab-reset"));nav.ActivateElement(root.Q<Button>("lab-confirm-accept"));StringAssert.Contains("0",view.Page.Q<Button>("lab-section-Изменения").text);Assert.False(view.Page.Q<Button>("lab-save").enabledSelf);
        }
        finally{nav.Dispose();panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(panel);Directory.Delete(directory,true);}
    }
    [UnityTest] public IEnumerator QuestionHelpRespondsToHoverMouseClickAndKeyboardWithoutEditing()
    {
        var host=new GameObject("question help QA");var panel=ScriptableObject.CreateInstance<PanelSettings>();panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");
        var doc=host.AddComponent<UIDocument>();doc.panelSettings=panel;var root=doc.rootVisualElement;
        var nav=new NativeMenuNavigation(root);var directory=Path.Combine(Path.GetTempPath(),"spacewars-lab-question-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
        RenderTexture texture=null;
        try
        {
            var store=new NativeBalanceStore(PlayableProfile.Default,Path.Combine(directory,"balance.json"));var view=new NativeBalanceView(root,nav,store,()=>{});
            int revision=store.SelectedVersion;
            foreach(var size in new[]{new Vector2Int(1280,800),new Vector2Int(800,620)})
            {
                texture=new RenderTexture(size.x,size.y,24);texture.Create();panel.targetTexture=texture;root.style.width=size.x;root.style.height=size.y;OrbitalTheme.ConfigurePanel(panel,root);
                for(int i=0;i<5;i++)yield return null;
                var editor=view.Page.Q<TextField>("lab-field-tankSpeed");var info=view.Page.Q<Button>("lab-info-tankSpeed");var search=view.Page.Q<TextField>("lab-search");
                Assert.NotNull(info);Assert.True(info.focusable);string original=editor.value;search.Focus();
                using(var enter=PointerEnterEvent.GetPooled()){enter.target=info;info.SendEvent(enter);}
                for(int i=0;i<3;i++)yield return null;
                var help=view.Page.Q<Label>("lab-focus-help");Assert.NotNull(help);
                Assert.AreEqual(DisplayStyle.Flex,help.style.display.value);Assert.AreSame(editor.parent,help.parent);
                StringAssert.Contains(editor.tooltip,help.text);StringAssert.Contains("tank.speed",help.text);StringAssert.Contains("следующая игра",help.text);
                string expected=help.text;Assert.Greater(help.worldBound.height,0);Assert.LessOrEqual(help.worldBound.xMax,size.x+.5f);
                Capture(texture,"question-hover-"+size.x+"x"+size.y);
                using(var leave=PointerLeaveEvent.GetPooled()){leave.target=info;info.SendEvent(leave);}
                Assert.AreEqual(DisplayStyle.None,help.style.display.value,"Unfocused hover help dismisses on leave");
                info.Focus();help.style.display=DisplayStyle.None;for(int i=0;i<3;i++)yield return null;
                var point=info.worldBound.center;var hit=root.panel.Pick(point);Assert.True(hit==info||info.Contains(hit),"The visible question must receive pointer input");
                using(var down=PointerDownEvent.GetPooled(new Event{type=EventType.MouseDown,button=0,mousePosition=point})){down.target=hit;hit.SendEvent(down);}
                using(var up=PointerUpEvent.GetPooled(new Event{type=EventType.MouseUp,button=0,mousePosition=point})){up.target=hit;hit.SendEvent(up);}
                for(int i=0;i<3;i++)yield return null;
                Assert.AreEqual(DisplayStyle.Flex,help.style.display.value,"Real mouse click explicitly opens help even when already focused");Assert.AreEqual(expected,help.text);
                using(var leave=PointerLeaveEvent.GetPooled()){leave.target=info;info.SendEvent(leave);}
                Assert.AreEqual(DisplayStyle.Flex,help.style.display.value,"Clicked help stays visible while its button is focused");
                Capture(texture,"question-click-"+size.x+"x"+size.y);
                search.Focus();Assert.AreEqual(DisplayStyle.None,help.style.display.value,"Blur dismisses clicked help");
                info.Focus();help.style.display=DisplayStyle.None;nav.ActivateElement(info);Assert.AreEqual(DisplayStyle.Flex,help.style.display.value,"Keyboard submit opens the same help");Assert.AreEqual(expected,help.text);
                search.Focus();editor.Focus();Assert.AreEqual(DisplayStyle.Flex,help.style.display.value,"Existing editor-focus help remains available");Assert.AreEqual(expected,help.text);
                Assert.AreEqual(original,editor.value);Assert.AreEqual(revision,store.SelectedVersion);Assert.False(view.Page.Q<Button>("lab-save").enabledSelf,"Help never changes the draft");
                search.Focus();panel.targetTexture=null;texture.Release();UnityEngine.Object.DestroyImmediate(texture);texture=null;
            }
        }
        finally{nav.Dispose();panel.targetTexture=null;if(texture!=null){texture.Release();UnityEngine.Object.DestroyImmediate(texture);}UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(panel);Directory.Delete(directory,true);}
    }
    [UnityTest] public IEnumerator CommonStatsKeepOrderAndConvertUnitsOnSave()
    {
        var host=new GameObject("lab parameter presentation QA");
        var panel=ScriptableObject.CreateInstance<PanelSettings>();
        panel.themeStyleSheet=Resources.Load<ThemeStyleSheet>("FoundationTheme");
        var document=host.AddComponent<UIDocument>();
        document.panelSettings=panel;
        var root=document.rootVisualElement;
        var navigation=new NativeMenuNavigation(root);
        var directory=Path.Combine(Path.GetTempPath(),"spacewars-lab-units-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var baseline=PlayableProfile.Default;
            var store=new NativeBalanceStore(baseline,Path.Combine(directory,"balance.json"));
            var view=new NativeBalanceView(root,navigation,store,()=>{});
            yield return null;
            string[] CommonLabels()=>view.Page.Query<TextField>().ToList()
                .Where(field=>field.name.StartsWith("lab-field-")).Take(7).Select(field=>field.label).ToArray();
            CollectionAssert.AreEqual(new[]{"Здоровье","Радиус обзора","Цена производства","Время производства","Место в армии","Максимальная скорость","Скорость поворота корпуса"},CommonLabels());
            var tankLabels=CommonLabels();
            navigation.ActivateElement(view.Page.Q<Button>("lab-object-Исследователь"));
            CollectionAssert.AreEqual(tankLabels,CommonLabels());
            string Unit(string field)=>view.Page.Q<TextField>("lab-field-"+field).parent.Q<Label>(className:"lab-unit").text;
            Assert.AreEqual("HP",Unit("explorerHealth"));
            Assert.AreEqual("HP",Unit("explorerDamage"));
            Assert.AreEqual("кр.",Unit("explorerCreditCost"));
            Assert.AreEqual("мест",Unit("explorerPopulationCost"));
            StringAssert.Contains("°",view.Page.Q<TextField>("lab-field-explorerAimToleranceRad").tooltip);
            navigation.ActivateElement(view.Page.Q<Button>("lab-object-Шквал"));
            CollectionAssert.AreEqual(tankLabels,CommonLabels());
            StringAssert.Contains("°",view.Page.Q<TextField>("lab-field-shkvalAimToleranceRad").tooltip);
            StringAssert.Contains("°/с",view.Page.Q<TextField>("lab-field-shkvalTurnSpeed").tooltip);
            navigation.ActivateElement(view.Page.Q<Button>("lab-object-Вепрь"));

            var preparation=view.Page.Q<TextField>("lab-field-tankStopForMilliseconds");
            Assert.That(double.Parse(preparation.value,System.Globalization.CultureInfo.InvariantCulture),Is.EqualTo(baseline.TankPreparationSeconds));
            StringAssert.Contains("Шаг:",preparation.tooltip);
            StringAssert.Contains(" с",preparation.tooltip);
            preparation.value="0,75";

            var angle=view.Page.Q<TextField>("lab-field-tankAimToleranceRadians");
            var descriptor=PlayableProfileMetadata.Fields.Single(field=>field.Path=="tank.aimToleranceRadians");
            double target=baseline.TankAimToleranceRadians+descriptor.Step;
            angle.value=(target*180/Math.PI).ToString("0.######",System.Globalization.CultureInfo.InvariantCulture);
            StringAssert.Contains("°",angle.tooltip);

            navigation.ActivateElement(view.Page.Q<Button>("lab-section-Изменения"));
            StringAssert.Contains(" с",view.Page.Q<Label>("lab-before-tankStopForMilliseconds").text);
            StringAssert.Contains("°",view.Page.Q<Label>("lab-before-tankAimToleranceRadians").text);
            navigation.ActivateElement(view.Page.Q<Button>("lab-save"));
            Assert.AreEqual(750,store.Selected.TankStopForMilliseconds);
            Assert.That(store.Selected.TankAimToleranceRadians,Is.EqualTo(target).Within(1e-12));
        }
        finally
        {
            navigation.Dispose();
            UnityEngine.Object.DestroyImmediate(host);
            UnityEngine.Object.DestroyImmediate(panel);
            Directory.Delete(directory,true);
        }
    }

    private static void Capture(RenderTexture texture,string name)
    {
        var folder=Environment.GetEnvironmentVariable("SPACEWARS_LAB_EVIDENCE")??Path.GetTempPath();Directory.CreateDirectory(folder);
        var previous=RenderTexture.active;var pixels=new Texture2D(texture.width,texture.height,TextureFormat.RGB24,false);
        try{RenderTexture.active=texture;pixels.ReadPixels(new Rect(0,0,texture.width,texture.height),0,0);pixels.Apply();File.WriteAllBytes(Path.Combine(folder,name+".png"),pixels.EncodeToPNG());}
        finally{RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(pixels);}
    }
}
