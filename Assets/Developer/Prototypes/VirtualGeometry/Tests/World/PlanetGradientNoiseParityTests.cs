using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VirtualGeometry.World;

namespace VirtualGeometry.Omni.Tests{
    /// <summary>
    /// GPU 版の gradient noise(Shaders/PlanetGradientNoise.hlsl)が、CPU の <see cref="PlanetGradientNoise"/> と同じ値を返すこと。
    /// 画素ごとに足す細部が、メッシュの頂点(CPU)と同じ関数でないと、Cell が細かくなる瞬間に模様が入れ替わって見える(DevelopmentDocs/Plans/MoonDesign.md の「メッシュより細かい凹凸」)。
    /// 値は CPU の関数そのもの、勾配はこのテストの double の解析式(差分で確かめる)と比べる。
    /// </summary>
    public sealed class PlanetGradientNoiseParityTests{
        private const string ShaderPath="Assets/Developer/Prototypes/VirtualGeometry/Tests/World/PlanetGradientNoiseParity.compute";
        private const double MoonRadius=1737400;

        [Test]
        public void LatticeEncodingRoundTripsSigned48BitIntegers(){
            long[] values={0,1,-1,0xffffff,0x1000000,-0x1000000,(1L<<32)-1,1L<<32,-(1L<<32),(1L<<46)+12345,-(1L<<46)-777,(1L<<47)-1,-(1L<<47)};
            foreach(long value in values){
                float low=value&0xffffff,high=(value>>24)&0xffffff;
                Assert.That(PlanetNoiseLattice.Decode(low,high),Is.EqualTo(value),"value "+value);
            }
        }

        [Test]
        public void TheReferenceGradientMatchesFiniteDifferencesOfTheCpuNoise(){
            var random=new System.Random(5);
            for(int i=0;i<200;i++){
                double x=random.NextDouble()*40-20,y=random.NextDouble()*40-20,z=random.NextDouble()*40-20;
                uint seed=(uint)random.Next();
                double value=ReferenceSample((long)Math.Floor(x),(long)Math.Floor(y),(long)Math.Floor(z),x-Math.Floor(x),y-Math.Floor(y),z-Math.Floor(z),seed,out double gx,out double gy,out double gz);
                Assert.That(value,Is.EqualTo(PlanetGradientNoise.Sample(x,y,z,seed)).Within(1e-12));
                const double e=1e-5;
                Assert.That(gx,Is.EqualTo((PlanetGradientNoise.Sample(x+e,y,z,seed)-PlanetGradientNoise.Sample(x-e,y,z,seed))/(2*e)).Within(1e-6));
                Assert.That(gy,Is.EqualTo((PlanetGradientNoise.Sample(x,y+e,z,seed)-PlanetGradientNoise.Sample(x,y-e,z,seed))/(2*e)).Within(1e-6));
                Assert.That(gz,Is.EqualTo((PlanetGradientNoise.Sample(x,y,z+e,seed)-PlanetGradientNoise.Sample(x,y,z-e,seed))/(2*e)).Within(1e-6));
            }
        }

