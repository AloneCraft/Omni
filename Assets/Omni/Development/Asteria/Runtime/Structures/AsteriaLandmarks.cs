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

        private readonly List<GameObject> m_Objects=new();
        private readonly List<RadialBatchInstanceHandle> m_Handles=new();
        private readonly List<Mesh> m_Meshes=new();

        /// <summary>作ったメッシュの頂点の合計（診断用）。</summary>
        public int VertexCount{get;private set;}

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(AsteriaShading shading,Material material){
            this.m_Shading=shading;
            this.m_Material=material;
        }

        /// <summary>実行時に作る名所の材質を、ビルド時の BRG 依存収集へ知らせます。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_Material!=null){destination.Add(this.m_Material);}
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
            Transform spire=this.Site("CentralSpire",cs.Number("latitudeDeg"),cs.Number("longitudeDeg"),height,radius);
            this.Add(spire,"SpireTower",AsteriaLandmarkModel.SpireTower(world),radius);
            this.Add(spire,"SpireSecondaries",AsteriaLandmarkModel.SpireSecondaries(world),radius);
            this.Add(spire,"SpirePlaza",AsteriaLandmarkModel.SpirePlaza(world),radius);
            AsteriaNode ht=world.Node("landmarks","heroTower");
            Transform hero=this.Site("HeroTower",ht.Number("latitudeDeg"),ht.Number("longitudeDeg"),height,radius);
            this.Add(hero,"HeroTowers",AsteriaLandmarkModel.HeroTowers(world),radius);
        }

        /// <summary>
        /// 名所の中心（緯度・経度、地面の高さ）に、東・上・北の局所座標の Logical の子を置きます。
        /// 地面の高さは高さ源の最も細かい値（間隔 0）。名所の区域は均してあるので、中心の高さで足ります。
        /// </summary>
        private Transform Site(string name,double latitudeDeg,double longitudeDeg,AsteriaHeightSource height,double radius){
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
            pose.LocalPosition=AsteriaMath.Vector(ux*r,uy*r,uz*r);
            pose.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(north,up));
            pose.SyncUnityTransform();
            this.m_Objects.Add(owner);
            return owner.transform;
        }

        private void Add(Transform site,string name,AsteriaMeshKit kit,double radius){
            Mesh mesh=kit.Build("Asteria"+name,radius);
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
            renderer.sharedMaterial=this.m_Material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            this.m_Objects.Add(owner);
            this.m_Handles.Add(RadialBatchRendererRegistry.Register(renderer));
        }

        private void OnDestroy(){
            foreach(RadialBatchInstanceHandle handle in this.m_Handles){if(handle.IsValid){RadialBatchRendererRegistry.Unregister(handle);}}
            this.m_Handles.Clear();
            foreach(GameObject o in this.m_Objects){if(o!=null){Destroy(o);}}
            this.m_Objects.Clear();
            foreach(Mesh mesh in this.m_Meshes){if(mesh!=null){Destroy(mesh);}}
            this.m_Meshes.Clear();
        }
    }
}
