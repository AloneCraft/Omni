using System;
using System.Collections.Generic;
using System.Text;
using Omni.Converter;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Omni.Editor.Build
{
    /// <summary>
    /// Player Buildの前に、対数（Radial）版の標準URP Shaderが利用者の環境に揃っていることを保証します。
    /// 標準URP Shaderの対数版は同梱せず、対数への切替の準備の段で<c>Assets/Radial</c>（追跡しない）へ生成するため、
    /// 新しく取得したプロジェクトやCIの作業ツリーでは、ビルドの前に生成が要ります。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 入口は2つあります。通常のビルド（Build Settings／Build And Run）は、<see cref="BuildPlayerWindow"/>のハンドラが
    /// 自動で<see cref="Prepare"/>を呼びます。CIやデモのビルダーが<c>BuildPipeline.BuildPlayer</c>を直接呼ぶときは、
    /// その前に<see cref="Prepare"/>を呼びます。
    /// </para>
    /// <para>
    /// <see cref="Prepare"/>を通らずに足りない状態でビルドを始めると、<see cref="OmniRadialBuildPreparationGuard"/>が
    /// 理由を示してビルドを止めます（Fail Closed）。ビルドの最中には生成しません。
    /// </para>
    /// <para>
    /// 対数が要るかは、次のどれかで判断します。Managerが対数を記録している／ビルドするSceneがRadialCameraを持つ／
    /// ビルドするSceneが<c>Assets/Radial</c>の生成物を参照している。どれでもなければ何もしません。
    /// </para>
    /// </remarks>
    public static class OmniRadialBuildPreparation
    {
        private const string RadialCameraScriptName = "RadialCamera.cs";

        private static readonly HashSet<string> s_PreparedScenes = new(StringComparer.OrdinalIgnoreCase);
        private static Func<bool> s_RadialModeProbe;

        /// <summary>
        /// 対数の描画方式が記録されているかを返す関数を登録します（Omni.Managerが登録します。Omni.EditorはManagerを参照しないため）。
        /// </summary>
        public static void RegisterRadialModeProbe(Func<bool> probe)
        {
            s_RadialModeProbe = probe;
        }

        /// <summary>
        /// 指定したSceneのビルドに対数が要るかを返します。<paramref name="scenePaths"/>がnullまたは空なら、
        /// Build Settingsで有効なSceneを使います。
        /// </summary>
        public static bool RequiresRadial(IReadOnlyList<string> scenePaths, out string why)
        {
            if (s_RadialModeProbe != null && s_RadialModeProbe())
            {
                why = "Omni Managerが対数レンダリングを記録しています";
                return true;
            }

            foreach (string scenePath in ResolveScenes(scenePaths))
            {
                string[] dependencies = AssetDatabase.GetDependencies(scenePath, true);
                for (int index = 0; index < dependencies.Length; index++)
                {
                    string dependency = dependencies[index];
                    if (dependency.StartsWith(OmniGeneratedAssetPaths.UserShaderRoot + "/", StringComparison.Ordinal))
                    {
                        why = $"{scenePath} が生成した対数Shaderを参照しています: {dependency}";
                        return true;
                    }

                    if (dependency.EndsWith("/" + RadialCameraScriptName, StringComparison.Ordinal))
                    {
                        why = $"{scenePath} がRadialCameraを使っています";
                        return true;
                    }
                }
            }

            why = string.Empty;
            return false;
        }

        /// <summary>
        /// 対数が要るビルドの前に、足りない対数版を生成し、読み込み済みのSSAO featureのshader cacheを共有resourceへ揃えます。
        /// 生成できない、または生成後も揃わないときは<see cref="BuildFailedException"/>を投げます（ビルドを始めてはいけません）。
        /// 対数が要らなければ何もしません。
        /// </summary>
        /// <param name="scenePaths">ビルドするScene。nullまたは空ならBuild Settingsで有効なSceneです。</param>
        public static void Prepare(IReadOnlyList<string> scenePaths = null)
        {
            List<string> scenes = ResolveScenes(scenePaths);
            foreach (string scene in scenes)
            {
                s_PreparedScenes.Add(scene);
            }

            if (!RequiresRadial(scenes, out string why))
            {
                return;
            }

            OmniSsaoResourceAdapter.SynchronizeLoadedFeatures();
            if (TryVerify(out _))
            {
                return;
            }

            Debug.Log($"[Omni][Build Preparation] 対数版の標準URP Shaderを生成します（理由: {why}）。");
            var failures = new List<string>();
            foreach (string source in EnumerateSources())
            {
                if (OmniStandardUrpSources.EnsureGenerated(
                        source.Substring(OmniStandardUrpSources.UrpPrefix.Length), out string reason) == null)
                {
                    failures.Add($"{source}: {reason}");
                }
            }

            AssetDatabase.SaveAssets();
            string verifyReason = string.Empty;
            if (failures.Count == 0 && TryVerify(out verifyReason))
            {
                Debug.Log("[Omni][Build Preparation] 対数版の標準URP Shaderが揃いました。");
                return;
            }

            var message = new StringBuilder("対数版の標準URP Shaderを用意できないため、Player Buildを中止しました。");
            foreach (string failure in failures)
            {
                message.Append("\n  ・").Append(failure);
            }

            if (failures.Count == 0)
            {
                message.Append('\n').Append(verifyReason);
            }

            throw new BuildFailedException(message.ToString());
        }

        /// <summary>生成物が揃っていて、生成を伴わずにビルドを始められるかを返します（生成はしません）。</summary>
        internal static bool TryVerify(out string reason, IEnumerable<string> sources = null)
        {
            var missing = new List<string>();
            foreach (string source in sources ?? EnumerateSources())
            {
                string output = RadialMaterialConverter.GetOmniOutputPath(source);
                Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(output);
                if (shader == null)
                {
                    missing.Add(output + "（無い）");
                }
                else if (ShaderUtil.ShaderHasError(shader))
                {
                    missing.Add(output + "（Shaderにエラー）");
                }
            }

            if (missing.Count == 0)
            {
                reason = string.Empty;
                return true;
            }

            var message = new StringBuilder("対数版の標準URP Shaderが揃っていません:");
            foreach (string item in missing)
            {
                message.Append("\n  ・").Append(item);
            }

            reason = message.ToString();
            return false;
        }

        /// <summary>Guardが検査するSceneです。Build Settingsで有効なSceneと、<see cref="Prepare"/>が受けたSceneの和集合です。</summary>
        internal static List<string> ScenesForGuard()
        {
            var scenes = new List<string>(s_PreparedScenes);
            foreach (string scene in ResolveScenes(null))
            {
                if (!scenes.Contains(scene))
                {
                    scenes.Add(scene);
                }
            }

            return scenes;
        }

        private static IEnumerable<string> EnumerateSources()
        {
            foreach (string source in OmniStandardUrpSources.ModuleSources)
            {
                yield return source;
            }

            yield return OmniStandardUrpSources.DecalGraph;
        }

        private static List<string> ResolveScenes(IReadOnlyList<string> scenePaths)
        {
            var scenes = new List<string>();
            if (scenePaths != null && scenePaths.Count > 0)
            {
                for (int index = 0; index < scenePaths.Count; index++)
                {
                    if (!string.IsNullOrEmpty(scenePaths[index]) && !scenes.Contains(scenePaths[index]))
                    {
                        scenes.Add(scenePaths[index]);
                    }
                }

                return scenes;
            }

            foreach (EditorBuildSettingsScene scene in EditorBuildSettings.scenes)
            {
                if (scene.enabled && !string.IsNullOrEmpty(scene.path))
                {
                    scenes.Add(scene.path);
                }
            }

            return scenes;
        }

        [InitializeOnLoadMethod]
        private static void RegisterBuildPlayerHandler()
        {
            try
            {
                BuildPlayerWindow.RegisterBuildPlayerHandler(options =>
                {
                    try
                    {
                        Prepare(options.scenes);
                    }
                    catch (BuildFailedException exception)
                    {
                        Debug.LogError("[Omni][Build Preparation] " + exception.Message);
                        return;
                    }

                    BuildPlayerWindow.DefaultBuildMethods.BuildPlayer(options);
                });
            }
            catch (Exception exception)
            {
                Debug.LogWarning(
                    "[Omni][Build Preparation] BuildPlayerWindowのハンドラを登録できません。ビルドの前に " +
                    "OmniRadialBuildPreparation.Prepare() を呼んでください: " + exception.Message);
            }
        }
    }

    /// <summary>
    /// 対数が要るビルドで、対数版の標準URP Shaderが揃っていなければビルドを止めます（Fail Closed）。
    /// 生成はしません。<see cref="OmniRadialBuildPreparation.Prepare"/>を先に呼びます。
    /// </summary>
    internal sealed class OmniRadialBuildPreparationGuard : IPreprocessBuildWithReport
    {
        // 費用の大きい検査（Shader variantの集計など）より前に止める。
        public int callbackOrder => -10000;

        public void OnPreprocessBuild(BuildReport report)
        {
            List<string> scenes = OmniRadialBuildPreparation.ScenesForGuard();
            if (!OmniRadialBuildPreparation.RequiresRadial(scenes, out string why))
            {
                return;
            }

            if (!OmniRadialBuildPreparation.TryVerify(out string reason))
            {
                throw new BuildFailedException(
                    "対数版の標準URP Shaderが揃っていないため、Player Buildを中止しました（理由: " + why + "）。\n" +
                    reason + "\nビルドの前に OmniRadialBuildPreparation.Prepare() を呼ぶか、" +
                    "Build SettingsからBuildしてください。");
            }
        }
    }
}
