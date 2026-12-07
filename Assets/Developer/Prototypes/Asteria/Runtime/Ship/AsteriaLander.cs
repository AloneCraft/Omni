using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// 着陸艇（全長 18 m。AsteriaLanderModel の手続きのメッシュ）。Asteria.unity の Lander（Logical Transform、原点）に付き、機体と噴射を BRG へ登録して描く。
    /// 位置と向きは物語の進行（AsteriaStoryDirector）が毎フレーム Place で与える（惑星の中心からの天体座標、倍精度）。動かすときは Logical の位置を書いて SyncUnityTransform し、
    /// BRG へ Transform の更新を知らせる。噴射（不透明な発光の殻）は、強さが 0 のときは登録を外す（消せないので）。
    /// 機首の赤熱と噴射の強さは、シェーダーの大域値 _AsteriaLanderGlow（x = 赤熱、y = 噴射）で渡す。着陸艇の材質は名所と同じ（AsteriaStructure。部位 11〜15）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaLander:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        private static readonly int GlowId=Shader.PropertyToID("_AsteriaLanderGlow");
        /// <summary>この強さより弱い噴射は描かない。</summary>
        public const float PlumeThreshold=0.02f;

        [SerializeField]private Material m_Material;

        private GameObject bodyOwner,plumeOwner,liftOwner;
        private RadialBatchInstanceHandle bodyHandle,plumeHandle,liftHandle;
        private Mesh bodyMesh,plumeMesh,liftMesh;
        private bool plumeRegistered,liftRegistered;

        /// <summary>いま描いているか。</summary>
        public bool Visible{get;private set;}
        public float Heat{get;private set;}
        public float Thrust{get;private set;}
        /// <summary>下向きの逆噴射の強さ（着陸の最後）。</summary>
        public float Lift{get;private set;}
        /// <summary>最後に置いた位置（惑星の中心から、天体座標、m）。</summary>
        public Vector3 LastPosition{get;private set;}
        public double LastX{get;private set;}
        public double LastY{get;private set;}
        public double LastZ{get;private set;}
        /// <summary>機体の三角形の数（診断用。描き始めたあと）。</summary>
        public int TriangleCount{get;private set;}

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(Material material){this.m_Material=material;}

        /// <summary>実行時に作る描画の材質を、ビルド時の BRG 依存収集へ知らせます。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_Material!=null){destination.Add(this.m_Material);}
        }

        /// <summary>
        /// 着陸艇を位置 (x, y, z)（惑星の中心から、天体座標、m）に、向き rotation（局所の +Z が機首、+Y が上）で置く。heat は機首の赤熱 0..1、thrust は噴射の強さ 0..1。
        /// </summary>
        public void Place(double x,double y,double z,Quaternion rotation,float heat,float thrust,float lift=0f){
            if(this.m_Material==null){return;}
            this.EnsureBody();
            this.Heat=Mathf.Clamp01(heat);this.Thrust=Mathf.Clamp01(thrust);this.Lift=Mathf.Clamp01(lift);
            this.LastX=x;this.LastY=y;this.LastZ=z;this.LastPosition=new Vector3((float)x,(float)y,(float)z);
            Shader.SetGlobalVector(GlowId,new Vector4(this.Heat,this.Thrust,this.Lift,0));
            Move(this.bodyOwner,this.bodyHandle,x,y,z,rotation);
            bool wantPlume=this.Thrust>PlumeThreshold;
            if(wantPlume&&!this.plumeRegistered){this.RegisterPlume();}
            else if(!wantPlume&&this.plumeRegistered){this.UnregisterPlume();}
            if(this.plumeRegistered){Move(this.plumeOwner,this.plumeHandle,x,y,z,rotation);}
            bool wantLift=this.Lift>PlumeThreshold;
            if(wantLift&&!this.liftRegistered){this.RegisterLift();}
            else if(!wantLift&&this.liftRegistered){this.UnregisterLift();}
            if(this.liftRegistered){Move(this.liftOwner,this.liftHandle,x,y,z,rotation);}
            this.Visible=true;
        }

        /// <summary>描かない（登録を外す）。</summary>
        public void Hide(){
            if(!this.Visible){return;}
            this.Visible=false;
            this.UnregisterPlume();
            this.UnregisterLift();
            if(this.bodyHandle.IsValid){RadialBatchRendererRegistry.Unregister(this.bodyHandle);}
            this.bodyHandle=default;
            if(this.bodyOwner!=null){this.bodyOwner.GetComponent<MeshRenderer>().enabled=false;}
        }

        private static void Move(GameObject owner,RadialBatchInstanceHandle handle,double x,double y,double z,Quaternion rotation){
            var pose=owner.GetComponent<L.Transform>();
            pose.LocalPosition=AsteriaMath.Vector(x,y,z);
            pose.LocalRotation=AsteriaMath.Rotation(rotation);
            pose.SyncUnityTransform();
            if(handle.IsValid){RadialBatchRendererRegistry.MarkDirty(handle,RadialBatchDirtyFlags.Transform);}
        }

        private GameObject NewOwner(string name,Mesh mesh){
            var owner=new GameObject(name){hideFlags=HideFlags.DontSave};
            // Logical Transform は SetParent より先に付けます（祖先の検査のため）。
            var pose=owner.AddComponent<L.Transform>();
            owner.transform.SetParent(this.transform,false);
            pose.LocalPosition=L.Vector3.Zero;
            pose.LocalRotation=L.Quaternion.Identity;
            pose.SyncUnityTransform();
            owner.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=this.m_Material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            return owner;
        }

        private void EnsureBody(){
            if(this.bodyMesh==null){this.bodyMesh=AsteriaLanderModel.BuildBody();this.TriangleCount=(int)(this.bodyMesh.GetIndexCount(0)/3);}
            if(this.bodyOwner==null){this.bodyOwner=this.NewOwner("LanderBody",this.bodyMesh);}
            var renderer=this.bodyOwner.GetComponent<MeshRenderer>();
            if(!this.bodyHandle.IsValid){
                renderer.enabled=true;
                this.bodyHandle=RadialBatchRendererRegistry.Register(renderer);
            }
        }

        private void RegisterPlume(){
            if(this.plumeMesh==null){this.plumeMesh=AsteriaLanderModel.BuildPlume();}
            if(this.plumeOwner==null){this.plumeOwner=this.NewOwner("LanderPlume",this.plumeMesh);}
            var renderer=this.plumeOwner.GetComponent<MeshRenderer>();
            renderer.enabled=true;
            this.plumeHandle=RadialBatchRendererRegistry.Register(renderer);
            this.plumeRegistered=true;
        }

        private void RegisterLift(){
            if(this.liftMesh==null){this.liftMesh=AsteriaLanderModel.BuildLiftPlume();}
            if(this.liftOwner==null){this.liftOwner=this.NewOwner("LanderLiftPlume",this.liftMesh);}
            var renderer=this.liftOwner.GetComponent<MeshRenderer>();
            renderer.enabled=true;
            this.liftHandle=RadialBatchRendererRegistry.Register(renderer);
            this.liftRegistered=true;
        }

        private void UnregisterLift(){
            if(!this.liftRegistered){return;}
            if(this.liftHandle.IsValid){RadialBatchRendererRegistry.Unregister(this.liftHandle);}
            this.liftHandle=default;
            if(this.liftOwner!=null){this.liftOwner.GetComponent<MeshRenderer>().enabled=false;}
            this.liftRegistered=false;
        }

        private void UnregisterPlume(){
            if(!this.plumeRegistered){return;}
            if(this.plumeHandle.IsValid){RadialBatchRendererRegistry.Unregister(this.plumeHandle);}
            this.plumeHandle=default;
            if(this.plumeOwner!=null){this.plumeOwner.GetComponent<MeshRenderer>().enabled=false;}
            this.plumeRegistered=false;
        }

        private void OnDestroy(){
            this.UnregisterPlume();
            this.UnregisterLift();
            if(this.bodyHandle.IsValid){RadialBatchRendererRegistry.Unregister(this.bodyHandle);}
            if(this.liftMesh!=null){Destroy(this.liftMesh);}
            if(this.bodyMesh!=null){Destroy(this.bodyMesh);}
            if(this.plumeMesh!=null){Destroy(this.plumeMesh);}
            Shader.SetGlobalVector(GlowId,Vector4.zero);
        }
    }
}
