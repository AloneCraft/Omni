using System;
using UnityEngine;

namespace Omni.ProceduralTree{
    /// <summary>
    /// 手続きの草の 1 株(メッシュ、絵、材質)。木と同じシェーダー(小枝の材質と同じ設定: 切り抜き、両面、透け)で描く。保存しない。
    /// 揺れ: 株の根元(原点)を支点に、葉の先ほど大きく揺れる(木の「枝の揺れ」の式を使う)。
    /// 絵は 1 枚に 3 つの領域を並べる: 左 1/4 = 草の葉(根元から先へ色が変わる)、その右上 = 花(上から見た形)、右半分 = シダの羽状の葉。
    /// </summary>
    public sealed class ProceduralPlantModel:IDisposable{
        public const int AtlasSize=256;
        public Mesh Mesh{get;private set;}
        public Material Material{get;private set;}
        public Texture2D Albedo{get;private set;}
        public Texture2D Normal{get;private set;}
        public ProceduralTreeMeshData Data{get;private set;}

        public static ProceduralPlantModel Create(ProceduralPlantSpecies plant,int seed){
            if(plant==null){throw new ArgumentNullException(nameof(plant));}
            Shader shader=plant.shader!=null?plant.shader:Shader.Find(ProceduralTreeModel.ShaderName);
            if(shader==null){throw new InvalidOperationException("木のシェーダーがありません: "+ProceduralTreeModel.ShaderName);}
            var model=new ProceduralPlantModel{Data=Generate(plant,seed)};
            model.Mesh=model.Data.ToMesh(plant.name+"_"+seed,false);
            model.Mesh.hideFlags=HideFlags.DontSave;
            Atlas(plant,out Color32[] colors,out float[] height);
            model.Albedo=MakeTexture(plant.name+"_Albedo",colors,false);
            ProceduralTreeTextures.PreserveCoverage(model.Albedo,ProceduralTreeTextures.SprayCutoff);
            model.Normal=MakeTexture(plant.name+"_Normal",Normals(height),true);
            model.Material=new Material(shader){name=plant.name,hideFlags=HideFlags.DontSave};
            Configure(model.Material,plant,model.Albedo,model.Normal);
            return model;
        }

        public static void Configure(Material material,ProceduralPlantSpecies plant,Texture albedo,Texture normal){
            material.SetTexture("_BaseMap",albedo);
            material.SetTexture("_BumpMap",normal);
            material.SetFloat("_Cutoff",ProceduralTreeTextures.SprayCutoff);
            material.SetFloat("_Translucency",0.5f);
            material.SetFloat("_Cull",(float)UnityEngine.Rendering.CullMode.Off);
            material.SetFloat("_NormalStrength",0.5f);
            material.SetFloat("_TreeHeight",plant.height);
            material.SetFloat("_TrunkSway",0);
            material.SetFloat("_TrunkFrequency",0.25f);
            material.SetFloat("_BranchSway",plant.sway);
            material.SetFloat("_BranchFrequency",plant.swayFrequency);
            material.SetFloat("_SprayFlutter",plant.height*0.01f);
            material.SetFloat("_FlutterFrequency",plant.swayFrequency*3);
            material.SetFloat("_WindBones",0);
        }

        public void Dispose(){
            Destroy(this.Mesh);Destroy(this.Material);Destroy(this.Albedo);Destroy(this.Normal);
            this.Mesh=null;this.Material=null;this.Albedo=null;this.Normal=null;
        }

        private static void Destroy(UnityEngine.Object o){
            if(o==null){return;}
            if(Application.isPlaying){UnityEngine.Object.Destroy(o);}else{UnityEngine.Object.DestroyImmediate(o);}
        }

        // ── 形 ──

        private static readonly Rect BladeRegion=new Rect(0,0,0.25f,1);
        private static readonly Rect FlowerRegion=new Rect(0.25f,0,0.25f,0.25f);
        private static readonly Rect FernRegion=new Rect(0.5f,0,0.5f,1);

