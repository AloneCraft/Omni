using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.HudTooltip.Tests
{
    /// <summary>
    /// HUD のマウスオーバー説明（<see cref="OmniHudTooltip"/>）の約束: 説明の探索（子から親へ）、置き位置（下、無理なら上、画面端は内側へ）、
    /// 出す・消すタイミング（遅れ、別の説明へ移ると即切替、押した後は離れるまで出さない）。実際のポインタとの結びつきは Play と OS 実入力で見る。
    /// </summary>
    public sealed class OmniHudTooltipTests
    {
        [Test]
        public void FindOwner_WalksUpFromTheElementUnderThePointer_AndStopsAtTheRoot()
        {
            var root = new VisualElement { tooltip = "root の説明" };
            var panel = new VisualElement();
            var button = new Button { tooltip = "ボタンの説明" };
            var inner = new Label("文字");
            root.Add(panel);
            panel.Add(button);
            button.Add(inner);
            Assert.That(OmniHudTooltipLogic.FindOwner(inner, root), Is.SameAs(button), "ボタンの中の文字の上でもボタンの説明");
            Assert.That(OmniHudTooltipLogic.FindOwner(button, root), Is.SameAs(button));
            button.tooltip = null;
            Assert.That(OmniHudTooltipLogic.FindOwner(inner, root), Is.SameAs(root), "途中に無ければ root まで");
            root.tooltip = null;
            Assert.That(OmniHudTooltipLogic.FindOwner(inner, root), Is.Null);
            Assert.That(OmniHudTooltipLogic.FindOwner(null, root), Is.Null);
        }

        [Test]
        public void FindOwner_DoesNotLookAboveTheRoot()
        {
            var outside = new VisualElement { tooltip = "root の外" };
            var root = new VisualElement();
            var child = new VisualElement();
            outside.Add(root);
            root.Add(child);
            Assert.That(OmniHudTooltipLogic.FindOwner(child, root), Is.Null, "root より上の説明は拾わない");
        }

        [Test]
        public void Place_PutsTheTipBelowTheTarget_AndAboveWhenThereIsNoRoom()
        {
            var bounds = new Vector2(1000, 600);
            var size = new Vector2(200, 40);
            Vector2 below = OmniHudTooltipLogic.Place(new Rect(100, 100, 80, 30), size, bounds);
            Assert.That(below.x, Is.EqualTo(100f));
            Assert.That(below.y, Is.EqualTo(100f + 30f + 6f).Within(1e-4f), "対象の下端 + 間隔");
            Vector2 above = OmniHudTooltipLogic.Place(new Rect(100, 550, 80, 30), size, bounds);
            Assert.That(above.y, Is.EqualTo(550f - 6f - 40f).Within(1e-4f), "下に収まらなければ上");
        }

        [Test]
        public void Place_KeepsTheTipInsideTheScreen()
        {
            var bounds = new Vector2(1000, 600);
            var size = new Vector2(300, 60);
            Vector2 right = OmniHudTooltipLogic.Place(new Rect(950, 100, 40, 30), size, bounds);
            Assert.That(right.x + size.x, Is.LessThanOrEqualTo(bounds.x - 4f + 1e-4f), "右端を越えない");
            Vector2 left = OmniHudTooltipLogic.Place(new Rect(-50, 100, 40, 30), size, bounds);
            Assert.That(left.x, Is.GreaterThanOrEqualTo(4f - 1e-4f), "左端を越えない");
            // 上にも下にも収まらない（高い板）: 画面の下端に寄せる
            Vector2 tall = OmniHudTooltipLogic.Place(new Rect(100, 280, 80, 40), new Vector2(200, 590), bounds);
            Assert.That(tall.y, Is.EqualTo(6f).Within(1e-3f), "上にも下にも収まらないときは、下端の余白に合わせて寄せる（上端は余白以上）");
        }

        [Test]
        public void Tracker_ShowsAfterTheDelay_AndHidesWhenThePointerLeaves()
        {
            var tracker = new OmniHudTooltipTracker(0.35f);
            tracker.Hover("近づく", 10f);
            Assert.That(tracker.Tick(10.1f), Is.False, "遅れの間は出さない");
            Assert.That(tracker.Tick(10.34f), Is.False);
            Assert.That(tracker.Tick(10.36f), Is.True, "遅れの後に出る");
            tracker.Hover("近づく", 11f);
            Assert.That(tracker.Tick(11f), Is.True, "同じ説明のホバーを重ねても消えず、遅れ直さない");
            tracker.Hover(null, 12f);
            Assert.That(tracker.Tick(12f), Is.False, "説明の無い所へ出たら消える");
            Assert.That(tracker.Text, Is.Null);
        }

        [Test]
        public void Tracker_SwitchesImmediatelyBetweenTooltipsWhileShown_ButWaitsAfterAGap()
        {
            var tracker = new OmniHudTooltipTracker(0.35f);
            tracker.Hover("A", 0f);
            Assert.That(tracker.Tick(0.4f), Is.True);
            tracker.Hover("B", 0.5f);
            Assert.That(tracker.Tick(0.5f), Is.True, "出ている間に隣の説明へ移ると、遅れなしですぐ切り替わる");
            Assert.That(tracker.Text, Is.EqualTo("B"));
            tracker.Hover(null, 0.6f);
            tracker.Hover("A", 0.7f);
            Assert.That(tracker.Tick(0.8f), Is.False, "一度消えてからは、また遅れる");
            Assert.That(tracker.Tick(1.1f), Is.True);
        }

        [Test]
        public void Tracker_AfterAPress_StaysHiddenUntilThePointerMovesToAnotherTooltip()
        {
            var tracker = new OmniHudTooltipTracker(0.35f);
            tracker.Hover("A", 0f);
            Assert.That(tracker.Tick(0.5f), Is.True);
            tracker.Suppress();
            Assert.That(tracker.Tick(0.6f), Is.False, "押したら消える");
            tracker.Hover("A", 0.7f);
            Assert.That(tracker.Tick(5f), Is.False, "同じ要素の上にいる間は出さない");
            tracker.Hover("B", 6f);
            Assert.That(tracker.Tick(6.4f), Is.True, "別の要素へ移れば、遅れの後にまた出る");
            tracker.Clear();
            tracker.Hover("A", 7f);
            Assert.That(tracker.Tick(7.4f), Is.True, "離れてから戻れば出る");
        }

        [Test]
        public void Tracker_ZeroDelayShowsOnTheFirstTick()
        {
            var tracker = new OmniHudTooltipTracker(0f);
            tracker.Hover("A", 3f);
            Assert.That(tracker.Tick(3f), Is.True);
        }
    }
}
