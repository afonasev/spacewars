using System;
using Spacewars.Simulation;
namespace Spacewars.Runtime
{
 internal sealed partial class PlayableDomain
 {
  internal void PrepareStartingCombatGeometry(Func<bool> stopping)
  {
   // The immutable collision meshes build triangle trees on first use. Prepare the models
   // present on this map during loading, before a salvo can charge that cost to one tick.
   foreach(var building in buildings.Values)
   {
    if(stopping())return;
    if(building.Phase!=ConstructionPhase.Pending)_=BuildingCombat(building).Reach;
   }
  }
  private PlayableProfile segmentReachProfile;
  private double[] segmentReachByModel;
  private bool UpgradedCombatModel(Building building)=>
   building.Kind==PlayableBuildingKind.Refinery?building.Upgrade?.Complete==true:
   building.Kind==PlayableBuildingKind.ScientificCenter&&(building.Upgrade?.Complete==true||CenterUpgraded(building.Id));

  private double BuildingSegmentReach(Building building)
  {
   if(segmentReachProfile!=profile)
   {
    segmentReachByModel=new double[2*Enum.GetValues(typeof(PlayableBuildingKind)).Length];
    segmentReachProfile=profile;
   }
   bool upgraded=UpgradedCombatModel(building);
   int slot=2*(int)building.Kind+(upgraded?1:0);
   double reach=segmentReachByModel[slot];
   if(reach==0)segmentReachByModel[slot]=reach=BuildingCombatGeometry.MaximumSegmentReach(profile,building.Kind,upgraded);
   return reach;
  }

  private bool BuildingSegment(Building building,in BuildingCombatSegment segment,out double fraction)
  {
   fraction=double.PositiveInfinity;
   if(segment.Outside(building.Position,BuildingSegmentReach(building)))return false;
   return BuildingCombat(building).Segment(segment,out fraction,out _);
  }
  private BuildingCombatPose BuildingCombat(Building b)
  {
   if(b.Kind==PlayableBuildingKind.RepairTower)return new BuildingCombatPose(new SentryCombatPose(b.Position,GroundHeight(b.Position)+BuildingCombatGeometry.ApronLift,profile.TurretModelScale,b.Healing?.Heading??Math.PI/2,b.Healing?.Pitch??0,b.Ready?1:b.Build/BuildingDuration(b),true));
   if(TerritoryRules.ArmedDefense(b.Kind))return new BuildingCombatPose(new SentryCombatPose(b.Position,GroundHeight(b.Position)+BuildingCombatGeometry.ApronLift,profile.TurretModelScale,b.Weapon?.Heading??Math.PI/2,b.Weapon?.Pitch??0,b.Ready?1:b.Build/BuildingDuration(b),gauss:b.Kind==PlayableBuildingKind.GaussTower,recoil:b.Kind==PlayableBuildingKind.GaussTower&&b.Ready&&b.Health>0&&b.Sale==null?GaussTowerGeometry.Recoil(profile,b.Gauss?.VisibleSeconds??0):0));
   double opening=0,platform=0;double heading=TerritoryRules.BuildingHeading;
   bool available=b.Ready&&b.Sale==null;
   if(b.Kind==PlayableBuildingKind.ExperimentalWorkshop)heading=b.Heading;
   if(b.Kind==PlayableBuildingKind.Factory&&available)
   {
    double u=Math.Min(1,b.LaunchTime/profile.FactoryGateSeconds);
    opening=b.LaunchPhase==FactoryReleaseRules.Opening?u:b.LaunchPhase==FactoryReleaseRules.Driving?1:b.LaunchPhase==FactoryReleaseRules.Closing?1-u:0;
    if(b.LaunchPhase>0)heading=b.Heading;
   }
   if(b.Kind==PlayableBuildingKind.Hangar)
   {
    double u=Math.Min(1,b.LaunchTime/profile.HawkRoofSeconds);
    opening=b.LaunchPhase==0?0:b.LaunchPhase==1?u:b.LaunchPhase==6?1-u:1;
    double v=Math.Min(1,b.LaunchTime/profile.HawkPlatformSeconds);
    platform=b.LaunchPhase==2?v:b.LaunchPhase==3||b.LaunchPhase==4?1:b.LaunchPhase==5?1-v:0;
   }
   return BuildingCombatGeometry.Pose(profile,b.Kind,UpgradedCombatModel(b),b.Position,GroundHeight(b.Position),heading,opening,platform,b.Ready?1:b.Build/BuildingDuration(b));
  }
 }
}
