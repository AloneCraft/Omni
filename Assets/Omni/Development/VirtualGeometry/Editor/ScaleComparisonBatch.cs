using System;
using UnityEditor;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>
    /// batchmode の確認(<see cref="ScaleComparisonPlaySmoke"/>、<see cref="ScaleComparisonEditModeCheck"/>)の始め方。
    /// -executeMethod は、Editor の起動の途中(最初の Asset の更新が終わる前)に呼ばれる。そのまま Play を始めると、起動の最後に Unity が行う
    /// ドメインの再読み込みで Play が壊れ、static の状態も消えて、確認は何も再開せずに止まる(Editor は idle のまま残る)。
    /// そこで、Editor が落ち着く(コンパイルも更新も終わって、しばらく続く)まで待ってから始める。再読み込みをまたぐときは、SessionState の印で、再読み込みの後に待ち直す。
    /// </summary>
    internal static class ScaleComparisonBatch{
        // Editor が落ち着いたと見なす、更新もコンパイルも無い状態が続く秒数。
        private const double SettledSeconds=20;

        /// <summary>Editor が落ち着いてから action を 1 回だけ呼ぶ。</summary>
        internal static void WhenSettled(Action action){
            double unstableAt=EditorApplication.timeSinceStartup;
            void Poll(){
                if(EditorApplication.isCompiling||EditorApplication.isUpdating){
                    unstableAt=EditorApplication.timeSinceStartup;
                    return;
                }
                if(EditorApplication.timeSinceStartup-unstableAt<SettledSeconds){return;}
                EditorApplication.update-=Poll;
                action();
            }
            EditorApplication.update+=Poll;
        }
    }
}
