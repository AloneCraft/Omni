using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// 地表の材質のシェーダーは場面の材質から参照されるが、名前でも探す(材質が無いときの理由を出すため)。
[assembly:Omni.OmniRuntimeShaderLookup(Omni.Earth2.Earth2Surface.TerrainShaderName,"Earth2 の地表(Earth2Surface)が、区画のインスタンス描画に使う")]

namespace Omni.Earth2{
    /// <summary>地表の診断の表示。</summary>
    public enum Earth2DebugView{
        /// <summary>通常の色と光。</summary>
        None=0,
        /// <summary>区画ごとの色分け(段で色相、区画ごとに明るさ)。</summary>
        Tiles=1,
        /// <summary>真っ白(すき間を数えるため。光も空も無し)。</summary>
        Solid=2,
    }

    /// <summary>
    /// Earth2 の地表(Docs/Plans/0.2.0/Earth2Design.md)。天体(Logical の Transform が正本)に付ける。
    /// 毎フレーム・カメラごとに、立方体 6 面の 4 分木で区画を選び(<see cref="Earth2Quadtree"/>)、全部を同じ格子のインスタンス描画 1 回で描く。
    /// 作って取っておく形の物は無い(格子 1 つと、カメラごとの区画の一覧だけ)。地表の高さはシェーダーが計算する。
    /// 描く段は 2 つ: 奥行きと法線の段(AfterRenderingPrePasses)と色の段(AfterRenderingOpaques)。Picking は対象外、影は落とさない。
    /// この部品は登録と段の受け渡しだけを持ち、選択・一覧づくり・描画の中身は <see cref="Earth2TerrainDraw"/> にある(入れ方 A。B へ移しやすい形)。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class Earth2Surface:MonoBehaviour{
        public const string TerrainShaderName="Omni/Earth2/Terrain";

        [SerializeField] private Material material;
        /// <summary>球の半径(天体の局所の長さ。地球なら m)。</summary>
        [SerializeField] private double radius=Omni.Earth.EarthDefinition.RadiusMeters;
        /// <summary>区画を分ける距離の倍率(区画の目安の大きさの何倍より近ければ分けるか)。大きいほど細かい。</summary>
        [SerializeField,Min(2f)] private float splitDistance=3f;
        /// <summary>段の上限(地球で段 20 の 1 マスが約 0.2〜0.4 m)。</summary>
        [SerializeField,Range(0,24)] private int maxLevel=20;
        /// <summary>1 つのカメラで描く区画の数の上限。</summary>
        [SerializeField,Min(64)] private int capacity=4096;
        [SerializeField] private Earth2DebugView debugView=Earth2DebugView.None;

        private IDisposable externalDraw;
        private Mesh grid;
        private Earth2TerrainPass prepass,colorPass;
        private bool hooked;
        private readonly Dictionary<Camera,Earth2TerrainFrame> frames=new Dictionary<Camera,Earth2TerrainFrame>();
        private readonly List<Camera> staleCameras=new List<Camera>();

        public Material Material{get=>this.material;set=>this.material=value;}
        public double Radius{get=>this.radius;set=>this.radius=value;}
        public float SplitDistance{get=>this.splitDistance;set=>this.splitDistance=value;}
        public int MaxLevel{get=>this.maxLevel;set=>this.maxLevel=value;}
        public Earth2DebugView DebugView{get=>this.debugView;set=>this.debugView=value;}
        internal Mesh Grid=>this.grid;

        /// <summary>最後に描いたカメラの、区画の数・選んで送った時間・描けなかった理由(診断用)。</summary>
        public Earth2SelectionStats LastStats{get;private set;}
        public double LastPrepareMilliseconds{get;private set;}
        public string LastFailure{get;private set;}
        /// <summary>最後に描けたカメラの名前(診断用)。</summary>
        public string LastCamera{get;private set;}

        public Earth2SelectionSettings Settings=>new Earth2SelectionSettings{
            Radius=this.radius,SplitDistance=this.splitDistance,MaxLevel=this.maxLevel,MinHeight=0,MaxHeight=0};

        public void Configure(Material terrain){this.material=terrain;}

        private void OnEnable(){
            // Omni の Renderer が無い Scene View でも、Radial のカメラの値と描画を有効にさせる(VG の OmniPlanetPlacement と同じ)。
            this.externalDraw=ExternalDrawPaths.Register(RequireSceneViewContent);
            this.grid=Earth2TerrainDraw.CreateGrid();
            this.prepass=new Earth2TerrainPass(this,true);
            this.colorPass=new Earth2TerrainPass(this,false);
            RenderPipelineManager.beginCameraRendering+=this.BeginCamera;
            this.hooked=true;
        }

        private void OnDisable(){
            if(this.hooked){RenderPipelineManager.beginCameraRendering-=this.BeginCamera;this.hooked=false;}
            this.externalDraw?.Dispose();this.externalDraw=null;
            this.prepass?.Dispose();this.prepass=null;this.colorPass=null;
            foreach(Earth2TerrainFrame frame in this.frames.Values){frame.Dispose();}
            this.frames.Clear();
            if(this.grid!=null){
                if(Application.isPlaying){Destroy(this.grid);}else{DestroyImmediate(this.grid);}
                this.grid=null;
            }
        }

        private static ExternalDrawRequirements RequireSceneViewContent()=>ExternalDrawRequirements.SceneViewContent;

        private void BeginCamera(ScriptableRenderContext context,Camera camera){
            if(camera==null||this.material==null){return;}
            if(camera.cameraType!=CameraType.Game&&camera.cameraType!=CameraType.SceneView){return;}
            if((camera.cullingMask&(1<<this.gameObject.layer))==0){return;}
            var data=camera.GetUniversalAdditionalCameraData();
            if(data==null||data.scriptableRenderer==null){return;}
            data.scriptableRenderer.EnqueuePass(this.prepass);
            data.scriptableRenderer.EnqueuePass(this.colorPass);
        }

        /// <summary>
        /// このカメラの描画の地表を用意する。奥行きの段で作った一覧は、同じ描画の色の段で使い回す(選び直さない)。
        /// 色の段だけが呼ばれたとき(奥行きの段が無いとき)は、その場で作る。
        /// </summary>
        internal Earth2TerrainFrame Prepare(Camera camera,bool prepassStage){
            if(!this.frames.TryGetValue(camera,out Earth2TerrainFrame frame)){
                this.ForgetDestroyedCameras();
                frame=new Earth2TerrainFrame();
                this.frames.Add(camera,frame);
            }
            if(!prepassStage&&frame.PreparedForColor){frame.PreparedForColor=false;return frame.Count>0?frame:null;}
            bool ok=Earth2TerrainDraw.TryPrepare(camera,this.transform,this.Settings,this.capacity,frame);
            frame.PreparedForColor=prepassStage;
            this.LastStats=frame.Stats;this.LastPrepareMilliseconds=frame.PrepareMilliseconds;this.LastFailure=frame.Failure;
            if(ok){this.LastCamera=camera.name;}
            return ok?frame:null;
        }

        private void ForgetDestroyedCameras(){
            this.staleCameras.Clear();
            foreach(Camera key in this.frames.Keys){if(key==null){this.staleCameras.Add(key);}}
            foreach(Camera key in this.staleCameras){this.frames[key].Dispose();this.frames.Remove(key);}
        }
    }
}
