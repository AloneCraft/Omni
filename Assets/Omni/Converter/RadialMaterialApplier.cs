using System;
using System.IO;
using System.Collections.Generic;
using Omni;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Omni.Converter
{
    /// <summary>
    /// シーン内の永続Materialを事前解析し、参照を維持したままShaderをOmni版へ切り替える、
    /// または永続台帳から元へ戻すEditorツールです。旧生成Materialを参照するSceneの復元も
    /// 互換経路として維持します。
    /// </summary>
    public static class RadialMaterialApplier
    {

        /// <summary>
        /// 現在アクティブなシーンの全 Renderer と Terrain のマテリアルを
        /// Omni 変換版に差し替えます。
        /// </summary>
        /// <returns>差し替えた Renderer 数と Terrain 数。</returns>
        public static (int renderers, int terrains) ApplyToScene()
        {
            if (RadialSceneMaterialState.IsPrefabStageOpen())
            {
                Debug.LogWarning(OmniL10n.Tr(
                    "[RadialApplier] Not applying while a Prefab is open. " +
                    "Applying while it is open would rewrite the prefab asset itself."));
                return (0, 0);
            }
            OmniMaterialShaderSwitchService.Plan plan =
                OmniMaterialShaderSwitchService.AnalyzeLoadedScenes();
            if (!plan.IsApplicable)
            {
                Debug.LogError("[RadialApplier] Material preflight failed before any .mat was changed:\n" +
                    string.Join("\n", plan.Issues));
                return (0, 0);
            }

            var targets = new HashSet<Material>();
            foreach (OmniMaterialShaderSwitchService.PlanItem item in plan.Items)
                targets.Add(item.Material);

            int rendererCount = 0;
            foreach (Renderer renderer in RadialSceneMaterialState.EnumerateRenderers())
            {
                Material[] materials = renderer.sharedMaterials;
                if (materials != null && Array.Exists(materials, targets.Contains))
                    rendererCount++;
            }

            int terrainCount = 0;
            foreach (Terrain terrain in RadialSceneMaterialState.EnumerateTerrains())
                if (targets.Contains(terrain.materialTemplate)) terrainCount++;

            OmniMaterialShaderSwitchService.Result result =
                OmniMaterialShaderSwitchService.Apply(plan);
            if (!result.Succeeded)
            {
                Debug.LogError("[RadialApplier] Material apply failed: " + result.Reason);
                return (0, 0);
            }

            Debug.Log(result.Changed > 0
                ? OmniL10n.Tr(
                    "[RadialApplier] Switched {0} persistent Material(s) in place; " +
                    "references are unchanged (Renderer {1}, Terrain {2}).",
                    result.Changed, rendererCount, terrainCount)
                : OmniL10n.Tr("[RadialApplier] All target Materials were already applied."));
            return (rendererCount, terrainCount);
        }

        /// <summary>
        /// キャッシュを使わず、シーン内の Omni マテリアルを元に戻します。
        /// Unity 再コンパイルでキャッシュが消えた後の復元用です。
        /// </summary>
        /// <summary>
        /// シーンのマテリアルを元へ戻します。
        /// <para>
        /// 実装は <see cref="RadialSceneMaterialState.Revert"/> に移りました。旧実装は
        /// 生成物のパス文字列から元を<b>推測</b>するだけで、<c>Generated/User/</c> 配下・
        /// <c>unity_builtin_extra</c>・<c>.fbx</c> 以外のコンテナの埋め込みマテリアルを
        /// 構造的に戻せず、しかも失敗しても無言で飛ばしていました
        /// （「復元完了」と表示されて半分残る）。
        /// </para>
        /// <para>
        /// 現在はマニフェストの GUID + localId による逆引きが正規経路で、
        /// 非アクティブオブジェクトも含め、解決できなかったスロットは必ず報告されます。
        /// </para>
        /// </summary>
        public static (int renderers, int terrains) ForceRevert()
        {
            OmniMaterialShaderSwitchService.Result direct =
                OmniMaterialShaderSwitchService.RevertAll(dryRun: false);
            if (!direct.Succeeded)
            {
                Debug.LogWarning("[RadialApplier] Direct Material restore failed: " + direct.Reason);
                return (0, 0);
            }

            RadialSceneMaterialState.RevertResult result =
                RadialSceneMaterialState.Revert(dryRun: false);

            string message = OmniL10n.Tr("[RadialApplier] Reverted: {0}", RadialSceneMaterialState.Describe(in result));
            if (result.Aborted || (result.Unresolved != null && result.Unresolved.Count > 0))
                Debug.LogWarning(message);
            else
                Debug.Log(message);

            return (result.Renderers + direct.Changed, result.Terrains);
        }



        /// <summary>
        /// シーン内の全 Renderer/Terrain のマテリアルを検査し、
        /// 差し替え可能かどうかのレポートを返します。
        /// </summary>
        public static string Validate()
        {
            var lines = new List<string>();
            lines.Add("=== Radial Material Validation ===");
            lines.Add("");

            int ok = 0;
            int missingRadial = 0;
            int noMaterial = 0;

            Renderer[] renderers = Object.FindObjectsByType<Renderer>();
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;

                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0)
                {
                    noMaterial++;
                    continue;
                }

                for (int j = 0; j < mats.Length; j++)
                {
                    Material orig = mats[j];
                    if (orig == null) continue;

                    Material radial = ResolveRadialMaterial(orig);
                    if ((radial != null && radial != orig) || IsGeneratedRadialMaterial(orig))
                    {
                        ok++;
                    }
                    else if (radial == null && NeedsRadial(orig))
                    {
                        missingRadial++;
                        lines.Add(OmniL10n.Tr(
                            "❌ No converted version: {0}[{1}] = {2} (Shader: {3})",
                            r.name, j, orig.name, orig.shader?.name));
                    }
                }
            }

            lines.Add("");
            lines.Add(OmniL10n.Tr("✅ Replaceable: {0}", ok));
            lines.Add(OmniL10n.Tr("❌ Missing converted version: {0}", missingRadial));
            lines.Add(OmniL10n.Tr("ℹ️ No material: {0}", noMaterial));

            if (missingRadial > 0)
            {
                lines.Add("");
                lines.Add(OmniL10n.Tr(
                    "→ Open Omni Manager from the Scene View Omni Overlay and use the Materials tab."));
            }

            return string.Join("\n", lines);
        }

        /// <summary>
        /// マテリアルに対応する Omni 変換版を解決します。
        /// </summary>
        private static Material ResolveRadialMaterial(Material original)
        {
            if (original == null) return null;

            string srcPath = AssetDatabase.GetAssetPath(original);
            if (string.IsNullOrEmpty(srcPath)) return null;


            // Already generated Omni material: it is already the radial target.
            if (srcPath.StartsWith(OmniGeneratedAssetPaths.GeneratedRoot + "/", StringComparison.OrdinalIgnoreCase))
                return original;

            string omniPath = RadialMaterialConverter.GetOmniMaterialOutputPath(original);
            return AssetDatabase.LoadAssetAtPath<Material>(omniPath);
        }

        /// <summary>
        /// このマテリアルが Radial 化できる対象かどうかを返します。
        /// </summary>
        private static bool IsGeneratedRadialMaterial(Material material)
        {
            if (material == null) return false;
            string path = AssetDatabase.GetAssetPath(material);
            return !string.IsNullOrEmpty(path) &&
                   path.StartsWith(OmniGeneratedAssetPaths.GeneratedRoot + "/", StringComparison.OrdinalIgnoreCase);
        }

        private static bool NeedsRadial(Material material)
        {
            if (material == null || material.shader == null) return false;

            string shaderName = material.shader.name;

            // URP 標準シェーダー
            if (shaderName.StartsWith("Universal Render Pipeline/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // ShaderGraph
            string shaderPath = AssetDatabase.GetAssetPath(material.shader);
            if (!string.IsNullOrEmpty(shaderPath) &&
                shaderPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// アクティブシーンの MainCamera に <see cref="RadialCamera"/> が
        /// 付いていることを確認し、なければ追加します。
        /// </summary>
        public static RadialCamera EnsureRadialCameraOnMain()
        {
            Camera main = Camera.main;
            if (main == null)
            {
                Debug.LogWarning(OmniL10n.Tr("[RadialApplier] MainCamera was not found."));
                return null;
            }

            return RadialCamera.GetOrAdd(main);
        }

        // ── Menu Items ──────────────────────────────────────────

        /// <summary>
        /// UI の状態に一切依存しない復元コマンドです。
        /// <para>
        /// Omni Manager のボタンが押せない状況でもここから必ず戻せます。
        /// 旧 <c>Revert Radial from Scene (一時的)</c> はメモリ上の static キャッシュに
        /// 依存しており、ドメインリロード後は<b>何もせずに「元に戻しました」と表示する</b>
        /// 嘘をついていました。それをこれで置き換えています。
        /// </para>
        /// <para>
        /// 事故歴（2026-08-01 に約 120 箇所がダングリング）を踏まえ、
        /// <b>既定でドライラン</b>し、件数と未解決を見せてから実行します。
        /// </para>
        /// </summary>
        private static void MenuRevertInScene()
        {
            RadialSceneMaterialState.RevertResult preview =
                RadialSceneMaterialState.Revert(dryRun: true);

            if (preview.Aborted)
            {
                EditorUtility.DisplayDialog(OmniL10n.Tr("Restore Original Materials"), preview.AbortReason, "OK");
                return;
            }

            if (preview.Renderers == 0 && preview.Terrains == 0 &&
                (preview.Unresolved == null || preview.Unresolved.Count == 0))
            {
                EditorUtility.DisplayDialog(OmniL10n.Tr("Restore Original Materials"),
                    OmniL10n.Tr("No Radial materials are applied in this scene."), "OK");
                return;
            }

            string body = RadialSceneMaterialState.Describe(in preview);
            if (!EditorUtility.DisplayDialog(OmniL10n.Tr("Restore Original Materials"),
                    body + "\n" + OmniL10n.Tr("Run this?"), OmniL10n.Tr("Run"), OmniL10n.Tr("Cancel")))
                return;

            RadialSceneMaterialState.RevertResult result =
                RadialSceneMaterialState.Revert(dryRun: false);

            string message = RadialSceneMaterialState.Describe(in result);
            if (result.Unresolved != null && result.Unresolved.Count > 0)
                Debug.LogWarning("[RadialRevert] " + message);
            else
                Debug.Log("[RadialRevert] " + message);

            EditorUtility.DisplayDialog(OmniL10n.Tr("Restore Original Materials"), message, "OK");
        }
    }
}
