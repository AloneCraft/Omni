using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// 送電中継（A4）の描画。惑星から主星の向きへ 231 万 km（寸法表 swarm.relay）に、幅 40 km の格子状の板（スウォームの集光板と同じ形。上面は主星を向く）を置き、
    /// 板の中心から惑星の北極の中枢（基準半径 + 6 km、中央のドームの頂）まで、発光の細い管（AsteriaRelayModel の 40 区間）を引く。
    /// 板の位置は、惑星から見た主星の向き（AsteriaShading.SunDirection）× 距離。向きが変わったら（主星の時刻を替えたとき）板と管を置き直す（管の長さが変わるのでメッシュも作り直す）。
    /// 視点が板から 6,000 万 m 以内に入ったときだけ BRG へ登録する（それより遠いと、板は 0.5 画素より小さい。9,000 万 m を超えたら外す）。
    /// 材質は集光板と同じ（AsteriaStructure の Kind 3・y = 3。板は部位 9・10、管は部位 16）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaRelay:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>登録する距離と外す距離（板の中心から視点まで、m）。</summary>
        public const double RegisterDistance=6e7,UnregisterDistance=9e7;
        /// <summary>管の終点: 北極の中枢の中央のドームの頂（基準半径からの高さ m。寸法表 polarHub.centralDome.height）。</summary>
        public const double HubHeight=6000;

        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Material m_Material;
        [SerializeField]private L.Transform m_Viewer;

        private AsteriaSwarmModel plateModel;
        private double distance,plateSize;
        private Mesh plateMesh;
        private readonly List<Mesh> beamMeshes=new();
        private readonly List<GameObject> owners=new();
        private readonly List<RadialBatchInstanceHandle> handles=new();
        private Vector3 lastSun=Vector3.zero;
        private bool registered,built;
        private AsteriaBeamSegment[] segments=Array.Empty<AsteriaBeamSegment>();

        /// <summary>登録しているか（視点が近い）。</summary>
        public bool Registered=>this.registered;
        /// <summary>板の中心の位置（惑星の中心から、天体座標、m）。置いたあと。</summary>
        public double RelayX{get;private set;}
        public double RelayY{get;private set;}
        public double RelayZ{get;private set;}
        /// <summary>ビームの全長（m）。</summary>
        public double BeamLength{get;private set;}
        /// <summary>板の中心から主星へ向かう単位ベクトル（板の上面の法線）。</summary>
        public Vector3 Normal=>this.lastSun;
        /// <summary>板の幅（対辺、m）。</summary>
        public double PlateSize=>this.plateSize;

        public void Configure(AsteriaShading shading,Material material,L.Transform viewer){
            this.m_Shading=shading;this.m_Material=material;this.m_Viewer=viewer;
        }

        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_Material!=null){destination.Add(this.m_Material);}
        }

        private void Start(){
            if(this.m_Shading==null||this.m_Material==null){
                Debug.LogError("[Asteria] 送電中継の参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            AsteriaNode relay=this.m_Shading.World.Node("swarm").Child("relay");
            this.distance=relay.Child("distanceFromPlanet").Number("value");
            this.plateSize=relay.Number("arraySize");
            this.plateModel=new AsteriaSwarmModel(this.m_Shading.World);
            this.plateMesh=this.plateModel.BuildPlateMesh(this.plateSize,false,0x5E1Au);
            for(int i=0;i<=AsteriaRelayModel.SegmentCount;i++){
                var owner=new GameObject(i==0?"RelayPlate":"RelayBeam"+(i-1)){hideFlags=HideFlags.DontSave};
                // Logical Transform は SetParent より先に付けます（祖先の検査のため）。
                var pose=owner.AddComponent<L.Transform>();
                owner.transform.SetParent(this.transform,false);
                pose.LocalPosition=L.Vector3.Zero;
                pose.LocalRotation=L.Quaternion.Identity;
                pose.SyncUnityTransform();
                owner.AddComponent<MeshFilter>();
                var renderer=owner.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=this.m_Material;
                renderer.shadowCastingMode=ShadowCastingMode.Off;
                renderer.receiveShadows=false;
                renderer.enabled=false;
                this.owners.Add(owner);
                this.handles.Add(default);
            }
            this.built=true;
            this.Layout();
        }

        /// <summary>板と管を、いまの主星の向きに合わせて置く（メッシュを作り直す）。登録していれば登録し直す。</summary>
        private void Layout(){
            bool wasRegistered=this.registered;
            this.SetRegistered(false);
            Vector3 sun=this.m_Shading.SunDirection;
            this.lastSun=sun;
            double rx=sun.x*this.distance,ry=sun.y*this.distance,rz=sun.z*this.distance;
            this.RelayX=rx;this.RelayY=ry;this.RelayZ=rz;
            double hubZ=this.m_Shading.Layout.Radius+HubHeight;
            double dx=0-rx,dy=0-ry,dz=hubZ-rz;
            double length=Math.Sqrt(dx*dx+dy*dy+dz*dz);
            this.BeamLength=length;
            Vector3 dir=new((float)(dx/length),(float)(dy/length),(float)(dz/length));
            // 板: 上面の法線 +Y を主星の向きへ
            this.Pose(0,rx,ry,rz,Quaternion.FromToRotation(Vector3.up,sun));
            this.segments=AsteriaRelayModel.Segments(length);
            foreach(Mesh old in this.beamMeshes){if(old!=null){Destroy(old);}}
            this.beamMeshes.Clear();
            Quaternion beamRotation=Quaternion.LookRotation(dir,Mathf.Abs(Vector3.Dot(dir,Vector3.forward))>0.9f?Vector3.up:Vector3.forward);
            for(int i=0;i<this.segments.Length;i++){
                AsteriaBeamSegment s=this.segments[i];
                this.beamMeshes.Add(AsteriaRelayModel.BuildSegmentMesh(s));
                double middle=s.Start+s.Length*0.5;
                this.Pose(i+1,rx+dir.x*middle,ry+dir.y*middle,rz+dir.z*middle,beamRotation);
            }
            if(wasRegistered){this.SetRegistered(true);}
        }

        private void Pose(int ownerIndex,double x,double y,double z,Quaternion rotation){
            var pose=this.owners[ownerIndex].GetComponent<L.Transform>();
            pose.LocalPosition=AsteriaMath.Vector(x,y,z);
            pose.LocalRotation=AsteriaMath.Rotation(rotation);
            pose.SyncUnityTransform();
        }

        private void SetRegistered(bool on){
            if(this.registered==on||!this.built){return;}
            for(int i=0;i<this.owners.Count;i++){
                var renderer=this.owners[i].GetComponent<MeshRenderer>();
                if(on){
                    this.owners[i].GetComponent<MeshFilter>().sharedMesh=i==0?this.plateMesh:this.beamMeshes[i-1];
                    renderer.enabled=true;
                    this.handles[i]=RadialBatchRendererRegistry.Register(renderer);
                }else{
                    if(this.handles[i].IsValid){RadialBatchRendererRegistry.Unregister(this.handles[i]);}
                    this.handles[i]=default;
                    renderer.enabled=false;
                }
            }
            this.registered=on;
        }

        private void Update(){
            if(!this.built){return;}
            if((this.m_Shading.SunDirection-this.lastSun).sqrMagnitude>1e-10f){this.Layout();}
            if(this.m_Viewer==null||!AsteriaMath.TryGetWorldPosition(this.m_Viewer.transform,out L.Position3 eye)||
               !AsteriaMath.TryGetWorldPosition(this.m_Shading.PlanetTransform,out L.Position3 center)||
               !AsteriaMath.TryDifference(eye,center,out double ex,out double ey,out double ez)){return;}
            double dx=ex-this.RelayX,dy=ey-this.RelayY,dz=ez-this.RelayZ;
            double d=Math.Sqrt(dx*dx+dy*dy+dz*dz);
            bool on=this.registered?d<UnregisterDistance:d<RegisterDistance;
            if(on!=this.registered){this.SetRegistered(on);}
        }

        private void OnDestroy(){
            this.SetRegistered(false);
            foreach(GameObject owner in this.owners){if(owner!=null){Destroy(owner);}}
            this.owners.Clear();
            if(this.plateMesh!=null){Destroy(this.plateMesh);}
            foreach(Mesh mesh in this.beamMeshes){if(mesh!=null){Destroy(mesh);}}
        }
    }
}
