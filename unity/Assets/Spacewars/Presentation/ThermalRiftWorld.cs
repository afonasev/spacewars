using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    public sealed partial class PlayableWorld
    {
        static readonly Color RiftSnow = new Color(.95f,.97f,.99f);
        static readonly Color RiftShade = new Color(.73f,.80f,.88f);
        static readonly Color RiftRock = new Color(.28f,.32f,.38f);
        const int FrostedMetal = 5;
        static readonly Color RiftGraphite = new Color(.26f,.28f,.30f);
        static readonly Color RiftCoupling = new Color(.50f,.53f,.55f);
        static readonly Color RiftSteel = new Color(.28f,.34f,.38f);

        static readonly Vector4 ThawedSoil=new Vector4(43.5f,-82,11,12);
        internal static bool OnThawedSoil(NavPoint p)
        {
            double x=(System.Math.Abs(p.X)-ThawedSoil.x)/ThawedSoil.z,z=(p.Z-ThawedSoil.y)/ThawedSoil.w;
            return x*x+z*z<=.84*.84;
        }
        void BindRiftSurface()
        {
            cityMaterial.SetTexture("_RoadMask",riftRoadMask);
            cityMaterial.SetVector("_PolarRoadWidths",new Vector4(RiftRoadHalfWidth,RiftRoadHalfWidth+RiftRoadShoulder,0,0));
            cityMaterial.SetVector("_ThawedSoil",ThawedSoil);
            foreach(string suffix in new[]{"","B","C"}){
                string variant=suffix==""?"":"-"+suffix.ToLowerInvariant();
                cityMaterial.SetTexture("_Earth"+suffix,Resources.Load<Texture2D>("Environment/NaturalFrontier/Earth"+variant));
            }
        }

        void CreateThermalRift(ThermalRiftMap map)
        {
            cityMaterial=new Material(Resources.Load<Shader>("ThermalRiftSurface")){name="Thermal Rift snow, stone and graphite"};
            cityMaterial.SetTexture("_FogMask",Fog.Texture);
            riftRoadMask=MakeRiftRoadMask(map);
            BindRiftSurface();
            cityMaterial.SetVector("_FogBounds",new Vector4((float)map.HalfExtent,(float)map.HalfExtent,0,0));
            cityMaterial.SetColor("_FogColor",new Color((float)profile.FogTintR,(float)profile.FogTintG,(float)profile.FogTintB));
            foreach(string suffix in new[]{"","B","C"})
            {
                string variant=suffix.Length==0?"":"-"+suffix.ToLowerInvariant();
                cityMaterial.SetTexture("_Stone"+suffix,Resources.Load<Texture2D>("Environment/NaturalFrontier/Rock"+variant));
            }
            var terrain=new CityMesh();
            terrain.FlatRect(new Vector3(0,-29,0),360,360,new Color(.27f,.42f,.54f),4);
            foreach(var land in map.Supports)
            {
                var surface=land.Id=="shoulder"
                    ? TerrainMesh.ErodedRock(land.Bounds,-28,land.Height,.85f,out _,subdivisions:1,flatCap:true)
                    : TerrainMesh.Prism(land.Bounds,-28,land.Height,land.HeightAt);
                terrain.Add(surface,
                    land.Id=="plateau"?RiftSnow:land.Id=="descent"?Color.Lerp(RiftSnow,RiftShade,.5f):RiftShade,0);
                if(land.Id=="descent")RiftDescentSnowbank(terrain,land);
            }
            RiftPassSlate(terrain,map);
            CreateRiftYards(map);
            RiftSnowShelf(terrain,map);
            EmitCityMesh(terrain,"Снежные полки и серпантин");
            foreach(var plates in map.SlateOutcrops) EmitCityDetail("Сланцевый уступ",lod=>RiftSlate(plates,lod));
            EmitCityDetail("Западный турбинный зал",lod=>RiftStation(lod,-1));
            EmitCityDetail("Восточный турбинный зал",lod=>RiftStation(lod,1));
            EmitCityDetail("Теплообменный корпус",RiftHall);
            EmitCityDetail("Тепловой сброс западного выхода",RiftWestVent);
        }

        // Fractured beds follow the exposed banks below the snow. The walkable supports own the outline.
        static void RiftPassSlate(CityMesh mesh,ThermalRiftMap map)
        {
            foreach(var land in map.Supports)
            {
                bool ramp=land.Id=="pass-ramp";
                bool yard=land.Id=="station";
                if(!ramp && !yard)continue;
                var outline=land.Bounds.Footprint.Vertices;
                for(int i=0;i<outline.Count;i++)
                {
                    var a=outline[i];
                    var b=outline[(i+1)%outline.Count];
                    if(ramp && a.X!=b.X)
                        SlateWall(mesh,land,a,b,(a.Z+b.Z)*.5>17?Vector3.forward:Vector3.back);
                    if(!yard)continue;
                    double x0=System.Math.Abs(a.X),x1=System.Math.Abs(b.X);
                    if(x0<25 || x1<25 || x0>ThermalRiftMap.PassMouth || x1>ThermalRiftMap.PassMouth)continue;
                    var towardRift=a.X<0?Vector3.right:Vector3.left;
                    if(a.X==b.X && x0==ThermalRiftMap.PassMouth)
                    {
                        // The pass is flush with the yard between its two shoulders.
                        double lo=System.Math.Min(a.Z,b.Z),hi=System.Math.Max(a.Z,b.Z);
                        SlateWall(mesh,land,new NavPoint(a.X,lo),new NavPoint(a.X,11),towardRift);
                        SlateWall(mesh,land,new NavPoint(a.X,23),new NavPoint(a.X,hi),towardRift);
                    }
                    else if(a.Z<=8 && b.Z<=8)
                        SlateWall(mesh,land,a,b,towardRift);
                }
            }
        }

        static void SlateWall(CityMesh mesh,MapSupport land,NavPoint a,NavPoint b,Vector3 bank)
        {
            var start=new Vector3((float)a.X,(float)land.HeightAt(a),(float)a.Z);
            var end=new Vector3((float)b.X,(float)land.HeightAt(b),(float)b.Z);
            var tangent=end-start;
            var normal=new Vector3(-tangent.z,0,tangent.x).normalized;
            if(Vector3.Dot(normal,bank)<0)normal=-normal;
            int steps=Mathf.Max(1,Mathf.CeilToInt(tangent.magnitude/.88f));
            float[] depths={.09f,1.05f,2.7f,4.0f,6.45f,8.35f,11.8f,15.2f,20.5f,28.5f};
            Vector3 Joint(Vector3 lip,int bed,bool nose)
            {
                float along=-Mathf.Abs(lip.x)+lip.z*.61f;
                float chip=Mathf.PerlinNoise(along*.39f+92,bed*3.48f+16);
                float fault=Mathf.Repeat(along*.21f+bed*.37f,1);
                float dip=bed==0?0:Mathf.Sin(along*.24f+bed*.61f)*.36f+(chip-.5f)*1.12f+fault*.32f;
                float relief=.05f+Mathf.Min(bed,4)*(.12f+.25f*chip);
                float overhang=Mathf.InverseLerp(.36f,.72f,chip)*Mathf.SmoothStep(.15f,1,fault);
                if(nose)relief+=.025f+overhang*(bed<=2?.48f:1.05f);
                return lip+normal*relief-Vector3.up*(depths[bed]+dip+(nose?.045f:0));
            }
            for(int i=0;i<steps;i++)
            {
                var p=Vector3.Lerp(start,end,(float)i/steps);
                var q=Vector3.Lerp(start,end,(float)(i+1)/steps);
                for(int bed=0;bed<depths.Length-1;bed++)
                {
                    float weather=Mathf.PerlinNoise((-Mathf.Abs(p.x)+p.z*.61f)*.15f+91,bed*5.16f+83);
                    var rimP=Joint(p,bed,true);var rimQ=Joint(q,bed,true);
                    var footP=Joint(p,bed+1,false);var footQ=Joint(q,bed+1,false);
                    var slate=Color.Lerp(new Color(.19f,.24f,.29f),new Color(.38f,.43f,.47f),weather);
                    var frost=Color.Lerp(slate,new Color(.63f,.69f,.72f),Mathf.InverseLerp(.39f,.66f,weather));
                    var faceNormal=Vector3.Cross(rimQ-rimP,footP-rimP).normalized;
                    if(Vector3.Dot(faceNormal,normal)<0)faceNormal=-faceNormal;
                    mesh.Quad(Joint(p,bed,false),Joint(q,bed,false),rimQ,rimP,Vector3.up,frost,-5);
                    mesh.Quad(rimP,rimQ,footQ,footP,faceNormal,slate,-5);
                }
            }
        }

        // A wedge of the lower terrace lies between the ramp and the lip of the gorge.
        // Feather the exposed ramp edge into that snow, ending at the station's footprint.
        static void RiftDescentSnowbank(CityMesh mesh,MapSupport land)
        {
            var outline=land.Bounds.Footprint.Vertices;
            for(int i=0;i<outline.Count;i++)
            {
                var a=outline[i];var b=outline[(i+1)%outline.Count];
                // Footprints wind counterclockwise in XZ. Only the inward bank faces the gorge.
                if(System.Math.Sign(a.X)*(b.Z-a.Z)>=0 ||
                    a.Z>ThermalRiftMap.ValleyEdge || b.Z>ThermalRiftMap.ValleyEdge)continue;
                Vector3 Crest(NavPoint p)=>new Vector3((float)p.X,(float)land.HeightAt(p),(float)p.Z);
                Vector3 Toe(Vector3 p)
                {
                    float reach=Mathf.Min(p.y*1.6f,Mathf.Abs(p.x)-(float)ThermalRiftMap.PassMouth);
                    return new Vector3(p.x-Mathf.Sign(p.x)*reach,0,p.z);
                }
                var start=Crest(a);var end=Crest(b);
                var snow=Color.Lerp(RiftSnow,RiftShade,.5f);
                int spans=Mathf.CeilToInt(Mathf.Abs(end.z-start.z));
                for(int j=0;j<spans;j++)
                {
                    var p=Vector3.Lerp(start,end,(float)j/spans);
                    var q=Vector3.Lerp(start,end,(float)(j+1)/spans);
                    mesh.Quad(p,q,Toe(q),Toe(p),Vector3.up,snow,0);
                }
            }
        }

        // Extend the lip over the void so open snow and staggered shelves break the outer silhouette.
        static void RiftSnowShelf(CityMesh mesh,ThermalRiftMap map)
        {
            var corners=new[]{new Vector2(-28,100),new Vector2(-100,100),new Vector2(-100,-100),
                new Vector2(100,-100),new Vector2(100,100),new Vector2(28,100)};
            Vector3 lastInner=default,lastLip=default,lastBottom=default;
            for(int edge=1;edge<corners.Length;edge++)
            {
                var a=corners[edge-1];var b=corners[edge];var along=(b-a).normalized;
                var outward=new Vector2(along.y,-along.x);
                int spans=Mathf.CeilToInt(Vector2.Distance(a,b)/4);
                for(int i=edge==1?0:1;i<=spans;i++)
                {
                    var q=Vector2.Lerp(a,b,(float)i/spans);
                    var normal=outward;
                    if(i==spans && edge+1<corners.Length)
                    {
                        var next=(corners[edge+1]-b).normalized;
                        normal+=new Vector2(next.y,-next.x);
                    }
                    float wave=Mathf.PerlinNoise(q.x*.072f+15,q.y*.068f+13);
                    float reach=2+6*wave+1.6f*Mathf.Sin(q.x*.21f+q.y*.18f);
                    if(edge==1)reach*=Mathf.Min(1,Vector2.Distance(q,a)/8);
                    if(edge==corners.Length-1)reach*=Mathf.Min(1,Vector2.Distance(q,b)/8);
                    var inside=q-normal*.05f;
                    var support=map.SupportAt(new NavPoint(inside.x,inside.y));
                    float y=support==null?(float)ThermalRiftMap.Summit:(float)support.HeightAt(new NavPoint(inside.x,inside.y));
                    var inner=new Vector3(q.x,y,q.y);
                    var lip=inner+new Vector3(normal.x*reach,-.14f,normal.y*reach);
                    var bottom=lip+new Vector3(-normal.x,-29-y,-normal.y);
                    if(edge>1||i>0)
                    {
                        mesh.Quad(lastInner,inner,lip,lastLip,Vector3.up,RiftSnow,0);
                        var wallNormal=Vector3.Cross(Vector3.up,lip-lastLip).normalized;
                        mesh.Quad(lastLip,lip,bottom,lastBottom,wallNormal,RiftShade,0);
                    }
                    lastInner=inner;lastLip=lip;lastBottom=bottom;
                }
            }
        }

        static CityMesh RiftSlate(System.Collections.Generic.IReadOnlyList<NavObstacle> plates,int lod)
        {
            var mesh=new CityMesh();
            var shale=new Color(.32f,.36f,.39f);
            var cleft=new Color(.23f,.31f,.34f);
            var shelf=new Color(.56f,.59f,.61f);
            float crest=0;
            foreach(var plate in plates)crest=Mathf.Max(crest,(float)(plate.Top-plate.Bottom));
            foreach(var plate in plates)
            {
                var outline=plate.Footprint.Vertices;
                Vector3 centre=Vector3.zero;
                foreach(var p in outline)centre+=new Vector3((float)p.X,0,(float)p.Z);
                centre/=outline.Count;
                float height=(float)(plate.Top-plate.Bottom);
                var foot=new Vector3[outline.Count];
                var lip=new Vector3[outline.Count];
                var bed=new Vector3[outline.Count];
                var crown=new Vector3[outline.Count];
                var snow=new Vector3[outline.Count];
                float dip=Mathf.Sin(centre.x+centre.z)*.045f;
                for(int i=0;i<outline.Count;i++)
                {
                    var p=outline[i];
                    var radial=new Vector3((float)p.X-centre.x,0,(float)p.Z-centre.z);
                    float chip=Mathf.PerlinNoise((float)p.X*.46f+112,(float)p.Z*.46f+209);
                    foot[i]=centre+radial+Vector3.up*(float)plate.Bottom;
                    // The upper bedding plane is continuous across the joint faces.
                    // Expose the lower shelf on one flank, tapering it to a hairline on the other.
                    float exposure=Mathf.Clamp01(.4f+.14f*radial.x+.10f*radial.z+chip*.35f);
                    lip[i]=foot[i]-radial*.018f+Vector3.up*(height*(.26f+.17f*chip));
                    bed[i]=lip[i]-radial*(.015f+exposure*.23f)+Vector3.up*(height*.034f);
                    crown[i]=centre+radial*.91f+Vector3.up*((float)plate.Top-height*.09f+
                        Mathf.Clamp(radial.x*dip-radial.z*.025f,-height*.1f,height*.09f));
                    snow[i]=crown[i]-radial*.062f+Vector3.up*(height*(.035f+.06f*chip));
                }
                for(int i=0;i<outline.Count;i++)
                {
                    int next=(i+1)%outline.Count;
                    void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color tint)
                    {
                        var normal=Vector3.Cross(d-a,b-a).normalized;
                        mesh.Quad(a,b,c,d,normal,tint,-2);
                    }
                    if(lod<2)
                    {
                        Face(foot[i],foot[next],lip[next],lip[i],cleft);
                        Face(lip[i],lip[next],bed[next],bed[i],shelf);
                    }
                    else Face(foot[i],foot[next],bed[next],bed[i],cleft);
                    if(lod==0)
                    {
                        var mid=Vector3.Lerp(bed[i],crown[i],.51f);
                        var end=Vector3.Lerp(bed[next],crown[next],.51f);
                        Face(bed[i],bed[next],end,mid,new Color(.38f,.46f,.47f));
                        Face(mid,end,crown[next],crown[i],shale);
                    }
                    else Face(bed[i],bed[next],crown[next],crown[i],shale);
                    var rim=Color.Lerp(shelf,RiftShade,Mathf.PerlinNoise(crown[i].x*.19f+97,crown[i].z*.23f+211));
                    Face(crown[i],crown[next],snow[next],snow[i],rim);
                }
                // Wind leaves exposed stone on low shelves beside the snowy upper blocks.
                int capRole=height<crest*.68f?-3:-1;
                var indices=plate.Footprint.Triangles;
                for(int t=0;t<indices.Count;t+=3)
                {
                    var a=snow[indices[t]];var b=snow[indices[t+1]];var c=snow[indices[t+2]];
                    mesh.Triangle(a,b,c,Vector3.Cross(c-a,b-a).normalized,RiftSnow,capRole);
                }
            }
            return mesh;
        }

        // Cylinders share a single batch per LOD. Radial tessellation falls with projected size.
        static void RiftTube(CityMesh mesh,Vector3 a,Vector3 b,float radius,Color color,int facets)
        {
            var axis=(b-a).normalized;
            var u=Vector3.Cross(axis,Mathf.Abs(axis.y)>.9f?Vector3.right:Vector3.up).normalized;
            var v=Vector3.Cross(axis,u);
            Vector3 Edge(int i)
            {
                float t=2*Mathf.PI*i/facets;
                return radius*(u*Mathf.Cos(t)+v*Mathf.Sin(t));
            }
            for(int i=0;i<facets;i++)
            {
                var p=Edge(i);var q=Edge(i+1);
                mesh.CurvedQuad(a+p,a+q,b+q,b+p,p.normalized,q.normalized,color,FrostedMetal);
                mesh.Triangle(a,a+p,a+q,-axis,color,FrostedMetal);
                mesh.Triangle(b,b+p,b+q,axis,color,FrostedMetal);
            }
        }

        static CityMesh RiftWestVent(int lod)
        {
            var mesh=new CityMesh();
            int sides=lod==0 ? 14 : lod==1 ? 10 : 6;
            var iron=new Color(.18f,.20f,.22f);
            // The south face of the western throat recedes towards the mouth.
            // Brackets embed in that face. Both lines run below its snowy lip.
            for(int line=0;line<2;line++)
            {
                float y=-3.5f+.85f*line;
                var route=new[]{new Vector3(-34,y+.8f,10.8f),new Vector3(-33.2f,y,10.15f),
                    new Vector3(-31.8f,y,10.15f),new Vector3(-26,y,11.75f),
                    new Vector3(-24.4f,y,11.75f),new Vector3(-23.8f,y+.6f,11.75f),
                    new Vector3(-23.8f,y+.82f,12.25f)};
                for(int k=1;k<route.Length;k++)
                {
                    if(Vector3.Distance(route[k-1],route[k])>.05f)
                        RiftTube(mesh,route[k-1],route[k],.29f,RiftGraphite,sides);
                }
                for(int k=0;k<3;k++)
                {
                    var p=Vector3.Lerp(route[2],route[3],.16f+.33f*k);
                    var dir=(route[3]-route[2]).normalized;
                    RiftTube(mesh,p-dir*.085f,p+dir*.085f,.34f,RiftCoupling,sides);
                    if(line==0)mesh.Box(p+new Vector3(0,.35f,.48f),new Vector3(.20f,1.42f,1.05f),iron,2);
                }
            }
            mesh.Box(new Vector3(-24.2f,-2.65f,12.58f),new Vector3(3.1f,2.1f,1.36f),RiftGraphite,FrostedMetal);
            mesh.Box(new Vector3(-23.47f,-2.61f,11.87f),new Vector3(1.05f,1.37f,.12f),iron,1);
            for(int slat=0;slat<4;slat++)
                mesh.Box(new Vector3(-23.47f,-3.10f+slat*.30f,11.77f),new Vector3(.94f,.095f,.20f),RiftCoupling,2);
            mesh.Box(new Vector3(-23.66f,-3.50f,12.12f),new Vector3(.74f,.12f,.72f),iron,2);
            // Horizontal seams break up the panel face below the snowline.
            if(lod<2)
            {
                foreach(float x in new[]{-25.62f,-22.78f})
                    mesh.Box(new Vector3(x,-2.62f,11.86f),new Vector3(.10f,1.82f,.12f),iron,2);
                mesh.Box(new Vector3(-24.2f,-1.69f,12.32f),new Vector3(3.21f,.14f,1.28f),RiftGraphite,FrostedMetal);
            }
            return mesh;
        }

        static void RiftServiceBay(CityMesh mesh,int lod,Vector3 wallCenter,Vector3 along)
        {
            var outward=Vector3.Cross(Vector3.up,along);
            var dark=new Color(.13f,.16f,.18f);
            var door=new Color(.32f,.36f,.38f);
            var ochre=new Color(.69f,.49f,.25f);
            Vector3 Point(float x,float y,float depth)=>wallCenter+along*x+Vector3.up*y+outward*depth;

            // Flush door panels and seams only need a front face.
            void Face(float x,float y,float width,float height,float depth,Color color)
            {
                var origin=Point(x-width*.5f,y,depth);
                var right=along*width;
                var up=Vector3.up*height;
                mesh.Quad(origin,origin+right,origin+right+up,origin+up,outward,color,1);
            }
            // The rear is embedded in the wall. Retain the exposed end faces at oblique camera angles.
            void Housing(float x,float y,float width,float height,float depth,Color color,Color top,bool underside=false)
            {
                float left=x-width*.5f,right=x+width*.5f;
                var a=Point(left,y,0);var b=Point(right,y,0);
                var c=Point(right,y,depth);var d=Point(left,y,depth);
                var up=Vector3.up*height;
                mesh.Quad(d,c,c+up,d+up,outward,color,1);
                mesh.Quad(a,d,d+up,a+up,-along,color,1);
                mesh.Quad(c,b,b+up,c+up,along,color,1);
                mesh.Quad(a+up,b+up,c+up,d+up,Vector3.up,top,1);
                if(underside)mesh.Quad(a,b,c,d,Vector3.down,color,1);
            }

            // The two leaves expose a dark centre joint at every distance.
            Face(0,.015f,5.40f,2.81f,.15f,dark);
            foreach(float side in new[]{-1f,1f})
            {
                Face(side*1.25f,.10f,2.44f,2.52f,.25f,door);
                Housing(side*2.67f,.02f,.19f,2.76f,.37f,RiftSteel,RiftSteel);
                Housing(side*2.67f,.02f,.31f,1.08f,.65f,ochre,ochre);
            }
            if(lod<2)
            {
                int joints=lod==0?3:2;
                for(int j=0;j<joints;j++)Face(0,.79f+j*(lod==0?.52f:.89f),4.94f,.065f,.26f,dark);
            }
            Housing(0,2.85f,5.67f,.19f,.89f,RiftSteel,RiftSnow,lod==0);
            Face(0,2.86f,1.38f,.105f,.90f,new Color(.87f,.54f,.22f));
        }

        static CityMesh RiftHall(int lod)
        {
            var mesh=new CityMesh();
            float depth=(float)ThermalRiftMap.HallHalfDepth;
            var eaves=Vector3.up*(float)ThermalRiftMap.HallEaves;
            var crown=eaves+Vector3.up*(float)ThermalRiftMap.HallRoofRise;
            var edge=Vector3.forward*depth;
            var spine=ThermalRiftMap.HallSpine;
            for(int i=1;i<spine.Count;i++)
            {
                var a=new Vector3((float)spine[i-1].X,0,(float)spine[i-1].Z);
                var b=new Vector3((float)spine[i].X,0,(float)spine[i].Z);
                var wallNormal=Vector3.Cross(b-a,Vector3.up).normalized;
                foreach(int side in new[]{-1,1})
                {
                    var offset=edge*side;
                    mesh.Quad(a+offset,b+offset,b+offset+eaves,a+offset+eaves,wallNormal*side,RiftGraphite,1);
                    mesh.Quad(a+offset+eaves,b+offset+eaves,b+crown,a+crown,
                        Vector3.up,RiftSnow,0);
                    if(lod<2)
                    {
                        var face=offset+wallNormal*(side*.045f);
                        var sill=face+eaves-Vector3.up*.25f;
                        mesh.Quad(a+sill,b+sill,b+sill+Vector3.up*.16f,a+sill+Vector3.up*.16f,
                            wallNormal*side,RiftSteel,FrostedMetal);
                        var seamWidth=(b-a).normalized*.048f;
                        for(int panel=0;panel<3;panel++)
                        {
                            var seam=Vector3.Lerp(a,b,panel/3f)+face;
                            mesh.Quad(seam-seamWidth,seam+seamWidth,seam+seamWidth+eaves,seam-seamWidth+eaves,
                                wallNormal*side,RiftSteel,1);
                        }
                    }
                }
                if(i==1 || i==spine.Count-1)
                {
                    RiftServiceBay(mesh,lod,(a+b)*.5f-edge,(b-a).normalized);
                    var end=i==1?a:b;
                    var normal=i==1?Vector3.left:Vector3.right;
                    mesh.Quad(end-edge,end+edge,end+edge+eaves,end-edge+eaves,normal,RiftGraphite,1);
                    mesh.Triangle(end-edge+eaves,end+edge+eaves,end+crown,normal,RiftSnow,0);
                }
                if(lod==0)
                {
                    var vent=(a+b)*.5f+eaves;
                    mesh.Box(vent+Vector3.up*.8f,new Vector3(3,.8f,2),RiftGraphite,FrostedMetal);
                    mesh.Box(vent+new Vector3(0,1.21f,0),new Vector3(2.4f,.08f,1.58f),RiftGraphite,1);
                    for(int slat=-2;slat<=2;slat++)
                        mesh.Box(vent+new Vector3(slat*.43f,1.27f,0),new Vector3(.13f,.10f,1.42f),RiftSteel,2);
                }
            }
            return mesh;
        }

        static void RiftEastCollector(CityMesh mesh,int lod)
        {
            int sides=lod==0?12:lod==1?8:6;
            int bendSteps=lod==0?4:lod==1?2:1;
            const float radius=.41f, turn=.70f, drop=.55f;
            for(int pipe=0;pipe<2;pipe++)
            {
                float x=46.5f+pipe*1.55f, y=2.2f-pipe*.12f;
                float z=-81.5f+pipe*2.15f, end=-85.2f-pipe*.8f;
                Vector3[] previous=null;
                Vector3 previousCenter=default;
                // Shared section rims keep both elbows closed. The ends sit inside the housing and base.
                void Section(Vector3 center,Vector3 side,Vector3 top)
                {
                    var rim=new Vector3[sides];
                    for(int i=0;i<sides;i++)
                    {
                        float angle=i*(2*Mathf.PI/sides);
                        rim[i]=center+radius*(side*Mathf.Cos(angle)+top*Mathf.Sin(angle));
                    }
                    if(previous!=null)
                        for(int i=0;i<sides;i++)
                        {
                            int next=(i+1)%sides;
                            Vector3 n=(previous[i]-previousCenter+rim[i]-center).normalized;
                            Vector3 nNext=(previous[next]-previousCenter+rim[next]-center).normalized;
                            mesh.CurvedQuad(previous[i],previous[next],rim[next],rim[i],n,nNext,RiftGraphite,FrostedMetal);
                        }
                    previous=rim;
                    previousCenter=center;
                }

                Section(new Vector3(43.1f,y,z),Vector3.forward,Vector3.up);
                for(int step=0;step<=bendSteps;step++)
                {
                    float angle=step*Mathf.PI/(2*bendSteps);
                    var radial=new Vector3(Mathf.Sin(angle),0,Mathf.Cos(angle));
                    Section(new Vector3(x-turn,y,z-turn)+turn*radial,radial,Vector3.up);
                }
                for(int step=0;step<=bendSteps;step++)
                {
                    float angle=step*Mathf.PI/(2*bendSteps);
                    var radial=new Vector3(0,Mathf.Cos(angle),-Mathf.Sin(angle));
                    Section(new Vector3(x,y-drop,end+drop)+drop*radial,Vector3.right,radial);
                }
                Section(new Vector3(x,.48f,end),Vector3.right,Vector3.back);
                mesh.Box(new Vector3(x,.51f,end),new Vector3(1.30f,.22f,1.36f),RiftSteel,1);
                if(lod==2)continue;
                float midZ=(z+end)*.5f;
                mesh.Box(new Vector3(x,(y+.4f)*.5f,midZ),new Vector3(.26f,y-.4f,.33f),RiftSteel,1);
                var inlet=new Vector3(44.6f,y,z);
                RiftTube(mesh,inlet,inlet+Vector3.right*.16f,.49f,RiftCoupling,sides);
                for(int collar=0;collar<2;collar++)
                {
                    float along=Mathf.Lerp(z-turn,end+drop,.22f+collar*.5f);
                    var start=new Vector3(x,y,along);
                    RiftTube(mesh,start,start+Vector3.back*.17f,.49f,RiftCoupling,sides);
                }
            }
        }

        static CityMesh RiftStation(int lod,int side)
        {
            var mesh=new CityMesh();
            int facets=lod==0?20:lod==1?12:6;
            float inner=(float)ThermalRiftMap.StationInnerX;
            float width=(float)ThermalRiftMap.StationWidth;
            mesh.Box(new Vector3(side*(inner+width*.5f),.2f,(float)ThermalRiftMap.StationZ),
                new Vector3(width,.4f,(float)ThermalRiftMap.StationDepth),RiftSteel,1);
            float x=side*(inner+4);
            mesh.Box(new Vector3(x,1.35f,-83),new Vector3(6,2.4f,9),RiftGraphite,FrostedMetal);
            RiftTube(mesh,new Vector3(x,2.45f,-87),new Vector3(x,2.45f,-79),2.95f,RiftGraphite,facets);
            if(lod<2)
            {
                var facade=new Vector3(x,1.97f,-87.56f);
                mesh.Box(facade,new Vector3(5.72f,3.04f,.16f),RiftGraphite,1);
                for(int bay=-1;bay<=1;bay++)
                {
                    var panel=facade+new Vector3(bay*1.79f,0,-.10f);
                    mesh.Box(panel,new Vector3(1.66f,2.77f,.10f),RiftSteel,2);
                    mesh.Box(panel+new Vector3(0,.15f,-.062f),new Vector3(1.49f,2.10f,.05f),RiftGraphite,1);
                }
            }
            // Expansion rings stand proud of the graphite jacket.
            for(int i=0;i<(lod==2?2:5);i++)
            {
                float z=-86+i*(lod==2?6:1.55f);
                RiftTube(mesh,new Vector3(x,2.45f,z),new Vector3(x,2.45f,z+.14f),3.01f,RiftCoupling,facets);
            }
            RiftTube(mesh,new Vector3(x,1.65f,-79),new Vector3(x,1.65f,-76),.67f,RiftSteel,facets);
            RiftTube(mesh,new Vector3(x,.3f,-76),new Vector3(x,2.1f,-76),.9f,RiftGraphite,facets);
            if(side<0)
            {
                float annex=-(inner+10);
                mesh.Box(new Vector3(annex,1.75f,-82),new Vector3(4,3.5f,8),RiftGraphite,FrostedMetal);
                mesh.Box(new Vector3(annex,3.55f,-82),new Vector3(4.3f,.28f,8.3f),RiftSnow,0);
                mesh.Box(new Vector3(annex,2.1f,-77.92f),new Vector3(2.8f,.55f,.15f),RiftSteel,2);
            }
            else RiftEastCollector(mesh,lod);
            return mesh;
        }
    }
}
