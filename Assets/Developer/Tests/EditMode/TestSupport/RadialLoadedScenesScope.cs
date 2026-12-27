using System;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Converter;
using Omni.Editor.Manager;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.TestSupport
{
    /// <summary>
    /// Radial状態を前提にするテストの範囲です。保存済みSceneは標準状態（Radialの生成物は追跡しない）なので、
    /// 開いた後に対象SceneをRadialへ切り替え、Disposeで標準へ戻します。切替はMaterial資産のShaderを
    /// その場で差し替えるため、戻さないと追跡中のMaterialがRadialのまま残ります。対象Sceneを指定すると、
    /// テストランナーのSceneなどほかのSceneには触れません。
    /// Omni.Manager.Tests と OmniVerification.Tests が共有します（以前は同じ本体が2つのテストアセンブリにありました）。
    /// </summary>
    public sealed class RadialLoadedScenesScope : IDisposable
    {
        private readonly Scene[] m_Scenes;
        private readonly List<Material> m_StandardMaterials;
        private bool m_Disposed;

        private RadialLoadedScenesScope(Scene[] scenes, List<Material> standardMaterials)
        {
            this.m_Scenes = scenes;
            this.m_StandardMaterials = standardMaterials;
        }

        /// <summary>
        /// 対象SceneをRadialへ切り替えます（未指定ならロード済みの全Scene）。失敗したらテストを止めます。
        /// </summary>
        public static RadialLoadedScenesScope Enter(params Scene[] scenes)
        {
            List<Material> standardMaterials = CollectStandardMaterials(scenes);
            RadialRenderingSwitch.RadialRenderingSwitchResult result =
                Switch(RadialRenderingSwitch.RenderingMode.Logarithmic, scenes);
            Assert.That(result.Succeeded, Is.True, result.Reason);
            return new RadialLoadedScenesScope(scenes, standardMaterials);
        }

        /// <summary>ロード済みSceneを標準へ戻します。戻せなければエラーログでテストを失敗させます。</summary>
        public void Dispose()
        {
            if (this.m_Disposed)
            {
                return;
            }
            this.m_Disposed = true;
            RadialRenderingSwitch.RadialRenderingSwitchResult result =
                Switch(RadialRenderingSwitch.RenderingMode.Standard, this.m_Scenes);
            if (!result.Succeeded)
            {
                Debug.LogError("[Omni Tests] Could not restore Standard rendering: " + result.Reason);
            }

            // 標準への切り替えは、いまSceneで使われているMaterialだけを戻します。テストがRendererのMaterialを
            // 差し替えたまま終わると、Sceneから外れた元のMaterialが対数のまま保存されるので、ここで戻します。
            this.m_StandardMaterials.RemoveAll(material =>
                material == null || !OmniMaterialShaderSwitchService.IsApplied(material));
            if (this.m_StandardMaterials.Count == 0)
            {
                return;
            }
            OmniMaterialShaderSwitchService.Result reverted =
                OmniMaterialShaderSwitchService.Revert(this.m_StandardMaterials, dryRun: false);
            if (!reverted.Succeeded)
            {
                Debug.LogError("[Omni Tests] Could not restore replaced Materials: " + reverted.Reason);
            }
        }

        /// <summary>切り替える前に標準だったMaterialです。もともと対数だったMaterialは含めません。</summary>
        private static List<Material> CollectStandardMaterials(Scene[] scenes)
        {
            using (scenes == null || scenes.Length == 0 ? null : RadialSwitchSceneScope.Limit(scenes))
            {
                var materials = new List<Material>(OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials());
                materials.RemoveAll(OmniMaterialShaderSwitchService.IsApplied);
                return materials;
            }
        }

        private static RadialRenderingSwitch.RadialRenderingSwitchResult Switch(
            RadialRenderingSwitch.RenderingMode mode, Scene[] scenes)
        {
            if (scenes == null || scenes.Length == 0)
            {
                return RadialRenderingSwitch.TrySwitch(mode);
            }
            using (RadialSwitchSceneScope.Limit(scenes))
            {
                return RadialRenderingSwitch.TrySwitch(mode);
            }
        }
    }
}
