using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の Landmarks（惑星の中心の Logical Transform、回転なし）に付き、名所（セントラルスパイアと広場、名所の塔）を実行時に作ります
    /// （Scene には保存しない）。形は AsteriaLandmarkModel（設計図と同じ規則）、置き場所は寸法表の緯度・経度で、地面の高さは地表の高さ源から求めます。
    /// 名所ごとに、地面の中心に東・上・北の局所座標の Logical の子を置き、その下にメッシュの Renderer を並べて BRG に登録します。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaLandmarks:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Material m_Material;
        // キットの副塔（Blender 製の副塔を実物の大きさへ拡大。DevelopmentDocs/Plans/AsteriaBlenderKit.md「統合」）。ビルドでは preloaded のティアの採用結果が優先される。
        [SerializeField]private AsteriaKitCatalog m_KitCatalog;

        private readonly List<GameObject> m_Objects=new();
        private readonly List<RadialBatchInstanceHandle> m_Handles=new();
        private readonly List<Mesh> m_Meshes=new();

        /// <summary>作ったメッシュの頂点の合計（診断用）。</summary>
        public int VertexCount{get;private set;}

        /// <summary>名所の Site（地面の中心に置いた東・上・北の局所座標の Logical の子）。位置は惑星の中心からの天体座標（倍精度、m）、向きは Site に与えた回転そのもの。</summary>
        public readonly struct SiteFrame{
            public readonly Transform Transform;
            public readonly double X,Y,Z;
            /// <summary>Site の地面の高さ（基準半径から、m）と、惑星の基準半径（m）。</summary>
            public readonly double Ground,Radius;
            public readonly Quaternion Rotation;
            public SiteFrame(Transform transform,double x,double y,double z,double ground,double radius,Quaternion rotation){
                this.Transform=transform;this.X=x;this.Y=y;this.Z=z;this.Ground=ground;this.Radius=radius;this.Rotation=rotation;
            }
        }

        /// <summary>名所の塔の Site（Start の後。夜の通りがこの子として置かれる）。Start の前は Transform が null。</summary>
        public SiteFrame HeroSite{get;private set;}

        // 副塔 4 本の 2 通りの表現: 既存の形（錐台 + 金の角錐）と、キットの副塔。どちらか一方だけを BRG に登録する（A/B の比較用に切り替えられる）。
        private MeshRenderer m_OriginalSecondaries;
        private RadialBatchInstanceHandle m_OriginalSecondariesHandle;
        private readonly List<MeshRenderer> m_KitSecondaries=new();
        private readonly List<RadialBatchInstanceHandle> m_KitSecondaryHandles=new();
        private bool m_UseKit=true;
        private AsteriaKitCatalog m_Catalog;

        /// <summary>キットの副塔が使えるか（カタログに SubSpire のメッシュがある）。</summary>
        public bool KitAvailable=>this.m_KitSecondaries.Count>0;
        /// <summary>キットの副塔の頂点・三角形の合計（診断用）と、採用しているカタログのティア。</summary>
        public int KitVertexCount{get;private set;}
        public int KitTriangleCount{get;private set;}
        public string KitTier=>this.m_Catalog?.Tier;
        /// <summary>使っている都市キットの採用結果（夜の通りの外装も同じものを使う）。Start の前は null。</summary>
        public AsteriaKitCatalog KitCatalog=>this.m_Catalog;
        /// <summary>true ならキットの副塔、false なら既存の形を描く（A/B の比較用。キットが使えないときは既存の形のまま）。</summary>
        public bool KitSecondaries{
            get=>this.m_UseKit&&this.KitAvailable;
            set{this.m_UseKit=value;this.ApplySecondaries();}
        }

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(AsteriaShading shading,Material material,AsteriaKitCatalog kitCatalog=null){
            this.m_Shading=shading;
            this.m_Material=material;
            this.m_KitCatalog=kitCatalog;
        }

        /// <summary>実行時に作る名所の材質を、ビルド時の BRG 依存収集へ知らせます。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_Material!=null){destination.Add(this.m_Material);}
            if(this.m_KitCatalog!=null&&this.m_KitCatalog.Material!=null&&!destination.Contains(this.m_KitCatalog.Material)){destination.Add(this.m_KitCatalog.Material);}
            AsteriaKitCatalog current=AsteriaKitCatalog.Current;
            if(current!=null&&current.Material!=null&&!destination.Contains(current.Material)){destination.Add(current.Material);}
        }

        private void Start(){
            if(this.m_Shading==null||this.m_Material==null){
                Debug.LogError("[Asteria] 名所の参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            AsteriaWorld world=this.m_Shading.World;
            var height=new AsteriaHeightSource(world,this.m_Shading.Layout);
            double radius=world.PlanetRadius;
            AsteriaNode cs=world.Node("landmarks","centralSpire");
            Transform spire=this.Site("CentralSpire",cs.Number("latitudeDeg"),cs.Number("longitudeDeg"),height,radius).Transform;
            this.Add(spire,"SpireTower",AsteriaLandmarkModel.SpireTower(world),radius);
            this.m_OriginalSecondaries=this.CreateRenderer(spire,"SpireSecondaries",AsteriaLandmarkModel.SpireSecondaries(world).Build("AsteriaSpireSecondaries",radius),this.m_Material);
            this.BuildKitSecondaries(spire,cs,radius);
            this.ApplySecondaries();
            this.Add(spire,"SpirePlaza",AsteriaLandmarkModel.SpirePlaza(world),radius);
            AsteriaNode ht=world.Node("landmarks","heroTower");
            this.HeroSite=this.Site("HeroTower",ht.Number("latitudeDeg"),ht.Number("longitudeDeg"),height,radius);
            this.Add(this.HeroSite.Transform,"HeroTowers",AsteriaLandmarkModel.HeroTowers(world),radius);
            this.BuildElevator(world,radius);
        }

        // ───────────────────────── 昇降台（発着台の中心の真下。物語の D2 で降りる） ─────────────────────────

        private L.Transform m_ElevatorPose;
        private RadialBatchInstanceHandle m_ElevatorHandle;
        private double m_ElevatorPadAltitude;

        /// <summary>夜の通りの枠（Start の後。名所の塔の Site から作る。<see cref="AsteriaStreetFrame"/>）。</summary>
        public AsteriaStreetFrame StreetFrame{get;private set;}
        /// <summary>昇降台があるか（Start の後）。</summary>
        public bool ElevatorAvailable=>this.m_ElevatorPose!=null;
        /// <summary>台が上（発着台の開口を埋める）にいるときの上面の、通りの局所の高さ（m）。</summary>
        public double ElevatorTopHeight{get;private set;}
        /// <summary>いまの台の上面の、通りの局所の高さ（m）。</summary>
        public double ElevatorHeight{get;private set;}

        private void BuildElevator(AsteriaWorld world,double radius){
            if(!AsteriaStreetFrame.TryFromLandmarks(this,world,out AsteriaStreetFrame frame)){return;}
            this.StreetFrame=frame;
            double padAltitude=world.Node("lander","landingPad").Number("altitude");
            this.m_ElevatorPadAltitude=padAltitude;
            this.ElevatorTopHeight=AsteriaElevatorModel.TopHeight(padAltitude,frame.SiteZ,radius,frame.SiteY);
            MeshRenderer renderer=this.CreateRenderer(this.HeroSite.Transform,"Elevator",AsteriaElevatorModel.Platform((float)frame.SiteZ,(float)padAltitude).Build("AsteriaElevator",0),this.m_Material);
            this.m_ElevatorPose=renderer.GetComponent<L.Transform>();
            this.m_ElevatorHandle=RadialBatchRendererRegistry.Register(renderer);
            this.m_Handles.Add(this.m_ElevatorHandle);
            this.ElevatorHeight=double.NaN;
            this.SetElevatorHeight(this.ElevatorTopHeight);
        }

        /// <summary>台の上面を通りの局所の高さ height（m。下は <see cref="AsteriaElevatorModel.BottomClearance"/>、上は <see cref="ElevatorTopHeight"/> で止める）へ動かす。</summary>
        public void SetElevatorHeight(double height){
            if(this.m_ElevatorPose==null||!double.IsFinite(height)){return;}
            height=Math.Clamp(height,AsteriaElevatorModel.BottomClearance,Math.Max(AsteriaElevatorModel.BottomClearance,this.ElevatorTopHeight));
            if(height==this.ElevatorHeight){return;}
            this.ElevatorHeight=height;
            AsteriaStreetFrame frame=this.StreetFrame;
            this.m_ElevatorPose.LocalPosition=AsteriaMath.Vector(0.0,AsteriaElevatorModel.PlatformOffsetY(height,frame.SiteY,this.m_ElevatorPadAltitude),0.0);
            this.m_ElevatorPose.SyncUnityTransform();
            if(this.m_ElevatorHandle.IsValid){RadialBatchRendererRegistry.MarkDirty(this.m_ElevatorHandle,RadialBatchDirtyFlags.Transform);}
        }

        /// <summary>
        /// 名所の中心（緯度・経度、地面の高さ）に、東・上・北の局所座標の Logical の子を置きます。
        /// 地面の高さは高さ源の最も細かい値（間隔 0）。名所の区域は均してあるので、中心の高さで足ります。
        /// </summary>
        private SiteFrame Site(string name,double latitudeDeg,double longitudeDeg,AsteriaHeightSource height,double radius){
            AsteriaFrames.BodyFromLatLon(latitudeDeg,longitudeDeg,out double ux,out double uy,out double uz);
            double ground=height.SampleHeightMeters(ux,uy,uz);
            double lat=latitudeDeg*(Math.PI/180),lon=longitudeDeg*(Math.PI/180);
            // 天体座標での北（緯度の増える向き）
            var north=new Vector3((float)(-Math.Sin(lat)*Math.Sin(lon)),(float)(-Math.Sin(lat)*Math.Cos(lon)),(float)Math.Cos(lat));
            var up=new Vector3((float)ux,(float)uy,(float)uz);
            var owner=new GameObject(name){hideFlags=HideFlags.DontSave};
            var pose=owner.AddComponent<L.Transform>();
            owner.transform.SetParent(this.transform,false);
            double r=radius+ground;
            Quaternion rotation=Quaternion.LookRotation(north,up);
            pose.LocalPosition=AsteriaMath.Vector(ux*r,uy*r,uz*r);
            pose.LocalRotation=AsteriaMath.Rotation(rotation);
            pose.SyncUnityTransform();
            this.m_Objects.Add(owner);
            return new SiteFrame(owner.transform,ux*r,uy*r,uz*r,ground,radius,rotation);
        }

        private void Add(Transform site,string name,AsteriaMeshKit kit,double radius){
            MeshRenderer renderer=this.CreateRenderer(site,name,kit.Build("Asteria"+name,radius),this.m_Material);
            this.m_Handles.Add(RadialBatchRendererRegistry.Register(renderer));
        }

        /// <summary>メッシュの GameObject（Logical の子）と Renderer を作る（BRG への登録は呼び出し側）。</summary>
        private MeshRenderer CreateRenderer(Transform site,string name,Mesh mesh,Material material){
            this.m_Meshes.Add(mesh);
            this.VertexCount+=mesh.vertexCount;
            var owner=new GameObject(name){hideFlags=HideFlags.DontSave};
            var pose=owner.AddComponent<L.Transform>();
            owner.transform.SetParent(site,false);
            pose.LocalPosition=L.Vector3.Zero;
            pose.LocalRotation=L.Quaternion.Identity;
            pose.SyncUnityTransform();
            owner.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            this.m_Objects.Add(owner);
            return renderer;
        }

        /// <summary>
        /// キットの副塔 4 本（secondaryHeights と secondaryRadius、45° から 90° おき）。Blender 製の副塔（高さ 64 m と 48 m、実物の 1/100）の変種のうち、倍率が 100 に最も近いものを選び、
        /// 実物の高さへ一様に拡大する（6,000 m → 64 m の変種 93.75 倍、4,500 m → 48 m の変種 93.75 倍など）。カタログに無ければ何もしない（既存の形のまま）。
        /// </summary>
        private void BuildKitSecondaries(Transform site,AsteriaNode cs,double radius){
            this.m_Catalog=AsteriaKitCatalog.Current!=null?AsteriaKitCatalog.Current:this.m_KitCatalog;
            AsteriaKitCatalog.TypeEntry entry=this.m_Catalog?.Find("SubSpire");
            if(entry==null||entry.Variants.Count==0||this.m_Catalog.Material==null){return;}
            double[] heights=cs.Numbers("secondaryHeights");
            float ring=(float)cs.Number("secondaryRadius");
            for(int k=0;k<heights.Length;k++){
                AsteriaKitCatalog.Variant best=null;
                Mesh bestMesh=null;
                double bestError=double.MaxValue;
                foreach(AsteriaKitCatalog.Variant variant in entry.Variants){
                    Mesh mesh=AsteriaKitCatalog.PickLod(variant,0);
                    if(mesh==null||!(variant.RefSize.y>0)){continue;}
                    double error=Math.Abs(Math.Log(heights[k]/variant.RefSize.y/100.0));
                    if(error<bestError){bestError=error;best=variant;bestMesh=mesh;}
                }
                if(best==null){continue;}
                float scale=(float)(heights[k]/best.RefSize.y);
                float angle=(45+90*k)*Mathf.Deg2Rad;
                Mesh instance=AsteriaKitInstance.Scaled(bestMesh,new Vector3(scale,scale,scale),200f,"AsteriaSpireSecondaryKit"+k,0f,new Vector3(Mathf.Cos(angle)*ring,0f,Mathf.Sin(angle)*ring),radius,AsteriaKitInstance.SurfaceTag);
                this.KitVertexCount+=instance.vertexCount;
                this.KitTriangleCount+=(int)(instance.GetIndexCount(0)/3);
                this.m_KitSecondaries.Add(this.CreateRenderer(site,"SpireSecondaryKit"+k,instance,this.m_Catalog.Material));
            }
        }

        /// <summary>m_UseKit に合わせて、副塔のどちらか一方だけを BRG に登録する。</summary>
        private void ApplySecondaries(){
            if(this.m_OriginalSecondaries==null){return;}
            bool kit=this.KitSecondaries;
            if(kit){
                if(this.m_OriginalSecondariesHandle.IsValid){RadialBatchRendererRegistry.Unregister(this.m_OriginalSecondariesHandle);this.m_OriginalSecondariesHandle=default;}
                this.m_OriginalSecondaries.enabled=false;
                if(this.m_KitSecondaryHandles.Count==0){
                    foreach(MeshRenderer renderer in this.m_KitSecondaries){renderer.enabled=true;this.m_KitSecondaryHandles.Add(RadialBatchRendererRegistry.Register(renderer));}
                }
            }
            else{
                foreach(RadialBatchInstanceHandle handle in this.m_KitSecondaryHandles){if(handle.IsValid){RadialBatchRendererRegistry.Unregister(handle);}}
                this.m_KitSecondaryHandles.Clear();
                foreach(MeshRenderer renderer in this.m_KitSecondaries){renderer.enabled=false;}
                this.m_OriginalSecondaries.enabled=true;
                if(!this.m_OriginalSecondariesHandle.IsValid){this.m_OriginalSecondariesHandle=RadialBatchRendererRegistry.Register(this.m_OriginalSecondaries);}
            }
        }

        private void OnDestroy(){
            foreach(RadialBatchInstanceHandle handle in this.m_Handles){if(handle.IsValid){RadialBatchRendererRegistry.Unregister(handle);}}
            this.m_Handles.Clear();
            if(this.m_OriginalSecondariesHandle.IsValid){RadialBatchRendererRegistry.Unregister(this.m_OriginalSecondariesHandle);}
            foreach(RadialBatchInstanceHandle handle in this.m_KitSecondaryHandles){if(handle.IsValid){RadialBatchRendererRegistry.Unregister(handle);}}
            this.m_KitSecondaryHandles.Clear();
            foreach(GameObject o in this.m_Objects){if(o!=null){Destroy(o);}}
            this.m_Objects.Clear();
            foreach(Mesh mesh in this.m_Meshes){if(mesh!=null){Destroy(mesh);}}
            this.m_Meshes.Clear();
        }
    }
}
