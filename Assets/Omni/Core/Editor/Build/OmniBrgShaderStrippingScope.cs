using System;
using System.Collections.Generic;
using Omni.Converter;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Omni.Editor.Build
{
    /// <summary>
    /// Scene BRG を使う Player ビルドの間だけ、Project Settings &gt; Graphics の BatchRendererGroup Variants（<c>m_BrgStripping</c>）を
    /// 「Keep All」にして、Dispose で元の値へ戻します。
    /// Scene BRG の sidecar Shader は、全 Pass で <c>DOTS_INSTANCING_ON</c> の variant を使います。この設定が既定
    /// （Entities Graphics があるときだけ残す）のままで Entities Graphics が無いと、その variant が Player から全て除かれ、
    /// Shader のプログラムが 0 件になります。Forward+ では Scene BRG が物体を引き取るので、物体が描かれなくなります
    /// （Forward では Scene BRG を使わないので起きません）。ビルドも巡回もエラーにならないため、気づけません。
    /// 設定を書く公開 API が無いので、<see cref="SerializedObject"/> で GraphicsSettings の <c>m_BrgStripping</c> を書きます。
    /// </summary>
    internal sealed class OmniBrgShaderStrippingScope : IDisposable
    {
        internal List<StandardBrgOverridePlan> StandardPlans { get; set; }
        /// <summary>GraphicsSettings の BatchRendererGroup Variants の保存名です。</summary>
        internal const string PropertyName = "m_BrgStripping";

        /// <summary><c>BatchRendererGroupStrippingMode.KeepAll</c> の値です。</summary>
        internal const int KeepAllValue = 2;

        private readonly SerializedObject m_Settings;
        private bool m_Disposed;

        private OmniBrgShaderStrippingScope(SerializedObject settings, int original)
        {
            this.m_Settings = settings;
            this.Original = original;
        }

        /// <summary>書き換える前の値です。</summary>
        internal int Original { get; }

        /// <summary>
        /// 設定を「Keep All」にして、元へ戻すための範囲を返します。すでに「Keep All」なら何も書きません。
        /// 設定の保存名が見つからなければ、黙って進めず <see cref="InvalidOperationException"/> にします。
        /// </summary>
        internal static OmniBrgShaderStrippingScope Begin(SerializedObject settings)
        {
            SerializedProperty property = null;
            if (settings != null)
            {
                property = settings.FindProperty(PropertyName);
            }
            if (property == null)
            {
                throw new InvalidOperationException(
                    "GraphicsSettings に " + PropertyName + " が見つかりません。BatchRendererGroup Variants を確認できません。");
            }

            int original = property.intValue;
            if (original != KeepAllValue)
            {
                property.intValue = KeepAllValue;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }

            return new OmniBrgShaderStrippingScope(settings, original);
        }

        /// <summary>
        /// 元の値へ戻します。書き換えていなければ何もしません。戻せなかったときは LogError と
        /// <see cref="InvalidOperationException"/> にします（黙って飛ばすと、利用者の設定が Keep All のまま残ります）。
        /// </summary>
        public void Dispose()
        {
            if (this.m_Disposed)
            {
                return;
            }

            this.m_Disposed = true;
            if (this.Original == KeepAllValue)
            {
                return;
            }

            this.m_Settings.Update();
            this.m_Settings.FindProperty(PropertyName).intValue = this.Original;
            this.m_Settings.ApplyModifiedPropertiesWithoutUndo();
            this.m_Settings.Update();
            int restored = this.m_Settings.FindProperty(PropertyName).intValue;
            if (restored != this.Original)
            {
                string message =
                    "BatchRendererGroup Variants を元の値（" + this.Original + "）へ戻せませんでした（現在 " + restored + "）。" +
                    "Project Settings > Graphics で確認してください。";
                Debug.LogError(message);
                throw new InvalidOperationException(message);
            }
        }
    }

    /// <summary>
    /// Scene BRG を使う Player ビルドの前後で <see cref="OmniBrgShaderStrippingScope"/> を開閉します。
    /// ビルドが失敗すると後処理が呼ばれないので、元の値を
    /// EditorPrefs に残し、次に Editor が読み込まれたときに戻します（Keep All のまま残さないため）。
    /// </summary>
    internal sealed class OmniBrgShaderStrippingBuildCallback : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        private const string GraphicsSettingsPath = "ProjectSettings/GraphicsSettings.asset";
        private static OmniBrgShaderStrippingScope s_Active;
        internal static OmniBrgShaderStrippingScope Active =>
            s_Active ?? throw new BuildFailedException("Scene BRG variant retention is not active for this build.");

        // Sidecar の生成と Shader の列挙より前に設定を書きます。
        public int callbackOrder => -20000;

        private static string MarkerKey => "Omni.BrgShaderStripping.Original:" + Application.dataPath;

        /// <summary>対数の Player Build の前に、BatchRendererGroup Variants を Keep All にします。</summary>
        public void OnPreprocessBuild(BuildReport report)
        {
            Close();
            if (Omni.Editor.State.OmniEditorSettings.SkipSceneBrgBuild(report))
            {
                return;
            }

            SerializedObject settings = OpenGraphicsSettings();
            if (settings == null)
            {
                throw new BuildFailedException(
                    "GraphicsSettings.asset を読めないため、BatchRendererGroup Variants を確認できません。Player Build を中止しました。");
            }

            try
            {
                s_Active = OmniBrgShaderStrippingScope.Begin(settings);
            }
            catch (InvalidOperationException exception)
            {
                throw new BuildFailedException(exception.Message);
            }

            if (s_Active.Original != OmniBrgShaderStrippingScope.KeepAllValue)
            {
                EditorPrefs.SetInt(MarkerKey, s_Active.Original);
            }
        }

        /// <summary>Build 終了時に、元の値へ戻します。</summary>
        public void OnPostprocessBuild(BuildReport report)
        {
            Close();
        }

        /// <summary>前のビルドが後処理なしで終わっていても、ここで必ず元へ戻します。</summary>
        private static void Close()
        {
            if (s_Active == null)
            {
                return;
            }

            OmniBrgShaderStrippingScope scope = s_Active;
            s_Active = null;
            scope.Dispose();
            EditorPrefs.DeleteKey(MarkerKey);
        }

        private static SerializedObject OpenGraphicsSettings()
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(GraphicsSettingsPath);
            if (assets == null || assets.Length == 0)
            {
                return null;
            }

            return new SerializedObject(assets[0]);
        }

        /// <summary>
        /// ビルドが後処理なしで終わった（失敗や Editor の終了）あと、次の読み込みで元の値へ戻します。
        /// 設定が今も Keep All のときだけ戻し、利用者が後から変えた値は触りません。
        /// </summary>
        [InitializeOnLoadMethod]
        private static void RecoverInterruptedBuild()
        {
            if (!EditorPrefs.HasKey(MarkerKey))
            {
                return;
            }

            EditorApplication.delayCall += () =>
            {
                int original = EditorPrefs.GetInt(MarkerKey, OmniBrgShaderStrippingScope.KeepAllValue);
                SerializedObject settings = OpenGraphicsSettings();
                if (settings != null)
                {
                    SerializedProperty property = settings.FindProperty(OmniBrgShaderStrippingScope.PropertyName);
                    if (property != null && property.intValue == OmniBrgShaderStrippingScope.KeepAllValue &&
                        original != OmniBrgShaderStrippingScope.KeepAllValue)
                    {
                        property.intValue = original;
                        settings.ApplyModifiedPropertiesWithoutUndo();
                        Debug.LogWarning(
                            "[Omni][BRG Shader Stripping] 前回のビルドが後処理なしで終わったため、BatchRendererGroup Variants を元の値（" +
                            original + "）へ戻しました。");
                    }
                }

                EditorPrefs.DeleteKey(MarkerKey);
            };
        }
    }
}
