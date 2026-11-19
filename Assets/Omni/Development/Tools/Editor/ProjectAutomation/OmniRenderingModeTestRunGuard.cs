using Omni.Editor.Manager;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

/// <summary>
/// テスト実行中は、対数モードの自動付与（<see cref="OmniRenderingModeSettings"/>）と
/// 孤立生成物の自動回収を止めます。
/// テストはSceneを開いて標準の状態を確かめるため、利用者が選んだ対数モードで
/// RadialCameraが付くと結果が変わります。実行中のDomain Reloadで止めた状態が消えないよう、
/// SessionStateにも残します。テスト後のScene復元はsceneOpenedを通らないため、
/// 終了後しばらくしてからロード済みSceneへ反映し直します。
/// </summary>
[InitializeOnLoad]
internal static class OmniRenderingModeTestRunGuard
{
    private const string ActiveKey = "Omni.RenderingModeTestRunGuard.Active";
    private const int ReapplyDelayUpdates = 30;
    private static bool s_Suspended;
    private static int s_ReapplyCountdown;

    static OmniRenderingModeTestRunGuard()
    {
        if (SessionState.GetBool(ActiveKey, false))
        {
            Suspend();
        }

        ScriptableObject.CreateInstance<TestRunnerApi>().RegisterCallbacks(new Callbacks());
    }

    private static void Suspend()
    {
        if (s_Suspended)
        {
            return;
        }

        s_Suspended = true;
        OmniRenderingModeSettings.Suspend();
        RadialOrphanGeneratedAssetSweeper.SetTestRunActive(true);
    }

    private static void Resume()
    {
        SessionState.EraseBool(ActiveKey);
        if (!s_Suspended)
        {
            return;
        }

        s_Suspended = false;
        OmniRenderingModeSettings.Resume();
        RadialOrphanGeneratedAssetSweeper.SetTestRunActive(false);
        s_ReapplyCountdown = ReapplyDelayUpdates;
        EditorApplication.update -= ReapplyAfterSceneRestore;
        EditorApplication.update += ReapplyAfterSceneRestore;
    }

    private static void ReapplyAfterSceneRestore()
    {
        if (EditorApplication.isUpdating || EditorApplication.isCompiling || --s_ReapplyCountdown > 0)
        {
            return;
        }

        EditorApplication.update -= ReapplyAfterSceneRestore;
        OmniRenderingModeAutoApply.ApplyToLoadedScenes();
    }

    private sealed class Callbacks : ICallbacks
    {
        public void RunStarted(ITestAdaptor testsToRun)
        {
            SessionState.SetBool(ActiveKey, true);
            Suspend();
        }

        public void RunFinished(ITestResultAdaptor result)
        {
            Resume();
        }

        public void TestStarted(ITestAdaptor test)
        {
        }

        public void TestFinished(ITestResultAdaptor result)
        {
        }
    }
}
