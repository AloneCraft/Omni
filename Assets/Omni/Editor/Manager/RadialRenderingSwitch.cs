using System;
using System.Collections.Generic;
using System.Text;
using Omni.Bake;
using Omni.Converter;
using Omni;
using Omni.Localization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 「Unityレンダリング / Radialレンダリング」の統合切替です。
    /// <para>
    /// マテリアル設定・シェーダー設定・ベイク設定・カメラへの <see cref="RadialCamera"/> 付与は、
    /// 「Radial で見るか Unity 標準で見るか」という 1 つの意思決定の各側面であり、個別に
    /// 操作する意味がありません（シェーダー生成はマテリアル生成が内部で自動的に呼ぶため、
    /// 独立項目にする意味自体が無い）。このクラスが単一の入口になります。
    /// </para>
    /// <para>
    /// マテリアル部分の実行エンジンは <see cref="RadialMaterialApplier"/> /
    /// <see cref="RadialSceneMaterialState"/>（前段で作った、シーン実データから毎回状態を
    /// 数え直す仕組み）をそのまま再利用します。ここで新たに持つ状態はありません。
    /// </para>
    /// </summary>
    public static class RadialRenderingSwitch
    {
        public enum RenderingMode
        {
            Standard,
            Logarithmic,
        }

        public enum FailureStage
        {
            None,
            PreValidation,
            Generation,
            SceneMutation,
            PostValidation,
        }

        public readonly struct RadialRenderingSwitchResult
        {
            public RadialRenderingSwitchResult(
                bool succeeded,
                State finalState,
                FailureStage failureStage,
                string targetAsset,
                bool rollbackSucceeded)
            {
                Succeeded = succeeded;
                FinalState = finalState;
                FailedAt = failureStage;
                TargetAsset = targetAsset ?? string.Empty;
                RollbackSucceeded = rollbackSucceeded;
            }

            public bool Succeeded { get; }
            public State FinalState { get; }
            public FailureStage FailedAt { get; }
            public string TargetAsset { get; }
            public bool RollbackSucceeded { get; }
        }

        /// <summary>ラジオボタンの表示状態です。</summary>
        public struct State
        {
            public int CamerasTotal;
            public int CamerasWithRadialEnabled;
            public int CamerasWithRadialDisabled;
            public int CamerasWithoutRadial;

            public RadialSceneState Materials;

            /// <summary>
            /// 全カメラが有効な RadialCamera を持ち、マテリアルも完全に適用済み。走査結果が
            /// 信用できない（Playモード中のランタイムクローン差し替え等で、描画中のランタイム
            /// インスタンスを検出した）ときは、判定を確定させません（下記 IsFullyUnity 参照）。
            /// </summary>
            public bool IsFullyRadial =>
                !Materials.Unreliable &&
                CamerasTotal > 0 && CamerasWithoutRadial == 0 && CamerasWithRadialDisabled == 0 &&
                Materials.ApplicableSlots == 0 && Materials.UnwarpedSlots == 0 &&
                (Materials.AppliedSlots > 0 || Materials.Vfx.RequiredAssets > 0) &&
                Materials.Vfx.IsReady;

            /// <summary>
            /// マテリアルが1枚もRadial版を参照していない。カメラへの RadialCamera 付与・有効化の
            /// 有無は問わない。変換済みマテリアルが無ければ、RadialCamera が付いていてもワープする
            /// シェーダー自体が使われないため描画結果には何も影響せず、実効的には Unity レンダリング
            /// のままだからです。以前はカメラ条件も必須にしていたため、初めて開いたシーンで
            /// 「カメラには RadialCamera が付いているがマテリアルは1枚も変換していない」場合に
            /// Unity/Radial のどちらも選択状態にならない詰みになっていました。
            /// <para>
            /// <c>Materials.Unreliable</c> が立っているときは false を返します。Playモード中は
            /// <see cref="Omni.RadialGlobalRenderSystem"/> がRadial変換済みマテリアルを
            /// 元Materialごとに共有するランタイムクローン（アセットではない）へ差し替えるため、
            /// <see cref="RadialSceneMaterialState.Scan"/> がそれらを「Unresolved」として数え、
            /// <c>AppliedSlots</c> が実態に反して0まで落ちます。ここでガードしないと、
            /// Radial変換済みのシーンでPlayを実行しただけで「Unityレンダリング」が誤って
            /// 選択状態になります（実際に発生した回帰）。
            /// </para>
            /// </summary>
            public bool IsFullyUnity =>
                !Materials.Unreliable && CamerasTotal > 0 &&
                CamerasWithRadialEnabled == 0 &&
                Materials.AppliedSlots == 0 && Materials.UnwarpedSlots == 0;
        }

        /// <summary>現在の状態をシーンの実データから数えます（キャッシュしません）。</summary>
        public static State Scan()
        {
            RadialSceneState materials = RadialSceneMaterialState.Scan();
            return ScanCameras(in materials);
        }

        /// <summary>
        /// 既に取得済みのマテリアル状態を再利用し、カメラ状態だけを数えます。
        /// Managerの明示再スキャンではMaterialタブと統合スイッチが同じSceneを二重走査しないために
        /// 使用します。
        /// </summary>
        internal static State ScanCameras(in RadialSceneState materials)
        {
            var state = new State { Materials = materials };

            foreach (Camera cam in OmniCameraScanner.EnumerateCameras())
            {
                state.CamerasTotal++;
                var rc = cam.GetComponent<RadialCamera>();
                if (rc == null) state.CamerasWithoutRadial++;
                else if (rc.enabled) state.CamerasWithRadialEnabled++;
                else state.CamerasWithRadialDisabled++;
            }

            return state;
        }

        // ── Radial へ ────────────────────────────────────────────────

        /// <summary>
        /// Radial レンダリングへ切り替えます。カメラ追加の確認で Cancel された場合は
        /// 何も変更せずに戻ります（マテリアルにも一切触れません）。
        /// </summary>
        public static void SwitchToRadial()
        {
            _ = TrySwitch(RenderingMode.Logarithmic);
        }

        public static void SwitchToUnity()
        {
            _ = TrySwitch(RenderingMode.Standard);
        }

        public static RadialRenderingSwitchResult TrySwitch(RenderingMode mode)
        {
            return mode == RenderingMode.Logarithmic
                ? TrySwitchToRadial()
                : TrySwitchToUnity();
        }

        private static RadialRenderingSwitchResult TrySwitchToRadial()
        {
            // 過去に（sourceGuid 追跡が無かった頃に）生成された古いマテリアルの逆引きを
            // 先回りで埋めます。安価な操作（manifest 規模のパス照合のみ）なので毎回無条件に呼びます。
            // これが無いと、シーンに既に適用されている・または生成済みだが manifest が古い
            // マテリアルが、Unityレンダリングへ戻すときに永久に解決できなくなります。
            RadialSourceResolver.BackfillSourceIds();

            List<Camera> allCameras = new List<Camera>(OmniCameraScanner.EnumerateCameras());
            var missing = new List<Camera>();
            var disabled = new List<RadialCamera>();

            foreach (Camera cam in allCameras)
            {
                var rc = cam.GetComponent<RadialCamera>();
                if (rc == null) missing.Add(cam);
                else if (!rc.enabled) disabled.Add(rc);
            }

            if (missing.Count > 0)
            {
                string list = DescribeCameras(missing);
                bool approved = ConfirmAddRadialCameraToAll(missing.Count, list);
                if (!approved)
                {
                    return Failed(FailureStage.PreValidation, string.Empty, rollbackSucceeded: true);
                }

            }

            RadialVfxSceneState vfxState = RadialVfxBackend.ScanLoadedScenes();
            if (!vfxState.IsReady &&
                !RadialVfxBackend.GenerateForLoadedScenes(out string vfxError))
            {
                Debug.LogError(OmniL10n.Tr(
                    "[RadialSwitch] VFX preparation failed. Scene state was not changed: {0}",
                    vfxError));
                return Failed(FailureStage.Generation, vfxError, rollbackSucceeded: true);
            }

            // Sceneを書き換える前に通常Materialも全て生成し、失敗時はCameraを触らない。
            (int generated, int failed) = GenerateMissingRadialMaterials();
            if (generated > 0)
            {
                RadialMaterialConverter.SaveGuidManifest();
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            }
            if (failed > 0)
            {
                Debug.LogError(OmniL10n.Tr(
                    "[RadialSwitch] Material generation failed ({0}). Scene state was not changed.",
                    failed));
                return Failed(FailureStage.Generation, string.Empty, rollbackSucceeded: true);
            }

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(OmniL10n.Tr("Omni: Switch to Radial Rendering"));

            OmniCameraScanner.AddRadialCameraComponents(missing);
            OmniCameraScanner.EnableRadialCameraComponents(disabled);

            (int appliedRenderers, int appliedTerrains) = RadialMaterialApplier.ApplyToScene();

            State completedState = Scan();
            if (!completedState.IsFullyRadial)
            {
                Undo.RevertAllDownToGroup(undoGroup);
                Debug.LogError(OmniL10n.Tr(
                    "[RadialSwitch] Post-validation failed. Camera, Material, and Terrain changes were rolled back.") +
                    Environment.NewLine +
                    $"Cameras total={completedState.CamerasTotal}, enabled={completedState.CamerasWithRadialEnabled}, " +
                    $"disabled={completedState.CamerasWithRadialDisabled}, missing={completedState.CamerasWithoutRadial}" +
                    Environment.NewLine +
                    RadialSceneMaterialState.Describe(in completedState.Materials));
                return Failed(FailureStage.PostValidation, string.Empty, rollbackSucceeded: true);
            }

            Undo.CollapseUndoOperations(undoGroup);

            // 2026-08-02, 2026-08-04 の実データ破損（RadialSceneMaterialState.Revert 内の
            // コメント参照）はSwitchToUnity側でしか最終チェックしていなかったが、Radialへの
            // 切替（ApplyToScene）側でも同種の巻き添えが起きうることが後日判明したため、
            // こちら側にも同じ最終チェックを配線する。
            WarnIfBrokenPrefabMaterialSlots();

            // 「無いものを作る」GenerateMissingRadialMaterials では古い生成物が直らないため、
            // ここで陳腐化を検出して再生成を提案します（詳細は OfferRegenerateIfStale の remarks）。
            OfferRegenerateIfStale();

            BakeStaleScenes();

            Debug.Log(OmniL10n.Tr(
                "[RadialSwitch] Switched to Radial rendering: " +
                "cameras added {0}, enabled {1}, materials generated {2} (failed {3}), " +
                "applied Renderer {4} / Terrain {5}",
                missing.Count, disabled.Count, generated, failed, appliedRenderers, appliedTerrains));
            return Succeeded(completedState);
        }

        /// <summary>
        /// シーンで使われている未生成のマテリアルをその場で生成します。
        /// 既に生成済みのものには触れません。
        /// </summary>
        private static (int generated, int failed) GenerateMissingRadialMaterials()
        {
            var pending = new HashSet<Material>();
            var validationSources = new HashSet<Material>();

            foreach (Renderer r in RadialSceneMaterialState.EnumerateRenderers())
            {
                Material[] mats = r.sharedMaterials;
                if (mats == null) continue;
                foreach (Material m in mats)
                {
                    CollectSourceForValidation(m, validationSources);
                    CollectIfMissing(m, pending);
                }
            }

            foreach (Terrain t in RadialSceneMaterialState.EnumerateTerrains())
            {
                CollectSourceForValidation(t.materialTemplate, validationSources);
                CollectIfMissing(t.materialTemplate, pending);
            }

            foreach (DecalProjector projector in RadialSceneMaterialState.EnumerateDecalProjectors())
            {
                CollectSourceForValidation(projector.material, validationSources);
                CollectIfMissing(projector.material, pending);
            }

            var sources = new List<Material>(validationSources);
            if (!OmniMaterialGenerator.TryValidateAll(sources, out string validationReport))
            {
                Debug.LogError(validationReport);
                return (0, validationSources.Count);
            }

            if (pending.Count == 0) return (0, 0);

            int generated = 0, failed = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (Material m in pending)
                {
                    if (OmniMaterialGenerator.Generate(m) != null) generated++;
                    else failed++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            return (generated, failed);
        }

        private static void CollectSourceForValidation(
            Material material,
            HashSet<Material> sources)
        {
            if (material == null) return;
            string path = AssetDatabase.GetAssetPath(material);
            if (RadialSourceResolver.IsGeneratedPath(path))
            {
                Material source = RadialSourceResolver.ResolveSourceMaterial(material, out _);
                if (source != null) material = source;
            }

            if (material.shader != null && !RadialMaterialConverter.ShouldSkip(
                    AssetDatabase.GetAssetPath(material)))
            {
                sources.Add(material);
            }
        }

        private static void CollectIfMissing(Material mat, HashSet<Material> pending)
        {
            if (mat == null || mat.shader == null) return;

            string path = AssetDatabase.GetAssetPath(mat);
            if (string.IsNullOrEmpty(path)) return;
            if (RadialSourceResolver.IsGeneratedPath(path)) return; // 既に Radial 版
            if (RadialMaterialConverter.ShouldSkip(path)) return;

            string omniPath = RadialMaterialConverter.GetOmniMaterialOutputPath(mat);
            if (!string.IsNullOrEmpty(omniPath) &&
                AssetDatabase.LoadAssetAtPath<Material>(omniPath) != null &&
                OmniGuidManifest.HasSourceInfo(omniPath))
            {
                return; // 生成済み、かつ元への逆引きも記録済み
            }

            // ファイルは既にあるが manifest に元への逆引きが無い（sourceGuid 追跡より前に
            // 生成された等）場合もここへ来ます。OmniMaterialGenerator.Generate は既存ファイルを
            // 安全に上書きでき（CopyPropertiesFromMaterial のみ、シェーダー生成は内容比較で
            // 実質スキップ）、RadialMaterialConverter.ConvertMaterial の自己修復経路
            // （dstExists 分岐）が sourceGuid を記録し直します。これが今回のバグ
            // （sourceGuid 追跡導入前に生成済みのマテリアルが永久に復元不能だった）の恒久修正です。
            pending.Add(mat);
        }

        /// <summary>
        /// シーンが使っている生成シェーダーのうち、現在のパッチャ出力と食い違っているものを
        /// まとめて確認し、同意があれば一括で再生成します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 生成物は <c>Assets/OmniUserData/Generated/</c> のローカル生成物で、パッチャや注入先 HLSL を
        /// 改良しても自動では作り直されません。<see cref="GenerateMissingRadialMaterials"/> は
        /// 「無いものだけ」を作るので、<b>古いものは永久に古いまま</b>使われ続けます。
        /// </para>
        /// <para>
        /// 2026-08 の「対数表示オブジェクトがクリックで選択できない」不具合はこれが原因でした。
        /// <c>ScenePickingPass</c> の合成を実装したのに生成物が古く、シーンが実際に使う
        /// <c>Lit.shader</c> にそのパスが1つも入っていませんでした。Unity はパスが無いと
        /// 実座標（ワープ前）で当たり判定するため、見えている位置をクリックしても当たりません。
        /// 症状だけを見て3回別の原因を疑うという回り道をしたので、切替時に気付けるようにします。
        /// </para>
        /// <para>
        /// Play Mode 中はスキップし、陳腐化を集めてダイアログで一括実行を提案します
        /// （<see cref="BakeStaleScenes"/> は確認なしにしましたが、こちらは生成シェーダーの
        /// アセットを作り直すため確認を残しています）。検査は「シーンが実際に使っている
        /// シェーダー」に限定します。1本ごとにパッチャを走らせるため、Assets 全体
        /// （数百本）を対象にすると切替のたびに待たされます。
        /// </para>
        /// </remarks>
        private static void OfferRegenerateIfStale()
        {
            if (Application.isPlaying)
            {
                // Play Mode 中の生成はアセット変更を伴うため行いません（ベイク側と同じ判断）。
                Debug.Log(OmniL10n.Tr(
                    "[RadialSwitch] Skipped the shader regeneration check because Play Mode is active."));
                return;
            }

            var stale = new List<(string sourcePath, string reason)>();

            foreach (ShaderEntry entry in OmniShaderScanner.ScanUsedInScene())
            {
                if (entry.Status != ShaderStatus.Stale) continue;
                OmniShaderGenerator.IsGeneratedShaderStale(entry.SourcePath, out string reason);
                stale.Add((entry.SourcePath, reason));
            }

            if (stale.Count == 0) return;

            var sb = new StringBuilder();
            sb.AppendLine(OmniL10n.Tr(
                "The following generated shaders are stale (the generation template has been updated):"));
            foreach ((string sourcePath, string reason) in stale)
                sb.AppendLine($"  ・{sourcePath}: {reason}");
            sb.AppendLine();
            sb.Append(OmniL10n.Tr(
                "Regenerate them? (Leaving them stale can cause click selection in the Scene view or " +
                "the post-warp appearance to diverge from the implementation.)"));

            if (!EditorUtility.DisplayDialog(
                    OmniL10n.Tr("Regenerate Shaders"), sb.ToString(),
                    OmniL10n.Tr("Regenerate"), OmniL10n.Tr("Skip")))
            {
                Debug.Log(OmniL10n.Tr("[RadialSwitch] Skipped shader regeneration."));
                return;
            }

            int regenerated = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach ((string sourcePath, string _) in stale)
                {
                    if (OmniShaderGenerator.Generate(sourcePath) != null) regenerated++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            Debug.Log(OmniL10n.Tr(
                "[RadialSwitch] Shader regeneration: {0}/{1}", regenerated, stale.Count));
        }

        /// <summary>
        /// 有効な <see cref="RadialCamera"/> を持つロード済みシーンのうち、ベイクが未実行/
        /// 陳腐化しているものを<b>無条件で</b>ベイクします。
        /// </summary>
        /// <remarks>
        /// 以前は確認ダイアログを出していましたが、ベイクは非破壊（描画最適化用のデータを
        /// 作り直すだけで、スキップしてもレンダリング結果は変わらない）なので、切替のたびに
        /// 判断を求める価値がありません。どのシーンをなぜベイクしたかは <c>Debug.Log</c> に
        /// 残すので、ダイアログで見えていた情報は失われません。
        /// <para>
        /// すぐ上の <see cref="OfferRegenerateIfStale"/> は確認を残しています。あちらは
        /// 生成シェーダーのアセットを作り直すため、性質が違います。
        /// </para>
        /// </remarks>
        private static void BakeStaleScenes()
        {
            if (Application.isPlaying)
            {
                // RadialBaker.BakeScene 自体も Play Mode 中は何もしないが、ここで先に抜けておく。
                // Play Mode の変更は終了時に破棄されるためベイクしても無意味な上、ダイアログで
                // 「ベイクする」を選んでも実際には何も起きない、という混乱を避けるため。
                Debug.Log(OmniL10n.Tr(
                    "[RadialSwitch] Skipped the bake check because Play Mode is active."));
                return;
            }

            var staleScenes = new List<(Scene scene, string reason)>();
            var seen = new HashSet<Scene>();

            foreach (Camera cam in OmniCameraScanner.EnumerateCameras())
            {
                var rc = cam.GetComponent<RadialCamera>();
                if (rc == null || !rc.enabled) continue;

                Scene scene = cam.gameObject.scene;
                if (!scene.IsValid() || !seen.Add(scene)) continue;

                if (RadialBaker.IsBakeStale(scene, rc, out RadialBakeStaleReason _, out string reason))
                    staleScenes.Add((scene, reason));
            }

            if (staleScenes.Count == 0) return;

            foreach ((Scene scene, string reason) in staleScenes)
                Debug.Log(OmniL10n.Tr("[RadialSwitch] Bake needed: {0}: {1}", scene.name, reason));

            foreach ((Scene scene, string _) in staleScenes)
            {
                Omni.Rendering.Radial.BakeData data = RadialBaker.BakeScene(scene);
                Debug.Log(data != null
                    ? OmniL10n.Tr("[RadialSwitch] Bake complete: {0}", scene.name)
                    : OmniL10n.Tr(
                        "[RadialSwitch] Bake failed: {0} (no valid RadialCamera found)", scene.name));
            }
        }

        // ── Unity へ ─────────────────────────────────────────────────

        /// <summary>
        /// Unity 標準レンダリングへ切り替えます。
        /// <para>
        /// カメラの扱いは確認ダイアログを出さず、常に <see cref="RadialCamera"/> の
        /// <b>無効化のみ</b>を行います（削除はしません）。無効化は非破壊・可逆な操作
        /// （設定値を保持したまま次に Radial へ戻すときに再有効化できる）なので、
        /// 確認を挟まなくても安全に元へ戻せます。
        /// </para>
        /// </summary>
        private static RadialRenderingSwitchResult TrySwitchToUnity()
        {
            // SwitchToRadial と同じ理由。ここでも呼んでおくと、Radial 側を経由せずに
            // （例えば MaterialsTab から直接）適用されたシーンでも復元できます。
            RadialSourceResolver.BackfillSourceIds();

            var present = new List<RadialCamera>();
            foreach (Camera cam in OmniCameraScanner.EnumerateCameras())
            {
                var rc = cam.GetComponent<RadialCamera>();
                if (rc != null) present.Add(rc);
            }

            RadialSceneMaterialState.RevertResult preflight =
                RadialSceneMaterialState.Revert(dryRun: true);
            if (preflight.Aborted || (preflight.Unresolved != null && preflight.Unresolved.Count > 0))
            {
                Debug.LogWarning(OmniL10n.Tr(
                    "[RadialSwitch] Unity switch pre-validation failed. Nothing was changed: {0}",
                    RadialSceneMaterialState.Describe(in preflight)));
                return Failed(FailureStage.PreValidation, preflight.AbortReason, rollbackSucceeded: true);
            }

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(OmniL10n.Tr("Omni: Switch to Unity Rendering"));

            // Revert() は毎回シーン実データを数え直す設計で繰り返し呼んでも副作用が無いため、
            // 何も戻せなくなるまで（＝収束するまで）繰り返します。ラジオボタンの選択状態も
            // シーン実データからの逆算なので、ここで収束させないと「元に戻す」ボタンを
            // ユーザーが手動で連打する羽目になります。
            // （かつてはプレハブオーバーライドの見た目クリーンアップ処理が多段ネストした
            // プレハブで別スロットを巻き添えにし、それを収束させる目的も兼ねていましたが、
            // そのクリーンアップ自体を廃止したので今はこの収束目的だけが残っています。
            // RadialSceneMaterialState.Revert 内のコメント参照）。
            const int MaxPasses = 5;
            (int Renderers, int Terrains, int Slots) total = default;
            var unresolved = new List<string>();
            RadialSceneMaterialState.RevertResult result = default;
            int passes = 0;

            for (; passes < MaxPasses; passes++)
            {
                result = RadialSceneMaterialState.Revert(dryRun: false);
                total.Renderers += result.Renderers;
                total.Terrains += result.Terrains;
                total.Slots += result.Slots;
                if (result.Unresolved != null) unresolved.AddRange(result.Unresolved);

                if (result.Aborted) break;
                if (result.Renderers == 0 && result.Terrains == 0) { passes++; break; }
            }

            bool revertFailed = result.Aborted || unresolved.Count > 0 ||
                (passes >= MaxPasses && (result.Renderers > 0 || result.Terrains > 0));
            if (revertFailed)
            {
                Undo.RevertAllDownToGroup(undoGroup);
                Debug.LogError(OmniL10n.Tr(
                    "[RadialSwitch] Unity switch failed. Camera, Material, and Terrain changes were rolled back."));
                return Failed(FailureStage.SceneMutation, result.AbortReason, rollbackSucceeded: true);
            }

            // Material復元の成功を確認した後にだけCameraを無効化します。
            OmniCameraScanner.DisableRadialCameraComponents(present);

            // ベイクデータには触れません。ワープの有効/無効とは独立した事前計算なので、
            // 古いまま残しても実害は無く、次に Radial へ戻したときの陳腐化判定で
            // 自然に拾われます。

            // 2026-08-02, 2026-08-04 の実データ破損（RadialSceneMaterialState.Revert 内の
            // コメント参照）と同じ症状が別経路で再発していないかの最終チェックです。
            WarnIfBrokenPrefabMaterialSlots();

            bool didNotConverge =
                !result.Aborted && passes >= MaxPasses && (result.Renderers > 0 || result.Terrains > 0);

            var totalResult = new RadialSceneMaterialState.RevertResult
            {
                Renderers = total.Renderers,
                Terrains = total.Terrains,
                Slots = total.Slots,
                Unresolved = unresolved,
                Aborted = result.Aborted,
                AbortReason = result.AbortReason,
            };

            string passInfo = passes > 1 ? OmniL10n.Tr(" (converged in {0} passes)", passes) : "";
            if (didNotConverge)
            {
                passInfo = OmniL10n.Tr(
                    " (did not converge after {0} passes. {1} Renderer(s) still remain. Please run again.)",
                    MaxPasses, result.Renderers);
            }

            string message = OmniL10n.Tr(
                "[RadialSwitch] Switched to Unity rendering: RadialCamera disabled {0}, ", present.Count) +
                RadialSceneMaterialState.Describe(in totalResult) + passInfo;

            if (totalResult.Aborted || unresolved.Count > 0 || didNotConverge)
                Debug.LogWarning(message);
            else
                Debug.Log(message);

            State completedState = Scan();
            if (!completedState.IsFullyUnity)
            {
                Undo.RevertAllDownToGroup(undoGroup);
                return Failed(FailureStage.PostValidation, string.Empty, rollbackSucceeded: true);
            }

            Undo.CollapseUndoOperations(undoGroup);
            return Succeeded(completedState);
        }

        // ── 小物 ────────────────────────────────────────────────────

        /// <summary>
        /// プレハブインスタンスのマテリアルスロットが None なのにプレハブ側は非 None、という
        /// ケース（2026-08-02, 2026-08-04 の実データ破損と同じ症状）が無いかを最終チェックします。
        /// SwitchToRadial / SwitchToUnity のどちらから呼んでも同じ意味を持つ最後の安全網なので、
        /// 見つかった場合はシーンを保存する前に気付けるよう、必ず LogError にします。
        /// </summary>
        private static void WarnIfBrokenPrefabMaterialSlots()
        {
            List<string> brokenSlots = RadialSceneMaterialState.FindBrokenPrefabMaterialSlots();
            if (brokenSlots.Count == 0)
            {
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine(OmniL10n.Tr(
                "[RadialSwitch] Detected a case where a prefab instance's material slot is None while " +
                "the prefab itself is not None. Please check before saving:"));
            foreach (string slot in brokenSlots)
                sb.AppendLine("  " + slot);
            Debug.LogError(sb.ToString());
        }

        private static string DescribeCameras(List<Camera> cameras)
        {
            var sb = new StringBuilder();
            int shown = 0;
            foreach (Camera c in cameras)
            {
                if (shown >= 10) { sb.Append(OmniL10n.Tr("  … {0} more", cameras.Count - shown)); break; }
                sb.AppendLine("  ・" + c.name);
                shown++;
            }
            return sb.ToString();
        }

        private static bool ConfirmAddRadialCameraToAll(int cameraCount, string cameraList)
        {
            return EditorUtility.DisplayDialog(
                OmniL10n.Tr("Add RadialCamera"),
                OmniL10n.Tr(
                    "{0} camera(s) have no RadialCamera. Add it to every camera and continue?\n\n{1}",
                    cameraCount,
                    cameraList),
                OmniL10n.Tr("Add to all and continue"),
                OmniL10n.Tr("Cancel"));
        }

        private static RadialRenderingSwitchResult Succeeded(State state)
        {
            return new RadialRenderingSwitchResult(
                succeeded: true,
                finalState: state,
                failureStage: FailureStage.None,
                targetAsset: string.Empty,
                rollbackSucceeded: true);
        }

        private static RadialRenderingSwitchResult Failed(
            FailureStage stage,
            string targetAsset,
            bool rollbackSucceeded)
        {
            return new RadialRenderingSwitchResult(
                succeeded: false,
                finalState: Scan(),
                failureStage: stage,
                targetAsset: targetAsset,
                rollbackSucceeded: rollbackSucceeded);
        }
    }
}
