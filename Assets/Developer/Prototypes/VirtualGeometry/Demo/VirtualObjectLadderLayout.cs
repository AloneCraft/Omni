using System;
using System.Globalization;
using System.Text;
using Unity.Mathematics;
using UnityEngine;
using Omni.VirtualObject;

namespace VirtualGeometry.Omni{
    /// <summary>VirtualObjectLadder の 7 つのステーションの種類。</summary>
    public enum LadderStationKind{
        GameObject,
        Vfx,
        ProceduralMesh,
        Script,
        VgCell,
        FailClosed,
        Hysteresis,
    }

    /// <summary>
    /// VirtualObjectLadder（VO 層の表現と選択を通しで見る検証 Scene）の配置と判定の約束。Unity の型に触らない値と式だけを持つ（EditMode で試せる）。
    /// 7 つのステーションを x 方向に <see cref="Spacing"/> m 間隔で並べ、カメラは見たいステーションの手前（−Z 側、距離 D）から +Z へ向いて見る。
    /// 段は 4 つ（段 0 = 何も描かない、段 1〜3 = 色違いの表現）で、段へ上がる画素の大きさは <see cref="EnterPixels"/>（画素基準なので、視野角や解像度が変わっても同じ画素で切り替わる）。
    /// 段の色は <see cref="LevelColors"/>。撮った画像の画素の色から、どの段が描かれているかを <see cref="ClassifyLevel"/> で判定する。
    /// </summary>
    public static class VirtualObjectLadderLayout{
        public const int StationCount=7;
        public const int LevelCount=4;
        public const double Spacing=10;
        /// <summary>対象の外接球の半径（m）。ステーションの表現はどれもこの半径の球。</summary>
        public const double Radius=1;
        public const double Hysteresis=1.25;
        public const double DefaultFovDegrees=50;
        public const double NearestDistance=2.5;
        public const double FarthestDistance=150;
        /// <summary>段 1・2・3 へ上がる画素の大きさ（昇順、ヒステリシスは別）。</summary>
        public static readonly double[] EnterPixels={40,160,480};

        public static readonly string[] StationNames={"GameObject","VFX","ProceduralMesh","Script","VgCell","Fail Closed","ヒステリシス"};
        public static readonly string[] ButtonNames={"近づく","遠ざかる","往復(自動)","失敗を起こす","準備を遅く","画角 50°/30°","次の台","描画 対数/標準","VO 枠"};

        /// <summary>ボタンのマウスオーバー説明（<see cref="ButtonNames"/> と同じ順）。</summary>
        public static readonly string[] ButtonDescriptions={
            "見ている台へ 25% 近づく（距離 ÷ 1.25。最も近い 2.5 m まで）。",
            "見ている台から 25% 遠ざかる（距離 × 1.25。最も遠い 150 m まで）。",
            "150 m と 2.5 m の間を、対数の速さで自動で往復する（片道 20 秒）。もう一度押すと止まる。",
            "Fail Closed の台の段 2 の表示（Show）を失敗させる。失敗中は段 1 のまま、理由が赤で出る。もう一度押すと直り、段 2 へ上がる。",
            "GameObject の台の生成を 90 フレーム遅らせる。準備待ちの間は、今の段を描き続ける。",
            "縦の視野角を 50° と 30° で切り替える。段は画素で決まるので、同じ画素で切り替わる（距離は変わる）。",
            "見る台を次へ移す（GameObject → VFX → ProceduralMesh → Script → VgCell → Fail Closed → ヒステリシス）。距離はそのまま。",
            "対数描画（Radial）と標準描画を切り替える。VO は描画方式に依らず、VG の床は配置が Radial ↔ Unity の world 空間に替わる。",
            "VO の置換を画面に重ねる（デバッグ）。実線 = VO の表現に置き換わっている、点線 = 置き換えていない、点滅 = 準備待ち、赤 = 失敗。",
        };

        /// <summary>段 0 は何も描かない（背景）。段 1 青、段 2 紫、段 3 橙。VG の床（緑）と背景（黒）、VFX の白とは色相が離れている。</summary>
        public static readonly Color32[] LevelColors={
            new Color32(0,0,0,0),
            new Color32(40,90,255,255),
            new Color32(230,30,200,255),
            new Color32(255,140,20,255),
        };

        /// <summary>ステーション i の中心（m）。中央のステーション（3）が原点。</summary>
        public static double3 StationPosition(int index){
            if(index<0||index>=StationCount){throw new ArgumentOutOfRangeException(nameof(index));}
            return new double3((index-3)*Spacing,0,0);
        }

        /// <summary>ステーション i を、手前 distance m から見るカメラの位置。</summary>
        public static double3 CameraPosition(int index,double distance){
            return StationPosition(index)+new double3(0,0,-Math.Max(0,distance));
        }

        /// <summary>半径 <see cref="Radius"/> の対象が pixels 画素に見える距離（m）。</summary>
        public static double DistanceForPixels(double pixels,double fovDegrees,double screenHeight){
            return VirtualObjectSelector.DistanceForPixels(2*Radius,pixels,fovDegrees*Math.PI/180,screenHeight);
        }

