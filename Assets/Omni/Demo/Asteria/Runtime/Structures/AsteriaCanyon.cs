using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の Canyon（惑星の中心の Logical Transform、回転なし）に付き、メガキャニオンの近景（AsteriaCanyonModel）をカメラの近くの区間だけ
    /// 実行時に作ります（Scene には保存しない）。区間ごとに 2 つの層を持ちます。
    /// ・段（踏み面と垂直の段の壁）: 地表の材質（_AsteriaBody.y = 1）。軽いので遠くまで作り、地形（段の下の角を結ぶ斜面）の上に正確な段を重ねます。
    /// ・建物・導管・縁の壁・橋・列車: 名所の材質。
    /// 区間ごとに Logical の子を置いてメッシュを BRG に登録し、離れた区間は登録を解除して、数フレーム後に破棄します
    /// （PlanetSurfaceLod.DeferRendererDestruction と同じく、解除と同じフレームの破棄を避ける）。遠くの峡谷は地形と地表のシェーダーが描きます。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaCanyon:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>1 フレームに作る区間の数（段と建物を合わせて）。</summary>
        public const int SegmentsPerFrame=1;
        private const int DeferredDestructionFrames=30;

        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Material m_Material;
        [SerializeField]private Material m_TerraceMaterial;
        [SerializeField]private L.Transform m_Viewer;

        /// <summary>
        /// 層ごとの作る範囲。経路に沿ったカメラからの距離（作る・片付ける。片付ける方を広くして、境目で作り直しを繰り返さない）と、
        /// カメラの峡谷の中心線からの距離・高さの上限（m）。
        /// </summary>
        private sealed class Layer{
            public string Name;
            public double BuildRange,ReleaseRange,MaximumDistance,MaximumAltitude;
            public readonly Dictionary<int,Segment> Segments=new();
            public readonly List<int> Wanted=new();
            public bool Terrace;
        }

        private sealed class Segment{
            public GameObject Owner;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public RadialBatchInstanceHandle Handle;
        }

        private AsteriaCanyonModel m_Model;
        private readonly Layer m_Terraces=new(){Name="CanyonTerraces",BuildRange=60000,ReleaseRange=66000,MaximumDistance=80000,MaximumAltitude=150000,Terrace=true};
        private readonly Layer m_Structures=new(){Name="CanyonStructures",BuildRange=30000,ReleaseRange=34000,MaximumDistance=40000,MaximumAltitude=60000};
        private readonly Queue<(int Frame,GameObject Owner,Mesh Mesh)> m_Deferred=new();
        private readonly List<int> m_Release=new();

        /// <summary>作った区間の数（段と建物の層の合計）。</summary>
        public int SegmentCount=>this.m_Terraces.Segments.Count+this.m_Structures.Segments.Count;
        /// <summary>まだ作っていない、カメラの近くの区間の数（撮影の待ちに使います）。</summary>
        public int PendingCount{get;private set;}
        /// <summary>作った区間の頂点の合計（診断用）。</summary>
        public int VertexCount{get;private set;}
        /// <summary>最後に区間を 1 つ作るのにかかった時間（ミリ秒、診断用）。</summary>
        public double LastBuildMilliseconds{get;private set;}

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(AsteriaShading shading,Material material,Material terraceMaterial,L.Transform viewer){
            this.m_Shading=shading;
            this.m_Material=material;
            this.m_TerraceMaterial=terraceMaterial;
            this.m_Viewer=viewer;
        }

        /// <summary>実行時に作る区間の材質を、ビルド時の BRG 依存収集へ知らせます。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_Material!=null){destination.Add(this.m_Material);}
            if(this.m_TerraceMaterial!=null){destination.Add(this.m_TerraceMaterial);}
        }

        private void Start(){
            if(this.m_Shading==null||this.m_Material==null||this.m_TerraceMaterial==null||this.m_Viewer==null){
                Debug.LogError("[Asteria] 峡谷の参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            this.m_Model=new AsteriaCanyonModel(this.m_Shading.World,this.m_Shading.Layout,new AsteriaHeightSource(this.m_Shading.World,this.m_Shading.Layout));
        }

        private void Update(){
            this.FlushDeferred(false);
            if(this.m_Model==null){return;}
            bool located=this.TryViewer(out double along,out double distance,out double altitude);
            this.Plan(this.m_Terraces,located,along,distance,altitude);
            this.Plan(this.m_Structures,located,along,distance,altitude);
            int built=0;
            while(built<SegmentsPerFrame){
                // 段と建物のうち、カメラに近い区間から（同じ距離なら段を先に）
                int t=this.m_Terraces.Wanted.Count>0?this.m_Terraces.Wanted[0]:-1;
                int s=this.m_Structures.Wanted.Count>0?this.m_Structures.Wanted[0]:-1;
                if(t<0&&s<0){break;}
                bool terrace=s<0||(t>=0&&Math.Abs(Center(t)-along)<=Math.Abs(Center(s)-along));
                Layer layer=terrace?this.m_Terraces:this.m_Structures;
                this.Create(layer,layer.Wanted[0]);
                layer.Wanted.RemoveAt(0);
                built++;
            }
            this.PendingCount=this.m_Terraces.Wanted.Count+this.m_Structures.Wanted.Count;
        }

        /// <summary>層の作る区間（カメラに近い順）と片付ける区間を決め、片付けます。</summary>
        private void Plan(Layer layer,bool located,double along,double distance,double altitude){
            layer.Wanted.Clear();
            bool near=located&&distance<=layer.MaximumDistance&&altitude<=layer.MaximumAltitude;
            if(near){
                int first=Math.Max(0,(int)Math.Floor((along-layer.BuildRange)/AsteriaCanyonModel.SegmentLength));
                int last=Math.Min(this.m_Model.SegmentCount-1,(int)Math.Floor((along+layer.BuildRange)/AsteriaCanyonModel.SegmentLength));
                for(int i=first;i<=last;i++){if(!layer.Segments.ContainsKey(i)){layer.Wanted.Add(i);}}
                layer.Wanted.Sort((a,b)=>Math.Abs(Center(a)-along).CompareTo(Math.Abs(Center(b)-along)));
            }
            this.m_Release.Clear();
            foreach(KeyValuePair<int,Segment> pair in layer.Segments){
                if(!near||Math.Abs(Center(pair.Key)-along)>layer.ReleaseRange){this.m_Release.Add(pair.Key);}
            }
            foreach(int index in this.m_Release){this.Release(layer,index);}
        }

        private static double Center(int index)=>(index+0.5)*AsteriaCanyonModel.SegmentLength;

        /// <summary>経路に沿ったカメラの位置、峡谷の中心線からの距離、高さ（基準半径から）。</summary>
        private bool TryViewer(out double along,out double distance,out double altitude){
            along=0;distance=double.PositiveInfinity;altitude=double.PositiveInfinity;
            if(!AsteriaMath.TryGetWorldPosition(this.m_Viewer.transform,out L.Position3 eye)||
               !AsteriaMath.TryGetWorldPosition(this.transform,out L.Position3 center)||
               !AsteriaMath.TryDifference(eye,center,out double x,out double y,out double z)){return false;}
            double r=Math.Sqrt(x*x+y*y+z*z);
            if(!(r>0)){return false;}
            altitude=r-this.m_Shading.Layout.Radius;
            AsteriaFrames.BodyToLayout(x/r,y/r,z/r,out double lx,out double ly,out double lz);
            distance=this.m_Shading.Layout.CanyonProject(lx,ly,lz,out along);
            return true;
        }

        private void Create(Layer layer,int index){
            var watch=System.Diagnostics.Stopwatch.StartNew();
            AsteriaCanyonModel.Frame frame;
            AsteriaMeshKit kit=layer.Terrace?this.m_Model.BuildTerraces(index,out frame):this.m_Model.Build(index,out frame);
            Mesh mesh=kit.Build("Asteria"+layer.Name+index,0);
            if(layer.Terrace){
                // 地表のシェーダーは分割・統合の補間の値（UV3・UV4）を読むので、補間なし（0）を明示します
                var zero=new Vector4[mesh.vertexCount];
                mesh.SetUVs(3,zero);
                mesh.SetUVs(4,zero);
            }
            var owner=new GameObject(layer.Name+index){hideFlags=HideFlags.DontSave};
            // Logical Transform は SetParent より先に付けます（祖先の検査のため）。
            var pose=owner.AddComponent<L.Transform>();
            owner.transform.SetParent(this.transform,false);
            pose.LocalPosition=AsteriaMath.Vector(frame.X,frame.Y,frame.Z);
            pose.LocalRotation=AsteriaMath.Rotation(frame.Rotation);
            pose.SyncUnityTransform();
            owner.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=layer.Terrace?this.m_TerraceMaterial:this.m_Material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            var segment=new Segment{Owner=owner,Mesh=mesh,Renderer=renderer};
            // 頂点の無い区間（経路の端の段）は登録しません
            if(mesh.vertexCount>0){segment.Handle=RadialBatchRendererRegistry.Register(renderer);}
            else{renderer.enabled=false;}
            layer.Segments.Add(index,segment);
            this.VertexCount+=mesh.vertexCount;
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        private void Release(Layer layer,int index){
            if(!layer.Segments.TryGetValue(index,out Segment segment)){return;}
            layer.Segments.Remove(index);
            if(segment.Handle.IsValid){RadialBatchRendererRegistry.Unregister(segment.Handle);}
            if(segment.Mesh!=null){this.VertexCount-=segment.Mesh.vertexCount;}
            if(segment.Renderer!=null){segment.Renderer.enabled=false;}
            this.m_Deferred.Enqueue((Time.frameCount+DeferredDestructionFrames,segment.Owner,segment.Mesh));
        }

        private void FlushDeferred(bool force){
            while(this.m_Deferred.Count>0&&(force||this.m_Deferred.Peek().Frame<=Time.frameCount)){
                var pending=this.m_Deferred.Dequeue();
                if(pending.Owner!=null){Destroy(pending.Owner);}
                if(pending.Mesh!=null){Destroy(pending.Mesh);}
            }
        }

        private void OnDestroy(){
            foreach(Layer layer in new[]{this.m_Terraces,this.m_Structures}){
                foreach(int index in new List<int>(layer.Segments.Keys)){this.Release(layer,index);}
            }
            this.FlushDeferred(true);
        }
    }
}
