#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Spacewars.Runtime;
using Spacewars.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
namespace Spacewars.Presentation
{
    public sealed partial class PlayableBootstrap
    {
        // Opt-in, ordinary live sandbox path. Historical frozen captures remain in Git/evidence.
        private IEnumerator CaptureProvingGroundEvidence()
        {
            void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);Record("sandbox PASS "+why);}
            void Click(Button button){Check(button!=null,"button exists");menuNavigation.ActivateElement(button);}
            IEnumerator Until(Func<bool> ready,string why,float seconds=30){float end=Time.realtimeSinceStartup+seconds;while(!ready()&&Time.realtimeSinceStartup<end){Check(runtime==null||provingGroundBusy||!runtime.IsStopped,runtime?.Latest?.Failure??"host alive");yield return null;}Check(ready(),why);yield return null;}
            IEnumerator Frame(string name){
                // Pin presentation for the photograph only. Shared Editor input can
                // rebind Mouse.current and edge-pan between asynchronous GPU frames.
                bool lockPose=provingGround!=null&&input!=null;bool enabled=input?.enabled==true;
                if(lockPose){input.enabled=false;ResetKeyboardCamera();}
                yield return new WaitForSecondsRealtime(.3f);yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(evidence,name+".png"));
                yield return new WaitForEndOfFrame();yield return new WaitForEndOfFrame();
                if(lockPose&&input!=null)input.enabled=enabled;
            }
            var arguments=Environment.GetCommandLineArgs();
            bool scienceWheelEvidence=Array.IndexOf(arguments,"-scienceWheelEvidence")>=0;
            int framingArg=Array.IndexOf(arguments,"-scienceWheelFramingData");
            if(scienceWheelEvidence&&framingArg>=0&&framingArg+1<arguments.Length)
            {
                // A lightweight Development Player can reuse its retained assets and load the current crop data.
                var framing=JsonUtility.FromJson<PortraitFraming>(File.ReadAllText(arguments[framingArg+1]));
                typeof(PortraitFraming).GetField("cached",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)
                    .SetValue(null,framing);
            }
            bool queueProgressOnly=Array.IndexOf(Environment.GetCommandLineArgs(),"-queueProgressEvidence")>=0;
            bool visualOnly=Array.IndexOf(Environment.GetCommandLineArgs(),"-provingGroundVisualOnly")>=0;
            yield return null;OpenLaboratory();yield return null;
            var lab=laboratoryPage;
            if(Array.IndexOf(arguments,"-provingResearchLabelsEvidence")>=0)
            {
                Check(balanceStore.SelectedId==NativeBalanceStore.DefaultId&&balanceStore.Active.TypedCombat,
                    "research label release profile "+balanceStore.SelectedId+" @"+balanceStore.SelectedVersion);
                Click(lab.Page.Q<Button>("lab-proving-ground"));
                yield return Until(()=>ProvingPreparation&&view?.Tick>0,"research label sandbox ready");
                var choices=new[]{
                    (PlayableResearchKind.TankChassis,"Вепрь"),
                    (PlayableResearchKind.ExplorerAssaultGuns,"Исследователь"),
                    (PlayableResearchKind.ShkvalGuidance,"Шквал"),
                    (PlayableResearchKind.HawkSalvoSystems,"Ястреб"),
                    (PlayableResearchKind.IglaPiercing,"Игла")
                };
                Button Row(int side,PlayableResearchKind kind)=>root.Q<Button>("proving-research-"+side+"-"+kind);
                string Stage(int side,PlayableResearchKind kind)=>root.Q<Label>("proving-research-stage-"+side+"-"+kind).text;
                for(int side=0;side<2;side++)
                {
                    Click(root.Q<Button>("proving-tab-"+side+"-research"));
                    foreach(var (kind,name) in choices)
                        Check(root.Q<Label>("proving-research-label-"+side+"-"+kind)?.text==name&&Stage(side,kind)=="—",
                            "unit name on side "+side+" "+name);
                }
                Click(Row(0,PlayableResearchKind.TankChassis));
                yield return Until(()=>runtime.ProvingGroundResearchSelection(0).Contains(PlayableResearchKind.TankChassis),"Vepr stage I applied");
                Check(Stage(0,PlayableResearchKind.TankChassis)=="I","Vepr badge I");
                Click(Row(0,PlayableResearchKind.TankChassis));
                yield return Until(()=>runtime.ProvingGroundResearchSelection(0).Contains(PlayableResearchKind.TankHull),"Vepr stage II applied");
                Check(Stage(0,PlayableResearchKind.TankChassis)=="II","Vepr badge II");
                var hawk=Row(0,PlayableResearchKind.HawkSalvoSystems);
                Check(Row(0,PlayableResearchKind.HawkWarheads)==null&&
                    Row(1,PlayableResearchKind.HawkWarheads)==null,"one Hawk row per side");
                Click(hawk);
                yield return Until(()=>runtime.ProvingGroundResearchSelection(0).Contains(PlayableResearchKind.HawkSalvoSystems),"Hawk stage I applied");
                Check(Stage(0,PlayableResearchKind.HawkSalvoSystems)=="I"&&hawk.tooltip.StartsWith("Системы залпового огня · I"),"Hawk badge and tooltip I");
                Click(hawk);
                yield return Until(()=>runtime.ProvingGroundResearchSelection(0).Contains(PlayableResearchKind.HawkWarheads),"Hawk stage II applied");
                Check(Stage(0,PlayableResearchKind.HawkSalvoSystems)=="II"&&hawk.tooltip.StartsWith("Бронебойные боеголовки · II")&&
                    runtime.ProvingGroundResearchSelection(0).Contains(PlayableResearchKind.HawkSalvoSystems),"Hawk stage II includes stage I");
                if(provingUnitDetail!=null)provingUnitDetail.style.display=DisplayStyle.None;
                yield return Frame("01-research-labels");
                File.WriteAllText(Path.Combine(evidence,"proving-result.txt"),
                    "PASS "+balanceStore.SelectedId+" @"+balanceStore.SelectedVersion+" proving research labels");
                runtime.RequestStop();Flush();Application.Quit();yield break;
            }
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-provingUnitPortraitEvidence")>=0)
            {
                Check(balanceStore.SelectedId==NativeBalanceStore.DefaultId,"portrait release profile "+balanceStore.SelectedId+" @"+balanceStore.SelectedVersion);
                Click(lab.Page.Q<Button>("lab-proving-ground"));
                yield return Until(()=>ProvingPreparation&&view?.Tick>0,"portrait sandbox ready");
                var units=Enum.GetValues(typeof(PlayableEntityKind)).Cast<PlayableEntityKind>().Where(PlayableUnitRules.RangePlaceable).ToArray();
                for(int side=0;side<2;side++)
                {
                    foreach(var faction in units.Select(PlayableFactions.Of).Distinct())
                    {
                        Click(root.Q<Button>("proving-faction-"+side+"-"+faction));
                        foreach(var kind in units.Where(k=>PlayableFactions.Of(k)==faction))
                        {
                        var key=RadialActionPresentation.UnitArtwork(kind,false);
                        var button=root.Q<Button>("proving-unit-"+side+"-"+kind);
                        var portrait=button.Q<Image>("proving-unit-portrait");
                        Check(portrait?.image?.name==key&&portrait.uv==PortraitFraming.SquareUvFor(key)&&
                            portrait.uv.width<1&&button.Q<Image>("portrait-outline").uv==portrait.uv,
                            "portrait square crop side "+side+" "+kind);
                    }
                    }
                    Click(root.Q<Button>("proving-faction-"+side+"-"+PlayableFaction.Federation));
                }
                if(provingUnitDetail!=null)provingUnitDetail.style.display=DisplayStyle.None;
                yield return Frame("01-proving-portraits");
                foreach(var kind in new[]{PlayableEntityKind.Hawk,PlayableEntityKind.Leviathan})
                {
                    var button=root.Q<Button>("proving-unit-0-"+kind);
                    ShowProvingUnitDetail(button,0,kind);
                    var key=RadialActionPresentation.UnitArtwork(kind,false);
                    var portrait=provingUnitDetail.Q<Image>("model-portrait");
                    Check(portrait?.image?.name==key&&portrait.uv==PortraitFraming.SquareUvFor(key)&&
                        provingUnitDetail.Q<Image>("portrait-outline").uv==portrait.uv,"hover portrait square crop "+kind);
                    yield return Frame("02-hover-"+kind.ToString().ToLowerInvariant());
                    Check(provingUnitDetail.worldBound.yMax<=root.worldBound.yMax,"hover card fits viewport "+kind);
                }
                File.WriteAllText(Path.Combine(evidence,"proving-result.txt"),
                    "PASS "+balanceStore.SelectedId+" @"+balanceStore.SelectedVersion+" normalized proving-ground portraits");
                runtime.RequestStop();Flush();Application.Quit();yield break;
            }
            if(queueProgressOnly||Array.IndexOf(Environment.GetCommandLineArgs(),"-startingRebalanceEvidence")>=0)
            {
                Check(balanceStore.SelectedId==NativeBalanceStore.DefaultId&&balanceStore.Active.TypedCombat,
                    "release profile "+balanceStore.SelectedId+" @"+balanceStore.SelectedVersion);
                var balanceSearch=lab.Page.Q<TextField>("lab-search");
                foreach(var fieldName in new[]{"tankChassisCost","tankHullCost","iglaPiercingCost",
                    "iglaPiercingSeconds","iglaPierceRetention","lightDamageBonusPercent","strongDamageBonusPercent"})
                {
                    balanceSearch.value=PlayableProfileMetadata.Fields.Single(field=>field.FieldName==fieldName).Path;
                    yield return null;
                    Check(lab.Page.Q<TextField>("lab-field-"+fieldName)!=null,"lab search finds "+fieldName);
                }
                balanceSearch.value="";
                Click(lab.Page.Q<Button>("lab-proving-ground"));
                yield return Until(()=>ProvingPreparation&&view?.Tick>0,"release-profile sandbox runs");
                var site=profile.AuthoredMap.Sites(profile)[0];
                PlaceProvingGround(site.Slots[0].Position);
                Click(provingConstruction.Q<Button>("proving-build-Factory"));
                yield return Until(()=>view.Buildings.Any(b=>b.Owner==LocalOwner&&b.Kind==PlayableBuildingKind.Factory&&b.Phase==ConstructionPhase.Ready),"factory ready");
                PlaceProvingGround(site.Slots[1].Position);
                Click(provingConstruction.Q<Button>("proving-build-ScientificCenter"));
                yield return Until(()=>view.Buildings.Any(b=>b.Owner==LocalOwner&&b.Kind==PlayableBuildingKind.ScientificCenter&&b.Phase==ConstructionPhase.Ready),"science ready");
                var startingFactory=view.Buildings.Single(b=>b.Owner==LocalOwner&&b.Kind==PlayableBuildingKind.Factory);
                var startingCenter=view.Buildings.Single(b=>b.Owner==LocalOwner&&b.Kind==PlayableBuildingKind.ScientificCenter);
                if(queueProgressOnly)
                {
                    IEnumerator QueueFrame(string prefix,string file)
                    {
                        var active=root.Q<Button>(prefix+"0");
                        var title=active.Q("order-title-row");
                        var status=active.Q<Label>("order-status");
                        var rail=active.Q("order-progress-rail");
                        Check(active.worldBound.height>0&&title.worldBound.height>0&&status.worldBound.height>0&&
                            status.text.Contains("%")&&rail.resolvedStyle.display==DisplayStyle.Flex&&rail[0].worldBound.width>0,
                            prefix+"active time, percentage and progress");
                        for(int i=1;i<=2;i++)
                        {
                            var waiting=root.Q<Button>(prefix+i);
                            Check(!waiting.ClassListContains("dock-spare")&&waiting.Q("order-progress-rail").resolvedStyle.display==DisplayStyle.None,
                                prefix+"waiting "+i);
                        }
                        yield return Frame(file);
                        Check(title.worldBound.yMax<=status.worldBound.yMin&&status.worldBound.yMax<rail.worldBound.yMin,
                            prefix+"title and status clear the progress rail");
                        VisualElement artwork=active.Q<ModelPortrait>("order-artwork");
                        if(artwork.resolvedStyle.display==DisplayStyle.None)artwork=active.Q<OrbitalGlyph>();
                        Check(artwork.worldBound.height>0&&artwork.worldBound.yMax<rail.worldBound.yMin&&
                            rail.worldBound.yMax<active.worldBound.yMax,prefix+"artwork clears the progress rail");
                    }
                    battleRing.style.opacity=0;
                    selection.Clear();selection.Add(startingCenter.Id);
                    foreach(var kind in new[]{PlayableResearchKind.ScientificCenterUpgrade,
                        PlayableResearchKind.ImprovedWeaponSystems,PlayableResearchKind.ImprovedDefensiveSystems})
                        Submit(PlayableCommandKind.QueueResearch,new[]{startingCenter.Id},researchKind:kind);
                    yield return Until(()=>view.OwnerResearch.Count(o=>!o.Complete)==3&&
                        view.OwnerResearch.Any(o=>o.Kind==PlayableResearchKind.ScientificCenterUpgrade&&o.Active&&o.Progress>=.25),
                        "science center upgrade active with two waiting orders");
                    yield return QueueFrame("research-slot-","01-research-progress");
                    selection.Clear();selection.Add(startingFactory.Id);
                    foreach(var order in new[]{PlayableCommandKind.QueueTank,PlayableCommandKind.QueueExplorer,PlayableCommandKind.QueueShkval})
                        Submit(order,new[]{startingFactory.Id});
                    yield return Until(()=>view.Buildings.Single(b=>b.Id==startingFactory.Id).PrivateState.Orders.Count==3&&
                        view.Buildings.Single(b=>b.Id==startingFactory.Id).PrivateState.Orders.Any(o=>o.Active&&o.Progress>=.25),
                        "factory production active with two waiting orders");
                    yield return QueueFrame("production-slot-","02-production-progress");
                    File.WriteAllText(Path.Combine(evidence,"proving-result.txt"),
                        "PASS "+balanceStore.SelectedId+" @"+balanceStore.SelectedVersion+" research and production queue progress");
                    runtime.RequestStop();Flush();Application.Quit();yield break;
                }
                // This uses the same attached card and action descriptors as the
                // ordinary wheel. Pin only focus/placement for unattended screenshots.
                var evidenceCard=new RadialActionCard();
                evidenceCard.style.position=Position.Absolute;
                evidenceCard.style.width=382;
                evidenceCard.style.left=(root.contentRect.width-382)/2;
                evidenceCard.style.top=110;
                root.Add(evidenceCard);
                // Keep the live action wheel from covering the pinned card in the frame.
                battleRing.style.opacity=0;
                IEnumerator Card(string suffix,string file,Func<OfflinePadAction,bool> verify)
                {
                    var action=CurrentBattleActions().Single(a=>a.Sector.Id.EndsWith(suffix,StringComparison.Ordinal));
                    Check(verify(action),file);
                    evidenceCard.Set(action,false,null);
                    evidenceCard.BringToFront();
                    if(provingUnitDetail!=null)provingUnitDetail.style.display=DisplayStyle.None;
                    yield return null;
                    Check(evidenceCard.HasAction&&evidenceCard.worldBound.width>0,"focused card drawn "+file);
                    yield return Frame(file);
                    if(file=="03-shkval")
                    {
                        var rows=evidenceCard.Q("radial-stats").Children().ToArray();
                        var annotated=rows.Where(row=>row.Q("armour-tag")!=null).ToArray();
                        var paired=rows.Where(row=>row.childCount==2&&row.Q("armour-tag")==null).ToArray();
                        Check(annotated.Length==3&&paired.Length==3,"Shkval stat row grouping");
                        float divider=annotated[0].Q("armour-tag").worldBound.xMin;
                        float number=annotated[0].Q("radial-stat-value").worldBound.xMax;
                        Check(annotated.All(row=>
                            Mathf.Abs(row.Q("armour-tag").worldBound.xMin-divider)<1&&
                            Mathf.Abs(row.Q("radial-stat-value").worldBound.xMax-number)<1),"Shkval HP and bonuses share a column");
                        Check(paired.All(row=>
                            Mathf.Abs(row[1].worldBound.xMin-divider)<1&&
                            Mathf.Abs(row[0].Q("radial-stat-value").worldBound.xMax-number)<1),"Shkval ordinary stats share the same grid");
                    }
                }
                selectedSite=selectedSlot=0;
                selection.Clear();selection.Add(startingFactory.Id);
                yield return Card(":explorer","01-explorer",a=>a.Presentation.Stats.Any(s=>s.Contains("Лёгкая броня")));
                yield return Card(":tank","02-vepr",a=>a.Presentation.Stats.Any(s=>s.Contains("Тяжёлая броня")));
                yield return Card(":shkval","03-shkval",a=>a.Presentation.Stats.Any(s=>s.Contains("Сооружение +25%")));
                selection.Clear();selection.Add(startingCenter.Id);
                yield return Card(":tank-chassis","09-chassis",a=>a.Presentation.Description.Contains("быстрее"));
                bool Offered(PlayableResearchKind kind)=>CurrentBattleActions().Any(a=>a.Label==PlayableResearchRules.Name(kind));
                bool HiddenCenterResearch()=>Enum.GetValues(typeof(PlayableResearchKind)).Cast<PlayableResearchKind>()
                    .Where(kind=>PlayableResearchRules.NeedsUpgradedCenter(kind,profile)).All(kind=>!Offered(kind));
                void CheckResearchWheel(OrbitalBattleRing ring,OfflinePadAction[] actions,string state)
                {
                    var upgrades=actions.Where(action=>action.Presentation?.IsResearch==true).ToArray();
                    string[] suffixes=upgrades.Select(action=>action.Sector.Id.Split(':').Last()).ToArray();
                    string[] general={"ImprovedWeaponSystems","ImprovedDefensiveSystems","ReinforcedConcrete"};
                    Check(suffixes.Length>general.Length&&suffixes.Skip(suffixes.Length-general.Length).SequenceEqual(general),
                        "specializations precede weapons, defense and concrete "+state);
                    Check(actions.All(action=>!action.Sector.Id.EndsWith(":remove"))&&
                        actions.Single(action=>action.Sector.Id.EndsWith(":sale")).Label=="Продать здание",
                        "ordinary sale sector "+state);
                    float side=0;
                    foreach(var action in upgrades)
                    {
                        int index=Array.IndexOf(actions,action);
                        var icon=ring.Q<Button>("radial-"+action.Sector.Id).Q<RadialArtwork>();
                        if(side==0)side=icon.layout.width;
                        var bounds=icon.layout;
                        Check(side>0&&Mathf.Abs(bounds.width-side)<1&&Mathf.Abs(bounds.height-side)<1&&
                            new[]{bounds.min,new Vector2(bounds.xMax,bounds.yMin),bounds.max,new Vector2(bounds.xMin,bounds.yMax)}
                                .All(point=>OrbitalBattleRing.SectorContains(point,ring.layout.width,index,actions.Length)),
                            "equal square artwork within petal "+state+" "+action.Sector.Id+" "+bounds+" diameter "+ring.layout.width);
                    }
                }
                IEnumerator MenuFrame(string file)
                {
                    bool controller=battleController;
                    evidenceCard.style.visibility=Visibility.Hidden;
                    provingGroundLayer.style.opacity=0;
                    battleController=true;
                    battleDismissed=false;
                    battleRing.style.opacity=1;
                    yield return Until(()=>battleRing.resolvedStyle.display==DisplayStyle.Flex, "research wheel visible "+file);
                    yield return Frame(file);
                    if(scienceWheelEvidence)
                    {
                        var sandbox=CurrentBattleActions();
                        var ordinary=OfflinePadWorldActions.Building(view,profile,startingCenter.Id,false);
                        Check(sandbox.Select(a=>(a.Sector.Id,a.Label,a.Presentation?.Artwork)).SequenceEqual(
                            ordinary.Select(a=>(a.Sector.Id,a.Label,a.Presentation?.Artwork))),"sandbox and match use the same sectors and artwork "+file);
                        CheckResearchWheel(battleRing,sandbox,file);
                        if(file=="13-follow-up-research-menu")
                        {
                            battleRing.style.opacity=0;
                            var ordinaryRing=new OrbitalBattleRing();
                            ordinaryRing.style.position=Position.Absolute;
                            ordinaryRing.style.display=DisplayStyle.Flex;
                            ordinaryRing.style.left=battleRing.style.left;ordinaryRing.style.top=battleRing.style.top;
                            ordinaryRing.Resize(battleRing.layout.width);
                            root.Add(ordinaryRing);
                            ordinaryRing.Set(ordinary,"Научный центр",contextGlyph:"scientificCenterUpgraded");
                            yield return null;
                            // The live HUD refreshes its actions after the panel has measured the prices.
                            ordinaryRing.Set(ordinary,"Научный центр",contextGlyph:"scientificCenterUpgraded");
                            float room=root.contentRect.width-ordinaryRing.layout.xMax;
                            ordinaryRing.PositionDetail(false,room,armyRegion.worldBound.yMin-6,ordinaryRing.layout.yMin);
                            yield return Frame("14-match-research-layout");
                            CheckResearchWheel(ordinaryRing,ordinary,"match view of the same center state");
                            foreach(var action in ordinary.Where(action=>action.Presentation?.IsResearch==true))
                            {
                                string name="radial-"+action.Sector.Id;
                                var sandboxIcon=battleRing.Q<Button>(name).Q<RadialArtwork>().layout;
                                var matchIcon=ordinaryRing.Q<Button>(name).Q<RadialArtwork>().layout;
                                Check(Vector2.Distance(sandboxIcon.center,matchIcon.center)<1&&
                                    Vector2.Distance(sandboxIcon.size,matchIcon.size)<1,
                                    "matching portrait position and scale "+action.Sector.Id);
                            }
                            ordinaryRing.RemoveFromHierarchy();
                        }
                    }
                    battleRing.style.opacity=0;
                    battleController=controller;
                    provingGroundLayer.style.opacity=1;
                    evidenceCard.style.visibility=Visibility.Visible;
                }
                Check(Offered(PlayableResearchKind.ScientificCenterUpgrade)&&HiddenCenterResearch(),"basic center hides improved-center research");
                yield return MenuFrame("11-basic-research-menu");
                Submit(PlayableCommandKind.QueueResearch,new[]{startingCenter.Id},researchKind:PlayableResearchKind.TankChassis);
                yield return Until(()=>view.OwnerResearch.Any(o=>o.Kind==PlayableResearchKind.TankChassis&&o.Complete),"chassis completed");
                Check(HiddenCenterResearch(),"completed chassis does not reveal hull at a basic center");
                Submit(PlayableCommandKind.QueueResearch,new[]{startingCenter.Id},researchKind:PlayableResearchKind.ScientificCenterUpgrade);
                yield return Until(()=>view.OwnerResearch.Any(o=>o.Kind==PlayableResearchKind.ScientificCenterUpgrade&&o.Active),"center upgrade active");
                Check(HiddenCenterResearch(),"center upgrade in progress does not reveal gated research");
                yield return Until(()=>view.Buildings.Single(b=>b.Id==startingCenter.Id).ScientificCenterUpgraded,"science upgraded");
                Check(Offered(PlayableResearchKind.IglaPiercing)&&Offered(PlayableResearchKind.ShkvalGuidance)&&
                    Offered(PlayableResearchKind.TankHull)&&!Offered(PlayableResearchKind.HawkWarheads)&&
                    !Offered(PlayableResearchKind.ExplorerRocketLauncher),"upgraded center reveals standalone research and completed unit chains only");
                yield return MenuFrame("12-upgraded-research-menu");
                PlaceProvingGround(site.Slots[2].Position);
                Click(provingConstruction.Q<Button>("proving-build-Hangar"));
                yield return Until(()=>view.Buildings.Any(b=>b.Owner==LocalOwner&&b.Kind==PlayableBuildingKind.Hangar&&b.Phase==ConstructionPhase.Ready),"hangar ready");
                selectedSite=selectedSlot=0;selection.Clear();selection.Add(startingCenter.Id);
                Submit(PlayableCommandKind.QueueResearch,new[]{startingCenter.Id},researchKind:PlayableResearchKind.HawkSalvoSystems);
                Submit(PlayableCommandKind.QueueResearch,new[]{startingCenter.Id},researchKind:PlayableResearchKind.ExplorerAssaultGuns);
                yield return Until(()=>view.OwnerResearch.Any(o=>o.Kind==PlayableResearchKind.HawkSalvoSystems&&o.Active)&&
                    view.OwnerResearch.Any(o=>o.Kind==PlayableResearchKind.ExplorerAssaultGuns&&!o.Active&&!o.Complete),"salvo active and assault guns waiting");
                Check(!Offered(PlayableResearchKind.HawkWarheads)&&!Offered(PlayableResearchKind.ExplorerRocketLauncher),
                    "active or waiting first research does not reveal the second");
                yield return Until(()=>view.OwnerResearch.Any(o=>o.Kind==PlayableResearchKind.HawkSalvoSystems&&o.Complete),"salvo completed");
                Check(Offered(PlayableResearchKind.HawkWarheads)&&!Offered(PlayableResearchKind.ExplorerRocketLauncher),
                    "only the completed Hawk chain reveals its follow-up");
                yield return Until(()=>view.OwnerResearch.Any(o=>o.Kind==PlayableResearchKind.ExplorerAssaultGuns&&o.Complete),"assault guns completed");
                Check(Offered(PlayableResearchKind.ExplorerRocketLauncher),"completed assault guns reveal the rocket launcher");
                yield return MenuFrame("13-follow-up-research-menu");
                yield return Card(":TankHull","05-hull-available",a=>a.Sector.Enabled);
                yield return Card(":IglaPiercing","07-igla-piercing",a=>a.Sector.Enabled&&
                    a.Presentation.Artwork=="igla-piercing"&&a.Presentation.Description.Contains("70%"));
                yield return Card(":HawkWarheads","10-hawk-warheads",a=>a.Presentation.Description.Contains("тяжёлым целям"));
                selection.Clear();selectedSite=site.Id;selectedSlot=site.DefenseSlots(profile)[0].Id;
                yield return Card(":GaussTower","06-pantsir",a=>a.Presentation.Stats.Any(s=>s.Contains("Сооружение")));
                evidenceCard.RemoveFromHierarchy();
                battleRing.style.opacity=1;
                selectedSite=selectedSlot=0;
                Click(provingGroundLayer.Q<Button>("proving-tab-0-research"));
                yield return null;
                Click(provingGroundLayer.Q<Button>("proving-research-0-TankChassis"));
                yield return Until(()=>view.OwnerResearch.Any(o=>o.Kind==PlayableResearchKind.TankHull&&o.Complete),"hull applied by proving ground control");
                Click(provingGroundLayer.Q<Button>("proving-research-0-IglaPiercing"));
                yield return Until(()=>view.OwnerResearch.Any(o=>o.Kind==PlayableResearchKind.IglaPiercing&&o.Complete),"Igla piercing applied by proving ground control");
                yield return Frame("08-proving-research");
                File.WriteAllText(Path.Combine(evidence,"proving-result.txt"),"PASS "+balanceStore.SelectedId+" @"+balanceStore.SelectedVersion+" Player cards and research menu unlocks");
                runtime.RequestStop();Flush();Application.Quit();yield break;
            }
            var field=lab.Page.Q<TextField>("lab-field-tankHealth");field.value="222";
            int versions=balanceStore.Versions.Count;string before=File.Exists(balanceStore.StoragePath)?File.ReadAllText(balanceStore.StoragePath):null;
            var search=lab.Page.Q<TextField>("lab-search");search.value="provingGround.actionSeconds";yield return null;
            Check(lab.Page.Q<TextField>("lab-field-provingGroundActionSeconds")!=null,"named action duration in Lab");
            yield return Frame("00-lab-duration");search.value="";yield return null;field=lab.Page.Q<TextField>("lab-field-tankHealth");
            Click(lab.Page.Q<Button>("lab-proving-ground"));
            yield return Until(()=>!provingGroundBusy&&view!=null&&view.Tick>0,"sandbox runs immediately");
            Check(!paused&&input.CommandInputEnabled&&profile.TankHealth==222,"live draft and ordinary command input before Start");
            Check(creditsLabel.resolvedStyle.display==DisplayStyle.None&&view.Credits==0,"credits hidden and unused");
            var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
            var mouse=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
            UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior=UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode=UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            localInputFocused=true;input.SetFocus(true);input.AssignedKeyboard=keyboard;input.AssignedMouse=mouse;keyboard.MakeCurrent();mouse.MakeCurrent();root.Focus();
            // ResetChat intentionally suppresses held input until a neutral sample.
            // Match PlayableInputTests: process owned virtual state and Poll in one
            // transaction, before automatic Update can rebind Keyboard.current.
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState());
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse,new UnityEngine.InputSystem.LowLevel.MouseState{position=cameraView.pixelRect.center});
            UnityEngine.InputSystem.InputSystem.Update();input.Poll();
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-provingResearchChainEvidence")>=0){
                yield return Until(()=>!initializingMenu&&startupLoadingHost==null&&cameraView.isActiveAndEnabled&&loadingScreen.resolvedStyle.display==DisplayStyle.None,"presentation loading complete");
                for(int side=0;side<2;side++){
                    var site=profile.AuthoredMap.Sites(profile)[side];PlaceProvingGround(site.Slots[1].Position);
                    Click(provingConstruction.Q<Button>("proving-build-ScientificCenter"));
                }
                yield return Until(()=>Enumerable.Range(0,2).All(side=>ProvingView(side).Buildings.Any(b=>(int)b.Owner==side&&b.Kind==PlayableBuildingKind.ScientificCenter&&b.Progress>=1)),"both science centers ready");
                for(int side=0;side<2;side++)Click(provingGroundLayer.Q<Button>("proving-tab-"+side+"-research"));
                yield return null;
                for(int click=0;click<2;click++){Click(provingGroundLayer.Q<Button>("proving-research-0-ImprovedWeaponSystems"));Click(provingGroundLayer.Q<Button>("proving-research-1-ImprovedDefensiveSystems"));}
                yield return Until(()=>Enumerable.Range(0,2).All(side=>ProvingView(side).OwnerResearch.Count==2),"II commands automatically enqueue I and II");
                for(int side=0;side<2;side++){
                    var first=side==0?PlayableResearchKind.ImprovedWeaponSystems:PlayableResearchKind.ImprovedDefensiveSystems;
                    var second=side==0?PlayableResearchKind.AdvancedWeaponSystems:PlayableResearchKind.AdvancedDefensiveSystems;
                    var orders=ProvingView(side).OwnerResearch;
                    Check(orders.Any(o=>o.Kind==first&&o.Complete)&&orders.Any(o=>o.Kind==second&&o.Complete),"both prerequisite levels applied "+side);
                    UpdateProvingGroundUi();
                    Check(provingGroundLayer.Q<Label>("proving-research-stage-"+side+"-"+first).text=="II","group badge shows II "+side);
                }
                yield return Frame("chain-01-both-levels-selected");
                yield return Until(()=>!runtime.ProvingGroundEditsPending,"selected levels published");
                yield return Frame("chain-02-second-level-active");
                yield return Until(()=>Enumerable.Range(0,2).All(side=>ProvingView(side).OwnerResearch.All(o=>o.Complete)),"both chains complete",20);
                for(int side=0;side<2;side++)Check(runtime.ProvingGroundCosts(side).Research==ProvingView(side).OwnerResearch.Sum(o=>PlayableResearchRules.Cost(profile,o.Kind)),"both original research costs counted "+side);
                yield return Frame("chain-03-completed");
                UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);
                File.WriteAllText(Path.Combine(evidence,"proving-result.txt"),"PASS actual II checkbox commands automatically select/queue I first on both sides; ordered timed completion and both costs verified");runtime.RequestStop();Flush();Application.Quit();yield break;
            }
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"-provingPanelEvidence")>=0){
                yield return Until(()=>!initializingMenu&&startupLoadingHost==null&&cameraView.isActiveAndEnabled&&loadingScreen.resolvedStyle.display==DisplayStyle.None,"presentation loading complete");
                yield return new WaitForSecondsRealtime(2);
                yield return Frame("panel-01-units");
                for(int side=0;side<2;side++){
                    var unit=provingGroundLayer.Q<Button>("proving-unit-"+side+"-Tank");
                    var tabs=provingGroundLayer.Q("proving-tab-"+side);
                    Check(tabs.worldBound.yMax+5<=unit.worldBound.yMin,"tab row separated from unit list "+side);
                    var unitTab=tabs.Q<Button>("proving-tab-"+side+"-units");var researchTab=tabs.Q<Button>("proving-tab-"+side+"-research");
                    Check(Mathf.Abs(unitTab.resolvedStyle.width-researchTab.resolvedStyle.width)<.5f,"equal tab widths "+side);
                    Check((side==0?provingLeft:provingRight).resolvedStyle.width<root.contentRect.width*.24f,"panel narrower than previous 24 percent "+side);
                    Check(researchTab.MeasureTextSize(researchTab.text,0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined).x<=researchTab.contentRect.width,"research tab label fits "+side);
                    using(var enter=PointerEnterEvent.GetPooled()){enter.target=unit;unit.SendEvent(enter);}
                    yield return null;yield return Frame("panel-0"+(side+2)+"-hover");
                    Check(provingUnitDetail.resolvedStyle.display==DisplayStyle.Flex,"unit hover card visible "+side);
                    Check(provingUnitDetail.worldBound.xMin>=0&&provingUnitDetail.worldBound.xMax<=root.worldBound.xMax&&provingUnitDetail.worldBound.yMax<=root.worldBound.yMax,"hover card inside viewport "+side);
                    using(var leave=PointerLeaveEvent.GetPooled()){leave.target=unit;unit.SendEvent(leave);}
                }
                Click(provingGroundLayer.Q<Button>("proving-tab-0-research"));yield return null;yield return Frame("panel-04-research");
                Click(provingGroundLayer.Q<Button>("proving-tab-1-research"));yield return null;yield return new WaitForSecondsRealtime(1);
                for(int side=0;side<2;side++){
                    var panel=side==0?provingLeft:provingRight;
                    Check(panel.layout.y<=12,"panel at upper corner "+side);
                    foreach(var chain in ProvingResearchChains){
                        var kind=chain[0];var row=panel.Q("proving-research-row-"+side+"-"+kind);
                        Check(row.worldBound.yMin>=panel.worldBound.yMin&&row.worldBound.yMax<=panel.worldBound.yMax-4,"research visible without scroll "+side+" "+kind);
                        var badge=row.Q<Label>("proving-research-stage-"+side+"-"+kind);var label=row.Q<Label>("proving-research-label-"+side+"-"+kind);
                        Check(label.worldBound.xMax<=badge.worldBound.xMin,"label and stage do not overlap "+side+" "+kind);
                    }
                }
                yield return Frame("panel-05-all-research");
                foreach(var kind in new[]{PlayableResearchKind.HawkSalvoSystems,PlayableResearchKind.AdvancedDefensiveSystems}){
                    var chain=ProvingResearchChains.Single(c=>c.Contains(kind));var rootKind=chain[0];
                    int targetStage=Array.IndexOf(chain,kind)+1;
                    for(int clicks=0;clicks<=chain.Length&&provingResearchStages[(0,rootKind)]!=targetStage;clicks++)Click(provingLeft.Q<Button>("proving-research-0-"+rootKind));
                    yield return Until(()=>!runtime.ProvingGroundEditsPending,"hover stage applied");UpdateProvingGroundUi();
                    var row=provingLeft.Q("proving-research-row-0-"+rootKind);
                    using(var enter=PointerEnterEvent.GetPooled()){enter.target=row;row.SendEvent(enter);}
                    yield return null;yield return Frame("panel-06-"+kind);
                    Check(provingUnitDetail.Q<Label>().text.Contains(PlayableResearchRules.Description(profile,kind)),"shared research effect card "+kind);
                    using(var leave=PointerLeaveEvent.GetPooled()){leave.target=row;row.SendEvent(leave);}
                }
                UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);
                File.WriteAllText(Path.Combine(evidence,"proving-result.txt"),"PASS panel spacing, icons, shared hover descriptions and distinct selected tabs; no battle/full/build");runtime.RequestStop();Flush();Application.Quit();yield break;
            }
            var cameraBefore=cameraView.transform.position;
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.RightArrow));
            UnityEngine.InputSystem.InputSystem.Update();input.Poll();
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState());
            UnityEngine.InputSystem.InputSystem.Update();input.Poll();
            Check(Vector3.Distance(cameraBefore,cameraView.transform.position)>.01f,"native camera keys before Start");
            ResetKeyboardCamera(); // Keep subsequent UI evidence in the ordinary base framing.
            ToggleMap();yield return null;Check(mapOpen,"Tab map available before Start");CloseMap();
            for(int side=0;side<2;side++){
                Click(provingGroundLayer.Q<Button>("proving-unit-"+side+"-Tank"));PlaceProvingGround(new NavPoint(side==0?-12:12,-9));
                yield return Until(()=>view.Entities.Count==side+1,"manual placement preserves live host");
                Click(provingGroundLayer.Q<Button>("proving-unit-"+side+"-Tank"));
                var site=profile.AuthoredMap.Sites(profile)[side];
                PlaceProvingGround(site.Slots[0].Position);Click(provingConstruction.Q<Button>("proving-build-Factory"));
                // Scientific construction requires a completed factory or hangar.
                // Respect the ordinary tech prerequisite; retain the ten-building
                // and three-research assertions and the existing deadlines.
                yield return Until(()=>view.Buildings.Any(b=>b.SiteId==site.Id&&b.Kind==PlayableBuildingKind.Factory&&b.Phase==ConstructionPhase.Ready),"factory prerequisite ready on side "+side);
                PlaceProvingGround(site.Slots[1].Position);Click(provingConstruction.Q<Button>("proving-build-ScientificCenter"));
            }
            long setupGeneration=generation;
            yield return Until(()=>view.Buildings.Count==10,"both-side ordinary construction admitted");
            var constructing=view.Buildings.First(b=>b.Owner==LocalOwner&&b.Kind==PlayableBuildingKind.Factory);selection.Clear();selection.Add(constructing.Id);
            yield return Frame("01-live-construction");
            yield return Until(()=>view.Buildings.Count(b=>b.Progress>=1)==10,"five-second buildings complete");
            var own=view.Entities.Single(e=>e.Owner==LocalOwner);selection.Clear();selection.Add(own.Id);Submit(PlayableCommandKind.Hold);
            long holdSequence=sequence;yield return Until(()=>runtime.ReceiptsAfter(holdSequence-1).Any(r=>r.Sequence==holdSequence&&r.Status==PlayableCommandStatus.Applied),"ordinary own command before Start");
            var factory=view.Buildings.Single(b=>b.Owner==LocalOwner&&b.Kind==PlayableBuildingKind.Factory);
            selection.Clear();selection.Add(factory.Id);
            if(visualOnly){Check(CurrentBattleActions().All(a=>!a.Price.HasValue&&!a.Detail.ToLowerInvariant().Contains("кредит")),"production ring has no credit amounts or affordability blocks");ExecuteBattleAction(factory.Id+":tank",false,false);}else Submit(PlayableCommandKind.QueueTank,new[]{factory.Id});Submit(PlayableCommandKind.QueueExplorer,new[]{factory.Id});Submit(PlayableCommandKind.QueueShkval,new[]{factory.Id});
            yield return Until(()=>view.Buildings.Single(b=>b.Id==factory.Id).PrivateState.Orders.Count==3,"ordinary free production queue");
            yield return new WaitForSecondsRealtime(.6f);yield return Frame("02-production-queue");
            var rightFactory=ProvingView(1).Buildings.Single(b=>b.Owner==PlayableOwner.Enemy&&b.Kind==PlayableBuildingKind.Factory);
            ProvingCommand(1,PlayableCommandKind.QueueTank,new[]{rightFactory.Id});
            var center=view.Buildings.Single(b=>b.Owner==LocalOwner&&b.Kind==PlayableBuildingKind.ScientificCenter);
            selection.Clear();selection.Add(center.Id);
            if(visualOnly){Check(CurrentBattleActions().All(a=>!a.Price.HasValue&&!a.Detail.ToLowerInvariant().Contains("кредит")),"research ring has no credit amounts or affordability blocks");ExecuteBattleAction(center.Id+":tank-chassis",false,false);}else Submit(PlayableCommandKind.QueueResearch,new[]{center.Id},researchKind:PlayableResearchKind.TankChassis);
            Submit(PlayableCommandKind.QueueResearch,new[]{center.Id},researchKind:PlayableResearchKind.ImprovedWeaponSystems);
            Submit(PlayableCommandKind.QueueResearch,new[]{center.Id},researchKind:PlayableResearchKind.ImprovedDefensiveSystems);
            yield return Until(()=>view.OwnerResearch.Count==3,"three ordinary research orders");
            Check(view.OwnerResearch.Count(o=>o.Active)==1&&view.OwnerResearch.Count(o=>!o.Active&&!o.Complete)==2,"active and waiting research");
            Check(view.OwnerResearch.First(o=>o.Active).Duration==5,"five-second research terms");
            yield return Frame("03-research-queue");
            if(visualOnly){
                Pause(true);yield return null;yield return Frame("05-before-start-menu");
                UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);
                File.WriteAllText(Path.Combine(evidence,"proving-result.txt"),"PASS visual-only ordinary camera, queue and bold Start captures; no repeated battle/reset or new gameplay qualification");runtime.RequestStop();Flush();Application.Quit();yield break;
            }
            yield return Until(()=>view.OwnerResearch.Count(o=>o.Complete)==3&&runtime.ProvingGroundCosts(0).Army>profile.TankCreditCost&&runtime.ProvingGroundCosts(1).Army>profile.TankCreditCost,"cumulative produced and research costs",45);
            Check(generation==setupGeneration&&view.Credits==0,"host and free economy persist through edits");
            double researchCost=profile.TankChassisCost+profile.WeaponSystemsLevel1Cost+profile.DefensiveSystemsLevel1Cost;
            Check(runtime.ProvingGroundCosts(0).Research==researchCost,"original research comparison prices");
            double armyBefore=runtime.ProvingGroundCosts(1).Army;int rightCount=view.Entities.Count(e=>e.Owner==PlayableOwner.Enemy);
            runtime.RemoveProvingGroundUnits(1,false);yield return Until(()=>view.Entities.Count(e=>e.Owner==PlayableOwner.Enemy)<rightCount,"remove one created unit");
            Check(runtime.ProvingGroundCosts(1).Army==armyBefore,"loss retains total investment");
            provingUnit=null;selection.Clear();yield return Frame("04-live-cost-comparison");
            Pause(true);yield return null;
            Check(!provingStartButton.ClassListContains("orbital-primary")&&provingStartButton.ClassListContains("orbital-command-post-action")&&provingStartButton.resolvedStyle.unityFontStyleAndWeight==FontStyle.Bold,"bold Start without permanent highlight");
            yield return Frame("05-before-start-menu");Click(provingStartButton);
            yield return Until(()=>provingGroundBattle&&!paused&&view.Tick>0,"opening attack from live sandbox");
            Check(provingGroundLayer.Q<Label>("proving-cost-0")!=null&&provingGroundLayer.Q<Label>("proving-cost-1")!=null,"both costs remain in battle");
            yield return Frame("06-battle-costs");Pause(true);yield return null;yield return Frame("07-battle-menu");
            Click(modalRestartButton);yield return Until(()=>!provingGroundBusy&&ProvingPreparation&&!paused&&view.Tick>0,"return to live placement");
            Check(view.OwnerResearch.Count(o=>o.Complete)==3,"return keeps completed setup research");
            ExitProvingGround();yield return Until(()=>provingGround==null,"return to laboratory");
            Check(ReferenceEquals(lab,laboratoryPage)&&field.value=="222"&&versions==balanceStore.Versions.Count,"same unsaved draft and no new version");
            Check(before==(File.Exists(balanceStore.StoragePath)?File.ReadAllText(balanceStore.StoragePath):null),"Lab storage unchanged");
            yield return Frame("08-lab-roundtrip");UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);
            File.WriteAllText(Path.Combine(evidence,"proving-result.txt"),"PASS PG-FB-6 live sandbox, pre-start own commands, camera/map, both-side five-second construction/production, three research orders, free credits, original-price cumulative costs including removed units, bold Start, battle costs, reset and unsaved Lab roundtrip. Editor/synthetic only.");Flush();Application.Quit();
        }
    }
}
#endif
