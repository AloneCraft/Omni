using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 線光源の区画の一覧（DevelopmentDocs/Plans/AsteriaNightStreet.md「線光源の区画の一覧」「線光源の届く距離と区画のまとめ」）。通りの局所座標の s（北 = 局所 Z）を一定の長さの区画に分け、
    /// 区画ごとに「その区画の画素に届きうる光源」の番号を持つ。画素は自分の s の区画の一覧だけを回す（全光源を回さない）。
    /// 光源の端点は、通りの原点（天体座標、倍精度）からの差を倍精度で回して通りの局所座標にしてから float にする（Logical が正本。float は描画の境界だけ）。
    /// 光源を入れる区画: 光源の届く範囲の s の区間 [min(sA, sB) − range − margin, max(sA, sB) + range + margin] と重なる区画すべて
    /// （区画の境の両側に届く光源は両方の区画に入る）。Shader は線分の最近点が range より遠い光源を評価しない（窓も range で 0）ので、
    /// 区画に入らない光源の寄与はその区画の画素で必ず 0 になり、まとめず上限を超えない限り全光源を回した結果と一致する。
    /// まとめ（mergeCollinear）: 同じ直線上で端点を共有して続く、半径・届く距離・放射輝度・種類が同じ線分（<see cref="AsteriaLineLight"/> の列）は、区画ごとに、
    /// その区画に入る連続した部分を 1 本の線分（まとめた項目）にする。拡散の積分と鏡面の線に沿った割合（erf の差）は線分を分けても足し合わせても同じなので、
    /// 違いは範囲の窓（まとめた線分では積分の重みで平均した距離で 1 回）と、届く距離の打ち切り（線分ごとから、まとめた線分の最近点へ）だけ。
    /// buffer の項目は「元の光源（番号 0〜<see cref="LightCount"/> − 1）、そのあとにまとめた項目」の順。全光源を回す検証の参照（Shader の _AsteriaLineLightsParams.w = 1）は元の光源だけを回す。
    /// 区画の中の並びは「床の高さの光源（<see cref="IsFloorLevel"/>）が先、そのほかが後」で、どちらの中も項目の番号は昇順。先頭の本数を <see cref="FloorCounts"/> に持ち、
    /// 画面空間の反射のパスが床の高さの光源の鏡面だけ・それ以外の鏡面だけを求めるとき、要らない側の光源を読まずに済む（読んで捨てると、床の高さの光源の鏡面だけで区画の本数の約 2 倍を回す）。
    /// 区画あたりの上限 <see cref="Capacity"/> は既定で自動（区画に届く項目の数の最大。捨てる光源 0）。固定の上限（計測用）を超える区画は、寄与の目安の大きい順に残し、捨てた数を記録する（黙って減らさない）。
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

        /// <summary>項目（元の光源、そのあとにまとめた項目）の局所の始点（xyz、m）と届く距離（w）。</summary>
        public readonly Vector4[] LocalA;
        /// <summary>項目の局所の終点（xyz、m）と円筒の半径（w）。</summary>
        public readonly Vector4[] LocalB;
        /// <summary>項目の放射輝度（rgb）。</summary>
        public readonly Vector4[] Radiance;
        /// <summary>まとめた項目（番号 LightCount + m）が覆う元の光源の番号（直線に沿った順）。</summary>
        public readonly int[][] MergedPieces;
        /// <summary>最初の区画の始まりの s（m）・区画の長さ（m）・区画の数・区画あたりの上限。</summary>
        public readonly float StartS,SectorLength;
        public readonly int SectorCount,Capacity;
        /// <summary>元の光源の数（buffer の先頭の LightCount 項目。全光源を回す検証の参照が回す本数）。</summary>
        public readonly int LightCount;
        /// <summary>区画ごとの項目の番号（区画 j は Indices[j × Capacity ..] の Counts[j] 個。先頭の FloorCounts[j] 個が床の高さの光源、どちらの中も昇順）。</summary>
        public readonly int[] Indices;
        /// <summary>区画ごとの残した本数と、上限で切る前の本数（届きうる項目の数。まとめた後）。</summary>
        public readonly int[] Counts,Candidates;
        /// <summary>区画ごとの、残した光源のうち先頭に並べた床の高さの光源の本数。</summary>
        public readonly int[] FloorCounts;
        /// <summary>上限を超えて捨てた（区画, 項目）の組の数の合計・上限を超えた区画の数・区画の届きうる項目の数の最大。</summary>
        public readonly int Dropped,OverfullSectors,MaxCandidates;

        /// <summary>buffer の項目の数（元の光源 + まとめた項目）。</summary>
        public int EntryCount=>this.LocalA.Length;
        /// <summary>まとめた項目の数。</summary>
        public int MergedCount=>this.LocalA.Length-this.LightCount;
        /// <summary>区画の一覧が覆う s の範囲の終わり（m）。</summary>
        public float EndS=>this.StartS+this.SectorLength*this.SectorCount;

        internal AsteriaLineLightSectorTable(int lightCount,Vector4[] a,Vector4[] b,Vector4[] radiance,int[][] mergedPieces,float startS,float sectorLength,int sectorCount,int capacity,int[] indices,int[] counts,int[] candidates,int[] floorCounts){
            this.LightCount=lightCount;
            this.LocalA=a;this.LocalB=b;this.Radiance=radiance;this.MergedPieces=mergedPieces;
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

        /// <summary>区画 j の項目の番号の並び（先頭の <see cref="FloorCounts"/>[j] 本が床の高さの光源。どちらの中も昇順）。</summary>
        public ArraySegment<int> Sector(int j)=>new ArraySegment<int>(this.Indices,j*this.Capacity,this.Counts[j]);

        /// <summary>区画の本数の平均（残した本数）。</summary>
        public float MeanCount{get{
            if(this.SectorCount==0){return 0f;}
            long sum=0;foreach(int c in this.Counts){sum+=c;}
            return (float)sum/this.SectorCount;
        }}

        /// <summary>Shader の _AsteriaLineLightData（項目 1 つ = float4 × 3: 始点と距離、終点と半径、放射輝度）へ詰める。</summary>
        public Vector4[] PackLightData(){
            var data=new Vector4[Math.Max(1,this.EntryCount*3)];
            for(int i=0;i<this.EntryCount;i++){data[i*3]=this.LocalA[i];data[i*3+1]=this.LocalB[i];data[i*3+2]=this.Radiance[i];}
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
        /// <summary>区画あたりの上限の自動（区画に届く項目の数の最大。捨てる光源 0）。</summary>
        public const int AutoCapacity=0;
        /// <summary>まとめる線分の端点の一致の許容（m）と、向きの一致の許容（単位ベクトルの外積の大きさ）。</summary>
        public const double JoinTolerance=1e-3,ParallelTolerance=1e-5;

        /// <summary>
        /// 光源（天体座標、倍精度）から区画の一覧を作る。origin = 通りの原点の天体座標、rotation = 通りの局所 → 天体座標の回転
        /// （<see cref="AsteriaStreetFrame.RotateDouble"/> と同じく float の四元数を倍精度の行列にして使う）。
        /// sectorLength = 区画の長さ（m、正）、capacity = 区画あたりの上限（<see cref="AutoCapacity"/> = 自動、または 1 以上）、
        /// mergeCollinear = 同じ直線上で続く同じ光源の線分を区画ごとに 1 本へまとめる。
        /// </summary>
        public static AsteriaLineLightSectorTable Build(IReadOnlyList<AsteriaLineLight> lights,double originX,double originY,double originZ,Quaternion rotation,float sectorLength,int capacity,bool mergeCollinear=false){
            if(!(sectorLength>0f)){throw new ArgumentOutOfRangeException(nameof(sectorLength),"区画の長さは正です。");}
            if(capacity<AutoCapacity||capacity>AsteriaLineLightSectorTable.MaxCapacity){throw new ArgumentOutOfRangeException(nameof(capacity),"区画の上限は 0（自動）か 1 以上 "+AsteriaLineLightSectorTable.MaxCapacity+" 以下です。");}
            int n=lights?.Count??0;
            var a=new List<Vector4>(n);var b=new List<Vector4>(n);var radiance=new List<Vector4>(n);
            var kinds=new AsteriaLineLightKind[n];
            var lo=new double[n];var hi=new double[n];
            // 逆回転（共役）の四元数で、局所 = R^T (天体 − 原点)
            Quaternion inverse=new Quaternion(-rotation.x,-rotation.y,-rotation.z,rotation.w);
            double minLo=double.MaxValue,maxHi=double.MinValue;
            for(int i=0;i<n;i++){
                AsteriaLineLight l=lights[i];
                AsteriaStreetFrame.RotateDouble(inverse,l.AX-originX,l.AY-originY,l.AZ-originZ,out double ax,out double ay,out double az);
                AsteriaStreetFrame.RotateDouble(inverse,l.BX-originX,l.BY-originY,l.BZ-originZ,out double bx,out double by,out double bz);
                a.Add(new Vector4((float)ax,(float)ay,(float)az,l.Range));
                b.Add(new Vector4((float)bx,(float)by,(float)bz,l.Radius));
                radiance.Add(new Vector4(l.Radiance.x,l.Radiance.y,l.Radiance.z,0f));
                kinds[i]=l.Kind;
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
            var mergedPieces=new List<int[]>();
            if(mergeCollinear&&n>1){MergeRuns(a,b,radiance,kinds,candidates,mergedPieces);}
            int maxCandidates=0;
            foreach(List<int> list in candidates){maxCandidates=Math.Max(maxCandidates,list.Count);}
            if(capacity==AutoCapacity){capacity=Math.Min(AsteriaLineLightSectorTable.MaxCapacity,Math.Max(1,maxCandidates));}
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
                }
                list.Sort();
                counts[j]=list.Count;
                // 床の高さの光源を先に（どちらの中も昇順のまま）
                int written=0;
                foreach(int i in list){if(AsteriaLineLightSectorTable.IsFloorLevel(a[i],b[i])){indices[j*capacity+written++]=i;}}
                floorCounts[j]=written;
                foreach(int i in list){if(!AsteriaLineLightSectorTable.IsFloorLevel(a[i],b[i])){indices[j*capacity+written++]=i;}}
            }
            return new AsteriaLineLightSectorTable(n,a.ToArray(),b.ToArray(),radiance.ToArray(),mergedPieces.ToArray(),startS,sectorLength,sectorCount,capacity,indices,counts,candidateCounts,floorCounts);
        }

        /// <summary>
        /// 区画ごとのまとめ: 同じ直線上で続く線分の列（終点 = 次の始点、平行、同じ半径・届く距離・放射輝度・種類）を求め、区画の候補のうち列の中で連続する 2 本以上を、
        /// 1 本の項目（始点 = 最初の始点、終点 = 最後の終点）に置き換える。同じ連続の部分は区画をまたいで同じ項目を使う。
        /// </summary>
        private static void MergeRuns(List<Vector4> a,List<Vector4> b,List<Vector4> radiance,AsteriaLineLightKind[] kinds,List<int>[] candidates,List<int[]> mergedPieces){
            int n=kinds.Length;
            var next=new int[n];var prev=new int[n];
            for(int i=0;i<n;i++){next[i]=-1;prev[i]=-1;}
            // 始点の格子（1 cm）で、終点の近くの始点を探す
            const double Cell=0.01;
            var starts=new Dictionary<(long,long,long),List<int>>();
            (long,long,long) Key(double x,double y,double z)=>((long)Math.Floor(x/Cell),(long)Math.Floor(y/Cell),(long)Math.Floor(z/Cell));
            for(int i=0;i<n;i++){
                var key=Key(a[i].x,a[i].y,a[i].z);
                if(!starts.TryGetValue(key,out List<int> list)){list=new List<int>();starts.Add(key,list);}
                list.Add(i);
            }
            for(int i=0;i<n;i++){
                var key=Key(b[i].x,b[i].y,b[i].z);
                int found=-1;
                for(int dx=-1;dx<=1&&found<0;dx++){
                    for(int dy=-1;dy<=1&&found<0;dy++){
                        for(int dz=-1;dz<=1&&found<0;dz++){
                            if(!starts.TryGetValue((key.Item1+dx,key.Item2+dy,key.Item3+dz),out List<int> list)){continue;}
                            foreach(int j in list){
                                if(j!=i&&prev[j]<0&&Joins(a,b,radiance,kinds,i,j)){found=j;break;}
                            }
                        }
                    }
                }
                if(found>=0){next[i]=found;prev[found]=i;}
            }
            // 列（2 本以上）。chainOf = 列の番号、列の中は直線に沿った順
            var chains=new List<List<int>>();
            var chainOf=new int[n];
            for(int i=0;i<n;i++){chainOf[i]=-1;}
            for(int i=0;i<n;i++){
                if(prev[i]>=0||next[i]<0){continue;}
                var chain=new List<int>();
                for(int k=i;k>=0&&chainOf[k]<0;k=next[k]){chainOf[k]=chains.Count;chain.Add(k);}
                chains.Add(chain);
            }
            if(chains.Count==0){return;}
            var mergedIndex=new Dictionary<(int,int),int>();
            var inSector=new bool[n];
            var done=new bool[chains.Count];
            for(int j=0;j<candidates.Length;j++){
                List<int> list=candidates[j];
                foreach(int i in list){inSector[i]=true;}
                var result=new List<int>(list.Count);
                foreach(int i in list){
                    int c=chainOf[i];
                    if(c<0){result.Add(i);continue;}
                    if(done[c]){continue;}
                    done[c]=true;
                    List<int> chain=chains[c];
                    for(int k=0;k<chain.Count;){
                        if(!inSector[chain[k]]){k++;continue;}
                        int end=k;
                        while(end+1<chain.Count&&inSector[chain[end+1]]){end++;}
                        if(end==k){result.Add(chain[k]);}
                        else{
                            int first=chain[k],last=chain[end];
                            if(!mergedIndex.TryGetValue((first,last),out int entry)){
                                entry=a.Count;
                                Vector4 start=a[first],stop=b[last];
                                a.Add(new Vector4(start.x,start.y,start.z,a[first].w));
                                b.Add(new Vector4(stop.x,stop.y,stop.z,b[first].w));
                                radiance.Add(radiance[first]);
                                mergedPieces.Add(chain.GetRange(k,end-k+1).ToArray());
                                mergedIndex.Add((first,last),entry);
                            }
                            result.Add(entry);
                        }
                        k=end+1;
                    }
                }
                foreach(int i in list){inSector[i]=false;int c=chainOf[i];if(c>=0){done[c]=false;}}
                candidates[j]=result;
            }
        }

        /// <summary>線分 i の終点が線分 j の始点と一致し（<see cref="JoinTolerance"/>）、向きが同じで、半径・届く距離・放射輝度・種類が同じか。</summary>
        private static bool Joins(List<Vector4> a,List<Vector4> b,List<Vector4> radiance,AsteriaLineLightKind[] kinds,int i,int j){
            if(kinds[i]!=kinds[j]||a[i].w!=a[j].w||b[i].w!=b[j].w||radiance[i]!=radiance[j]){return false;}
            double gx=b[i].x-a[j].x,gy=b[i].y-a[j].y,gz=b[i].z-a[j].z;
            if(gx*gx+gy*gy+gz*gz>JoinTolerance*JoinTolerance){return false;}
            double ux=b[i].x-(double)a[i].x,uy=b[i].y-(double)a[i].y,uz=b[i].z-(double)a[i].z;
            double vx=b[j].x-(double)a[j].x,vy=b[j].y-(double)a[j].y,vz=b[j].z-(double)a[j].z;
            double lu=Math.Sqrt(ux*ux+uy*uy+uz*uz),lv=Math.Sqrt(vx*vx+vy*vy+vz*vz);
            if(lu<1e-6||lv<1e-6){return false;}
            ux/=lu;uy/=lu;uz/=lu;vx/=lv;vy/=lv;vz/=lv;
            if(ux*vx+uy*vy+uz*vz<=0.0){return false;}
            double cx=uy*vz-uz*vy,cy=uz*vx-ux*vz,cz=ux*vy-uy*vx;
            return cx*cx+cy*cy+cz*cz<=ParallelTolerance*ParallelTolerance;
        }

        /// <summary>区画 [s0, s1) に対する光源の寄与の目安（固定の上限を超えたときの順位付けだけに使う。値そのものは描画に使わない）。</summary>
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
