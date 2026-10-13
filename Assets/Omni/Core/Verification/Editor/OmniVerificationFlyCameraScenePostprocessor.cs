using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Moon Surface検証Sceneの再生成後に、Verification所有のフライカメラ配線を復元します。
    /// 製品側の生成器からVerification assemblyへ逆参照させません。
    /// </summary>
    internal sealed class OmniVerificationFlyCameraScenePostprocessor : AssetPostprocessor
    {
        private static readonly string MoonSurfaceScenePath =
            OmniProductPaths.Combine("Verification/Functions/PlanetSurface/MoonSurfaceVerification.unity");
        private static bool s_InstallQueued;

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (s_InstallQueued || !importedAssets.Contains(
                    MoonSurfaceScenePath, StringComparer.Ordinal))
            {
                return;
            }

            // 配布 package（読み取り専用）の取り込みでは何もしない。Scene を開こうとすると、Unity が確認のダイアログで止まる（Unity 7 は開けない）。
            if (OmniVerificationFlyCameraSceneInstaller.IsInReadOnlyPackage(MoonSurfaceScenePath))
            {
                return;
            }

            s_InstallQueued = true;
            EditorApplication.delayCall += InstallMoonSurfaceCamera;
        }

        private static void InstallMoonSurfaceCamera()
        {
            s_InstallQueued = false;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            try
            {
                OmniVerificationFlyCameraSceneInstaller.InstallTarget(
                    MoonSurfaceScenePath,
                    "Main Camera");
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }
    }
}
