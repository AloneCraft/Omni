using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 発着台の中心の真下の昇降台（計画書 DevelopmentDocs/Plans/AsteriaNightStreet.md「決定案」のエレベーター。物語の D2 で発着台から夜の通りへ降りる）。
    /// 寸法は通りの局所座標（x = 東、s = 北。原点 O は発着台の中心の真下）: 7 × 7 m の開いた台（厚さ 0.4 m）、柱 4 本（中心 x・s = ±4.0 m、断面 0.8 m 角、
    /// 地面から発着台の下面まで）。発着台のメッシュに <see cref="OpeningSize"/> m 角の開口を設け、台が上にいるときは台の板で埋める。
    /// 開口は計画書の案の 7.6 m ではなく 7.1 m（台の縁から 5 cm）にした: 7.6 m では台の周りに 0.3 m の隙間が開き、C4 の視野の下端（俯角 約 24〜26°）に暗い筋と柱の頭が見えるため。
    /// 柱の内側の面（3.6 m）は開口の縁（3.55 m）より外なので、柱の頭は発着台の板の下に隠れる。純粋な形と寸法（Unity のオブジェクトを作らない）。
    /// </summary>
    public static class AsteriaElevatorModel{
        /// <summary>台の一辺と厚さ（m）。</summary>
        public const float PlatformSize=7f,PlatformThickness=0.4f;
        /// <summary>柱の中心の x・s（±m）と断面の一辺（m）。</summary>
        public const float PillarOffset=4f,PillarSize=0.8f;
        /// <summary>発着台の開口の一辺（m）。</summary>
        public const float OpeningSize=7.1f;
        /// <summary>発着台の板の厚さ（m。AsteriaLandmarkModel.HeroTowers の円柱の高さ）。</summary>
        public const float PadThickness=4f;
        /// <summary>下に着いたときの台の上面の、通りの床からの高さ（m。床と、床の上 2 cm の導線の発光の帯と同じ面に重ねない）。</summary>
        public const double BottomClearance=0.08;

        /// <summary>柱 4 本の外接箱（通りの局所 x・s、広げる前）。歩行の障害物の元。</summary>
        public static AsteriaWalkBox[] PillarFootprints(){
            var boxes=new AsteriaWalkBox[4];
            int k=0;
            foreach(int sx in new[]{-1,1}){
                foreach(int ss in new[]{-1,1}){boxes[k++]=AsteriaWalkBox.Centered(sx*PillarOffset,ss*PillarOffset,PillarSize,PillarSize);}
            }
            return boxes;
        }

        /// <summary>
        /// 柱 4 本（名所の塔の Site の局所。発着台の中心は北 padNorth m、柱は地面 y = 0 から発着台の下面 padAltitude − PadThickness まで）を kit へ加える。
        /// 柱は夜の通りの設備なので、名所の塔の照らし上げ（kit の Occlusion = −1 の印。AsteriaStructurePass.hlsl の flood）を受けない: 受けると、足元から
        /// 約 300 m の高さまで投光で白く明るく写り（暗い金属の反射率 0.09 でも夜の露出の補償で）、D2 の降下で通りの上を斜めに伸びる白い太い線になった（昼は暗い）。
        /// kit の UV2 の状態（Occlusion・OcclusionGround・Seed）は柱の間だけ 0（暗くせず、照らさない）にして、元へ戻す。
        /// </summary>
        public static void AddPillars(AsteriaMeshKit kit,float padNorth,float padAltitude){
            float top=padAltitude-PadThickness;
            float occlusion=kit.Occlusion,ground=kit.OcclusionGround,seed=kit.Seed;
            kit.Occlusion=0f;kit.OcclusionGround=0f;kit.Seed=0f;
            foreach(int sx in new[]{-1,1}){
                foreach(int ss in new[]{-1,1}){
                    kit.Box(new Vector3(sx*PillarOffset,top/2,padNorth+ss*PillarOffset),new Vector3(PillarSize,top,PillarSize),AsteriaPart.Dark);
                }
            }
            kit.Occlusion=occlusion;kit.OcclusionGround=ground;kit.Seed=seed;
        }

        /// <summary>
        /// 開口のある発着台（円板 半径 radius・厚さ height、中心の opening m 角の穴、segments 角形）。円周の点と同じ角度の正方形の縁の点を四角形で結ぶので、
        /// 正方形の角（45° おき）が円周の分割の点に乗るよう segments は 8 の倍数。上面・下面・外周の壁・開口の内側の壁を作る。
        /// </summary>
        public static void PadWithOpening(AsteriaMeshKit kit,Vector3 bottomCenter,float radius,float height,float opening,int segments,AsteriaPart part){
            if(segments<8||segments%8!=0){throw new ArgumentException("segments は 8 の倍数です。",nameof(segments));}
            if(!(opening>0)||!(opening/2*Mathf.Sqrt(2f)<radius)){throw new ArgumentException("開口が円板に収まりません。",nameof(opening));}
            float half=opening/2;
            Vector3 up=Vector3.up*height;
            Vector3 Circle(float a)=>bottomCenter+new Vector3(Mathf.Cos(a),0,Mathf.Sin(a))*radius;
            Vector3 Square(float a){
                float c=Mathf.Cos(a),s=Mathf.Sin(a);
                float t=half/Mathf.Max(Mathf.Abs(c),Mathf.Abs(s));
                return bottomCenter+new Vector3(c*t,0,s*t);
            }
            for(int k=0;k<segments;k++){
                float a0=2*Mathf.PI*k/segments,a1=2*Mathf.PI*(k+1)/segments;
                Vector3 o0=Circle(a0),o1=Circle(a1),i0=Square(a0),i1=Square(a1);
                Vector3 mid=new Vector3(Mathf.Cos((a0+a1)/2),0,Mathf.Sin((a0+a1)/2));
                kit.Quad(o0,o1,o1+up,o0+up,mid,part);
                // 上面・下面は円柱の蓋（AsteriaMeshKit.Cap）と同じ UV（x + z, y）の多角形にする（Light の部位の 50 m の目地が、分割の境で出ない）
                kit.Polygon(new[]{i0+up,o0+up,o1+up,i1+up},Vector3.up,part);
                kit.Polygon(new[]{i1,o1,o0,i0},Vector3.down,part);
            }
            // 開口の内側の壁（外向き = 開口の中心へ）
            Vector3 c00=bottomCenter+new Vector3(-half,0,-half),c10=bottomCenter+new Vector3(half,0,-half),c11=bottomCenter+new Vector3(half,0,half),c01=bottomCenter+new Vector3(-half,0,half);
            kit.Quad(c00,c10,c10+up,c00+up,Vector3.forward,part);
            kit.Quad(c10,c11,c11+up,c10+up,Vector3.left,part);
            kit.Quad(c11,c01,c01+up,c11+up,Vector3.back,part);
            kit.Quad(c01,c00,c00+up,c01+up,Vector3.right,part);
        }

        /// <summary>
        /// 台（板は発着台と同じ部位、下に縁の梁）。頂点は上にいるときの Site の局所（中心 (0, padAltitude, padNorth)、上面 y = padAltitude）で作る:
        /// 上面の UV（x + z, y）が発着台の上面と同じ値になり、上にいるとき見分けがつかない。台の Logical の位置は Site の局所で (0, 上面の高さ − padAltitude, 0)（<see cref="PlatformOffsetY"/>）。
        /// </summary>
        public static AsteriaMeshKit Platform(float padNorth,float padAltitude){
            var kit=new AsteriaMeshKit();
            var c=new Vector3(0,padAltitude,padNorth);
            kit.Box(c+new Vector3(0,-PlatformThickness/2,0),new Vector3(PlatformSize,PlatformThickness,PlatformSize),AsteriaPart.Light);
            float edge=PlatformSize/2-0.15f;
            kit.Box(c+new Vector3(0,-PlatformThickness-0.2f,edge),new Vector3(PlatformSize,0.4f,0.3f),AsteriaPart.Dark);
            kit.Box(c+new Vector3(0,-PlatformThickness-0.2f,-edge),new Vector3(PlatformSize,0.4f,0.3f),AsteriaPart.Dark);
            kit.Box(c+new Vector3(edge,-PlatformThickness-0.2f,0),new Vector3(0.3f,0.4f,PlatformSize-0.6f),AsteriaPart.Dark);
            kit.Box(c+new Vector3(-edge,-PlatformThickness-0.2f,0),new Vector3(0.3f,0.4f,PlatformSize-0.6f),AsteriaPart.Dark);
            return kit;
        }

        /// <summary>台の上面を通りの局所の高さ height に置くときの、台の Logical の Site の局所の高さ（m。メッシュの上面は Site の局所 padAltitude）。</summary>
        public static double PlatformOffsetY(double height,double originSiteY,double padAltitude)=>originSiteY+height-padAltitude;

        /// <summary>
        /// 台が上にいるときの上面の、通りの局所の高さ（m）。発着台の上面（Site の局所 padAltitude。メッシュは地表の丸みで padNorth² / 2R 下がる）から、原点 O の Site の高さを引く。
        /// </summary>
        public static double TopHeight(double padAltitude,double padNorth,double curvatureRadius,double originSiteY){
            double sag=curvatureRadius>0?padNorth*padNorth/(2*curvatureRadius):0;
            return padAltitude-sag-originSiteY;
        }

        /// <summary>目の高さ eye（通りの局所 y、m）に立つときの台の上面の高さ。下は BottomClearance、上は top で止める。</summary>
        public static double PlatformHeightForEye(double eye,double top)=>Math.Clamp(eye-AsteriaFreeCameraModel.EyeHeight,BottomClearance,Math.Max(BottomClearance,top));
    }
}
