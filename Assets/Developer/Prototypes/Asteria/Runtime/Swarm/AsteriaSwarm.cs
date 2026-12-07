using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// スウォーム（A3）の描画。Asteria.unity の Swarm（Logical Transform）が主星の位置を表し、4,000 枚の集光板（AsteriaSwarmModel）を Logical の子として BRG へ登録する。
    /// 主星の位置は、惑星から見た主星の向き（AsteriaShading.SunDirection）に惑星の軌道半長軸（1.48 AU）を掛けたところ。向きが変わったら（主星の時刻を替えたとき）追う。
    /// メッシュは大きさの段（8）× 割れ（2）の 16 個を最初に使うときに作り、板どうしで共有する。板の上面は主星を向く。惑星や船からは、遠くて 1 画素に満たない点
    /// （A3 のショットだけ、近くの 1 枚（最も大きく割れた板）の脇へカメラを置く）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaSwarm:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;

        /// <summary>板が画面で 0.5 画素になる距離は、対辺の約 1,770 倍（視野角 70°・1080 画素）。この比より近い板だけを BRG へ登録する（登録は 1,500 倍、外すのは 2,200 倍。行き来しない）。</summary>
        public const double RegisterRatio=1500,UnregisterRatio=2200;

        private AsteriaSwarmModel model;
        private readonly Mesh[,] meshes=new Mesh[AsteriaSwarmModel.BucketCount,2];
        private readonly List<GameObject> owners=new();
        private readonly List<RadialBatchInstanceHandle> handles=new();
        private readonly List<bool> registered=new();
        /// <summary>いま BRG へ登録している板の数。</summary>
        public int ActiveCount{get;private set;}
        private L.Transform rootPose;
        private Vector3 lastSun=Vector3.zero;
        private bool built;

        /// <summary>モデル（Start の後）。</summary>
        public AsteriaSwarmModel Model=>this.model;
        /// <summary>登録した集光板の数。</summary>
        public int CollectorCount=>this.owners.Count;
        /// <summary>いま描いている三角形の合計（診断用。メッシュは共有なので、登録している板の合計）。</summary>
        public long TriangleCount{get;private set;}

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(AsteriaShading shading,Material material,L.Transform viewer=null){
            this.m_Shading=shading;this.m_Material=material;this.m_Viewer=viewer;
        }

        /// <summary>実行時に作る描画の材質を、ビルド時の BRG 依存収集へ知らせます。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_Material!=null){destination.Add(this.m_Material);}
        }

        private void Start(){
            if(this.m_Shading==null||this.m_Material==null){
                Debug.LogError("[Asteria] スウォームの参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.rootPose=this.GetComponent<L.Transform>();
            this.model=new AsteriaSwarmModel(this.m_Shading.World);
            // BRG は登録の時点の Logical の位置を読むので、根を主星の位置へ置いてから登録する
            this.FollowStar(true);
            this.Build();
        }

        private void Build(){
            IReadOnlyList<AsteriaCollector> collectors=this.model.Collectors;
            for(int i=0;i<collectors.Count;i++){
                AsteriaCollector c=collectors[i];
                var owner=new GameObject("Collector"+i){hideFlags=HideFlags.DontSave};
                // Logical Transform は SetParent より先に付けます（祖先の検査のため）。
                var pose=owner.AddComponent<L.Transform>();
                owner.transform.SetParent(this.transform,false);
                pose.LocalPosition=AsteriaMath.Vector(c.X,c.Y,c.Z);
                // 板は XZ 平面で、上面の法線が +Y。主星へ向く法線を +Y に合わせ、法線まわりに roll だけ回す
                Quaternion toNormal=Quaternion.FromToRotation(Vector3.up,c.Normal)*Quaternion.AngleAxis(c.Roll*Mathf.Rad2Deg,Vector3.up);
                pose.LocalRotation=AsteriaMath.Rotation(toNormal);
                pose.SyncUnityTransform();
                owner.AddComponent<MeshFilter>();
                var renderer=owner.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=this.m_Material;
                renderer.shadowCastingMode=ShadowCastingMode.Off;
                renderer.receiveShadows=false;
                renderer.enabled=false;
                this.owners.Add(owner);
                this.handles.Add(default);
                this.registered.Add(false);
            }
            this.built=true;
        }

        private Mesh MeshFor(AsteriaCollector c){
            int broken=c.Broken?1:0;
            return this.meshes[c.Bucket,broken]??=this.model.BuildPlateMesh(this.model.BucketSize(c.Bucket),c.Broken,(uint)(c.Bucket*2+broken)+0x77u);
        }

        private void SetRegistered(int index,bool on){
            if(this.registered[index]==on){return;}
            GameObject owner=this.owners[index];
            var renderer=owner.GetComponent<MeshRenderer>();
            AsteriaCollector c=this.model.Collectors[index];
            if(on){
                Mesh mesh=this.MeshFor(c);
                owner.GetComponent<MeshFilter>().sharedMesh=mesh;
                renderer.enabled=true;
                this.handles[index]=RadialBatchRendererRegistry.Register(renderer);
                this.TriangleCount+=mesh.triangles.Length/3;this.ActiveCount++;
            }else{
                if(this.handles[index].IsValid){RadialBatchRendererRegistry.Unregister(this.handles[index]);}
                this.handles[index]=default;
                renderer.enabled=false;
                this.TriangleCount-=owner.GetComponent<MeshFilter>().sharedMesh.triangles.Length/3;this.ActiveCount--;
            }
            this.registered[index]=on;
        }

        /// <summary>
        /// 根が動いたあと（主星の向きが変わったあと）に、登録し直す。BRG は登録のあとの親の移動を追わないので、板を外して付け直す。
        /// </summary>
        private void Reregister(){
            for(int i=0;i<this.handles.Count;i++){
                if(!this.registered[i]){continue;}
                if(this.handles[i].IsValid){RadialBatchRendererRegistry.Unregister(this.handles[i]);}
                MeshRenderer renderer=this.owners[i].GetComponent<MeshRenderer>();
                this.owners[i].GetComponent<L.Transform>().SyncUnityTransform();
                this.handles[i]=RadialBatchRendererRegistry.Register(renderer);
            }
        }

        private void Update(){
            if(!this.built){return;}
            if(this.FollowStar(false)){this.Reregister();}
            this.UpdateVisibility();
        }

        /// <summary>カメラに近い板（対辺の RegisterRatio 倍より近い）だけを BRG へ登録する。遠い板は画素より小さく、描いても何も見えない。</summary>
        private void UpdateVisibility(){
            if(this.m_Viewer==null||!AsteriaMath.TryGetWorldPosition(this.m_Viewer.transform,out L.Position3 eye)||
               !AsteriaMath.TryGetWorldPosition(this.m_Shading.PlanetTransform,out L.Position3 center)||
               !AsteriaMath.TryDifference(eye,center,out double ex,out double ey,out double ez)){return;}
            Vector3 sun=this.lastSun;
            double d0=this.model.PlanetOrbitRadius;
            double sx=sun.x*d0-ex,sy=sun.y*d0-ey,sz=sun.z*d0-ez;
            IReadOnlyList<AsteriaCollector> collectors=this.model.Collectors;
            for(int i=0;i<collectors.Count;i++){
                AsteriaCollector c=collectors[i];
                double dx=sx+c.X,dy=sy+c.Y,dz=sz+c.Z;
                double ratio=Math.Sqrt(dx*dx+dy*dy+dz*dz)/c.FlatToFlat;
                bool on=this.registered[i]?ratio<UnregisterRatio:ratio<RegisterRatio;
                if(on!=this.registered[i]){this.SetRegistered(i,on);}
            }
        }

        /// <summary>主星の位置（惑星から見た向き × 軌道半長軸）へ根を置く。向きが変わっていなければ何もしない。</summary>
        private bool FollowStar(bool force){
            Vector3 sun=this.m_Shading.SunDirection;
            if(!force&&(sun-this.lastSun).sqrMagnitude<1e-10f){return false;}
            this.lastSun=sun;
            double d=this.model.PlanetOrbitRadius;
            this.rootPose.LocalPosition=AsteriaMath.Vector(sun.x*d,sun.y*d,sun.z*d);
            this.rootPose.SyncUnityTransform();
            return true;
        }

        /// <summary>集光板 index の主星の位置からの位置（天体座標、m）を、いまの主星の位置を足した惑星の中心からの位置で返す。</summary>
        public bool TryGetCollectorPosition(int index,out double x,out double y,out double z){
            x=y=z=0;
            if(this.model==null||index<0||index>=this.model.Collectors.Count){return false;}
            AsteriaCollector c=this.model.Collectors[index];
            Vector3 sun=this.lastSun;
            double d=this.model.PlanetOrbitRadius;
            x=sun.x*d+c.X;y=sun.y*d+c.Y;z=sun.z*d+c.Z;
            return true;
        }

        private void OnDestroy(){
            foreach(RadialBatchInstanceHandle handle in this.handles){if(handle.IsValid){RadialBatchRendererRegistry.Unregister(handle);}}
            this.handles.Clear();
            foreach(GameObject owner in this.owners){if(owner!=null){Destroy(owner);}}
            this.owners.Clear();
            foreach(Mesh mesh in this.meshes){if(mesh!=null){Destroy(mesh);}}
        }
    }
}
