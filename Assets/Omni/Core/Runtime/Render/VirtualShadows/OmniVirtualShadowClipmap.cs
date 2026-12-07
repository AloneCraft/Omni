using System;
using UnityEngine;

namespace Omni{
    /// <summary>仮想シャドウマップの数値(DevelopmentDocs/Plans/VirtualShadowMaps.md)。</summary>
    public readonly struct OmniVirtualShadowSettings{
        /// <summary>段の数(段 0 が最も細かい)。</summary>
        public readonly int Levels;
        /// <summary>段 0 の半幅(m)。1 段ごとに 2 倍。</summary>
        public readonly double Level0HalfExtentMeters;
        /// <summary>1 段の 1 辺のページ数。</summary>
        public readonly int PagesPerAxis;
        /// <summary>1 ページの 1 辺のテクセル数。</summary>
        public readonly int PageTexels;
        /// <summary>物理ページの置き場の 1 辺のページ数(置き場の 1 辺 = これ × PageTexels)。</summary>
        public readonly int PhysicalPagesPerAxis;
        /// <summary>1 フレームに描くページの上限。</summary>
        public readonly int PagesPerFrame;
        /// <summary>光の向きの奥行きの範囲(m、基準点の前後)の下限。段の半幅の 4 倍と比べて大きい方を使う。</summary>
        public readonly double MinimumDepthRangeMeters;

        public OmniVirtualShadowSettings(int levels,double level0HalfExtentMeters,int pagesPerAxis,int pageTexels,int physicalPagesPerAxis,int pagesPerFrame,double minimumDepthRangeMeters){
            if(levels<1||levels>OmniVirtualShadowClipmap.MaximumLevels){throw new ArgumentOutOfRangeException(nameof(levels));}
            if(!(level0HalfExtentMeters>0)||pagesPerAxis<2||(pagesPerAxis&1)!=0||pageTexels<8||physicalPagesPerAxis<1||pagesPerFrame<1||!(minimumDepthRangeMeters>0)){
                throw new ArgumentOutOfRangeException(nameof(level0HalfExtentMeters));
            }
            this.Levels=levels;this.Level0HalfExtentMeters=level0HalfExtentMeters;this.PagesPerAxis=pagesPerAxis;this.PageTexels=pageTexels;
            this.PhysicalPagesPerAxis=physicalPagesPerAxis;this.PagesPerFrame=pagesPerFrame;this.MinimumDepthRangeMeters=minimumDepthRangeMeters;
        }

        /// <summary>初版の値: 16 段、段 0 の半幅 4 m、1 段 128² ページ × 128² テクセル(仮想 16384²)、置き場 64² ページ(8192²)、1 フレーム 64 ページ、奥行き 2 km 以上。</summary>
        public static OmniVirtualShadowSettings Default=>new OmniVirtualShadowSettings(16,4,128,128,64,64,2000);

        public int VirtualTexelsPerAxis=>this.PagesPerAxis*this.PageTexels;
        public int PhysicalTexelsPerAxis=>this.PhysicalPagesPerAxis*this.PageTexels;
        public int PhysicalPageCount=>this.PhysicalPagesPerAxis*this.PhysicalPagesPerAxis;
        public int PagesPerLevel=>this.PagesPerAxis*this.PagesPerAxis;
        /// <summary>段 k の半幅(m)。</summary>
        public double HalfExtent(int level)=>this.Level0HalfExtentMeters*Math.Pow(2,level);
        /// <summary>段 k の 1 テクセルの大きさ(m)。</summary>
        public double Texel(int level)=>2*this.HalfExtent(level)/this.VirtualTexelsPerAxis;
        /// <summary>段 k の奥行きの範囲(m、基準点の前後)。</summary>
        public double DepthRange(int level)=>Math.Max(4*this.HalfExtent(level),this.MinimumDepthRangeMeters);
    }

