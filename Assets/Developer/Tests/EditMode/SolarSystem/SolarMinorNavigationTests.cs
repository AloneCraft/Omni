using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using L=Omni.Logical;

namespace Omni.SolarSystem.Tests{
    /// <summary>SMB1 の位置同一性と小天体移動の CPU 契約。UI event/実入力/描画の成功はこの fixture から主張しない。</summary>
    public sealed class SolarMinorNavigationTests{
        private SolarExplorationCatalog catalog;
        private byte[] sourceBytes;
        [OneTimeSetUp] public void Load(){
#if SOLAR_MINOR_CPU_TEST
            string root=Environment.GetEnvironmentVariable("SOLAR_MINOR_SOURCE_ROOT");
            string data=Path.Combine(root,"Assets/Omni/Demos/SolarSystem/Data/MinorBodies.bytes");
#else
            string data=Path.Combine(UnityEngine.Application.dataPath,"Omni/Demos/SolarSystem/Data/MinorBodies.bytes");
#endif
            this.sourceBytes=File.ReadAllBytes(data);this.catalog=SolarExplorationCatalog.Create(this.sourceBytes);
        }
        private ExplorationTarget Target(string name)=>this.catalog.All.First(t=>t.LegacyBody<0&&t.Name.IndexOf(name,StringComparison.OrdinalIgnoreCase)>=0);
        private static L.Vector3 Parent(SolarBody body)=>SolarSystemMath.Vector(1e16+(int)body*1e12,2e16,-3e16);