        // 格子番号が 32 ビットの境界・負・2^46 付近でも、hash と値が CPU と一致する。
        [Test]
        public void GpuNoiseMatchesTheCpuNoiseForLargeAndNegativeLatticeIndices(){
            ComputeShader shader=LoadShader();
            var random=new System.Random(11);
            long[] special={0,-1,1,(1L<<32)-1,-(1L<<32),1L<<32,(1L<<40)-1,-(1L<<40),(1L<<46)-1,-(1L<<46)};
            var cases=new List<(long x,long y,long z,double tx,double ty,double tz,uint seed)>();
            foreach(long s in special){
                cases.Add((s,-s,s/3,random.Next(0,1024)/1024.0,random.Next(0,1024)/1024.0,random.Next(0,1024)/1024.0,(uint)random.Next()));
            }
            for(int i=0;i<2000;i++){
                long Pick()=>(long)((random.NextDouble()*2-1)*Math.Pow(2,random.Next(0,47)));
                // 端数は 1/1024 の倍数(格子番号が 2^40 以下なら、CPU の Sample へ x = 番号 + 端数 を double で正確に渡せる)。
                cases.Add((Pick(),Pick(),Pick(),random.Next(0,1024)/1024.0,random.Next(0,1024)/1024.0,random.Next(0,1024)/1024.0,(uint)random.Next()));
            }
            var input=new Vector4[cases.Count*3];
            for(int i=0;i<cases.Count;i++){
                var c=cases[i];
                input[i*3]=new Vector4(Low(c.x),High(c.x),Low(c.y),High(c.y));
                input[i*3+1]=new Vector4(Low(c.z),High(c.z),c.seed&0xffffu,c.seed>>16);
                input[i*3+2]=new Vector4((float)c.tx,(float)c.ty,(float)c.tz,0);
            }
            Vector4[] output=Run(shader,"RawNoise",input,cases.Count);
            double worstValue=0,worstGradient=0;int viaSample=0;
            for(int i=0;i<cases.Count;i++){
                var c=cases[i];
                double value=ReferenceSample(c.x,c.y,c.z,(float)c.tx,(float)c.ty,(float)c.tz,c.seed,out double gx,out double gy,out double gz);
                if(Math.Abs(c.x)<=(1L<<40)&&Math.Abs(c.y)<=(1L<<40)&&Math.Abs(c.z)<=(1L<<40)){
                    Assert.That(value,Is.EqualTo(PlanetGradientNoise.Sample(c.x+c.tx,c.y+c.ty,c.z+c.tz,c.seed)).Within(1e-9),"reference = CPU Sample "+i);
                    viaSample++;
                }
                worstValue=Math.Max(worstValue,Math.Abs(output[i].x-value));
                worstGradient=Math.Max(worstGradient,Math.Max(Math.Abs(output[i].y-gx),Math.Max(Math.Abs(output[i].z-gy),Math.Abs(output[i].w-gz))));
                Assert.That(output[i].x,Is.EqualTo(value).Within(2e-5),"value "+i+" lattice=("+c.x+","+c.y+","+c.z+")");
                Assert.That(output[i].y,Is.EqualTo(gx).Within(2e-4),"gradient x "+i);
                Assert.That(output[i].z,Is.EqualTo(gy).Within(2e-4),"gradient y "+i);
                Assert.That(output[i].w,Is.EqualTo(gz).Within(2e-4),"gradient z "+i);
            }
            Debug.Log("PlanetGradientNoise parity (raw): cases="+cases.Count+" checkedAgainstSample="+viaSample+" worstValue="+worstValue.ToString("E2")+" worstGradient="+worstGradient.ToString("E2"));
        }

        // Moon と同じ 2 層(細部と砂)。Cell の原点の格子番号(CPU の double)+ 物体空間の相対位置(float)から、GPU が月面の点の octave の和を CPU と同じに作る。
        [Test]
        public void GpuLayerDetailMatchesTheCpuOctavesAcrossLevels(){
            ComputeShader shader=LoadShader();
            PlanetAmplifiedHeightProvider[] layers=MoonLayers();
            var random=new System.Random(23);
            var cases=new List<Case>();
            foreach(int level in new[]{4,8,12,16,20,23,26,28,30}){
                double quad=Math.PI*0.5*MoonRadius*Math.Pow(2.0,-level)/64.0;
                for(int i=0;i<150;i++){
                    var c=MakeCase(random,quad,MoonRadius);
                    c.Layer=layers[i%2];c.Compensate=(i/2)%2;
                    if(!PlanetNoiseLattice.TryEncodeLayer(c.Layer,c.Ux,c.Uy,c.Uz,quad,out c.A,out c.B,out c.C,out c.D)){continue;}
                    cases.Add(c);
                }
            }
            Assert.That(cases.Count,Is.GreaterThan(600),"cases with shader octaves");
            Vector4[] output=Run(shader,"LayerDetail",Pack(cases),cases.Count);
            double worstHeight=0,worstGradient=0;
            for(int i=0;i<cases.Count;i++){
                Case c=cases[i];
                double height=ReferenceLayer(c,out double gx,out double gy,out double gz,out double heightScale,out double gradientScale);
                double eh=Math.Abs(output[i].x-height)/Math.Max(heightScale,1e-30);
                double eg=Math.Max(Math.Abs(output[i].y-gx),Math.Max(Math.Abs(output[i].z-gy),Math.Abs(output[i].w-gz)))/Math.Max(gradientScale,1e-30);
                worstHeight=Math.Max(worstHeight,eh);worstGradient=Math.Max(worstGradient,eg);
                Assert.That(eh,Is.LessThan(2e-4),"height case "+i+" quad="+c.Quad+" gpu="+output[i].x+" cpu="+height);
                Assert.That(eg,Is.LessThan(2e-3),"gradient case "+i+" quad="+c.Quad);
            }
            Debug.Log("PlanetGradientNoise parity (layer): cases="+cases.Count+" worst height error / sum|w·A| = "+worstHeight.ToString("E2")+", worst gradient error / sum|w·A/λ| = "+worstGradient.ToString("E2"));
        }

