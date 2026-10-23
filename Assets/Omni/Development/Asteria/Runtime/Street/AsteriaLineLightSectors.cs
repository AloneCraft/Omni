using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 線光源の区画の一覧（Docs/Plans/AsteriaNightStreet.md「線光源の区画の一覧」）。通りの局所座標の s（北 = 局所 Z）を一定の長さの区画に分け、
    /// 区画ごとに「その区画の画素に届きうる光源」の番号を持つ。画素は自分の s の区画の一覧だけを回す（全光源を回さない）。
    /// 光源の端点は、通りの原点（天体座標、倍精度）からの差を倍精度で回して通りの局所座標にしてから float にする（Logical が正本。float は描画の境界だけ）。
    /// 光源を入れる区画: 光源の届く範囲の s の区間 [min(sA, sB) − range − margin, max(sA, sB) + range + margin] と重なる区画すべて
    /// （区画の境の両側に届く光源は両方の区画に入る）。Shader は線分の最近点が range より遠い光源を評価しない（窓も range で 0）ので、
    /// 区画に入らない光源の寄与はその区画の画素で必ず 0 になり、上限を超えない限り全光源を回した結果と一致する。
    /// 区画の中の並びは「床の高さの光源（<see cref="IsFloorLevel"/>）が先、そのほかが後」で、どちらの中も番号は昇順。先頭の本数を <see cref="FloorCounts"/> に持ち、
    /// 画面空間の反射のパスが床の高さの光源の鏡面だけ・それ以外の鏡面だけを求めるとき、要らない側の光源を読まずに済む（読んで捨てると、床の高さの光源の鏡面だけで区画の本数の約 2 倍を回す）。
    /// 上限 <see cref="Capacity"/> を超える区画は、寄与の目安の大きい順に残し、捨てた数を記録する（黙って減らさない）。
    /// このクラスは Unity のオブジェクトを作らない（EditMode のテストが直接調べる）。GPU への転送は <see cref="AsteriaLineLights"/>。
    /// </summary>
    public sealed class AsteriaLineLightSectorTable{
        /// <summary>区画の数の上限（通りの長さ ÷ 区画の長さ。これを超える置き方は例外）。</summary>
        public const int MaxSectors=4096;
        /// <summary>区画の境で画素の s を float で求める丸め（1e-4 m 程度）を覆う余白（m）。</summary>
        public const float Margin=0.05f;
        /// <summary>床の高さの光源とみなす端点の高さ（通りの局所の Y、m）。Shader の AsteriaLineLightFloorHeight と同じ値（試験が一致を確かめる）。</summary>
        public const float FloorHeight=0.25f;
        /// <summary>1 区画の本数の上限（Shader の区画の先頭の語に、本数を下位 16 bit・床の高さの光源の本数を上位 16 bit で詰めるため）。</summary>
        public const int MaxCapacity=0xFFFF;

        /// <summary>光源の局所の始点（xyz、m）と届く距離（w）。</summary>
        public readonly Vector4[] LocalA;
        /// <summary>光源の局所の終点（xyz、m）と円筒の半径（w）。</summary>
        public readonly Vector4[] LocalB;
        /// <summary>光源の放射輝度（rgb）。</summary>
        public readonly Vector4[] Radiance;
        /// <summary>最初の区画の始まりの s（m）・区画の長さ（m）・区画の数・区画あたりの上限。</summary>
        public readonly float StartS,SectorLength;
        public readonly int SectorCount,Capacity;
        /// <summary>区画ごとの番号（区画 j は Indices[j × Capacity ..] の Counts[j] 個。昇順）。</summary>
        public readonly int[] Indices;
        /// <summary>区画ごとの残した本数と、上限で切る前の本数（届きうる光源の数）。</summary>
        public readonly int[] Counts,Candidates;
        /// <summary>区画ごとの、残した光源のうち先頭に並べた床の高さの光源の本数。</summary>
        public readonly int[] FloorCounts;
        /// <summary>上限を超えて捨てた（区画, 光源）の組の数の合計・上限を超えた区画の数・区画の届きうる光源の数の最大。</summary>
        public readonly int Dropped,OverfullSectors,MaxCandidates;

        public int LightCount=>this.LocalA.Length;
        /// <summary>区画の一覧が覆う s の範囲の終わり（m）。</summary>
        public float EndS=>this.StartS+this.SectorLength*this.SectorCount;

        internal AsteriaLineLightSectorTable(Vector4[] a,Vector4[] b,Vector4[] radiance,float startS,float sectorLength,int sectorCount,int capacity,int[] indices,int[] counts,int[] candidates,int[] floorCounts){
            this.LocalA=a;this.LocalB=b;this.Radiance=radiance;
            this.StartS=startS;this.SectorLength=sectorLength;this.SectorCount=sectorCount;this.Capacity=capacity;
            this.Indices=indices;this.Counts=counts;this.Candidates=candidates;this.FloorCounts=floorCounts;
            for(int j=0;j<sectorCount;j++){
                int over=candidates[j]-counts[j];
                if(over>0){this.Dropped+=over;this.OverfullSectors++;}
                this.MaxCandidates=Math.Max(this.MaxCandidates,candidates[j]);
            }
        }

        /// <summary>床の高さの光源か（始点・終点とも局所の Y が <see cref="FloorHeight"/> 未満。Shader の AsteriaLineLightsSplit と同じ判定）。</summary>
        public static bool IsFloorLevel(Vector4 a,Vector4 b)=>Mathf.Max(a.y,b.y)<FloorHeight;

        /// <summary>s（m）の区画の番号。覆う範囲の外は −1（どの光源も届かない）。Shader の AsteriaLineLightsSplit と同じ式。</summary>
        public int SectorOf(float s){
            float f=Mathf.Floor((s-this.StartS)*(1f/this.SectorLength));
            return f<0f||f>=this.SectorCount?-1:(int)f;
        }

        /// <summary>区画 j の番号の並び（先頭の <see cref="FloorCounts"/>[j] 本が床の高さの光源。どちらの中も昇順）。</summary>
        public ArraySegment<int> Sector(int j)=>new ArraySegment<int>(this.Indices,j*this.Capacity,this.Counts[j]);

        /// <summary>区画の本数の平均（残した本数）。</summary>
        public float MeanCount{get{
            if(this.SectorCount==0){return 0f;}
            long sum=0;foreach(int c in this.Counts){sum+=c;}
            return (float)sum/this.SectorCount;
        }}

        /// <summary>Shader の _AsteriaLineLightData（光源 1 本 = float4 × 3: 始点と距離、終点と半径、放射輝度）へ詰める。</summary>
        public Vector4[] PackLightData(){
            var data=new Vector4[Math.Max(1,this.LightCount*3)];
            for(int i=0;i<this.LightCount;i++){data[i*3]=this.LocalA[i];data[i*3+1]=this.LocalB[i];data[i*3+2]=this.Radiance[i];}
            return data;
        }

        /// <summary>Shader の _AsteriaLineLightSectorData（区画ごとに stride = Capacity + 1 の uint: [本数 | 床の高さの光源の本数 << 16, 番号 × 本数]）へ詰める。</summary>
        public uint[] PackSectorData(){
            int stride=this.Capacity+1;
            var data=new uint[Math.Max(1,this.SectorCount*stride)];
            for(int j=0;j<this.SectorCount;j++){
                data[j*stride]=(uint)this.Counts[j]|((uint)this.FloorCounts[j]<<16);
                for(int k=0;k<this.Counts[j];k++){data[j*stride+1+k]=(uint)this.Indices[j*this.Capacity+k];}
            }
            return data;
        }

        /// <summary>Shader の _AsteriaLineLightSectors（x = 始まりの s、y = 1 / 区画の長さ、z = 区画の数、w = stride）。</summary>
        public Vector4 SectorParams=>new Vector4(this.StartS,1f/this.SectorLength,this.SectorCount,this.Capacity+1);
    }

    public static class AsteriaLineLightSectors{
        /// <summary>
        /// 光源（天体座標、倍精度）から区画の一覧を作る。origin = 通りの原点の天体座標、rotation = 通りの局所 → 天体座標の回転
        /// （<see cref="AsteriaStreetStrip.RotateDouble"/> と同じく float の四元数を倍精度の行列にして使う）。
        /// sectorLength = 区画の長さ（m、正）、capacity = 区画あたりの上限（1 以上）。
        /// </summary>
        public static AsteriaLineLightSectorTable Build(IReadOnlyList<AsteriaLineLight> lights,double originX,double originY,double originZ,Quaternion rotation,float sectorLength,int capacity){
            if(!(sectorLength>0f)){throw new ArgumentOutOfRangeException(nameof(sectorLength),"区画の長さは正です。");}
            if(capacity<1||capacity>AsteriaLineLightSectorTable.MaxCapacity){throw new ArgumentOutOfRangeException(nameof(capacity),"区画の上限は 1 以上 "+AsteriaLineLightSectorTable.MaxCapacity+" 以下です。");}
            int n=lights?.Count??0;
            var a=new Vector4[n];var b=new Vector4[n];var radiance=new Vector4[n];
            var lo=new double[n];var hi=new double[n];
            // 逆回転（共役）の四元数で、局所 = R^T (天体 − 原点)
            Quaternion inverse=new Quaternion(-rotation.x,-rotation.y,-rotation.z,rotation.w);
            double minLo=double.MaxValue,maxHi=double.MinValue;
            for(int i=0;i<n;i++){
                AsteriaLineLight l=lights[i];
                AsteriaStreetStrip.RotateDouble(inverse,l.AX-originX,l.AY-originY,l.AZ-originZ,out double ax,out double ay,out double az);
                AsteriaStreetStrip.RotateDouble(inverse,l.BX-originX,l.BY-originY,l.BZ-originZ,out double bx,out double by,out double bz);
                a[i]=new Vector4((float)ax,(float)ay,(float)az,l.Range);
                b[i]=new Vector4((float)bx,(float)by,(float)bz,l.Radius);
                radiance[i]=new Vector4(l.Radiance.x,l.Radiance.y,l.Radiance.z,0f);
                lo[i]=Math.Min(az,bz)-l.Range-AsteriaLineLightSectorTable.Margin;
                hi[i]=Math.Max(az,bz)+l.Range+AsteriaLineLightSectorTable.Margin;
                minLo=Math.Min(minLo,lo[i]);maxHi=Math.Max(maxHi,hi[i]);
            }
            float startS=0f;int sectorCount=0;
            if(n>0){
                startS=(float)(Math.Floor(minLo/sectorLength)*sectorLength);
                double span=Math.Ceiling((maxHi-startS)/sectorLength);
                if(span>AsteriaLineLightSectorTable.MaxSectors){throw new InvalidOperationException(FormattableString.Invariant($"区画の数 {span} が上限 {AsteriaLineLightSectorTable.MaxSectors} を超えます（光源の s の範囲 {minLo:0.#}〜{maxHi:0.#} m、区画の長さ {sectorLength} m）。"));}
                sectorCount=Math.Max(1,(int)span);
            }
            var candidates=new List<int>[sectorCount];
            for(int j=0;j<sectorCount;j++){candidates[j]=new List<int>();}
            for(int i=0;i<n;i++){
                int j0=Math.Max(0,(int)Math.Floor((lo[i]-startS)/sectorLength));
                int j1=Math.Min(sectorCount-1,(int)Math.Floor((hi[i]-startS)/sectorLength));
                for(int j=j0;j<=j1;j++){candidates[j].Add(i);}
            }
            var indices=new int[Math.Max(1,sectorCount*capacity)];
            var counts=new int[sectorCount];var candidateCounts=new int[sectorCount];var floorCounts=new int[sectorCount];
            var scored=new List<(double Score,int Index)>();
            for(int j=0;j<sectorCount;j++){
                List<int> list=candidates[j];
                candidateCounts[j]=list.Count;
                if(list.Count>capacity){
                    // 寄与の目安の大きい順に残す（同じ値は番号の小さい順）。目安 = 放射輝度の輝度 × 2r × 長さ × 窓(区画までの s の距離) / (1 + 距離)²
                    double s0=startS+(double)j*sectorLength,s1=s0+sectorLength;
                    scored.Clear();
                    foreach(int i in list){scored.Add((Score(a[i],b[i],radiance[i],s0,s1),i));}
                    scored.Sort((x,y)=>{int c=y.Score.CompareTo(x.Score);return c!=0?c:x.Index.CompareTo(y.Index);});
                    list=new List<int>(capacity);
                    for(int k=0;k<capacity;k++){list.Add(scored[k].Index);}
                    list.Sort();
                }
                counts[j]=list.Count;
                // 床の高さの光源を先に（どちらの中も昇順のまま）
                int written=0;
                foreach(int i in list){if(AsteriaLineLightSectorTable.IsFloorLevel(a[i],b[i])){indices[j*capacity+written++]=i;}}
                floorCounts[j]=written;
                foreach(int i in list){if(!AsteriaLineLightSectorTable.IsFloorLevel(a[i],b[i])){indices[j*capacity+written++]=i;}}
            }
            return new AsteriaLineLightSectorTable(a,b,radiance,startS,sectorLength,sectorCount,capacity,indices,counts,candidateCounts,floorCounts);
        }

        /// <summary>区画 [s0, s1) に対する光源の寄与の目安（上限を超えたときの順位付けだけに使う。値そのものは描画に使わない）。</summary>
        public static double Score(Vector4 a,Vector4 b,Vector4 radiance,double s0,double s1){
            double luminance=0.2126*radiance.x+0.7152*radiance.y+0.0722*radiance.z;
            double length=Math.Sqrt((b.x-a.x)*(double)(b.x-a.x)+(b.y-a.y)*(double)(b.y-a.y)+(b.z-a.z)*(double)(b.z-a.z));
            double sMin=Math.Min(a.z,b.z),sMax=Math.Max(a.z,b.z);
            double gap=Math.Max(0.0,Math.Max(s0-sMax,sMin-s1));
            float window=AsteriaLineLightMath.Window((float)gap,a.w);
            return luminance*2.0*b.w*Math.Max(length,1e-3)*window/((1.0+gap)*(1.0+gap));
        }
    }
}
