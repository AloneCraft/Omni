using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Text;
using Omni.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Galaxy.Editor{
    /// <summary>
    /// Galaxyデモの指定時刻の絵を、エディタ内で同期的に撮影します。
    /// <para>
    /// Playモードには入りません。Directorの<see cref="GalaxyDirector.Evaluate"/>が
    /// 時刻の純関数なので、編集モードのままその時刻の姿勢を作り、カメラを
    /// RenderTextureへ手動で描けば同じ絵が得られます。
    /// </para>
    /// <para>
    /// Playモードを使わない理由は、このプロジェクトのPlayモード設定が
    /// Domain Reloadを無効化していない（EditorSettingsの m_EnterPlayModeOptions が 0）ためです。
    /// Playモードへ入るとstaticな状態とイベント購読がすべて破棄され、
    /// 「入る→撮る→戻る」を1つのstaticなステートマシンで運ぶことができません。
    /// 同期実行ならその問題自体が発生せず、150秒のデモでも数秒で全カットを確認できます。
    /// </para>
    /// </summary>
    public static class GalaxyStillCapture{
        /// <summary>スクリーンショットの出力先。Tempなのでgitには入りません。</summary>
        internal const string OutputFolder="Temp/GalaxyVerification";

        private const int CaptureWidth=1920;
        private const int CaptureHeight=1080;

        /// <summary>
        /// 指定時刻の絵を撮影してPNGとして保存します。
        /// </summary>
        /// <param name="arguments">"プリセット[:時刻,時刻,...]" 形式。空なら standard の各カット中央。</param>
        /// <returns>撮影結果の要約（保存したファイルのパス一覧）。</returns>
        public static string Capture(string arguments){
            ParseArguments(arguments,out string preset,out List<double> times,out bool disableCulling);

            string showPath=ResolveShowPath(preset);
            var show=AssetDatabase.LoadAssetAtPath<GalaxyShowDefinition>(showPath);
            if(show==null){
                throw new InvalidOperationException($"ショー定義が見つかりません: {showPath}");
            }

            if(times.Count==0){
                times=GalaxyCaptureSamplePlan.BuildDefaultTimes(show);
            }

            OpenSceneIfNeeded();

            GalaxyDirector director=UnityEngine.Object.FindAnyObjectByType<GalaxyDirector>();
            if(director==null){
                throw new InvalidOperationException("シーンにGalaxyDirectorが見つかりません。");
            }

            Camera camera=Camera.main;
            if(camera==null){
                throw new InvalidOperationException("シーンにMainCameraタグのカメラが見つかりません。");
            }
            GalaxyBodyRegistry registry=UnityEngine.Object.FindAnyObjectByType<GalaxyBodyRegistry>();
            GalaxyCaptionController captionController=
                UnityEngine.Object.FindAnyObjectByType<GalaxyCaptionController>();
            if(registry==null||captionController==null){
                throw new InvalidOperationException("GalaxyのBody RegistryまたはCaption Controllerが見つかりません。");
            }

            GalaxyShowDefinition previousShow=director.Show;
            PoseScope logicalPoseScope=PoseScope.CaptureActiveScene();
            Directory.CreateDirectory(OutputFolder);

            var captured=new List<string>();
            var report=new StringBuilder();
            var canvasState=CanvasCaptureScope.Enter(camera);
            RenderTexture renderTexture=null;
            RenderTexture previousTarget=camera.targetTexture;
            RenderTexture previousActive=RenderTexture.active;
            Texture2D readback=null;
            bool previousDisableCulling=Omni.Logical.OmniCullingDebug.DisableCulling;

            try{
                director.SetShow(show);
                Omni.Logical.OmniCullingDebug.DisableCulling=disableCulling;
                renderTexture=new RenderTexture(CaptureWidth,CaptureHeight,24,RenderTextureFormat.ARGB32){
                    antiAliasing=1,
                };
                renderTexture.Create();
                readback=new Texture2D(CaptureWidth,CaptureHeight,TextureFormat.RGB24,false);
                camera.targetTexture=renderTexture;

                for(int i=0;i<times.Count;i++){
                    director.Evaluate(times[i]);

                    // 安全域外オブジェクトのカリング用Boundsはカメラ位置を基準に
                    // 書き換えられるため、カメラを大きく飛ばした直後の1回目は
                    // 前フレームの位置を基準にした結果になります。2回描いて確定させます。
                    RenderThroughPipeline(camera,renderTexture);
                    RenderThroughPipeline(camera,renderTexture);

                    RenderTexture.active=renderTexture;
                    readback.ReadPixels(new Rect(0.0f,0.0f,CaptureWidth,CaptureHeight),0,0);
                    readback.Apply(false);

                    string timeText=times[i].ToString("000000.000000",CultureInfo.InvariantCulture);
                    string path=Path.Combine(
                        OutputFolder,
                        $"{preset}_{i:000}_{timeText}s.png").Replace('\\','/');
                    File.WriteAllBytes(path,readback.EncodeToPNG());
                    captured.Add(path);

                    if(!show.TryResolveShot(times[i],out int shotIndex,out _,out _)){
                        throw new InvalidOperationException($"Shotを解決できません: t={times[i]:G17}");
                    }
                    GalaxyShot shot=show.Shots[shotIndex];
                    if(!registry.TryGetBodyRenderer(
                        shot.TargetIsland,shot.TargetBody,out MeshRenderer targetRenderer)){
                        throw new InvalidOperationException(
                            $"対象Rendererを解決できません: {shot.TargetIsland}/{shot.TargetBody}");
                    }
                    string targetMaskPath=Path.Combine(
                        OutputFolder,
                        $"{preset}_{i:000}_{timeText}s_target-id-mask.png").Replace('\\','/');
                    if(!GalaxyCaptureGpuEvidence.TryCaptureTargetMask(
                        camera,targetRenderer.gameObject,targetMaskPath,
                        out int targetPixelCount,out string maskFailure)){
                        throw new InvalidOperationException(
                            $"Shot {shotIndex} target GPU evidence failed: {maskFailure}");
                    }
                    if(!GalaxyCaptureGpuEvidence.TryDescribeCaption(
                        captionController,in shot,out string captionEvidence,out string captionFailure)){
                        throw new InvalidOperationException(
                            $"Shot {shotIndex} Caption evidence failed: {captionFailure}");
                    }

                    report.AppendLine(
                        $"sample={i} t={times[i]:G17}s " +
                        $"targetPixels={targetPixelCount} targetMask={targetMaskPath} " +
                        $"captionMain={EscapeEvidence(shot.CaptionMain)} " +
                        $"captionSub={EscapeEvidence(shot.CaptionSub)} {captionEvidence} " +
                        DescribeFraming(director,camera,show,times[i]));
                }
            }finally{
                Omni.Logical.OmniCullingDebug.DisableCulling=previousDisableCulling;
                // Evaluateはカメラと有効な島の天体へfloat由来の回転を設定します。
                // 保存済みSceneのraw limbを変えないよう、撮影前の正本を先に戻します。
                director.SetShow(previousShow);
                logicalPoseScope.Dispose();
                RenderTexture.active=previousActive;
                camera.targetTexture=previousTarget;
                canvasState.Exit();

                if(readback!=null){
                    UnityEngine.Object.DestroyImmediate(readback);
                }

                if(renderTexture!=null){
                    renderTexture.Release();
                    UnityEngine.Object.DestroyImmediate(renderTexture);
                }
            }

            var builder=new StringBuilder();
            builder.AppendLine($"Galaxy stills: preset={preset}, captured={captured.Count}, folder={OutputFolder}");
            builder.Append(report);
            return builder.ToString().TrimEnd();
        }

        private static string EscapeEvidence(string value){
            return (value??string.Empty)
                .Replace("\\","\\\\")
                .Replace("\r","\\r")
                .Replace("\n","\\n")
                .Replace(" ","\\s");
        }

        /// <summary>
        /// Edit Mode回帰テスト用に、指定したLogicalTransformのrawローカル姿勢を退避します。
        /// 実運用の撮影では<see cref="PoseScope.CaptureActiveScene"/>を使用します。
        /// </summary>
        internal static PoseScope CapturePosesForTesting(params Omni.Logical.Transform[] transforms){
            return PoseScope.Capture(transforms);
        }

        /// <summary>
        /// 静止画撮影前のLogical姿勢をraw limbのまま退避し、終了時に復元します。
        /// </summary>
        internal sealed class PoseScope:IDisposable{
            private readonly Entry[] m_Entries;
            private bool m_Disposed;

            private PoseScope(Entry[] entries){
                this.m_Entries=entries;
            }

            /// <summary>アクティブシーンの有効・無効を問わない全LogicalTransformを退避します。</summary>
            internal static PoseScope CaptureActiveScene(){
                Scene activeScene=SceneManager.GetActiveScene();
                Omni.Logical.Transform[] all=UnityEngine.Object.FindObjectsByType<Omni.Logical.Transform>(FindObjectsInactive.Include);
                var sceneTransforms=new List<Omni.Logical.Transform>(all.Length);
                for(int i=0;i<all.Length;i++){
                    Omni.Logical.Transform logical=all[i];
                    if(logical!=null&&logical.gameObject.scene==activeScene){
                        sceneTransforms.Add(logical);
                    }
                }

                return Capture(sceneTransforms);
            }

            /// <summary>指定されたLogicalTransform群をraw limbのまま退避します。</summary>
            internal static PoseScope Capture(IEnumerable<Omni.Logical.Transform> transforms){
                var entries=new List<Entry>();
                var seen=new HashSet<Omni.Logical.Transform>();
                if(transforms!=null){
                    foreach(Omni.Logical.Transform logical in transforms){
                        if(logical!=null&&seen.Add(logical)){
                            entries.Add(new Entry(logical,logical.CaptureRawLocalPose(),logical.gameObject.activeSelf));
                        }
                    }
                }

                // 親から同期しないと、子のworld安全判定が撮影中の親姿勢を見てしまいます。
                entries.Sort(Entry.CompareHierarchyDepth);
                return new PoseScope(entries.ToArray());
            }

            /// <summary>退避したrawローカル姿勢と有効状態を一度だけ復元します。</summary>
            public void Dispose(){
                if(this.m_Disposed){
                    return;
                }

                this.m_Disposed=true;
                // 有効状態の復元では SetActive(true) により LogicalTransform.OnEnable が走り、
                // 撮影中の有限な Unity Transform から論理姿勢を再初期化する場合があります。
                // raw姿勢を先に戻すと、その直後の OnEnable が最下位bitをfloat精度で失うため、
                // ライフサイクル通知をすべて終えてからraw正本を最後に復元します。
                for(int i=0;i<this.m_Entries.Length;i++){
                    this.m_Entries[i].RestoreActiveState();
                }

                for(int i=0;i<this.m_Entries.Length;i++){
                    this.m_Entries[i].RestorePose();
                }
            }

            private readonly struct Entry{
                private readonly Omni.Logical.Transform m_Transform;
                private readonly Omni.Logical.Transform.RawLocalPose m_Pose;
                private readonly bool m_ActiveSelf;

                internal Entry(Omni.Logical.Transform transform,in Omni.Logical.Transform.RawLocalPose pose,bool activeSelf){
                    this.m_Transform=transform;
                    this.m_Pose=pose;
                    this.m_ActiveSelf=activeSelf;
                }

                internal static int CompareHierarchyDepth(Entry left,Entry right){
                    return GetHierarchyDepth(left.m_Transform).CompareTo(GetHierarchyDepth(right.m_Transform));
                }

                internal void RestorePose(){
                    if(this.m_Transform!=null){
                        this.m_Transform.RestoreRawLocalPose(this.m_Pose);
                    }
                }

                internal void RestoreActiveState(){
                    if(this.m_Transform!=null&&this.m_Transform.gameObject.activeSelf!=this.m_ActiveSelf){
                        this.m_Transform.gameObject.SetActive(this.m_ActiveSelf);
                    }
                }

                private static int GetHierarchyDepth(Omni.Logical.Transform logical){
                    int depth=0;
                    for(Transform current=logical!=null?logical.transform.parent:null;current!=null;current=current.parent){
                        depth++;
                    }

                    return depth;
                }
            }
        }

        /// <summary>
        /// その時刻の構図を数値で説明します。画が想定どおりかを、絵を見る前に判断するためのものです。
        /// </summary>
        private static string DescribeFraming(GalaxyDirector director,Camera camera,GalaxyShowDefinition show,double time){
            if(!show.TryResolveShot(time,out int shotIndex,out _,out _)){
                return "shot=解決できません";
            }

            GalaxyShot shot=show.Shots[shotIndex];
            var registry=UnityEngine.Object.FindAnyObjectByType<GalaxyBodyRegistry>();
            if(registry==null||!registry.TryGetBodyWorldPosition(shot.TargetIsland,shot.TargetBody,out Omni.Logical.Position3 target,out GalaxyBodyInfo info)){
                return $"shot={shotIndex} {shot.TargetIsland}/{shot.TargetBody} 対象を解決できません";
            }

            Omni.Logical.Transform cameraPose=camera.GetComponent<Omni.Logical.Transform>();
            if(cameraPose==null||!cameraPose.TryGetWorldTrs(out Omni.Logical.Position3 cameraPosition,out Omni.Logical.Quaternion _,out Omni.Logical.Vector3 _)){
                return $"shot={shotIndex} カメラの論理位置を解決できません";
            }

            if(!Omni.Logical.Position3.TryDifference(target,cameraPosition,out Omni.Logical.Vector3 delta)||
                !Omni.Logical.Vector3.TryLength(delta,out Omni.Logical.Scalar distance)||
                !Omni.Logical.Scalar.TryDivide(distance,info.RadiusMeters,out Omni.Logical.Scalar logicalRadii)||
                !distance.TryToFloat(out float displayDistance)||
                !logicalRadii.TryToFloat(out float radii)||
                !info.RadiusMeters.TryToFloat(out float displayRadius)){
                return $"shot={shotIndex} Logical距離を表示境界へ変換できません";
            }

            // 対象が画面の縦方向に占める割合。これはGUI診断用の無次元値です。
            float angularDiameter=2.0f*Mathf.Atan(displayRadius/Mathf.Max(displayDistance,1.0f))*Mathf.Rad2Deg;
            float screenFraction=angularDiameter/camera.fieldOfView;

            string radialText="RadialCamera=NULL";
            RadialCamera radial=camera.GetComponent<RadialCamera>();
            if(radial!=null){
                float log2RenderDistance=Mathf.Log(displayDistance,2.0f)+radial.EffectiveLog2ViewScale;
                float log2LinearRadius=Mathf.Log(Mathf.Max(radial.linearRadius, float.Epsilon),2.0f);
                string region=log2RenderDistance<=log2LinearRadius?"線形域":"対数域";
                radialText=$"nearClip={radial.EffectiveNearClip} R={radial.linearRadius:0.0} log2RenderDist={log2RenderDistance:0.##} {region} camFar={camera.farClipPlane:0}";
            }

            // Omni自身のカリング診断を読みます。「消えた」ときに、それがカリングなのか
            // 頂点変換なのかを推測せずに切り分けるための正本です。
            var hidden=new StringBuilder();
            for(int layer=0;layer<Omni.Logical.OmniCullingDebug.LayerCount;layer++){
                var hideLayer=(Omni.Logical.OmniHideLayer)layer;
                int count=Omni.Logical.OmniCullingDebug.GetLastFrameCount(hideLayer);
                if(count>0){
                    hidden.Append($" {hideLayer}={count}");
                }
            }

            string hiddenText=hidden.ToString();
            if(string.IsNullOrEmpty(hiddenText)){
                hiddenText=" 非表示なし";
            }

            string rangeText=string.Empty;
            if(Omni.Logical.OmniCullingDebug.TryGetLastFrameCullingRange(camera,out Omni.Logical.OmniCullingRange range)){
                rangeText=$" cullNear={range.CullNear:0.##e+00} cullFar={range.CullFar:0.##e+00} unmapFailed={range.UnmapFailed}";
            }

            // Rendererへ実際に配布されたMaterialPropertyBlockを読みます。
            // Radialの描画システムがこのRendererを処理したかどうかの直接の証拠です。
            string blockText=" MPB=対象Renderer無し";
            if(registry.TryGetBodyRenderer(shot.TargetIsland,shot.TargetBody,out MeshRenderer targetRenderer)){
                var block=new MaterialPropertyBlock();
                targetRenderer.GetPropertyBlock(block);
                bool empty=block.isEmpty;
                float useRadial=block.GetFloat("_RadialGlobal_UseRadialTransform");
                Vector4 relative=block.GetVector("_RadialGlobal_RadialTransformRelative");
                float linearRadiusOnGpu=block.GetFloat("_RadialGlobal_LinearRadius");
                // Unity Bounds/Transformはfinite proxyであり、巨大Logical座標の正本ではありません。
                // ここではGPUへ渡ったcamera-relative値とLogical距離だけを診断します。
                blockText=$" MPB(empty={empty} useRadial={useRadial:0.##} linearR={linearRadiusOnGpu:0.#} rel={relative.x:0.##},{relative.y:0.##},{relative.z:0.##}) visible={targetRenderer.isVisible}";
            }

            rangeText+=blockText;

            return $"shot={shotIndex} {shot.TargetIsland}/{shot.TargetBody} dist={radii:0.00}r screen={screenFraction:0.00} {radialText}{rangeText} 非表示:{hiddenText}";
        }
        /// <summary>
        /// カメラを1回描画します。
        /// <para>
        /// <c>Camera.Render()</c> は SRP では正式な経路ではなく、
        /// <c>RenderPipelineManager.beginCameraRendering</c> が発火しません。それを使うと
        /// Radialの描画システムがこのカメラを処理せず、対数ワープのパラメータが
        /// 配布されないまま素のUnity座標で描かれます（結果として、遠方の天体は
        /// far clipの外に落ちて何も映らず、スカイボックスだけが残ります）。
        /// Unity 6 の描画リクエストAPIを使えば通常の描画と同じ経路を通ります。
        /// </para>
        /// </summary>
        /// <param name="camera">描画するカメラ。</param>
        /// <param name="destination">描き込み先。</param>
        internal static void RenderThroughPipeline(Camera camera,RenderTexture destination){
            var request=new UniversalRenderPipeline.SingleCameraRequest();
            if(RenderPipeline.SupportsRenderRequest(camera,request)){
                request.destination=destination;
                RenderPipeline.SubmitRenderRequest(camera,request);
                return;
            }

            // SRPが要求を受け付けない構成では従来の描画に倒します。
            camera.Render();
        }

        /// <summary>Galaxyシーンが開いていなければ開きます。</summary>
        private static void OpenSceneIfNeeded(){
            if(!EditorSceneManager.GetActiveScene().path.Equals(GalaxySceneBuilder.ScenePath,StringComparison.Ordinal)){
                EditorSceneManager.OpenScene(GalaxySceneBuilder.ScenePath,OpenSceneMode.Single);
            }
        }

        /// <summary>
        /// "standard:0,8,20:nocull" のような引数を分解します。
        /// 3つ目に nocull を付けると、Omni由来のカリングを全て切って撮影します
        /// （「消えているのはカリングか、頂点変換か」を切り分けるためのものです）。
        /// </summary>
        private static void ParseArguments(string arguments,out string preset,out List<double> times,out bool disableCulling){
            preset="standard";
            times=new List<double>();
            disableCulling=false;
            if(string.IsNullOrEmpty(arguments)){
                return;
            }

            string[] parts=arguments.Split(':');
            if(parts.Length>0&&!string.IsNullOrWhiteSpace(parts[0])){
                preset=parts[0].Trim().ToLowerInvariant();
            }

            if(parts.Length>1){
                string[] values=parts[1].Split(',');
                for(int i=0;i<values.Length;i++){
                    if(double.TryParse(values[i].Trim(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double value)){
                        times.Add(value);
                    }
                }
            }

            if(parts.Length>2&&string.Equals(parts[2].Trim(),"nocull",StringComparison.OrdinalIgnoreCase)){
                disableCulling=true;
            }
        }

        /// <summary>プリセット名からショー定義のパスを引きます。</summary>
        private static string ResolveShowPath(string preset){
            if(string.Equals(preset,"short",StringComparison.Ordinal)){
                return GalaxyShowAssetBuilder.ShortPath;
            }

            if(string.Equals(preset,"long",StringComparison.Ordinal)){
                return GalaxyShowAssetBuilder.LongPath;
            }

            return GalaxyShowAssetBuilder.StandardPath;
        }

        /// <summary>
        /// キャプション用のCanvasを撮影中だけカメラ経由の描画へ切り替えます。
        /// <para>
        /// Screen Space - Overlay のCanvasはカメラのRenderTextureには描かれません。
        /// 最終的な動画では文字が後処理の影響を受けないOverlayのままにしたいので、
        /// 撮影の間だけ Screen Space - Camera へ移し、終わったら必ず戻します。
        /// </para>
        /// </summary>
        private readonly struct CanvasCaptureScope{
            private readonly Canvas m_Canvas;
            private readonly RenderMode m_PreviousMode;
            private readonly Camera m_PreviousCamera;
            private readonly float m_PreviousPlaneDistance;

            private CanvasCaptureScope(Canvas canvas,RenderMode previousMode,Camera previousCamera,float previousPlaneDistance){
                this.m_Canvas=canvas;
                this.m_PreviousMode=previousMode;
                this.m_PreviousCamera=previousCamera;
                this.m_PreviousPlaneDistance=previousPlaneDistance;
            }

            /// <summary>撮影用の描画モードへ切り替えます。</summary>
            /// <param name="camera">描画に使うカメラ。</param>
            internal static CanvasCaptureScope Enter(Camera camera){
                Canvas canvas=UnityEngine.Object.FindAnyObjectByType<Canvas>();
                if(canvas==null){
                    return new CanvasCaptureScope(null,RenderMode.ScreenSpaceOverlay,null,0.0f);
                }

                var scope=new CanvasCaptureScope(canvas,canvas.renderMode,canvas.worldCamera,canvas.planeDistance);
                canvas.renderMode=RenderMode.ScreenSpaceCamera;
                canvas.worldCamera=camera;

                // ニアクリップ(0.3)より手前だと描かれないので、少し余裕を持たせます。
                canvas.planeDistance=1.0f;
                return scope;
            }

            /// <summary>元の描画モードへ戻します。</summary>
            internal void Exit(){
                if(this.m_Canvas==null){
                    return;
                }

                this.m_Canvas.renderMode=this.m_PreviousMode;
                this.m_Canvas.worldCamera=this.m_PreviousCamera;
                this.m_Canvas.planeDistance=this.m_PreviousPlaneDistance;
            }
        }
    }
}
