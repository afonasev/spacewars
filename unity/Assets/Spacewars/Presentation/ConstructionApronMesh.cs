using System.Collections.Generic;
using Spacewars.Simulation;
using UnityEngine;

namespace Spacewars.Presentation
{
    // Normalized seams, stencils and service-panel layout are authored visual geometry.
    // Designer-controlled dimensions/brightness live in the Environment Art profile.
    public static class ConstructionApronMesh
    {
        // Ground finishes have an ordered depth band beneath the lowest supported deck.
        internal const float MinimumDeckHeight = .02f;
        internal const float YardSlab = MinimumDeckHeight * .60f;
        internal const float YardJoint = MinimumDeckHeight * .72f;
        internal const float YardPaint = MinimumDeckHeight * .82f;
        internal const float YardInset = MinimumDeckHeight * .92f;

        // The authored technical pad is 1.41 m wide before scale and apron margin.
        public static Vector2 DefenseSupportHalf(PlayableProfile profile,EnvironmentArtProfile art)
            =>Vector2.one*(.705f*(float)profile.TurretModelScale+art.apronMargin);

        private static Vector2[] Outline(PlayableBuildingKind kind,float x,float z,float cut)
        {
            if(kind==PlayableBuildingKind.Mine||kind==PlayableBuildingKind.Headquarters){
                int count=kind==PlayableBuildingKind.Mine?32:6;
                var points=new Vector2[count];
                float width=count==6?1/Mathf.Cos(Mathf.PI/6):1;
                for(int i=0;i<count;i++){
                    float a=2*Mathf.PI*i/count;
                    points[i]=new Vector2(-x*width*Mathf.Sin(a),z*Mathf.Cos(a));
                }
                return points;
            }
            return new[]{new Vector2(-x+cut,-z),new Vector2(x-cut,-z),new Vector2(x,-z+cut),new Vector2(x,z-cut),new Vector2(x-cut,z),new Vector2(-x+cut,z),new Vector2(-x,z-cut),new Vector2(-x,-z+cut)};
        }

        public static List<Vector3> CapturePolygon(Vector2 half,EnvironmentArtProfile art,float progress,PlayableBuildingKind kind=PlayableBuildingKind.Factory)
        {
            var result=new List<Vector3>();progress=Mathf.Clamp01(progress);if(progress<=0)return result;
            float w=Mathf.Min(art.apronMarkWidth,Mathf.Min(half.x,half.y)*.09f),trim=w*1.7f;
            float x=half.x-trim,z=half.y-trim,cut=Mathf.Min(trim,Mathf.Min(half.x,half.y)*.15f);
            var corners=Outline(kind,x,z,cut);
            var contour=System.Array.ConvertAll(corners,p=>new Vector3(p.x,0,p.y));
            float front=Mathf.Lerp(-z,z,progress);
            var from=contour[contour.Length-1];
            foreach(var to in contour)
            {
                bool fromInside=from.z<=front,toInside=to.z<=front;
                if(fromInside!=toInside)result.Add(Vector3.Lerp(from,to,(front-from.z)/(to.z-from.z)));
                if(toInside)result.Add(to);
                from=to;
            }
            return result;
        }

        internal static Mesh Footprint(Vector2 half,bool defense)
        {
            var vertices=new List<Vector3>();var indices=new List<int>();
            void Strip(Vector2 a,Vector2 b,Vector2 c,Vector2 d){
                int start=vertices.Count;
                foreach(var q in new[]{a,b,c,d})vertices.Add(new Vector3(q.x,0,q.y));
                indices.AddRange(new[]{start,start+2,start+1,start,start+3,start+2});
            }
            float x=half.x,z=half.y,w=Mathf.Min(x,z)*.12f;
            var outer=Outline(PlayableBuildingKind.Factory,x,z,w);
            var inner=Outline(PlayableBuildingKind.Factory,x-w,z-w,w);
            for(int i=0;i<outer.Length;i++){
                int j=(i+1)%outer.Length;
                Strip(outer[i],outer[j],inner[j],inner[i]);
            }
            if(defense){
                for(int i=0;i<24;i++){
                    float a=i*Mathf.PI/12,b=(i+1)*Mathf.PI/12;
                    Vector2 At(float t,float radius)=>new Vector2(Mathf.Cos(t)*x,Mathf.Sin(t)*z)*radius;
                    Strip(At(a,.48f),At(a,.62f),At(b,.62f),At(b,.48f));
                }
            }else foreach(int sign in new[]{-1,1}){
                float at=sign*.62f*x;
                Strip(new Vector2(at-w/2,-z*.70f),new Vector2(at+w/2,-z*.70f),new Vector2(at+w/2,z*.70f),new Vector2(at-w/2,z*.70f));
            }
            var mesh=new Mesh{name="Future slot outline"};mesh.SetVertices(vertices);mesh.SetTriangles(indices,0);mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
        }

