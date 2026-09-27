using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Functions の単一検証 Scene 内で、既存の全体 warp と診断 global だけを一時操作します。
    /// 描画 callback や更新 loop を登録せず、終了イベントと再描画は EditorWindow が担当します。
    /// </summary>
    internal sealed class FunctionsShaderComparisonSession : IDisposable
    {
        internal const RenderingRegressionFeature SupportedFeatures =
            RenderingRegressionFeature.Geometry |
            RenderingRegressionFeature.DepthWrite |
            RenderingRegressionFeature.DecalProjector |
            RenderingRegressionFeature.MotionVectors |
            RenderingRegressionFeature.VfxMotionVectors;

        // 同値を書いた別ツールの所有権までは観測できないため、他の自動検証との併用は不可です。
        private static FunctionsShaderComparisonSession owner;
        private readonly IState state;
        private readonly bool originalWarp;
        private readonly int originalEnabled;
        private readonly int originalMask;
        private bool expectedWarp;
        private int expectedEnabled;
        private int expectedMask;
        private bool disposed;
        private bool restoring;
        private bool warpRestoreCompleted;
        private bool diagnosticRestoreCompleted;

        /// <summary>描画 API を実行せずに所有と復元をテストするための内部境界です。</summary>
        internal interface IState
        {
            bool Warp { get; set; }
            int DiagnosticEnabled { get; set; }
            int DiagnosticMask { get; set; }
            void ValidateContext();
        }

        /// <summary>現在の単一 Functions Scene を検証し、開始値を変更せず保持します。</summary>
        internal FunctionsShaderComparisonSession() : this(new EditorState()) { }

        internal FunctionsShaderComparisonSession(IState state)
        {
            if (owner != null || FunctionsSingleShaderComparisonSession.HasActiveSession)
                throw new InvalidOperationException("別の Functions 比較が実行中です。先に終了してください。");
            this.state = state ?? throw new ArgumentNullException(nameof(state));
            state.ValidateContext();
            if (state.DiagnosticEnabled != 0)
                throw new InvalidOperationException("既存の描画診断が有効です。他の診断を終了してください。");
            originalWarp = expectedWarp = state.Warp;
            originalEnabled = expectedEnabled = state.DiagnosticEnabled;
            originalMask = expectedMask = state.DiagnosticMask;
            owner = this;
        }

        internal static bool HasActiveSession => owner != null;
        internal bool IsActive => !disposed && ReferenceEquals(owner, this);
        internal bool LogarithmicEnabled => expectedWarp;
        internal RenderingRegressionFeature EnabledFeatures => expectedEnabled == 0
            ? RenderingRegressionFeature.All : (RenderingRegressionFeature)expectedMask;

        /// <summary>全 Camera 共通の既存 warp スイッチだけを変えます。材質は変更しません。</summary>
        internal void SetLogarithmic(bool enabled)
        {
            ValidateForMutation();
            bool previous = expectedWarp;
            expectedWarp = enabled;
            try { state.Warp = enabled; }
            catch
            {
                if (state.Warp == previous) expectedWarp = previous;
                throw;
            }
            VerifyOwnedValues();
        }

        /// <summary>実接続済みの単一機能だけを切り替え、未実装 bit を勝手に無効化しません。</summary>
        internal void SetFeature(RenderingRegressionFeature feature, bool enabled)
        {
            int bit = (int)feature;
            if (bit <= 0 || (bit & (bit - 1)) != 0 || (SupportedFeatures & feature) != feature)
                throw new ArgumentOutOfRangeException(nameof(feature), feature,
                    "この診断では未対応の機能、または複数機能が指定されています。");
            ValidateForMutation();
            int previousMask = expectedMask;
            int mask = (int)EnabledFeatures;
            mask = enabled ? mask | bit : mask & ~bit;
            expectedMask = mask;
            try { state.DiagnosticMask = mask; }
            catch
            {
                if (state.DiagnosticMask == previousMask) expectedMask = previousMask;
                throw;
            }
            int previousEnabled = expectedEnabled;
            expectedEnabled = 1;
            try { state.DiagnosticEnabled = 1; }
            catch
            {
                if (state.DiagnosticEnabled == previousEnabled) expectedEnabled = previousEnabled;
                throw;
            }
            VerifyOwnedValues();
        }

        /// <summary>
        /// 所有値と一致するものだけ開始値へ戻します。外部変更された組を上書きせず、競合は通知します。
        /// Scene が変わった後も global 復元は必要なので、終了時には Scene 条件を要求しません。
        /// </summary>
        public void Dispose()
        {
            if (disposed) return;
            restoring = true;
            var issues = new List<string>();
            if (!warpRestoreCompleted)
            {
                try
                {
                    if (state.Warp != expectedWarp)
                    {
                        warpRestoreCompleted = true;
                        issues.Add("全体設定は外部で変更されたため上書きしませんでした。");
                    }
                    else
                    {
                        state.Warp = originalWarp;
                        expectedWarp = originalWarp;
                        if (state.Warp != originalWarp)
                            throw new InvalidOperationException("全体設定の書込み結果が一致しません。");
                        warpRestoreCompleted = true;
                    }
                }
                catch (Exception exception)
                {
                    // setter が反映後に失敗した場合も、確認できた開始値だけを復元済みとして扱います。
                    try
                    {
                        if (state.Warp == originalWarp)
                        {
                            expectedWarp = originalWarp;
                            warpRestoreCompleted = true;
                        }
                    }
                    catch { /* 読み戻せない場合は所有を保持し、復元成功にはしません。 */ }
                    issues.Add("全体設定の復元に失敗: " + exception.Message);
                }
            }
            if (!diagnosticRestoreCompleted)
            {
                try
                {
                    // enabled と mask は一組です。部分復元後も更新した期待値との一致が必要です。
                    if (state.DiagnosticEnabled != expectedEnabled || state.DiagnosticMask != expectedMask)
                    {
                        diagnosticRestoreCompleted = true;
                        issues.Add("診断設定は外部で変更されたため上書きしませんでした。");
                    }
                    else
                    {
                        state.DiagnosticEnabled = originalEnabled;
                        expectedEnabled = originalEnabled;
                        state.DiagnosticMask = originalMask;
                        expectedMask = originalMask;
                        if (state.DiagnosticEnabled != originalEnabled || state.DiagnosticMask != originalMask)
                            throw new InvalidOperationException("診断設定の書込み結果が一致しません。");
                        diagnosticRestoreCompleted = true;
                    }
                }
                catch (Exception exception)
                {
                    try
                    {
                        if (state.DiagnosticEnabled == originalEnabled) expectedEnabled = originalEnabled;
                        if (state.DiagnosticMask == originalMask) expectedMask = originalMask;
                        diagnosticRestoreCompleted = state.DiagnosticEnabled == originalEnabled &&
                            state.DiagnosticMask == originalMask;
                    }
                    catch { /* 読み戻せない部分の期待値は更新しません。 */ }
                    issues.Add("診断設定の復元に失敗: " + exception.Message);
                }
            }
            if (warpRestoreCompleted && diagnosticRestoreCompleted)
            {
                disposed = true;
                if (ReferenceEquals(owner, this)) owner = null;
            }
            if (issues.Count != 0) throw new InvalidOperationException(string.Join("\n", issues));
        }

        /// <summary>明示的なUI読み直しでも、現在値と開始Sceneを検証します。値は書きません。</summary>
        internal void ValidateCurrentState()
        {
            if (!IsActive) throw new ObjectDisposedException(nameof(FunctionsShaderComparisonSession));
            if (restoring) throw new InvalidOperationException("設定の復元が未完了です。比較を終了して復元結果を確認してください。");
            state.ValidateContext();
            VerifyOwnedValues();
        }

        private void ValidateForMutation() => ValidateCurrentState();

        private void VerifyOwnedValues()
        {
            if (state.Warp != expectedWarp || state.DiagnosticEnabled != expectedEnabled ||
                state.DiagnosticMask != expectedMask)
                throw new InvalidOperationException(
                    "描画設定が別の操作で変更されました。比較を終了し、他の診断との競合を確認してください。");
        }

        internal static bool IsFunctionsScenePath(string path) =>
            !string.IsNullOrEmpty(path) &&
            path.StartsWith("Assets/Omni/Verification/Functions/", StringComparison.Ordinal) &&
            path.EndsWith(".unity", StringComparison.Ordinal) &&
            !path.Contains("/../") && !path.Contains("/./");

        // この controller は ExecuteAlways ではないため、通常 EditMode の存在だけで所有者と判定しません。
        internal static bool IsActiveEditModeController(bool activeAndEnabled, bool runsInEditMode) =>
            activeAndEnabled && runsInEditMode;

        private sealed class EditorState : IState
        {
            private static readonly int EnabledId = Shader.PropertyToID("_OmniRadialDiagnosticEnabled");
            private static readonly int MaskId = Shader.PropertyToID("_OmniRadialDiagnosticMask");
            private readonly Scene scene = SceneManager.GetActiveScene();

            public bool Warp { get => RadialGlobalRenderSystem.WarpEnabled; set => RadialGlobalRenderSystem.WarpEnabled = value; }
            public int DiagnosticEnabled { get => Shader.GetGlobalInteger(EnabledId); set => Shader.SetGlobalInteger(EnabledId, value); }
            public int DiagnosticMask { get => Shader.GetGlobalInteger(MaskId); set => Shader.SetGlobalInteger(MaskId, value); }

            public void ValidateContext()
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isPlaying ||
                    EditorApplication.isCompiling || EditorApplication.isUpdating)
                    throw new InvalidOperationException("比較には安定した Edit Mode が必要です。");
                if (PrefabStageUtility.GetCurrentPrefabStage() != null ||
                    StageUtility.GetCurrentStageHandle() != StageUtility.GetMainStageHandle())
                    throw new InvalidOperationException("Prefab / Preview Stage では比較できません。");
                Scene current = SceneManager.GetActiveScene();
                if (SceneManager.sceneCount != 1 || !current.IsValid() || !current.isLoaded ||
                    !IsFunctionsScenePath(current.path) || current.handle != scene.handle || current.path != scene.path)
                    throw new InvalidOperationException("開始時と同じ Functions 検証 Scene だけを開いてください。");
                foreach (RenderingRegressionRuntimeController controller in
                    UnityEngine.Object.FindObjectsByType<RenderingRegressionRuntimeController>(FindObjectsInactive.Include))
                {
                    if (controller != null && IsActiveEditModeController(
                            controller.isActiveAndEnabled, controller.runInEditMode))
                        throw new InvalidOperationException("別の Rendering Regression controller が有効です。");
                }
            }
        }
    }
}
