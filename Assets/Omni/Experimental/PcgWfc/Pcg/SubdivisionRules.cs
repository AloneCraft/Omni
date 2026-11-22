using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace PcgWfc.Pcg{
    /// <summary>箱の決め方の種類。</summary>
    public enum SubdivisionKind:byte{
        /// <summary>箱を置かない(子も作らない)。</summary>
        Empty=0,
        /// <summary>箱をそのまま 1 つ置き、それ以上は割らない(大きく平らな面になる)。</summary>
        Whole=1,
        /// <summary>8 つに割り、候補(子ごとの役)から 1 つを選んで、残す子とその役を決める。</summary>
        Split=2,
    }

    /// <summary>
    /// 候補の選び方に使う番号の軸。含めない軸の番号は選び方に影響しない。
    /// 例: 柱の役で X|Z にすると、上下に並んだ柱の箱が同じ列を選び、柱が切れずに続く。
    /// </summary>
    [Flags]
    public enum SubdivisionKey:byte{
        None=0,X=1,Y=2,Z=4,
    }

    /// <summary>
    /// 入れ子の分割の規則(役つき)。箱は「役」を 1 つ持ち、役ごとの規則を重みで 1 つ選ぶ。
    /// 重みは「役」「分割数の帯」「親の中で下半分か上半分か(箱の y の番号の最下位 bit)」で変わる。
    /// Split の規則は、子ごとの役の並び(候補、長さ 8、-1 は子を置かない)を持ち、1 つを選ぶ。子の番号は x が bit 0、y が bit 1、z が bit 2。
    /// さらに Remove 個の子をランダムに抜く(崩れ)。抜いても子は最低 1 つ残す。
    /// 選び方は、箱の役・分割数・番号と鍵だけで決まり、隣の箱を見ない(区画の分け方や作る順番によらず同じになる)。
    /// 分割数 0 の箱の役は 0 番。
    /// </summary>
    public sealed class SubdivisionRules{
        private readonly int roleCount;
        private readonly int bandCount;
        private readonly List<int> roles=new List<int>();
        private readonly List<SubdivisionKind> kinds=new List<SubdivisionKind>();
        private readonly List<sbyte[][]> variants=new List<sbyte[][]>();
        private readonly List<SubdivisionKey> keys=new List<SubdivisionKey>();
        private readonly List<int> removes=new List<int>();
        private readonly List<int[]> lowerWeights=new List<int[]>();
        private readonly List<int[]> upperWeights=new List<int[]>();
        private readonly List<string> names=new List<string>();

        /// <param name="roleCount">役の数(1〜127)。</param>
        /// <param name="bandCount">分割数の帯の数。分割数がこれ以上のときは、最後の帯を使う。</param>
        public SubdivisionRules(int roleCount,int bandCount){
            if(roleCount<1||roleCount>127){throw new ArgumentOutOfRangeException(nameof(roleCount));}
            if(bandCount<1||bandCount>64){throw new ArgumentOutOfRangeException(nameof(bandCount));}
            this.roleCount=roleCount;this.bandCount=bandCount;
        }

        private int surfaceLevels;
        private int[] surfaceRates;

        public int RoleCount=>roleCount;
        public int BandCount=>bandCount;
        /// <summary>Whole の箱の表面を割る回数の上限。0 なら表面を割らない(Whole は 1 つの箱のまま)。</summary>
        public int SurfaceLevels=>surfaceLevels;

        /// <summary>
        /// Whole の箱を、表面の層だけ割り続ける(<see cref="SubdivideNode"/> が割るのを止める分割数まで、かつ Whole の箱から levels 回まで)。
        /// 割合は分割数の帯ごとの千分率(子の分割数で選ぶ)。
        /// corner・edge・face: 元の Whole の箱の 3 面・2 面・1 面に接する子の、外側の半分を削る割合(欠け)。
        /// groove: 1 面に接する子を、面の中の 1 つの軸の番号だけで選んで削る割合(同じ列がそろって削られ、溝になる)。
        /// </summary>
        public SubdivisionRules Surface(int levels,int[] corner,int[] edge,int[] face,int[] groove){
            if(levels<1||levels>40){throw new ArgumentOutOfRangeException(nameof(levels));}
            var rates=new int[bandCount*4];
            int[][] all={corner,edge,face,groove};
            for(int k=0;k<4;k++){
                int[] values=all[k];
                if(values==null||values.Length!=bandCount){throw new ArgumentException("表面の割合の長さは帯の数("+bandCount+")にします。");}
                for(int b=0;b<bandCount;b++){
                    if(values[b]<0||values[b]>1000){throw new ArgumentOutOfRangeException(nameof(corner),"表面の割合は 0〜1000(千分率)にします。");}
                    rates[b*4+k]=values[b];
                }
            }
            surfaceLevels=levels;surfaceRates=rates;
            return this;
        }
        public int RuleCount=>kinds.Count;
        public string RuleName(int index)=>names[index];

        /// <summary>役 role の規則を足す。重みは帯ごと(長さ BandCount)、下半分の箱と上半分の箱で別々に持つ。</summary>
        public SubdivisionRules Add(string name,int role,SubdivisionKind kind,int[] lower,int[] upper,sbyte[][] childRoles=null,SubdivisionKey key=SubdivisionKey.None,int remove=0){
            if(role<0||role>=roleCount){throw new ArgumentOutOfRangeException(nameof(role),"役の番号が範囲の外です: "+name);}
            if(lower==null||upper==null||lower.Length!=bandCount||upper.Length!=bandCount){throw new ArgumentException("重みの長さは帯の数("+bandCount+")にします: "+name);}
            foreach(int w in lower){if(w<0){throw new ArgumentOutOfRangeException(nameof(lower),"重みは 0 以上にします: "+name);}}
            foreach(int w in upper){if(w<0){throw new ArgumentOutOfRangeException(nameof(upper),"重みは 0 以上にします: "+name);}}
            if(remove<0||remove>7){throw new ArgumentOutOfRangeException(nameof(remove));}
            var copied=new sbyte[0][];
            if(kind==SubdivisionKind.Split){
                if(childRoles==null||childRoles.Length==0){throw new ArgumentException("Split の規則には候補が要ります: "+name);}
                copied=new sbyte[childRoles.Length][];
                for(int v=0;v<childRoles.Length;v++){
                    sbyte[] c=childRoles[v];
                    if(c==null||c.Length!=8){throw new ArgumentException("候補は子 8 つぶんの役の並びにします: "+name);}
                    int kept=0;
                    foreach(sbyte r in c){
                        if(r<-1||r>=roleCount){throw new ArgumentException("候補の役の番号が範囲の外です: "+name);}
                        if(r>=0){kept++;}
                    }
                    if(kept==0){throw new ArgumentException("子を 1 つも残さない候補は Empty の規則にします: "+name);}
                    copied[v]=(sbyte[])c.Clone();
                }
            }else if(childRoles!=null&&childRoles.Length!=0){
                throw new ArgumentException("候補は Split の規則だけが持ちます: "+name);
            }
            roles.Add(role);kinds.Add(kind);variants.Add(copied);keys.Add(key);removes.Add(remove);
            lowerWeights.Add((int[])lower.Clone());upperWeights.Add((int[])upper.Clone());names.Add(name??kind.ToString());
            return this;
        }

        /// <summary>表を Burst で使う形にする。役・帯・上下の組のどれかで重みの合計が 0 なら、理由つきの例外にする。</summary>
        public SubdivisionTable Allocate(Allocator allocator){
            int ruleCount=kinds.Count;
            if(ruleCount==0){throw new InvalidOperationException("規則が 1 つもありません。");}
            int variantCount=0;
            foreach(sbyte[][] v in variants){variantCount+=v.Length;}
            var table=new SubdivisionTable{
                RuleCount=ruleCount,RoleCount=roleCount,BandCount=bandCount,
                Kind=new NativeArray<byte>(ruleCount,allocator),
                Key=new NativeArray<byte>(ruleCount,allocator),
                VariantStart=new NativeArray<int>(ruleCount,allocator),
                VariantCount=new NativeArray<int>(ruleCount,allocator),
                Remove=new NativeArray<int>(ruleCount,allocator),
                ChildRoles=new NativeArray<sbyte>(math.max(8,variantCount*8),allocator),
                Cumulative=new NativeArray<int>(roleCount*bandCount*2*ruleCount,allocator),
                SurfaceLevels=surfaceLevels,
                SurfaceRates=new NativeArray<int>(bandCount*4,allocator),
            };
            if(surfaceRates!=null){table.SurfaceRates.CopyFrom(surfaceRates);}
            int cursor=0;
            for(int r=0;r<ruleCount;r++){
                table.Kind[r]=(byte)kinds[r];table.Key[r]=(byte)keys[r];table.Remove[r]=removes[r];
                table.VariantStart[r]=cursor;table.VariantCount[r]=variants[r].Length;
                foreach(sbyte[] v in variants[r]){for(int c=0;c<8;c++){table.ChildRoles[cursor*8+c]=v[c];}cursor++;}
            }
            for(int role=0;role<roleCount;role++){
                for(int band=0;band<bandCount;band++){
                    for(int vertical=0;vertical<2;vertical++){
                        long sum=0;int row=((role*bandCount+band)*2+vertical)*ruleCount;
                        for(int r=0;r<ruleCount;r++){
                            if(roles[r]==role){sum+=vertical==0?lowerWeights[r][band]:upperWeights[r][band];}
                            if(sum>int.MaxValue){table.Dispose();throw new InvalidOperationException("重みの合計が大きすぎます。");}
                            table.Cumulative[row+r]=(int)sum;
                        }
                        if(sum==0){table.Dispose();throw new InvalidOperationException("役 "+role+" の帯 "+band+" の"+(vertical==0?"下":"上")+"半分で、重みの合計が 0 です。");}
                    }
                }
            }
            return table;
        }

        /// <summary>見本「虚空に浮かぶ入れ子の巨大構造物」の役の番号。</summary>
        public static class MegastructureRole{
            /// <summary>塊(分割数 0 の箱の役)。いろいろな組み立てに分かれる。</summary>
            public const int Mass=0;
            /// <summary>柱。上下に続く。</summary>
            public const int Column=1;
            /// <summary>床。水平に続く。</summary>
            public const int Slab=2;
            /// <summary>x に垂直な壁。</summary>
            public const int WallX=3;
            /// <summary>z に垂直な壁。</summary>
            public const int WallZ=4;
            /// <summary>x の向きに続く梁。</summary>
            public const int BeamX=5;
            /// <summary>z の向きに続く梁。</summary>
            public const int BeamZ=6;
            public const int Count=7;
        }

        /// <summary>
        /// 見本「虚空に浮かぶ入れ子の巨大構造物」の規則。帯は分割数 0、1〜2、3〜5、6〜7、8 以上。
        /// 塊は、浅い分割数では大きな空きと塊、中ほどでは柱と床の組(アーケード)・柱と梁の組(枠)・塔・段・広間に分かれる。
        /// 柱・床・壁・梁は、同じ役のまま細くなって続く。深い分割数では、平らな面(Whole)と崩れが増える。
        /// </summary>
        public static SubdivisionRules Megastructure(){
            const int Mass=MegastructureRole.Mass,Col=MegastructureRole.Column,Slab=MegastructureRole.Slab;
            const int WallX=MegastructureRole.WallX,WallZ=MegastructureRole.WallZ,BeamX=MegastructureRole.BeamX,BeamZ=MegastructureRole.BeamZ;
            var arcade=new[]{Children((x,y,z)=>y==0?Col:Slab)};
            var frame=new[]{
                Children((x,y,z)=>y==0?Col:BeamX),
                Children((x,y,z)=>y==0?Col:BeamZ),
            };
            var tower=Variants4((a,b)=>Children((x,y,z)=>x==a&&z==b?Mass:-1));
            var terrace=new[]{Children((x,y,z)=>y==0||x==0?Mass:-1),Children((x,y,z)=>y==0||x==1?Mass:-1)};
            var halls=new[]{
                Children((x,y,z)=>x==0?WallX:(y==1?Slab:-1)),
                Children((x,y,z)=>x==1?WallX:(y==1?Slab:-1)),
            };
            var allMass=new[]{Children((x,y,z)=>Mass)};
            var rules=new SubdivisionRules(MegastructureRole.Count,9)
                .Add("空",Mass,SubdivisionKind.Empty,Bands(45,15,10,5,5),Bands(65,30,20,10,5))
                .Add("面",Mass,SubdivisionKind.Whole,Bands(0,0,2,40,70),Bands(0,0,2,40,70))
                .Add("塊",Mass,SubdivisionKind.Split,Bands(30,25,10,5,0),Bands(15,10,5,5,0),allMass)
                .Add("アーケード",Mass,SubdivisionKind.Split,Bands(5,15,15,5,0),Bands(5,15,15,5,0),arcade)
                .Add("枠",Mass,SubdivisionKind.Split,Bands(5,10,15,5,0),Bands(5,15,15,5,0),frame,SubdivisionKey.Y)
                .Add("塔",Mass,SubdivisionKind.Split,Bands(10,10,10,5,0),Bands(5,10,10,5,0),tower,SubdivisionKey.X|SubdivisionKey.Z)
                .Add("段",Mass,SubdivisionKind.Split,Bands(5,10,10,5,0),Bands(5,5,5,5,0),terrace,SubdivisionKey.X)
                .Add("広間",Mass,SubdivisionKind.Split,Bands(0,10,10,5,0),Bands(0,10,10,5,0),halls,SubdivisionKey.X)
                .Add("崩れ",Mass,SubdivisionKind.Split,Bands(0,5,10,25,15),Bands(0,5,10,25,15),allMass,remove:2)
                .Add("瓦礫",Mass,SubdivisionKind.Split,Bands(0,0,0,5,10),Bands(0,0,0,5,10),allMass,remove:5);
            AddLinear(rules,"柱",Col,Variants4((a,b)=>Children((x,y,z)=>x==a&&z==b?Col:-1)),SubdivisionKey.X|SubdivisionKey.Z);
            AddLinear(rules,"床",Slab,new[]{Children((x,y,z)=>y==0?Slab:-1),Children((x,y,z)=>y==1?Slab:-1)},SubdivisionKey.Y);
            AddLinear(rules,"壁X",WallX,new[]{Children((x,y,z)=>x==0?WallX:-1),Children((x,y,z)=>x==1?WallX:-1)},SubdivisionKey.X);
            AddLinear(rules,"壁Z",WallZ,new[]{Children((x,y,z)=>z==0?WallZ:-1),Children((x,y,z)=>z==1?WallZ:-1)},SubdivisionKey.Z);
            AddLinear(rules,"梁X",BeamX,Variants4((a,b)=>Children((x,y,z)=>y==a&&z==b?BeamX:-1)),SubdivisionKey.Y|SubdivisionKey.Z);
            AddLinear(rules,"梁Z",BeamZ,Variants4((a,b)=>Children((x,y,z)=>x==a&&y==b?BeamZ:-1)),SubdivisionKey.X|SubdivisionKey.Y);
            // 平らな面の表面: 角と縁は大きく欠け、面はまれにえぐれる。細かい所では、板の継ぎ目の溝が通る。
            rules.Surface(9,
                corner:Bands(0,150,300,350,350),
                edge:Bands(0,80,150,200,220),
                face:Bands(0,15,30,50,70),
                groove:Bands(0,0,40,100,150));
            return rules;
        }

        /// <summary>柱・床・壁・梁の共通の規則: 同じ役のまま細くなる・崩れる・塊に戻る・平らな面で止まる・まれに消える。</summary>
        private static void AddLinear(SubdivisionRules rules,string name,int role,sbyte[][] same,SubdivisionKey key){
            var allMass=new[]{Children((x,y,z)=>MegastructureRole.Mass)};
            rules.Add(name+"の切れ目",role,SubdivisionKind.Empty,Bands(1,1,1,2,4),Bands(1,1,1,2,4))
                .Add(name+"の面",role,SubdivisionKind.Whole,Bands(0,0,3,40,70),Bands(0,0,3,40,70))
                .Add(name,role,SubdivisionKind.Split,Bands(10,40,40,25,0),Bands(10,40,40,25,0),same,key)
                .Add(name+"の崩れ",role,SubdivisionKind.Split,Bands(0,5,10,20,15),Bands(0,5,10,20,15),same,key,remove:1)
                .Add(name+"から塊",role,SubdivisionKind.Split,Bands(1,3,3,0,0),Bands(1,3,3,0,0),allMass);
        }

        /// <summary>子の番号 (x, y, z) ごとに役を返す関数から、候補(長さ 8)を作る。</summary>
        private static sbyte[] Children(Func<int,int,int,int> role){
            var c=new sbyte[8];
            for(int i=0;i<8;i++){c[i]=(sbyte)role(i&1,(i>>1)&1,(i>>2)&1);}
            return c;
        }

        private static sbyte[][] Variants4(Func<int,int,sbyte[]> make)=>new[]{make(0,0),make(1,0),make(0,1),make(1,1)};

        /// <summary>見本の帯の並べ方: 分割数 0、1〜2、3〜5、6〜7、8 以上。</summary>
        private static int[] Bands(int b0,int b12,int b35,int b67,int b8)=>new[]{b0,b12,b12,b35,b35,b35,b67,b67,b8};
    }

    /// <summary>規則の表(Burst で読む形)。<see cref="SubdivisionRules.Allocate"/> で作り、使い終わったら Dispose する。</summary>
    public struct SubdivisionTable:IDisposable{
        /// <summary>子を置かない印(<see cref="Decide"/> の children の 1 バイト)。</summary>
        public const byte NoChild=0xFF;
        public int RuleCount,RoleCount,BandCount;
        [ReadOnly]public NativeArray<byte> Kind;
        [ReadOnly]public NativeArray<byte> Key;
        [ReadOnly]public NativeArray<int> VariantStart;
        [ReadOnly]public NativeArray<int> VariantCount;
        [ReadOnly]public NativeArray<int> Remove;
        /// <summary>候補の子の役(候補 1 つにつき 8 個、-1 は子を置かない)。</summary>
        [ReadOnly]public NativeArray<sbyte> ChildRoles;
        /// <summary>重みの累積。添字は ((役 × 帯の数 + 帯) × 2 + 上下) × 規則の数 + 規則。</summary>
        [ReadOnly]public NativeArray<int> Cumulative;
        /// <summary>Whole の箱の表面を割る回数の上限(0 なら割らない)。</summary>
        public int SurfaceLevels;
        /// <summary>表面の割合(千分率)。添字は 帯 × 4 + (0 角・1 縁・2 面・3 溝)。</summary>
        [ReadOnly]public NativeArray<int> SurfaceRates;

        /// <summary>面の印(元の Whole の箱のどの面に接しているか)。bit 0 から -X・+X・-Y・+Y・-Z・+Z。</summary>
        public const int AllFaces=63;

        /// <summary>面の印 mask の箱の子 child(x が bit 0、y が bit 1、z が bit 2)が接する面の印。0 なら中身。</summary>
        public static int ChildSurface(int mask,int child){
            int side=((child&1)!=0?2:1)|(((child>>1)&1)!=0?8:4)|(((child>>2)&1)!=0?32:16);
            return mask&side;
        }

        /// <summary>
        /// 表面の子(分割数 level、面の印 mask は 0 でない)の外側の半分を削るか決める。削る面の印を返す(0 なら削らない)。
        /// 欠けは接する面の数(3 角・2 縁・1 面)で割合を選び、接する面すべての側を削る。
        /// 溝は 1 面だけに接する子で、面の中の軸ごとに、その軸の番号だけで決める(同じ列がそろって削られる)。
        /// </summary>
        public int SurfaceCut(ulong state,int level,long x,long y,long z,int mask){
            int band=math.min(level,BandCount-1);
            int count=math.countbits(mask);
            int rate=SurfaceRates[band*4+(count>=3?0:count==2?1:2)];
            ulong h=PcgHash.Hash(state,0x5C1FUL,(ulong)(uint)level,PcgHash.Bits(x),PcgHash.Bits(y),PcgHash.Bits(z));
            if(PcgHash.Below(h,1000)<rate){return mask;}
            int groove=SurfaceRates[band*4+3];
            if(count!=1||groove==0){return 0;}
            int axis=(mask&3)!=0?0:(mask&12)!=0?1:2;
            for(int u=0;u<3;u++){
                if(u==axis){continue;}
                long coordinate=u==0?x:u==1?y:z;
                ulong g=PcgHash.Hash(state,0x6E00UL,(ulong)(uint)level,(ulong)(uint)mask,(ulong)(uint)u,PcgHash.Bits(coordinate));
                if(PcgHash.Below(g,1000)<groove){return mask;}
            }
            return 0;
        }

        /// <summary>
        /// 役 role の箱 1 つを決める。Empty なら false。Whole なら true と whole=true。
        /// Split なら true と、子ごとの役(children の i 番目のバイトが子 i の役、<see cref="NoChild"/> は置かない)。
        /// </summary>
        public bool Decide(ulong state,int role,int level,long x,long y,long z,out bool whole,out ulong children){
            whole=false;children=ulong.MaxValue;
            ulong h=PcgHash.Hash(state,(ulong)(uint)role,(ulong)(uint)level,PcgHash.Bits(x),PcgHash.Bits(y),PcgHash.Bits(z));
            int band=math.min(level,BandCount-1);
            int row=((role*BandCount+band)*2+(int)(y&1))*RuleCount;
            int pick=PcgHash.Below(h,Cumulative[row+RuleCount-1]);
            int r=0;
            while(Cumulative[row+r]<=pick){r++;}
            var kind=(SubdivisionKind)Kind[r];
            if(kind==SubdivisionKind.Empty){return false;}
            if(kind==SubdivisionKind.Whole){whole=true;return true;}
            // 候補は、含める軸の番号だけから選ぶ(含めない軸の向きに並んだ箱は、同じ候補を選んで続く)。
            int key=Key[r];
            ulong hv=PcgHash.Hash(state,0xA5UL,(ulong)(uint)r,(ulong)(uint)level,
                PcgHash.Hash((key&1)!=0?PcgHash.Bits(x):0UL,(key&2)!=0?PcgHash.Bits(y):0UL,(key&4)!=0?PcgHash.Bits(z):0UL));
            int variant=VariantStart[r]+PcgHash.Below(hv,VariantCount[r]);
            ulong packed=0;int kept=0;
            for(int c=0;c<8;c++){
                sbyte childRole=ChildRoles[variant*8+c];
                ulong value=childRole<0?NoChild:(ulong)(byte)childRole;
                if(childRole>=0){kept++;}
                packed|=value<<(8*c);
            }
            ulong h2=PcgHash.Mix(h);
            for(int i=0;i<Remove[r]&&kept>1;i++){
                h2=PcgHash.Combine(h2,(ulong)i);
                int k=PcgHash.Below(h2,kept);
                for(int c=0;c<8;c++){
                    if(((packed>>(8*c))&0xFF)==NoChild){continue;}
                    if(k==0){packed|=(ulong)NoChild<<(8*c);kept--;break;}
                    k--;
                }
            }
            children=packed;
            return true;
        }

        /// <summary>children(<see cref="Decide"/> の出力)の子 index の役。置かないなら -1。</summary>
        public static int ChildRole(ulong children,int index){
            int value=(int)((children>>(8*index))&0xFF);
            return value==NoChild?-1:value;
        }

        /// <summary>Job が終わった後に手放す(Job を出したときに使う)。</summary>
        public JobHandle Dispose(JobHandle dependency){
            JobHandle h=Kind.Dispose(dependency);
            h=Key.Dispose(h);h=VariantStart.Dispose(h);h=VariantCount.Dispose(h);h=Remove.Dispose(h);h=ChildRoles.Dispose(h);
            h=Cumulative.Dispose(h);
            return SurfaceRates.Dispose(h);
        }

        public void Dispose(){
            if(Kind.IsCreated){Kind.Dispose();}
            if(Key.IsCreated){Key.Dispose();}
            if(VariantStart.IsCreated){VariantStart.Dispose();}
            if(VariantCount.IsCreated){VariantCount.Dispose();}
            if(Remove.IsCreated){Remove.Dispose();}
            if(ChildRoles.IsCreated){ChildRoles.Dispose();}
            if(Cumulative.IsCreated){Cumulative.Dispose();}
            if(SurfaceRates.IsCreated){SurfaceRates.Dispose();}
        }
    }
}
