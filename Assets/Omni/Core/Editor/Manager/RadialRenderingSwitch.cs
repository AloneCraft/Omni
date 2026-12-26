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

        public enum SwitchOutcome
        {
            Completed,
            CompletedWithConversionErrors,
            Cancelled,
            Failed,
        }

        public readonly struct RadialRenderingSwitchResult
        {
            public RadialRenderingSwitchResult(
                bool succeeded,
                State finalState,
                FailureStage failureStage,
                string targetAsset,
                string reason,
                bool rollbackSucceeded,
                SwitchOutcome? outcome=null,
                int conversionErrorCount=0,
                int diagnosticsApplied=0,
                bool rollbackAttempted=false,
                bool requiresStandardRestore=false,
                bool manifestPersistenceDeferred=false,
                string manifestPersistenceReason=null)
            {
                Succeeded = succeeded;
                Outcome = outcome??(succeeded?SwitchOutcome.Completed:SwitchOutcome.Failed);
                FinalState = finalState;
                FailedAt = failureStage;
                TargetAsset = targetAsset ?? string.Empty;
                Reason = reason ?? string.Empty;
                RollbackSucceeded = rollbackSucceeded;
                ConversionErrorCount=conversionErrorCount;
                DiagnosticsApplied=diagnosticsApplied;
                RollbackAttempted=rollbackAttempted;
                RequiresStandardRestore=requiresStandardRestore;
                ManifestPersistenceDeferred=manifestPersistenceDeferred;
                ManifestPersistenceReason=manifestPersistenceReason??string.Empty;
            }

            public bool Succeeded { get; }
            /// <summary>
            /// 切替が完了したか。変換できないMaterialを診断表示にした完了
            /// （<see cref="SwitchOutcome.CompletedWithConversionErrors"/>、警告付き）を含みます。
            /// </summary>
            public bool IsCompleted =>
                Succeeded || Outcome == SwitchOutcome.CompletedWithConversionErrors;
            public SwitchOutcome Outcome { get; }
            public State FinalState { get; }
            public FailureStage FailedAt { get; }
            public string TargetAsset { get; }
            public string Reason { get; }
            public bool RollbackSucceeded { get; }
            /// <summary>変換できず診断表示にした元Materialの数です（Rendererのスロットの数は<see cref="State"/>の
            /// <c>Materials.DiagnosticSlots</c>）。</summary>
            public int ConversionErrorCount { get; }
            public int DiagnosticsApplied { get; }
            public bool RollbackAttempted { get; }
            public bool RequiresStandardRestore { get; }
            public bool ManifestPersistenceDeferred { get; }
            public string ManifestPersistenceReason { get; }
        }

        /// <summary>切替が止まった段階の、利用者向けの名前です。</summary>
        public static string DescribeStage(FailureStage stage)
        {
            switch (stage)
            {
                case FailureStage.PreValidation: return OmniL10n.Tr("pre-check");
                case FailureStage.Generation: return OmniL10n.Tr("preparation (analysis and Shader generation)");
                case FailureStage.SceneMutation: return OmniL10n.Tr("apply");
                case FailureStage.PostValidation: return OmniL10n.Tr("post-check");
                default: return string.Empty;
            }
        }

        /// <summary>
        /// 直前の切替で片づけた、使えなくなった Omni の複製の要約です。片づけが無ければ空です。
        /// </summary>
        public static string LastCopyReconcileSummary { get; private set; } = string.Empty;

        /// <summary>
        /// 切替の前に、消えた対数用Shaderと、消えた Omni の複製を作り直します（Assets/Radial を消した、入れずに受け取ったなど）。
        /// </summary>
        private static void RestoreMissingOutputs(OmniMaterialShaderSwitchService.ReferenceScope scope)
        {
            OmniMissingShaderCopies.Restore();
            using (OmniSwitchActivity.Measure("restoreCopies"))
                OmniMaterialShaderSwitchService.RestoreMissingCopies(scope);
        }

        /// <summary>
        /// 切替の解析の前に、使えなくなった Omni の複製（シェーダーが替わった複製、今は変換できる診断表示）を片づけます。
        /// </summary>
        private static void ReconcileCopiesBeforeSwitch(
            IEnumerable<Material> materials,
            OmniMaterialShaderSwitchService.ReferenceScope scope)
        {
            var details = new List<string>();
            int count;
            using (OmniSwitchActivity.Measure("reconcileCopies"))
            {
                count = OmniMaterialShaderSwitchService.ReconcileCopies(materials, scope, details);
            }
            if (count == 0)
            {
                LastCopyReconcileSummary = string.Empty;
                return;
            }

            LastCopyReconcileSummary = OmniL10n.Tr(
                "Removed {0} Omni copies of Materials that could no longer be used. Omni creates them again when they are needed.",
                count);
            Debug.LogWarning("[RadialSwitch] " + LastCopyReconcileSummary + Environment.NewLine +
                string.Join(Environment.NewLine, details));
        }

        /// <summary>ラジオボタンの表示状態です。</summary>
        public struct State
        {
            public int CamerasTotal;
            public int CamerasWithRadialEnabled;
            public int CamerasWithRadialDisabled;
            public int CamerasWithoutRadial;

            public RadialSceneState Materials;

            private bool HasSwitchTargets =>
                CamerasTotal>0||Materials.AppliedSlots>0||Materials.ApplicableSlots>0||
                Materials.UnwarpedSlots>0||Materials.DiagnosticSlots>0||
                Materials.StandardSlots>0||Materials.NativeRadialSlots>0||
                Materials.ManagedVfxRuntimeSlots>0||Materials.Vfx.RequiredAssets>0;

            /// <summary>
            /// 全カメラが有効な RadialCamera を持ち、マテリアルも完全に適用済み。走査結果が
            /// 信用できない（Playモード中のランタイムクローン差し替え等で、描画中のランタイム
            /// インスタンスを検出した）ときは、判定を確定させません（下記 IsFullyUnity 参照）。
            /// </summary>
            public bool IsFullyRadial =>
                !Materials.Unreliable &&
                HasSwitchTargets && CamerasWithoutRadial == 0 && CamerasWithRadialDisabled == 0 &&
                Materials.ApplicableSlots == 0 && Materials.UnwarpedSlots == 0 &&
                Materials.DiagnosticSlots == 0 && Materials.StandardSlots==0 &&
                Materials.Vfx.IsReady;

            /// <summary>
            /// マテリアルが1枚もRadial版を参照せず、どのカメラの RadialCamera も有効でない（付いていて無効なのは可）。
            /// 標準への切替は RadialCamera を外さず無効にするだけなので（<see cref="TrySwitchToUnity"/>）、付いていること自体は
            /// 標準と矛盾しません。材質の無い Scene（Moon の VG 地形など）は RadialCamera を直接使って描くため、
            /// RadialCamera が有効なら標準ではありません（2026-11-23 に、カメラの条件を判定に含めることを確認）。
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
                !Materials.Unreliable && HasSwitchTargets &&
                CamerasWithRadialEnabled == 0 &&
                Materials.AppliedSlots == 0 && Materials.UnwarpedSlots == 0 &&
                Materials.DiagnosticSlots == 0;

            /// <summary>
            /// 切替対象が 1 つも無い（信用できる走査で、Camera も Material も VFX も数えられない）。標準へ戻す処理の
            /// 事後検証では「戻すものが無い＝すでに標準」として完了とみなします（Camera の無い Scene、または
            /// 変換の対象外の Material だけの Scene で、何も変えていないのに失敗しないため）。
            /// ラジオの選択（<see cref="IsFullyUnity"/>）は、空の Scene でどちらも選ばない仕様を保つため変えません。
            /// </summary>
            public bool HasNoSwitchTargets => !Materials.Unreliable && !HasSwitchTargets;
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

        public static RadialRenderingSwitchResult TrySwitch(RenderingMode mode) =>
            TrySwitchWithoutGrass(mode);

        internal static RadialRenderingSwitchResult TrySwitchWithoutGrass(RenderingMode mode, bool bakeAfterSwitch = true)
        {
            OmniSwitchActivity.Begin(mode == RenderingMode.Logarithmic
                ? OmniL10n.Tr("Omni: Switching to Logarithmic rendering")
                : OmniL10n.Tr("Omni: Restoring Standard rendering"));
            try
            {
                Omni.Converter.OmniRadialOutputMigration.EnsureMigrated();
                RestoreMissingOutputs(OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes);
                RadialRenderingSwitchResult result = mode == RenderingMode.Logarithmic
                    ? TrySwitchToRadial(bakeAfterSwitch)
                    : TrySwitchToUnity();
                if (mode == RenderingMode.Logarithmic) result = EnsureRendererResourcesAfterRadial(result);
                RadialRenderingSwitchResult switched = RecordRenderingMode(mode, result);
                if (switched.IsCompleted && !TrySwitchVfxCopies(mode, out string vfxCopyError))
                {
                    return Failed(FailureStage.PostValidation, vfxCopyError, rollbackSucceeded: false);
                }

                if (switched.Succeeded)
                {
                    // 開発環境でDOTSの所有者がいれば、Shaderが変わった描画の作り直しを通知します。
                    Omni.Editor.Build.OmniDotsRadialGuard.NotifyMaterialsSwitched();
                }

                return switched;
            }
            catch (Exception exception)
            {
                Debug.LogError("[RadialSwitch] Unexpected pre-mutation failure: " + exception);
                return UnexpectedFailure(exception);
            }
            finally
            {
                OmniSwitchActivity.End();
            }
        }

        /// <summary>
        /// 読み込み済みのSceneのVFXを、対数なら写しの表示へ、標準なら元の表示へ替えます。CameraとMaterialの切替が済んだ後に呼びます。
        /// </summary>
        private static bool TrySwitchVfxCopies(RenderingMode mode, out string error)
        {
            try
            {
                if (mode == RenderingMode.Logarithmic)
                {
                    OmniVfxCopySwitch.ApplyLoadedScenes();
                    // 切替の準備は Scene の上の VisualEffect だけを集めます。部品が参照する Prefab の中の VFX の写しは、続けて作ります。
                    RadialVfxAssetPostprocessor.ScheduleCopies();
                }
                else
                {
                    OmniVfxCopySwitch.RestoreLoadedScenes();
                }

                error = null;
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogError("[RadialSwitch] VFX could not be switched: " + exception);
                error = exception.Message;
                return false;
            }
        }

        /// <summary>
        /// Project範囲のMaterialだけを切り替えます。Camera、VFX、Rendererの状態は
        /// Project Material構成のラジオ判定へ混ぜず、ロード済みScene切替からも変更しません。
        /// </summary>
        public static RadialRenderingSwitchResult TrySwitchProjectMaterials(
            RenderingMode mode,IEnumerable<Material> materials) =>
            TrySwitchProjectMaterialsWithoutGrass(mode,materials);

        internal static RadialRenderingSwitchResult TrySwitchProjectMaterialsWithoutGrass(
            RenderingMode mode,IEnumerable<Material> materials)
        {
            var unique=new HashSet<Material>();
            if(materials!=null)
            {
                foreach(Material material in materials)
                    if(material!=null)
                        unique.Add(material);
            }
            if(unique.Count==0)
            {
                return Failed(
                    FailureStage.PreValidation,
                    "Project範囲に切替対象のMaterialがありません。",
                    rollbackSucceeded:true);
            }

            OmniSwitchActivity.Begin(mode==RenderingMode.Logarithmic
                ?OmniL10n.Tr("Omni: Switching to Logarithmic rendering")
                :OmniL10n.Tr("Omni: Restoring Standard rendering"));
            try
            {
                Omni.Converter.OmniRadialOutputMigration.EnsureMigrated();
                RestoreMissingOutputs(OmniMaterialShaderSwitchService.ReferenceScope.ProjectAssets);
                RadialRenderingSwitchResult switched=RecordRenderingMode(mode,mode==RenderingMode.Logarithmic
                    ?EnsureRendererResourcesAfterRadial(TrySwitchProjectToRadial(unique))
                    :TrySwitchProjectToStandard(unique));
                // 対数の記録で、読み込み済みのSceneにRadialCameraが付くことがあります。そのSceneのVFXの写しも用意します。
                if(switched.IsCompleted&&mode==RenderingMode.Logarithmic)RadialVfxAssetPostprocessor.ScheduleCopies();
                if(switched.Succeeded)
                    Omni.Editor.Build.OmniDotsRadialGuard.NotifyMaterialsSwitched();
                return switched;
            }
            catch(Exception exception)
            {
                Debug.LogError("[RadialSwitch] Unexpected Project Material failure: "+exception);
                return UnexpectedFailure(exception);
            }
            finally
            {
                OmniSwitchActivity.End();
            }
        }

        /// <summary>
        /// ロード済みSceneのカメラだけを切り替えます（Project範囲の切替から使います）。
        /// 対数: RadialCameraの無いカメラへ追加し、無効なものを有効化します。標準: 有効なものを無効化します
        /// （追加したComponentは削除しません）。観察Rigの枠カメラと保存されない隠しカメラは対象外です
        /// （<see cref="OmniCameraScanner.IsRadialSwitchTarget"/>）。
        /// </summary>
        public static RadialRenderingSwitchResult TrySwitchLoadedSceneCameras(RenderingMode mode)
        {
            try
            {
                // Omni Manager の Project 範囲は、切り替える Material が無ければここだけを呼びます。
                if (mode == RenderingMode.Logarithmic)
                    RestoreMissingOutputs(OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes);
                var missing = new List<Camera>();
                var disabled = new List<RadialCamera>();
                var enabled = new List<RadialCamera>();
                foreach (Camera cam in OmniCameraScanner.EnumerateCameras())
                {
                    var rc = cam.GetComponent<RadialCamera>();
                    if (rc == null) missing.Add(cam);
                    else if (rc.enabled) enabled.Add(rc);
                    else disabled.Add(rc);
                }

                Undo.IncrementCurrentGroup();
                int undoGroup = Undo.GetCurrentGroup();
                Undo.SetCurrentGroupName(mode == RenderingMode.Logarithmic
                    ? OmniL10n.Tr("Omni: Enable Radial Cameras")
                    : OmniL10n.Tr("Omni: Disable Radial Cameras"));
                if (mode == RenderingMode.Logarithmic)
                {
                    OmniCameraScanner.AddRadialCameraComponents(missing);
                    OmniCameraScanner.EnableRadialCameraComponents(disabled);
                }
                else
                {
                    OmniCameraScanner.DisableRadialCameraComponents(enabled);
                }

                Undo.CollapseUndoOperations(undoGroup);
                if (mode == RenderingMode.Logarithmic)
                {
                    EnsureRadialRendererResources();
                }
                OmniRenderingModeSettings.SetMode(mode == RenderingMode.Logarithmic
                    ? OmniRenderingModeSettings.RenderingMode.Logarithmic
                    : OmniRenderingModeSettings.RenderingMode.Standard);
                Debug.Log(OmniL10n.Tr(
                    "[RadialSwitch] Loaded Scene cameras: added {0}, enabled {1}, disabled {2}",
                    mode == RenderingMode.Logarithmic ? missing.Count : 0,
                    mode == RenderingMode.Logarithmic ? disabled.Count : 0,
                    mode == RenderingMode.Logarithmic ? 0 : enabled.Count));
                return Succeeded(SafeScan(), default);
            }
            catch (Exception exception)
            {
                Debug.LogError("[RadialSwitch] Unexpected Camera switch failure: " + exception);
                return UnexpectedFailure(exception);
            }
        }

        /// <summary>
        /// 切替が完了したら、選んだ描画方式をプロジェクトに記録します。対数の記録があると、
        /// ほかのSceneを開いたとき、Play、Player BuildでもCameraへRadialCameraが付きます
        /// （<see cref="OmniRenderingModeSettings"/>）。完了しなかった切替は記録を変えません。
        /// </summary>
        private static RadialRenderingSwitchResult RecordRenderingMode(
            RenderingMode mode, RadialRenderingSwitchResult result)
        {
            if (result.IsCompleted)
            {
                OmniRenderingModeSettings.SetMode(mode == RenderingMode.Logarithmic
                    ? OmniRenderingModeSettings.RenderingMode.Logarithmic
                    : OmniRenderingModeSettings.RenderingMode.Standard);
            }

            return result;
        }

        /// <summary>
        /// 直前の対数切替で、URP共有resource（Camera MotionVectors／SSAO）をOmni版へ
        /// 接続できなかった理由です。接続済み、または接続できたときは空です。
        /// </summary>
        public static string LastRendererResourceWarning { get; private set; } = string.Empty;
        internal static string LastMotionVectorFailure { get; private set; }
        internal static string LastSsaoFailure { get; private set; }
        internal static string LastMotionVectorFailureStage { get; private set; }
        internal static string LastSsaoFailureStage { get; private set; }
        internal static bool LastSsaoRestoreFailed { get; private set; }
        internal static string LastOtherRendererResourceWarning { get; private set; }

        private static RadialRenderingSwitchResult EnsureRendererResourcesAfterRadial(
            RadialRenderingSwitchResult result)
        {
            if (result.IsCompleted)
            {
                using (OmniSwitchActivity.Measure("rendererResources"))
                {
                    EnsureRadialRendererResources();
                }
            }

            return result;
        }

        /// <summary>
        /// 対数の深度に対応したCamera MotionVectors／SSAOのShaderを、URPの共有resourceへ接続します。
        /// RadialCameraを含むSceneのPlayer Buildはこの接続を要求します
        /// （<see cref="Omni.Editor.Build.OmniForwardRenderingPathValidator"/>）。Omni版はRadialCameraの
        /// 標準へ戻すときは、SSAOの接続を URP 原本へ戻します（決定9、RestoreStandardRendererResources）。URP標準以外の値へ
        /// 他者が変えている場合は上書きせず、理由を残します。
        /// </summary>
        internal static void EnsureRadialRendererResources()
        {
            OmniSwitchActivity.Report(OmniL10n.Tr("Configuring URP rendering resources"), 0, 0);
            LastMotionVectorFailure = LastSsaoFailure = LastOtherRendererResourceWarning = null;
            LastMotionVectorFailureStage = LastSsaoFailureStage = null;
            LastSsaoRestoreFailed = false;
            var warnings = new List<string>();
            string motionStage = OmniL10n.Tr("Connect camera motion vectors");
            try
            {
                if (!Omni.Editor.Build.OmniUniversalRendererResourceInstaller.TryValidateInstalled(out _))
                {
                    string current = CurrentCameraMotionVectorPath();
                    if (!string.IsNullOrEmpty(current) &&
                        current != Omni.Editor.Build.OmniUniversalRendererResourceInstaller.DefaultCameraMotionShaderPath &&
                        current != Omni.Editor.Build.OmniUniversalRendererResourceInstaller.RadialCameraMotionShaderPath)
                    {
                        LastMotionVectorFailure = OmniL10n.Tr(
                            "Camera MotionVectors uses a Shader set by another owner; Omni did not overwrite it: {0}",
                            current);
                        warnings.Add(LastMotionVectorFailure);
                    }
                    else if (Omni.Editor.Build.OmniUniversalRendererResourceInstaller.TryInstall(out string error))
                    {
                        Debug.Log(OmniL10n.Tr("[RadialSwitch] Installed the Omni Camera MotionVectors Shader."));
                    }
                    else
                    {
                        LastMotionVectorFailure = error;
                        LastMotionVectorFailureStage = motionStage;
                        warnings.Add(OmniL10n.Tr("Camera MotionVectors installation failed: {0}", error));
                    }
                }
            }
            catch (Exception exception)
            {
                LastMotionVectorFailure = exception.GetBaseException().Message;
                LastMotionVectorFailureStage = motionStage;
                warnings.Add(LastMotionVectorFailure);
            }
            string ssaoStage = OmniL10n.Tr("Generate and connect the Omni SSAO Shader");
            try
            {
                if (!Omni.Editor.Build.OmniSsaoResourceAdapter.TryValidateInstalled(out _))
                {
                    if (Omni.Editor.Build.OmniSsaoResourceAdapter.CanInstallFromCurrentResource(out string error) &&
                        Omni.Editor.Build.OmniSsaoResourceAdapter.TryInstall(out error))
                    {
                        Debug.Log(OmniL10n.Tr("[RadialSwitch] Installed the Omni SSAO Shader."));
                    }
                    else
                    {
                        LastSsaoFailure = error;
                        LastSsaoFailureStage = ssaoStage;
                        warnings.Add(OmniL10n.Tr("SSAO installation failed: {0}", error));
                    }
                }
                // 接続済みでも、このドメインでまだ作り直していなければ作り直します（前のドメインの変換器で作った生成物を、
                // 判定の無いまま使い続けないため。決定13・F1'）。失敗したら古い生成物は外れます。
                else if (!Omni.Editor.Build.OmniSsaoResourceAdapter.TryRegenerateConnected(out string regenerateError))
                {
                    LastSsaoFailure = regenerateError;
                    LastSsaoFailureStage = ssaoStage;
                    warnings.Add(OmniL10n.Tr("SSAO installation failed: {0}", regenerateError));
                }
            }
            catch (Exception exception)
            {
                LastSsaoFailure = exception.GetBaseException().Message;
                LastSsaoFailureStage = ssaoStage;
                warnings.Add(LastSsaoFailure);
            }
            try
            {
                OmniDepthBlitFeatureAdapter.SetRadial(true);

                // URPのScreenSpaceShadows Featureは、元のShaderが歪めた深度を物理座標として扱い影が消えるので、
                // Radial対応のShaderへ接続します。接続するFeatureが無ければ何もしません。
                if (!Omni.Editor.Build.OmniScreenSpaceShadowsAdapter.TryInstall(out string screenSpaceShadowsError))
                {
                    LastOtherRendererResourceWarning = "ScreenSpaceShadows installation failed: " + screenSpaceShadowsError;
                    warnings.Add(LastOtherRendererResourceWarning);
                }
            }
            catch (Exception exception)
            {
                LastOtherRendererResourceWarning = exception.Message;
                warnings.Add(LastOtherRendererResourceWarning);
            }

            ApplyFogResources(true, (resource, reason) =>
            {
                string message = resource + ": " + reason;
                warnings.Add(message);
                LastOtherRendererResourceWarning = string.IsNullOrEmpty(LastOtherRendererResourceWarning)
                    ? message : LastOtherRendererResourceWarning + Environment.NewLine + message;
            });
            LastRendererResourceWarning = string.Join(Environment.NewLine, warnings);
            if (warnings.Count > 0)
            {
                Debug.LogWarning("[RadialSwitch] " + LastRendererResourceWarning);
            }
        }

        private static void ApplyFogResources(bool enabled, Action<string, string> warn)
        {
            try { OmniVolumetricFogAdapter.SetRadial(enabled); }
            catch (Exception exception) { warn("Volumetric fog", exception.Message); }
            try { OmniFullScreenFogAdapter.SetRadial(enabled); }
            catch (Exception exception) { warn("FullScreenFog", exception.Message); }
        }

        private static string CurrentCameraMotionVectorPath()
        {
            if (!UnityEngine.Rendering.GraphicsSettings.TryGetRenderPipelineSettings(
                    out UnityEngine.Rendering.Universal.UniversalRendererResources resources) ||
                resources == null || resources.cameraMotionVector == null)
            {
                return string.Empty;
            }

            return AssetDatabase.GetAssetPath(resources.cameraMotionVector)?.Replace('\\', '/') ?? string.Empty;
        }

        private static RadialRenderingSwitchResult TrySwitchProjectToRadial(
            HashSet<Material> materials)
        {
            OmniVersionSupportNotices.LogBeforeSwitch();

            // Project範囲のMaterialはロード済みのEntities Graphics描画にも使われ得るため、
            // Scene範囲と同じ条件でMaterial変更前に止めます。
            if (!Omni.Editor.Build.OmniDotsRadialGuard.TryValidateLoadedScenesForRadial(
                    out string dotsReason))
            {
                return Failed(FailureStage.PreValidation, dotsReason, rollbackSucceeded: true);
            }

            ReconcileCopiesBeforeSwitch(
                materials,OmniMaterialShaderSwitchService.ReferenceScope.ProjectAssets);
            OmniMaterialShaderSwitchService.Plan plan=
                OmniMaterialShaderSwitchService.PrepareProjectAssets(materials);
            if(!plan.IsApplicable)
            {
                string issues=DescribeMaterialPlanIssues(plan);
                return Failed(FailureStage.Generation,issues,rollbackSucceeded:true);
            }

            OmniMaterialShaderSwitchService.Result apply=
                OmniMaterialShaderSwitchService.Apply(plan);
            if(!apply.Succeeded)
            {
                return Failed(
                    FailureStage.SceneMutation,apply.Reason,rollbackSucceeded:true);
            }

            List<MaterialEntry> radialProjectEntries;
            using(OmniSwitchActivity.Measure("postScan"))
            {
                radialProjectEntries=OmniMaterialScanner.ScanWritableProjectAssets().Entries;
            }
            MaterialRenderingComposition composition=MaterialRenderingComposition.FromEntries(radialProjectEntries);
            if(composition.DiagnosticMaterials>0)
            {
                OmniGuidManifest.SaveResult manifest=PersistBestEffortManifest();
                // Project範囲はRendererのスロットを数えないので、Materialの数だけを示します。
                string reason=DescribeConversionErrors(composition.DiagnosticMaterials,0);
                string details=DescribeDiagnosticPlanIssues(plan);
                return new RadialRenderingSwitchResult(
                    succeeded:false,
                    finalState:SafeScan(),
                    failureStage:FailureStage.Generation,
                    targetAsset:plan.DiagnosticItems.Count==1
                        ?plan.DiagnosticItems[0].AssetPath:string.Empty,
                    reason:string.IsNullOrEmpty(details)?reason:reason+Environment.NewLine+details,
                    rollbackSucceeded:true,
                    outcome:SwitchOutcome.CompletedWithConversionErrors,
                    conversionErrorCount:composition.DiagnosticMaterials,
                    diagnosticsApplied:apply.DiagnosticsApplied,
                    rollbackAttempted:false,
                    requiresStandardRestore:true,
                    manifestPersistenceDeferred:manifest.IsDeferred,
                    manifestPersistenceReason:manifest.Reason);
            }
            if(!composition.IsFullyRadial)
            {
                OmniMaterialShaderSwitchService.Result rollback=
                    OmniMaterialShaderSwitchService.RevertProjectAssets(materials,dryRun:false);
                return Failed(
                    FailureStage.PostValidation,
                    "Project Materialの再走査で完全な対数状態を確認できませんでした。",
                    rollback.Succeeded);
            }

            return Succeeded(SafeScan(),PersistBestEffortManifest());
        }

        private static RadialRenderingSwitchResult TrySwitchProjectToStandard(
            HashSet<Material> materials)
        {
            ReconcileCopiesBeforeSwitch(
                materials,OmniMaterialShaderSwitchService.ReferenceScope.ProjectAssets);
            OmniMaterialShaderSwitchService.Result preflight=
                OmniMaterialShaderSwitchService.RevertProjectAssets(materials,dryRun:true);
            if(!preflight.Succeeded)
            {
                return Failed(
                    FailureStage.PreValidation,preflight.Reason,rollbackSucceeded:true);
            }
            OmniMaterialShaderSwitchService.Result result=
                OmniMaterialShaderSwitchService.RevertProjectAssets(materials,dryRun:false);
            if(!result.Succeeded)
            {
                return Failed(
                    FailureStage.SceneMutation,result.Reason,rollbackSucceeded:false);
            }

            List<MaterialEntry> projectEntries;
            using(OmniSwitchActivity.Measure("postScan"))
            {
                OmniSwitchActivity.Report(OmniL10n.Tr("Scanning Materials and Scenes"),0,0);
                projectEntries=OmniMaterialScanner.ScanWritableProjectAssets().Entries;
            }
            MaterialRenderingComposition composition=MaterialRenderingComposition.FromEntries(
                projectEntries);
            if(!composition.IsFullyStandard)
            {
                // 残った Material のパスを理由に含めます（どれが戻らなかったかを、通知から分かるようにします）。
                List<string> remaining=RemainingRadialMaterialPaths(projectEntries);
                string remainingText=remaining.Count>0
                    ?" 残り: "+string.Join(", ",remaining)
                    :string.Empty;
                Debug.LogWarning("[RadialSwitch] Project standard restore left "+remaining.Count+
                    " Material(s) that are not Standard."+remainingText);
                return Failed(
                    FailureStage.PostValidation,
                    "Project Materialの再走査で完全な標準状態を確認できませんでした。"+remainingText,
                    rollbackSucceeded:false);
            }
            RestoreStandardRendererResources();
            return Succeeded(SafeScan(),PersistBestEffortManifest());
        }

        public static OmniGuidManifest.SaveResult RetryPendingManifestSave()
        {
            return OmniGuidManifest.SaveIfDirty(
                OmniGuidManifest.SaveIntent.BestEffortMetadata);
        }

        /// <summary>
        /// 標準へ戻すとき、Omni が接続した SSAO と ScreenSpaceShadows を URP 原本へ戻します。
        /// 戻せなくても切替は失敗にせず、理由を警告に残します（外部で値が変えられていた場合を含む）。
        /// </summary>
        internal static void RestoreStandardRendererResources()
        {
            // 前の対数切替の警告を、標準の結果として残さないため、先に空にします。
            LastRendererResourceWarning = string.Empty;
            LastMotionVectorFailure = LastSsaoFailure = LastOtherRendererResourceWarning = null;
            LastMotionVectorFailureStage = LastSsaoFailureStage = null;
            LastSsaoRestoreFailed = false;
            try
            {
                if (Omni.Editor.Build.OmniSsaoResourceAdapter.IsConnectedToGenerated() &&
                    !Omni.Editor.Build.OmniSsaoResourceAdapter.TryRestore(out string error))
                    RecordWarning("SSAO", error);
            }
            catch (Exception exception)
            {
                RecordWarning("SSAO", exception.Message);
            }

            try
            {
                OmniDepthBlitFeatureAdapter.SetRadial(false);
            }
            catch (Exception exception)
            {
                RecordWarning("DepthBlit", exception.Message);
            }
            ApplyFogResources(false, RecordWarning);

            try
            {
                if (Omni.Editor.Build.OmniScreenSpaceShadowsAdapter.IsAnyConnected() &&
                    !Omni.Editor.Build.OmniScreenSpaceShadowsAdapter.TryRestore(out string error))
                    RecordWarning("ScreenSpaceShadows", error);
            }
            catch (Exception exception)
            {
                RecordWarning("ScreenSpaceShadows", exception.Message);
            }

            void RecordWarning(string resource, string reason)
            {
                string message = OmniL10n.Tr(
                    "[RadialSwitch] {0} could not be restored to the standard URP shader: {1}", resource, reason);
                if (resource == "SSAO")
                {
                    LastSsaoFailure = message;
                    LastSsaoFailureStage = OmniL10n.Tr("Restore the standard SSAO Shader");
                    LastSsaoRestoreFailed = true;
                }
                else LastOtherRendererResourceWarning = string.IsNullOrEmpty(LastOtherRendererResourceWarning)
                    ? message : LastOtherRendererResourceWarning + Environment.NewLine + message;
                if (LastRendererResourceWarning.Length != 0)
                    LastRendererResourceWarning += Environment.NewLine;
                LastRendererResourceWarning += message;
                Debug.LogWarning(message);
            }
        }

        private static RadialRenderingSwitchResult TrySwitchToRadial(bool bakeAfterSwitch)
        {
            // Omni 0.1 はDOTS／Entities Graphicsの描画を対数レンダリングの対象にしません。
            // Scene・Material・Cameraへ触れる前にFail Closedで止めます。
            if (!Omni.Editor.Build.OmniDotsRadialGuard.TryValidateLoadedScenesForRadial(
                    out string dotsReason))
            {
                return Failed(FailureStage.PreValidation, dotsReason, rollbackSucceeded: true);
            }

            // 比較Sceneは全ての列で元のMaterialを保存し、Radialの列は比較スコープが差し替えます。全体の切替で
            // 元のMaterialを書き換えるとURPの列までRadialになるため、Material・Cameraへ触れる前に止めます。
            if (OmniComparisonAssets.TryFindLoadedComparisonScene(out string comparisonScene))
            {
                return Failed(FailureStage.PreValidation, OmniL10n.Tr(
                    "A comparison scene is loaded: {0}. Comparison scenes keep the standard materials and show the " +
                    "Radial columns through the comparison scope (capture, Play and Player build). Close it before " +
                    "switching the loaded scenes to logarithmic rendering.", comparisonScene),
                    rollbackSucceeded: true);
            }

            List<Camera> allCameras = new List<Camera>(OmniCameraScanner.EnumerateCameras());
            RadialVfxSceneState vfxState = RadialVfxBackend.ScanLoadedScenes();
            const string noTargetsReason = "切替対象のCamera、Material、VFXがありません。Cameraは自動作成しません。";
            // Loaderなど、共有URP資産にだけ材質があるシーンでは書き込み前に止めます。
            if (allCameras.Count == 0 && vfxState.RequiredAssets == 0 &&
                !OmniMaterialShaderSwitchService.HasLoadedSceneMaterialCandidates())
            {
                Debug.LogWarning("[RadialSwitch] " + noTargetsReason);
                return Failed(FailureStage.PreValidation, noTargetsReason, rollbackSucceeded: true);
            }

            // 旧manifestの逆引きを補完し、適用済みの材質を標準へ戻せるようにします。
            using (OmniSwitchActivity.Measure("backfillSourceIds"))
                _ = RadialSourceResolver.BackfillSourceIds();

            var missing = new List<Camera>();
            var disabled = new List<RadialCamera>();

            foreach (Camera cam in allCameras)
            {
                var rc = cam.GetComponent<RadialCamera>();
                if (rc == null) missing.Add(cam);
                else if (!rc.enabled) disabled.Add(rc);
            }

            // 使うVFXの対数用の写しを作ります。1つでも作れなければ、Sceneを変える前に止めます。
            if (!RadialVfxBackend.GenerateForLoadedScenes(out string vfxError))
            {
                Debug.LogError(OmniL10n.Tr(
                    "[RadialSwitch] VFX preparation failed. Scene state was not changed: {0}",
                    vfxError));
                return Failed(FailureStage.Generation, vfxError, rollbackSucceeded: true);
            }
            // VFXの判定は、写しがそろった後に記録します。
            Omni.Converter.Guarantees.OmniConversionGuarantee.EvaluateVfxAssets(RadialVfxBackend.CollectLoadedSceneAssetPaths());

            // 解析、必要なユーザーShader生成、生成後の再解析をScene変更前に完了します。
            // 同梱URP Shaderはカタログから解決され、製品Shader生成器へは渡されません。
            using (OmniSwitchActivity.Measure("reconcileSceneMaterials"))
            {
                ReconcileCopiesBeforeSwitch(
                    OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials(),
                    OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes);
            }
            OmniMaterialShaderSwitchService.Plan materialPlan;
            using (OmniSwitchActivity.Measure("prepareSceneMaterials"))
                materialPlan = OmniMaterialShaderSwitchService.PrepareLoadedScenesForSwitch();
            if(!materialPlan.IsApplicable)
            {
                string issueReport=DescribeMaterialPlanIssues(materialPlan);
                Debug.LogError(OmniL10n.Tr(
                    "[RadialSwitch] Material preparation stopped before Camera or Material apply.\n{0}",
                    issueReport));
                return Failed(FailureStage.Generation,issueReport,rollbackSucceeded:true);
            }
            // 変換前と変換後のDecal Shaderを混在させません。変換できないMaterialは通常は診断表示にして続けますが、
            // DecalProjectorのMaterialは、変換前のDecalが対数の深度で位置のずれた絵を出すので、Sceneを変える前に切替を止めます。
            string decalConversionIssue=DescribeUnconvertibleDecalMaterials(materialPlan);
            if(decalConversionIssue.Length>0){
                Debug.LogError(OmniL10n.Tr(
                    "[RadialSwitch] Decal materials cannot be converted, so nothing was switched.\n{0}",
                    decalConversionIssue));
                return Failed(FailureStage.Generation,decalConversionIssue,rollbackSucceeded:true);
            }
            int materialTargetCount=materialPlan.Items.Count+materialPlan.BuiltInItems.Count+
                materialPlan.DiagnosticItems.Count+materialPlan.AlreadyRadialMaterials.Count;
            if(allCameras.Count==0&&materialTargetCount==0&&vfxState.RequiredAssets==0){
                Debug.LogWarning("[RadialSwitch] "+noTargetsReason);
                return Failed(FailureStage.PreValidation,noTargetsReason,rollbackSucceeded:true);
            }

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(OmniL10n.Tr("Omni: Switch to Radial Rendering"));

            try
            {
            OmniCameraScanner.AddRadialCameraComponents(missing);
            OmniCameraScanner.EnableRadialCameraComponents(disabled);

            OmniWaterSurfaceConverter.Switch(true);

            OmniMaterialShaderSwitchService.Result materialResult=
                OmniMaterialShaderSwitchService.Apply(materialPlan);
            if(!materialResult.Succeeded)
            {
                bool rollbackSucceeded=TryRollbackUndoGroup(undoGroup);
                Debug.LogError("[RadialSwitch] Material switch failed: "+materialResult.Reason);
                return Failed(
                    FailureStage.SceneMutation,materialResult.Reason,rollbackSucceeded);
            }

            // 木・mesh detailは、元のPrefabとMaterialを変えずにRadial版のMaterialをBindingへ保持します。
            // 変換できない素材は診断として出し、その素材の植生だけを描きません（切替は止めません）。
            OmniTerrainVegetationBinder.Result vegetation = OmniTerrainVegetationBinder.Apply();
            foreach (string diagnostic in vegetation.Diagnostics)
                Debug.LogWarning("[RadialSwitch] " + diagnostic);

            State completedState = Scan();
            // 件数はMaterialの単位で数えます。1つのMaterialを複数のRendererが使うとスロットの方が多くなるので、
            // スロットの数は混ぜずに別に示します。
            // 計画の診断の項目は今回診断表示にしたMaterial、走査の数は前の切替で診断表示になっていたものも含みます。
            int conversionErrorCount=Math.Max(
                materialResult.ConversionErrorCount,completedState.Materials.DiagnosticMaterials);
            int diagnosticSlots=completedState.Materials.DiagnosticSlots;
            if(conversionErrorCount>0){
                OmniGuidManifest.SaveResult manifestResult = PersistBestEffortManifest();
                Undo.CollapseUndoOperations(undoGroup);
                WarnIfBrokenPrefabMaterialSlots();
                string reason=DescribeConversionErrors(conversionErrorCount,diagnosticSlots);
                Debug.LogError("[RadialSwitch] "+reason);
                string details=DescribeDiagnosticPlanIssues(materialPlan);
                return new RadialRenderingSwitchResult(
                    succeeded:false,
                    finalState:completedState,
                    failureStage:FailureStage.Generation,
                    targetAsset:materialPlan.DiagnosticItems.Count==1
                        ?materialPlan.DiagnosticItems[0].AssetPath:string.Empty,
                    reason:string.IsNullOrEmpty(details)?reason:reason+Environment.NewLine+details,
                    rollbackSucceeded:true,
                    outcome:SwitchOutcome.CompletedWithConversionErrors,
                    conversionErrorCount:conversionErrorCount,
                    diagnosticsApplied:materialResult.DiagnosticsApplied,
                    rollbackAttempted:false,
                    requiresStandardRestore:true,
                    manifestPersistenceDeferred:manifestResult.IsDeferred,
                    manifestPersistenceReason:manifestResult.Reason);
            }
            if (!completedState.IsFullyRadial)
            {
                bool rollbackSucceeded=TryRollbackUndoGroup(undoGroup);
                Debug.LogError(OmniL10n.Tr(
                    "[RadialSwitch] Post-validation failed. Camera, Material, and Terrain changes were rolled back.") +
                    Environment.NewLine +
                    $"Cameras total={completedState.CamerasTotal}, enabled={completedState.CamerasWithRadialEnabled}, " +
                    $"disabled={completedState.CamerasWithRadialDisabled}, missing={completedState.CamerasWithoutRadial}" +
                    Environment.NewLine +
                    RadialSceneMaterialState.Describe(in completedState.Materials));
                return Failed(
                    FailureStage.PostValidation,
                    "Post-validation did not observe a complete Logarithmic state.",
                    rollbackSucceeded);
            }

            OmniGuidManifest.SaveResult completedManifestResult = PersistBestEffortManifest();
            Undo.CollapseUndoOperations(undoGroup);

            // 2026-08-02, 2026-08-04 の実データ破損（RadialSceneMaterialState.Revert 内の
            // コメント参照）はSwitchToUnity側でしか最終チェックしていなかったが、Radialへの
            // 切替（ApplyToScene）側でも同種の巻き添えが起きうることが後日判明したため、
            // こちら側にも同じ最終チェックを配線する。
            WarnIfBrokenPrefabMaterialSlots();

            using (OmniSwitchActivity.Measure("sceneBake"))
            {
                UpdateLoadedSceneBakes(allCameras, bakeUnregisteredScenes: bakeAfterSwitch);
            }

            Debug.Log(OmniL10n.Tr(
                "[RadialSwitch] Switched to Radial rendering: " +
                "cameras added {0}, enabled {1}, materials switched in place {2}",
                missing.Count,disabled.Count,materialResult.Changed));
            return Succeeded(completedState, completedManifestResult);
            }
            catch (Exception exception)
            {
                bool rollbackSucceeded = TryRollbackUndoGroup(undoGroup);
                Debug.LogError("[RadialSwitch] Unexpected Radial mutation failure: " + exception);
                return Failed(FailureStage.SceneMutation, exception.Message, rollbackSucceeded);
            }
        }

        /// <summary>
        /// 対数への切替対象のシーンで、登録済みのベイクを再接続または再生成します。
        /// 初回生成は呼び出し側が要求した場合に行います。
        /// </summary>
        private static void UpdateLoadedSceneBakes(IReadOnlyList<Camera> cameras, bool bakeUnregisteredScenes)
        {
            if (Application.isPlaying)
            {
                return;
            }

            RadialBakeRegistry registry = RadialBakeRegistry.LoadForEditor();
            var seen = new HashSet<Scene>();

            foreach (Camera cam in cameras)
            {
                if (cam == null)
                {
                    continue;
                }
                RadialCamera driver = cam.GetComponent<RadialCamera>();
                if (driver == null || !driver.isActiveAndEnabled)
                {
                    continue;
                }
                Scene scene = cam.gameObject.scene;
                if (seen.Add(scene))
                {
                    RadialBaker.UpdateSceneBakeAfterSwitch(scene, driver, registry, bakeUnregisteredScenes);
                }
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
            _ = RadialSourceResolver.BackfillSourceIds();

            var present = new List<RadialCamera>();
            foreach (Camera cam in OmniCameraScanner.EnumerateCameras())
            {
                var rc = cam.GetComponent<RadialCamera>();
                if (rc != null) present.Add(rc);
            }

            ReconcileCopiesBeforeSwitch(
                OmniMaterialShaderSwitchService.CollectLoadedSceneMaterials(),
                OmniMaterialShaderSwitchService.ReferenceScope.LoadedScenes);
            OmniMaterialShaderSwitchService.Result directPreflight=
                OmniMaterialShaderSwitchService.RevertLoadedScenes(dryRun:true);
            if(!directPreflight.Succeeded)
            {
                Debug.LogWarning("[RadialSwitch] Direct Material restore preflight failed: "+
                    directPreflight.Reason);
                return Failed(
                    FailureStage.PreValidation,directPreflight.Reason,rollbackSucceeded:true);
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

            try
            {
            OmniMaterialShaderSwitchService.Result directResult=
                OmniMaterialShaderSwitchService.RevertLoadedScenes(dryRun:false);
            if(!directResult.Succeeded)
            {
                bool rollbackSucceeded=TryRollbackUndoGroup(undoGroup);
                return Failed(
                    FailureStage.SceneMutation,directResult.Reason,rollbackSucceeded);
            }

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
                bool rollbackSucceeded=TryRollbackUndoGroup(undoGroup);
                Debug.LogError(OmniL10n.Tr(
                    "[RadialSwitch] Unity switch failed. Camera, Material, and Terrain changes were rolled back."));
                return Failed(
                    FailureStage.SceneMutation,result.AbortReason,rollbackSucceeded);
            }

            // Material復元の成功を確認した後にだけCameraを無効化します。
            OmniCameraScanner.DisableRadialCameraComponents(present);
            OmniWaterSurfaceConverter.Switch(false);

            // ベイクデータは生成物（Assets/Radial、追跡しない）なので、標準状態のSceneに参照を残しません。
            // 次にRadialへ戻したときの陳腐化判定（データ欠落）で作り直されます。
            ClearLoadedSceneBakeReferences();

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
            if (!completedState.IsFullyUnity && !completedState.HasNoSwitchTargets)
            {
                bool rollbackSucceeded=TryRollbackUndoGroup(undoGroup);
                // 実機で原因を確かめられるよう、Radial 側と同じ内訳を出す（Unreliable、残った Applied など）。
                Debug.LogWarning(OmniL10n.Tr(
                    "[RadialSwitch] Post-validation failed. Camera, Material, and Terrain changes were rolled back.") +
                    Environment.NewLine +
                    $"Cameras total={completedState.CamerasTotal}, enabled={completedState.CamerasWithRadialEnabled}, " +
                    $"disabled={completedState.CamerasWithRadialDisabled}, missing={completedState.CamerasWithoutRadial}" +
                    Environment.NewLine +
                    RadialSceneMaterialState.Describe(in completedState.Materials));
                return Failed(
                    FailureStage.PostValidation,
                    "Post-validation did not observe a complete Standard state.",
                    rollbackSucceeded);
            }

            // スロット単位の判定では、Scene の参照に出ない対数の Material が残っても「標準」になってしまいます。
            // ラジオボタン（MaterialRenderingComposition）と同じ材質単位で確かめ、残りがあれば巻き戻して
            // どの Material が残ったかを理由として返します。
            List<string> remainingMaterials =
                RemainingRadialMaterialPaths(OmniMaterialScanner.ScanUsedInActiveScene());
            if (remainingMaterials.Count > 0)
            {
                bool rollbackSucceeded = TryRollbackUndoGroup(undoGroup);
                Debug.LogWarning(OmniL10n.Tr(
                    "[RadialSwitch] Standard restore left {0} Radial Material(s). Changes were rolled back: {1}",
                    remainingMaterials.Count, string.Join(", ", remainingMaterials)));
                return Failed(
                    FailureStage.PostValidation,
                    "Radial Materials remain after the standard restore: " +
                    string.Join(", ", remainingMaterials),
                    rollbackSucceeded);
            }

            RestoreStandardRendererResources();
            OmniTerrainVegetationBinder.Remove();
            // 標準切替後にRadial側の一時パッチを残すとNative Terrainが非表示のままになります。
            RadialTerrainPatchRegistry.ReleaseAll();
            OmniGuidManifest.SaveResult manifestResult = PersistBestEffortManifest();
            Undo.CollapseUndoOperations(undoGroup);
            return Succeeded(completedState, manifestResult);
            }
            catch (Exception exception)
            {
                bool rollbackSucceeded = TryRollbackUndoGroup(undoGroup);
                Debug.LogError("[RadialSwitch] Unexpected Standard mutation failure: " + exception);
                return Failed(FailureStage.SceneMutation, exception.Message, rollbackSucceeded);
            }
        }

        // ── 小物 ────────────────────────────────────────────────────

        /// <summary>
        /// ロード済みSceneの <see cref="RadialBakeBinding"/> から生成物のベイクデータ参照を外します。
        /// 外した後のBindingが <see cref="RadialBaker"/> の作る空の入れ物（Transform と Binding だけ）なら、
        /// 入れ物のGameObjectごと取り除きます。残すと、標準へ戻してもSceneにオブジェクトが増えたままになります。
        /// </summary>
        internal static void ClearLoadedSceneBakeReferences()
        {
            foreach (RadialBakeBinding binding in
                     UnityEngine.Object.FindObjectsByType<RadialBakeBinding>(FindObjectsInactive.Include))
            {
                if (binding == null ||
                    !binding.gameObject.scene.IsValid() || !binding.gameObject.scene.isLoaded ||
                    EditorUtility.IsPersistent(binding) ||
                    !RadialSwitchSceneScope.Includes(binding.gameObject.scene))
                {
                    continue;
                }

                GameObject host = binding.gameObject;
                if (host.name == RadialBaker.BindingHostName &&
                    host.transform.childCount == 0 &&
                    host.GetComponents<Component>().Length == 2 &&
                    !PrefabUtility.IsPartOfPrefabInstance(host))
                {
                    Undo.DestroyObjectImmediate(host);
                    continue;
                }

                if (binding.Data == null && binding.RendererCount == 0)
                {
                    continue;
                }

                Undo.RecordObject(binding, OmniL10n.Tr("Omni: Switch to Unity Rendering"));
                binding.SetData(null, null);
                EditorUtility.SetDirty(binding);
            }
        }

        /// <summary>
        /// プレハブインスタンスのマテリアルスロットが None なのにプレハブ側は非 None、という
        /// ケース（2026-08-02, 2026-08-04 の実データ破損と同じ症状）が無いかを最終チェックします。
        /// SwitchToRadial / SwitchToUnity のどちらから呼んでも同じ意味を持つ最後の安全網なので、
        /// 見つかった場合はシーンを保存する前に気付けるよう、必ず LogError にします。
        /// </summary>
        private static void WarnIfBrokenPrefabMaterialSlots()
        {
            using var timing = OmniSwitchActivity.Measure("checkPrefabMaterialSlots");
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

        /// <summary>変換できずに診断表示になる計画の項目のうち、DecalProjectorが使うMaterialを列挙します。無ければ空です。</summary>
        private static string DescribeUnconvertibleDecalMaterials(
            OmniMaterialShaderSwitchService.Plan plan)
        {
            if(plan.DiagnosticItems.Count==0){
                return string.Empty;
            }

            var lines=new List<string>();
            foreach(UnityEngine.Rendering.Universal.DecalProjector projector in
                Omni.Converter.RadialSceneMaterialState.EnumerateDecalProjectors()){
                Material material=projector!=null?projector.material:null;
                if(material==null){
                    continue;
                }

                foreach(OmniMaterialShaderSwitchService.DiagnosticPlanItem item in plan.DiagnosticItems){
                    if(item.OriginalMaterial==material){
                        lines.Add(projector.name+": "+item.AssetPath+" — "+item.FailureReason);
                        break;
                    }
                }
            }

            return string.Join(Environment.NewLine,System.Linq.Enumerable.Distinct(lines));
        }

        private static string DescribeMaterialPlanIssues(
            OmniMaterialShaderSwitchService.Plan plan)
        {
            var builder=new StringBuilder();
            builder.AppendLine(OmniL10n.Tr(
                "No Camera or Material has been changed. Resolve the following items:"));
            for(int index=0;index<plan.HardIssues.Count;index++)
            {
                builder.AppendLine("  ・"+plan.HardIssues[index]);
            }
            if(plan.DiagnosticItems.Count>0)
            {
                // 診断表示になるMaterialは切替を止めません。止めた理由と混ぜて並べると、
                // 利用者が直す必要のない項目まで直そうとするため分けて示します。
                builder.AppendLine();
                builder.AppendLine(OmniL10n.Tr(
                    "These cannot be converted and will be shown with the diagnostic Shader (they do not stop the switch):"));
                for(int index=0;index<plan.DiagnosticItems.Count;index++)
                {
                    builder.AppendLine("  ・"+plan.DiagnosticItems[index].FailureReason);
                }
            }
            if(plan.LoadedUsageLocations.Count>0)
            {
                builder.AppendLine();
                builder.AppendLine(OmniL10n.Tr("Loaded Scene object usages:"));
                for(int index=0;index<plan.LoadedUsageLocations.Count;index++)
                    builder.AppendLine("  ・"+plan.LoadedUsageLocations[index]);
            }
            if(plan.UsageLocations.Count>0)
            {
                builder.AppendLine();
                builder.AppendLine("Project Scene/Prefab dependencies:");
                for(int index=0;index<plan.UsageLocations.Count;index++)
                    builder.AppendLine("  ・"+plan.UsageLocations[index]);
            }
            if(plan.UninvestigatedScopes.Count>0)
            {
                builder.AppendLine();
                builder.AppendLine("Uninvestigated scopes:");
                for(int index=0;index<plan.UninvestigatedScopes.Count;index++)
                    builder.AppendLine("  ・"+plan.UninvestigatedScopes[index]);
            }
            builder.Append(OmniL10n.Tr(
                "Materials ready after preparation: {0}",
                plan.Items.Count+plan.BuiltInItems.Count+
                plan.AlreadyRadialMaterials.Count));
            return builder.ToString();
        }

        private static string DescribeDiagnosticPlanIssues(
            OmniMaterialShaderSwitchService.Plan plan)
        {
            if(plan.DiagnosticItems.Count==0)
                return string.Empty;

            var builder=new StringBuilder();
            for(int index=0;index<plan.DiagnosticItems.Count;index++)
            {
                OmniMaterialShaderSwitchService.DiagnosticPlanItem item=
                    plan.DiagnosticItems[index];
                if(index>0)
                    builder.AppendLine();
                // 理由は計画の段で「Materialのパス: 理由」の形になっています。パスを重ねて付けません。
                string failureReason=item.FailureReason??string.Empty;
                if(!string.IsNullOrEmpty(item.AssetPath)&&
                    !failureReason.StartsWith(item.AssetPath,StringComparison.Ordinal))
                {
                    builder.Append(item.AssetPath);
                    builder.Append(": ");
                }
                builder.Append(failureReason);
            }
            return builder.ToString();
        }

        /// <summary>
        /// 変換エラーで完了した切替の要約（理由の最初の行）です。変換できない元Materialの数と、それを使う
        /// Rendererのスロットの数を分けて示します。<paramref name="slots"/>が0なら（Project範囲など）スロットは出しません。
        /// </summary>
        internal static string DescribeConversionErrors(int materials,int slots)
        {
            return slots>0
                ?OmniL10n.Tr(
                    "Conversion errors: {0} Material(s) cannot be converted and are shown with the diagnostic Shader " +
                    "in {1} Renderer slot(s). Switch back with \"Standard Rendering\".",
                    materials,slots)
                :OmniL10n.Tr(
                    "Conversion errors: {0} Material(s) cannot be converted and are shown with the diagnostic Shader. " +
                    "Switch back with \"Standard Rendering\".",
                    materials);
        }

        private static OmniGuidManifest.SaveResult PersistBestEffortManifest()
        {
            OmniGuidManifest.SaveResult result;
            using (OmniSwitchActivity.Measure("manifest"))
            {
                result = OmniGuidManifest.SaveIfDirty(OmniGuidManifest.SaveIntent.BestEffortMetadata);
            }
            if (result.IsDeferred)
            {
                Debug.LogWarning(
                    "[OmniGuidManifest] GUID manifest persistence is deferred. " +
                    result.Reason);
            }

            return result;
        }

        private static RadialRenderingSwitchResult Succeeded(
            State state,
            OmniGuidManifest.SaveResult manifestResult)
        {
            return new RadialRenderingSwitchResult(
                succeeded: true,
                finalState: state,
                failureStage: FailureStage.None,
                targetAsset: string.Empty,
                reason: string.Empty,
                rollbackSucceeded: true,
                manifestPersistenceDeferred: manifestResult.IsDeferred,
                manifestPersistenceReason: manifestResult.Reason);
        }

        /// <summary>
        /// 標準へ戻したあとも、ラジオボタンが「標準」と数えない Material のパスです（ラジオと同じ区分）。
        /// 除外された資産は数えません。最初から対数の Material（<see cref="MaterialEntry.IsNativeRadial"/>）は
        /// 戻す先が無いので数えません。対数版の Shader、診断表示、解決できない Material が残れば返します。
        /// </summary>
        internal static List<string> RemainingRadialMaterialPaths(IEnumerable<MaterialEntry> entries)
        {
            var paths = new List<string>();
            if (entries == null)
            {
                return paths;
            }

            foreach (MaterialEntry entry in entries)
            {
                if (entry == null || entry.ShaderUsage == MaterialShaderUsageKind.Excluded || entry.IsNativeRadial)
                {
                    continue;
                }

                bool standard =
                    entry.ShaderUsage == MaterialShaderUsageKind.UrpStandard ||
                    entry.ShaderUsage == MaterialShaderUsageKind.BuiltInStandard ||
                    entry.ShaderUsage == MaterialShaderUsageKind.CustomStandard;
                if (!standard || entry.RadialState == RadialVersionState.ManualConflict)
                {
                    paths.Add(string.IsNullOrEmpty(entry.SourcePath) ? entry.ShaderName ?? "(unknown)" : entry.SourcePath);
                }
            }

            return paths;
        }

        private static RadialRenderingSwitchResult Failed(
            FailureStage stage,
            string reason,
            bool rollbackSucceeded)
        {
            return new RadialRenderingSwitchResult(
                succeeded: false,
                finalState: SafeScan(),
                failureStage: stage,
                targetAsset: string.Empty,
                reason: reason,
                rollbackSucceeded: rollbackSucceeded);
        }

        private static RadialRenderingSwitchResult UnexpectedFailure(Exception exception)
        {
            return new RadialRenderingSwitchResult(
                succeeded: false,
                finalState: SafeScan(),
                failureStage: FailureStage.PreValidation,
                targetAsset: string.Empty,
                reason: exception.Message,
                rollbackSucceeded: true);
        }

        private static State SafeScan()
        {
            try
            {
                using (OmniSwitchActivity.Measure("safeScan"))
                {
                    return Scan();
                }
            }
            catch (Exception scanException)
            {
                Debug.LogError("[RadialSwitch] State rescan failed: " + scanException);
                return default;
            }
        }

        private static bool TryRollbackUndoGroup(int undoGroup)
        {
            try
            {
                Undo.RevertAllDownToGroup(undoGroup);
                // Material適用は結果をファイルへ保存します。Undoをメモリだけに留めると、
                // 再起動後に失敗時の状態が復活するため、復元状態も保存します。
                AssetDatabase.SaveAssets();
                RadialGlobalRenderSystem.MarkDirty();
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogError("[RadialSwitch] Rollback failed: "+exception);
                return false;
            }
        }
    }
}
