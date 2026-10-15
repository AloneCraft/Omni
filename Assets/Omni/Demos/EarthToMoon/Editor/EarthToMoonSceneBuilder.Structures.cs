using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon.Editor{
    /// <summary>
    /// EarthToMoonの構造物(地上アンカー、テザー、クライマー、軌道施設、輸送船、月面到着施設)をローポリの手続きメッシュで生成します。
    /// 旧EarthToMoonのPrimitive部品は使わず、材質はPoly Haven(CC0)から生成したPBRテクスチャ(Textures/Structures)を使います。
    /// 座標は各Logical Rootのローカル(y上、メートル)です。キャビン通過域(地上フレームのx=4〜8m)と、冒頭の降下経路(-Z方向)を空けます。
    /// </summary>
    public static partial class EarthToMoonSceneBuilder{
        private const int Hull=0,Steel=1,Dark=2,Concrete=3,Asphalt=4,Blue=5,Amber=6,White=7,Carbon=8,Glass=9,SlotCount=10;
        private static Material[] s_Palette;
        private static readonly HashSet<Transform> s_Touched=new HashSet<Transform>();
        /// <summary>塔の高さ(m)と、塔を剛体モジュールに分ける高さ(m)です。</summary>
        private const float TowerHeight=1000,TowerModule=100;
        /// <summary>芯の格子柱の半径(m)。キャビン(x=4〜8m)とテザーの把持部を内側に通します。</summary>
        private const float CoreRadius=20;
        /// <summary>冒頭の降下経路と搭乗路が通る方位(度)と、その両側に空ける角度(度)です。</summary>
        private const float BoardingAzimuth=270,BoardingGap=12;
        /// <summary>地上アンカーのメッシュを細分化する最大辺長(m)。地表LODと同程度の間隔で頂点ごとに圧縮させます。</summary>
        private const float GroundEdge=20;
        /// <summary>
        /// 同じ向きの面が同一平面になる(Z-fighting)のを避ける隙間(m)。上に載る面は下の面より CabinGap だけ低く(または高く)する。
        /// CabinGap はキャビン・回廊の内部(視距離 1〜5 m)、PadGap は地形(パッド面 EarthPadElevation ちょうど)と接する基礎(半径数百 m)の隙間。
        /// </summary>
        private const float CabinGap=0.005f,PadGap=0.03f;

        private static EarthToMoonMeshKit Kit(){return new EarthToMoonMeshKit(SlotCount);}

        /// <summary>構造物用の材質一式(Radial Lit生成シェーダー)を作成・更新します。</summary>
        private static void StructurePalette(){
            s_Palette=new Material[SlotCount];
            s_Palette[Hull]=Surface("HullPanel",4f);
            s_Palette[Steel]=Surface("StructuralSteel",3f);
            s_Palette[Dark]=Surface("DarkMetal",2f);
            s_Palette[Concrete]=Surface("Concrete",6f);
            s_Palette[Asphalt]=Surface("Asphalt",8f);
            s_Palette[Blue]=Surface("AccentBlue",3f);
            s_Palette[Carbon]=Surface("CarbonRibbon",1.2f);
            s_Palette[Amber]=Light("LightAmber",new Color(1f,0.52f,0.16f),5f);
            s_Palette[White]=Light("LightWhite",new Color(1f,0.96f,0.88f),7f);
            s_Palette[Glass]=GlassMaterial();
        }
        private static Material Surface(string name,float tileMeters){
            string path=Folder+"/Materials/Structure_"+name+".mat";
            Material m=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(m==null){m=new Material(s_White){name="Structure_"+name};AssetDatabase.CreateAsset(m,path);}
            m.shader=s_White.shader;
            string albedo=Folder+"/Textures/Structures/"+name+"_Albedo.jpg";
            if(!File.Exists(albedo)){albedo=Folder+"/Textures/Structures/"+name+"_Albedo.png";}
            m.SetTexture("_BaseMap",Load<Texture2D>(albedo));
            m.SetTextureScale("_BaseMap",new Vector2(1f/tileMeters,1f/tileMeters));
            m.SetColor("_BaseColor",Color.white);
            m.SetTexture("_BumpMap",Load<Texture2D>(Folder+"/Textures/Structures/"+name+"_Normal.png"));m.SetFloat("_BumpScale",1);m.EnableKeyword("_NORMALMAP");
            Texture2D mask=Load<Texture2D>(Folder+"/Textures/Structures/"+name+"_Mask.png");
            m.SetTexture("_MetallicGlossMap",mask);m.EnableKeyword("_METALLICSPECGLOSSMAP");m.SetFloat("_Metallic",1);m.SetFloat("_Smoothness",1);m.SetFloat("_SmoothnessTextureChannel",0);
            m.SetTexture("_OcclusionMap",mask);m.EnableKeyword("_OCCLUSIONMAP");m.SetFloat("_OcclusionStrength",1);
            m.SetTexture("_EmissionMap",null);m.DisableKeyword("_EMISSION");m.SetColor("_EmissionColor",Color.black);
            EditorUtility.SetDirty(m);return m;
        }
        private static Material Light(string name,Color color,float intensity){
            string path=Folder+"/Materials/Structure_"+name+".mat";
            Material m=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(m==null){m=new Material(s_White){name="Structure_"+name};AssetDatabase.CreateAsset(m,path);}
            m.shader=s_White.shader;
            m.SetTexture("_BaseMap",null);m.SetTexture("_BumpMap",null);m.SetTexture("_MetallicGlossMap",null);m.SetTexture("_OcclusionMap",null);
            m.DisableKeyword("_NORMALMAP");m.DisableKeyword("_METALLICSPECGLOSSMAP");m.DisableKeyword("_OCCLUSIONMAP");
            m.SetColor("_BaseColor",color*0.2f);m.SetFloat("_Metallic",0);m.SetFloat("_Smoothness",0.6f);
            // URPの材質の検証(BaseShaderGUI.SetMaterialKeywords)は、GIフラグにAnyEmissive(RealtimeかBaked)がなければ_EMISSIONを外します。
            // Noneにしていた間は、材質を読み込むたびに発光が外れて照明が光らず、BRG sidecarも古いと判定されてビルドが止まりました。
            // Bakedにして、後で焼くAPVでも照明が室内を照らすようにします。
            m.EnableKeyword("_EMISSION");m.SetColor("_EmissionColor",color*intensity);m.globalIlluminationFlags=MaterialGlobalIlluminationFlags.BakedEmissive;
            m.SetColor("_Color",m.GetColor("_BaseColor"));
            EditorUtility.SetDirty(m);return m;
        }
        private static Material GlassMaterial(){
            string path=Folder+"/Materials/Structure_Glass.mat";
            Material m=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(m==null){m=new Material(s_Glass){name="Structure_Glass"};AssetDatabase.CreateAsset(m,path);}
            m.CopyPropertiesFromMaterial(s_Glass);m.shader=s_Glass.shader;
            m.SetColor("_BaseColor",new Color(0.04f,0.05f,0.06f,0.1f));m.SetFloat("_Smoothness",0.9f);m.SetFloat("_Metallic",0);
            // URPの材質の検証は_Colorを_BaseColorへ揃えるので、先に揃えておきます(揃えていないと読み込むたびに書き換わりました)。
            m.SetColor("_Color",m.GetColor("_BaseColor"));
            // 大気の後に描かれるため、拡散色は暗くして光の映り込みだけを残します(観測: 明るい拡散色だと宇宙が灰色になる)。
            // 環境反射(青い反射プローブ)が窓一面に乗って外が見えにくくなるため、窓ガラスは環境反射を切ります。
            m.SetFloat("_EnvironmentReflections",0);m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            m.renderQueue=3000;m.SetOverrideTag("RenderType","Transparent");m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetShaderPassEnabled("ShadowCaster",false);m.SetShaderPassEnabled("DepthOnly",false);
            EditorUtility.SetDirty(m);return m;
        }

        /// <summary>メッシュを保存し、役割IDの子へ割り当てます。rigidなら中心で剛体として扱うRadialRigidAnchorを付けます。</summary>
        private static Transform Module(Transform parent,string id,EarthToMoonMeshKit kit,V localPosition,bool rigid,bool shadows){return Module(parent,id,kit,localPosition,rigid,shadows,0);}
        /// <summary>
        /// maxEdge(m)が正ならメッシュを細分化して、剛体ではなく頂点ごとのRadial圧縮で描きます。
        /// 数百m以上の地表に接する構造物は、剛体アンカーだと接線方向の圧縮率f(d)/dで奥行きが伸び、遠い側が地表の下へ沈むためです。
        /// </summary>
        private static Transform Module(Transform parent,string id,EarthToMoonMeshKit kit,V localPosition,bool rigid,bool shadows,float maxEdge){
            Mesh mesh=kit.Build(parent.name+"_"+id,maxEdge,out int[] slots);
            Directory.CreateDirectory(Folder+"/Meshes/Structures");
            mesh=SaveAsset(mesh,Folder+"/Meshes/Structures/"+parent.name+"_"+id+".asset");
            Transform t=FindOwned(parent,id);
            if(t==null){var g=new GameObject(id);g.transform.SetParent(parent,false);g.AddComponent<EarthToMoonGeneratedRole>().Configure(id);t=g.transform;}
            s_Touched.Add(t);
            // 旧版でLogical Transformを持つ子は、Unity Transformの局所値へ戻します(剛体モジュールは親Rootに従います)。
            var logical=t.GetComponent<L.Transform>();if(logical!=null){UnityEngine.Object.DestroyImmediate(logical);}
            t.localPosition=localPosition;t.localRotation=Q.identity;t.localScale=V.one;
            var filter=t.GetComponent<MeshFilter>();if(filter==null){filter=t.gameObject.AddComponent<MeshFilter>();}filter.sharedMesh=mesh;
            var renderer=t.GetComponent<MeshRenderer>();if(renderer==null){renderer=t.gameObject.AddComponent<MeshRenderer>();}
            var materials=new Material[slots.Length];for(int i=0;i<slots.Length;i++){materials[i]=s_Palette[slots[i]];}
            renderer.sharedMaterials=materials;
            if(shadows){renderer.shadowCastingMode=ShadowCastingMode.On;}else{renderer.shadowCastingMode=ShadowCastingMode.Off;}
            renderer.receiveShadows=shadows;
            var anchor=t.GetComponent<L.RadialRigidAnchor>();
            if(rigid&&anchor==null){t.gameObject.AddComponent<L.RadialRigidAnchor>();}
            if(!rigid&&anchor!=null){UnityEngine.Object.DestroyImmediate(anchor);}
            return t;
        }

        /// <summary>今回の生成で使われなかった役割ID付きの子(旧Primitive部品など)を再帰的に削除します。ユーザーの子は残します。</summary>
        private static int Sweep(Transform root){
            int removed=0;
            var children=new List<Transform>();foreach(Transform child in root){children.Add(child);}
            foreach(Transform child in children){
                if(child.GetComponent<EarthToMoonGeneratedRole>()==null){continue;}
                if(!s_Touched.Contains(child)){UnityEngine.Object.DestroyImmediate(child.gameObject);removed++;continue;}
                removed+=Sweep(child);
            }
            return removed;
        }

        private static V Radial(float degrees,float radius,float y){
            float a=degrees*Mathf.Deg2Rad;return new V(Mathf.Cos(a)*radius,y,Mathf.Sin(a)*radius);
        }
        /// <summary>高さh(m)でのフィン外縁半径(m)。基部110mから頂部22mへ細くなります。</summary>
        private static float FinRadius(float h){return 22f+88f*Mathf.Pow(Mathf.Clamp01(1f-h/TowerHeight),1.6f);}
        /// <summary>高さh(m)でのフィン厚(m)。基部18mから頂部7mです。</summary>
        private static float FinThickness(float h){return 18f-11f*Mathf.Clamp01(h/TowerHeight);}
        /// <summary>下部の外殻(柱と帯)の半径(m)。基部64mから高さ420mで芯へ収束します。</summary>
        private static float SleeveRadius(float h){return CoreRadius+2+42f*Mathf.Clamp01(1f-h/420f);}

        // ────────────────────────────── 地上アンカー ──────────────────────────────

        /// <summary>地上アンカー一式。フレームの原点は施設パッド面(海抜12m)のテザー位置です。</summary>
        private static void GroundAnchor(Transform p){
            AnchorFoundation(p);
            AnchorBase(p);
            for(int m=0;m<TowerHeight/TowerModule;m++){AnchorTowerModule(p,m);}
            AnchorCrown(p);
            for(int i=0;i<8;i++){AnchorArm(p,i);}
            AnchorSurroundings(p);
            BoardingPlaza(p);
        }

        private static void AnchorFoundation(Transform p){
            var kit=Kit();
            // 八角形の基礎(海面下まで)。上面はパッド面の PadGap 上(地形のパッド面と同一平面にならないように)。
            kit.Ring(Concrete,V.zero,8,0,600,-30,PadGap,22.5f,0,0);
            // 外周の段状テラスと胸壁。搭乗路の方位だけ切り欠きます。
            kit.Ring(Concrete,V.zero,8,190,430,0,9,22.5f,BoardingAzimuth,BoardingGap);
            kit.Ring(Concrete,V.zero,8,240,380,9,17,22.5f,BoardingAzimuth,BoardingGap+2);
            kit.Ring(Hull,V.zero,32,428,431,9,10.2f,0,BoardingAzimuth,BoardingGap);
            kit.Ring(Hull,V.zero,32,378,381,17,18.2f,0,BoardingAzimuth,BoardingGap+2);
            // テラスの照明帯と階段状の切り欠き部の擁壁
            kit.Ring(Amber,V.zero,32,431.1f,431.6f,7.6f,8.0f,0,BoardingAzimuth,BoardingGap);
            // エプロン(アスファルト)と外周スカート
            kit.Ring(Asphalt,V.zero,48,600,900,-0.3f,0.05f,0,0,0);
            kit.Ring(Concrete,V.zero,48,897,901,-30,0.3f,0,0,0);
            // 路面標示(放射状の白線)
            for(int i=0;i<48;i++){
                float deg=i*7.5f;if(Mathf.Abs(Mathf.DeltaAngle(deg,BoardingAzimuth))<4){continue;}
                V a=Radial(deg,620,0.08f),b=Radial(deg,880,0.08f);
                kit.Beam(Hull,a,b,1.2f,0.06f,V.up);
            }
            Module(p,"AnchorFoundation",kit,V.zero,false,true,GroundEdge);
        }

        /// <summary>塔の基部。重いコンクリートの台座と、搭乗路方向の門型の入口です。</summary>
        private static void AnchorBase(Transform p){
            var kit=Kit();
            kit.Ring(Concrete,V.zero,16,CoreRadius+2,120,0,14,11.25f,BoardingAzimuth,BoardingGap);
            kit.Ring(Hull,V.zero,16,CoreRadius+2,100,14,32,11.25f,BoardingAzimuth,BoardingGap);
            kit.Ring(Steel,V.zero,16,CoreRadius+2,104,32,35,11.25f,BoardingAzimuth,BoardingGap);
            kit.Ring(Hull,V.zero,16,CoreRadius+2,82,35,48,11.25f,BoardingAzimuth,BoardingGap);
            kit.Ring(Steel,V.zero,16,CoreRadius+2,86,48,51,11.25f,BoardingAzimuth,BoardingGap);
            kit.Ring(Hull,V.zero,16,CoreRadius+2,68,51,64,11.25f,BoardingAzimuth,BoardingGap+4);
            kit.Ring(Amber,V.zero,32,86.1f,86.5f,49,50,0,BoardingAzimuth,BoardingGap);
            // 基部の外周に並ぶ機械室(グリーブル)と配管
            for(int k=0;k<24;k++){
                float deg=7.5f+k*15;if(Mathf.Abs(Mathf.DeltaAngle(deg,BoardingAzimuth))<BoardingGap+6){continue;}
                kit.Box(Dark,Radial(deg,108,19),new V(10,8,6),Q.Euler(0,-deg,0));
                kit.Box(Steel,Radial(deg,95,40),new V(8,5,5),Q.Euler(0,-deg,0));
                kit.Cylinder(Steel,Radial(deg+4,118,0.5f),Radial(deg+4,118,14),0.9f,8);
            }
            // 入口の門型フレームと照明
            for(int side=-1;side<=1;side+=2){
                float deg=BoardingAzimuth+side*(BoardingGap+1.5f);
                for(int k=0;k<5;k++){
                    float r=40+k*18;
                    kit.Box(Steel,Radial(deg,r,24),new V(2.4f,48,2.4f),Q.Euler(0,-deg,0));
                    kit.Box(Amber,Radial(deg,r,40)+Radial(deg+90*side,1.4f,0),new V(0.5f,5,0.5f),Q.Euler(0,-deg,0));
                }
            }
            Module(p,"AnchorBase",kit,V.zero,false,true,GroundEdge);
        }

        /// <summary>塔の100m区間。格子の芯柱、テーパーしたパネル張りのフィン8枚、リブ帯、配管、窓灯です。</summary>
        private static void AnchorTowerModule(Transform p,int index){
            var kit=Kit();
            float y0=index*TowerModule,y1=y0+TowerModule;
            // 格子の芯柱: 8本の角柱、25mごとの環状梁、各面の斜材(搭乗路側の最下部は開口)
            for(int i=0;i<8;i++){
                V c=Radial(22.5f+45*i,CoreRadius,0);
                kit.Box(Steel,new V(c.x,(y0+y1)/2,c.z),new V(1.8f,TowerModule,1.8f),Q.Euler(0,-(22.5f+45*i),0));
            }
            for(float y=y0;y<y1-0.1f;y+=25){
                for(int i=0;i<8;i++){
                    V a=Radial(22.5f+45*i,CoreRadius,y),b=Radial(22.5f+45*(i+1),CoreRadius,y);
                    kit.Beam(Steel,a,b,0.9f,0.9f,V.up);
                    bool doorway=i==5&&y<30;
                    if(doorway){continue;}
                    V c=Radial(22.5f+45*i,CoreRadius,y+25),d=Radial(22.5f+45*(i+1),CoreRadius,y+25);
                    kit.Beam(Steel,a,d,0.5f,0.5f,(b-a).normalized);
                    kit.Beam(Steel,b,c,0.5f,0.5f,(b-a).normalized);
                }
            }
            // フィン: 25mごとの台形スライスを積み、外縁と側面にリブ・窓灯・配管を付けます。
            // 搭乗路の両側の2枚(247.5度・292.5度)は、芯の斜材と同じく最下部(50mまで)を開口にします。
            // 厚さ18mのフィンは芯の近くで互いに重なるため、開口がないと搭乗路と芯の入口をふさぎます。
            for(int i=0;i<8;i++){
                float deg=22.5f+45*i;
                V dir=Radial(deg,1,0),side=new V(-dir.z,0,dir.x);
                bool doorwayFin=i==5||i==6;
                for(float y=y0;y<y1-0.1f;y+=25){
                    if(doorwayFin&&y<30){continue;}
                    float ya=y,yb=y+25;
                    float ra=FinRadius(ya),rb=FinRadius(yb),ta=FinThickness(ya),tb=FinThickness(yb);
                    V[] corner={
                        dir*CoreRadius+side*(-ta/2)+V.up*ya,dir*ra+side*(-ta/2)+V.up*ya,dir*ra+side*(ta/2)+V.up*ya,dir*CoreRadius+side*(ta/2)+V.up*ya,
                        dir*CoreRadius+side*(-tb/2)+V.up*yb,dir*rb+side*(-tb/2)+V.up*yb,dir*rb+side*(tb/2)+V.up*yb,dir*CoreRadius+side*(tb/2)+V.up*yb};
                    Hexa(kit,Hull,corner);
                    // 外縁の暗い見切り材と作業灯
                    kit.Beam(Dark,dir*ra+V.up*ya,dir*rb+V.up*yb,ta+0.6f,1.6f,side);
                    kit.Box(Amber,dir*(ra+0.9f)+V.up*(ya+12.5f),new V(0.7f,1.4f,0.7f),Q.Euler(0,-deg,0));
                    // 側面の窓列(2段)と縦配管
                    for(int s=-1;s<=1;s+=2){
                        V face=side*(s*(ta/2+0.15f));
                        for(int w=0;w<3;w++){
                            float r=CoreRadius+6+w*(ra-CoreRadius-8)/3;
                            kit.Box(White,dir*r+face+V.up*(ya+8),new V(3.2f,0.9f,0.3f),Q.Euler(0,-deg,0));
                            kit.Box(White,dir*r+face+V.up*(ya+17),new V(3.2f,0.9f,0.3f),Q.Euler(0,-deg,0));
                        }
                        V pipeA=dir*(CoreRadius+3)+side*(s*(ta/2+0.9f))+V.up*ya,pipeB=dir*(CoreRadius+3)+side*(s*(tb/2+0.9f))+V.up*yb;
                        kit.Cylinder(Steel,pipeA,pipeB,0.7f,6);
                    }
                }
                // 50mごとのリブ帯
                for(float y=y0;y<y1-0.1f;y+=50){
                    if(doorwayFin&&y<30){continue;}
                    float r=FinRadius(y),t=FinThickness(y);
                    kit.Beam(Steel,dir*(CoreRadius-1)+V.up*(y+1.5f),dir*(r+1.2f)+V.up*(y+1.5f),t+1.6f,3f,V.up);
                }
            }
            // 下部の外殻: 付け柱と帯。フィンの間に量感を出しつつ、開口から外が見えるようにします。
            for(float y=y0;y<y1-0.1f&&y<420;y+=20){
                if(y<48){continue;}
                float ra=SleeveRadius(y),rb=SleeveRadius(y+20);
                kit.Ring(Hull,V.zero,32,ra-2.2f,ra,y,y+2.6f,5.625f,0,0);
                kit.Ring(Amber,V.zero,32,ra-0.1f,ra+0.15f,y+2.8f,y+3.2f,5.625f,0,0);
                for(int k=0;k<32;k++){
                    float pilaster=5.625f+k*11.25f;
                    if(Mathf.Abs(Mathf.DeltaAngle(pilaster,22.5f+45*Mathf.Round((pilaster-22.5f)/45)))<3){continue;}
                    kit.Beam(Steel,Radial(pilaster,ra-1,y+2.6f),Radial(pilaster,rb-1,y+20),2.2f,1.8f,Radial(pilaster,1,0));
                }
            }
            Module(p,"AnchorTower_"+index,kit,V.zero,false,true,GroundEdge);
        }

        /// <summary>頂部のアンカークランプ機構。テザーを多重に把持し、中央にはキャビンが通る縦穴を残します。</summary>
        private static void AnchorCrown(Transform p){
            var kit=Kit();
            float y=TowerHeight;
            kit.Ring(Dark,V.up*y,8,14,34,0,22,22.5f,0,0);
            kit.Ring(Hull,V.up*y,8,14,28,22,44,22.5f,0,0);
            kit.Ring(Steel,V.up*y,8,14,30,44,47,22.5f,0,0);
            kit.Ring(Blue,V.up*y,16,27.6f,28.4f,30,36,0,0,0);
            // 把持アーム: テザー(x=0)をz方向から挟む油圧シリンダーとクランプ。キャビン側(+X)は空けます。
            foreach(float deg in new[]{90f,270f,135f,225f}){
                V a=Radial(deg,14,y+10),b=Radial(deg,1.4f,y+26);
                kit.Cylinder(Steel,a,b,0.9f,8);
                kit.Box(Dark,Radial(deg,1.8f,y+27),new V(2.2f,6,2.2f),Q.Euler(0,-deg,0));
            }
            for(int i=0;i<8;i++){kit.Box(Amber,Radial(22.5f+45*i,31,y+44),new V(1.2f,1.2f,1.2f),Q.identity);}
            // 航空障害灯のマスト
            for(int i=0;i<4;i++){
                V b=Radial(45+90*i,24,y+47);
                kit.Cylinder(Steel,b,b+V.up*18,0.4f,6);
                kit.Box(Amber,b+V.up*18.6f,new V(1.4f,1.4f,1.4f),Q.identity);
            }
            Module(p,"AnchorCrown",kit,V.zero,false,true,GroundEdge);
        }

        /// <summary>スタビライザーアーム。フィン外縁の高さ320mから半径550mの橋脚へ下ろす箱形トラスと上面パネル、橋脚です。</summary>
        private static void AnchorArm(Transform p,int index){
            var kit=Kit();
            float deg=22.5f+45*index;
            V top=Radial(deg,FinRadius(320)-4,320),foot=Radial(deg,550,22);
            V side=Radial(deg+90,1,0);
            V up=V.Cross(foot-top,side).normalized;if(up.y<0){up=-up;}
            kit.Truss(Steel,top,foot,12,10,24,1.6f,0.7f,up);
            kit.Beam(Hull,top+up*5.6f,foot+up*5.6f,12.6f,0.8f,up);
            kit.Beam(Dark,top-up*5.4f,foot-up*5.4f,3,1.2f,up);
            // 橋脚(段状)とヒンジ
            V pier=Radial(deg,550,0);
            kit.Box(Concrete,pier+V.up*7,new V(64,14,64),Q.Euler(0,-deg,0));
            kit.Box(Concrete,pier+V.up*18,new V(40,8,40),Q.Euler(0,-deg,0));
            kit.Cylinder(Dark,foot-side*9,foot+side*9,4.5f,10);
            kit.Box(Amber,pier+V.up*14.3f+Radial(deg,32.3f,0),new V(0.4f,1,24),Q.Euler(0,-deg,0));
            Module(p,"AnchorArm_"+index,kit,V.zero,false,true,GroundEdge);
        }

        /// <summary>エプロン周辺の照明柱・保守建屋・作業車両です。</summary>
        private static void AnchorSurroundings(Transform p){
            var kit=Kit();
            for(int i=0;i<20;i++){
                float deg=i*18+9;if(Mathf.Abs(Mathf.DeltaAngle(deg,BoardingAzimuth))<8){continue;}
                V b=Radial(deg,640,0);
                kit.Cylinder(Steel,b,b+V.up*42,0.7f,8);
                kit.Box(Dark,b+V.up*42,new V(4.4f,1.6f,2),Q.Euler(0,-deg,0));
                kit.Box(White,b+V.up*41.1f+Radial(deg,-1.05f,0),new V(3.8f,0.3f,0.2f),Q.Euler(0,-deg,0));
            }
            for(int i=0;i<8;i++){
                float deg=i*45;if(Mathf.Abs(Mathf.DeltaAngle(deg,BoardingAzimuth))<30){continue;}
                V c=Radial(deg,760,0);Q r=Q.Euler(0,-deg+90,0);
                kit.Box(Hull,c+V.up*9,new V(70,18,28),r);
                kit.Box(Steel,c+V.up*18.6f,new V(72,1.2f,30),r);
                kit.Box(White,c+V.up*12+r*new V(0,0,14.1f),new V(62,1.2f,0.3f),r);
                kit.Box(White,c+V.up*6+r*new V(0,0,14.1f),new V(62,1.2f,0.3f),r);
                kit.Box(Dark,c+V.up*3.5f+r*new V(-20,0,14.2f),new V(10,7,0.4f),r);
                for(int k=0;k<4;k++){kit.Box(Dark,c+V.up*21+r*new V(-24+k*16,0,0),new V(8,4,8),r);}
                kit.Cylinder(Steel,c+V.up*19.2f+r*new V(-34,0,-10),c+V.up*19.2f+r*new V(34,0,-10),0.9f,8);
            }
            for(int i=0;i<14;i++){
                float deg=i*25.7f+6;if(Mathf.Abs(Mathf.DeltaAngle(deg,BoardingAzimuth))<14){continue;}
                V c=Radial(deg,660+(i%3)*30,0);Q r=Q.Euler(0,-deg+(i%2)*90,0);
                Truck(kit,c,r);
            }
            Module(p,"AnchorSurroundings",kit,V.zero,false,true,GroundEdge);
        }
        private static void Truck(EarthToMoonMeshKit kit,V c,Q r){
            kit.Box(Hull,c+r*new V(0,2.1f,-1.5f),new V(2.5f,2.6f,6.5f),r);
            kit.Box(Amber,c+r*new V(0,1.8f,3.1f),new V(2.4f,2.4f,2.4f),r);
            kit.Box(Glass,c+r*new V(0,2.4f,4.33f),new V(2.1f,1,0.05f),r);
            kit.Box(Dark,c+r*new V(0,0.75f,0.6f),new V(2.2f,0.5f,9),r);
            for(int k=0;k<3;k++){
                float z=-3.2f+k*3.2f;
                kit.Cylinder(Dark,c+r*new V(-1.35f,0.5f,z),c+r*new V(-0.95f,0.5f,z),0.5f,8);
                kit.Cylinder(Dark,c+r*new V(0.95f,0.5f,z),c+r*new V(1.35f,0.5f,z),0.5f,8);
            }
            kit.Box(Amber,c+r*new V(0,3.2f,3.1f),new V(1.2f,0.2f,0.3f),r);
        }

        /// <summary>搭乗路。降下してきた視点が通る-Z方向を開けたまま、床・手すり・誘導灯・乗降台を置きます。</summary>
        private static void BoardingPlaza(Transform p){
            var kit=Kit();
            float cx=(float)EarthToMoonRideModel.CabinOffset;
            kit.Box(Dark,new V(cx,0.2f,-48),new V(10,0.4f,76),Q.identity);
            kit.Box(Dark,new V(cx,0.25f,-7),new V(5,0.5f,10),Q.identity);
            for(int s=-1;s<=1;s+=2){
                for(int k=0;k<=19;k++){
                    float z=-86+k*4;V b=new V(cx+s*5,0.4f,z);
                    kit.Box(Steel,b+V.up*0.55f,new V(0.1f,1.1f,0.1f),Q.identity);
                    if(k%2==0){kit.Box(Amber,b+V.up*1.15f,new V(0.18f,0.12f,0.18f),Q.identity);}
                }
                kit.Beam(Steel,new V(cx+s*5,1.5f,-86),new V(cx+s*5,1.5f,-10),0.08f,0.08f,V.up);
                kit.Beam(Amber,new V(cx+s*4.9f,0.42f,-86),new V(cx+s*4.9f,0.42f,-10),0.1f,0.04f,V.up);
            }
            kit.Box(Blue,new V(cx,4.2f,-11.5f),new V(6,1,0.6f),Q.identity);
            kit.Box(White,new V(cx,3.6f,-11.2f),new V(5,0.15f,0.3f),Q.identity);
            Module(p,"BoardingPlaza",kit,V.zero,false,true,GroundEdge);
        }

        /// <summary>8頂点(下面4点→上面4点、同じ周回順)の六面体を追加します。</summary>
        private static void Hexa(EarthToMoonMeshKit kit,int slot,V[] c){
            V center=V.zero;foreach(V v in c){center+=v;}center/=8;
            void Face(int a,int b,int d,int e){V mid=(c[a]+c[b]+c[d]+c[e])/4;kit.Quad(slot,c[a],c[b],c[d],c[e],mid-center);}
            kit.Begin();
            Face(0,1,2,3);Face(4,5,6,7);Face(0,1,5,4);Face(1,2,6,5);Face(2,3,7,6);Face(3,0,4,7);
            kit.End();
        }

        // ────────────────────────────── テザー ──────────────────────────────

        /// <summary>
        /// 主リボン(炭素繊維テープ幅1.2m×厚5cm、厚み方向がz)と両側の案内ケーブル。1m長の単位メッシュを区間長へ伸ばして並べます。
        /// 繊維は長さ方向に一様なので、伸ばしても見た目が崩れません。区間は64mから1.4倍ずつ伸び、最大500kmです。
        /// </summary>
        private static int Tether(Transform world,bool moon){
            string name="EarthTether";double length=EarthToMoonTetherModel.EarthLength;Q rotation=EarthToMoonRideModel.EarthRotation;L.Vector3 origin=EarthToMoonRideModel.EarthPoint(0,0,0);
            if(moon){name="MoonTether";length=EarthToMoonTetherModel.MoonLength;rotation=EarthToMoonRideModel.MoonRotation;origin=EarthToMoonRideModel.MoonPoint(0,0,0);}
            var root=Root(world,name,origin,rotation);
            Mesh unit=TetherUnitMesh(out int[] slots);
            var materials=new Material[slots.Length];for(int i=0;i<slots.Length;i++){materials[i]=s_Palette[slots[i]];}
            double h=0,step=64;int index=0;
            while(h<length){
                double next=Math.Min(length,h+step),mid=(h+next)/2;
                var segment=Root(root.transform,"Segment"+index,EarthToMoonMath.Local(0,mid,0),Q.identity);
                Transform visual=FindOwned(segment.transform,"Visual");
                if(visual==null){var g=new GameObject("Visual");g.transform.SetParent(segment.transform,false);g.AddComponent<EarthToMoonGeneratedRole>().Configure("Visual");visual=g.transform;}
                s_Touched.Add(visual);
                var filter=visual.GetComponent<MeshFilter>();if(filter==null){filter=visual.gameObject.AddComponent<MeshFilter>();}filter.sharedMesh=unit;
                var renderer=visual.GetComponent<MeshRenderer>();if(renderer==null){renderer=visual.gameObject.AddComponent<MeshRenderer>();}
                renderer.sharedMaterials=materials;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
                var scale=visual.GetComponent<L.Transform>();if(scale==null){scale=visual.gameObject.AddComponent<L.Transform>();}
                scale.LocalPosition=L.Vector3.Zero;scale.LocalScale=EarthToMoonMath.Local(1,next-h,1);scale.SyncUnityTransform();
                h=next;step=Math.Min(step*1.4,500000);index++;
            }
            var counter=Root(root.transform,"Counterweight",EarthToMoonMath.Local(0,length,0),Q.identity);
            CounterweightModule(counter.transform,moon);
            return index;
        }
        private static Mesh TetherUnitMesh(out int[] slots){
            var kit=Kit();
            kit.Box(Carbon,V.zero,new V(1.2f,1,0.05f),Q.identity);
            kit.Box(Dark,new V(-0.63f,0,0),new V(0.06f,1,0.09f),Q.identity);
            kit.Box(Dark,new V(0.63f,0,0),new V(0.06f,1,0.09f),Q.identity);
            kit.Cylinder(Steel,new V(-1.7f,-0.5f,0),new V(-1.7f,0.5f,0),0.07f,6);
            kit.Cylinder(Steel,new V(1.7f,-0.5f,0),new V(1.7f,0.5f,0),0.07f,6);
            Mesh mesh=kit.Build("TetherUnit",out slots);
            Directory.CreateDirectory(Folder+"/Meshes/Structures");
            return SaveAsset(mesh,Folder+"/Meshes/Structures/TetherUnit.asset");
        }
        private static void CounterweightModule(Transform parent,bool moon){
            var kit=Kit();
            int accent=Amber;if(moon){accent=Blue;}
            kit.Prism(Dark,V.up*-40,8,70,70,80,22.5f,true,true);
            kit.Ring(Hull,V.up*-40,8,70,74,10,70,22.5f,0,0);
            for(int i=0;i<8;i++){kit.Box(accent,Radial(22.5f+45*i,74.5f,0),new V(3,40,3),Q.Euler(0,-(22.5f+45*i),0));}
            kit.Prism(Steel,V.up*40,8,40,10,30,22.5f,true,false);
            Module(parent,"Mass",kit,V.zero,true,false);
        }

        // ────────────────────────────── クライマー・輸送船 ──────────────────────────────

        /// <summary>
        /// 乗客キャビン。床は中央がガラスの観測床、四隅の柱と窓の方立、屋根の機器、帯状の照明で構成します。
        /// 扉(Door/RearDoor/LeftDoor)はRideRigが上下に動かすため別オブジェクトで、寸法と位置は旧EarthToMoonと同じ契約です。
        /// </summary>
        private static void Cabin(Transform p,float width,float depth,float height,int accent,out Transform door){
            var kit=Kit();kit.UvScale=3;
            float hw=width/2,hd=depth/2;
            // 床枠とガラスの観測床、下部シャシー
            kit.Box(Dark,new V(0,-0.1f,-hd+0.4f),new V(width,0.2f,0.8f),Q.identity);
            kit.Box(Glass,new V(0,-0.025f-CabinGap,0.2f),new V(width-0.2f,0.05f,depth-0.4f),Q.identity);
            kit.Box(Steel,new V(-hw+0.12f,-0.12f,0),new V(0.24f,0.24f,depth),Q.identity);
            kit.Box(Steel,new V(hw-0.12f,-0.12f,0),new V(0.24f,0.24f,depth),Q.identity);
            kit.Box(Steel,new V(0,-0.12f,hd-0.12f),new V(width,0.24f,0.24f),Q.identity);
            kit.Box(Steel,new V(0,-0.5f,-hd+0.6f),new V(width-0.6f,0.6f,1.2f),Q.identity);
            // 柱と窓の方立
            for(int sx=-1;sx<=1;sx+=2){
                for(int sz=-1;sz<=1;sz+=2){kit.Box(Hull,new V(sx*(hw+0.05f),height/2,sz*(hd+0.05f)),new V(0.22f,height,0.22f),Q.identity);}
                kit.Box(Hull,new V(sx*(hw+0.04f),height/2,hd*0.45f),new V(0.1f,height,0.12f),Q.identity);
                kit.Box(Hull,new V(sx*(hw+0.04f),height/2,-hd*0.45f),new V(0.1f,height,0.12f),Q.identity);
            }
            kit.Box(Hull,new V(0,height/2,hd+0.04f),new V(0.1f,height,0.12f),Q.identity);
            // 屋根と機器、照明
            kit.Box(Hull,new V(0,height+0.18f,0),new V(width+0.4f,0.36f,depth+0.4f),Q.identity);
            kit.Box(Steel,new V(0,height+0.42f,0),new V(width+0.1f,0.12f,depth+0.1f),Q.identity);
            kit.Box(Dark,new V(-hw*0.4f,height+0.8f,-hd*0.3f),new V(width*0.35f,0.7f,depth*0.35f),Q.identity);
            kit.Box(Dark,new V(hw*0.45f,height+0.65f,hd*0.25f),new V(width*0.25f,0.45f,depth*0.3f),Q.identity);
            kit.Cylinder(Steel,new V(hw*0.6f,height+0.5f,-hd*0.6f),new V(hw*0.6f,height+2.2f,-hd*0.6f),0.05f,6);
            for(int sx=-1;sx<=1;sx+=2){for(int sz=-1;sz<=1;sz+=2){kit.Box(accent,new V(sx*(hw+0.1f),height+0.2f,sz*(hd+0.1f)),new V(0.2f,0.2f,0.2f),Q.identity);}}
            kit.Box(accent,new V(0,height-0.05f,0),new V(width-0.6f,0.04f,0.12f),Q.identity);
            // 腰の帯(外装)と前面の敷居
            kit.Box(accent,new V(0,0.08f,hd+0.06f),new V(width,0.16f,0.12f),Q.identity);
            kit.Box(accent,new V(0,2.45f,-hd-0.06f),new V(width,0.15f,0.12f),Q.identity);
            // 窓ガラス(前面・背面の左右・側面)
            kit.Box(Glass,new V(0,height/2,hd+0.0125f),new V(width-0.1f,height,0.025f),Q.identity);
            for(int side=-1;side<=1;side+=2){
                float pane=(width-1.5f)/2;kit.Box(Glass,new V(side*(0.75f+pane/2),height/2,-hd-0.0125f),new V(pane,height,0.025f),Q.identity);
                for(int end=-1;end<=1;end+=2){float span=(depth-1.5f)/2;kit.Box(Glass,new V(side*(hw+0.0125f),height/2,end*(0.75f+span/2)),new V(0.025f,height,span),Q.identity);}
            }
            // 制御卓と座席
            kit.Box(Dark,new V(-hw+0.3f,0.5f,-1),new V(0.45f,1,0.6f),Q.identity);
            kit.Box(White,new V(-hw+0.3f,1.02f,-1),new V(0.4f,0.04f,0.5f),Q.identity);
            for(int k=0;k<3;k++){kit.Box(Hull,new V(hw-0.5f,0.45f,-1.8f+k*1.2f),new V(0.6f,0.9f,0.6f),Q.identity);}
            Module(p,"CabinShell",kit,V.zero,false,false);
            door=DoorModule(p,"Door",new V(hw+0.04f,1.15f,0),new V(0.08f,2.3f,1.5f),accent);
            DoorModule(p,"RearDoor",new V(0,1.15f,-hd-0.04f),new V(1.5f,2.3f,0.08f),accent);
            DoorModule(p,"LeftDoor",new V(-hw-0.04f,1.15f,0),new V(0.08f,2.3f,1.5f),accent);
        }
        private static Transform DoorModule(Transform p,string id,V position,V size,int accent){
            var kit=Kit();kit.UvScale=3;
            kit.Box(Hull,V.zero,size,Q.identity);
            V thin=new V(Mathf.Max(size.x,0.1f)+0.02f,0.12f,Mathf.Max(size.z,0.1f)+0.02f);
            kit.Box(accent,new V(0,size.y*0.3f,0),thin,Q.identity);
            kit.Box(Dark,new V(0,-size.y*0.35f,0),new V(size.x+0.01f,0.3f,size.z+0.01f),Q.identity);
            return Module(p,id,kit,position,false,false);
        }

        /// <summary>テザー把持駆動部。駆動フレーム(キャビン側面からテザーまで)、対向する履帯ユニット2基(RideRigがz方向に開閉)、受電板です。</summary>
        private static void Grip(Transform p,Transform[] grips,int start){
            float hullEdge=-2.1f;if(start==2){hullEdge=-1.6f;}
            var kit=Kit();
            kit.Truss(Steel,new V(hullEdge,0.6f,0),new V(-5,0.6f,0),0.8f,0.5f,0.8f,0.08f,0.04f,V.up);
            kit.Box(Dark,new V(-5,1,0),new V(0.6f,2.2f,1.4f),Q.identity);
            kit.Box(Blue,new V(-3,-0.5f,0),new V(2,0.1f,1.6f),Q.identity);
            kit.Box(Dark,new V(-3,-0.4f,0),new V(1.6f,0.1f,1.2f),Q.identity);
            Module(p,"DriveFrame",kit,V.zero,false,false);
            for(int i=0;i<2;i++){
                string id="OpposingTrackA";if(i==1){id="OpposingTrackB";}
                float z=-0.15f;if(i==1){z=0.15f;}
                var track=Kit();
                float sign=-1;if(i==1){sign=1;}
                // 履帯ユニット: 箱形ハウジングと3連の駆動輪(ホイールはテザー面へ向けて回転軸z)
                track.Box(Dark,new V(0,0,sign*0.12f),new V(2,1.8f,0.22f),Q.identity);
                for(int k=0;k<3;k++){track.Cylinder(Steel,new V(-0.6f+k*0.6f,0,sign*0.05f),new V(-0.6f+k*0.6f,0,-sign*0.02f),0.36f,10);}
                track.Box(Amber,new V(0,1.4f/1.8f,0),new V(1.1f,0.4f/1.8f,0.3f),Q.identity);
                grips[start+i]=Module(p,id,track,new V(-6,1,z),false,false);
            }
        }

        /// <summary>輸送船。乗客キャビンの後方に推進剤タンクのトラスと主機、ラジエーターを付けます(前方の窓は空けます)。</summary>
        private static void ShipAssembly(Transform ship,out Transform door){
            Cabin(ship,5,8,3,Amber,out door);
            var kit=Kit();
            kit.Truss(Steel,new V(0,1.5f,-4.3f),new V(0,1.5f,-17),3.2f,3.2f,3.2f,0.18f,0.08f,V.up);
            for(int i=0;i<4;i++){
                float a=45+90*i;V o=new V(Mathf.Cos(a*Mathf.Deg2Rad)*2.2f,1.5f+Mathf.Sin(a*Mathf.Deg2Rad)*2.2f,0);
                kit.Cylinder(Hull,o+new V(0,0,-5.5f),o+new V(0,0,-15.5f),1.2f,12);
                kit.Cylinder(Blue,o+new V(0,0,-10.3f),o+new V(0,0,-10.7f),1.25f,12);
            }
            for(int s=-1;s<=1;s+=2){
                V e=new V(s*2.2f,1.5f,-17.5f);
                kit.Cylinder(Dark,e,e+new V(0,0,-1.6f),1.0f,12);
                kit.Cylinder(Blue,e+new V(0,0,-1.6f),e+new V(0,0,-1.7f),0.8f,12);
                kit.Box(Hull,new V(s*6.5f,1.5f,-11),new V(6,0.12f,5),Q.identity);
                kit.Beam(Steel,new V(s*1.6f,1.5f,-11),new V(s*3.6f,1.5f,-11),0.2f,0.2f,V.up);
            }
            Module(ship,"ServiceModule",kit,V.zero,false,false);
        }

        // ────────────────────────────── 軌道施設 ──────────────────────────────

        /// <summary>
        /// 静止軌道ステーション/月L1ドック。上下2段のハブリング(間をキャビンと通路が通る)、支柱、ドッキングアーム8本、
        /// 与圧回廊(リブ付きガラス管、床高さ0)、太陽電池翼、ラジエーター、テザーのカラーです。
        /// </summary>
        private static void Dock(Transform p,bool moon){
            int accent=Amber;if(moon){accent=Blue;}
            var kit=Kit();
            kit.Ring(Hull,V.zero,16,12,44,6,18,11.25f,0,0);
            kit.Ring(Hull,V.zero,16,12,44,-18,-6,11.25f,0,0);
            kit.Ring(Steel,V.zero,16,43,45,9,15,11.25f,0,0);
            kit.Ring(Steel,V.zero,16,43,45,-15,-9,11.25f,0,0);
            kit.Ring(accent,V.zero,32,44.2f,44.6f,11,12,0,0,0);
            kit.Ring(accent,V.zero,32,44.2f,44.6f,-12,-11,0,0,0);
            for(int i=0;i<8;i++){kit.Box(Steel,Radial(22.5f+45*i,40,0),new V(2.4f,12.2f,2.4f),Q.Euler(0,-(22.5f+45*i),0));}
            // テザーのカラー(上下)
            kit.Ring(Dark,V.zero,8,1.4f,10,18,26,22.5f,0,0);
            kit.Ring(Dark,V.zero,8,1.4f,10,-26,-18,22.5f,0,0);
            // ドッキングアームとポート、ビーコン
            for(int i=0;i<8;i++){
                double a=i*Math.PI/4;float width=3;if(!moon){a+=Math.PI/8;width=2.4f;}
                V dir=new V((float)Math.Cos(a),0,(float)Math.Sin(a));V start=dir*44+V.down*5,end=dir*65+V.down*5;
                kit.Truss(Steel,start,end,width,width,3,0.3f,0.14f,V.up);
                kit.Cylinder(Dark,end,end+dir*4,2.2f,12);
                kit.Cylinder(accent,end+dir*4,end+dir*4.4f,2.3f,12);
                kit.Box(accent,end+V.up*2.8f,new V(1.2f,1.2f,1.2f),Q.identity);
            }
            // 太陽電池翼(±z)とラジエーター(-x)
            for(int s=-1;s<=1;s+=2){
                kit.Truss(Steel,new V(0,30,s*44),new V(0,30,s*230),3,3,6,0.3f,0.15f,V.up);
                for(int k=0;k<6;k++){
                    float z=s*(60+k*29);
                    kit.Box(Blue,new V(-16,30,z),new V(28,0.25f,26),Q.identity);
                    kit.Box(Blue,new V(16,30,z),new V(28,0.25f,26),Q.identity);
                    kit.Box(Steel,new V(0,30,z),new V(60,0.4f,0.6f),Q.identity);
                }
            }
            for(int k=0;k<5;k++){kit.Box(Hull,new V(-70-k*16,-30,0),new V(14,0.3f,40),Q.identity);}
            kit.Truss(Steel,new V(-44,-30,0),new V(-150,-30,0),2,2,4,0.2f,0.1f,V.up);
            Module(p,"DockHub",kit,V.zero,true,false);
            Corridor(p,moon,accent);
        }
        /// <summary>キャビン床から船床までの与圧回廊(x=開始〜27.4m、床高さ0、有効幅2.2m)。リブ付きのガラス管です。</summary>
        private static void Corridor(Transform p,bool moon,int accent){
            var kit=Kit();
            float start=8.1f;if(moon){start=7.6f;}
            float end=27.4f,center=(start+end)/2,length=end-start;
            int floor=Glass;if(moon){floor=Dark;}
            kit.Box(floor,new V(center,-0.04f,0),new V(length+0.2f,0.08f,2.2f),Q.identity);
            for(int s=-1;s<=1;s+=2){kit.Box(accent,new V(center,-0.06f-CabinGap,s*1.16f),new V(length+0.2f,0.12f,0.12f),Q.identity);}
            // 八角形断面のリブと、その間のガラス面
            const int sides=8;const float radius=1.75f,cy=1.35f;
            int ribs=Mathf.RoundToInt(length/1.6f);
            for(int r=0;r<=ribs;r++){
                float x=start+length*r/ribs;
                for(int k=0;k<sides;k++){
                    V a=Octagon(x,k,radius,cy),b=Octagon(x,k+1,radius,cy);
                    if(a.y<0.05f&&b.y<0.05f){continue;}
                    kit.Beam(Steel,a,b,0.12f,0.12f,V.right);
                }
                if(r==ribs){break;}
                float x1=start+length*(r+1)/ribs;
                for(int k=0;k<sides;k++){
                    V a=Octagon(x,k,radius,cy),b=Octagon(x,k+1,radius,cy),c=Octagon(x1,k+1,radius,cy),d=Octagon(x1,k,radius,cy);
                    if(a.y<0.05f&&b.y<0.05f){continue;}
                    V mid=(a+b)*0.5f-new V(x,cy,0);
                    kit.Quad(Glass,a,b,c,d,mid);
                }
            }
            kit.Beam(White,new V(start,cy+radius-0.12f,0),new V(end,cy+radius-0.12f,0),0.06f,0.04f,V.up);
            Module(p,"TransferCorridor",kit,V.zero,false,false);
        }
        private static V Octagon(float x,int k,float radius,float cy){
            float a=(k*45f+22.5f)*Mathf.Deg2Rad;
            V v=new V(x,cy+Mathf.Sin(a)*radius,Mathf.Cos(a)*radius);
            if(v.y<0){v.y=0;}
            return v;
        }

        // ────────────────────────────── 月面到着施設 ──────────────────────────────

        /// <summary>月面の到着施設(仮)。降下キャビンの着床台、通路、案内柱です。足元の視界を遮る大きな床は置きません。</summary>
        private static void MoonArrival(Transform p){
            var kit=Kit();
            float cx=(float)EarthToMoonRideModel.CabinOffset;
            kit.Box(Dark,new V(cx,0.15f,-2),new V(6,0.3f,10),Q.identity);
            kit.Box(Steel,new V(cx,0.1f,-10),new V(2.4f,0.2f,6),Q.identity);
            for(int s=-1;s<=1;s+=2){
                kit.Box(Hull,new V(s*2,7,0),new V(0.5f,14,0.5f),Q.identity);
                kit.Box(Blue,new V(s*2,13.6f,0),new V(0.7f,0.4f,0.7f),Q.identity);
                for(int k=0;k<4;k++){kit.Box(Blue,new V(cx+s*3.1f,0.35f,-6+k*3),new V(0.15f,0.1f,0.4f),Q.identity);}
            }
            Module(p,"ArrivalPad",kit,V.zero,true,true);
        }
    }
}
