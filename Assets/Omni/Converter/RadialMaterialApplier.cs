using System;
using System.IO;
using System.Collections.Generic;
using Omni;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Converter
{
    /// <summary>
    /// シーン内の全 Renderer/Terrain のマテリアルを Omni 変換版に一括差し替え、
    /// または元に戻す Editor ツールです。
    /// 変換先マテリアルは <see cref="RadialMaterialConverter.GetOmniOutputPath"/> の
    /// ルールで解決されます。
    /// </summary>
    public static class RadialMaterialApplier
    {

        // 差し替え前のオリジナルマテリアルを記録（Undo 用）
        private static readonly Dictionary<Object, Material[]> s_OriginalRenderers = new();
        private static readonly Dictionary<Terrain, Material> s_OriginalTerrains = new();

        /// <summary>
        /// 現在アクティブなシーンの全 Renderer と Terrain のマテリアルを
        /// Omni 変換版に差し替えます。
        /// </summary>
        /// <returns>差し替えた Renderer 数と Terrain 数。</returns>
        public static (int renderers, int terrains) ApplyToScene()
        {
            s_OriginalRenderers.Clear();
            s_OriginalTerrains.Clear();

            int rendererCount = 0;
            int terrainCount = 0;

            if (RadialSceneMaterialState.IsPrefabStageOpen())
            {
                Debug.LogWarning(OmniL10n.Tr(
                    "[RadialApplier] Not applying while a Prefab is open. " +
                    "Applying while it is open would rewrite the prefab asset itself."));
                return (0, 0);
            }

            // Renderer。列挙は復元側と同じ規則（非アクティブを含む・Prefab Stage を除く）
            // でなければなりません。非対称だと「適用されたが戻せない」取り残しが出ます。
            var renderers = new List<Renderer>(RadialSceneMaterialState.EnumerateRenderers());

            // 書き込んだ (Renderer, 意図した値) を記録しておき、ループ終了後すぐに
            // RadialSceneMaterialState.VerifyAndHealMaterialSlots で自己検証する
            // （多段ネストしたプレハブの兄弟インスタンス巻き添えを、保存前に検知・是正するため）。
            var written = new List<(Renderer renderer, Material[] intended)>();

            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;

                Material[] originals = r.sharedMaterials;
                if (originals == null || originals.Length == 0) continue;

                bool hasChange = false;
                Material[] replacements = new Material[originals.Length];

                for (int j = 0; j < originals.Length; j++)
                {
                    Material orig = originals[j];
                    replacements[j] = orig;

                    if (orig == null) continue;

                    Material radial = ResolveRadialMaterial(orig);
                    if (radial != null && radial != orig)
                    {
                        replacements[j] = radial;
                        hasChange = true;
                    }
                }

                if (hasChange)
                {
                    s_OriginalRenderers[r] = (Material[])originals.Clone();
                    Undo.RecordObject(r, "Apply Radial Materials");
                    r.sharedMaterials = replacements;
                    EditorUtility.SetDirty(r);
                    rendererCount++;
                    written.Add((r, replacements));
                }
            }

            RadialSceneMaterialState.VerifyAndHealMaterialSlots("ApplyToScene (Unity→Radial)", written);

            // Terrain
            var terrains = new List<Terrain>(RadialSceneMaterialState.EnumerateTerrains());
            for (int i = 0; i < terrains.Count; i++)
            {
                Terrain t = terrains[i];
                if (t == null || t.materialTemplate == null) continue;

                Material orig = t.materialTemplate;
                Material radial = ResolveRadialMaterial(orig);
                if (radial != null && radial != orig)
                {
                    s_OriginalTerrains[t] = orig;
                    Undo.RecordObject(t, "Apply Radial Terrain Material");
                    t.materialTemplate = radial;
                    EditorUtility.SetDirty(t);
                    terrainCount++;
                }
            }

            if (rendererCount > 0 || terrainCount > 0)
            {
                Undo.IncrementCurrentGroup();

                // マテリアルを差し替えたら必ず収集をやり直させます。
                // RadialGlobalRenderSystem は Renderer を「Radial / 非Radial」へ振り分けて
                // s_Targets と s_LogicalNonRadialTargets を作りますが、その振り分けは
                // s_Dirty が立っているときしか走りません。sharedMaterials への代入は
                // hierarchyChanged を起こさないので、ここで明示的に立てないと
                // 「Radial マテリアルを適用したのに非Radial として分類されたまま」になり、
                // LogicalTransform 配下の対象は ApplyLogicalMaterialCompatibility に
                // forceRenderingOff で消されたままになります（警告も対象ごとに1回きりなので
                // 以後は無言で消え続けます）。
                Omni.RadialGlobalRenderSystem.MarkDirty();

                Debug.Log(OmniL10n.Tr(
                    "[RadialApplier] Applied: Renderer {0}, Terrain {1}", rendererCount, terrainCount));
            }
            else
            {
                Debug.Log(OmniL10n.Tr("[RadialApplier] No replacement targets were found."));
            }

            return (rendererCount, terrainCount);
        }

        /// <summary>
        /// 最後に <see cref="ApplyToScene"/> で差し替えたマテリアルを元に戻します。
        /// </summary>
        /// <summary>
        /// <b>非推奨。</b><see cref="ForceRevert"/> を使ってください。
        /// <para>
        /// 旧実装はメモリ上の static キャッシュだけを根拠にしており、ドメインリロード後は
        /// 「何もせずに成功したふりをする」動作でした。呼び出し元が黙って半分だけ戻った
        /// シーンを保存してしまうため、確実な経路へ委譲します。
        /// </para>
        /// </summary>
        [Obsolete("Use ForceRevert() instead. This one depends on a static cache and " +
                  "cannot restore anything after a domain reload.", error: false)]
        public static void RevertFromCache()
        {
            // Renderer
            foreach (KeyValuePair<Object, Material[]> kv in s_OriginalRenderers)
            {
                Renderer r = kv.Key as Renderer;
                if (r != null)
                {
                    Undo.RecordObject(r, "Revert Radial Materials");
                    r.sharedMaterials = kv.Value;
                    EditorUtility.SetDirty(r);
                }
            }

            // Terrain
            foreach (KeyValuePair<Terrain, Material> kv in s_OriginalTerrains)
            {
                Terrain t = kv.Key;
                if (t != null)
                {
                    Undo.RecordObject(t, "Revert Radial Terrain Material");
                    t.materialTemplate = kv.Value;
                    EditorUtility.SetDirty(t);
                }
            }

            Undo.IncrementCurrentGroup();

            // 戻す側も収集をやり直させます（理由は ApplyToScene 側のコメント参照）。
            // 適用側だけ立てると、Radial→素へ戻したのに Radial として分類されたままになります。
            Omni.RadialGlobalRenderSystem.MarkDirty();

            Debug.Log(OmniL10n.Tr(
                "[RadialApplier] Reverted: Renderer {0}, Terrain {1}",
                s_OriginalRenderers.Count, s_OriginalTerrains.Count));

            s_OriginalRenderers.Clear();
            s_OriginalTerrains.Clear();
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
            RadialSceneMaterialState.RevertResult result =
                RadialSceneMaterialState.Revert(dryRun: false);

            string message = OmniL10n.Tr("[RadialApplier] Reverted: {0}", RadialSceneMaterialState.Describe(in result));
            if (result.Aborted || (result.Unresolved != null && result.Unresolved.Count > 0))
                Debug.LogWarning(message);
            else
                Debug.Log(message);

            return (result.Renderers, result.Terrains);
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
                lines.Add(OmniL10n.Tr("→ Convert via Tools > Omni > Converter > Convert All Materials."));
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
            if (srcPath.StartsWith("Assets/Omni/Generated/", StringComparison.OrdinalIgnoreCase))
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
                   path.StartsWith("Assets/Omni/Generated/", StringComparison.OrdinalIgnoreCase);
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

        [MenuItem("Tools/Omni/Converter/Scan Scene Materials (Temporary)")]
        private static void MenuScan()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            string folder = $"Assets/Scenes/{scene.name}";
            var materials = RadialMaterialConverter.ScanMaterials(folder);
            string report = RadialMaterialConverter.GenerateReport(materials);
            Debug.Log(report);
            EditorUtility.DisplayDialog("Radial Scan", report, "OK");
        }

        [MenuItem("Tools/Omni/Converter/Convert All Materials (Temporary)")]
        private static void MenuConvertAll()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            string folder = $"Assets/Scenes/{scene.name}";

            // 1. ShaderGraph を先に変換
            List<string> sgPaths = RadialMaterialConverter.ScanShaderGraphs(folder);
            int sgConverted = 0;
            for (int i = 0; i < sgPaths.Count; i++)
            {
                string result = RadialMaterialConverter.ConvertShaderGraph(sgPaths[i]);
                if (result != null) sgConverted++;
            }

            // 2. マテリアルを変換
            var materials = RadialMaterialConverter.ScanMaterials(folder);
            int matConverted = 0;
            for (int i = 0; i < materials.Count; i++)
            {
                Material result = RadialMaterialConverter.ConvertMaterial(materials[i]);
                if (result != null) matConverted++;
            }

            RadialMaterialConverter.SaveGuidManifest();
            AssetDatabase.Refresh();
            EditorUtility.DisplayDialog(
                "Convert Complete",
                OmniL10n.Tr(
                    "ShaderGraph: {0}/{1} converted\n" +
                    "Material:   {2}/{3} converted\n\n" +
                    "→ Next, apply to the scene via Tools > Omni > Converter > Apply Radial to Scene.",
                    sgConverted, sgPaths.Count, matConverted, materials.Count),
                "OK");
        }

        [MenuItem("Tools/Omni/Converter/Apply Radial to Scene (Temporary)")]
        private static void MenuApplyToScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            (int r, int t) = ApplyToScene();
            EnsureRadialCameraOnMain();

            EditorUtility.DisplayDialog(
                "Apply Complete",
                OmniL10n.Tr("Renderer: {0}\nTerrain: {1}\n\nConfirmed RadialCamera is present on MainCamera.", r, t),
                "OK");
        }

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
        [MenuItem("Tools/Omni/Revert Radial Materials in Scene", priority = 60)]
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

        [MenuItem("Tools/Omni/Converter/Validate Scene (Temporary)")]
        private static void MenuValidate()
        {
            string report = Validate();
            Debug.Log(report);
            EditorUtility.DisplayDialog("Radial Validation", report, "OK");
        }
    }
}