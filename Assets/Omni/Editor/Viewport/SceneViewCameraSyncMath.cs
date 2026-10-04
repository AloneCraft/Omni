using UnityEngine;

namespace Omni.Editor.Viewport
{
    /// <summary>
    /// 「基準カメラに視点を合わせる」で必要な座標・画角の計算だけを取り出した純関数群です。
    /// </summary>
    /// <remarks>
    /// <see cref="UnityEditor.SceneView"/>を生成せずにEditModeテストで検証できるよう、
    /// Unityのエディタ状態へ触れない計算だけをここへ集めています。
    /// </remarks>
    internal static class SceneViewCameraSyncMath
    {
        /// <summary>
        /// 視点(カメラ位置)を<paramref name="cameraPosition"/>へ一致させるためのピボットを求めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Scene Viewは<c>pivot</c>と<c>rotation</c>と<c>cameraDistance</c>から実カメラ位置を
        /// <c>pivot - rotation*forward*cameraDistance</c>として毎フレーム再計算します。
        /// したがってピボットへカメラ位置をそのまま代入すると、実カメラは
        /// <c>cameraDistance</c>だけ後方に置かれてしまいます。ここで前方へ押し戻します。
        /// </para>
        /// <para>
        /// 同じ式が<c>OmniSceneOverlay.TryMoveSceneViewCameraToLogical</c>にもあります。
        /// Scene Viewのピボット意味論(注視点であって視点ではない)はこの2箇所で共有されます。
        /// </para>
        /// </remarks>
        internal static Vector3 ComputePivot(Vector3 cameraPosition, Quaternion rotation, float cameraDistance)
        {
            return cameraPosition + rotation * new Vector3(0.0f, 0.0f, cameraDistance);
        }

        /// <summary>
        /// <see cref="ComputePivot"/>がピボットへ加える、視点からのオフセットだけを返します。
        /// </summary>
        /// <remarks>
        /// 固定小数点の論理ピボットを求める経路では、カメラ位置を論理座標へ変換したあとに
        /// このオフセットを加算します。float差分として扱えるのは、オフセットが
        /// <c>cameraDistance</c>という表示上の距離であって絶対座標ではないためです。
        /// </remarks>
        internal static Vector3 ComputePivotOffset(Quaternion rotation, float cameraDistance)
        {
            return rotation * new Vector3(0.0f, 0.0f, cameraDistance);
        }

        /// <summary>
        /// 基準カメラの実効的な垂直画角(度)を求めます。
        /// </summary>
        /// <remarks>
        /// Physical Cameraでは<see cref="Camera.fieldOfView"/>がセンサーサイズとGate Fitの
        /// 影響を受ける前の値なので、実際に描画へ使われる
        /// <see cref="Camera.GetGateFittedFieldOfView"/>を採用します。Gate FitがHorizontalや
        /// Fillでも正しい実効値が得られます。
        /// </remarks>
        /// <returns>Orthographicなカメラやnullではfalseを返します。</returns>
        internal static bool TryResolveReferenceVerticalFov(Camera camera, out float verticalFov)
        {
            verticalFov = 0.0f;
            if (camera == null || camera.orthographic)
            {
                return false;
            }

            float candidate = camera.usePhysicalProperties
                ? camera.GetGateFittedFieldOfView()
                : camera.fieldOfView;
            if (float.IsNaN(candidate) || float.IsInfinity(candidate) || candidate <= 0.0f)
            {
                return false;
            }

            verticalFov = candidate;
            return true;
        }

        /// <summary>
        /// 望みの垂直画角を得るために<c>SceneView.cameraSettings.fieldOfView</c>へ書くべき値を求めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Scene Viewは設定値をそのままカメラへ渡さず、ウィンドウのアスペクト比に応じた補正
        /// (内部の<c>GetVerticalFOV(aspectNeutralFOV)</c>)を挟みます。そのため
        /// <c>cameraSettings.fieldOfView</c>へXを書いても<c>camera.fieldOfView</c>はXになりません。
        /// </para>
        /// <para>
        /// 補正はtan空間の一様倍率<c>k</c>として振る舞い、<c>k</c>はアスペクト比だけに依存して
        /// 画角には依存しません。そこでUnityの内部定数へ依存せずに済むよう、現在適用されている
        /// 実測値1点から<c>k</c>を求めて逆算します。
        /// </para>
        /// </remarks>
        /// <param name="desiredVerticalFov">Scene Viewカメラに実現したい垂直画角(度)。</param>
        /// <param name="appliedVerticalFov">現在の<c>sceneView.camera.fieldOfView</c>(度)。</param>
        /// <param name="currentSetting">現在の<c>sceneView.cameraSettings.fieldOfView</c>(度)。</param>
        /// <param name="setting">書き込むべき設定値(度)。</param>
        internal static bool TrySolveAspectNeutralFov(
            float desiredVerticalFov, float appliedVerticalFov, float currentSetting, out float setting)
        {
            setting = currentSetting;
            if (!IsUsableAngle(desiredVerticalFov) ||
                !IsUsableAngle(appliedVerticalFov) ||
                !IsUsableAngle(currentSetting))
            {
                return false;
            }

            float appliedTan = Mathf.Tan(appliedVerticalFov * 0.5f * Mathf.Deg2Rad);
            float settingTan = Mathf.Tan(currentSetting * 0.5f * Mathf.Deg2Rad);
            if (appliedTan <= 0.0f || settingTan <= 0.0f)
            {
                return false;
            }

            float k = appliedTan / settingTan;
            if (float.IsNaN(k) || float.IsInfinity(k) || k <= 0.0f)
            {
                return false;
            }

            float desiredTan = Mathf.Tan(desiredVerticalFov * 0.5f * Mathf.Deg2Rad);
            float candidate = 2.0f * Mathf.Atan(desiredTan / k) * Mathf.Rad2Deg;
            if (!IsUsableAngle(candidate))
            {
                return false;
            }

            setting = candidate;
            return true;
        }

