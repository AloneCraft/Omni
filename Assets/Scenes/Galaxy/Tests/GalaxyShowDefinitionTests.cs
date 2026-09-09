using System;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Core;
using Omni.Galaxy.Editor;
using UnityEditor;

namespace Omni.Galaxy.Tests{
    /// <summary>
    /// 3プリセットのショー定義が破綻していないことを検証します。
    /// ショットの索引解決に穴があると、その時刻だけカメラが止まる／飛ぶ形で表面化します。
    /// </summary>
    public class GalaxyShowDefinition{
        private static Omni.Galaxy.GalaxyShowDefinition Load(string path){
            var show=AssetDatabase.LoadAssetAtPath<Omni.Galaxy.GalaxyShowDefinition>(path);
            Assert.IsNotNull(show,$"ショー定義が見つかりません: {path}。GalaxyShowAssetBuilder を実行してください");
            return show;
        }

        [Test,Category("Unit")]public void TotalDurationSeconds(){
            {
                //Shortが30秒前後であるテスト
                Omni.Galaxy.GalaxyShowDefinition show=Load(GalaxyShowAssetBuilder.ShortPath);
                Assert.AreEqual(30.0,show.TotalDurationSeconds,1.0);
            }
            {
                //Standardが75秒前後であるテスト
                Omni.Galaxy.GalaxyShowDefinition show=Load(GalaxyShowAssetBuilder.StandardPath);
                Assert.AreEqual(75.0,show.TotalDurationSeconds,2.0);
            }
            {
                //Longが150秒前後であるテスト
                Omni.Galaxy.GalaxyShowDefinition show=Load(GalaxyShowAssetBuilder.LongPath);
                Assert.AreEqual(150.0,show.TotalDurationSeconds,3.0);
            }
        }

        [Test,Category("Unit")]public void Shots(){
            string[] paths={GalaxyShowAssetBuilder.ShortPath,GalaxyShowAssetBuilder.StandardPath,GalaxyShowAssetBuilder.LongPath};
            for(int p=0;p<paths.Length;p++){
                Omni.Galaxy.GalaxyShowDefinition show=Load(paths[p]);
                GalaxyShot[] shots=show.Shots;

                {
                    //ショットが1つ以上あるテスト
                    Assert.Greater(shots.Length,0,paths[p]);
                }
                {
                    //全ショットの尺が正であるテスト。0だと索引解決が退化する
                    for(int i=0;i<shots.Length;i++){
                        Assert.Greater(shots[i].DurationSeconds,0.0,$"{paths[p]} のショット{i}の尺が0以下です");
                    }
                }
                {
                    //参照する天体キーがカタログに実在するテスト
                    for(int i=0;i<shots.Length;i++){
                        Assert.IsTrue(Omni.Galaxy.GalaxyBodyCatalog.TryGet(shots[i].TargetBody,out _),
                            $"{paths[p]} のショット{i}が未知の天体キーを参照しています: {shots[i].TargetBody}");
                    }
                }
                {
                    //島の名前が空でないテスト
                    for(int i=0;i<shots.Length;i++){
                        Assert.IsFalse(string.IsNullOrEmpty(shots[i].TargetIsland),$"{paths[p]} のショット{i}に島が設定されていません");
                    }
                }
                {
                    //カメラ距離が最小値(半径の1.15倍)以上であるテスト。
                    //これを割るとメッシュ内部へ入り、背面カリングで画面が真っ黒になる
                    for(int i=0;i<shots.Length;i++){
                        Assert.IsTrue(shots[i].StartDistanceRadii>=FromFloat(1.15f),$"{paths[p]} のショット{i}の開始距離が近すぎます");
                        Assert.IsTrue(shots[i].EndDistanceRadii>=FromFloat(1.15f),$"{paths[p]} のショット{i}の終了距離が近すぎます");
                    }
                }
                {
                    //画角が現実的な範囲であるテスト
                    for(int i=0;i<shots.Length;i++){
                        Assert.Greater(shots[i].StartFieldOfView,10.0f);
                        Assert.Less(shots[i].StartFieldOfView,120.0f);
                        Assert.Greater(shots[i].EndFieldOfView,10.0f);
                        Assert.Less(shots[i].EndFieldOfView,120.0f);
                    }
                }
            }
        }

