using Omni.Core;
using UnityEngine;

namespace Omni{
    /// <summary>
    /// Radial描画のビュー種別です。SaturnのBRG v1は<see cref="Camera"/>だけを描画対象にし、
    /// それ以外はカリングを省略するfail-open経路へ渡します。
    /// </summary>
    public enum RadialViewKind{
        /// <summary>Game Viewなど、プレイヤー向けの通常カメラです。</summary>
        Camera,
        /// <summary>Unity EditorのScene Viewです。</summary>
        SceneView,
        /// <summary>Inspector等のPreviewカメラです。</summary>
        Preview,
        /// <summary>反射プローブなどのReflectionカメラです。</summary>
        Reflection,
        /// <summary>上記へ分類できないカメラです。</summary>
        Other,
    }

    /// <summary>
    /// BRG専用シェーダーとCPUカリングが共有する、カメラ相対Radial GPU frameです。
    /// この値は<see cref="Shader.SetGlobalFloat(int,float)"/>から再取得せず、
    /// <see cref="RadialViewSnapshot"/>を経由してカメラ別に受け渡します。
    /// SaturnシーンのMesoリングBRG描画で使用します。
    /// </summary>
    public readonly struct RadialGpuFrame{
        /// <summary>放射スケールSです。</summary>
        public readonly float RadialScale;

        /// <summary>Radialワープモードの数値です。</summary>
        public readonly float Mode;

        /// <summary>線形領域の半径Rです。</summary>
        public readonly float LinearRadius;

        /// <summary>View Scaleの2進対数です。</summary>
        public readonly float Log2ViewScale;

        /// <summary>ワープ中心から見た目の相対位置の仮数です。</summary>
        public readonly Vector4 EyeRelative;

        /// <summary><see cref="EyeRelative"/>の2進指数です。</summary>
        public readonly float EyeRelativeExponent;

        /// <summary>位置を含まないview行列の第0行です。</summary>
        public readonly Vector4 ViewRow0;

        /// <summary>位置を含まないview行列の第1行です。</summary>
        public readonly Vector4 ViewRow1;

        /// <summary>位置を含まないview行列の第2行です。</summary>
        public readonly Vector4 ViewRow2;

        /// <summary>
        /// すべてのGPU入力が有限かを返します。falseならBRGは可視側へ倒します。
        /// </summary>
        public bool IsFinite=>
            IsFiniteValue(this.RadialScale)&&IsFiniteValue(this.Mode)&&
            IsFiniteValue(this.LinearRadius)&&IsFiniteValue(this.Log2ViewScale)&&
            IsFiniteValue(this.EyeRelative)&&IsFiniteValue(this.EyeRelativeExponent)&&
            IsFiniteValue(this.ViewRow0)&&IsFiniteValue(this.ViewRow1)&&IsFiniteValue(this.ViewRow2);

        /// <summary>
        /// GPU frameをシェル判定へ使えるかを返します。ゼロ以下の尺度は退化としてfail-openにします。
        /// </summary>
        public bool IsUsable=>this.IsFinite&&this.RadialScale>0.0f&&this.LinearRadius>0.0f;


        /// <summary>
        /// GPU frameを構築します。
        /// </summary>
        /// <param name="radialScale">放射スケールS。有限な描画単位を渡します。</param>
        /// <param name="mode">Radialモード値。<see cref="RadialMode"/>に対応する値を渡します。</param>
        /// <param name="linearRadius">線形半径R。正で有限な描画単位を渡します。</param>
        /// <param name="log2ViewScale">View Scaleの2進対数。有限値を渡します。</param>
        /// <param name="eyeRelative">ワープ中心からの目の相対仮数。非有限成分は後段でfail-openになります。</param>
        /// <param name="eyeRelativeExponent">目の相対仮数の2進指数。非有限値は後段でfail-openになります。</param>
        /// <param name="viewRow0">位置を持たないview回転の第0行です。</param>
        /// <param name="viewRow1">位置を持たないview回転の第1行です。</param>
        /// <param name="viewRow2">位置を持たないview回転の第2行です。</param>
        public RadialGpuFrame(
            float radialScale,float mode,float linearRadius,float log2ViewScale,
            Vector4 eyeRelative,float eyeRelativeExponent,
            Vector4 viewRow0,Vector4 viewRow1,Vector4 viewRow2){
            this.RadialScale=radialScale;
            this.Mode=mode;
            this.LinearRadius=linearRadius;
            this.Log2ViewScale=log2ViewScale;
            this.EyeRelative=eyeRelative;
            this.EyeRelativeExponent=eyeRelativeExponent;
            this.ViewRow0=viewRow0;
            this.ViewRow1=viewRow1;
            this.ViewRow2=viewRow2;
        }

        private static bool IsFiniteValue(float value){
            return float.IsFinite(value);
        }

        private static bool IsFiniteValue(Vector4 value){
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&
                float.IsFinite(value.z)&&float.IsFinite(value.w);
        }
    }

