using System;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Tests{
    /// <summary>
    /// 仮想シャドウマップ(Docs/Plans/VirtualShadowMaps.md)の CPU の計算: 段の窓とページの格子、段の選び方、段の行列、ページの割り当て。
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
            Assert.That(OmniVirtualShadowsFeature.NextLevelBias(1,3000,4096,4),Is.EqualTo(1),"戻すと入りきらない量なら保つ");
            Assert.That(OmniVirtualShadowsFeature.NextLevelBias(1,500,4096,4),Is.EqualTo(0));
            Assert.That(OmniVirtualShadowsFeature.NextLevelBias(0,500,4096,4),Is.EqualTo(0));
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
