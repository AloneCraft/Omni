using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon.Editor{
    /// <summary>北極面を同心リングで分割し、人間スケールの地形へ接続する月Mesh生成器です。</summary>
    internal static class EarthToMoonGeometry{
        private static int s_MeshId;
        internal static void BuildMoon(UnityEngine.Transform root,Material ground){
            s_MeshId=0;double r=EarthToMoonMath.Read(EarthToMoonMath.MoonRadius);
            for(int face=1;face<6;face++){
                int f=face;Grid(root,ground,64,64,(u,v)=>Face(f,(u*2-1)*r,(v*2-1)*r,r),"GlobeFace");
            }
            double outer=r;
            while(outer>256){
                double inner=Math.Max(256,outer/2);
                for(int side=0;side<4;side++){
                    int s=side;double o=outer,n=inner;
                    Grid(root,ground,64,12,(u,v)=>{
                        double span=n+(o-n)*v,a=(u*2-1)*span;
                        if(s==0){return Top(a,span,r);}if(s==1){return Top(span,-a,r);}
                        if(s==2){return Top(-a,-span,r);}return Top(-span,a,r);
                    },"SurfaceRing");
                }
                outer=inner;
            }
            Grid(root,ground,128,128,(u,v)=>Top((u*2-1)*256,(v*2-1)*256,r),"LandingTerrain");
        }
        private static (double x,double y,double z) Top(double x,double z,double r){
            double inv=r/Math.Sqrt(x*x+r*r+z*z),px=x*inv,pz=z*inv;
            return(px,r*inv+EarthToMoonMath.TerrainHeight(px,pz),pz);
        }
        private static (double x,double y,double z) Face(int face,double a,double b,double r){
            double inv=r/Math.Sqrt(a*a+b*b+r*r);a*=inv;b*=inv;double c=r*inv;
            if(face==1){return(a,-c,b);}if(face==2){return(c,a,b);}if(face==3){return(-c,a,b);}
            if(face==4){return(a,b,c);}return(a,b,-c);
        }
        private static void Grid(UnityEngine.Transform parent,Material material,int columns,int rows,Func<double,double,(double x,double y,double z)> point,string role){
            var center=point(0.5,0.5);var verts=new V[(columns+1)*(rows+1)];var uv=new Vector2[verts.Length];
            for(int y=0;y<=rows;y++){for(int x=0;x<=columns;x++){
                var p=point((double)x/columns,(double)y/rows);int i=y*(columns+1)+x;
                verts[i]=new V((float)(p.x-center.x),(float)(p.y-center.y),(float)(p.z-center.z));uv[i]=new Vector2((float)x/columns,(float)y/rows);
            }}
            int[] triangles=new int[columns*rows*6];int k=0;
            for(int y=0;y<rows;y++){for(int x=0;x<columns;x++){
                int a=y*(columns+1)+x,b=a+1,c=a+columns+1,d=c+1;
                V outward=new V((float)center.x,(float)center.y,(float)center.z);
                if(V.Dot(V.Cross(verts[c]-verts[a],verts[b]-verts[a]),outward)>0){
                    triangles[k++]=a;triangles[k++]=c;triangles[k++]=b;triangles[k++]=b;triangles[k++]=c;triangles[k++]=d;
                }else{triangles[k++]=a;triangles[k++]=b;triangles[k++]=c;triangles[k++]=b;triangles[k++]=d;triangles[k++]=c;}
            }}
            Mesh mesh=new Mesh{name=role+"_"+s_MeshId};mesh.vertices=verts;mesh.uv=uv;mesh.triangles=triangles;mesh.RecalculateNormals();mesh.RecalculateBounds();
            mesh=EarthToMoonBuilder.Save(mesh,EarthToMoonBuilder.Folder+"/Meshes/"+mesh.name+".asset");s_MeshId++;
            GameObject go=new GameObject(mesh.name);go.transform.SetParent(parent,false);
            L.Transform pose=go.AddComponent<L.Transform>();pose.LocalPosition=EarthToMoonMath.Local(center.x,center.y,center.z);pose.SyncUnityTransform();
            go.AddComponent<MeshFilter>().sharedMesh=mesh;MeshRenderer renderer=go.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
        }
        internal static GameObject Facility(Material white,Material dark,Material amber,Material blue){
            GameObject root=new GameObject("MoonStationRoot"),visual=new GameObject("VisualRoot");visual.transform.SetParent(root.transform,false);
            Part(visual.transform,"LandingDeck",PrimitiveType.Cube,new V(0,0.25f,0),new V(28,0.5f,20),dark);
            Part(visual.transform,"Habitat",PrimitiveType.Cube,new V(0,3,7),new V(12,5,6),white);
            Part(visual.transform,"HabitatRoof",PrimitiveType.Cube,new V(0,5.7f,7),new V(13,0.35f,7),dark);
            for(int i=-2;i<=2;i++){Part(visual.transform,"Window",PrimitiveType.Cube,new V(i*2.1f,3.2f,3.94f),new V(1.4f,1.4f,0.1f),blue);}
            Part(visual.transform,"Airlock",PrimitiveType.Cube,new V(7.8f,1.7f,5),new V(2.2f,3.1f,3),amber);
            Part(visual.transform,"AirlockDoor",PrimitiveType.Cube,new V(7.8f,1.55f,3.43f),new V(1.25f,2.1f,0.12f),dark);
            Part(visual.transform,"AntennaMast",PrimitiveType.Cylinder,new V(-10,5,6),new V(0.2f,5,0.2f),white);
            Part(visual.transform,"AntennaDish",PrimitiveType.Sphere,new V(-10,9,6),new V(3,0.3f,3),white).transform.localRotation=Q.Euler(25,0,15);
            for(int side=-1;side<=1;side+=2){
                for(int n=0;n<5;n++){Part(visual.transform,"RailPost",PrimitiveType.Cube,new V(side*13.7f,1,n*4-8),new V(0.1f,1.3f,0.1f),white);}
                Part(visual.transform,"Rail",PrimitiveType.Cube,new V(side*13.7f,1.65f,0),new V(0.1f,0.1f,18),amber);
                for(int n=0;n<6;n++){Part(visual.transform,"DeckStripe",PrimitiveType.Cube,new V(side*12.8f,0.515f,n*2-5),new V(0.45f,0.02f,0.75f),amber);}
            }
            for(int n=0;n<3;n++){
                Part(visual.transform,"SolarSupport",PrimitiveType.Cylinder,new V(-22-n*7,1.8f,10),new V(0.2f,1.8f,0.2f),white);
                Part(visual.transform,"SolarPanel",PrimitiveType.Cube,new V(-22-n*7,3.6f,10),new V(6,0.15f,7),blue).transform.localRotation=Q.Euler(0,0,-15);
            }
            Part(visual.transform,"HumanScale_1.8m",PrimitiveType.Capsule,new V(4,1.4f,0),new V(0.5f,0.9f,0.5f),white);
            Part(visual.transform,"SuitVisor",PrimitiveType.Sphere,new V(4,2.05f,-0.2f),new V(0.33f,0.28f,0.15f),dark);
            foreach(string anchor in new[]{"DockingAnchor","CameraTarget","ScaleReference"}){new GameObject(anchor).transform.SetParent(root.transform,false);}
            return root;
        }
        internal static GameObject Elevator(Material white,Material dark,Material amber){
            GameObject root=new GameObject("MoonSpaceElevatorRoot"),visual=new GameObject("VisualRoot");visual.transform.SetParent(root.transform,false);
            Part(visual.transform,"Foundation",PrimitiveType.Cube,new V(0,1,0),new V(30,2,30),dark);
            for(int s=-1;s<=1;s+=2){Part(visual.transform,"Gantry",PrimitiveType.Cube,new V(s*9,14,0),new V(3,28,5),white);}
            Part(visual.transform,"GantryCrown",PrimitiveType.Cube,new V(0,28,0),new V(22,3,7),amber);
            Part(visual.transform,"LiftCabin",PrimitiveType.Cube,new V(0,9,0),new V(7,6,5),white);
            Part(visual.transform,"Cable",PrimitiveType.Cube,new V(0,2500,0),new V(1.2f,5000,1.2f),amber);return root;
        }
        internal static GameObject Part(UnityEngine.Transform parent,string name,PrimitiveType type,V position,V scale,Material material){
            GameObject g=GameObject.CreatePrimitive(type);g.name=name;g.transform.SetParent(parent,false);g.transform.localPosition=position;g.transform.localScale=scale;
            UnityEngine.Object.DestroyImmediate(g.GetComponent<Collider>());MeshRenderer r=g.GetComponent<MeshRenderer>();r.sharedMaterial=material;
            r.shadowCastingMode=ShadowCastingMode.Off;r.receiveShadows=false;return g;
        }
    }
}