    /// <summary>
    /// Logical座標系で解釈するカメラ錐台です。巨大な絶対float座標を使わず、
    /// <see cref="Origin"/>と方向・投影値だけでBRGの安全な入力を表します。
    /// SaturnシーンのMesoリングセル判定で使用します。
    /// </summary>
    public readonly struct RadialLogicalFrustum{
        /// <summary>
        /// 論理錐台の原点、すなわち描画カメラのLogical eyeです。
        /// <see cref="RadialViewSnapshot.WarpCenter"/>とは別の値であり、Observerでは一致しません。
        /// </summary>
        public readonly LogicalPosition3 Origin;

        /// <summary>論理錐台の前方向です。</summary>
        public readonly Vector3 Forward;

        /// <summary>論理錐台の上方向です。</summary>
        public readonly Vector3 Up;

        /// <summary>透視投影の垂直視野角です。</summary>
        public readonly float VerticalFieldOfViewDegrees;

        /// <summary>横幅/縦幅のアスペクト比です。</summary>
        public readonly float Aspect;

        /// <summary>平行投影かどうかです。</summary>
        public readonly bool IsOrthographic;

        /// <summary>平行投影時の縦方向半サイズです。</summary>
        public readonly float OrthographicSize;

        /// <summary>すべての錐台入力が安全に利用可能かどうかです。</summary>
        public readonly bool IsValid;

        /// <summary>
        /// 論理錐台を構築します。
        /// </summary>
        public RadialLogicalFrustum(
            in LogicalPosition3 origin,Vector3 forward,Vector3 up,
            float verticalFieldOfViewDegrees,float aspect,
            bool isOrthographic,float orthographicSize,bool isValid){
            this.Origin=origin;
            this.Forward=forward;
            this.Up=up;
            this.VerticalFieldOfViewDegrees=verticalFieldOfViewDegrees;
            this.Aspect=aspect;
            this.IsOrthographic=isOrthographic;
            this.OrthographicSize=orthographicSize;
            this.IsValid=isValid;
        }

        /// <summary>
        /// Unityカメラから有限な論理錐台を構築します。
        /// </summary>
        /// <param name="camera">描画中のカメラ。nullなら失敗します。</param>
        /// <param name="origin">Logical座標上の描画カメラeyeです。ワープ中心は渡しません。</param>
        /// <param name="frustum">成功時の有限な錐台。失敗時はfail-open用の無効値です。</param>
        /// <returns>BRGのカリング入力として安全な錐台を作れた場合はtrueです。</returns>
        public static bool TryCreate(
            Camera camera,in LogicalPosition3 origin,out RadialLogicalFrustum frustum){
            frustum=CreateFailOpen(in origin);
            if(camera==null||camera.transform==null){
                return false;
            }

            Vector3 forward=camera.transform.forward;
            Vector3 up=camera.transform.up;
            float fieldOfView=camera.fieldOfView;
            float aspect=camera.aspect;
            float orthographicSize=camera.orthographicSize;
            bool isOrthographic=camera.orthographic;
            if(!IsFinite(forward)||!IsFinite(up)||!float.IsFinite(aspect)||aspect<=0.0f||
                !float.IsFinite(fieldOfView)||fieldOfView<=0.0f||fieldOfView>=180.0f||
                !float.IsFinite(orthographicSize)||
                (isOrthographic&&orthographicSize<=0.0f)||
                forward.sqrMagnitude<=0.0f||up.sqrMagnitude<=0.0f||
                Vector3.Cross(forward,up).sqrMagnitude<=0.0f){
                return false;
            }

            frustum=new RadialLogicalFrustum(
                in origin,forward.normalized,up.normalized,fieldOfView,aspect,
                isOrthographic,orthographicSize,true);
            return true;
        }

        /// <summary>
        /// カリング不能時に使う無効錐台を返します。呼び出し側はこの値を見て全表示へ倒します。
        /// </summary>
        public static RadialLogicalFrustum CreateFailOpen(in LogicalPosition3 origin){
            return new RadialLogicalFrustum(
                in origin,Vector3.zero,Vector3.zero,0.0f,0.0f,false,0.0f,false);
        }

        private static bool IsFinite(Vector3 value){
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        }
    }