        /// <summary>段 level（1〜3）へ、ヒステリシスを含めて上がる距離（m）。これより近いと上がる。</summary>
        public static double EnterDistance(int level,double fovDegrees,double screenHeight){
            if(level<1||level>=LevelCount){throw new ArgumentOutOfRangeException(nameof(level));}
            return DistanceForPixels(EnterPixels[level-1]*Hysteresis,fovDegrees,screenHeight);
        }

        /// <summary>段 level（1〜3）から下がる距離（m）。これより遠いと下がる。</summary>
        public static double LeaveDistance(int level,double fovDegrees,double screenHeight){
            if(level<1||level>=LevelCount){throw new ArgumentOutOfRangeException(nameof(level));}
            return DistanceForPixels(EnterPixels[level-1]/Hysteresis,fovDegrees,screenHeight);
        }

        /// <summary>画素の大きさ pixels の対象を、画素の大きさだけで決まる段（ヒステリシスなし）にした値。</summary>
        public static int IdealLevel(double pixels){
            int level=0;
            while(level<LevelCount-1&&pixels>=EnterPixels[level]){level++;}
            return level;
        }

        /// <summary>段 1〜3 の色相（HSV の H、0〜1）。撮影の色空間（線形か sRGB か）に左右されにくいよう、色相で見分ける。</summary>
        public static readonly float[] LevelHues={0f,0.64f,0.87f,0.055f};

        /// <summary>
        /// 画素の色が、段 1〜3 のどの色か（色相が hueTolerance 以内で、彩度と明るさが足りるとき）。どれにも近くなければ 0（背景、段の色でない画素）。
        /// </summary>
        public static int ClassifyLevel(Color32 pixel,float hueTolerance=0.045f){
            Color.RGBToHSV(new Color32(pixel.r,pixel.g,pixel.b,255),out float hue,out float saturation,out float value);
            if(saturation<0.5f||value<0.12f){return 0;}
            int best=0;float bestDistance=float.MaxValue;
            for(int level=1;level<LevelCount;level++){
                float d=Math.Abs(hue-LevelHues[level]);
                d=Math.Min(d,1f-d);
                if(d<=hueTolerance&&d<bestDistance){best=level;bestDistance=d;}
            }
            return best;
        }

        /// <summary>画素の列 pixels のうち、各段の色の画素の数（長さ <see cref="LevelCount"/>。0 番は段の色でない画素）。</summary>
        public static int[] CountLevels(Color32[] pixels,float hueTolerance=0.045f){
            var counts=new int[LevelCount];
            if(pixels==null){return counts;}
            for(int i=0;i<pixels.Length;i++){counts[ClassifyLevel(pixels[i],hueTolerance)]++;}
            return counts;
        }

        /// <summary>画素の数が最も多い段（段 1〜3 のどれも minimum 画素未満なら 0）。</summary>
        public static int DominantLevel(int[] counts,int minimum){
            int best=0;int bestCount=minimum-1;
            for(int level=1;level<LevelCount&&level<counts.Length;level++){
                if(counts[level]>bestCount){best=level;bestCount=counts[level];}
            }
            return best;
        }

        /// <summary>HUD の 1 行。</summary>
        public static string FormatRow(string name,double pixels,int ideal,int desired,int level,bool desiredReady,int transitions,string failure,int triangles,long bytes){
            var text=new StringBuilder();
            text.Append(name).Append("  ").Append(pixels.ToString("0",CultureInfo.InvariantCulture)).Append("px");
            text.Append("  理想").Append(ideal).Append(" 望み").Append(desired).Append(" 描く").Append(level);
            if(desired>level){text.Append(desiredReady?" (上がる)":" <color=#ffd070>(準備待ち)</color>");}
            text.Append("  遷移").Append(transitions);
            text.Append("  ").Append(triangles.ToString(CultureInfo.InvariantCulture)).Append("三角形 ").Append(bytes.ToString(CultureInfo.InvariantCulture)).Append("B");
            if(!string.IsNullOrEmpty(failure)){text.Append("  <color=#ff8080>失敗: ").Append(failure).Append("</color>");}
            return text.ToString();
        }

        /// <summary>
        /// ヒステリシスのステーション用: 画素の大きさを enter×(1+amplitude×sin) に固定する半径（m）。distance m 離れた、縦の視野角 fovDegrees・高さ screenHeight の画面で、
        /// 対象の直径がその画素に見える球の半径。amplitude が (Hysteresis − 1) 未満なら、段は 1 回も行き来しない。
        /// </summary>
        public static double RadiusForPixels(double pixels,double distance,double fovDegrees,double screenHeight){
            if(!(pixels>0)||!(distance>0)||!(fovDegrees>0)||!(screenHeight>0)){return 0;}
            double angular=pixels/screenHeight*fovDegrees*Math.PI/180;
            return distance*Math.Sin(Math.Min(angular,Math.PI)*0.5);
        }
    }
}