        [Test] public void AllMinorPositionsResolveAtFourEpochsWithUnchangedIds(){
            Assert.That(this.catalog.Count,Is.EqualTo(47381));int evaluated=0;var failures=new List<string>();
            foreach(double tt in new[]{-2840184000d,0d,846763200d,1577880000d}){
                foreach(var target in this.catalog.All.Where(t=>t.LegacyBody<0)){
                    if(!SolarMinorPositionResolver.TryPosition(this.catalog,target,tt,Parent,out var position)){
                        string reason="unresolved";
                        try{SolarMinorBodyTable.Position(this.catalog.MinorTable[target.MinorRow],tt);}catch(ArithmeticException e){reason=e.Message;}
                        failures.Add(target.Id.Value+" row="+target.MinorRow+" tt="+tt+" "+reason);evaluated++;continue;
                    }
                    Assert.That(SolarSystemMath.Read(position).IsFinite,Is.True);
                    Assert.That(this.catalog.MinorId(target.MinorRow),Is.EqualTo(target.Id));evaluated++;
                }
            }
            Assert.That(evaluated,Is.EqualTo((47381-32)*4));
            foreach(string failure in failures){Console.WriteLine("UNRESOLVED "+failure);}
            Assert.That(failures.Count,Is.Zero,"All catalog rows need resolvable ephemerides; see unresolved rows in run log");
        }
        [Test] public void HighEccentricityCatalogRowsResolveAcrossEveryValidYear(){
            var high=this.catalog.All.Where(t=>t.LegacyBody<0&&this.catalog.MinorTable[t.MinorRow].Eccentricity>=.9).ToArray();
            int evaluated=0;var failures=new List<string>();
            for(int year=1900;year<=2050;year++){
                double tt=SolarTime.UtcToTtSeconds(new DateTime(year,7,1,12,0,0,DateTimeKind.Utc));
                foreach(var target in high){
                    if(!SolarMinorPositionResolver.TryPosition(this.catalog,target,tt,Parent,out _)){failures.Add(target.Id.Value+" row="+target.MinorRow+" year="+year+" tt="+tt);}
                    evaluated++;
                }
            }
            foreach(string failure in failures){Console.WriteLine("UNRESOLVED_VALID_RANGE "+failure);}
            Assert.That(high.Length,Is.EqualTo(173));Assert.That(evaluated,Is.EqualTo(26123));
            Assert.That(failures.Count,Is.Zero,"Valid years must not silently drop high-e targets");
        }
        [Test] public void SatelliteUsesDetailedParentAndPreservesSubDoubleRawFraction(){
            var moon=this.catalog.All.First(t=>t.LegacyBody<0&&this.catalog.MinorTable[t.MinorRow].IsMoon&&this.catalog.MinorTable[t.MinorRow].Parent>=0&&this.catalog.MinorTable[t.MinorRow].Parent<SolarMinorBodyTable.MinorParentBase);
            var row=this.catalog.MinorTable[moon.MinorRow];var fraction=SolarSystemMath.Vector(.125,.25,.375);
            L.Vector3 parent=SolarSystemMath.Add(Parent((SolarBody)row.Parent),fraction);
            Assert.That(SolarMinorPositionResolver.TryPosition(this.catalog,moon,0,_=>parent,out var actual),Is.True);
            var expected=SolarSystemMath.Add(parent,SolarSystemMath.Vector(SolarMinorBodyTable.Position(row,0).SwapYZ));
            Assert.That(actual,Is.EqualTo(expected));
            var lost=SolarSystemMath.Vector(SolarSystemMath.Read(parent)+SolarMinorBodyTable.Position(row,0).SwapYZ);
            Assert.That(actual.Equals(lost),Is.False,"Must distinguish raw parent precision from absolute double addition");
        }
        [Test] public void PlutoSatelliteUsesCanonicalDetailedPlutoCenter(){
            var target=this.catalog.All.First(t=>t.LegacyBody<0&&this.catalog.MinorTable[t.MinorRow].Parent>=SolarMinorBodyTable.MinorParentBase);
            var row=this.catalog.MinorTable[target.MinorRow];var parent=this.catalog.Get(this.catalog.MinorId(row.Parent-SolarMinorBodyTable.MinorParentBase));
            Assert.That(parent.LegacyBody,Is.EqualTo((int)SolarBody.Pluto));
            Assert.That(SolarMinorPositionResolver.TryPosition(this.catalog,target,12345,Parent,out var actual),Is.True);
            Assert.That(actual,Is.EqualTo(SolarSystemMath.Add(Parent(SolarBody.Pluto),SolarSystemMath.Vector(SolarMinorBodyTable.Position(row,12345).SwapYZ))));
        }
        [Test] public void UnknownAndMismatchedRowsOrEpochNeverProduceSuccessfulPositions(){
            var sedna=this.Target("Sedna");
            var forged=new ExplorationTarget(new ExplorationTargetId("smb1:body:UNKNOWN"),sedna.Parent,sedna.Name,"",sedna.Kind,sedna.RadiusMeters,false,sedna.SurfaceEvidence,"test",-1,sedna.MinorRow);
            Assert.That(SolarMinorPositionResolver.TryPosition(this.catalog,forged,0,Parent,out _),Is.False);
            Assert.That(SolarMinorPositionResolver.TryPosition(this.catalog,sedna,double.NaN,Parent,out _),Is.False);
            Assert.That(SolarMinorPositionResolver.TryPosition(this.catalog,sedna,double.PositiveInfinity,Parent,out _),Is.False);
            Assert.That(SolarMinorPositionResolver.TryPosition(null,sedna,0,Parent,out _),Is.False);
            foreach(SolarBody body in SolarBodies.All){Assert.That(SolarMinorPositionResolver.TryPosition(this.catalog,this.catalog.Get(SolarExplorationCatalog.IdOf(body)),0,Parent,out _),Is.False);}
        }
        [Test] public void FrameAndApproachBeginWithoutTeleportAndReachRequestedRadius(){
            var target=this.Target("Sedna");var center=Parent(SolarBody.Sun);
            foreach(var action in new[]{ExplorationAction.Frame,ExplorationAction.Approach}){
                var nav=new SolarMinorNavigation();var start=SolarSystemMath.Add(center,SolarSystemMath.Vector(2e9,4e8,-8e8));
                Assert.That(nav.Begin(target,action,start,center),Is.True);Assert.That(nav.Position,Is.EqualTo(start));
                nav.Update(center,0);Assert.That(nav.Position,Is.EqualTo(start));
                double duration=action==ExplorationAction.Frame?2.5:8;
                nav.Update(center,duration-.001);Assert.That(nav.Moving,Is.True);
                nav.Update(center,.001);Assert.That(nav.Moving,Is.False);Assert.That(nav.Active,Is.True);
                double expected=action==ExplorationAction.Frame?Math.Max(target.RadiusMeters*4,SolarMinorNavigation.MinimumDistance(target.RadiusMeters)):SolarMinorNavigation.MinimumDistance(target.RadiusMeters);
                Assert.That(nav.Offset.Length,Is.EqualTo(expected).Within(expected*1e-12));
                Assert.That(nav.TargetId,Is.EqualTo(target.Id));Assert.That(nav.Row,Is.EqualTo(target.MinorRow));
            }
        }
        [Test] public void FollowTracksMovingCenterAndOrbitPreservesDistanceWithoutIdleDrift(){
            var target=this.Target("Sedna");var center=Parent(SolarBody.Sun);var nav=new SolarMinorNavigation();
            nav.Begin(target,ExplorationAction.Frame,SolarSystemMath.Add(center,SolarSystemMath.Vector(2e9,4e8,-8e8)),center);nav.Update(center,2.5);
            double distance=nav.Offset.Length;var old=nav.Position;
            var translation=SolarSystemMath.Vector(.125,-.25,.375);center=SolarSystemMath.Add(center,translation);nav.Update(center,.02);
            Assert.That(nav.Position,Is.EqualTo(SolarSystemMath.Add(old,translation)));
            var fixedPosition=nav.Position;for(int i=0;i<1000;i++){nav.Update(center,.02);}Assert.That(nav.Position,Is.EqualTo(fixedPosition));
            for(int i=0;i<1000;i++){nav.Update(center,.02,1,.1);}
            Assert.That(nav.Offset.Length,Is.EqualTo(distance).Within(distance*1e-10));Assert.That(nav.Position.Equals(fixedPosition),Is.False);
            nav.Update(center,.02,0,0,100);Assert.That(nav.Offset.Length,Is.EqualTo(SolarMinorNavigation.MinimumDistance(target.RadiusMeters)).Within(1e-6));
        }
        [Test] public void CancelDuringTravelAndFollowPreservesRawAndDoesNotResume(){
            var target=this.Target("Sedna");var center=Parent(SolarBody.Sun);
            foreach(double time in new[]{0d,.5,8}){
                var nav=new SolarMinorNavigation();nav.Begin(target,ExplorationAction.Approach,SolarSystemMath.Add(center,SolarSystemMath.Vector(2e9,4e8,-8e8)),center);nav.Update(center,time);
                var position=nav.Position;nav.Cancel();nav.Update(SolarSystemMath.Add(center,SolarSystemMath.Vector(1e9,0,0)),10,100,100,100);
                Assert.That(nav.Position,Is.EqualTo(position));Assert.That(nav.Active,Is.False);Assert.That(nav.Moving,Is.False);
            }
        }
        [Test] public void MissingSurfaceRejectsLandAndDetailedDescriptorsRemainOutsideMinorModel(){
            var nav=new SolarMinorNavigation();var target=this.Target("Sedna");var center=Parent(SolarBody.Sun);
            Assert.That(nav.Begin(target,ExplorationAction.Land,center,center),Is.False);Assert.That(nav.Active,Is.False);
            foreach(SolarBody body in SolarBodies.All){Assert.That(nav.Begin(this.catalog.Get(SolarExplorationCatalog.IdOf(body)),ExplorationAction.Frame,center,center),Is.False);}
        }
        [Test] public void InvalidEccentricityIsUnavailableInsteadOfAPlanetOrOriginFallback(){
            var target=this.Target("Sedna");
            foreach(double invalid in new[]{1d,1.1,-.01,double.NaN,double.PositiveInfinity}){
                var bytes=(byte[])this.sourceBytes.Clone();
                // SMB1: 12 byte header、120 byte row、aの次のdoubleがe。生成形式そのものを壊した入力を検査する。
                BitConverter.GetBytes(invalid).CopyTo(bytes,12+target.MinorRow*120+20);
                var invalidCatalog=SolarExplorationCatalog.Create(bytes);var descriptor=invalidCatalog.Get(target.Id);
                Assert.That(SolarMinorPositionResolver.TryPosition(invalidCatalog,descriptor,0,Parent,out _),Is.False);
            }
        }
        [Test] public void TinyAndLargeRadiusPathsStayFiniteAndLandRemainsUnavailable(){
            var minors=this.catalog.All.Where(t=>t.LegacyBody<0).OrderBy(t=>t.RadiusMeters).ToArray();
            foreach(var target in new[]{minors.First(),minors.Last()}){
                var center=Parent(SolarBody.Sun);var nav=new SolarMinorNavigation();
                Assert.That(nav.Begin(target,ExplorationAction.Approach,center,center),Is.True);
                for(int i=0;i<80;i++){nav.Update(center,.1);Assert.That(nav.Offset.IsFinite,Is.True);}
                nav.Update(center,.01);Assert.That(nav.Moving,Is.False);
                Assert.That(nav.Offset.Length,Is.EqualTo(SolarMinorNavigation.MinimumDistance(target.RadiusMeters)).Within(1e-6));
            }
        }
        [Test] public void CommonCommandsAndSelectionHistoryDoNotRetargetOrCancelTravel(){
            var first=this.Target("Sedna");var second=this.Target("Vesta");var driver=new ModelDriver(this.catalog);
            using(var session=new ExplorationSession(this.catalog,driver)){
                Assert.That(session.Select(first.Id),Is.True);Assert.That(driver.Nav.Active,Is.False);
                Assert.That(session.Execute(ExplorationCommand.Approach),Is.True);driver.Nav.Update(driver.Center,1);
                var raw=driver.Nav.Position;
                session.Select(second.Id);session.Execute(ExplorationCommand.Back);session.Execute(ExplorationCommand.Forward);
                Assert.That(driver.Nav.TargetId,Is.EqualTo(first.Id));Assert.That(driver.Nav.Position,Is.EqualTo(raw));Assert.That(driver.Nav.Moving,Is.True);
                Assert.That(session.CanExecute(ExplorationCommand.Land),Is.False);Assert.That(session.Execute(ExplorationCommand.Land),Is.False);
                Assert.That(session.Execute(ExplorationCommand.Cancel),Is.True);Assert.That(driver.Nav.Position,Is.EqualTo(raw));Assert.That(driver.Nav.Active,Is.False);
                Assert.That(session.Execute(ExplorationCommand.Frame),Is.True);Assert.That(driver.Nav.TargetId,Is.EqualTo(second.Id));
            }
        }
        [Test] public void HundredMinorTargetsCanFrameApproachCancelAndRevisitById(){
            var all=this.catalog.All.Where(t=>t.LegacyBody<0).ToArray();var nav=new SolarMinorNavigation();
            for(int i=0;i<100;i++){
                var target=all[i*(all.Length-1)/99];
                Assert.That(SolarMinorPositionResolver.TryPosition(this.catalog,target,846763200,Parent,out var center),Is.True);
                var start=SolarSystemMath.Add(center,SolarSystemMath.Vector(1e9,2e8,3e8));
                Assert.That(nav.Begin(target,ExplorationAction.Frame,start,center),Is.True);nav.Update(center,2.5);
                Assert.That(nav.Begin(target,ExplorationAction.Approach,nav.Position,center),Is.True);nav.Update(center,4);
                var raw=nav.Position;nav.Cancel();nav.Update(center,4);Assert.That(nav.Position,Is.EqualTo(raw));
                Assert.That(nav.Begin(target,ExplorationAction.Approach,nav.Position,center),Is.True);nav.Update(center,8);
                Assert.That(nav.TargetId,Is.EqualTo(target.Id));Assert.That(nav.Row,Is.EqualTo(target.MinorRow));Assert.That(nav.Moving,Is.False);
            }
        }
        [Test] public void FrozenRenderedTableMatchesAllCanonicalMinorRows(){
            var rendered=SolarMinorBodyTable.Read(this.sourceBytes);int count=0;
            foreach(var target in this.catalog.All.Where(t=>t.LegacyBody<0)){
                Assert.That(SolarMinorPositionResolver.MatchesRenderedTable(this.catalog,target,rendered),Is.True,target.Id.Value);count++;
            }
            Assert.That(count,Is.EqualTo(47349));
            Assert.That(SolarMinorPositionResolver.MatchesRenderedTable(this.catalog,this.Target("Sedna"),null),Is.False);
        }
        [Test] public void DifferentOrbitAndReferenceFrameAreRejectedEvenWhenOldFourFieldsMatch(){
            byte[] bytes=this.IdentityFixture();var catalog=SolarExplorationCatalog.Create(bytes);
            var target=catalog.Get(catalog.MinorId(2));var original=catalog.MinorTable[2];
            // 旧predicateが見落としたe/角度/M/rateの全8 doubleと、基準面2軸の全6 floatを独立に変える。
            for(int field=1;field<9;field++){
                var altered=(byte[])bytes.Clone();int offset=12+2*120+12+field*8;
                BitConverter.GetBytes(BitConverter.ToDouble(altered,offset)+.0001).CopyTo(altered,offset);
                var rendered=SolarMinorBodyTable.Read(altered);
                Assert.That(OldFourFieldsMatch(original,rendered[2]),Is.True);
                Assert.That(SolarMinorPositionResolver.MatchesRenderedTable(catalog,target,rendered),Is.False,"orbital field="+field);
            }
            for(int component=0;component<6;component++){
                var altered=(byte[])bytes.Clone();int offset=12+2*120+84+component*4;
                BitConverter.GetBytes(BitConverter.ToSingle(altered,offset)+.0625f).CopyTo(altered,offset);
                var rendered=SolarMinorBodyTable.Read(altered);
                Assert.That(OldFourFieldsMatch(original,rendered[2]),Is.True);
                Assert.That(SolarMinorPositionResolver.MatchesRenderedTable(catalog,target,rendered),Is.False,"frame component="+component);
            }
        }
        [Test] public void UnchangedSelectedRowRejectsDifferentParentAndGrandparentOrbits(){
            byte[] bytes=this.IdentityFixture();var catalog=SolarExplorationCatalog.Create(bytes);var target=catalog.Get(catalog.MinorId(2));
            foreach(int ancestor in new[]{0,1}){
                var altered=(byte[])bytes.Clone();int offset=12+ancestor*120+12+5*8;
                BitConverter.GetBytes(BitConverter.ToDouble(altered,offset)+.125).CopyTo(altered,offset);
                var rendered=SolarMinorBodyTable.Read(altered);
                Assert.That(OldFourFieldsMatch(catalog.MinorTable[2],rendered[2]),Is.True);
                Assert.That(SolarMinorBodyTable.Position(catalog.MinorTable[2],12345),Is.EqualTo(SolarMinorBodyTable.Position(rendered[2],12345)),"Selected relative position is identical");
                Assert.That(SolarMinorPositionResolver.MatchesRenderedTable(catalog,target,rendered),Is.False,"ancestor="+ancestor);
            }
            Assert.That(SolarMinorPositionResolver.MatchesRenderedTable(catalog,target,SolarMinorBodyTable.Read(bytes)),Is.True,"A later matching table may be used again");
        }
        [Test] public void UnrelatedMinorRowDoesNotInvalidateTheSelectedAncestry(){
            byte[] bytes=this.IdentityFixture();var catalog=SolarExplorationCatalog.Create(bytes);var target=catalog.Get(catalog.MinorId(0));
            var altered=(byte[])bytes.Clone();int offset=12+2*120+12+5*8;
            BitConverter.GetBytes(BitConverter.ToDouble(altered,offset)+.125).CopyTo(altered,offset);
            Assert.That(SolarMinorPositionResolver.MatchesRenderedTable(catalog,target,SolarMinorBodyTable.Read(altered)),Is.True);
        }
        private static bool OldFourFieldsMatch(SolarMinorBodyTable.Row a,SolarMinorBodyTable.Row b)=>a.Name==b.Name&&a.Parent==b.Parent&&a.SemiMajorAxis==b.SemiMajorAxis&&a.Radius==b.Radius;

