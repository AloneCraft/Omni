namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Navigation Scaleの表示・入力に使う長さの単位です。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 列挙の順序は「短い順」です。<see cref="OmniLengthFormat.ResolveAutoUnit"/>が
    /// この順序に依存して自動単位を選ぶため、値の間に新しい単位を挿し込むときは
    /// 必ず大きさの順を保ってください。
    /// </para>
    /// <para>
    /// シリアライズ対象ではないため明示的な数値は振っていません。Scene Viewごとの
    /// 一時状態としてのみ保持され、Domain Reloadで破棄されます。
    /// </para>
    /// </remarks>
    internal enum OmniLengthUnit
    {
        /// <summary>ナノメートル。1e-9 m。</summary>
        Nanometre,

        /// <summary>マイクロメートル。1e-6 m。</summary>
        Micrometre,

        /// <summary>ミリメートル。1e-3 m。</summary>
        Millimetre,

        /// <summary>センチメートル。1e-2 m。</summary>
        Centimetre,

        /// <summary>メートル。論理座標系の基本単位です。</summary>
        Metre,

        /// <summary>キロメートル。1e3 m。</summary>
        Kilometre,

        /// <summary>天文単位。定義値 1.495978707e11 m。</summary>
        AstronomicalUnit,

        /// <summary>光年。ユリウス年による定義値 9.4607304725808e15 m。</summary>
        LightYear,

        /// <summary>パーセク。定義値 (648000/π) au。</summary>
        Parsec,
    }
}