        public static ProceduralTreeMeshData Generate(ProceduralPlantSpecies plant,int seed){
            var data=new ProceduralTreeMeshData{Height=plant.height};
            data.Bones.Add(new ProceduralTreeBone("Root",-1,Vector3.zero));
            uint state=(uint)seed*0x9E3779B9u^0x2545F491u;
            float Next(){state^=state<<13;state^=state>>17;state^=state<<5;return (state>>8)*(1f/16777216f);}
            for(int i=0;i<4;i++){Next();}
            if(plant.kind==ProceduralPlantKind.Fern){
                for(int i=0;i<plant.leafCount;i++){
                    float azimuth=(i+0.3f*Next())*6.2831853f/plant.leafCount;
                    float scale=1-plant.heightJitter*0.5f*Next();
                    AddFrond(data,plant,azimuth,scale,Next());
                }
                return data;
            }
            for(int i=0;i<plant.leafCount;i++){
                float azimuth=Next()*6.2831853f;
                float r=plant.spread*0.3f*Mathf.Sqrt(Next());
                var root=new Vector3(Mathf.Cos(azimuth)*r,0,Mathf.Sin(azimuth)*r);
                float lean=Next()*6.2831853f;
                float height=plant.height*(1-plant.heightJitter*Next());
                AddBlade(data,plant,root,lean,height,plant.leafWidth*(0.7f+0.6f*Next()),plant.bend*(0.5f+Next()),BladeRegion,Next());
            }
            if(plant.kind==ProceduralPlantKind.Flower){
                for(int i=0;i<plant.flowerCount;i++){
                    float azimuth=Next()*6.2831853f;
                    float r=plant.spread*0.5f*Mathf.Sqrt(Next());
                    var root=new Vector3(Mathf.Cos(azimuth)*r,0,Mathf.Sin(azimuth)*r);
                    float height=plant.height*(0.85f+0.25f*Next());
                    // 茎(細い葉と同じ作り)と、その先の花
                    Vector3 top=AddBlade(data,plant,root,Next()*6.2831853f,height,0.0018f,0.1f,BladeRegion,Next());
                    AddFlower(data,plant,top,height,Next());
                }
            }
            return data;
        }

        // 葉 1 本(先細りの帯、4 段)。戻り値は先の点。
        private static Vector3 AddBlade(ProceduralTreeMeshData data,ProceduralPlantSpecies plant,Vector3 root,float lean,float height,float width,float bend,Rect region,float phase){
            var outward=new Vector3(Mathf.Cos(lean),0,Mathf.Sin(lean));
            Vector3 side=Vector3.Cross(Vector3.up,outward).normalized;
            Vector3 Point(float t)=>root+Vector3.up*(height*t*(1-0.35f*bend*t))+outward*(height*0.6f*bend*t*t);
            const int segments=4;
            int start=data.Positions.Count;
            for(int i=0;i<=segments;i++){
                float t=(float)i/segments;
                Vector3 p=Point(t);
                float w=width*(1-0.85f*t)*0.5f;
                Vector3 tangent=(Point(Mathf.Min(t+0.05f,1))-Point(Mathf.Max(t-0.05f,0))).normalized;
                Vector3 normal=Vector3.Cross(side,tangent).normalized;
                if(normal.y<0){normal=-normal;}
                normal=(normal+Vector3.up*0.8f).normalized;
                for(int s=0;s<2;s++){
                    data.Positions.Add(p+side*(s==0?-w:w));
                    data.Normals.Add(normal);
                    data.Tangents.Add(new Vector4(side.x,side.y,side.z,1));
                    data.Uv.Add(new Vector2(region.x+region.width*(s==0?0.1f:0.9f),region.y+region.height*t));
                    data.WindAnchor.Add(new Vector4(0,0,0,plant.height));
                    data.WindParams.Add(new Vector4(Mathf.Clamp01(p.y/plant.height),phase,t,0));
                    data.BoneWeights.Add(new Vector4(0,0,1,0));
                }
            }
            for(int i=0;i<segments;i++){
                int a=start+i*2;
                data.SprayIndices.AddRange(new[]{a,a+2,a+1,a+1,a+2,a+3});
            }
            data.SprayCount++;
            return Point(1);
        }

