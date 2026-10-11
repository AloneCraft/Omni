using Omni.Localization;

namespace Omni.BatchRendering
{
    /// <summary>
    /// URP の Forward の Renderer で描いているとき、Scene BRG（一括描画）を止めて通常の描画へ戻している理由を、利用者へ知らせる文言です。
    /// デモの HUD と Omni Manager が使います。
    /// </summary>
    /// <remarks>
    /// 理由は Omni 固有ではなく、標準の URP の制限です（検証 Scene <c>Functions/Lighting/ForwardLightingPaths.unity</c> で、
    /// Omni を通さない素の BatchRendererGroup でも同じ結果になることを確かめてあります）。
    /// Forward は点光源・スポットライトとその影を物体ごとのライト一覧で渡しますが、BRG の物体にはその一覧が無いため、
    /// Forward では BRG の物体にメインライトしか当たりません。Forward+ は一覧を使わないので影響を受けません。
    /// </remarks>
    public static class OmniForwardLightingNotice
    {
        // 画面に出す英語は ASCII だけにします（デモの文言表と同じ規則。WebGPU は英語のみ）。
        public const string English =
            "Renderer note: this camera uses URP Forward. In Forward, Unity cannot give point/spot lights and their shadows " +
            "to batched (BRG) objects, so Omni draws the normal way instead. Reflection and light probe picking can differ " +
            "from standard. Use Forward+ for the batched path.";

        public const string Japanese =
            "描画の注記: このカメラは URP の Forward を使っています。Forward では、Unity が点光源・スポットライトとその影を" +
            "一括描画（BRG）の物体へ渡せないため、Omni は通常の描画に切り替えています。" +
            "反射や Light Probe の選び方は標準とずれることがあります。一括描画を使うには Forward+ にしてください。";

        /// <summary>Scene BRG が URP Forward の Camera のために止まっている間 true です。</summary>
        public static bool IsActive => RadialSceneBatchRendererService.IsForwardRenderingBlocked;

        /// <summary>指定した言語の説明文です。</summary>
        public static string Text(bool japanese)
        {
            return japanese ? Japanese : English;
        }

        /// <summary>Omni の表示言語（Editor は Editor の言語、Player は OS の言語、Web は英語）の説明文です。</summary>
        public static string Text()
        {
            return Text(OmniL10n.IsJapaneseEnvironment());
        }
    }
}
