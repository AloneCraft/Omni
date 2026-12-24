using System;
using System.Reflection;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Unity標準Scene View飛行の入力ベクトルを安全に読み取るEditor専用Bridgeです。
    /// 取得不能時は標準Unity飛行へ委譲し、入力ゼロ時はIdleとして明示します。
    /// </summary>
    internal static class OmniSceneNavigationInputBridge
    {
        private const string PreferredTypeName = "UnityEditor.SceneNavigationInput";
        private const string SimpleTypeName = "SceneNavigationInput";

        private static bool s_Resolved;
        private static PropertyInfo s_CurrentInputVector;
        private static string s_Diagnostic = OmniL10n.Tr("unresolved");

        /// <summary>Unityが算出したカメラローカル移動方向の1フレームサンプルです。</summary>
        internal readonly struct SceneNavigationInputSample
        {
            internal readonly Vector3 LocalDirection;
            internal readonly bool IsZero;

            internal SceneNavigationInputSample(Vector3 localDirection)
            {
                LocalDirection = localDirection;
                IsZero = localDirection == Vector3.zero;
            }
        }

        /// <summary>入力取得状態です。UnavailableとIdleを混同しないことが契約です。</summary>
        internal enum SceneNavigationInputState
        {
            Unavailable,
            Idle,
            Active,
        }

        /// <summary>入力サンプルを取得できた場合にtrueを返します。</summary>
        internal static bool TrySample(out SceneNavigationInputSample sample)
        {
            return GetInputState(out sample) != SceneNavigationInputState.Unavailable;
        }

        /// <summary>既存呼び出し互換のベクトル取得入口です。</summary>
        internal static bool TryGetInputVector(out Vector3 inputVector)
        {
            bool available = TrySample(out SceneNavigationInputSample sample);
            inputVector = sample.LocalDirection;
            return available;
        }

        /// <summary>入力状態と同一時点のサンプルを取得します。</summary>
        internal static SceneNavigationInputState GetInputState(
            out SceneNavigationInputSample sample)
        {
            sample = new SceneNavigationInputSample(Vector3.zero);
            EnsureResolved();
            if (s_CurrentInputVector == null)
            {
                return SceneNavigationInputState.Unavailable;
            }

            try
            {
                object value = s_CurrentInputVector.GetValue(null);
                if (value is Vector3 vector && IsFinite(vector))
                {
                    sample = new SceneNavigationInputSample(vector);
                    return sample.IsZero
                        ? SceneNavigationInputState.Idle
                        : SceneNavigationInputState.Active;
                }
            }
            catch (Exception exception)
            {
                // Unity側の実装変更・反射例外は、以後標準飛行へ委譲します。
                s_CurrentInputVector = null;
                s_Diagnostic = OmniL10n.Tr(
                    "Disabled because getting currentInputVector threw an exception: {0}",
                    exception.Message);
            }

            return SceneNavigationInputState.Unavailable;
        }

        private static void EnsureResolved()
        {
            if (s_Resolved)
            {
                return;
            }

            s_Resolved = true;
            Assembly editorAssembly = typeof(SceneView).Assembly;
            Type type = editorAssembly.GetType(PreferredTypeName, false) ??
                FindTypeByName(editorAssembly, SimpleTypeName);
            if (type == null)
            {
                s_Diagnostic = OmniL10n.Tr(
                    "Type {0} was not found (deferring to Unity's standard flight).",
                    SimpleTypeName);
                return;
            }

            s_CurrentInputVector = type.GetProperty(
                "currentInputVector", BindingFlags.Public | BindingFlags.Static);
            if (s_CurrentInputVector == null ||
                s_CurrentInputVector.PropertyType != typeof(Vector3))
            {
                s_CurrentInputVector = null;
                s_Diagnostic = OmniL10n.Tr(
                    "{0}.currentInputVector(Vector3) was not found", type.FullName);
                return;
            }

            s_Diagnostic = OmniL10n.Tr("Reading from {0}", type.FullName);
        }

        private static Type FindTypeByName(Assembly assembly, string simpleName)
        {
            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException exception)
            {
                types = exception.Types;
            }
            catch (Exception)
            {
                return null;
            }

            if (types == null)
            {
                return null;
            }

            for (int i = 0; i < types.Length; i++)
            {
                if (types[i] != null && types[i].Name == simpleName)
                {
                    return types[i];
                }
            }

            return null;
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) &&
                float.IsFinite(value.y) &&
                float.IsFinite(value.z);
        }
    }
}
