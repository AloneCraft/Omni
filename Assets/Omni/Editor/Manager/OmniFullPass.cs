using System;
using System.Collections.Generic;
using System.IO;
using Omni.Converter;
using Omni;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// TerminalSceneを対象に、生成・配線・マテリアル適用・保存・描画確認までを一括実行します。
    /// </summary>
    public static class OmniFullPass
    {
        private const string ScenePath = "Assets/Scenes/Terminal/TerminalScene.unity";
        private const string ReportPath = "Temp/OmniFullPass.result";
        private const string ScreenshotPath = "Temp/OmniGameView.png";

        public static void RunTerminalScenePass()
        {
            try
            {
                RunPass();
                if (Application.isBatchMode)
                    EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.GetFullPath(ReportPath),
                    "success=False\n" + ex);
                Debug.LogException(ex);
                if (Application.isBatchMode)
                    EditorApplication.Exit(1);
            }
        }

        private static void RunPass()
        {
            Directory.CreateDirectory(Path.GetFullPath("Temp"));
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            // Re-run from source materials so generated references do not mask new conversion rules.
            OmniMaterialReplacer.ForceRevert();
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

            List<MaterialEntry> entries = OmniMaterialScanner.ScanUsedInActiveScene();
            var sourceMaterials = new List<Material>();
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].SourceMaterial != null) sourceMaterials.Add(entries[i].SourceMaterial);
            if (!OmniMaterialGenerator.TryValidateAll(sourceMaterials, out string validationReport))
                throw new InvalidOperationException(validationReport);

            int generatedMaterials = 0;
            int failedMaterials = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                MaterialEntry entry = entries[i];
                if (!OmniMaterialScanner.CanConvert(entry.SourceMaterial))
                    continue;

                if (OmniMaterialGenerator.Generate(entry.SourceMaterial) != null)
                    generatedMaterials++;
                else
                    failedMaterials++;
            }

            RadialMaterialConverter.SaveGuidManifest();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

            (int renderers, int terrains) applied = OmniMaterialReplacer.ApplyToScene();
            OmniMaterialReplacer.EnsureRadialCameraOnMain();
            RadialCamera radialCamera = Camera.main != null
                ? Camera.main.GetComponent<RadialCamera>()
                : null;
            if (radialCamera != null)
            {
                radialCamera.enabled = true;
                radialCamera.mode = RadialMode.ThresholdLinearLog;
                radialCamera.linearRadius = 10f;
                radialCamera.octaveStep = 1f;
                radialCamera.SetIdentityViewScale();
                radialCamera.autoRadialScale = true;
            }

            RadialGlobalRenderSystem.MarkDirty();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();

            Renderer[] allRenderers = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            HashSet<Renderer> radialTargetSet = new HashSet<Renderer>(RadialGlobalRenderSystem.Targets);
            int totalRenderers = allRenderers.Length;
            int materialRenderers = 0;
            var nonRadial = new List<string>();
            for (int i = 0; i < allRenderers.Length; i++)
            {
                Renderer renderer = allRenderers[i];
                bool hasMaterial = false;
                Material[] materials = renderer != null ? renderer.sharedMaterials : null;
                if (materials != null)
                {
                    for (int j = 0; j < materials.Length; j++)
                    {
                        if (materials[j] != null)
                        {
                            hasMaterial = true;
                            break;
                        }
                    }
                }

                if (hasMaterial)
                    materialRenderers++;
                if (renderer != null && !radialTargetSet.Contains(renderer))
                {
                    string materialName = materials != null && materials.Length > 0 && materials[0] != null
                        ? materials[0].name
                        : "<no material>";
                    nonRadial.Add(renderer.name + " | " + materialName);
                }
            }

            int radialRenderers = radialTargetSet.Count;
            int totalTerrains = Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None).Length;
            int radialTerrains = RadialGlobalRenderSystem.TerrainTargets.Count;
            bool screenshot = CaptureGameView();
            string validation = OmniMaterialReplacer.Validate();

            // 壊れたマテリアル参照（実体の無いGUID）が紛れ込んだまま無条件に
            // SaveOpenScenes() してしまうと、2026-08-01のTerminalScene破損のように
            // 誰にも気づかれず永続化される。保存前に必ず検知してログへ残す。
            List<OmniIssue> issues = OmniValidator.ValidateAll();
            int danglingMaterials = issues.FindAll(
                i => i.Category == IssueCategory.Material && i.IsFixable).Count;
            if (danglingMaterials > 0)
            {
                Debug.LogWarning($"[OmniFullPass] 壊れたマテリアル参照が{danglingMaterials}件見つかりました。" +
                    "Open Window > Omni > Omni Manager to repair dangling materials.");
            }

            string report =
                "success=True\n" +
                $"scene={ScenePath}\n" +
                $"sourceMaterials={entries.Count}\n" +
                $"generatedMaterials={generatedMaterials}\n" +
                $"failedMaterials={failedMaterials}\n" +
                $"appliedRenderers={applied.renderers}\n" +
                $"appliedTerrains={applied.terrains}\n" +
                $"totalRenderers={totalRenderers}\n" +
                $"materialRenderers={materialRenderers}\n" +
                $"radialRenderers={radialRenderers}\n" +
                $"totalTerrains={totalTerrains}\n" +
                $"radialTerrains={radialTerrains}\n" +
                $"radialCamera={(radialCamera != null)}\n" +
                $"gameViewCapture={screenshot}\n" +
                $"danglingMaterials={danglingMaterials}\n" +
                "nonRadialRenderers=\n" + string.Join("\n", nonRadial) + "\n" +
                "validation=\n" + validation;

            File.WriteAllText(Path.GetFullPath(ReportPath), report);
            Debug.Log("[OmniFullPass] 完了\n" + report);
        }

        private static bool CaptureGameView()
        {
            Camera camera = Camera.main;
            if (camera == null)
                return false;

            RenderTexture previousTarget = camera.targetTexture;
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            Texture2D image = new Texture2D(1280, 720, TextureFormat.RGBA32, false);
            try
            {
                target.Create();
                camera.targetTexture = target;
                RenderTexture.active = target;
                camera.Render();
                image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                image.Apply();
                File.WriteAllBytes(Path.GetFullPath(ScreenshotPath), image.EncodeToPNG());
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[OmniFullPass] GameView capture failed: " + ex.Message);
                return false;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(image);
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
