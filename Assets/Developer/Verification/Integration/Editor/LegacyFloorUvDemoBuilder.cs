using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Omni.BatchRendering;
using Omni.Editor.Manager.Hlsl;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>DecalOctaveDemo の床だけに使う実旧 UV 補間の負例を生成します。製品 Shader/生成器は変更しません。</summary>
    internal static class LegacyFloorUvDemoBuilder
    {
        // 利用者の環境で生成した対数のLit（BuildSceneの前にEnsureSourceで用意します）。
        internal static readonly string SourceShaderPath = Omni.Converter.OmniStandardUrpSources.GetGeneratedShaderPath("Shaders/Lit.shader");
        internal static readonly string SourceIncludes = Omni.Converter.OmniStandardUrpSources.GetGeneratedHlslPath("Shaders").TrimEnd('/');
        internal static readonly string FacePlaneSourceIncludes = HlslRadialFacePlaneRewrite.FacePlaneRoot + "/" +
            Omni.Converter.OmniStandardUrpSources.GetSourcePath("Shaders");

        /// <summary>保存するDecalOctaveDemoの床と、FloorUvDemoの現行（Current）材質が使う標準URPのLitです（保存は標準状態。対数は切替で生成します）。</summary>
        internal const string StandardLitPath = "Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader";

        /// <summary>対数のLitとそのpass fileの生成物を、対数への切替の準備と同じ生成で用意します。</summary>
        internal static void EnsureSource()
        {
            if (Omni.Converter.OmniStandardUrpSources.EnsureGenerated("Shaders/Lit.shader", out string reason) == null)
                throw new InvalidOperationException("対数のLitを生成できません: " + reason);
        }
        internal const string OutputRoot = DevelopmentVerificationPaths.Generated + "/Shaders/LegacyFloorUvNegative";
        internal const string ShaderPath = OutputRoot + "/LegacyFloorUv.shader";
        internal const string ShaderName = "Hidden/Omni/Verification/LegacyFloorUvNegative";
        internal const string ProvenancePath = OutputRoot + "/provenance.json";
        internal const string Header = "// Omni verification: actual pre-fix surface UV interpolation; radial geometry/depth remain enabled.\n";
        internal const string FacePlaneFolder = "FacePlane/";
        internal static readonly string[] PassFiles =
        {
            "LitForwardPass.hlsl", "DepthOnlyPass.hlsl", "LitDepthNormalsPass.hlsl",
            FacePlaneFolder + "LitForwardPass.hlsl", FacePlaneFolder + "DepthOnlyPass.hlsl",
            FacePlaneFolder + "LitDepthNormalsPass.hlsl",
        };
        internal const string HistoricalCommit = "e1af224c8864428c895081724355fbb868bcee04";
        internal static readonly string ScenePath = DevelopmentVerificationPaths.RenderingCoverageFixtures + "/FloorUvDemo.unity";
        internal const string FloorRootName = "Floor UV Demo";
        internal const string CurrentMaterialPath = DevelopmentVerificationPaths.Generated + "/Materials/FloorUvDemo_Current.mat";
        internal const string HistoricalMaterialPath = DevelopmentVerificationPaths.Generated + "/Materials/FloorUvDemo_Historical.mat";
        internal const string MeshPath = DevelopmentVerificationPaths.Generated + "/Meshes/FloorUvDemo_Quad.asset";

        /// <summary>明示操作専用。保存可能な材質/meshと別Sceneを生成し、元Sceneをreloadしません。</summary>
        internal static string BuildScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("安定したEdit Modeで生成してください。");
            EnsureSource();
            Scene[] previousScenes = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).ToArray();
            if (previousScenes.Any(scene => string.IsNullOrEmpty(scene.path)))
                throw new InvalidOperationException("加算生成の前に、未命名Sceneを一度保存してください。");
            if (previousScenes.Any(scene => scene.path == ScenePath))
                throw new InvalidOperationException("再生成するFloorUvDemoを閉じてから実行してください。開いているSceneは上書きしません。");
            if (previousScenes.Any(scene => scene.path == DecalVerificationSceneBuilder.DemoScenePath && scene.isDirty))
                throw new InvalidOperationException("元DecalOctaveDemoに未保存の変更があります。保存または中止してください。");
            if (!File.Exists(DecalVerificationSceneBuilder.DemoScenePath))
                throw new InvalidOperationException("先にBuild Decal Verificationを実行してください。");
            Texture2D checker = AssetDatabase.LoadAssetAtPath<Texture2D>(DecalVerificationSceneBuilder.TerminalCheckerTexturePath);
            if (checker == null || checker.width != 16 || checker.height != 16)
                throw new InvalidOperationException("既存の橙青16チェッカーがありません。");
            bool[] previousDirty = previousScenes.Select(scene => scene.isDirty).ToArray();
            Scene active = SceneManager.GetActiveScene();
            LightmapsMode lightmapMode = LightmapSettings.lightmapsMode;
            LightmapData[] lightmaps = (LightmapSettings.lightmaps ?? Array.Empty<LightmapData>()).Select(data => data == null ? null : new LightmapData
            { lightmapColor = data.lightmapColor, lightmapDir = data.lightmapDir, shadowMask = data.shadowMask }).ToArray();
            string sourceSceneHash = FileSha256(DecalVerificationSceneBuilder.DemoScenePath);
            string sourceSceneGuid = AssetDatabase.AssetPathToGUID(DecalVerificationSceneBuilder.DemoScenePath);
            string[] paths = { ScenePath, CurrentMaterialPath, HistoricalMaterialPath, MeshPath };
            var guids = paths.ToDictionary(path => path, AssetDatabase.AssetPathToGUID);
            foreach (string path in new[] { CurrentMaterialPath, HistoricalMaterialPath, MeshPath })
            {
                Object asset = AssetDatabase.LoadMainAssetAtPath(path);
                if ((File.Exists(path) && asset == null) || (asset != null && EditorUtility.IsDirty(asset)))
                    throw new InvalidOperationException("未保存または読めない生成assetを上書きしません: " + path);
            }
            byte[] previousSceneBytes = File.Exists(ScenePath) ? File.ReadAllBytes(ScenePath) : null;
            bool sceneWriteStarted = false, completed = false;
            Scene generated = default;
            try
            {
                Build();
                EnsureFolder(Path.GetDirectoryName(MeshPath).Replace('\\', '/'));
                // Scene本文だけを専用targetへ複製し、既存targetのmeta/GUIDは維持します。
                sceneWriteStarted = true;
                File.Copy(DecalVerificationSceneBuilder.DemoScenePath, ScenePath, true);
                AssetDatabase.ImportAsset(ScenePath, ImportAssetOptions.ForceSynchronousImport);
                generated = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
                // 複製元のルート名のままだと Hierarchy で DecalOctaveDemo と見分けがつかないので、別名にします。
                foreach (GameObject root in generated.GetRootGameObjects())
                {
                    if (root.name == DecalVerificationSceneBuilder.DemoRootName) root.name = FloorRootName;
                }
                MeshRenderer floor = FindDemoComponent<MeshRenderer>(generated, DecalVerificationSceneBuilder.ReceiverName);
                MeshFilter filter = floor.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null ||
                    (AssetDatabase.GetAssetPath(floor.sharedMaterial.shader) != StandardLitPath &&
                     AssetDatabase.GetAssetPath(floor.sharedMaterial.shader) != SourceShaderPath))
                    throw new InvalidOperationException("元DecalOctaveDemoの床Lit/mesh契約が一致しません。");
                Bounds bounds = filter.sharedMesh.bounds;
                if (bounds.size.y > 1e-5f) throw new InvalidOperationException("元の床が平面ではありません。");
                Material current = new Material(floor.sharedMaterial) { name = "Floor UV - current correction", hideFlags = HideFlags.None };
                // 保存する現行材質は標準URPのLitです（元の床の材質が対数のままでも標準へ戻して保存します）。
                current.shader = AssetDatabase.LoadAssetAtPath<Shader>(StandardLitPath);
                current.SetTexture("_BaseMap", checker);
                current.SetTextureScale("_BaseMap", Vector2.one);
                current.SetTextureOffset("_BaseMap", Vector2.zero);
                current.SetColor("_BaseColor", Color.white);
                // URPの材質検査も同期するLightmapping用aliasを、保存前からBaseMapと整合させます。
                if (current.HasProperty("_MainTex"))
                {
                    current.SetTexture("_MainTex", checker);
                    current.SetTextureScale("_MainTex", Vector2.one);
                    current.SetTextureOffset("_MainTex", Vector2.zero);
                }
                if (current.HasProperty("_Color")) current.SetColor("_Color", Color.white);
                current = SaveDemoAsset(current, CurrentMaterialPath);
                Material historical = new Material(current) { name = "Floor UV - historical interpolation", hideFlags = HideFlags.None };
                historical.shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
                SaveDemoAsset(historical, HistoricalMaterialPath);
                float x0 = bounds.min.x, x1 = bounds.max.x, z0 = bounds.min.z, z1 = bounds.max.z, y = bounds.center.y;
                var mesh = new Mesh { name = "Floor UV - same plane, two triangles", hideFlags = HideFlags.None };
                mesh.vertices = new[] { new Vector3(x0,y,z0), new Vector3(x1,y,z0), new Vector3(x0,y,z1), new Vector3(x1,y,z1) };
                mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
                mesh.normals = Enumerable.Repeat(Vector3.up, 4).ToArray();
                mesh.tangents = Enumerable.Repeat(new Vector4(1f,0f,0f,-1f), 4).ToArray();
                mesh.triangles = new[] { 0,2,1,2,3,1 };
                mesh.RecalculateBounds();
                filter.sharedMesh = SaveDemoAsset(mesh, MeshPath);
                // 全体BRG設定には触れず、この床だけをnative/Legacy描画へ固定します。
                var exclusion = floor.GetComponent<RadialSceneBatchRendererExclusion>();
                if (exclusion == null) exclusion = floor.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
                exclusion.enabled = true;
                floor.sharedMaterial = current;
                foreach (DecalProjector projector in generated.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<DecalProjector>(true)))
                    projector.enabled = false;
                RadialCamera camera = FindDemoComponent<RadialCamera>(generated, DecalVerificationSceneBuilder.CameraName);
                if (!EditorSceneManager.SaveScene(generated, ScenePath)) throw new IOException("FloorUvDemoを保存できません。");
                foreach (string path in paths)
                    if (!string.IsNullOrEmpty(guids[path]) && AssetDatabase.AssetPathToGUID(path) != guids[path])
                        throw new InvalidOperationException("Floor demo GUID changed: " + path);
                completed = true;
            }
            finally
            {
                try
                {
                    if (generated.IsValid() && generated.isLoaded) EditorSceneManager.CloseScene(generated, true);
                    if (active.IsValid() && active.isLoaded) SceneManager.SetActiveScene(active);
                }
                finally
                {
                    try
                    {
                        // 途中失敗で、前回の正常な専用Sceneを元Demo本文のまま残さない。
                        if (!completed && sceneWriteStarted)
                        {
                            if (previousSceneBytes != null)
                            {
                                File.WriteAllBytes(ScenePath, previousSceneBytes);
                                AssetDatabase.ImportAsset(ScenePath, ImportAssetOptions.ForceSynchronousImport);
                            }
                            else if (File.Exists(ScenePath) && !AssetDatabase.DeleteAsset(ScenePath))
                                throw new IOException("新規生成Sceneの失敗後cleanupを完了できません: " + ScenePath);
                        }
                    }
                    finally
                    {
                    LightmapSettings.lightmapsMode = lightmapMode;
                    LightmapSettings.lightmaps = lightmaps;
                    LightmapData[] restored = LightmapSettings.lightmaps;
                    bool sameLightmaps = LightmapSettings.lightmapsMode == lightmapMode && restored.Length == lightmaps.Length &&
                        lightmaps.Select((item, index) => item == null ? restored[index] == null : restored[index] != null &&
                            item.lightmapColor == restored[index].lightmapColor && item.lightmapDir == restored[index].lightmapDir &&
                            item.shadowMask == restored[index].shadowMask).All(value => value);
                    if (!sameLightmaps || previousScenes.Where((scene, index) => !scene.IsValid() || !scene.isLoaded || scene.isDirty != previousDirty[index]).Any() ||
                        SceneManager.GetActiveScene() != active || FileSha256(DecalVerificationSceneBuilder.DemoScenePath) != sourceSceneHash ||
                        AssetDatabase.AssetPathToGUID(DecalVerificationSceneBuilder.DemoScenePath) != sourceSceneGuid)
                        throw new InvalidOperationException("Floor demo生成後の元Scene/dirty/Lighting/参照保全を確認できません。");
                    }
                }
            }
            return "Built persistent floor UV demo: " + ScenePath + "; floor-only native/Legacy; original scenes and lighting preserved.";
        }

        internal static T FindDemoComponent<T>(Scene scene, string name) where T : Component => scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true)).Single(item => item.name == name);

        private static T SaveDemoAsset<T>(T generated, string path) where T : Object
        {
            T existing = AssetDatabase.LoadAssetAtPath<T>(path);
            try
            {
                if (existing == null)
                {
                    if (File.Exists(path)) throw new InvalidOperationException("Unknown asset: " + path);
                    AssetDatabase.CreateAsset(generated, path);
                    return generated;
                }
                if (EditorUtility.IsDirty(existing)) throw new InvalidOperationException("未保存の生成assetを上書きしません: " + path);
                EditorUtility.CopySerialized(generated, existing);
                EditorUtility.SetDirty(existing);
                AssetDatabase.SaveAssetIfDirty(existing);
                return existing;
            }
            finally { if (!EditorUtility.IsPersistent(generated)) Object.DestroyImmediate(generated); }
        }

        [Serializable]
        internal sealed class SourceRecord
        {
            public string source, sourceSha256, sourceGuid, output, outputSha256;
            public int removedStatements;
        }

        [Serializable]
        internal sealed class Provenance
        {
            public string historicalCommit = HistoricalCommit;
            public string historicalForwardBlob = "bee781ef8b29158de7772f67041ae53978ee39bb";
            public string scope = "Legacy Forward floor-UV diagnostic only; radial geometry/depth remain current. Not global radial OFF, old Projector reconstruction, or original Terminal mesh acceptance.";
            public SourceRecord[] files;
        }

        /// <summary>承認後に Editor から明示実行します。通常 Scene builder / runtime から自動実行しません。</summary>
        internal static string Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Legacy UV negative generation requires a stable Edit Mode.");
            EnsureSource();
            var output = new Dictionary<string, string>(StringComparer.Ordinal);
            var sources = new List<SourceRecord>();
            foreach (string file in PassFiles)
            {
                string sourcePath = SourcePassPath(file);
                string result = RevertSurfaceUv(File.ReadAllText(sourcePath), file, out int removed);
                string destination = OutputRoot + "/" + file;
                output.Add(destination, result);
                sources.Add(Record(sourcePath, destination, result, removed));
            }
            string shaderText = BuildShaderText(File.ReadAllText(SourceShaderPath));
            output.Add(ShaderPath, shaderText);
            sources.Add(Record(SourceShaderPath, ShaderPath, shaderText, 0));
            foreach (string path in output.Keys)
                if (File.Exists(path) && !Normalize(File.ReadAllText(path)).StartsWith(Header, StringComparison.Ordinal))
                    throw new InvalidOperationException("Unowned verification asset will not be overwritten: " + path);
            string previousGuid = AssetDatabase.AssetPathToGUID(ShaderPath);
            EnsureFolder(OutputRoot);
            EnsureFolder(OutputRoot + "/FacePlane");
            foreach (var pair in output)
                if (!File.Exists(pair.Key) || Normalize(File.ReadAllText(pair.Key)) != pair.Value)
                    File.WriteAllText(pair.Key, pair.Value, new UTF8Encoding(false));
            // 全includeとShader本文を書いてからimportします。canonical includeには一切書き込みません。
            foreach (string path in output.Keys)
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            Shader generated = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (generated == null || generated.name != ShaderName || !generated.isSupported || ShaderUtil.ShaderHasError(generated))
                throw new InvalidOperationException("The private historical UV shader failed to import.");
            if (!string.IsNullOrEmpty(previousGuid) && AssetDatabase.AssetPathToGUID(ShaderPath) != previousGuid)
                throw new InvalidOperationException("The private negative Shader GUID changed during regeneration.");
            foreach (SourceRecord source in sources)
                if (FileSha256(source.source) != source.sourceSha256 || AssetDatabase.AssetPathToGUID(source.source) != source.sourceGuid)
                    throw new InvalidOperationException("A product source changed during diagnostic generation: " + source.source);
            string provenance = JsonUtility.ToJson(new Provenance { files = sources.ToArray() }, true);
            File.WriteAllText(ProvenancePath, provenance, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(ProvenancePath, ImportAssetOptions.ForceSynchronousImport);
            return provenance;
        }

        /// <summary>現生成物から補正式だけを逆適用します。未知・欠損・二重挿入は理由付きで拒否します。</summary>
        internal static string RevertSurfaceUv(string source, string passFile, out int removedStatements)
        {
            string fileName = Path.GetFileName(passFile);
            bool forward = fileName == "LitForwardPass.hlsl";
            bool depth = fileName == "DepthOnlyPass.hlsl";
            if (!forward && !depth && fileName != "LitDepthNormalsPass.hlsl")
                throw new InvalidOperationException("Unsupported historical UV pass: " + passFile);
            string result = Normalize(source);
            string position = depth ? "input.position.xyz" : "input.positionOS.xyz";
            RequireCount(result, "output.omniDepthPositionOS = OmniRadialInvariantDepthPosition(" + position + ");", 1);
            RequireCount(result, HlslRadialDepthRewrite.FragmentDepthAssignment, 1);
            var statements = new List<string>
            {
                "output.uv *= output.omniDepthPositionOS.w;",
                "input.uv /= max(input.omniDepthPositionOS.w, 1.0e-30f);"
            };
            if (forward)
                statements.AddRange(new[]
                {
                    "output.staticLightmapUV *= output.omniDepthPositionOS.w;",
                    "input.staticLightmapUV /= max(input.omniDepthPositionOS.w, 1.0e-30f);",
                    "output.dynamicLightmapUV *= output.omniDepthPositionOS.w;",
                    "input.dynamicLightmapUV /= max(input.omniDepthPositionOS.w, 1.0e-30f);"
                });
            if (passFile.StartsWith(FacePlaneFolder, StringComparison.Ordinal))
            {
                // 交点と深度は現行方式のまま、UV にだけ旧式のラスタ補間値を使います。
                statements.Add("input.uv = OMNI_FACE_PLANE_LERP(input, omniFace_uv, omniFaceHit.barycentric);");
            }
            foreach (string statement in statements)
            {
                RequireCount(result, statement, 1);
                result = result.Replace(statement, string.Empty);
            }
            removedStatements = statements.Count;
            // 空の#ifdefは残し、指定文以外のdepth/lighting/vertexコードを変更しません。
            return Header + result;
        }

        internal static string SourcePassPath(string passFile) =>
            passFile.StartsWith(FacePlaneFolder, StringComparison.Ordinal)
                ? FacePlaneSourceIncludes + "/" + Path.GetFileName(passFile)
                : SourceIncludes + "/" + passFile;

        /// <summary>固有名と両方式の私有includeだけを変更します。Pass/Properties/Keywordsは元のままです。</summary>
        internal static string BuildShaderText(string source)
        {
            string result = Normalize(source);
            const string declaration = "Shader \"Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit\"";
            RequireCount(result, declaration, 1);
            result = result.Replace(declaration, "Shader \"" + ShaderName + "\"");
            foreach (string file in PassFiles)
            {
                string before = SourcePassPath(file);
                RequireCount(result, "\"" + before + "\"", 1);
                result = result.Replace("\"" + before + "\"", "\"" + OutputRoot + "/" + file + "\"");
            }
            return Header + result;
        }

        internal static string Normalize(string text) => text.Replace("\r\n", "\n");
        // git の core.autocrlf で checkout ごとに改行が変わるため、改行をそろえた内容で数える。
        internal static string FileSha256(string path) =>
            Hash(new UTF8Encoding(false).GetBytes(Normalize(File.ReadAllText(path))));

        private static SourceRecord Record(string source, string output, string text, int removed) => new()
        {
            source = source, sourceSha256 = FileSha256(source), sourceGuid = AssetDatabase.AssetPathToGUID(source),
            output = output, outputSha256 = Hash(new UTF8Encoding(false).GetBytes(text)), removedStatements = removed
        };

        private static string Hash(byte[] bytes)
        {
            using SHA256 hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", string.Empty);
        }

        private static void RequireCount(string text, string anchor, int count)
        {
            if (text.Split(new[] { anchor }, StringSplitOptions.None).Length - 1 != count)
                throw new InvalidOperationException("Historical UV generation requires exactly " + count + " anchor: " + anchor);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
