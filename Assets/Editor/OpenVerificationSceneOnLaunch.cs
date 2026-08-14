#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;

/// <summary>
/// 球体ラベル歪み修正の目視確認用に、起動時にCameraCombinationVerificationシーンを
/// 自動で開く一時的なツールです。確認が済んだら削除してください。
/// </summary>
public static class OpenVerificationSceneOnLaunch
{
    private const string ScenePath =
        "Assets/Scenes/CameraCombinationVerification/CameraCombinationVerification.unity";

    [MenuItem("Tools/Open Verification Scene")]
    public static void Open()
    {
        EditorSceneManager.OpenScene(ScenePath);
    }
}
#endif
