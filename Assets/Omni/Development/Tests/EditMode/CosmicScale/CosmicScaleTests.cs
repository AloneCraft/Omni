using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.CosmicScale.Editor;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// CosmicScale デモの外から見える性質を固定します: 梯子（直径比 2〜10 倍・単調・出典）、配置（重ならない・中心が横一直線・原点 = 天の川・入れ子）、
    /// カメラの軌道（主役が主画面の中央で高さの約 90% の大きさ、カメラが天体の中に入らない、距離は単調に増える）、文言（日英・英語は ASCII）。
    /// </summary>
    public sealed class CosmicScaleTests{
        /// <summary>
        /// 先頭は鉄原子 → ヘモグロビン（鉄を持つ分子）→ 赤血球 → 砂粒 → ゴルフボール、サッカーボール、次が月で、そこから先は直径比 2〜10 倍で単調に大きくなります。
        /// 意図した跳び（ユーザーの判断）: 小さい側は比 2〜10 倍を超える跳びを含み（ヘモグロビン → 赤血球は約 1,200 倍）、
        /// ボールから月は 100 万倍を超える（現実の大きさから超巨大な月へ移る衝撃）。
        /// </summary>
        [Test]
        public void LadderGrowsInVisibleSize(){
            IReadOnlyList<CosmicEntry> all=CosmicCatalog.All;
            Assert.That(all.Count,Is.GreaterThanOrEqualTo(30));
            Assert.That(all[0].Id,Is.EqualTo("Proton"),"先頭は陽子");
            Assert.That(all[1].Id,Is.EqualTo("FeNucleus"),"次が鉄の原子核");
            Assert.That(all[2].Id,Is.EqualTo("FeAtom"),"その次が鉄原子");
            Assert.That(all[all.Count-1].Id,Is.EqualTo("ObservableUniverse"));
            int golf=CosmicCatalog.IndexOf("GolfBall"),soccer=CosmicCatalog.IndexOf("SoccerBall"),neutron=CosmicCatalog.IndexOf("PSRJ0740"),moon=CosmicCatalog.IndexOf("Moon");
            Assert.That(soccer,Is.EqualTo(golf+1));
            int accreting=CosmicCatalog.IndexOf("SAXJ1808");
            Assert.That(neutron,Is.EqualTo(soccer+1),"サッカーボール → 中性子星");
            Assert.That(accreting,Is.EqualTo(neutron+1),"中性子星 → 降着中の中性子星（円盤）");
            Assert.That(moon,Is.EqualTo(accreting+1),"降着中の中性子星 → 月");
            // 見た目の直径（明るい降着円盤のあるブラックホールは円盤、ほかのブラックホールは黒い影）の小さい順
            // （2026-10-05 のユーザーの判断。隣の段との比の範囲は決めない）。
            for(int i=1;i<all.Count;i++){
                Assert.That(all[i].DisplayDiameterMeters,Is.GreaterThan(all[i-1].DisplayDiameterMeters),all[i-1].Id+" -> "+all[i].Id);
            }
            // いて座A* の影はアルデバランより少し大きいので、アルデバランの次に並びます（地平面ならずっと小さい）。
            Assert.That(CosmicCatalog.IndexOf("SgrA"),Is.EqualTo(CosmicCatalog.IndexOf("Aldebaran")+1));
        }

        /// <summary>
        /// 原子の段（u = 0〜1）でも、カメラの向きは再生位置に沿って滑らかに変わります（0.0005 刻みで 1 歩の回転が 0.05° 以下）。
        /// カメラの位置は Logical の格子に丸まり、丸めた位置から注視点へ向け直すので、格子が注視点までの距離に比べて粗いと
        /// 向きが格子をまたぐたびに跳び、背景（月の壁の縁）がガタガタに動きます（Q95.32 の 0.23 nm では 15 nm 先の原子で約 0.9°）。
        /// </summary>
        [Test]
        public void CameraTurnsSmoothlyAtTheSmallestStages(){
            CosmicLayout layout=CosmicLayout.Default;
            var previous=new CosmicShotState(CosmicCatalog.Count);
            var current=new CosmicShotState(CosmicCatalog.Count);
            const double step=0.0005;
            CosmicShot.Evaluate(layout,0,previous);
            double worst=0,worstU=0,total=0;
            int steps=0;
            // 陽子・原子核・原子の段（u = 0〜3）。
            for(double u=step;u<=3.0+1e-9;u+=step){
                CosmicShot.Evaluate(layout,u,current);
                double angle=Quaternion.Angle(previous.CameraRotation,current.CameraRotation);
                total+=angle;steps++;
                if(angle>worst){worst=angle;worstU=u;}
                (previous,current)=(current,previous);
            }
            Assert.That(worst,Is.LessThanOrEqualTo(0.05),$"worst step {worst:F4} deg at u={worstU:F4}, mean {total/steps:F5} deg");
        }

        /// <summary>
        /// 論理 near: 小さい物の段では near を面の手前に収まるよう小さくし（View Scale M = Camera の Near 0.3 ÷ 論理 near が上がる）、
        /// サッカーボールの段以降はずっと既定（3 cm、M = 10）のままです（4 cm 以上の物は面までが十分遠く、既定のまま）。
        /// </summary>
        [Test]
        public void LogicalNearShrinksForSmallBodiesAndStaysDefaultFromTheSoccerBall(){
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            int soccer=CosmicCatalog.IndexOf("SoccerBall");
            for(int i=0;i<soccer;i++){
                // 面までが 4 cm 以上ある段（ゴルフボール）は既定のままでよい。
                if(CosmicCatalog.All[i].DiameterMeters>=0.04){continue;}
                CosmicShot.Evaluate(layout,i,state);
                Assert.That(state.LogicalNear,Is.LessThan(CosmicShot.DefaultLogicalNear),CosmicCatalog.All[i].Id);
                Assert.That(0.3/state.LogicalNear,Is.GreaterThan(10),CosmicCatalog.All[i].Id+" の M");
            }
            for(double u=soccer;u<=CosmicShot.MaxU;u+=0.05){
                CosmicShot.Evaluate(layout,u,state);
                Assert.That(state.LogicalNear,Is.EqualTo(CosmicShot.DefaultLogicalNear),"u="+u.ToString("0.00"));
            }
        }

        /// <summary>
        /// どの段も、主カメラは縦の画角 <see cref="CosmicShot.VerticalFovDegrees"/> のまま（望遠なし）で、枠取りで収めた球の輪郭が画面の高さの
        /// <see cref="CosmicShot.FillFraction"/> を占めます。Logical が Q95.32（刻み 0.23 nm）だったころは、原子の段でカメラを 15 nm 離して画角を
        /// 約 1° まで絞っていました（望遠）。Q95.96（刻み 2^-96 m）では原子の大きさでも刻みが十分細かいので、ふつうの画角で近づきます。
        /// </summary>
        [Test]
        public void EveryStageKeepsTheFullFieldOfViewAndTheFraming(){
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            double tanFull=Math.Tan(CosmicShot.VerticalFovDegrees*Math.PI/360);
            for(double u=0;u<=CosmicShot.MaxU;u+=0.01){
                CosmicShot.Evaluate(layout,u,state);
                Assert.That(state.TanHalfFov,Is.EqualTo(tanFull).Within(1e-12),"画角 u="+u.ToString("0.00"));
                // 枠取りで収めた球（半径 r = 距離 × sin(枠取りの角)）の輪郭が、画面の高さの FillFraction を占める。
                double r=state.Distance*Math.Sin(Math.Atan(CosmicShot.FillFraction*tanFull));
                Assert.That(Math.Tan(Math.Asin(r/state.Distance))/state.TanHalfFov,Is.EqualTo(CosmicShot.FillFraction).Within(1e-9),"構図 u="+u.ToString("0.00"));
            }
        }

        /// <summary>
        /// 論理 near の平面は、並びのどの物を包む球にも食い込みません（下限に当たる場合を除く）。距離は物を包む球の面まで、
        /// 余裕は <see cref="CosmicShot.NearClearanceFraction"/>。カメラは一続きに動くので、論理 near も段の間で飛びません
        /// （大きな比を後退する区間で最も速く、u の 0.01 あたり 0.29（約 34%）。カメラが次の大きい物の面へ近づく所では、near が面までの距離に追従する。
        /// 0.4 を超える変化は飛びとみなす）。
        /// </summary>
        /// <summary>
        /// 論理 near の平面は、主画面（俯瞰を表示中の上半分。縦横比 <see cref="CosmicShot.MaxMainAspect"/>）に写る物の面を切りません。
        /// near は描画空間（距離を F(d) = log2(1 + d·M) へ縮めた空間）の平面なので、視線から外れた方向ほど近くまで切れます。
        /// 並びの近くの物の、カメラに向いた面の点のうち主画面に入るものが、F(距離)·cos θ ≥ F(論理 near) を満たすことを調べます
        /// （砂粒の段の横のゴルフボールの手前が切れ、穴から後ろのサッカーボールと月が見えていた）。
        /// </summary>
        [Test]
        public void LogicalNearPlaneNeverCutsABodyInTheMainView(){
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            double nearMapped=Math.Log(1+CosmicShot.CameraNear,2);
            for(double u=0;u<=CosmicShot.MaxU;u+=0.01){
                CosmicShot.Evaluate(layout,u,state);
                if(state.LogicalNear<=CosmicShot.MinLogicalNear){continue;}
                double m=CosmicShot.CameraNear/state.LogicalNear;
                double tanV=state.TanHalfFov,tanH=tanV*CosmicShot.MaxMainAspect;
                Quaternion inverse=Quaternion.Inverse(state.CameraRotation);
                int center=(int)Math.Round(u);
                for(int k=Math.Max(0,center-1);k<=Math.Min(CosmicCatalog.Count-1,center+2);k++){
                    if(!CosmicCatalog.All[k].IsRowLike){continue;}
                    CosmicVector toCenter=CosmicVector.Rotate(inverse,CosmicMath.Difference(layout[k].Center,state.CameraPosition));
                    double radius=layout[k].VisualRadius;
                    // 中空の物（鉄原子: 殻の線と電子の点）は球の面を持たないので調べません。
                    if(CosmicCatalog.All[k].Hollow){continue;}
                    for(int a=0;a<48;a++){
                        for(int b=1;b<24;b++){
                            double theta=Math.PI*b/24,phi=2*Math.PI*a/48;
                            var normal=new CosmicVector(Math.Sin(theta)*Math.Cos(phi),Math.Cos(theta),Math.Sin(theta)*Math.Sin(phi));
                            CosmicVector p=toCenter+normal*radius;
                            if(p.Z<=0||normal.X*p.X+normal.Y*p.Y+normal.Z*p.Z>=0){continue;}
                            if(Math.Abs(p.X/p.Z)>tanH||Math.Abs(p.Y/p.Z)>tanV){continue;}
                            double d=p.Length;
                            Assert.That(Math.Log(1+m*d,2)*p.Z/d,Is.GreaterThanOrEqualTo(nearMapped),"u="+u.ToString("0.00")+" "+CosmicCatalog.All[k].Id);
                        }
                    }
                }
            }
        }

        [Test]
        public void LogicalNearPlaneStaysOutsideEveryRowBodyAndChangesSmoothly(){
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            double previousLog=double.NaN;
            for(double u=0;u<=CosmicShot.MaxU;u+=0.01){
                CosmicShot.Evaluate(layout,u,state);
                for(int k=0;k<CosmicCatalog.Count;k++){
                    CosmicEntry entry=CosmicCatalog.All[k];
                    if(!entry.IsRowLike){continue;}
                    CosmicVector offset=CosmicMath.Difference(state.CameraPosition,layout[k].Center);
                    // 中空の物（鉄原子）は中心までの距離（論理 near と同じ扱い）。
                    double surface=entry.Hollow?offset.Length:entry.SurfaceDistance(offset);
                    if(state.LogicalNear<=CosmicShot.MinLogicalNear||!(surface>0)){continue;}
                    Assert.That(state.LogicalNear,Is.LessThanOrEqualTo(CosmicShot.NearClearanceFraction*surface*1.0000001),"u="+u.ToString("0.00")+" "+entry.Id);
                }
                double current=Math.Log(state.LogicalNear);
                if(!double.IsNaN(previousLog)&&Math.Abs(current-previousLog)>=0.4){
                    string Describe(double at){
                        CosmicShot.Evaluate(layout,at,state);
                        var text=new System.Text.StringBuilder("u="+at.ToString("0.000")+" N="+state.LogicalNear.ToString("G4")+" distance="+state.Distance.ToString("G4"));
                        for(int k=0;k<CosmicCatalog.Count&&k<9;k++){
                            text.Append(" "+CosmicCatalog.All[k].Id+"="+CosmicCatalog.All[k].SurfaceDistance(CosmicMath.Difference(state.CameraPosition,layout[k].Center)).ToString("G4"));
                        }
                        return text.ToString();
                    }
                    Assert.Fail("論理 near が飛んだ: "+Describe(u-0.01)+" | "+Describe(u));
                }
                previousLog=current;
            }
        }

        /// <summary>
        /// 不透明の天体（惑星・ガス惑星・恒星）はシェーダーの既定の描画順のまま（半透明の順へ入れると Depth Priming の深度の前処理から外れ、
        /// BRG で描かれなくなった）。ブラックホールは大きいものから先に描く。
        /// </summary>
        [Test]
        public void OpaqueBodiesKeepDefaultQueueAndBlackHolesDrawLargestFirst(){
            int previousQueue=int.MinValue;double previousDiameter=double.MaxValue;
            foreach(CosmicEntry entry in CosmicCatalog.All.Where(e=>CosmicScaleLooks.ShaderOf(e)==CosmicShaderKind.BlackHole).OrderByDescending(e=>e.DiameterMeters)){
                CosmicLook look=CosmicScaleLooks.For(entry);
                Assert.That(look.RenderQueue,Is.GreaterThan(previousQueue),entry.Id);
                Assert.That(entry.DiameterMeters,Is.LessThanOrEqualTo(previousDiameter),entry.Id);
                previousQueue=look.RenderQueue;previousDiameter=entry.DiameterMeters;
            }
            foreach(CosmicEntry entry in CosmicCatalog.All){
                CosmicShaderKind kind=CosmicScaleLooks.ShaderOf(entry);
                if(kind==CosmicShaderKind.Planet||kind==CosmicShaderKind.GasGiant||kind==CosmicShaderKind.Star){
                    Assert.That(CosmicScaleLooks.For(entry).RenderQueue,Is.EqualTo(0),entry.Id);
                }
            }
        }

        /// <summary>焼いた3次元密度のスラブは体積の天体だけに対応し、番号が重ならず、atlas の数に収まります。</summary>
        [Test]
        public void VolumeAtlasSlabsMatchVolumeEntries(){
            var codes=new HashSet<int>();
            int nebulae=0,galaxies=0;
            foreach(CosmicVolumeAtlas.Slab slab in CosmicVolumeAtlas.All){
                CosmicEntry entry=CosmicCatalog.Find(slab.Id);
                Assert.That(entry,Is.Not.Null,slab.Id);
                Assert.That(CosmicScaleLooks.ShaderOf(entry),Is.EqualTo(CosmicShaderKind.Volume),slab.Id);
                Assert.That(codes.Add(slab.Code),Is.True,slab.Id);
                Assert.That(CosmicVolumeAtlas.CodeOf(slab.Id),Is.EqualTo(slab.Code),slab.Id);
                if(slab.Galaxy){galaxies++;Assert.That(slab.Index,Is.LessThan(CosmicVolumeAtlas.GalaxySlabs),slab.Id);}
                else{nebulae++;Assert.That(slab.Index,Is.LessThan(CosmicVolumeAtlas.NebulaSlabs),slab.Id);}
            }
            Assert.That(nebulae,Is.EqualTo(CosmicVolumeAtlas.NebulaSlabs));
            Assert.That(galaxies,Is.EqualTo(CosmicVolumeAtlas.GalaxySlabs));
        }

        /// <summary>
        /// 画像のガイド（開発用の CosmicGuideLibrary）は、どれも出典の表示とライセンスの2行を持ちます（CC BY 4.0 の表示義務。
        /// 出典の無いガイドは CosmicVolumeAtlas が使わないが、置き忘れを検出する）。ガイドは星雲のスラブにだけ置けます。
        /// ガイドは Resources に置きません（ガイドを使わない CosmicHierarchy の Player にも入ったため）。
        /// </summary>
        [Test]
        public void EveryImageGuideHasACredit(){
            Assert.That(Resources.LoadAll<Texture2D>("CosmicScaleGuides"),Is.Empty,"ガイドを Resources に置かない");
            CosmicGuideLibrary library=CosmicGuideLibrary.Find();
            if(library==null){Assert.Ignore("画像のガイドがありません（配布物の構成）。");}
            foreach(CosmicGuideLibrary.Entry entry in library.Entries){
                Assert.That(entry.Guide,Is.Not.Null,entry.Id);
                Assert.That(entry.Credit,Is.Not.Null,entry.Id);
                string[] lines=entry.Credit.text.Replace("\r","").Split('\n');
                Assert.That(lines.Length,Is.GreaterThanOrEqualTo(2),entry.Id);
                Assert.That(lines[0].Trim(),Is.Not.Empty,entry.Id);
                Assert.That(lines[1].Trim(),Is.Not.Empty,entry.Id);
                Assert.That(CosmicVolumeAtlas.All.Any(s=>s.Id==entry.Id&&!s.Galaxy),Is.True,entry.Id);
            }
        }

        /// <summary>
        /// 星雲の星の一覧（CSV）の読み込み: 列は名前で探し（make_guides.py の余分な列は無視）、星 k は 2 画素
        /// （(px, py, z, 乱数) と (r, g, b, 0)）で行 k / StarsPerRow に並びます。z の列が無いか |z| > 1.5 の星は 9（模型の密度から奥行きを選ぶ）、
        /// 読めない行は飛ばし、星の数は上限で止めます。乱数は星雲のシードと星の番号で決まり [0, 1) です。
        /// gaia の列が foreground・background の星（Gaia の距離で星雲より手前・奥）は使わず、member・nodistance・unmatched は使います。
        /// </summary>
        [Test]
        public void NebulaStarListsAreReadIntoTexelPairs(){
            string csv="x,y,px,py,r,g,b,peak,z\n"+
                       "1,2,0.5,-0.25,1e-4,2e-4,3e-4,0.9,0.1\n"+
                       "3,4,-0.75,0.125,4e-5,5e-5,6e-5,0.5,\n"+
                       "bad,line\n"+
                       "5,6,0.0,0.0,1e-6,1e-6,1e-6,0.1,7\n";
            var texels=new Color[CosmicVolumeAtlas.StarsPerRow*2*2];
            int count=CosmicVolumeAtlas.WriteStars(csv,texels,113);
            Assert.That(count,Is.EqualTo(3));
            Assert.That(texels[0].r,Is.EqualTo(0.5f));Assert.That(texels[0].g,Is.EqualTo(-0.25f));Assert.That(texels[0].b,Is.EqualTo(0.1f));
            Assert.That(texels[1],Is.EqualTo(new Color(1e-4f,2e-4f,3e-4f,0)));
            Assert.That(texels[2].r,Is.EqualTo(-0.75f));Assert.That(texels[2].b,Is.EqualTo(9f),"z が空の星は模型から選ぶ");
            Assert.That(texels[4].b,Is.EqualTo(9f),"|z| > 1.5 の星は模型から選ぶ");
            Assert.That(texels[0].a,Is.EqualTo(CosmicVolumeAtlas.StarRandom(113,0)));
            for(int k=0;k<1000;k++){float u=CosmicVolumeAtlas.StarRandom(113,k);Assert.That(u,Is.GreaterThanOrEqualTo(0f).And.LessThan(1f));}
            Assert.That(CosmicVolumeAtlas.StarRandom(113,1),Is.Not.EqualTo(CosmicVolumeAtlas.StarRandom(113,2)));
            // 2 行目へ折り返し、上限で止まる。
            var many=new System.Text.StringBuilder("px,py,r,g,b\n");
            for(int k=0;k<CosmicVolumeAtlas.StarsPerRow+10;k++){many.Append(FormattableString.Invariant($"{k*0.001f},0,1,1,1\n"));}
            var small=new Color[CosmicVolumeAtlas.StarsPerRow*2+4];
            Assert.That(CosmicVolumeAtlas.WriteStars(many.ToString(),small,1),Is.EqualTo(CosmicVolumeAtlas.StarsPerRow+2));
            Assert.That(small[CosmicVolumeAtlas.StarsPerRow*2].r,Is.EqualTo(CosmicVolumeAtlas.StarsPerRow*0.001f).Within(1e-6f));
            Assert.That(CosmicVolumeAtlas.WriteStars("x,y\n1,2\n",small,1),Is.EqualTo(0),"必須の列が無い");
            string members="px,py,r,g,b,gaia\n0.1,0,1,1,1,member\n0.2,0,1,1,1,foreground\n0.3,0,1,1,1,background\n0.4,0,1,1,1,unmatched\n0.5,0,1,1,1,nodistance\n0.6,0,1,1,1,\n";
            var kept=new Color[16];
            Assert.That(CosmicVolumeAtlas.WriteStars(members,kept,1),Is.EqualTo(4),"手前・奥の星は使わない");
            Assert.That(kept[2].r,Is.EqualTo(0.4f),"手前・奥の星を飛ばして詰める");
        }

        /// <summary>
        /// 描画の品質: 実時間は体積の歩数の倍率 1（global が未設定でも 1）、録画の間だけ <see cref="CosmicRenderQuality.RecordingStepScale"/> 倍で、
        /// 録画を終えると 1 に戻ります（CosmicScaleRecording が切り替える）。
        /// </summary>
        [Test]
        public void RecordingQualityRaisesTheVolumeStepsOnlyWhileRecording(){
            bool was=CosmicRenderQuality.Recording;
            try{
                CosmicRenderQuality.SetRecording(false);
                Assert.That(CosmicRenderQuality.StepScale,Is.EqualTo(1f),"実時間");
                CosmicRenderQuality.SetRecording(true);
                Assert.That(CosmicRenderQuality.StepScale,Is.EqualTo(CosmicRenderQuality.RecordingStepScale),"録画");
                Assert.That(CosmicRenderQuality.RecordingStepScale,Is.GreaterThan(1f));
                CosmicRenderQuality.SetRecording(false);
                Assert.That(CosmicRenderQuality.StepScale,Is.EqualTo(1f),"録画の後");
            }finally{
                CosmicRenderQuality.SetRecording(was);
            }
        }

        /// <summary>
        /// 配布物（画像のガイドが無い）の手続きの星: 同じ模型とシードからは同じ星になり、明るい順で、画像の面の円の中にあり、
        /// 主な星（惑星状星雲の中心星など）は決めた奥行きにあります。黒体の色は熱いほど青く、成分の和は 1 です。
        /// </summary>
        [Test]
        public void ProceduralNebulaStarsAreDeterministicSortedAndInsideTheImage(){
            for(int model=1;model<=7;model++){
                var parameters=CosmicNebulaProceduralStars.For(model);
                var a=new Color[CosmicVolumeAtlas.MaxStars*2];var b=new Color[CosmicVolumeAtlas.MaxStars*2];
                int count=CosmicNebulaProceduralStars.Write(model,101+model,a);
                Assert.That(CosmicNebulaProceduralStars.Write(model,101+model,b),Is.EqualTo(count),"模型 "+model);
                Assert.That(count,Is.EqualTo(Math.Min(parameters.Count,CosmicVolumeAtlas.MaxStars)).And.GreaterThan(0),"模型 "+model);
                float previous=float.MaxValue;
                bool keyFound=float.IsNaN(parameters.Key.z);
                for(int k=0;k<count;k++){
                    Assert.That(a[k*2],Is.EqualTo(b[k*2]),"同じシードなら同じ星");
                    Color place=a[k*2],flux=a[k*2+1];
                    Assert.That(new Vector2(place.r,place.g).magnitude,Is.LessThanOrEqualTo(1.0001f),"画像の面の円の中");
                    Assert.That(flux.r,Is.GreaterThanOrEqualTo(0f));Assert.That(flux.g,Is.GreaterThanOrEqualTo(0f));Assert.That(flux.b,Is.GreaterThanOrEqualTo(0f));
                    float total=flux.r+flux.g+flux.b;
                    Assert.That(total,Is.LessThanOrEqualTo(previous*(1+1e-5f)),"明るい順");
                    previous=total;
                    if(place.b<1.5f){
                        Assert.That(place.b,Is.EqualTo(parameters.Key.z),"主な星の奥行き");
                        keyFound=true;
                    }else{
                        Assert.That(place.b,Is.EqualTo(9f),"ほかの星は模型から奥行きを選ぶ");
                        Assert.That(total,Is.InRange(CosmicNebulaProceduralStars.MinimumFlux*0.999f,CosmicNebulaProceduralStars.MaximumFlux*1.001f));
                    }
                }
                Assert.That(keyFound,Is.True,"模型 "+model+" の主な星");
            }
            Vector3 sun=CosmicNebulaProceduralStars.BlackbodyColor(5800),hot=CosmicNebulaProceduralStars.BlackbodyColor(30000),cool=CosmicNebulaProceduralStars.BlackbodyColor(3500);
            Assert.That(sun.x+sun.y+sun.z,Is.EqualTo(1f).Within(1e-5f));
            Assert.That(hot.z,Is.GreaterThan(hot.x),"熱い星は青い");Assert.That(cool.x,Is.GreaterThan(cool.z),"冷たい星は赤い");
        }

        /// <summary>
        /// 配布物（画像のガイドが無い）では、形の模型がある 7 つの星雲すべてを、模型から作った手続きのガイドで描きます（立体の経路）。
        /// ガイドの平均の明るさは画像のガイド（最大の成分の平均 0.05〜0.19）と同じ程度で、空でも真っ白でもありません。GPU（compute）で焼くので、
        /// compute が使えない環境では確かめません。
        /// </summary>
        [Test]
        public void ProceduralGuidesCoverEveryModeledNebulaWithImageLikeBrightness(){
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("compute shader が使えません。");}
            var bake=UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Omni/Demos/CosmicScale/Shaders/CosmicVolumeBake.compute");
            Assert.That(bake,Is.Not.Null);
            bool prefer=CosmicVolumeAtlas.PreferProceduralGuides;
            try{
                CosmicVolumeAtlas.PreferProceduralGuides=true;
                CosmicVolumeAtlas.Release();
                CosmicVolumeAtlas.EnsureBaked(bake);
                Assert.That(CosmicVolumeAtlas.ProceduralGuidesActive,Is.True,"手続きのガイドを作った");
                RenderTexture guide=CosmicVolumeAtlas.ProceduralGuide;
                const int level=4;
                int size=guide.width>>level;
                var flat=new RenderTexture(size,size,0,guide.format,RenderTextureReadWrite.Linear);
                var read=new Texture2D(size,size,TextureFormat.RGBA32,false,true);
                try{
                    foreach(CosmicVolumeAtlas.Slab slab in CosmicVolumeAtlas.All){
                        if(slab.Galaxy||CosmicVolumeAtlas.ModelOf(slab.Id)==0){continue;}
                        Assert.That(CosmicVolumeAtlas.GuidedMask&(1<<slab.Index),Is.Not.Zero,slab.Id+" はガイドで描く");
                        Graphics.CopyTexture(guide,slab.Index,level,flat,0,0);
                        RenderTexture previous=RenderTexture.active;
                        RenderTexture.active=flat;
                        read.ReadPixels(new Rect(0,0,size,size),0,0);read.Apply(false);
                        RenderTexture.active=previous;
                        double mean=0;
                        foreach(Color c in read.GetPixels()){float m=Mathf.Max(c.r,Mathf.Max(c.g,c.b));mean+=m*m;}
                        mean/=size*size;
                        Assert.That(mean,Is.InRange(0.03,0.3),slab.Id+" の平均の明るさ（ミップ "+level+"）");
                    }
                }finally{
                    flat.Release();UnityEngine.Object.DestroyImmediate(flat);UnityEngine.Object.DestroyImmediate(read);
                }
            }finally{
                CosmicVolumeAtlas.PreferProceduralGuides=prefer;
                CosmicVolumeAtlas.Release();
            }
        }

        /// <summary>
        /// 開発用の星の一覧は Gaia と照合済み（gaia の列がある）で、主な星（z を固定した中心星・パルサー・R136・トラペジウム）は
        /// どれも星雲の仲間として描かれます（手前・奥と判定されて消えていない）。
        /// </summary>
        [Test]
        public void KeyNebulaStarsAreGaiaMembers(){
            CosmicGuideLibrary library=CosmicGuideLibrary.Find();
            if(library==null){Assert.Ignore("画像のガイドがありません（配布物の構成）。");}
            int keys=0;
            foreach(CosmicVolumeAtlas.Slab slab in CosmicVolumeAtlas.All){
                if(slab.Galaxy||CosmicVolumeAtlas.ModelOf(slab.Id)==0||!library.TryGetStars(slab.Id,out TextAsset stars)){continue;}
                string[] lines=stars.text.Replace("\r","").Split('\n');
                string[] header=lines[0].Split(',');
                int z=Array.IndexOf(header,"z"),gaia=Array.IndexOf(header,"gaia");
                Assert.That(gaia,Is.GreaterThanOrEqualTo(0),slab.Id+" は Gaia と照合済み");
                for(int line=1;line<lines.Length;line++){
                    string[] cells=lines[line].Split(',');
                    if(cells.Length<header.Length||z<0||cells[z].Length==0){continue;}
                    keys++;
                    Assert.That(cells[gaia],Is.Not.EqualTo("foreground").And.Not.EqualTo("background"),slab.Id+" の主な星");
                }
            }
            Assert.That(keys,Is.EqualTo(6),"中心星 3・かにのパルサー・トラペジウム・R136");
        }

        /// <summary>
        /// 形の模型がある星雲は、どれも星の一覧（開発用の CosmicGuideLibrary）を持ち、星の位置はガイドの面の中（-1..1）、光の総量は 0 以上で、
        /// 数は上限以内です（上限を超えると暗い星から落ちる。明るい順に並んでいること）。
        /// </summary>
        [Test]
        public void EveryModeledNebulaHasAStarList(){
            CosmicGuideLibrary library=CosmicGuideLibrary.Find();
            if(library==null){Assert.Ignore("画像のガイドがありません（配布物の構成）。");}
            foreach(CosmicVolumeAtlas.Slab slab in CosmicVolumeAtlas.All){
                if(slab.Galaxy||CosmicVolumeAtlas.ModelOf(slab.Id)==0){continue;}
                Assert.That(library.TryGetStars(slab.Id,out TextAsset stars),Is.True,slab.Id);
                var texels=new Color[CosmicVolumeAtlas.MaxStars*2];
                int count=CosmicVolumeAtlas.WriteStars(stars.text,texels,slab.Seed);
                Assert.That(count,Is.GreaterThan(0).And.LessThanOrEqualTo(CosmicVolumeAtlas.MaxStars),slab.Id);
                float previous=float.MaxValue;
                for(int k=0;k<count;k++){
                    Color place=texels[k*2],flux=texels[k*2+1];
                    Assert.That(Mathf.Abs(place.r),Is.LessThanOrEqualTo(1f),slab.Id);Assert.That(Mathf.Abs(place.g),Is.LessThanOrEqualTo(1f),slab.Id);
                    Assert.That(flux.r,Is.GreaterThanOrEqualTo(0f));Assert.That(flux.g,Is.GreaterThanOrEqualTo(0f));Assert.That(flux.b,Is.GreaterThanOrEqualTo(0f));
                    float total=flux.r+flux.g+flux.b;
                    Assert.That(total,Is.LessThanOrEqualTo(previous*(1+1e-5f)),slab.Id+" は明るい順");
                    previous=total;
                }
            }
        }

        /// <summary>
        /// 入れ子の段: 原子核は原子の中心にあり、陽子は原子核の模型の中の、u = 0 のカメラに向いた側でいちばん外の陽子です
        /// （カメラは陽子の前から後退して原子核全体を見せ、そのまま原子の殻の外まで下がる。2026-10-05 のユーザーの判断）。
        /// </summary>
        [Test]
        public void NestedStagesSitInsideTheirContainers(){
            CosmicLayout layout=CosmicLayout.Default;
            int proton=CosmicCatalog.IndexOf("Proton"),nucleus=CosmicCatalog.IndexOf("FeNucleus"),atom=CosmicCatalog.IndexOf("FeAtom");
            Assert.That(CosmicCatalog.All[proton].Phase,Is.EqualTo(CosmicPhase.Nested));
            Assert.That(CosmicCatalog.All[nucleus].Phase,Is.EqualTo(CosmicPhase.Nested));
            Assert.That(layout[nucleus].Center,Is.EqualTo(layout[atom].Center),"原子核は原子の中心");
            CosmicVector offset=CosmicMath.Difference(layout[proton].Center,layout[nucleus].Center);
            Assert.That(offset.Length+layout[proton].VisualRadius,Is.LessThanOrEqualTo(CosmicNucleusModel.OuterRadiusMeters*1.0001),"陽子は原子核の模型の中");
            Assert.That(CosmicNucleusModel.IsProton(CosmicNucleusModel.StageProtonIndex),Is.True);
            // u = 0 のカメラは原子核の外にいて、陽子は原子核の中心よりカメラの側にあります。
            var state=new CosmicShotState(CosmicCatalog.Count);
            CosmicShot.Evaluate(layout,0,state);
            CosmicVector camera=CosmicMath.Difference(state.CameraPosition,layout[nucleus].Center);
            Assert.That(camera.Length,Is.GreaterThan(CosmicNucleusModel.OuterRadiusMeters),"カメラは原子核の外");
            Assert.That(camera.X*offset.X+camera.Y*offset.Y+camera.Z*offset.Z,Is.GreaterThan(0),"陽子はカメラの側");
        }

        /// <summary>
        /// 鉄 56 の原子核の模型: 陽子 26 個と中性子 30 個。核子の球（陽子の電荷半径）は重ならず、外側の半径はカタログの原子核の半径（1.2 fm × A^(1/3)）に近い。
        /// </summary>
        [Test]
        public void NucleusModelHas26ProtonsAnd30NeutronsWithoutOverlap(){
            int protons=0;
            for(int i=0;i<CosmicNucleusModel.NucleonCount;i++){if(CosmicNucleusModel.IsProton(i)){protons++;}}
            Assert.That(protons,Is.EqualTo(26));
            Assert.That(CosmicNucleusModel.Positions.Count-protons,Is.EqualTo(30));
            double closest=double.PositiveInfinity;
            for(int i=0;i<CosmicNucleusModel.NucleonCount;i++){
                for(int j=i+1;j<CosmicNucleusModel.NucleonCount;j++){
                    closest=Math.Min(closest,(CosmicNucleusModel.Positions[i]-CosmicNucleusModel.Positions[j]).Length);
                }
            }
            Assert.That(closest,Is.GreaterThanOrEqualTo(2*CosmicNucleusModel.NucleonRadiusMeters),"核子の球は重ならない");
            Assert.That(CosmicNucleusModel.OuterRadiusMeters,Is.EqualTo(CosmicCatalog.Find("FeNucleus").RadiusMeters).Within(CosmicCatalog.Find("FeNucleus").RadiusMeters*0.15));
        }

        [Test]
        public void RequestedBodiesAreOnTheLadderInOrder(){
            string[] required={"Proton","FeNucleus","FeAtom","Hemoglobin","RedBloodCell","SandGrain","GolfBall","SoccerBall","Moon","Earth","Jupiter","Sun","SgrA","Betelgeuse","TON618","MilkyWay","ObservableUniverse"};
            int last=-1;
            foreach(string id in required){
                int index=CosmicCatalog.IndexOf(id);
                Assert.That(index,Is.GreaterThan(last),id);
                last=index;
            }
        }

        [Test]
        public void EntriesHaveUniqueIdsSourcesAndBilingualText(){
            Assert.That(CosmicCatalog.All.Select(e=>e.Id).Distinct().Count(),Is.EqualTo(CosmicCatalog.Count));
            foreach(CosmicEntry entry in CosmicCatalog.All){
                Assert.That(entry.Source,Is.Not.Empty,entry.Id);
                Assert.That(entry.NameJa,Is.Not.Empty,entry.Id);
                Assert.That(entry.FactJa,Is.Not.Empty,entry.Id);
                Assert.That(IsAscii(entry.NameEn)&&IsAscii(entry.FactEn),Is.True,"英語の文字列は ASCII だけ（Web の組込みフォントで欠けない）: "+entry.Id);
                Assert.That(entry.Extent,Is.GreaterThanOrEqualTo(1.0),entry.Id);
                Assert.DoesNotThrow(()=>CosmicScaleLooks.For(entry),entry.Id);
            }
        }

        /// <summary>
        /// 梯子のクエーサー型だけレンズを広げます（2026-10-06 のユーザーの判断 A）: 境界の球は見た目の広がり × 3、厳密に曲げる範囲は × 1.5、
        /// _CosmicP3 = (広げた印 1, 描画の順位, 俯瞰と選択の当たりで縮める比 0.5, 0)。ほかの段と、CosmicEvents・Shader Graph の見本が使う
        /// <see cref="CosmicScaleLooks.For"/> は変えません。描画の順位は材質の renderQueue − 2950 と一致し（レンズの値の添字）、
        /// Scene の物体の大きさ（<see cref="CosmicScaleDirector.LensObjectScaleMeters"/>）は材質の境界の球（P0.x）の 2 Rs 倍と一致します。
        /// </summary>
        [Test]
        public void LadderQuasarsWidenTheLensWithoutChangingTheSharedLook(){
            foreach(CosmicEntry entry in CosmicCatalog.All){
                CosmicLook shared=CosmicScaleLooks.For(entry),ladder=CosmicScaleLooks.ForLadder(entry);
                if(CosmicLayout.HasWideLens(entry)){
                    Assert.That(shared.P0.x,Is.EqualTo((float)entry.Extent*CosmicScaleLooks.BlackHoleLensScale).Within(1e-4f),entry.Id+" の共有の境界の球");
                    Assert.That(shared.P2.w,Is.EqualTo(CosmicScaleLooks.BlackHoleExactLensRadius),entry.Id+" の共有の core");
                    Assert.That(shared.P3,Is.EqualTo(Vector4.zero),entry.Id+" の共有の P3");
                    Assert.That(ladder.P0.x,Is.EqualTo((float)(entry.Extent*CosmicLayout.WideLensScale)).Within(1e-4f),entry.Id+" の梯子の境界の球");
                    Assert.That(ladder.P2.w,Is.EqualTo((float)(entry.Extent*CosmicLayout.WideLensCoreScale)).Within(1e-4f),entry.Id+" の梯子の core");
                    Assert.That(ladder.P3,Is.EqualTo(new Vector4(1,CosmicLayout.LensDrawRank(entry),0.5f,0)),entry.Id+" の梯子の P3");
                }else{
                    Assert.That(new[]{ladder.P0,ladder.P1,ladder.P2,ladder.P3},Is.EqualTo(new[]{shared.P0,shared.P1,shared.P2,shared.P3}),entry.Id+" は共有と同じ");
                }
                Assert.That(ladder.RenderQueue,Is.EqualTo(shared.RenderQueue),entry.Id+" の描画順");
                if(entry.Lensing){
                    Assert.That(shared.RenderQueue,Is.EqualTo(2950+CosmicLayout.LensDrawRank(entry)),entry.Id+" の描画の順位");
                    double rs=entry.DiameterMeters*0.5;
                    if(entry.Kind==CosmicKind.BlackHole){
                        Assert.That(CosmicScaleDirector.LensObjectScaleMeters(entry)/(2*rs),Is.EqualTo((double)ladder.P0.x).Within(1e-4*ladder.P0.x),entry.Id+" の物体の大きさと境界の球");
                    }
                }else{
                    Assert.That(CosmicLayout.LensDrawRank(entry),Is.EqualTo(-1),entry.Id);
                }
            }
            Assert.That(CosmicCatalog.All.Count(e=>e.Lensing),Is.LessThanOrEqualTo(CosmicScaleDirector.MaxLensGuards),"レンズの天体の数");
        }

        /// <summary>
        /// 広げたレンズは、先に描いた天体のレンズが曲げる光線（その中心への最接近距離が境界の 0.85 倍未満）では星空を置き換えません
        /// （<see cref="CosmicScaleDirector.LensGuardScale"/>、シェーダーの CosmicLensGuardScale と同じ式）。
        /// ・主役の段（u = その天体）では、主役自身の中心と円盤の縁（外縁の 1.1 倍）の向きの光線を抑えない（主役のレンズが消えない）。
        /// ・M87 の段では、M87 の中心への光線を、後に描くはくちょう座A は置き換えない（主役の M87 の像を消さない）。
        /// ・相手が表示されていない（重み 0）ときは抑えない。抑える倍率は u について連続（0.01 段で 0.25 以下の変化）。
        /// </summary>
        [Test]
        public void WideLensesKeepTheEarlierLensesAndTheirOwnBending(){
            CosmicLayout layout=CosmicLayout.Default;
            Vector4[] neighbors=CosmicScaleDirector.LensNeighbors(layout),fades=new Vector4[CosmicScaleDirector.MaxLensGuards];
            var state=new CosmicShotState(CosmicCatalog.Count);
            var problems=new List<string>();
            foreach(CosmicEntry wide in CosmicCatalog.All.Where(CosmicLayout.HasWideLens)){
                int index=CosmicCatalog.IndexOf(wide.Id),rank=CosmicLayout.LensDrawRank(wide);
                // 主役の段と前後 0.5 段: 主役自身の中心と円盤の縁の向き。
                float previous=-1;
                for(double u=index-0.5;u<=index+0.5+1e-9;u+=0.01){
                    CosmicShot.Evaluate(layout,u,state);
                    CosmicScaleDirector.WriteLensFades(state,fades);
                    Vector3 eye=CosmicScaleDirector.ToLensUnits(wide,CosmicMath.Difference(state.CameraPosition,layout[index].Center));
                    float scale=CosmicScaleDirector.LensGuardScale(neighbors,fades,rank,eye,(-eye).normalized);
                    if(Math.Abs(u-index)<1e-6){
                        // 円盤の縁（物体空間で外縁 50 Rs の 1.1 倍 = 境界 150 Rs の球の半径 0.5 に対して 0.5 × 55/150）の 8 方向。
                        float edge=0.5f*(float)(1.1*wide.Extent/(wide.Extent*CosmicLayout.WideLensScale));
                        for(int k=0;k<8;k++){
                            double a=2*Math.PI*k/8;
                            Vector3 target=CosmicVector.Rotate(layout[index].Rotation,new CosmicVector(Math.Cos(a)*edge,0,Math.Sin(a)*edge)).ToVector3();
                            float s=CosmicScaleDirector.LensGuardScale(neighbors,fades,rank,eye,(target-eye).normalized);
                            if(s<0.999f){problems.Add($"{wide.Id} の主役の段で円盤の縁の向き {k} が抑えられた {s}");}
                        }
                        if(scale<0.999f){problems.Add($"{wide.Id} の主役の段で中心の向きが抑えられた {scale}");}
                    }
                    if(previous>=0&&Math.Abs(scale-previous)>0.25f){problems.Add($"{wide.Id} u={u:0.00} の倍率が跳んだ {previous}→{scale}");}
                    previous=scale;
                }
            }
            // M87 の段: はくちょう座A（後に描く広げたレンズ）は、M87 の中心への光線を置き換えない。
            int m87=CosmicCatalog.IndexOf("M87"),cygnus=CosmicCatalog.IndexOf("CygnusA");
            CosmicShot.Evaluate(layout,m87,state);
            CosmicScaleDirector.WriteLensFades(state,fades);
            Assert.That(state.Fade[cygnus],Is.GreaterThan(0f),"M87 の段で、はくちょう座A は次の天体として出ている");
            Vector3 eyeCygnus=CosmicScaleDirector.ToLensUnits(CosmicCatalog.All[cygnus],CosmicMath.Difference(state.CameraPosition,layout[cygnus].Center));
            Vector3 m87Center=CosmicScaleDirector.ToLensUnits(CosmicCatalog.All[cygnus],CosmicMath.Difference(layout[m87].Center,layout[cygnus].Center));
            Assert.That(CosmicScaleDirector.LensGuardScale(neighbors,fades,CosmicLayout.LensDrawRank(CosmicCatalog.All[cygnus]),eyeCygnus,(m87Center-eyeCygnus).normalized),
                Is.EqualTo(0f).Within(1e-6f),"M87 の中心への光線");
            // 相手が表示されていなければ抑えない。
            var hidden=new Vector4[CosmicScaleDirector.MaxLensGuards];
            Assert.That(CosmicScaleDirector.LensGuardScale(neighbors,hidden,CosmicLayout.LensDrawRank(CosmicCatalog.All[cygnus]),eyeCygnus,(m87Center-eyeCygnus).normalized),Is.EqualTo(1f));
            Assert.That(problems.Take(20),Is.Empty);
        }

        /// <summary>
        /// ブラックホールの見た目の直径は黒い影（地平面の √27/2 倍）、クエーサー型の 3 つ（はくちょう座A・OJ 287・TON 618）は明るい降着円盤
        /// （外縁は影の約 20 倍）の直径で、大きさの表示は地平面と影（と円盤）を出します。円盤のあるものは見た目の広がりも円盤の外縁で、
        /// 共有の見た目（<see cref="CosmicScaleLooks.For"/>）のレンズの境界の球（材質の P0.x）は見た目の広がり × BlackHoleLensScale です
        /// （梯子のクエーサー型の広げたレンズは LadderQuasarsWidenTheLensWithoutChangingTheSharedLook）。
        /// 中性子星は半径が光子球（1.5 Rs）より外で表面が見え、見かけの半径は R/√(1 − Rs/R)（PSR J0740+6620 で約 1.4 R）です。
        /// </summary>
        [Test]
        public void BlackHolesShowTheShadowAndNeutronStarsShowTheirSurface(){
            foreach(CosmicEntry entry in CosmicCatalog.All.Where(e=>e.Kind==CosmicKind.BlackHole)){
                string size=CosmicStrings.EntrySize(entry);
                Assert.That(size,Does.Contain(CosmicStrings.Size(entry.NominalDiameterMeters)),entry.Id);
                Assert.That(size,Does.Contain(CosmicStrings.Size(entry.NominalDiameterMeters*CosmicCatalog.ShadowPerHorizon)),entry.Id);
                CosmicLook holeLook=CosmicScaleLooks.For(entry);
                Assert.That(holeLook.P0.x,Is.EqualTo((float)entry.Extent*CosmicScaleLooks.BlackHoleLensScale).Within(1e-4f),entry.Id+" の境界の球");
                if(entry.HasBrightDisk){
                    Assert.That(entry.DisplayDiameterMeters/entry.DiameterMeters,Is.EqualTo(CosmicCatalog.QuasarDiskOuterRs).Within(1e-9),entry.Id+" は円盤の直径");
                    Assert.That(entry.Extent,Is.EqualTo(entry.DiskOuterRadii),entry.Id);
                    Assert.That(holeLook.P0.z,Is.EqualTo((float)entry.DiskOuterRadii),entry.Id+" の円盤の外縁");
                    Assert.That(holeLook.P0.w,Is.EqualTo(0f),entry.Id+" は体積の円盤（mode 0）");
                    Assert.That(size,Does.Contain(CosmicStrings.Size(entry.NominalDiameterMeters*entry.DiskOuterRadii)),entry.Id);
                }else{
                    Assert.That(entry.DisplayDiameterMeters/entry.DiameterMeters,Is.EqualTo(Math.Sqrt(27.0)/2.0).Within(1e-9),entry.Id);
                }
            }
            Assert.That(CosmicCatalog.All.Where(e=>e.Kind==CosmicKind.BlackHole&&e.HasBrightDisk).Select(e=>e.Id),Is.EquivalentTo(new[]{"CygnusA","OJ287","TON618"}),"クエーサー型の 3 つ");
            Assert.That(CosmicCatalog.QuasarDiskOuterRs/CosmicCatalog.ShadowPerHorizon,Is.InRange(18.0,22.0),"円盤の外縁は影の約 20 倍");
            Assert.That(CosmicCatalog.Find("SgrA").DisplayDiameterMeters,Is.GreaterThan(CosmicCatalog.Find("Aldebaran").DiameterMeters));
            CosmicEntry neutron=CosmicCatalog.Find("PSRJ0740");
            Assert.That(neutron.Kind,Is.EqualTo(CosmicKind.NeutronStar));
            double rs=CosmicCatalog.SchwarzschildRadiusMeters(neutron.MassSolar);
            Assert.That(rs,Is.EqualTo(6144).Within(10),"2GM/c²（2.08 太陽質量）");
            Assert.That(neutron.RadiusMeters/rs,Is.GreaterThan(1.5),"光子球より外（表面が見える）");
            Assert.That(CosmicShot.NeutronStarApparentRadius(neutron),Is.EqualTo(1.0/Math.Sqrt(1.0-rs/neutron.RadiusMeters)).Within(1e-9));
            Assert.That(CosmicShot.NeutronStarApparentRadius(neutron),Is.InRange(1.35,1.45));
            CosmicLook look=CosmicScaleLooks.For(neutron);
            Assert.That(look.Shader,Is.EqualTo(CosmicShaderKind.BlackHole));
            Assert.That(look.P0.w,Is.EqualTo(3f),"mode 3");
            Assert.That(look.P0.y,Is.EqualTo((float)(neutron.RadiusMeters/rs)).Within(1e-4f),"表面の半径（Rs）");
            Assert.That(look.P0.x,Is.GreaterThan(look.P0.y*2f),"境界の球は表面より十分外");
        }

        /// <summary>
        /// 中性子星の効果（2026-10-06 のユーザーの判断）: PSR J0740+6620 はパルサーのビーム（ジェットの物体の mode 4）と閃光と磁力線、
        /// 降着中の SAX J1808.4−3658 は降着円盤（星の半径の 50 倍まで）と磁極へ落ちる流れ。どちらも速い自転で赤道がふくらみ
        /// （扁平率 o = Ω̄²(1.030x − 0.788)、AlGendy と Morsink 2014。実際の大きさ）、自転の表示上の周期は 2 秒です。
        /// </summary>
        [Test]
        public void NeutronStarsSpinBulgeAndShowTheirMagneticFields(){
            CosmicEntry pulsar=CosmicCatalog.Find("PSRJ0740"),accreting=CosmicCatalog.Find("SAXJ1808");
            Assert.That(accreting.Kind,Is.EqualTo(CosmicKind.NeutronStar));
            Assert.That(CosmicCatalog.NeutronStarOblateness(pulsar),Is.InRange(0.015,0.020),"PSR J0740+6620（2.08 太陽質量、2.89 ms）");
            Assert.That(CosmicCatalog.NeutronStarOblateness(accreting),Is.InRange(0.028,0.034),"SAX J1808.4−3658（1.5 太陽質量、401 Hz）");
            Assert.That(pulsar.HasBrightDisk,Is.False);
            Assert.That(accreting.HasBrightDisk,Is.True);
            Assert.That(accreting.Extent,Is.EqualTo(CosmicCatalog.AccretingNeutronStarDiskOuterRadii));
            Assert.That(accreting.DisplayDiameterMeters,Is.EqualTo(accreting.DiameterMeters*CosmicCatalog.AccretingNeutronStarDiskOuterRadii).Within(1e-6));
            Assert.That(CosmicStrings.EntrySize(accreting),Does.Contain(CosmicStrings.Size(accreting.NominalDiameterMeters*accreting.DiskOuterRadii)));
            Assert.That(CosmicStrings.NeutronStarCaption(pulsar),Does.Contain("2.9"),"実際の自転の周期 ms");
            Assert.That(CosmicStrings.NeutronStarCaption(accreting),Does.Contain("2.5"),"実際の自転の周期 ms");
            foreach(CosmicEntry entry in new[]{pulsar,accreting}){
                CosmicLook look=CosmicScaleLooks.For(entry);
                double rs=CosmicCatalog.SchwarzschildRadiusMeters(entry.MassSolar);
                float surface=(float)(entry.RadiusMeters/rs);
                Assert.That(look.P0.w,Is.EqualTo(3f),entry.Id+" は mode 3");
                Assert.That(look.P0.y,Is.EqualTo(surface).Within(1e-4f),entry.Id+" の赤道半径（Rs）");
                Assert.That(look.P1.w,Is.EqualTo(CosmicScaleLooks.NeutronStarDisplayPeriod).And.EqualTo(2f),entry.Id+" の表示上の周期");
                Assert.That(look.P3.x,Is.EqualTo((float)CosmicCatalog.NeutronStarOblateness(entry)).Within(1e-6f),entry.Id+" の扁平率");
                Assert.That(look.P2.x,Is.InRange(0.3f,1.4f),entry.Id+" の磁軸の傾き（ビームと閃光が視線を横切る）");
                Assert.That(look.HasMarks,Is.True,entry.Id+" の磁力線");
                Assert.That(look.MarksP0.x,Is.EqualTo(0.5f/((float)entry.Extent*CosmicScaleLooks.BlackHoleLensScale)).Within(1e-9f),entry.Id+" の星の半径（物体の座標）");
                Assert.That(look.MarksP0.y,Is.EqualTo(look.P1.w),entry.Id+" の磁力線は表面と同じ周期で回る");
                Assert.That(look.MarksP0.z,Is.EqualTo(look.P2.x),entry.Id+" の磁力線は表面と同じ磁軸");
                Assert.That(look.MarksP0.w,Is.EqualTo((float)CosmicShot.NeutronStarApparentRadius(entry)).Within(1e-5f),entry.Id+" の見かけの半径");
            }
            CosmicLook pulsarLook=CosmicScaleLooks.For(pulsar),accretingLook=CosmicScaleLooks.For(accreting);
            Assert.That(pulsarLook.P0.z,Is.EqualTo(0f),"PSR J0740+6620 に円盤は無い");
            Assert.That(pulsarLook.JetLengthRs,Is.EqualTo(CosmicScaleLooks.PulsarBeamLengthRadii),"ビーム");
            Assert.That(pulsarLook.JetP0.w,Is.EqualTo(4f),"ビームは mode 4");
            Assert.That(pulsarLook.JetP3.x,Is.EqualTo(pulsarLook.P2.x),"ビームは表面と同じ磁軸");
            Assert.That(pulsarLook.JetP3.z,Is.EqualTo(pulsarLook.P1.w),"ビームは表面と同じ周期");
            Assert.That(pulsarLook.JetRenderQueue,Is.GreaterThan(pulsarLook.RenderQueue));
            Assert.That(pulsarLook.MarksMesh,Is.EqualTo(CosmicMeshKind.NeutronStarFieldLines));
            float accretingSurface=accretingLook.P0.y;
            Assert.That(accretingLook.P0.z,Is.EqualTo((float)CosmicCatalog.AccretingNeutronStarDiskOuterRadii*accretingSurface).Within(1e-3f),"円盤の外縁（Rs）");
            Assert.That(accretingLook.P3.y,Is.EqualTo(CosmicScaleLooks.AccretingDiskInnerRadii*accretingSurface).Within(1e-4f),"円盤の内縁（Rs）");
            Assert.That(accretingLook.P0.x,Is.GreaterThan(accretingLook.P0.z),"境界の球は円盤を包む");
            Assert.That(accretingLook.JetLengthRs,Is.EqualTo(0f),"SAX J1808.4−3658 に電波のビームは無い");
            Assert.That(accretingLook.MarksMesh,Is.EqualTo(CosmicMeshKind.AccretingFieldLines));
            Assert.That(accretingLook.MarksP1.z,Is.EqualTo(CosmicScaleLooks.AccretingDiskInnerRadii),"磁力線を隠す円盤の内縁（星の半径）");
            Assert.That(accretingLook.MarksP1.w,Is.EqualTo((float)CosmicCatalog.AccretingNeutronStarDiskOuterRadii),"磁力線を隠す円盤の外縁（星の半径）");
        }

        /// <summary>
        /// 恒星の作風（2026-10-06 のユーザーの判断。星ごとに 1 つ）: 太陽・アルデバラン・デネブは縁が強く光る球、ベテルギウスと Stephenson 2-18 は
        /// 金属箔のようなしわ・炎の表面、ポルックスは極端紫外線で見た姿のイメージ（HUD に演出の注記）。表面の P3.y とコロナの P3.x が作風の番号で、
        /// 縁の輝き・模様の動きの速さ・縁のすぐ外の光は正。デネブは青白（青が赤より強い）。
        /// </summary>
        [Test]
        public void StarsHaveTheirStylesRimGlowAndMotion(){
            var expected=new Dictionary<string,CosmicStarStyle>{
                ["Sun"]=CosmicStarStyle.BrightRim,["Aldebaran"]=CosmicStarStyle.BrightRim,["Deneb"]=CosmicStarStyle.BrightRim,
                ["Betelgeuse"]=CosmicStarStyle.Crumpled,["Stephenson2-18"]=CosmicStarStyle.Crumpled,["Pollux"]=CosmicStarStyle.ExtremeUltraviolet,
            };
            foreach(CosmicEntry entry in CosmicCatalog.All){
                if(entry.Kind!=CosmicKind.Star){Assert.That(entry.StarStyle,Is.EqualTo(CosmicStarStyle.Photosphere),entry.Id);continue;}
                Assert.That(expected.ContainsKey(entry.Id),Is.True,entry.Id+" の作風が決まっていない");
                Assert.That(entry.StarStyle,Is.EqualTo(expected[entry.Id]),entry.Id);
                CosmicLook look=CosmicScaleLooks.For(entry);
                Assert.That(look.P3.y,Is.EqualTo((float)(int)entry.StarStyle),entry.Id+" の表面の作風");
                Assert.That(look.CoronaP3.x,Is.EqualTo((float)(int)entry.StarStyle),entry.Id+" のコロナの作風");
                Assert.That(look.P3.z,Is.GreaterThan(0f),entry.Id+" の縁の輝き");
                Assert.That(look.P3.w,Is.GreaterThanOrEqualTo(1f),entry.Id+" の模様の動きの速さ");
                Assert.That(look.CoronaP3.y,Is.GreaterThan(0f),entry.Id+" の縁のすぐ外の光");
                Assert.That(look.P2.y*look.P3.w,Is.GreaterThanOrEqualTo(0.75f),entry.Id+" の模様が段の間に動いて見える速さ");
                Assert.That(look.CoronaP3.w>0f,Is.EqualTo(entry.StarStyle==CosmicStarStyle.Crumpled),entry.Id+" の炎は作風 2 だけ");
            }
            CosmicLook deneb=CosmicScaleLooks.For(CosmicCatalog.Find("Deneb"));
            Assert.That(deneb.P0.z,Is.GreaterThan(deneb.P0.x),"デネブは青白");
            Assert.That(CosmicStrings.Get("caption.euv"),Is.Not.Empty);
        }

        /// <summary>
        /// 磁力線のメッシュ（星の半径 = 1、磁軸 = +Y）: 双極子の線 r = L sin²θ。閉じたループと降着の流れは表面（r = 1）から出て表面へ戻り、
        /// 磁極から外へ出る線は届く範囲で止まります。区間は CosmicMicroMarks の種類 4 です。
        /// </summary>
        [Test]
        public void FieldLinesFollowTheDipoleFromSurfaceToSurface(){
            Mesh mesh=CosmicScaleMeshBuilder.CreateFieldLines("FieldLinesTest",new[]{1.8f,4f},new[]{14f},9f,4,2.2f,8);
            try{
                var starts=new List<Vector3>();var ends=new List<Vector3>();var shape=new List<Vector4>();
                mesh.GetVertices(starts);mesh.GetNormals(ends);mesh.GetUVs(0,shape);
                Assert.That(shape.All(s=>Mathf.Approximately(s.z,4f)),Is.True,"種類 4");
                foreach(Vector3 point in starts.Concat(ends)){
                    Assert.That(point.magnitude,Is.InRange(1f-1e-3f,9f+1e-3f),"表面から届く範囲まで");
                    // 双極子の線の上: r / sin²θ（θ は +Y からの角）が L のどれか。
                    float sin2=1f-(point.y/point.magnitude)*(point.y/point.magnitude);
                    float l=point.magnitude/Mathf.Max(sin2,1e-6f);
                    Assert.That(new[]{1.8f,4f,14f,2.2f}.Any(v=>Mathf.Abs(l-v)<v*1e-3f),Is.True,"L = "+l);
                }
                int onSurface=starts.Concat(ends).Count(p=>Mathf.Abs(p.magnitude-1f)<1e-3f);
                // 閉じたループ（2 本 × 4 方向 + 降着の流れ 8 本）は両端、外へ出る線（1 本 × 4 方向 × 南北）は片端が表面。区間の端は 4 頂点ずつ。
                Assert.That(onSurface,Is.EqualTo(((2*4+8)*2+1*4*2)*2*2),"表面に着く端の数");
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void BlackHoleDiameterIsTheEventHorizon(){
            CosmicEntry sgr=CosmicCatalog.Find("SgrA");
            // 4GM/c² = 太陽質量あたり約 5.906 km、4.297e6 太陽質量で約 2.538e10 m。
            Assert.That(sgr.DiameterMeters,Is.EqualTo(2.538e10).Within(0.001e10));
            Assert.That(CosmicCatalog.Find("Sun").DiameterMeters,Is.EqualTo(1.3914e9).Within(1));
        }

        [Test]
        public void RowEntriesDoNotOverlapAndShareTheCenterLine(){
            CosmicLayout layout=CosmicLayout.Default;
            int anchor=CosmicCatalog.AnchorIndex;
            CosmicVector origin=CosmicMath.Read(layout[anchor].Center);
            Assert.That(origin.Length,Is.EqualTo(0).Within(1e-3),"天の川が Logical の原点");
            var rows=Enumerable.Range(0,CosmicCatalog.Count).Where(i=>CosmicCatalog.All[i].Phase==CosmicPhase.Row).ToArray();
            foreach(int i in rows){
                CosmicVector c=CosmicMath.Read(layout[i].Center);
                // 中心（ピボット）が横一直線（Y = 0）に並ぶ。
                Assert.That(c.Y,Is.EqualTo(0),"中心の高さ: "+CosmicCatalog.All[i].Id);
                Assert.That(c.Z,Is.EqualTo(0),CosmicCatalog.All[i].Id);
            }
            for(int a=0;a<rows.Length;a++){
                for(int b=a+1;b<rows.Length;b++){
                    CosmicVector d=CosmicMath.Difference(layout[rows[b]].Center,layout[rows[a]].Center);
                    // ブラックホールは見た目の広がりの 1.5 倍（共有のレンズの境界の球）どうしも重ならない（梯子のクエーサー型の広げたレンズ 3 倍は隣にかかるが、先に描いた天体のレンズが曲げる光線では置き換えない）。
                    double reach=CosmicLayout.SpacingRadius(CosmicCatalog.All[rows[a]])+CosmicLayout.SpacingRadius(CosmicCatalog.All[rows[b]]);
                    Assert.That(d.Length,Is.GreaterThan(reach),CosmicCatalog.All[rows[a]].Id+" / "+CosmicCatalog.All[rows[b]].Id);
                }
            }
        }

        [Test]
        public void NestedStructuresContainTheMilkyWay(){
            CosmicLayout layout=CosmicLayout.Default;
            foreach(string id in new[]{"LocalSupercluster","Laniakea","ObservableUniverse"}){
                int i=CosmicCatalog.IndexOf(id);
                double distance=CosmicMath.Read(layout[i].Center).Length;
                Assert.That(distance,Is.LessThan(layout[i].Radius),id+" は天の川を含む");
            }
            int universe=CosmicCatalog.IndexOf("ObservableUniverse");
            Assert.That(CosmicMath.Read(layout[universe].Center).Length,Is.EqualTo(0).Within(1),"観測可能な宇宙の中心は観測者");
        }

        [Test]
        public void FocusEntryIsCenteredAtTheFramingSize(){
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            for(int i=0;i<CosmicCatalog.Count;i++){
                // 土星の段は環の上に降りて土星を見上げる特別な撮り方（SaturnStageHoversJustAboveTheRingsWithoutCrossingThem）。
                if(CosmicCatalog.All[i].RingHover){continue;}
                CosmicShot.Evaluate(layout,i,state);
                CosmicLabelPlacement p=CosmicLabelProjection.Project(state.CameraPosition,Quaternion.Inverse(state.CameraRotation),state.TanHalfFov,1920,1080,layout[i].Center,
                    CosmicShot.FrameRadius(CosmicCatalog.All[i]),out _,out _);
                Assert.That(p.Visible,Is.True,CosmicCatalog.All[i].Id);
                Assert.That(Math.Abs(p.X-960),Is.LessThan(20),CosmicCatalog.All[i].Id);
                Assert.That(Math.Abs(p.Y-540),Is.LessThan(20),CosmicCatalog.All[i].Id);
                // 前の段の見た目が大きい（ブラックホールの円盤）ときは後退を優先するので、目標の大きさ以下になります。
                double fill=i==0?CosmicShot.OpeningFillFraction:CosmicShot.FillFraction;
                fill*=CosmicShot.OwnFramingDistance(i)/CosmicShot.FramingDistance(i);
                Assert.That(p.RadiusPixels/540.0,Is.EqualTo(fill).Within(0.06),CosmicCatalog.All[i].Id);
            }
        }

        [Test]
        public void CameraNeverEntersAVisibleBodyAndRetreatsMonotonically(){
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            double previous=0;
            for(double u=0;u<=CosmicShot.MaxU;u+=0.01){
                CosmicShot.Evaluate(layout,u,state);
                Assert.That(state.Distance,Is.GreaterThanOrEqualTo(previous*0.999999),"u="+u);
                previous=state.Distance;
                for(int i=0;i<CosmicCatalog.Count;i++){
                    if(state.Fade[i]<0.01f){continue;}
                    // 入れ子の段を包む物（原子核を包む原子）は、自分が主役になるまでカメラが中にいます（殻の内側から後退して出てくる）。
                    if(i>0&&CosmicCatalog.All[i-1].Phase==CosmicPhase.Nested&&u<i){continue;}
                    double d=CosmicMath.Difference(state.CameraPosition,layout[i].Center).Length;
                    // 環のある天体（土星）は、カメラが環の殻の中（環の面の上）に入ります。本体の外にいることだけを確かめます。
                    if(CosmicCatalog.All[i].RingHover){Assert.That(d,Is.GreaterThan(CosmicCatalog.All[i].RadiusMeters*1.02),"u="+u.ToString("0.00")+" 土星の本体");continue;}
                    // 余裕は見た目の半径の 5% と、注視点までの距離の 10%（軌道が次の天体との間に保つ距離、CosmicShot.NextClearanceFraction）の
                    // 小さい方。冒頭のサッカーボールの段では、月の表面は 0.26 m 先のボールのすぐ横にあり、月の半径の 5%（87 km）は撮影の尺度に合わないため。
                    double margin=Math.Min(layout[i].VisualRadius*0.05,state.Distance*CosmicShot.NextClearanceFraction*0.999);
                    // カメラと中心の位置は Logical の刻み（2^-96 m）の格子に丸めるので、丸めの誤差（最大で刻みの √3 倍）までは許す
                    // （赤血球の手前を通る区間では、余裕の 0.1% が刻みより小さい）。
                    margin-=CosmicMath.Resolution*Math.Sqrt(3);
                    Assert.That(d,Is.GreaterThan(layout[i].VisualRadius+margin),"u="+u.ToString("0.00")+" "+CosmicCatalog.All[i].Id);
                }
            }
        }

        [Test]
        public void NextEntryEntersFromTheEdgeWhileRetreating(){
            // 主役の段では次の段はまだ画面の外か端にあり、次の段の主役の位置では画面の中央にいる（真後ろへの後退で現れる）。
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            for(int i=0;i+1<CosmicCatalog.FirstMapIndex;i++){
                // 入れ子の段の次の段は、今の段を包む物（陽子を含む原子核、原子核を含む原子）なので、端から入ってはきません。
                if(CosmicCatalog.All[i].Phase==CosmicPhase.Nested){continue;}
                CosmicShot.Evaluate(layout,i,state);
                CosmicLabelPlacement next=CosmicLabelProjection.Project(state.CameraPosition,Quaternion.Inverse(state.CameraRotation),state.TanHalfFov,1920,1080,layout[i+1].Center,layout[i+1].Radius,out _,out _);
                Assert.That(!next.Visible||next.X>1920*0.75,Is.True,"u="+i+" で "+CosmicCatalog.All[i+1].Id+" はまだ画面の右端より外");
            }
        }

        /// <summary>
        /// 主役の段では、次の段の天体の一部（姿勢で傾けた赤道・円盤の、見た目の広がりの 0.9 倍の輪。広がりは並べる間隔に使う半径で、
        /// ブラックホールは見た目の広がりの 1.5 倍）が主画面（俯瞰を表示中の上半分）に写ります
        /// （傾いた大きな円盤の手前側がカメラの後ろへ回ると、次の天体が画面に何も写らない。マリン1 が天の川の段でそうなっていた）。
        /// </summary>
        [Test]
        public void NextEntryShowsPartOfItselfInTheMainView(){
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            Rect main=CosmicObserverView.MainRect(true);
            var missing=new List<string>();
            for(int i=0;i+1<CosmicCatalog.FirstMapIndex;i++){
                CosmicShot.Evaluate(layout,i,state);
                double tanV=state.TanHalfFov;
                double tanH=tanV*(16.0/9.0)*(main.width/main.height);
                // 見た目の直径で 12 倍を超える跳びでは、前の段の画角（望遠を含む）に次の物は入らない（次の段へ進む途中で端から入る。
                // NextEntryEntersFromTheEdgeWhileRetreating）。小さい側（原子〜赤血球）と、見た目の大きさの順で生じた跳び
                // （Stephenson 2-18 → M87* の影 約 33 倍、2026-10-05 のユーザーの判断「円盤の大きさで並べ替え」）。
                if(CosmicCatalog.All[i+1].DisplayDiameterMeters/CosmicCatalog.All[i].DisplayDiameterMeters>12){continue;}
                // 次の天体が 2 つ前の段のカメラの主画面の外に置かれる（TwoAheadEntriesAreOutsideTheMainView）ので、大きさの比が大きい次の天体は
                // この段でも画面の右端のすぐ外に縁を置き（外へ余裕 HiddenMarginDegrees）、次の段へ進む途中で端から入ってくる。縁が端から余裕の角の内側なら許す。
                double edgeMargin=(CosmicLayout.HiddenMarginDegrees+1.5)*Math.PI/180;
                CosmicPlacement next=layout[i+1];
                Quaternion inverse=Quaternion.Inverse(state.CameraRotation);
                CosmicVector toCenter=CosmicMath.Difference(next.Center,state.CameraPosition);
                double ring=CosmicLayout.SpacingRadius(CosmicCatalog.All[i+1])*0.9;
                bool seen=false;
                for(int k=0;k<72&&!seen;k++){
                    double t=2*Math.PI*k/72;
                    CosmicVector v=CosmicVector.Rotate(inverse,toCenter+CosmicVector.Rotate(next.Rotation,new CosmicVector(Math.Cos(t)*ring,0,Math.Sin(t)*ring)));
                    seen=v.Z>0&&Math.Abs(v.X/v.Z)<tanH&&Math.Abs(v.Y/v.Z)<tanV;
                }
                if(!seen){
                    // 球の縁が画面の右端のすぐ外（余裕の角の内側）か。
                    CosmicVector center=CosmicVector.Rotate(inverse,toCenter);
                    double radiusNext=CosmicLayout.HiddenRadius(CosmicCatalog.All[i+1]);
                    double angle=Math.Atan2(center.X,center.Z)-Math.Asin(Math.Min(1.0,radiusNext/center.Length));
                    seen=angle<Math.Atan(tanH)+edgeMargin;
                }
                if(!seen){missing.Add("u="+i+" "+CosmicCatalog.All[i+1].Id);}
            }
            Assert.That(missing,Is.Empty);
        }

        /// <summary>
        /// 2 つ以上先の並びの天体は、離れた位置に置かれて、段の主画面（俯瞰の分割中の最も横長の画面）に入りません
        /// （2026-10-06 のユーザーの指示: 先出しのフェードをやめ、配置で隠す）。球が主画面の錐台の左右の面の外にあること（見た目の半径 +
        /// レンズの境界の球）と、次の天体は引き続き見えること（NextEntryShowsPartOfItselfInTheMainView）。
        /// </summary>
        [Test]
        public void HiddenRadiusCoversThePulsarBeam(){
            foreach(CosmicEntry entry in CosmicCatalog.All){
                if(entry.Kind!=CosmicKind.NeutronStar||entry.HasBrightDisk){continue;}
                CosmicLook look=CosmicScaleLooks.For(entry);
                Assert.That(look.JetLengthRs,Is.EqualTo(CosmicLayout.PulsarBeamLengthRadii).Within(1e-6),entry.Id+" のビームの長さ");
                Assert.That(CosmicLayout.HiddenRadius(entry),Is.GreaterThanOrEqualTo(entry.RadiusMeters*look.JetLengthRs),entry.Id);
            }
        }

        /// <summary>
        /// ヘモグロビンの段の主カメラから、4 本の鎖の中心（物体の座標で正四面体の頂点の向き、中心から 0.2）が画面の上で互いに 0.2 以上
        /// 離れて写り、どれも他の鎖の後ろに重ならない（2026-10-06 のユーザーの指摘「4 本の鎖のうち 3 つしか見えない」）。
        /// </summary>
        /// <summary>
        /// ゴルフボールのテクスチャ（2026-10-06 のユーザーの指示）: 印刷は赤道付近（緯度 ±字の高さ）にだけあり、経度の継ぎ目と極に無い。
        /// ノーマルマップは平均がほぼ平ら（ざらつきだけ）で、どの画素も外向き。正距円筒の方向の写像は単位ベクトル。
        /// </summary>
        [Test]
        public void GolfBallTexturesPrintOnTheEquatorAndStayNearlyFlat(){
            float equator=0f,elsewhere=0f;
            for(int y=0;y<64;y++){
                for(int x=0;x<256;x++){
                    float u=(x+0.5f)/256f,v=(y+0.5f)/64f;
                    float ink=CosmicScaleTextureBuilder.Ink(u,v);
                    if(Mathf.Abs(v-0.5f)<=CosmicScaleTextureBuilder.LetterHeight){equator+=ink;}else{elsewhere+=ink;}
                    Assert.That(CosmicScaleTextureBuilder.Direction(u,v).magnitude,Is.EqualTo(1f).Within(1e-4f));
                }
            }
            Assert.That(equator,Is.GreaterThan(5f),"赤道に印刷がある");
            Assert.That(elsewhere,Is.EqualTo(0f),"赤道の外に印刷が無い");
            Assert.That(CosmicScaleTextureBuilder.Ink(0.001f,0.5f)+CosmicScaleTextureBuilder.Ink(0.999f,0.5f),Is.EqualTo(0f),"継ぎ目に印刷が無い");
            Color32[] normal=CosmicScaleTextureBuilder.BuildNormal();
            double z=0;int below=0;
            foreach(Color32 c in normal){z+=c.b/255.0*2-1;if(c.b<128){below++;}}
            Assert.That(z/normal.Length,Is.GreaterThan(0.98),"平均はほぼ平ら");
            Assert.That(below,Is.EqualTo(0),"内向きの法線が無い");
        }

        /// <summary>
        /// 土星の段（2026-10-06 のユーザーの指示）: 木星から土星の段を経て太陽へ向かう間、カメラは環の面の同じ側（上）にいて面を横切らず、
        /// 土星の段では A 環の上 RingHoverHeight m に降りる。高さはなめらかに変わり（面の近くでは u の 0.01 ごとに 1.3 倍以内）、
        /// 土星の中心は段の間ずっと主画面の中（画角の内側）にある。
        /// </summary>
        [Test]
        public void SaturnStageHoversJustAboveTheRingsWithoutCrossingThem(){
            int k=CosmicShot.RingIndex;
            Assert.That(k,Is.EqualTo(CosmicCatalog.IndexOf("Saturn")));
            Assert.That(CosmicCatalog.All[k-1].Id,Is.EqualTo("Jupiter"));
            Assert.That(CosmicCatalog.All[k+1].Id,Is.EqualTo("Sun"));
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            CosmicVector n=CosmicVector.Rotate(CosmicLayout.OrientationOf(CosmicCatalog.All[k]),new CosmicVector(0,1,0)).Normalized;
            double previous=double.NaN;
            var problems=new List<string>();
            for(double u=k-1;u<=k+1+1e-9;u+=0.01){
                CosmicShot.Evaluate(layout,u,state);
                CosmicVector g=CosmicMath.Difference(state.CameraPosition,layout[k].Center);
                double height=CosmicVector.Dot(g,n);
                if(!(height>=CosmicShot.RingHoverHeight*0.99)){problems.Add($"u={u:0.00} 高さ {height:0.0} m");}
                // 面の近く（200 m 未満）では u の 0.01 ごとに 1.3 倍以内、ほかは 3 倍以内（氷の粒が一瞬で通り過ぎない）。
                double limit=Math.Min(height,previous)<200?1.6:4.0;
                if(!double.IsNaN(previous)&&Math.Abs(Math.Log(height/previous))>Math.Log(limit)){problems.Add($"u={u:0.00} 高さが跳んだ {previous:0.0}→{height:0.0}");}
                // 輪が見える: 段から遠い間（u が k から 0.45 以上離れる）は、環の面から見て仰角 5° 以上（真横から見て線にならない。2026-10-06 のユーザーの指摘）。
                double horizontal=(g-n*CosmicVector.Dot(g,n)).Length;
                // （降りる区間の外。そこから面へ降りる）
                if(Math.Abs(u-k)>=CosmicShot.RingDescendEnd+0.05&&Math.Atan2(height,horizontal)<5*Math.PI/180){problems.Add($"u={u:0.00} 仰角 {Math.Atan2(height,horizontal)*180/Math.PI:0.0}°");}
                previous=height;
                if(Math.Abs(u-k)<=0.5){
                    CosmicVector v=CosmicVector.Rotate(Quaternion.Inverse(state.CameraRotation),-g);
                    double tanV=state.TanHalfFov;
                    if(!(v.Z>0&&Math.Abs(v.Y/v.Z)<tanV&&Math.Abs(v.X/v.Z)<tanV*CosmicShot.MaxMainAspect)){problems.Add($"u={u:0.00} 土星の中心が主画面の外");}
                }
            }
            CosmicShot.Evaluate(layout,k,state);
            CosmicVector hover=CosmicMath.Difference(state.CameraPosition,layout[k].Center);
            Assert.That(CosmicVector.Dot(hover,n),Is.EqualTo(CosmicShot.RingHoverHeight).Within(0.5),"土星の段の高さ");
            double radius=(hover-n*CosmicVector.Dot(hover,n)).Length/CosmicCatalog.All[k].RadiusMeters;
            Assert.That(radius,Is.InRange(2.098,2.29),"A 環（エンケの間隙より内側）の上");
            Assert.That(problems,Is.Empty);
        }

        /// <summary>
        /// 海王星の環（2026-10-07 のユーザーの指摘）: ボイジャー 2 号の半径（ガレ 40,900 km〜アダムス 62,930 km）、見た目の直径は外縁のアダムス環で
        /// 梯子の昇順（地球 &lt; 海王星 &lt; 木星）を保ち、環の面はカメラへ開いている（真横から見て線にならない）。環の足元へ降りるのは土星だけ。
        /// </summary>
        /// <summary>
        /// 環のある惑星（土星・海王星）の大きさの表示は、直径と環の外縁までの直径の両方を出し（2026-10-08 のユーザーの指摘「49,244 km 前の9.9倍」は
        /// 本体の直径に環の外縁の比が付いて紛らわしかった）、「前の何倍」はその環の外縁までの直径の比と一致する。
        /// 海王星の説明文は、注記（実際の約 40 倍の濃さ）と同じ内容を繰り返さない。
        /// </summary>
        [Test]
        public void RingedPlanetsShowTheRimDiameterThatTheRatioIsBasedOn(){
            foreach(CosmicEntry entry in CosmicCatalog.All.Where(e=>e.HasRings)){
                string size=CosmicStrings.EntrySize(entry);
                Assert.That(size,Does.Contain(CosmicStrings.Size(entry.NominalDiameterMeters)),entry.Id+" の本体");
                Assert.That(size,Does.Contain(CosmicStrings.Size(entry.NominalDiameterMeters*entry.RingOuterRadii)),entry.Id+" の環の外縁まで");
                Assert.That(entry.DisplayDiameterMeters,Is.EqualTo(entry.DiameterMeters*entry.RingOuterRadii).Within(1e-6),entry.Id+" の比の基準");
            }
            foreach(CosmicLanguage language in new[]{CosmicLanguage.English,CosmicLanguage.Japanese}){
                CosmicLanguage saved=CosmicStrings.Language;
                try{
                    CosmicStrings.Language=language;
                    string fact=CosmicStrings.Fact(CosmicCatalog.Find("Neptune"));
                    Assert.That(fact,Does.Not.Contain("40"),language+" の説明文");
                    Assert.That(fact,Does.Not.Contain("denser").And.Not.Contain("濃く"),language+" の説明文は注記の繰り返しをしない");
                }finally{CosmicStrings.Language=saved;}
            }
        }

        /// <summary>
        /// 海王星のアダムス環の弧（フラテルニテ・エガリテ・リベルテ・クラージュ）は、ボイジャー 2 号では合わせて約 40°、濃い部分は全周の約 1 割
        /// （2026-10-08 のユーザーの指摘「リングの右側だけ半径が大きく見える」は、弧が全周の約 4 割あり片側の外縁だけが濃く見えたため）。
        /// 弧の方位と幅は CosmicSaturnRingShading.hlsl の定数（シェーダーは C# から読めない）なので、その定数を読んで確かめる。
        /// </summary>
        /// <summary>
        /// ガス惑星の NASA の画像（2026-10-08 のユーザーの指示「Windows ビルドは NASA の画像、WebGPU はプロシージャル」）: 画像は木星・海王星だけで、
        /// 資産が無い・参照が無い・無効のときは混ぜる量が 0（手続きだけ）。画像の資産は Scene Builder が用意した 4096×2048 と 1024×512 で、
        /// ミップを持つ。WebGPU のビルドは参照を外し（元へ戻せる）、Windows のビルドは参照したまま。
        /// </summary>
        [Test]
        public void GasGiantMapsAreUsedOnlyWhereAnImageIsAssigned(){
            bool savedEnabled=CosmicGasGiantMaps.Enabled;
            try{
                CosmicGasGiantMaps.Enabled=true;
                CosmicGasGiantMaps.Clear();
                Assert.That(CosmicGasGiantMaps.Mix,Is.EqualTo(Vector4.zero),"資産が無いときは手続きだけ");
                var set=ScriptableObject.CreateInstance<CosmicGasGiantMapSet>();
                try{
                    CosmicGasGiantMaps.Use(set);
                    Assert.That(CosmicGasGiantMaps.Mix,Is.EqualTo(Vector4.zero),"画像の参照が無いときは手続きだけ");
                    set.Jupiter=Texture2D.whiteTexture;
                    Assert.That(CosmicGasGiantMaps.Mix,Is.EqualTo(new Vector4(1,0,0,0)),"木星だけ画像");
                    set.Neptune=Texture2D.whiteTexture;
                    Assert.That(CosmicGasGiantMaps.Mix,Is.EqualTo(new Vector4(1,1,0,0)),"木星と海王星（土星は画像を持たない）");
                    CosmicGasGiantMaps.Enabled=false;
                    Assert.That(CosmicGasGiantMaps.Mix,Is.EqualTo(Vector4.zero),"無効のときは手続きだけ");
                }finally{CosmicGasGiantMaps.Clear();UnityEngine.Object.DestroyImmediate(set);}
            }finally{CosmicGasGiantMaps.Enabled=savedEnabled;}
        }

        [Test]
        public void SceneBuilderPreparesTheNasaMapsAndTheWebGpuBuildStripsThemReversibly(){
            var assets=UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(CosmicGasGiantMapBuilder.SetPath);
            Assert.That(assets,Is.Not.Null,"Scene Builder が用意する資産");
            Assert.That(assets.Jupiter,Is.Not.Null);Assert.That(assets.Neptune,Is.Not.Null);
            Assert.That((assets.Jupiter.width,assets.Jupiter.height),Is.EqualTo((4096,2048)),"木星は Cassini の地図から作った 4096×2048");
            Assert.That((assets.Neptune.width,assets.Neptune.height),Is.EqualTo((1024,512)),"海王星は NASA の 3D モデルの画像 1024×512");
            Assert.That(assets.Jupiter.mipmapCount,Is.GreaterThan(1));
            Assert.That(assets.Jupiter.wrapModeU,Is.EqualTo(TextureWrapMode.Repeat));
            Assert.That(assets.Jupiter.wrapModeV,Is.EqualTo(TextureWrapMode.Clamp));
            // 本物の資産は触らず、同じ手順を一時の資産で確かめる。
            string temporary=CosmicScaleSceneBuilder.Folder+"/Data/GasGiantMapsTemporary.asset";
            var copy=ScriptableObject.CreateInstance<CosmicGasGiantMapSet>();
            copy.Jupiter=assets.Jupiter;copy.Neptune=assets.Neptune;
            UnityEditor.AssetDatabase.CreateAsset(copy,temporary);
            try{
                Action restore=CosmicScalePlayerBuilder.StripGasGiantMaps(temporary);
                Assert.That(copy.Jupiter,Is.Null,"WebGPU のビルドの間は参照を外す");
                Assert.That(copy.Neptune,Is.Null);
                restore();
                Assert.That(copy.Jupiter,Is.SameAs(assets.Jupiter),"ビルドの後は元へ戻す");
                Assert.That(copy.Neptune,Is.SameAs(assets.Neptune));
                Assert.That(CosmicScalePlayerBuilder.StripGasGiantMaps(CosmicScaleSceneBuilder.Folder+"/Data/NoSuchMaps.asset"),Is.Not.Null,"資産が無くても落ちない");
            }finally{UnityEditor.AssetDatabase.DeleteAsset(temporary);}
        }

        /// <summary>
        /// WebGPU のビルドの戻しは、ビルドの間に資産が読み直されて掴んだ参照が偽の null になっても、資産パスから読み直して戻す
        /// （掴んだ参照のままだと黙って戻さず、次のビルドが null を元の値として覚えてしまう）。
        /// 作り直し（ImportAsset）で参照が死ぬかは Unity の内部の動き次第なので、資産を消して同じパスへ置き直し、掴んだ参照を確実に死なせる。
        /// </summary>
        [Test]
        public void WebGpuBuildRestoresTheNasaMapsAfterTheAssetIsReimported(){
            var assets=UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(CosmicGasGiantMapBuilder.SetPath);
            Assert.That(assets,Is.Not.Null,"Scene Builder が用意する資産");
            string jupiter=UnityEditor.AssetDatabase.GetAssetPath(assets.Jupiter),neptune=UnityEditor.AssetDatabase.GetAssetPath(assets.Neptune);
            string temporary=CosmicScaleSceneBuilder.Folder+"/Data/GasGiantMapsReimportedTemporary.asset";
            string scratch=CosmicScaleSceneBuilder.Folder+"/Data/GasGiantMapsReimportedScratchTemporary.asset";
            CreateTemporaryMapSet(temporary,assets.Jupiter,assets.Neptune);
            try{
                var held=UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(temporary);
                Action restore=CosmicScalePlayerBuilder.StripGasGiantMaps(temporary);
                UnityEditor.AssetDatabase.ImportAsset(temporary,UnityEditor.ImportAssetOptions.ForceUpdate);
                Assert.That(UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(temporary).Jupiter,Is.Null,"作り直した資産も参照を外したまま");
                ReplaceAtSamePath(temporary,scratch);
                Assert.That(held==null,Is.True,"外す前に掴んだ参照は死んでいる（ビルド中の偽の null の再現）");
                restore();
                // 戻した値がファイルへ書かれたことも、もう一度作り直して確かめる。
                UnityEditor.AssetDatabase.ImportAsset(temporary,UnityEditor.ImportAssetOptions.ForceUpdate);
                var restored=UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(temporary);
                Assert.That(UnityEditor.AssetDatabase.GetAssetPath(restored.Jupiter),Is.EqualTo(jupiter),"ビルドの後は元へ戻す");
                Assert.That(UnityEditor.AssetDatabase.GetAssetPath(restored.Neptune),Is.EqualTo(neptune));
            }finally{DeleteTemporaryAsset(temporary);DeleteTemporaryAsset(scratch);}
        }

        /// <summary>参照が空の資産（前回のビルドの戻し損ね）は、空を元の値にせず Scene Builder の既定の画像へ戻す。</summary>
        [Test]
        public void WebGpuBuildRestoresAnEmptyMapSetToTheDefaultImages(){
            Assert.That(UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(CosmicGasGiantMapBuilder.JupiterPath),Is.Not.Null,"Scene Builder が用意する木星の画像");
            Assert.That(UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(CosmicGasGiantMapBuilder.NeptunePath),Is.Not.Null,"Scene Builder が用意する海王星の画像");
            string temporary=CosmicScaleSceneBuilder.Folder+"/Data/GasGiantMapsEmptyTemporary.asset";
            CreateTemporaryMapSet(temporary,null,null);
            try{
                CosmicScalePlayerBuilder.StripGasGiantMaps(temporary)();
                var restored=UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(temporary);
                Assert.That(UnityEditor.AssetDatabase.GetAssetPath(restored.Jupiter),Is.EqualTo(CosmicGasGiantMapBuilder.JupiterPath));
                Assert.That(UnityEditor.AssetDatabase.GetAssetPath(restored.Neptune),Is.EqualTo(CosmicGasGiantMapBuilder.NeptunePath));
            }finally{UnityEditor.AssetDatabase.DeleteAsset(temporary);}
        }

        /// <summary>
        /// 戻せないとき（資産が消えた）は黙らずに例外にする（Run を経て終了コード 1）。まとめて戻す処理は、1つが失敗しても残りを戻してから投げる。
        /// </summary>
        [Test]
        public void WebGpuBuildFailsLoudlyWhenTheMapsCannotBeRestored(){
            var assets=UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(CosmicGasGiantMapBuilder.SetPath);
            Assert.That(assets,Is.Not.Null,"Scene Builder が用意する資産");
            string temporary=CosmicScaleSceneBuilder.Folder+"/Data/GasGiantMapsDeletedTemporary.asset";
            CreateTemporaryMapSet(temporary,assets.Jupiter,assets.Neptune);
            Action restore;
            try{restore=CosmicScalePlayerBuilder.StripGasGiantMaps(temporary);}
            finally{UnityEditor.AssetDatabase.DeleteAsset(temporary);}
            bool restoredTheRest=false;
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error,new Regex("ガス惑星の画像の参照を戻せません"));
            var error=Assert.Throws<AggregateException>(()=>CosmicScalePlayerBuilder.RestoreAll(null,restore,()=>restoredTheRest=true));
            Assert.That(error.InnerExceptions.Count,Is.EqualTo(1));
            Assert.That(error.InnerExceptions[0],Is.TypeOf<InvalidOperationException>());
            Assert.That(restoredTheRest,Is.True,"1つが失敗しても残りを戻す");
        }

        /// <summary>
        /// WebGPU のビルドで無効にした SSAO は、Renderer の資産が作り直されても読み直して有効へ戻す（本物の Renderer は触らず一時の資産で）。
        /// 地図と同じく、資産を消して同じパスへ置き直し、無効にしたときに掴んだ feature を確実に死なせる。
        /// </summary>
        [Test]
        public void WebGpuBuildRestoresSsaoAfterTheRendererIsReimported(){
            string temporary=CosmicScaleSceneBuilder.Folder+"/Data/SsaoRendererTemporary.asset";
            string scratch=CosmicScaleSceneBuilder.Folder+"/Data/SsaoRendererScratchTemporary.asset";
            var data=ScriptableObject.CreateInstance<UnityEngine.Rendering.Universal.UniversalRendererData>();
            var feature=ScriptableObject.CreateInstance<UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion>();
            try{
                UnityEditor.AssetDatabase.CreateAsset(data,temporary);
                feature.name="ScreenSpaceAmbientOcclusion";
                UnityEditor.AssetDatabase.AddObjectToAsset(feature,data);
                data.rendererFeatures.Add(feature);
                UnityEditor.EditorUtility.SetDirty(data);UnityEditor.AssetDatabase.SaveAssets();
                Assert.That(feature.isActive,Is.True);
                Action restore=CosmicScalePlayerBuilder.DisableSsao(new UnityEngine.Rendering.Universal.ScriptableRendererData[]{data});
                Assert.That(feature.isActive,Is.False,"WebGPU のビルドの間は SSAO を無効にする");
                UnityEditor.AssetDatabase.ImportAsset(temporary,UnityEditor.ImportAssetOptions.ForceUpdate);
                // 置き直すと消えるので、Create() が確保した資源を先に放す。
                feature.Dispose();
                ReplaceAtSamePath(temporary,scratch);
                Assert.That(feature==null,Is.True,"無効にしたときに掴んだ feature は死んでいる（ビルド中の偽の null の再現）");
                restore();
                UnityEditor.AssetDatabase.ImportAsset(temporary,UnityEditor.ImportAssetOptions.ForceUpdate);
                var restored=UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRendererData>(temporary);
                Assert.That(restored.rendererFeatures.Count,Is.EqualTo(1));
                Assert.That(restored.rendererFeatures[0],Is.Not.Null);
                Assert.That(restored.rendererFeatures[0].isActive,Is.True,"ビルドの後は有効へ戻す");
            }finally{
                // Create() が確保した資源を放してから消す。
                var features=new[]{temporary,scratch}.SelectMany(UnityEditor.AssetDatabase.LoadAllAssetsAtPath).OfType<UnityEngine.Rendering.Universal.ScriptableRendererFeature>().Append(feature).Where(f=>f!=null).Distinct().ToList();
                foreach(var created in features){created.Dispose();}
                DeleteTemporaryAsset(temporary);DeleteTemporaryAsset(scratch);
                // 資産にする前に失敗したときは、作っただけの物が残るので消す。
                if(data!=null&&!UnityEditor.EditorUtility.IsPersistent(data)){UnityEngine.Object.DestroyImmediate(data);}
                if(feature!=null&&!UnityEditor.EditorUtility.IsPersistent(feature)){UnityEngine.Object.DestroyImmediate(feature);}
            }
        }

        private static void CreateTemporaryMapSet(string path,Texture2D jupiter,Texture2D neptune){
            var set=ScriptableObject.CreateInstance<CosmicGasGiantMapSet>();
            set.Jupiter=jupiter;set.Neptune=neptune;
            UnityEditor.AssetDatabase.CreateAsset(set,path);
            UnityEditor.AssetDatabase.SaveAssets();
        }

        /// <summary>資産を消して、同じ内容を同じパスへ置き直します（それまでに掴んだ参照は確実に死に、パスからは読める）。</summary>
        private static void ReplaceAtSamePath(string path,string scratch){
            Assert.That(UnityEditor.AssetDatabase.CopyAsset(path,scratch),Is.True,"置き直す内容の控え");
            Assert.That(UnityEditor.AssetDatabase.DeleteAsset(path),Is.True);
            Assert.That(UnityEditor.AssetDatabase.MoveAsset(scratch,path),Is.Empty,"同じパスへ置き直す");
        }

        /// <summary>途中で失敗して作られなかった・置き直しで無くなった一時資産もあるので、あるものだけ消します。</summary>
        private static void DeleteTemporaryAsset(string path){
            if(File.Exists(path)){UnityEditor.AssetDatabase.DeleteAsset(path);}
        }

        /// <summary>
        /// ガイドの一覧を preloadedAssets へ加えたビルドの後は、元の一覧を資産パスから読み直して戻す。ビルドの間に資産が読み直されて
        /// 掴んだ参照が偽の null になっても、その要素を空で書き戻さない（元から空の欄は空のまま）。PlayerSettings には触れず、一覧の読み書きを差し替える。
        /// </summary>
        [Test]
        public void GuidePreloadRestoresTheListByAssetPathAfterAReimport(){
            string folder=CosmicScaleSceneBuilder.Folder+"/Data";
            string kept=folder+"/PreloadKeptTemporary.asset",added=folder+"/PreloadAddedTemporary.asset",scratch=folder+"/PreloadKeptScratchTemporary.asset";
            CreateTemporaryMapSet(kept,null,null);CreateTemporaryMapSet(added,null,null);
            try{
                var held=UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(kept);
                UnityEngine.Object[] list={held,null};
                IDisposable scope=CosmicScalePlayerBuilder.IncludeInPreloadedAssets(
                    UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(added),()=>list,value=>list=value);
                Assert.That(list.Length,Is.EqualTo(3),"ビルドの間は最後に加える");
                Assert.That(UnityEditor.AssetDatabase.GetAssetPath(list[2]),Is.EqualTo(added));
                ReplaceAtSamePath(kept,scratch);
                Assert.That(held==null,Is.True,"加える前に掴んだ参照は死んでいる（ビルド中の偽の null の再現）");
                scope.Dispose();
                Assert.That(list.Length,Is.EqualTo(2),"加えた資産を外す");
                Assert.That(list[0]!=null,Is.True,"読み直した資産で戻す（空で書き戻さない）");
                Assert.That(UnityEditor.AssetDatabase.GetAssetPath(list[0]),Is.EqualTo(kept));
                Assert.That(list[1]==null,Is.True,"元から空の欄は空のまま");
            }finally{DeleteTemporaryAsset(kept);DeleteTemporaryAsset(added);DeleteTemporaryAsset(scratch);}
        }

        /// <summary>
        /// 元の一覧の資産を戻せない（掴んだ参照が null になり、読み直す資産も無い）ときは、黙って飛ばさずに LogError と例外にする。
        /// 戻せた分（加えた資産を外し、読めた要素を戻す）は書き戻してから投げる。
        /// </summary>
        [Test]
        public void GuidePreloadFailsLoudlyWhenAnAssetCannotBeRestored(){
            string folder=CosmicScaleSceneBuilder.Folder+"/Data";
            string kept=folder+"/PreloadKeptTemporary.asset",gone=folder+"/PreloadGoneTemporary.asset",added=folder+"/PreloadAddedTemporary.asset";
            CreateTemporaryMapSet(kept,null,null);CreateTemporaryMapSet(gone,null,null);CreateTemporaryMapSet(added,null,null);
            try{
                UnityEngine.Object[] list={
                    UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(kept),
                    UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(gone),
                };
                IDisposable scope=CosmicScalePlayerBuilder.IncludeInPreloadedAssets(
                    UnityEditor.AssetDatabase.LoadAssetAtPath<CosmicGasGiantMapSet>(added),()=>list,value=>list=value);
                Assert.That(UnityEditor.AssetDatabase.DeleteAsset(gone),Is.True);
                Assert.That(list[1]==null,Is.True,"掴んだ参照は null になった");
                UnityEngine.TestTools.LogAssert.Expect(LogType.Error,new Regex("preloadedAssets を元へ戻せません"));
                var error=Assert.Throws<InvalidOperationException>(()=>scope.Dispose());
                StringAssert.Contains(gone,error.Message);
                Assert.That(list.Length,Is.EqualTo(1),"戻せた分は書き戻す（加えた資産は外れる）");
                Assert.That(UnityEditor.AssetDatabase.GetAssetPath(list[0]),Is.EqualTo(kept));
            }finally{DeleteTemporaryAsset(kept);DeleteTemporaryAsset(gone);DeleteTemporaryAsset(added);}
        }

        [Test]
        public void NeptuneAdamsArcsCoverAboutOneTenthOfTheRing(){
            string path=System.IO.Path.Combine(Application.dataPath,"Omni/Demos/CosmicScale/Shaders/Common/CosmicSaturnRingShading.hlsl");
            string source=System.IO.File.ReadAllText(path);
            double[] Read(string name){
                var match=System.Text.RegularExpressions.Regex.Match(source,name+@"\[4\]\s*=\s*\{([^}]*)\}");
                Assert.That(match.Success,Is.True,name);
                return match.Groups[1].Value.Split(',').Select(v=>double.Parse(v.Trim(),System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            }
            double[] centers=Read("centers"),widths=Read("widths");
            Assert.That(centers.Length,Is.EqualTo(4));
            const int samples=3600;
            int covered=0;
            for(int i=0;i<samples;i++){
                double phase=(double)i/samples,arc=0;
                for(int k=0;k<4;k++){double d=(phase-centers[k]+0.5)%1.0;if(d<0){d+=1.0;}d-=0.5;arc=Math.Max(arc,Math.Exp(-d*d/(2*widths[k]*widths[k])));}
                if(arc>0.5){covered++;}
            }
            double fraction=(double)covered/samples;
            Assert.That(fraction,Is.InRange(0.05,0.15),"濃い弧が全周に占める割合");
            double[] sorted=centers.OrderBy(c=>c).ToArray();
            double largestGap=1.0-(sorted[3]-sorted[0]);
            for(int k=0;k<3;k++){largestGap=Math.Max(largestGap,sorted[k+1]-sorted[k]);}
            Assert.That(1.0-largestGap,Is.LessThanOrEqualTo(40.0/360*1.5),"4 つの弧が固まる範囲（約 40°）");
        }

        [Test]
        public void NeptuneHasFaintRingsThatOpenTowardTheCamera(){
            CosmicEntry neptune=CosmicCatalog.Find("Neptune");
            Assert.That(neptune.HasRings,Is.True);
            Assert.That(neptune.RingHover,Is.False,"環へ降りるのは土星だけ");
            Assert.That(neptune.RingInnerRadii*neptune.RadiusMeters/1000,Is.EqualTo(40900).Within(5));
            Assert.That(neptune.RingOuterRadii*neptune.RadiusMeters/1000,Is.EqualTo(62930).Within(5));
            Assert.That(neptune.Extent,Is.GreaterThan(neptune.RingOuterRadii));
            Assert.That(CosmicCatalog.Find("Saturn").RingHover,Is.True);
            Assert.That(CosmicShot.RingIndex,Is.EqualTo(CosmicCatalog.IndexOf("Saturn")));
            // 軸の傾きは実際の 28.3° 以上（カメラへ傾けた分が加わる）、環の面の法線がカメラの視線の反対側に 10° 以上傾いている。
            Quaternion orientation=CosmicLayout.OrientationOf(neptune);
            Vector3 normal=orientation*Vector3.up;
            Assert.That(Vector3.Angle(normal,Vector3.up),Is.GreaterThanOrEqualTo(28.3f-0.01f));
            var state=new CosmicShotState(CosmicCatalog.Count);
            CosmicShot.Evaluate(CosmicLayout.Default,CosmicCatalog.IndexOf("Neptune"),state);
            Vector3 toCamera=-(state.CameraRotation*Vector3.forward);
            float elevation=90f-Vector3.Angle(normal,toCamera);
            Assert.That(Mathf.Abs(elevation),Is.GreaterThan(10f),"環の面とカメラの視線の角（0 に近いと線になる）");
        }

        [Test]
        public void HemoglobinShowsAllFourChains(){
            int index=CosmicCatalog.IndexOf("Hemoglobin");
            var state=new CosmicShotState(CosmicCatalog.Count);
            CosmicShot.Evaluate(CosmicLayout.Default,index,state);
            Quaternion toView=Quaternion.Inverse(state.CameraRotation)*CosmicLayout.OrientationOf(CosmicCatalog.All[index]);
            Vector3[] corners={new Vector3(1,1,1),new Vector3(1,-1,-1),new Vector3(-1,1,-1),new Vector3(-1,-1,1)};
            var screen=new Vector2[4];
            for(int i=0;i<4;i++){Vector3 v=toView*(corners[i].normalized*0.2f);screen[i]=new Vector2(v.x,v.y);}
            for(int i=0;i<4;i++){for(int j=i+1;j<4;j++){Assert.That(Vector2.Distance(screen[i],screen[j]),Is.GreaterThan(0.2f),$"鎖 {i} と {j}");}}
        }

        [Test]
        public void TwoAheadEntriesAreOutsideTheMainView(){
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            var problems=new List<string>();
            for(int i=0;i<CosmicCatalog.FirstMapIndex;i++){
                CosmicShot.Evaluate(layout,i,state);
                double tanH=state.TanHalfFov*CosmicShot.MaxMainAspect;
                double cosine=1/Math.Sqrt(1+tanH*tanH),sine=tanH*cosine;
                Quaternion inverse=Quaternion.Inverse(state.CameraRotation);
                for(int k=i+2;k<CosmicCatalog.FirstMapIndex;k++){
                    if(CosmicCatalog.All[k].Phase!=CosmicPhase.Row){continue;}
                    CosmicVector v=CosmicVector.Rotate(inverse,CosmicMath.Difference(layout[k].Center,state.CameraPosition));
                    double radius=CosmicLayout.HiddenRadius(CosmicCatalog.All[k]);
                    // カメラが球の中にいる（鉄原子の中の陽子・鉄原子核の段）ときは、その天体が外にあることは求めません。
                    if(v.Length<radius){continue;}
                    // 右の面は内向きの法線 (−cos, 0, sin) の逆（外側が正）、左の面は鏡像。球の中心が面の外側に radius より離れていれば、球全体が外。
                    double right=v.X*cosine-v.Z*sine,left=-v.X*cosine-v.Z*sine;
                    if(Math.Max(right,left)<=radius){problems.Add($"u={i} 主役 {CosmicCatalog.All[i].Id} で {CosmicCatalog.All[k].Id} が主画面に入る（面からの距離 {Math.Max(right,left)/radius:0.00} × 半径）");}
                }
            }
            Assert.That(problems,Is.Empty);
        }

        /// <summary>
        /// 主カメラの論理 far は、どの段でも観測可能な宇宙の奥側の縁（中心までの距離 + 見た目の半径）を含み、その 1.05 倍を超えず、near より大きく、
        /// Logical の値にできます（俯瞰の視錐台の far の面が、観測可能な宇宙の外側に見える。2026-10-06 のユーザーの指示）。
        /// </summary>
        [Test]
        public void LogicalFarJustContainsTheObservableUniverse(){
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            int universe=CosmicCatalog.IndexOf("ObservableUniverse");
            Assert.That(universe,Is.EqualTo(CosmicCatalog.Count-1),"観測可能な宇宙はカタログの最後");
            for(double u=0;u<=CosmicShot.MaxU;u+=0.05){
                CosmicShot.Evaluate(layout,u,state);
                double edge=CosmicMath.Difference(layout[universe].Center,state.CameraPosition).Length+layout[universe].VisualRadius;
                Assert.That(state.LogicalFar,Is.GreaterThanOrEqualTo(edge).And.LessThanOrEqualTo(edge*1.05),"u="+u.ToString("0.00"));
                Assert.That(state.LogicalFar,Is.GreaterThan(state.LogicalNear),"u="+u.ToString("0.00"));
                Assert.DoesNotThrow(()=>CosmicMath.Number(state.LogicalFar),"u="+u.ToString("0.00"));
            }
        }

        [Test]
        public void ShotWeightsHandOverFromRowToMap(){
            var state=new CosmicShotState(CosmicCatalog.Count);
            int firstMap=CosmicCatalog.FirstMapIndex,anchor=CosmicCatalog.AnchorIndex;
            CosmicShot.EvaluateWeights(firstMap-1.0,state);
            Assert.That(state.MapWeight,Is.EqualTo(0));
            Assert.That(state.Fade[firstMap],Is.EqualTo(0));
            CosmicShot.EvaluateWeights(firstMap,state);
            Assert.That(state.MapWeight,Is.EqualTo(1));
            Assert.That(state.Fade[firstMap],Is.EqualTo(1));
            Assert.That(state.Fade[0],Is.EqualTo(0));
            Assert.That(state.Fade[anchor],Is.EqualTo(1));
        }

        [Test]
        public void SmallerStarsAreDimmedOnlyWhenALargerStarIsTheSubject(){
            var state=new CosmicShotState(CosmicCatalog.Count);
            int sun=CosmicCatalog.IndexOf("Sun"),pollux=CosmicCatalog.IndexOf("Pollux");
            CosmicShot.EvaluateWeights(sun,state);
            Assert.That(state.Emission[sun],Is.EqualTo(1));
            CosmicShot.EvaluateWeights(pollux,state);
            Assert.That(state.Emission[sun],Is.EqualTo(CosmicShot.ComparedStarEmission).Within(1e-6));
            Assert.That(state.Emission[pollux],Is.EqualTo(1));
        }

        [Test]
        public void StringsAreBilingualAndEnglishIsAscii(){
            foreach(string id in CosmicStrings.Ids){
                string en=CosmicStrings.English(id),ja=CosmicStrings.Japanese(id);
                Assert.That(en,Is.Not.Empty,id);Assert.That(ja,Is.Not.Empty,id);
                Assert.That(IsAscii(en),Is.True,"英語は ASCII: "+id);
                Assert.That(Placeholders(en),Is.EqualTo(Placeholders(ja)),id);
            }
            // HUD のソースが参照する ID は表にある。
            string hud=File.ReadAllText("Assets/Omni/Demos/CosmicScale/Runtime/Hud/CosmicScaleHud.cs");
            foreach(Match m in Regex.Matches(hud,"CosmicStrings\\.(?:Get|Format)\\(\"([a-z.]+)\"")){
                Assert.That(CosmicStrings.Contains(m.Groups[1].Value),Is.True,m.Groups[1].Value);
            }
        }

        [Test]
        public void LanguageFallsBackToEnglishWithoutJapaneseFont(){
            Assert.That(CosmicStrings.Resolve("ja",true,false),Is.EqualTo(CosmicLanguage.English));
            Assert.That(CosmicStrings.Resolve(null,true,true),Is.EqualTo(CosmicLanguage.Japanese));
            Assert.That(CosmicStrings.Resolve("en",true,true),Is.EqualTo(CosmicLanguage.English));
            Assert.That(CosmicStrings.Resolve(null,false,true),Is.EqualTo(CosmicLanguage.English));
        }

        [Test]
        public void SizeFormattingChoosesReadableUnits(){
            CosmicLanguage saved=CosmicStrings.Language;
            try{
                CosmicStrings.Language=CosmicLanguage.English;
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("SoccerBall").DiameterMeters),Is.EqualTo("22 cm"));
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("Proton").NominalDiameterMeters),Is.EqualTo("1.68 fm"));
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("FeNucleus").NominalDiameterMeters),Is.EqualTo("9.18 fm"));
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("FeAtom").NominalDiameterMeters),Is.EqualTo("0.252 nm"));
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("Hemoglobin").NominalDiameterMeters),Is.EqualTo("6.4 nm"));
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("RedBloodCell").NominalDiameterMeters),Is.EqualTo("7.8 um"));
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("SandGrain").NominalDiameterMeters),Is.EqualTo("0.5 mm"));
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("GolfBall").NominalDiameterMeters),Is.EqualTo("4.27 cm"));
                Assert.That(CosmicStrings.Size(8e-6),Is.EqualTo("8 um"));
                Assert.That(CosmicStrings.Size(1e-6),Is.EqualTo("1 um"));
                Assert.That(CosmicStrings.Size(5e-8),Is.EqualTo("50 nm"));
                Assert.That(CosmicStrings.Size(12742000),Is.EqualTo("12,742 km"));
                double jump=CosmicCatalog.Find("Moon").DiameterMeters/CosmicCatalog.Find("SoccerBall").DiameterMeters;
                Assert.That(CosmicStrings.Ratio(jump),Is.EqualTo("x15.8 million previous"));
                Assert.That(CosmicStrings.Ratio(7.08),Is.EqualTo("x7.1 previous"));
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("Betelgeuse").DiameterMeters),Is.EqualTo("764 x the Sun"));
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("MilkyWay").DiameterMeters),Is.EqualTo("100,000 light-years"));
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("ObservableUniverse").DiameterMeters),Is.EqualTo("93 billion light-years"));
                CosmicStrings.Language=CosmicLanguage.Japanese;
                Assert.That(CosmicStrings.Size(8e-6),Is.EqualTo("8 μm"));
                Assert.That(CosmicStrings.Ratio(jump),Is.EqualTo("前の1,579万倍"));
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("MilkyWay").DiameterMeters),Is.EqualTo("10 万光年"));
                Assert.That(CosmicStrings.Size(CosmicCatalog.Find("ObservableUniverse").DiameterMeters),Is.EqualTo("930 億光年"));
            }finally{CosmicStrings.Language=saved;}
        }

        [Test]
        public void FontChoiceFollowsPriority(){
            Assert.That(CosmicFonts.ChooseJapanese(new[]{"Arial","Meiryo","Yu Gothic"}),Is.EqualTo("Yu Gothic"));
            Assert.That(CosmicFonts.ChooseJapanese(new[]{"Arial"}),Is.Null);
        }

        [Test]
        public void ScalarConversionRoundTripsLargeDistances(){
            foreach(double value in new[]{3474800.0,1.3914e9,9.46e20,8.8e26,-4.4e26}){
                L.Scalar s=CosmicMath.Number(value);
                Assert.That(CosmicMath.Read(s),Is.EqualTo(value).Within(Math.Abs(value)*1e-15+1e-6));
            }
            Assert.That(CosmicMath.Read(CosmicMath.Parse("93e9")),Is.EqualTo(93e9));
        }

        private static bool IsAscii(string text)=>text.All(c=>c<128);
        private static string Placeholders(string text)=>string.Join(",",Regex.Matches(text,"\\{\\d\\}").Cast<Match>().Select(m=>m.Value).OrderBy(v=>v));
    }
}
