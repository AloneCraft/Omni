using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor
{
    // Run the exact same draws as the browser test in an isolated graphics-enabled editor.
    public static class H2DesktopProbe
    {
        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Dedicated batch editor only");
            var probe = new GameObject("API depth probe").AddComponent<H2WebProbe>();
            probe.shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/H2WebProbe.shader");
            ShaderUtil.allowAsyncCompilation = false;
            var stack = new Stack<IEnumerator>();
            stack.Push(probe.Start());
            EditorApplication.update += Tick;
            void Tick()
            {
                try
                {
                    while (stack.Count != 0)
                    {
                        var step = stack.Peek();
                        if (!step.MoveNext()) { stack.Pop(); continue; }
                        if (step.Current is IEnumerator nested) stack.Push(nested);
                        else { EditorApplication.QueuePlayerLoopUpdate(); return; }
                    }
                }
                catch (Exception e) { Debug.LogException(e); }
                EditorApplication.update -= Tick;
                EditorApplication.Exit(stack.Count == 0 && probe.Succeeded ? 0 : 1);
            }
        }
    }
}
