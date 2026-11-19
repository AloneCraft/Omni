using System;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEngine;
using VirtualGeometry.World;

namespace Omni.Earth{
    /// <summary>
    /// 降りる場所の周りの侵食を GPU で計算し(EarthErosion.compute)、結果を CPU へ写し戻す。
    /// 1. 元の高さ(<paramref name="source"/>。地域の実在の標高と、格子より短い起伏)を粗い格子(既定 16 m)の点で読む。
    /// 2. 粗い格子で侵食する(大きな谷筋)。3. 細かい格子(既定 4 m)へ広げ、小さな起伏を足して、もう一度侵食する(溝と尾根)。
    /// 4. 高さ・崩れた石の厚さ・水の集まりを読み戻す。同じ決まりと元の高さからは同じ結果(同じ GPU なら)。
    /// 計算シェーダーが使えない所(グラフィックスの無い batchmode など)では作らない(呼ぶ側は侵食なしの高さを使う)。
    /// </summary>
    public static class EarthErosionSimulator{
        /// <summary>計算にかかった時間と結果の要約(最後の実行)。</summary>
        public static string LastReport{get;private set;}

        private static string cachedKey;
        private static EarthErosionPatch cached;

        public static bool Supported=>SystemInfo.supportsComputeShaders&&SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null;

        /// <summary>侵食の結果を作る(同じ決まりと元の高さなら、前の結果を返す)。使えなければ null と理由。</summary>
        public static EarthErosionPatch Run(ComputeShader shader,EarthErosionSettings settings,IPlanetHeightProvider source,string sourceKey,out string failure){
            failure=settings?.Validate();
            if(failure!=null){return null;}
            if(shader==null){failure="侵食の計算シェーダーが設定されていません。";return null;}
            if(source==null){throw new ArgumentNullException(nameof(source));}
            if(!Supported){failure="計算シェーダーが使えないので、侵食を行いません。";return null;}
            string key=settings.Key()+"|"+sourceKey;
            if(cached!=null&&cachedKey==key){return cached;}
            var watch=Stopwatch.StartNew();
            float[] input=SampleSource(settings,source);
            double sampleSeconds=watch.Elapsed.TotalSeconds;
            Simulate(shader,settings,input,out float[] heights,out float[] loose,out float[] flow);
            var patch=new EarthErosionPatch(settings,heights,loose,flow);
            double total=watch.Elapsed.TotalSeconds;
            // 要約: 元の高さ(粗い格子を細かい格子へ広げた値は持たないので、粗い格子の点で比べる)との差
            double cut=0,fill=0,sumAbs=0;int count=0;
            int coarse=settings.CoarsePoints,ratio=settings.CoarseRatio,n=settings.Points;
            for(int y=0;y<coarse;y++){
                for(int x=0;x<coarse;x++){
                    double d=heights[y*ratio*n+x*ratio]-input[y*coarse+x]*settings.CoarseCellMeters;
                    cut=Math.Min(cut,d);fill=Math.Max(fill,d);sumAbs+=Math.Abs(d);count++;
                }
            }
            LastReport=FormattableString.Invariant($"erosion points={n} cell={settings.CellMeters}m sample={sampleSeconds:F2}s total={total:F2}s meanAbs={sumAbs/count:F2}m cut={cut:F1}m fill={fill:F1}m");
            UnityEngine.Debug.Log("[Earth] "+LastReport);
            cachedKey=key;cached=patch;
            return patch;
        }

        /// <summary>粗い格子の点で元の高さを読む(粗い格子の単位 = m ÷ 粗い点の間隔)。行 0 が北。</summary>
        public static float[] SampleSource(EarthErosionSettings settings,IPlanetHeightProvider source){
            int coarse=settings.CoarsePoints,ratio=settings.CoarseRatio;
            double spacing=settings.CoarseCellMeters;
            var values=new float[coarse*coarse];
            Parallel.For(0,coarse,y=>{
                for(int x=0;x<coarse;x++){
                    EarthErosionPatch.PointLatitudeLongitude(settings,y*ratio,x*ratio,out double latitude,out double longitude);
                    double lat=latitude*Math.PI/180.0,lon=longitude*Math.PI/180.0;
                    double h=source.SampleHeightMeters(Math.Cos(lat)*Math.Cos(lon),Math.Sin(lat),Math.Cos(lat)*Math.Sin(lon),spacing);
                    values[y*coarse+x]=(float)(h/spacing);
                }
            });
            return values;
        }

