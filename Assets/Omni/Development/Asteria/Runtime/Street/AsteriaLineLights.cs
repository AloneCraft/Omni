using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 線光源 1 つ（円筒の発光）。位置は惑星の中心からの天体座標（倍精度、m）。見える発光のメッシュと同じ値から作る
    /// （Docs/Plans/AsteriaNightStreet.md「光」、Shaders/Common/AsteriaLineLights.hlsl）。
    /// </summary>
    public readonly struct AsteriaLineLight{
        public readonly double AX,AY,AZ,BX,BY,BZ;
        /// <summary>円筒の半径（m）。</summary>
        public readonly float Radius;
        /// <summary>光が届く距離（m）。これより遠くは 0。</summary>
        public readonly float Range;
        /// <summary>表面の放射輝度（HDR。見える発光と同じ値）。</summary>
        public readonly Vector3 Radiance;

        public AsteriaLineLight(double ax,double ay,double az,double bx,double by,double bz,float radius,float range,Vector3 radiance){
            if(!(radius>0f)||!(range>0f)){throw new ArgumentOutOfRangeException(nameof(radius),"半径と届く距離は正です。");}
            this.AX=ax;this.AY=ay;this.AZ=az;this.BX=bx;this.BY=by;this.BZ=bz;
            this.Radius=radius;this.Range=range;this.Radiance=radiance;
        }

        public double Length=>Math.Sqrt((this.BX-this.AX)*(this.BX-this.AX)+(this.BY-this.AY)*(this.BY-this.AY)+(this.BZ-this.AZ)*(this.BZ-this.AZ));
    }

    /// <summary>
    /// 線光源を Shader へ渡す（Docs/Plans/AsteriaNightStreet.md「線光源の区画の一覧」）。
    /// 光源は通りの局所座標の区画の一覧（<see cref="AsteriaLineLightSectorTable"/>）にして StructuredBuffer で 1 回だけ渡し（光源・設定が変わったときだけ作り直す）、
    /// 毎カメラは通りの原点のカメラ相対の位置（倍精度の差を float にしたもの）と軸だけを渡す。画素は自分の位置を通りの局所座標にして、その区画の一覧だけを回す。
    /// Fail Closed（光を足さない = count 0、理由は <see cref="FailReason"/>）: 光源が無い、カメラの位置が取れない、fragment が StructuredBuffer を読めない（WebGPU などで
    /// <see cref="SystemInfo.maxComputeBufferInputsFragment"/> が足りないとき。発光の帯は残る）。区画の上限を超えて捨てた光源は <see cref="Dropped"/> に数える（黙って減らさない）。
    /// </summary>
    public static class AsteriaLineLights{
        /// <summary>区画の長さ（m）と、区画あたりの上限（本）の既定値。</summary>
        public const float DefaultSectorLength=20f;
        public const int DefaultSectorCapacity=64;
        /// <summary>区画あたりの上限の最大（計測で上げられる範囲）。</summary>
        public const int MaxSectorCapacity=512;
        /// <summary>fragment が読む StructuredBuffer の数（光源と区画の一覧）。</summary>
        public const int FragmentBuffersRequired=2;
        private static readonly int LightDataId=Shader.PropertyToID("_AsteriaLineLightData");
        private static readonly int SectorDataId=Shader.PropertyToID("_AsteriaLineLightSectorData");
        private static readonly int SectorsId=Shader.PropertyToID("_AsteriaLineLightSectors");
        private static readonly int ParamsId=Shader.PropertyToID("_AsteriaLineLightsParams");
        private static readonly int OriginRelId=Shader.PropertyToID("_AsteriaStreetOriginRel");
        private static readonly int Col0Id=Shader.PropertyToID("_AsteriaStreetCol0");
        private static readonly int Col1Id=Shader.PropertyToID("_AsteriaStreetCol1");
        private static readonly int Col2Id=Shader.PropertyToID("_AsteriaStreetCol2");

        private static IReadOnlyList<AsteriaLineLight> source;
        private static double originX,originY,originZ;
        private static Quaternion frame=Quaternion.identity;
        private static AsteriaLineLightSectorTable table;
        private static bool dirty;
        private static GraphicsBuffer lightBuffer,sectorBuffer,emptyLightBuffer,emptySectorBuffer;

        /// <summary>最後のカメラで Shader へ渡した光源の数（Fail Closed なら 0）。</summary>
        public static int Uploaded{get;private set;}
        /// <summary>区画の上限を超えて捨てた（区画, 光源）の組の数（今の一覧）。</summary>
        public static int Dropped=>table?.Dropped??0;
        /// <summary>今の区画の一覧（光源を置いていなければ null）。</summary>
        public static AsteriaLineLightSectorTable Table{get{if(dirty&&source!=null){Rebuild();}return table;}}
        /// <summary>光を足さなかった理由（足したときは null）。</summary>
        public static string FailReason{get;private set;}
        /// <summary>診断の表示（0 = 通常、1 = 拡散だけ、2 = 鏡面だけ、3 = 面の色を出さない、4〜8 = 位置の精度の検査。AsteriaLineLights.hlsl の AsteriaStreetDebugOutput）。Shader の _AsteriaLineLightsParams.y。</summary>
        public static int DebugMode{get;set;}
        /// <summary>精度の検査（DebugMode 5・6）で端点を調べる光源の番号（Shader の _AsteriaLineLightsParams.z）。</summary>
        public static int ProbeIndex{get;set;}
        /// <summary>区画を使わず全光源を回す（検証の参照。旧方式と同じ数を回す。Shader の _AsteriaLineLightsParams.w = 1）。</summary>
        public static bool ReferenceAllLights{get;set;}
        /// <summary>使う光源の数の上限（計測用。先頭から Limit 本で区画の一覧を作る。既定は無制限）。</summary>
        public static int Limit{get=>limit;set{int v=Math.Max(0,value);if(v!=limit){limit=v;dirty=true;}}}
        private static int limit=int.MaxValue;
        /// <summary>区画の長さ（m）。</summary>
        public static float SectorLength{get=>sectorLength;set{float v=Mathf.Clamp(value,1f,1000f);if(v!=sectorLength){sectorLength=v;dirty=true;}}}
        private static float sectorLength=DefaultSectorLength;
        /// <summary>区画あたりの上限（本）。</summary>
        public static int SectorCapacity{get=>sectorCapacity;set{int v=Math.Clamp(value,1,MaxSectorCapacity);if(v!=sectorCapacity){sectorCapacity=v;dirty=true;}}}
        private static int sectorCapacity=DefaultSectorCapacity;

        /// <summary>光を足さない理由（足せるなら null）。光源の有無・カメラの位置・fragment が読める StructuredBuffer の数で決まる（純粋な判定。テストが直接調べる）。</summary>
        public static string FailClosedReason(bool haveLights,bool haveCamera,int fragmentBufferInputs){
            if(!haveLights){return "no lights";}
            if(!haveCamera){return "camera position unavailable";}
            if(fragmentBufferInputs<FragmentBuffersRequired){return FormattableString.Invariant($"fragment shaders cannot read structured buffers (maxComputeBufferInputsFragment={fragmentBufferInputs})");}
            return null;
        }

        /// <summary>
        /// 光源と通りの原点（天体座標、倍精度）・向きを置く。区画の一覧は次の <see cref="BeginCamera"/> で 1 回だけ作る（光源が変わらなければ作り直さない）。
        /// </summary>
        public static void SetLights(IReadOnlyList<AsteriaLineLight> lights,double streetOriginX,double streetOriginY,double streetOriginZ,Quaternion streetRotation){
            source=lights;originX=streetOriginX;originY=streetOriginY;originZ=streetOriginZ;frame=streetRotation;
            dirty=true;
        }

        /// <summary>
        /// カメラ（惑星の中心からの天体座標、倍精度）の描画の前に呼ぶ。通りの原点のカメラ相対の位置と軸、区画の一覧の寸法、光源の数を渡す。
        /// 光源が無い・カメラの位置が取れない・fragment が buffer を読めないときは count = 0（光を足さない）。
        /// </summary>
        public static void BeginCamera(bool haveCamera,double cameraX,double cameraY,double cameraZ){
            EnsureBound();
            bool haveLights=source!=null&&source.Count>0&&limit>0;
            FailReason=FailClosedReason(haveLights,haveCamera,SystemInfo.maxComputeBufferInputsFragment);
            int count=0;
            if(FailReason==null){
                if(dirty){Rebuild();}
                count=table.LightCount;
            }
            // 原点と軸は、光源の有無に依らずカメラの位置があれば渡す（精度の検査 street:debug:4・7・8 と画面空間の反射が使う）
            if(haveCamera&&source!=null){
                Shader.SetGlobalVector(OriginRelId,new Vector4((float)(originX-cameraX),(float)(originY-cameraY),(float)(originZ-cameraZ),0f));
                Shader.SetGlobalVector(Col0Id,frame*Vector3.right);
                Shader.SetGlobalVector(Col1Id,frame*Vector3.up);
                Shader.SetGlobalVector(Col2Id,frame*Vector3.forward);
            }
            if(count>0){Shader.SetGlobalVector(SectorsId,table.SectorParams);}
            Uploaded=count;
            Shader.SetGlobalVector(ParamsId,new Vector4(count,DebugMode,ProbeIndex,ReferenceAllLights?1f:0f));
        }

        /// <summary>光を止め、光源を外して buffer を手放す（count = 0。空の buffer は結び直す）。</summary>
        public static void Clear(){
            Uploaded=0;FailReason=null;
            source=null;table=null;dirty=false;
            ReleaseBuffers();
            Shader.SetGlobalVector(ParamsId,Vector4.zero);
            EnsureBound();
        }

        /// <summary>今の設定の区画の一覧を作り、GPU の buffer へ書いて結ぶ。</summary>
        private static void Rebuild(){
            dirty=false;
            IReadOnlyList<AsteriaLineLight> lights=source;
            if(source!=null&&limit<source.Count){
                var limited=new List<AsteriaLineLight>(limit);
                for(int i=0;i<limit;i++){limited.Add(source[i]);}
                lights=limited;
            }
            table=AsteriaLineLightSectors.Build(lights,originX,originY,originZ,frame,sectorLength,sectorCapacity);
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null){return;}
            Vector4[] lightData=table.PackLightData();
            uint[] sectorData=table.PackSectorData();
            if(lightBuffer==null||lightBuffer.count<lightData.Length){
                lightBuffer?.Release();
                lightBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,lightData.Length,16){name="AsteriaLineLightData"};
            }
            if(sectorBuffer==null||sectorBuffer.count<sectorData.Length){
                sectorBuffer?.Release();
                sectorBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,sectorData.Length,4){name="AsteriaLineLightSectorData"};
            }
            lightBuffer.SetData(lightData);
            sectorBuffer.SetData(sectorData);
            Shader.SetGlobalBuffer(LightDataId,lightBuffer);
            Shader.SetGlobalBuffer(SectorDataId,sectorBuffer);
        }

        /// <summary>
        /// AsteriaStructure（都市全体が使う）は buffer を宣言するので、光源が無いときも小さな空の buffer を結んでおく
        /// （結ばれていない buffer を描画が要求すると、Metal・WebGPU などで描画を飛ばす・検証の失敗になるため）。
        /// </summary>
        public static void EnsureBound(){
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null){return;}
            if(emptyLightBuffer==null){
                emptyLightBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,3,16){name="AsteriaLineLightDataEmpty"};
                emptyLightBuffer.SetData(new Vector4[3]);
                emptySectorBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,4){name="AsteriaLineLightSectorDataEmpty"};
                emptySectorBuffer.SetData(new uint[1]);
            }
            if(lightBuffer==null){
                Shader.SetGlobalBuffer(LightDataId,emptyLightBuffer);
                Shader.SetGlobalBuffer(SectorDataId,emptySectorBuffer);
            }
        }

        private static void ReleaseBuffers(){
            lightBuffer?.Release();lightBuffer=null;
            sectorBuffer?.Release();sectorBuffer=null;
        }

        private static void ReleaseAll(){
            ReleaseBuffers();
            emptyLightBuffer?.Release();emptyLightBuffer=null;
            emptySectorBuffer?.Release();emptySectorBuffer=null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void BindOnLoad(){
            EnsureBound();
#if !UNITY_EDITOR
            // Player の終了で手放す（Editor では Play の終了でも quitting が来るが、Edit Mode の描画も空の buffer を使うので、Domain Reload の前に手放す。下の BindInEditor）
            Application.quitting-=ReleaseAll;
            Application.quitting+=ReleaseAll;
#endif
        }

#if UNITY_EDITOR
        // Editor（Edit Mode の Scene View も AsteriaStructure を描く）でも結び、Domain Reload の前に手放す（GC による解放の警告を出さない）。
        [UnityEditor.InitializeOnLoadMethod]
        private static void BindInEditor(){
            UnityEditor.EditorApplication.delayCall+=EnsureBound;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload-=ReleaseAll;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload+=ReleaseAll;
        }
#endif

        /// <summary>状態の 1 行（street:status）。</summary>
        public static string Describe(){
            AsteriaLineLightSectorTable t=Table;
            string sectors=t==null?"none":FormattableString.Invariant($"count={t.SectorCount} length={t.SectorLength:0.##}m start={t.StartS:0.##}m capacity={t.Capacity} mean={t.MeanCount:0.#} maxCandidates={t.MaxCandidates} overfull={t.OverfullSectors} dropped={t.Dropped}");
            return FormattableString.Invariant($"lineLights uploaded={Uploaded} source={(source?.Count??0)} limit={(limit==int.MaxValue?"all":limit.ToString(System.Globalization.CultureInfo.InvariantCulture))} mode={(ReferenceAllLights?"all-lights(reference)":"sectors")} fail='{FailReason}' fragmentBuffers={SystemInfo.maxComputeBufferInputsFragment} sectors[{sectors}]");
        }
    }

    /// <summary>
    /// 線光源の CPU 側の式（AsteriaLineLights.hlsl の AsteriaLineLightDiffuse・AsteriaLineLightSpecular と同じ式を float で。EditMode のテストが、
    /// 細かい点の和の参照（<see cref="Diffuse(Vector3,Vector3,float,float,Vector3,Vector3,int)"/>）と比べ、GPU で評価した HLSL の値とも比べる）。
    /// 位置はすべて画素から見たカメラ相対（画素が原点）。
    /// </summary>
    public static class AsteriaLineLightMath{
        /// <summary>UE 風の距離の窓（range で 0）。</summary>
        public static float Window(float distance,float range){
            float x=Mathf.Clamp01(distance/Mathf.Max(range,1e-3f));
            float w=Mathf.Clamp01(1f-x*x*x*x);
            return w*w;
        }

        /// <summary>erf（Abramowitz &amp; Stegun 7.1.26、誤差 1.5e-7。奇関数）。HLSL の AsteriaLineLightErf と同じ。</summary>
        public static float Erf(float x){
            float ax=Mathf.Abs(x);
            float t=1f/(1f+0.3275911f*ax);
            float poly=t*(0.254829592f+t*(-0.284496736f+t*(1.421413741f+t*(-1.453152027f+t*1.061405429f))));
            float y=1f-poly*Mathf.Exp(-ax*ax);
            return x<0f?-y:y;
        }

        /// <summary>
        /// 画素（原点）での、法線 normal に対する放射照度（rgb）。Shader の式（線光源の放射照度の閉じた式。面の裏の部分は切り、範囲の窓は積分の重みで平均した距離で 1 回）。
        /// 点の和と違い、面が線に近くても点の間隔の明るい点（ビーズ）が出ず、線分を分けても和が変わらない。
        /// </summary>
        public static Vector3 DiffuseClosedForm(Vector3 a,Vector3 b,float radius,float range,Vector3 radiance,Vector3 normal){
            Vector3 ab=b-a;
            float segLength=ab.magnitude;
            if(segLength<1e-6f){return Vector3.zero;}
            Vector3 u=ab/segLength;
            float f0=Vector3.Dot(normal,a),fu=Vector3.Dot(normal,u);
            float x0=0f,x1=segLength;
            if(Mathf.Abs(fu)>1e-7f){
                float xz=-f0/fu;
                if(fu>0f){x0=Mathf.Max(x0,xz);}else{x1=Mathf.Min(x1,xz);}
            }
            else if(f0<=0f){return Vector3.zero;}
            if(x1<=x0){return Vector3.zero;}
            float along=Vector3.Dot(a,u);
            Vector3 perpendicular=a-u*along;
            float h2=Vector3.Dot(perpendicular,perpendicular)+radius*radius;
            float y0=x0+along,y1=x1+along;
            float s0=Mathf.Sqrt(y0*y0+h2),s1=Mathf.Sqrt(y1*y1+h2);
            float invS01=1f/(s0*s1);
            float dInv=(y0*y0-y1*y1)*invS01/(s0+s1);
            bool sameSide=y0*y1>0f;
            float dSin=(sameSide?h2*(y1*y1-y0*y0):(y1*s0-y0*s1))*invS01/(sameSide?(y1*s0+y0*s1):1f);
            float c0=f0-along*fu;
            float irradiance=Mathf.Max(2f*radius*(c0*dSin/h2-fu*dInv),0f);
            float logNum=y0>=0f?(y1+s1):(y1<=0f?(s0-y0):(y1+s1)*(s0-y0));
            float logDen=y0>=0f?(y0+s0):(y1<=0f?(s1-y1):h2);
            float dAsinh=Mathf.Log(logNum/logDen);
            float meanY2=h2*Mathf.Max(dAsinh-dSin,0f)/Mathf.Max(dSin,1e-12f);
            return radiance*(irradiance*Window(Mathf.Sqrt(h2+meanY2),range));
        }

        /// <summary>
        /// 細かい点の和の参照: 線分 a→b を samples 点に分けた点光源の和（Shader は使わない。閉じた式の確かめと、点の和のビーズの再現に使う）。
        /// 放射強度 I = Le × 2r × L / samples、E = I × cos / (d² + r²) × 窓。
        /// </summary>
        public static Vector3 Diffuse(Vector3 a,Vector3 b,float radius,float range,Vector3 radiance,Vector3 normal,int samples){
            if(samples<1){throw new ArgumentOutOfRangeException(nameof(samples));}
            Vector3 ab=b-a;
            float segment=ab.magnitude;
            float intensity=2f*radius*segment/samples;
            Vector3 sum=Vector3.zero;
            for(int s=0;s<samples;s++){
                float t=(s+0.5f)/samples;
                Vector3 d=a+ab*t;
                float dist2=d.sqrMagnitude+radius*radius;
                float dist=Mathf.Sqrt(dist2);
                Vector3 l=d/dist;
                float cos=Mathf.Clamp01(Vector3.Dot(normal,l));
                sum+=radiance*(intensity*cos*Window(dist,range)/dist2);
            }
            return sum;
        }

        /// <summary>
        /// 鏡面の割合（放射輝度に掛ける）。反射の光線（原点から向き reflect）と、線分を含む直線の最近点で、円筒＋粗さの円錐の中に入る割合
        /// （線に沿った方向は線分の範囲の中の分だけ = erf の差。連続する線分の和は 1）と、円錐が円筒より広いときのエネルギーの薄まり（AsteriaLineLights.hlsl と同じ式）。
        /// </summary>
        public static float SpecularCoverage(Vector3 a,Vector3 b,float radius,float range,Vector3 reflect,float roughness){
            float coneTan=Mathf.Max(roughness*roughness,0.002f);
            Vector3 ab=b-a;
            float segLength=ab.magnitude;
            if(segLength<1e-6f){return 0f;}
            Vector3 u=ab/segLength;
            float roU=Vector3.Dot(reflect,u);
            float sin2=Mathf.Max(1f-roU*roU,1e-6f);
            float x=(Vector3.Dot(a,reflect)*roU-Vector3.Dot(a,u))/sin2;
            Vector3 q=a+u*x;
            float along=Vector3.Dot(q,reflect);
            if(along<=0f){return 0f;}
            float miss2=(q-reflect*along).sqrMagnitude;
            float dist=Mathf.Max(q.magnitude,1e-3f);
            float spread=radius+dist*coneTan;
            if(miss2>9f*spread*spread){return 0f;}
            float k=Mathf.Sqrt(2f*sin2)/spread;
            float share=0.5f*(Erf(k*(segLength-x))+Erf(k*x));
            float coverage=Mathf.Exp(-2f*miss2/(spread*spread))*share;
            float energy=Mathf.Min(1f,radius/Mathf.Max(dist*coneTan,1e-4f));
            return coverage*energy*Window(dist,range);
        }
    }
}
