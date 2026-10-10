using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// <see cref="OmniVerificationSceneActionAttribute"/> を付けたEditorメソッドを集め、
    /// Sceneごとの操作ボタンとして提供します。Scene View OverlayとInspectorが同じ一覧を使います。
    /// </summary>
    internal static class OmniVerificationSceneActions
    {
        internal readonly struct SceneAction
        {
            internal SceneAction(OmniVerificationSceneActionAttribute attribute, MethodInfo method)
            {
                this.Attribute = attribute;
                this.Method = method;
            }

            internal OmniVerificationSceneActionAttribute Attribute { get; }
            internal MethodInfo Method { get; }
            internal string Label => this.Attribute.Label;
        }

        private static List<SceneAction> s_All;

        /// <summary>全ての登録済み操作です。署名が不正なメソッドは例外にします（黙って無視しません）。</summary>
        internal static IReadOnlyList<SceneAction> All
        {
            get
            {
                if (s_All == null)
                {
                    s_All = Collect();
                }

                return s_All;
            }
        }

        /// <summary>指定Sceneの操作を順に返します。</summary>
        internal static IReadOnlyList<SceneAction> For(string scenePath)
        {
            return All
                .Where(action => action.Attribute.Matches(scenePath))
                .OrderBy(action => action.Attribute.Order)
                .ThenBy(action => action.Label, StringComparer.Ordinal)
                .ToArray();
        }

        /// <summary>操作を実行し、結果をConsoleへ出して返します。失敗は例外のまま呼出し元へ返します。</summary>
        internal static string Run(SceneAction action, string scenePath)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException(OmniVerificationUiText.Tr(
                    "Exit Play Mode before running " + action.Label + ".",
                    "「" + OmniVerificationUiText.ActionLabel(action.Label) + "」は Play を終了してから実行してください。"));
            }

            object[] arguments;
            if (action.Method.GetParameters().Length == 1)
            {
                arguments = new object[] { scenePath };
            }
            else
            {
                arguments = Array.Empty<object>();
            }

            object result;
            try
            {
                result = action.Method.Invoke(null, arguments);
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }

            string message = OmniVerificationUiText.ActionLabel(action.Label) + ": " +
                (result as string ?? OmniVerificationUiText.Tr("done", "完了"));
            Debug.Log(message);
            return message;
        }

        /// <summary>
        /// 指定Sceneの操作ボタンを <paramref name="container"/> へ並べます。結果と失敗は <paramref name="status"/> に出します。
        /// </summary>
        internal static void BuildButtons(VisualElement container, Label status, Func<string> scenePath)
        {
            string path = scenePath();
            IReadOnlyList<SceneAction> actions = For(path);
            foreach (SceneAction action in actions)
            {
                SceneAction captured = action;
                var button = new Button(() => RunFromUi(captured, scenePath(), status))
                {
                    text = OmniVerificationUiText.ActionLabel(captured.Label),
                    tooltip = captured.Attribute.Tooltip ?? string.Empty
                };
                container.Add(button);
            }
        }

        private static void RunFromUi(SceneAction action, string scenePath, Label status)
        {
            try
            {
                string message = Run(action, scenePath);
                if (status != null)
                {
                    status.text = message;
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                if (status != null)
                {
                    status.text = OmniVerificationUiText.ActionLabel(action.Label) +
                        OmniVerificationUiText.Tr(" failed: ", " に失敗しました: ") + exception.Message;
                }

                EditorUtility.DisplayDialog(
                    OmniVerificationUiText.Tr("Omni Verification", "Omni 検証"),
                    OmniVerificationUiText.ActionLabel(action.Label) +
                    OmniVerificationUiText.Tr(" failed:\n", " に失敗しました:\n") + exception.Message,
                    "OK");
            }
        }

        private static List<SceneAction> Collect()
        {
            var actions = new List<SceneAction>();
            foreach (MethodInfo method in TypeCache.GetMethodsWithAttribute<OmniVerificationSceneActionAttribute>())
            {
                ParameterInfo[] parameters = method.GetParameters();
                bool validParameters = parameters.Length == 0 ||
                    (parameters.Length == 1 && parameters[0].ParameterType == typeof(string));
                if (!method.IsStatic || !validParameters)
                {
                    throw new InvalidOperationException(
                        "Omni verification scene action must be static and take no argument or one scene path: " +
                        method.DeclaringType + "." + method.Name);
                }

                foreach (OmniVerificationSceneActionAttribute attribute in
                    method.GetCustomAttributes<OmniVerificationSceneActionAttribute>())
                {
                    actions.Add(new SceneAction(attribute, method));
                }
            }

            return actions;
        }

        /// <summary>Sceneを開き直す操作の前に、未保存の変更を保存するかをユーザーへ確認します。</summary>
        internal static bool ConfirmSceneSwitch()
        {
            return EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
        }
    }
}