        // 3行だけの有効SMB1を実Readerへ渡す。親・子・孫の連鎖で、全件binary複製を大量に作らず同一性を検査する。
        private byte[] IdentityFixture(){
            var selected=this.Target("Sedna");var names=new MemoryStream();var offsets=new int[3];
            using(var writer=new BinaryWriter(names,System.Text.Encoding.UTF8,true)){
                for(int i=0;i<3;i++){offsets[i]=(int)names.Position;var name=System.Text.Encoding.UTF8.GetBytes("identity-fixture-"+i);writer.Write((ushort)name.Length);writer.Write(name);}
            }
            using var stream=new MemoryStream();using var output=new BinaryWriter(stream,System.Text.Encoding.UTF8,true);
            output.Write(System.Text.Encoding.ASCII.GetBytes("SMB1"));output.Write(1);output.Write(3);
            for(int i=0;i<3;i++){
                var row=new byte[120];Array.Copy(this.sourceBytes,12+selected.MinorRow*120,row,0,120);
                row[0]=(byte)(i==0?SolarMinorBodyKind.Other:SolarMinorBodyKind.Moon);
                BitConverter.GetBytes(offsets[i]).CopyTo(row,4);BitConverter.GetBytes(i==0?-1:SolarMinorBodyTable.MinorParentBase+i-1).CopyTo(row,8);
                float[] frame={1,.125f,.25f,.1f,.2f,1};for(int k=0;k<6;k++){BitConverter.GetBytes(frame[k]).CopyTo(row,84+k*4);}
                output.Write(row);
            }
            output.Write((int)names.Length);output.Write(names.ToArray());output.Flush();return stream.ToArray();
        }
        // 純CPU契約のdriver。製品Director/UI入力の代替証拠としては使わない。
        private sealed class ModelDriver:IExplorationNavigator{
            private readonly SolarExplorationCatalog catalog;
            public readonly SolarMinorNavigation Nav=new SolarMinorNavigation();
            public L.Vector3 Center;
            public ModelDriver(SolarExplorationCatalog catalog){this.catalog=catalog;}
            public bool Moving=>this.Nav.Moving;
            public void Select(ExplorationTarget target){}
            public bool CanBegin(ExplorationTarget target,ExplorationAction action)=>(action==ExplorationAction.Frame||action==ExplorationAction.Approach)&&SolarMinorPositionResolver.Matches(this.catalog,target);
            public bool Begin(ExplorationTarget target,ExplorationAction action){
                if(!this.CanBegin(target,action)||!SolarMinorPositionResolver.TryPosition(this.catalog,target,0,Parent,out this.Center)){return false;}
                return this.Nav.Begin(target,action,SolarSystemMath.Add(this.Center,SolarSystemMath.Vector(1e9,2e8,3e8)),this.Center);
            }
            public void Cancel(){this.Nav.Cancel();}
        }
    }
}
