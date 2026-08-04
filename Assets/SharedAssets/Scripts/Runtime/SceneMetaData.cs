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

        //Disable objects that shouldn't be used in a multi scene setup
        foreach (var go in Scene.GetRootGameObjects())
        {
            if (go != gameObject && go != PlayerRig && !(go == Root && StartActive))
            {
                go.SetActive(false);
            }
        }

        //Register scene
        SceneTransitionManager.RegisterScene(Scene.name, this);
    }
}