        [Test,Category("Unit")]public void TryResolveShot(){
            Omni.Galaxy.GalaxyShowDefinition show=Load(GalaxyShowAssetBuilder.StandardPath);
            {
                //先頭時刻が最初のショットに解決されるテスト
                Assert.IsTrue(show.TryResolveShot(0.0,out int index,out double elapsed,out float normalized));
                Assert.AreEqual(0,index);
                Assert.AreEqual(0.0,elapsed,1e-4);
                Assert.AreEqual(0.0f,normalized,1e-4f);
            }
            {
                //全時刻が隙間なく解決されるテスト。解決できない時刻があるとそこで絵が止まる
                double total=show.TotalDurationSeconds;
                for(double t=0.0;t<total;t+=0.25){
                    Assert.IsTrue(show.TryResolveShot(t,out _,out _,out _),$"時刻{t}が解決できません");
                }
            }
            {
                //ショット境界の直前と直後で索引が1つずつ進むテスト
                GalaxyShot[] shots=show.Shots;
                double cursor=0.0;
                for(int i=0;i<shots.Length-1;i++){
                    cursor+=shots[i].DurationSeconds;
                    Assert.IsTrue(show.TryResolveShot(cursor-0.01,out int before,out _,out _));
                    Assert.AreEqual(i,before);
                    Assert.IsTrue(show.TryResolveShot(cursor+0.01,out int after,out _,out _));
                    Assert.AreEqual(i+1,after);
                }
            }
            {
                //終端を超えた時刻も最終ショットへ丸められるテスト（範囲外で例外を出さない）
                Assert.IsTrue(show.TryResolveShot(show.TotalDurationSeconds+100.0,out int index,out double elapsed,out float normalized));
                Assert.AreEqual(show.Shots.Length-1,index);
                Assert.AreEqual(show.Shots[index].DurationSeconds,elapsed,1e-3);
                Assert.AreEqual(1.0f,normalized,1e-4f);
            }
        }

        [Test,Category("Unit")]public void ShotSpatialContractUsesValues(){
            // カメラの距離・注視offsetはScriptableObject内でもLogical値を正本にします。
            Assert.AreEqual(typeof(double),typeof(Omni.Galaxy.GalaxyShot).GetField(nameof(Omni.Galaxy.GalaxyShot.DurationSeconds)).FieldType);
            Assert.AreEqual(typeof(Omni.Logical.Scalar),typeof(Omni.Galaxy.GalaxyShot).GetProperty(nameof(Omni.Galaxy.GalaxyShot.StartDistanceRadii)).PropertyType);
            Assert.AreEqual(typeof(Omni.Logical.Scalar),typeof(Omni.Galaxy.GalaxyShot).GetProperty(nameof(Omni.Galaxy.GalaxyShot.EndDistanceRadii)).PropertyType);
            Assert.AreEqual(typeof(Omni.Logical.Vector3),typeof(Omni.Galaxy.GalaxyShot).GetProperty(nameof(Omni.Galaxy.GalaxyShot.LookOffsetRadii)).PropertyType);

            var shot=new Omni.Galaxy.GalaxyShot{
                StartDistanceRadii=FromFloat(2.5f),
                EndDistanceRadii=FromFloat(4.0f),
                LookOffsetRadii=new Omni.Logical.Vector3(FromFloat(-0.5f),Omni.Logical.Scalar.Zero,FromFloat(3.0f)),
            };

            Assert.AreEqual(FromFloat(2.5f),shot.StartDistanceRadii);
            Assert.AreEqual(FromFloat(4.0f),shot.EndDistanceRadii);
            Assert.AreEqual(FromFloat(-0.5f),shot.LookOffsetRadii.X);
            Assert.AreEqual(FromFloat(3.0f),shot.LookOffsetRadii.Z);
        }