        // 同じ月面の点を、別の Cell(原点が違う、quad が 2 倍の親の格子の値)から求めても同じ値になる(Cell の境界・階層の境界で段が出ない)。
        [Test]
        public void TheSamePointFromAnotherCellOrTheParentLevelGivesTheSameDetail(){
            ComputeShader shader=LoadShader();
            PlanetAmplifiedHeightProvider[] layers=MoonLayers();
            var random=new System.Random(31);
            var cases=new List<Case>();
            foreach(int level in new[]{6,12,18,24,28,30}){
                double quad=Math.PI*0.5*MoonRadius*Math.Pow(2.0,-level)/64.0;
                for(int i=0;i<60;i++){
                    Case first=MakeCase(random,quad,MoonRadius);
                    first.Layer=layers[i%2];
                    // 頂点の法線が弱めた勾配の補い(compensate)は、波長 8〜16 quad の octave に、波長 8 quad で重み 約 0.10、16 quad で約 0.025 を足す。
                    // 子 Cell(quad が半分)と親(2 倍)では、この帯の octave を足すかが変わる(shader の最小の重み 0.12 が両方とも省くので、本番では差が出ない)。ここは形の式(補い無し)で比べる。
                    first.Compensate=0;
                    // 2 つ目: 同じ点 d を、別の原点(Cell 1 つ分ずれた中心)と、quad 2 倍の格子番号から求める(shader の quad は同じ値)。
                    double angle=random.NextDouble()*Math.PI*2,shift=64*quad/MoonRadius;
                    Tangents(first.Ux,first.Uy,first.Uz,out double ax,out double ay,out double az,out double bx,out double by,out double bz);
                    double vx=first.Ux+shift*(Math.Cos(angle)*ax+Math.Sin(angle)*bx),vy=first.Uy+shift*(Math.Cos(angle)*ay+Math.Sin(angle)*by),vz=first.Uz+shift*(Math.Cos(angle)*az+Math.Sin(angle)*bz);
                    double length=Math.Sqrt(vx*vx+vy*vy+vz*vz);
                    Case second=Place(first,vx/length,vy/length,vz/length,MoonRadius);
                    if(!PlanetNoiseLattice.TryEncodeLayer(first.Layer,first.Ux,first.Uy,first.Uz,quad,out first.A,out first.B,out first.C,out first.D)||
                        !PlanetNoiseLattice.TryEncodeLayer(first.Layer,second.Ux,second.Uy,second.Uz,2*quad,out second.A,out second.B,out second.C,out second.D)){
                        continue;
                    }
                    cases.Add(first);cases.Add(second);
                }
            }
            Vector4[] output=Run(shader,"LayerDetail",Pack(cases),cases.Count);
            double worst=0;
            var worstByQuad=new SortedDictionary<double,double>();
            for(int i=0;i<cases.Count;i+=2){
                ReferenceLayer(cases[i],out _,out _,out _,out double scale,out _);
                double error=Math.Abs(output[i].x-output[i+1].x)/Math.Max(scale,1e-30);
                worst=Math.Max(worst,error);
                worstByQuad.TryGetValue(cases[i].Quad,out double previous);
                worstByQuad[cases[i].Quad]=Math.Max(previous,error);
            }
            var summary=new System.Text.StringBuilder();
            foreach(var pair in worstByQuad){summary.Append(" quad=").Append(pair.Key.ToString("G3")).Append(":").Append(pair.Value.ToString("E1"));}
            Debug.Log("PlanetGradientNoise parity (other cell / parent lattice): pairs="+(cases.Count/2)+" worst="+worst.ToString("E2")+" by quad:"+summary);
            // 実測(Editor、2026-10-23): 階層 12 以外は 1e-5 以下(float の精度)、階層 12(quad 10.4 m)だけ 2.2e-4。帯域の重みの滑らかな裾が、quad が 2 倍の格子で僅かに違うため
            // (差は最小の octave の振幅の 0.02%。画素の大きさ 0.7 mm の見えに対して 3 µm)。段として見える大きさ(0.1%)を上限にする。
            Assert.That(worst,Is.LessThan(1e-3),"worst relative difference by quad:"+summary);
        }

