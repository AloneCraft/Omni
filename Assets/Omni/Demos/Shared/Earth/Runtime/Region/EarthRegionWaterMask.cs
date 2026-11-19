using System;

namespace Omni.Earth{
    /// <summary>
    /// 地域の水の地図(0〜1)。地域の標高の格子(<see cref="EarthRegionDem"/>)と同じ点の並びに、湖の輪郭を塗りつぶし、川の線の周りを川の幅で塗る。
    /// 川の幅(m)は平均流量 Q(m³/s)から 4√Q を 3〜150 m に収めた見積もり(推測を含む)。縁は格子の 1 点ぶんでなめらかに薄める。
    /// 地表のシェーダーが水面を描くのに使い(GPU の画像)、地形の高さが水の上の細かい起伏を消すのに使う。
    /// 限界: 格子が約 90 m なので、細い川は目の近くでぼけた帯になる。
    /// </summary>
    public sealed class EarthRegionWaterMask{
        public const double MinimumRiverWidthMeters=3,MaximumRiverWidthMeters=150;
        /// <summary>描く川の Strahler の次数の下限(1〜2 の沢は 10 km からほぼ見えず、地図が線だらけになる)。</summary>
        public const int MinimumRiverOrder=3;
        private const double MetersPerDegree=Math.PI/180.0*EarthDefinition.RadiusMeters;

        private readonly byte[] values;
        public EarthRegionDem Grid{get;}
        public int Width=>this.Grid.Width;
        public int Height=>this.Grid.Height;
        /// <summary>水の点の数(値が 128 以上)。</summary>
        public int WaterCount{get;}

        public EarthRegionWaterMask(EarthRegionDem grid,EarthRegionLakes lakes,EarthRegionRivers rivers){
            this.Grid=grid??throw new ArgumentNullException(nameof(grid));
            this.values=new byte[(long)grid.Width*grid.Height];
            if(lakes!=null){foreach(EarthRegionLakes.Lake lake in lakes.Lakes){this.FillLake(lake);}}
            if(rivers!=null){
                foreach(EarthRegionRivers.Reach reach in rivers.Reaches){
                    if(reach.Order>=MinimumRiverOrder){this.StampRiver(reach);}
                }
            }
            int count=0;
            foreach(byte value in this.values){if(value>=128){count++;}}
            this.WaterCount=count;
        }

        public static double RiverWidthMeters(double dischargeCms)=>Math.Clamp(4.0*Math.Sqrt(Math.Max(0,dischargeCms)),MinimumRiverWidthMeters,MaximumRiverWidthMeters);

        public byte At(int row,int column)=>this.values[(long)row*this.Width+column];

        /// <summary>緯度経度の水の割合(0〜1、双一次補間)。範囲の外は 0。</summary>
        public double Sample(double latitude,double longitude){
            EarthRegionDem g=this.Grid;
            if(!g.Contains(latitude,longitude)){return 0;}
            double fr=(g.North-latitude)/g.StepDegrees,fc=(longitude-g.West)/g.StepDegrees;
            int r=Math.Min((int)Math.Floor(fr),g.Height-2),c=Math.Min((int)Math.Floor(fc),g.Width-2);
            double tr=fr-r,tc=fc-c;
            double top=this.At(r,c)+(this.At(r,c+1)-this.At(r,c))*tc;
            double bottom=this.At(r+1,c)+(this.At(r+1,c+1)-this.At(r+1,c))*tc;
            return (top+(bottom-top)*tr)/255.0;
        }

        /// <summary>GPU の画像(R8、線形、mip なし、端で止める)。並びは高さの画像と同じ(行 0 が北)。</summary>
        public UnityEngine.Texture2D CreateTexture(string name){
            var texture=new UnityEngine.Texture2D(this.Width,this.Height,UnityEngine.TextureFormat.R8,false,true){
                name=name,wrapMode=UnityEngine.TextureWrapMode.Clamp,filterMode=UnityEngine.FilterMode.Bilinear,hideFlags=UnityEngine.HideFlags.DontSave};
            texture.SetPixelData(this.values,0);
            texture.Apply(false,true);
            return texture;
        }

