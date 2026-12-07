using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Tests{
    /// <summary>
    /// 仮想シャドウマップ(DevelopmentDocs/Plans/VirtualShadowMaps.md)の CPU の計算: 段の窓とページの格子、段の選び方、段の行列、ページの割り当て。
    /// </summary>
    public sealed class OmniVirtualShadowTests{
        private static readonly OmniVirtualShadowSettings Settings=OmniVirtualShadowSettings.Default;
        private static readonly Quaternion Light=Quaternion.Euler(50,-30,0);

        [Test]
        public void ThePageOfAFixedPointDoesNotChangeWhenTheCameraMoves(){
            //ページの番号は Unity の座標に固定した格子なので、カメラが動いても同じ点は同じページ(ページを使い回せる)
            var clipmap=new OmniVirtualShadowClipmap(in Settings);
            var point=new ShadowVector3d(31234.5,12.25,-28765.125);
            foreach(int level in new[]{0,3,8,15}){
                long? firstX=null,firstY=null;
                foreach(var anchor in new[]{new ShadowVector3d(31230,10,-28760),new ShadowVector3d(31231.3,11,-28762.7),new ShadowVector3d(31225.9,9,-28770.1)}){
                    clipmap.Update(anchor,Light);
                    ShadowVector2d window=clipmap.WindowPosition(level,point-anchor);
                    ref readonly var l=ref clipmap.GetLevel(level);
                    long pageX=l.WindowX+(long)Math.Floor(window.X),pageY=l.WindowY+(long)Math.Floor(window.Y);
                    if(firstX==null){firstX=pageX;firstY=pageY;}
                    Assert.That(pageX,Is.EqualTo(firstX),$"段{level}");
                    Assert.That(pageY,Is.EqualTo(firstY),$"段{level}");
                }
            }
        }

        [Test]
        public void TheCameraIsNearTheCenterOfEveryLevelWindow(){
            var clipmap=new OmniVirtualShadowClipmap(in Settings);
            clipmap.Update(new ShadowVector3d(-20000.25,3,15000.5),Light);
            for(int level=0;level<Settings.Levels;level++){
                ShadowVector2d window=clipmap.WindowPosition(level,new ShadowVector3d(0,0,0));
                double center=Settings.PagesPerAxis/2;
                Assert.That(window.X,Is.InRange(center,center+1),$"段{level}");
                Assert.That(window.Y,Is.InRange(center,center+1),$"段{level}");
            }
        }

        [Test]
        public void TheLevelMatrixMapsTheWindowToClipSpace(){
            //段の行列は、窓の左下を (-1, -1)、右上を (1, 1) に写す(GPU は xy で窓の位置を引く)
            var clipmap=new OmniVirtualShadowClipmap(in Settings);
            clipmap.Update(new ShadowVector3d(1000.5,20,-3000.25),Light);
            foreach(int level in new[]{0,5,12}){
                ref readonly var l=ref clipmap.GetLevel(level);
                Matrix4x4 vp=clipmap.LevelViewProjection(level);
                var r=clipmap.Right;var u=clipmap.Up;
                ShadowVector3d corner=r*(l.Left+l.Size*0.25)+u*(l.Bottom+l.Size*0.75);
                Vector4 clip=vp*new Vector4((float)corner.X,(float)corner.Y,(float)corner.Z,1);
                Assert.That(clip.x,Is.EqualTo(-0.5f).Within(1e-4f),$"段{level}");
                Assert.That(clip.y,Is.EqualTo(0.5f).Within(1e-4f),$"段{level}");
                ShadowVector2d window=clipmap.WindowPosition(level,corner);
                Assert.That(window.X,Is.EqualTo(Settings.PagesPerAxis*0.25).Within(1e-6));
                Assert.That(window.Y,Is.EqualTo(Settings.PagesPerAxis*0.75).Within(1e-6));
            }
        }

        [Test]
        public void TheLevelHasAboutOneTexelPerPixel(){
            double texel0=Settings.Texel(0);
            Assert.That(OmniVirtualShadowClipmap.SelectLevel(in Settings,texel0*0.5),Is.EqualTo(0));
            Assert.That(OmniVirtualShadowClipmap.SelectLevel(in Settings,texel0*1.9),Is.EqualTo(0));
            Assert.That(OmniVirtualShadowClipmap.SelectLevel(in Settings,texel0*2.1),Is.EqualTo(1));
            Assert.That(OmniVirtualShadowClipmap.SelectLevel(in Settings,texel0*1e9),Is.EqualTo(Settings.Levels-1));
            for(int level=0;level<Settings.Levels;level++){
                //選んだ段の 1 テクセルは、画素の大きさ以下で、その半分より大きい(1〜2 テクセル/画素)
                double pixel=Settings.Texel(level)*1.5;
                int chosen=OmniVirtualShadowClipmap.SelectLevel(in Settings,pixel);
                Assert.That(chosen,Is.EqualTo(level));
                Assert.That(Settings.Texel(chosen),Is.LessThanOrEqualTo(pixel));
            }
            //段 0 は 1 テクセル 0.5 mm、最も粗い段の半幅は約 131 km
            Assert.That(texel0,Is.EqualTo(8.0/16384).Within(1e-12));
            Assert.That(Settings.HalfExtent(Settings.Levels-1),Is.EqualTo(131072));
        }

        [Test]
        public void PagesAreAllocatedCoarseFirstWithinTheBudget(){
            var settings=new OmniVirtualShadowSettings(4,4,8,16,4,3,100);
            var cache=new OmniVirtualShadowPageCache(in settings);
            long[] wx={100,200,300,400},wy={-5,-6,-7,-8};
            uint[] bits=new uint[(settings.Levels*settings.PagesPerLevel+31)/32];
            Set(bits,settings,0,1,1);Set(bits,settings,1,2,2);Set(bits,settings,3,0,0);Set(bits,settings,2,7,7);
            cache.SetRequests(bits,wx,wy);
            var plan=cache.Plan();
            Assert.That(plan.Count,Is.EqualTo(3),"1 フレームの上限");
            Assert.That(plan[0].Key.Level,Is.EqualTo(3));
            Assert.That(plan[1].Key.Level,Is.EqualTo(2));
            Assert.That(plan[2].Key.Level,Is.EqualTo(1));
            Assert.That(plan[0].Key.X,Is.EqualTo(400));
            Assert.That(cache.PendingCount,Is.EqualTo(1));
            cache.MarkRendered();
            var table=new uint[settings.Levels*settings.PagesPerLevel];
            cache.BuildTable(table,wx,wy);
            Assert.That(table[3*settings.PagesPerLevel+0],Is.EqualTo((uint)plan[0].Slot+1));
            Assert.That(table[0*settings.PagesPerLevel+1*settings.PagesPerAxis+1],Is.EqualTo(0u),"まだ描いていないページは載せない");
            //次のフレームで残りを描く
            var next=cache.Plan();
            Assert.That(next.Count,Is.EqualTo(1));
            Assert.That(next[0].Key.Level,Is.EqualTo(0));
            cache.MarkRendered();
            Assert.That(cache.PendingCount,Is.EqualTo(0));
        }

        [Test]
        public void OldPagesAreEvictedWhenTheAtlasIsFull(){
            var settings=new OmniVirtualShadowSettings(2,4,8,16,2,8,100);
            var cache=new OmniVirtualShadowPageCache(in settings);
            long[] wx={0,0},wy={0,0};
            uint[] bits=new uint[(settings.Levels*settings.PagesPerLevel+31)/32];
            for(int i=0;i<4;i++){Set(bits,settings,0,i,0);}
            cache.SetRequests(bits,wx,wy);
            Assert.That(cache.Plan().Count,Is.EqualTo(4));cache.MarkRendered();
            //置き場は 4 ページ。別の 2 ページを要求すると、要求されなくなったページから外す
            Array.Clear(bits,0,bits.Length);
            Set(bits,settings,0,0,0);Set(bits,settings,0,0,1);Set(bits,settings,0,1,1);
            cache.SetRequests(bits,wx,wy);
            var plan=cache.Plan();
            Assert.That(plan.Count,Is.EqualTo(2));
            cache.MarkRendered();
            Assert.That(cache.UsedSlots,Is.EqualTo(4));
            Assert.That(cache.TryGetSlot(new OmniVirtualShadowPageCache.PageKey(0,0,0),out _),Is.True,"今も要求されているページは外さない");
        }

        [Test]
        public void ALightChangeRedrawsPagesButKeepsUsingThem(){
            var settings=new OmniVirtualShadowSettings(2,4,8,16,4,8,100);
            var cache=new OmniVirtualShadowPageCache(in settings);
            long[] wx={0,0},wy={0,0};
            uint[] bits=new uint[(settings.Levels*settings.PagesPerLevel+31)/32];
            Set(bits,settings,1,3,3);
            cache.SetRequests(bits,wx,wy);
            cache.Plan();cache.MarkRendered();
            cache.MarkAllStale();
            var table=new uint[settings.Levels*settings.PagesPerLevel];
            cache.BuildTable(table,wx,wy);
            Assert.That(table[settings.PagesPerLevel+3*settings.PagesPerAxis+3],Is.Not.EqualTo(0u),"古いページも描き直すまで使う");
            var plan=cache.Plan();
            Assert.That(plan.Count,Is.EqualTo(1),"古いページを描き直す");
            cache.MarkRendered();
            Assert.That(cache.Plan().Count,Is.EqualTo(0));
            cache.Clear();
            cache.BuildTable(table,wx,wy);
            Assert.That(Array.TrueForAll(table,v=>v==0),Is.True,"原点が動いたら全部捨てる");
        }

        [Test]
        public void OnlyPagesThatWereDrawnBecomeUsable(){
            //計画に入れたが描かなかったページ(今の窓の外など)は、ページ表に載せない(置き場の古い中身を影に使わない)
            var settings=new OmniVirtualShadowSettings(2,4,8,16,4,8,100);
            var cache=new OmniVirtualShadowPageCache(in settings);
            long[] wx={0,0},wy={0,0};
            uint[] bits=new uint[(settings.Levels*settings.PagesPerLevel+31)/32];
            Set(bits,settings,0,1,1);Set(bits,settings,0,2,2);
            cache.SetRequests(bits,wx,wy);
            var plan=cache.Plan();
            Assert.That(plan.Count,Is.EqualTo(2));
            var drawn=new System.Collections.Generic.List<OmniVirtualShadowPageCache.RenderRequest>{plan[0]};
            var skipped=plan[1];
            cache.MarkRendered(drawn);
            var table=new uint[settings.Levels*settings.PagesPerLevel];
            cache.BuildTable(table,wx,wy);
            int used=0;foreach(uint v in table){if(v!=0){used++;}}
            Assert.That(used,Is.EqualTo(1));
            Assert.That(cache.IsRendered(skipped.Slot),Is.False);
            //描かなかったページは、次の計画でもう一度描く対象になる
            var next=cache.Plan();
            Assert.That(next.Count,Is.EqualTo(1));
            Assert.That(next[0].Key,Is.EqualTo(skipped.Key));
        }

        [Test]
        public void LevelBiasCoarsensWhenPagesOverflowAndReturnsWhenRoomy(){
            //画面が要るページが置き場に入りきらないときは粗くし、十分に空いたら戻す(1 段細かくするとページは約 4 倍)
            Assert.That(OmniVirtualShadowsFeature.NextLevelBias(0,13000,4096,4),Is.EqualTo(1));
            Assert.That(OmniVirtualShadowsFeature.NextLevelBias(4,13000,4096,4),Is.EqualTo(4),"上限を超えない");
            Assert.That(OmniVirtualShadowsFeature.MaximumLevelBias,Is.EqualTo(2),"粗くするのは 2 段まで(テクセル 4 倍)");
            Assert.That(OmniVirtualShadowsFeature.NextLevelBias(2,13000,4096,OmniVirtualShadowsFeature.MaximumLevelBias),Is.EqualTo(2));
            Assert.That(OmniVirtualShadowsFeature.NextLevelBias(1,3000,4096,4),Is.EqualTo(1),"戻すと入りきらない量なら保つ");
            Assert.That(OmniVirtualShadowsFeature.NextLevelBias(1,500,4096,4),Is.EqualTo(0));
            Assert.That(OmniVirtualShadowsFeature.NextLevelBias(0,500,4096,4),Is.EqualTo(0));
        }

        [Test]
        public void LatticeAnchorSplitsIntoChunkAndLocalPosition(){
            //カメラの Logical の位置を、区画の番号と区画の中の位置に分ける。地球と月の距離でも 1 mm 未満の精度を保ち、遠すぎれば使わない
            Assert.That(OmniVirtualShadowsFeature.TrySplitLattice(376292304.2871,out long chunk,out double local),Is.True);
            Assert.That(chunk*OmniVirtualShadowsFeature.LatticeChunkMeters+local,Is.EqualTo(376292304.2871).Within(1e-6));
            Assert.That(local,Is.InRange(0.0,OmniVirtualShadowsFeature.LatticeChunkMeters));
            Assert.That(OmniVirtualShadowsFeature.TrySplitLattice(-0.5,out chunk,out local),Is.True);
            Assert.That(chunk,Is.EqualTo(-1));
            Assert.That(local,Is.EqualTo(65535.5).Within(1e-9));
            //同じ区画の中で 1 m 動けば、区画の中の位置も 1 m 動く(格子がカメラと一緒に動かない)
            OmniVirtualShadowsFeature.TrySplitLattice(1000.25,out long c1,out double l1);
            OmniVirtualShadowsFeature.TrySplitLattice(1001.25,out long c2,out double l2);
            Assert.That(c2,Is.EqualTo(c1));
            Assert.That(l2-l1,Is.EqualTo(1.0).Within(1e-9));
            Assert.That(OmniVirtualShadowsFeature.TrySplitLattice(1.0e13,out _,out _),Is.False);
            Assert.That(OmniVirtualShadowsFeature.TrySplitLattice(double.NaN,out _,out _),Is.False);
        }

        [Test]
        public void MovedCasterRangeMarksOnlyOverlappingPagesStale(){
            //動いた物の範囲(光の座標、m)に重なるページだけが「古い」になり、次の計画で描き直される。離れたページは描き直さない
            var settings=new OmniVirtualShadowSettings(2,4,8,16,4,8,100);
            var cache=new OmniVirtualShadowPageCache(in settings);
            long[] wx={0,0},wy={0,0};
            uint[] bits=new uint[(settings.Levels*settings.PagesPerLevel+31)/32];
            Set(bits,settings,0,1,1);Set(bits,settings,0,5,5);Set(bits,settings,1,0,0);
            cache.SetRequests(bits,wx,wy);
            cache.Plan();cache.MarkRendered();
            Assert.That(cache.Plan().Count,Is.EqualTo(0));
            //段 0 のページの 1 辺 = 16 テクセル × (8 m ÷ 128 テクセル) = 1 m。段 1 は 2 m。ページ (1,1) の中の小さい箱
            double page0=settings.PageTexels*settings.Texel(0);
            Assert.That(cache.MarkStale(1.2*page0,1.4*page0,1.2*page0,1.4*page0),Is.EqualTo(2),"段 0 の (1,1) と、同じ場所を覆う段 1 の (0,0)");
            var plan=cache.Plan();
            Assert.That(plan.Count,Is.EqualTo(2));
            foreach(var request in plan){Assert.That(request.Key,Is.Not.EqualTo(new OmniVirtualShadowPageCache.PageKey(0,5,5)));}
            cache.MarkRendered();
            //接しているだけ(重ならない)範囲は古くしない
            Assert.That(cache.MarkStale(2*page0,3*page0,6*page0,7*page0),Is.EqualTo(0));
        }

        [Test]
        public void MostlyMissingPagesAreAllPlannedInOneFrame(){
            //起動直後など、要求の半分以上がまだ無いときは、1 フレームの上限(4)を外して全部描く。揃った後は上限に戻る
            var settings=new OmniVirtualShadowSettings(2,4,8,16,4,4,100);
            var cache=new OmniVirtualShadowPageCache(in settings);
            long[] wx={0,0},wy={0,0};
            uint[] bits=new uint[(settings.Levels*settings.PagesPerLevel+31)/32];
            for(int i=0;i<10;i++){Set(bits,settings,0,i%8,i/8);}
            cache.SetRequests(bits,wx,wy);
            Assert.That(cache.Plan(0,false).Count,Is.EqualTo(4),"オフなら上限まで");
            cache.Clear();
            cache.SetRequests(bits,wx,wy);
            Assert.That(cache.Plan(0,true).Count,Is.EqualTo(10));
            Assert.That(cache.LastPlanBurst,Is.True);
            cache.MarkRendered();
            //10 枚が描画済みで、新しく 5 枚(半分未満)が加わる: 上限(4)まで
            for(int i=10;i<15;i++){Set(bits,settings,0,i%8,i/8);}
            cache.SetRequests(bits,wx,wy);
            Assert.That(cache.Plan(0,true).Count,Is.EqualTo(4));
            Assert.That(cache.LastPlanBurst,Is.False);
            //光の向きが変わって全部が「古い」になっただけでは、上限は外れない
            cache.MarkRendered();
            cache.MarkAllStale();
            Assert.That(cache.Plan(0,true).Count,Is.LessThanOrEqualTo(4));
        }

        [Test]
        public void TilesHoldEveryPlannedPageExactlyOnce(){
            //タイル(同じ段の 16×16 ページ)にまとめても、どのページもちょうど 1 回入る。段と格子をまたがない(負の番号でも)
            var plan=new List<OmniVirtualShadowPageCache.RenderRequest>();
            int slot=0;
            foreach(int level in new[]{0,3}){
                foreach(long x in new long[]{-17,-16,-1,0,15,16,40}){
                    foreach(long y in new long[]{-33,-1,0,31}){plan.Add(new OmniVirtualShadowPageCache.RenderRequest(new OmniVirtualShadowPageCache.PageKey(level,x,y),slot++));}
                }
            }
            var sorted=new List<OmniVirtualShadowPageCache.RenderRequest>();
            var tiles=new List<OmniVirtualShadowTiles.Tile>();
            OmniVirtualShadowTiles.Group(plan,16,sorted,tiles);
            Assert.That(sorted.Count,Is.EqualTo(plan.Count));
            var seen=new HashSet<int>();
            int total=0;
            foreach(var tile in tiles){
                total+=tile.Count;
                for(int i=tile.Start;i<tile.Start+tile.Count;i++){
                    var key=sorted[i].Key;
                    Assert.That(key.Level,Is.EqualTo(tile.Level));
                    long localX=key.X-tile.X*16,localY=key.Y-tile.Y*16;
                    Assert.That(localX,Is.InRange(0,15));
                    Assert.That(localY,Is.InRange(0,15));
                    Assert.That(seen.Add(sorted[i].Slot),Is.True);
                }
            }
            Assert.That(total,Is.EqualTo(plan.Count));
            Assert.That(OmniVirtualShadowTiles.FloorDivide(-1,16),Is.EqualTo(-1));
            Assert.That(OmniVirtualShadowTiles.FloorDivide(-16,16),Is.EqualTo(-1));
            Assert.That(OmniVirtualShadowTiles.FloorDivide(-17,16),Is.EqualTo(-2));
        }

        [Test]
        public void RequestedPagesAreRedrawnOldestFirst(){
            //動く物の影のため、要求されている描画済みのページを、描いてから長いものから順に描き直す
            var settings=new OmniVirtualShadowSettings(2,4,8,16,4,8,100);
            var cache=new OmniVirtualShadowPageCache(in settings);
            long[] wx={0,0},wy={0,0};
            uint[] bits=new uint[(settings.Levels*settings.PagesPerLevel+31)/32];
            Set(bits,settings,0,1,1);
            cache.SetRequests(bits,wx,wy);
            cache.Plan(2);cache.MarkRendered();
            Set(bits,settings,0,2,2);Set(bits,settings,0,3,3);
            cache.SetRequests(bits,wx,wy);
            var second=cache.Plan(1);
            //新しい 2 枚と、描き直しの 1 枚(最初に描いたページ)
            Assert.That(second.Count,Is.EqualTo(3));
            Assert.That(second[2].Key,Is.EqualTo(new OmniVirtualShadowPageCache.PageKey(0,1,1)));
            cache.MarkRendered();
            //描き直しの予算が 0 なら、描画済みのページは描かない
            Assert.That(cache.Plan(0).Count,Is.EqualTo(0));
            //描き直しの予算の分だけ、描画済みのページを描く
            var third=cache.Plan(2);
            Assert.That(third.Count,Is.EqualTo(2));
        }

        private static void Set(uint[] bits,in OmniVirtualShadowSettings settings,int level,int x,int y){
            int bit=level*settings.PagesPerLevel+y*settings.PagesPerAxis+x;
            bits[bit>>5]|=1u<<(bit&31);
        }
    }
}
