using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Omni.Development.ProjectMaintenance;

namespace Omni.Editor.Manager.Tests{
    /// <summary>
    /// Omni導入前へ戻すクリーンの、削除対象の計算・参照切れの事前確認・後始末スクリプトを
    /// 一時フォルダの疑似プロジェクトで検証します。Editorの終了と実際の削除は行いません。
    /// </summary>
    public sealed class OmniProjectCleanerTests{
        private string m_Root;

        [SetUp]
        public void SetUp(){
            this.m_Root=Path.Combine(Path.GetTempPath(),"OmniProjectCleanerTests-"+System.Guid.NewGuid().ToString("N"));
            foreach(string directory in new[]{
                        "Assets/Radial/User","Assets/Omni/Radial","Assets/Scenes","ProjectSettings/Omni",
                        "Library","Temp","obj","Logs","TestResults","UserSettings"}){
                Directory.CreateDirectory(Path.Combine(this.m_Root,directory));
            }
            File.WriteAllText(Path.Combine(this.m_Root,"Assets/Radial.meta"),"guid: 00000000000000000000000000000001\n");
            File.WriteAllText(Path.Combine(this.m_Root,"Omni.Editor.csproj"),"");
            File.WriteAllText(Path.Combine(this.m_Root,"Omni.sln"),"");
            File.WriteAllText(Path.Combine(this.m_Root,"Omni.slnx"),"");
        }

        [TearDown]
        public void TearDown(){
            if(Directory.Exists(this.m_Root)){
                Directory.Delete(this.m_Root,true);
            }
        }

        [Test]
        public void ResolveTargets(){
            {
                //生成物とキャッシュを選ぶと、許可リストの既存パスだけが返る
                List<string> targets=OmniProjectCleaner.ResolveTargets(
                    this.m_Root,new OmniProjectCleanOptions(true,true,false,false,true));
                string[] relative=targets.Select(this.Relative).OrderBy(item=>item).ToArray();
                Assert.That(relative,Is.EqualTo(new[]{
                    "Assets/Radial","Assets/Radial.meta","Library","Omni.Editor.csproj","Omni.sln","Omni.slnx",
                    "ProjectSettings/Omni","Temp","obj"}.OrderBy(item=>item).ToArray()));
            }
            {
                //任意の項目を選んだときだけLogsとTestResultsが入り、UserSettingsと同梱の正本は入らない
                List<string> targets=OmniProjectCleaner.ResolveTargets(
                    this.m_Root,new OmniProjectCleanOptions(false,false,true,true,false));
                Assert.That(targets.Select(this.Relative),Is.EquivalentTo(new[]{"Logs","TestResults"}));
            }
            {
                //存在しないパスは返さない
                Directory.Delete(Path.Combine(this.m_Root,"obj"));
                List<string> targets=OmniProjectCleaner.ResolveTargets(
                    this.m_Root,new OmniProjectCleanOptions(false,true,false,false,false));
                Assert.That(targets.Select(this.Relative),Does.Not.Contain("obj"));
            }
        }

        [Test]
        public void IsAllowedTarget(){
            {
                //許可リストのパスは通る
                Assert.That(OmniProjectCleaner.IsAllowedTarget(this.m_Root,Path.Combine(this.m_Root,"Assets/Radial")),Is.True);
                Assert.That(OmniProjectCleaner.IsAllowedTarget(this.m_Root,Path.Combine(this.m_Root,"Library")),Is.True);
            }
            {
                //同梱の正本、ルートそのもの、ルートの外、..で外へ出るパスは拒否する
                Assert.That(OmniProjectCleaner.IsAllowedTarget(this.m_Root,Path.Combine(this.m_Root,"Assets/Omni/Radial")),Is.False);
                Assert.That(OmniProjectCleaner.IsAllowedTarget(this.m_Root,this.m_Root),Is.False);
                Assert.That(OmniProjectCleaner.IsAllowedTarget(this.m_Root,Path.GetTempPath()),Is.False);
                Assert.That(OmniProjectCleaner.IsAllowedTarget(this.m_Root,Path.Combine(this.m_Root,"Library/../Assets")),Is.False);
            }
            {
                //許可リストにない場所は拒否する
                Assert.That(OmniProjectCleaner.IsAllowedTarget(this.m_Root,Path.Combine(this.m_Root,"Assets")),Is.False);
                Assert.That(OmniProjectCleaner.IsAllowedTarget(this.m_Root,Path.Combine(this.m_Root,"UserSettings")),Is.False);
                Assert.That(OmniProjectCleaner.IsAllowedTarget(this.m_Root,Path.Combine(this.m_Root,"Assets/Scenes/a.csproj")),Is.False);
            }
        }

