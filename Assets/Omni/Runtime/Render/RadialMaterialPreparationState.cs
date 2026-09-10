using System;

namespace Omni
{
    /// <summary>
    /// EditorがRadial Materialと生成Shaderを再構築している短い期間を表します。
    /// BRG manifestの公開可否とは独立しており、Import途中のMaterialを恒久的な
    /// 非対応状態として診断しないためだけに使用します。
    /// </summary>
    internal static class RadialMaterialPreparationState
    {
        private static int s_ExplicitScopeCount;

        /// <summary>
        /// 明示的な再構築スコープ、またはUnity自身のcompile/import処理中ならtrueです。
        /// </summary>
        internal static bool IsPending
        {
            get
            {
#if UNITY_EDITOR
                return s_ExplicitScopeCount > 0 ||
                    UnityEditor.EditorApplication.isCompiling ||
                    UnityEditor.EditorApplication.isUpdating;
#else
                return false;
#endif
            }
        }

        /// <summary>明示的な再構築スコープが残っているかをテストで確認します。</summary>
        internal static bool IsExplicitlyPending => s_ExplicitScopeCount > 0;

        /// <summary>Radial Material再構築の寿命を開始します。</summary>
        /// <returns>例外時を含め、破棄によって必ず状態を解放するスコープです。</returns>
        internal static IDisposable Begin()
        {
            s_ExplicitScopeCount++;
            return new PreparationScope();
        }

        /// <summary>テスト終了時に残留状態を破棄します。</summary>
        internal static void ResetForTests()
        {
            s_ExplicitScopeCount = 0;
        }

        private sealed class PreparationScope : IDisposable
        {
            private bool m_Disposed;

            public void Dispose()
            {
                if (m_Disposed)
                {
                    return;
                }

                m_Disposed = true;
                if (s_ExplicitScopeCount > 0)
                {
                    s_ExplicitScopeCount--;
                }
            }
        }
    }
}
