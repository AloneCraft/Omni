using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// Edit Mode で、Editor の更新ごとに1段ずつ進める処理（撮影の前に VFX の更新や描画の登録を1フレーム以上進めるため）。
    /// <c>yield return null</c> で次の更新まで待ち、入れ子の <see cref="IEnumerator"/> はその中を先に進めます。
    /// 進めるたびに Player Loop の更新を要求するので、Edit Mode でも VFX や描画の仕組みが更新されます。
    /// </summary>
    internal static class OmniVerificationEditorRoutine
    {
        public static void Start(IEnumerator routine, Action<Exception> failed = null)
        {
            if (routine == null) throw new ArgumentNullException(nameof(routine));
            var stack = new Stack<IEnumerator>();
            stack.Push(routine);
            EditorApplication.CallbackFunction poll = null;
            poll = () =>
            {
                try
                {
                    while (stack.Count > 0)
                    {
                        IEnumerator current = stack.Peek();
                        if (!current.MoveNext())
                        {
                            stack.Pop();
                            continue;
                        }
                        if (current.Current is IEnumerator nested)
                        {
                            stack.Push(nested);
                            continue;
                        }
                        break;
                    }
                    if (stack.Count == 0)
                    {
                        EditorApplication.update -= poll;
                        return;
                    }
                    EditorApplication.QueuePlayerLoopUpdate();
                }
                catch (Exception exception)
                {
                    EditorApplication.update -= poll;
                    // 例外を投げたのは積んだ最も内側のイテレータで、外側は止まったまま。外側の using と finally（SSAO の接続の戻し、
                    // Scene の復元など）を走らせるため、内側から順に Dispose する。
                    while (stack.Count > 0)
                    {
                        try { (stack.Pop() as IDisposable)?.Dispose(); }
                        catch (Exception disposeException) { Debug.LogException(disposeException); }
                    }
                    if (failed != null) failed(exception);
                    else Debug.LogException(exception);
                }
            };
            EditorApplication.update += poll;
            EditorApplication.QueuePlayerLoopUpdate();
        }

        /// <summary>
        /// 撮影の間だけシェーダーの非同期コンパイルを止めます（Editor は初めて描くシェーダーを非同期でコンパイルし、
        /// 終わるまで描かないので、最初の撮影だけ対象が写らないことがある）。Dispose で元へ戻します。
        /// </summary>
        public static IDisposable SynchronousShaderCompilation()
        {
            bool previous = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            return new Restore(() => ShaderUtil.allowAsyncCompilation = previous);
        }

        private sealed class Restore : IDisposable
        {
            private Action m_Action;
            public Restore(Action action) => m_Action = action;
            public void Dispose()
            {
                m_Action?.Invoke();
                m_Action = null;
            }
        }

        /// <summary>Editor の更新を <paramref name="count"/> 回待ちます。</summary>
        public static IEnumerator Frames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
                yield return null;
            }
        }
    }
}