        /// <summary>
        /// Scene Viewが透視のカメラで描ける画角の下限（度）です。
        /// </summary>
        /// <remarks>
        /// Unityは画角の設定が<c>SceneView.kOrthoThresholdAngle</c>（Unity 6000.6で3°）以下だと、Scene Viewの指定が
        /// 透視（Persp）のままカメラを平行投影へ切り替えて描きます（実測: 設定0.52°で<c>sceneView.orthographic=false</c>、
        /// <c>camera.orthographic=true</c>）。Omniは透視・平行投影の判定と高精度ビューポートを<c>camera.orthographic</c>で
        /// 決めるので、この状態ではOverlayが平行投影用の欄を出し、Radialの仮想論理視点も使われず何も写りません。
        /// 余裕を持たせて4°を下限にします。
        /// </remarks>
        internal const float MinimumPerspectiveFieldOfView = 4.0f;

        /// <summary>Unityの Scene View の既定の画角（度、<c>SceneView.kDefaultPerspectiveFov</c>）です。</summary>
        internal const float DefaultPerspectiveFieldOfView = 60.0f;

        /// <summary>
        /// 基準カメラの垂直画角に合わせるとき、<c>SceneView.cameraSettings.fieldOfView</c>へ書く値を、透視を保つ下限付きで求めます。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 望みの画角と書く値の両方を<see cref="MinimumPerspectiveFieldOfView"/>以上にします（Unityの判定が補正の前後の
        /// どちらの画角に対してでも、透視のまま描かれるように）。基準カメラがそれより狭い（CosmicScaleの望遠で約1°）ときは、
        /// Scene Viewは下限の画角で表示します。
        /// </para>
        /// <para>
        /// カメラが今平行投影で描いている（<paramref name="cameraIsOrthographic"/>）ときは、<c>camera.fieldOfView</c>が
        /// 透視だったころの古い値のままなので、補正の倍率を求めません（求めると倍率が桁違いになり、合わせるたびに設定が
        /// 小さくなって平行投影から抜け出せなかった。実測: 0.52°→0.0077°）。望みの画角をそのまま書き、次の同期で補正します。
        /// </para>
        /// </remarks>
        internal static bool TrySolvePerspectiveSetting(
            float desiredVerticalFov, bool cameraIsOrthographic, float appliedVerticalFov, float currentSetting,
            out float setting)
        {
            setting = currentSetting;
            if (!IsUsableAngle(desiredVerticalFov))
            {
                return false;
            }

            float desired = Mathf.Max(desiredVerticalFov, MinimumPerspectiveFieldOfView);
            if (cameraIsOrthographic)
            {
                setting = desired;
                return true;
            }

            if (!TrySolveAspectNeutralFov(desired, appliedVerticalFov, currentSetting, out float solved))
            {
                return false;
            }

            setting = Mathf.Max(solved, MinimumPerspectiveFieldOfView);
            return true;
        }

        /// <summary>
        /// Scene Viewの指定が透視なのに、画角の設定が小さすぎてUnityがカメラを平行投影で描いている状態かを返します
        /// （<see cref="MinimumPerspectiveFieldOfView"/>参照）。Iso・2Dの指定や、透視への切替のアニメーション中で
        /// 画角が正常な場合はfalseです。
        /// </summary>
        internal static bool IsImplicitlyOrthographic(
            bool sceneViewOrthographic, bool cameraOrthographic, float fieldOfViewSetting)
        {
            return !sceneViewOrthographic && cameraOrthographic &&
                !(fieldOfViewSetting >= MinimumPerspectiveFieldOfView);
        }

        /// <summary>画角が有限で、0度と180度の間にあるかを返します。</summary>
        private static bool IsUsableAngle(float degrees)
        {
            return !float.IsNaN(degrees) && !float.IsInfinity(degrees) &&
                degrees > 0.0f && degrees < 180.0f;
        }
    }
}