    /// <summary>
    /// 仮想シャドウマップの段(クリップマップ)。光の向きの正射影で、基準点を中心に段を重ねる。各段はページの格子に合わせた窓(PagesPerAxis² ページ)を持つ。
    /// <para>
    /// 座標: 基準点(warp center。Radial を使わない Camera ではカメラ)の Unity の座標を double で受け取り、光の座標の格子番号の整数部と端数を CPU で求める。
    /// GPU は「端数 + 基準点からの相対位置 ÷ テクセル」だけを float で足す(巨大な値どうしを float で引かない)。
    /// ページの番号は Unity の座標に固定した格子の番号なので、Unity の座標の原点が動かない限り、フレームをまたいで同じページを使い回せる。
    /// </para>
    /// </summary>
    public sealed class OmniVirtualShadowClipmap{
        public const int MaximumLevels=16;
        private readonly OmniVirtualShadowSettings settings;
        private readonly Level[] levels;
        private ShadowVector3d right,up,forward;
        private ShadowVector3d anchor;
        private bool valid;

        /// <summary>1 段の状態。</summary>
        public struct Level{
            /// <summary>窓の左下のページの番号(Unity の座標に固定した格子)。</summary>
            public long WindowX,WindowY;
            /// <summary>基準点から見た窓の左下(光の座標の右・上、m)と 1 辺(m)。</summary>
            public double Left,Bottom,Size;
            public double Texel,DepthRange;
        }

        public OmniVirtualShadowClipmap(in OmniVirtualShadowSettings settings){
            this.settings=settings;
            this.levels=new Level[settings.Levels];
        }

        public OmniVirtualShadowSettings Settings=>this.settings;
        public bool IsValid=>this.valid;
        public ShadowVector3d Right=>this.right;
        public ShadowVector3d Up=>this.up;
        public ShadowVector3d Forward=>this.forward;
        public ShadowVector3d Anchor=>this.anchor;
        public ref readonly Level GetLevel(int level)=>ref this.levels[level];

        /// <summary>
        /// 基準点(Unity の座標、double)と光の回転(光は +Z の向きへ進む)から、各段の窓を決める。
        /// 窓は基準点のページを中心に、PagesPerAxis/2 ページずつ左右・上下へ広げる。
        /// </summary>
        public void Update(ShadowVector3d anchorUnity,Quaternion lightRotation){
            if(!anchorUnity.IsFinite){this.valid=false;return;}
            this.forward=ShadowVector3d.FromVector(lightRotation*Vector3.forward).Normalized;
            this.up=ShadowVector3d.FromVector(lightRotation*Vector3.up);
            this.up=(this.up-this.forward*ShadowVector3d.Dot(this.up,this.forward)).Normalized;
            this.right=ShadowVector3d.Cross(this.up,this.forward);
            this.anchor=anchorUnity;
            double ax=ShadowVector3d.Dot(anchorUnity,this.right),ay=ShadowVector3d.Dot(anchorUnity,this.up);
            int pageTexels=this.settings.PageTexels,half=this.settings.PagesPerAxis/2;
            for(int k=0;k<this.levels.Length;k++){
                double texel=this.settings.Texel(k);
                double lx=ax/texel,ly=ay/texel;
                long px=(long)Math.Floor(lx/pageTexels),py=(long)Math.Floor(ly/pageTexels);
                ref Level level=ref this.levels[k];
                level.WindowX=px-half;level.WindowY=py-half;
                level.Texel=texel;
                level.Size=(double)this.settings.PagesPerAxis*pageTexels*texel;
                // 窓の左下(格子番号 Window×PageTexels)の、基準点からの相対位置。格子番号と基準点の格子座標の差は小さいので double で正確。
                level.Left=((double)level.WindowX*pageTexels-lx)*texel;
                level.Bottom=((double)level.WindowY*pageTexels-ly)*texel;
                level.DepthRange=this.settings.DepthRange(k);
            }
            this.valid=true;
        }

        /// <summary>基準点からの相対位置(Unity の座標の差、m)の、段 k の窓の中の位置(ページの単位、0〜PagesPerAxis)。</summary>
        public ShadowVector2d WindowPosition(int level,ShadowVector3d relative){
            ref readonly Level l=ref this.levels[level];
            double x=ShadowVector3d.Dot(relative,this.right),y=ShadowVector3d.Dot(relative,this.up);
            double scale=this.settings.PagesPerAxis/l.Size;
            return new ShadowVector2d((x-l.Left)*scale,(y-l.Bottom)*scale);
        }

