using System;
using UnityEngine;

namespace Omni.VirtualObject{
    /// <summary>
    /// Virtual Object の表現の選択（DevelopmentDocs/Plans/AsteriaVirtualObject.md の不変条件 1・2）。画面上の大きさ（画素）だけで表現の段（0 が最も粗い）を選ぶ。
    /// 段 i + 1 へ上がる画素の大きさ enter[i] は、対象ごとではなく段ごとの共通の値にできる（距離の m ではなく画素で決めるので、視野角や解像度が変わっても矛盾しない）。
    /// ヒステリシス: 上がるには enter × hysteresis 以上、下がるには enter ÷ hysteresis 未満が要る（境で行き来しない）。
    /// 準備待ち: 上の段は準備ができている（ready）ときだけ選ぶ。できていなければ今の段のまま描き続ける（VG の「子が揃うまで親を描く」と同じ）。
    /// Asteria の型には依存しない（後で VG へ統合するときにそのまま移せる）。
    /// </summary>
    public sealed class VirtualObjectSelector{
        private readonly double[] enter;
        private readonly double hysteresis;

        /// <param name="enterPixels">段 i + 1 へ上がる画素の大きさ（昇順、正）。段の数は enterPixels.Length + 1。</param>
        /// <param name="hysteresis">1 以上。大きいほど段の境で行き来しにくい。</param>
        public VirtualObjectSelector(double[] enterPixels,double hysteresis=1.25){
            if(enterPixels==null){throw new ArgumentNullException(nameof(enterPixels));}
            if(!(hysteresis>=1)){throw new ArgumentOutOfRangeException(nameof(hysteresis),"1 以上にします。");}
            for(int i=0;i<enterPixels.Length;i++){
                if(!(enterPixels[i]>0)||(i>0&&!(enterPixels[i]>enterPixels[i-1]))){throw new ArgumentException("画素の大きさは正の昇順にします。",nameof(enterPixels));}
            }
            this.enter=(double[])enterPixels.Clone();
            this.hysteresis=hysteresis;
        }

        /// <summary>段の数。</summary>
        public int LevelCount=>this.enter.Length+1;

        /// <summary>
        /// 次の段を返します。pixels は対象の画面上の大きさ（画素。NaN・負は 0 として最も粗い段）、current は今の段、ready は「その段が描ける状態か」（null なら常に true）。
        /// 一度に複数の段を上がれる（遠くから急に近づいたとき）。準備ができていない段で止まる（その下までで止まり、上は選ばない）。
        /// </summary>
        public int Select(double pixels,int current,Func<int,bool> ready=null){
            if(current<0||current>=this.LevelCount){throw new ArgumentOutOfRangeException(nameof(current));}
            if(!(pixels>0)){pixels=0;}
            int level=current;
            while(level<this.LevelCount-1&&pixels>=this.enter[level]*this.hysteresis&&(ready==null||ready(level+1))){level++;}
            while(level>0&&pixels<this.enter[level-1]/this.hysteresis){level--;}
            return level;
        }

        /// <summary>ヒステリシスなしの段（画素の大きさだけで決まる、状態を持たない値。診断と初期化に使う）。</summary>
        public int Ideal(double pixels){
            if(!(pixels>0)){return 0;}
            int level=0;
            while(level<this.LevelCount-1&&pixels>=this.enter[level]){level++;}
            return level;
        }

        /// <summary>
        /// 縦の視野角 fovRadians・画面の高さ screenHeight（画素）の射影の倍率（画素 / 距離 1 あたりの長さ。長さ L が距離 d で L × 倍率 / d 画素に見える）。
        /// VG の <c>PlanetSelectionView.ProjectionScale</c> と同じ意味。
        /// </summary>
        /// <remarks>
        /// VO は VG を参照しない（どちらも単独で取り込める）ので、VG の <c>VirtualGeometryScreenSize</c> と同じ式をここに持つ。
        /// 演算の順序が変わると float の結果が bit 単位で変わり、VG と VO の選択の境目がずれる。式を変えるときは両方を変え、
        /// 同じ値になることを試験（<c>VirtualObjectSelectorTests</c>）で確かめる。
        /// </remarks>
        public static float ProjectionScale(float fovRadians,float screenHeight){
            return 0.5f*screenHeight/Mathf.Tan(0.5f*fovRadians);
        }

        /// <summary>
        /// 長さ length が距離 distance で画面に占める大きさ（画素。小さい角の直線近似 length × projectionScale / distance）。
        /// VG の <c>PlanetCellSelector.ScreenError</c>（quad の弧の長さ × 倍率 × 射影の倍率 ÷ 距離）はこの式で、VO の選択（Select）が使う画素の大きさと同じ尺度になる。
        /// </summary>
        public static float LinearScreenSize(float length,float distance,float projectionScale){
            return length*projectionScale/distance;
        }

        /// <summary>半径 radius（m）の対象が、距離 distance（m）で画面の高さ screenHeight（画素）に占める直径（画素）。fovRadians は縦の視野角。</summary>
        public static double ProjectedPixels(double radius,double distance,double fovRadians,double screenHeight){
            if(!(distance>0)||!(radius>0)||!(fovRadians>0)||!(screenHeight>0)){return 0;}
            // 近いほど大きく、球の中にいれば 180°
            double angular=distance<=radius?Math.PI:2*Math.Asin(radius/distance);
            return Math.Min(angular,Math.PI)/fovRadians*screenHeight;
        }

        /// <summary>直径 size（m）の対象が pixels（画素）に見える距離（m）。ProjectedPixels の逆（小さい角の近似でなく、正確な逆）。</summary>
        public static double DistanceForPixels(double size,double pixels,double fovRadians,double screenHeight){
            if(!(size>0)||!(pixels>0)||!(fovRadians>0)||!(screenHeight>0)){return double.PositiveInfinity;}
            double angular=pixels/screenHeight*fovRadians;
            if(angular>=Math.PI){return size*0.5;}
            return size*0.5/Math.Sin(angular*0.5);
        }
    }
}
