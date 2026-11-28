using System;
namespace Spacewars.Simulation
{
    // Exact mesh queries transform into each articulated root's local frame; meshes/BVHs are shared once.
    internal readonly partial struct SentryCombatPose
    {
        static readonly CombatMesh RepairBody=CombatMesh.Decode(RepairTowerCombatData.modelRoot),RepairYaw=CombatMesh.Decode(RepairTowerCombatData.turretYaw),RepairPitch=CombatMesh.Decode(RepairTowerCombatData.weaponPitch);
        static readonly CombatMesh Body=CombatMesh.Decode(SentryCombatData.modelRoot),Yaw=CombatMesh.Decode(SentryCombatData.turretYaw),Pitch=CombatMesh.Decode(SentryCombatData.weaponPitch);
        static readonly CombatMesh GaussBody=CombatMesh.Decode(GaussCombatData.modelRoot),GaussYaw=CombatMesh.Decode(GaussCombatData.turretYaw),GaussPitch=CombatMesh.Decode(GaussCombatData.weaponPitch);
        // Explicit type initialization removes beforefieldinit: all nine mesh
        // initializers finish before readiness is published or any instance exists.
        static SentryCombatPose(){BuildingCombatGeometry.SentryPrepared=true;}
        readonly double recoil;readonly bool gauss;readonly bool repair;readonly double yawHeight,pitchHeight,pitchBack;
        readonly V at;readonly double scale,yaw,pitch,height;
        internal SentryCombatPose(NavPoint position,double ground,double scale,double heading,double elevation,double progress,bool repair=false,bool gauss=false,double recoil=0)
        {this.recoil=recoil;this.gauss=gauss;this.repair=repair;yawHeight=SentryTurretGeometry.YawHeight;pitchHeight=gauss?GaussTowerGeometry.PitchHeight:repair?RepairTowerGeometry.PitchHeight:SentryTurretGeometry.PitchHeight;pitchBack=repair?RepairTowerGeometry.PitchBack:0;at=new V(position.X,ground,position.Z);this.scale=scale;yaw=Math.PI/2-heading;pitch=elevation;height=BuildingCombatGeometry.ConstructionHeight(progress);}
        internal double Reach=>(Math.Max(Mesh(0).Reach,Math.Max(Mesh(1).Reach,Mesh(2).Reach))+pitchHeight+Math.Abs(pitchBack)+recoil)*scale;
        internal double HorizontalReach
        {
            get
            {
                double reach=Math.Max(Mesh(0).BlastReach,Math.Max(Mesh(1).BlastReach,Mesh(2).BlastReach));
                reach+=Math.Abs(yawHeight)+Math.Abs(pitchHeight-yawHeight)+Math.Abs(pitchBack)+Math.Abs(recoil);
                return reach*scale;
            }
        }
        internal bool OutsideBlastSquare(NavPoint center,double halfWidth)
        {
            double bound=halfWidth+HorizontalReach;
            return Math.Abs(center.X-at.X)>bound||Math.Abs(center.Z-at.Z)>bound;
        }
        static V TurnYaw(V v,double a){double c=Math.Cos(a),s=Math.Sin(a);return new V(c*v.X+s*v.Z,v.Y,-s*v.X+c*v.Z);}
        static V TurnPitch(V v,double a){double c=Math.Cos(a),s=Math.Sin(a);return new V(v.X,c*v.Y+s*v.Z,-s*v.Y+c*v.Z);}
        V Local(BallisticPoint point,int part)
        {
            var p=(new V(point.X,point.Y,point.Z)-at)/scale;p=new V(p.X,p.Y/height,p.Z);
            // The fixed footing follows the approved south-facing base orientation.
            if(part==0)return TurnYaw(p,-Math.PI);
            p-=new V(0,yawHeight,0);p=TurnYaw(p,-yaw);
            if(part==2){p-=new V(0,pitchHeight-yawHeight,pitchBack);p=TurnPitch(p,-pitch)+new V(0,0,recoil);}
            return p;
        }
        BallisticPoint World(V p,int part)
        {
            if(part==0)p=TurnYaw(p,Math.PI);
            else{if(part==2)p=TurnPitch(p-new V(0,0,recoil),pitch)+new V(0,pitchHeight-yawHeight,pitchBack);p=TurnYaw(p,yaw)+new V(0,yawHeight,0);}
            p=new V(p.X,p.Y*height,p.Z)*scale+at;return new BallisticPoint(p.X,p.Y,p.Z);
        }
        CombatMesh Mesh(int part)=>gauss?(part==0?GaussBody:part==1?GaussYaw:GaussPitch):repair?(part==0?RepairBody:part==1?RepairYaw:RepairPitch):(part==0?Body:part==1?Yaw:Pitch);
        internal bool Segment(BallisticPoint a,BallisticPoint b,double radius,out double fraction,out BallisticPoint contact)
        {
            fraction=double.PositiveInfinity;
            for(int i=0;i<3;i++)
            {
                if(height==1||radius==0)fraction=Math.Min(fraction,Mesh(i).Segment(Local(a,i),Local(b,i),radius/scale,0,0,1));
                else
                {
                    var localA=Local(a,i);
                    var localB=Local(b,i);
                    var worldA=new V(a.X,a.Y,a.Z);
                    var worldB=new V(b.X,b.Y,b.Z);
                    // Inverse construction scaling expands a sphere into an
                    // ellipsoid. Its longest radius bounds every local axis.
                    // The padding covers contact tolerance and transform rounding.
                    double padding=(1+Math.Sqrt(localA.Length2)+Math.Sqrt(localB.Length2))*1e-7;
                    double bound=radius/(scale*height)+padding;
                    foreach(var part in Mesh(i).Parts)
                        SweepConstruction(part.Tree,part,i,localA,localB,bound,worldA,worldB,radius,ref fraction);
                }
            }
            contact=double.IsPositiveInfinity(fraction)?b:new BallisticPoint(a.X+(b.X-a.X)*fraction,a.Y+(b.Y-a.Y)*fraction,a.Z+(b.Z-a.Z)*fraction);return !double.IsPositiveInfinity(fraction);
        }
        private void SweepConstruction(CombatNode node,CombatPart part,int root,V localA,V localB,double bound,
            V worldA,V worldB,double radius,ref double fraction)
        {
            if(!node.Segment(localA,localB,bound))return;
            if(node.Left!=null)
            {
                SweepConstruction(node.Left,part,root,localA,localB,bound,worldA,worldB,radius,ref fraction);
                SweepConstruction(node.Right,part,root,localA,localB,bound,worldA,worldB,radius,ref fraction);
                return;
            }
            for(int i=node.Start;i<node.Start+node.Count;i++)
            {
                var triangle=WorldTriangle(part.Triangles[part.Order[i]],root);
                fraction=Math.Min(fraction,triangle.Sweep(worldA,worldB,radius));
            }
        }
        CombatTriangle WorldTriangle(CombatTriangle t,int part)
        {
            var a=World(t.A,part);var b=World(t.B,part);var c=World(t.C,part);return new CombatTriangle(new V(a.X,a.Y,a.Z),new V(b.X,b.Y,b.Z),new V(c.X,c.Y,c.Z));
        }
        internal bool Overlaps(BallisticPoint p,double radius)
        {
            var at=new V(p.X,p.Y,p.Z);
            for(int i=0;i<3;i++)
            {
                if(height==1||radius==0){if(Mesh(i).Overlaps(Local(p,i),radius/scale,0,0,1))return true;}
                else
                {
                    var local=Local(p,i);
                    if(Mesh(i).Overlaps(local,0,0,0,1))return true;
                    // A world-space sphere fits inside this local sphere after inverse
                    // construction scaling. Keep the world-space test for all candidates.
                    double padding=(1+Math.Sqrt(at.Length2)+Math.Sqrt(this.at.Length2))*1e-7;
                    double bound=(Math.Abs(radius)+padding)/(scale*height);
                    foreach(var part in Mesh(i).Parts)
                    {
                        bool outside=part.Tree.Distance2(local)>bound*bound;
#if UNITY_INCLUDE_TESTS
                        if(BuildingCombatPose.DisableQueryBroadPhaseForTests)outside=false;
#endif
                        if(outside)continue;
                        foreach(var triangle in part.Triangles)
                            if((WorldTriangle(triangle,i).Closest(at)-at).Length2<=radius*radius)return true;
                    }
                }
            }
            return false;
        }
        internal BallisticPoint Closest(BallisticPoint p)
        {
            double best=double.PositiveInfinity;BallisticPoint result=p;
            if(height!=1)
            {
                var at=new V(p.X,p.Y,p.Z);
                for(int i=0;i<3;i++){if(Mesh(i).Overlaps(Local(p,i),0,0,0,1))return p;foreach(var part in Mesh(i).Parts)foreach(var triangle in part.Triangles){var q=WorldTriangle(triangle,i).Closest(at);double distance=(q-at).Length2;if(distance<best){best=distance;result=new BallisticPoint(q.X,q.Y,q.Z);}}}return result;
            }
            for(int i=0;i<3;i++){var q=World(Mesh(i).Closest(Local(p,i),0,0,1),i);double d=(q.X-p.X)*(q.X-p.X)+(q.Y-p.Y)*(q.Y-p.Y)+(q.Z-p.Z)*(q.Z-p.Z);if(d<best){best=d;result=q;}}
            return result;
        }
    }
}
