using System;
using System.Reflection;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Unityが算出済みのScene View移動入力（WASD・Q/E）を読み取ります。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>なぜ自前でキーを取らないのか。</b>Unity 6のScene View飛行は IMGUI ではなく
    /// ShortcutManager で処理されています。実測で確認した割り当ては次のとおりです。
    /// </para>
    /// <list type="bullet">
    /// <item><c>3D Viewport/Fly Mode Forward</c>(W) / <c>Backward</c>(S) / <c>Left</c>(A) /
    /// <c>Right</c>(D) / <c>Up</c>(E) / <c>Down</c>(Q) — コンテキストは
    /// <c>CameraFlyModeContext</c>（<c>[PriorityContext, ReserveModifiers(Shift)]</c>）</item>
    /// <item><c>Scene View/FPS Look</c>(Mouse1) — コンテキストは <c>SceneViewViewport3D</c>／
    /// <c>CameraFlyModeContext</c></item>
    /// </list>
    /// <para>
    /// これらは<see cref="Event"/>として届かないため、<c>duringSceneGui</c>で
    /// <c>Event.Use()</c>しても、<c>GUIUtility.hotControl</c>を先に取っても、
    /// <c>beforeSceneGui</c>へ移しても、UI Toolkitのtrickle-downで捕まえても抑止できません
    /// （実機で確認済み）。<c>ShortcutManager.RebindShortcut</c>で割り当てを外す手も、
    /// 既定プロファイルが読み取り専用なので使えません。
    /// </para>
    /// <para>
    /// <b>そこで入力はUnityに任せ、移動だけ差し替えます。</b>Unityが既に算出している
    /// 移動ベクトルを読めば、ユーザーがキー割り当てを変更していても自動的に追従するという
    /// 利点もあります。
    /// </para>
    /// <para>
    /// <b>リフレクションを使う理由と安全策。</b><c>SceneNavigationInput</c>は internal 型ですが
    /// メンバーは public なので到達できます。型が見つからない場合は
    /// <see cref="IsAvailable"/>がfalseを返すだけで例外を投げません。呼び出し側は
    /// その場合にUnity標準の飛行へ委ねてください。同じ「見つからなければ何もしない」形は
    /// <c>SceneViewLogicalViewportController</c>が<c>AnnotationUtility.showSelectionOutline</c>で
    /// 既に採っています。
    /// </para>
    /// </remarks>
    internal static class OmniSceneNavigationInputBridge
    {
        private const string PreferredTypeName="UnityEditor.SceneNavigationInput";
        private const string SimpleTypeName="SceneNavigationInput";

        private static bool s_Resolved;
        private static PropertyInfo s_CurrentInputVector;
        private static PropertyInfo s_Moving;
        private static string s_Diagnostic=OmniL10n.Tr("unresolved");

        /// <summary>Unityの移動入力を読み取れるかどうかです。</summary>
        internal static bool IsAvailable
        {
            get
            {
                EnsureResolved();
                return s_CurrentInputVector!=null;
            }
        }

        /// <summary>解決結果の説明です。Overlayや診断ログに出します。</summary>
        internal static string Diagnostic
        {
            get
            {
                EnsureResolved();
                return s_Diagnostic;
            }
        }

        /// <summary>
        /// 現在の移動入力ベクトルを返します。
        /// </summary>
        /// <remarks>
        /// カメラローカルの向きです（X=右、Y=上、Z=前）。押されていなければ零ベクトルです。
        /// 正規化されているとは限らないため、呼び出し側で正規化してください。
        /// </remarks>
        internal static bool TryGetInputVector(out Vector3 inputVector)
        {
            inputVector=Vector3.zero;
            EnsureResolved();
            if(s_CurrentInputVector==null)
            {
                return false;
            }

            try
            {
                object value=s_CurrentInputVector.GetValue(null);
                if(value is Vector3 vector)
                {
                    if(!IsFinite(vector))
                    {
                        return false;
                    }

                    inputVector=vector;
                    return true;
                }
            }
            catch(TargetInvocationException)
            {
                // Unity側の実装が変わって例外を投げるようになった場合は、以後読まない。
                s_CurrentInputVector=null;
                s_Moving=null;
                s_Diagnostic=OmniL10n.Tr("Disabled because getting currentInputVector threw an exception");
            }

            return false;
        }

        /// <summary>いずれかの移動キーが押されているかどうかです。</summary>
        internal static bool IsMoving()
        {
            EnsureResolved();
            if(s_Moving==null)
            {
                return TryGetInputVector(out Vector3 vector)&&vector.sqrMagnitude>0.0f;
            }

            try
            {
                object value=s_Moving.GetValue(null);
                if(value is bool moving)
                {
                    return moving;
                }
            }
            catch(TargetInvocationException)
            {
                s_Moving=null;
            }

            return false;
        }

        private static void EnsureResolved()
        {
            if(s_Resolved)
            {
                return;
            }

            s_Resolved=true;
            Assembly editorAssembly=typeof(SceneView).Assembly;
            Type type=editorAssembly.GetType(PreferredTypeName,false);
            if(type==null)
            {
                type=FindTypeByName(editorAssembly,SimpleTypeName);
            }

            if(type==null)
            {
                s_Diagnostic=OmniL10n.Tr(
                    "Type {0} was not found (deferring to Unity's standard flight).", SimpleTypeName);
                return;
            }

            s_CurrentInputVector=type.GetProperty(
                "currentInputVector",BindingFlags.Public|BindingFlags.Static);
            s_Moving=type.GetProperty("moving",BindingFlags.Public|BindingFlags.Static);
            if(s_CurrentInputVector==null||s_CurrentInputVector.PropertyType!=typeof(Vector3))
            {
                s_CurrentInputVector=null;
                s_Diagnostic=OmniL10n.Tr("{0}.currentInputVector(Vector3) was not found", type.FullName);
                return;
            }

            s_Diagnostic=OmniL10n.Tr("Reading from {0}", type.FullName);
        }

        /// <summary>
        /// 名前空間が変わっても拾えるよう、型名だけで検索します。
        /// </summary>
        /// <remarks>
        /// <c>Assembly.GetTypes</c>は一部の型が読み込めないと例外を投げます。
        /// その場合でも読み込めた型だけで探索を続けます。
        /// </remarks>
        private static Type FindTypeByName(Assembly assembly,string simpleName)
        {
            Type[] types;
            try
            {
                types=assembly.GetTypes();
            }
            catch(ReflectionTypeLoadException exception)
            {
                types=exception.Types;
            }
            catch(Exception)
            {
                return null;
            }

            if(types==null)
            {
                return null;
            }

            for(int i=0;i<types.Length;i++)
            {
                if(types[i]!=null&&types[i].Name==simpleName)
                {
                    return types[i];
                }
            }

            return null;
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x)&&float.IsFinite(value.y)&&float.IsFinite(value.z);
        }
    }
}
