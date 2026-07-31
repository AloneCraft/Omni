using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// シーン内のマテリアル置換・復元を管理します。<see cref="RadialMaterialApplier"/> のラッパーです。
    /// </summary>
    public static class OmniMaterialReplacer
    {
        /// <summary>
        /// 現在のシーンの全 Renderer/Terrain のマテリアルを Omni 版に差し替えます。
        /// </summary>
        public static (int renderers, int terrains) ApplyToScene()
        {
            return RadialMaterialApplier.ApplyToScene();
        }

        /// <summary>
        /// 最後の Apply を元に戻します。
        /// </summary>
        public static void Revert()
        {
            RadialMaterialApplier.Revert();
        }

        /// <summary>
        /// キャッシュを使わずシーン内の Omni マテリアルを元に戻します。
        /// </summary>
        public static (int, int) ForceRevert()
        {
            return RadialMaterialApplier.ForceRevert();
        }

        /// <summary>
        /// シーンの検証レポートを返します。
        /// </summary>
        public static string Validate()
        {
            return RadialMaterialApplier.Validate();
        }

        /// <summary>
        /// MainCamera に RadialCamera が付いていることを確認します。
        /// </summary>
        public static void EnsureRadialCameraOnMain()
        {
            RadialMaterialApplier.EnsureRadialCameraOnMain();
        }

        /// <summary>
        /// シーン保存を促し、ユーザーがキャンセルしたら false を返します。
        /// </summary>
        public static bool SaveSceneIfUserWantsTo()
        {
            return UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
        }
    }
}