        // 花: 上を向いた小さな板(少し傾ける)
        private static void AddFlower(ProceduralTreeMeshData data,ProceduralPlantSpecies plant,Vector3 center,float stemHeight,float phase){
            float r=plant.flowerSize*0.5f;
            float tilt=(phase-0.5f)*0.6f;
            Vector3 normal=new Vector3(Mathf.Sin(tilt),1,Mathf.Cos(tilt*2)*0.3f).normalized;
            Vector3 a=Vector3.Cross(normal,Vector3.forward).normalized;
            Vector3 b=Vector3.Cross(normal,a).normalized;
            int i0=data.Positions.Count;
            Vector3[] corners={center-a*r-b*r,center+a*r-b*r,center+a*r+b*r,center-a*r+b*r};
            Vector2[] uvs={new Vector2(0,0),new Vector2(1,0),new Vector2(1,1),new Vector2(0,1)};
            for(int k=0;k<4;k++){
                data.Positions.Add(corners[k]);
                data.Normals.Add(normal);
                data.Tangents.Add(new Vector4(a.x,a.y,a.z,1));
                data.Uv.Add(new Vector2(FlowerRegion.x+FlowerRegion.width*uvs[k].x,FlowerRegion.y+FlowerRegion.height*uvs[k].y));
                data.WindAnchor.Add(new Vector4(0,0,0,plant.height));
                data.WindParams.Add(new Vector4(Mathf.Clamp01(center.y/plant.height),phase,1,0));
                data.BoneWeights.Add(new Vector4(0,0,1,0));
            }
            data.SprayIndices.AddRange(new[]{i0,i0+1,i0+2,i0,i0+2,i0+3});
            data.SprayCount++;
        }

        // シダの羽状の葉: 根元から外へ弓なりに伸びる帯(8 段)。面はおおむね上向き。
        private static void AddFrond(ProceduralTreeMeshData data,ProceduralPlantSpecies plant,float azimuth,float scale,float phase){
            var outward=new Vector3(Mathf.Cos(azimuth),0,Mathf.Sin(azimuth));
            Vector3 side=Vector3.Cross(Vector3.up,outward).normalized;
            float reach=plant.spread*scale,height=plant.height*scale;
            Vector3 Point(float t)=>outward*(reach*t)+Vector3.up*(height*(1.9f*t-(0.9f+plant.bend)*t*t));
            const int segments=8;
            int start=data.Positions.Count;
            for(int i=0;i<=segments;i++){
                float t=(float)i/segments;
                Vector3 p=Point(t);
                float w=plant.leafWidth*scale*0.5f;
                Vector3 tangent=(Point(Mathf.Min(t+0.03f,1))-Point(Mathf.Max(t-0.03f,0))).normalized;
                Vector3 normal=Vector3.Cross(side,tangent).normalized;
                if(normal.y<0){normal=-normal;}
                for(int s=0;s<2;s++){
                    // 葉の面を少し V 字に折る(真横から見ても線にならない)
                    data.Positions.Add(p+side*(s==0?-w:w)-normal*(w*0.25f));
                    data.Normals.Add((normal+Vector3.up*0.5f).normalized);
                    data.Tangents.Add(new Vector4(side.x,side.y,side.z,1));
                    data.Uv.Add(new Vector2(FernRegion.x+FernRegion.width*s,FernRegion.y+FernRegion.height*t));
                    data.WindAnchor.Add(new Vector4(0,0,0,plant.height));
                    data.WindParams.Add(new Vector4(t,phase,t,0));
                    data.BoneWeights.Add(new Vector4(0,0,1,0));
                }
                // 中央(主軸)の頂点
                data.Positions.Add(p+normal*(w*0.05f));
                data.Normals.Add((normal+Vector3.up*0.5f).normalized);
                data.Tangents.Add(new Vector4(side.x,side.y,side.z,1));
                data.Uv.Add(new Vector2(FernRegion.x+FernRegion.width*0.5f,FernRegion.y+FernRegion.height*t));
                data.WindAnchor.Add(new Vector4(0,0,0,plant.height));
                data.WindParams.Add(new Vector4(t,phase,t*0.5f,0));
                data.BoneWeights.Add(new Vector4(0,0,1,0));
            }
            for(int i=0;i<segments;i++){
                int l0=start+i*3,r0=l0+1,c0=l0+2,l1=l0+3,r1=l0+4,c1=l0+5;
                data.SprayIndices.AddRange(new[]{l0,l1,c0, c0,l1,c1, c0,c1,r0, r0,c1,r1});
            }
            data.SprayCount++;
        }

        // ── 絵 ──

