using System;
using System.Linq;
using Omni.Localization;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEditor.PackageManager.UI;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// 変形後の世界を別方向から俯瞰する観察Rig(Radial Observer Camera)をシーンへ置きます。
    /// 入口は Omni Manager のタブの並びの右の「観察カメラを置く」だけです(2026-11-17 利用者の判断。
    /// GameObject &gt; Omni に 1 項目だけのメニューを置くと、起点が分かれて混乱するため)。
    /// <para>
    /// Rig Prefabは Cinemachine を使います。Cinemachine は Omni の必須環境ではないため、このメニューは
    /// Cinemachine の型を参照せず（型名で有無を調べ）、未導入なら確認のうえ Package Manager から追加します。
    /// Omni.RadialObserver.Cinemachine などの assembly は Cinemachine が入るまでコンパイル対象外のため、
    /// 導入が終わり再コンパイルされるまで Prefab のスクリプトは未解決です。
    /// </para>
    /// </summary>
    internal static class OmniRadialObserverMenu
    {
        private const string PrefabGuid = "8fff3a104c875574f981785a8f094381";
        private const string ObserverSampleName = "Cinemachine Observer";
        private const string CinemachinePackageId = "com.unity.cinemachine";
        private const string CinemachineBrainTypeName = "Unity.Cinemachine.CinemachineBrain, Unity.Cinemachine";

        private static AddRequest s_AddRequest;

        // 更新前からこの GUID を参照しているシーンも、Cinemachine の導入後に復元する。
        [InitializeOnLoadMethod]
        private static void ScheduleObserverImport()
        {
            EditorApplication.delayCall += EnsureObserverImported;
        }

        private static void EnsureObserverImported()
        {
            if (!IsCinemachineAvailable() || !string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(PrefabGuid)))
            {
                return;
            }

            var sample = Sample.FindByPackage(OmniProductPaths.PackageName, null)
                .FirstOrDefault(item => item.displayName == ObserverSampleName);
            if (sample.displayName == ObserverSampleName && !sample.isImported)
            {
                sample.Import(Sample.ImportOptions.HideImportWindow);
            }
        }

        /// <summary>観察Rigを置きます。parent が null なら、選択中の GameObject の子(無ければ SceneMetaData の Root、それも無ければシーン直下)へ置きます。</summary>
        internal static void CreateRig(GameObject parent)
        {
            if (!IsCinemachineAvailable())
            {
                OfferCinemachineInstall();
                return;
            }

            EnsureObserverImported();
            string prefabPath = AssetDatabase.GUIDToAssetPath(PrefabGuid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                Debug.LogError(OmniL10n.Tr(
                    "[Omni] Radial Observer prefab was not found at '{0}'.", ObserverSampleName));
                return;
            }

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            if (parent == null)
            {
                parent = Selection.activeGameObject;
            }
            if (parent == null)
            {
                // SceneMetaDataを持つ複数シーン構成（Terminal／Garden／Cockpit／Oasis）では、Awakeで
                // Root・PlayerRig以外のシーン直下が全て非アクティブにされ、Rigが動かない。Rootの子へ置く。
                parent = ResolveSceneMetaDataRoot(
                    UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            }

            GameObjectUtility.SetParentAndAlign(instance, parent);
            Undo.RegisterCreatedObjectUndo(instance, "Create Radial Observer Camera");
            Selection.activeGameObject = instance;
        }

        /// <summary>
        /// シーンの <c>SceneMetaData.Root</c> を返します（無ければnull）。<c>SceneMetaData</c>は
        /// Assembly-CSharp（asmdefなし）にあるため、型名とフィールド名で読みます。
        /// </summary>
        internal static GameObject ResolveSceneMetaDataRoot(UnityEngine.SceneManagement.Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return null;
            }

            foreach (GameObject go in scene.GetRootGameObjects())
            {
                foreach (MonoBehaviour behaviour in go.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour == null || behaviour.GetType().Name != "SceneMetaData")
                    {
                        continue;
                    }

                    return behaviour.GetType().GetField("Root")?.GetValue(behaviour) as GameObject;
                }
            }

            return null;
        }

        internal static bool IsCinemachineAvailable()
        {
            return Type.GetType(CinemachineBrainTypeName, throwOnError: false) != null;
        }

        private static void OfferCinemachineInstall()
        {
            if (s_AddRequest != null && !s_AddRequest.IsCompleted)
            {
                Debug.Log(OmniL10n.Tr("[Omni] Cinemachine is already being installed."));
                return;
            }

            bool install = EditorUtility.DisplayDialog(
                OmniL10n.Tr("Radial Observer Camera"),
                OmniL10n.Tr(
                    "The Radial Observer Camera uses Cinemachine, which is not installed in this project.\n\n" +
                    "Install the Cinemachine package ({0}) now?", CinemachinePackageId),
                OmniL10n.Tr("Install"),
                OmniL10n.Tr("Cancel"));
            if (!install)
            {
                return;
            }

            s_AddRequest = Client.Add(CinemachinePackageId);
            EditorApplication.update += WaitForInstall;
        }

        private static void WaitForInstall()
        {
            if (s_AddRequest == null || !s_AddRequest.IsCompleted)
            {
                return;
            }

            EditorApplication.update -= WaitForInstall;
            if (s_AddRequest.Status == StatusCode.Success)
            {
                Debug.Log(OmniL10n.Tr(
                    "[Omni] Installed {0}. Run Radial Observer Camera again after scripts recompile.",
                    CinemachinePackageId));
            }
            else
            {
                Debug.LogError(OmniL10n.Tr(
                    "[Omni] Failed to install {0}: {1}", CinemachinePackageId, s_AddRequest.Error?.message));
            }

            s_AddRequest = null;
        }
    }
}
