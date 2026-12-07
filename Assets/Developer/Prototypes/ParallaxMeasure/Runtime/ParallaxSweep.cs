using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace ParallaxMeasure{
    /// <summary>方式と目の高さ 1 組の測定結果。</summary>
    [Serializable]
    public sealed class SweepEntry{
        public float eyeHeight;
        public string label;
        public ParallaxMode mode;
        public float minEyeUp;
        /// <summary>Off と比べた絵の差(diffMean, diffOver8)と、視差で動いた座標の大きさ(shift*)。</summary>
        public BandStats[] bands;
        /// <summary>目を横へ動かしたときの、同じ面の点での視差のずれの変化(shift*)。</summary>
        public BandStats[] motion;
        /// <summary>GPU の視差の大きさと CPU の基準の食い違い(mm)。</summary>
        public int oracleCount;
        public float oracleMedianMm;
        public float oracleP99Mm;
        public float oracleMaxMm;
        /// <summary>幾何(Analytic の幾何出力)で地面になる画素数。</summary>
        public int geometryGroundPixels;
        /// <summary>そのうち、URP の camera の絵(この方式)で地面の色が描かれていた画素数(背景色でも真っ黒でもない)。</summary>
        public int cameraGroundPixels;
        /// <summary>同じ(Off)。</summary>
        public int cameraGroundPixelsOff;
        /// <summary>地面が画面の 2 割以上を占め、Off とこの方式の絵の両方で、その 9 割以上に地面の色が描かれている。false なら比較の数値は無効。</summary>
        public bool drawn;
    }

    /// <summary>1 つの測定の全体。</summary>
    [Serializable]
    public sealed class SweepResult{
        public int width;
        public int height;
        public float lookDistance;
        public float verticalFov;
        public float lateralMeters;
        public float heightScale;
        /// <summary>Off の URP camera の絵と Analytic の色の、平均絶対差(0〜255)。2 つの経路が同じ絵を描いていることの確認。</summary>
        public float pathAgreementMean;
        public float pathAgreementOver8;
        public List<SweepEntry> entries=new List<SweepEntry>();
    }

    /// <summary>
    /// 目の高さ × 方式の測定を実行する。Off を基準にして、方式ごとに
    ///   絵の差(Off と比べる)、視差で動いた座標、目を横へ動かしたときのずれの変化、CPU の基準との食い違い
    /// を距離の帯ごとに求める。
    /// </summary>
    public static class ParallaxSweep{
        /// <summary>
        /// configs の先頭は何でもよい(Off は内部で基準として使う)。各 config の mode が Off のものは測らない。
        /// </summary>
        /// <summary>地面が画面に占める割合の下限。これ未満なら「描かれていない」とみなして比較を無効にする。</summary>
        public const float MinGroundFraction=0.2f;
        /// <summary>幾何で地面になる画素のうち、camera の絵に地面の色が描かれていなければならない割合の下限。</summary>
        public const float MinDrawnFraction=0.9f;

        public static SweepResult Run(ParallaxBench bench,float[] eyeHeights,(string label,ParallaxSettings settings)[] configs,
            int width,int height,float lookDistance,float verticalFov,float lateralMeters,Action<string> log=null){
            var result=new SweepResult{width=width,height=height,lookDistance=lookDistance,verticalFov=verticalFov,lateralMeters=lateralMeters};
            if(configs.Length>0){result.heightScale=configs[0].settings.heightScale;}
            float[] edges=ParallaxStats.DefaultEdges;
            bool agreementDone=false;
            foreach(float eye in eyeHeights){
                ViewPose pose=ViewPose.Looking(eye,0f,lookDistance,verticalFov,width,height);
                ViewPose moved=pose.WithLateral(lateralMeters);
                ParallaxSettings off=configs[0].settings.With(ParallaxMode.Off,configs[0].settings.minEyeUp);
                bench.Apply(off);
                Color32[] offImage=bench.CaptureCamera(pose);
                if(!agreementDone&&eye>=0.5f){
                    // 経路の一致は、面が大きく写る視点で 1 回だけ確かめる。
                    float[] analytic=bench.RenderAnalytic(pose);
                    float[] geomOff=bench.RenderGeometry(pose);
                    Agreement(analytic,geomOff,offImage,pose,result);
                    agreementDone=true;
                }
                foreach((string label,ParallaxSettings settings) in configs){
                    if(settings.mode==ParallaxMode.Off){continue;}
                    bench.Apply(settings);
                    Color32[] onImage=bench.CaptureCamera(pose);
                    float[] geom=bench.RenderGeometry(pose);
                    float[] geomMoved=bench.RenderGeometry(moved);
                    var entry=new SweepEntry{eyeHeight=eye,label=label,mode=settings.mode,minEyeUp=settings.minEyeUp};
                    entry.bands=ParallaxStats.Summarize(geom,pose,offImage,onImage,edges);
                    entry.motion=ParallaxStats.ViewpointMotion(geom,pose,geomMoved,moved,bench.PlaneY,edges);
                    var oracle=ParallaxStats.OracleError(geom,pose,bench.PlaneY,settings,8);
                    entry.oracleCount=oracle.count;entry.oracleMedianMm=oracle.medianMm;entry.oracleP99Mm=oracle.p99Mm;entry.oracleMaxMm=oracle.maxMm;
                    entry.geometryGroundPixels=CountGeometry(geom);
                    entry.cameraGroundPixels=CountDrawn(onImage,geom);
                    entry.cameraGroundPixelsOff=CountDrawn(offImage,geom);
                    entry.drawn=entry.geometryGroundPixels>=MinGroundFraction*width*height
                        &&entry.cameraGroundPixels>=MinDrawnFraction*entry.geometryGroundPixels
                        &&entry.cameraGroundPixelsOff>=MinDrawnFraction*entry.geometryGroundPixels;
                    result.entries.Add(entry);
                    log?.Invoke(string.Format(CultureInfo.InvariantCulture,"eye={0:0.##}m {1}: groundPixels={2} oracleP99={3:0.000}mm",eye,label,entry.cameraGroundPixels,entry.oracleP99Mm));
                }
            }
            return result;
        }

        /// <summary>幾何で地面になる画素の数。</summary>
        public static int CountGeometry(float[] geom){
            int n=0;
            for(int i=3;i<geom.Length;i+=4){if(geom[i]>0.5f){n++;}}
            return n;
        }

        /// <summary>幾何で地面になる画素のうち、camera の絵が地面の色(背景色でも真っ黒でもない)で塗られている画素の数。何も描かれていない絵は 0 になる。</summary>
        public static int CountDrawn(Color32[] image,float[] geom){
            Color32 bg=ParallaxBench.BackgroundColor;
            int n=0;
            for(int k=0;k<image.Length;k++){
                if(geom[k*4+3]<0.5f){continue;}
                Color32 c=image[k];
                bool black=c.r+c.g+c.b<=3;
                bool background=Mathf.Abs(c.r-bg.r)+Mathf.Abs(c.g-bg.g)+Mathf.Abs(c.b-bg.b)<=6;
                if(!black&&!background){n++;}
            }
            return n;
        }

        static void Agreement(float[] analytic,float[] geom,Color32[] camera,ViewPose pose,SweepResult result){
            int w=pose.width,h=pose.height;
            double sum=0;int over=0,n=0;
            for(int y=1;y<h-1;y++){
                for(int x=1;x<w-1;x++){
                    int i=(y*w+x)*4;
                    if(!ParallaxStats.Interior(geom,w,h,x,y)){continue;}
                    Color32 c=camera[y*w+x];
                    float da=Mathf.Abs(Mathf.Clamp01(analytic[i])*255f-c.r)+Mathf.Abs(Mathf.Clamp01(analytic[i+1])*255f-c.g)+Mathf.Abs(Mathf.Clamp01(analytic[i+2])*255f-c.b);
                    float d=da/3f;
                    sum+=d;if(d>8f){over++;}n++;
                }
            }
            result.pathAgreementMean=n>0?(float)(sum/n):-1f;
            result.pathAgreementOver8=n>0?(float)over/n:-1f;
        }

        /// <summary>結果を人が読む表にする。</summary>
        public static string Format(SweepResult r){
            var sb=new StringBuilder();
            CultureInfo ci=CultureInfo.InvariantCulture;
            sb.AppendLine(string.Format(ci,"画像 {0}x{1}、縦の画角 {2}°、見る点 = 正面 {3} m の地面、高さ場の厚み {4} cm、目を横へ {5} m 動かして比較",r.width,r.height,r.verticalFov,r.lookDistance,r.heightScale*100f,r.lateralMeters));
            sb.AppendLine(string.Format(ci,"経路の一致(Off: URP camera の絵 と Analytic の色): 平均差 {0:0.00}/255、差が 8 超の画素 {1:0.0}%",r.pathAgreementMean,r.pathAgreementOver8*100f));
            foreach(SweepEntry e in r.entries){
                sb.AppendLine();
                sb.AppendLine(string.Format(ci,"[目の高さ {0} m / {1} / 仰角下限 sin {2}] camera が地面を描いた画素 {3}/{8}、CPU 基準との差 中央値 {4:0.000} mm・99% {5:0.000} mm・最大 {6:0.000} mm(n={7})",
                    e.eyeHeight,e.label,e.minEyeUp,e.cameraGroundPixels,e.oracleMedianMm,e.oracleP99Mm,e.oracleMaxMm,e.oracleCount,e.geometryGroundPixels));
                if(!e.drawn){sb.AppendLine(string.Format(ci,"  ※ 描かれていないので、下の比較は無効です(幾何の地面 {0} 画素、うち camera の絵に地面の色が描かれた画素: Off {1}・この方式 {2}。地面が画面の {3:0}% 以上で、その {4:0}% 以上に描かれている必要がある)。",e.geometryGroundPixels,e.cameraGroundPixelsOff,e.cameraGroundPixels,MinGroundFraction*100f,MinDrawnFraction*100f));}
                sb.AppendLine("  距離(m)        画素   1画素(cm)  視差ずれ 平均/95%/最大(cm)   Offとの絵の差 平均 / >8の割合   目を動かしたずれの変化 平均/95%(cm)");
                for(int i=0;i<e.bands.Length;i++){
                    BandStats b=e.bands[i];
                    if(b.count==0){continue;}
                    BandStats m=e.motion[i];
                    sb.AppendLine(string.Format(ci,"  {0,5:0.#}-{1,-5:0.#} {2,9} {3,10:0.0}   {4,8:0.00} / {5:0.00} / {6:0.00}      {7,6:0.00} / {8,5:0.0}%               {9:0.00} / {10:0.00}",
                        b.near,b.far,b.count,b.footprintCm,b.shiftMeanCm,b.shiftP95Cm,b.shiftMaxCm,b.diffMean,b.diffOver8*100f,m.shiftMeanCm,m.shiftP95Cm));
                }
            }
            return sb.ToString();
        }
    }
}