        private static void Atlas(ProceduralPlantSpecies plant,out Color32[] colors,out float[] height){
            int n=AtlasSize;
            var cover=new float[n*n];
            var shade=new float[n*n];
            var tint=new Color[n*n];
            // 草の葉: 不透明。根元から先へ色が変わり、中央に細い筋
            for(int y=0;y<n;y++){
                for(int x=0;x<n/4;x++){
                    float u=x/(n/4f),v=(float)y/n;
                    int i=y*n+x;
                    cover[i]=1;
                    shade[i]=0.85f+0.15f*Mathf.Abs(u-0.5f)*2;
                    tint[i]=Color.Lerp(plant.baseColor,plant.tipColor,Mathf.Pow(v,0.7f));
                }
            }
            // 花: 上から見た形(花びら)と、中心
            int fx0=n/4,fy0=0,fs=n/4;
            for(int y=0;y<fs;y++){
                for(int x=0;x<fs;x++){
                    float dx=(x+0.5f)/fs*2-1,dy=(y+0.5f)/fs*2-1;
                    float r=Mathf.Sqrt(dx*dx+dy*dy),a=Mathf.Atan2(dy,dx);
                    float petal=0.55f+0.4f*Mathf.Pow(Mathf.Abs(Mathf.Cos(a*plant.petals*0.5f)),0.6f);
                    if(r>petal){continue;}
                    int i=(fy0+y)*n+fx0+x;
                    cover[i]=Mathf.Clamp01((petal-r)*fs*0.5f);
                    bool middle=r<0.22f;
                    tint[i]=middle?new Color(0.85f,0.7f,0.2f):plant.flowerColor*(0.85f+0.15f*(1-r));
                    shade[i]=middle?0.6f:0.9f;
                }
            }
            // シダ: 中央の主軸から、左右へ小さな羽(小羽片)が並ぶ。先ほど小さい
            int gx0=n/2,gw=n/2;
            for(int y=0;y<n;y++){
                float v=(float)y/n;
                float width=Mathf.Sin(Mathf.PI*Mathf.Pow(v,0.8f))*0.48f;
                int pinnae=22;
                float slot=v*pinnae;
                float f=slot-Mathf.Floor(slot);
                for(int x=0;x<gw;x++){
                    float u=(x+0.5f)/gw*2-1;
                    float au=Mathf.Abs(u);
                    int i=y*n+gx0+x;
                    if(au<0.03f){cover[i]=1;shade[i]=0.5f;tint[i]=plant.baseColor;continue;}
                    // 小羽片: 斜め前向きの細長い葉(縁にこまかい切れ込み)
                    float along=au/Mathf.Max(width,1e-3f);
                    if(along>1){continue;}
                    float center=0.5f+0.25f*along;
                    float half=0.38f*(1-along*0.6f)*(0.85f+0.15f*Mathf.Sin(along*30));
                    if(Mathf.Abs(f-center)>half){continue;}
                    cover[i]=1;
                    shade[i]=0.75f+0.25f*(1-Mathf.Abs(f-center)/half);
                    tint[i]=Color.Lerp(plant.baseColor,plant.tipColor,0.4f+0.6f*v);
                }
            }
            colors=new Color32[n*n];
            height=new float[n*n];
            for(int i=0;i<colors.Length;i++){
                Color c=tint[i]*shade[i];
                c.a=cover[i];
                colors[i]=c;
                height[i]=cover[i]*shade[i];
            }
        }

        private static Color32[] Normals(float[] height){
            int n=AtlasSize;
            var pixels=new Color32[height.Length];
            for(int y=0;y<n;y++){
                for(int x=0;x<n;x++){
                    float dx=(height[y*n+Mathf.Min(x+1,n-1)]-height[y*n+Mathf.Max(x-1,0)])*2;
                    float dy=(height[Mathf.Min(y+1,n-1)*n+x]-height[Mathf.Max(y-1,0)*n+x])*2;
                    var v=new Vector3(-dx,-dy,1).normalized;
                    pixels[y*n+x]=new Color(v.x*0.5f+0.5f,v.y*0.5f+0.5f,v.z*0.5f+0.5f,1);
                }
            }
            return pixels;
        }

        private static Texture2D MakeTexture(string name,Color32[] pixels,bool linear){
            var texture=new Texture2D(AtlasSize,AtlasSize,TextureFormat.RGBA32,true,linear){name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4,hideFlags=HideFlags.DontSave};
            texture.SetPixels32(pixels);
            texture.Apply(true,false);
            return texture;
        }
    }
}