        private sealed class Case{
            public PlanetAmplifiedHeightProvider Layer;
            public double Ux,Uy,Uz;      // Cell の中心の方向(球面上の原点の方向)
            public double Dx,Dy,Dz;      // 月面の点の方向
            public double Height,Shift;  // 点の高さ、原点の持ち上げ
            public double Quad,Pixel;
            public float Compensate;
            public Vector4 A,B,C,D;
        }

        private static PlanetAmplifiedHeightProvider[] MoonLayers(){
            double cutoff=2*Math.PI*0.5*MoonRadius*Math.Pow(2.0,-4)/64.0;
            var detail=new PlanetAmplifiedHeightProvider(PlanetZeroHeightProvider.Instance,MoonRadius,cutoff,30,0.87,0.0026,20261019u);
            // 砂の層は Moon と同じ最短波長 30 µm(16 octave。MoonDefinition.RegolithMinimumWavelengthMeters)。目の高さ 1 cm の画素(14.5 µm)まで足す。
            var regolith=new PlanetAmplifiedHeightProvider(detail,MoonRadius,1.0,0.05,0.8,3.0e-5,71u);
            return new[]{detail,regolith};
        }

        private static Case MakeCase(System.Random random,double quad,double radius){
            double ux=random.NextDouble()*2-1,uy=random.NextDouble()*2-1,uz=random.NextDouble()*2-1;
            double length=Math.Sqrt(ux*ux+uy*uy+uz*uz);
            ux/=length;uy/=length;uz/=length;
            Tangents(ux,uy,uz,out double ax,out double ay,out double az,out double bx,out double by,out double bz);
            // Cell の中(中心から ±32 quad)の点。
            double s=(random.NextDouble()*64-32)*quad/radius,t=(random.NextDouble()*64-32)*quad/radius;
            double dx=ux+s*ax+t*bx,dy=uy+s*ay+t*by,dz=uz+s*az+t*bz;
            double dl=Math.Sqrt(dx*dx+dy*dy+dz*dz);
            // 原点は Cell の中心の高さまで持ち上がっている(VG の HeightShift)ので、点の高さと持ち上げの差は Cell の中の起伏の大きさに収まる。
            double shift=(float)(random.NextDouble()*2000-1000);
            double relief=(random.NextDouble()*2-1)*Math.Min(1000,64*quad);
            return new Case{Ux=ux,Uy=uy,Uz=uz,Dx=dx/dl,Dy=dy/dl,Dz=dz/dl,Height=shift+relief,Shift=shift,
                // 半分は quad が 2〜4.4 画素(通常)、半分は 4〜48 画素(目の高さ 1 cm で階層の上限に頭打ちになった足元。画素が小さいほど、shader が足す octave が増える)。
                Quad=quad,Pixel=quad/(random.Next(2)==0?2+random.NextDouble()*2.4:4+random.NextDouble()*44)};
        }

