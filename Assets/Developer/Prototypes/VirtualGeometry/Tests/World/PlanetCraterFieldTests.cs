using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Scalar=Omni.Logical.Scalar;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// 天体全体の生成クレーター(PlanetCraterField・PlanetCraterHeightProvider・PlanetCraterShadingSource・PlanetCraters.hlsl)の契約。
    /// 分布(面積あたりの数・古さの割合)、置かない範囲、帯域制限、高さの連続、CPU と GPU の一致を確かめる。
    /// </summary>
    public sealed class PlanetCraterFieldTests{
        private const string ParityPath="Assets/Developer/Prototypes/VirtualGeometry/Tests/World/PlanetCraterParity.compute";
        private const double Radius=1737400;
        private static readonly PlanetCraterSettings Settings=new PlanetCraterSettings(20261112u,11,0.5,64);

        [Test]
        public void TheCountPerAreaFollowsTheEquilibriumDistribution(){
            //直径4〜8mの段(dMin 4m、マス16m)は、1km²に約3700個(10^-1.1×0.75/16)。月面の 1 区画(約 1.6km 四方)の候補を全部数える。
            var field=new PlanetCraterField(Radius,Settings);
            int level=7;
            Assert.That(field.LevelMinimumDiameter(level),Is.EqualTo(4));
            double cell=field.LevelCell(level);
            long cx=(long)Math.Floor(Radius/cell);
            int count=0,fresh=0,medium=0,old=0;
            const double half=800;
            for(long ix=cx-2;ix<=cx+2;ix++){
                for(long iy=-60;iy<60;iy++){
                    for(long iz=-60;iz<60;iz++){
                        if(!field.TryCrater(ix,iy,iz,level,out var crater)){continue;}
                        if(Math.Abs(crater.Center.Y)>=half||Math.Abs(crater.Center.Z)>=half){continue;}
                        count++;
                        Assert.That(crater.Radius*2,Is.InRange(4.0,8.0));
                        double ratio=crater.Depth/(crater.Radius*2);
                        if(ratio>0.15-1e-9){fresh++;}else if(ratio>0.06-1e-9){medium++;}else{old++;}
                    }
                }
            }
            double perSquareKilometer=count/(2*half*2*half/1e6);
            Assert.That(perSquareKilometer,Is.InRange(3400.0,4050.0));
            //古さ: 新しい約5%、中くらい約25%、古い約70%
            Assert.That(fresh/(double)count,Is.InRange(0.03,0.07));
            Assert.That(medium/(double)count,Is.InRange(0.21,0.29));
            Assert.That(old/(double)count,Is.InRange(0.66,0.74));
        }

        [Test]
        public void KeepOutRemovesLargeCratersOnly(){
            var center=new PlanetDouble3(1,0,0);
            var field=new PlanetCraterField(Radius,Settings,new[]{new PlanetCraterKeepOut(center,2000,64,false),new PlanetCraterKeepOut(center,100,32,true)});
            var free=new PlanetCraterField(Radius,Settings);
            int removed=0,kept=0;
            for(int level=0;level<Settings.Levels;level++){
                double cell=field.LevelCell(level);
                long cx=(long)Math.Floor(Radius/cell);
                int span=(int)Math.Min(40,Math.Ceiling(3000/cell));
                for(long ix=cx-1;ix<=cx+1;ix++){
                    for(long iy=-span;iy<span;iy++){
                        for(long iz=-span;iz<span;iz++){
                            if(!free.TryCrater(ix,iy,iz,level,out var crater)){continue;}
                            bool has=field.TryCrater(ix,iy,iz,level,out _);
                            double distance=(crater.Center-center*Radius).Length;
                            double diameter=crater.Radius*2;
                            bool inside=(diameter>=64&&distance<2000)||(diameter>=32&&distance<100+2*crater.Radius);
                            Assert.That(has,Is.EqualTo(!inside),FormattableString.Invariant($"段{level} 直径{diameter:0.0}m 距離{distance:0}m"));
                            if(inside){removed++;}else{kept++;}
                        }
                    }
                }
            }
            Assert.That(removed,Is.GreaterThan(0));
            Assert.That(kept,Is.GreaterThan(removed));
        }

        [Test]
        public void TheMeshKeepsOnlyCratersItCanRepresent(){
            var field=new PlanetCraterField(Radius,Settings);
            var random=new System.Random(7);
            for(int i=0;i<200;i++){
                var d=new PlanetDouble3(1,random.NextDouble()*0.01,random.NextDouble()*0.01).Normalized;
                //最大の段も直径2048m未満なので、間隔400mのメッシュは凹みを持たない
                Assert.That(field.FieldHeight(d.X,d.Y,d.Z,400),Is.EqualTo(0));
            }
            Assert.That(PlanetCraterField.GeometryWeight(5.9,1),Is.EqualTo(0));
            Assert.That(PlanetCraterField.GeometryWeight(12,1),Is.EqualTo(1));
        }

        [Test]
        public void TheHeightIsContinuous(){
            //マスの境目・クレーターの縁で高さが跳ばない(1cm 動かしたときの差が小さい)
            var field=new PlanetCraterField(Radius,Settings);
            var random=new System.Random(11);
            double step=0.01/Radius;
            double worst=0;
            for(int i=0;i<20000;i++){
                var d=new PlanetDouble3(1,(random.NextDouble()-0.5)*0.002,(random.NextDouble()-0.5)*0.002).Normalized;
                var e=new PlanetDouble3(d.X,d.Y+step,d.Z).Normalized;
                double a=field.FieldHeight(d.X,d.Y,d.Z,0.25),b=field.FieldHeight(e.X,e.Y,e.Z,0.25);
                worst=Math.Max(worst,Math.Abs(a-b));
            }
            Assert.That(worst,Is.LessThan(0.02));
        }

        [Test]
        public void ShadingHeightExcludesCraters(){
            var field=new PlanetCraterField(Radius,Settings);
            var provider=PlanetCraterHeightProvider.Create(PlanetZeroHeightProvider.Instance,field,0.25);
            Assert.That(provider,Is.InstanceOf<IThreadSafePlanetHeightProvider>());
            var random=new System.Random(3);
            int differs=0;
            for(int i=0;i<2000;i++){
                var d=new PlanetDouble3(1,(random.NextDouble()-0.5)*0.01,(random.NextDouble()-0.5)*0.01).Normalized;
                Assert.That(provider.SampleShadingHeightMeters(d.X,d.Y,d.Z,1),Is.EqualTo(0));
                if(provider.SampleHeightMeters(d.X,d.Y,d.Z,1)!=0){differs++;}
            }
            Assert.That(differs,Is.GreaterThan(100),"凹みが足されていないと確認になりません。");
        }

        [Test]
        public void CpuAndGpuReturnTheSameHeight(){
            Assert.That(SystemInfo.supportsComputeShaders,Is.True);
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ParityPath);
            Assert.That(shader,Is.Not.Null);
            var center=new PlanetDouble3(1,0.001,0);
            var field=new PlanetCraterField(Radius,Settings,new[]{new PlanetCraterKeepOut(center,500,64,false)});
            var source=new PlanetCraterShadingSource(null,field,16);
            Assert.That(Scalar.TryFromDouble(Radius,out Scalar r),Is.True);
            var random=new System.Random(20261112);
            int compared=0,nonzero=0,mismatched=0;
            foreach((int level,double spacing) in new[]{(10,20.0),(14,1.0),(17,0.25),(21,0.25)}){
                ulong middle=1UL<<(level-1);
                var key=new PlanetCellKey(0,level,new PlanetCellCoordinate(middle,0),new PlanetCellCoordinate(middle,0));
                foreach(var cell in new[]{key,key.Neighbor(1),key.Parent()}){
                    Assert.That(source.TryGetValues(in cell,out var a,out var b,out var c,out var keepOut,out var keepOutParams),Is.True);
                    Assert.That(PlanetCellFrame.TryCreate(in cell,in r,out PlanetCellFrame frame),Is.True);
                    PlanetCellMeshBuilder.CenterDirection(in frame,out double ux,out double uy,out double uz);
                    var inputs=new Vector4[512];
                    var expected=new double[inputs.Length];
                    for(int i=0;i<inputs.Length;i++){
                        PlanetCellMeshBuilder.SpherePoint(in frame,64,Radius,random.NextDouble()*64,random.NextDouble()*64,out _,out _,out _,out double dx,out double dy,out double dz);
                        inputs[i]=new Vector4((float)((dx-ux)*Radius),(float)((dy-uy)*Radius),(float)((dz-uz)*Radius),(float)spacing);
                        expected[i]=field.FieldHeight(dx,dy,dz,spacing);
                    }
                    shader.SetVector("_VGCraterInfo",new Vector4(Settings.Levels,(float)Radius,(float)Settings.SmallestDiameterMeters,(float)Settings.EquilibriumLimitMeters));
                    shader.SetVector("_VGCraterLatticeA",a);shader.SetVector("_VGCraterLatticeB",b);shader.SetVector("_VGCraterLatticeC",c);
                    shader.SetVectorArray("_VGCraterKeepOut",keepOut);shader.SetVectorArray("_VGCraterKeepOutParams",keepOutParams);
                    shader.SetVector("_TestUp",new Vector4((float)ux,(float)uy,(float)uz,0));
                    Vector4[] actual=Dispatch(shader,inputs);
                    for(int i=0;i<inputs.Length;i++){
                        compared++;
                        if(Math.Abs(expected[i])>0.01){nonzero++;}
                        double tolerance=0.01+2e-3*Math.Abs(expected[i]);
                        if(Math.Abs(actual[i].x-expected[i])>tolerance){mismatched++;}
                    }
                }
            }
            Assert.That(nonzero,Is.GreaterThan(compared/20),"比べた点の大半がクレーターの外だと、一致の確認になりません。");
            //閾値(候補の高さの窓・出現の閾値)のごく近くだけ有無が分かれ得る。分かれる点はごく一部であること。
            Assert.That(mismatched,Is.LessThanOrEqualTo(compared/200),$"不一致 {mismatched}/{compared}");
        }

        private static Vector4[] Dispatch(ComputeShader shader,Vector4[] inputs){
            using var input=new ComputeBuffer(inputs.Length,16);
            using var output=new ComputeBuffer(inputs.Length,16);
            input.SetData(inputs);
            int kernel=shader.FindKernel("FieldHeight");
            shader.SetBuffer(kernel,"_Input",input);
            shader.SetBuffer(kernel,"_Result",output);
            shader.Dispatch(kernel,(inputs.Length+63)/64,1,1);
            var result=new Vector4[inputs.Length];
            output.GetData(result);
            return result;
        }
    }
}
