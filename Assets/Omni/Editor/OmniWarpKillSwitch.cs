using ScaleSpace.Render;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// Radial ワープの一時停止スイッチ（Editor 側）です。
    /// <para>
    /// <b>マテリアルを一切差し替えずに</b>ワープだけを恒等へ落とします。シーンを変更しないので
    /// 保存も要らず、Play 中でも効き、失敗しても壊れません。「圧縮なしの見た目と見比べたい」
    /// という用途はこちらで足ります。生成シェーダー自体の不具合を切り分けたい場合だけ、
    /// Omni Manager の「元のマテリアル」でマテリアルごと戻してください。
    /// </para>
    /// <para>
    /// 実体は <see cref="RadialGlobalRenderSystem.WarpEnabled"/> で、false の間は
    /// 恒等パラメータ（<c>Mode = SCALESPACE_RADIAL_MODE_IDENTITY</c>）が通常どおり
    /// MPB・グローバル・ランタイムインスタンスの全経路へ配布されます。
    /// 「書かない」ではなく「恒等を書く」なのは、生成シェーダーの Properties 既定値が
    /// <c>Mode=2 / S=1 / R=10</c> であり、書き込みを止めるとその既定値でワープしてしまうためです。
    /// </para>
    /// <para>
    /// <see cref="Omni.Editor.Manager.RadialRenderingSwitch"/>（Omni Manager の
    /// 「Radialレンダリング」ラジオボタン）が Radial 側へ切り替えたときは、
    /// この一時停止を自動的に解除します。一時停止したまま「Radial にしたのに映らない」
    /// という混乱を避けるためです。
    /// </para>
    /// <para>
    /// <c>Omni.Manager</c> アセンブリ（<c>Omni.Editor.Manager</c> 名前空間）から参照されるため
    /// <c>public</c> です。<c>Omni.Manager.asmdef</c> はこのアセンブリ（<c>Omni.Editor</c>）を
    /// 参照しています（逆方向の参照は無いので循環にはなりません）。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    public static class OmniWarpKillSwitch
    {
        /// <summary>
        /// 永続化先は <see cref="SessionState"/> です。
        /// <para>
        /// <see cref="EditorPrefs"/> にすると Editor 再起動を跨いで一時停止が残り、
        /// 「Omni が動かない」と何日も溶かす典型的な事故になります。SessionState なら
        /// ドメインリロードは跨ぐが再起動でリセットされるので、この用途にちょうど合います。
        /// ProjectSettings 配下の ScriptableSingleton も、一時停止がコミットされうるので不可。
        /// </para>
        /// </summary>
        private const string SessionKey = "Omni.RadialWarpPaused";

        private const string MenuPath = "Tools/Omni/Radial ワープを一時停止";

        static OmniWarpKillSwitch()
        {
            Apply(IsPaused);

            // static は消えるが SessionState は残るので、境界を跨いだら押し直す。
            EditorApplication.playModeStateChanged += _ => Apply(IsPaused);
            SceneView.duringSceneGui += DrawPausedBanner;
        }

        /// <summary>ワープを一時停止しているかどうか。</summary>
        public static bool IsPaused
        {
            get => SessionState.GetBool(SessionKey, false);
            set
            {
                if (IsPaused == value) return;
                SessionState.SetBool(SessionKey, value);
                Apply(value);
            }
        }

        private static void Apply(bool paused)
        {
            RadialGlobalRenderSystem.WarpEnabled = !paused;

            // Edit モードは誰かが要求しないと再描画されないので、明示的に促す。
            SceneView.RepaintAll();
            EditorApplication.QueuePlayerLoopUpdate();
        }

        [MenuItem(MenuPath, priority = 50)]
        private static void ToggleFromMenu() => IsPaused = !IsPaused;

        [MenuItem(MenuPath, validate = true)]
        private static bool ToggleFromMenuValidate()
        {
            Menu.SetChecked(MenuPath, IsPaused);
            return true;
        }

        /// <summary>
        /// 一時停止中であることを Scene ビューに必ず出します。
        /// <para>
        /// これが無いと、キルスイッチ自体が次の「なぜか効かない」を生みます。
        /// 見えない状態を作らないための表示なので、消さないでください。
        /// </para>
        /// </summary>
        private static void DrawPausedBanner(SceneView sceneView)
        {
            if (!IsPaused) return;

            Handles.BeginGUI();
            try
            {
                var rect = new Rect(8f, 8f, 260f, 22f);
                Color prev = GUI.color;
                GUI.color = new Color(1f, 0.72f, 0.2f, 0.92f);
                GUI.Box(rect, GUIContent.none, EditorStyles.helpBox);
                GUI.color = prev;

                var style = new GUIStyle(EditorStyles.boldLabel)
                {
                    normal = { textColor = Color.black },
                    alignment = TextAnchor.MiddleCenter,
                };
                GUI.Label(rect, "Radial ワープ: 一時停止中", style);
            }
            finally
            {
                Handles.EndGUI();
            }
        }
    }
}
