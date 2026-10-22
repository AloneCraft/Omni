using System;
using System.Collections.Generic;
using System.Linq;
using Omni.ContentDelivery.Editor;
using NUnit.Framework;

namespace Omni.ContentDelivery.Tests{
    /// <summary>取得元の決定、トークンの置換、バンドルの分割、公開の条件（Unity の実行なしで確かめられる部分）。</summary>
    public sealed class ContentDeliveryTests{
        private static ContentDeliverySettings.Defaults Enabled()=>new ContentDeliverySettings.Defaults{enabled=true};
        private static readonly string[] None=Array.Empty<string>();

        [Test]
        public void ThereIsNoDeliveryWithoutBuildDefaults(){
            var settings=ContentDeliverySettings.Resolve(new ContentDeliverySettings.Defaults(),None,string.Empty,false,"C:/App");
            Assert.AreEqual(ContentDeliveryMode.Embedded,settings.Mode);
        }

        [Test]
        public void WebDefaultsToRemoteAndResolvesTheBaseAgainstThePage(){
            var settings=ContentDeliverySettings.Resolve(Enabled(),None,"https://user.github.io/asteria/index.html?autostart=1",true,string.Empty);
            Assert.AreEqual(ContentDeliveryMode.Remote,settings.Mode);
            Assert.AreEqual("https://user.github.io/asteria/Content",settings.DemoBase);
            Assert.AreEqual("https://user.github.io/asteria/shared",settings.SharedBase);
        }

        [Test]
        public void WebQueryOverridesTheBase(){
            var settings=ContentDeliverySettings.Resolve(Enabled(),None,"http://localhost:8080/?content=remote&content-url=http%3A%2F%2Fother%3A9000%2Fc",true,string.Empty);
            Assert.AreEqual("http://other:9000/c",settings.DemoBase);
        }

        [Test]
        public void WebCannotUseLocalFolders(){
            Assert.Throws<InvalidOperationException>(()=>ContentDeliverySettings.Resolve(Enabled(),None,"http://localhost/?content=local",true,string.Empty));
        }

        [Test]
        public void StandaloneDefaultsToLocalBesideTheExecutable(){
            var settings=ContentDeliverySettings.Resolve(Enabled(),None,string.Empty,false,"G:\\Build\\Asteria\\Windows");
            Assert.AreEqual(ContentDeliveryMode.Local,settings.Mode);
            Assert.AreEqual("G:/Build/Asteria/Windows/Content",settings.DemoBase);
            Assert.AreEqual("G:/Build/Asteria/Windows/shared",settings.SharedBase);
        }

        [Test]
        public void StandaloneArgumentsSelectRemoteAndTheUrl(){
            string[] args={"Asteria.exe","-content-mode","remote","-content-url","http://127.0.0.1:8080/Content/"};
            var settings=ContentDeliverySettings.Resolve(Enabled(),args,string.Empty,false,"G:/App");
            Assert.AreEqual(ContentDeliveryMode.Remote,settings.Mode);
            Assert.AreEqual("http://127.0.0.1:8080/Content",settings.DemoBase);
            Assert.AreEqual("http://127.0.0.1:8080/shared",settings.SharedBase);
        }

        [Test]
        public void StandalonePathArgumentOverridesTheFolder(){
            string[] args={"-content-mode","local","-content-path","D:/bundles","-content-shared-path","E:/common"};
            var settings=ContentDeliverySettings.Resolve(Enabled(),args,string.Empty,false,"G:/App");
            Assert.AreEqual("D:/bundles",settings.DemoBase);
            Assert.AreEqual("E:/common",settings.SharedBase);
        }

        [Test]
        public void ArgumentsCanTurnDeliveryOffAndBadValuesFail(){
            Assert.AreEqual(ContentDeliveryMode.Embedded,ContentDeliverySettings.Resolve(Enabled(),new[]{"-content-mode","embedded"},string.Empty,false,"G:/App").Mode);
            Assert.Throws<ArgumentException>(()=>ContentDeliverySettings.Resolve(Enabled(),new[]{"-content-mode","cloud"},string.Empty,false,"G:/App"));
            Assert.Throws<ArgumentException>(()=>ContentDeliverySettings.Resolve(Enabled(),new[]{"-content-mode"},string.Empty,false,"G:/App"));
        }

        [Test]
        public void TokensAreReplacedByTheBaseAndOtherIdsAreKept(){
            var settings=new ContentDeliverySettings{Mode=ContentDeliveryMode.Remote,RemoteBase="https://h/a/Content",SharedRemoteBase="https://c/shared"};
            Assert.AreEqual("https://h/a/Content/WebGL/x.bundle",ContentService.Rewrite(ContentService.DemoToken+"/WebGL/x.bundle",settings));
            Assert.AreEqual("https://c/shared/WebGL/y.bundle",ContentService.Rewrite(ContentService.SharedToken+"/WebGL/y.bundle",settings));
            Assert.AreEqual("Library/z.bundle",ContentService.Rewrite("Library/z.bundle",settings));
        }

        [Test]
        public void SplitIsDeterministicAndRespectsTheBudget(){
            var assets=new[]{new ContentAssetSize("c",40),new ContentAssetSize("a",30),new ContentAssetSize("b",50),new ContentAssetSize("d",10)};
            List<List<ContentAssetSize>> parts=ContentDeliveryPlan.Split(assets,64);
            Assert.AreEqual("a,b,c,d",string.Join(",",parts.SelectMany(p=>p).Select(a=>a.Path)));
            Assert.IsTrue(parts.All(p=>p.Sum(a=>a.Bytes)<=64));
            Assert.AreEqual(3,parts.Count);   // a30 | b50 | c40+d10 （名前順に詰める）
        }

        [Test]
        public void AssetLargerThanTheBudgetIsReportedNotHidden(){
            var oversized=new List<ContentAssetSize>();
            List<List<ContentAssetSize>> parts=ContentDeliveryPlan.Split(new[]{new ContentAssetSize("big",100),new ContentAssetSize("s",1)},64,oversized);
            Assert.AreEqual(1,oversized.Count);
            Assert.AreEqual("big",oversized[0].Path);
            Assert.AreEqual(2,parts.Count);
        }

        [Test]
        public void GroupNamesGetNumbersOnlyWhenSplit(){
            var one=ContentDeliveryPlan.ToGroups("D.Voice",false,"l",ContentDeliveryPlan.Split(new[]{new ContentAssetSize("a",1)},64));
            Assert.AreEqual("D.Voice",one[0].Group);
            var many=ContentDeliveryPlan.ToGroups("D.Voice",false,"l",ContentDeliveryPlan.Split(new[]{new ContentAssetSize("a",60),new ContentAssetSize("b",60)},64));
            Assert.AreEqual("D.Voice.00",many[0].Group);
            Assert.AreEqual("D.Voice.01",many[1].Group);
        }

        [Test]
        public void PublishCheckRequiresUnder1GbTotalAndUnder100MbPerFile(){
            Assert.AreEqual(string.Empty,ContentDeliveryPlan.CheckPublishable(new[]{new KeyValuePair<string,long>("a",99_999_999),new KeyValuePair<string,long>("b",1)}));
            Assert.That(ContentDeliveryPlan.CheckPublishable(new[]{new KeyValuePair<string,long>("big.bundle",100_000_000)}),Does.Contain("big.bundle"));
            var many=Enumerable.Range(0,11).Select(i=>new KeyValuePair<string,long>("f"+i,99_000_000));
            Assert.That(ContentDeliveryPlan.CheckPublishable(many),Does.Contain("合計"));
        }
    }
}