        private static Case Place(Case point,double ux,double uy,double uz,double radius){
            return new Case{Layer=point.Layer,Ux=ux,Uy=uy,Uz=uz,Dx=point.Dx,Dy=point.Dy,Dz=point.Dz,Height=point.Height,Shift=point.Shift,Quad=point.Quad,Pixel=point.Pixel,Compensate=point.Compensate};
        }

        private static void Tangents(double ux,double uy,double uz,out double ax,out double ay,out double az,out double bx,out double by,out double bz){
            // u と直交する 2 つの単位ベクトル。
            double hx=Math.Abs(ux)<0.9?1:0,hy=Math.Abs(ux)<0.9?0:1,hz=0;
            ax=uy*hz-uz*hy;ay=uz*hx-ux*hz;az=ux*hy-uy*hx;
            double la=Math.Sqrt(ax*ax+ay*ay+az*az);ax/=la;ay/=la;az/=la;
            bx=uy*az-uz*ay;by=uz*ax-ux*az;bz=ux*ay-uy*ax;
        }

        // 1 件 8 つの float4。物体空間の点は Mesh と同じ式 R·(d − u0) + d·h − u0·s を double で求めてから float にする。原点の方向は Cell の原点の float の近似を正規化したもの(VG と同じ)。
        private static Vector4[] Pack(List<Case> cases){
            var input=new Vector4[cases.Count*8];
            for(int i=0;i<cases.Count;i++){
                Case c=cases[i];
                double r=MoonRadius;
                double px=r*(c.Dx-c.Ux)+c.Dx*c.Height-c.Ux*c.Shift,py=r*(c.Dy-c.Uy)+c.Dy*c.Height-c.Uy*c.Shift,pz=r*(c.Dz-c.Uz)+c.Dz*c.Height-c.Uz*c.Shift;
                Vector3 origin=new Vector3((float)(c.Ux*(r+c.Shift)),(float)(c.Uy*(r+c.Shift)),(float)(c.Uz*(r+c.Shift)));
                Vector3 up=origin.normalized;
                input[i*8]=c.A;input[i*8+1]=c.B;input[i*8+2]=c.C;input[i*8+3]=c.D;
                input[i*8+4]=new Vector4((float)px,(float)py,(float)pz,(float)(r+c.Shift));
                input[i*8+5]=new Vector4(up.x,up.y,up.z,(float)r);
                input[i*8+6]=new Vector4((float)c.Quad,(float)c.Pixel,c.Compensate,0);
            }
            return input;
        }

        // shader の PlanetNoiseAccumulate と同じ octave・重みを double で(値は CPU の PlanetGradientNoise.Sample そのもの)。
        private static double ReferenceLayer(Case c,out double gx,out double gy,out double gz,out double heightScale,out double gradientScale){
            gx=gy=gz=0;heightScale=gradientScale=0;
            PlanetAmplifiedHeightProvider layer=c.Layer;
            int first=(int)Math.Round(c.B.z),count=(int)Math.Round(c.B.w);
            double qx=c.Dx*MoonRadius,qy=c.Dy*MoonRadius,qz=c.Dz*MoonRadius;
            double height=0;
            for(int j=0;j<Math.Min(count,16);j++){
                int k=first+j;
                double wavelength=layer.OctaveWavelength(k),amplitude=layer.OctaveAmplitude(k);
                double pixelWeight=PlanetAmplifiedHeightProvider.BandWeight(wavelength,c.Pixel);
                if(pixelWeight<=0){break;}
                double meshWeight=PlanetAmplifiedHeightProvider.BandWeight(wavelength,c.Quad);
                double phase=2*Math.PI*c.Quad/wavelength;
                double response=phase>1e-4?Math.Sin(phase)/phase:1;
                double weight=Math.Clamp(1-meshWeight*(1+(response-1)*c.Compensate),0,1)*pixelWeight;
                if(weight<=1e-3){continue;}
                double x=qx/wavelength,y=qy/wavelength,z=qz/wavelength;
                double fx=Math.Floor(x),fy=Math.Floor(y),fz=Math.Floor(z);
                double n=ReferenceSample((long)fx,(long)fy,(long)fz,x-fx,y-fy,z-fz,layer.OctaveSeed(k),out double nx,out double ny,out double nz);
                Assert.That(n,Is.EqualTo(PlanetGradientNoise.Sample(x,y,z,layer.OctaveSeed(k))).Within(1e-9));
                height+=weight*amplitude*n;
                gx+=weight*amplitude/wavelength*nx;gy+=weight*amplitude/wavelength*ny;gz+=weight*amplitude/wavelength*nz;
                heightScale+=weight*amplitude;gradientScale+=weight*amplitude/wavelength;
            }
            return height;
        }

