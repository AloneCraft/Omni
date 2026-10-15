namespace Omni.VirtualObject{
    /// <summary>
    /// Virtual Object の「表現」1 つ（段 1 つぶん）。段 0 が最も粗い表現（点・基材のメッシュなど）、段が上がるほど細かい。
    /// 表現は自分で資源（メッシュ・BRG 登録・VG の cell など）を作って持つ。VirtualObjectController が、画素の大きさと IsReady から、描く表現を 1 つ選ぶ。
    /// Asteria の型には依存しない（VG の地形を R1 の表現として包むときも、この契約をそのまま使う）。
    /// </summary>
    public interface IVirtualRepresentation{
        /// <summary>
        /// 描ける状態か（資源が揃っている）。false の間は、この表現へは上がらない（今の表現を描き続ける）。
        /// 描いている間（IsShown が true の間）は true のままにする。
        /// </summary>
        bool IsReady{get;}

        /// <summary>いま描かれているか（Show 済みで Hide されていない）。</summary>
        bool IsShown{get;}

        /// <summary>
        /// 準備を進める。この表現が望まれているのに IsReady が false の間、毎回の Tick で呼ばれる（冪等）。
        /// 一度に作る量は表現が自分で絞る（1 フレームに 1 区画など。長い停止を作らない）。
        /// </summary>
        void Prepare();

        /// <summary>描き始める。IsReady のときだけ呼ばれる（冪等）。</summary>
        void Show();

        /// <summary>描くのをやめる（冪等）。資源の解放は表現が決める（遅延破棄など）。</summary>
        void Hide();

        /// <summary>この表現が描く三角形の数（診断と見積もり用）。</summary>
        int TriangleCount{get;}

        /// <summary>この表現が今持つ資源の大きさ（バイト。診断と見積もり用）。</summary>
        long ByteCount{get;}
    }
}