        private static readonly int SizeId=Shader.PropertyToID("_Size"),CoarseSizeId=Shader.PropertyToID("_CoarseSize"),RatioId=Shader.PropertyToID("_Ratio");
        private static readonly int DtId=Shader.PropertyToID("_Dt"),RainId=Shader.PropertyToID("_Rain"),GravityId=Shader.PropertyToID("_Gravity");
        private static readonly int CapacityId=Shader.PropertyToID("_Capacity"),DissolveId=Shader.PropertyToID("_Dissolve"),HardnessId=Shader.PropertyToID("_Hardness");
        private static readonly int DepositId=Shader.PropertyToID("_Deposit"),EvaporationId=Shader.PropertyToID("_Evaporation"),MinimumTiltId=Shader.PropertyToID("_MinimumTilt");
        private static readonly int DepthReferenceId=Shader.PropertyToID("_DepthReference"),TalusId=Shader.PropertyToID("_Talus"),ThermalRateId=Shader.PropertyToID("_ThermalRate");
        private static readonly int WeatherTiltId=Shader.PropertyToID("_WeatherTilt"),WeatherRateId=Shader.PropertyToID("_WeatherRate"),SeedAmplitudeId=Shader.PropertyToID("_SeedAmplitude"),SeedId=Shader.PropertyToID("_Seed");
        private static readonly int TerrainId=Shader.PropertyToID("_Terrain"),TerrainOutId=Shader.PropertyToID("_TerrainOut"),LooseId=Shader.PropertyToID("_Loose"),LooseOutId=Shader.PropertyToID("_LooseOut");
        private static readonly int WaterId=Shader.PropertyToID("_Water"),SedimentId=Shader.PropertyToID("_Sediment"),SedimentOutId=Shader.PropertyToID("_SedimentOut");
        private static readonly int FluxId=Shader.PropertyToID("_Flux"),VelocityId=Shader.PropertyToID("_Velocity"),FlowId=Shader.PropertyToID("_Flow");
        // 読むだけの入口(Erode・Transport。書き込み可能のバッファーを 1 つの計算で 8 個までに収めるため)
        private static readonly int CreepId=Shader.PropertyToID("_Creep");
        private static readonly int SedimentInId=Shader.PropertyToID("_SedimentIn"),VelocityInId=Shader.PropertyToID("_VelocityIn");
        private static readonly int CoarseTerrainId=Shader.PropertyToID("_CoarseTerrain"),CoarseLooseId=Shader.PropertyToID("_CoarseLoose"),CoarseFlowId=Shader.PropertyToID("_CoarseFlow");

        /// <summary>1 つの格子の作業用の buffer。</summary>
        private sealed class Grid:IDisposable{
            public readonly int Size;
            public ComputeBuffer Terrain,TerrainOut,Loose,LooseOut,Water,Sediment,SedimentOut,Flux,Velocity,Flow;
            public Grid(int size){
                this.Size=size;
                int count=size*size;
                this.Terrain=new ComputeBuffer(count,4);this.TerrainOut=new ComputeBuffer(count,4);
                this.Loose=new ComputeBuffer(count,4);this.LooseOut=new ComputeBuffer(count,4);
                this.Water=new ComputeBuffer(count,4);this.Sediment=new ComputeBuffer(count,4);this.SedimentOut=new ComputeBuffer(count,4);
                this.Flux=new ComputeBuffer(count,16);this.Velocity=new ComputeBuffer(count,8);this.Flow=new ComputeBuffer(count,4);
            }
            /// <summary>作業用の値を GPU で 0 にする(地面の高さ以外)。</summary>
            public void Clear(ComputeShader shader,int kernel){
                shader.SetInts(SizeId,this.Size,this.Size);
                shader.SetBuffer(kernel,WaterId,this.Water);shader.SetBuffer(kernel,SedimentId,this.Sediment);shader.SetBuffer(kernel,SedimentOutId,this.SedimentOut);
                shader.SetBuffer(kernel,LooseId,this.Loose);shader.SetBuffer(kernel,LooseOutId,this.LooseOut);shader.SetBuffer(kernel,FlowId,this.Flow);
                shader.SetBuffer(kernel,FluxId,this.Flux);shader.SetBuffer(kernel,VelocityId,this.Velocity);
                Dispatch(shader,kernel,this.Size);
            }
            public void Dispose(){
                foreach(ComputeBuffer b in new[]{this.Terrain,this.TerrainOut,this.Loose,this.LooseOut,this.Water,this.Sediment,this.SedimentOut,this.Flux,this.Velocity,this.Flow}){b?.Release();}
            }
        }

