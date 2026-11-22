using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PcgWfc.Pcg{
    /// <summary>
    /// 入れ子の分割で、区画の中の箱を作る(3 次元の格子 <see cref="GridLayout3D"/> の区画だけを受け付ける)。
    /// 分割数 0 の箱は空間を隙間なく埋め、役は 0 番。箱ごとに、役に応じた <see cref="SubdivisionRules"/> の規則で Empty・Whole・Split を決め、
    /// Split なら残す子とその役を決めて、さらに子を決める。
    /// 区画(分割数 R の箱)を作るときは、まず分割数 0 から R までの祖先を同じ規則でたどり、区画の箱が残っているかと、その役を確かめる。
    /// 祖先が Whole なら、その大きな箱は「最小の角を含む区画」だけが出す(区画の間で重なりも抜けも起きない)。
    /// 規則の表に表面の割合(<see cref="SubdivisionRules.Surface"/>)があれば、Whole の箱は表面の層だけ割り続ける。
    /// 面に接しない子(中身)は立方体で埋め、面に接する子は欠け・溝(外側の半分を削る)を決めて、さらに割る。
    /// 祖先が Whole のときも、区画は自分の部分だけを表面として割る。区画より大きい中身・欠けの箱は、最小の角を含む区画だけが出す。
    /// 分割数 DepthLimit = min(MaxDivision, R + ExtraDivisions) で止める。そこで Split の箱は、残す子をまとめて囲む箱を 1 つ出す
    /// (細い柱は細いまま。立方体のまま出すと太って見えるため)。子は 1 段だけ先に決め、空になる子は囲まない。子が全部空なら何も出さない。
    /// 出す点: World は箱の中心、Position は区画の最小の角からの差、Scale は箱の 3 辺(囲む箱では立方体とは限らない)、
    /// Rank は箱の分割数、Prototype は箱の役、StableId は箱の ID(分割数と番号だけから決まる)。
    /// 箱の数が MaxBoxes を超えたら、理由つきで失敗する(黙って途中で切らない)。
    /// </summary>
    public sealed class SubdivideNode:PcgNode{
        public GridLayout3D Layout{get;}
        public SubdivisionRules Rules{get;}
        public int MaxDivision{get;}
        public int ExtraDivisions{get;}
        public int MaxBoxes{get;}
        /// <summary>
        /// true なら、区画より大きい箱(祖先の Whole や中身)を、「最小の角を含む区画だけ」ではなく、重なる区画のすべてが、区画の範囲で切り取って出す。
        /// 区画 1 つだけで、その中の形が全部そろう(ブロックのチャンクを塗るため)。出した箱の StableId は切り取る前の箱の ID なので、区画の間で同じ値になる。
        /// </summary>
        public bool ClipToRegion{get;}

        public SubdivideNode(uint id,GridLayout3D layout,SubdivisionRules rules,int maxDivision,int extraDivisions,int maxBoxes=200_000,bool clipToRegion=false):base(id){
            if(layout.CellSize<=0){throw new ArgumentException("配置が作られていません。",nameof(layout));}
            if(maxDivision<0||maxDivision>40){throw new ArgumentOutOfRangeException(nameof(maxDivision));}
            if(extraDivisions<0){throw new ArgumentOutOfRangeException(nameof(extraDivisions));}
            if(maxBoxes<1){throw new ArgumentOutOfRangeException(nameof(maxBoxes));}
            Layout=layout;Rules=rules??throw new ArgumentNullException(nameof(rules));
            MaxDivision=maxDivision;ExtraDivisions=extraDivisions;MaxBoxes=maxBoxes;ClipToRegion=clipToRegion;
        }

        /// <summary>箱の ID。区画や部品の番号は混ぜない(どの区画から作っても、同じ箱は同じ値)。</summary>
        public static ulong BoxId(int level,long x,long y,long z)=>PcgHash.Hash(0xB0C5UL,(ulong)(uint)level,PcgHash.Bits(x),PcgHash.Bits(y),PcgHash.Bits(z));

        internal override string FailureReason=>"SubdivideNode(Id="+Id+"): 箱の数が上限 "+MaxBoxes+" を超えました。ExtraDivisions を減らすか、区画を細かくします。";

        /// <summary>
        /// 区画の箱を作る Job を、管理されたクラス(<see cref="PcgGenerator"/>)を通さずに作る。DOTS の System などが、JobHandle を自分で組める。
        /// table は <see cref="SubdivisionRules.Allocate"/> で作り、Job が終わった後に呼び出し側が手放す。points・failures は、呼び出し側が持つ。
        /// </summary>
        public SubdivideRegionJob CreateJob(in GenerationKey key,in RegionId region,in RegionBounds bounds,SubdivisionTable table,PointSet points,NativeReference<int> failures){
            if(region.Space!=GridLayout3D.SpaceId){throw new InvalidOperationException("3 次元の格子(GridLayout3D)の区画だけを受け付けます: "+region);}
            if(region.Level<0||region.Level>MaxDivision){throw new InvalidOperationException("区画の分割数が 0〜"+MaxDivision+" の外です: "+region);}
            return new SubdivideRegionJob{
                NodeState=key.NodeState(Id),Table=table,CellSize=Layout.CellSize,
                RegionLevel=region.Level,RegionX=region.A,RegionY=region.B,RegionZ=region.C,
                DepthLimit=Math.Min(MaxDivision,region.Level+ExtraDivisions),MaxBoxes=MaxBoxes,Clip=ClipToRegion,
                Origin=bounds.Min,Points=points,Failures=failures,
            };
        }

        internal override JobHandle Schedule(in PcgContext context,PcgBuffers buffers,bool inline){
            SubdivisionTable table=Rules.Allocate(Allocator.TempJob);
            SubdivideRegionJob job;
            try{job=CreateJob(context.Key,context.Region,context.Bounds,table,buffers.Points,buffers.Failures);}
            catch{table.Dispose();throw;}
            if(inline){
                try{job.Run();}finally{table.Dispose();}
                return default;
            }
            JobHandle handle=job.Schedule();
            return table.Dispose(handle);
        }

        /// <summary>分割数 level の箱の辺。<see cref="GridLayout3D.RegionSize"/> と同じ作り方(2 のべき乗を指数のビットで直接作る)なので、区画の範囲と必ず一致する。</summary>
        internal static double BoxSize(double cellSize,int level)=>cellSize*math.asdouble((ulong)(1023-level)<<52);
    }

    /// <summary>
    /// 入れ子の分割で、区画の中の箱を作る Job(<see cref="SubdivideNode"/> の中身)。公開してあるので、DOTS の System や、自前の Job の列から、
    /// 管理されたクラス(<see cref="PcgGenerator"/>)を通さず、JobHandle を組んで使える。
    /// 入力: <see cref="NodeState"/>(<c>GenerationKey.NodeState(id)</c>)、規則の表(<see cref="SubdivisionRules.Allocate"/>)、分割数 0 の箱の辺、区画(分割数と番号)、
    /// 割る回数の上限 <see cref="DepthLimit"/>(最大の分割数と、区画の分割数 + 割る回数の小さい方)、箱の数の上限。
    /// 出力: <see cref="Points"/>(箱ごとに 1 点。World が中心、Scale が 3 辺、Rank が分割数、Prototype が役、StableId が箱の ID)と、
    /// 箱の数が上限を超えたときに増える <see cref="Failures"/>。
    /// </summary>
    [BurstCompile(FloatMode=FloatMode.Strict,FloatPrecision=FloatPrecision.Standard)]
    public struct SubdivideRegionJob:IJob{
        public ulong NodeState;
        public SubdivisionTable Table;
        public double CellSize;
        public int RegionLevel;
        public long RegionX,RegionY,RegionZ;
        public int DepthLimit;
        public int MaxBoxes;
        public bool Clip;
        public double3 Origin;
        public PointSet Points;
        public NativeReference<int> Failures;

        private const int Done=0,Continue=1,Failed=-1;

        public void Execute(){
            int start=Points.Length;
            int r=RegionLevel;
            int role=0;
            // 表面の箱なら、元の Whole の箱のどの面に接しているかの印(0 なら普通の箱)と、表面を割り始めた分割数。
            int mask=0,shellStart=0;
            var scratch=new NativeList<Box>(64,Allocator.Temp);
            // 祖先をたどる(分割数 0 から R-1)。役は親から子へ受け継ぐ。
            for(int l=0;l<r;l++){
                int shift=r-l;
                long ax=RegionX>>shift,ay=RegionY>>shift,az=RegionZ>>shift;
                int childShift=shift-1;
                int index=(int)(((RegionX>>childShift)&1)|(((RegionY>>childShift)&1)<<1)|(((RegionZ>>childShift)&1)<<2));
                if(mask==0){
                    if(!Table.Decide(NodeState,role,l,ax,ay,az,out bool whole,out ulong children)){return;}
                    if(!whole){
                        role=SubdivisionTable.ChildRole(children,index);
                        if(role<0){return;}
                        continue;
                    }
                    if(Table.SurfaceLevels<=0||!HasCutInside(l,ax,ay,az,SubdivisionTable.AllFaces,l,ref scratch)){
                        if(Owns(l,ax,ay,az,0)){Emit(l,ax,ay,az,role,0,1,start);}
                        return;
                    }
                    mask=SubdivisionTable.AllFaces;shellStart=l;
                }
                // 表面の箱(分割数 l)から、区画を含む子(分割数 l+1)へ進む。他の子は、それを含む区画が作る。
                int code=SurfaceChild(l+1,RegionX>>childShift,RegionY>>childShift,RegionZ>>childShift,role,mask,index,shellStart,start,ref scratch,out int childMask);
                if(code!=Continue){return;}
                mask=childMask;
            }
            var stack=new NativeList<Box>(64,Allocator.Temp);
            stack.Add(new Box{Level=r,X=RegionX,Y=RegionY,Z=RegionZ,Role=role,Mask=mask,ShellStart=shellStart});
            while(stack.Length>0){
                Box box=stack[stack.Length-1];
                stack.RemoveAt(stack.Length-1);
                if(box.Mask!=0){
                    // 表面の箱: 子ごとに、中身・欠け・溝・さらに割る、を決める。
                    for(int c=7;c>=0;c--){
                        long cx=box.X*2+(c&1),cy=box.Y*2+((c>>1)&1),cz=box.Z*2+((c>>2)&1);
                        int code=SurfaceChild(box.Level+1,cx,cy,cz,box.Role,box.Mask,c,box.ShellStart,start,ref scratch,out int childMask);
                        if(code==Failed){return;}
                        if(code==Continue){stack.Add(new Box{Level=box.Level+1,X=cx,Y=cy,Z=cz,Role=box.Role,Mask=childMask,ShellStart=box.ShellStart});}
                    }
                    continue;
                }
                if(!Table.Decide(NodeState,box.Role,box.Level,box.X,box.Y,box.Z,out bool whole,out ulong children)){continue;}
                if(whole){
                    if(Table.SurfaceLevels>0&&box.Level<DepthLimit&&HasCutInside(box.Level,box.X,box.Y,box.Z,SubdivisionTable.AllFaces,box.Level,ref scratch)){
                        box.Mask=SubdivisionTable.AllFaces;box.ShellStart=box.Level;
                        stack.Add(box);
                        continue;
                    }
                    if(!Emit(box.Level,box.X,box.Y,box.Z,box.Role,0,1,start)){return;}
                    continue;
                }
                if(box.Level>=DepthLimit){
                    // 残す子をまとめて囲む箱(子の番号の最小と最大、各軸 0 か 1)。
                    // 子を 1 段だけ先に決め、空(Empty)になる子は入れない。粗い形と細かい形の食い違いを減らすため。
                    // 子が全部空なら、何も出さない。
                    int3 lo=new int3(1),hi=new int3(0);
                    bool any=false;
                    for(int c=0;c<8;c++){
                        int childRole=SubdivisionTable.ChildRole(children,c);
                        if(childRole<0){continue;}
                        long cx=box.X*2+(c&1),cy=box.Y*2+((c>>1)&1),cz=box.Z*2+((c>>2)&1);
                        if(!Table.Decide(NodeState,childRole,box.Level+1,cx,cy,cz,out _,out _)){continue;}
                        var p=new int3(c&1,(c>>1)&1,(c>>2)&1);
                        lo=math.min(lo,p);hi=math.max(hi,p);any=true;
                    }
                    if(any&&!Emit(box.Level,box.X,box.Y,box.Z,box.Role,lo,hi,start)){return;}
                    continue;
                }
                // 子を逆順に積み、番号の小さい子から取り出す(出す順番を決まった形にする)。
                for(int c=7;c>=0;c--){
                    int childRole=SubdivisionTable.ChildRole(children,c);
                    if(childRole<0){continue;}
                    stack.Add(new Box{Level=box.Level+1,X=box.X*2+(c&1),Y=box.Y*2+((c>>1)&1),Z=box.Z*2+((c>>2)&1),Role=childRole});
                }
            }
        }

        /// <summary>
        /// 表面の箱(面の印 parentMask)の子 child(分割数 level、番号 x,y,z)を決める。
        /// 中身(面に接しない)なら立方体を出す。欠け・溝なら外側の半分を削った箱を出す。
        /// 止める分割数か、表面を割る回数の上限なら立方体を出す。中に欠けも溝も 1 つも無い子も、同じ形なので立方体 1 つで出す。
        /// どれでもなければ Continue(childMask の表面の箱として、さらに割る)。
        /// 区画より大きい箱は、最小の角を含む区画だけが出す。
        /// </summary>
        private int SurfaceChild(int level,long x,long y,long z,int role,int parentMask,int child,int shellStart,int start,ref NativeList<Box> scratch,out int childMask){
            childMask=SubdivisionTable.ChildSurface(parentMask,child);
            int3 lo=new int3(0),hi=new int3(1);
            if(childMask!=0){
                int cut=Table.SurfaceCut(NodeState,level,x,y,z,childMask);
                if(cut!=0){
                    // 接する面の側の半分を削り、内側の半分を残す。
                    if((cut&1)!=0){lo.x=1;}else if((cut&2)!=0){hi.x=0;}
                    if((cut&4)!=0){lo.y=1;}else if((cut&8)!=0){hi.y=0;}
                    if((cut&16)!=0){lo.z=1;}else if((cut&32)!=0){hi.z=0;}
                }else if(level<DepthLimit&&level-shellStart<Table.SurfaceLevels&&HasCutInside(level,x,y,z,childMask,shellStart,ref scratch)){
                    return Continue;
                }
            }
            if(!Owns(level,x,y,z,lo)){return Done;}
            return Emit(level,x,y,z,role,lo,hi,start)?Done:Failed;
        }

        /// <summary>表面の箱(削らないと決まったもの)の中の、どこかの子孫が欠けか溝で削られるか。</summary>
        private bool HasCutInside(int level,long x,long y,long z,int mask,int shellStart,ref NativeList<Box> scratch){
            scratch.Clear();
            scratch.Add(new Box{Level=level,X=x,Y=y,Z=z,Mask=mask});
            while(scratch.Length>0){
                Box box=scratch[scratch.Length-1];
                scratch.RemoveAt(scratch.Length-1);
                int childLevel=box.Level+1;
                for(int c=0;c<8;c++){
                    int childMask=SubdivisionTable.ChildSurface(box.Mask,c);
                    if(childMask==0){continue;}
                    long cx=box.X*2+(c&1),cy=box.Y*2+((c>>1)&1),cz=box.Z*2+((c>>2)&1);
                    if(Table.SurfaceCut(NodeState,childLevel,cx,cy,cz,childMask)!=0){return true;}
                    if(childLevel<DepthLimit&&childLevel-shellStart<Table.SurfaceLevels){scratch.Add(new Box{Level=childLevel,X=cx,Y=cy,Z=cz,Mask=childMask});}
                }
            }
            return false;
        }

        /// <summary>
        /// 分割数 level の箱(lo は箱の中の範囲の最小、子の大きさを単位にした 0 か 1)を、この区画が出すか。
        /// 区画と同じかそれより細かい箱は、区画の中にあるので出す。大きい箱は、その最小の角を含む区画だけが出す。
        /// </summary>
        private bool Owns(int level,long x,long y,long z,int3 lo){
            int shift=RegionLevel-level;
            if(shift<=0||Clip){return true;}
            long half=1L<<(shift-1);
            return RegionX==(x<<shift)+lo.x*half&&RegionY==(y<<shift)+lo.y*half&&RegionZ==(z<<shift)+lo.z*half;
        }

        /// <summary>箱を出す。lo と hi は、子の大きさを単位にした箱の中の範囲(各軸 0〜1。立方体全体なら 0 と 1)。</summary>
        private bool Emit(int level,long x,long y,long z,int role,int3 lo,int3 hi,int start){
            double size=SubdivideNode.BoxSize(CellSize,level),half=size*0.5;
            var corner=new double3(x*size,y*size,z*size);
            double3 min=corner+(double3)lo*half,max=corner+((double3)hi+1)*half;
            if(Clip){
                // 区画の範囲で切り取る。区画の外にしか無い箱は、何も出さない(失敗ではない)。
                double regionSize=SubdivideNode.BoxSize(CellSize,RegionLevel);
                var regionMin=new double3(RegionX*regionSize,RegionY*regionSize,RegionZ*regionSize);
                min=math.max(min,regionMin);max=math.min(max,regionMin+regionSize);
                if(math.any(max<=min)){return true;}
            }
            if(Points.Length-start>=MaxBoxes){Failures.Value=Failures.Value+1;return false;}
            double3 center=(min+max)*0.5;
            Points.Add(center,(float3)(center-Origin),(uint)level,SubdivideNode.BoxId(level,x,y,z));
            int last=Points.Length-1;
            Points.Scale[last]=(float3)(max-min);
            Points.Prototype[last]=role;
            return true;
        }

        private struct Box{
            public int Level,Role,Mask,ShellStart;
            public long X,Y,Z;
        }
    }
}
