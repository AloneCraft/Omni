using UnityEngine;

namespace Omni.Lighting
{
    /// <summary>
    /// 移動した表示RootにLight Probeベイク空間との明示的な対応が必要であることを保存します。
    /// TerminalSceneなど、表示座標と物理Lighting Dataの座標が異なるScene Rootで使用します。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(OmniLightProbeSpace))]
    public sealed class OmniLightProbeSpaceRequirement : MonoBehaviour
    {
        [SerializeField, HideInInspector] private Transform expectedBakedSpaceRoot;

        /// <summary>
        /// 契約上期待するベイク空間の原点です。nullはUnityワールド原点を表します。
        /// </summary>
        public Transform ExpectedBakedSpaceRoot => expectedBakedSpaceRoot;

        /// <summary>
        /// Editorの確認付き修復から、期待するベイク空間の原点を設定します。
        /// </summary>
        /// <param name="expectedRoot">
        /// Light Probeを焼いた有限空間のRootです。Unityワールド原点で焼いた場合はnullを渡します。
        /// </param>
        internal void Configure(Transform expectedRoot) =>
            expectedBakedSpaceRoot = expectedRoot;
    }
}
