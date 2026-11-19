namespace Omni.VirtualObject{
    /// <summary>
    /// 毎フレームの世話が要る表現が実装する任意の契約（例: VG のセルを退避させないための Touch）。
    /// <see cref="VirtualObjectController"/> は呼ばない。呼ぶのは持ち主（<see cref="VirtualObjectBehaviour"/> など）で、Tick の後に全表現へ呼ぶ。
    /// 描かれていない間に何をするかは表現が決める（普通は何もしない）。
    /// </summary>
    public interface IVirtualRepresentationFrame{
        void OnFrame();
    }
}
