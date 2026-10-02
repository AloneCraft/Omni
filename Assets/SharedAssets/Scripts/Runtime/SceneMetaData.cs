using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

/// <summary>
/// This script has metadata needed for multi scene rendering and teleporting
/// It also registers the scene in the scene transition manager
/// </summary>
public class SceneMetaData : MonoBehaviour
{
    //TODO: Rewrite to use properties with correct getters and setters? Not sure if this is possible while exposing them in the editor. Maybe we need a custom editor.
    public Light mainLight = null;
    public Material skybox = null;
    public Cubemap reflection = null;
    [Tooltip("This is used if the scene loaded needs the player to be locked in place")]
    public Transform CameraLockTransform = null;
    public Transform WorldUpTransform = null;
    //public float FieldOfView = ;
    public Transform SpawnTransform;
    public PlayableDirector FlythroughDirector;
    public PlayableDirector SequenceDirector;
    public GameObject Root;
    [Tooltip("プレイヤーの操作リグ（カメラ・PlayerInput等一式）のトップレベルオブジェクト。" +
        "Rootとは別に常に除外対象とします。Rootはシーン遷移中にSceneTransitionManagerが " +
        "SetActive(true/false) で動的に表示切替するため（画面越しに他シーンを見せる演出等）、" +
        "そこにプレイヤー自身を含めると遷移のたびにプレイヤーごと消えてしまいます。" +
        "設定不要なシーン（隣接シーンとして加算ロードされるだけの場合等）は空のままにします。")]
    public GameObject PlayerRig;
    public Scene Scene;
    public GameObject TerminalLoader; //TODO: Rename and make private with setter
    public bool FogEnabled;
    public bool PostProcessingEnabled;
    public bool StartActive;
    public int RendererIndex = 0;

    // Start ではなく Awake で行う必要があります。Unity はロードされたシーンの全オブジェクトに
    // ついて Awake を一括実行してから OnEnable を一括実行するため、SetActive(false) が Start
    // まで遅れると、無効化対象（Cameras配下のFPS_Controller等）の OnEnable が先に走ってしまいます。
    // 加算ロードされた隣接シーン側の PlayerInput がこの間だけ有効化され、Terminal 側の
    // キーボード入力とデバイスペアリングを奪い合う不具合の原因になっていました。
    void Awake()
    {
        if(SceneTransitionManager.IsAvailable())
        {
            SetUp();
        }
    }

    private void SetUp()
    {
        Scene = gameObject.scene;
        GameObject playerRig = PlayerRig != null ? PlayerRig : FindStartPlayerRig();

        //Disable objects that shouldn't be used in a multi scene setup
        foreach (var go in Scene.GetRootGameObjects())
        {
            if (go != gameObject && go != playerRig && !(go == Root && StartActive))
            {
                go.SetActive(false);
            }
        }

        //Register scene
        SceneTransitionManager.RegisterScene(Scene.name, this);
    }

    /// <summary>
    /// PlayerRig が未設定の開始シーン（StartActive）で、MainCamera を含むトップレベルオブジェクトを返します。
    /// 元のサンプルのシーンには PlayerRig 欄が無いため、上書き・再導入したシーンでは空のままになり、
    /// プレイヤー（FPS_Controller）ごとカメラが無効化されて「No cameras rendering」になっていました。
    /// 加算ロードされる隣接シーンでは探しません（そちらの PlayerInput は無効化する必要があるため）。
    /// </summary>
    private GameObject FindStartPlayerRig()
    {
        if (!StartActive)
        {
            return null;
        }

        foreach (var go in Scene.GetRootGameObjects())
        {
            if (go == gameObject || go == Root)
            {
                continue;
            }

            foreach (var camera in go.GetComponentsInChildren<Camera>(true))
            {
                if (camera.CompareTag("MainCamera"))
                {
                    return go;
                }
            }
        }

        return null;
    }
}