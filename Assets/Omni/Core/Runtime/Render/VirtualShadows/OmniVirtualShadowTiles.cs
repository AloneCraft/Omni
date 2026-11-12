using System.Collections.Generic;

namespace Omni{
    /// <summary>
    /// 仮想シャドウマップの、このフレームに描くページを「タイル」(同じ段の、ページの格子で TilePages × TilePages の区画)にまとめる。
    /// <para>
    /// ページごとに影を落とす物を描くと、描画の回数がページ数に比例する(起動直後は数千ページ)。タイルごとに 1 回だけ作業用の深度へ描き、
    /// 要るページだけを置き場へ写すと、描画の回数はタイル数になる。同じ段のページはテクセルの大きさが同じなので、1 つの正射影で描ける。
    /// </para>
    /// </summary>
    public static class OmniVirtualShadowTiles{
        /// <summary>タイルの 1 辺のページ数(16 × 128 テクセル = 2048 テクセル)。</summary>
        public const int DefaultTilePages=16;

        /// <summary>タイル。X・Y はタイルの格子の番号(ページの番号 ÷ TilePages の切り捨て)。Start から Count 個が、並べ替えた一覧の中のこのタイルのページ。</summary>
        public readonly struct Tile{
            public readonly int Level;
            public readonly long X,Y;
            public readonly int Start,Count;
            public Tile(int level,long x,long y,int start,int count){this.Level=level;this.X=x;this.Y=y;this.Start=start;this.Count=count;}
        }

        /// <summary>切り捨ての割り算(負の番号でも格子が揃う)。</summary>
        public static long FloorDivide(long value,int divisor){
            long q=value/divisor;
            return value%divisor<0?q-1:q;
        }

        /// <summary>
        /// plan をタイルごとに並べ替えて sorted へ入れ、タイルの一覧を tiles へ入れる。どのページも、ちょうど 1 つのタイルに入る。
        /// </summary>
        public static void Group(IReadOnlyList<OmniVirtualShadowPageCache.RenderRequest> plan,int tilePages,List<OmniVirtualShadowPageCache.RenderRequest> sorted,List<Tile> tiles){
            sorted.Clear();tiles.Clear();
            for(int i=0;i<plan.Count;i++){sorted.Add(plan[i]);}
            sorted.Sort((a,b)=>{
                int c=a.Key.Level.CompareTo(b.Key.Level);
                if(c!=0){return c;}
                c=FloorDivide(a.Key.Y,tilePages).CompareTo(FloorDivide(b.Key.Y,tilePages));
                if(c!=0){return c;}
                c=FloorDivide(a.Key.X,tilePages).CompareTo(FloorDivide(b.Key.X,tilePages));
                if(c!=0){return c;}
                c=a.Key.Y.CompareTo(b.Key.Y);
                return c!=0?c:a.Key.X.CompareTo(b.Key.X);
            });
            int start=0;
            while(start<sorted.Count){
                var first=sorted[start].Key;
                long tx=FloorDivide(first.X,tilePages),ty=FloorDivide(first.Y,tilePages);
                int end=start+1;
                while(end<sorted.Count){
                    var key=sorted[end].Key;
                    if(key.Level!=first.Level||FloorDivide(key.X,tilePages)!=tx||FloorDivide(key.Y,tilePages)!=ty){break;}
                    end++;
                }
                tiles.Add(new Tile(first.Level,tx,ty,start,end-start));
                start=end;
            }
        }
    }
}