        // 湖: 行ごとに、輪の辺との交点を求めて、偶奇の規則で塗る(穴も同じ規則で抜ける)。
        private void FillLake(EarthRegionLakes.Lake lake){
            EarthRegionDem g=this.Grid;
            double minimum=double.MaxValue,maximum=double.MinValue;
            foreach(var ring in lake.Rings){foreach(var p in ring){minimum=Math.Min(minimum,p.Latitude);maximum=Math.Max(maximum,p.Latitude);}}
            int rowStart=Math.Max(0,(int)Math.Floor((g.North-maximum)/g.StepDegrees));
            int rowEnd=Math.Min(g.Height-1,(int)Math.Ceiling((g.North-minimum)/g.StepDegrees));
            var crossings=new System.Collections.Generic.List<double>();
            for(int r=rowStart;r<=rowEnd;r++){
                double latitude=g.North-r*g.StepDegrees;
                crossings.Clear();
                foreach(var ring in lake.Rings){
                    for(int i=0,j=ring.Length-1;i<ring.Length;j=i++){
                        var a=ring[i];var b=ring[j];
                        if((a.Latitude>latitude)!=(b.Latitude>latitude)){
                            crossings.Add(a.Longitude+(b.Longitude-a.Longitude)*(latitude-a.Latitude)/(b.Latitude-a.Latitude));
                        }
                    }
                }
                crossings.Sort();
                for(int k=0;k+1<crossings.Count;k+=2){
                    int c0=Math.Max(0,(int)Math.Ceiling((crossings[k]-g.West)/g.StepDegrees));
                    int c1=Math.Min(g.Width-1,(int)Math.Floor((crossings[k+1]-g.West)/g.StepDegrees));
                    for(int c=c0;c<=c1;c++){this.values[(long)r*g.Width+c]=255;}
                }
            }
        }

        // 川: 線分ごとに、線分の周りの点へ「幅の半分 − 距離」で決まる割合を書く(格子の 1 点ぶんで薄める。大きい方を残す)。
        private void StampRiver(EarthRegionRivers.Reach reach){
            EarthRegionDem g=this.Grid;
            double half=0.5*RiverWidthMeters(reach.DischargeCms);
            double stepMeters=g.StepDegrees*MetersPerDegree;
            for(int i=0;i+1<reach.Vertices.Length;i++){
                EarthRegionRivers.Vertex a=reach.Vertices[i],b=reach.Vertices[i+1];
                if(float.IsNaN(a.Surface)||float.IsNaN(b.Surface)){continue;}
                double cosine=Math.Cos(a.Latitude*Math.PI/180.0);
                double reachDegrees=(half+stepMeters)/MetersPerDegree;
                int r0=Math.Max(0,(int)Math.Floor((g.North-Math.Max(a.Latitude,b.Latitude)-reachDegrees)/g.StepDegrees));
                int r1=Math.Min(g.Height-1,(int)Math.Ceiling((g.North-Math.Min(a.Latitude,b.Latitude)+reachDegrees)/g.StepDegrees));
                int c0=Math.Max(0,(int)Math.Floor((Math.Min(a.Longitude,b.Longitude)-reachDegrees/cosine-g.West)/g.StepDegrees));
                int c1=Math.Min(g.Width-1,(int)Math.Ceiling((Math.Max(a.Longitude,b.Longitude)+reachDegrees/cosine-g.West)/g.StepDegrees));
                // 線分を、a を原点とする m の平面へ
                double bx=(b.Longitude-a.Longitude)*MetersPerDegree*cosine,by=(b.Latitude-a.Latitude)*MetersPerDegree;
                double length2=bx*bx+by*by;
                for(int r=r0;r<=r1;r++){
                    double py=(g.North-r*g.StepDegrees-a.Latitude)*MetersPerDegree;
                    for(int c=c0;c<=c1;c++){
                        double px=(g.West+c*g.StepDegrees-a.Longitude)*MetersPerDegree*cosine;
                        double t=length2>0?Math.Clamp((px*bx+py*by)/length2,0,1):0;
                        double dx=px-t*bx,dy=py-t*by;
                        double distance=Math.Sqrt(dx*dx+dy*dy);
                        // 格子より広い川は、縁を 1 点ぶんで薄めた帯。狭い川は、中心の濃さを「幅 ÷ 格子の間隔」にして 1 点ぶんで薄める
                        // (横断方向に足し合わせた水の量が、川の幅と同じになる。濃さを 0.5 以上にすると、幅 3 m の沢が 90 m 幅の帯になった)。
                        double coverage=2*half>=stepMeters
                            ?Math.Clamp(0.5+(half-distance)/stepMeters,0,1)
                            :2*half/stepMeters*Math.Clamp(1-distance/stepMeters,0,1);
                        byte value=(byte)Math.Round(coverage*255);
                        long index=(long)r*g.Width+c;
                        if(value>this.values[index]){this.values[index]=value;}
                    }
                }
            }
        }
    }
}
