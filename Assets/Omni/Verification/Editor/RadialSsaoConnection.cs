using System;
using Omni.Editor.Build;
using UnityEngine;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 標準のまま Radial のカメラを有効にして撮る採点（標準 ↔ Radial の比較）の間だけ、URP の SSAO を Radial 対応の生成物へ接続します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// Radial の描画では、対数への切替が SSAO を Radial 対応の生成物（<see cref="OmniSsaoResourceAdapter"/>）へ接続します。
    /// 採点は標準の状態のまま Radial のカメラだけを有効にするので、そのままだと URP 原本の SSAO で撮ってしまい、
    /// SSAO が深度を読む Module（VFX の 04_UnlitMesh・15_URPLitMesh）で標準との差が出て不合格になる
    /// （2026-10-09 に観測: 原本 14/17、接続 16/17。残る 1 件は既知の 05_UnlitCube）。差の機構（原本の SSAO が Radial の描画の深度を
    /// 標準の射影として読む）は推測で、未検証です。
    /// </para>
    /// <para>
    /// 最初の取得で、まだ接続していなければ接続し、最後の解放で元（URP 原本）へ戻します。既に接続していた（Radial の状態）なら
    /// 触りません。入れ子で取得でき、接続を戻すのは接続した側だけです。接続に失敗したら、Radial の比較は意味を持たないので例外で止めます。
    /// 取得の状態は静的なので、採点の途中でドメインの再読み込みが起きると接続だけが残ります（そのときは Manager の Shaders タブで戻す）。
    /// </para>
    /// </remarks>
    internal static class RadialSsaoConnection
    {
        private static int s_Holders;
        private static bool s_Owned;

        /// <summary>SSAO が今、Radial 対応の生成物へ接続されているかです。</summary>
        internal static bool IsConnected => OmniSsaoResourceAdapter.IsConnectedToGenerated();

        /// <summary>取得したままの数です（テスト用）。</summary>
        internal static int HolderCount => s_Holders;

        /// <summary>接続を取得します。戻り値を <c>Dispose</c> すると解放します（最後の解放で、接続した分だけを戻す）。</summary>
        internal static IDisposable Acquire()
        {
            if (s_Holders == 0)
            {
                s_Owned = false;
                if (!OmniSsaoResourceAdapter.IsConnectedToGenerated())
                {
                    if (!OmniSsaoResourceAdapter.TryInstall(out string error))
                    {
                        // 接続した後の検証で失敗したときは、接続が残る（取得の前は未接続だった）。戻してから止める。
                        if (OmniSsaoResourceAdapter.IsConnectedToGenerated() &&
                            !OmniSsaoResourceAdapter.TryRestore(out string rollbackError))
                        {
                            error += "（戻せませんでした: " + rollbackError + "）";
                        }

                        throw new InvalidOperationException(
                            "Radial 対応の SSAO を接続できないので、Radial の比較を止めました: " + error);
                    }

                    s_Owned = true;
                }
            }

            s_Holders++;
            return new Handle();
        }

        private static void Release()
        {
            if (s_Holders <= 0) return;
            s_Holders--;
            if (s_Holders != 0 || !s_Owned) return;
            s_Owned = false;
            // 例外にすると採点の本来の例外を隠すので、戻せなかったことは記録だけにする。
            if (!OmniSsaoResourceAdapter.TryRestore(out string error))
            {
                Debug.LogError("[Omni Verification] SSAO を URP 原本へ戻せませんでした。Manager の Shaders タブで戻してください: " + error);
            }
        }

        private sealed class Handle : IDisposable
        {
            private bool m_Disposed;

            public void Dispose()
            {
                if (m_Disposed) return;
                m_Disposed = true;
                Release();
            }
        }
    }
}