    /// <summary>
    /// 1回のカメラ描画に対応する不変Radialビュー状態です。
    /// BRGは<see cref="RadialViewRegistry"/>からこの値を取得し、Shader.SetGlobal*を
    /// 正本として参照しません。SaturnシーンのMesoリングBRG描画で使用します。
    /// </summary>
    public readonly struct RadialViewSnapshot{
        /// <summary>Unity 6.5のCamera.GetEntityId()です。旧GetInstanceIDは使いません。</summary>
        public readonly EntityId CameraInstanceId;

        /// <summary>Unity 6000のBatchCullingContext.viewIDと対応するEntityIdです。</summary>
        public readonly EntityId ViewId;


        /// <summary>EntityId.ToULongで正規化したBRG用ビューキーです。</summary>
        public readonly ulong ViewKey;

        /// <summary>Registryが発行する単調増加の描画revisionです。</summary>
        public readonly ulong FrameRevision;

        /// <summary>このSnapshotを公開したUnityフレーム番号です。</summary>
        public readonly int UnityFrameIndex;

        /// <summary>このビューの種別です。</summary>
        public readonly RadialViewKind ViewKind;

        /// <summary>Logical座標上のRadialワープ中心です。</summary>
        public readonly LogicalPosition3 WarpCenter;

        /// <summary>BRGのCPUカリングに渡す論理錐台です。</summary>
        public readonly RadialLogicalFrustum LogicalFrustum;

        /// <summary>
        /// Logical座標上の描画カメラeyeです。
        /// <see cref="WarpCenter"/>とは別のカメラ固有値であり、Observerではこの値を
        /// 論理距離・錐台の基準として使います。
        /// </summary>
        public LogicalPosition3 LogicalEye=>this.LogicalFrustum.Origin;

        /// <summary>
        /// 論理Near Clipです。CPU除外へ使う場合は、<see cref="LogicalNearClipMath"/>で
        /// 下方向へ保守化済みの値です。
        /// </summary>
        public readonly LogicalScalar LogicalNearClip;

        /// <summary>論理Far Clipです。</summary>
        public readonly LogicalScalar LogicalFarClip;

        /// <summary>Unity描画空間のNear Clipです。</summary>
        public readonly float RenderNearClip;

        /// <summary>Unity描画空間のFar Clipです。</summary>
        public readonly float RenderFarClip;

        /// <summary>CPU側のRadial写像設定です。</summary>
        public readonly RadialSettings Settings;

        /// <summary>BRG専用シェーダーへ渡すカメラ相対GPU frameです。</summary>
        public readonly RadialGpuFrame GpuFrame;

        /// <summary>このカメラでRadialワープが有効かどうかです。</summary>
        public readonly bool IsRadialActive;

        /// <summary>
        /// 描画cameraとRadialワープ中心が同じ意味上のeyeかどうかです。
        /// 浮動小数点位置の比較ではなく、Radial sourceの自己中心・所有関係から公開されます。
        /// </summary>
        public readonly bool IsEyeAtWarpCenter;

        /// <summary>カリング不能時に全表示へ倒す必要があるかどうかです。</summary>
        public readonly bool IsFailOpen;

        /// <summary>Saturn v1のBRGが描画を許可する通常カメラかどうかです。</summary>
        public bool IsBatchCameraView=>
            this.ViewKind==RadialViewKind.Camera&&this.IsCullingDataUsable;

        /// <summary>正確なカリングに必要な全入力が利用可能かどうかです。</summary>
        public bool IsCullingDataUsable=>
            !this.IsFailOpen&&this.LogicalFrustum.IsValid&&this.GpuFrame.IsUsable&&
            this.LogicalNearClip>LogicalScalar.Zero&&this.LogicalFarClip>LogicalScalar.Zero&&
            float.IsFinite(this.RenderNearClip)&&this.RenderNearClip>0.0f&&
            float.IsFinite(this.RenderFarClip)&&this.RenderFarClip>0.0f;

        /// <summary>
        /// Radialシェルの厳密除外を許可できるかを返します。
        /// Observerの非線形な逆写像領域では、eye距離だけで可視性を証明できないためfalseです。
        /// </summary>
        public bool CanUseLogicalShellCulling=>
            this.IsCullingDataUsable&&this.IsRadialActive&&this.IsEyeAtWarpCenter;

        /// <summary>
        /// 通常の論理視錐台のside planeを使えるかを返します。
        /// Radial activeかつObserverの場合はワープ後の可視領域が通常錐台と一致しないためfalseです。
        /// Near/farの除外には、別途<see cref="RadialShellPolicy"/>の保守的な関係値を使います。
        /// </summary>
        public bool CanUseLogicalConeCulling=>
            this.IsCullingDataUsable&&(!this.IsRadialActive||this.IsEyeAtWarpCenter);

        /// <summary>
        /// Radialビュー状態の草案を構築します。revisionとUnityフレーム番号は
        /// <see cref="RadialViewRegistry.Publish(Camera,EntityId,in RadialViewSnapshot,out RadialViewSnapshot)"/>
        /// が採番します。
        /// </summary>
        public RadialViewSnapshot(
            EntityId cameraInstanceId,EntityId viewId,RadialViewKind viewKind,
            in LogicalPosition3 warpCenter,in RadialLogicalFrustum logicalFrustum,
            in LogicalScalar logicalNearClip,in LogicalScalar logicalFarClip,
            float renderNearClip,float renderFarClip,in RadialSettings settings,
            in RadialGpuFrame gpuFrame,bool isRadialActive,bool isEyeAtWarpCenter,
            bool isFailOpen){
            this.CameraInstanceId=cameraInstanceId;
            this.ViewId=viewId;
            this.ViewKey=EntityId.ToULong(viewId);
            this.FrameRevision=0UL;
            this.UnityFrameIndex=-1;
            this.ViewKind=viewKind;
            this.WarpCenter=warpCenter;
            this.LogicalFrustum=logicalFrustum;
            this.LogicalNearClip=logicalNearClip;
            this.LogicalFarClip=logicalFarClip;
            this.RenderNearClip=renderNearClip;
            this.RenderFarClip=renderFarClip;
            this.Settings=settings;
            this.GpuFrame=gpuFrame;
            this.IsRadialActive=isRadialActive;
            this.IsEyeAtWarpCenter=isEyeAtWarpCenter;
            this.IsFailOpen=isFailOpen;
        }

        /// <summary>CameraのEntityIdと描画revisionがこのSnapshotに一致するかを返します。</summary>
        internal bool MatchesCamera(EntityId cameraInstanceId,ulong frameRevision){
            return this.CameraInstanceId==cameraInstanceId&&this.FrameRevision==frameRevision;
        }

        /// <summary>viewIDと描画revisionがこのSnapshotに一致するかを返します。</summary>
        public bool Matches(EntityId viewId,ulong frameRevision){
            return this.ViewId==viewId&&this.FrameRevision==frameRevision;
        }

        /// <summary>正規化済みビューキーとrevisionがこのSnapshotに一致するかを返します。</summary>
        internal bool MatchesViewKey(ulong viewKey,ulong frameRevision){
            return this.ViewKey==viewKey&&this.FrameRevision==frameRevision;
        }

        internal bool HasRegistryIdentity{
            get{
                return this.CameraInstanceId!=EntityId.None&&this.ViewId!=EntityId.None;
            }
        }

        internal RadialViewSnapshot WithFrameRevision(ulong frameRevision,int unityFrameIndex){
            return new RadialViewSnapshot(
                this.CameraInstanceId,this.ViewId,frameRevision,unityFrameIndex,
                this.ViewKind,in this.WarpCenter,in this.LogicalFrustum,
                in this.LogicalNearClip,in this.LogicalFarClip,
                this.RenderNearClip,this.RenderFarClip,in this.Settings,
                in this.GpuFrame,this.IsRadialActive,this.IsEyeAtWarpCenter,this.IsFailOpen);
        }

        private RadialViewSnapshot(
            EntityId cameraInstanceId,EntityId viewId,ulong frameRevision,int unityFrameIndex,
            RadialViewKind viewKind,in LogicalPosition3 warpCenter,
            in RadialLogicalFrustum logicalFrustum,in LogicalScalar logicalNearClip,
            in LogicalScalar logicalFarClip,float renderNearClip,float renderFarClip,
            in RadialSettings settings,in RadialGpuFrame gpuFrame,
            bool isRadialActive,bool isEyeAtWarpCenter,bool isFailOpen){
            this.CameraInstanceId=cameraInstanceId;
            this.ViewId=viewId;
            this.ViewKey=EntityId.ToULong(viewId);
            this.FrameRevision=frameRevision;
            this.UnityFrameIndex=unityFrameIndex;
            this.ViewKind=viewKind;
            this.WarpCenter=warpCenter;
            this.LogicalFrustum=logicalFrustum;
            this.LogicalNearClip=logicalNearClip;
            this.LogicalFarClip=logicalFarClip;
            this.RenderNearClip=renderNearClip;
            this.RenderFarClip=renderFarClip;
            this.Settings=settings;
            this.GpuFrame=gpuFrame;
            this.IsRadialActive=isRadialActive;
            this.IsEyeAtWarpCenter=isEyeAtWarpCenter;
            this.IsFailOpen=isFailOpen;
        }
    }
}
