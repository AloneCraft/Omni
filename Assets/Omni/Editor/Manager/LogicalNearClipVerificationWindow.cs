using System.Collections.Generic;
using Omni;
using Omni.Core;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 論理 Near Clip を 1 画面で確認するための検証ツールです。
    /// <para>
    /// 「手前・境界上・奥」「画面中央・端・四隅」「Near を横切るメッシュ」を一度に置き、
    /// 実際に効いている値（論理 Near / 描画空間 near / クリップ方式 / 対象カメラ / 線形か対数域か）を
    /// 並べて表示します。プリセットで 1m〜1nm を切り替え、Perspective と Orthographic も切り替えます。
    /// </para>
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>置くのは「論理位置の写像先」です。</b>放射写像は方向を厳密に保存し距離だけを写すので、
    /// 論理位置 <c>u·d</c> の頂点は必ず描画位置 <c>u·map(d)</c> へ着地します。ここではその着地点へ
    /// 直接プローブを置くため、Radial 生成マテリアル（環境依存）が無くても仕様どおりの位置関係を
    /// 目で確認できます。写像は唯一の正本 <see cref="RadialSettings.TryMapDistance"/> を使います。
    /// </para>
    /// <para>
    /// 生成物はすべて <see cref="HideFlags.DontSave"/> です。シーンへ保存されないので、検証中に
    /// 誤って保存してもプロジェクトを汚しません。
    /// </para>
    /// <para>
    /// ピクセル単位の合否判定はこのツールではなく <c>LogicalNearClipRenderTests</c> が行います
    /// （判定はテストに一元化し、ここは目視と実値の確認に徹します）。下の
    /// 「Run Render Verification Tests」から Test Runner を開けます。
    /// </para>
    /// </remarks>
    internal sealed class LogicalNearClipVerificationWindow : EditorWindow
    {
        /// <summary>生成物のルート名です。既存を作り直すときの目印にもなります。</summary>
        private const string RootName = "OmniLogicalNearClipVerification";

        /// <summary>プローブの見かけの大きさ（写像後距離に対する比）です。</summary>
        private const float ProbeSizeRatio = 0.06f;

        /// <summary>画面端プローブを画面内へ収めるための内側寄せ率です。</summary>
        private const float ScreenInset = 0.8f;

        /// <summary>LogicalScalarへ直接変換できる、カルチャ非依存の論理 Near プリセットです。</summary>
        private static readonly (string Label, string Value)[] Presets =
        {
            ("1 m", "1"),
            ("1 mm", "1e-3"),
            ("1 um", "1e-6"),
            ("100 nm", "1e-7"),
            ("10 nm", "1e-8"),
            ("1 nm", "1e-9"),
        };

        /// <summary>論理 view depth を N の何倍にするかの並びです。手前・境界・奥を覆います。</summary>
        private static readonly (string Label, float Ratio, Color Color)[] DepthSteps =
        {
            ("0.5N", 0.5f, new Color(1.0f, 0.25f, 0.25f)),
            ("N-eps", 1.0f - 1.0e-3f, new Color(1.0f, 0.6f, 0.2f)),
            ("N+eps", 1.0f + 1.0e-3f, new Color(0.4f, 1.0f, 0.4f)),
            ("2N", 2.0f, new Color(0.4f, 0.8f, 1.0f)),
            ("10N", 10.0f, new Color(0.8f, 0.6f, 1.0f)),
        };

        private RadialCamera m_Driver;
        private Vector2 m_Scroll;

        [MenuItem("Tools/Omni/Logical Near Clip Verification")]
        private static void Open()
        {
            GetWindow<LogicalNearClipVerificationWindow>(false, "Logical Near Clip", true);
        }

        private void OnEnable()
        {
            this.m_Driver = ResolveDefaultDriver();
        }

        private void OnGUI()
        {
            this.m_Scroll = EditorGUILayout.BeginScrollView(this.m_Scroll);

            this.m_Driver = (RadialCamera)EditorGUILayout.ObjectField(
                OmniL10n.Tr("Target Camera"), this.m_Driver, typeof(RadialCamera), true);

            if (this.m_Driver == null)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "Assign a RadialCamera. Its logical Near Clip is what this tool verifies."),
                    MessageType.Info);
                EditorGUILayout.EndScrollView();
                return;
            }

            var camera = this.m_Driver.GetComponent<Camera>();
            if (camera == null)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr("The RadialCamera has no sibling Camera."), MessageType.Warning);
                EditorGUILayout.EndScrollView();
                return;
            }

            this.DrawPresets();
            EditorGUILayout.Space();
            DrawProjectionToggle(camera);
            EditorGUILayout.Space();
            this.DrawDiagnostics(camera);
            EditorGUILayout.Space();
            this.DrawBuildControls(camera);

            EditorGUILayout.EndScrollView();
        }

        private void DrawPresets()
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Logical Near Presets"), EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = 0; i < Presets.Length; i++)
                {
                    if (!GUILayout.Button(Presets[i].Label))
                    {
                        continue;
                    }

                    if (!LogicalScalar.TryParse(Presets[i].Value, out LogicalScalar preset))
                    {
                        continue;
                    }

                    Undo.RecordObject(this.m_Driver, "Set Logical Near Clip");
                    this.m_Driver.nearClip = preset;
                    EditorUtility.SetDirty(this.m_Driver);
                    this.Rebuild();
                }
            }

            LogicalScalar current = this.m_Driver.EffectiveNearClip;
            string currentText = current.ToString();
            string editedText = EditorGUILayout.DelayedTextField(
                OmniL10n.Tr("Logical Near Clip"), currentText);
            if (editedText != currentText &&
                LogicalScalar.TryParse(editedText, out LogicalScalar logicalNearValue))
            {
                Undo.RecordObject(this.m_Driver, "Set Logical Near Clip");
                this.m_Driver.nearClip = logicalNearValue;
                EditorUtility.SetDirty(this.m_Driver);
                this.Rebuild();
            }
        }

        private static void DrawProjectionToggle(Camera camera)
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Projection"), EditorStyles.boldLabel);
            bool orthographic = EditorGUILayout.Toggle(
                OmniL10n.Tr("Orthographic"), camera.orthographic);
            if (orthographic != camera.orthographic)
            {
                Undo.RecordObject(camera, "Toggle Projection");
                camera.orthographic = orthographic;
                EditorUtility.SetDirty(camera);
            }
        }

        /// <summary>
        /// 実際に効いている値を並べます。設定値ではなく<b>今フレーム適用された値</b>を優先します。
        /// </summary>
        private void DrawDiagnostics(Camera camera)
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Diagnostics"), EditorStyles.boldLabel);

            LogicalScalar logicalNear = this.m_Driver.EffectiveNearClip;
            RadialSettings settings = RadialSettings.FromDriver(this.m_Driver);
            bool resolved = TryResolveCosMinAngle(camera, in logicalNear, out float cosMinAngle);
            bool hardwarePlaneMatchesLogical = camera.orthographic ||
                (resolved &&
                    LogicalNearClipMath.IsLinearNearPlaneRegime(in settings, in logicalNear, cosMinAngle));

            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Target Camera ID"), camera.GetEntityId().ToString());
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Logical Near Clip"), FormatMeters(logicalNear));
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Camera Near Clip (render space)"), FormatMeters(camera.nearClipPlane));
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Render-space Near In Use"),
                    FormatMeters(this.ResolveRenderNear(camera, in settings, in logicalNear, cosMinAngle, hardwarePlaneMatchesLogical, resolved)));
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Clip Method"), DescribeClipMethod(camera, hardwarePlaneMatchesLogical, resolved));
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Region At Near"), DescribeRegion(in settings, in logicalNear, camera));
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Clip Enabled"),
                    this.m_Driver.enabled && RadialGlobalRenderSystem.WarpEnabled
                        ? OmniL10n.Tr("Yes")
                        : OmniL10n.Tr("No (warp disabled or driver disabled)"));
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Removal Path"),
                    OmniL10n.Tr(
                        "fully-in-front Renderers: CPU culling / crossing meshes: hardware near plane"));

                if (!hardwarePlaneMatchesLogical && resolved &&
                    LogicalNearClipMath.TryGetCenterUnderClipRatio(
                        in settings, in logicalNear, cosMinAngle, out float underClip))
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("Center Under-clip"),
                        (underClip * 100f).ToString("0.####") + "%");
                }
            }

            if (OmniCullingDebug.TryGetLastFrameLogicalNearClip(
                    camera, out OmniLogicalNearClip record) && record.Resolved)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "Last rendered frame: logical Near {0} m, render near {1:G6}, {2}.",
                        record.LogicalNear.ToString(), record.RenderNear,
                        record.HardwarePlaneMatchesLogical
                            ? OmniL10n.Tr("plane matches logical boundary")
                            : OmniL10n.Tr("conservative")),
                    MessageType.None);
            }
        }

        private void DrawBuildControls(Camera camera)
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Verification Objects"), EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "Probes are placed at the render-space image of each logical view depth, so what " +
                    "you see follows the specification. Green (N+eps) must be visible " +
                    "everywhere including the four corners; orange (N-eps) and red (0.5N) must not."),
                MessageType.Info);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(OmniL10n.Tr("Build / Rebuild")))
                {
                    this.Rebuild();
                }

                if (GUILayout.Button(OmniL10n.Tr("Remove")))
                {
                    DestroyExistingRoot();
                }
            }

            if (GUILayout.Button(OmniL10n.Tr("Run Render Verification Tests")))
            {
                EditorApplication.ExecuteMenuItem("Window/General/Test Runner");
                Debug.Log(OmniL10n.Tr(
                    "[Omni] Run the LogicalNearClip* fixtures in Omni.Manager.Tests. " +
                    "They assert the boundary with pixel coverage, so they need a GPU " +
                    "(do not pass -nographics)."));
            }

            if (camera.orthographic)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "Orthographic uses identity warp, so probe positions equal logical positions " +
                        "and the near plane matches the logical boundary by construction."),
                    MessageType.None);
            }
        }

        private float ResolveRenderNear(
            Camera camera, in RadialSettings settings, in LogicalScalar logicalNear,
            float cosMinAngle, bool hardwarePlaneMatchesLogical, bool resolved)
        {
            if (camera.orthographic)
            {
                return logicalNear.TryToFloat(out float near) ? near : 0f;
            }

            if (hardwarePlaneMatchesLogical || !resolved)
            {
                return camera.nearClipPlane;
            }

            return LogicalNearClipMath.TryGetSafeRenderNear(
                in settings, in logicalNear, cosMinAngle, out float safeRenderNear)
                ? safeRenderNear
                : camera.nearClipPlane;
        }

        private static string DescribeClipMethod(Camera camera, bool hardwarePlaneMatchesLogical, bool resolved)
        {
            if (!resolved)
            {
                return OmniL10n.Tr("- (cannot be resolved with this configuration)");
            }

            if (camera.orthographic)
            {
                return OmniL10n.Tr("Orthographic projection near (matches logical near, identity warp)");
            }

            return hardwarePlaneMatchesLogical
                ? OmniL10n.Tr("Hardware near plane (matches logical near inside the identity range)")
                : OmniL10n.Tr("Hardware near plane at safe render near (conservative, never over-clips)");
        }

        /// <summary>
        /// 論理 Near 近傍が写像の線形域と対数域のどちらに入っているかを返します。
        /// </summary>
        private static string DescribeRegion(
            in RadialSettings settings, in LogicalScalar logicalNear, Camera camera)
        {
            if (camera.orthographic)
            {
                return OmniL10n.Tr("identity (no radial warp in orthographic)");
            }

            if (settings.Mode != RadialMode.ThresholdLinearLog)
            {
                return OmniL10n.Tr("logarithmic (SmoothLinearLog has no identity range)");
            }

            // 画面中央（cosMinAngle=1）が線形域に入っているかどうかで判定する。
            // 四隅まで含めた保証は「Clip Method」側（hardwarePlaneMatchesLogical）が担う。
            return LogicalNearClipMath.IsLinearNearPlaneRegime(in settings, in logicalNear, 1f)
                ? OmniL10n.Tr("linear (identity)")
                : OmniL10n.Tr("logarithmic");
        }

        private static bool TryResolveCosMinAngle(
            Camera camera, in LogicalScalar logicalNear, out float cosMinAngle)
        {
            if (camera.orthographic)
            {
                return LogicalNearClipMath.TryGetOrthographicCosMinAngle(
                    in logicalNear, camera.orthographicSize, camera.aspect, out cosMinAngle);
            }

            return LogicalNearClipMath.TryGetPerspectiveCosMinAngle(
                camera.fieldOfView, camera.aspect, out cosMinAngle);
        }

        /// <summary>
        /// 検証用のプローブ一式を組み立て直します。
        /// </summary>
        private void Rebuild()
        {
            DestroyExistingRoot();

            var camera = this.m_Driver != null ? this.m_Driver.GetComponent<Camera>() : null;
            if (camera == null)
            {
                return;
            }

            RadialSettings settings = RadialSettings.FromDriver(this.m_Driver);
            LogicalScalar logicalNear = this.m_Driver.EffectiveNearClip;

            var root = new GameObject(RootName) { hideFlags = HideFlags.DontSave };
            root.transform.SetPositionAndRotation(
                camera.transform.position, camera.transform.rotation);

            foreach (Vector3 direction in ScreenSampleDirections(camera))
            {
                for (int i = 0; i < DepthSteps.Length; i++)
                {
                    (string label, float ratio, Color color) = DepthSteps[i];
                    if (LogicalScalar.TryFromFloat(ratio, out LogicalScalar logicalRatio) &&
                        LogicalScalar.TryMultiply(
                            in logicalNear, in logicalRatio, out LogicalScalar logicalViewDepth))
                    {
                        this.CreateProbe(
                            root, camera, in settings, direction,
                            in logicalViewDepth, label, color);
                    }
                }
            }

            this.CreateCrossingTriangle(root, camera, in settings, in logicalNear);
            this.CreateCrossingCube(root, camera, in settings, in logicalNear);

            Selection.activeGameObject = root;
        }

        private void CreateProbe(
            GameObject root, Camera camera, in RadialSettings settings,
            Vector3 localDirection, in LogicalScalar logicalViewDepth, string label, Color color)
        {
            Vector3 normalizedLocal = localDirection.normalized;
            float cosAngle = normalizedLocal.z;
            if (!(cosAngle > 0f) || !(logicalViewDepth > LogicalScalar.Zero))
            {
                return;
            }

            // 前方成分が logicalViewDepth になる論理距離。放射距離ではないことが要点。
            LogicalScalar logicalDistance;
            if (camera.orthographic)
            {
                logicalDistance = logicalViewDepth;
            }
            else if (!LogicalScalar.TryFromFloat(cosAngle, out LogicalScalar logicalCosAngle) ||
                !LogicalScalar.TryDivide(
                    in logicalViewDepth, in logicalCosAngle, out logicalDistance))
            {
                return;
            }

            if (!TryGetRenderDistance(camera, in settings, in logicalDistance, out float mappedDistance))
            {
                return;
            }

            var probe = GameObject.CreatePrimitive(PrimitiveType.Quad);
            probe.name = $"Probe {label}";
            probe.hideFlags = HideFlags.DontSave;
            DestroyImmediate(probe.GetComponent<Collider>());
            probe.transform.SetParent(root.transform, false);

            if (camera.orthographic)
            {
                // 平行投影は恒等ワープなので、横方向は画面内へ収まるようビュー矩形で置きます。
                float halfHeight = camera.orthographicSize;
                probe.transform.localPosition = new Vector3(
                    normalizedLocal.x / Mathf.Max(normalizedLocal.z, 1.0e-6f) * halfHeight * camera.aspect * ScreenInset,
                    normalizedLocal.y / Mathf.Max(normalizedLocal.z, 1.0e-6f) * halfHeight * ScreenInset,
                    mappedDistance);
                probe.transform.localScale = Vector3.one * (halfHeight * ProbeSizeRatio * 2f);
            }
            else
            {
                probe.transform.localPosition = normalizedLocal * mappedDistance;
                probe.transform.localScale = Vector3.one * (mappedDistance * ProbeSizeRatio);
            }

            probe.transform.localRotation = Quaternion.identity;
            ApplyMaterial(probe, color);
        }

        /// <summary>
        /// 論理 Near 平面を斜めに横切る大きな三角形です。部分クリップの確認に使います。
        /// </summary>
        private void CreateCrossingTriangle(
            GameObject root, Camera camera, in RadialSettings settings, in LogicalScalar logicalNear)
        {
            if (!TryGetRenderDistance(camera, in settings, in logicalNear, out float mappedNear))
            {
                return;
            }

            var mesh = new Mesh { name = "Omni Near Crossing Triangle", hideFlags = HideFlags.DontSave };
            float span = mappedNear * 2.5f;
            mesh.vertices = new[]
            {
                new Vector3(-span, -span * 0.6f, mappedNear * 0.4f),
                new Vector3(span, -span * 0.6f, mappedNear * 0.4f),
                new Vector3(0f, span * 0.6f, mappedNear * 2.2f),
            };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.RecalculateBounds();

            var triangle = new GameObject("Crossing Triangle") { hideFlags = HideFlags.DontSave };
            triangle.transform.SetParent(root.transform, false);
            triangle.AddComponent<MeshFilter>().sharedMesh = mesh;
            triangle.AddComponent<MeshRenderer>();
            ApplyMaterial(triangle, new Color(1f, 1f, 0.35f));
        }

        /// <summary>論理 Near 平面を跨ぐ立方体です。部分クリップの断面を確認します。</summary>
        private void CreateCrossingCube(
            GameObject root, Camera camera, in RadialSettings settings, in LogicalScalar logicalNear)
        {
            if (!TryGetRenderDistance(camera, in settings, in logicalNear, out float mappedNear))
            {
                return;
            }

            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Crossing Cube";
            cube.hideFlags = HideFlags.DontSave;
            DestroyImmediate(cube.GetComponent<Collider>());
            cube.transform.SetParent(root.transform, false);
            cube.transform.localPosition = new Vector3(0f, 0f, mappedNear);
            cube.transform.localScale = Vector3.one * (mappedNear * 0.9f);
            cube.transform.localRotation = Quaternion.Euler(25f, 35f, 0f);
            ApplyMaterial(cube, new Color(0.6f, 1f, 0.9f));
        }

        private static bool TryGetRenderDistance(
            Camera camera, in RadialSettings settings, in LogicalScalar logicalDistance, out float mapped)
        {
            if (camera.orthographic)
            {
                return logicalDistance.TryToFloat(out mapped) && IsUsable(mapped);
            }

            return settings.TryMapDistance(in logicalDistance, out mapped) && IsUsable(mapped);
        }

        private static bool IsUsable(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f && value < 1.0e15f;
        }

        private static void ApplyMaterial(GameObject target, Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null)
            {
                return;
            }

            var material = new Material(shader)
            {
                name = "Omni Near Clip Probe",
                hideFlags = HideFlags.DontSave,
            };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Cull", (float)CullMode.Off);

            var renderer = target.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
        }

        /// <summary>画面中央・上下左右端・四隅に対応するカメラローカル方向です。</summary>
        private static IEnumerable<Vector3> ScreenSampleDirections(Camera camera)
        {
            float tangentVertical = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float tangentHorizontal = tangentVertical * camera.aspect;
            float[] offsets = { -ScreenInset, 0f, ScreenInset };
            foreach (float y in offsets)
            {
                foreach (float x in offsets)
                {
                    yield return new Vector3(
                        x * tangentHorizontal, y * tangentVertical, 1f).normalized;
                }
            }
        }

        private static void DestroyExistingRoot()
        {
            GameObject existing = GameObject.Find(RootName);
            while (existing != null)
            {
                DestroyImmediate(existing);
                existing = GameObject.Find(RootName);
            }
        }

        private static RadialCamera ResolveDefaultDriver()
        {
            Camera main = Camera.main;
            if (main != null && main.TryGetComponent(out RadialCamera driver))
            {
                return driver;
            }

            return FindAnyObjectByType<RadialCamera>();
        }

        private static string FormatMeters(in LogicalScalar meters)
        {
            return meters.ToString() + "m";
        }

        private static string FormatMeters(float meters)
        {
            if (float.IsNaN(meters) || float.IsInfinity(meters))
            {
                return "-";
            }

            float absolute = Mathf.Abs(meters);
            if (absolute != 0f && (absolute < 1.0e-4f || absolute >= 1.0e6f))
            {
                return meters.ToString("0.####e+0") + "m";
            }

            return meters.ToString("0.######") + "m";
        }
    }
}
