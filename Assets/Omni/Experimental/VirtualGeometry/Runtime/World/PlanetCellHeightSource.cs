namespace VirtualGeometry.World{
    public enum PlanetCellHeightStatus{
        /// <summary>この Cell の高さは持たない(階層が細かすぎる、焼いていない、など)。呼び手は、高さの供給元(<see cref="IPlanetHeightProvider"/>)で作る。</summary>
        NotProvided=0,
        /// <summary>まだ届いていない(取得を要求済み)。呼び手はその Cell を作らず、次の frame にもう一度問い合わせる(選択は親を描き続ける)。</summary>
        Pending=1,
        /// <summary>格子の高さを書いた。</summary>
        Ready=2,
        /// <summary>届かない(取得に失敗した、取得手段が無い)。偽の高さで作らず、その Cell は作らない(選択は親を描き続ける)。</summary>
        Unavailable=3,
    }

    /// <summary>
    /// Cell の格子の高さを、高さの供給元(<see cref="IPlanetHeightProvider"/>をサンプルする代わりに、外から渡す口。
    /// ストリーミングで届いた高さ、焼いた高さ、サーバーが計算した高さなどを、Cell の頂点に使う(<see cref="PlanetCellMeshBuilder.BuildFromHeights"/>)。
    /// main thread から呼ばれる。同じ Cell には、Ready になった後は常に同じ高さを返すこと(作り直した Cell と接地の三角形が一致する前提)。
    /// </summary>
    public interface IPlanetCellHeightSource{
        /// <summary>
        /// key の Cell の格子の高さ(外の 1 周を含む <see cref="PlanetCellMeshBuilder.RingSide"/>²、行 j・列 i の順に j·RingSide+i)を ringHeights に書く。
        /// 陰影用の別の高さを持つなら shadingHeights にも書いて hasShading を true にする(持たなければ false で、書かない)。
        /// priority は大きいほど先に取りたい(Pending を返すときの取得の優先度)。
        /// </summary>
        PlanetCellHeightStatus TryGetRingHeights(in PlanetCellKey key,float priority,double[] ringHeights,double[] shadingHeights,out bool hasShading);
    }

    /// <summary>Cellの物理的な範囲と格子の分解能を分け、N=8/16/64のhalo全体を供給する契約。</summary>
    public interface IPlanetGridHeightSource:IPlanetCellHeightSource{
        PlanetCellHeightStatus TryGetRingHeights(in PlanetCellFrame frame,int gridQuads,float priority,double[] ringHeights,double[] shadingHeights,out bool hasShading);
    }
}
