using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.Streaming;
using Omni.Streaming.Formats;
using VirtualGeometry.World;

namespace VirtualGeometry.Streaming.Tests{
    /// <summary>常駐する粗い層(<see cref="ResidentCellHeights"/>)と、それを予備にした問い合わせ。</summary>
    public sealed class ResidentCellHeightsTests{
        private const double Radius=1737400;
        private const uint Layer=5;

        private static StreamingHost MakeHost(int maxLevel,ManualClock clock){
            var memory=new MemoryByteSource();
            var source=new ImpairedByteSource(memory,clock){LatencySeconds=0.002};
            var set=new PackSetCatalog();
            for(int face=0;face<6;face++){
                var options=new CellHeightPackBaker.Options{Layer=Layer,Face=face,MaximumLevel=maxLevel,RadiusMeters=Radius,Heights=new AnalyticHeights(),Step=0.5f};
                byte[] pack;
                using(var output=new MemoryStream()){CellHeightPackBaker.BakeFace(options,output);pack=output.ToArray();}
                set.Add(Layer,face,new PackCatalog(source,new ArrayBufferPool(),memory.Add(pack),pack.Length,clock,retrySeconds:0.01));
            }
            var config=new StreamingHostConfig{Catalog=set,Source=source,Clock=clock};
            config.Decoders.Add(new CellHeightGridDecoder());
            return new StreamingHost(config);
        }

        private static void Pump(StreamingHost host,ManualClock clock,ResidentCellHeights resident,int frames=600){
            for(int frame=0;frame<frames&&!resident.IsComplete;frame++){resident.Tick();host.Tick(FrameBudget.Unlimited);clock.AdvanceMilliseconds(2);}
            resident.Tick();
        }

        [Test]
        public void AllCellsOfTheLevelBecomeResidentAndStayResident(){
            var clock=new ManualClock();
            StreamingHost host=MakeHost(2,clock);
            using(var resident=new ResidentCellHeights(host,Layer,1,12000)){
                Assert.That(resident.TotalCount,Is.EqualTo(24));
                Assert.That(double.IsNaN(resident.SampleHeightMeters(0,1,0,0)),Is.True,"揃う前は NaN(偽の高さで埋めない)");
                Pump(host,clock,resident);
                Assert.That(resident.IsComplete,Is.True);
                Assert.That(resident.ResidentCount,Is.EqualTo(24));
                Assert.That(resident.UnavailableCount,Is.EqualTo(0));
                Assert.That(resident.ByteCount,Is.GreaterThan(0));
                // 長く時間が経っても手放さない(lease を持ち続ける)。
                for(int frame=0;frame<2000;frame++){host.Tick(FrameBudget.Unlimited);clock.AdvanceMilliseconds(5);}
                var rnd=new Random(3);
                var analytic=new AnalyticHeights();
                for(int i=0;i<200;i++){
                    double x=rnd.NextDouble()*2-1,y=rnd.NextDouble()*2-1,z=rnd.NextDouble()*2-1,l=Math.Sqrt(x*x+y*y+z*z);
                    if(l<1e-3){continue;}
                    x/=l;y/=l;z/=l;
                    double h=resident.SampleHeightMeters(x,y,z,0);
                    Assert.That(double.IsFinite(h),Is.True);
                    // 階層 1 の格子(約 680 km 間隔)の補間なので、解析的な高さとの差は振幅(約 3,700 m)より小さい程度。
                    Assert.That(Math.Abs(h-analytic.SampleHeightMeters(x,y,z,0)),Is.LessThan(2500));
                }
            }
        }

        [Test]
        public void TheSameLevelGivesTheSameHeightsAsTheStreamedProvider(){
            var clock=new ManualClock();
            StreamingHost host=MakeHost(2,clock);
            var cells=new StreamedCellHeightSource(host,Layer,2);
            var streamed=new StreamedPlanetHeightProvider(cells,12000);
            using(var resident=new ResidentCellHeights(host,Layer,2,12000)){
                Pump(host,clock,resident);
                Assert.That(resident.IsComplete,Is.True);
                double x=0.31,y=0.52,z=Math.Sqrt(1-0.31*0.31-0.52*0.52);
                for(int frame=1;frame<600&&cells.RequestGridAt(x,y,z,1f)!=PlanetCellHeightStatus.Ready;frame++){
                    cells.PublishInterest(frame);host.Tick(FrameBudget.Unlimited);clock.AdvanceMilliseconds(2);
                }
                Assert.That(resident.SampleHeightMeters(x,y,z,0),Is.EqualTo(streamed.SampleHeightMeters(x,y,z,0)),"同じ格子・同じ補間");
            }
            cells.Dispose();
        }

        [Test]
        public void FallbackUsesTheCoarseLayerUntilTheFineGridArrives(){
            var clock=new ManualClock();
            StreamingHost host=MakeHost(3,clock);
            var cells=new StreamedCellHeightSource(host,Layer,3);
            var streamed=new StreamedPlanetHeightProvider(cells,12000);
            using(var resident=new ResidentCellHeights(host,Layer,1,12000)){
                Pump(host,clock,resident);
                var query=new PlanetFallbackHeightProvider(streamed,resident);
                double x=-0.2,y=0.3,z=Math.Sqrt(1-0.04-0.09);
                Assert.That(query.UsesFallback(x,y,z,0),Is.True);
                Assert.That(query.SampleHeightMeters(x,y,z,0),Is.EqualTo(resident.SampleHeightMeters(x,y,z,0)));
                for(int frame=1;frame<600&&cells.RequestGridAt(x,y,z,1f)!=PlanetCellHeightStatus.Ready;frame++){
                    cells.PublishInterest(frame);host.Tick(FrameBudget.Unlimited);clock.AdvanceMilliseconds(2);
                }
                Assert.That(query.UsesFallback(x,y,z,0),Is.False);
                Assert.That(query.SampleHeightMeters(x,y,z,0),Is.EqualTo(streamed.SampleHeightMeters(x,y,z,0)));
            }
            cells.Dispose();
        }
    }
}
