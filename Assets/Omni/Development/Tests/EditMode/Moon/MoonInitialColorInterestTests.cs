using System;
using NUnit.Framework;
using Omni.Streaming;

namespace Omni.Moon.Tests{
    /// <summary>初回描画前の色要求と解放の契約を実 Host で検査する。</summary>
    public sealed class MoonInitialColorInterestTests{
        private sealed class PendingCatalog:ICatalog{
            public CatalogLookup Lookup(in StreamKey key,out CatalogEntry entry){entry=default;return CatalogLookup.Pending;}
            public void Pump(){}
        }
        private sealed class NoFetch:IByteSource{
            public ByteSourceInfo Info=>new ByteSourceInfo("no fetch",true);
            public IByteRequest Begin(in ByteLocation location,BufferPool pool){throw new InvalidOperationException("Pending catalog must not fetch");}
        }

        [Test]
        public void PendingRootsAreWantedBeforeDrawingAndReleasedOnDispose(){
            using(var host=new StreamingHost(new StreamingHostConfig{Catalog=new PendingCatalog(),Source=new NoFetch()})){
                var interest=new MoonInitialColorInterest(host);
                host.Tick(FrameBudget.Unlimited);
                for(int face=0;face<MoonDefinition.FaceCount;face++){
                    StreamKey key=StreamKey.Root(MoonDefinition.AlbedoLayer,face);
                    Assert.That(host.TryGetInfo(in key,out KeyInfo info),Is.True);
                    Assert.That(info.Wanted,Is.True);
                    Assert.That(info.State,Is.Not.EqualTo(PayloadState.Resident));
                    Assert.That(host.TryAcquire(in key,out _),Is.False);
                }
                Assert.That(interest.Update(),Is.False,"描画前は維持");
                interest.RecordGeometryRequest();
                Assert.That(interest.Update(),Is.False,"未到着は維持");
                interest.Dispose();
                host.Tick(FrameBudget.Unlimited);
                host.Tick(FrameBudget.Unlimited);
                for(int face=0;face<MoonDefinition.FaceCount;face++){
                    StreamKey key=StreamKey.Root(MoonDefinition.AlbedoLayer,face);
                    Assert.That(host.TryGetInfo(in key,out KeyInfo info)&&info.Wanted,Is.False);
                }
            }
        }
    }
}
