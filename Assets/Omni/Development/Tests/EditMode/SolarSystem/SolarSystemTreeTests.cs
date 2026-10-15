using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Tests{
    /// <summary>
    /// 左の天体ツリー（<see cref="SolarSystemTree"/>）の検査: 詳しく描く天体が一度ずつ現れること、衛星の親の対応、
    /// 点で描く小天体が小天体の表にあること、ツリーの文言 ID が日英とも表にあること。見た目と操作は Tools/Invoke-SolarSystemEditorInput.ps1 で確かめます。
    /// </summary>
    public sealed class SolarSystemTreeTests{
        private const string TablePath="Assets/Omni/Demos/SolarSystem/Data/MinorBodies.bytes";

        private static IEnumerable<SolarBody> Planets()=>SolarSystemTree.Inner.Concat(SolarSystemTree.Outer).Concat(SolarSystemTree.Dwarfs);

        [Test]
        public void EveryDrawnBodyAppearsExactlyOnceInTheTree(){
            var shown=new List<SolarBody>{SolarBody.Sun};
            shown.AddRange(Planets());
            foreach(SolarBody planet in Planets()){shown.AddRange(SolarBodies.SatellitesOf(planet));}
            Assert.That(shown.Distinct().Count(),Is.EqualTo(shown.Count),"重複して現れない");
            CollectionAssert.AreEquivalent(SolarBodies.All,shown);
        }

        [Test]
        public void SatellitesHangUnderTheirParentPlanet(){
            foreach(SolarBody planet in Planets()){
                foreach(SolarBody satellite in SolarBodies.SatellitesOf(planet)){
                    Assert.That(SolarBodies.Parent(satellite),Is.EqualTo(planet),satellite.ToString());
                }
            }
        }

        [Test]
        public void PointBodiesAreInTheMinorBodyTableUnderTheirParent(){
            SolarMinorBodyTable table=SolarMinorBodyTable.Read(File.ReadAllBytes(TablePath));
            foreach((SolarBody planet,string name) in SolarSystemTree.PointMoons){
                Assert.That(HasRow(table,name,(int)planet),Is.True,name+" は "+planet+" の衛星として表にある");
            }
            foreach(string name in SolarSystemTree.DwarfPoints){
                Assert.That(HasRow(table,name,-1),Is.True,name+" は太陽を回る天体として表にある");
            }
        }

        private static bool HasRow(SolarMinorBodyTable table,string name,int parent){
            for(int i=0;i<table.Count;i++){
                SolarMinorBodyTable.Row row=table[i];
                if(row.Name==name&&row.Parent==parent){return true;}
            }
            return false;
        }

        [Test]
        public void EveryTreeLabelHasBothLanguages(){
            var ids=new List<string>{"tree.title","tree.inner","tree.outer","tree.dwarf","tree.noMoons","tree.moonCount","tree.pointOnly"};
            foreach((SolarBody _,string name) in SolarSystemTree.PointMoons){ids.Add("minor."+name);}
            foreach(string name in SolarSystemTree.DwarfPoints){ids.Add("minor."+name);}
            foreach(SolarBody body in SolarBodies.All){
                string note=SolarSystemTree.NoteId(body);
                if(note!=null){ids.Add(note);}
            }
            foreach(string id in ids){
                Assert.That(SolarSystemStrings.Contains(id),Is.True,"文言表にない ID: "+id);
                Assert.That(SolarSystemStrings.English(id),Is.Not.Empty,id);
                Assert.That(SolarSystemStrings.Japanese(id),Is.Not.Empty,id);
            }
        }
    }
}
