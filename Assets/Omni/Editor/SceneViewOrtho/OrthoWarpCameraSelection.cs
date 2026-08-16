using Omni.Core;
using Omni.Editor.State;
using UnityEngine;
using Unity.Mathematics;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// このScene ViewのOrthographic対数投影パラメータを解決する唯一の場所です。
    /// Orthographic対数投影はUnity Editor Scene View専用の編集支援機能でありゲーム実行時には
    /// 存在しないため、Perspective側の
    /// <c>Omni.Editor.SceneViewRadial.LogicalWarpCameraSelection</c>とは異なり
    /// 「ゲームカメラを基準にする」選択肢を持ちません。基準は常にScene Viewカメラ自身です
    /// （ScaleView_Plan B節・K節）。
    /// <para>
    /// 恒等領域（Hw/Hh）は既定でカメラの<see cref="Camera.orthographicSize"/>と
    /// <see cref="Camera.aspect"/>から自動導出しますが、<see cref="OmniViewState"/>に保持された
    /// 比率（四隅ドラッグ、ScaleView_Plan K節）で上書きできます。Dzは常に
    /// <see cref="Camera.orthographicSize"/>から自動導出します（K節の対象は画面上の2D矩形＝
    /// X/Yのみのため）。
    /// </para>
    /// </summary>
    internal static class OrthoWarpCameraSelection
    {
        /// <summary>
        /// 指定したScene Viewカメラの、現在有効なOrthographic対数投影パラメータを解決します。
        /// 恒等領域は既定で画面中央50%です。<see cref="Camera.orthographicSize"/>は既に
        /// 「画面の半分の高さ」（ワールド単位）を表すAPIのため、画面高さ全体の50%の
        /// 半分（中心から境界までの距離）は<c>orthographicSize * 0.5</c>になります。
        /// </summary>
        /// <param name="sceneViewCamera">対象Scene Viewのカメラ。</param>
        /// <param name="state">
        /// 恒等領域の半幅・半高の比率（<see cref="OmniViewState.OrthoIdentityHalfWidthFraction"/>・
        /// <see cref="OmniViewState.OrthoIdentityHalfHeightFraction"/>）を持つView状態。
        /// </param>
        /// <returns>解決済みの設定。<paramref name="sceneViewCamera"/>がnullなら既定値。</returns>
        public static OrthographicViewSettings ResolveSceneViewSettings(Camera sceneViewCamera, OmniViewState state)
        {
            if (sceneViewCamera == null)
            {
                return OrthographicViewSettings.Default;
            }

            double widthFraction = state?.OrthoIdentityHalfWidthFraction ?? OrthographicViewSettings.DefaultHalfExtentFraction;
            double heightFraction = state?.OrthoIdentityHalfHeightFraction ?? OrthographicViewSettings.DefaultHalfExtentFraction;

            double halfHeight = sceneViewCamera.orthographicSize * heightFraction;
            double halfWidth = sceneViewCamera.orthographicSize * sceneViewCamera.aspect * widthFraction;
            double halfDepth = sceneViewCamera.orthographicSize * 0.5;

            // 対数域が常に画面端ちょうどまで届くよう、SmaxをHw/Hhの画面比率から動的に求める
            // （ScaleView_Plan N節）。widthFraction=0.5（既定）ならSmaxX=2で、従来のDefaultSmaxと
            // 一致する。Dz（Z）は四隅ドラッグの対象外なので既定のSmaxのまま
            // （OrthographicViewSettingsコンストラクタの既定値に委ねる）。
            double smaxX = 1.0 / widthFraction;
            double smaxY = 1.0 / heightFraction;

            // 画面端／深度端が対応する正規化距離の上限（q_max）は、X/Y/Zとも同じ選択データ型
            // から一律に決める（ScaleView_Plan Q節）。OrthographicViewSettings内部でこのq_maxと
            // smaxX/Y/Z（画面上の到達点）から、Bounded関数へ渡す内部パラメータSmax_curveを
            // 解析的に再チューニングする（Q-4節）。
            double qMax = ResolveQMax(state?.OrthoLogGridDataType ?? OrthoLogGridDataType.Float);

            return new OrthographicViewSettings(
                halfWidth, halfHeight, halfDepth, smaxX, smaxY,
                qMaxX: qMax, qMaxY: qMax, qMaxZ: qMax);
        }

        /// <summary>
        /// 選択されたデータ型が表現できる最大値（q_max）を解決します（ScaleView_Plan Q-2節）。
        /// 符号対称（<c>|MinValue| == MaxValue</c>相当）を前提に、圧縮側は絶対値の上限だけを
        /// 扱うため<c>MaxValue</c>のみを使います。
        /// </summary>
        private static double ResolveQMax(OrthoLogGridDataType dataType)
        {
            return dataType switch
            {
                OrthoLogGridDataType.Logic => LogicalScalar.MaxValue.ToDouble(),
                _ => float.MaxValue,
            };
        }

        /// <summary>
        /// ワープ原点（グリッド平面・ワープ後オブジェクトの双方が共有する基準点）を解決する
        /// 唯一の場所です（ScaleView_Plan P節）。<paramref name="state"/>が保持するのは
        /// ワールド位置ではなく、「カメラ位置からカメラ前方への符号付きスカラー距離」
        /// （<see cref="OmniViewState.OrthoWarpDepthOffset"/>）だけであり、ここで毎フレーム
        /// <c>camPos + forward*offset</c>として再構成する。この構成により、Right/Up成分は
        /// 常にカメラの現在位置と一致する（＝視点をどう回転させても常に画面中央になる）ことが
        /// 代数的に保証される。以前はワールド位置（Vector3）を直接保持していたが、視点回転
        /// （pivotは動かずcamPosだけが回る）を追跡できず画面中心から外れる不具合があった
        /// （P-2節）。
        /// </summary>
        /// <param name="sceneViewCamera">対象Scene Viewのカメラ。</param>
        /// <param name="state">ワープ深度オフセットを持つView状態。</param>
        /// <returns>ワープ原点のワールド位置。<paramref name="sceneViewCamera"/>がnullならゼロ。</returns>
        public static Vector3 ResolveWarpOrigin(Camera sceneViewCamera, OmniViewState state)
        {
            if (sceneViewCamera == null)
            {
                return Vector3.zero;
            }

            float offset = state?.OrthoWarpDepthOffset ?? 0f;
            Transform camT = sceneViewCamera.transform;
            return camT.position + (camT.forward * offset);
        }


        internal static bool TryResolveLogicalWarpOrigin(
            Camera sceneViewCamera,OmniViewState state,out LogicalPosition3 logicalOrigin)
        {
            logicalOrigin=LogicalPosition3.Zero;
            if(sceneViewCamera==null)
            {
                return false;
            }

            Vector3 physicalOrigin=ResolveWarpOrigin(sceneViewCamera,state);
            double3 logical=LogicalFloatOrigin.UnityToLogical(new double3(
                physicalOrigin.x,physicalOrigin.y,physicalOrigin.z));
            if(!LogicalScalar.TryFromDouble(logical.x,out LogicalScalar x)||
                !LogicalScalar.TryFromDouble(logical.y,out LogicalScalar y)||
                !LogicalScalar.TryFromDouble(logical.z,out LogicalScalar z))
            {
                return false;
            }

            logicalOrigin=new LogicalPosition3(new LogicalVector3(x,y,z));
            return true;
        }
    }
}
