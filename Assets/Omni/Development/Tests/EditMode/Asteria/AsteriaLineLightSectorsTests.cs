using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 線光源の区画の一覧（AsteriaLineLightSectors、DevelopmentDocs/Plans/AsteriaNightStreet.md「線光源の区画の一覧」）の契約。
    /// 区画は「その区画の画素に届きうる光源」をすべて持ち（区画の境・端も）、上限を超えない限り、区画の一覧だけを回した光は全光源を回した光と一致する。
    /// 上限を超えた区画は寄与の目安の大きい順に残して捨てた数を記録し、端点は惑星の大きさの座標でも倍精度で局所にしてから float にする。
    /// 描画と同じ HLSL を GPU で評価し、区画の一覧と全光源（検証の参照）が同じ値になることも確かめる。
    /// </summary>
    public sealed class AsteriaLineLightSectorsTests{
        private const string ContractPath="Assets/Omni/Development/Tests/EditMode/Asteria/AsteriaLineLightsContract.compute";
        private const double PlanetRadius=6500000.0;
        private LineLightSettingsScope settings;

        // AsteriaLineLights の設定は静的（Play 中の street:lights・sector:* の計測で変わったまま残りうる）なので、試験の前に既定へ戻し、後で元へ戻す
        [SetUp]public void SetUp(){this.settings=new LineLightSettingsScope();}
        [TearDown]public void TearDown(){this.settings?.Dispose();this.settings=null;}

        /// <summary>
        /// E1〜E3 の実験の切れ端（60 m・光源 64 本。本番の通り AsteriaStreet に置き換えて削除した）と同じ並びの光源（60 m あたり 64 本: 誘導線 7.5 m × 8 × 2、破線 2 m × 16、壁の線 7.5 m × 8 × 4）を s の向きへ copies 回繰り返した、通りの局所の線分。
        /// </summary>
        internal static List<(Vector3 A,Vector3 B,float Radius,float Range,Vector3 Radiance)> StripLights(int copies,float rangeScale=1f){
            var list=new List<(Vector3,Vector3,float,float,Vector3)>();
            var orange=new Vector3(1.00f,0.42f,0.08f)*12f;
            var cyan=new Vector3(0.18f,0.78f,1.00f)*12f;
            for(int copy=0;copy<copies;copy++){
                float s0=copy*60f;
                for(int side=-1;side<=1;side+=2){
                    for(int k=0;k<8;k++){list.Add((new Vector3(side*8f,0.08f,s0+k*7.5f),new Vector3(side*8f,0.08f,s0+(k+1)*7.5f),0.06f,40f*rangeScale,orange));}
                }
                for(int k=0;k<16;k++){
                    float z=s0+1f+k*3.75f;
                    list.Add((new Vector3(0f,0.08f,z),new Vector3(0f,0.08f,z+2f),0.06f,30f*rangeScale,cyan));
                }
                for(int side=-1;side<=1;side+=2){
                    float x=side*11.85f;
                    for(int k=0;k<8;k++){
                        list.Add((new Vector3(x,3.2f,s0+k*7.5f),new Vector3(x,3.2f,s0+(k+1)*7.5f),0.05f,40f*rangeScale,cyan));
                        list.Add((new Vector3(x,7.8f,s0+k*7.5f),new Vector3(x,7.8f,s0+(k+1)*7.5f),0.05f,40f*rangeScale,orange));
                    }
                }
            }
            return list;
        }

        /// <summary>局所の線分を、原点 origin・回転 rotation の通りに置いた天体座標の光源にする（倍精度で回す。AsteriaStreetFrame.ToBody と同じ）。</summary>
        internal static List<AsteriaLineLight> ToBody(List<(Vector3 A,Vector3 B,float Radius,float Range,Vector3 Radiance)> local,double ox,double oy,double oz,Quaternion rotation){
            var lights=new List<AsteriaLineLight>(local.Count);
            foreach(var l in local){
                AsteriaStreetFrame.RotateDouble(rotation,l.A.x,l.A.y,l.A.z,out double ax,out double ay,out double az);
                AsteriaStreetFrame.RotateDouble(rotation,l.B.x,l.B.y,l.B.z,out double bx,out double by,out double bz);
                lights.Add(new AsteriaLineLight(ox+ax,oy+ay,oz+az,ox+bx,oy+by,oz+bz,l.Radius,l.Range,l.Radiance));
            }
            return lights;
        }

        private static readonly Quaternion Tilted=Quaternion.Euler(23f,-71f,8f);

        /// <summary>
        /// 区画には、届く範囲の s の区間（端点の s ± 届く距離 ± 余白）が重なる光源がすべて入り、重ならない光源は入らない。区画の境をまたいで届く光源は両側の区画に入る。
        /// 全光源の届く範囲は区画の一覧が覆う範囲の中にある（端の画素も区画を持つ）。
        /// </summary>
        [Test]
        public void SectorsHoldEveryLightThatCanReachThemAndNothingElse(){
            var local=StripLights(8);
            List<AsteriaLineLight> lights=ToBody(local,PlanetRadius,1234.5,-987.25,Tilted);
            AsteriaLineLightSectorTable table=AsteriaLineLightSectors.Build(lights,PlanetRadius,1234.5,-987.25,Tilted,20f,512);
            Assert.AreEqual(512,table.LightCount);
            Assert.AreEqual(0,table.Dropped,"上限 512 では捨てない");
            int straddling=0;
            for(int i=0;i<local.Count;i++){
                double lo=Math.Min(local[i].A.z,local[i].B.z)-local[i].Range,hi=Math.Max(local[i].A.z,local[i].B.z)+local[i].Range;
                Assert.GreaterOrEqual(lo,table.StartS,"光源 "+i+" の届く範囲の始まりが一覧の中");
                Assert.LessOrEqual(hi,table.EndS,"光源 "+i+" の届く範囲の終わりが一覧の中");
                int inSectors=0;
                for(int j=0;j<table.SectorCount;j++){
                    double s0=table.StartS+j*20.0,s1=s0+20.0;
                    bool reaches=lo-AsteriaLineLightSectorTable.Margin<s1&&hi+AsteriaLineLightSectorTable.Margin>=s0;
                    bool listed=Array.IndexOf(table.Sector(j).Array,i,table.Sector(j).Offset,table.Sector(j).Count)>=0;
                    Assert.AreEqual(reaches,listed,"光源 "+i+"（s "+lo.ToString("0.##")+"〜"+hi.ToString("0.##")+"）と区画 "+j+"（"+s0+"〜"+s1+"）");
                    if(listed){inSectors++;}
                }
                if(inSectors>1){straddling++;}
            }
            Assert.AreEqual(local.Count,straddling,"届く距離 30〜40 m は区画 20 m より長いので、どの光源も複数の区画に入る");
            for(int j=0;j<table.SectorCount;j++){AssertFloorFirstAndAscending(table,j);}
        }

        /// <summary>
        /// 区画の並び: 先頭の FloorCounts[j] 本が床の高さの光源（局所の Y が 0.25 m 未満）で残りはそれ以外、どちらの中も番号は昇順。
        /// 画面空間の反射のパスが、床の高さの光源の鏡面だけ・それ以外の鏡面だけを求めるとき、要らない側を読まないための並び（Shader は先頭の語の上位 16 bit の本数で範囲を分ける）。
        /// </summary>
        private static void AssertFloorFirstAndAscending(AsteriaLineLightSectorTable table,int j){
            ArraySegment<int> sector=table.Sector(j);
            int floorCount=table.FloorCounts[j];
            Assert.LessOrEqual(floorCount,sector.Count,"区画 "+j);
            for(int k=0;k<sector.Count;k++){
                int i=sector.Array[sector.Offset+k];
                bool floorLevel=AsteriaLineLightSectorTable.IsFloorLevel(table.LocalA[i],table.LocalB[i]);
                Assert.AreEqual(k<floorCount,floorLevel,"区画 "+j+" の "+k+" 番目（光源 "+i+"）は、床の高さの光源が先");
                if(k>0&&k!=floorCount){Assert.Less(sector.Array[sector.Offset+k-1],i,"区画 "+j+" の番号は、床の高さの光源の中・それ以外の中で昇順");}
            }
        }

        /// <summary>
        /// Shader へ渡す区画の先頭の語は、下位 16 bit が本数・上位 16 bit が先頭に並べた床の高さの光源の本数。床の高さの基準は Shader の AsteriaLineLightFloorHeight と同じ値。
        /// 本数の上限 0xFFFF を超える上限は受けない（語に収まらない）。
        /// </summary>
        [Test]
        public void SectorHeaderWordPacksTheCountAndTheFloorLevelCountAndMatchesTheShaderThreshold(){
            AsteriaLineLightSectorTable table=AsteriaLineLightSectors.Build(ToBody(StripLights(2),0,0,0,Quaternion.identity),0,0,0,Quaternion.identity,20f,64);
            uint[] data=table.PackSectorData();
            int stride=table.Capacity+1;
            int totalFloor=0;
            for(int j=0;j<table.SectorCount;j++){
                uint header=data[j*stride];
                Assert.AreEqual((uint)table.Counts[j],header&0xFFFFu,"区画 "+j+" の本数");
                Assert.AreEqual((uint)table.FloorCounts[j],header>>16,"区画 "+j+" の床の高さの光源の本数");
                for(int k=0;k<table.Counts[j];k++){Assert.AreEqual((uint)table.Indices[j*table.Capacity+k],data[j*stride+1+k],"区画 "+j+" の "+k+" 番目");}
                totalFloor+=table.FloorCounts[j];
            }
            Assert.Greater(totalFloor,0,"この並びには床の高さの光源（誘導線・破線）がある");
            int totalAll=0;foreach(int c in table.Counts){totalAll+=c;}
            Assert.Less(totalFloor,totalAll,"壁の光は床の高さではない");
            Assert.Throws<ArgumentOutOfRangeException>(()=>AsteriaLineLightSectors.Build(ToBody(StripLights(1),0,0,0,Quaternion.identity),0,0,0,Quaternion.identity,20f,AsteriaLineLightSectorTable.MaxCapacity+1));
            string hlsl=System.IO.File.ReadAllText("Assets/Omni/Development/Asteria/Shaders/Common/AsteriaLineLights.hlsl");
            StringAssert.Contains("AsteriaLineLightFloorHeight = "+AsteriaLineLightSectorTable.FloorHeight.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)+";",hlsl,"Shader の床の高さの基準が C# の FloorHeight と違う");
        }

        /// <summary>
        /// 区画の一覧だけを回した光（C# の式。Shader と同じ打ち切り: 線分の最近点が届く距離より遠い光源は評価しない）は、全光源を回した光と同じ値になる。
        /// 光源 512 本（切れ端 × 8）、画素は区画の境の ±1 mm・±2 cm、通りの両端と外、光源の密な中ほど（床・両側の壁、滑らかな面と粗い面）。
        /// 対照: 届く距離を半分に見積もった一覧（20〜40 m 先から届く光源が欠ける）では値が合わない（この試験が一覧の欠けを検出できる）。
        /// </summary>
        [Test]
        public void SectorListLightEqualsAllLightsAtBoundariesEndsAndDenseSpots(){
            var local=StripLights(8);
            List<AsteriaLineLight> lights=ToBody(local,0,0,0,Quaternion.identity);
            AsteriaLineLightSectorTable table=AsteriaLineLightSectors.Build(lights,0,0,0,Quaternion.identity,20f,512);
            AsteriaLineLightSectorTable shortTable=AsteriaLineLightSectors.Build(ToBody(StripLights(8,0.5f),0,0,0,Quaternion.identity),0,0,0,Quaternion.identity,20f,512);
            var pixels=Pixels(table);
            int lit=0,brokenMismatch=0;
            foreach(var px in pixels){
                Vector3 all=Sum(table,null,px.Position,px.Normal,px.View,px.Roughness);
                int sector=table.SectorOf(px.Position.z);
                Vector3 listed=sector<0?Vector3.zero:Sum(table,table.Sector(sector),px.Position,px.Normal,px.View,px.Roughness);
                Assert.AreEqual(all.x,listed.x,1e-6f*Mathf.Max(1f,all.x),"画素 "+px.Position+" n="+px.Normal+" の区画 "+sector+" と全光源");
                Assert.AreEqual(all.z,listed.z,1e-6f*Mathf.Max(1f,all.z),"画素 "+px.Position+" の青");
                if(all.x>1e-3f){lit++;}
                int shortSector=shortTable.SectorOf(px.Position.z);
                Vector3 broken=shortSector<0?Vector3.zero:Sum(table,shortTable.Sector(shortSector),px.Position,px.Normal,px.View,px.Roughness);
                if(Mathf.Abs(broken.x-all.x)>1e-5f*Mathf.Max(1f,all.x)){brokenMismatch++;}
            }
            Assert.Greater(lit,pixels.Count/2,"比べた画素の半分以上に光がある");
            Assert.Greater(brokenMismatch,10,"対照: 届く範囲を短く見積もった一覧は光が欠ける");
        }

        /// <summary>
        /// filter の分割（画面空間の反射のパスは、filter 1 = 床の高さの光源の鏡面だけ・filter 2 = それ以外の鏡面だけ）が、全光源の鏡面（filter 0）の内訳になっていること:
        /// 床の高さの鏡面 + それ以外の鏡面 = 全体の鏡面、filter 1・2 の単独の値は filter 3（両方を分けて返す）の内訳と同じ。
        /// 区画の並びは床の高さの光源が先で、filter 1・2 は先頭の本数で範囲を分ける（要らない側を読まない）。この分け方を誤ると、床の筋が欠ける・二重になる。
        /// </summary>
        [Test]
        public void SplitFiltersPartitionTheSpecularOfTheFullLight(){
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null){Assert.Ignore("グラフィックス装置がない（-nographics）ので、GPU の試験は行わない。");}
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("コンピュートを使えない環境。");}
            var shader=UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(ContractPath);
            Assert.That(shader,Is.Not.Null,ContractPath);
            AsteriaLineLightSectorTable table=AsteriaLineLightSectors.Build(ToBody(StripLights(2),0,0,0,Quaternion.identity),0,0,0,Quaternion.identity,20f,64);
            var camera=new Vector3(0f,1.7f,20f);
            var pixels=new List<(Vector3 position,Vector3 normal,Vector3 view,float roughness)>();
            foreach(float z in new[]{4f,15f,31f,57f,80f}){
                foreach(float x in new[]{-8.05f,-3f,0.02f,7.9f}){
                    var p=new Vector3(x,0f,z);
                    pixels.Add((p,Vector3.up,(camera-p).normalized,0.05f));
                    pixels.Add((p,Vector3.up,(camera-p).normalized,0.3f));
                }
                var wall=new Vector3(-12f,3.3f,z);
                pixels.Add((wall,Vector3.right,(camera-wall).normalized,0.2f));
            }
            Vector4[] r=AsteriaLineLightsTests.EvaluateTable(shader,pixels,table,Vector3.zero,Quaternion.identity,false,"EvaluateFilters",7);
            int floorLit=0,otherLit=0;
            for(int i=0;i<pixels.Count;i++){
                string label="画素 "+i+" "+pixels[i].position+" 粗さ "+pixels[i].roughness;
                for(int c=0;c<3;c++){
                    float specular=r[i*7+1][c];
                    Assert.AreEqual(0f,r[i*7+2][c],0f,"filter 3 は拡散を求めない "+label);
                    Assert.AreEqual(specular,r[i*7+3][c]+r[i*7+4][c],1e-5f*Mathf.Max(1f,specular),"床の高さ + それ以外 = 全体の鏡面 "+label);
                    Assert.AreEqual(r[i*7+4][c],r[i*7+5][c],1e-6f*Mathf.Max(1f,r[i*7+4][c]),"filter 1 の床の高さの鏡面は filter 3 の内訳と同じ "+label);
                    Assert.AreEqual(r[i*7+3][c],r[i*7+6][c],1e-6f*Mathf.Max(1f,r[i*7+3][c]),"filter 2 のそれ以外の鏡面は filter 3 の内訳と同じ "+label);
                }
                if(r[i*7+4].x>1e-4f){floorLit++;}
                if(r[i*7+3].x>1e-4f){otherLit++;}
            }
            Assert.Greater(floorLit,3,"床の高さの光源の鏡面が出る画素（誘導線の近く）を含む");
            Assert.Greater(otherLit,0,"壁の線の鏡面が出る画素を含む");
        }

        /// <summary>区画の境（±1 mm・±2 cm）・両端と外・中ほどの画素（通りの局所座標。床と両側の壁）。</summary>
        private static List<(Vector3 Position,Vector3 Normal,Vector3 View,float Roughness)> Pixels(AsteriaLineLightSectorTable table){
            var s=new List<float>();
            for(int j=0;j<=table.SectorCount;j++){
                float b=table.StartS+j*table.SectorLength;
                if(b<-5f||b>485f){continue;}
                foreach(float d in new[]{-0.02f,-0.001f,0.001f,0.02f}){s.Add(b+d);}
            }
            s.AddRange(new[]{0f,0.5f,479.5f,480f,-30f,510f,table.StartS-0.5f,table.EndS+0.5f});
            var random=new System.Random(11);
            for(int k=0;k<40;k++){s.Add(200f+(float)random.NextDouble()*80f);}
            var camera=new Vector3(0f,1.7f,180f);
            var pixels=new List<(Vector3,Vector3,Vector3,float)>();
            foreach(float z in s){
                foreach(float x in new[]{-11.9f,-8.05f,-3f,0.03f,5f,11.9f}){
                    var p=new Vector3(x,0f,z);
                    pixels.Add((p,Vector3.up,(camera-p).normalized,x<0f?0.05f:0.3f));
                }
                foreach(float y in new[]{1f,3.3f,7.9f}){
                    var left=new Vector3(-12f,y,z);var right=new Vector3(12f,y,z);
                    pixels.Add((left,Vector3.right,(camera-left).normalized,0.55f));
                    pixels.Add((right,Vector3.left,(camera-right).normalized,0.2f));
                }
            }
            return pixels;
        }

        /// <summary>
        /// Shader（AsteriaLineLightsSplit、filter 0）と同じ打ち切りと和の順の C# の写し。list が null なら全光源、そうでなければ区画の番号の並び。
        /// 返す値 = 拡散 + 鏡面（どちらも放射輝度を掛けた rgb）。
        /// </summary>
        private static Vector3 Sum(AsteriaLineLightSectorTable table,ArraySegment<int>? list,Vector3 p,Vector3 n,Vector3 v,float roughness){
            Vector3 sum=Vector3.zero;
            int count=list?.Count??table.LightCount;
            Vector3 r=Vector3.Reflect(-v,n);
            for(int k=0;k<count;k++){
                int i=list.HasValue?list.Value.Array[list.Value.Offset+k]:k;
                Vector4 a4=table.LocalA[i],b4=table.LocalB[i];
                Vector3 a=(Vector3)a4-p,b=(Vector3)b4-p;
                Vector3 ab=b-a;
                float length2=Vector3.Dot(ab,ab);
                float t0=Mathf.Clamp01(-Vector3.Dot(a,ab)/Mathf.Max(length2,1e-6f));
                Vector3 nearest=a+ab*t0;
                if(Vector3.Dot(nearest,nearest)>a4.w*a4.w||length2<1e-12f){continue;}
                Vector3 le=table.Radiance[i];
                sum+=AsteriaLineLightMath.DiffuseClosedForm(a,b,b4.w,a4.w,le,n);
                sum+=le*AsteriaLineLightMath.SpecularCoverage(a,b,b4.w,a4.w,r,roughness);
            }
            return sum;
        }

        /// <summary>
        /// 上限: 区画あたり 32 本では、届きうる光源が 32 本を超える区画は寄与の目安の大きい順に 32 本を残し（床の高さの光源が先・番号は昇順に並べ直す）、捨てた数を区画ごとに足して記録する。
        /// 残した光源の目安は、捨てた光源の目安より小さくない。
        /// </summary>
        [Test]
        public void CapacityKeepsTheStrongestLightsAndRecordsWhatItDropped(){
            List<AsteriaLineLight> lights=ToBody(StripLights(8),0,0,0,Quaternion.identity);
            AsteriaLineLightSectorTable full=AsteriaLineLightSectors.Build(lights,0,0,0,Quaternion.identity,20f,512);
            AsteriaLineLightSectorTable capped=AsteriaLineLightSectors.Build(lights,0,0,0,Quaternion.identity,20f,32);
            int expectedDropped=0,overfull=0;
            for(int j=0;j<full.SectorCount;j++){
                Assert.AreEqual(full.Counts[j],capped.Candidates[j],"区画 "+j+" の届きうる光源の数");
                int over=Math.Max(0,full.Counts[j]-32);
                expectedDropped+=over;
                if(over>0){overfull++;}
                ArraySegment<int> kept=capped.Sector(j);
                Assert.AreEqual(Math.Min(32,full.Counts[j]),kept.Count,"区画 "+j+" の残した本数");
                AssertFloorFirstAndAscending(capped,j);
                if(over==0){continue;}
                double s0=capped.StartS+j*20.0,s1=s0+20.0;
                var keptSet=new HashSet<int>();
                double minKept=double.MaxValue;
                for(int k=0;k<kept.Count;k++){
                    int i=kept.Array[kept.Offset+k];keptSet.Add(i);
                    minKept=Math.Min(minKept,AsteriaLineLightSectors.Score(capped.LocalA[i],capped.LocalB[i],capped.Radiance[i],s0,s1));
                }
                ArraySegment<int> all=full.Sector(j);
                for(int k=0;k<all.Count;k++){
                    int i=all.Array[all.Offset+k];
                    if(keptSet.Contains(i)){continue;}
                    Assert.LessOrEqual(AsteriaLineLightSectors.Score(capped.LocalA[i],capped.LocalB[i],capped.Radiance[i],s0,s1),minKept,"区画 "+j+" で捨てた光源 "+i+" の目安は残した光源以下");
                }
            }
            Assert.Greater(expectedDropped,0,"この並び（約 1.1 本/m、届く距離 30〜40 m）は 1 区画に 32 本を超えて届く");
            Assert.AreEqual(expectedDropped,capped.Dropped,"捨てた数を黙って減らさず記録する");
            Assert.AreEqual(overfull,capped.OverfullSectors);
            Assert.AreEqual(full.MaxCandidates,capped.MaxCandidates);
        }

        /// <summary>
        /// 精度: 通りの原点が惑星の大きさの座標（6.5e6 m）で傾いていても、光源の局所の端点は倍精度で求めてから float にするので、置いた局所の値に 0.1 mm 以内で戻る
        /// （float で先に引くと 0.5 m 刻み）。カメラを 1 mm ずつ動かすと、渡す原点のカメラ相対の位置も 1 mm ずつ変わる。
        /// </summary>
        [Test]
        public void LocalEndpointsAndTheOriginKeepMillimetersAtPlanetScale(){
            var local=StripLights(8);
            const double ox=PlanetRadius+0.123,oy=-2345.678,oz=4567.891;
            List<AsteriaLineLight> lights=ToBody(local,ox,oy,oz,Tilted);
            AsteriaLineLightSectorTable table=AsteriaLineLightSectors.Build(lights,ox,oy,oz,Tilted,20f,512);
            for(int i=0;i<local.Count;i++){
                Assert.AreEqual(0f,((Vector3)table.LocalA[i]-local[i].A).magnitude,1e-4f,"光源 "+i+" の局所の始点");
                Assert.AreEqual(0f,((Vector3)table.LocalB[i]-local[i].B).magnitude,1e-4f,"光源 "+i+" の局所の終点");
            }
            try{
                AsteriaLineLights.SetLights(lights,ox,oy,oz,Tilted);
                float previous=float.NaN;
                for(int step=0;step<=50;step++){
                    AsteriaLineLights.BeginCamera(true,ox-30.0+0.001*step,oy,oz);
                    float x=Shader.GetGlobalVector("_AsteriaStreetOriginRel").x;
                    if(step>0){Assert.AreEqual(-0.001f,x-previous,3e-6f,"歩 "+step+" の原点のカメラ相対の変化は 1 mm");}
                    previous=x;
                }
                Assert.AreEqual(29.95f,previous,1e-5f);
                Vector4 col2=Shader.GetGlobalVector("_AsteriaStreetCol2");
                Assert.AreEqual(0f,((Vector3)col2-Tilted*Vector3.forward).magnitude,1e-6f,"通りの s 軸");
            }finally{AsteriaLineLights.Clear();}
        }

        /// <summary>区画の番号: 一覧が覆う範囲の両端は区画を持ち、外は −1（どの光源も届かない）。</summary>
        [Test]
        public void SectorOfCoversTheEndsAndRejectsOutside(){
            AsteriaLineLightSectorTable table=AsteriaLineLightSectors.Build(ToBody(StripLights(1),0,0,0,Quaternion.identity),0,0,0,Quaternion.identity,20f,64);
            Assert.AreEqual(-60f,table.StartS,"誘導線・壁の線（s = 0〜60 m、届く距離 40 m）の届く範囲 −40.05 m を含む区画の始まり");
            Assert.AreEqual(120f,table.EndS,"届く範囲 100.05 m を含む区画の終わり");
            Assert.AreEqual(9,table.SectorCount);
            Assert.AreEqual(0,table.SectorOf(table.StartS));
            Assert.AreEqual(table.SectorCount-1,table.SectorOf(table.EndS-0.001f));
            Assert.AreEqual(-1,table.SectorOf(table.StartS-0.01f));
            Assert.AreEqual(-1,table.SectorOf(table.EndS));
            Assert.AreEqual(3,table.SectorOf(0f),"s = 0 は区画 [0, 20)");
            Assert.AreEqual(4,table.SectorOf(20f));
            Assert.AreEqual(64,table.Counts[4],"切れ端の中ほどの区画には 64 本すべてが届く（届く距離 30〜40 m が切れ端の長さ 60 m の大半を覆う）");
            AsteriaLineLightSectorTable empty=AsteriaLineLightSectors.Build(new List<AsteriaLineLight>(),0,0,0,Quaternion.identity,20f,64);
            Assert.AreEqual(0,empty.LightCount);
            Assert.AreEqual(-1,empty.SectorOf(0f));
        }

        /// <summary>
        /// Fail Closed の判定: 光源が無い・カメラの位置が取れない・fragment が StructuredBuffer を 2 つ読めない（WebGPU などの環境）ときは光を足さない。
        /// 区画の一覧は、光源と設定が変わらない限り作り直さない（毎フレーム・毎カメラで同じ一覧）。
        /// </summary>
        [Test]
        public void FailsClosedAndRebuildsOnlyWhenTheLightsOrSettingsChange(){
            Assert.AreEqual("no lights",AsteriaLineLights.FailClosedReason(false,true,8));
            Assert.AreEqual("camera position unavailable",AsteriaLineLights.FailClosedReason(true,false,8));
            StringAssert.Contains("structured buffers",AsteriaLineLights.FailClosedReason(true,true,0));
            StringAssert.Contains("structured buffers",AsteriaLineLights.FailClosedReason(true,true,1));
            Assert.IsNull(AsteriaLineLights.FailClosedReason(true,true,2));
            List<AsteriaLineLight> lights=ToBody(StripLights(2),0,0,0,Quaternion.identity);
            int limitWas=AsteriaLineLights.Limit;
            try{
                AsteriaLineLights.SetLights(lights,0,0,0,Quaternion.identity);
                AsteriaLineLights.BeginCamera(true,0,1.7,0);
                AsteriaLineLightSectorTable first=AsteriaLineLights.Table;
                for(int frame=0;frame<5;frame++){AsteriaLineLights.BeginCamera(true,0,1.7,0.1*frame);}
                Assert.AreSame(first,AsteriaLineLights.Table,"カメラが動いても一覧は作り直さない");
                Assert.AreEqual(128,AsteriaLineLights.Uploaded);
                AsteriaLineLights.Limit=64;
                AsteriaLineLights.BeginCamera(true,0,1.7,0);
                Assert.AreNotSame(first,AsteriaLineLights.Table,"使う光源の数を変えたら作り直す");
                Assert.AreEqual(64,AsteriaLineLights.Uploaded);
                AsteriaLineLights.Limit=0;
                AsteriaLineLights.BeginCamera(true,0,1.7,0);
                Assert.AreEqual(0,AsteriaLineLights.Uploaded,"光源 0 本は光を足さない");
                Assert.AreEqual(0f,Shader.GetGlobalVector("_AsteriaLineLightsParams").x);
            }finally{AsteriaLineLights.Limit=limitWas;AsteriaLineLights.Clear();}
        }

        /// <summary>
        /// 描画の HLSL（GPU）: 光源 512 本（切れ端 × 8）を惑星の大きさの座標の傾いた通りに置き、区画の一覧（まとめない）と全光源（検証の参照）で同じ画素を評価すると、
        /// 区画の境・端・光源の密な中ほどのどの画素でも値が一致する（区画の中は床の高さの光源が先なので和の順は全光源と違うが、丸めの差は相対 1e-6 以下）。C# の式（全光源）とも一致する。
        /// まとめた区画の一覧（元の光源の後ろの項目を指す）も GPU で評価し、同じ一覧を回す C# の式と一致する（Shader がまとめた項目を正しく読む）。
        /// </summary>
        [Test]
        public void ShaderSectorListsMatchAllLightsOnA512LightStreet(){
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null){Assert.Ignore("グラフィックス装置がない（-nographics）ので、GPU の試験は行わない。");}
            if(!SystemInfo.supportsComputeShaders){Assert.Ignore("コンピュートを使えない環境。");}
            var shader=AssetDatabase.LoadAssetAtPath<ComputeShader>(ContractPath);
            Assert.That(shader,Is.Not.Null,ContractPath+" を読めません。");
            var local=StripLights(8);
            const double ox=PlanetRadius,oy=1234.5,oz=-987.25;
            List<AsteriaLineLight> lights=ToBody(local,ox,oy,oz,Tilted);
            AsteriaLineLightSectorTable table=AsteriaLineLightSectors.Build(lights,ox,oy,oz,Tilted,20f,256);
            Assert.AreEqual(0,table.Dropped,"上限 256 では捨てない（区画の届きうる光源は最大 "+table.MaxCandidates+" 本）");
            // カメラは通りの局所 (0, 1.7, 180)。画素・法線・視線は天体座標の軸のカメラ相対
            AsteriaStreetFrame.RotateDouble(Tilted,0.0,1.7,180.0,out double cx,out double cy,out double cz);
            var cameraLocal=new Vector3(0f,1.7f,180f);
            var originRel=new Vector3((float)(ox-(ox+cx)),(float)(oy-(oy+cy)),(float)(oz-(oz+cz)));
            List<(Vector3 Position,Vector3 Normal,Vector3 View,float Roughness)> localPixels=Pixels(table);
            var pixels=new List<(Vector3 position,Vector3 normal,Vector3 view,float roughness)>();
            foreach(var px in localPixels){pixels.Add((Tilted*(px.Position-cameraLocal),Tilted*px.Normal,Tilted*px.View,px.Roughness));}
            Vector4[] sectors=AsteriaLineLightsTests.EvaluateTable(shader,pixels,table,originRel,Tilted,false);
            Vector4[] all=AsteriaLineLightsTests.EvaluateTable(shader,pixels,table,originRel,Tilted,true);
            int lit=0;float worstReference=0f;
            for(int i=0;i<pixels.Count;i++){
                string label="画素 "+localPixels[i].Position+" n="+localPixels[i].Normal;
                for(int c=0;c<2;c++){
                    Vector4 s=sectors[i*2+c],a=all[i*2+c];
                    Assert.AreEqual(a.x,s.x,1e-6f*Mathf.Max(1f,a.x),(c==0?"拡散":"鏡面")+"（区画の一覧と全光源） "+label);
                    Assert.AreEqual(a.z,s.z,1e-6f*Mathf.Max(1f,a.z),(c==0?"拡散":"鏡面")+"の青（区画の一覧と全光源） "+label);
                }
                Vector3 reference=Sum(table,null,localPixels[i].Position,localPixels[i].Normal,localPixels[i].View,localPixels[i].Roughness);
                float gpu=sectors[i*2].x+sectors[i*2+1].x;
                Assert.AreEqual(reference.x,gpu,2e-3f*Mathf.Max(1f,reference.x),"GPU と C# の式（全光源） "+label);
                worstReference=Mathf.Max(worstReference,Mathf.Abs(reference.x-gpu)/Mathf.Max(1f,reference.x));
                if(reference.x>1e-3f){lit++;}
            }
            Assert.Greater(lit,pixels.Count/2,"比べた画素の半分以上に光がある");
            // まとめた区画の一覧（自動の上限）
            AsteriaLineLightSectorTable merged=AsteriaLineLightSectors.Build(lights,ox,oy,oz,Tilted,20f,AsteriaLineLightSectors.AutoCapacity,true);
            Assert.Greater(merged.MergedCount,0);
            Vector4[] mergedGpu=AsteriaLineLightsTests.EvaluateTable(shader,pixels,merged,originRel,Tilted,false);
            float worstMerged=0f;
            for(int i=0;i<pixels.Count;i++){
                int sector=merged.SectorOf(localPixels[i].Position.z);
                Vector3 expected=sector<0?Vector3.zero:Sum(merged,merged.Sector(sector),localPixels[i].Position,localPixels[i].Normal,localPixels[i].View,localPixels[i].Roughness);
                float gpu=mergedGpu[i*2].x+mergedGpu[i*2+1].x;
                Assert.AreEqual(expected.x,gpu,2e-3f*Mathf.Max(1f,expected.x),"まとめた一覧: GPU と C# の式 画素 "+localPixels[i].Position);
                worstMerged=Mathf.Max(worstMerged,Mathf.Abs(expected.x-gpu)/Mathf.Max(1f,expected.x));
            }
            Debug.Log(FormattableString.Invariant($"[AsteriaLineLightSectorsTests] pixels={pixels.Count} lit={lit} sectors={table.SectorCount} maxCandidates={table.MaxCandidates} mean={table.MeanCount:0.#} worst GPU-vs-C# relative={worstReference:0.######} merged maxCandidates={merged.MaxCandidates} worst={worstMerged:0.######}"));
        }

        /// <summary>
        /// 上限の自動（AutoCapacity）: 上限は区画に届く項目の数の最大になり、捨てる光源は 0。区画の一覧は十分に大きい固定の上限（512）と同じ。
        /// まとめたときも、上限はまとめた後の最大で、捨てる光源は 0。
        /// </summary>
        [Test]
        public void AutoCapacityKeepsEveryReachingLightWithoutDropping(){
            List<AsteriaLineLight> lights=ToBody(StripLights(8),0,0,0,Quaternion.identity);
            AsteriaLineLightSectorTable auto=AsteriaLineLightSectors.Build(lights,0,0,0,Quaternion.identity,20f,AsteriaLineLightSectors.AutoCapacity);
            AsteriaLineLightSectorTable big=AsteriaLineLightSectors.Build(lights,0,0,0,Quaternion.identity,20f,512);
            Assert.AreEqual(big.MaxCandidates,auto.Capacity,"自動の上限 = 区画に届く光源の最大");
            Assert.Greater(auto.Capacity,64,"512 本の通りでは既定だった 64 を超える区画がある（固定の 64 なら捨てていた）");
            Assert.AreEqual(0,auto.Dropped);
            Assert.AreEqual(0,auto.OverfullSectors);
            for(int j=0;j<auto.SectorCount;j++){CollectionAssert.AreEqual(big.Sector(j),auto.Sector(j),"区画 "+j);}
            AsteriaLineLightSectorTable mergedAuto=AsteriaLineLightSectors.Build(lights,0,0,0,Quaternion.identity,20f,AsteriaLineLightSectors.AutoCapacity,true);
            Assert.AreEqual(mergedAuto.MaxCandidates,mergedAuto.Capacity);
            Assert.AreEqual(0,mergedAuto.Dropped);
            Assert.Throws<ArgumentOutOfRangeException>(()=>AsteriaLineLightSectors.Build(lights,0,0,0,Quaternion.identity,20f,-1));
        }

        /// <summary>
        /// まとめ: 同じ直線上で続く同じ光源の線分（誘導線・壁の線の 7.5 m × 8 × 繰り返し）は、区画ごとにその区画へ届く連続した部分を 1 本の項目にする。
        /// 区画の一覧の光源の集合（元の光源 + まとめた項目が覆う元の光源）は、まとめない一覧と同じで、欠けも重複もない。まとめた項目の端点は最初の始点と最後の終点。
        /// 間の空いた破線・色や半径の違う線はまとめない。区画の本数は大きく減る。
        /// まとめた一覧の光（C# の式）は、まとめない全光源の光に近い（違いは範囲の窓を 1 回で掛けること・届く距離の打ち切りだけ）。
        /// </summary>
        [Test]
        public void MergingJoinsCollinearRunsPerSectorWithoutLosingAnyLight(){
            var local=StripLights(8);
            List<AsteriaLineLight> lights=ToBody(local,0,0,0,Quaternion.identity);
            AsteriaLineLightSectorTable plain=AsteriaLineLightSectors.Build(lights,0,0,0,Quaternion.identity,20f,AsteriaLineLightSectors.AutoCapacity);
            AsteriaLineLightSectorTable merged=AsteriaLineLightSectors.Build(lights,0,0,0,Quaternion.identity,20f,AsteriaLineLightSectors.AutoCapacity,true);
            Assert.AreEqual(plain.LightCount,merged.LightCount,"元の光源の数は変わらない");
            Assert.AreEqual(plain.SectorCount,merged.SectorCount);
            Assert.Greater(merged.MergedCount,0);
            for(int m=0;m<merged.MergedCount;m++){
                int entry=merged.LightCount+m;
                int[] pieces=merged.MergedPieces[m];
                Assert.GreaterOrEqual(pieces.Length,2);
                Assert.AreEqual((Vector3)merged.LocalA[pieces[0]],(Vector3)merged.LocalA[entry],"まとめた項目の始点 = 最初の始点");
                Assert.AreEqual((Vector3)merged.LocalB[pieces[pieces.Length-1]],(Vector3)merged.LocalB[entry],"まとめた項目の終点 = 最後の終点");
                for(int k=0;k<pieces.Length;k++){
                    Assert.AreEqual(merged.Radiance[pieces[0]],merged.Radiance[pieces[k]],"同じ放射輝度だけ");
                    Assert.AreEqual(merged.LocalB[pieces[0]].w,merged.LocalB[pieces[k]].w,"同じ半径だけ");
                    if(k>0){Assert.AreEqual(0f,((Vector3)merged.LocalB[pieces[k-1]]-(Vector3)merged.LocalA[pieces[k]]).magnitude,1e-3f,"続く線分だけ");}
                    Assert.Greater(((Vector3)merged.LocalB[pieces[k]]-(Vector3)merged.LocalA[pieces[k]]).magnitude,5f,"破線（2 m）はまとめない");
                }
            }
            int plainMax=0;
            for(int j=0;j<merged.SectorCount;j++){
                var expected=new HashSet<int>(plain.Sector(j));
                var covered=new List<int>();
                foreach(int i in merged.Sector(j)){
                    if(i<merged.LightCount){covered.Add(i);}
                    else{covered.AddRange(merged.MergedPieces[i-merged.LightCount]);}
                }
                Assert.AreEqual(expected.Count,covered.Count,"区画 "+j+" の元の光源の数（重複なし）");
                CollectionAssert.AreEquivalent(expected,covered,"区画 "+j+" はまとめない一覧と同じ光源を覆う");
                AssertFloorFirstAndAscending(merged,j);
                plainMax=Math.Max(plainMax,plain.Counts[j]);
            }
            Assert.Less(merged.MaxCandidates*3,plainMax,"区画の本数が 1/3 未満に減る（誘導線・壁の線が各 1 本になり、破線が残る）");
            // 光: まとめた一覧と全光源（まとめない）の差
            // 範囲の窓を線分ごとでなく 1 回で掛けるので、遠い部分の減衰が弱まり、まとめた光は少し明るい（窓の無い物理の積分に近づく向き）。
            // 許す差: 画素ごとに 5% 以内、平均 2% 以内（この並びの実測は最大 2.8%・平均 0.84%。画での判断は計画書「線光源の届く距離と区画のまとめ」）
            float worst=0f,sumRelative=0f;int lit=0;
            foreach(var px in Pixels(plain)){
                Vector3 all=Sum(plain,null,px.Position,px.Normal,px.View,px.Roughness);
                int sector=merged.SectorOf(px.Position.z);
                Vector3 m=sector<0?Vector3.zero:Sum(merged,merged.Sector(sector),px.Position,px.Normal,px.View,px.Roughness);
                if(all.x<1e-2f){continue;}
                lit++;
                float relative=Mathf.Abs(m.x-all.x)/all.x;
                worst=Mathf.Max(worst,relative);sumRelative+=relative;
                Assert.AreEqual(all.x,m.x,0.05f*all.x,"まとめた光は全光源の 5% 以内 "+px.Position+" n="+px.Normal);
            }
            Assert.Greater(lit,100);
            Assert.Less(sumRelative/lit,0.02f,"まとめた光と全光源の差の平均は 2% 以内");
            // 区画の境: 両側の区画はまとめた線分の長さが違うが、拡散は届く距離の球の中だけを積分するので、境の ±1 mm で光が跳ばない（床の継ぎ目の線にならない）
            float worstJump=0f;
            for(int j=1;j<merged.SectorCount;j++){
                float boundary=merged.StartS+j*merged.SectorLength;
                if(boundary<0f||boundary>480f){continue;}
                var camera=new Vector3(0f,1.7f,boundary-15f);
                foreach(var (x,y,n,rough) in new[]{(-8.05f,0f,Vector3.up,0.05f),(-3f,0f,Vector3.up,0.3f),(5f,0f,Vector3.up,0.3f),(-12f,1f,Vector3.right,0.55f),(12f,3.3f,Vector3.left,0.2f)}){
                    var before=new Vector3(x,y,boundary-0.001f);var after=new Vector3(x,y,boundary+0.001f);
                    Vector3 b0=Sum(merged,merged.Sector(merged.SectorOf(before.z)),before,n,(camera-before).normalized,rough);
                    Vector3 b1=Sum(merged,merged.Sector(merged.SectorOf(after.z)),after,n,(camera-after).normalized,rough);
                    Assert.AreNotEqual(merged.SectorOf(before.z),merged.SectorOf(after.z));
                    // 2 mm の間の光の変化そのもの（線の端の近くでは物理的に変わる）は、まとめない全光源の変化と比べる。まとめで増えた跳びだけを見る
                    Vector3 p0=Sum(plain,null,before,n,(camera-before).normalized,rough);
                    Vector3 p1=Sum(plain,null,after,n,(camera-after).normalized,rough);
                    float jump=Mathf.Abs((b1.x-b0.x)-(p1.x-p0.x))/Mathf.Max(p0.x,1e-3f);
                    worstJump=Mathf.Max(worstJump,jump);
                    Assert.Less(jump,2e-3f,"区画の境 s = "+boundary+" の ±1 mm（"+x+", "+y+"）で、まとめた光が全光源の変化より跳ばない");
                }
            }
            Debug.Log(FormattableString.Invariant($"[AsteriaLineLightSectorsTests] merge: plainMax={plainMax} mergedMax={merged.MaxCandidates} merged={merged.MergedCount} lit={lit} worst relative={worst:0.#####} mean relative={sumRelative/lit:0.#####} worst boundary jump={worstJump:0.######}"));
        }

        /// <summary>
        /// まとめの対照: 端点を共有して同じ直線上に続いても、放射輝度・半径・届く距離・種類のどれかが違えばまとめない。1 mm を超えて離れた線分・折れた線分もまとめない。
        /// </summary>
        [Test]
        public void MergingRequiresTheSameLightOnOneStraightLine(){
            var orange=new Vector3(12f,5f,1f);
            var cases=new List<(string Label,AsteriaLineLight Second)>{
                ("同じ",new AsteriaLineLight(-8,0.08,7.5,-8,0.08,15,0.06f,40f,orange,AsteriaLineLightKind.FloorGuide)),
                ("色",new AsteriaLineLight(-8,0.08,7.5,-8,0.08,15,0.06f,40f,orange*0.5f,AsteriaLineLightKind.FloorGuide)),
                ("半径",new AsteriaLineLight(-8,0.08,7.5,-8,0.08,15,0.05f,40f,orange,AsteriaLineLightKind.FloorGuide)),
                ("届く距離",new AsteriaLineLight(-8,0.08,7.5,-8,0.08,15,0.06f,20f,orange,AsteriaLineLightKind.FloorGuide)),
                ("種類",new AsteriaLineLight(-8,0.08,7.5,-8,0.08,15,0.06f,40f,orange,AsteriaLineLightKind.FloorEdge)),
                ("2 mm の隙間",new AsteriaLineLight(-8,0.08,7.502,-8,0.08,15,0.06f,40f,orange,AsteriaLineLightKind.FloorGuide)),
                ("折れ",new AsteriaLineLight(-8,0.08,7.5,-7,0.08,15,0.06f,40f,orange,AsteriaLineLightKind.FloorGuide)),
            };
            foreach(var c in cases){
                var lights=new List<AsteriaLineLight>{new AsteriaLineLight(-8,0.08,0,-8,0.08,7.5,0.06f,40f,orange,AsteriaLineLightKind.FloorGuide),c.Second};
                AsteriaLineLightSectorTable table=AsteriaLineLightSectors.Build(lights,0,0,0,Quaternion.identity,20f,AsteriaLineLightSectors.AutoCapacity,true);
                Assert.AreEqual(c.Label=="同じ"?1:0,table.MergedCount,c.Label);
            }
        }

        /// <summary>
        /// Fail Closed（区画の一覧を作れない）: 光源の s の範囲が区画の数の上限（4,096）を超える置き方では、区画の一覧を作れない。
        /// そのとき例外を毎カメラ投げず（null の一覧を参照しない）、光を足さず（count 0）、理由を FailReason に残す。警告は作り直したとき 1 回だけ。
        /// 光源を置き直せば元へ戻る。
        /// </summary>
        [Test]
        public void SectorTableBuildFailureFailsClosedOnEveryCamera(){
            var farApart=new List<AsteriaLineLight>{
                new AsteriaLineLight(0,0.1,0,0,0.1,7.5,0.06f,40f,Vector3.one),
                new AsteriaLineLight(0,0.1,100000,0,0.1,100007.5,0.06f,40f,Vector3.one),
            };
            Assert.Throws<InvalidOperationException>(()=>AsteriaLineLightSectors.Build(farApart,0,0,0,Quaternion.identity,20f,AsteriaLineLightSectors.AutoCapacity),"区画の数が上限を超える置き方");
            try{
                AsteriaLineLights.SetLights(farApart,0,0,0,Quaternion.identity);
                UnityEngine.TestTools.LogAssert.Expect(LogType.Warning,new System.Text.RegularExpressions.Regex("区画の一覧を作れない"));
                for(int frame=0;frame<3;frame++){
                    Assert.DoesNotThrow(()=>AsteriaLineLights.BeginCamera(true,0,1.7,0),"カメラ "+frame);
                    Assert.AreEqual(0,AsteriaLineLights.Uploaded,"光を足さない（カメラ "+frame+"）");
                    Assert.AreEqual(0f,Shader.GetGlobalVector("_AsteriaLineLightsParams").x);
                    StringAssert.Contains("sector table build failed",AsteriaLineLights.FailReason);
                    Assert.IsNull(AsteriaLineLights.Table);
                }
                StringAssert.Contains("sector table build failed",AsteriaLineLights.Describe());
                AsteriaLineLights.SetLights(ToBody(StripLights(1),0,0,0,Quaternion.identity),0,0,0,Quaternion.identity);
                AsteriaLineLights.BeginCamera(true,0,1.7,0);
                Assert.IsNull(AsteriaLineLights.FailReason,"置き直せば光を足す");
                Assert.AreEqual(64,AsteriaLineLights.Uploaded);
            }finally{AsteriaLineLights.Clear();}
        }
    }

    /// <summary>
    /// 試験の間だけ AsteriaLineLights の静的な設定（使う光源の数・区画の長さ・上限・まとめ・全光源の参照・診断）を既定にし、終わったら元の値へ戻す。
    /// Play 中の計測（street:lights・sector:*・merge:*）が変えた値に試験が左右されず、試験が Editor の状態を変えたまま残さないため。
    /// </summary>
    internal sealed class LineLightSettingsScope:IDisposable{
        private readonly int limit,capacity,debugMode,probeIndex;
        private readonly float sectorLength;
        private readonly bool merge,referenceAll;

        public LineLightSettingsScope(){
            this.limit=AsteriaLineLights.Limit;this.capacity=AsteriaLineLights.SectorCapacity;this.sectorLength=AsteriaLineLights.SectorLength;
            this.merge=AsteriaLineLights.MergeCollinear;this.referenceAll=AsteriaLineLights.ReferenceAllLights;
            this.debugMode=AsteriaLineLights.DebugMode;this.probeIndex=AsteriaLineLights.ProbeIndex;
            AsteriaLineLights.ResetSettings();
        }

        public void Dispose(){
            AsteriaLineLights.Limit=this.limit;AsteriaLineLights.SectorCapacity=this.capacity;AsteriaLineLights.SectorLength=this.sectorLength;
            AsteriaLineLights.MergeCollinear=this.merge;AsteriaLineLights.ReferenceAllLights=this.referenceAll;
            AsteriaLineLights.DebugMode=this.debugMode;AsteriaLineLights.ProbeIndex=this.probeIndex;
        }
    }
}
