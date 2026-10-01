using System;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;

namespace Omni.SolarSystem{
    /// <summary>影の受入ショットの種類。</summary>
    public enum SolarShadowKind{
        None,
        /// <summary>天体が別の天体の影（日食・衛星の影・月食）に入る。予測は太陽円板の可視率（半影つき）と屈折光。</summary>
        Occultation,
        /// <summary>土星の環が本体へ落とす影。予測は太陽へ向かう光線が環の帯を通るか。</summary>
        RingShadow,
    }

    /// <summary>影の検査の結果。</summary>
    public struct SolarShadowCheckResult{
        public int Tested,Agree,Shadowed;
        public double MeanShadowedRatio,RedOverGreen;
        public bool Passed;
        public string Note;
    }

    /// <summary>
    /// 影の受入ショットの検査。影ありの画像と、同じ画面を影なし（global の _SolarShadowsOff = 1）で撮った画像の画素ごとの輝度比（影あり/影なし）を、
    /// 暦から CPU で求めた予測（<see cref="SolarShadingModel"/> の参照実装）と比べます。比はアルベド・雲・模様に依らないので、実際の天体の絵のまま測れます。
    /// 画素ごとに視線と三軸楕円体の交点（Mesh ローカル）を求め、予測が許す範囲に収まる画素の割合と、影の中の画素数（影が実際に写っていること）を判定します。
    /// </summary>
    public static class SolarSystemShadowCheck{
        public const float LitThreshold=1e-5f;
        /// <summary>輝度比を比べる画素の最小の明るさ（影なしの輝度）。暗い画素は量子化の影響が大きい。</summary>
        public const float MinimumLuminance=0.02f;
        public const double MinimumAgreement=0.97;
        public const int MinimumShadowedSamples=150;
        /// <summary>周囲光（SolarBodyLit の ambient の輝度、0.015, 0.016, 0.02 の加重）。</summary>
        public const double AmbientLuminance=0.0162;

        /// <summary>画素の予測。戻り値が false なら比べない（明暗境界・縁・環の帯の縁）。lower〜upper が許す比の範囲、inShadow は影の中と予測する画素。</summary>
        public delegate bool Predictor(Double3 pointLocal,Double3 normalLocal,double viewCosine,out double lower,out double upper,out bool inShadow);

        public static SolarShadowCheckResult Evaluate(float[] on,float[] off,int width,int height,float verticalFovDegrees,Quaternion cameraRotation,
            Double3 bodyFromCamera,Matrix3 bodyRotation,Double3 meshRadii,Predictor predictor,int stride,bool expectRed,double maxMeanShadowedRatio){
            var result=new SolarShadowCheckResult();
            double tanHalf=Math.Tan(verticalFovDegrees*Math.PI/360.0),aspect=(double)width/height;
            Matrix3 toLocal=bodyRotation.Transposed;
            Double3 cameraLocal=toLocal*(-bodyFromCamera);
            double sumRatio=0,sumRed=0,sumGreen=0;
            for(int y=0;y<height;y+=stride){
                for(int x=0;x<width;x+=stride){
                    int i=(y*width+x)*3;
                    double luminanceOff=0.2126*off[i]+0.7152*off[i+1]+0.0722*off[i+2];
                    if(!(luminanceOff>MinimumLuminance)){continue;}
                    double luminanceOn=0.2126*on[i]+0.7152*on[i+1]+0.0722*on[i+2];
                    double ndcX=(x+0.5)/width*2-1,ndcY=(y+0.5)/height*2-1;
                    Vector3 view=new Vector3((float)(ndcX*tanHalf*aspect),(float)(ndcY*tanHalf),1f).normalized;
                    Vector3 world=cameraRotation*view;
                    Double3 direction=toLocal*new Double3(world.x,world.y,world.z);
                    if(!Intersect(cameraLocal,direction,meshRadii,out Double3 point)){continue;}
                    Double3 normal=new Double3(point.X/(meshRadii.X*meshRadii.X),point.Y/(meshRadii.Y*meshRadii.Y),point.Z/(meshRadii.Z*meshRadii.Z)).Normalized;
                    double viewCosine=Double3.Dot(normal,-direction);
                    if(!predictor(point,normal,viewCosine,out double lower,out double upper,out bool inShadow)){continue;}
                    double ratio=luminanceOn/luminanceOff;
                    result.Tested++;
                    if(ratio>=lower&&ratio<=upper){result.Agree++;}
                    if(inShadow){result.Shadowed++;sumRatio+=ratio;sumRed+=on[i];sumGreen+=on[i+1];}
                }
            }
            result.MeanShadowedRatio=result.Shadowed>0?sumRatio/result.Shadowed:0;
            result.RedOverGreen=sumGreen>0?sumRed/sumGreen:0;
            double agreement=result.Tested>0?(double)result.Agree/result.Tested:0;
            bool enough=result.Shadowed>=MinimumShadowedSamples;
            result.Passed=enough&&agreement>=MinimumAgreement&&result.MeanShadowedRatio<=maxMeanShadowedRatio&&(!expectRed||result.RedOverGreen>1.5);
            result.Note=FormattableString.Invariant($"tested={result.Tested} agree={agreement:0.000} shadowed={result.Shadowed} meanShadowedRatio={result.MeanShadowedRatio:0.000} red/green={result.RedOverGreen:0.00}");
            return result;
        }

