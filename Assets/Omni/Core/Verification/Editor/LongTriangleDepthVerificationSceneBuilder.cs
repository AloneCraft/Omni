using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using L = Omni.Logical;
using LogicalTransform = Omni.Logical.Transform;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 長い三角形の奥行きを、現方式と新方式(面と視線の交点。検証用の段階 1)で並べて比べる Scene(<see cref="ScenePath"/>)を作ります。
    /// 設計: Docs/refactoring-designs/20261113-1500-radial-face-plane-depth.md
    /// <para>
    /// 崩れは Scene BRG(まとめ描き)の経路で、原点から遠い Logical の位置にある物体で起きる(EarthToMoon の 250〜257 秒、ケーブル)。
    /// そこで、原点から <see cref="FarFrameDistance"/> m の Logical の枠の中にカメラと見本を置き、どちらも Scene BRG で描きます。
    /// 現方式の見本は URP の Lit の材質(製品と同じく Radial 版と BRG 版が自動で作られる)、新方式の見本は検証用の
    /// Hidden/OmniVerification/FacePlaneLit の材質(BRG 版は BRG の生成器が自動で作る)です。見本は左が現方式、右が新方式の組で並べます。
    /// </para>
    /// <para>新方式は DXC を使うので DX12 専用です(段階 1。製品の描画は変えていません)。</para>
    /// </summary>
    public static class LongTriangleDepthVerificationSceneBuilder
    {
        public const string ScenePathRelative = RenderingRegressionSceneBuilder.ScenesRelative + "/Depth/D05_LongTriangleBrg.unity";
        public static readonly string ScenePath = OmniProductPaths.Combine(ScenePathRelative);
        public static readonly string GeneratedFolder = RenderingRegressionSceneBuilder.Generated + "/D05";
        public const string RootName = "D05 Long Triangle Depth";
        public const string FrameName = "Far Frame";
        public const string CameraName = "D05 Camera";

        /// <summary>枠の原点からの距離(m、+X)。EarthToMoon の月側の駅と同じ桁(約 32 万 km)で、Unity の座標(float)では精度が足りない。</summary>
        public const string FarFrameDistance = "3.2e8";

        /// <summary>カメラの目の高さ(m)。</summary>
        public const float EyeHeight = 1.7f;

        /// <summary>帯の長さ(m)。1 km から 100 万 km。</summary>
        public static readonly double[] StripLengths = { 1e3, 1e5, 1e7, 1e9 };

        /// <summary>左右の地面の中心の横位置(m)と幅(m)。中央で突き合わせる(すき間があると、柱の地面より下が見えて紛らわしい)。</summary>
        public const float GroundCenter = 7f, GroundWidth = 14f;

        /// <summary>柱の奥行き(m)と、中央からの横位置(m)。短い柱ほど手前。</summary>
        public static readonly float[] PillarDepths = { 8f, 14f, 20f, 26f }, PillarOffsets = { 2f, 4.5f, 8f, 12f };

        /// <summary>柱の太さ(m)。</summary>
        public const float PillarWidth = 1f;

        /// <summary>柱の中心からカメラの高さまでの距離(柱の長さに対する割合)。</summary>
        public const double StripCameraOffset = 0.25;

        private const string FacePlaneShaderName = "Hidden/OmniVerification/FacePlaneLit";

        private const string Description =
            "長い三角形の奥行きを、現方式(左)と新方式(右、面と視線の交点から作る。検証用)で並べて比べます。どちらも Scene BRG で、" +
            "原点から約 32 万 km の Logical の位置に置いています(EarthToMoon のケーブルの崩れと同じ条件)。" +
            "左右のチェッカーの地面に、長さの違う青い四角い柱(1 km〜100 万 km)が地面を貫いて立っています。" +
            "正しい見え方は、柱が地面との交わりから上だけ見え、手前の柱が奥の柱を隠すことです。柱が地面や手前の物の上に描かれたら崩れです。" +
            "手前には丸い形(球・円柱)、地面の上には点光源があり、模様と照明も左右で比べられます。" +
            "新方式は DX12 専用です。";

        private const string DescriptionEnglish =
            "Compares the depth of long triangles between the current method (left) and the new method (right, depth from the intersection " +
            "of the face plane and the view ray; verification only). Both are drawn by Scene BRG at a Logical position about 320,000 km " +
            "from the origin (the same condition as the EarthToMoon cable). Blue square pillars of different lengths (1 km to 1,000,000 km) " +
            "pierce the checker ground on both sides. Correct: only the part above the ground is visible and nearer pillars hide farther ones. " +
            "Broken: a pillar is drawn over the ground or nearer objects. Round shapes and a point light compare pattern and lighting. " +
            "The new method requires DX12.";

        // 開発用メニュー: 開発プロジェクトが OMNI_DEVELOPMENT を定義したときだけ登録する(配布のパッケージには出さない。Docs/Verification.md)。
#if OMNI_DEVELOPMENT
        private static void BuildMenu() => Debug.Log(Build());
#endif

        [OmniVerificationSceneAction(ScenePathRelative, "Scene を作り直す", Order = 10,
            Tooltip = "Scene を生成器で作り直して保存します(未保存の変更がある Scene が開いていると止まります)。")]
        private static string RebuildAction() => Build();

        /// <summary>Scene を作り直して保存します。開いていた Scene の構成は元へ戻します。</summary>
        public static string Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Play Mode を終えてから作り直してください。");
            }
            string[] dirty = Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt)
                .Where(scene => scene.IsValid() && scene.isLoaded && scene.isDirty)
                .Select(scene => string.IsNullOrEmpty(scene.path) ? scene.name : scene.path)
                .ToArray();
            if (dirty.Length > 0)
            {
                throw new InvalidOperationException("未保存の変更がある Scene が開いているので止めました: " + string.Join(", ", dirty));
            }
            Shader faceShader = Shader.Find(FacePlaneShaderName);
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (faceShader == null || litShader == null)
            {
                throw new InvalidOperationException("Shader が見つかりません: face=" + (faceShader != null) + " lit=" + (litShader != null));
            }

            SceneSetup[] previousSetup = EditorSceneManager.GetSceneManagerSetup();
            bool restore = previousSetup.Length > 0 && previousSetup.All(setup => !string.IsNullOrEmpty(setup.path));
            string previousGuid = AssetDatabase.AssetPathToGUID(ScenePath);
            try
            {
                EnsureFolder(Path.GetDirectoryName(ScenePath)?.Replace('\\', '/'));
                EnsureFolder(GeneratedFolder);
                var assets = new Assets(litShader, faceShader);
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Populate(assets);
                if (!EditorSceneManager.SaveScene(scene, ScenePath))
                {
                    throw new IOException("Scene を保存できませんでした: " + ScenePath);
                }
                if (!string.IsNullOrEmpty(previousGuid) && AssetDatabase.AssetPathToGUID(ScenePath) != previousGuid)
                {
                    throw new IOException("作り直しで Scene の GUID が変わりました: " + ScenePath);
                }
                AssetDatabase.SaveAssets();
            }
            finally
            {
                if (restore) EditorSceneManager.RestoreSceneManagerSetup(previousSetup);
            }
            return "Built long triangle depth verification: " + ScenePath;
        }

        /// <summary>
        /// D05 を開き、主 Camera を Edit Mode で描いて PNG に保存します(Scene BRG で描く。見出しの文字は Play 中の UI なので写りません)。
        /// 保存先: Logs/OmniLongTriangleDepth/&lt;名前&gt;.png
        /// </summary>
        public static System.Collections.IEnumerator CaptureRoutine(string name, Action<string> done)
        {
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Camera camera = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Camera>(true))
                .FirstOrDefault(candidate => candidate.name == CameraName);
            if (camera == null) throw new InvalidOperationException("D05 の Camera がありません。作り直してください。");
            const int width = 1920, height = 1080;
            var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var readback = new Texture2D(width, height, TextureFormat.RGBA32, false, false);
            try
            {
                using (OmniVerificationEditorRoutine.SynchronousShaderCompilation())
                {
                    // Scene BRG の準備(BRG 版の Shader・材質の生成)と、最初の数枚の描画を待つ。
                    yield return OmniVerificationEditorRoutine.Frames(20);
                    RenderTexture previousTarget = camera.targetTexture, previousActive = RenderTexture.active;
                    try
                    {
                        camera.targetTexture = target;
                        camera.Render();
                        camera.Render();
                        RenderTexture.active = target;
                        readback.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                        readback.Apply(false, false);
                    }
                    finally
                    {
                        camera.targetTexture = previousTarget;
                        RenderTexture.active = previousActive;
                    }
                    string directory = Path.Combine("Logs", "OmniLongTriangleDepth");
                    Directory.CreateDirectory(directory);
                    string path = Path.Combine(directory, name + ".png");
                    File.WriteAllBytes(path, readback.EncodeToPNG());
                    done?.Invoke("captured " + Path.GetFullPath(path));
                }
            }
            finally
            {
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(readback);
            }
        }

        private sealed class Assets
        {
            public readonly Mesh Strip;
            public readonly Mesh Pillar;
            public readonly Material[] PillarMaterial, Ground, Round;

            public Assets(Shader lit, Shader face)
            {
                this.Strip = SaveMesh("D05_StripUnit", StripUnitMesh());
                Texture2D checker = SaveChecker();
                // 柱は Unity の立方体(面ごとの法線)。太陽の向きで面ごとに明るさが変わり、立体に見える。
                this.Pillar = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                this.PillarMaterial = Pair("Pillar", new Color(0.2f, 0.5f, 1f, 1f), lit, face, null, Vector2.one);
                this.Ground = Pair("Ground", Color.white, lit, face, checker, Vector2.one);
                this.Round = Pair("Round", new Color(0.92f, 0.92f, 0.88f, 1f), lit, face, null, Vector2.one);
            }
        }

        private static void Populate(Assets assets)
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.18f, 0.19f, 0.22f, 1f);

            var root = new GameObject(RootName);
            root.AddComponent<LogicalTransform>();
            LogicalTransform frame = CreateLogical(root.transform, FrameName);
            frame.LocalPosition = new L.Vector3(ParseScalar(FarFrameDistance), L.Scalar.Zero, L.Scalar.Zero);
            frame.SyncUnityTransform();

            var sun = new GameObject("Directional Light");
            sun.transform.SetParent(frame.transform, false);
            sun.transform.rotation = Quaternion.Euler(35f, -30f, 0f);
            Light light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;

            Camera camera = CreateCamera(frame.transform);
            var labels = new System.Collections.Generic.List<OmniVerificationSceneControls.ColumnLabel>();

            // 地面: 左右 2 枚のチェッカーの板(奥へ 100 km、格子は 1 m)。左が現方式、右が新方式。
            // 長い三角形の模様と、ほぼ真横から見る面の見本も兼ねる。
            const double groundLength = 1e5;
            for (int side = 0; side < 2; side++)
            {
                float x = side == 0 ? -GroundCenter : GroundCenter;
                CreateMeshObject(frame.transform, $"Ground {(side == 0 ? "current" : "new")}",
                    assets.Strip, assets.Ground[side], new Vector3(x, 0f, (float)(groundLength * 0.5) + 2f),
                    new Vector3(GroundWidth / 1.2f, (float)groundLength, 1f), Quaternion.Euler(90f, 0f, 0f));
                // 格子は 1 m ごと(奥行きの方向に 10 万回くり返す)。
                assets.Ground[side].SetTextureScale("_BaseMap", new Vector2(GroundWidth, (float)groundLength));
                labels.Add(new OmniVerificationSceneControls.ColumnLabel(
                    side == 0 ? "現方式(左の地面)" : "新方式(右の地面)",
                    side == 0 ? "Current (left ground)" : "New (right ground)",
                    CreateAnchor(frame.transform, $"Ground label {(side == 0 ? "current" : "new")}", new Vector3(x, -1.2f, 4f)),
                    "格子が等間隔で、近くの点光源の当たる位置が左右で同じか",
                    "Even checker; the point light falls at the same place on both sides"));
            }

            // 柱: 長さの違う四角い柱(1 km〜100 万 km)を、地面を貫くように立てる。陰影の付いた立体なので、距離と前後が分かる。
            // 正しい見え方: 柱は地面との交わりから上だけが見え、地面より下は地面に隠れる。手前の柱が奥の柱を隠す。
            // 崩れた見え方: 柱が地面や手前の物の上に描かれる(地面の下まで見える、奥の柱が手前に出る)。
            // カメラは柱の真ん中ではなく、下端から 4 分の 3 の高さにいる(EarthToMoon の 250 秒と同じ。真ん中だと崩れが出にくい)。
            for (int i = 0; i < StripLengths.Length; i++)
            {
                double length = StripLengths[i];
                string lengthText = LengthText(length, true), lengthEnglish = LengthText(length, false);
                // 奥ほど外側へ大きく開き、画面で柱どうしが重ならないようにする(カメラから見た向きがそれぞれ違う)。
                float z = PillarDepths[i];
                for (int side = 0; side < 2; side++)
                {
                    float x = (side == 0 ? -1f : 1f) * PillarOffsets[i];
                    CreateMeshObject(frame.transform, $"Pillar {lengthEnglish} {(side == 0 ? "current" : "new")}",
                        assets.Pillar, assets.PillarMaterial[side], new Vector3(x, EyeHeight - (float)(length * StripCameraOffset), z),
                        new Vector3(PillarWidth, (float)length, PillarWidth));
                    labels.Add(new OmniVerificationSceneControls.ColumnLabel(
                        (side == 0 ? "現方式 " : "新方式 ") + lengthText,
                        (side == 0 ? "Current " : "New ") + lengthEnglish,
                        CreateAnchor(frame.transform, $"Pillar label {lengthEnglish} {(side == 0 ? "current" : "new")}", new Vector3(x, 1.2f, z)),
                        "地面から上だけ見えれば正しい",
                        "Correct if only the part above the ground is visible"));
                }
            }

            // 手前: 丸い形(球・円柱、滑らかな法線)。面の境目に段差やちらつきが出ないか。
            CreateRound(frame.transform, PrimitiveType.Sphere, "Sphere", assets.Round, new Vector3(-4.2f, 1.2f, 40f), labels,
                "球", "Sphere", "面の境目に段差・欠けが無いか", "No steps or holes at face edges");
            CreateRound(frame.transform, PrimitiveType.Cylinder, "Cylinder", assets.Round, new Vector3(4.2f, 1.2f, 40f), labels,
                "円柱", "Cylinder", "側面の陰影がなめらかか", "Smooth shading on the side");

            var point = new GameObject("Point Light");
            point.transform.SetParent(frame.transform, false);
            point.transform.localPosition = new Vector3(0f, 0.8f, 6f);
            Light pointLight = point.AddComponent<Light>();
            pointLight.type = LightType.Point;
            pointLight.range = 8f;
            pointLight.intensity = 6f;
            pointLight.color = new Color(1f, 0.85f, 0.6f, 1f);

            OmniVerificationSceneControls controls = camera.GetComponent<OmniVerificationSceneControls>();
            controls.ConfigureLabels(Description, DescriptionEnglish, labels.ToArray());
        }

        private static void CreateRound(Transform frame, PrimitiveType type, string name, Material[] materials, Vector3 center,
            System.Collections.Generic.List<OmniVerificationSceneControls.ColumnLabel> labels,
            string japanese, string english, string detail, string detailEnglish)
        {
            for (int side = 0; side < 2; side++)
            {
                GameObject shape = GameObject.CreatePrimitive(type);
                shape.name = name + (side == 0 ? " current" : " new");
                Object.DestroyImmediate(shape.GetComponent<Collider>());
                shape.transform.SetParent(frame, false);
                LogicalTransform logical = shape.AddComponent<LogicalTransform>();
                logical.LocalPosition = FromFloat3(center + new Vector3(side == 0 ? -1.4f : 1.4f, 0f, 0f));
                logical.LocalScale = FromFloat3(Vector3.one * 2.4f);
                logical.SyncUnityTransform();
                shape.GetComponent<MeshRenderer>().sharedMaterial = materials[side];
                labels.Add(new OmniVerificationSceneControls.ColumnLabel(
                    (side == 0 ? "現方式 " : "新方式 ") + japanese, (side == 0 ? "Current " : "New ") + english,
                    shape.transform, detail, detailEnglish));
            }
        }

        private static Transform CreateAnchor(Transform frame, string name, Vector3 position)
        {
            LogicalTransform anchor = CreateLogical(frame, name);
            anchor.LocalPosition = FromFloat3(position);
            anchor.SyncUnityTransform();
            return anchor.transform;
        }

        private static GameObject CreateMeshObject(Transform frame, string name, Mesh mesh, Material material, Vector3 position, Vector3 scale,
            Quaternion? rotation = null)
        {
            LogicalTransform logical = CreateLogical(frame, name);
            logical.LocalPosition = FromFloat3(position);
            logical.LocalScale = FromFloat3(scale);
            if (rotation.HasValue)
            {
                Quaternion q = rotation.Value;
                if (!L.Quaternion.TryFromFloat4(q.x, q.y, q.z, q.w, out L.Quaternion value))
                {
                    throw new InvalidOperationException("向きを Logical へ変換できませんでした: " + name);
                }
                logical.LocalRotation = value;
            }
            logical.SyncUnityTransform();
            logical.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = logical.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            return logical.gameObject;
        }

        private static Camera CreateCamera(Transform frame)
        {
            var owner = new GameObject(CameraName) { tag = "MainCamera" };
            owner.transform.SetParent(frame, false);
            LogicalTransform logical = owner.AddComponent<LogicalTransform>();
            logical.LocalPosition = FromFloat3(new Vector3(0f, EyeHeight, 0f));
            logical.SyncUnityTransform();

            Camera camera = owner.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.03f, 0.04f, 0.07f, 1f);
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.03f;
            camera.farClipPlane = 1000f;
            camera.allowHDR = true;
            camera.allowMSAA = false;
            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            data.antialiasing = AntialiasingMode.None;
            RadialCamera radial = owner.AddComponent<RadialCamera>();
            radial.nearClip = L.ScalarField.FromString("0.03");
            radial.farClip = L.Scalar.MaxValue;
            OmniVerificationSceneControlsEditorUtility.Install(camera);
            RenderingRegressionSceneBuilder.InstallVerificationPipeline(camera);
            return camera;
        }

        private static string LengthText(double meters, bool japanese)
        {
            if (japanese && meters >= 1e7) return (meters / 1e7).ToString("#,0.##") + " 万 km";
            if (meters >= 1e3) return (meters / 1e3).ToString("#,0") + " km";
            return meters.ToString("0") + " m";
        }

        /// <summary>幅 1.2 m・長さ 1 m の板(長さ方向が +Y、表が -Z)。Logical の倍率で長さを伸ばします。</summary>
        private static Mesh StripUnitMesh()
        {
            var mesh = new Mesh { name = "D05_StripUnit" };
            mesh.vertices = new[]
            {
                new Vector3(-0.6f, -0.5f, 0f), new Vector3(0.6f, -0.5f, 0f),
                new Vector3(-0.6f, 0.5f, 0f), new Vector3(0.6f, 0.5f, 0f),
            };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.tangents = new[] { new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1), new Vector4(1, 0, 0, 1) };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh SaveMesh(string name, Mesh generated)
        {
            string path = GeneratedFolder + "/" + name + ".asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(generated, path);
                return generated;
            }
            existing.Clear();
            existing.vertices = generated.vertices;
            existing.normals = generated.normals;
            existing.tangents = generated.tangents;
            existing.uv = generated.uv;
            existing.triangles = generated.triangles;
            existing.RecalculateBounds();
            Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        private static Texture2D SaveChecker()
        {
            string path = GeneratedFolder + "/D05_Checker.png";
            if (!File.Exists(path))
            {
                var texture = new Texture2D(64, 64, TextureFormat.RGBA32, false);
                for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    bool dark = (x < 32) != (y < 32);
                    bool line = x == 0 || y == 0;
                    texture.SetPixel(x, y, line ? new Color(0.9f, 0.2f, 0.1f, 1f) : dark ? new Color(0.25f, 0.25f, 0.28f, 1f) : new Color(0.85f, 0.85f, 0.85f, 1f));
                }
                File.WriteAllBytes(path, texture.EncodeToPNG());
                Object.DestroyImmediate(texture);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Bilinear;
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>現方式(URP Lit)と新方式(検証用 FacePlaneLit)の同じ値の材質の組を作ります。[0] が現方式、[1] が新方式。</summary>
        private static Material[] Pair(string name, Color color, Shader lit, Shader face, Texture2D texture, Vector2 tiling)
        {
            return new[]
            {
                SaveMaterial("D05_" + name + "_Current", lit, color, texture, tiling),
                SaveMaterial("D05_" + name + "_FacePlane", face, color, texture, tiling),
            };
        }

        private static Material SaveMaterial(string name, Shader shader, Color color, Texture2D texture, Vector2 tiling)
        {
            string path = GeneratedFolder + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name, enableInstancing = true };
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0.3f);
            material.SetTexture("_BaseMap", texture);
            material.SetTextureScale("_BaseMap", tiling);
            material.SetFloat("_Cull", 0f);
            EditorUtility.SetDirty(material);
            return material;
        }

        private static LogicalTransform CreateLogical(Transform parent, string name)
        {
            var owner = new GameObject(name);
            owner.transform.SetParent(parent, false);
            return owner.AddComponent<LogicalTransform>();
        }

        private static L.Scalar ParseScalar(string text)
        {
            if (!L.Scalar.TryParse(text, out L.Scalar value))
            {
                throw new InvalidOperationException("Logical の値にできません: " + text);
            }
            return value;
        }

        private static L.Vector3 FromFloat3(Vector3 value)
        {
            if (!L.Vector3.TryFromFloat3(value, out L.Vector3 result))
            {
                throw new InvalidOperationException("Logical の値にできません: " + value);
            }
            return result;
        }

        private static void EnsureFolder(string path)
        {
            if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
