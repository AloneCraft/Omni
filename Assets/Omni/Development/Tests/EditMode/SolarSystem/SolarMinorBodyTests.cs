using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// 小天体の層の表（Data/MinorBodies.bytes、Tools/GenerateSolarSystemMinorBodies.py）。中身の範囲と、
    /// 基準面の種類ごとの代表（太陽中心のケレス、冥王星の赤道面のカロン、黄道面のネレイド）を JPL Horizons の固定値と比べます。
    /// 正解値は 2026-01-01 00:00 TDB の Horizons の J2000 黄道ベクトル（メートル）を Tools/CheckSolarSystemMinorBodies.py で取ったもの。
    /// 閾値は初回実測（2026-10-08: ケレス 1.2 万 km、カロン 22 km、ネレイド 3.5%）の約 2〜4 倍です。座標系や単位の取り違えは桁で外れます。
    /// </summary>
    public sealed class SolarMinorBodyTests{
        private const string TablePath="Assets/Omni/Demos/SolarSystem/Data/MinorBodies.bytes";
        private const double ReferenceJulianDay=2461041.5;

        private static SolarMinorBodyTable Load()=>SolarMinorBodyTable.Read(File.ReadAllBytes(TablePath));
        private static double Seconds=>(ReferenceJulianDay-SolarTime.J2000JulianDay)*SolarTime.SecondsPerDay;

        [Test]
        public void TableHoldsEveryKindWithFiniteEllipticOrbits(){
            SolarMinorBodyTable table=Load();
            Assert.That(table.Count,Is.InRange(40000,60000));
            var kinds=Enumerable.Range(0,table.Count).Select(i=>table[i].Kind).ToArray();
            Assert.That(kinds.Count(k=>k==SolarMinorBodyKind.Moon),Is.GreaterThanOrEqualTo(400),"全衛星（詳しく描く 20 個を除く）");
            Assert.That(kinds.Count(k=>k==SolarMinorBodyKind.DwarfPlanet),Is.EqualTo(5),"ケレス・冥王星・エリス・ハウメア・マケマケ");
            Assert.That(kinds.Count(k=>k==SolarMinorBodyKind.TransNeptunian),Is.GreaterThan(5000));
            Assert.That(kinds.Count(k=>k==SolarMinorBodyKind.MainBelt),Is.GreaterThan(25000));
            Assert.That(kinds.Count(k=>k==SolarMinorBodyKind.Trojan),Is.GreaterThan(5000));
            for(int i=0;i<table.Count;i++){
                SolarMinorBodyTable.Row row=table[i];
                Assert.That(row.SemiMajorAxis>0&&row.Eccentricity>=0&&row.Eccentricity<1,"{0}: a={1} e={2}",row.Name,row.SemiMajorAxis,row.Eccentricity);
                Assert.That(row.Radius>0&&!double.IsNaN(row.MeanAnomalyAtJ2000)&&!double.IsNaN(row.MeanMotion),row.Name);
                if(row.IsMoon){
                    bool planet=row.Parent>=(int)SolarBody.Earth&&row.Parent<=(int)SolarBody.Neptune;
                    bool minor=row.Parent>=SolarMinorBodyTable.MinorParentBase&&row.Parent-SolarMinorBodyTable.MinorParentBase<table.Count;
                    Assert.That(planet||minor,"{0} の親 {1}",row.Name,row.Parent);
                }else{
                    Assert.That(row.Parent,Is.EqualTo(-1),"{0} は太陽中心",row.Name);
                }
            }
        }

        [Test]
        public void PositionsMatchHorizonsForEachReferenceFrame(){
            SolarMinorBodyTable table=Load();
            Check(table,"Ceres",false,new Double3(381172803952,192678035325,-64122243316),100000e3,"太陽中心・黄道");
            Check(table,"Charon",true,new Double3(10162773,608363,-16742494),100e3,"冥王星の赤道面");
            Check(table,"Nereid",true,new Double3(-2083548108,22470263,-118178897),0.1,"海王星中心・黄道（距離の比）");
        }

        [Test]
        public void ZeroRowBinaryTableIsAccepted(){
            Assert.That(SolarMinorBodyTable.Read(BinaryHeader(0,true)).Count,Is.Zero);
        }

        [Test]
        public void TruncatedLargeDeclarationDoesNotAllocateTheDeclaredTable(){
            // 破損入力は最初に拒否し、行数上限内でも宣言だけで数十MBを確保しない。
            Assert.Throws<EndOfStreamException>(()=>SolarMinorBodyTable.Read(BinaryHeader(1,false)));
            byte[] input=BinaryHeader(1000000,false);
            long before=GC.GetAllocatedBytesForCurrentThread();
            Assert.Throws<EndOfStreamException>(()=>SolarMinorBodyTable.Read(input));
            long allocated=GC.GetAllocatedBytesForCurrentThread()-before;
            Assert.That(allocated,Is.LessThan(1024L*1024),"A truncated SMB1 header must fail before allocating the declared rows.");
        }

        private static byte[] BinaryHeader(int count,bool withNameLength){
            using var stream=new MemoryStream();
            using(var writer=new BinaryWriter(stream,System.Text.Encoding.UTF8,true)){
                writer.Write(new byte[]{(byte)'S',(byte)'M',(byte)'B',(byte)'1'});writer.Write(1);writer.Write(count);
                if(withNameLength){writer.Write(0);}
            }
            return stream.ToArray();
        }

        private static void Check(SolarMinorBodyTable table,string name,bool moon,Double3 reference,double limit,string frame){
            int index=Enumerable.Range(0,table.Count).First(i=>table[i].Name==name&&table[i].IsMoon==moon);
            Double3 position=SolarMinorBodyTable.Position(table[index],Seconds);
            double error=(position-reference).Length;
            double allowed=limit<1?limit*reference.Length:limit;
            Assert.That(error,Is.LessThan(allowed),"{0}（{1}）の誤差 {2:0} km",name,frame,error/1000);
        }
    }
}
