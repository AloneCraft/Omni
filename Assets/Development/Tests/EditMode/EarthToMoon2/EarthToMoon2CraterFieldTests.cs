using System;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// 月面の生成クレーター(E3)の場の契約を検証します。地形メッシュの凹み(CPU、EarthToMoon2CraterField)と陰影(GPU、E2LunarCraters.hlsl)が
    /// 同じクレーターを表すこと、実データで分かる大きさと造成面には生成クレーターを出さないこと、メッシュ間隔で帯域制限することです。
    /// </summary>
    public sealed class EarthToMoon2CraterFieldTests{
        internal const string ContractPath="Assets/Development/Tests/EditMode/EarthToMoon2/EarthToMoon2CraterFieldContract.compute";

        [Test]
        public void InCell(){
            {
                //平衡分布の段(直径4〜8m)は、1km四方に約3700個(10^-1.1*0.75/16)
                int count=0,cells=0;
                for(int j=0;j<250;j++){
                    for(int i=0;i<250;i++){
                        cells++;
                        if(EarthToMoon2CraterField.InCell(i+100,j+100,3,16,4,out var crater)){
                            count++;
                            Assert.That(crater.Radius*2,Is.InRange(4.0,8.0));
                            Assert.That(crater.Depth,Is.InRange(crater.Radius*2*0.04,crater.Radius*2*0.2));
                        }
                    }
                }
                double perSquareKilometer=count/(cells*16.0*16.0/1e6);
                Assert.That(perSquareKilometer,Is.InRange(3500.0,3950.0));
            }
            {
                //直径32m以上の段は、到着施設の近く(影響半径+100m)に置かない
                for(int j=-4;j<4;j++){
                    for(int i=-4;i<4;i++){
                        if(EarthToMoon2CraterField.InCell(i,j,7,256,64,out var crater)){
                            double distance=Math.Sqrt(crater.CenterEast*crater.CenterEast+crater.CenterNorth*crater.CenterNorth);
                            Assert.That(distance,Is.GreaterThanOrEqualTo(crater.Radius*2+100));
                        }
                    }
                }
            }
        }

        [Test]
        public void Keep(){
            {
                //中心が実データの範囲の外なら全部残す
                Assert.That(EarthToMoon2CraterField.Keep(1000,0),Is.EqualTo(1));
                Assert.That(EarthToMoon2CraterField.Keep(1000,0.49),Is.EqualTo(1));
            }
            {
                //中心が実データの範囲なら、実データで分かる直径(250m以上)を消し、小さいものは残す(半分だけ薄くしない)
                Assert.That(EarthToMoon2CraterField.Keep(250,0.5),Is.EqualTo(0));
                Assert.That(EarthToMoon2CraterField.Keep(800,1),Is.EqualTo(0));
                Assert.That(EarthToMoon2CraterField.Keep(249,1),Is.EqualTo(1));
            }
        }

        [Test]
        public void GeometryWeight(){
            {
                //メッシュ間隔の6倍未満の直径は凹みに入れない
                Assert.That(EarthToMoon2CraterField.GeometryWeight(5.9,1),Is.EqualTo(0));
            }
            {
                //12倍以上は全部入れる
                Assert.That(EarthToMoon2CraterField.GeometryWeight(12,1),Is.EqualTo(1));
            }
        }

        [Test]
        public void FieldHeight(){
            {
                //造成面(パッド)の上は0
                Assert.That(EarthToMoon2CraterField.FieldHeight(0,0,0.25),Is.EqualTo(0));
                Assert.That(EarthToMoon2CraterField.FieldHeight(30,20,0.25),Is.EqualTo(0));
            }
            {
                //平面座標の範囲の外は0
                Assert.That(EarthToMoon2CraterField.FieldHeight(61000,0,1),Is.EqualTo(0));
            }
            {
                //メッシュ間隔が粗いと、表せない大きさのクレーターは入らない(最大の段も直径2048m未満)
                Assert.That(EarthToMoon2CraterField.FieldHeight(20000,20000,400),Is.EqualTo(0));
            }
            // 描画(HLSL)とCPUが同じ高さを返す。場所とメッシュ間隔を変えて、決まった乱数の点で比べます。
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ContractPath);
            Assert.That(shader,Is.Not.Null);
            var random=new System.Random(20260926);
            (double center,double size,double spacing)[] regions={(0,300,0.25),(2000,1500,1),(8000,6000,5),(30000,40000,20),(0,120000,60)};
            const int perRegion=512;
            var inputs=new Vector4[regions.Length*perRegion];
            for(int r=0;r<regions.Length;r++){
                for(int k=0;k<perRegion;k++){
                    float east=(float)(regions[r].center+(random.NextDouble()-0.5)*regions[r].size);
                    float north=(float)(regions[r].center*0.5+(random.NextDouble()-0.5)*regions[r].size);
                    inputs[r*perRegion+k]=new Vector4(east,north,(float)regions[r].spacing,0);
                }
            }
            Vector4[] actual=Dispatch(shader,"FieldHeight",inputs);
            int nonzero=0;
            double worst=0;
            for(int i=0;i<inputs.Length;i++){
                double expected=EarthToMoon2CraterField.FieldHeight(inputs[i].x,inputs[i].y,inputs[i].z);
                if(Math.Abs(expected)>0.01){nonzero++;}
                double error=Math.Abs(actual[i].x-expected);
                worst=Math.Max(worst,error/(0.02+2e-4*Math.Abs(expected)));
                Assert.That(error,Is.LessThanOrEqualTo(0.02+2e-4*Math.Abs(expected)),
                    FormattableString.Invariant($"({inputs[i].x},{inputs[i].y}) 間隔{inputs[i].z}m: GPU={actual[i].x} CPU={expected}"));
            }
            Assert.That(nonzero,Is.GreaterThan(inputs.Length/10),"比べた点の大半がクレーターの外だと、一致の確認になりません。");
        }

        /// <summary>契約用のcomputeを1回実行し、結果を同期して読み戻します(EditModeの非同期の読み戻しは、Editorがフレームを進めないと完了しません)。</summary>
        internal static Vector4[] Dispatch(ComputeShader shader,string kernelName,Vector4[] inputs){
            using(var input=new ComputeBuffer(inputs.Length,16))
            using(var output=new ComputeBuffer(inputs.Length,16)){
                input.SetData(inputs);
                int kernel=shader.FindKernel(kernelName);
                shader.SetBuffer(kernel,"_Inputs",input);shader.SetBuffer(kernel,"_Results",output);
                shader.SetInt("_Count",inputs.Length);
                shader.Dispatch(kernel,(inputs.Length+63)/64,1,1);
                var result=new Vector4[inputs.Length];
                output.GetData(result);
                return result;
            }
        }
    }
}
