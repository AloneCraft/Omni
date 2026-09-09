using Omni;
using System;
using System.Collections.Generic;
using Omni.Core;
using Omni.Localization;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>Rendererを非表示にした層の種別です。</summary>
    public enum OmniHideLayer
    {
        /// <summary>ベイク済み外接球によるnear/farシェルカリングです。</summary>
        ShellCulling,

        /// <summary>Unity標準編集空間の安全域を越えたEditor側の非表示です。</summary>
        EditorBoundary,

        /// <summary>RadialTransform未対応マテリアルのカメラ単位非表示です。</summary>
        MaterialCompatibility,

        /// <summary>有限描画プロキシへ置き換えたことによる元Rendererの抑制です。</summary>
        FiniteProxy,

        /// <summary>有限描画プロキシ未対応として隔離した非表示です。</summary>
        Unsupported,
    }

    /// <summary>
    /// 第1層が実際に使ったカリング範囲です。描画空間のnear/farと、それを逆写像した実距離を
    /// 並べて持ちます。「実距離の下限が跳ね上がって手前を全部刈っている」ような状態を
    /// 数値で読めるようにするためのものです。
    /// </summary>
    public readonly struct OmniCullingRange
    {
        /// <summary>カメラの描画near clipです。</summary>
        public readonly float RenderNear;

        /// <summary>カメラの描画far clipです。</summary>
        public readonly float RenderFar;

        /// <summary>カリングに使った実距離の下限です。</summary>
        public readonly float CullNear;

        /// <summary>カリングに使った実距離の上限です。</summary>
        public readonly float CullFar;

        /// <summary>逆写像に失敗して実質カリング無しの範囲へ倒した場合はtrueです。</summary>
        public readonly bool UnmapFailed;

        internal OmniCullingRange(
            float renderNear,float renderFar,float cullNear,float cullFar,bool unmapFailed)
        {
            this.RenderNear=renderNear;
            this.RenderFar=renderFar;
            this.CullNear=cullNear;
            this.CullFar=cullFar;
            this.UnmapFailed=unmapFailed;
        }
    }

    /// <summary>
    /// そのフレームにカメラへ適用した論理 Near Clip の実値と、その決め方です。
    /// <para>
    /// 「手前が切れすぎる／切れなさすぎる」の切り分けには、論理 Near（設定値）だけでなく
    /// <b>実際に投影行列へ入った描画空間 near</b> と、それが厳密な平面だったのか保守的な
    /// 近似だったのかが要ります。<see cref="Omni.Logical.OmniCullingDebug.NoteCullingMatrix"/> と同じ理由で、
    /// 描画後に <see cref="Camera.projectionMatrix"/> を読み直しても復元できない情報
    /// （恒等領域だったので<b>上書きしなかった</b>、など）を含むため、<b>決めた時点で</b>記録します。
    /// </para>
    /// </summary>
    public readonly struct OmniNearClip
    {
        /// <summary>論理 Near Clip の解決に成功した場合は true です。</summary>
        public readonly bool Resolved;

        /// <summary>ハードウェア Near 平面が論理 Near 平面と厳密に一致する構成なら true です。</summary>
        public readonly bool HardwarePlaneMatches;

        /// <summary>平行投影として解決した場合は true です。</summary>
        public readonly bool Orthographic;

        /// <summary>設定された論理 Near 距離（論理メートル）です。</summary>
        public readonly Omni.Logical.Scalar Near;

        /// <summary>実際に投影行列へ入れた描画空間 near です。</summary>
        public readonly float RenderNear;

        /// <summary><see cref="Camera.nearClipPlane"/> の値です。</summary>
        public readonly float CameraNear;

        /// <summary>安全 near の評価に使った、視錐台対角方向のコサインです。</summary>
        public readonly float CosMinAngle;

        /// <summary>画面中央での過小クリップ率です。厳密な構成では 0 です。</summary>
        public readonly float CenterUnderClipRatio;

        internal OmniNearClip(
            bool resolved,bool hardwarePlaneMatches,bool orthographic,
            in Omni.Logical.Scalar logicalNear,float renderNear,float cameraNear,
            float cosMinAngle,float centerUnderClipRatio)
        {
            this.Resolved=resolved;
            this.HardwarePlaneMatches=hardwarePlaneMatches;
            this.Orthographic=orthographic;
            this.Near=logicalNear;
            this.RenderNear=renderNear;
            this.CameraNear=cameraNear;
            this.CosMinAngle=cosMinAngle;
            this.CenterUnderClipRatio=centerUnderClipRatio;
        }
    }

    /// <summary>
    /// そのフレームにカメラへ適用したワープ経路と、恒等（ワープなし）を選んだ判断材料です。
    /// <para>
    /// 「互換性非表示」が跳ね上がるときの原因はほぼ恒等分岐ですが、恒等を選ぶ3条件
    /// （ワープ全体の有効／ワープ元ドライバの解決／平行投影）はどれも描画後に読み直しても
    /// 当時の値を復元できません。<see cref="Omni.Logical.OmniCullingDebug.NoteCullingMatrix"/> と同じ理由で、
    /// <b>決めた時点で</b>記録します。
    /// </para>
    /// </summary>
    public readonly struct OmniWarpMode
    {
        /// <summary>恒等（ワープなし）で描いた場合はtrueです。</summary>
        public readonly bool Identity;

        /// <summary>ワープ全体が有効だったかどうかです。</summary>
        public readonly bool WarpEnabled;

        /// <summary>このカメラのワープ元ドライバを解決できたかどうかです。</summary>
        public readonly bool HasDriver;

        /// <summary>描画カメラが平行投影だったかどうかです。</summary>
        public readonly bool Orthographic;

        internal OmniWarpMode(bool identity,bool warpEnabled,bool hasDriver,bool orthographic)
        {
            this.Identity=identity;
            this.WarpEnabled=warpEnabled;
            this.HasDriver=hasDriver;
            this.Orthographic=orthographic;
        }
    }

    /// <summary>CameraへFar Clip拡張を判断した時点の入力と適用値です。</summary>
    public readonly struct OmniProjectionClip
    {
        public readonly float NeededFar;
        public readonly float InputFar;
        public readonly float AppliedFar;
        public readonly bool IncludedRadialIdentityBounds;
        public readonly bool HadRadialIdentityBounds;
        public readonly bool Overridden;

        internal OmniProjectionClip(
            float neededFar,float inputFar,float appliedFar,
            bool includedRadialIdentityBounds,bool hadRadialIdentityBounds,bool overridden)
        {
            this.NeededFar=neededFar;
            this.InputFar=inputFar;
            this.AppliedFar=appliedFar;
            this.IncludedRadialIdentityBounds=includedRadialIdentityBounds;
            this.HadRadialIdentityBounds=hadRadialIdentityBounds;
            this.Overridden=overridden;
        }
    }

    /// <summary>
    /// そのフレームにカメラの目（<see cref="Camera.worldToCameraMatrix"/>）をワープ中心基準へ
    /// 上書きしたかどうかと、その判断材料です。
    /// <para>
    /// 自己中心モードでこの上書きが誤って適用されると、目とワープ中心が別々の座標系で解決されて
    /// 食い違い、本来ゼロであるべき相対位置が非ゼロになって画面が変形します。この構造体は
    /// 「目とワープ中心の距離」を1行で読めるようにし、変形が残ったときに「まだ乖離があるのか」
    /// 「乖離0なのに崩れているのか（別の既知問題）」を推測せず切り分けるためのものです。
    /// <see cref="Omni.Logical.OmniCullingDebug.NoteCullingMatrix"/>と同じ理由で、<b>適用した時点で</b>記録します。
    /// </para>
    /// </summary>
    public readonly struct OmniEyeOverride
    {
        /// <summary>目の位置をワープ後の値へ上書きした場合はtrueです。</summary>
        public readonly bool Applied;

        /// <summary>ワープ中心（driverの物理位置）です。</summary>
        public readonly global::UnityEngine.Vector3 WarpCenter;

        /// <summary>上書き後（または上書きしなかった場合はカメラの物理位置）の目の位置です。</summary>
        public readonly global::UnityEngine.Vector3 EyeRenderPosition;

        /// <summary>目とワープ中心の距離です。</summary>
        public float Distance => global::UnityEngine.Vector3.Distance(WarpCenter,EyeRenderPosition);

        internal OmniEyeOverride(bool applied,global::UnityEngine.Vector3 warpCenter,global::UnityEngine.Vector3 eyeRenderPosition)
        {
            this.Applied=applied;
            this.WarpCenter=warpCenter;
            this.EyeRenderPosition=eyeRenderPosition;
        }
    }
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni", sourceAssembly: null, sourceClassName: "OmniCullingDebug")]

    /// <summary>
    /// Omni由来のカリングと非表示を一括でfail-openへ倒すデバッグスイッチと、
    /// 「どの層が何件消したか」「どのカリング行列と範囲を使ったか」のフレーム単位スナップショットです。
    /// <para>
    /// 対数圧縮は頂点シェーダーの中でしか起きないため、UnityのCPU側（Transform、
    /// Renderer.bounds、錐台カリング、ソート）は常に圧縮前の実座標を見ています。
    /// この食い違いを埋める補正が近似である以上、可視のはずの対象が消える事故は
    /// 原理的に起こり得ます。そのとき「カリングが原因か」「頂点変換が原因か」を
    /// 推測ではなく切り分けるための診断用スイッチです。
    /// </para>
    /// <para>
    /// カリング行列と範囲を<b>適用した時点で</b>記録するのが要点です。Scene Viewカメラの
    /// 上書きはendCameraRenderingで毎フレーム解除されるため、あとから
    /// <see cref="Camera.cullingMatrix"/>を読んでも標準の錐台しか得られません。
    /// </para>
    /// <para>
    /// <see cref="UseCulling"/> はEditorセッション限定の上書きで、シリアライズしません。
    /// OFFの間は本来の見え方ではないため、Omni Debug Overlayが常時警告を表示します。
    /// </para>
    /// </summary>
    public static class OmniCullingDebug
    {
        private readonly struct CullingMatrixRecord
        {
            internal readonly Matrix4x4 Matrix;
            internal readonly string Source;

            internal CullingMatrixRecord(in Matrix4x4 matrix,string source)
            {
                this.Matrix=matrix;
                this.Source=source;
            }
        }

        private static readonly int s_LayerCount=Enum.GetValues(typeof(Omni.Logical.OmniHideLayer)).Length;
        private static readonly Dictionary<Renderer,Omni.Logical.OmniHideLayer> s_PendingLayers=new();
        private static readonly Dictionary<Renderer,Omni.Logical.OmniHideLayer> s_LastFrameLayers=new();
        private static readonly Dictionary<Camera,CullingMatrixRecord> s_PendingMatrices=new();
        private static readonly Dictionary<Camera,CullingMatrixRecord> s_LastFrameMatrices=new();
        private static readonly Dictionary<Camera,Omni.Logical.OmniCullingRange> s_PendingRanges=new();
        private static readonly Dictionary<Camera,Omni.Logical.OmniCullingRange> s_LastFrameRanges=new();
        private static readonly Dictionary<Camera,Omni.Logical.OmniWarpMode> s_PendingWarpModes=new();
        private static readonly Dictionary<Camera,Omni.Logical.OmniWarpMode> s_LastFrameWarpModes=new();
        private static readonly Dictionary<Camera,Omni.Logical.OmniEyeOverride> s_PendingEyeOverrides=new();
        private static readonly Dictionary<Camera,Omni.Logical.OmniEyeOverride> s_LastFrameEyeOverrides=new();
        private static readonly Dictionary<Camera,Omni.Logical.OmniNearClip> s_PendingNearClips=new();
        private static readonly Dictionary<Camera,Omni.Logical.OmniNearClip> s_LastFrameNearClips=new();
        private static readonly Dictionary<Camera,Omni.Logical.OmniProjectionClip> s_PendingProjectionClips=new();
        private static readonly Dictionary<Camera,Omni.Logical.OmniProjectionClip> s_LastFrameProjectionClips=new();
        private static readonly int[] s_PendingCounts=
            new int[Enum.GetValues(typeof(Omni.Logical.OmniHideLayer)).Length];
        private static readonly int[] s_LastFrameCounts=
            new int[Enum.GetValues(typeof(Omni.Logical.OmniHideLayer)).Length];
        private static int s_PendingFrame=-1;

        /// <summary>
        /// Omni由来のカリングと非表示を使用するかどうかです。既定は<c>true</c>です。
        /// <c>false</c>の間は全てfail-openへ倒して表示し、欠落がカリング由来かを診断できます。
        /// 有限描画プロキシだけは維持します（隠す仕組みではなく描く仕組みであり、
        /// 外すと巨大TransformがUnityネイティブへ直接渡ってInvalid worldAABBを踏むため）。
        /// </summary>
        public static bool UseCulling { get; set; } = true;

        /// <summary>
        /// 旧設定との互換用の否定形プロパティです。新規コードとUIは
        /// <see cref="UseCulling"/>を使用してください。
        /// </summary>
        public static bool DisableCulling
        {
            get => !UseCulling;
            set => UseCulling = !value;
        }

        /// <summary>集計対象の層数です。</summary>
        public static int LayerCount=>s_LayerCount;

        /// <summary>
        /// フレーム境界を検出し、蓄積中の集計を「直近フレーム」として確定します。
        /// 描画開始のたびに呼んでください。同一フレーム内の再呼び出しは何もしません。
        /// </summary>
        public static void BeginFrame()
        {
            BeginFrame(Time.renderedFrameCount);
        }

        /// <summary>フレーム番号を明示して境界を進めます。テストから使います。</summary>
        internal static void BeginFrame(int frame)
        {
            if(frame==s_PendingFrame)
            {
                return;
            }

            CopyInto(s_PendingLayers,s_LastFrameLayers);
            CopyInto(s_PendingMatrices,s_LastFrameMatrices);
            CopyInto(s_PendingRanges,s_LastFrameRanges);
            CopyInto(s_PendingWarpModes,s_LastFrameWarpModes);
            CopyInto(s_PendingEyeOverrides,s_LastFrameEyeOverrides);
            CopyInto(s_PendingNearClips,s_LastFrameNearClips);
            CopyInto(s_PendingProjectionClips,s_LastFrameProjectionClips);
            Array.Copy(s_PendingCounts,s_LastFrameCounts,s_PendingCounts.Length);
            s_PendingLayers.Clear();
            s_PendingMatrices.Clear();
            s_PendingRanges.Clear();
            s_PendingWarpModes.Clear();
            s_PendingEyeOverrides.Clear();
            s_PendingNearClips.Clear();
            s_PendingProjectionClips.Clear();
            Array.Clear(s_PendingCounts,0,s_PendingCounts.Length);
            s_PendingFrame=frame;
        }

        /// <summary>
        /// ある層がRendererを非表示にしたことを記録します。
        /// 同一フレーム内で複数の層が同じRendererを消した場合は、最初の層だけを残します。
        /// </summary>
        public static void NoteHidden(Renderer renderer,Omni.Logical.OmniHideLayer layer)
        {
            if(renderer==null||!s_PendingLayers.TryAdd(renderer,layer))
            {
                return;
            }

            s_PendingCounts[(int)layer]++;
        }

        /// <summary>
        /// そのフレームでカメラへ実際に適用したカリング行列と、その出所を記録します。
        /// 同一フレーム内で複数回適用された場合は<b>最後の適用</b>が残ります
        /// （実際に描画へ効くのも最後の適用のため）。
        /// </summary>
        public static void NoteCullingMatrix(Camera camera,in Matrix4x4 matrix,string source)
        {
            if(camera==null)
            {
                return;
            }

            s_PendingMatrices[camera]=new CullingMatrixRecord(in matrix,source);
        }

        /// <summary>第1層が実際に使ったカリング範囲を記録します。</summary>
        public static void NoteCullingRange(
            Camera camera,float renderNear,float renderFar,
            float cullNear,float cullFar,bool unmapFailed)
        {
            if(camera==null)
            {
                return;
            }

            s_PendingRanges[camera]=new Omni.Logical.OmniCullingRange(
                renderNear,renderFar,cullNear,cullFar,unmapFailed);
        }

        /// <summary>
        /// そのフレームにカメラへ適用したワープ経路と、その判断材料を記録します。
        /// 恒等かどうかを決めた直後に呼んでください。
        /// </summary>
        public static void NoteWarpMode(
            Camera camera,bool identity,bool warpEnabled,bool hasDriver,bool orthographic)
        {
            if(camera==null)
            {
                return;
            }

            s_PendingWarpModes[camera]=new Omni.Logical.OmniWarpMode(
                identity,warpEnabled,hasDriver,orthographic);
        }

        /// <summary>
        /// そのフレームにカメラの目をワープ中心基準へ上書きしたかどうかと、その判断材料を記録します。
        /// 上書きの適否を決めた直後に呼んでください。
        /// </summary>
        public static void NoteEyeOverride(
            Camera camera,bool applied,global::UnityEngine.Vector3 warpCenter,global::UnityEngine.Vector3 eyeRenderPosition)
        {
            if(camera==null)
            {
                return;
            }

            s_PendingEyeOverrides[camera]=new Omni.Logical.OmniEyeOverride(applied,warpCenter,eyeRenderPosition);
        }

        /// <summary>
        /// そのフレームにカメラへ適用した論理 Near Clip の実値を記録します。
        /// near を決めた直後に呼んでください。
        /// </summary>
        public static void NoteNearClip(
            Camera camera,bool resolved,bool hardwarePlaneMatches,bool orthographic,
            in Omni.Logical.Scalar logicalNear,float renderNear,float cameraNear,
            float cosMinAngle,float centerUnderClipRatio)
        {
            if(camera==null)
            {
                return;
            }

            s_PendingNearClips[camera]=new Omni.Logical.OmniNearClip(
                resolved,hardwarePlaneMatches,orthographic,in logicalNear,
                renderNear,cameraNear,cosMinAngle,centerUnderClipRatio);
        }

        /// <summary>Far Clip拡張の判断値を、Camera状態を復元する前に記録します。</summary>
        public static void NoteProjectionClip(
            Camera camera,float neededFar,float inputFar,float appliedFar,
            bool includedRadialIdentityBounds,bool hadRadialIdentityBounds,bool overridden)
        {
            if(camera==null)
            {
                return;
            }

            s_PendingProjectionClips[camera]=new Omni.Logical.OmniProjectionClip(
                neededFar,inputFar,appliedFar,
                includedRadialIdentityBounds,hadRadialIdentityBounds,overridden);
        }

        /// <summary>直近に確定したフレームで、その層が非表示にした件数です。</summary>
        public static int GetLastFrameCount(Omni.Logical.OmniHideLayer layer)
        {
            int index=(int)layer;
            if(index<0||index>=s_LastFrameCounts.Length)
            {
                return 0;
            }

            return s_LastFrameCounts[index];
        }

        /// <summary>直近に確定したフレームで、そのRendererを消した層を取得します。</summary>
        public static bool TryGetLastFrameLayer(Renderer renderer,out Omni.Logical.OmniHideLayer layer)
        {
            if(renderer!=null&&s_LastFrameLayers.TryGetValue(renderer,out layer))
            {
                return true;
            }

            layer=default;
            return false;
        }

        /// <summary>直近に確定したフレームで、そのカメラへ適用したカリング行列を取得します。</summary>
        public static bool TryGetLastFrameCullingMatrix(
            Camera camera,out Matrix4x4 matrix,out string source)
        {
            if(camera!=null&&s_LastFrameMatrices.TryGetValue(camera,out CullingMatrixRecord record))
            {
                matrix=record.Matrix;
                source=record.Source;
                return true;
            }

            matrix=Matrix4x4.identity;
            source=null;
            return false;
        }

        /// <summary>直近に確定したフレームで、そのカメラに使ったカリング範囲を取得します。</summary>
        public static bool TryGetLastFrameCullingRange(Camera camera,out Omni.Logical.OmniCullingRange range)
        {
            if(camera!=null&&s_LastFrameRanges.TryGetValue(camera,out range))
            {
                return true;
            }

            range=default;
            return false;
        }

        /// <summary>直近に確定したフレームで、そのカメラへ適用したワープ経路を取得します。</summary>
        public static bool TryGetLastFrameWarpMode(Camera camera,out Omni.Logical.OmniWarpMode mode)
        {
            if(camera!=null&&s_LastFrameWarpModes.TryGetValue(camera,out mode))
            {
                return true;
            }

            mode=default;
            return false;
        }

        /// <summary>直近に確定したフレームで、そのカメラの目の上書き状況を取得します。</summary>
        public static bool TryGetLastFrameEyeOverride(Camera camera,out Omni.Logical.OmniEyeOverride value)
        {
            if(camera!=null&&s_LastFrameEyeOverrides.TryGetValue(camera,out value))
            {
                return true;
            }

            value=default;
            return false;
        }

        /// <summary>直近に確定したフレームで、そのカメラへ適用した論理 Near Clip を取得します。</summary>
        public static bool TryGetLastFrameNearClip(Camera camera,out Omni.Logical.OmniNearClip value)
        {
            if(camera!=null&&s_LastFrameNearClips.TryGetValue(camera,out value))
            {
                return true;
            }

            value=default;
            return false;
        }

        /// <summary>
        /// 蓄積中（確定前）のフレームで、そのカメラへ適用した論理 Near Clip を取得します。
        /// フレーム境界を跨がずに検証したいテストから使います。
        /// </summary>
        internal static bool TryGetPendingNearClip(Camera camera,out Omni.Logical.OmniNearClip value)
        {
            if(camera!=null&&s_PendingNearClips.TryGetValue(camera,out value))
            {
                return true;
            }

            value=default;
            return false;
        }

        public static bool TryGetLastFrameProjectionClip(
            Camera camera,out Omni.Logical.OmniProjectionClip value)
        {
            if(camera!=null&&s_LastFrameProjectionClips.TryGetValue(camera,out value))
            {
                return true;
            }

            value=default;
            return false;
        }

        internal static bool TryGetPendingProjectionClip(
            Camera camera,out Omni.Logical.OmniProjectionClip value)
        {
            if(camera!=null&&s_PendingProjectionClips.TryGetValue(camera,out value))
            {
                return true;
            }

            value=default;
            return false;
        }

        /// <summary>蓄積中（確定前）のフレームでその層が非表示にした件数です。テストから使います。</summary>
        internal static int GetPendingCount(Omni.Logical.OmniHideLayer layer)
        {
            int index=(int)layer;
            if(index<0||index>=s_PendingCounts.Length)
            {
                return 0;
            }

            return s_PendingCounts[index];
        }

        /// <summary>層のローカライズ済み表示名です。</summary>
        public static string GetLayerDisplayName(Omni.Logical.OmniHideLayer layer)
        {
            switch(layer)
            {
                case Omni.Logical.OmniHideLayer.ShellCulling:
                {
                    return OmniL10n.Tr("Shell Culling");
                }
                case Omni.Logical.OmniHideLayer.EditorBoundary:
                {
                    return OmniL10n.Tr("Editor Boundary");
                }
                case Omni.Logical.OmniHideLayer.MaterialCompatibility:
                {
                    return OmniL10n.Tr("Compatibility Hidden");
                }
                case Omni.Logical.OmniHideLayer.FiniteProxy:
                {
                    return OmniL10n.Tr("Finite Proxy");
                }
                case Omni.Logical.OmniHideLayer.Unsupported:
                {
                    return OmniL10n.Tr("Unsupported Isolation");
                }
                default:
                {
                    return layer.ToString();
                }
            }
        }

        /// <summary>デバッグ上書きと集計を既定値へ戻します。</summary>
        public static void ResetDefaults()
        {
            UseCulling=true;
            s_PendingLayers.Clear();
            s_LastFrameLayers.Clear();
            s_PendingMatrices.Clear();
            s_LastFrameMatrices.Clear();
            s_PendingRanges.Clear();
            s_LastFrameRanges.Clear();
            s_PendingWarpModes.Clear();
            s_LastFrameWarpModes.Clear();
            s_PendingEyeOverrides.Clear();
            s_LastFrameEyeOverrides.Clear();
            s_PendingNearClips.Clear();
            s_LastFrameNearClips.Clear();
            s_PendingProjectionClips.Clear();
            s_LastFrameProjectionClips.Clear();
            Array.Clear(s_PendingCounts,0,s_PendingCounts.Length);
            Array.Clear(s_LastFrameCounts,0,s_LastFrameCounts.Length);
            s_PendingFrame=-1;
        }

        private static void CopyInto<TKey,TValue>(
            Dictionary<TKey,TValue> source,Dictionary<TKey,TValue> destination)
        {
            destination.Clear();
            foreach(KeyValuePair<TKey,TValue> pair in source)
            {
                destination.Add(pair.Key,pair.Value);
            }
        }
    }
}
