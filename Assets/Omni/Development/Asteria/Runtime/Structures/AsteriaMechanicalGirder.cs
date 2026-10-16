using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 機械的な桁（トラス）を、再帰的に作ります（手続きの幾何。画像を使わない）。
    /// 桁は、2 本の弦材（長さ方向の主材。from・to から、across の向きへ ±offset ずらした角柱）と、その間を交互に渡るジグザグの斜材からなる。
    /// 斜材は、深さが 1 増えるごとに、それ自体が小さな桁に置き換わる（再帰）。深さ 0 は、1 本の角柱（斜材の末端）。
    /// 形は from・to・across と深さだけで決まる（決定論）。三角形は、呼び出し側の AsteriaMeshKit.MaxEdge で分割される。
    /// </summary>
    public static class AsteriaMechanicalGirder{
        /// <summary>1 つの桁の寸法（m）: 弦材と斜材の断面の大きさ、弦材の中心の半幅（across の向き）、パネル（斜材 1 つの長さの目安）。</summary>
        public readonly struct Dimensions{
            public readonly float Offset,ChordSize,DiagonalSize,PanelLength;
            public Dimensions(float offset,float chordSize,float diagonalSize,float panelLength){
                this.Offset=offset;this.ChordSize=chordSize;this.DiagonalSize=diagonalSize;this.PanelLength=panelLength;
            }
            /// <summary>深さを 1 つ下げた桁の寸法（再帰の斜材の寸法。小さくして、パネルも細かくする）。</summary>
            public Dimensions Child()=>new Dimensions(Offset*0.6f,ChordSize*0.6f,DiagonalSize*0.6f,PanelLength/3f);
        }

        /// <summary>
        /// 桁を作る。from から to までの長さ方向に、across（長さに直交する向きを、この中で取り直す）の側へ弦材を置く。
        /// depth は再帰の深さ（0 = 1 本の角柱、1 = 弦材とジグザグの斜材、2 = 斜材がさらに桁）。
        /// </summary>
        public static void Build(AsteriaMeshKit kit,Vector3 from,Vector3 to,Vector3 across,int depth,Dimensions dimensions,AsteriaPart part){
            if(kit==null){throw new ArgumentNullException(nameof(kit));}
            if(depth<0){throw new ArgumentOutOfRangeException(nameof(depth));}
            Vector3 axis=to-from;
            float length=axis.magnitude;
            if(length<1e-3f){return;}
            Vector3 direction=axis/length;
            Vector3 side=across-direction*Vector3.Dot(across,direction);
            if(side.sqrMagnitude<1e-9f){return;}
            side=side.normalized;
            if(depth==0){
                Bar(kit,from,to,dimensions.DiagonalSize,part);
                return;
            }
            // 弦材（長さ方向の主材）の 2 本
            Vector3 offset=side*dimensions.Offset;
            Bar(kit,from+offset,to+offset,dimensions.ChordSize,part);
            Bar(kit,from-offset,to-offset,dimensions.ChordSize,part);
            // ジグザグの斜材: パネルごとに、弦材の一方から他方へ、交互に渡す。斜材は次の深さの桁になる（再帰）
            int panels=Math.Max(2,(int)Math.Round(length/Math.Max(dimensions.PanelLength,1f)));
            Dimensions child=dimensions.Child();
            for(int k=0;k<panels;k++){
                Vector3 p0=from+direction*(length*k/panels);
                Vector3 p1=from+direction*(length*(k+1)/panels);
                bool forward=(k&1)==0;
                Vector3 a=forward?p0+offset:p0-offset;
                Vector3 b=forward?p1-offset:p1+offset;
                Build(kit,a,b,side,depth-1,child,part);
            }
        }

        /// <summary>1 本の角柱（正方形の断面、辺の長さ size）。</summary>
        private static void Bar(AsteriaMeshKit kit,Vector3 from,Vector3 to,float size,AsteriaPart part){
            float h=size*0.5f;
            kit.Prism(new[]{new Vector2(-h,-h),new Vector2(h,-h),new Vector2(h,h),new Vector2(-h,h)},from,to,part);
        }
    }
}
