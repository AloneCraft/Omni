using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager
{
    public enum ShaderKind
    {
        HandWritten,
        ShaderGraph,
    }

    public enum ShaderStatus
    {
        NotGenerated,
        Generated,
        Skipped,

        /// <summary>
        /// 生成物はあるが、現在のパッチャの出力と食い違っている（作り直しが必要）。
        /// <para>
        /// 判定は <see cref="OmniShaderGenerator.IsGeneratedShaderStale"/> が行います。
        /// この状態を持たなかったために、パッチャを改良しても古い生成物が使われ続けている
        /// ことを UI から知る術がありませんでした（2026-08 の対数表示オブジェクトが
        /// クリック選択できない不具合）。
        /// </para>
        /// </summary>
        Stale,
        InvalidReference,

        /// <summary>
        /// Shader自身が最初からRadial変換を実装している（例: <c>StencilOnly.shader</c>）。
        /// 切替は対数化済みとして扱い、生成も変更もしないため、生成先の有無を問いません。
        /// 判定は切替処理と同じ <see cref="RadialMaterialContract.DeclaresRadialTransform(Shader)"/> です。
        /// </summary>
        NativeRadial,
    }

    public class ShaderEntry
    {
        public string SourcePath;
        public string OmniPath;
        public string ActualShaderPath;
        public string ProblemDetail;
        public ShaderKind Kind;
        public ShaderStatus Status;
        public bool OmniExists;
        public int SceneUsageCount;

        /// <summary>
        /// シーンが現在この行の<b>生成シェーダー側</b>を参照しているかどうか。
        /// 一覧は常に元シェーダーの行として出すので、適用中かどうかはこのフラグで示します。
        /// </summary>
        public bool AppliedInScene;
    }

    public static class OmniShaderScanner
    {
        /// <summary>
        /// 「Assets全体」スコープの走査ルートです。
        /// <c>Packages</c> を含めるのは、シーンが使うシェーダーの実体が
        /// <c>Packages/com.unity.render-pipelines.*</c> 配下にあることが多く、
        /// <c>Assets</c> だけを見ると<b>シーン使用中スコープより検出数が少なくなる</b>
        /// （包含関係が逆転する）ためです。
        /// </summary>
        internal static readonly string[] DefaultScanRoots = { "Assets", "Packages" };

        public static List<ShaderEntry> Scan(string folder)
        {
            return Scan(string.IsNullOrEmpty(folder) ? DefaultScanRoots : new[] { folder });
        }

        public static List<ShaderEntry> Scan(string[] folders)
        {
            var entries = new List<ShaderEntry>();
            string[] guids = AssetDatabase.FindAssets("t:Shader", folders);

            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) &&
                    !path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Omni.Converter.RadialMaterialConverter.ShouldSkip(path)) continue;

                Shader scannedShader = LoadShader(path);
                if (Omni.Converter.OmniShaderCatalogResolver.IsBundledOmniShader(
                        scannedShader))
                    continue;

                ShaderKind kind = Classify(path);

                bool nativeRadial = RadialMaterialContract.DeclaresRadialTransform(scannedShader);
                string omniPath = nativeRadial
                    ? path
                    : ResolveExpectedOmniPath(path, out _);
                bool omniExists = AssetExists(omniPath);

                // 同梱カタログShaderは製品側で検証済みのため、ユーザー生成物として
                // stale判定しません。それ以外のAssets全体走査も負荷を抑えるため存在確認だけです。
                ShaderStatus status = nativeRadial
                    ? ShaderStatus.NativeRadial
                    : ResolveStatus(path, omniExists, checkStale: false, IsCatalogPair(path, omniPath));

                entries.Add(new ShaderEntry
                {
                    SourcePath = path,
                    OmniPath = omniPath,
                    Kind = kind,
                    Status = status,
                    OmniExists = omniExists,
                    SceneUsageCount = 0,
                });
            }

            return entries;
        }

        public static List<ShaderEntry> ScanUsedInScene()
        {
            var rawUsage = new Dictionary<string, int>();
            var rawReferences = new Dictionary<string, List<string>>();

            foreach (Renderer renderer in Omni.Converter.RadialSceneMaterialState.EnumerateRenderers())
            {
                var mats = renderer.sharedMaterials;
                for (int j = 0; j < mats.Length; j++)
                {
                    if (mats[j] == null || mats[j].shader == null) continue;
                    string p = AssetDatabase.GetAssetPath(mats[j].shader);
                    if (string.IsNullOrEmpty(p)) continue;
                    AddUsage(
                        rawUsage,
                        rawReferences,
                        p,
                        mats[j],
                        renderer.gameObject,
                        $"Renderer slot {j}");
                }
            }


            foreach (DecalProjector projector in
                     Omni.Converter.RadialSceneMaterialState.EnumerateDecalProjectors())
            {
                Material material = projector.material;
                if (material == null || material.shader == null) continue;
                string path = AssetDatabase.GetAssetPath(material.shader);
                if (string.IsNullOrEmpty(path)) continue;
                AddUsage(
                    rawUsage,
                    rawReferences,
                    path,
                    material,
                    projector.gameObject,
                    "DecalProjector slot 0");
            }

            // 対数変換後はシーン中の全シェーダーが Assets/Radial/ 配下になります。
            // ここで生成物を弾くと一覧が0件になり、陳腐化検出（RadialRenderingSwitch.
            // OfferRegenerateIfStale）まで道連れで機能しなくなります。生成物は元シェーダーへ
            // 逆引きし、元の行へ使用数を合算します（OmniMaterialScanner.ScanUsedInActiveSceneと同じ形）。
            var aggregated = new Dictionary<string, ShaderUsageAggregate>();
            foreach (KeyValuePair<string, int> pair in rawUsage)
            {
                string actualPath = pair.Key;
                string sourcePath = actualPath;
                bool appliedInScene = false;
                bool invalidReference = false;
                string expectedOmniPath = string.Empty;
                string problemDetail = string.Empty;
                Shader actualShader = LoadShader(actualPath);

                // 製品同梱ShaderはAssets/RadialではなくAssets/Omni/Radialにあるため、
                // パス規則より先にカタログの実参照から元URP Shaderへ戻します。
                if (actualShader != null &&
                    Omni.Converter.OmniShaderCatalogResolver.TryResolveSource(
                        actualShader,out Shader catalogSource,out _))
                {
                    sourcePath = AssetDatabase.GetAssetPath(catalogSource);
                    expectedOmniPath = actualPath;
                    appliedInScene = true;
                }
                else if (Omni.Converter.RadialSourceResolver.IsGeneratedPath(actualPath))
                {
                    string generatedSource =
                        Omni.Converter.RadialSourceResolver.ResolveGeneratedAssetSourcePath(
                            actualPath);
                    if (!string.IsNullOrEmpty(generatedSource))
                    {
                        sourcePath = generatedSource;
                        appliedInScene = true;
                    }
                    else if (!TryResolveCatalogNameConflict(
                                 actualShader,actualPath,out sourcePath,
                                 out expectedOmniPath,out problemDetail))
                    {
                        continue;
                    }
                    else
                    {
                        invalidReference = true;
                        appliedInScene = true;
                    }
                }
                else if (TryResolveCatalogNameConflict(
                             actualShader,actualPath,out sourcePath,
                             out expectedOmniPath,out problemDetail))
                {
                    invalidReference = true;
                    appliedInScene = true;
                }

                if (invalidReference &&
                    rawReferences.TryGetValue(actualPath, out List<string> references) &&
                    references.Count > 0)
                {
                    problemDetail += "\n参照中のMaterial / Scene / Object / Slot:\n- " +
                        string.Join("\n- ", references);
                }
                else if (!appliedInScene &&
                         Omni.Converter.RadialMaterialConverter.ShouldSkip(actualPath))
                {
                    continue;
                }

                if (!sourcePath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) &&
                    !sourcePath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                    continue;

                aggregated.TryGetValue(sourcePath, out ShaderUsageAggregate existing);
                aggregated[sourcePath] = new ShaderUsageAggregate
                {
                    Count = existing.Count + pair.Value,
                    AppliedInScene = existing.AppliedInScene || appliedInScene,
                    InvalidReference = existing.InvalidReference || invalidReference,
                    ActualShaderPath = invalidReference
                        ? actualPath
                        : existing.ActualShaderPath,
                    ExpectedOmniPath = invalidReference
                        ? expectedOmniPath
                        : existing.ExpectedOmniPath,
                    ProblemDetail = invalidReference
                        ? problemDetail
                        : existing.ProblemDetail,
                };
            }

            var entries = new List<ShaderEntry>();
            foreach (KeyValuePair<string, ShaderUsageAggregate> pair in aggregated)
            {
                string path = pair.Key;
                ShaderKind kind = Classify(path);
                bool nativeRadial = !pair.Value.InvalidReference &&
                    RadialMaterialContract.DeclaresRadialTransform(LoadShader(path));
                string omniPath = nativeRadial
                    ? path
                    : !string.IsNullOrEmpty(pair.Value.ExpectedOmniPath)
                        ? pair.Value.ExpectedOmniPath
                        : ResolveExpectedOmniPath(path, out _);
                bool omniExists = AssetExists(omniPath);
                bool catalogOwned = IsCatalogPair(path,omniPath);

                // 不正参照は生成処理で上書きせず、現在値と期待値を診断として残します。
                ShaderStatus status = pair.Value.InvalidReference
                    ? ShaderStatus.InvalidReference
                    : nativeRadial
                        ? ShaderStatus.NativeRadial
                        : ResolveStatus(path, omniExists, checkStale: true, catalogOwned);

                entries.Add(new ShaderEntry
                {
                    SourcePath = path,
                    OmniPath = omniPath,
                    ActualShaderPath = pair.Value.ActualShaderPath,
                    ProblemDetail = pair.Value.ProblemDetail,
                    Kind = kind,
                    Status = status,
                    OmniExists = omniExists,
                    SceneUsageCount = pair.Value.Count,
                    AppliedInScene = pair.Value.AppliedInScene,
                });
            }

            return entries;
        }

        private static void AddUsage(
            IDictionary<string, int> counts,
            IDictionary<string, List<string>> references,
            string shaderPath,
            Material material,
            GameObject owner,
            string slot)
        {
            counts.TryGetValue(shaderPath, out int count);
            counts[shaderPath] = count + 1;
            if (!references.TryGetValue(shaderPath, out List<string> locations))
            {
                locations = new List<string>();
                references[shaderPath] = locations;
            }

            string materialPath = AssetDatabase.GetAssetPath(material);
            if (string.IsNullOrEmpty(materialPath))
            {
                materialPath = material != null ? material.name : "<missing Material>";
            }

            string sceneName = owner != null && owner.scene.IsValid()
                ? owner.scene.name
                : "<no Scene>";
            locations.Add(
                materialPath + " | " + sceneName + "/" +
                HierarchyPath(owner != null ? owner.transform : null) +
                " [" + slot + "]");
        }

        private static string HierarchyPath(Transform transform)
        {
            if (transform == null)
            {
                return "<missing Object>";
            }

            var names = new List<string>();
            while (transform != null)
            {
                names.Add(transform.name);
                transform = transform.parent;
            }

            names.Reverse();
            return string.Join("/", names);
        }
        private struct ShaderUsageAggregate
        {
            public int Count;
            public bool AppliedInScene;
            public bool InvalidReference;
            public string ActualShaderPath;
            public string ExpectedOmniPath;
            public string ProblemDetail;
        }

        /// <summary>
        /// 生成物の有無（と、要求されれば陳腐化）から状態を決めます。
        /// </summary>
        /// <param name="checkStale">
        /// true のとき、生成物があってもパッチャの現在の出力と比較して
        /// <see cref="ShaderStatus.Stale"/> を返し得ます。1本ごとに再パッチするため、
        /// 対象数が多いスコープでは false にしてください。
        /// </param>
        private static ShaderStatus ResolveStatus(
            string sourcePath, bool omniExists, bool checkStale, bool catalogOwned)
        {
            if (!omniExists) return ShaderStatus.NotGenerated;
            if (catalogOwned || !checkStale) return ShaderStatus.Generated;

            return OmniShaderGenerator.IsGeneratedShaderStale(sourcePath, out _)
                ? ShaderStatus.Stale
                : ShaderStatus.Generated;
        }

        private static string ResolveExpectedOmniPath(
            string sourcePath,out bool catalogOwned)
        {
            catalogOwned=false;
            Shader source=LoadShader(sourcePath);
            if(source!=null&&
                Omni.Converter.OmniShaderCatalogResolver.TryResolve(
                    source,out Shader bundled,out _))
            {
                catalogOwned=true;
                return AssetDatabase.GetAssetPath(bundled);
            }

            return Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(sourcePath);
        }

        private static bool IsCatalogPair(string sourcePath,string omniPath)
        {
            Shader source=LoadShader(sourcePath);
            if(source==null||
                !Omni.Converter.OmniShaderCatalogResolver.TryResolve(
                    source,out Shader expected,out _))
                return false;
            return string.Equals(
                AssetDatabase.GetAssetPath(expected),omniPath,
                StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryResolveCatalogNameConflict(
            Shader actual,string actualPath,out string sourcePath,
            out string expectedOmniPath,out string problemDetail)
        {
            sourcePath=actualPath;
            expectedOmniPath=string.Empty;
            problemDetail=string.Empty;
            if(!Omni.Converter.OmniShaderCatalogResolver.TryResolveConflictingOmniName(
                    actual,out Shader source,out Shader expected))
                return false;

            sourcePath=AssetDatabase.GetAssetPath(source);
            expectedOmniPath=AssetDatabase.GetAssetPath(expected);
            problemDetail=
                "同梱Radial Shaderと同じ内部名を持つ別GUIDのShaderを参照しています。"+
                " 現在: "+actualPath+" / 期待: "+expectedOmniPath+
                "。Materialを正規Shaderへ再適用してください。";
            return true;
        }

        private static bool AssetExists(string path)
        {
            return !string.IsNullOrEmpty(path)&&
                AssetDatabase.LoadMainAssetAtPath(path)!=null;
        }

        private static Shader LoadShader(string path)
        {
            if(string.IsNullOrEmpty(path))
                return null;
            Shader shader=AssetDatabase.LoadAssetAtPath<Shader>(path);
            if(shader!=null)
                return shader;
            UnityEngine.Object[] assets=AssetDatabase.LoadAllAssetsAtPath(path);
            for(int index=0;index<assets.Length;index++)
                if(assets[index] is Shader subAsset)
                    return subAsset;
            return null;
        }
        private static ShaderKind Classify(string path)
        {
            if (path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                return ShaderKind.ShaderGraph;
            return ShaderKind.HandWritten;
        }
    }
}
