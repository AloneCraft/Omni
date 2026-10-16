using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の Canyon（惑星の中心の Logical Transform、回転なし）に付き、メガキャニオンの近景（AsteriaCanyonModel）をカメラの近くの区間だけ
    /// 実行時に作ります（Scene には保存しない）。区間ごとに 2 つの層を持ちます。
    /// ・段（踏み面と垂直の段の壁）: 地表の材質（_AsteriaBody.y = 1）。軽いので遠くまで作り、地形（段の下の角を結ぶ斜面）の上に正確な段を重ねます。
    /// ・建物・導管・縁の壁・橋・列車: 名所の材質。
    /// 区間は AsteriaTileSet が Logical の子として置き、BRG に登録・解除します。遠くの峡谷は地形と地表のシェーダーが描きます。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaCanyon:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>1 フレームに作る区間の数（段と建物を合わせて）。</summary>
        public const int SegmentsPerFrame=1;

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
            public bool Terrace;
            public AsteriaTileSet Tiles;
            public readonly List<int> Wanted=new();
        }

        private Camera m_ViewerCamera;
        private AsteriaCanyonModel m_Model;
        private readonly Layer m_Terraces=new(){Name="CanyonTerraces",BuildRange=60000,ReleaseRange=66000,MaximumDistance=80000,MaximumAltitude=150000,Terrace=true};
        private readonly Layer m_Structures=new(){Name="CanyonStructures",BuildRange=30000,ReleaseRange=34000,MaximumDistance=40000,MaximumAltitude=60000};
        private readonly List<long> m_Release=new();

        /// <summary>作った区間の数（段と建物の層の合計）。</summary>
        public int SegmentCount=>(this.m_Terraces.Tiles?.Count??0)+(this.m_Structures.Tiles?.Count??0);
        /// <summary>まだ作っていない、カメラの近くの区間の数（撮影の待ちに使います）。</summary>
        public int PendingCount{get;private set;}
        /// <summary>作った区間の頂点の合計（診断用）。</summary>
        public int VertexCount=>(this.m_Terraces.Tiles?.VertexCount??0)+(this.m_Structures.Tiles?.VertexCount??0);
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
            this.m_Terraces.Tiles=new AsteriaTileSet(this.transform,this.m_Terraces.Name,this.m_TerraceMaterial);
            this.m_Structures.Tiles=new AsteriaTileSet(this.transform,this.m_Structures.Name,this.m_Material);
            this.m_ViewerCamera=this.m_Viewer.GetComponent<Camera>();
        }

        private void Update(){
            if(this.m_Model==null){return;}
            this.m_Terraces.Tiles.Flush(false);
            this.m_Structures.Tiles.Flush(false);
            bool located=this.TryViewer(out double along,out double distance,out double altitude);
            double scale=AsteriaViewScale.Factor(this.m_ViewerCamera);
            this.Plan(this.m_Terraces,located,along,distance,altitude,scale);
            this.Plan(this.m_Structures,located,along,distance,altitude,scale);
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
        private void Plan(Layer layer,bool located,double along,double distance,double altitude,double scale){
            layer.Wanted.Clear();
            // 範囲は視野角 70°・画面の高さ 1080 画素の基準の値に、AsteriaViewScale の倍率を掛けたもの
            double buildRange=layer.BuildRange*scale,releaseRange=layer.ReleaseRange*scale;
            bool near=located&&distance<=layer.MaximumDistance*scale&&altitude<=layer.MaximumAltitude*scale;
            if(near){
                int first=Math.Max(0,(int)Math.Floor((along-buildRange)/AsteriaCanyonModel.SegmentLength));
                int last=Math.Min(this.m_Model.SegmentCount-1,(int)Math.Floor((along+buildRange)/AsteriaCanyonModel.SegmentLength));
                for(int i=first;i<=last;i++){if(!layer.Tiles.Contains(i)){layer.Wanted.Add(i);}}
                layer.Wanted.Sort((a,b)=>Math.Abs(Center(a)-along).CompareTo(Math.Abs(Center(b)-along)));
            }
            this.m_Release.Clear();
            foreach(long key in layer.Tiles.Keys){
                if(!near||Math.Abs(Center((int)key)-along)>releaseRange){this.m_Release.Add(key);}
            }
            foreach(long key in this.m_Release){layer.Tiles.Release(key);}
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
            AsteriaLocalFrame frame;
            AsteriaMeshKit kit=layer.Terrace?this.m_Model.BuildTerraces(index,out frame):this.m_Model.Build(index,out frame);
            Mesh mesh=kit.Build("Asteria"+layer.Name+index,0);
            if(layer.Terrace){
                // 地表のシェーダーは分割・統合の補間の値（UV3・UV4）を読むので、補間なし（0）を明示します
                var zero=new Vector4[mesh.vertexCount];
                mesh.SetUVs(3,zero);
                mesh.SetUVs(4,zero);
            }
            layer.Tiles.Add(index,frame.X,frame.Y,frame.Z,frame.Rotation,mesh);
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        private void OnDestroy(){
            this.m_Terraces.Tiles?.Clear();
            this.m_Structures.Tiles?.Clear();
        }
    }
}