        // CPU の PlanetGradientNoise.Sample と同じ値と、その解析的な勾配(double)。格子番号は long、端数は double。
        private static double ReferenceSample(long ix,long iy,long iz,double tx,double ty,double tz,uint seed,out double gx,out double gy,out double gz){
            double Fade(double t)=>t*t*t*(t*(t*6-15)+10);
            double Slope(double t)=>30*t*t*(t-1)*(t-1);
            double ux=Fade(tx),uy=Fade(ty),uz=Fade(tz),dux=Slope(tx),duy=Slope(ty),duz=Slope(tz);
            double value=0;gx=gy=gz=0;
            for(int a=0;a<2;a++){for(int b=0;b<2;b++){for(int c=0;c<2;c++){
                uint h=PlanetGradientNoise.Hash(ix+a,iy+b,iz+c,seed);
                Gradient(h,out double vx,out double vy,out double vz);
                double dx=tx-a,dy=ty-b,dz=tz-c;
                double dot=vx*dx+vy*dy+vz*dz;
                double wx=a==0?1-ux:ux,wy=b==0?1-uy:uy,wz=c==0?1-uz:uz;
                double sx=a==0?-dux:dux,sy=b==0?-duy:duy,sz=c==0?-duz:duz;
                double w=wx*wy*wz;
                value+=w*dot;
                gx+=w*vx+dot*sx*wy*wz;gy+=w*vy+dot*wx*sy*wz;gz+=w*vz+dot*wx*wy*sz;
            }}}
            if(Math.Abs(value)>PlanetGradientNoise.MaximumMagnitude){gx=gy=gz=0;return Math.Clamp(value,-1,1);}
            return value;
        }

        private static void Gradient(uint h,out double x,out double y,out double z){
            switch(h%12u){
                case 0:x=1;y=1;z=0;return;
                case 1:x=-1;y=1;z=0;return;
                case 2:x=1;y=-1;z=0;return;
                case 3:x=-1;y=-1;z=0;return;
                case 4:x=1;y=0;z=1;return;
                case 5:x=-1;y=0;z=1;return;
                case 6:x=1;y=0;z=-1;return;
                case 7:x=-1;y=0;z=-1;return;
                case 8:x=0;y=1;z=1;return;
                case 9:x=0;y=-1;z=1;return;
                case 10:x=0;y=1;z=-1;return;
                default:x=0;y=-1;z=-1;return;
            }
        }

        private static float Low(long value)=>value&0xffffff;
        private static float High(long value)=>(value>>24)&0xffffff;

        private static ComputeShader LoadShader(){
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ShaderPath);
            Assert.That(shader,Is.Not.Null,"compute shader asset");
            if(!SystemInfo.supportsComputeShaders){Assert.Inconclusive("compute shaders are not supported");}
            return shader;
        }

        private static Vector4[] Run(ComputeShader shader,string kernelName,Vector4[] input,int count){
            int kernel=shader.FindKernel(kernelName);
            using var inputBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,input.Length,16);
            using var outputBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,count,16);
            inputBuffer.SetData(input);
            shader.SetBuffer(kernel,"_Input",inputBuffer);
            shader.SetBuffer(kernel,"_Output",outputBuffer);
            shader.SetInt("_Count",count);
            shader.Dispatch(kernel,(count+63)/64,1,1);
            var output=new Vector4[count];
            outputBuffer.GetData(output);
            return output;
        }
    }
}
