using System;
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Omni.PlanetSurface.Tests{
    /// <summary>GPU atlasの容量、保持中の追い出し禁止、再利用と実コピーを月面検証で確認します。</summary>
    public sealed class SurfaceDetailAtlasTests{
        [Test]
        public void Regions_ShareParentAreaAcrossMeshLodsAndBodies(){
            foreach(double radius in new[]{1737400d,2439700d,3389500d}){
                var regions=new SurfaceDetailRegions(radius);
                Assert.That(regions.SpanMeters,Is.InRange(8,16));
                var parent=new SurfaceTileKey(0,regions.Level,123,234);
                Assert.That(regions.TryMap(parent,out var first,out var firstUv),Is.True);
                Assert.That(first,Is.EqualTo(parent));
                Assert.That(firstUv,Is.EqualTo(new Vector4(0,0,1,1)));
                Assert.That(regions.TryMap(parent.Child(1,0),out var second,out var uv),Is.True);
                Assert.That(second,Is.EqualTo(parent));Assert.That(uv,Is.EqualTo(new Vector4(0.5f,0,0.5f,0.5f)));
                Assert.That(regions.TryMap(new SurfaceTileKey(0,0,0,0),out _,out _),Is.False);
            }
        }

        [Test]
        public void Atlas_PinsPreventEvictionAndReleasedLeaseCannotReadReusedSlot(){
            using(var atlas=Create(1)){
                var first=new SurfaceTileKey(0,18,131000,131000);
                var second=new SurfaceTileKey(0,18,131001,131000);
                Assert.That(atlas.TryAcquire(first,out var a),Is.True);
                Assert.That(atlas.TryAcquire(first,out var duplicate),Is.True);
                Assert.That(atlas.Count,Is.EqualTo(1));
                Assert.That(atlas.TryAcquire(second,out _),Is.False);
                a.Dispose();a.Dispose();
                Assert.That(atlas.TryAcquire(second,out _),Is.False);
                duplicate.Dispose();
                Assert.That(atlas.TryAcquire(second,out var b),Is.True);
                Assert.That(a.TryGetBinding(out _,out _),Is.False);
                Assert.That(atlas.CpuReservedBytes,Is.LessThanOrEqualTo(1024*1024));
                Assert.That(atlas.GpuReservedBytes,Is.LessThanOrEqualTo(4*1024*1024));
                b.Dispose();
                Assert.That(atlas.Step(),Is.False,"保持されていない領域を生成しないこと。");
            }
        }

        [Test]
        public void Atlas_RejectsBudgetsBeforeAllocatingTextures(){
            Assert.Throws<ArgumentOutOfRangeException>(()=>Create(1,1,4*1024*1024));
            Assert.Throws<ArgumentOutOfRangeException>(()=>Create(1,1024*1024,1));
            var settings=new SurfaceGenerationSettings();
            long oneLeaseBudget=4096+512+36*36*4+settings.BandCount*48L+8192+96;
            using(var atlas=Create(1,oneLeaseBudget)){
                var key=new SurfaceTileKey(0,18,131000,131000);
                Assert.That(atlas.TryAcquire(key,out var first),Is.True);
                Assert.That(atlas.TryAcquire(key,out _),Is.False,"同じ領域への保持参照もCPU予算で制限すること。");
                Assert.That(atlas.CpuReservedBytes,Is.EqualTo(oneLeaseBudget));first.Dispose();
            }
        }

        [TestCase(false),TestCase(true)]
        public void ProfileAtlas_ReservesFixedTextureAndSingleWorkspace(bool webGpu){
            var profile=SurfaceQualityProfile.Windows();
            if(webGpu){profile=SurfaceQualityProfile.WebGpu();}
            var source=new ConstrainedSurfaceEvaluator(new float[32*16],32,16,1737400,new SurfaceGenerationSettings());
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Demo/EarthToMoon/Runtime/PlanetSurface/SurfaceDetail.compute");
            using(var atlas=new SurfaceDetailAtlas(source,shader,"test-base-hash",profile.NormalTileResolution,128,
                profile.CpuBudgetBytes/8,profile.GpuBudgetBytes/4)){
                Assert.That(atlas.Texture.volumeDepth,Is.EqualTo(128));
                Assert.That(atlas.Texture.width,Is.EqualTo(profile.NormalTileResolution+2));
                Assert.That(atlas.IsWorkspacePrepared,Is.True,
                    "初回接近フレームへGPU workspace確保とkernelコンパイルを持ち込まないこと。");
                Assert.That(atlas.GpuReservedBytes,Is.LessThanOrEqualTo(profile.GpuBudgetBytes/4));
                TestContext.WriteLine($"Atlas profile webGpu={webGpu}, CPU reserved={atlas.CpuReservedBytes}, GPU reserved={atlas.GpuReservedBytes}; 基礎データ・メッシュは別計上。");
            }
        }

        [Test]
        public void Atlas_CancelsUnreferencedWorkAndEvictsLeastRecentlyUsedRegion(){
            using(var atlas=Create(2)){
                var a=new SurfaceTileKey(0,18,131000,131000);
                var b=new SurfaceTileKey(0,18,131001,131000);
                var c=new SurfaceTileKey(0,18,131002,131000);
                Assert.That(atlas.TryAcquire(a,out var first),Is.True);
                Assert.That(atlas.Step(),Is.True);first.Dispose();
                Assert.That(atlas.TryAcquire(b,out var second),Is.True);second.Dispose();
                Assert.That(atlas.TryAcquire(a,out var recent),Is.True);
                Assert.That(atlas.TryAcquire(c,out var third),Is.True);
                Assert.That(atlas.TryAcquire(b,out _),Is.False,"未使用のBが追い出され、保持中A/Cは残ること。");
                recent.Dispose();third.Dispose();
                Assert.That(atlas.Step(),Is.False);
                Assert.That(atlas.ReadyCount,Is.Zero);
            }
        }

        [Test]
        public void DerivedKey_SnapshotsParametersAndInvalidatesChangedTruth(){
            var settings=new SurfaceGenerationSettings();
            var source=new ConstrainedSurfaceEvaluator(new float[32*16],32,16,1737400,settings);
            var region=new SurfaceTileKey(0,18,131000,131000);
            var before=source.CreateDerivedKey("base-a",region,128);
            settings.ReliefRatio=0.04;settings.Seed++;
            Assert.That(source.CreateDerivedKey("base-a",region,128),Is.EqualTo(before));
            var changed=new ConstrainedSurfaceEvaluator(new float[32*16],32,16,1737400,settings);
            Assert.That(changed.CreateDerivedKey("base-a",region,128),Is.Not.EqualTo(before));
            Assert.That(source.CreateDerivedKey("base-b",region,128),Is.Not.EqualTo(before));
            Assert.That(source.CreateDerivedKey("base-a",region,256),Is.Not.EqualTo(before));
            Assert.That(before.GenerationHash.Length,Is.EqualTo(64));
        }

        [UnityTest]
        public IEnumerator Atlas_GeneratesOnceCopiesGpuPixelsAndReusesReadyTile(){
            var atlas=Create(2);
            try{
                var key=new SurfaceTileKey(0,18,131000,131000);
                Assert.That(atlas.TryAcquire(key,out var lease),Is.True);
                Assert.That(lease.TryGetBinding(out _,out _),Is.False);
                int steps=0;
                while(!lease.TryGetBinding(out _,out _)){
                    Assert.That(atlas.Step(),Is.True);steps++;
                    Assert.That(steps,Is.LessThan(5000));
                }
                Assert.That(atlas.PreparedPixels,Is.EqualTo(36*36));
                Assert.That(atlas.ReadyCount,Is.EqualTo(1));
                Assert.That(lease.TryGetBinding(out int layer,out _),Is.True);
                Assert.That(atlas.TryAcquire(new SurfaceTileKey(2,18,131000,131000),out var second),Is.True);
                int secondSteps=0;
                while(!second.TryGetBinding(out _,out _)){
                    Assert.That(atlas.Step(),Is.True);secondSteps++;
                    Assert.That(secondSteps,Is.LessThan(5000));
                }
                Assert.That(second.TryGetBinding(out int secondLayer,out _),Is.True);
                Assert.That(atlas.ReadyCount,Is.EqualTo(2));
                var readback=AsyncGPUReadback.Request(atlas.Texture,0,TextureFormat.RGBAFloat);
                double deadline=EditorApplication.timeSinceStartup+30;
                while(!readback.done&&EditorApplication.timeSinceStartup<deadline){
                    EditorApplication.QueuePlayerLoopUpdate();SceneView.RepaintAll();readback.Update();yield return null;
                }
                Assert.That(readback.done&&!readback.hasError,Is.True);
                Assert.That(readback.layerCount,Is.EqualTo(2));
                var pixels=readback.GetData<Color>(layer);
                double energy=0;
                for(int i=0;i<34*34;i++){
                    Color value=pixels[i];
                    var normal=new Vector3(value.r*2-1,value.g*2-1,value.b*2-1);
                    Assert.That(normal.magnitude,Is.InRange(0.997f,1.003f));
                    Assert.That(value.a,Is.InRange(0.64f,0.99f));energy+=Math.Abs(normal.y);
                }
                Assert.That(energy,Is.GreaterThan(100));
                double secondEnergy=0;
                var secondPixels=readback.GetData<Color>(secondLayer);
                for(int i=0;i<34*34;i++){secondEnergy+=Math.Abs(secondPixels[i].r*2-1);}
                Assert.That(secondEnergy,Is.GreaterThan(1000),"共通作業領域の再利用後も別の面の法線が保存されること。");
                Assert.That(energy,Is.GreaterThan(1000),"次の生成で既に公開したlayerを上書きしないこと。");
                lease.Dispose();
                Assert.That(atlas.TryAcquire(key,out var again),Is.True);
                Assert.That(again.TryGetBinding(out int reused,out _),Is.True);
                Assert.That(reused,Is.EqualTo(layer));Assert.That(atlas.Step(),Is.False);
                atlas.Dispose();atlas.Dispose();
                Assert.That(again.TryGetBinding(out _,out _),Is.False);again.Dispose();
                second.Dispose();
                Assert.Throws<ObjectDisposedException>(()=>atlas.TryAcquire(key,out _));
            }finally{atlas.Dispose();}
        }

        private static SurfaceDetailAtlas Create(int capacity,long cpuBudget=1024*1024,long gpuBudget=4*1024*1024){
            var source=new ConstrainedSurfaceEvaluator(new float[32*16],32,16,1737400,new SurfaceGenerationSettings());
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Demo/EarthToMoon/Runtime/PlanetSurface/SurfaceDetail.compute");
            return new SurfaceDetailAtlas(source,shader,"test-base-hash",32,capacity,cpuBudget,gpuBudget);
        }
    }
}
