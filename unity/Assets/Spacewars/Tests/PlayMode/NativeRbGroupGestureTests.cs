using System.Linq;
using NUnit.Framework;
using Spacewars.Input;
using UnityEngine;

public sealed class NativeRbGroupGestureTests
{
    NativeLocalInputProfile p;OfflinePadGestures g;
    OfflinePadSector Slot(bool occupied=true,bool selection=true)=>new OfflinePadSector("1",occupied||selection){RecallEnabled=occupied,CanAssign=selection};
    string[] Step(double t,int mask,OfflinePadSector slot=null)=>g.StepDetailed(t,mask,true,true,p,sector:slot).Select(i=>i.Kind).ToArray();
    [SetUp] public void Setup(){p=JsonUtility.FromJson<NativeLocalInputProfile>(Resources.Load<TextAsset>("NativeLocalInputProfile").text);g=new OfflinePadGestures();Step(0,0);}
    [TestCase("repeat")][TestCase("sell")][TestCase("other-hold")]
    public void PetalFeedbackWaitsAndHoldActionUsesDoubleTheFieldThreshold(string hold)
    {
        p.Validate();var slot=new OfflinePadSector("action",true,hold);g.SetMode("buildingWheel");Step(0,0,slot);Step(10,1,slot);
        Assert.AreEqual(2*p.holdMs,p.RadialHoldMs);
        Assert.IsEmpty(Step(10+p.RadialHoldFeedbackDelayMs,1,slot));Assert.Zero(g.Progress);
        Assert.IsEmpty(Step(10+(p.RadialHoldFeedbackDelayMs+p.RadialHoldMs)/2,1,slot));Assert.AreEqual(.5,g.Progress,.00001);
        CollectionAssert.AreEqual(new[]{hold},Step(10+p.RadialHoldMs,1,slot));Assert.AreEqual(1,g.Progress);
        Assert.IsEmpty(Step(11+p.RadialHoldMs,1,slot));Assert.IsEmpty(Step(12+p.RadialHoldMs,0,slot));Assert.Zero(g.Progress);
    }
    [TestCase("repeat")][TestCase("sell")]
    public void QuickPetalTapNeverPaintsHoldFeedback(string hold)
    {
        var slot=new OfflinePadSector("action",true,hold);g.SetMode("buildingWheel");Step(0,0,slot);Step(10,1,slot);Step(10+p.RadialHoldFeedbackDelayMs/2,1,slot);Assert.Zero(g.Progress);
        var result=Step(11+p.RadialHoldFeedbackDelayMs/2,0,slot);CollectionAssert.AreEqual(hold=="sell"?new string[0]:new[]{"activate"},result);Assert.Zero(g.Progress);
    }
    [Test] public void BuildingXUsesTapOrRepeatHoldAndCancelsOnContextChange()
    {
        g.SetMode("buildingWheel");
        double start=10, delay=p.RadialHoldFeedbackDelayMs, threshold=p.RadialHoldMs;
        string[] BuildingStep(double t,int mask,int building=7,string repeat="tank")
            =>g.StepDetailed(t,mask,true,true,p,building:building,repeatSector:repeat).Select(i=>i.Kind).ToArray();

        BuildingStep(0,0);
        CollectionAssert.AreEqual(new[]{"buildingXStart"},BuildingStep(start,4));
        CollectionAssert.AreEqual(new[]{"buildingXTap"},BuildingStep(start+delay/2,0));
        start+=threshold;
        BuildingStep(start,4);
        Assert.IsEmpty(BuildingStep(start+(delay+threshold)/2,4));
        Assert.AreEqual(.5,g.RepeatCancelProgress,.00001);
        Assert.IsEmpty(BuildingStep(start+threshold-1,0));
        Assert.Zero(g.RepeatCancelProgress);
        start+=threshold;
        BuildingStep(start,4);
        CollectionAssert.AreEqual(new[]{"buildingXHold"},BuildingStep(start+threshold,4));
        Assert.IsEmpty(BuildingStep(start+threshold+1,4));
        Assert.IsEmpty(BuildingStep(start+threshold+2,0));
        start+=threshold+3;
        BuildingStep(start,4);
        Assert.IsEmpty(BuildingStep(start+delay/2,0,8));
    }
    [Test] public void BuildingXTapWorksWithoutAnOpenWheelForUnfinishedConstruction()
    {
        string[] BuildingStep(double t,int mask,int building=7)
            =>g.StepDetailed(t,mask,true,true,p,building:building).Select(i=>i.Kind).ToArray();
        CollectionAssert.AreEqual(new[]{"buildingXStart"},BuildingStep(10,4));
        CollectionAssert.AreEqual(new[]{"buildingXTap"},BuildingStep(10+p.RadialHoldFeedbackDelayMs/2,0));
        BuildingStep(20+p.RadialHoldMs,4);
        Assert.IsEmpty(BuildingStep(21+p.RadialHoldMs,0,0));
    }
    double OpenRb(OfflinePadSector slot=null)
    {
        Step(10,32);
        double opened=10+p.RadialHoldMs;
        Assert.IsEmpty(Step(opened,32,slot));
        Assert.True(g.AuxiliaryWheelVisible);
        return opened+1;
    }
    [Test] public void GroupAFeedbackWaitsAndXWinsEvenAfterTheFillCompletes()
    {
        var slot=Slot();slot.CanRemove=true;
        double start=OpenRb(slot);Step(start,33,slot);
        Assert.IsEmpty(Step(start+p.RadialHoldFeedbackDelayMs,33,slot));Assert.Zero(g.Progress);
        Assert.IsEmpty(Step(start+(p.RadialHoldFeedbackDelayMs+p.RadialHoldMs)/2,33,slot));Assert.AreEqual(.5,g.Progress,.00001);
        Assert.IsEmpty(Step(start+p.RadialHoldMs,33,slot));Assert.AreEqual(1,g.Progress);
        double removeStart=start+p.RadialHoldMs+1;
        Assert.IsEmpty(Step(removeStart,37,slot));Assert.Zero(g.Progress);Assert.False(g.GroupEdited);
        CollectionAssert.AreEqual(new[]{"removeGroup"},Step(removeStart+p.RadialHoldMs,36,slot));
        Assert.True(g.GroupEdited);
        Assert.IsEmpty(Step(removeStart+p.RadialHoldMs+1,0,slot));
    }
    [Test] public void ABecomesScreenExactlyAtOneSecondAndDoesNotRepeat()
    {
        p.Validate();Assert.AreEqual(1000,p.selectAllHoldMs);Step(10,1);Assert.IsEmpty(Step(1009,1));Assert.False(g.ScreenPreview);
        CollectionAssert.AreEqual(new[]{"selectScreen"},Step(1010,1));Assert.True(g.ScreenPreview);
        Assert.IsEmpty(Step(3000,1));Assert.True(g.ScreenPreview);Assert.IsEmpty(Step(3001,0));Assert.False(g.ScreenPreview);
    }
    [Test] public void AReleasedBeforeThresholdSelectsCircleAndMapNeverSelectsScreen()
    {
        Step(10,1);CollectionAssert.AreEqual(new[]{"selectCircle"},Step(1009,0));g.SetMode("tacticalMap");Step(1010,0);Step(1020,1);
        Assert.IsEmpty(Step(5020,1));Assert.False(g.ScreenPreview);CollectionAssert.AreEqual(new[]{"selectMapCircle"},Step(5021,0));
    }
    [Test] public void RbRevealsAtDoubledThresholdAndShortARecallsWithoutFill()
    {
        var slot=Slot();Step(10,32);
        Assert.AreEqual("groupWheel",g.Mode);Assert.False(g.AuxiliaryWheelVisible);
        Step(10+p.RadialHoldMs-1,32,slot);Assert.False(g.AuxiliaryWheelVisible);
        Step(10+p.RadialHoldMs,32,slot);Assert.True(g.AuxiliaryWheelVisible);
        double start=11+p.RadialHoldMs;
        Assert.IsEmpty(Step(start+3*p.RadialHoldMs,32,slot));Assert.Zero(g.Progress);
        Assert.IsEmpty(Step(start+3*p.RadialHoldMs+1,33,slot));Assert.Zero(g.Progress);
        Assert.IsEmpty(Step(start+3*p.RadialHoldMs+2,33,slot));Assert.Zero(g.Progress);
        CollectionAssert.AreEqual(new[]{"recallGroup"},Step(start+3*p.RadialHoldMs+3,32,slot));Assert.Zero(g.Progress);
        Assert.IsEmpty(Step(start+3*p.RadialHoldMs+4,0,slot));
        Assert.AreEqual("world",g.Mode);Assert.False(g.AuxiliaryWheelVisible);
    }
    [TestCase(true)][TestCase(false)] public void HoldingAReplacesOccupiedOrEmptySlotOnce(bool occupied)
    {
        var slot=Slot(occupied);double start=OpenRb(slot);
        Step(start,33,slot);Assert.IsEmpty(Step(start+p.RadialHoldMs-1,33,slot));Assert.Less(g.Progress,1);
        Assert.IsEmpty(Step(start+p.RadialHoldMs,33,slot));Assert.AreEqual(1,g.Progress);
        Assert.IsEmpty(Step(start+p.RadialHoldMs+1,33,slot));
        CollectionAssert.AreEqual(new[]{"assignGroup"},Step(start+p.RadialHoldMs+2,32,slot));
        Assert.IsEmpty(Step(start+p.RadialHoldMs+3,0,slot));
    }
    [TestCase(false)][TestCase(true)] public void ChangingSectorOrReleasingRbCancelsPendingA(bool releaseBumper)
    {
        var slot=Slot();double start=OpenRb(slot);
        Step(start,33,slot);var second=Slot();second.Id="2";
        Assert.IsEmpty(Step(start+p.RadialHoldMs,releaseBumper?1:33,releaseBumper?slot:second));Assert.Zero(g.Progress);
        Assert.IsEmpty(Step(start+p.RadialHoldMs+1,releaseBumper?0:32,slot));
        Assert.IsEmpty(Step(start+p.RadialHoldMs+2,0,slot));
    }
    [Test] public void WithoutSelectionOnlyShortARecallIsAvailable()
    {
        var slot=Slot(true,false);double start=OpenRb(slot);
        Step(start,33,slot);Assert.IsEmpty(Step(start+p.RadialHoldMs,33,slot));Assert.Zero(g.Progress);
        Assert.IsEmpty(Step(start+p.RadialHoldMs+1,32,slot));
        Step(start+p.RadialHoldMs+2,33,slot);
        CollectionAssert.AreEqual(new[]{"recallGroup"},Step(start+p.RadialHoldMs+3,32,slot));
    }
    [Test] public void ShortXDoesNotEditAnOccupiedGroupOrLeakAWorldCommand()
    {
        var slot=Slot();double start=OpenRb(slot);
        Assert.IsEmpty(Step(start,36,slot));
        Assert.IsEmpty(Step(start+40,32,slot));
        Assert.IsEmpty(Step(start+50,36,slot));Assert.IsEmpty(Step(start+51,4,slot));
        Assert.IsEmpty(Step(start+52,0));Assert.IsEmpty(Step(start+1000,0));
    }
    [Test] public void XDoesNotEditAnEmptySlotOrLeakStop()
    {var slot=Slot(false);double start=OpenRb(slot);Assert.IsEmpty(Step(start,36,slot));Assert.IsEmpty(Step(start+40,32,slot));Assert.IsEmpty(Step(start+50,0,slot));}
    [Test] public void NeutralSingleAndDoubleRbStillCycleAndSelectArmy()
    {
        Assert.IsEmpty(Step(10,32));
        Assert.IsEmpty(Step(20,0));
        Assert.IsEmpty(Step(20+p.rbDoubleTapMs-1,0));
        CollectionAssert.AreEqual(new[]{"cycleGroup"},Step(20+p.rbDoubleTapMs,0));
        Assert.IsEmpty(Step(21+p.rbDoubleTapMs,0));

        Setup();
        Assert.IsEmpty(Step(10,32));
        Assert.IsEmpty(Step(20,0));
        double second=20+p.rbDoubleTapMs;
        Assert.IsEmpty(Step(second,32));
        Assert.IsEmpty(Step(second+40,32));
        CollectionAssert.AreEqual(new[]{"selectAllArmy"},Step(second+41,0));
        Assert.IsEmpty(Step(second+1000,0));
    }
    [Test] public void XBeforeTheWheelOpensCancelsDoubleTapWithoutEditingAHiddenGroup()
    {
        Step(10,32);Step(20,0);Step(21,0);Step(100,32);
        Assert.IsEmpty(Step(110,36,Slot()));Assert.IsEmpty(Step(120,0,Slot()));
    }
    [TestCase("release")][TestCase("sector")][TestCase("bumper")]
    public void InterruptedGroupRemovalDoesNotEditTheGroup(string interruption)
    {
        var slot=Slot();slot.CanRemove=true;
        double start=OpenRb(slot),mid=start+(p.RadialHoldMs+p.RadialHoldFeedbackDelayMs)/2;
        Assert.IsEmpty(Step(start,36,slot));Assert.IsEmpty(Step(mid,36,slot));
        Assert.AreEqual(.5,g.GroupRemovalProgress,.00001);
        var other=Slot();other.Id="2";other.CanRemove=true;
        if(interruption=="bumper")Assert.IsEmpty(Step(mid+1,4,slot));
        else if(interruption=="sector")
        {
            Assert.IsEmpty(Step(mid+1,36,other));
            Assert.IsEmpty(Step(start+p.RadialHoldMs+1,36,slot));
        }
        Assert.IsEmpty(Step(interruption=="sector"?start+p.RadialHoldMs+2:mid+2,interruption=="bumper"?0:32,slot));
        Assert.Zero(g.GroupRemovalProgress);
    }
    [Test] public void ZeroFeedbackDelayShowsRemovalFillButShortXDoesNotEdit()
    {
        p.holdFeedbackDelayMs=0;
        var slot=Slot();slot.CanRemove=true;
        double start=OpenRb(slot);
        Assert.IsEmpty(Step(start,36,slot));
        Assert.IsEmpty(Step(start+p.holdMs/4,36,slot));
        Assert.Greater(g.GroupRemovalProgress,0);
        Assert.IsEmpty(Step(start+p.holdMs/2,32,slot));
        Assert.False(g.GroupEdited);
    }
    [Test] public void HoldingXRemovesExactlyOnce()
    {
        var slot=Slot();slot.CanRemove=true;
        double start=OpenRb(slot);
        Assert.IsEmpty(Step(start,36,slot));
        CollectionAssert.AreEqual(new[]{"removeGroup"},Step(start+p.RadialHoldMs,36,slot));
        Assert.AreEqual("1",g.EditedSectorId);
        Assert.IsEmpty(Step(start+p.RadialHoldMs+1,36,slot));
        Assert.IsEmpty(Step(start+p.RadialHoldMs+2,32,slot));
        Assert.IsEmpty(Step(start+p.RadialHoldMs+3,0,slot));
    }
    [TestCase(2f, false)]
    [TestCase(2.01f, true)]
    public void CameraStartsOnFirstFrameAndSnapsOnlyBeyondTwoScreens(float screens,bool snap)
    {
        var cameraObject=new GameObject("group camera");
        try
        {
            var camera=cameraObject.AddComponent<Camera>();
            camera.orthographic=true;
            camera.orthographicSize=12;
            camera.aspect=.75f;
            camera.transform.rotation=Quaternion.Euler(55,30,0);
            var offset=camera.transform.right*(2*camera.orthographicSize*camera.aspect*screens);
            var pan=new PadGroupCameraPan();
            pan.Start(camera,Vector3.zero,offset);
            var first=pan.Advance(1f/60);
            Assert.Greater(first.magnitude,0);
            if(snap)Assert.That(Vector3.Distance(offset,first),Is.LessThan(.0001f));
            else Assert.Less(first.magnitude,offset.magnitude);
            Assert.That(Vector3.Distance(offset,first+pan.Advance(.2f)),Is.LessThan(.0001f));
            Assert.AreEqual(Vector3.zero,pan.Advance(.2f));
        }
        finally { Object.DestroyImmediate(cameraObject); }
    }
    [Test] public void RtIsInertDuringRbDoubleTapWindow()
    {Assert.IsEmpty(Step(10,128));Assert.AreEqual("world",g.Mode);Step(11,0);Assert.IsEmpty(Step(20,32|128));
     Step(30,128);Assert.IsEmpty(Step(40,32|128));CollectionAssert.AreEqual(new[]{"selectAllArmy"},Step(50,128));}
    [TestCase(32,null,"selectAllArmy")][TestCase(64,"cycleBase","cycleBase")]
    public void ShortAndDoubleBumpersNeverRevealEvenWithStickSector(int bit,string first,string second)
    {
        Assert.IsEmpty(Step(10,bit));Assert.False(g.AuxiliaryWheelVisible);
        Assert.IsEmpty(Step(11,bit,Slot()));Assert.False(g.AuxiliaryWheelVisible);
        CollectionAssert.AreEqual(first==null?System.Array.Empty<string>():new[]{first},Step(20,0,Slot()));Assert.False(g.AuxiliaryWheelVisible);
        Assert.IsEmpty(Step(100,bit,Slot()));Assert.False(g.AuxiliaryWheelVisible);
        CollectionAssert.AreEqual(new[]{second},Step(110,0,Slot()));Assert.False(g.AuxiliaryWheelVisible);
        Step(111,0);Assert.IsEmpty(Step(1000,0));Assert.False(g.AuxiliaryWheelVisible);
    }
    [Test] public void LbRevealsOnlyWhileHeldAtThresholdAndClosesOnRelease()
    {
        Step(10,64);Assert.False(g.AuxiliaryWheelVisible);Step(10+p.RadialHoldMs-1,64);Assert.False(g.AuxiliaryWheelVisible);
        Step(10+p.RadialHoldMs,64,Slot());Assert.True(g.AuxiliaryWheelVisible);Assert.AreEqual("baseWheel",g.Mode);
        double start=11+p.RadialHoldMs;var slot=Slot();
        Assert.IsEmpty(Step(start,65,slot));Assert.IsEmpty(Step(start+p.RadialHoldMs,65,slot));Assert.Zero(g.Progress);
        Assert.IsEmpty(Step(start+p.RadialHoldMs+1,64,slot));
        Assert.IsEmpty(Step(start+p.RadialHoldMs+2,65,slot));Assert.Zero(g.Progress);
        CollectionAssert.AreEqual(new[]{"selectBase"},Step(start+p.RadialHoldMs+3,64,slot));
        Assert.IsEmpty(Step(start+p.RadialHoldMs+4,0,slot));Assert.False(g.AuxiliaryWheelVisible);
    }
    [Test] public void HoldingSecondRbRevealsWheelWithoutSelectingArmy()
    {
        Assert.IsEmpty(Step(10,32));Assert.IsEmpty(Step(20,0));Step(21,0);Assert.IsEmpty(Step(100,32));
        Assert.IsEmpty(Step(100+p.RadialHoldMs,32));Assert.True(g.AuxiliaryWheelVisible);
        Assert.IsEmpty(Step(101+p.RadialHoldMs,0));Assert.False(g.AuxiliaryWheelVisible);
        Assert.IsEmpty(Step(101+p.RadialHoldMs+p.rbDoubleTapMs,0));
    }
    [Test] public void FocusLossCancelsPendingAAndRequiresNeutral()
    {
        var slot=Slot();double start=OpenRb(slot);Step(start,33,slot);
        Assert.IsEmpty(g.StepDetailed(start+p.RadialHoldMs,33,true,false,p,sector:slot));Assert.Zero(g.Progress);
        Assert.IsEmpty(Step(start+p.RadialHoldMs+1,33,slot));
        Assert.IsEmpty(Step(start+p.RadialHoldMs+2,0,slot));Assert.AreEqual("world",g.Mode);
    }
    [Test] public void ScreenSelectionIgnoresUndefinedGroundAndKeepsOwnVisibleFilter()
    {
        var units=new[]{new OfflinePadSelectable(1,0,true,10,20,1,true),new OfflinePadSelectable(2,0,true,30,20,1,false),new OfflinePadSelectable(3,0,false,10,20,1,true)};
        CollectionAssert.AreEqual(new[]{1},OfflinePadSelection.Area(units,double.NaN,double.NaN,double.PositiveInfinity,false));
        Assert.IsEmpty(OfflinePadSelection.Area(units,double.NaN,double.NaN,10,false));
        CollectionAssert.AreEqual(new[]{1},OfflinePadSelection.Area(units,10,20,2,false));
    }
    [Test] public void GroupAddPreservesMembersAndPrunesDeadOrForeignUnits()
    {
        var units=new[]{new KeyboardSelectable(1,0,true,false,0,0),new KeyboardSelectable(2,0,true,false,1,0),new KeyboardSelectable(3,0,false,false,2,0)};
        var groups=new KeyboardControlGroups();groups.Apply(1,true,0,new[]{1},units,p.doubleTapMs,out _);Assert.True(groups.Add(1,new[]{2,3},units));CollectionAssert.AreEqual(new[]{1,2},groups.Members(1,units));
        Assert.True(groups.Add(1,new[]{2},units));CollectionAssert.AreEqual(new[]{1,2},groups.Members(1,units));
        var slot=groups.PadActions(new[]{2},units,false,new[]{1,2});Assert.False(slot[0].CanAssign);Assert.True(slot[0].CanRemove);Assert.True(slot[1].CanAssign);Assert.False(slot[1].RecallEnabled);
        CollectionAssert.AreEqual(new[]{2},groups.Members(1,new[]{units[1],units[2]}));
    }
    [Test] public void HeldAAddsMissingMembersWithoutReplacingTheOccupiedSlot()
    {
        var entities=new[]{new KeyboardSelectable(1,0,true,false,0,0),new KeyboardSelectable(2,0,true,false,1,0),
            new KeyboardSelectable(3,0,true,false,2,0)};
        var groups=new KeyboardControlGroups();
        groups.Apply(1,true,0,new[]{1,2},entities,p.doubleTapMs,out _);
        var before=groups.PadActions(new[]{2,3},entities,false,new[]{1})[0];
        Assert.True(before.CanAssign);
        Assert.True(groups.Add(1,new[]{2,3},entities,activateIfSelected:true));
        CollectionAssert.AreEqual(new[]{1,2,3},groups.Members(1,entities));
        Assert.IsNull(groups.Active,"the full group is not selected");
        var after=groups.PadActions(new[]{2,3},entities,false,new[]{1})[0];
        Assert.False(after.CanAssign);
        Assert.True(after.CanRemove);
        Assert.True(groups.Add(2,new[]{2,3},entities,activateIfSelected:true));
        Assert.AreEqual(2,groups.Active);
    }
    [Test] public void RemovingSelectedMembersLeavesOtherMembersAndGroupsIntact()
    {
        var units=new[]{new KeyboardSelectable(1,0,true,false,0,0),new KeyboardSelectable(2,0,true,false,1,0),
            new KeyboardSelectable(3,0,true,false,2,0),new KeyboardSelectable(4,0,false,false,3,0)};
        var groups=new KeyboardControlGroups();
        groups.Apply(1,true,0,new[]{1,2},units,p.doubleTapMs,out _);
        groups.Apply(2,true,0,new[]{1},units,p.doubleTapMs,out _);
        var selected=new[]{1,3,4};
        var action=groups.PadActions(selected,units,false,new[]{1})[0];
        Assert.True(action.CanAssign);Assert.True(action.CanRemove);
        Assert.True(groups.Remove(1,selected,units));
        CollectionAssert.AreEqual(new[]{2},groups.Members(1,units));
        CollectionAssert.AreEqual(new[]{1},groups.Members(2,units));
        Assert.False(groups.Remove(1,selected,units));
        Assert.True(groups.Remove(1,new[]{2},units));
        Assert.IsEmpty(groups.Members(1,units));
    }
    [Test] public void OtherSeatDoesNotShareRbOrGroupState()
    {var other=new OfflinePadGestures();other.Step(0,0,true,true,p);Step(10,32);Step(20,0);other.Step(30,32,true,true,p);Assert.IsEmpty(other.Step(40,0,true,true,p));CollectionAssert.AreEqual(new[]{"cycleGroup"},other.Step(40+p.rbDoubleTapMs,0,true,true,p));}
}
