using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 空のブラックホールの HLSL（Shaders/Common/AsteriaBlackHole.hlsl）を GPU で評価し、CPU の基準モデル（AsteriaBlackHoleReference）と比べる試験。
    /// 契約用の compute（AsteriaBlackHoleContract.compute）が、描画と同じ HLSL の関数を呼びます（製品の空はコンピュートを使わない。これは検証用）。
    /// 表のテクスチャと global の値は、AsteriaBlackHoleSky の Apply が書いた値をそのまま compute へ写すので、C#（表の向き・半精度・global の並び）と HLSL の取り決めも一緒に検証します。
    /// 基準モデルは Python の基準実装との一致を AsteriaBlackHoleTests が確かめています。
    /// 比べるもの: (1) 表の引き（u(b, φ)・b の軸・全偏向角・色の表・物理の色の表）、(2) 空の 1 方向ごとの、背景の見える割合（影の縁）・背景を引く方向（重力レンズ）・円盤とコロナの放射（円盤の乱流の筋を除く。演出の色と物理の色の両方）。
    /// 許容は、半精度の表とテクスチャ補間の重みの精度（GPU によって 8 bit）を見込んだ値で、HLSL の符号・向き・単位の誤り（近づく側と遠ざかる側の入れ替えは 10 倍以上の差）は検出できる大きさにしてあります。
    /// b_c（影の縁）に近い光線は微小な差で結果が大きく変わるので、放射と背景の方向は b − b_c が一定以上の画素だけを比べます。
    /// </summary>
    public sealed class AsteriaBlackHoleShaderContractTests{
        internal const string ContractPath="Assets/Omni/Development/Tests/EditMode/Asteria/AsteriaBlackHoleContract.compute";
        internal static readonly string[] VectorNames={
            "_AsteriaBlackHole0","_AsteriaBlackHole1","_AsteriaBlackHole2","_AsteriaBlackHole3",
            "_AsteriaBlackHoleLens","_AsteriaBlackHoleLens2","_AsteriaBlackHoleDeflection","_AsteriaBlackHoleChroma","_AsteriaBlackHoleChromaPhysical",
        };
        internal static readonly string[] TextureNames={"_AsteriaBhLens","_AsteriaBhDeflection","_AsteriaBhChroma","_AsteriaBhChromaPhysical"};

        /// <summary>画素の角度（rad）。0 は影の縁・乱流が鋭い画素（1 画素 約 0.006°）、1 は大きな画素（1.15°。影の縁がなだらか、乱流は平均へ落ちて 0。放射の比較に使う）。</summary>
        internal static readonly float[] PixelAngles={1e-4f,0.02f};
        /// <summary>放射・背景の方向・背景の見える割合を比べる、b − b_c の下限（Rs）。b_c の近くは光線が指数的に敏感。</summary>
        internal const double SensitiveMargin=0.3;
        /// <summary>許容: 背景の見える割合（絶対）、背景を引く方向（差のベクトルの長さ）、放射（相対と、絶対の下限）。</summary>
        internal const double MaskTolerance=0.02;
        internal const double DirectionTolerance=3e-3;
        internal const double EmissionRelativeTolerance=0.04;
        internal const double EmissionAbsoluteTolerance=0.02;
        /// <summary>
        /// 放射の比較に足す「逆数半径 u の誤差の分」の、u の相対誤差の上限。GPU は表（RHalf）の補間の結果を半精度へ丸めて返すことがあり（実機 D3D12 で確認）、
        /// 補間前の表の丸め（最大 0.5 ulp）と合わせて u は最大 1 ulp = 相対 2^-10 ≒ 9.8e-4 ずれうる（補間の重み 8 bit の分は u の格子 1 マスの 1/256 で、これより 1 桁小さい）。
        /// 円盤の内縁・外縁の不透明度が立ち下がる所や、光子リング・二次像の縁では、u の 1e-3 のずれが放射の 1 割以上になる（r = 3.07 Rs で 100 倍の増幅。内縁の不透明度 0.14 の画素）ので、
        /// 画素ごとに「u が ±この値ずれたときの基準モデルの放射の変動」を許容に足す。なだらかな画素の許容は変わらず（4%）、HLSL の式の誤りを検出する力は保たれる。
        /// </summary>
        internal const double InverseRadiusRelativeError=1e-3;
        /// <summary>
        /// 物理の色の許容。色温度が 1,000 K 前後〜数千 K の円盤は、可視の割合が T の高い冪（dlnC/dlnT = c/T ≈ 10〜50）で変わるので、光線の交差半径（表の半精度の丸め 5e-4）の差が放射で数倍に増える
        /// （円盤の内縁・外縁の不透明度が変わる範囲は比べない: OnOpacityEdge）。許容は、画素の最も明るい成分に対する相対（成分ごとの相対ではない。G・B が 0 に切られる境の成分は相対誤差が大きいが、画素の色には効かない）で、
        /// WARP と 8 bit 補間（--hw8）の最大の 差/許容 0.35 以下に収まる値。符号・向き・単位の誤り（10 倍以上の差）は検出できる大きさ。
        /// </summary>
        internal const double PhysicalEmissionRelativeTolerance=0.05;
        internal const double PhysicalEmissionAbsoluteTolerance=1e-12;
        /// <summary>可視の帯（偽色）の放射の許容（最も明るい成分に対する相対）。</summary>
        internal const double BandEmissionRelativeTolerance=0.02;
        /// <summary>物理の色の表の引きの許容（最も明るい成分に対する相対）。半精度の丸め 0.4%・補間 0.3%・重みが 8 bit の GPU の分 0.15%、float の計算の誤差を見込む。</summary>
        internal const double PhysicalChromaTolerance=0.012;
        /// <summary>
        /// 描画の色の選択（AsteriaBhColor）が演出の色の設定で従来の表を引くことの許容（最も明るい成分に対する相対）。半精度の丸め（1,000 K の R = 6.6e-6 は非正規数の刻み 6e-8 で 0.45%）・
        /// 重みが 8 bit の GPU の分（1,000〜1,300 K は 1 区間で R が 5 割動くので 0.1%）を見込んだ値。従来の表の代わりに物理の表（標準の CIE 1931）を引く誤りは、1,000〜1,500 K で R が 2〜5%、
        /// G が数倍違うので、この許容で必ず検出される（絶対の下限を置かない。従来の色の表の引きの許容 1e-4 は、1,000〜1,300 K の R の値 7e-6〜5e-4 に対して大きすぎて、この差を吸収してしまう）。
        /// </summary>
        internal const double LegacySelectionTolerance=0.01;
        /// <summary>Lookups の入力の w: 従来の表を直接引く（0）、物理の表を直接引く（1）、描画と同じ AsteriaBhColor（global の印で選ぶ。2）。</summary>
        internal const float SelectedByGlobalFlag=2f;
        /// <summary>
        /// Lookups の入力の w = 3: 可視の帯（偽色）の画素値 AsteriaBhBandColor(B, T) を直接引く（y = 画素値の単位の全放射輝度 B、z = 局所の輝度温度 T_loc。x は使わない（5 Rs）。y は表の φ にも使われるが表の範囲に収められるので、他の比較に影響しない）。
        /// 物理の色の表（標準の CIE 1931）を引き、輝度で割るので、許容は物理の色の表の引きと同じ（最も明るい成分に対する相対）。
        /// </summary>
        internal const float BandColorFlag=3f;
        internal const double BandColorTolerance=0.02;

        private static AsteriaBlackHoleTables s_Tables;

        [OneTimeSetUp]
        public void BuildTables(){
            s_Tables=AsteriaBlackHoleTables.BuildAll();
        }

        // ── 条件（global の値を決める設定） ──

        /// <summary>global の値を決める設定。方向 n と上向き up は、非対称な向き（座標軸に揃えない）。</summary>
        internal sealed class Configuration{
            public string Name;
            public AsteriaBlackHoleSettings Settings;
            public float Time;
            public Vector3 Direction,Up;
            /// <summary>放射の許容（RelativeToBrightest なら画素の最も明るい成分に対する相対、そうでなければ成分ごとの相対）と、絶対の下限。</summary>
            public double EmissionRelative=EmissionRelativeTolerance,EmissionAbsolute=EmissionAbsoluteTolerance;
            public bool RelativeToBrightest;
            /// <summary>放射が「0 でない」とみなす値（比べた成分のうち、これを超える数を数え、MinimumNonZero 以下だと比較の意味がないとして失敗にする）。</summary>
            public double NonZeroThreshold=1e-3;
            public int MinimumNonZero=200;
        }

        internal static Configuration[] Configurations(){
            var n=new Vector3(0.3f,-0.5f,0.8f).normalized;
            AsteriaBlackHoleSky.ImageUp(n.x,n.y,n.z,0.0,0.0,1.0,out double ux,out double uy,out double uz);
            var up=new Vector3((float)ux,(float)uy,(float)uz);
            // 演出の色（PhysicalColor = false）。物理の色（既定）を足す前の 4 設定をそのまま使う（f は既定の 4.5e-7。画素値の倍率は仰角 6° で 2,063）
            AsteriaBlackHoleSettings Make(float elevation,float flare,bool reverse,float peak,float exposure){
                return new AsteriaBlackHoleSettings{PhysicalColor=false,ElevationDegrees=elevation,FlareStrength=flare,ReverseRotation=reverse,PeakTemperature=peak,Exposure=exposure};
            }
            // 物理の色（PhysicalColor = true、可視の帯なし）。最高温度は f と仰角から決まる
            AsteriaBlackHoleSettings MakePhysical(float elevation,float flare,bool reverse,float fraction,float exposure){
                return new AsteriaBlackHoleSettings{PhysicalColor=true,VisibleBand=false,ElevationDegrees=elevation,FlareStrength=flare,ReverseRotation=reverse,EddingtonFraction=fraction,Exposure=exposure};
            }
            // 可視の帯（偽色。PhysicalColor = true、VisibleBand = true。印 2）。最高温度は物理の T_peak、画素値の倍率は B の換算（Exposure は Exposure^(1/γ) として含む）
            AsteriaBlackHoleSettings MakeBand(float elevation,float flare,bool reverse,float fraction,float exposure){
                return new AsteriaBlackHoleSettings{PhysicalColor=true,VisibleBand=true,ElevationDegrees=elevation,FlareStrength=flare,ReverseRotation=reverse,EddingtonFraction=fraction,Exposure=exposure};
            }
            // 可視の帯の許容は最も明るい成分に対する相対 2%（物理の色の 5% より厳しい。色は輝度で正規化した黒体の色で、輝度は B^0.85 のなだらかな冪なので、半精度の表・補間の重み 8 bit の差は 1% 未満。WARP と 8 bit 補間の最大の 差/許容 は 0.1 以下）
            Configuration MakeBandConfiguration(string name,AsteriaBlackHoleSettings settings,float time){
                return new Configuration{Name=name,Settings=settings,Time=time,Direction=n,Up=up,EmissionRelative=BandEmissionRelativeTolerance,EmissionAbsolute=PhysicalEmissionAbsoluteTolerance,RelativeToBrightest=true,NonZeroThreshold=1e-3};
            }
            return new[]{
                // 既定の仰角 6°、右が近づく側、フレアなし
                new Configuration{Name="el+6 spin+1",Settings=Make(6f,0f,false,8000f,1f),Time=0f,Direction=n,Up=up},
                // 円盤面の反対側（仰角 −3°）、回転を逆、フレア 1、時間 137.5 秒、最高温度 6,500 K、露出 0.5
                new Configuration{Name="el-3 spin-1 flare",Settings=Make(-3f,1f,true,6500f,0.5f),Time=137.5f,Direction=n,Up=up},
                // 真横に近い（|仰角| < 1° は 1° の像）
                new Configuration{Name="el+0.3 edge-on",Settings=Make(0.3f,0f,false,8000f,1f),Time=0f,Direction=n,Up=up},
                // 最大の仰角 10°（円盤面内の方位の傾きの効きが最大）、フレア 1.5、時間 300 秒
                new Configuration{Name="el+10 flare",Settings=Make(10f,1.5f,false,8000f,1f),Time=300f,Direction=n,Up=up},
                // 物理の色: 暗い円盤（f = 1.5e-8。T_peak 700 K。可視の放射は小さい）。許容は絶対の下限を極小にし、画素の最も明るい成分に対する相対
                new Configuration{Name="phys f=1.5e-8 el+6",Settings=MakePhysical(6f,0.25f,false,1.5e-8f,1f),Time=0f,Direction=n,Up=up,EmissionRelative=PhysicalEmissionRelativeTolerance,EmissionAbsolute=PhysicalEmissionAbsoluteTolerance,RelativeToBrightest=true,NonZeroThreshold=1e-9,MinimumNonZero=30},
                // 通常運転（既定の f = 4.5e-7。T_peak 1,640 K の赤橙。近づく側は 540 まで）、フレアなし、時間 0
                new Configuration{Name="phys f=4.5e-7 el+6",Settings=MakePhysical(6f,0f,false,4.5e-7f,1f),Time=0f,Direction=n,Up=up,EmissionRelative=PhysicalEmissionRelativeTolerance,EmissionAbsolute=PhysicalEmissionAbsoluteTolerance,RelativeToBrightest=true,NonZeroThreshold=1e-3},
                // 円盤面の反対側（仰角 −3°）、回転を逆、フレア 1、時間 137.5 秒、f = 1.5e-6（T_peak 2,360 K）、露出 0.5
                new Configuration{Name="phys f=1.5e-6 el-3 spin-1 flare",Settings=MakePhysical(-3f,1f,true,1.5e-6f,0.5f),Time=137.5f,Direction=n,Up=up,EmissionRelative=PhysicalEmissionRelativeTolerance,EmissionAbsolute=PhysicalEmissionAbsoluteTolerance,RelativeToBrightest=true,NonZeroThreshold=1e-3},
                // 最大の仰角 10°、フレア 1.5、時間 300 秒、f = 5e-6（T_peak 2,810 K。上限 30,000 に当たる画素もある）
                new Configuration{Name="phys f=5e-6 el+10 flare",Settings=MakePhysical(10f,1.5f,false,5e-6f,1f),Time=300f,Direction=n,Up=up,EmissionRelative=PhysicalEmissionRelativeTolerance,EmissionAbsolute=PhysicalEmissionAbsoluteTolerance,RelativeToBrightest=true,NonZeroThreshold=1e-3},
                // 可視の帯（偽色）: 通常運転（f = 4.5e-7、仰角 6°）。円盤の外縁まで赤橙の帯で、全画素の放射が 0.01 前後以上
                MakeBandConfiguration("band f=4.5e-7 el+6 flare",MakeBand(6f,0.25f,false,4.5e-7f,1f),0f),
                // 円盤面の反対側（仰角 −3°）、回転を逆、フレア 1、時間 137.5 秒、減給餌（f = 1.5e-7）、露出 0.5（scale に Exposure^(1/γ)）
                MakeBandConfiguration("band f=1.5e-7 el-3 spin-1 flare exp0.5",MakeBand(-3f,1f,true,1.5e-7f,0.5f),137.5f),
                // 最大の仰角 10°、フレア 1.5、時間 300 秒、増給餌（f = 9e-7）。色温度の上限（6,000 K）に当たる画素がある
                MakeBandConfiguration("band f=9e-7 el+10 flare",MakeBand(10f,1.5f,false,9e-7f,1f),300f),
                // 真横に近い（|仰角| < 1° は 1° の像）、フレアなし、f = 5e-6（色温度の上限に広く当たる）
                MakeBandConfiguration("band f=5e-6 el+0.3 edge-on",MakeBand(0.3f,0f,false,5e-6f,1f),0f),
            };
        }

        // ── 表の引き ──

        /// <summary>Lookups の入力 (b, φ, 色温度 K, 0)。表の格子点（texel の中心）、格子点の間、表の端・範囲外。</summary>
        internal static Vector4[] LookupInputs(){
            var inputs=new List<Vector4>();
            // 格子点: 補間の重みが 0 か 1 で、半精度の丸めだけが差になる
            for(int c=0;c<AsteriaBlackHoleLens.ImpactCount;c+=13){
                for(int r=0;r<AsteriaBlackHoleLens.PhiCount;r+=17){
                    inputs.Add(new Vector4((float)AsteriaBlackHoleLens.ImpactAt(c),(float)(r*AsteriaBlackHoleLens.PhiMax/(AsteriaBlackHoleLens.PhiCount-1)),5000f,0f));
                }
            }
            // 格子点の間（線形補間の重み）。b は円盤の範囲、φ は 3π まで
            var random=new System.Random(20261006);
            for(int i=0;i<600;i++){
                double b=AsteriaBlackHoleLens.CriticalImpactParameter+0.004*Math.Exp(random.NextDouble()*Math.Log((AsteriaBlackHoleLens.ImpactMax-AsteriaBlackHoleLens.CriticalImpactParameter)/0.004));
                inputs.Add(new Vector4((float)b,(float)(random.NextDouble()*AsteriaBlackHoleLens.PhiMax),(float)(1000.0*Math.Pow(40.0,random.NextDouble())),0f));
            }
            // 影の内側の b（呑まれる光線）、表の端、色温度の範囲外（1,000〜40,000 K に収める）
            inputs.Add(new Vector4(0.01f,0f,800f,0f));
            inputs.Add(new Vector4(1.0f,1.0f,1000f,0f));
            inputs.Add(new Vector4(2.5f,3.0f,40000f,0f));
            inputs.Add(new Vector4(25.0f,(float)AsteriaBlackHoleLens.PhiMax,50000f,0f));
            inputs.Add(new Vector4(59.0f,2.0f,5013f,0f));
            inputs.Add(new Vector4(70.0f,2.0f,5013f,0f));
            // 物理の色の表（w = 1）: 100〜60,000 K（表は 300〜40,000 K。範囲の外は端に収める）を対数で等分した点と、端・0・格子点の中間
            for(int i=0;i<400;i++){
                inputs.Add(new Vector4(5.0f,1.0f,(float)(100.0*Math.Pow(600.0,i/399.0)),1f));
            }
            foreach(float temperature in new[]{0f,1f,299.9f,300f,300.1f,1000f,5013f,39999f,40000f,40001f}){
                inputs.Add(new Vector4(5.0f,1.0f,temperature,1f));
            }
            // 可視の帯（偽色）の画素値 AsteriaBhBandColor（w = 3。y = B、z = T_loc）: B は 1e-3〜1e5 を対数で等分（T = 1,500 K）、T は 100〜30,000 K を対数で等分（B = 500）。
            // 表示の色温度の下限（900 K）・上限（6,000 K）をまたぐ。B = 0・負・T の端（0、1e5 K）も含む
            for(int i=0;i<200;i++){
                inputs.Add(new Vector4(5.0f,(float)(1e-3*Math.Pow(1e8,i/199.0)),1500f,BandColorFlag));
            }
            for(int i=0;i<300;i++){
                inputs.Add(new Vector4(5.0f,500f,(float)(100.0*Math.Pow(300.0,i/299.0)),BandColorFlag));
            }
            foreach(Vector4 extreme in new[]{new Vector4(5f,0f,1500f,BandColorFlag),new Vector4(5f,-5f,1500f,BandColorFlag),new Vector4(5f,1000f,0f,BandColorFlag),new Vector4(5f,1000f,1e5f,BandColorFlag),new Vector4(5f,40f,500f,BandColorFlag)}){
                inputs.Add(extreme);
            }
            // 描画の色の選択（AsteriaBhColor。w = 2）: 試験は演出の色の設定の global（物理の色の印 0）で呼ぶので、従来の表を引く。
            // 1,000〜1,300 K（物理の表との差が最も大きい帯。5 K 刻み 61 点）と、1,300〜40,000 K を対数で等分した 40 点。範囲の外（800 K・50,000 K）も含む
            for(int i=0;i<=60;i++){
                inputs.Add(new Vector4(5.0f,1.0f,1000f+5f*i,SelectedByGlobalFlag));
            }
            for(int i=0;i<40;i++){
                inputs.Add(new Vector4(5.0f,1.0f,(float)(1300.0*Math.Pow(40000.0/1300.0,i/39.0)),SelectedByGlobalFlag));
            }
            foreach(float temperature in new[]{800f,50000f}){
                inputs.Add(new Vector4(5.0f,1.0f,temperature,SelectedByGlobalFlag));
            }
            return inputs.ToArray();
        }

        /// <summary>
        /// Lookups の結果（2 つずつ）を CPU の表と比べます。u(b, φ) は表の双線形補間（半精度の丸めと、補間の重みの精度の分だけ許す）、
        /// b の軸の座標は式、全偏向角と色は表の線形補間です。失敗は最初の数件を添えて例外にし、成功なら最大の差の要約を返します。
        /// </summary>
        internal static string CheckLookups(Vector4[] inputs,Vector4[] results,AsteriaBlackHoleTables tables){
            Assert.That(results.Length,Is.EqualTo(inputs.Length*2));
            // Lookups は設定 0 の global で実行する。w = 2（AsteriaBhColor）の期待値は従来の表なので、設定 0 は演出の色（物理の色の印 0）でなければならない
            Assert.That(Configurations()[0].Settings.PhysicalColor,Is.False,"設定 0 は演出の色");
            var uTally=new Tally("u(b,φ)");
            var axisTally=new Tally("b の軸");
            var deflectionTally=new Tally("全偏向角");
            var chromaTally=new Tally("色の表");
            var physicalTally=new Tally("物理の色の表");
            var selectionTally=new Tally("描画の色の選択（演出の色なら従来の表）");
            var bandTally=new Tally("可視の帯の画素値");
            for(int i=0;i<inputs.Length;i++){
                double b=inputs[i].x,phi=inputs[i].y,temperature=inputs[i].z;
                string label="b="+b.ToString("0.#####",CultureInfo.InvariantCulture)+" φ="+phi.ToString("0.###",CultureInfo.InvariantCulture)+" T="+temperature.ToString("0",CultureInfo.InvariantCulture);
                double tb=AsteriaBlackHoleLens.ImpactToCoordinate(b);
                axisTally.Add(label,results[i*2].y,tb,2e-5);
                double u=AsteriaBlackHoleReference.SampleInverseRadius(tables.InverseRadius,results[i*2].y,phi);
                // 軸の座標は GPU の値を使い、表の引きだけを比べる。補間の重みが 8 bit の GPU を見込み、近傍 4 点の幅の 1/128 を足す
                uTally.Add(label,results[i*2].x,u,1e-3*Math.Abs(u)+2e-4+CellRange(tables.InverseRadius,results[i*2].y,phi)/128.0);
                double deflection=AsteriaBlackHoleReference.SampleDeflection(tables.Deflection,b);
                deflectionTally.Add(label,results[i*2].z,deflection,1e-3*Math.Abs(deflection)+2e-4+1e-3);
                Vector4 chroma=results[i*2+1];
                if(inputs[i].w>BandColorFlag-0.5f){
                    // 可視の帯の画素値（y = B、z = T_loc）。基準モデルの BandColor と、最も明るい成分に対する相対で比べる
                    AsteriaBlackHoleReference.BandColor(tables.ChromaPhysical,inputs[i].y,inputs[i].z,out double br,out double bg,out double bb);
                    double bandTolerance=BandColorTolerance*Math.Max(br,Math.Max(bg,bb))+1e-12;
                    string bandLabel="B="+inputs[i].y.ToString("0.###",CultureInfo.InvariantCulture)+" T="+temperature.ToString("0",CultureInfo.InvariantCulture);
                    bandTally.Add(bandLabel+" R",chroma.x,br,bandTolerance);
                    bandTally.Add(bandLabel+" G",chroma.y,bg,bandTolerance);
                    bandTally.Add(bandLabel+" B",chroma.z,bb,bandTolerance);
                    continue;
                }
                if(inputs[i].w>SelectedByGlobalFlag-0.5f){
                    // AsteriaBhColor は global の印（試験の設定 0 は演出の色で 0）で表を選ぶ。従来の表の値と、最も明るい成分に対する相対で比べる（絶対の下限なし）
                    AsteriaBlackHoleReference.SampleChroma(tables.Chroma,temperature,out double sr,out double sg,out double sb);
                    double selectionTolerance=LegacySelectionTolerance*Math.Max(sr,Math.Max(sg,sb))+1e-12;
                    selectionTally.Add(label+" R",chroma.x,sr,selectionTolerance);
                    selectionTally.Add(label+" G",chroma.y,sg,selectionTolerance);
                    selectionTally.Add(label+" B",chroma.z,sb,selectionTolerance);
                    continue;
                }
                if(inputs[i].w>0.5f){
                    // 物理の色の表。許容は最も明るい成分に対する相対（G・B が 0 に切られる境の成分は相対誤差が大きいが、色には効かない）
                    AsteriaBlackHoleReference.SampleChromaPhysical(tables.ChromaPhysical,temperature,out double pr,out double pg,out double pb);
                    double tolerance=PhysicalChromaTolerance*Math.Max(pr,Math.Max(pg,pb))+1e-40;
                    physicalTally.Add(label+" R",chroma.x,pr,tolerance);
                    physicalTally.Add(label+" G",chroma.y,pg,tolerance);
                    physicalTally.Add(label+" B",chroma.z,pb,tolerance);
                    continue;
                }
                AsteriaBlackHoleReference.SampleChroma(tables.Chroma,temperature,out double cr,out double cg,out double cb);
                chromaTally.Add(label+" R",chroma.x,cr,2e-3*Math.Abs(cr)+1e-4+ChromaRange(tables.Chroma,temperature,0)/128.0);
                chromaTally.Add(label+" G",chroma.y,cg,2e-3*Math.Abs(cg)+1e-4+ChromaRange(tables.Chroma,temperature,1)/128.0);
                chromaTally.Add(label+" B",chroma.z,cb,2e-3*Math.Abs(cb)+1e-4+ChromaRange(tables.Chroma,temperature,2)/128.0);
            }
            Assert.That(physicalTally.Count,Is.GreaterThan(1000),"物理の色の表を比べた点が少なすぎます。");
            Assert.That(selectionTally.Count,Is.GreaterThan(300),"描画の色の選択を比べた点が少なすぎます。");
            Assert.That(bandTally.Count,Is.GreaterThan(1500),"可視の帯の画素値を比べた点が少なすぎます。");
            return Tally.Finish(uTally,axisTally,deflectionTally,chromaTally,physicalTally,selectionTally,bandTally);
        }

        /// <summary>色の表の、色温度を囲む 2 点の差（絶対値）。</summary>
        private static double ChromaRange(float[] table,double temperature,int channel){
            double lnMin=Math.Log(AsteriaBlackHoleColor.TemperatureMin),lnMax=Math.Log(AsteriaBlackHoleColor.TemperatureMax);
            double x=Math.Clamp((Math.Log(Math.Clamp(temperature,AsteriaBlackHoleColor.TemperatureMin,AsteriaBlackHoleColor.TemperatureMax))-lnMin)/(lnMax-lnMin),0.0,1.0)*(AsteriaBlackHoleColor.Count-1);
            int i0=Math.Min((int)Math.Floor(x),AsteriaBlackHoleColor.Count-2);
            return Math.Abs(table[(i0+1)*3+channel]-table[i0*3+channel]);
        }

        /// <summary>逆数半径の表の、(tb, φ) を囲む 4 点の最大と最小の差。</summary>
        private static double CellRange(float[] table,double tb,double phi){
            int nx=AsteriaBlackHoleLens.ImpactCount,ny=AsteriaBlackHoleLens.PhiCount;
            double x=Math.Clamp(tb,0.0,1.0)*(nx-1);
            double y=Math.Clamp(phi/AsteriaBlackHoleLens.PhiMax,0.0,1.0)*(ny-1);
            int x0=Math.Min((int)Math.Floor(x),nx-2),y0=Math.Min((int)Math.Floor(y),ny-2);
            float a=table[y0*nx+x0],b=table[y0*nx+x0+1],c=table[(y0+1)*nx+x0],d=table[(y0+1)*nx+x0+1];
            return Math.Max(Math.Max(a,b),Math.Max(c,d))-Math.Min(Math.Min(a,b),Math.Min(c,d));
        }

        // ── 空の 1 方向 ──

        /// <summary>空の比較点。psi・alpha は rad（float に丸めた値）。edge は影の縁の近く（背景の見える割合だけを、鋭い画素で比べる）。</summary>
        internal struct SkyPoint{
            public double Psi,Alpha;
            public bool Edge;
        }

        internal static List<SkyPoint> SkyPoints(){
            // ψ は r_o = 113.43 のときの点と同じ衝突径数 b になる角（影の角半径は 1.89°、円盤の表の範囲 b &lt; 25 は ψ &lt; 18.49°）と、背景のずらしだけの点（19.5°〜46°。45° でずらしが 0）
            double[] psiDegrees={0.43,1.3,1.74,1.95,2.1,2.46,2.75,3.18,3.76,4.34,5.21,5.79,6.8,7.96,9.13,10.15,11.6,13.07,14.54,16.01,17.49,18.38,19.5,22.0,25.0,30.0,36.0,42.0,44.0,46.0};
            double[] alphaDegrees={0,30,60,90,120,150,180,-30,-60,-90,-120,-150};
            var points=new List<SkyPoint>();
            foreach(double psi in psiDegrees){
                foreach(double alpha in alphaDegrees){
                    points.Add(new SkyPoint{Psi=(float)(psi*Math.PI/180.0),Alpha=(float)(alpha*Math.PI/180.0)});
                }
            }
            // 円盤の近くの細かい格子（物理の色の円盤は、色温度が g で数割動くだけで放射が桁で変わるので、円盤の中の点を増やす）。ψ 2.17°〜14.54°（24 点）× α 15° 刻み（24 点）
            double[] discPsiDegrees={2.17,2.31,2.46,2.6,2.75,2.89,3.04,3.18,3.33,3.47,3.76,4.05,4.34,4.77,5.21,5.79,6.51,7.24,7.96,8.69,10.15,11.6,13.07,14.54};
            foreach(double psi in discPsiDegrees){
                for(int k=0;k<24;k++){
                    points.Add(new SkyPoint{Psi=(float)(psi*Math.PI/180.0),Alpha=(float)((-180.0+15.0*k)*Math.PI/180.0)});
                }
            }
            // 影の縁（b = b_c の前後）。側面（α = ±90°）で、手前の円盤に隠れない
            foreach(double offset in new[]{-0.02,-0.0057,0.0,0.0057,0.02}){
                double psi=AsteriaBlackHoleLens.AngleFromImpact(AsteriaBlackHoleLens.CriticalImpactParameter+offset,AsteriaBlackHoleLens.ObserverDistance);
                points.Add(new SkyPoint{Psi=(float)psi,Alpha=(float)(Math.PI/2.0),Edge=true});
                points.Add(new SkyPoint{Psi=(float)psi,Alpha=(float)(-Math.PI/2.0),Edge=true});
            }
            return points;
        }

        /// <summary>Sky の入力 (ψ, α, 画素の角度, 0)。画素の角度ごとに全点を並べる（PixelAngles の順）。</summary>
        internal static Vector4[] SkyInputs(List<SkyPoint> points){
            var inputs=new Vector4[points.Count*PixelAngles.Length];
            for(int s=0;s<PixelAngles.Length;s++){
                for(int i=0;i<points.Count;i++){
                    inputs[s*points.Count+i]=new Vector4((float)points[i].Psi,(float)points[i].Alpha,PixelAngles[s],0f);
                }
            }
            return inputs;
        }

        /// <summary>global の値（9 本。VectorNames の順）。FrameVectors と TableVectors が返す値で、Apply・Upload が書く値と同じ。</summary>
        internal static Vector4[] GlobalVectors(Configuration configuration){
            AsteriaBlackHoleSky.FrameVectors(configuration.Settings,configuration.Direction,configuration.Up,configuration.Time,out Vector4 h0,out Vector4 h1,out Vector4 h2,out Vector4 h3);
            AsteriaBlackHoleSky.TableVectors(out Vector4 lens,out Vector4 lens2,out Vector4 deflection,out Vector4 chroma,out Vector4 chromaPhysical);
            return new[]{h0,h1,h2,h3,lens,lens2,deflection,chroma,chromaPhysical};
        }

        private static AsteriaBlackHoleReference.SkyConditions Conditions(Configuration configuration,Vector4[] globals,AsteriaBlackHoleTables tables){
            return new AsteriaBlackHoleReference.SkyConditions{
                ElevationRadians=Mathf.Clamp(configuration.Settings.ElevationDegrees,-AsteriaBlackHoleSettings.MaximumElevationDegrees,AsteriaBlackHoleSettings.MaximumElevationDegrees)*Math.PI/180.0,
                Spin=configuration.Settings.ReverseRotation?-1.0:1.0,
                TimeSeconds=configuration.Time,
                Flare=configuration.Settings.FlareStrength,
                Scale=globals[2].z,
                PeakTemperature=globals[2].w,
                Pattern=true,
                PhysicalColor=globals[3].w>0.5f,
                VisibleBand=globals[3].w>1.5f,
                InverseRadius=tables.InverseRadius,Deflection=tables.Deflection,Chroma=tables.Chroma,ChromaPhysical=tables.ChromaPhysical,
            };
        }

        /// <summary>
        /// Sky の結果（2 つずつ。SkyInputs の順）を基準モデルと比べます。背景の見える割合（影の縁・影の内側・円盤の裏）、背景を引く方向（重力レンズ）、円盤とコロナの放射。
        /// 失敗は最初の数件を添えて例外にし、成功なら最大の差の要約を返します。
        /// </summary>
        internal static string CheckSky(Configuration configuration,Vector4[] globals,List<SkyPoint> points,Vector4[] results,AsteriaBlackHoleTables tables){
            Assert.That(results.Length,Is.EqualTo(points.Count*PixelAngles.Length*2));
            AsteriaBlackHoleReference.SkyConditions conditions=Conditions(configuration,globals,tables);
            // 基準モデルの背景を引く方向は基底（right、up、n）の成分。GPU が返す方向（空の座標）と比べるために、同じ基底で空の座標へ戻す
            Vector3 n=configuration.Direction,up=configuration.Up;
            Vector3 right=Vector3.Cross(up,n);
            var maskTally=new Tally(configuration.Name+" 背景の見える割合");
            var directionTally=new Tally(configuration.Name+" 背景を引く方向");
            var emissionTally=new Tally(configuration.Name+" 放射"){NonZeroThreshold=configuration.NonZeroThreshold};
            // 交差 k（1〜3 回目）ごとに、u を ±InverseRadiusRelativeError ずらした表の条件（放射の感度を求める）
            AsteriaBlackHoleReference.SkyConditions[][] shifted=ShiftedConditions(conditions);
            int compared=0;
            for(int s=0;s<PixelAngles.Length;s++){
                for(int i=0;i<points.Count;i++){
                    SkyPoint point=points[i];
                    int index=(s*points.Count+i)*2;
                    Vector4 gpu0=results[index],gpu1=results[index+1];
                    AsteriaBlackHoleReference.SkyResult expected=AsteriaBlackHoleReference.Sky(point.Psi,point.Alpha,PixelAngles[s],conditions);
                    double b=AsteriaBlackHoleLens.ImpactFromAngle(point.Psi,AsteriaBlackHoleLens.ObserverDistance);
                    double margin=b-AsteriaBlackHoleLens.CriticalImpactParameter;
                    string label=FormattableString.Invariant($"ψ={point.Psi*180.0/Math.PI:0.###}° α={point.Alpha*180.0/Math.PI:0.#}° 画素={PixelAngles[s]}");
                    bool sensitive=margin<SensitiveMargin;
                    // 影の縁の縁取り（鋭い画素で b_c の前後）と、影の十分内側（背景は完全に隠れる）
                    bool maskPoint=!sensitive||(s==0&&(point.Edge||margin<-0.05));
                    if(maskPoint){maskTally.Add(label,gpu0.w,expected.Mask,MaskTolerance);}
                    if(sensitive||point.Edge){continue;}
                    compared++;
                    var gpuDirection=new Vector3(gpu1.x,gpu1.y,gpu1.z);
                    var expectedDirection=right*(float)expected.Right+up*(float)expected.Up+n*(float)expected.Forward;
                    directionTally.Add(label,(gpuDirection-expectedDirection).magnitude,0.0,DirectionTolerance);
                    // 物理の色の放射は、円盤の内縁・外縁の不透明度の立ち下がり（r = 3〜3.3 と 19.5〜21 Rs）の近くでは、交差半径の 0.02% の差（半精度の表の丸め）が放射の数十% の差になるので比べない
                    bool onOpacityEdge=configuration.RelativeToBrightest&&OnOpacityEdge(b,point.Alpha,conditions);
                    if(expected.TurbulenceWeight==0.0&&!onOpacityEdge){
                        double brightest=Math.Max(expected.Red,Math.Max(expected.Green,expected.Blue));
                        double toleranceRed=configuration.EmissionRelative*Math.Abs(expected.Red)+configuration.EmissionAbsolute;
                        double toleranceGreen=configuration.EmissionRelative*Math.Abs(expected.Green)+configuration.EmissionAbsolute;
                        double toleranceBlue=configuration.EmissionRelative*Math.Abs(expected.Blue)+configuration.EmissionAbsolute;
                        if(configuration.RelativeToBrightest){toleranceRed=toleranceGreen=toleranceBlue=configuration.EmissionRelative*brightest+configuration.EmissionAbsolute;}
                        // u の誤差（半精度の丸め・補間）による基準モデルの放射の変動を、成分ごとに許容へ足す（急勾配の画素だけ許容が広がる）
                        EmissionSensitivity(point,PixelAngles[s],expected,shifted,out double sensitivityRed,out double sensitivityGreen,out double sensitivityBlue);
                        double baseTolerance=Math.Max(toleranceRed,Math.Max(toleranceGreen,toleranceBlue));
                        if(Math.Max(sensitivityRed,Math.Max(sensitivityGreen,sensitivityBlue))>baseTolerance){emissionTally.Widened++;}
                        toleranceRed+=sensitivityRed;toleranceGreen+=sensitivityGreen;toleranceBlue+=sensitivityBlue;
                        emissionTally.Add(label+" R",gpu0.x,expected.Red,toleranceRed);
                        emissionTally.Add(label+" G",gpu0.y,expected.Green,toleranceGreen);
                        emissionTally.Add(label+" B",gpu0.z,expected.Blue,toleranceBlue);
                    }
                }
            }
            Assert.That(compared,Is.GreaterThan(500),"比べた点が少なすぎると、一致の確認になりません。");
            Assert.That(emissionTally.Count,Is.GreaterThan(500),"放射を比べた点が少なすぎます。");
            Assert.That(emissionTally.NonZero,Is.GreaterThan(configuration.MinimumNonZero),"放射が 0 でない点が少ないと、円盤の一致の確認になりません。");
            // 許容を広げた画素が全体の 1/10 を超えると、広げた許容が比較の意味を失う（感度で許容を広げるのは円盤の縁の急勾配の画素だけ）
            Assert.That(emissionTally.Widened,Is.LessThan(emissionTally.Count/30),"u の誤差の分で許容が基本の許容を超えた画素が多すぎます（"+emissionTally.Widened+" 画素 / "+emissionTally.Count/3+" 画素）。");
            return Tally.Finish(maskTally,directionTally,emissionTally);
        }

        /// <summary>conditions の逆数半径の表のうち、交差 k（面内角 φ が (k−1)π〜kπ の行。境は少し重ねる）だけを相対 ±InverseRadiusRelativeError 動かした条件。[k][0] が −、[k][1] が +。</summary>
        private static AsteriaBlackHoleReference.SkyConditions[][] ShiftedConditions(AsteriaBlackHoleReference.SkyConditions conditions){
            int nx=AsteriaBlackHoleLens.ImpactCount,ny=AsteriaBlackHoleLens.PhiCount;
            const double overlap=0.05;
            var result=new AsteriaBlackHoleReference.SkyConditions[3][];
            for(int k=0;k<3;k++){
                result[k]=new AsteriaBlackHoleReference.SkyConditions[2];
                for(int sign=0;sign<2;sign++){
                    float factor=(float)(1.0+(sign==0?-1.0:1.0)*InverseRadiusRelativeError);
                    var table=(float[])conditions.InverseRadius.Clone();
                    for(int row=0;row<ny;row++){
                        double phi=row*AsteriaBlackHoleLens.PhiMax/(ny-1);
                        if(phi<k*Math.PI-overlap||phi>(k+1)*Math.PI+overlap){continue;}
                        for(int column=0;column<nx;column++){table[row*nx+column]*=factor;}
                    }
                    result[k][sign]=new AsteriaBlackHoleReference.SkyConditions{
                        ElevationRadians=conditions.ElevationRadians,Spin=conditions.Spin,TimeSeconds=conditions.TimeSeconds,Flare=conditions.Flare,Scale=conditions.Scale,
                        PeakTemperature=conditions.PeakTemperature,Pattern=conditions.Pattern,PhysicalColor=conditions.PhysicalColor,VisibleBand=conditions.VisibleBand,
                        InverseRadius=table,Deflection=null,Chroma=conditions.Chroma,ChromaPhysical=conditions.ChromaPhysical,
                    };
                }
            }
            return result;
        }

        /// <summary>交差 k の u を ±InverseRadiusRelativeError ずらしたときの放射の変動（成分ごと。k の変動の最大を、k について足す）。</summary>
        private static void EmissionSensitivity(SkyPoint point,double pixelAngle,AsteriaBlackHoleReference.SkyResult expected,AsteriaBlackHoleReference.SkyConditions[][] shifted,out double red,out double green,out double blue){
            red=green=blue=0.0;
            for(int k=0;k<3;k++){
                double kRed=0.0,kGreen=0.0,kBlue=0.0;
                for(int sign=0;sign<2;sign++){
                    AsteriaBlackHoleReference.SkyResult moved=AsteriaBlackHoleReference.Sky(point.Psi,point.Alpha,pixelAngle,shifted[k][sign]);
                    kRed=Math.Max(kRed,Math.Abs(moved.Red-expected.Red));
                    kGreen=Math.Max(kGreen,Math.Abs(moved.Green-expected.Green));
                    kBlue=Math.Max(kBlue,Math.Abs(moved.Blue-expected.Blue));
                }
                red+=kRed;green+=kGreen;blue+=kBlue;
            }
        }

        /// <summary>画素の光線が円盤面を横切る半径のどれかが、円盤の内縁・外縁の不透明度が変わる範囲（r = 3〜3.3、19.5〜21 Rs。余裕を見て 2.9〜3.4、19.3〜21.3）にあるか。</summary>
        private static bool OnOpacityEdge(double b,double alpha,AsteriaBlackHoleReference.SkyConditions conditions){
            var radii=new double[3];
            var phis=new double[3];
            AsteriaBlackHoleReference.CrossingRadii(b,alpha,conditions.ElevationRadians,conditions.InverseRadius,radii,phis);
            foreach(double r in radii){
                if((r>2.9&&r<3.4)||(r>19.3&&r<21.3)){return true;}
            }
            return false;
        }

        // ── GPU の試験（Unity が必要） ──

        private static ComputeShader LoadContract(){
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null){Assert.Ignore("グラフィックス装置がない（-nographics）ので、GPU の試験は行わない。");}
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("コンピュートを使えない環境。");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ContractPath);
            Assert.That(shader,Is.Not.Null,ContractPath+" を読めません。");
            return shader;
        }

        /// <summary>global の値とテクスチャ（AsteriaBlackHoleSky が書いたもの）を compute へ写します。</summary>
        private static void Bind(ComputeShader shader,int kernel){
            foreach(string name in VectorNames){shader.SetVector(name,Shader.GetGlobalVector(name));}
            foreach(string name in TextureNames){
                Texture texture=Shader.GetGlobalTexture(name);
                Assert.That(texture,Is.Not.Null,name+" が global に無い。");
                shader.SetTexture(kernel,name,texture);
            }
        }

        /// <summary>契約用の compute を 1 回実行し、結果を同期して読み戻します（EditMode の非同期の読み戻しは、Editor がフレームを進めないと完了しません）。</summary>
        private static Vector4[] Dispatch(ComputeShader shader,string kernelName,Vector4[] inputs){
            int kernel=shader.FindKernel(kernelName);
            using(var input=new ComputeBuffer(inputs.Length,16))
            using(var output=new ComputeBuffer(inputs.Length*2,16)){
                input.SetData(inputs);
                Bind(shader,kernel);
                shader.SetBuffer(kernel,"_Inputs",input);
                shader.SetBuffer(kernel,"_Results",output);
                shader.SetInt("_Count",inputs.Length);
                shader.Dispatch(kernel,(inputs.Length+63)/64,1,1);
                var result=new Vector4[inputs.Length*2];
                output.GetData(result);
                return result;
            }
        }

        /// <summary>表をテクスチャへ上げた AsteriaBlackHoleSky。使えない環境なら試験を無視します。</summary>
        private static AsteriaBlackHoleSky UploadedSky(){
            var sky=new AsteriaBlackHoleSky();
            sky.Advance(double.PositiveInfinity);
            if(sky.IsUnsupported){sky.Release();Assert.Ignore("RHalf・RGBAHalf を使えない環境。");}
            Assert.That(sky.IsReady,Is.True);
            return sky;
        }

        [Test]
        public void ShaderTableLookupsMatchTheCpuTables(){
            ComputeShader shader=LoadContract();
            AsteriaBlackHoleSky sky=UploadedSky();
            try{
                Configuration configuration=Configurations()[0];
                sky.Apply(configuration.Settings,configuration.Direction,configuration.Up,configuration.Time);
                Vector4[] inputs=LookupInputs();
                string summary=CheckLookups(inputs,Dispatch(shader,"Lookups",inputs),s_Tables);
                TestContext.WriteLine(summary);
            }finally{
                sky.Release();
            }
        }

        [Test]
        public void ShaderSkyMatchesTheReferenceModel(){
            ComputeShader shader=LoadContract();
            AsteriaBlackHoleSky sky=UploadedSky();
            try{
                List<SkyPoint> points=SkyPoints();
                Vector4[] inputs=SkyInputs(points);
                foreach(Configuration configuration in Configurations()){
                    sky.Apply(configuration.Settings,configuration.Direction,configuration.Up,configuration.Time);
                    Vector4[] globals=GlobalVectors(configuration);
                    // Apply が書いた global は FrameVectors・TableVectors の値そのもの（compute へ写す値と基準モデルの条件が同じであること）
                    for(int v=0;v<VectorNames.Length;v++){
                        Vector4 written=Shader.GetGlobalVector(VectorNames[v]);
                        Assert.That(written.x,Is.EqualTo(globals[v].x).Within(1e-6f),VectorNames[v]+".x");
                        Assert.That(written.y,Is.EqualTo(globals[v].y).Within(1e-6f),VectorNames[v]+".y");
                        Assert.That(written.z,Is.EqualTo(globals[v].z).Within(1e-6f),VectorNames[v]+".z");
                        Assert.That(written.w,Is.EqualTo(globals[v].w).Within(1e-6f),VectorNames[v]+".w");
                    }
                    string summary=CheckSky(configuration,globals,points,Dispatch(shader,"Sky",inputs),s_Tables);
                    TestContext.WriteLine(summary);
                }
            }finally{
                sky.Release();
            }
        }

        // ── 比較の集計 ──

        /// <summary>比較の集計。許容を超えた比較を覚え、最大の（差 / 許容）を要約にします。</summary>
        internal sealed class Tally{
            private readonly string name;
            private readonly List<string> failures=new List<string>();
            private double worstRatio=-1.0;
            private string worstLabel="";
            public int Count,NonZero;
            /// <summary>u の誤差の分の感度が、基本の許容を超えた比較の数（許容を広げた点）。</summary>
            public int Widened;
            /// <summary>期待値の大きさがこれを超える比較を NonZero に数える。</summary>
            public double NonZeroThreshold=1e-3;

            public Tally(string name){this.name=name;}

            public void Add(string label,double actual,double expected,double tolerance){
                this.Count++;
                if(Math.Abs(expected)>this.NonZeroThreshold){this.NonZero++;}
                double ratio=Math.Abs(actual-expected)/tolerance;
                if(double.IsNaN(actual)||double.IsNaN(ratio)){ratio=double.PositiveInfinity;}
                if(ratio>this.worstRatio){this.worstRatio=ratio;this.worstLabel=label+FormattableString.Invariant($" GPU={actual:0.#####} 基準={expected:0.#####} 許容={tolerance:0.#####}");}
                if(ratio>1.0){this.failures.Add(label+FormattableString.Invariant($": GPU={actual:0.#####} 基準={expected:0.#####} 許容={tolerance:0.#####}"));}
            }

            public string Summary(){
                return FormattableString.Invariant($"{this.name}: {this.Count} 件、最大の 差/許容 = {this.worstRatio:0.###}（{this.worstLabel}）、許容超え {this.failures.Count} 件、感度で許容を広げた点 {this.Widened} 件");
            }

            /// <summary>どれかに許容超えがあれば、最初の数件を添えて失敗にします。なければ全体の要約を返します。</summary>
            public static string Finish(params Tally[] tallies){
                var summary=new StringBuilder();
                var failureText=new StringBuilder();
                foreach(Tally tally in tallies){
                    summary.AppendLine(tally.Summary());
                    if(tally.failures.Count>0){
                        failureText.AppendLine(tally.name+": 許容を超えたのは "+tally.failures.Count+" / "+tally.Count+" 件。最初の 8 件:");
                        for(int i=0;i<Math.Min(8,tally.failures.Count);i++){failureText.AppendLine("  "+tally.failures[i]);}
                    }
                }
                Assert.That(failureText.ToString(),Is.Empty,"GPU の HLSL が基準モデルと合いません。\n"+failureText+"\n"+summary);
                return summary.ToString();
            }
        }
    }
}
