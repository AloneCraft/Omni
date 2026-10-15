using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Editor.Manager;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.TestTools;

namespace Omni.Editor.Tests
{
    /// <summary>
    /// 標準URP Shaderの比較Module Sceneの撮影が、Scene BRGが引き受けた列（Baked／Complex／Simple Lit、Lit、Unlit）を
    /// 取りこぼさない契約を固定します。
    /// <para>
    /// Scene BRGのdraw commandは、Shaderのコンパイルが保留中の間（Domain Reloadや取り込みの直後など）、Editorが更新するまで描かれません。
    /// <c>ShaderUtil.allowAsyncCompilation = false</c>は通常のRendererにしか効かず、同じEditorの更新の中で何度描いても変わらないため、
    /// 更新を進めない撮影では、BRGが引き受けたOmni列だけが0画素になります（Radialの不具合ではない。2026-10-09、
    /// <c>build-standard-urp-verification</c>の<c>radialOmniMissing</c>）。
    /// </para>
    /// </summary>
    public sealed class OmniStandardUrpVerificationCaptureTests
    {
        // Scene BRGがOmni列（Radial版のComplex Lit）を引き受けるModule。
        private const string BrgOwnedModuleScene =
            OmniStandardUrpShaderVerificationBuilder.ModuleSceneRoot + "/02_ComplexLit.unity";

        // 取り込むと、そのShaderのコンパイルが保留になる。Packageの資産なので、どのprojectにもある。
        private const string UrpUnlitShader =
            "Packages/com.unity.render-pipelines.universal/Shaders/Unlit.shader";

        // 変換保証表が1列に求める前景の画素数（OmniStandardUrpShaderVerificationBuilder.GuaranteeMinimumColumnPixels）。
        private const int MinimumColumnPixels = 200;

        [UnityTest]
        public IEnumerator CaptureModuleSceneRoutine_WhileAShaderCompilePends_ShowsTheSceneBrgOwnedColumn()
        {
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            // 撮影の空撮り（画面へ描く2回）は、Game Viewの大きさがCameraの出力先と合わないと
            // 「BlitFinalToBackBuffer ... attachment 1 do not match RenderPass specifications」をErrorで出す。
            // 撮影の画素はRenderTextureへ描いた結果なので、この環境依存のログは判定に使わない。
            bool ignoreFailingMessages = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                EditorSceneManager.OpenScene(BrgOwnedModuleScene, OpenSceneMode.Single);
                // 開いた直後の保留（Radial版の用意、Scene BRGの作り直し）をEditorの更新で消化させてから、保留を作る。
                yield return null;
                yield return null;

                AssetDatabase.ImportAsset(UrpUnlitShader, ImportAssetOptions.ForceUpdate);
                Assert.That(ShaderUtil.anythingCompiling, Is.True,
                    "前提: Shaderの取り込みの直後は、コンパイルが保留になっている。");

                string result = null;
                yield return Drive(OmniStandardUrpShaderVerificationBuilder.CaptureModuleSceneRoutine(
                    BrgOwnedModuleScene, text => result = text));

                Assert.That(result, Is.Not.Null);
                // 対照: BRGを通らないURP列とRadial恒等の列は、保留中でも描かれる。
                Assert.That(Count(result, "urp="), Is.GreaterThanOrEqualTo(MinimumColumnPixels), result);
                Assert.That(Count(result, "identity="), Is.GreaterThanOrEqualTo(MinimumColumnPixels), result);
                // 検証対象: Scene BRGが引き受けるOmni列（Radial有効と標準の両方）。
                Assert.That(Count(result, " log="), Is.GreaterThanOrEqualTo(MinimumColumnPixels), result);
                Assert.That(Count(result, "standardLog="), Is.GreaterThanOrEqualTo(MinimumColumnPixels), result);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = ignoreFailingMessages;
                if (setup != null && setup.Length > 0)
                {
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                }
                else
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
            }
        }

        // 同じ大きさの3つのTerrain（Source／Identity／Omni）の列は、Game Viewの縦横比に関わらず、ほぼ同じ画素数になる。
        // 列の境界を撮影の前のCameraの縦横比（Game View）で投影すると、Game Viewが4:3のとき端の列が食い込まれて
        // 3898/5398/3898になり、変換保証表の採点が落ちた（2026-10-09）。
        private const string TerrainModuleScene =
            OmniStandardUrpShaderVerificationBuilder.ModuleSceneRoot + "/13_TerrainLit.unity";

        [UnityTest]
        public IEnumerator CaptureModuleSceneRoutine_ThreeEqualTerrains_HaveEqualColumnPixels()
        {
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            bool ignoreFailingMessages = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                EditorSceneManager.OpenScene(TerrainModuleScene, OpenSceneMode.Single);
                yield return null;
                yield return null;

                string result = null;
                yield return Drive(OmniStandardUrpShaderVerificationBuilder.CaptureModuleSceneRoutine(
                    TerrainModuleScene, text => result = text));

                Assert.That(result, Is.Not.Null);
                foreach (string prefix in new[] { string.Empty, "standard" })
                {
                    int urp = Count(result, prefix + (prefix.Length == 0 ? "urp=" : "Urp="));
                    int identity = Count(result, prefix + (prefix.Length == 0 ? "identity=" : "Identity="));
                    int log = Count(result, prefix + (prefix.Length == 0 ? " log=" : "Log="));
                    Assert.That(urp, Is.GreaterThanOrEqualTo(MinimumColumnPixels), result);
                    Assert.That(identity / (float)urp, Is.InRange(0.95f, 1.05f), "列の画素数が食い違う: " + result);
                    Assert.That(log / (float)urp, Is.InRange(0.95f, 1.05f), "列の画素数が食い違う: " + result);
                }
            }
            finally
            {
                LogAssert.ignoreFailingMessages = ignoreFailingMessages;
                if (setup != null && setup.Length > 0)
                {
                    EditorSceneManager.RestoreSceneManagerSetup(setup);
                }
                else
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
            }
        }

        private static int Count(string result, string key)
        {
            Match match = Regex.Match(result, Regex.Escape(key) + @"(\d+)");
            Assert.That(match.Success, Is.True, key + " is missing from: " + result);
            return int.Parse(match.Groups[1].Value);
        }

        /// <summary>入れ子のルーチンを、Editorの更新ごとに1段ずつテストランナーへ返す。</summary>
        private static IEnumerator Drive(IEnumerator routine)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(routine);
            while (stack.Count > 0)
            {
                IEnumerator current = stack.Peek();
                if (!current.MoveNext())
                {
                    stack.Pop();
                    continue;
                }

                if (current.Current is IEnumerator nested)
                {
                    stack.Push(nested);
                    continue;
                }

                yield return current.Current;
            }
        }
    }
}
