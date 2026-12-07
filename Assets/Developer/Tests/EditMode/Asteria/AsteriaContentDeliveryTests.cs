using System.IO;
using System.Linq;
using NUnit.Framework;
using Omni.Asteria.Editor;
using Omni.ContentDelivery.Editor;
using UnityEditor;

namespace Omni.Asteria.Tests{
    /// <summary>コンテンツ配信(Addressables)の計画が、声の全クリップを 1 回ずつ、予算内のバンドルへ割り当てる。</summary>
    public sealed class AsteriaContentDeliveryTests{
        private static string[] AllVoiceClips()=>AssetDatabase.FindAssets("t:AudioClip",new[]{AsteriaContent.VoiceFolder}).Select(AssetDatabase.GUIDToAssetPath).ToArray();

        [Test]
        public void PlanAssignsEveryVoiceClipExactlyOnceUnderTheVoiceLabel(){
            var plans=AsteriaContent.Plan();
            string[] clips=AllVoiceClips();
            Assert.That(clips.Length,Is.EqualTo(69));
            var assigned=plans.SelectMany(p=>p.AssetPaths).ToArray();
            Assert.That(assigned.Length,Is.EqualTo(clips.Length));
            Assert.That(assigned.Distinct().Count(),Is.EqualTo(clips.Length));
            Assert.That(assigned.OrderBy(a=>a,System.StringComparer.Ordinal),Is.EqualTo(clips.OrderBy(a=>a,System.StringComparer.Ordinal)));
            Assert.That(plans.All(p=>p.Label==AsteriaContentLoader.VoiceLabel&&!p.Shared&&p.Group.StartsWith("Asteria.Voice")),Is.True);
        }

        [Test]
        public void EachVoiceGroupFitsTheBundleBudget(){
            // 見積りは元ファイルの大きさ。予算に収まらない分割になるなら、ビルド前に失敗する(Plan が例外)。
            var plans=AsteriaContent.Plan(1024*1024);
            Assert.That(plans.Count,Is.GreaterThan(1));   // 小さな予算で実際に分割される
            foreach(ContentGroupPlan plan in plans){
                Assert.That(plan.AssetPaths.Sum(p=>new FileInfo(p).Length),Is.LessThanOrEqualTo(1024*1024));
            }
        }

        [Test]
        public void PlanFailsInsteadOfHidingAClipLargerThanTheBudget(){
            Assert.Throws<System.InvalidOperationException>(()=>AsteriaContent.Plan(1000));
        }
    }
}