        /// <summary>
        /// ショットの影の検査。影あり（on）と影なし（off）の線形 RGB（黒背景・ポストエフェクトなし）を、現在のカメラと暦の配置に対する予測と比べます。
        /// 影なしの画面は <see cref="SolarSystemShading.SetShadowsOff"/> を 1 にして撮ったものです。
        /// </summary>
        public static SolarShadowCheckResult EvaluateShot(SolarSystemDirector director,SolarSystemShot shot,float[] on,float[] off,int width,int height){
            SolarSystemShading shading=UnityEngine.Object.FindAnyObjectByType<SolarSystemShading>();
            if(shading==null){return new SolarShadowCheckResult{Note="SolarSystemShading がありません。"};}
            SolarBody body=shot.Body;
            Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
            var meshRadii=new Double3(radii.X,radii.Z,radii.Y);
            Double3 bodyFromCamera=SolarSystemMath.Difference(director.Position(body),director.CameraController.Position);
            Predictor predictor;
            if(shot.Shadow==SolarShadowKind.RingShadow){
                Vector4 ring=Vector4.zero;
                SolarSystemBody saturn=director.Bodies[(int)SolarBody.Saturn];
                var renderer=saturn!=null?saturn.GetComponent<MeshRenderer>():null;
                if(renderer!=null&&renderer.sharedMaterial!=null&&renderer.sharedMaterial.HasProperty("_SolarRing")){ring=renderer.sharedMaterial.GetVector("_SolarRing");}
                if(!(ring.z>0.5)){return new SolarShadowCheckResult{Note="土星の材質に環の影の設定（_SolarRing.z）がありません。"};}
                predictor=RingShadowPredictor(shading.Data,ring.x,ring.y,radii.X);
            }else{
                predictor=OccultationPredictor(shading.Data,body,shot.ShadowTolerance);
            }
            return Evaluate(on,off,width,height,director.RenderCamera.fieldOfView,director.CameraController.Rotation,bodyFromCamera,
                director.Simulation.Frame.UnityRotation(body),meshRadii,predictor,2,shot.ExpectRed,shot.MaxMeanShadowedRatio);
        }

