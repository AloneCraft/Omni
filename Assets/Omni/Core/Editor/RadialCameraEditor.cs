using Omni;
using Omni.Core;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// <see cref="RadialCamera"/> のインスペクタです。
    /// <para>
    /// 写像は Smooth Log ひとつだけで（<c>d' = S·log2(1 + d·M/S)</c>、S = <see cref="RadialSettings.RadialScale"/> = 1）、
    /// 曲線・S・線形半径の設定はありません。編集できるのは論理 Near／Far だけで、View Scale M は
    /// <c>Camera の Near ÷ 論理 Near</c> で決まります。式の根拠は <c>Assets/Omni/Core/Runtime/Sharders/RadialWarp.hlsl</c> と
    /// <see cref="RadialSettings"/> の距離写像APIです。写像を変更したら HelpBox の文言も合わせて直してください。
    /// </para>
    /// </summary>
    [CustomEditor(typeof(RadialCamera))]
    [CanEditMultipleObjects]
    public sealed class RadialCameraEditor : UnityEditor.Editor
    {
        private SerializedProperty m_NearClip;
        private SerializedProperty m_FarClip;
        private static readonly Omni.Logical.Scalar ObservableUniverseDiameter =
            Omni.Logical.ScalarField.FromString("879847933950014400000000000");

        // GUIContentはTr()結果を含むためstatic readonlyにせず、参照のたびに組み立てる
        // プロパティにする（固定キャッシュすると言語切替に追随しない）。
        /// <summary>
        /// 圧縮設定元であるRadialCamera自身が保持する論理Near/Farです。
        /// Scene View Overlayには重複した編集・表示欄を設けません。
        /// </summary>
        internal static GUIContent k_ClippingPlanes => OmniL10n.TrContent(
            "Clipping Planes",
            "The range of logical distance that is rendered. The unit is logical meters; this is " +
            "separate from the Camera's Clipping Planes (render space).");

        internal static GUIContent k_NearClip => OmniL10n.TrContent(
            "Near",
            "The logical distance represented by the Camera's Near Clip plane. Smaller values " +
            "magnify nearby objects more (View Scale M = Camera's Near Clip Plane ÷ this value).");

        internal static GUIContent k_FarClip => OmniL10n.TrContent(
            "Far",
            "The upper bound of the logical distance that is rendered. Targets beyond this are " +
            "culled. Because logarithmic compression folds infinity into a finite render distance, " +
            "without an upper bound \"how far can you see\" would be decided by an internal value " +
            "nobody specified.");

        private void OnEnable()
        {
            m_NearClip = serializedObject.FindProperty("nearClip");
            m_FarClip = serializedObject.FindProperty("farClip");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            DrawCurveDescription();
            EditorGUILayout.Space();
            DrawViewScaleContract();
            EditorGUILayout.Space();
            DrawClippingPlanesSection();

            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>写像の式と、その直感的な説明を出します。</summary>
        private static void DrawCurveDescription()
        {
            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "Distance is compressed logarithmically and smoothly, from near the origin.\n\n" +
                    "d' = S × log2(1 + d × M / S),  S = 1\n\n" +
                    "There is no linear region and no curve or S setting: even nearby objects are mapped " +
                    "through the curve, so mistakes in handling the mapping show up close to the camera. " +
                    "Compression starts at a logical distance of about S / M; adjust it through M " +
                    "(the logical Near)."),
                MessageType.None);
        }

        /// <summary>MとSの意味をモードやFoldoutに依存せず常時表示します。</summary>
        private static void DrawViewScaleContract()
        {
            string text = string.Join("\n", new[]
            {
                OmniL10n.Tr("M is derived automatically: M = Camera Near Clip ÷ Logical Near Clip."),
                OmniL10n.Tr("M multiplies logical distance before the curve is applied (M-inside); it is not a serialized input."),
                OmniL10n.Tr("The slope near the origin is M / ln(2); even M = 1 does not make the curve an identity transform."),
                OmniL10n.Tr("SetIdentityViewScale() only sets the additional input multiplier to one; it does not disable Smooth curve distortion."),
            });
            EditorGUILayout.HelpBox(text, MessageType.Info);
        }

        /// <summary>
        /// 描く論理距離の範囲（Near / Far）です。Unity Camera の Clipping Planes と同じ並びにします。
        /// </summary>
        /// <remarks>
        /// Unity Camera の Clipping Planes は「1つのラベルの下に Near / Far を縦に並べる」形なので、
        /// それに揃えます。行の分割は <see cref="Omni.Editor.Omni.Logical.TransformEditor"/> と同じ
        /// <c>EditorGUI.PrefixLabel</c> + <c>indentLevel = 0</c> + <c>labelWidth</c> 退避/復元の
        /// イディオムで行います。
        /// </remarks>
        private void DrawClippingPlanesSection()
        {
            DrawClippingPlaneRow(k_ClippingPlanes, k_NearClip, m_NearClip);
            DrawClippingPlaneRow(GUIContent.none, k_FarClip, m_FarClip);
            if (GUILayout.Button(OmniL10n.Tr("Set Logical Far to 93 Billion Light-years")))
            {
                var limbs = m_FarClip.FindPropertyRelative("m_Limbs");
                Omni.Logical.ScalarFieldDrawer.WriteValue(limbs, ObservableUniverseDiameter);
            }

            WarnIfNotPositiveDistance(m_NearClip, k_NearClip.text);
            WarnIfNotPositiveDistance(m_FarClip, k_FarClip.text);
            WarnIfFarNotBeyondNear();

            if (serializedObject.isEditingMultipleObjects)
            {
                return;
            }

            WarnIfNearClipRequiresConservativePlane();

            EditorGUILayout.Space();
            DrawViewScaleDiagnostics();
        }

        private static void DrawClippingPlaneRow(
            GUIContent prefix, GUIContent subLabel, SerializedProperty property)
        {
            Rect rowRect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
            Rect fieldRect = EditorGUI.PrefixLabel(rowRect, prefix);

            float savedLabelWidth = EditorGUIUtility.labelWidth;
            int savedIndentLevel = EditorGUI.indentLevel;

            // PrefixLabelで確保した矩形の中に描くので、追加のインデントは付けません。
            EditorGUI.indentLevel = 0;
            EditorGUIUtility.labelWidth = 34f;
            EditorGUI.PropertyField(fieldRect, property, subLabel);
            EditorGUIUtility.labelWidth = savedLabelWidth;
            EditorGUI.indentLevel = savedIndentLevel;
        }

        /// <summary>FarがNear以下だと描くべき範囲が消えるため、原因が分かる形で警告します。</summary>
        private void WarnIfFarNotBeyondNear()
        {
            if (m_NearClip.hasMultipleDifferentValues || m_FarClip.hasMultipleDifferentValues)
            {
                return;
            }

            Omni.Logical.Scalar logicalNear = ReadDistance(m_NearClip);
            Omni.Logical.Scalar logicalFar = ReadDistance(m_FarClip);
            if (logicalFar > logicalNear)
            {
                return;
            }

            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "Far must be greater than Near. With the current settings, the rendered logical " +
                    "distance range is empty."),
                MessageType.Warning);
        }

        /// <summary>
        /// Fractional Bits・実効View Scale・論理Near Clipなど、実際に効いている値を一覧表示します。
        /// Mが巨大でも壊れないよう、生のMではなく必ずlog2(M)やTryUnmapDistance経由で表示します。
        /// </summary>
        private void DrawViewScaleDiagnostics()
        {
            var driver = target as RadialCamera;
            if (driver == null)
            {
                return;
            }

            var camera = driver.GetComponent<Camera>();
            RadialSettings settings = RadialSettings.FromDriver(driver);

            EditorGUILayout.LabelField(OmniL10n.Tr("Diagnostics"), EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Fractional Bits"), Omni.Logical.Precision.FractionalBits.ToString());
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Minimum Fixed-Point Unit"),
                    $"2^-{(Omni.Logical.Precision.FractionalBits)}m");

                // View Scale は無次元の倍率なので、メートル表記にはしません。
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("View Scale (M)"), FormatScaleFromLog2(driver.EffectiveLog2ViewScale));
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("log2(View Scale)"), driver.EffectiveLog2ViewScale.ToString("0.######"));
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("View Scale Source"),
                    OmniL10n.Tr("M = Camera Near ÷ Logical Near"));

                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Camera Near Clip"), camera != null ? FormatMeters(camera.nearClipPlane) : "-");
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Logical Near"), FormatMeters(driver.EffectiveNearClip));
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Camera Far Clip"), camera != null ? FormatMeters(camera.farClipPlane) : "-");

                // Camera の実クリップ面が論理距離で何mに当たるかです。ここが設定した
                // Near / Far と食い違っていると、設定より手前で切れます。
                DrawUnmappedDistance(settings, camera, camera != null ? camera.nearClipPlane : 0f,
                    OmniL10n.Tr("Logical Distance of Camera Near Clip"));
                DrawUnmappedDistance(settings, camera, camera != null ? camera.farClipPlane : 0f,
                    OmniL10n.Tr("Logical Distance of Camera Far Clip"));

                DrawNearClipDiagnostics(driver, camera, in settings);

                if (camera != null && !camera.orthographic &&
                    Omni.RadialGlobalRenderSystem.TryGetRadialFarRequirement(
                        driver, out float requiredRenderFar))
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("Automatic Render Far (Base)"), FormatMeters(requiredRenderFar));
                }
                else
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("Automatic Render Far (Base)"),
                        OmniL10n.Tr("- (cannot be mapped with this configuration)"));
                }
                if (driver.enabled && camera != null && !camera.orthographic &&
                    Omni.Logical.OmniCullingDebug.TryGetLastFrameProjectionClip(camera, out var projectionClip) &&
                    projectionClip.Overridden)
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("Applied Render Far (Last Frame)"), FormatMeters(projectionClip.AppliedFar));
                }

                // 圧縮が始まる論理距離（約 S / M）。
                if (Omni.Logical.Scalar.TryFromFloat(RadialSettings.RadialScale, out Omni.Logical.Scalar radialScale) &&
                    RadialSettings.TryScaleByLog2(
                        radialScale, -driver.EffectiveLog2ViewScale, out Omni.Logical.Scalar onset))
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("Logical Distance Where Compression Starts (S / M)"), FormatMeters(onset));
                }
                EditorGUILayout.ObjectField(OmniL10n.Tr("Active Camera"), camera, typeof(Camera), true);
            }
        }

        /// <summary>
        /// 論理 Near 平面が実際にどう実現されているかを表示します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>Camera.nearClipPlane</c> は<b>描画空間</b>の距離で、<see cref="RadialCamera.nearClip"/> は
        /// <b>論理空間</b>の距離です。両者は M で結ばれた別次元の値なので、片方をもう片方だと
        /// 誤解すると「設定した距離で切れない」という原因不明の症状になります。ここでは
        /// 「実際に投影行列へ入る near」と「それが厳密な平面か」を並べて出し、
        /// 推測せずに読めるようにします。
        /// </para>
        /// <para>
        /// Clip Regime が Conservative のとき、過剰クリップは起きませんが画面中央でわずかに
        /// 過小クリップ（＝ Near より手前が残る）します。その量が Center Under-clip です。
        /// </para>
        /// </remarks>
        private void DrawNearClipDiagnostics(
            RadialCamera driver, Camera camera, in RadialSettings settings)
        {
            if (m_NearClip.hasMultipleDifferentValues)
            {
                return;
            }

            Omni.Logical.Scalar logicalNear = driver.EffectiveNearClip;
            bool orthographic = camera != null && camera.orthographic;
            bool resolved = false;
            float cosMinAngle = 0f;
            if (camera != null)
            {
                if (orthographic)
                {
                    resolved = Omni.Logical.NearClipMath.TryGetOrthographicCosMinAngle(
                        in logicalNear, camera.orthographicSize, camera.aspect, out cosMinAngle);
                }
                else
                {
                    resolved = Omni.Logical.NearClipMath.TryGetPerspectiveCosMinAngle(
                        camera.fieldOfView, camera.aspect, out cosMinAngle);
                }
            }

            if (!resolved)
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Logical Near Clip Plane"),
                    OmniL10n.Tr("- (cannot be resolved with this configuration)"));
                return;
            }

            // 平行投影は放射ワープを通らないので、写像の非線形性そのものが存在せず常に厳密です。
            // 透視投影では Smooth Log が Near 近傍も圧縮するため、常に安全側の近似（Conservative）です。
            bool hardwarePlaneMatches = orthographic;

            float renderNear;
            bool renderNearResolved = true;
            if (orthographic)
            {
                renderNearResolved = logicalNear.TryToFloat(out renderNear);
            }
            else if (!Omni.Logical.NearClipMath.TryGetSafeRenderNear(
                         in settings, in logicalNear, cosMinAngle, out renderNear))
            {
                renderNear = camera.nearClipPlane;
            }

            EditorGUILayout.LabelField(
                OmniL10n.Tr("Logical Near Clip Plane"), FormatMeters(logicalNear));
            EditorGUILayout.LabelField(
                OmniL10n.Tr("Safe Render Near (internal)"),
                renderNearResolved ? FormatMeters(renderNear) : OmniL10n.Tr("- (outside float render range)"));
            EditorGUILayout.LabelField(
                OmniL10n.Tr("Clip Regime"),
                hardwarePlaneMatches
                    ? OmniL10n.Tr("Hardware plane matches Logical")
                    : OmniL10n.Tr("Conservative"));
            EditorGUILayout.LabelField(
                OmniL10n.Tr("Frustum Corner cos"), cosMinAngle.ToString("0.######"));

            if (hardwarePlaneMatches)
            {
                return;
            }

            if (Omni.Logical.NearClipMath.TryGetCenterUnderClipRatio(
                    in settings, in logicalNear, cosMinAngle, out float underClipRatio))
            {
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Center Under-clip"), (underClipRatio * 100f).ToString("0.####") + "%");
            }
        }

        /// <summary>
        /// 透視投影では論理 Near 平面がハードウェアの平面と一致しないことを説明します。
        /// </summary>
        /// <remarks>
        /// 「切れ方が仕様と違う」と感じたときに、原因が写像の仕様（Smooth Log は Near 近傍も圧縮する）だと分かるようにします。
        /// </remarks>
        private void WarnIfNearClipRequiresConservativePlane()
        {
            var driver = target as RadialCamera;
            if (driver == null || m_NearClip.hasMultipleDifferentValues)
            {
                return;
            }

            var camera = driver.GetComponent<Camera>();
            if (camera == null || camera.orthographic)
            {
                return;
            }

            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "The mapping compresses even the closest range, so the logical Near plane cannot be " +
                    "represented by one matching hardware near plane. Rendering never over-clips, but the " +
                    "screen center keeps a little geometry closer than Near (see Center Under-clip)."),
                MessageType.Info);
        }

        private static void DrawUnmappedDistance(
            in RadialSettings settings, Camera camera, float mappedDistance, string label)
        {
            if (camera != null &&
                settings.TryUnmapDistance(mappedDistance, out Omni.Logical.Scalar logical))
            {
                EditorGUILayout.LabelField(label, FormatMeters(logical));
                return;
            }

            EditorGUILayout.LabelField(label, OmniL10n.Tr("- (cannot be unmapped with this configuration)"));
        }

        /// <summary>Logical固定小数点で保持する距離の正値チェックです。</summary>
        private static void WarnIfNotPositiveDistance(SerializedProperty property, string label)
        {
            if (property.hasMultipleDifferentValues ||
                ReadDistance(property) > Omni.Logical.Scalar.Zero)
            {
                return;
            }

            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "{0} is 0 or less. The mapping is not valid unless the value is positive (it will " +
                    "be rounded to the default value for rendering).", label),
                MessageType.Warning);
        }

        private static Omni.Logical.Scalar ReadDistance(SerializedProperty property)
        {
            SerializedProperty limbs = property.FindPropertyRelative("m_Limbs");
            return limbs != null
                ? Omni.Logical.ScalarFieldDrawer.ReadValue(limbs)
                : Omni.Logical.Scalar.Zero;
        }

        /// <summary>無次元の倍率（View Scale）をlog2表現から表示用に整形します。</summary>
        private static string FormatScaleFromLog2(float log2Scale)
        {
            if (float.IsNaN(log2Scale) || float.IsInfinity(log2Scale))
            {
                return "-";
            }

            if (log2Scale < -126f || log2Scale > 127f)
            {
                return "2^" + log2Scale.ToString("0.######");
            }

            return FormatScalar(Mathf.Pow(2f, log2Scale));
        }

        private static string FormatScalar(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return "-";
            }

            float absolute = Mathf.Abs(value);
            if (absolute != 0f && (absolute < 1e-4f || absolute >= 1e6f))
            {
                return value.ToString("0.####e+0");
            }

            return value.ToString("0.########");
        }

        private static string FormatMeters(in Omni.Logical.Scalar meters)
        {
            return meters.ToString() + "m";
        }

        private static string FormatMeters(float meters)
        {
            string text = FormatScalar(meters);
            if (text == "-")
            {
                return text;
            }

            if (text.Contains("."))
            {
                text = text.TrimEnd('0').TrimEnd('.');
            }

            return text + "m";
        }
    }
}
