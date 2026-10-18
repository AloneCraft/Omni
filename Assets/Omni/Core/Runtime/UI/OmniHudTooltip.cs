using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni
{
    /// <summary>
    /// <see cref="OmniHudTooltip"/> の、UI Toolkit の実体に依らない部分（探索・置き位置・表示の状態）。EditMode で試せる。
    /// </summary>
    public static class OmniHudTooltipLogic
    {
        /// <summary>表示を始めるまでの既定の遅れ（秒）。</summary>
        public const float DefaultDelaySeconds = 0.35f;

        /// <summary>
        /// start から root へ親をたどって、最初に <see cref="VisualElement.tooltip"/> が空でない要素を返す（無ければ null）。
        /// ボタンの中のラベルの上にポインタがあっても、ボタンの説明が見つかる。
        /// </summary>
        public static VisualElement FindOwner(VisualElement start, VisualElement root)
        {
            for (VisualElement element = start; element != null; element = element.parent)
            {
                if (!string.IsNullOrEmpty(element.tooltip))
                {
                    return element;
                }

                if (element == root)
                {
                    break;
                }
            }

            return null;
        }

        /// <summary>
        /// 説明の板の左上の位置。対象の下に出し、下に収まらなければ上、上にも収まらなければ画面の下端に寄せる。
        /// 横は対象の左端にそろえ、画面の外へ出るなら内側へ寄せる。bounds は画面（パネル）の大きさ。
        /// </summary>
        public static Vector2 Place(Rect target, Vector2 size, Vector2 bounds, float gap = 6f, float margin = 4f)
        {
            float x = target.xMin;
            if (x + size.x > bounds.x - margin)
            {
                x = bounds.x - margin - size.x;
            }

            if (x < margin)
            {
                x = margin;
            }

            float below = target.yMax + gap;
            float above = target.yMin - gap - size.y;
            float y;
            if (below + size.y <= bounds.y - margin)
            {
                y = below;
            }
            else if (above >= margin)
            {
                y = above;
            }
            else
            {
                y = Mathf.Max(margin, bounds.y - margin - size.y);
            }

            return new Vector2(x, y);
        }
    }

    /// <summary>
    /// 説明を出す・消すタイミング。ホバーした説明の文字（空なら無し）と時刻を渡し、<see cref="Tick"/> で今出すべきかを得る。
    /// 説明の無い所から有る所へ入ると遅れ後に出る。出ている間に別の説明へ移ると、遅れなしですぐ切り替わる。押した後は、その要素を離れるまで出さない。
    /// </summary>
    public sealed class OmniHudTooltipTracker
    {
        private string current;
        private float since;
        private bool visible;
        private bool suppressed;

        public OmniHudTooltipTracker(float delaySeconds = OmniHudTooltipLogic.DefaultDelaySeconds)
        {
            this.DelaySeconds = Mathf.Max(0f, delaySeconds);
        }

        public float DelaySeconds { get; }
        public bool Visible => this.visible;
        public string Text => this.current;

        /// <summary>ポインタの下の説明（無ければ null か空）を伝える。</summary>
        public void Hover(string text, float now)
        {
            if (string.IsNullOrEmpty(text))
            {
                this.Clear();
                return;
            }

            if (text == this.current)
            {
                return;
            }

            this.current = text;
            this.since = now;
            this.suppressed = false;
            // 出ている間に別の説明へ移ったときは、visible のまま（すぐ切り替わる）。
        }

        /// <summary>今出すべきなら true。</summary>
        public bool Tick(float now)
        {
            if (!this.visible && this.current != null && !this.suppressed && now - this.since >= this.DelaySeconds)
            {
                this.visible = true;
            }

            return this.visible;
        }

        /// <summary>押された、スクロールされた、など。説明を消し、ポインタが別の所へ移るまで出さない。</summary>
        public void Suppress()
        {
            this.visible = false;
            this.suppressed = this.current != null;
        }

        /// <summary>ポインタが説明の無い所へ移った、または UI の外へ出た。</summary>
        public void Clear()
        {
            this.current = null;
            this.visible = false;
            this.suppressed = false;
        }
    }

    /// <summary>
    /// 実行時の UI Toolkit の HUD で、要素の <see cref="VisualElement.tooltip"/> をマウスオーバーで出す。
    /// 実行時のパネルは tooltip を自動では出さない（Editor のパネルだけ）ので、HUD の root へ <see cref="Attach"/> を 1 回呼ぶ。
    /// ボタンなどには <c>button.tooltip = "説明"</c> を設定するだけ。説明の板は root の最前面の浮いたラベル（ポインタを受けず、レイアウトに影響しない）。
    /// 文字は呼び出し側が渡した言語のまま（この部品は言語を持たない）。HUD を作り直す（root が替わる）ときは、新しい root へ Attach し直す。
    /// </summary>
    public sealed class OmniHudTooltip
    {
        public const string LabelName = "OmniHudTooltip";

        // 同じ root へ Attach を何度呼んでも 1 つにする（HUD の Build が root.Clear() の後に何度も呼ばれる実装がある）。
        private static readonly ConditionalWeakTable<VisualElement, OmniHudTooltip> Attached = new ConditionalWeakTable<VisualElement, OmniHudTooltip>();

        private readonly VisualElement root;
        private readonly Label label;
        private readonly OmniHudTooltipTracker tracker;
        private readonly Func<float> clock;
        private IVisualElementScheduledItem ticker;
        private VisualElement owner;
        private bool shown;
        private string shownText;

        private OmniHudTooltip(VisualElement root, Func<float> clock, float delaySeconds, int fontSize)
        {
            this.root = root;
            this.clock = clock;
            this.tracker = new OmniHudTooltipTracker(delaySeconds);
            this.label = new Label { name = LabelName, pickingMode = PickingMode.Ignore };
            IStyle style = this.label.style;
            style.position = Position.Absolute;
            style.left = 0;
            style.top = 0;
            style.maxWidth = 380;
            style.paddingLeft = 8;
            style.paddingRight = 8;
            style.paddingTop = 4;
            style.paddingBottom = 4;
            style.fontSize = fontSize;
            style.color = new Color(0.92f, 0.95f, 0.98f, 1f);
            style.backgroundColor = new Color(0.02f, 0.03f, 0.05f, 0.94f);
            style.whiteSpace = WhiteSpace.Normal;
            style.borderTopWidth = 1;
            style.borderBottomWidth = 1;
            style.borderLeftWidth = 1;
            style.borderRightWidth = 1;
            Color border = new Color(0.35f, 0.62f, 0.45f, 1f);
            style.borderTopColor = border;
            style.borderBottomColor = border;
            style.borderLeftColor = border;
            style.borderRightColor = border;
            style.borderTopLeftRadius = 4;
            style.borderTopRightRadius = 4;
            style.borderBottomLeftRadius = 4;
            style.borderBottomRightRadius = 4;
            style.visibility = Visibility.Hidden;
            this.label.RegisterCallback<GeometryChangedEvent>(this.OnLabelGeometryChanged);
        }

        /// <summary>説明の板が出ているか（確認用）。</summary>
        public bool IsShown => this.shown;

        /// <summary>いま出している（または出す予定の）説明の文字。</summary>
        public string Text => this.tracker.Text;

        /// <summary>説明の板の要素（確認用）。</summary>
        public Label Label => this.label;

        /// <summary>root の下のどの要素の tooltip でも、マウスオーバーで出すようにする。</summary>
        /// <param name="clock">秒を返す関数（null なら <see cref="Time.realtimeSinceStartup"/>）。</param>
        public static OmniHudTooltip Attach(
            VisualElement root,
            float delaySeconds = OmniHudTooltipLogic.DefaultDelaySeconds,
            int fontSize = 14,
            Func<float> clock = null)
        {
            if (root == null)
            {
                throw new ArgumentNullException(nameof(root));
            }

            if (Attached.TryGetValue(root, out OmniHudTooltip existing))
            {
                return existing;
            }

            var tooltip = new OmniHudTooltip(root, clock ?? (() => Time.realtimeSinceStartup), delaySeconds, fontSize);
            Attached.Add(root, tooltip);
            // TrickleDown: ボタンが Pointer のイベントを止めても、root で受ける。
            root.RegisterCallback<PointerMoveEvent>(tooltip.OnPointerMove, TrickleDown.TrickleDown);
            root.RegisterCallback<PointerOverEvent>(tooltip.OnPointerOver, TrickleDown.TrickleDown);
            root.RegisterCallback<PointerDownEvent>(tooltip.OnPointerDown, TrickleDown.TrickleDown);
            root.RegisterCallback<WheelEvent>(tooltip.OnWheel, TrickleDown.TrickleDown);
            root.RegisterCallback<PointerLeaveEvent>(tooltip.OnPointerLeave);
            tooltip.ticker = root.schedule.Execute(tooltip.Tick).Every(50);
            return tooltip;
        }

        /// <summary>登録を外し、説明の板を消す。</summary>
        public void Detach()
        {
            Attached.Remove(this.root);
            this.root.UnregisterCallback<PointerMoveEvent>(this.OnPointerMove, TrickleDown.TrickleDown);
            this.root.UnregisterCallback<PointerOverEvent>(this.OnPointerOver, TrickleDown.TrickleDown);
            this.root.UnregisterCallback<PointerDownEvent>(this.OnPointerDown, TrickleDown.TrickleDown);
            this.root.UnregisterCallback<WheelEvent>(this.OnWheel, TrickleDown.TrickleDown);
            this.root.UnregisterCallback<PointerLeaveEvent>(this.OnPointerLeave);
            this.ticker?.Pause();
            this.Hide();
            this.label.RemoveFromHierarchy();
        }

        /// <summary>
        /// 説明を持つ要素を、呼び出し側が直接指す（マウスを自分で読んでいる HUD 用。ポインタのイベントを受けない要素や pickingMode=Ignore の要素にも使える）。
        /// owner が null なら消す。毎フレーム呼んでよい。
        /// </summary>
        public void Hover(VisualElement owner)
        {
            this.owner = owner;
            this.tracker.Hover(owner?.tooltip, this.clock());
        }

        private void OnPointerMove(PointerMoveEvent evt) => this.Track(evt.target as VisualElement);

        private void OnPointerOver(PointerOverEvent evt) => this.Track(evt.target as VisualElement);

        private void OnPointerDown(PointerDownEvent evt)
        {
            this.tracker.Suppress();
            this.Tick();
        }

        private void OnWheel(WheelEvent evt)
        {
            this.tracker.Suppress();
            this.Tick();
        }

        private void OnPointerLeave(PointerLeaveEvent evt)
        {
            this.owner = null;
            this.tracker.Clear();
            this.Tick();
        }

        private void Track(VisualElement target)
        {
            if (target == this.label)
            {
                return;
            }

            this.owner = OmniHudTooltipLogic.FindOwner(target, this.root);
            this.tracker.Hover(this.owner?.tooltip, this.clock());
        }

        private void Tick()
        {
            bool visible = this.tracker.Tick(this.clock());
            if (visible && this.owner != null)
            {
                string text = this.tracker.Text;
                if (!this.shown || this.shownText != text)
                {
                    this.Show(text);
                }
                else
                {
                    this.Reposition();
                }
            }
            else if (this.shown)
            {
                this.Hide();
            }
        }

        private void Show(string text)
        {
            this.shown = true;
            this.shownText = text;
            this.label.text = text;
            if (this.label.parent != this.root)
            {
                this.root.Add(this.label);
            }

            this.label.BringToFront();
            // 大きさはレイアウトの後に分かる。分かるまでは見えない状態で置き、GeometryChanged（または次の Tick）で位置を決める。
            this.label.style.visibility = Visibility.Hidden;
            this.Reposition();
        }

        private void Hide()
        {
            this.shown = false;
            this.shownText = null;
            this.label.style.visibility = Visibility.Hidden;
        }

        private void OnLabelGeometryChanged(GeometryChangedEvent evt)
        {
            if (this.shown)
            {
                this.Reposition();
            }
        }

        private void Reposition()
        {
            if (!this.shown || this.owner == null)
            {
                return;
            }

            Vector2 size = this.label.layout.size;
            if (float.IsNaN(size.x) || float.IsNaN(size.y) || size.x <= 0f || size.y <= 0f)
            {
                return;
            }

            Rect world = this.owner.worldBound;
            Vector2 topLeft = this.root.WorldToLocal(world.position);
            Rect local = new Rect(topLeft, world.size);
            Vector2 bounds = this.root.layout.size;
            if (float.IsNaN(bounds.x) || bounds.x <= 0f)
            {
                bounds = this.root.worldBound.size;
            }

            Vector2 placed = OmniHudTooltipLogic.Place(local, size, bounds);
            this.label.style.left = placed.x;
            this.label.style.top = placed.y;
            this.label.style.visibility = Visibility.Visible;
        }
    }
}