        internal const float MineCurbHeight=.21f;

        public static Mesh Build(Vector2 half,EnvironmentArtProfile art,bool mineOpening=false,PlayableBuildingKind kind=PlayableBuildingKind.Factory)
        {
            var vertices=new List<Vector3>();var colors=new List<Color>();var uv=new List<Vector2>();var triangles=new List<int>();
            float h=art.apronHeight,x=half.x,z=half.y,w=Mathf.Min(art.apronMarkWidth,Mathf.Min(x,z)*.09f);
            var metal=new Color(.19f,.23f,.25f,1);var seam=new Color(.34f,.36f,.35f,1);
            var white=new Color(.62f,.64f,.61f,1);var yellow=new Color(.70f,.48f,.14f,1);
            void Polygon(Vector2[] points,float y,Color color)
            {
                int offset=vertices.Count;
                foreach(var p in points){vertices.Add(new Vector3(p.x,y,p.y));colors.Add(color);uv.Add(p/art.concreteTile);}
                for(int i=1;i<points.Length-1;i++){triangles.Add(offset);triangles.Add(offset+i+1);triangles.Add(offset+i);}
            }
            Vector2[] Chamfer(float a,float b,float cut)=>new[]{new Vector2(-a+cut,-b),new Vector2(a-cut,-b),new Vector2(a,-b+cut),new Vector2(a,b-cut),new Vector2(a-cut,b),new Vector2(-a+cut,b),new Vector2(-a,b-cut),new Vector2(-a,-b+cut)};
            void Rect(float a,float b,float c,float d,float y,Color color)=>Polygon(new[]{new Vector2(a,b),new Vector2(c,b),new Vector2(c,d),new Vector2(a,d)},y,color);
            float trim=w*1.7f,cut=Mathf.Min(w*1.7f,Mathf.Min(x,z)*.15f);
            if(mineOpening){
                // The lower bed sits above the permanent yard. Its sloped lining
                // and raised curb belong to the empty-site mesh, hidden on build.
                var lip=Chamfer(x,z,cut);
                var mouth=Chamfer(x*.76f,z*.72f,cut);
                var bed=Chamfer(x*.56f,z*.49f,cut*.7f);
                float top=h+MineCurbHeight;
                Polygon(bed,h+.003f,new Color(.09f,.085f,.08f,1));
                void Band(Vector2[] outer,float high,Vector2[] inner,float low,Color tint){
                    for(int i=0;i<outer.Length;i++){
                        int next=(i+1)%outer.Length;
                        int offset=vertices.Count;
                        foreach(var v in new[]{outer[i],outer[next],inner[next],inner[i]})uv.Add(v/art.concreteTile);
                        vertices.Add(new Vector3(outer[i].x,high,outer[i].y));
                        vertices.Add(new Vector3(outer[next].x,high,outer[next].y));
                        vertices.Add(new Vector3(inner[next].x,low,inner[next].y));
                        vertices.Add(new Vector3(inner[i].x,low,inner[i].y));
                        for(int k=0;k<4;k++)colors.Add(tint);
                        triangles.AddRange(new[]{offset,offset+2,offset+1,offset,offset+3,offset+2});
                    }
                }
                Band(Chamfer(x+.05f,z+.05f,cut),h,lip,top,metal);
                Band(lip,top,mouth,top,new Color(.52f,.48f,.40f,1));
                Band(mouth,top,bed,h+.004f,new Color(.25f,.235f,.21f,1));
                for(int i=-1;i<=1;i++)
                    Rect(-x*.49f,i*z*.22f-.04f,x*.49f,i*z*.22f+.04f,h+.009f,metal);
                for(int side=-1;side<=1;side+=2){
                    float rail=side*x*.85f;
                    Rect(rail-.08f,-z*.66f,rail+.08f,z*.77f,top+.004f,white);
                }
                var opening=new Mesh{name="Lunar loading shaft"};
                opening.SetVertices(vertices);opening.SetColors(colors);opening.SetUVs(0,uv);
                opening.SetTriangles(triangles,0);opening.RecalculateNormals();opening.RecalculateBounds();
                return opening;
            }
            // Raised hardware is part of the vacant deck. Its outline remains legible at normal zoom.
            void Plate(Vector2[] points,float bottom,float top,Color cap)
            {
                Polygon(points,top,cap);
                for(int i=0;i<points.Length;i++){
                    var a=points[i];var b=points[(i+1)%points.Length];int start=vertices.Count;
                    foreach(var v in new[]{new Vector3(a.x,bottom,a.y),new Vector3(b.x,bottom,b.y),new Vector3(b.x,top,b.y),new Vector3(a.x,top,a.y)}){
                        vertices.Add(v);colors.Add(metal);uv.Add(Vector2.zero);
                    }
                    triangles.AddRange(new[]{start,start+2,start+1,start,start+3,start+2});
                }
            }
            Plate(Outline(kind,x,z,cut),0,h,new Color(.045f,.060f,.071f,1));
            Polygon(Outline(kind,x-w,z-w,cut),h+.001f,white);
            float value=art.apronConcreteValue*.68f;
            Polygon(Outline(kind,x-trim,z-trim,cut),h+.002f,new Color(value,value,value,0));
            float hardwareTop=h+w*.35f;
            void Block(float cx,float cz,float hw,float hz,Color tint){
                var corners=Chamfer(hw,hz,Mathf.Min(hw,hz)*.35f);
                for(int i=0;i<corners.Length;i++)corners[i]+=new Vector2(cx,cz);
                Plate(corners,h+.003f,hardwareTop,tint);
            }
            void Arc(float inner,float outer,float start,float end,Color tint){
                for(int i=0;i<12;i++){
                    float a=Mathf.Lerp(start,end,i/12f),b=Mathf.Lerp(start,end,(i+1)/12f);
                    Vector2 P(float r,float angle)=>new Vector2(x*r*Mathf.Cos(angle),z*r*Mathf.Sin(angle));
                    Plate(new[]{P(inner,a),P(outer,a),P(outer,b),P(inner,b)},h+.003f,hardwareTop,tint);
                }
            }
            switch(kind){
                case PlayableBuildingKind.Headquarters:
                    foreach(int i in new[]{-1,1})foreach(int j in new[]{-1,1}){
                        Block(i*x*.71f,j*z*.48f,x*.16f,z*.105f,metal);
                        Rect((i*.71f-.07f)*x,(j*.48f-.035f)*z,(i*.71f+.07f)*x,(j*.48f+.035f)*z,hardwareTop+.002f,yellow);
                    }break;
                case PlayableBuildingKind.Mine:
                    Arc(.64f,.77f,0,2*Mathf.PI,yellow);
                    for(int i=0;i<6;i++)Arc(.09f,.59f,i*Mathf.PI/3+.025f,(i+1)*Mathf.PI/3-.025f,seam);
                    break;
                case PlayableBuildingKind.Outpost:
                    for(int i=0;i<2;i++)Arc(.63f,.82f,i*Mathf.PI+.2f,(i+1)*Mathf.PI-.2f,metal);
                    break;
                case PlayableBuildingKind.SentryTurret:
                    for(int i=0;i<4;i++)Arc(.48f,.68f,i*Mathf.PI/2+.10f,(i+1)*Mathf.PI/2-.10f,metal);
                    break;
                default:
                    foreach(int side in new[]{-1,1}){
                        Block(side*x*.70f,0,x*.07f,z*.72f,metal);
                        Rect((side*.7f-.02f)*x,-z*.6f,(side*.7f+.02f)*x,z*.6f,hardwareTop+.002f,white);
                    }break;
            }
            var mesh=new Mesh{name="Technical construction apron"};mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetUVs(0,uv);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
        }
    }
}
