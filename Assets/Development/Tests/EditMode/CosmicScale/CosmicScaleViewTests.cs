using System;
using NUnit.Framework;
using Omni.CosmicScale.Editor;
using UnityEngine;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// 見せ方の部品の外から見える性質: ジェットの描画順（全ブラックホールの空の置き換えの後、体積の前）、
    /// ワイプの距離（圧縮した世界の内容が製品の枠取りの近遠クリップの球に収まる、後半ほど広がる）、カメラの模型の線画。
    /// </summary>
    public sealed class CosmicScaleViewTests{
        /// <summary>
        /// ジェットはブラックホールの境界の球の外まで伸びる別の物体です。ブラックホールは空の画素を曲げた星空で置き換えるので、
        /// ジェットを先に描くと消されます。全ブラックホール（2950..2954）の後、体積（2960..）の前に描きます。
        /// </summary>
        [Test]
        public void JetsDrawAfterEveryBlackHoleAndBeforeVolumes(){
            int lastHole=int.MinValue,firstVolume=int.MaxValue,jets=0;
            foreach(CosmicEntry entry in CosmicCatalog.All){
                CosmicLook look=CosmicScaleLooks.For(entry);
                if(look.Shader==CosmicShaderKind.BlackHole){lastHole=Math.Max(lastHole,look.RenderQueue);}
                if(look.Shader==CosmicShaderKind.Volume){firstVolume=Math.Min(firstVolume,look.RenderQueue);}
            }
            foreach(CosmicEntry entry in CosmicCatalog.All){
                CosmicLook look=CosmicScaleLooks.For(entry);
                if(look.JetLengthRs<=0){continue;}
                jets++;
                Assert.That(look.Shader,Is.EqualTo(CosmicShaderKind.BlackHole),entry.Id);
                Assert.That(look.JetRenderQueue,Is.GreaterThan(lastHole).And.LessThan(firstVolume),entry.Id);
                // ジェットの境界の球（半径 = 長さ）はレンズの境界の球より大きい（そうでなければ別の物体にする意味がない）。
                Assert.That(look.JetLengthRs,Is.GreaterThan(look.P0.x),entry.Id);
                Assert.That(look.JetP0.w,Is.EqualTo(2f),entry.Id);
            }
            Assert.That(jets,Is.GreaterThan(0));
        }

        /// <summary>
        /// 製品の RadialObserverRig の枠取りは、近遠クリップの球の半径を距離の 0.4 倍にします。ワイプのカメラの距離 ÷ 内容の半径の下限は
        /// その逆数以上でなければ、圧縮した世界の端がクリップ面で切れます（後半の巨大な天体が切れていた不具合）。
        /// </summary>
        [Test]
        public void ObserverFitKeepsContentInsideTheClipSphere(){
            Assert.That(CosmicObserverView.MinimumFit*0.4f,Is.GreaterThanOrEqualTo(1f));
        }

        /// <summary>
        /// 圧縮した世界での内容の広がり（主役の次の段までの見えている天体の外縁を写した距離）は、有限・正で、線形域より外にあり、
        /// 最後（観測可能な宇宙）では最初（月）より大きい（ワイプのカメラは後半ほど離れる）。
        /// </summary>
        [Test]
        public void ObserverReachGrowsTowardTheEnd(){
            float linear=100f;
            var settings=new RadialSettings(RadialMode.ThresholdLinearLog,RadialSettings.SeamlessRadialScale(linear),linear);
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            float first=0,last=0;
            for(int i=0;i<CosmicCatalog.Count;i++){
                CosmicShot.Evaluate(layout,i,state);
                float reach=CosmicObserverView.ContentReach(settings,layout,state);
                Assert.That(float.IsFinite(reach)&&reach>linear,Is.True,CosmicCatalog.All[i].Id+" reach="+reach);
                if(i==0){first=reach;}
                last=reach;
            }
            Assert.That(last,Is.GreaterThan(first*2f));
        }

        /// <summary>カメラの模型は線（2 頂点ずつ）だけで、長さ 1 の箱に収まります（大きさは ModelLengthMeters 倍で描く）。</summary>
        [Test]
        public void CameraModelIsALineDrawingOfUnitLength(){
            Mesh mesh=CosmicObserverView.BuildModel();
            try{
                Assert.That(mesh.GetTopology(0),Is.EqualTo(MeshTopology.Lines));
                Assert.That(mesh.GetIndices(0).Length%2,Is.EqualTo(0));
                Assert.That(mesh.vertexCount,Is.GreaterThan(24));
                Bounds bounds=mesh.bounds;
                Assert.That(bounds.min.z,Is.EqualTo(-0.5f).Within(1e-4f));
                Assert.That(bounds.size.x,Is.LessThan(4f));
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }
    }
}
