using System;
using NUnit.Framework;
using Omni.CosmicScale.Editor;
using UnityEngine;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// 見せ方の部品の外から見える性質: ジェットの描画順（全ブラックホールの空の置き換えの後、体積の前）、
    /// 俯瞰カメラの高さ（注視点から見た主カメラとの角度が指定どおり）、上下2分割の画面の rect、圧縮した世界の内容の広がり、カメラの模型の線画。
    /// </summary>
    public sealed class CosmicScaleViewTests{
        /// <summary>シークバーは題の右（題は画面幅の 42% まで）。右に最小の幅が残らない狭い画面では題の下、左端 40（2026-10-21 のユーザーの指示）。</summary>
        [Test]
        public void SeekBarSitsRightOfTheTitleAndFallsBackBelowItOnNarrowScreens(){
            foreach(float width in new[]{1920f,1280f,1024f}){
                float title=width*CosmicScaleHud.TitleMaxWidthPercent/100f;
                CosmicScaleHud.SeekPlacement(width,title,150f,out float left,out float top);
                Assert.That(top,Is.EqualTo(CosmicScaleHud.TitleTop),"題の右: "+width);
                Assert.That(left,Is.EqualTo(40f+title+CosmicScaleHud.TitleGap).Within(1e-3f));
                Assert.That(width-left-40f,Is.GreaterThanOrEqualTo(CosmicScaleHud.SeekMinimumWidth),"残りの幅: "+width);
            }
            foreach(float width in new[]{900f,720f,480f}){
                float title=width*CosmicScaleHud.TitleMaxWidthPercent/100f;
                CosmicScaleHud.SeekPlacement(width,title,150f,out float left,out float top);
                Assert.That(left,Is.EqualTo(40f),"題の下: "+width);
                Assert.That(top,Is.EqualTo(CosmicScaleHud.TitleTop+150f+CosmicScaleHud.SeekGap).Within(1e-3f));
            }
            CosmicScaleHud.SeekPlacement(1920f,0f,0f,out float unknownLeft,out _);
            Assert.That(unknownLeft,Is.EqualTo(40f),"題の幅が分からないうちは題の下");
        }

        /// <summary>
        /// ジェットはブラックホールの境界の球の外まで伸びる別の物体です。ブラックホールは空の画素を曲げた星空で置き換えるので、
        /// ジェットを先に描くと消されます。全ブラックホール・中性子星（2950..2956）の後、体積（2960..）の前に描きます。
        /// 中性子星のパルサーのビームも同じ別の物体（mode 4、長さは星の半径の倍数）です。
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
                // ジェットの境界の球（半径 = 長さ）は共有の見た目（CosmicScaleLooks.For）のレンズの境界の球より大きい（別の物体にする理由）。
                // 梯子の広げたレンズ（150 Rs）は OJ 287 のジェット（130 Rs）より大きいが、ジェットは別の物体で描くので切れない。
                // ブラックホールのジェットは Rs、中性子星のビームは星の半径の単位です。
                bool neutronStar=entry.Kind==CosmicKind.NeutronStar;
                float lensBoundary=neutronStar?(float)entry.Extent*CosmicScaleLooks.BlackHoleLensScale:look.P0.x;
                Assert.That(look.JetLengthRs,Is.GreaterThan(lensBoundary),entry.Id);
                Assert.That(look.JetP0.w,Is.EqualTo(neutronStar?4f:2f),entry.Id);
            }
            Assert.That(jets,Is.GreaterThan(0));
        }

        /// <summary>
        /// 俯瞰カメラは主カメラ（C）から主カメラの上の向きに離れた点にあり（主カメラの視錐台の左右の面を真横から見るので、上下の辺が重なって 2 本の線になる）、
        /// C を画面の下寄り（<see cref="CosmicObserverView.OverviewCameraFraction"/>）、前にある注視点 T を上寄り（<see cref="CosmicObserverView.OverviewTargetFraction"/>）に写し、
        /// C から T までを画面の縦いっぱいに広げます。T が横・上下にずれていても画面に入ります（2026-10-05 のユーザーの指示）。
        /// </summary>
        [Test]
        public void OverviewSitsOnTheMainCameraUpAxisAndSpansItToTheTarget(){
            foreach(float fov in new[]{CosmicObserverView.DefaultFieldOfView,CosmicObserverView.MinimumFieldOfView,40f,CosmicObserverView.MaximumFieldOfView}){
                float tan=Mathf.Tan(fov*0.5f*Mathf.Deg2Rad),aspect=16f/9f*2f;
                foreach(Quaternion main in new[]{Quaternion.identity,Quaternion.Euler(7,-7,0),Quaternion.Euler(-20,130,5)}){
                    Quaternion rotation=CosmicObserverView.OverviewRotation(main,tan);
                    Vector3 up=main*Vector3.up,forward=main*Vector3.forward;
                    foreach(Vector3 local in new[]{new Vector3(0,0,1500),new Vector3(300,-200,1200),new Vector3(-800,150,2500),new Vector3(0,0,4),new Vector3(5,1,2)}){
                        Vector3 target=main*local;
                        float height=CosmicObserverView.OverviewHeight(target,main,tan,aspect);
                        Vector3 camera=up*height;
                        Vector3 t=CosmicObserverView.OverviewScreen(target,camera,rotation,tan,aspect),c=CosmicObserverView.OverviewScreen(Vector3.zero,camera,rotation,tan,aspect);
                        Assert.That(t.z,Is.GreaterThan(0f),"T は前 target="+local);
                        Assert.That(t.y,Is.InRange(-1e-4f,CosmicObserverView.OverviewTargetFraction+1e-3f),"T は縦に収まる target="+local);
                        Assert.That(Mathf.Abs(t.x-0.5f),Is.LessThanOrEqualTo(0.5f*CosmicObserverView.OverviewFitFraction+1e-3f),"T は横に収まる target="+local);
                        Assert.That(c.z,Is.GreaterThan(0f),"C は前 target="+local);
                        Assert.That(c.x,Is.EqualTo(0.5f).Within(1e-4f),"C は左右の中央 target="+local);
                        Assert.That(c.y,Is.EqualTo(CosmicObserverView.OverviewCameraFraction).Within(1e-3f),"C は下寄り target="+local);
                        if(local.x==0&&local.y==0){Assert.That(t.y,Is.EqualTo(CosmicObserverView.OverviewTargetFraction).Within(1e-3f),"前の T は上寄りいっぱい target="+local);}
                    }
                    // 主カメラの視錐台の左の上下の辺（主カメラの向き (−a, ±b, 1)）は、俯瞰の画面で同じ直線に乗る。
                    Vector3 camera1=up*10f;
                    Vector3 a0=CosmicObserverView.OverviewScreen(Vector3.zero,camera1,rotation,tan,aspect);
                    Vector3 top=CosmicObserverView.OverviewScreen(main*new Vector3(-1.66f,0.466f,1f)*3f,camera1,rotation,tan,aspect);
                    Vector3 bottom=CosmicObserverView.OverviewScreen(main*new Vector3(-1.66f,-0.466f,1f)*3f,camera1,rotation,tan,aspect);
                    float cross=(top.x-a0.x)*(bottom.y-a0.y)-(top.y-a0.y)*(bottom.x-a0.x);
                    Assert.That(Mathf.Abs(cross),Is.LessThan(1e-4f),"視錐台の上下の辺が重なる");
                }
            }
        }

        /// <summary>
        /// 俯瞰の画角のスライダーの目盛り: 溝の両端が 1° と 90°、途中は対数で単調に増え、画角 → 位置 → 画角が元に戻ります。既定の 20° は溝の中にあります。
        /// </summary>
        [Test]
        public void OverviewFovSliderMapsTheTrackLogarithmically(){
            Assert.That(CosmicScaleHud.TrackToFov(0f),Is.EqualTo(CosmicObserverView.MinimumFieldOfView).Within(1e-4f));
            Assert.That(CosmicScaleHud.TrackToFov(1f),Is.EqualTo(CosmicObserverView.MaximumFieldOfView).Within(1e-3f));
            float previous=0f;
            for(int i=0;i<=20;i++){
                float fov=CosmicScaleHud.TrackToFov(i/20f);
                Assert.That(fov,Is.GreaterThan(previous));previous=fov;
                Assert.That(CosmicScaleHud.FovToTrack(fov),Is.EqualTo(i/20f).Within(1e-4f));
            }
            float t=CosmicScaleHud.FovToTrack(CosmicObserverView.DefaultFieldOfView);
            Assert.That(t,Is.GreaterThan(0f).And.LessThan(1f));
        }

        /// <summary>俯瞰を表示中は主カメラが上半分・俯瞰が下半分で、隠したときは主カメラが画面全体です。</summary>
        [Test]
        public void ScreenIsSplitIntoMainAboveAndOverviewBelow(){
            Rect main=CosmicObserverView.MainRect(true),overview=CosmicObserverView.OverviewRect;
            Assert.That(main,Is.EqualTo(new Rect(0,0.5f,1,0.5f)));
            Assert.That(overview,Is.EqualTo(new Rect(0,0,1,0.5f)));
            Assert.That(main.yMin,Is.EqualTo(overview.yMax),"上下は隙間なく接する");
            Assert.That(CosmicObserverView.MainRect(false),Is.EqualTo(new Rect(0,0,1,1)));
        }

        /// <summary>
        /// 圧縮した世界での内容の広がり（主役の次の段までの見えている天体の外縁を写した距離）は、有限・正で、
        /// 最後（観測可能な宇宙）では最初（月）より大きい（ワイプのカメラは後半ほど離れる）。
        /// </summary>
        [Test]
        public void ObserverReachGrowsTowardTheEnd(){
            // CosmicScale の RadialCamera（Camera の Near 0.3、論理 near 0.03 → M = 10）。
            var settings=new RadialSettings(Mathf.Log(10f,2f));
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            float first=0,last=0;
            for(int i=0;i<CosmicCatalog.Count;i++){
                CosmicShot.Evaluate(layout,i,state);
                float reach=CosmicObserverView.ContentReach(settings,layout,state);
                Assert.That(float.IsFinite(reach)&&reach>0f,Is.True,CosmicCatalog.All[i].Id+" reach="+reach);
                if(i==0){first=reach;}
                last=reach;
            }
            Assert.That(last,Is.GreaterThan(first*2f));
        }

        /// <summary>
        /// 俯瞰の高さと far の基準（内容の広がり）は、再生位置 u に沿って連続に変わります（0.005 刻みで 1 歩の変化が 8% 以下）。
        /// 主役（u の四捨五入）の縁だけで高さを決めていたとき、高さを 1.25 倍刻みで探していたとき、far に入れる天体を主役で切り替えていたときは、
        /// 天体が 1 つ進むたびに高さや far が跳び、俯瞰がワープして見えました。
        /// </summary>
        /// <summary>
        /// 視錐台の 6 面は、どれも内側（視錐台の中心の側）が表になる巻き順で、4 つの角が同じ平面にあり、外側から見ると裏面です
        /// （2026-10-06 のユーザーの指示「この視錐台の中から見える面の向きにして」）。
        /// </summary>
        [Test]
        public void FrustumFacesFaceInward(){
            var mesh=new Mesh();
            try{
                CosmicObserverView.BuildFrustumFaces(mesh,0.3f,100f,50f,3.5f);
                Vector3[] vertices=mesh.vertices;int[] indices=mesh.GetIndices(0);
                Assert.That(indices.Length,Is.EqualTo(36),"6 面 × 2 三角形");
                Vector3 center=new Vector3(0,0,50.15f);
                for(int t=0;t<indices.Length;t+=3){
                    Vector3 a=vertices[indices[t]],b=vertices[indices[t+1]],c=vertices[indices[t+2]];
                    Vector3 normal=Vector3.Cross(b-a,c-a);
                    Assert.That(Vector3.Dot(normal,center-(a+b+c)/3f),Is.GreaterThan(0f),"三角形 "+(t/3)+" は内側が表");
                }
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>
        /// 俯瞰のプリセット: 横の視点は境界の位置（袖 = 主カメラの真横 z = 0、果て = far の面の真横 z = 奥行き）から、軸に直角に水平に、
        /// 側面の翼の外から見る。内部は視錐台の内側で前方を向く。
        /// </summary>
        [Test]
        public void OverviewPresetsPlaceTheCameraAtTheBoundariesAndInside(){
            const float length=93.5f,fov=50f,aspect=3.5f;
            float tanHalf=Mathf.Tan(20f*0.5f*Mathf.Deg2Rad),tanV=Mathf.Tan(fov*0.5f*Mathf.Deg2Rad);
            var sides=new[]{
                (CosmicObserverView.OverviewPreset.LeftNear,-1f,0f),(CosmicObserverView.OverviewPreset.LeftFar,-1f,length),
                (CosmicObserverView.OverviewPreset.RightNear,1f,0f),(CosmicObserverView.OverviewPreset.RightFar,1f,length)};
            foreach(var (preset,side,z) in sides){
                CosmicObserverView.PresetPose(preset,length,fov,aspect,tanHalf,aspect,out Vector3 position,out Quaternion rotation);
                Assert.That(Mathf.Sign(position.x),Is.EqualTo(side),preset+" の側");
                Assert.That(Mathf.Abs(position.x),Is.GreaterThan(length*tanV*aspect),preset+" は側面の翼の外");
                Assert.That(position.y,Is.EqualTo(0f),preset+" の高さ");
                // 視錐台の両端（主カメラ z = 0 と far z = length）が、画面の右の UI を避けた範囲に写る。
                float halfScreen=2f*Mathf.Abs(position.x)*tanHalf*aspect;
                foreach(float end in new[]{0f,length}){

                    float screen=side<0f?0.5f-(end-position.z)/halfScreen:0.5f+(end-position.z)/halfScreen;
                    Assert.That(screen,Is.InRange(CosmicObserverView.SideViewScreenMin-1e-3f,CosmicObserverView.SideViewScreenMax+1e-3f),preset+" の端 z="+end+" の画面の位置");
                }
                // 袖は果てより主カメラの側（同じ視点にならない）。
                if(z>0f){CosmicObserverView.PresetPose(preset==CosmicObserverView.OverviewPreset.LeftFar?CosmicObserverView.OverviewPreset.LeftNear:CosmicObserverView.OverviewPreset.RightNear,length,fov,aspect,tanHalf,aspect,out Vector3 near,out _);
                    Assert.That(near.z,Is.LessThan(position.z),preset+" は袖より奥");}
                Assert.That(Vector3.Dot(rotation*Vector3.forward,new Vector3(-side,0,0)),Is.GreaterThan(0.999f),preset+" は軸に直角に軸を向く");
                Assert.That(Vector3.Dot(rotation*Vector3.up,Vector3.up),Is.GreaterThan(0.999f),preset+" の上は主カメラの上");
            }
            CosmicObserverView.PresetPose(CosmicObserverView.OverviewPreset.Inside,length,fov,aspect,tanHalf,aspect,out Vector3 inside,out Quaternion insideRotation);
            Assert.That(inside.z,Is.GreaterThan(0.3f),"near の面の先");
            Assert.That(Mathf.Abs(inside.y),Is.LessThan(inside.z*tanV),"上下の面の内側");
            Assert.That(Vector3.Dot(insideRotation*Vector3.forward,Vector3.forward),Is.GreaterThan(0.99f),"前方を向く");
        }

        /// <summary>自動の切り替え: 順番は一周し、ランダムは今と同じ視点を選ばず、すべての視点を選びうる。移る重みは 0 から 1 へ単調で端が一致。</summary>
        [Test]
        public void OverviewCycleVisitsEveryPresetAndTransitionsSmoothly(){
            int count=System.Enum.GetValues(typeof(CosmicObserverView.OverviewPreset)).Length;
            var preset=CosmicObserverView.OverviewPreset.Above;
            for(int i=0;i<count;i++){preset=CosmicObserverView.NextPreset(preset,false,0);}
            Assert.That(preset,Is.EqualTo(CosmicObserverView.OverviewPreset.Above),"順番は一周で戻る");
            var seen=new System.Collections.Generic.HashSet<CosmicObserverView.OverviewPreset>();
            for(int c=0;c<count;c++){
                var current=(CosmicObserverView.OverviewPreset)c;
                for(int draw=0;draw<count*3;draw++){
                    var next=CosmicObserverView.NextPreset(current,true,draw);
                    Assert.That(next,Is.Not.EqualTo(current));
                    seen.Add(next);
                }
            }
            Assert.That(seen.Count,Is.EqualTo(count));
            Assert.That(CosmicObserverView.TransitionWeight(0),Is.EqualTo(0f));
            Assert.That(CosmicObserverView.TransitionWeight(CosmicObserverView.TransitionSeconds),Is.EqualTo(1f));
            float previous=0f;
            for(int i=1;i<=30;i++){
                float w=CosmicObserverView.TransitionWeight(CosmicObserverView.TransitionSeconds*i/30.0);
                Assert.That(w,Is.GreaterThanOrEqualTo(previous));
                Assert.That(w-previous,Is.LessThan(0.1f),"跳ばない");
                previous=w;
            }
        }

        [Test]
        public void OverviewFieldOfViewIsRememberedPerPreset(){
            var host=new GameObject("ObserverViewTest");
            try{
                var view=host.AddComponent<CosmicObserverView>();
                Assert.That(view.FieldOfView,Is.EqualTo(CosmicObserverView.DefaultFieldOfView));
                view.FieldOfView=35f;
                view.Preset=CosmicObserverView.OverviewPreset.Inside;
                Assert.That(view.FieldOfView,Is.EqualTo(CosmicObserverView.InsideDefaultFieldOfView));
                Assert.That(view.ShowsRuler,Is.False);
                view.Preset=CosmicObserverView.OverviewPreset.Above;
                Assert.That(view.FieldOfView,Is.EqualTo(35f));
                Assert.That(view.ShowsRuler,Is.True);
            }finally{UnityEngine.Object.DestroyImmediate(host);}
        }

        [Test]
        public void OverviewHeightAndReachChangeContinuously(){
            float tan=Mathf.Tan(CosmicObserverView.DefaultFieldOfView*0.5f*Mathf.Deg2Rad),aspect=16f/9f*2f;
            CosmicLayout layout=CosmicLayout.Default;
            var state=new CosmicShotState(CosmicCatalog.Count);
            float previousHeight=0,previousReach=0;
            double worstHeight=0,worstReach=0,worstHeightU=0,worstReachU=0;
            const double step=0.005;
            for(double u=0;u<=CosmicCatalog.Count-1;u+=step){
                CosmicShot.Evaluate(layout,u,state);
                var settings=new RadialSettings((float)Math.Log(CosmicShot.CameraNear/state.LogicalNear,2.0));
                CosmicVector toAim=CosmicVector.Rotate(state.CameraRotation,new CosmicVector(0,0,state.Distance));
                Assert.That(settings.TryMap(CosmicMath.Vector(toAim),out Unity.Mathematics.float3 mapped),Is.True,"u="+u);
                float height=CosmicObserverView.OverviewHeightFor(settings,layout,state,new Vector3(mapped.x,mapped.y,mapped.z),tan,aspect);
                float reach=CosmicObserverView.ContentReach(settings,layout,state);
                Assert.That(float.IsFinite(height)&&height>0f,Is.True,"u="+u+" height="+height);
                if(u>0){
                    double heightChange=Math.Abs(Math.Log(height/previousHeight)),reachChange=Math.Abs(Math.Log(reach/previousReach));
                    if(heightChange>worstHeight){worstHeight=heightChange;worstHeightU=u;}
                    if(reachChange>worstReach){worstReach=reachChange;worstReachU=u;}
                }
                previousHeight=height;previousReach=reach;
            }
            Assert.That(worstHeight,Is.LessThanOrEqualTo(Math.Log(1.08)),$"height jumps by {Math.Exp(worstHeight):F3}x at u={worstHeightU:F3}: "+
                DescribeHeight(layout,worstHeightU-step,tan,aspect)+" | "+DescribeHeight(layout,worstHeightU,tan,aspect));
            Assert.That(worstReach,Is.LessThanOrEqualTo(Math.Log(1.08)),$"reach jumps by {Math.Exp(worstReach):F3}x at u={worstReachU:F3}");
        }

        /// <summary>u での俯瞰の高さの内訳（T の高さと、前後の天体の重み・見え方・縁の高さ）。連続性のテストの失敗の報告に使います。</summary>
        private static string DescribeHeight(CosmicLayout layout,double u,float tan,float aspect){
            var state=new CosmicShotState(CosmicCatalog.Count);
            CosmicShot.Evaluate(layout,u,state);
            var settings=new RadialSettings((float)Math.Log(CosmicShot.CameraNear/state.LogicalNear,2.0));
            CosmicVector toAim=CosmicVector.Rotate(state.CameraRotation,new CosmicVector(0,0,state.Distance));
            settings.TryMap(CosmicMath.Vector(toAim),out Unity.Mathematics.float3 mapped);
            var target=new Vector3(mapped.x,mapped.y,mapped.z);
            var text=new System.Text.StringBuilder(FormattableString.Invariant($"u={u:F3} T={target} base={CosmicObserverView.OverviewHeight(target,state.CameraRotation,tan,aspect):G4} total={CosmicObserverView.OverviewHeightFor(settings,layout,state,target,tan,aspect):G4}"));
            int lower=Math.Clamp((int)Math.Floor(u),0,CosmicCatalog.Count-1);
            for(int k=lower;k<=Math.Min(lower+1,CosmicCatalog.Count-1);k++){
                CosmicVector toSubject=CosmicVector.Rotate(Quaternion.Inverse(state.CameraRotation),CosmicMath.Difference(layout[k].Center,state.CameraPosition));
                text.Append(FormattableString.Invariant($" [{CosmicCatalog.All[k].Id} fade={state.Fade[k]:G3} local=({toSubject.X:G3},{toSubject.Y:G3},{toSubject.Z:G3}) r={layout[k].VisualRadius:G3} edge={CosmicObserverView.SubjectEdgeHeight(settings,layout,state,k,tan,aspect):G4}]"));
            }
            return text.ToString();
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
                // 模型は長さ 1（z = −0.5 .. 0.5）。視野は別の視錐台で描きます。
                Assert.That(bounds.min.z,Is.EqualTo(-0.5f).Within(1e-4f));
                Assert.That(bounds.max.z,Is.EqualTo(0.5f).Within(1e-4f));
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>定規の数字は、間隔が 1 m 未満なら間隔の桁まで小数を出します（0.5 m 間隔で「1 m」が2つ並ばない）。</summary>
        [Test]
        public void RulerLabelsKeepTheDecimalsOfTheStep(){
            Assert.That(CosmicObserverView.RulerLabel(1.5f,0.5f),Is.EqualTo("1.5"));
            Assert.That(CosmicObserverView.RulerLabel(2.5f,0.5f),Is.EqualTo("2.5"));
            Assert.That(CosmicObserverView.RulerLabel(0.15f,0.05f),Is.EqualTo("0.15"));
            Assert.That(CosmicObserverView.RulerLabel(0.3f,0.1f),Is.EqualTo("0.3"));
            Assert.That(CosmicObserverView.RulerLabel(2000f,1000f),Is.EqualTo("2,000"));
            Assert.That(CosmicObserverView.RulerLabel(4f,1f),Is.EqualTo("4"));
        }

        /// <summary>
        /// 俯瞰の視錐台は、主カメラの nearClipPlane・farClipPlane・縦の画角・縦横比そのもので作ります
        /// （far の面の高さ = 2 far tan(画角/2)、幅 = 高さ × 縦横比。原点から near の面の角への線を含む）。
        /// </summary>
        [Test]
        public void FrustumUsesTheCameraClipPlanesAndFieldOfView(){
            var mesh=new Mesh();
            try{
                CosmicObserverView.BuildFrustum(mesh,0.3f,5000f,50f,32f/9f);
                Assert.That(mesh.GetTopology(0),Is.EqualTo(MeshTopology.Lines));
                Bounds bounds=mesh.bounds;
                float height=2f*5000f*Mathf.Tan(25f*Mathf.Deg2Rad);
                Assert.That(bounds.min.z,Is.EqualTo(0f).Within(1e-4f));
                Assert.That(bounds.max.z,Is.EqualTo(5000f).Within(1e-2f));
                Assert.That(bounds.size.y,Is.EqualTo(height).Within(1e-1f));
                Assert.That(bounds.size.x,Is.EqualTo(height*32f/9f).Within(1e-1f));
                Vector3[] vertices=mesh.vertices;
                float nearHalfHeight=0.3f*Mathf.Tan(25f*Mathf.Deg2Rad);
                Assert.That(vertices,Has.Some.Matches<Vector3>(v=>Mathf.Abs(v.z-0.3f)<1e-5f&&Mathf.Abs(Mathf.Abs(v.y)-nearHalfHeight)<1e-5f));
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>
        /// カメラの模型の長さは、注視点までの Unity 距離の 1/4 と 200 m の小さい方です（冒頭のサッカーボールの 0.26 m では短く、
        /// 月から後の 1,400 m 以上では 200 m のまま）。
        /// </summary>
        [Test]
        public void CameraModelShrinksOnlyWhenTheSubjectIsClose(){
            Assert.That(CosmicObserverView.ModelLength(0.26f),Is.EqualTo(0.065f).Within(1e-5f));
            Assert.That(CosmicObserverView.ModelLength(1400f),Is.EqualTo(CosmicObserverView.ModelLengthMeters));
            Assert.That(CosmicObserverView.ModelLength(5000f),Is.EqualTo(CosmicObserverView.ModelLengthMeters));
            Assert.That(CosmicObserverView.ModelLength(-1f),Is.EqualTo(0f));
        }

        /// <summary>
        /// 俯瞰の Unity 距離の定規の目盛りの間隔は 1・2・5 × 10^n m で、距離を 2.4 より多く 6 以下の区間に分けます
        /// （後退で距離が伸びると間隔も段階的に伸び、目盛りの数は上限に収まる）。
        /// </summary>
        [Test]
        public void UnityRulerStepFollowsTheDistance(){
            Assert.That(CosmicObserverView.RulerStep(1500f),Is.EqualTo(500f).Within(1e-3f));
            Assert.That(CosmicObserverView.RulerStep(4067f),Is.EqualTo(1000f).Within(1e-3f));
            Assert.That(CosmicObserverView.RulerStep(6170f),Is.EqualTo(2000f).Within(1e-3f));
            for(float distance=0.7f;distance<2e5f;distance*=1.137f){
                float step=CosmicObserverView.RulerStep(distance);
                float mantissa=step/Mathf.Pow(10f,Mathf.Floor(Mathf.Log10(step)+1e-4f));
                Assert.That(new[]{1f,2f,5f},Has.Some.EqualTo(mantissa).Within(1e-3f),"distance="+distance+" step="+step);
                float intervals=distance/step;
                Assert.That(intervals,Is.GreaterThan(2.4f).And.LessThanOrEqualTo(6f),"distance="+distance+" step="+step);
                Assert.That(Mathf.FloorToInt(intervals)+1,Is.LessThanOrEqualTo(CosmicObserverView.MaximumRulerTicks));
            }
        }
    }
}
