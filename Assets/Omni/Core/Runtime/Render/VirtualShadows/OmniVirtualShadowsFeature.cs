using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Omni{
    /// <summary>
    /// 主光源(Directional)の仮想シャドウマップ(DevelopmentDocs/Plans/VirtualShadowMaps.md)。結果は URP の画面空間の影(_ScreenSpaceShadowmapTexture、_MAIN_LIGHT_SHADOWS_SCREEN)へ書くので、
    /// URP Lit・Omni の生成シェーダー・画面空間の影を受け取る自前のシェーダーは変えずに受け取れる。
    /// <para>
    /// 1 フレーム: (1) 光の向き・カメラの位置から段の窓を決める。(2) 前のフレームまでの要求の読み戻しから、まだ無いページを割り当て、その範囲の正射影で影を落とす物を物理ページの置き場へ描く。
    /// (3) 深度の前段の後に、画素ごとに要るページの印を付け(読み戻す)、段とページを引いて画面空間の影を書く。(4) 透明物の前でキーワードを戻す。
    /// </para>
    /// 使えないとき(ランダム書き込みが無い・WebGPU・主光源が無い・影なし)は何もしない(URP のカスケード影のまま)。理由を 1 回だけ警告する。
    /// 通常は Game の主カメラ(Camera.main)に適用する。比較用の登録カメラには個別のページ置き場を使う。
    /// </summary>
    [DisallowMultipleRendererFeature("Omni Virtual Shadows")]
    public sealed class OmniVirtualShadowsFeature:ScriptableRendererFeature{
        public const string ShaderName="Hidden/Omni/VirtualShadows";
        [SerializeField]private Shader m_Shader;
        [Tooltip("全ての Scene で使う。オフなら、OmniVirtualShadowsSceneSwitch がある Scene だけで使う。")]
        [SerializeField]private bool m_EnabledByDefault=false;
        [Tooltip("1 フレームに描くページの上限(足りないページと古いページ)。ページはタイル(16×16 ページ)にまとめて描くので、重さはページ数よりタイル数で決まる。少ないと、近づいたときに細かい影が出るまで時間がかかる。")]
        [SerializeField]private int m_PagesPerFrame=64;
        [Tooltip("要求されたページの半分以上がまだ無いとき(起動直後、カメラが飛んだ直後)は、上限を外して 1 フレームで描き切る。オフなら、常に上限まで(影が徐々に出る)。")]
        [SerializeField]private bool m_BurstWhenMostlyMissing=true;
        [Tooltip("物理ページの置き場の 1 辺のページ数(1 ページ 128² テクセル)。64 で 8192²(深度 32 bit で 256 MB)。")]
        [SerializeField]private int m_PhysicalPagesPerAxis=64;
        [Tooltip("画面の 1 画素あたりのテクセル数(短い方の幅)。1 より大きいほど細かい(ページは 2 乗で増える)。段は 2 倍刻みなので、実際は この値〜2 倍。")]
        [SerializeField]private float m_TexelsPerPixel=1.33f;
        [Tooltip("画素の足跡の細長さ(浅い角度で見た地面)を、何倍まで細かい方に合わせるか。大きいほど浅い角度でも縁が細かい(ページは最大で 2 乗で増える)。")]
        [SerializeField]private float m_MaximumAnisotropy=4f;
        [Tooltip("影を落とす物を光から遠ざける量の下限(m)。細かい段ではテクセルに比例する補正が 1 mm 未満になり、受け手とほぼ同じ高さの面がまだらな影を落とす(アクネ)ため。")]
        [SerializeField]private float m_MinimumDepthBiasMeters=0.02f;
        [Tooltip("1 フレームに描き直す、描画済みのページの数(古いものから)。OmniVirtualShadowDynamicCaster を付けていない動く物の影を、数秒遅れで追いつかせる保険。0 で描き直さない。")]
        [SerializeField]private int m_RefreshPagesPerFrame=8;
        [Tooltip("光の向きがこの角度(度)より変わったら、描いたページを描き直す。")]
        [SerializeField]private float m_LightChangeDegrees=0.01f;

        private Material m_Material;
        private State m_State;
        private readonly Dictionary<Camera, ComparisonCamera> m_ComparisonCameras = new();
        private PagePass m_PagePass;
        private ScreenPass m_ScreenPass;
        private RequestPass m_RequestPass;
        private PostPass m_PostPass;
        private string m_WarnedReason;

        // GlobalKeyword は ScriptableObject の生成中(型の初期化を含む)に作れないので、Create で 1 回だけ作る。
        private static GlobalKeyword s_MainLightShadows,s_MainLightShadowCascades,s_MainLightShadowScreen,s_OmniVirtualShadows;
        private static bool s_KeywordsCreated;
        private static readonly int s_ScreenSpaceShadowmapTexture=Shader.PropertyToID("_ScreenSpaceShadowmapTexture");
        // URP の主光源の影の値(x = 強さ、y = 柔らかい影、z・w = 影の距離で薄める係数)。
        private static readonly int s_MainLightShadowParams=Shader.PropertyToID("_MainLightShadowParams");
        private static Vector4 s_SavedMainLightShadowParams;
        private static bool s_HasSavedMainLightShadowParams;

        /// <summary>診断用: 最後のフレームの状態。</summary>
        public static OmniVirtualShadowStatistics LastStatistics{get;private set;}
        /// <summary>統計を空にする(検証用。Scene を替えた後、古い値が残らないように)。</summary>
        public static void ClearStatistics(){LastStatistics=default;}

        public override void Create(){
            ReadDiagnosticArguments();
            if(!s_KeywordsCreated){
                s_MainLightShadows=GlobalKeyword.Create("_MAIN_LIGHT_SHADOWS");
                s_MainLightShadowCascades=GlobalKeyword.Create("_MAIN_LIGHT_SHADOWS_CASCADE");
                s_MainLightShadowScreen=GlobalKeyword.Create("_MAIN_LIGHT_SHADOWS_SCREEN");
                // 深度の前段で描かれない物(VG の惑星の地形など)のシェーダーが、仮想シャドウマップを直接引く variant を選ぶキーワード。
                s_OmniVirtualShadows=GlobalKeyword.Create("_OMNI_VIRTUAL_SHADOWS");
                s_KeywordsCreated=true;
            }
            this.m_PagePass??=new PagePass(this);
            this.m_ScreenPass??=new ScreenPass(this);
            this.m_RequestPass??=new RequestPass(this);
            this.m_PostPass??=new PostPass();
            this.m_PagePass.renderPassEvent=RenderPassEvent.AfterRenderingShadows;
            this.m_ScreenPass.renderPassEvent=RenderPassEvent.AfterRenderingPrePasses+1;
            // VG の不透明の段(AfterRenderingOpaques)の後。
            this.m_RequestPass.renderPassEvent=RenderPassEvent.AfterRenderingOpaques+1;
            this.m_PostPass.renderPassEvent=RenderPassEvent.BeforeRenderingTransparents;
            RenderPipelineManager.beginCameraRendering-=this.OnBeginCamera;
            RenderPipelineManager.beginCameraRendering+=this.OnBeginCamera;
        }

        protected override void Dispose(bool disposing){
            RenderPipelineManager.beginCameraRendering-=this.OnBeginCamera;
            this.m_State?.Dispose();this.m_State=null;
            // Renderer の再作成でも Dispose が呼ばれる。接続の寿命は比較画面が所有する。
            foreach (ComparisonCamera comparison in this.m_ComparisonCameras.Values)
            {
                comparison.State?.Dispose();
                comparison.State = null;
                comparison.HasStatistics = false;
            }
            CoreUtils.Destroy(this.m_Material);this.m_Material=null;
        }

        /// <summary>比較用カメラと指向性ライトを登録する。返した登録を破棄するとカメラ専用のページを解放する。</summary>
        public IDisposable RegisterComparisonCamera(Camera camera, Light light)
        {
            if (camera == null || camera.cameraType != CameraType.Game)
                throw new ArgumentException("比較には Game カメラが必要です。", nameof(camera));
            if (light == null || light.type != LightType.Directional)
                throw new ArgumentException("比較には指向性ライトが必要です。", nameof(light));
            var registration = new ComparisonCamera(this, camera, light);
            if (!this.m_ComparisonCameras.TryAdd(camera, registration))
                throw new InvalidOperationException("このカメラは既に仮想シャドウマップに登録されています。");
            return registration;
        }

        /// <summary>登録したカメラが実際に VSM のページ処理を通ったとき、そのカメラの統計を返す。</summary>
        public bool TryGetComparisonStatistics(Camera camera, out OmniVirtualShadowStatistics statistics)
        {
            statistics = default;
            if (camera == null || !this.m_ComparisonCameras.TryGetValue(camera, out ComparisonCamera comparison) ||
                !comparison.HasStatistics)
                return false;
            statistics = comparison.Statistics;
            return true;
        }

        /// <summary>比較カメラの登録からページ要求までの状態を返します。</summary>
        public string DescribeComparisonCamera(Camera camera)
        {
            if (camera == null || !this.m_ComparisonCameras.TryGetValue(camera, out ComparisonCamera comparison))
                return "registered=false";
            string statistics = comparison.HasStatistics ? comparison.Statistics.ToString() : "unavailable";
            return $"registered=true active={this.isActive} suppressed={SuppressForComparison} skip={DiagnosticSkip} " +
                $"begin={comparison.BeginStage} enqueue={comparison.EnqueueStage} " +
                $"requests={comparison.Requests} readbacks={comparison.Readbacks} " +
                $"readbackErrors={comparison.ReadbackErrors} nonempty={comparison.NonemptyReadbacks} " +
                $"trackedCasters={comparison.State?.CasterHistory.Count ?? 0} " +
                $"activeCasters={OmniVirtualShadowDynamicCaster.Active.Count} statistics={statistics}";
        }

        private sealed class ComparisonCamera : IDisposable
        {
            private readonly OmniVirtualShadowsFeature m_Owner;
            private readonly Camera m_Camera;
            internal readonly Light Light;
            internal State State;
            internal bool HasStatistics;
            internal OmniVirtualShadowStatistics Statistics;
            internal string BeginStage = "not-called", EnqueueStage = "not-called";
            internal int Requests, Readbacks, ReadbackErrors, NonemptyReadbacks;

            internal ComparisonCamera(OmniVirtualShadowsFeature owner, Camera camera, Light light)
            {
                this.m_Owner = owner;
                this.m_Camera = camera;
                this.Light = light;
            }

            public void Dispose()
            {
                if (!this.m_Owner.m_ComparisonCameras.TryGetValue(this.m_Camera, out ComparisonCamera current) ||
                    current != this)
                    return;
                this.m_Owner.m_ComparisonCameras.Remove(this.m_Camera);
                this.State?.Dispose();
            }
        }

        private State StateFor(Camera camera) =>
            this.m_ComparisonCameras.TryGetValue(camera, out ComparisonCamera comparison) ? comparison.State : this.m_State;

        private OmniVirtualShadowSettings Settings=>new OmniVirtualShadowSettings(16,4,128,128,Mathf.Clamp(this.m_PhysicalPagesPerAxis,8,64),Mathf.Max(1,this.m_PagesPerFrame),2000);

        private static bool s_ResetRequested;
        /// <summary>検証用: 次のフレームで全てのページを捨てて描き直す。</summary>
        public static void ResetPages(){s_ResetRequested=true;}

        /// <summary>
        /// 検証用: ページを全部捨ててから、要求されたページが全部描かれるまでのフレーム数と、その間のいちばん長いフレーム時間を測る。
        /// 結果は <see cref="SettleReport"/>(測り終わるまで null)。
        /// </summary>
        public static void BeginSettleProbe(){s_Probe=new SettleProbe{Active=true,StartFrame=-1,FirstRequestFrame=-1,SettledFrame=-1};SettleReport=null;s_ResetRequested=true;}
        public static string SettleReport{get;private set;}
        private struct SettleProbe{public bool Active;public int StartFrame,FirstRequestFrame,SettledFrame,MaxPlanned,TotalPlanned,MaxTiles;public float MaxDeltaMs;}
        private static SettleProbe s_Probe;

        private static void UpdateSettleProbe(int requested,int pending,int planned,int tiles){
            if(!s_Probe.Active){return;}
            int frame=Time.frameCount;
            if(s_Probe.StartFrame<0){s_Probe.StartFrame=frame;return;}
            s_Probe.MaxDeltaMs=Mathf.Max(s_Probe.MaxDeltaMs,Time.unscaledDeltaTime*1000f);
            s_Probe.MaxPlanned=Mathf.Max(s_Probe.MaxPlanned,planned);s_Probe.TotalPlanned+=planned;s_Probe.MaxTiles=Mathf.Max(s_Probe.MaxTiles,tiles);
            if(requested>0&&s_Probe.FirstRequestFrame<0){s_Probe.FirstRequestFrame=frame;}
            if(requested>0&&pending==0&&s_Probe.SettledFrame<0){s_Probe.SettledFrame=frame;}
            // 描き切ったフレームの重さは次のフレームの経過時間に出るので、2 フレーム後まで測る。300 フレームで打ち切る。
            bool done=s_Probe.SettledFrame>=0&&frame>=s_Probe.SettledFrame+2;
            if(!done&&frame-s_Probe.StartFrame<300){return;}
            SettleReport=FormattableString.Invariant($"settled={s_Probe.SettledFrame>=0} framesToFirstRequest={s_Probe.FirstRequestFrame-s_Probe.StartFrame} framesToSettle={(s_Probe.SettledFrame>=0?s_Probe.SettledFrame-s_Probe.StartFrame:-1)} maxFrameMs={s_Probe.MaxDeltaMs:0.0} maxPagesInFrame={s_Probe.MaxPlanned} maxTilesInFrame={s_Probe.MaxTiles} lastFrameMs={Time.unscaledDeltaTime*1000f:0.0} totalPages={s_Probe.TotalPlanned} requested={requested}");
            s_Probe.Active=false;
        }

        /// <summary>検証用: true の間は使わない(URP のカスケード影と比べる)。</summary>
        public static bool SuppressForComparison{get;set;}
        /// <summary>
        /// 検証用: 重さの切り分けのために、処理を個別に止める(ビットの和)。1 = ページの要求(画面を走らせて印を付けるパス)を止める。
        /// 2 = ページを描かない(計画はする)。4 = 順番の描き直しと、動く物の描き直しを止める。0 = 通常。
        /// </summary>
        public static int DiagnosticSkip{get;set;}
        /// <summary>診断用: 直近 60 フレームの平均のフレーム時間(ms)。</summary>
        public static float AverageFrameMs{get;private set;}
        private static readonly float[] s_FrameMs=new float[60];
        private static int s_FrameMsIndex,s_FrameMsFrame=-1;
        // 検証用(Player でも使える): 起動引数で処理を止めて、重さを同じ Player・同じ視点で比べる。
        // -omni-vsm-off = 仮想シャドウマップを使わない(URP のカスケード影)。-omni-vsm-skip <N> = DiagnosticSkip(1 = 要求、2 = ページの描画、4 = 描き直し。和)。
        // 実行中に切り替えると比べにくい(切り替えの直後は揃っていない)ので、起動のときに 1 回だけ読む。
        private static bool s_ArgumentsChecked;
        private static void ReadDiagnosticArguments(){
            if(s_ArgumentsChecked){return;}
            s_ArgumentsChecked=true;
            string[] arguments=Environment.GetCommandLineArgs();
            for(int i=0;i<arguments.Length;i++){
                if(arguments[i]=="-omni-vsm-off"){SuppressForComparison=true;}
                if(arguments[i]=="-omni-vsm-skip"&&i+1<arguments.Length&&int.TryParse(arguments[i+1],out int skip)){DiagnosticSkip=skip&7;}
            }
        }

        private static void RecordFrameTime(){
            if(Time.frameCount==s_FrameMsFrame){return;}
            s_FrameMsFrame=Time.frameCount;

            s_FrameMs[s_FrameMsIndex]=Time.unscaledDeltaTime*1000f;s_FrameMsIndex=(s_FrameMsIndex+1)%s_FrameMs.Length;
            float sum=0;foreach(float v in s_FrameMs){sum+=v;}
            AverageFrameMs=sum/s_FrameMs.Length;
        }

        private bool Enabled=>!SuppressForComparison&&(this.m_EnabledByDefault||OmniVirtualShadowsSceneSwitch.ActiveCount>0);

        private bool IsTarget(Camera camera) => camera != null && camera.cameraType == CameraType.Game &&
            !SuppressForComparison && (this.m_ComparisonCameras.ContainsKey(camera) || (this.Enabled && camera == Camera.main));

        private string UnsupportedReason(){
            if(SystemInfo.supportedRandomWriteTargetCount<2){return "ランダム書き込み(UAV)が使えません。";}
            if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.WebGPU){return "WebGPU では未対応です(初版)。";}
            if(this.m_Material==null){
                if(this.m_Shader==null){this.m_Shader=Shader.Find(ShaderName);}
                if(this.m_Shader==null){return "シェーダー "+ShaderName+" がありません。";}
                this.m_Material=CoreUtils.CreateEngineMaterial(this.m_Shader);
            }
            return null;
        }

        private void Warn(string reason){
            if(reason==this.m_WarnedReason){return;}
            this.m_WarnedReason=reason;
            Debug.LogWarning("[Omni Virtual Shadows] 使わずに URP のカスケード影のままにします: "+reason);
        }

        // カメラの描画の開始時: 段の窓を決め、描くページを計画し、影を落とす物を Cull する。
        // URP の影の距離(PC High は 50 m)より遠い物も描くため、カメラの Culling の値を写して影の距離を広げ、1 回追加で Cull する。
        // Unity 6 では影を落とす物の絞り込み(split)を CullShadowCasters で渡す。今のフレームに描くページ全体を囲む箱を 1 つの split にし、
        // その一覧を各ページで描き回す。影の一覧は split の番号(splitIndex)を明示して作る(既定の -1 は、同じ光の一覧を続けて作ると番号が進み、
        // URP がカスケードの数だけ先に作っているので、存在しない split になって何も描かれなかった。2026-11-12)。
        private void OnBeginCamera(ScriptableRenderContext context,Camera camera){
            if(!this.IsTarget(camera)){return;}
            this.m_ComparisonCameras.TryGetValue(camera, out ComparisonCamera comparison);
            if (comparison != null) { comparison.HasStatistics = false; comparison.BeginStage = "initializing"; }
            State state = this.StateFor(camera);
            if (state == null) {
                string reason=this.UnsupportedReason();
                if(reason!=null){if(comparison!=null)comparison.BeginStage=reason;return;}
                state = new State(this.Settings);
                if (comparison == null) this.m_State = state;
                else comparison.State = state;
            }
            state.Planned=false;state.Plan.Clear();state.CullLightIndex=-1;
            if(comparison == null && s_ResetRequested){state.Cache.Clear();state.HasPending=false;s_ResetRequested=false;}
            Light light = comparison != null ? comparison.Light : state.Light != null ? state.Light : RenderSettings.sun;
            if(light==null||light.type!=LightType.Directional||light.shadows==LightShadows.None||!light.isActiveAndEnabled){
                if(comparison!=null)comparison.BeginStage="shadow-light-unavailable";
                state.Light=null;return;
            }
            var settings=state.Clipmap.Settings;
            Quaternion lightRotation=light.transform.rotation;
            Vector3 anchor=camera.transform.position;
            // ページの格子は、カメラの Logical の位置(正本)に固定する。Unity の座標は、カメラが原点に置かれたまま世界の方が動く Scene がある
            // (EarthToMoon)。Unity の座標に固定すると、カメラが動くたびに物と格子がずれ、古い位置で描いたページの影が残った。
            if(!TryResolveLatticeAnchor(camera,out ShadowVector3d latticeAnchor,out long chunkX,out long chunkY,out long chunkZ)){
                this.Warn("カメラの位置が遠すぎて、ページの格子を倍精度で表せません(原点から 2^40 m を超える)。");
                state.Light=null;return;
            }
            // 格子の区画(65536 m)をまたいだら、ページの番号の意味が変わるので全部捨てる。
            bool chunkChanged=state.HasLast&&(chunkX!=state.LastChunkX||chunkY!=state.LastChunkY||chunkZ!=state.LastChunkZ);
            if(chunkChanged){state.Cache.Clear();state.HasPending=false;}
            state.LastChunkX=chunkX;state.LastChunkY=chunkY;state.LastChunkZ=chunkZ;
            if(state.HasLast&&Quaternion.Angle(lightRotation,state.LastLight)>this.m_LightChangeDegrees){state.Cache.MarkAllStale();state.LastLight=lightRotation;}
            if(!state.HasLast){state.LastLight=lightRotation;}
            state.LastAnchor=anchor;state.HasLast=true;
            state.Clipmap.Update(latticeAnchor,state.LastLight);
            if(!state.Clipmap.IsValid){return;}
            if((DiagnosticSkip&4)==0){InvalidateDynamicCasters(state,new ShadowVector3d(chunkX*LatticeChunkMeters,chunkY*LatticeChunkMeters,chunkZ*LatticeChunkMeters),chunkChanged,comparison==null?null:camera);}
            for(int k=0;k<settings.Levels;k++){ref readonly var level=ref state.Clipmap.GetLevel(k);state.WindowX[k]=level.WindowX;state.WindowY[k]=level.WindowY;}
            if(state.HasPending){
                state.Cache.SetRequests(state.PendingBits,state.PendingWindowX,state.PendingWindowY);state.HasPending=false;
                UpdateLevelBias(state,settings.PhysicalPageCount);
            }
            foreach(var request in state.Cache.Plan((DiagnosticSkip&4)!=0?0:Mathf.Max(0,this.m_RefreshPagesPerFrame),this.m_BurstWhenMostlyMissing)){
                var key=request.Key;
                long pageX=key.X-state.WindowX[key.Level],pageY=key.Y-state.WindowY[key.Level];
                if(pageX<0||pageY<0||pageX>=settings.PagesPerAxis||pageY>=settings.PagesPerAxis){continue;}
                state.Plan.Add(request);
            }
            state.Light=light;state.Anchor=anchor;state.Planned=true;
            if(comparison!=null)comparison.BeginStage="planned";
            if(state.Plan.Count==0){return;}
            if(!camera.TryGetCullingParameters(out ScriptableCullingParameters parameters)){return;}
            parameters.shadowDistance=(float)Math.Min(settings.HalfExtent(settings.Levels-1),1.0e6);
            parameters.cullingOptions|=CullingOptions.ShadowCasters|CullingOptions.NeedsLighting;
            state.Cull=context.Cull(ref parameters);
            var visibleLights=state.Cull.visibleLights;
            int lightIndex=-1;
            for(int i=0;i<visibleLights.Length;i++){if(visibleLights[i].light==light){lightIndex=i;break;}}
            if(lightIndex<0){return;}
            // 描くページ全体を囲む箱(光の座標、基準点からの相対)。
            double minX=double.MaxValue,minY=double.MaxValue,maxX=double.MinValue,maxY=double.MinValue,depth=0;
            foreach(var request in state.Plan){
                ref readonly var l=ref state.Clipmap.GetLevel(request.Key.Level);
                double pageSize=l.Size/settings.PagesPerAxis;
                double left=l.Left+(request.Key.X-l.WindowX)*pageSize,bottom=l.Bottom+(request.Key.Y-l.WindowY)*pageSize;
                minX=Math.Min(minX,left);minY=Math.Min(minY,bottom);maxX=Math.Max(maxX,left+pageSize);maxY=Math.Max(maxY,bottom+pageSize);
                depth=Math.Max(depth,l.DepthRange);
            }
            ShadowSplitData split=default;
            BuildBoxPlanes(state.Clipmap,minX,maxX,minY,maxY,depth,anchor,ref split);
            // splits・perLight は破棄しない(Allocator.Temp。URP の ShadowCulling と同じく、フレームの終わりに自動で解放される)。
            var splits=new NativeArray<ShadowSplitData>(1,Allocator.Temp);
            splits[0]=split;
            var perLight=new NativeArray<LightShadowCasterCullingInfo>(visibleLights.Length,Allocator.Temp);
            perLight[lightIndex]=new LightShadowCasterCullingInfo{splitRange=new RangeInt(0,1),projectionType=BatchCullingProjectionType.Orthographic};
            context.CullShadowCasters(state.Cull,new ShadowCastersCullingInfos{splitBuffer=splits,perLightInfos=perLight});
            state.HasCasterBounds=state.Cull.GetShadowCasterBounds(lightIndex,out _);
            state.CullLightIndex=lightIndex;
        }

        /// <summary>動く物の範囲が「動いた」とみなす差(m)。Unity の座標は Logical から毎フレーム求め直すので、止まっている物も丸めで僅かに揺れる。</summary>
        private const double DynamicCasterToleranceMeters=0.001;

        /// <summary>
        /// 動く物・形が変わる物(OmniVirtualShadowDynamicCaster)の、前の範囲と今の範囲に重なるページを「古い」にする。
        /// 範囲は、ページの格子の座標(Logical のワールド座標から区画の原点を引いた値)で覚える。
        /// </summary>
        private static void InvalidateDynamicCasters(State state,ShadowVector3d chunkOrigin,bool chunkChanged,Camera comparisonCamera){
            if(chunkChanged){state.CasterHistory.Clear();}
            state.VisibleCasters.Clear();
            var casters=OmniVirtualShadowDynamicCaster.Active;
            for(int i=0;i<casters.Count;i++){
                OmniVirtualShadowDynamicCaster caster=casters[i];
                if(!caster.TryGetWorldBox(out ShadowVector3d center,out ShadowVector3d extents,comparisonCamera)){continue;}
                state.VisibleCasters.Add(caster);
                // 区画の原点を引いて、ページの格子の座標(カメラの基準点と同じ原点)にする。
                var now=new OmniVirtualShadowDynamicCaster.LatticeBox{Center=center-chunkOrigin,Extents=extents};
                bool tracked=state.CasterHistory.TryGetValue(caster,out var previous);
                if(!chunkChanged&&(!tracked||previous.Revision!=caster.Revision||now.Differs(in previous.Box,DynamicCasterToleranceMeters))){
                    if(tracked){MarkStale(state,in previous.Box);}
                    MarkStale(state,in now);
                }
                state.CasterHistory[caster]=(now,caster.Revision);
            }
            state.RemovedCasters.Clear();
            foreach(var previous in state.CasterHistory){
                if(state.VisibleCasters.Contains(previous.Key)){continue;}
                var old=previous.Value.Box;
                MarkStale(state,in old);
                state.RemovedCasters.Add(previous.Key);
            }
            foreach(var caster in state.RemovedCasters){state.CasterHistory.Remove(caster);}
        }

        private static void MarkStale(State state,in OmniVirtualShadowDynamicCaster.LatticeBox box){
            ShadowVector3d r=state.Clipmap.Right,u=state.Clipmap.Up;
            double cx=ShadowVector3d.Dot(box.Center,r),cy=ShadowVector3d.Dot(box.Center,u);
            double ex=Math.Abs(r.X)*box.Extents.X+Math.Abs(r.Y)*box.Extents.Y+Math.Abs(r.Z)*box.Extents.Z;
            double ey=Math.Abs(u.X)*box.Extents.X+Math.Abs(u.Y)*box.Extents.Y+Math.Abs(u.Z)*box.Extents.Z;
            state.DynamicStalePages+=state.Cache.MarkStale(cx-ex,cx+ex,cy-ey,cy+ey);
        }

        /// <summary>格子の区画の 1 辺(m)。カメラの Logical の位置を「区画の番号」と「区画の中の位置」に分ける。</summary>
        internal const double LatticeChunkMeters=65536.0;
        /// <summary>倍精度で格子を表せる Logical の座標の上限(m)。2^40 m で 1 目盛りが約 0.24 mm(いちばん細かい段のテクセルの半分)。</summary>
        internal const double LatticeMaximumMeters=1099511627776.0;

        /// <summary>座標 1 軸を、区画の番号と区画の中の位置(0 以上 LatticeChunkMeters 未満)に分ける。遠すぎれば false。</summary>
        internal static bool TrySplitLattice(double value,out long chunk,out double local){
            chunk=0;local=0;
            if(!double.IsFinite(value)||Math.Abs(value)>LatticeMaximumMeters){return false;}
            chunk=(long)Math.Floor(value/LatticeChunkMeters);
            local=value-chunk*LatticeChunkMeters;
            return true;
        }

        /// <summary>
        /// カメラの Logical の位置(Logical を使わない Camera は Unity の座標)から、ページの格子の基準点(区画の中の位置)と区画の番号を求める。
        /// 物の Unity の座標とカメラの Unity の座標の差は Logical の差と同じなので、格子の上の物の位置は「この基準点 + カメラからの相対位置」になる。
        /// </summary>
        private static bool TryResolveLatticeAnchor(Camera camera,out ShadowVector3d anchor,out long chunkX,out long chunkY,out long chunkZ){
            anchor=default;chunkX=chunkY=chunkZ=0;
            double x,y,z;
            if(Omni.Logical.RenderPose.TryResolve(camera.transform,out Omni.Logical.RenderPose pose)&&
                pose.Position.Value.X.TryToDouble(out x)&&pose.Position.Value.Y.TryToDouble(out y)&&pose.Position.Value.Z.TryToDouble(out z)){
            }else{
                Vector3 position=camera.transform.position;
                x=position.x;y=position.y;z=position.z;
            }
            if(!TrySplitLattice(x,out chunkX,out double lx)||!TrySplitLattice(y,out chunkY,out double ly)||!TrySplitLattice(z,out chunkZ,out double lz)){return false;}
            anchor=new ShadowVector3d(lx,ly,lz);
            return true;
        }

        /// <summary>光の座標の箱(基準点からの右・上の範囲と奥行きの前後)の、影を落とす物の Culling の面(Unity の座標、内向き)・球・行列。</summary>
        private static void BuildBoxPlanes(OmniVirtualShadowClipmap clipmap,double minX,double maxX,double minY,double maxY,double depth,Vector3 anchor,ref ShadowSplitData split){
            Vector3 r=clipmap.Right.ToVector(),u=clipmap.Up.ToVector(),f=clipmap.Forward.ToVector();
            float ar=Vector3.Dot(r,anchor),au=Vector3.Dot(u,anchor),af=Vector3.Dot(f,anchor);
            split.cullingPlaneCount=6;
            split.SetCullingPlane(0,new Plane(r,-(ar+(float)minX)));
            split.SetCullingPlane(1,new Plane(-r,ar+(float)maxX));
            split.SetCullingPlane(2,new Plane(u,-(au+(float)minY)));
            split.SetCullingPlane(3,new Plane(-u,au+(float)maxY));
            split.SetCullingPlane(4,new Plane(f,-(af-(float)depth)));
            split.SetCullingPlane(5,new Plane(-f,af+(float)depth));
            double cx=(minX+maxX)*0.5,cy=(minY+maxY)*0.5,hx=(maxX-minX)*0.5,hy=(maxY-minY)*0.5;
            Vector3 center=anchor+r*(float)cx+u*(float)cy;
            split.cullingSphere=new Vector4(center.x,center.y,center.z,(float)Math.Sqrt(hx*hx+hy*hy+depth*depth));
            split.shadowCascadeBlendCullingFactor=1;
            // split の行列(Unity の座標 → 箱のクリップ座標)と近い面(URP は ComputeDirectionalShadowMatricesAndCullingPrimitives が埋める値)。
            Matrix4x4 view=Matrix4x4.identity;
            view.SetRow(0,new Vector4(r.x,r.y,r.z,0));view.SetRow(1,new Vector4(u.x,u.y,u.z,0));view.SetRow(2,new Vector4(-f.x,-f.y,-f.z,0));
            Matrix4x4 projection=Matrix4x4.Ortho((float)minX,(float)maxX,(float)minY,(float)maxY,(float)-depth,(float)depth);
            split.cullingMatrix=projection*view*Matrix4x4.Translate(-anchor);
            split.cullingNearPlane=(float)-depth;
        }

        /// <summary>
        /// 画面が要るページが置き場(物理ページ)に入りきらないとき、全体を 1 段ずつ粗くする(入りきるまで)。
        /// 入りきらないままだと、ページの割り当てが毎フレーム足りず、影が欠けたり徐々にしか出なかったりする(高解像度の画面、浅い角度の地面)。
        /// 要求は数フレーム遅れて届くので、変えた後しばらくは変えない。1 段細かくするとページは約 4 倍になるので、十分に空いたときだけ戻す。
        /// </summary>
        internal static int NextLevelBias(int bias,int requested,int capacity,int maximumBias){
            if(requested>capacity*0.85f){return Math.Min(bias+1,maximumBias);}
            if(bias>0&&requested*4<capacity*0.6f){return bias-1;}
            return bias;
        }

        /// <summary>置き場が足りないときに粗くする段の上限(UE5 の r.Shadow.Virtual.DynamicRes.MaxResolutionLodBias と同じ 2。テクセルは最大 4 倍)。</summary>
        internal const int MaximumLevelBias=2;

        private static void UpdateLevelBias(State state,int capacity){
            state.FramesSinceBias++;
            if(state.FramesSinceBias<6){return;}
            int requested=state.Cache.RequestedCount;
            int next=NextLevelBias(state.LevelBias,requested,capacity,MaximumLevelBias);
            if(next!=state.LevelBias){state.LevelBias=next;state.FramesSinceBias=0;return;}
            // 上限まで粗くしても入りきらない: 影が欠ける。黙って欠けさせず、1 回だけ知らせる。
            if(state.LevelBias>=MaximumLevelBias&&requested>capacity&&!state.WarnedOverflow){
                state.WarnedOverflow=true;
                Debug.LogWarning($"[Omni Virtual Shadows] 画面が要るページ({requested})が置き場({capacity})に入りきりません。影が欠けます。"+
                    "置き場(m_PhysicalPagesPerAxis)を増やすか、1 画素あたりのテクセル数(m_TexelsPerPixel)を下げてください。");
            }
        }

        public override void AddRenderPasses(ScriptableRenderer renderer,ref RenderingData renderingData){
            Camera camera=renderingData.cameraData.camera;
            // フレーム時間の記録は、仮想シャドウマップを止めている間も続ける(止めた場合と比べるため)。
            if(camera!=null&&camera.cameraType==CameraType.Game&&camera==Camera.main){RecordFrameTime();}
            if(!IsTarget(camera)){return;}
            this.m_ComparisonCameras.TryGetValue(camera,out ComparisonCamera comparison);
            if(!renderingData.shadowData.supportsMainLightShadows||renderingData.lightData.mainLightIndex<0){
                if(comparison!=null)comparison.EnqueueStage=renderingData.lightData.mainLightIndex<0?"main-light-missing":"main-shadows-unsupported";
                return;
            }
            string reason=this.UnsupportedReason();
            if(reason!=null){if(comparison!=null)comparison.EnqueueStage=reason;this.Warn(reason);return;}
            if (this.StateFor(camera) == null) { if(comparison!=null)comparison.EnqueueStage="camera-state-missing"; return; }
            if(comparison!=null)comparison.EnqueueStage="enqueued";
            this.m_PagePass.ConfigureInput(ScriptableRenderPassInput.None);
            this.m_ScreenPass.ConfigureInput(ScriptableRenderPassInput.Depth);
            renderer.EnqueuePass(this.m_PagePass);
            renderer.EnqueuePass(this.m_ScreenPass);
            if((DiagnosticSkip&1)==0){
                this.m_RequestPass.ConfigureInput(ScriptableRenderPassInput.Depth);
                renderer.EnqueuePass(this.m_RequestPass);
            }
            renderer.EnqueuePass(this.m_PostPass);
        }

        /// <summary>主カメラの状態(段・ページの割り当て・置き場・要求の読み戻し)。</summary>
        private sealed class State:IDisposable{
            public readonly OmniVirtualShadowClipmap Clipmap;
            public readonly OmniVirtualShadowPageCache Cache;
            public readonly RTHandle Atlas;
            /// <summary>タイルの 1 辺のページ数。</summary>
            public const int TilePages=OmniVirtualShadowTiles.DefaultTilePages;
            /// <summary>タイルを描く作業用の深度(TilePages × ページのテクセル数)。</summary>
            public readonly RTHandle Scratch;
            public readonly GraphicsBuffer PageTable;
            public readonly uint[] Table;
            public readonly GraphicsBuffer[] Requests=new GraphicsBuffer[3];
            public readonly uint[] Zeros;
            public int RequestIndex;
            public bool Planned,Resolved;public Light Light;public Vector3 Anchor;public bool HasCasterBounds;
            public CullingResults Cull;public int CullLightIndex=-1;
            public readonly List<OmniVirtualShadowPageCache.RenderRequest> Plan=new List<OmniVirtualShadowPageCache.RenderRequest>();
            public Vector3 LastAnchor;public Quaternion LastLight;public bool HasLast;
            public long LastChunkX,LastChunkY,LastChunkZ;
            /// <summary>動く物のために「古い」にしたページの累計(診断用)。</summary>
            public int DynamicStalePages;
            public readonly Dictionary<OmniVirtualShadowDynamicCaster,(OmniVirtualShadowDynamicCaster.LatticeBox Box,ulong Revision)> CasterHistory=new();
            public readonly HashSet<OmniVirtualShadowDynamicCaster> VisibleCasters=new();
            public readonly List<OmniVirtualShadowDynamicCaster> RemovedCasters=new();
            // 置き場が足りないときに全体を粗くする段の数(0 = 設定どおり。1 段ごとにテクセルが 2 倍、ページは約 1/4)。
            public int LevelBias;public int FramesSinceBias;public bool WarnedOverflow;
            public readonly long[] WindowX,WindowY;
            // 読み戻しの結果(要求したフレームの窓と一緒に)。
            public uint[] PendingBits;public long[] PendingWindowX,PendingWindowY;public bool HasPending;
            public bool Disposed;

            public State(in OmniVirtualShadowSettings settings){
                this.Clipmap=new OmniVirtualShadowClipmap(in settings);
                this.Cache=new OmniVirtualShadowPageCache(in settings);
                int size=settings.PhysicalTexelsPerAxis;
                this.Atlas=RTHandles.Alloc(size,size,depthBufferBits:DepthBits.Depth32,colorFormat:GraphicsFormat.None,filterMode:FilterMode.Point,name:"OmniVirtualShadowAtlas");
                int scratch=TilePages*settings.PageTexels;
                this.Scratch=RTHandles.Alloc(scratch,scratch,depthBufferBits:DepthBits.Depth32,colorFormat:GraphicsFormat.None,filterMode:FilterMode.Point,name:"OmniVirtualShadowTile");
                int tableCount=settings.Levels*settings.PagesPerLevel;
                this.Table=new uint[tableCount];
                this.PageTable=new GraphicsBuffer(GraphicsBuffer.Target.Structured,tableCount,sizeof(uint));
                int words=(tableCount+31)/32;
                this.Zeros=new uint[words];
                for(int i=0;i<this.Requests.Length;i++){this.Requests[i]=new GraphicsBuffer(GraphicsBuffer.Target.Structured,words,sizeof(uint));}
                this.WindowX=new long[settings.Levels];this.WindowY=new long[settings.Levels];
            }

            public void Dispose(){
                this.Disposed=true;
                this.Atlas?.Release();
                this.Scratch?.Release();
                this.PageTable?.Release();
                foreach(var buffer in this.Requests){buffer?.Release();}
            }
        }

        // ---- ページを描く(主光源の影の後) ----
        private sealed class PagePass:ScriptableRenderPass{
            private readonly OmniVirtualShadowsFeature owner;
            public PagePass(OmniVirtualShadowsFeature owner){this.owner=owner;this.profilingSampler=new ProfilingSampler("Omni Virtual Shadow Pages");}

            // タイル(同じ段の 16×16 ページ)ごとに 1 回、作業用の深度へ影を落とす物を描き、要るページだけを置き場へ写す。
            private sealed class TileDraw{public RendererListHandle List;public Matrix4x4 View,Projection;public Vector4 Bias;public int Start,Count;}
            private struct PageCopy{public Rect Viewport;public Vector4 Source;}
            private sealed class PassData{
                public Material Material;public TextureHandle Atlas,Scratch;public int ScratchTexels;
                public List<TileDraw> Tiles=new List<TileDraw>();public int TileCount;
                public List<PageCopy> Copies=new List<PageCopy>();
                public Vector4 LightDirection;public Matrix4x4 CameraView,CameraProjection;
                public GraphicsBuffer PageTable;public uint[] Table;
            }
            private readonly List<TileDraw> tilePool=new List<TileDraw>();
            private readonly List<OmniVirtualShadowPageCache.RenderRequest> sorted=new List<OmniVirtualShadowPageCache.RenderRequest>();
            private readonly List<OmniVirtualShadowTiles.Tile> tiles=new List<OmniVirtualShadowTiles.Tile>();

            public override void RecordRenderGraph(RenderGraph graph,ContextContainer frameData){
                var cameraData=frameData.Get<UniversalCameraData>();
                State state = this.owner.StateFor(cameraData.camera);
                if(state==null||state.Disposed){return;}
                var lightData=frameData.Get<UniversalLightData>();
                int lightIndex=lightData.mainLightIndex;
                if(lightIndex<0){state.Light=null;return;}
                // 主光源は URP が決める。計画に使った光と違えば、次のフレームからその光で計画する(このフレームは描かない)。
                Light mainLight=lightData.visibleLights[lightIndex].light;
                if(!state.Planned||mainLight!=state.Light){state.Light=mainLight;state.Planned=false;return;}
                Light light=state.Light;
                Vector3 anchor=state.Anchor;
                var settings=state.Clipmap.Settings;
                List<OmniVirtualShadowPageCache.RenderRequest> plan=state.Plan;
                int tileCount=0;
                using(var builder=graph.AddUnsafePass<PassData>("Omni Virtual Shadow Pages",out PassData data,this.profilingSampler)){
                    data.Material=this.owner.m_Material;
                    data.TileCount=0;data.Tiles.Clear();data.Copies.Clear();
                    data.LightDirection=-(Vector4)light.transform.forward;data.LightDirection.w=0;
                    data.CameraView=cameraData.GetViewMatrix();data.CameraProjection=cameraData.GetProjectionMatrix();
                    TextureHandle atlas=graph.ImportTexture(state.Atlas);
                    TextureHandle scratch=graph.ImportTexture(state.Scratch);
                    builder.UseTexture(atlas,AccessFlags.ReadWrite);
                    builder.UseTexture(scratch,AccessFlags.ReadWrite);
                    int perAxis=settings.PhysicalPagesPerAxis,pageTexels=settings.PageTexels,tilePages=State.TilePages;
                    data.ScratchTexels=tilePages*pageTexels;
                    if(plan.Count>0&&state.CullLightIndex>=0&&(DiagnosticSkip&2)==0){
                        var drawing=new ShadowDrawingSettings(state.Cull,state.CullLightIndex){
                            objectsFilter=ShadowObjectsFilter.AllObjects,splitIndex=0,useRenderingLayerMaskTest=UniversalRenderPipeline.asset.useRenderingLayers};
                        // 物の Unity の座標から描くため、基準点(カメラ)への平行移動を掛ける。
                        Matrix4x4 translate=Matrix4x4.Translate(-anchor);
                        OmniVirtualShadowTiles.Group(plan,tilePages,this.sorted,this.tiles);
                        foreach(var tile in this.tiles){
                            TileDraw draw=this.Acquire(data);
                            // 一覧はタイルごとに作る(同じ一覧を 1 フレームに何度も描くと、2 回目から何も描かれなかった)。
                            RendererListHandle list=graph.CreateShadowRendererList(ref drawing);
                            builder.UseRendererList(list);
                            draw.List=list;
                            // 光の座標への回転(view)と、タイルの範囲の正射影(projection)。平行移動は view に含める。
                            long windowX=tile.X*tilePages-state.WindowX[tile.Level],windowY=tile.Y*tilePages-state.WindowY[tile.Level];
                            SplitViewProjection(state.Clipmap,tile.Level,windowX,windowY,tilePages,out Matrix4x4 view,out Matrix4x4 projection);
                            draw.View=view*translate;draw.Projection=projection;
                            draw.Bias=PageBias(light,state.Clipmap.GetLevel(tile.Level).Texel,light.shadows==LightShadows.Soft,this.owner.m_MinimumDepthBiasMeters);
                            draw.Start=data.Copies.Count;draw.Count=tile.Count;
                            for(int i=tile.Start;i<tile.Start+tile.Count;i++){
                                var request=this.sorted[i];
                                long localX=request.Key.X-tile.X*tilePages,localY=request.Key.Y-tile.Y*tilePages;
                                data.Copies.Add(new PageCopy{
                                    Viewport=new Rect(request.Slot%perAxis*pageTexels,request.Slot/perAxis*pageTexels,pageTexels,pageTexels),
                                    // xy = 作業用の深度の中のページの左下(テクセル)、z = 1 ページのテクセル数、w = 1 / 作業用の深度の 1 辺のテクセル数
                                    Source=new Vector4(localX*pageTexels,localY*pageTexels,pageTexels,1f/data.ScratchTexels)});
                            }
                        }
                        tileCount=this.tiles.Count;
                        // 実際に描くページだけを「描いた」と記録する(窓の外で外したページは、次に要求されたときに描く)。
                        state.Cache.MarkRendered(plan);
                    }
                    state.Cache.BuildTable(state.Table,state.WindowX,state.WindowY);
                    data.PageTable=state.PageTable;data.Table=state.Table;
                    builder.UseBuffer(graph.ImportBuffer(state.PageTable),AccessFlags.Write);
                    builder.AllowPassCulling(false);
                    builder.AllowGlobalStateModification(true);
                    data.Atlas=atlas;data.Scratch=scratch;
                    builder.SetRenderFunc(static(PassData input,UnsafeGraphContext context)=>Execute(input,context));
                }
                var statistics = new OmniVirtualShadowStatistics(state.Cache.UsedSlots,state.Cache.RequestedCount,
                    plan.Count,state.Cache.PendingCount,state.HasCasterBounds,anchor,cameraData.worldSpaceCameraPos,
                    state.LevelBias,state.Cache.RequestedByLevel(),tileCount,state.DynamicStalePages);
                if (this.owner.m_ComparisonCameras.TryGetValue(cameraData.camera, out ComparisonCamera comparison))
                {
                    comparison.Statistics = statistics;
                    comparison.HasStatistics = true;
                }
                else
                {
                    UpdateSettleProbe(state.Cache.RequestedCount,state.Cache.PendingCount,plan.Count,tileCount);
                    LastStatistics = statistics;
                }
            }

            private TileDraw Acquire(PassData data){
                if(data.TileCount==this.tilePool.Count){this.tilePool.Add(new TileDraw());}
                TileDraw draw=this.tilePool[data.TileCount++];
                data.Tiles.Add(draw);
                return draw;
            }

            private static readonly int s_ShadowBias=Shader.PropertyToID("_ShadowBias");
            private static readonly int s_LightDirection=Shader.PropertyToID("_LightDirection");
            private static readonly int s_LightPosition=Shader.PropertyToID("_LightPosition");
            private static readonly int s_BlitScaleBias=Shader.PropertyToID("_BlitScaleBias");
            private static readonly int s_Tile=Shader.PropertyToID("_VsmTile");
            private static readonly int s_CopySource=Shader.PropertyToID("_VsmCopySource");

            private static void Execute(PassData input,UnsafeGraphContext context){
                CommandBuffer cmd=CommandBufferHelpers.GetNativeCommandBuffer(context.cmd);
                if(input.Tiles.Count>0){
                    cmd.SetGlobalVector(s_LightDirection,input.LightDirection);
                    cmd.SetGlobalVector(s_LightPosition,Vector4.zero);
                    cmd.SetGlobalVector(s_BlitScaleBias,new Vector4(1,1,0,0));
                    Rect whole=new Rect(0,0,input.ScratchTexels,input.ScratchTexels);
                    foreach(var tile in input.Tiles){
                        // 作業用の深度へ、タイルの範囲の影を落とす物を描く。
                        cmd.SetRenderTarget(input.Scratch);
                        cmd.SetViewport(whole);
                        cmd.ClearRenderTarget(true,false,Color.clear);
                        cmd.SetGlobalDepthBias(1.0f,2.5f);
                        cmd.SetViewProjectionMatrices(tile.View,tile.Projection);
                        cmd.SetGlobalVector(s_ShadowBias,tile.Bias);
                        cmd.DrawRendererList(tile.List);
                        cmd.SetGlobalDepthBias(0f,0f);
                        // 要るページだけを置き場のスロットへ写す。
                        cmd.SetRenderTarget(input.Atlas);
                        cmd.SetViewProjectionMatrices(Matrix4x4.identity,Matrix4x4.identity);
                        cmd.SetGlobalTexture(s_Tile,input.Scratch);
                        for(int i=tile.Start;i<tile.Start+tile.Count;i++){
                            PageCopy copy=input.Copies[i];
                            cmd.SetViewport(copy.Viewport);
                            cmd.SetGlobalVector(s_CopySource,copy.Source);
                            cmd.DrawProcedural(Matrix4x4.identity,input.Material,2,MeshTopology.Triangles,3);
                        }
                    }
                    cmd.SetViewProjectionMatrices(input.CameraView,input.CameraProjection);
                }
                cmd.SetBufferData(input.PageTable,input.Table);
            }
        }

        /// <summary>段 level の、窓の中のページ (pageX, pageY) から pages × pages ページの範囲の、光の座標への view(回転だけ)と正射影。</summary>
        private static void SplitViewProjection(OmniVirtualShadowClipmap clipmap,int level,long pageX,long pageY,int pages,out Matrix4x4 view,out Matrix4x4 projection){
            ref readonly var l=ref clipmap.GetLevel(level);
            double pageSize=l.Size/clipmap.Settings.PagesPerAxis;
            double left=l.Left+pageX*pageSize,bottom=l.Bottom+pageY*pageSize;
            view=Matrix4x4.identity;
            ShadowVector3d r=clipmap.Right,u=clipmap.Up,f=clipmap.Forward;
            view.SetRow(0,new Vector4((float)r.X,(float)r.Y,(float)r.Z,0));
            view.SetRow(1,new Vector4((float)u.X,(float)u.Y,(float)u.Z,0));
            view.SetRow(2,new Vector4((float)-f.X,(float)-f.Y,(float)-f.Z,0));
            double size=pageSize*pages;
            projection=Matrix4x4.Ortho((float)left,(float)(left+size),(float)bottom,(float)(bottom+size),(float)-l.DepthRange,(float)l.DepthRange);
        }

        /// <summary>URP の ShadowUtils.GetShadowBias と同じ式(テクセルの大きさで深度・法線の bias を決める)。</summary>
        private static Vector4 PageBias(Light light,double texel,bool soft,float minimumDepthBiasMeters){
            float depthBias=-Mathf.Max(light.shadowBias*(float)texel,minimumDepthBiasMeters);
            float normalBias=-light.shadowNormalBias*(float)texel*1.4142135f;
            if(soft){normalBias*=2.5f;}
            return new Vector4(depthBias,normalBias,0,0);
        }

        private static readonly int s_LevelVP=Shader.PropertyToID("_OmniVsmLevelVP");
        private static readonly int s_LevelGpuVP=Shader.PropertyToID("_OmniVsmLevelGpuVP");
        private static readonly int s_Params=Shader.PropertyToID("_OmniVsmParams");
        private static readonly int s_AtlasParams=Shader.PropertyToID("_OmniVsmAtlasParams");
        private static readonly int s_Right=Shader.PropertyToID("_OmniVsmLightRight");
        private static readonly int s_Up=Shader.PropertyToID("_OmniVsmLightUp");
        private static readonly int s_PageTable=Shader.PropertyToID("_OmniVsmPageTable");
        private static readonly int s_Atlas=Shader.PropertyToID("_OmniVsmAtlas");
        private static readonly int s_Requests=Shader.PropertyToID("_VsmRequests");
        private static readonly int s_SceneDepth=Shader.PropertyToID("_VsmSceneDepth");
        private static readonly int s_SceneDepth2=Shader.PropertyToID("_VsmSceneDepth2");
        private static readonly int s_BlitScaleBias=Shader.PropertyToID("_BlitScaleBias");

        private static TextureHandle CreateScreenTexture(RenderGraph graph,UniversalCameraData cameraData,string name){
            var desc=cameraData.cameraTargetDescriptor;
            desc.depthStencilFormat=GraphicsFormat.None;desc.msaaSamples=1;
            desc.graphicsFormat=SystemInfo.IsFormatSupported(GraphicsFormat.R8_UNorm,GraphicsFormatUsage.Blend)?GraphicsFormat.R8_UNorm:GraphicsFormat.B8G8R8A8_UNorm;
            return UniversalRenderer.CreateRenderGraphTexture(graph,desc,name,true);
        }

        // ---- 画面空間の影(深度の前段の後)。段・ページ表・置き場を global に置く(地形などのシェーダーが直接引くため) ----
        private sealed class ScreenPass:ScriptableRenderPass{
            private readonly OmniVirtualShadowsFeature owner;
            public ScreenPass(OmniVirtualShadowsFeature owner){this.owner=owner;this.profilingSampler=new ProfilingSampler("Omni Virtual Shadow Resolve");}

            private sealed class PassData{
                public Material Material;public TextureHandle Depth,Depth2,Target,Atlas;public GraphicsBuffer PageTable;
                public Matrix4x4[] LevelVP=new Matrix4x4[OmniVirtualShadowClipmap.MaximumLevels],LevelGpuVP=new Matrix4x4[OmniVirtualShadowClipmap.MaximumLevels];
                public Vector4 Params,AtlasParams,Right,Up;
            }

            public override void RecordRenderGraph(RenderGraph graph,ContextContainer frameData){
                var cameraData=frameData.Get<UniversalCameraData>();
                State state = this.owner.StateFor(cameraData.camera);
                if(state==null||state.Disposed||!state.Clipmap.IsValid||!state.Planned){return;}
                var resources=frameData.Get<UniversalResourceData>();
                // 描画の深度と、カメラの深度 texture の両方を読む(shader が手前の方を使う。Depth Priming の有無で、先に書かれる方が違う)。
                TextureHandle depth=resources.activeDepthTexture.IsValid()?resources.activeDepthTexture:resources.cameraDepthTexture;
                if(!depth.IsValid()){return;}
                TextureHandle depth2=resources.cameraDepthTexture.IsValid()?resources.cameraDepthTexture:depth;
                TextureHandle target=CreateScreenTexture(graph,cameraData,"_ScreenSpaceShadowmapTexture");
                var settings=state.Clipmap.Settings;
                using(var builder=graph.AddUnsafePass<PassData>("Omni Virtual Shadow Resolve",out PassData data,this.profilingSampler)){
                    data.Material=this.owner.m_Material;data.Depth=depth;data.Depth2=depth2;data.Target=target;
                    data.Atlas=graph.ImportTexture(state.Atlas);
                    data.PageTable=state.PageTable;
                    for(int k=0;k<OmniVirtualShadowClipmap.MaximumLevels;k++){
                        if(k>=settings.Levels){data.LevelVP[k]=Matrix4x4.identity;data.LevelGpuVP[k]=Matrix4x4.identity;continue;}
                        Matrix4x4 vp=state.Clipmap.LevelViewProjection(k);
                        LevelParts(state.Clipmap,k,out Matrix4x4 view,out Matrix4x4 projection);
                        data.LevelVP[k]=vp;
                        data.LevelGpuVP[k]=GL.GetGPUProjectionMatrix(projection,true)*view;
                    }
                    // y は段の選び方に使う値(段 0 の 1 テクセル × 1 画素あたりのテクセル数)。大きいほど細かい段を選ぶ。
                    data.Params=new Vector4(settings.Levels,(float)settings.Texel(0)*Mathf.Clamp(this.owner.m_TexelsPerPixel,0.25f,4f)/(1<<state.LevelBias),settings.PagesPerAxis,settings.PageTexels);
                    data.AtlasParams=new Vector4(settings.PhysicalPagesPerAxis,1f/settings.PhysicalTexelsPerAxis,1,0);
                    data.Right=state.Clipmap.Right.ToVector();data.Up=state.Clipmap.Up.ToVector();
                    data.Right.w=Mathf.Clamp(this.owner.m_MaximumAnisotropy,1f,16f);
                    // Up.w = 1 画素の角度(ラジアン、縦)。画素の大きさの下限(距離 × 角度 / 細長さの打ち切り)に使う。
                    Camera camera=cameraData.camera;
                    int height=Mathf.Max(1,cameraData.cameraTargetDescriptor.height);
                    data.Up.w=camera.orthographic?0f:2f*Mathf.Tan(0.5f*camera.fieldOfView*Mathf.Deg2Rad)/height;
                    builder.UseTexture(depth,AccessFlags.Read);
                    if(depth2!=depth){builder.UseTexture(depth2,AccessFlags.Read);}
                    builder.UseTexture(target,AccessFlags.WriteAll);
                    builder.UseTexture(data.Atlas,AccessFlags.Read);
                    builder.UseBuffer(graph.ImportBuffer(state.PageTable),AccessFlags.Read);
                    builder.AllowPassCulling(false);
                    builder.AllowGlobalStateModification(true);
                    builder.SetGlobalTextureAfterPass(target,s_ScreenSpaceShadowmapTexture);
                    builder.SetGlobalTextureAfterPass(data.Atlas,s_Atlas);
                    builder.SetRenderFunc(static(PassData input,UnsafeGraphContext context)=>Execute(input,context));
                }
                state.Resolved=true;
            }

            private static void LevelParts(OmniVirtualShadowClipmap clipmap,int level,out Matrix4x4 view,out Matrix4x4 projection){
                ref readonly var l=ref clipmap.GetLevel(level);
                ShadowVector3d r=clipmap.Right,u=clipmap.Up,f=clipmap.Forward;
                view=Matrix4x4.identity;
                view.SetRow(0,new Vector4((float)r.X,(float)r.Y,(float)r.Z,0));
                view.SetRow(1,new Vector4((float)u.X,(float)u.Y,(float)u.Z,0));
                view.SetRow(2,new Vector4((float)-f.X,(float)-f.Y,(float)-f.Z,0));
                projection=Matrix4x4.Ortho((float)l.Left,(float)(l.Left+l.Size),(float)l.Bottom,(float)(l.Bottom+l.Size),(float)-l.DepthRange,(float)l.DepthRange);
            }

            private static void Execute(PassData input,UnsafeGraphContext context){
                CommandBuffer cmd=CommandBufferHelpers.GetNativeCommandBuffer(context.cmd);
                Material material=input.Material;
                // 段・ページ表・置き場(global。Hidden/Omni/VirtualShadows と、直接引くシェーダーが読む)。
                cmd.SetGlobalMatrixArray(s_LevelVP,input.LevelVP);
                cmd.SetGlobalMatrixArray(s_LevelGpuVP,input.LevelGpuVP);
                cmd.SetGlobalVector(s_Params,input.Params);
                cmd.SetGlobalVector(s_AtlasParams,input.AtlasParams);
                cmd.SetGlobalVector(s_Right,input.Right);
                cmd.SetGlobalVector(s_Up,input.Up);
                cmd.SetGlobalBuffer(s_PageTable,input.PageTable);
                cmd.SetGlobalTexture(s_Atlas,input.Atlas);
                // 出力先の深度は Texture オブジェクトを持たない RenderGraph の取り込みリソースにもなる。
                cmd.SetGlobalTexture(s_SceneDepth,(RenderTargetIdentifier)input.Depth);
                cmd.SetGlobalTexture(s_SceneDepth2,(RenderTargetIdentifier)input.Depth2);
                cmd.SetGlobalVector(s_BlitScaleBias,new Vector4(1,1,0,0));
                cmd.SetRenderTarget(input.Target);
                cmd.DrawProcedural(Matrix4x4.identity,material,1,MeshTopology.Triangles,3);
                cmd.SetKeyword(s_MainLightShadows,false);
                cmd.SetKeyword(s_MainLightShadowCascades,false);
                cmd.SetKeyword(s_MainLightShadowScreen,true);
                cmd.SetKeyword(s_OmniVirtualShadows,true);
                // URP は受け手で、影の距離(PC High は 50 m)より遠い画素の影を薄めて消す。仮想シャドウマップは遠くにも影があるので、
                // 不透明な物を描く間は薄めない(z・w = 0)。透明な物の前で元へ戻す(PostPass)。
                Vector4 shadowParams=Shader.GetGlobalVector(s_MainLightShadowParams);
                if(shadowParams.z!=0f||shadowParams.w!=0f||!s_HasSavedMainLightShadowParams){s_SavedMainLightShadowParams=shadowParams;s_HasSavedMainLightShadowParams=true;}
                cmd.SetGlobalVector(s_MainLightShadowParams,new Vector4(shadowParams.x,shadowParams.y,0f,0f));
            }
        }

        // ---- ページの要求(不透明な物の後。深度の前段で描かれない VG の地形なども含めた深度から、要るページに印を付ける) ----
        private sealed class RequestPass:ScriptableRenderPass{
            private readonly OmniVirtualShadowsFeature owner;
            public RequestPass(OmniVirtualShadowsFeature owner){this.owner=owner;this.profilingSampler=new ProfilingSampler("Omni Virtual Shadow Requests");}

            private sealed class PassData{
                public Material Material;public TextureHandle Depth,Depth2,Target;public GraphicsBuffer Requests;public uint[] Zeros;
                public State State;public long[] WindowX,WindowY;public ComparisonCamera Comparison;
            }

            public override void RecordRenderGraph(RenderGraph graph,ContextContainer frameData){
                var cameraData=frameData.Get<UniversalCameraData>();
                State state = this.owner.StateFor(cameraData.camera);
                if(state==null||state.Disposed||!state.Clipmap.IsValid||!state.Resolved){return;}
                state.Resolved=false;
                var resources=frameData.Get<UniversalResourceData>();
                TextureHandle depth=resources.activeDepthTexture.IsValid()?resources.activeDepthTexture:resources.cameraDepthTexture;
                if(!depth.IsValid()){return;}
                TextureHandle depth2=resources.cameraDepthTexture.IsValid()?resources.cameraDepthTexture:depth;
                // 何も書かない(ColorMask 0)が、画面全体の画素を走らせるための出力先。
                TextureHandle target=CreateScreenTexture(graph,cameraData,"_OmniVsmRequestTarget");
                using(var builder=graph.AddUnsafePass<PassData>("Omni Virtual Shadow Requests",out PassData data,this.profilingSampler)){
                    data.Material=this.owner.m_Material;data.Depth=depth;data.Depth2=depth2;data.Target=target;
                    GraphicsBuffer requests=state.Requests[state.RequestIndex];state.RequestIndex=(state.RequestIndex+1)%state.Requests.Length;
                    data.Requests=requests;data.Zeros=state.Zeros;data.State=state;
                    this.owner.m_ComparisonCameras.TryGetValue(cameraData.camera,out data.Comparison);
                    data.WindowX=(long[])state.WindowX.Clone();data.WindowY=(long[])state.WindowY.Clone();
                    builder.UseTexture(depth,AccessFlags.Read);
                    if(depth2!=depth){builder.UseTexture(depth2,AccessFlags.Read);}
                    builder.UseTexture(target,AccessFlags.WriteAll);
                    builder.UseBuffer(graph.ImportBuffer(requests),AccessFlags.ReadWrite);
                    builder.AllowPassCulling(false);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static(PassData input,UnsafeGraphContext context)=>Execute(input,context));
                }
            }

            private static void Execute(PassData input,UnsafeGraphContext context){
                CommandBuffer cmd=CommandBufferHelpers.GetNativeCommandBuffer(context.cmd);
                Material material=input.Material;
                cmd.SetGlobalTexture(s_SceneDepth,(RenderTargetIdentifier)input.Depth);
                cmd.SetGlobalTexture(s_SceneDepth2,(RenderTargetIdentifier)input.Depth2);
                cmd.SetGlobalVector(s_BlitScaleBias,new Vector4(1,1,0,0));
                // ビット列を消してから、画素ごとに印を付ける。
                cmd.SetBufferData(input.Requests,input.Zeros);
                cmd.SetRenderTarget(input.Target);
                cmd.SetRandomWriteTarget(1,input.Requests,false);
                cmd.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,3);
                cmd.ClearRandomWriteTargets();
                State state=input.State;long[] windowX=input.WindowX,windowY=input.WindowY;
                ComparisonCamera comparison=input.Comparison;
                if(comparison!=null)comparison.Requests++;
                cmd.RequestAsyncReadback(input.Requests,request=>{
                    if(state.Disposed){return;}
                    if(request.hasError){if(comparison!=null)comparison.ReadbackErrors++;return;}
                    state.PendingBits=request.GetData<uint>().ToArray();
                    state.PendingWindowX=windowX;state.PendingWindowY=windowY;state.HasPending=true;
                    if(comparison!=null){
                        comparison.Readbacks++;
                        foreach(uint bits in state.PendingBits){if(bits!=0){comparison.NonemptyReadbacks++;break;}}
                    }
                });
            }
        }

        // ---- 透明物の前でキーワードを戻す(URP の ScreenSpaceShadowsPostPass と同じ) ----
        private sealed class PostPass:ScriptableRenderPass{
            public PostPass(){this.profilingSampler=new ProfilingSampler("Omni Virtual Shadow Keywords");}
            private sealed class PassData{public UniversalShadowData ShadowData;}
            public override void RecordRenderGraph(RenderGraph graph,ContextContainer frameData){
                using(var builder=graph.AddRasterRenderPass<PassData>("Omni Virtual Shadow Keywords",out PassData data,this.profilingSampler)){
                    var resources=frameData.Get<UniversalResourceData>();
                    builder.SetRenderAttachment(resources.activeColorTexture,0,AccessFlags.Write);
                    data.ShadowData=frameData.Get<UniversalShadowData>();
                    builder.AllowGlobalStateModification(true);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static(PassData input,RasterGraphContext context)=>{
                        int cascades=input.ShadowData.mainLightShadowCascadesCount;
                        bool shadows=input.ShadowData.supportsMainLightShadows;
                        context.cmd.SetKeyword(s_MainLightShadowScreen,false);
                        context.cmd.SetKeyword(s_OmniVirtualShadows,false);
                        if(s_HasSavedMainLightShadowParams){context.cmd.SetGlobalVector(s_MainLightShadowParams,s_SavedMainLightShadowParams);}
                        context.cmd.SetKeyword(s_MainLightShadows,shadows&&cascades==1);
                        context.cmd.SetKeyword(s_MainLightShadowCascades,shadows&&cascades>1);
                    });
                }
            }
        }
    }

    /// <summary>仮想シャドウマップの 1 フレームの状態(診断用)。</summary>
    public readonly struct OmniVirtualShadowStatistics{
        public readonly int UsedPages,RequestedPages,RenderedPages,PendingPages;
        public readonly bool HasCasterCulling;
        /// <summary>段の基準点(カメラの Unity の座標)と、URP のカメラの位置。</summary>
        public readonly Vector3 Anchor,CameraPosition;
        /// <summary>置き場が足りないために粗くしている段の数。</summary>
        public readonly int LevelBias;
        /// <summary>要求されたページの段ごとの数(診断用)。</summary>
        public readonly string RequestedByLevel;
        /// <summary>このフレームに描いたタイル(影を落とす物を描いた回数)。</summary>
        public readonly int Tiles;
        /// <summary>前のフレームからの経過時間(ms)。</summary>
        public readonly float FrameMs;
        /// <summary>動く物のために「古い」にしたページの累計。</summary>
        public readonly int DynamicStalePages;
        public OmniVirtualShadowStatistics(int used,int requested,int rendered,int pending,bool hasCull,Vector3 anchor=default,Vector3 cameraPosition=default,int levelBias=0,string requestedByLevel=null,int tiles=0,int dynamicStale=0){
            this.DynamicStalePages=dynamicStale;
            this.LevelBias=levelBias;this.RequestedByLevel=requestedByLevel;this.Tiles=tiles;this.FrameMs=Time.unscaledDeltaTime*1000f;
            this.UsedPages=used;this.RequestedPages=requested;this.RenderedPages=rendered;this.PendingPages=pending;this.HasCasterCulling=hasCull;
            this.Anchor=anchor;this.CameraPosition=cameraPosition;
        }
        public override string ToString()=>$"vsm used={this.UsedPages} requested={this.RequestedPages} rendered={this.RenderedPages} tiles={this.Tiles} frameMs={this.FrameMs:0.0} averageMs={OmniVirtualShadowsFeature.AverageFrameMs:0.0} dynamicStale={this.DynamicStalePages} pending={this.PendingPages} bias={this.LevelBias} cull={this.HasCasterCulling} anchor={this.Anchor.ToString("F3")} camera={this.CameraPosition.ToString("F3")} levels=[{this.RequestedByLevel}]";
    }
}