        private static void Simulate(ComputeShader shader,EarthErosionSettings settings,float[] input,out float[] heights,out float[] loose,out float[] flow){
            int rain=shader.FindKernel("Rain"),fluxK=shader.FindKernel("Flux"),water=shader.FindKernel("Water"),erode=shader.FindKernel("Erode");
            int transport=shader.FindKernel("Transport"),thermal=shader.FindKernel("Thermal"),upsample=shader.FindKernel("Upsample"),clear=shader.FindKernel("Clear");
            shader.SetFloat(DtId,settings.Dt);shader.SetFloat(RainId,settings.Rain);shader.SetFloat(GravityId,settings.Gravity);
            shader.SetFloat(CapacityId,settings.Capacity);shader.SetFloat(DissolveId,settings.Dissolve);shader.SetFloat(HardnessId,settings.Hardness);
            shader.SetFloat(DepositId,settings.Deposit);shader.SetFloat(EvaporationId,settings.Evaporation);shader.SetFloat(MinimumTiltId,settings.MinimumTilt);
            shader.SetFloat(DepthReferenceId,settings.DepthReference);shader.SetFloat(TalusId,Mathf.Tan(settings.TalusDegrees*Mathf.Deg2Rad));
            shader.SetFloat(ThermalRateId,settings.ThermalRate);shader.SetFloat(CreepId,settings.CreepRate);shader.SetFloat(WeatherTiltId,Mathf.Sin(settings.WeatherDegrees*Mathf.Deg2Rad));
            shader.SetFloat(WeatherRateId,settings.WeatherRate);shader.SetFloat(SeedAmplitudeId,settings.SeedAmplitude);shader.SetInt(SeedId,unchecked((int)settings.Seed));
            int coarseSize=settings.CoarsePoints,fineSize=settings.Points;
            using var coarse=new Grid(coarseSize);
            coarse.Terrain.SetData(input);
            coarse.Clear(shader,clear);
            Iterate(shader,coarse,settings.CoarseIterations,settings.ThermalEvery,rain,fluxK,water,erode,transport,thermal);
            if(settings.CoarseRatio==1){
                Read(coarse,settings,out heights,out loose,out flow);
                return;
            }
            using var fine=new Grid(fineSize);
            fine.Clear(shader,clear);
            shader.SetInts(SizeId,fineSize,fineSize);shader.SetInts(CoarseSizeId,coarseSize,coarseSize);shader.SetInt(RatioId,settings.CoarseRatio);
            shader.SetBuffer(upsample,TerrainId,fine.Terrain);shader.SetBuffer(upsample,LooseId,fine.Loose);shader.SetBuffer(upsample,FlowId,fine.Flow);
            shader.SetBuffer(upsample,CoarseTerrainId,coarse.Terrain);shader.SetBuffer(upsample,CoarseLooseId,coarse.Loose);shader.SetBuffer(upsample,CoarseFlowId,coarse.Flow);
            Dispatch(shader,upsample,fineSize);
            Iterate(shader,fine,settings.FineIterations,settings.ThermalEvery,rain,fluxK,water,erode,transport,thermal);
            Read(fine,settings,out heights,out loose,out flow);
        }