        /// <summary>
        /// 画素の地上の大きさ(光の座標で測った 1 画素の幅、m)から段を選ぶ。1 テクセルが画素の大きさ以下になる、最も粗い段(=最も細かい段から数えて最初に足りる段)。
        /// 範囲外は -1。shader の VsmSelectLevel と同じ式。
        /// </summary>
        public static int SelectLevel(in OmniVirtualShadowSettings settings,double pixelMeters){
            if(!(pixelMeters>0)||!double.IsFinite(pixelMeters)){return 0;}
            double ratio=pixelMeters/settings.Texel(0);
            int level=ratio<=1?0:(int)Math.Floor(Math.Log(ratio,2));
            return Math.Clamp(level,0,settings.Levels-1);
        }

        /// <summary>
        /// 段 k の窓を、基準点からの相対位置の正射影にする行列(光の座標の窓 → クリップ座標、奥行きは基準点の前後 DepthRange)。
        /// 影を落とす物を描くときは、これに Unity の座標からの平行移動(−基準点)を掛ける。GPU のクリップ座標の規約(反転 Z)は呼び出し側が GL.GetGPUProjectionMatrix で合わせる。
        /// </summary>
        public Matrix4x4 LevelViewProjection(int level,int pageX=-1,int pageY=-1){
            ref readonly Level l=ref this.levels[level];
            double left=l.Left,bottom=l.Bottom,size=l.Size;
            if(pageX>=0){
                double pageSize=size/this.settings.PagesPerAxis;
                left+=pageX*pageSize;bottom+=pageY*pageSize;size=pageSize;
            }
            // 光の座標(右・上・奥)への回転。奥は光の進む向き(+forward)。カメラの規約(-Z が前)に合わせて奥を反転する。
            var view=Matrix4x4.identity;
            view.SetRow(0,new Vector4((float)this.right.X,(float)this.right.Y,(float)this.right.Z,0));
            view.SetRow(1,new Vector4((float)this.up.X,(float)this.up.Y,(float)this.up.Z,0));
            view.SetRow(2,new Vector4((float)-this.forward.X,(float)-this.forward.Y,(float)-this.forward.Z,0));
            var projection=Matrix4x4.Ortho((float)left,(float)(left+size),(float)bottom,(float)(bottom+size),(float)-l.DepthRange,(float)l.DepthRange);
            return projection*view;
        }
    }

    /// <summary>double の 3 次元ベクトル(仮想シャドウマップの CPU の計算用)。</summary>
    public readonly struct ShadowVector3d{
        public readonly double X,Y,Z;
        public ShadowVector3d(double x,double y,double z){this.X=x;this.Y=y;this.Z=z;}
        public static ShadowVector3d FromVector(Vector3 v)=>new ShadowVector3d(v.x,v.y,v.z);
        public static ShadowVector3d operator+(ShadowVector3d a,ShadowVector3d b)=>new ShadowVector3d(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static ShadowVector3d operator-(ShadowVector3d a,ShadowVector3d b)=>new ShadowVector3d(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public static ShadowVector3d operator*(ShadowVector3d a,double s)=>new ShadowVector3d(a.X*s,a.Y*s,a.Z*s);
        public static double Dot(ShadowVector3d a,ShadowVector3d b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
        public static ShadowVector3d Cross(ShadowVector3d a,ShadowVector3d b)=>new ShadowVector3d(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
        public double Length=>Math.Sqrt(Dot(this,this));
        public ShadowVector3d Normalized{get{double l=this.Length;return l>0?this*(1/l):this;}}
        public bool IsFinite=>double.IsFinite(this.X)&&double.IsFinite(this.Y)&&double.IsFinite(this.Z);
        public Vector3 ToVector()=>new Vector3((float)this.X,(float)this.Y,(float)this.Z);
    }

    /// <summary>double の 2 次元ベクトル。</summary>
    public readonly struct ShadowVector2d{
        public readonly double X,Y;
        public ShadowVector2d(double x,double y){this.X=x;this.Y=y;}
    }
}
