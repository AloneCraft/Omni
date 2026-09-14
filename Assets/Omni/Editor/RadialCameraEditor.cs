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
    /// 既定インスペクタは全フィールドを常に出しますが、<c>RadialWarp.hlsl</c> の各分岐が
    /// 実際に読む引数はモードごとに違います。使われない値を出しておくと
    /// 「変えても何も起きない」項目を触らせることになり、原因の分からない見た目の元になります。
    /// そこで<b>そのモードで実際に写像へ渡る項目だけ</b>を表示し、各項目の役割・値を変えたときの
    /// 効果・View Scale との換算を Tooltip と HelpBox で説明します。
    /// </para>
    /// <para>
    /// 表示可否・数式の根拠は <c>Assets/Omni/Runtime/Sharders/RadialWarp.hlsl</c> の
    /// <c>RadialWarp()</c> と <see cref="RadialSettings"/> の
    /// 距離写像APIです。写像を変更したらこの表と HelpBox 文言も合わせて直してください。
    /// </para>
    /// <list type="table">
    /// <item><term>SmoothLinearLog</term><description>S·log2(1 + d·M/S) … S, M</description></item>
    /// <item><term>ThresholdLinearLog</term><description>d·M&lt;=R: d·M, d·M&gt;R: R + S·log2(d·M/R) … S, R, M</description></item>
    /// </list>
    /// Mは各曲線へ渡す前の論理距離に掛かる一様倍率（View Scale）です（M-inside）。
    /// S・Rは描画単位として解釈され、線形→対数の切り替わる論理距離は R/M・S/M とMに追従します。
    /// </summary>
    [CustomEditor(typeof(RadialCamera))]
    [CanEditMultipleObjects]
    public sealed class RadialCameraEditor : UnityEditor.Editor
    {
        private SerializedProperty m_Mode;
        private SerializedProperty m_OctaveStep;
        private SerializedProperty m_LinearRadius;
        private SerializedProperty m_NearClip;
        private SerializedProperty m_FarClip;
        private SerializedProperty m_AutoRadialScale;
        private SerializedProperty m_SceneViewSelectionPriority;

        // GUIContentはTr()結果を含むためstatic readonlyにせず、参照のたびに組み立てる
        // プロパティにする（固定キャッシュすると言語切替に追随しない）。
        private static GUIContent k_Mode => OmniL10n.TrContent(
            "Mode",
            "Selects how distance is converted into render space.");

        private static GUIContent k_OctaveStep => OmniL10n.TrContent(
            "Octave Step (S)",
            "The distance added in render space each time the logical distance doubles. Larger " +
            "values compress distant scenery less; smaller values compress it more.");

        private static GUIContent k_LinearRadius => OmniL10n.TrContent(
            "Linear Radius (R)",
            "The radius rendered as ordinary linear distance. Logarithmic compression begins beyond this distance.");

        private static GUIContent k_AutoRadialScale => OmniL10n.TrContent(
            "Auto Radial Scale",
            "Automatically computes Octave Step from Linear Radius, smoothly joining the linear and " +
            "logarithmic regions.");

        private static GUIContent k_SceneViewSelectionPriority => OmniL10n.TrContent(
            "Scene View Selection Priority",
            "Used only for the first automatic RadialCamera selection in a new Scene View. " +
            "Higher values win. This does not enable the Camera or change Game View rendering order.");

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

        private static GUIContent k_DerivedOctaveStep => OmniL10n.TrContent(
            "Octave Step (S) — Derived",
            "Auto Radial Scale is enabled, so this is derived as S = R × ln2. To specify it directly, " +
            "turn off Auto Radial Scale.");

        private void OnEnable()
        {
            m_Mode = serializedObject.FindProperty("mode");
            m_OctaveStep = serializedObject.FindProperty("octaveStep");
            m_LinearRadius = serializedObject.FindProperty("linearRadius");
            m_NearClip = serializedObject.FindProperty("nearClip");
            m_FarClip = serializedObject.FindProperty("farClip");
            m_AutoRadialScale = serializedObject.FindProperty("autoRadialScale");
            m_SceneViewSelectionPriority = serializedObject.FindProperty("sceneViewSelectionPriority");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(m_Mode, k_Mode);
            EditorGUILayout.PropertyField(m_SceneViewSelectionPriority, k_SceneViewSelectionPriority);
            var mode = (RadialMode)m_Mode.intValue;
            bool mixedMode = m_Mode.hasMultipleDifferentValues;

            EditorGUILayout.Space();

            if (mixedMode)
            {
                // モードが混在していると「どれが有効か」を一意に決められません。
                // 隠すと編集不能に見えるので、この場合だけ全部出します。
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr("The selected objects have different modes. Showing all fields."),
                    MessageType.None);
                DrawAllFields();
            }
            else
            {
                DrawModeDescription(mode);
                EditorGUILayout.Space();
                DrawFieldsFor(mode);
            }

            EditorGUILayout.Space();
            DrawViewScaleContract();
            EditorGUILayout.Space();
            DrawClippingPlanesSection();

            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>いま効いている写像の式と、モードの直感的な説明を出します。</summary>
        private static void DrawModeDescription(RadialMode mode)
        {
            string text = mode switch
            {
                RadialMode.ThresholdLinearLog => OmniL10n.Tr(
                    "Within Linear Radius, distance is rendered as ordinary linear distance; only " +
                    "distance beyond it is logarithmically compressed.\n\n" +
                    "d × M ≤ R : d' = d × M\n" +
                    "d × M > R : d' = R + S × log2(d × M / R)\n\n" +
                    "R is the radius of the linear region, S is the width of render space allocated " +
                    "each time distance doubles, and M is the multiplier (View Scale) applied to the " +
                    "logical distance before it reaches the curve. Since S and R are in render units, " +
                    "the logical extent of the linear region is R / M and tracks M."),
                RadialMode.SmoothLinearLog => OmniL10n.Tr(
                    "Compresses logarithmically, smoothly, from near the origin.\n\n" +
                    "d' = S × log2(1 + d × M / S)\n\n" +
                    "There is no sharp boundary: it is nearly linear at short distances and " +
                    "logarithmically compressed at long distances. Since S is in render units, the " +
                    "logical distance still considered nearly linear is S / M and tracks M."),
                // RadialMode の全メンバーを上のケースで網羅している。ここに来るのは
                // シリアライズ済みの古い/無効な列挙値のみ（例: 過去に存在した Linear モードや
                // PureLogモード。PureLogはd&lt;Sで符号反転する不具合のため削除済み）。
                _ => OmniL10n.Tr("Unknown mode value. Please choose Mode again."),
            };
            EditorGUILayout.HelpBox(text, MessageType.None);
        }

        /// <summary>MとSの意味をモードやFoldoutに依存せず常時表示します。</summary>
        private static void DrawViewScaleContract()
        {
            string text = string.Join("\n", new[]
            {
                OmniL10n.Tr("M is derived automatically: M = Camera Near Clip ÷ Logical Near Clip."),
                OmniL10n.Tr("M multiplies logical distance before the curve is applied (M-inside); it is not a serialized input."),
                OmniL10n.Tr("For ThresholdLinearLog, the linear region in logical distance is R / M."),
                OmniL10n.Tr("For SmoothLinearLog, the slope near the origin is M / ln(2); even M = 1 does not make the Smooth curve an identity transform."),
                OmniL10n.Tr("SetIdentityViewScale() only sets the additional input multiplier to one; it does not disable Smooth curve distortion."),
                OmniL10n.Tr("In external observation, increasing S has no monotonic relationship with on-screen object size because the mapped eye distance changes too."),
            });
            EditorGUILayout.HelpBox(text, MessageType.Info);
        }

        private void DrawFieldsFor(RadialMode mode)
        {
            if (mode == RadialMode.ThresholdLinearLog)
            {
                EditorGUILayout.PropertyField(m_LinearRadius, k_LinearRadius);
                if (!m_LinearRadius.hasMultipleDifferentValues)
                {
                    DrawMiniHint(OmniL10n.Tr("Ordinary distance relationships hold up to this radius."));
                }
                WarnIfNotPositive(m_LinearRadius, k_LinearRadius.text);

                EditorGUILayout.Space();
                EditorGUILayout.PropertyField(m_AutoRadialScale, k_AutoRadialScale);

                if (m_AutoRadialScale.boolValue && !m_AutoRadialScale.hasMultipleDifferentValues)
                {
                    EditorGUILayout.HelpBox(
                        OmniL10n.Tr(
                            "When enabled, Octave Step is computed with the following formula.\n\n" +
                            "S = R × ln(2)\n\n" +
                            "This value makes the slope of the linear and logarithmic regions match " +
                            "at the Linear Radius boundary."),
                        MessageType.None);

                    // 導出値なので編集はさせませんが、実際に効いている S は見せます。
                    using (new EditorGUI.DisabledScope(true))
                    {
                        float derived = m_LinearRadius.hasMultipleDifferentValues
                            ? 0f
                            : (float)RadialSettings.SeamlessRadialScale(m_LinearRadius.floatValue);
                        EditorGUILayout.FloatField(k_DerivedOctaveStep, derived);
                    }
                }
                else
                {
                    if (!m_AutoRadialScale.hasMultipleDifferentValues)
                    {
                        EditorGUILayout.HelpBox(
                            OmniL10n.Tr(
                                "When disabled, you can specify Octave Step manually. This lets you " +
                                "adjust the far-scenery compression ratio independently, but may " +
                                "produce a visible kink at the boundary."),
                            MessageType.None);
                    }

                    EditorGUILayout.PropertyField(m_OctaveStep, k_OctaveStep);
                    if (!m_OctaveStep.hasMultipleDifferentValues)
                    {
                        DrawMiniHint(OmniL10n.Tr("The width of render space used each time distance doubles."));
                    }
                    WarnIfNotPositive(m_OctaveStep, k_OctaveStep.text);
                }

                return;
            }

            // SmoothLinearLog は R を読まず、S を直接使います。
            EditorGUILayout.PropertyField(m_OctaveStep, k_OctaveStep);
            if (!m_OctaveStep.hasMultipleDifferentValues)
            {
                DrawMiniHint(OmniL10n.Tr("The width of render space used each time distance doubles."));
            }
            WarnIfNotPositive(m_OctaveStep, k_OctaveStep.text);
        }

        private void DrawAllFields()
        {
            EditorGUILayout.PropertyField(m_LinearRadius, k_LinearRadius);
            EditorGUILayout.PropertyField(m_AutoRadialScale, k_AutoRadialScale);
            EditorGUILayout.PropertyField(m_OctaveStep, k_OctaveStep);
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

                if (Omni.RadialGlobalRenderSystem.TryGetRadialFarRequirement(
                        driver, out float requiredRenderFar))
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("Render Far Required for Far"), FormatMeters(requiredRenderFar));
                }
                else
                {
                    EditorGUILayout.LabelField(
                        OmniL10n.Tr("Render Far Required for Far"),
                        OmniL10n.Tr("- (cannot be mapped with this configuration)"));
                }

                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Linear-to-Log Transition Distance S"), FormatMeters(driver.EffectiveRadialScale));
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
            bool hardwarePlaneMatches = orthographic ||
                Omni.Logical.NearClipMath.IsLinearNearPlaneRegime(
                    in settings, in logicalNear, cosMinAngle);

            float renderNear;
            bool renderNearResolved = true;
            if (orthographic)
            {
                renderNearResolved = logicalNear.TryToFloat(out renderNear);
            }
            else if (hardwarePlaneMatches)
            {
                renderNear = camera.nearClipPlane;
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
        /// 論理 Near 平面が厳密にならない構成のとき、その理由を名指しで警告します。
        /// </summary>
        /// <remarks>
        /// 「切れ方が仕様と違う」ときに原因が2つ（モードか恒等半径か）しかないので、
        /// どちらなのかをここで確定させます。強制はせず、警告に留めます。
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

            if (!Omni.Logical.NearClipMath.TryGetPerspectiveCosMinAngle(
                    camera.fieldOfView, camera.aspect, out float cosMinAngle))
            {
                return;
            }

            RadialSettings settings = RadialSettings.FromDriver(driver);
            Omni.Logical.Scalar logicalNear = driver.EffectiveNearClip;
            if (Omni.Logical.NearClipMath.IsLinearNearPlaneRegime(
                    in settings, in logicalNear, cosMinAngle))
            {
                return;
            }

            if (settings.Mode != RadialMode.ThresholdLinearLog)
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "SmoothLinearLog compresses even the closest range, so the logical Near " +
                        "plane cannot be represented by one matching hardware near plane. " +
                        "Rendering never over-clips, but the screen center keeps a little geometry " +
                        "closer than Near (see Center Under-clip). Switch to ThresholdLinearLog " +
                        "for a hardware plane that matches the logical Near plane."),
                    MessageType.Info);
                return;
            }

            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "Linear Radius is too small for the near region: the logical Near plane " +
                    "reaches into the logarithmic range at the frustum corners. Rendering never " +
                    "over-clips, but the plane is approximated. Increase Linear Radius to at " +
                    "least {0} (render units) for a hardware plane that matches logical Near.",
                    (camera.nearClipPlane / cosMinAngle).ToString("0.######")),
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

        private static void DrawMiniHint(string text)
        {
            EditorGUILayout.LabelField(text, EditorStyles.wordWrappedMiniLabel);
        }

        private static void WarnIfNotPositive(SerializedProperty property, string label)
        {
            if (property.hasMultipleDifferentValues || property.floatValue > 0f)
            {
                return;
            }

            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "{0} is 0 or less. The mapping is not valid unless the value is positive (it will " +
                    "be rounded to the default value for rendering).", label),
                MessageType.Warning);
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
