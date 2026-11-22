using System;
using System.Collections.Generic;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>
    /// 汎用メッシュの VG(<see cref="VirtualGeometryGeometryRenderer"/>)が使うフレームの番号。Play 中も Edit Mode でも進み、戻らない。
    /// <para>
    /// Edit Mode では Unity のプレイヤーループが回る保証が無く、<see cref="Time.frameCount"/> が進まないことがある
    /// (2026-11-22、共有の Editor で 60 秒の間 1 のままで、<c>ExecuteAlways</c> の Update も 1 回も呼ばれなかった。
    /// <see cref="UnityEditor.EditorApplication.QueuePlayerLoopUpdate"/> を毎回頼んでも、Scene ビューを開いても変わらなかった)。
    /// 番号が進まないと、読み込みが始まらず(置き場の Tick が呼ばれない)、「同じフレームなら前の答えを使う」判定が古い答えを返し続ける。
    /// </para>
    /// <para>
    /// Play 中は Unity のフレームが変わるたびに 1 つ、Edit Mode では Editor の更新(EditorApplication.update)ごとに 1 つ進む。
    /// Edit Mode では、登録された描画器の毎フレームの処理を Editor の更新から呼ぶ(Unity の Update が回ったときは、同じ番号の二度目として飛ばされる)。
    /// Play と Edit Mode を行き来しても番号は戻らない(読み込みの古さの計算が負にならない)。
    /// </para>
    /// </summary>
    internal static class VirtualGeometryFrameClock{
        private static int current;
        private static int lastPlayFrame=-1;
        private static readonly List<Action> editModeTicks=new List<Action>();

        /// <summary>今のフレームの番号。主スレッドからだけ読む(<see cref="Time.frameCount"/> と同じ)。</summary>
        internal static int Current{
            get{
                if(Application.isPlaying){
                    int frame=Time.frameCount;
                    if(frame!=lastPlayFrame){lastPlayFrame=frame;current++;}
                }
                return current;
            }
        }

        /// <summary>Edit Mode で、Editor の更新ごとに呼ぶ処理を登録する(Play 中は呼ばない)。</summary>
        internal static void AddEditModeTick(Action tick){if(!editModeTicks.Contains(tick)){editModeTicks.Add(tick);}}
        internal static void RemoveEditModeTick(Action tick){editModeTicks.Remove(tick);}

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void Install(){
            UnityEditor.EditorApplication.update-=EditorUpdate;
            UnityEditor.EditorApplication.update+=EditorUpdate;
        }

        private static void EditorUpdate(){
            if(Application.isPlaying){return;}
            current++;
            // 呼んだ先が自分を外しても数え漏れないよう、後ろから呼ぶ
            for(int i=editModeTicks.Count-1;i>=0;i--){
                if(i>=editModeTicks.Count){continue;}
                try{editModeTicks[i]();}
                catch(Exception error){Debug.LogException(error);}
            }
        }
#endif
    }
}