        [Test,Category("Unit")]public void DistanceShotsInterpolateLookOffsetByCameraPullback(){
            string[] paths={
                GalaxyShowAssetBuilder.ShortPath,
                GalaxyShowAssetBuilder.StandardPath,
                GalaxyShowAssetBuilder.LongPath,
            };
            int distanceShotCount=0;
            for(int pathIndex=0;pathIndex<paths.Length;pathIndex++){
                GalaxyShot[] shots=Load(paths[pathIndex]).Shots;
                for(int shotIndex=0;shotIndex<shots.Length;shotIndex++){
                    GalaxyShot shot=shots[shotIndex];
                    if(!shot.TargetIsland.StartsWith(
                            "Distance_",System.StringComparison.Ordinal)){
                        continue;
                    }

                    distanceShotCount++;
                    string context=$"{paths[pathIndex]} shot {shotIndex}";
                    Assert.IsTrue(shot.InterpolateLookOffsetByDistance,context);
                    Assert.AreEqual(Omni.Logical.Vector3.Zero,shot.StartLookOffsetRadii,context);
                    Assert.AreEqual(shot.LookOffsetRadii,shot.EndLookOffsetRadii,context);
                }
            }
            Assert.Greater(distanceShotCount,0,"Distanceショットが検証対象にありません。");
        }

        [Test,Category("Unit")]public void LineupDollyViewsTheXAlignedBodiesFromTheSide(){
            string[] paths={
                GalaxyShowAssetBuilder.ShortPath,
                GalaxyShowAssetBuilder.StandardPath,
                GalaxyShowAssetBuilder.LongPath,
            };
            int lineupDollyCount=0;
            for(int pathIndex=0;pathIndex<paths.Length;pathIndex++){
                GalaxyShot[] shots=Load(paths[pathIndex]).Shots;
                for(int shotIndex=0;shotIndex<shots.Length;shotIndex++){
                    GalaxyShot shot=shots[shotIndex];
                    if(!string.Equals(shot.TargetIsland,"Lineup",System.StringComparison.Ordinal)||
                        !string.Equals(shot.TargetBody,"Saturn",System.StringComparison.Ordinal)){
                        continue;
                    }

                    lineupDollyCount++;
                    string context=$"{paths[pathIndex]} shot {shotIndex}";
                    double startXComponent=Math.Abs(Math.Sin(
                        shot.StartYawDegrees*Math.PI/180.0));
                    double endXComponent=Math.Abs(Math.Sin(
                        shot.EndYawDegrees*Math.PI/180.0));
                    Assert.LessOrEqual(startXComponent,0.5,context+" start");
                    Assert.LessOrEqual(endXComponent,0.5,context+" end");
                }
            }
            Assert.Greater(lineupDollyCount,0,"Lineup Dollyが検証対象にありません。");
        }

        [Test,Category("Unit")]public void ShowAssetsSerializeOnlySpatialFields(){
            // Rebuild Shows後は、旧float空間フィールドを残さずraw limbのLogicalフィールドだけを保存します。
            string[] paths={GalaxyShowAssetBuilder.ShortPath,GalaxyShowAssetBuilder.StandardPath,GalaxyShowAssetBuilder.LongPath};
            for(int i=0;i<paths.Length;i++){
                Omni.Galaxy.GalaxyShowDefinition show=Load(paths[i]);
                string yaml=File.ReadAllText(paths[i]);
                int shotCount=show.Shots.Length;

                Assert.AreEqual(shotCount,Regex.Matches(yaml,@"(?m)^\s+m_StartDistanceRadii:").Count,paths[i]);
                Assert.AreEqual(shotCount,Regex.Matches(yaml,@"(?m)^\s+m_EndDistanceRadii:").Count,paths[i]);
                Assert.AreEqual(shotCount,Regex.Matches(yaml,@"(?m)^\s+m_LookOffsetRadiiX:").Count,paths[i]);
                Assert.AreEqual(shotCount,Regex.Matches(yaml,@"(?m)^\s+m_LookOffsetRadiiY:").Count,paths[i]);
                Assert.AreEqual(shotCount,Regex.Matches(yaml,@"(?m)^\s+m_LookOffsetRadiiZ:").Count,paths[i]);
                Assert.IsFalse(Regex.IsMatch(yaml,@"(?m)^\s+(?:StartDistanceRadii|EndDistanceRadii|LookOffsetRadii):"),paths[i]);
            }
        }
        private static Omni.Logical.Scalar FromFloat(float value){
            Assert.IsTrue(Omni.Logical.Scalar.TryFromFloat(value,out Omni.Logical.Scalar result));
            return result;
        }
    }
}
