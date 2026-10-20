using System;
using UnityEngine;

namespace VirtualizedGeometry{
    /// <summary>
    /// ビルド済みmeshのGPU geometry(頂点・index の pool)の、全 asset を合わせた上限。asset ごとの予算(<see cref="VirtualGeometryStreamingSettings.GpuGeometryBudgetBytes"/>)は
    /// asset の数だけ足し合わさるので、種類の多いシーンで VRAM が際限なく増える。作る pool の大きさを、この上限の残りで抑える。
    /// 残りが root の page(最小)にも足りないときは作らず(呼び出し側が Proxy へ退避する)、理由を返す。
    /// </summary>
    public static class VirtualGeometryGpuBudget{
        /// <summary>既定: Windows は 1 GiB、WebGL は 256 MiB。</summary>
        public static long DefaultLimitBytes=>Application.platform==RuntimePlatform.WebGLPlayer?256L*1024*1024:1024L*1024*1024;
        private static long limit=-1;
        private static long reserved;
        private static readonly object gate=new object();

        /// <summary>上限(byte)。設定していなければ <see cref="DefaultLimitBytes"/>。</summary>
        public static long LimitBytes{
            get{lock(gate){return limit>=0?limit:DefaultLimitBytes;}}
            set{lock(gate){limit=Math.Max(0,value);}}
        }

        /// <summary>いま確保済みの量(byte)。</summary>
        public static long ReservedBytes{get{lock(gate){return reserved;}}}

        /// <summary>
        /// wanted を確保する。残りが wanted に足りなければ、残りの分だけ(wanted を超えない範囲で)確保して granted に返す。残りが minimum に満たなければ何も確保せず false。
        /// </summary>
        public static bool TryReserve(long wanted,long minimum,out long granted){
            if(wanted<0||minimum<0||minimum>wanted){throw new ArgumentOutOfRangeException(nameof(wanted));}
            lock(gate){
                long available=Math.Max(0,(limit>=0?limit:DefaultLimitBytes)-reserved);
                if(available<minimum){granted=0;return false;}
                granted=Math.Min(wanted,available);
                reserved+=granted;
                return true;
            }
        }

        public static void Release(long bytes){
            if(bytes<=0){return;}
            lock(gate){reserved=Math.Max(0,reserved-bytes);}
        }

        /// <summary>設定を既定へ戻し、確保の記録を捨てる(試験とドメイン再読み込みの前)。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Reset(){
            lock(gate){limit=-1;reserved=0;}
        }
    }
}
