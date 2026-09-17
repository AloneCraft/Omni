using Omni.Converter;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// シーン内MaterialのShader切替・復元を管理します。<see cref="RadialMaterialApplier"/> のラッパーです。
    /// </summary>
    public static class OmniMaterialReplacer
    {
        /// <summary>
        /// 現在のシーンの永続Material参照を保ったままShaderをOmni版へ切り替えます。
        /// </summary>
        public static (int renderers, int terrains) ApplyToScene()
        {
            return RadialMaterialApplier.ApplyToScene();
        }

        /// <summary>
        /// シーン内の Omni マテリアルを元に戻します。
        /// <para>
        /// 根拠はマニフェストの逆引き（GUID + localId）なので、ドメインリロードや
        /// Editor 再起動を跨いでも、別の誰かが適用したシーンでも戻せます。
        /// 解決できなかったスロットは必ず警告として報告されます。
        /// </para>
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
