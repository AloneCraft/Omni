using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// absolute-world GPU schema を保持した既存の生成マテリアルだけを、正規の元マテリアルから
    /// 再生成する一回限りの Editor 移行器です。
    /// <para>
    /// このクラスは移行完了後に対応テストとともに削除します。通常の材質生成経路へ旧schemaの
    /// 互換性を残すためのものではありません。
    /// </para>
    /// </summary>
    public static class RadialMaterialSchemaMigration
    {
        internal const int ExpectedCandidateCount = 369;
        internal const int ExpectedPackageCandidateCount = 2;
        internal const string CameraCombinationVerificationScenePath =
            "Assets/Scenes/CameraCombinationVerification/CameraCombinationVerification.unity";

        private const string GeneratedRoot = "Assets/Omni/Generated";
        private const string GeneratedPackagesRoot = GeneratedRoot + "/Packages/";

        // Unity は shader 差し替え後も未知の保存済み property を保持するため、今回だけ
        // m_SavedProperties を調べる。移行完了後はこの一覧と検査器を削除する。
        private static readonly HashSet<string> RetiredPropertyNames =
            new HashSet<string>(StringComparer.Ordinal)
            {
                "_RadialGlobal_CameraPos",
                "_RadialGlobal_CameraPosLo",
                "_RadialGlobal_PrevCameraPos",
                "_RadialGlobal_ObjectRelativeHi",
                "_RadialGlobal_ObjectRelativeLo",
                "_RadialGlobal_UseObjectRelative",
                "_RadialGlobal_RigidAnchorWS",
                "_RadialGlobal_RigidAnchorLog2Scale",
                "_RadialGlobal_NearClip",
            };

        /// <summary>再生成する生成マテリアルと、manifestから解決した正規の元材質です。</summary>
        internal sealed class Item
        {
            internal Item(Material generated, Material source, string generatedPath, string generatedGuid)
            {
                Generated = generated;
                Source = source;
                GeneratedPath = generatedPath;
                GeneratedGuid = generatedGuid;
            }

            internal Material Generated { get; }
            internal Material Source { get; }
            internal string GeneratedPath { get; }
            internal string GeneratedGuid { get; }
        }

        /// <summary>書き込み前に完了させる、候補数・逆引き・GUIDの安全確認結果です。</summary>
        internal sealed class Preflight
        {
            internal Preflight(
                List<Item> items,
                List<string> failures,
                int candidateCount,
                int packageCandidateCount,
                string sceneSha256)
            {
                Items = items;
                Failures = failures;
                CandidateCount = candidateCount;
                PackageCandidateCount = packageCandidateCount;
                SceneSha256 = sceneSha256;
            }

            internal IReadOnlyList<Item> Items { get; }
            internal IReadOnlyList<string> Failures { get; }
            internal int CandidateCount { get; }
            internal int PackageCandidateCount { get; }
            internal string SceneSha256 { get; }
        }

        /// <summary>
        /// 書き込みを行わず、今回の一回限り移行を安全に実行できるか検証します。
        /// EditMode回帰テストおよび自動化コマンドの実行前ガードから使用します。
        /// </summary>
        internal static Preflight CreatePreflight()
        {
            var items = new List<Item>();
            var failures = new List<string>();
            List<Material> candidates = CollectCandidates(failures);
            int packageCandidateCount = CountPackageCandidates(candidates);

            if (candidates.Count != ExpectedCandidateCount)
            {
                failures.Add(
                    $"旧Radial schemaを持つ生成マテリアル数が想定と異なります: " +
                    $"expected={ExpectedCandidateCount}, actual={candidates.Count}.");
            }

            if (packageCandidateCount != ExpectedPackageCandidateCount)
            {
                failures.Add(
                    $"Packages由来の旧Radial schemaを持つ生成マテリアル数が想定と異なります: " +
                    $"expected={ExpectedPackageCandidateCount}, actual={packageCandidateCount}.");
            }

            var outputPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < candidates.Count; index++)
            {
                Material generated = candidates[index];
                string generatedPath = AssetDatabase.GetAssetPath(generated);
                string generatedGuid = AssetDatabase.AssetPathToGUID(generatedPath);
                if (string.IsNullOrEmpty(generatedPath) || string.IsNullOrEmpty(generatedGuid))
                {
                    failures.Add($"生成マテリアルのpathまたはGUIDを解決できません: {generated?.name}");
                    continue;
                }

                // パス規則による推測には絶対にフォールバックしない。今回移行してよいのは
                // manifestに逆引き情報が保存済みの生成物だけである。
                if (!OmniGuidManifest.HasEntry(generatedPath) ||
                    !OmniGuidManifest.HasSourceInfo(generatedPath))
                {
                    failures.Add(
                        $"manifestの元材質逆引き情報がありません: {generatedPath}");
                    continue;
                }

                if (!(OmniGuidManifest.ResolveSource(generatedPath) is Material source))
                {
                    failures.Add(
                        $"manifestの元材質逆引きを解決できません: {generatedPath}");
                    continue;
                }

                string expectedOutputPath = RadialMaterialConverter.GetOmniMaterialOutputPath(source);
                if (string.IsNullOrEmpty(expectedOutputPath) ||
                    !string.Equals(expectedOutputPath, generatedPath, StringComparison.OrdinalIgnoreCase))
                {
                    failures.Add(
                        $"元材質の出力先が既存生成物と一致しません: source=" +
                        $"{AssetDatabase.GetAssetPath(source)}, expected={expectedOutputPath}, actual={generatedPath}");
                    continue;
                }

                if (!outputPaths.Add(generatedPath))
                {
                    failures.Add($"同じ生成先を複数回移行しようとしています: {generatedPath}");
                    continue;
                }

                items.Add(new Item(generated, source, generatedPath, generatedGuid));
            }

            string sceneFullPath = Path.GetFullPath(CameraCombinationVerificationScenePath);
            if (!File.Exists(sceneFullPath))
            {
                failures.Add($"CameraCombinationVerification sceneが見つかりません: {sceneFullPath}");
            }

            string sceneSha256 = File.Exists(sceneFullPath)
                ? ComputeSha256(File.ReadAllBytes(sceneFullPath))
                : string.Empty;
            return new Preflight(
                items, failures, candidates.Count, packageCandidateCount, sceneSha256);
        }

        /// <summary>
        /// manifest経由の再生成を実行します。Sceneを開く・保存する・材質をSceneへ適用する処理は
        /// 一切行いません。完了後にこのクラスと対応テストを削除することが前提です。
        /// </summary>
        public static string Run()
        {
            Preflight preflight = CreatePreflight();
            ThrowIfPreflightUnsafe(preflight);

            SceneStateSnapshot sceneSnapshot = CaptureCameraCombinationSceneState();
            VerifyCameraCombinationSceneMatchesPreflight(preflight, sceneSnapshot);
            int regenerated = 0;

            try
            {
                for (int index = 0; index < preflight.Items.Count; index++)
                {
                    Item item = preflight.Items[index];
                    VerifyUnchangedOutputGuid(item);

                    Material regeneratedMaterial = OmniMaterialGenerator.Generate(item.Source);
                    VerifyRegeneratedItem(item, regeneratedMaterial);
                    regenerated++;
                }

                RadialMaterialConverter.SaveGuidManifest();
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

                int remaining = CollectCandidates(new List<string>()).Count;
                if (remaining != 0)
                {
                    throw new InvalidOperationException(
                        $"旧Radial schemaを持つ生成マテリアルが残っています: {remaining}件。");
                }

                if (regenerated != ExpectedCandidateCount)
                {
                    throw new InvalidOperationException(
                        $"再生成件数が想定と異なります: expected={ExpectedCandidateCount}, actual={regenerated}.");
                }
            }
            finally
            {
                VerifyCameraCombinationSceneUnchanged(sceneSnapshot);
            }

            return "Radial material schema migration: candidates=" + preflight.CandidateCount +
                ", packages=" + preflight.PackageCandidateCount +
                ", regenerated=" + regenerated + ", remaining=0, " +
                "CameraCombinationVerification scene bytes=unchanged.";
        }

        private static List<Material> CollectCandidates(List<string> failures)
        {
            var candidates = new List<Material>();
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { GeneratedRoot });
            Array.Sort(guids, StringComparer.Ordinal);
            for (int index = 0; index < guids.Length; index++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[index]);
                if (!path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null)
                {
                    failures.Add($"生成マテリアルを読み込めません: {path}");
                    continue;
                }

                if (HasRetiredProperties(material))
                {
                    candidates.Add(material);
                }
            }

            candidates.Sort((left, right) => string.CompareOrdinal(
                AssetDatabase.GetAssetPath(left), AssetDatabase.GetAssetPath(right)));
            return candidates;
        }

        private static bool HasRetiredProperties(Material material)
        {
            if (material == null)
            {
                return false;
            }

            var serialized = new SerializedObject(material);
            SerializedProperty savedProperties = serialized.FindProperty("m_SavedProperties");
            if (savedProperties == null)
            {
                return false;
            }

            return HasRetiredNamedProperty(savedProperties.FindPropertyRelative("m_TexEnvs")) ||
                HasRetiredNamedProperty(savedProperties.FindPropertyRelative("m_Ints")) ||
                HasRetiredNamedProperty(savedProperties.FindPropertyRelative("m_Floats")) ||
                HasRetiredNamedProperty(savedProperties.FindPropertyRelative("m_Colors"));
        }

        private static int CountPackageCandidates(List<Material> candidates)
        {
            int count = 0;
            for (int index = 0; index < candidates.Count; index++)
            {
                string path = AssetDatabase.GetAssetPath(candidates[index]);
                if (path.StartsWith(GeneratedPackagesRoot, StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                }
            }

            return count;
        }

        private static bool HasRetiredNamedProperty(SerializedProperty properties)
        {
            if (properties == null || !properties.isArray)
            {
                return false;
            }

            for (int index = 0; index < properties.arraySize; index++)
            {
                SerializedProperty entry = properties.GetArrayElementAtIndex(index);
                SerializedProperty name = entry.FindPropertyRelative("first");
                if (name != null && name.propertyType == SerializedPropertyType.String &&
                    RetiredPropertyNames.Contains(name.stringValue))
                {
                    return true;
                }
            }

            return false;
        }

        private static void ThrowIfPreflightUnsafe(Preflight preflight)
        {
            if (preflight == null)
            {
                throw new InvalidOperationException("Radial material schema移行の事前検証がありません。");
            }

            if (preflight.Failures.Count > 0 ||
                preflight.Items.Count != ExpectedCandidateCount ||
                preflight.PackageCandidateCount != ExpectedPackageCandidateCount)
            {
                throw new InvalidOperationException(
                    "Radial material schema移行を開始しません。" + Environment.NewLine +
                    string.Join(Environment.NewLine, preflight.Failures) + Environment.NewLine +
                    $"resolved={preflight.Items.Count}/{ExpectedCandidateCount}, " +
                    $"packages={preflight.PackageCandidateCount}/{ExpectedPackageCandidateCount}.");
            }
        }

        private static void VerifyUnchangedOutputGuid(Item item)
        {
            string currentGuid = AssetDatabase.AssetPathToGUID(item.GeneratedPath);
            if (!string.Equals(currentGuid, item.GeneratedGuid, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"移行開始前に生成マテリアルのGUIDが変わりました: {item.GeneratedPath}");
            }
        }

        private static void VerifyRegeneratedItem(Item item, Material regenerated)
        {
            if (regenerated == null)
            {
                throw new InvalidOperationException($"マテリアル再生成に失敗しました: {item.GeneratedPath}");
            }

            string actualPath = AssetDatabase.GetAssetPath(regenerated);
            if (!string.Equals(actualPath, item.GeneratedPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"再生成先が変わりました: expected={item.GeneratedPath}, actual={actualPath}");
            }

            string currentGuid = AssetDatabase.AssetPathToGUID(item.GeneratedPath);
            if (!string.Equals(currentGuid, item.GeneratedGuid, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"再生成で生成マテリアルのGUIDが変わりました: {item.GeneratedPath}");
            }

            if (HasRetiredProperties(regenerated))
            {
                throw new InvalidOperationException(
                    $"再生成後も旧Radial schemaが残っています: {item.GeneratedPath}");
            }
        }

        private static SceneStateSnapshot CaptureCameraCombinationSceneState()
        {
            string fullPath = Path.GetFullPath(CameraCombinationVerificationScenePath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("CameraCombinationVerification sceneが見つかりません。", fullPath);
            }

            Scene scene = SceneManager.GetSceneByPath(CameraCombinationVerificationScenePath);
            return new SceneStateSnapshot(
                File.ReadAllBytes(fullPath),
                scene.isLoaded,
                scene.isLoaded && scene.isDirty);
        }

        private static void VerifyCameraCombinationSceneMatchesPreflight(
            Preflight preflight, SceneStateSnapshot snapshot)
        {
            string currentSha256 = ComputeSha256(snapshot.Bytes);
            if (!string.Equals(preflight.SceneSha256, currentSha256, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "CameraCombinationVerification.unityが事前検証後に変化したため、移行を開始しません。");
            }
        }

        private static void VerifyCameraCombinationSceneUnchanged(SceneStateSnapshot snapshot)
        {
            string fullPath = Path.GetFullPath(CameraCombinationVerificationScenePath);
            byte[] after = File.ReadAllBytes(fullPath);
            if (!ByteArraysEqual(snapshot.Bytes, after))
            {
                throw new InvalidOperationException(
                    "CameraCombinationVerification.unityのbytesが移行中に変化しました。");
            }

            Scene current = SceneManager.GetSceneByPath(CameraCombinationVerificationScenePath);
            if (snapshot.WasLoaded != current.isLoaded ||
                (snapshot.WasLoaded && snapshot.WasDirty != current.isDirty))
            {
                throw new InvalidOperationException(
                    "CameraCombinationVerification sceneのロード状態またはdirty状態が移行中に変化しました。");
            }
        }

        private static bool ByteArraysEqual(byte[] left, byte[] right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left == null || right == null || left.Length != right.Length)
            {
                return false;
            }

            for (int index = 0; index < left.Length; index++)
            {
                if (left[index] != right[index])
                {
                    return false;
                }
            }

            return true;
        }

        private static string ComputeSha256(byte[] bytes)
        {
            using SHA256 sha256 = SHA256.Create();
            byte[] hash = sha256.ComputeHash(bytes ?? Array.Empty<byte>());
            return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
        }

        private readonly struct SceneStateSnapshot
        {
            internal SceneStateSnapshot(byte[] bytes, bool wasLoaded, bool wasDirty)
            {
                Bytes = bytes;
                WasLoaded = wasLoaded;
                WasDirty = wasDirty;
            }

            internal byte[] Bytes { get; }
            internal bool WasLoaded { get; }
            internal bool WasDirty { get; }
        }
    }
}
