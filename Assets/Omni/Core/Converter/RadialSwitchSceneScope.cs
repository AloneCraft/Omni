using System;
using System.Collections.Generic;
using UnityEngine.SceneManagement;

namespace Omni.Converter
{
    /// <summary>
    /// 統合切替（標準／対数）が走査・変更するSceneを一時的に限定します。限定していない間は、
    /// 従来どおりロード済みの全Sceneが対象です。ほかのSceneを開いたまま特定のSceneだけを
    /// 切り替える検証（Radialの生成物は追跡せず、保存済みSceneは標準状態）で使います。
    /// </summary>
    public static class RadialSwitchSceneScope
    {
        private static HashSet<Scene> s_Scenes;

        /// <summary>プロジェクト全体に作用する保守処理を挟めない限定切替かを返します。</summary>
        public static bool IsLimited => s_Scenes != null;

        /// <summary>Disposeまでの間、切替の対象を指定したSceneだけにします。入れ子にはできません。</summary>
        public static IDisposable Limit(IEnumerable<Scene> scenes)
        {
            if (s_Scenes != null)
            {
                throw new InvalidOperationException("RadialSwitchSceneScope cannot be nested.");
            }
            s_Scenes = new HashSet<Scene>(scenes ?? Array.Empty<Scene>());
            return new Release();
        }

        /// <summary>指定Sceneが現在の切替対象かを返します。</summary>
        public static bool Includes(Scene scene)
        {
            return s_Scenes == null || s_Scenes.Contains(scene);
        }

        private sealed class Release : IDisposable
        {
            private bool m_Disposed;

            public void Dispose()
            {
                if (this.m_Disposed)
                {
                    return;
                }
                this.m_Disposed = true;
                s_Scenes = null;
            }
        }
    }
}