        /// <summary>カメラ（Mesh ローカル）から視線方向への光線と、三軸楕円体（半径 radii）の最初の交点。</summary>
        public static bool Intersect(Double3 origin,Double3 direction,Double3 radii,out Double3 point){
            var p=new Double3(origin.X/radii.X,origin.Y/radii.Y,origin.Z/radii.Z);
            var q=new Double3(direction.X/radii.X,direction.Y/radii.Y,direction.Z/radii.Z);
            double a=Double3.Dot(q,q),b=Double3.Dot(p,q),c=Double3.Dot(p,p)-1;
            double discriminant=b*b-a*c;
            point=Double3.Zero;
            if(discriminant<0){return false;}
            double t=(-b-Math.Sqrt(discriminant))/a;
            if(t<0){return false;}
            point=origin+direction*t;
            return true;
        }

        /// <summary>掩蔽（日食・衛星の影・月食）の予測。比 = (I·c·f + 周囲光) / (I·c + 周囲光)、f = 直接光の可視率 + 屈折光。</summary>
        public static Predictor OccultationPredictor(SolarShadingData data,SolarBody body,double tolerance){
            int index=(int)body;
            Vector4 sun=data.Sun[index];
            var sunLocal=new Double3(sun.x,sun.y,sun.z);
            double irradiance=sun.w;
            return (Double3 point,Double3 normal,double viewCosine,out double lower,out double upper,out bool inShadow)=>{
                lower=upper=0;inShadow=false;
                double cosine=Double3.Dot(normal,sunLocal);
                // 明暗境界・縁・夜側は周囲光や縁の光が支配するので比べない。
                if(cosine<0.3||viewCosine<0.6){return false;}
                double fraction=SolarShadingModel.EffectiveSunFraction(data,body,point);
                double direct=irradiance*cosine;
                double expected=(direct*fraction+AmbientLuminance)/(direct+AmbientLuminance);
                lower=expected-tolerance;upper=expected+tolerance;inShadow=expected<0.9;
                return true;
            };
        }

        /// <summary>環の影の予測。太陽へ向かう光線が環の帯の外なら比は 1、帯の中なら 1 以下（環の隙間は 1）。帯の縁の近くは比べない。</summary>
        public static Predictor RingShadowPredictor(SolarShadingData data,double ringInner,double ringOuter,double equatorialRadius){
            int index=(int)SolarBody.Saturn;
            Vector4 sun=data.Sun[index];
            var sunLocal=new Double3(sun.x,sun.y,sun.z);
            return (Double3 point,Double3 normal,double viewCosine,out double lower,out double upper,out bool inShadow)=>{
                lower=upper=0;inShadow=false;
                double cosine=Double3.Dot(normal,sunLocal);
                if(cosine<0.3||viewCosine<0.4){return false;}
                double u=SolarShadingModel.RingCoordinate(point,sunLocal,equatorialRadius,ringInner,ringOuter);
                // 帯の縁（環の内縁・外縁の近く）は、環の画像の縁のぼけと線形補間で境界が決まらない。幅 2% の外側も比べない。
                if(u<0){
                    double edge=EdgeDistance(point,sunLocal,equatorialRadius,ringInner,ringOuter);
                    if(edge<0.02){return false;}
                    lower=0.97;upper=1.03;return true;
                }
                if(u<0.02||u>0.98){return false;}
                lower=0;upper=1.02;inShadow=true;
                return true;
            };
        }

        /// <summary>光線が環の面を通る位置の、帯（内縁・外縁）の縁までの正規化した距離。環の面に届かないときは大きな値。</summary>
        private static double EdgeDistance(Double3 point,Double3 sunLocal,double equatorialRadius,double inner,double outer){
            if(Math.Abs(sunLocal.Y)<1e-5){return 1;}
            double t=-point.Y/sunLocal.Y;
            if(t<=0){return 1;}
            double hitX=point.X+t*sunLocal.X,hitZ=point.Z+t*sunLocal.Z;
            double rho=Math.Sqrt(hitX*hitX+hitZ*hitZ)/equatorialRadius;
            double width=outer-inner;
            return Math.Min(Math.Abs(rho-inner),Math.Abs(rho-outer))/width;
        }
    }
}
