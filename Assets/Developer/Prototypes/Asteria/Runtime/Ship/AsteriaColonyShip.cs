using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.VirtualObject;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// 移民船ハルカ（全長 197 m、減速の姿勢に固定。DevelopmentDocs/Plans/AsteriaDesign.md「移民船」）。Asteria.unity の ColonyShip（Logical Transform）に付き、
    /// AsteriaShipBaker が結合した LOD ごと・材質ごとのメッシュを BRG へ登録して描く。表現の段は画面上の大きさ（画素）で選ぶ（VirtualObjectSelector。
    /// Virtual Object の R2）: 段 0 = 描かない（遠景。星に混ざる大きさ）、段 1 = LOD2（約 35,000 三角形）、段 2 = LOD1（約 88,000 三角形）。
    /// 段を替えるときは、新しい段を登録してから古い段を外す（メッシュは資産なので破棄しない。GameObject だけ 30 フレーム後に破棄）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaColonyShip:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>1 つの段（LOD）の材質ごとのメッシュ。meshes[i] を materials[i] で描く。</summary>
        [Serializable]
        public sealed class Level{
            public Mesh[] Meshes=Array.Empty<Mesh>();
            public Material[] Materials=Array.Empty<Material>();
        }

        /// <summary>段 1 へ上がる画素の大きさ（船の外接球の直径）と、段 2 へ上がる大きさ。</summary>
        public const double EnterLod2Pixels=6,EnterLod1Pixels=240;
        /// <summary>外接球の半径（m）。全長 197 m の半分に、ポッドの張り出しを足す。</summary>
        public const double BoundingRadius=102;
        private const int DeferredDestructionFrames=30;

        [SerializeField]private Level[] m_Levels=Array.Empty<Level>();
        [SerializeField]private L.Transform m_Viewer;

        private readonly VirtualObjectSelector m_Selector=new(new[]{EnterLod2Pixels,EnterLod1Pixels},1.25);
        private readonly List<(GameObject Owner,RadialBatchInstanceHandle Handle,MeshRenderer Renderer)> m_Active=new();
        private readonly Queue<(int Frame,GameObject Owner)> m_Deferred=new();
        private Camera m_ViewerCamera;
        private int m_Level;

        /// <summary>いまの段（0 = 描かない、1 = LOD2、2 = LOD1）。</summary>
        public int CurrentLevel=>this.m_Level;
        /// <summary>いま描いている三角形の数（診断用）。</summary>
        public int TriangleCount{get;private set;}
        /// <summary>直近に求めた、船の画面上の大きさ（画素）。</summary>
        public double LastPixels{get;private set;}

        /// <summary>AsteriaSceneBuilder から参照を設定します。levels[0] が段 1（LOD2）、levels[1] が段 2（LOD1）。</summary>
        public void Configure(Level[] levels,L.Transform viewer){
            this.m_Levels=levels??Array.Empty<Level>();
            this.m_Viewer=viewer;
        }

        /// <summary>実行時に作る描画の材質を、ビルド時の BRG 依存収集へ知らせます。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            foreach(Level level in this.m_Levels){
                foreach(Material material in level.Materials){if(material!=null&&!destination.Contains(material)){destination.Add(material);}}
            }
        }

        private void Start(){
            if(this.m_Levels.Length<2||this.m_Viewer==null){
                Debug.LogError("[Asteria] 移民船の参照が不足しています。AsteriaShipBaker と AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.m_ViewerCamera=this.m_Viewer.GetComponent<Camera>();
        }

        private void Update(){
            while(this.m_Deferred.Count>0&&this.m_Deferred.Peek().Frame<=Time.frameCount){
                GameObject owner=this.m_Deferred.Dequeue().Owner;
                if(owner!=null){Destroy(owner);}
            }
            Camera camera=this.m_ViewerCamera;
            if(camera==null||!AsteriaMath.TryGetWorldPosition(this.m_Viewer.transform,out L.Position3 eye)||
               !AsteriaMath.TryGetWorldPosition(this.transform,out L.Position3 ship)||
               !AsteriaMath.TryDifference(eye,ship,out double x,out double y,out double z)){return;}
            double distance=Math.Sqrt(x*x+y*y+z*z);
            double height=AsteriaViewScale.ScreenHeight(camera);
            this.LastPixels=VirtualObjectSelector.ProjectedPixels(BoundingRadius,distance,camera.fieldOfView*Math.PI/180,height>0?height:1080);
            int next=this.m_Selector.Select(this.LastPixels,this.m_Level);
            if(next!=this.m_Level){this.SwitchTo(next);}
        }

        private void SwitchTo(int level){
            // 新しい段を先に登録してから、古い段を外す（切り替えの間に船が消えない）
            var created=new List<(GameObject,RadialBatchInstanceHandle,MeshRenderer)>();
            int triangles=0;
            if(level>0){
                Level data=this.m_Levels[level-1];
                for(int i=0;i<data.Meshes.Length;i++){
                    if(data.Meshes[i]==null||data.Materials[i]==null){continue;}
                    var owner=new GameObject("Ship_L"+level+"_"+i){hideFlags=HideFlags.DontSave};
                    // Logical Transform は SetParent より先に付けます（祖先の検査のため）。
                    var pose=owner.AddComponent<L.Transform>();
                    owner.transform.SetParent(this.transform,false);
                    pose.LocalPosition=L.Vector3.Zero;
                    pose.LocalRotation=L.Quaternion.Identity;
                    pose.SyncUnityTransform();
                    owner.AddComponent<MeshFilter>().sharedMesh=data.Meshes[i];
                    var renderer=owner.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial=data.Materials[i];
                    renderer.shadowCastingMode=ShadowCastingMode.Off;
                    renderer.receiveShadows=false;
                    created.Add((owner,RadialBatchRendererRegistry.Register(renderer),renderer));
                    triangles+=(int)(data.Meshes[i].GetIndexCount(0)/3);
                }
            }
            foreach(var old in this.m_Active){
                if(old.Handle.IsValid){RadialBatchRendererRegistry.Unregister(old.Handle);}
                if(old.Renderer!=null){old.Renderer.enabled=false;}
                this.m_Deferred.Enqueue((Time.frameCount+DeferredDestructionFrames,old.Owner));
            }
            this.m_Active.Clear();
            this.m_Active.AddRange(created);
            this.m_Level=level;
            this.TriangleCount=triangles;
        }

        private void OnDestroy(){
            foreach(var item in this.m_Active){if(item.Handle.IsValid){RadialBatchRendererRegistry.Unregister(item.Handle);}}
            this.m_Active.Clear();
        }
    }
}