        private static void Read(Grid grid,EarthErosionSettings settings,out float[] heights,out float[] loose,out float[] flow){
            int count=grid.Size*grid.Size;
            heights=new float[count];loose=new float[count];flow=new float[count];
            grid.Terrain.GetData(heights);grid.Loose.GetData(loose);grid.Flow.GetData(flow);
            float cell=(float)(settings.CellMeters*(grid.Size==settings.Points?1:settings.CoarseRatio));
            // 水の集まりは、流れた量の対数を 0〜1 にする(99.9% の点の値を 1)
            var sorted=new float[count];
            for(int i=0;i<count;i++){heights[i]*=cell;loose[i]=Math.Max(0,loose[i]*cell);sorted[i]=flow[i]=MathF.Log(1+Math.Max(0,flow[i])*1000f);}
            Array.Sort(sorted);
            float top=Math.Max(sorted[Math.Min(count-1,(int)(count*0.999))],1e-6f);
            for(int i=0;i<count;i++){flow[i]=Math.Clamp(flow[i]/top,0f,1f);}
        }

        private static void Dispatch(ComputeShader shader,int kernel,int size){
            int groups=(size+7)/8;
            shader.Dispatch(kernel,groups,groups,1);
        }

        private static void Iterate(ComputeShader shader,Grid g,int iterations,int thermalEvery,int rain,int flux,int water,int erode,int transport,int thermal){
            shader.SetInts(SizeId,g.Size,g.Size);
            shader.SetBuffer(rain,WaterId,g.Water);
            for(int step=0;step<iterations;step++){
                Dispatch(shader,rain,g.Size);
                shader.SetBuffer(flux,TerrainId,g.Terrain);shader.SetBuffer(flux,WaterId,g.Water);shader.SetBuffer(flux,FluxId,g.Flux);
                Dispatch(shader,flux,g.Size);
                shader.SetBuffer(water,WaterId,g.Water);shader.SetBuffer(water,FluxId,g.Flux);shader.SetBuffer(water,VelocityId,g.Velocity);
                Dispatch(shader,water,g.Size);
                shader.SetBuffer(erode,TerrainId,g.Terrain);shader.SetBuffer(erode,TerrainOutId,g.TerrainOut);
                shader.SetBuffer(erode,LooseId,g.Loose);shader.SetBuffer(erode,LooseOutId,g.LooseOut);
                shader.SetBuffer(erode,SedimentInId,g.Sediment);shader.SetBuffer(erode,SedimentOutId,g.SedimentOut);
                shader.SetBuffer(erode,WaterId,g.Water);shader.SetBuffer(erode,VelocityInId,g.Velocity);shader.SetBuffer(erode,FlowId,g.Flow);
                Dispatch(shader,erode,g.Size);
                Swap(ref g.Terrain,ref g.TerrainOut);Swap(ref g.Loose,ref g.LooseOut);Swap(ref g.Sediment,ref g.SedimentOut);
                shader.SetBuffer(transport,SedimentInId,g.Sediment);shader.SetBuffer(transport,SedimentOutId,g.SedimentOut);
                shader.SetBuffer(transport,VelocityInId,g.Velocity);shader.SetBuffer(transport,WaterId,g.Water);
                Dispatch(shader,transport,g.Size);
                Swap(ref g.Sediment,ref g.SedimentOut);
                if((step+1)%thermalEvery==0){
                    shader.SetBuffer(thermal,TerrainId,g.Terrain);shader.SetBuffer(thermal,TerrainOutId,g.TerrainOut);
                    shader.SetBuffer(thermal,LooseId,g.Loose);shader.SetBuffer(thermal,LooseOutId,g.LooseOut);
                    Dispatch(shader,thermal,g.Size);
                    Swap(ref g.Terrain,ref g.TerrainOut);Swap(ref g.Loose,ref g.LooseOut);
                }
            }
        }

        private static void Swap(ref ComputeBuffer a,ref ComputeBuffer b){(a,b)=(b,a);}
    }
}
