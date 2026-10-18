using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// Web（WebGPU）の Player の近景の確認（URL の ?probe=1。<see cref="AsteriaWebEntry"/> が準備運転のあとに足す）。物語は始めず、自由カメラで
    /// 地面の近く → 都市の近景（細部あり）→ 都市の詳細 → 副塔 → リングの中間の段（180 km 手前）の順に置き、ステージごとに <see cref="StageSeconds"/> 秒の
    /// フレーム時間（平均・95 パーセンタイル・最大）と近景の状態をコンソールへ出す。撮影は Tools/Capture-AsteriaWeb.mjs --probe が「SHOT」の行で行う。
    /// URL に kit=off があれば、キット（都市の外装・近景の細部・リングの中間の段・副塔）を止める（A/B の片側）。Windows Player の確認は AsteriaPlayerSmoke。
    /// </summary>
    public sealed class AsteriaWebProbe:MonoBehaviour{
        public const float StageSeconds=10f;
        private const string Tag="[AsteriaProbe]";

        private IEnumerator Start(){
            string url=Application.absoluteURL??string.Empty;
            bool kitOn=!url.Contains("kit=off");
            AsteriaFreeCamera free=FindAnyObjectByType<AsteriaFreeCamera>();
            AsteriaShading shading=FindAnyObjectByType<AsteriaShading>();
            AsteriaRingDetail ringDetail=FindAnyObjectByType<AsteriaRingDetail>();
            AsteriaCity city=FindAnyObjectByType<AsteriaCity>();
            AsteriaLandmarks landmarks=FindAnyObjectByType<AsteriaLandmarks>();
            if(free==null||shading==null||free.Model==null||Camera.main==null){Debug.Log(Tag+" FAIL: 自由カメラ・Shading・カメラがありません。");yield break;}
            if(ringDetail!=null){ringDetail.KitEnabled=kitOn;}
            if(city!=null){city.ShellEnabled=kitOn;city.NearEnabled=kitOn;}
            if(landmarks!=null){landmarks.KitSecondaries=kitOn;}
            Debug.Log(string.Format(CultureInfo.InvariantCulture,"{0} start kit={1} api={2} resolution={3}x{4} tier={5}",Tag,kitOn?"on":"off",SystemInfo.graphicsDeviceType,Screen.width,Screen.height,city?.ShellTier));
            yield return this.Stage("w00_far",null);
            // 地面の近く（広場の上、北緯 0.05°・東経 0.12°。中央都市区の中）
            AsteriaFrames.BodyFromLatLon(0.05,0.12,out double ux,out double uy,out double uz);
            double r=shading.Layout.Radius+free.Model.GroundHeightAt(ux,uy,uz)+1.7;
            free.Teleport(ux*r,uy*r,uz*r,Math.PI/2,-0.12);
            yield return this.Stage("w01_ground",()=>CityStatus(city));
            // 都市の近景（細部あり）と詳細: 名所の塔の区画の中心の上 25 m を、120 m・仰角 15° と 1.2 km・仰角 10° から見る
            foreach((string name,double distance,double elevation) in new[]{("w02_city_near",120.0,15.0),("w03_city_detail",1200.0,10.0)}){
                if(city!=null&&city.TryGetDetailFrame(out AsteriaLocalFrame frame)){
                    free.Release();
                    this.PlaceCity(city,frame,distance,elevation);
                    yield return this.Stage(name,()=>CityStatus(city));
                }
            }
            // 副塔: 中央の塔から東へ約 33 km、高度 8 km から西を見る
            if(landmarks!=null){
                AsteriaFrames.BodyFromLatLon(0,0.3,out double sx,out double sy,out double sz);
                double sr=shading.Layout.Radius+free.Model.GroundHeightAt(sx,sy,sz)+8000;
                free.Teleport(sx*sr,sy*sr,sz*sr,Math.PI*1.5,-0.09);
                yield return this.Stage("w04_spire",()=>FormattableString.Invariant($"spire kitSecondaries={landmarks.KitSecondaries} kitTriangles={landmarks.KitTriangleCount}"));
            }
            // リングの中間の段（キット）: 区画の 180 km 手前（Web の画面は小さい（高さ 600 画素）ので、Windows の 350 km（1080 画素）と同じ約 11 画素になる距離）
            if(ringDetail!=null&&ringDetail.TryGetTileFrame(AsteriaRingDetail.TrialBays.Length/2,out AsteriaRingPiece ringFrame)){
                free.Release();
                this.PlaceRing(ringDetail,ringFrame,180000.0);
                yield return this.Stage("w05_ring_kit",()=>FormattableString.Invariant($"ring kitAvailable={ringDetail.KitAvailable} kitEnabled={ringDetail.KitEnabled} kitShown={ringDetail.KitShownCount} kitTriangles={ringDetail.KitTriangleCount} detailShown={ringDetail.ShownCount} detailTriangles={ringDetail.TriangleCount} pixels={ringDetail.NearestPixels:0.0}"));
            }
            Debug.Log(Tag+" done");
        }

        private static string CityStatus(AsteriaCity city)=>city==null?"city=none":FormattableString.Invariant(
            $"city kitShell enabled={city.ShellEnabled} shown={city.ShellShown} triangles={city.ShellTriangles} kitNear enabled={city.NearEnabled} shown={city.NearShown} triangles={city.NearTriangles} rebuilds={city.NearRebuilds} maxCallMs={city.NearMaxCallMilliseconds:0.0} detailShown={city.DetailShown} detailTriangles={city.DetailTriangles} baseTiles={city.TileCount}");

        /// <summary>置いた直後から StageSeconds 秒、フレーム時間を測って状態を出し、撮影の合図（SHOT）を出す（合図は測定の後半。状態が落ち着いてから）。</summary>
        private IEnumerator Stage(string name,Func<string> status){
            var samples=new List<float>();
            float end=Time.realtimeSinceStartup+StageSeconds,shotAt=Time.realtimeSinceStartup+StageSeconds*0.75f;
            bool shot=false;
            while(Time.realtimeSinceStartup<end){
                samples.Add(Time.unscaledDeltaTime*1000f);
                if(!shot&&Time.realtimeSinceStartup>=shotAt){shot=true;Debug.Log(Tag+" SHOT "+name);}
                yield return null;
            }
            samples.Sort();
            if(samples.Count==0){yield break;}
            float sum=0;foreach(float s in samples){sum+=s;}
            Debug.Log(string.Format(CultureInfo.InvariantCulture,"{0} stage={1} frames={2} avg={3:0.00}ms p95={4:0.00}ms p99={5:0.00}ms max={6:0.00}ms {7}",Tag,name,samples.Count,sum/samples.Count,
                samples[Math.Min(samples.Count-1,(int)(samples.Count*0.95))],samples[Math.Min(samples.Count-1,(int)(samples.Count*0.99))],samples[samples.Count-1],status!=null?status():""));
        }

        /// <summary>名所の塔の区画の中心の上 25 m を、distance m・仰角 elevation 度から見る（Editor の citydetail:&lt;距離&gt;:0:&lt;仰角&gt; と同じ置き方）。</summary>
        private void PlaceCity(AsteriaCity city,AsteriaLocalFrame frame,double distance,double elevationDegrees){
            var pose=Camera.main.GetComponent<Omni.Logical.Transform>();
            Quaternion tile=frame.Rotation;
            Vector3 up=tile*Vector3.up;
            double elevation=elevationDegrees*Math.PI/180;
            Vector3 world=tile*new Vector3(0,(float)Math.Sin(elevation),(float)Math.Cos(elevation));
            Vector3 target=up*25f;
            if(pose==null||!AsteriaMath.TryGetWorldPosition(city.transform,out Omni.Logical.Position3 origin)||!AsteriaMath.TryGetWorldPosition(city.transform.parent,out Omni.Logical.Position3 parent)||
               !AsteriaMath.TryDifference(origin,parent,out double ox,out double oy,out double oz)){return;}
            pose.LocalPosition=AsteriaMath.Vector(ox+frame.X+target.x+world.x*distance,oy+frame.Y+target.y+world.y*distance,oz+frame.Z+target.z+world.z*distance);
            pose.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(-world,up));
            pose.SyncUnityTransform();
            Camera.main.fieldOfView=60f;
        }

        /// <summary>リングの試験の区画の中心を、distance m 手前から見る（Editor の ringdetail:&lt;距離&gt;:0:0 と同じ置き方）。</summary>
        private void PlaceRing(AsteriaRingDetail ringDetail,AsteriaRingPiece frame,double distance){
            var pose=Camera.main.GetComponent<Omni.Logical.Transform>();
            var forward=new Vector3((float)frame.RadialX,(float)frame.RadialY,(float)frame.RadialZ);
            var normal=new Vector3((float)frame.NormalX,(float)frame.NormalY,(float)frame.NormalZ);
            Quaternion tile=Quaternion.LookRotation(forward,normal);
            Vector3 world=tile*Vector3.forward;
            if(pose==null||!AsteriaMath.TryGetWorldPosition(ringDetail.transform,out Omni.Logical.Position3 origin)||!AsteriaMath.TryGetWorldPosition(ringDetail.transform.parent,out Omni.Logical.Position3 parent)||
               !AsteriaMath.TryDifference(origin,parent,out double ox,out double oy,out double oz)){return;}
            pose.LocalPosition=AsteriaMath.Vector(ox+frame.X+world.x*distance,oy+frame.Y+world.y*distance,oz+frame.Z+world.z*distance);
            pose.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(-world,tile*Vector3.up));
            pose.SyncUnityTransform();
            Camera.main.fieldOfView=60f;
        }
    }
}