        [Test]
        public void FindReferencesToGenerated(){
            const string generatedGuid="0123456789abcdef0123456789abcdef";
            File.WriteAllText(Path.Combine(this.m_Root,"Assets/Radial/User/A.mat.meta"),"fileFormatVersion: 2\nguid: "+generatedGuid+"\n");
            File.WriteAllText(Path.Combine(this.m_Root,"Assets/Scenes/Uses.unity"),
                "%YAML 1.1\n  m_Materials:\n  - {fileID: 2100000, guid: "+generatedGuid+", type: 2}\n");
            File.WriteAllText(Path.Combine(this.m_Root,"Assets/Scenes/Other.unity"),
                "%YAML 1.1\n  - {fileID: 2100000, guid: ffffffffffffffffffffffffffffffff, type: 2}\n");
            File.WriteAllText(Path.Combine(this.m_Root,"Assets/Radial/User/Self.mat"),
                "%YAML 1.1\n  guid: "+generatedGuid+"\n");
            {
                //生成物のGUIDを参照する生成物の外の資産だけが返る
                List<string> result=OmniProjectCleaner.FindReferencesToGenerated(this.m_Root);
                Assert.That(result,Is.EqualTo(new[]{"Assets/Scenes/Uses.unity"}));
            }
            {
                //生成物が無ければ空を返す
                Directory.Delete(Path.Combine(this.m_Root,"Assets/Radial"),true);
                Assert.That(OmniProjectCleaner.FindReferencesToGenerated(this.m_Root),Is.Empty);
            }
        }

        [Test]
        public void BuildCleanupScript(){
            List<string> targets=OmniProjectCleaner.ResolveTargets(
                this.m_Root,new OmniProjectCleanOptions(true,true,false,false,true));
            {
                //本文はASCIIだけで、対象ごとに削除行があり、再起動を指定したときだけ起動行がある
                string script=OmniProjectCleaner.BuildCleanupScript(
                    1234,this.m_Root,targets,Path.Combine(this.m_Root,"clean.log"),"C:/Unity/Unity.exe");
                Assert.That(script.All(character=>character<128),Is.True);
                Assert.That(CountOccurrences(script,"Remove-Item -LiteralPath $t"),Is.EqualTo(targets.Count));
                StringAssert.Contains("Get-Process -Id 1234",script);
                StringAssert.Contains("Start-Process",script);
                foreach(string target in targets){
                    StringAssert.Contains(System.Convert.ToBase64String(Encoding.Unicode.GetBytes(target)),script);
                }
            }
            {
                //再起動しないときは起動行が無い
                string script=OmniProjectCleaner.BuildCleanupScript(
                    1234,this.m_Root,targets,Path.Combine(this.m_Root,"clean.log"),null);
                StringAssert.DoesNotContain("Start-Process",script);
            }
        }

        private string Relative(string full){
            return full.Substring(Path.GetFullPath(this.m_Root).TrimEnd(Path.DirectorySeparatorChar).Length+1).Replace('\\','/');
        }

        private static int CountOccurrences(string text,string value){
            int count=0;
            for(int index=text.IndexOf(value,System.StringComparison.Ordinal);index>=0;
                index=text.IndexOf(value,index+value.Length,System.StringComparison.Ordinal)){
                count++;
            }
            return count;
        }
    }
}
