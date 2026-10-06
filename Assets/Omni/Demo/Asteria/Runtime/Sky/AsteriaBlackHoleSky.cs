using System;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 空のブラックホールの表（テクスチャ）と global の値を、Asteria の空のシェーダー（Shaders/Common/AsteriaBlackHole.hlsl）へ渡します。AsteriaShading が持ちます。
    /// ・表は実行時の生成物（保存しない）で、1 フレームの予算で少しずつ作ります（<see cref="Advance"/>）。完成するまでブラックホールは描きません（w = 0）。
    /// ・BRG は材質を一度しか写さないので、変わる値（仰角・明るさ・時間）は global にします（空は材質の値を使わない）。
    /// ・座標は空の慣性座標（<c>_AsteriaSkyRotation</c> で天体座標から回した後）。ブラックホールは慣性の空に固定で、方向は基準の時刻（回転が単位行列のとき）の天体座標です。
    /// </summary>
    public sealed class AsteriaBlackHoleSky{
        private static readonly int Hole0Id=Shader.PropertyToID("_AsteriaBlackHole0");
        private static readonly int Hole1Id=Shader.PropertyToID("_AsteriaBlackHole1");
        private static readonly int Hole2Id=Shader.PropertyToID("_AsteriaBlackHole2");
        private static readonly int Hole3Id=Shader.PropertyToID("_AsteriaBlackHole3");
        private static readonly int LensId=Shader.PropertyToID("_AsteriaBlackHoleLens");
        private static readonly int Lens2Id=Shader.PropertyToID("_AsteriaBlackHoleLens2");
        private static readonly int DeflectionId=Shader.PropertyToID("_AsteriaBlackHoleDeflection");
        private static readonly int ChromaId=Shader.PropertyToID("_AsteriaBlackHoleChroma");
        private static readonly int LensTextureId=Shader.PropertyToID("_AsteriaBhLens");
        private static readonly int DeflectionTextureId=Shader.PropertyToID("_AsteriaBhDeflection");
        private static readonly int ChromaTextureId=Shader.PropertyToID("_AsteriaBhChroma");

        private AsteriaBlackHoleTables tables=new AsteriaBlackHoleTables();
        private Texture2D lensTexture,deflectionTexture,chromaTexture;
        private bool uploaded,unsupported;

        /// <summary>表ができて、テクスチャへ上げ終えたか。</summary>
        public bool IsReady=>this.uploaded;

        /// <summary>テクスチャの形式（RHalf・RGBAHalf）を使えない環境か（描かない）。</summary>
        public bool IsUnsupported=>this.unsupported;

        /// <summary>表の生成の進み具合（0..1）。</summary>
        public double Progress=>this.tables==null?1.0:this.tables.Progress;

        /// <summary>表を時間予算（ミリ秒）の範囲で作り、できたらテクスチャへ上げます。</summary>
        public bool Advance(double milliseconds){
            if(this.uploaded||this.unsupported){return this.uploaded;}
            if(!SystemInfo.SupportsTextureFormat(TextureFormat.RHalf)||!SystemInfo.SupportsTextureFormat(TextureFormat.RGBAHalf)){
                this.unsupported=true;
                return false;
            }
            this.tables.Advance(milliseconds);
            if(this.tables.IsComplete){this.Upload();}
            return this.uploaded;
        }

        private void Upload(){
            this.lensTexture=CreateTexture("AsteriaBlackHoleLens",AsteriaBlackHoleLens.ImpactCount,AsteriaBlackHoleLens.PhiCount,TextureFormat.RHalf,ToHalf(this.tables.InverseRadius,1,0));
            this.deflectionTexture=CreateTexture("AsteriaBlackHoleDeflection",AsteriaBlackHoleLens.DeflectionCount,1,TextureFormat.RHalf,ToHalf(this.tables.Deflection,1,0));
            this.chromaTexture=CreateTexture("AsteriaBlackHoleChroma",AsteriaBlackHoleColor.Count,1,TextureFormat.RGBAHalf,ToHalf(this.tables.Chroma,3,1));
            TableVectors(out Vector4 lens,out Vector4 lens2,out Vector4 deflection,out Vector4 chroma);
            Shader.SetGlobalVector(LensId,lens);
            Shader.SetGlobalVector(Lens2Id,lens2);
            Shader.SetGlobalVector(DeflectionId,deflection);
            Shader.SetGlobalVector(ChromaId,chroma);
            this.tables=null;
            this.uploaded=true;
        }

        /// <summary>
        /// 表の軸と寸法の global の値（_AsteriaBlackHoleLens、Lens2、Deflection、Chroma。<see cref="Upload"/> が書く値）。HLSL の AsteriaBhAxisCoordinate・AsteriaBhInverseRadius・AsteriaBhDeflection・AsteriaBhChroma が使う。
        /// 値だけを返す純粋な関数にしてあるのは、試験が同じ値で HLSL を評価するため（AsteriaBlackHoleShaderContractTests）。
        /// </summary>
        public static void TableVectors(out Vector4 lens,out Vector4 lens2,out Vector4 deflection,out Vector4 chroma){
            double s0=AsteriaBlackHoleLens.ImpactAxisMin,s1=AsteriaBlackHoleLens.ImpactAxisMax;
            lens=new Vector4((float)AsteriaBlackHoleLens.AxisWidth,(float)s0,(float)(s1-s0),(float)AsteriaBlackHoleLens.ImpactMax);
            lens2=new Vector4((float)AsteriaBlackHoleLens.PhiMax,AsteriaBlackHoleLens.ImpactCount,AsteriaBlackHoleLens.PhiCount,(float)AsteriaBlackHoleLens.ImpactMin);
            double d0=AsteriaBlackHoleLens.DeflectionAxisMin,d1=AsteriaBlackHoleLens.DeflectionAxisMax;
            deflection=new Vector4((float)d0,(float)(d1-d0),AsteriaBlackHoleLens.DeflectionCount,(float)AsteriaBlackHoleLens.DeflectionImpactMax);
            double lnMin=Math.Log(AsteriaBlackHoleColor.TemperatureMin),lnMax=Math.Log(AsteriaBlackHoleColor.TemperatureMax);
            chroma=new Vector4((float)lnMin,(float)(lnMax-lnMin),AsteriaBlackHoleColor.Count,0f);
        }

        /// <summary>float の表を半精度（ushort）へ。channels × 1 画素ぶんを詰め、padding があれば最後の成分に 1（半精度）を足します（RGB → RGBA）。</summary>
        private static ushort[] ToHalf(float[] values,int channels,int padding){
            int pixels=values.Length/channels;
            int stride=channels+padding;
            var result=new ushort[pixels*stride];
            ushort one=Mathf.FloatToHalf(1f);
            for(int i=0;i<pixels;i++){
                for(int c=0;c<channels;c++){result[i*stride+c]=Mathf.FloatToHalf(values[i*channels+c]);}
                for(int c=0;c<padding;c++){result[i*stride+channels+c]=one;}
            }
            return result;
        }

        private static Texture2D CreateTexture(string name,int width,int height,TextureFormat format,ushort[] data){
            var texture=new Texture2D(width,height,format,false,true){
                name=name,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave,
            };
            texture.SetPixelData(data,0);
            texture.Apply(false,true);
            return texture;
        }

        /// <summary>
        /// 円盤の軸の像の向き up（ブラックホールの方向 n に垂直な単位ベクトル）を求めます。基準の天頂 zenith（空の慣性座標。名所の塔の真上）を n に垂直な面へ射影した向きで、
        /// 基準の時刻に円盤が地平線に平行な水平の帯として見えます（時間とともに空と一緒に回る）。射影が潰れる（zenith が n と平行）なら、北極（+Z）、それも潰れるなら +X で代えます。n は単位ベクトル。
        /// </summary>
        public static void ImageUp(double nx,double ny,double nz,double zenithX,double zenithY,double zenithZ,out double ux,out double uy,out double uz){
            if(!TryProject(nx,ny,nz,zenithX,zenithY,zenithZ,out ux,out uy,out uz)&&!TryProject(nx,ny,nz,0.0,0.0,1.0,out ux,out uy,out uz)){
                TryProject(nx,ny,nz,1.0,0.0,0.0,out ux,out uy,out uz);
            }
        }

        /// <summary>v を n に垂直な面へ射影して正規化します（長さが 1e-6 未満なら false）。</summary>
        private static bool TryProject(double nx,double ny,double nz,double vx,double vy,double vz,out double ux,out double uy,out double uz){
            double d=nx*vx+ny*vy+nz*vz;
            ux=vx-d*nx;uy=vy-d*ny;uz=vz-d*nz;
            double length=Math.Sqrt(ux*ux+uy*uy+uz*uz);
            if(length<1e-6){return false;}
            ux/=length;uy/=length;uz/=length;
            return true;
        }

        /// <summary>
        /// 毎フレームの global の値。direction = ブラックホールの方向 n（空の慣性座標の単位ベクトル）、up = 円盤の軸の像の向き（<see cref="ImageUp"/>）、time = 秒。
        /// 無効・未完成なら w = 0（描かない）。
        /// </summary>
        public void Apply(AsteriaBlackHoleSettings settings,Vector3 direction,Vector3 up,float time){
            if(!this.uploaded||settings==null||!settings.Enabled){
                Shader.SetGlobalVector(Hole0Id,Vector4.zero);
                return;
            }
            Shader.SetGlobalTexture(LensTextureId,this.lensTexture);
            Shader.SetGlobalTexture(DeflectionTextureId,this.deflectionTexture);
            Shader.SetGlobalTexture(ChromaTextureId,this.chromaTexture);
            FrameVectors(settings,direction,up,time,out Vector4 hole0,out Vector4 hole1,out Vector4 hole2,out Vector4 hole3);
            Shader.SetGlobalVector(Hole0Id,hole0);
            Shader.SetGlobalVector(Hole1Id,hole1);
            Shader.SetGlobalVector(Hole2Id,hole2);
            Shader.SetGlobalVector(Hole3Id,hole3);
        }

        /// <summary>
        /// 毎フレームの global の値（_AsteriaBlackHole0〜3。<see cref="Apply"/> が書く値）。値だけを返す純粋な関数にしてあるのは、試験が同じ値で HLSL を評価するため。
        /// </summary>
        public static void FrameVectors(AsteriaBlackHoleSettings settings,Vector3 direction,Vector3 up,float time,out Vector4 hole0,out Vector4 hole1,out Vector4 hole2,out Vector4 hole3){
            double elevationDeg=Mathf.Clamp(settings.ElevationDegrees,-AsteriaBlackHoleSettings.MaximumElevationDegrees,AsteriaBlackHoleSettings.MaximumElevationDegrees);
            double elevation=elevationDeg*Math.PI/180.0;
            // 像には有効な仰角（大きさ 1° 以上。円盤の最小の厚み）の sin・cos を渡す。符号は別（z）
            double effective=Math.Abs(AsteriaBlackHoleImage.EffectiveElevation(elevation));
            float scale=(float)(AsteriaBlackHolePhysics.PixelScale(settings.EddingtonFraction,elevationDeg)*settings.Exposure);
            hole0=new Vector4(direction.x,direction.y,direction.z,(float)AsteriaBlackHoleLens.ObserverDistance);
            hole1=new Vector4(up.x,up.y,up.z,settings.ReverseRotation?-1f:1f);
            hole2=new Vector4((float)Math.Abs(Math.Sin(effective)),(float)Math.Cos(effective),scale,settings.PeakTemperature);
            hole3=new Vector4(settings.FlareStrength,time,elevation<0?-1f:1f,0f);
        }

        /// <summary>global を無効にして、テクスチャを解放します。</summary>
        public void Release(){
            Shader.SetGlobalVector(Hole0Id,Vector4.zero);
            Destroy(ref this.lensTexture);
            Destroy(ref this.deflectionTexture);
            Destroy(ref this.chromaTexture);
            this.uploaded=false;
            this.tables=new AsteriaBlackHoleTables();
        }

        private static void Destroy(ref Texture2D texture){
            if(texture==null){return;}
            if(Application.isPlaying){UnityEngine.Object.Destroy(texture);}else{UnityEngine.Object.DestroyImmediate(texture);}
            texture=null;
        }
    }
}
