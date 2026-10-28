using System;
using System.IO;
using System.Text;

namespace Omni.SolarSystem.Ephemeris{
    /// <summary>小天体データ（Data/MinorBodies.bytes、SMB1形式）に保存する種類。</summary>
    public enum SolarMinorBodyKind:byte{
        Moon=0,
        DwarfPlanet=1,
        MainBelt=2,
        Trojan=3,
        TransNeptunian=4,
        Centaur=5,
        NearEarth=6,
        Other=7,
    }

    /// <summary>
    /// 小天体の表（Data/MinorBodies.bytes、形式 "SMB1"）。詳しく描く 29 天体（<see cref="SolarBody"/>）以外の
    /// 全衛星（JPL SSD の平均要素）・準惑星・小惑星（絶対等級 H &lt; 14.4）・TNO（JPL SBDB の接触軌道要素）。
    /// 位置は J2000 の黄道座標（メートル）で、元期の要素からケプラー運動で求めます（摂動は入れない。衛星だけ近点・昇交点の歳差を入れる）。
    /// 衛星の要素は親（惑星か冥王星）の中心から、それ以外は太陽中心です。
    /// </summary>
    public sealed class SolarMinorBodyTable{
        public const int FlagEstimatedRadius=1;
        /// <summary>親が小天体の表の行であることを示す値の下限（親 = 値 − この値）。これ未満は <see cref="SolarBody"/>、−1 は太陽。</summary>
        public const int MinorParentBase=1000;

        public readonly struct Row{
            public readonly SolarMinorBodyKind Kind;
            public readonly int Flags;
            /// <summary>−1 太陽、0..<see cref="MinorParentBase"/>−1 は <see cref="SolarBody"/>、それ以上は小天体の行 + <see cref="MinorParentBase"/>。</summary>
            public readonly int Parent;
            public readonly double SemiMajorAxis,Eccentricity,Inclination,AscendingNode,ArgumentOfPeriapsis,MeanAnomalyAtJ2000,MeanMotion,PeriapsisRate,NodeRate;
            /// <summary>基準面の x 軸（昇交点の原点）と極（黄道座標の単位ベクトル）。黄道面なら (1,0,0) と (0,0,1)。</summary>
            public readonly Double3 FrameX,FrameZ;
            public readonly double Radius,Albedo,AbsoluteMagnitude;
            public readonly string Name;
            internal Row(SolarMinorBodyKind kind,int flags,int parent,double[] elements,Double3 frameX,Double3 frameZ,double radius,double albedo,double h,string name)
                :this(kind,flags,parent,elements,0,frameX,frameZ,radius,albedo,h,name){}
            internal Row(SolarMinorBodyKind kind,int flags,int parent,double[] elements,int offset,Double3 frameX,Double3 frameZ,double radius,double albedo,double h,string name){
                this.Kind=kind;this.Flags=flags;this.Parent=parent;
                this.SemiMajorAxis=elements[offset];this.Eccentricity=elements[offset+1];this.Inclination=elements[offset+2];this.AscendingNode=elements[offset+3];
                this.ArgumentOfPeriapsis=elements[offset+4];this.MeanAnomalyAtJ2000=elements[offset+5];this.MeanMotion=elements[offset+6];this.PeriapsisRate=elements[offset+7];this.NodeRate=elements[offset+8];
                this.FrameX=frameX;this.FrameZ=frameZ;this.Radius=radius;this.Albedo=albedo;this.AbsoluteMagnitude=h;this.Name=name;
            }
            public bool HasEstimatedRadius=>(this.Flags&FlagEstimatedRadius)!=0;
            public bool IsMoon=>this.Kind==SolarMinorBodyKind.Moon;
        }

        private readonly Row[] m_Rows;
        public int Count=>this.m_Rows.Length;
        public Row this[int index]=>this.m_Rows[index];

        private SolarMinorBodyTable(Row[] rows){this.m_Rows=rows;}

        /// <summary>MinorBodies.bytes を読みます。形式が違えば例外にします。</summary>
        public static SolarMinorBodyTable Read(byte[] data){
            if(data==null){throw new ArgumentNullException(nameof(data));}
            using var stream=new MemoryStream(data,false);
            using var reader=new BinaryReader(stream,Encoding.UTF8);
            if(Encoding.ASCII.GetString(reader.ReadBytes(4))!="SMB1"){throw new InvalidDataException("MinorBodies.bytes の形式が SMB1 ではありません。");}
            int version=reader.ReadInt32();
            if(version!=1){throw new InvalidDataException("MinorBodies.bytes の版 "+version+" は読めません。");}
            int count=reader.ReadInt32();
            if(count<0||count>1000000){throw new InvalidDataException("MinorBodies.bytes の天体数が不正です: "+count);}
            // 切断された入力の宣言行数だけで大きな一時配列を確保しない（ヘッダ12、固定行120、名前長4バイト）。
            if(12L+count*120L+4>data.LongLength){throw new EndOfStreamException();}
            var kinds=new byte[count];var flags=new byte[count];var nameOffsets=new uint[count];var parents=new int[count];
            var elements=new double[count*9];var frames=new Double3[count*2];var physical=new double[count*3];
            for(int i=0;i<count;i++){
                kinds[i]=reader.ReadByte();flags[i]=reader.ReadByte();reader.ReadInt16();nameOffsets[i]=reader.ReadUInt32();parents[i]=reader.ReadInt32();
                for(int k=0;k<9;k++){elements[i*9+k]=reader.ReadDouble();}
                frames[i*2]=new Double3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                frames[i*2+1]=new Double3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                for(int k=0;k<3;k++){physical[i*3+k]=reader.ReadSingle();}
            }
            int nameLength=reader.ReadInt32();
            byte[] names=reader.ReadBytes(nameLength);
            if(names.Length!=nameLength){throw new InvalidDataException("MinorBodies.bytes の名前の表が途中で切れています。");}
            var rows=new Row[count];
            for(int i=0;i<count;i++){
                int offset=(int)nameOffsets[i];
                int length=names[offset]|(names[offset+1]<<8);
                string name=Encoding.UTF8.GetString(names,offset+2,length);
                rows[i]=new Row((SolarMinorBodyKind)kinds[i],flags[i],parents[i],elements,i*9,frames[i*2].Normalized,frames[i*2+1].Normalized,physical[i*3],physical[i*3+1],physical[i*3+2],name);
            }
            return new SolarMinorBodyTable(rows);
        }

        /// <summary>J2000.0 からの経過秒 <paramref name="ttSeconds"/> の平均近点角（0..2π）。</summary>
        public static double MeanAnomaly(in Row row,double ttSeconds){
            double m=(row.MeanAnomalyAtJ2000+row.MeanMotion*ttSeconds)%(2*Math.PI);
            return m<0?m+2*Math.PI:m;
        }

        /// <summary>
        /// 時刻 <paramref name="ttSeconds"/> の軌道の楕円（黄道座標、親の中心から）。楕円上の点は Center + AxisA cos E + AxisB sin E（E は離心近点角）。
        /// </summary>
        public static void Ellipse(in Row row,double ttSeconds,out Double3 center,out Double3 axisA,out Double3 axisB){
            double node=row.AscendingNode+row.NodeRate*ttSeconds;
            double peri=row.ArgumentOfPeriapsis+row.PeriapsisRate*ttSeconds;
            double cO=Math.Cos(node),sO=Math.Sin(node),ci=Math.Cos(row.Inclination),si=Math.Sin(row.Inclination),cw=Math.Cos(peri),sw=Math.Sin(peri);
            // 近点の向き P と、軌道面内で 90° 進んだ向き Q（基準面の座標）。
            var p=new Double3(cO*cw-sO*sw*ci,sO*cw+cO*sw*ci,sw*si);
            var q=new Double3(-cO*sw-sO*cw*ci,-sO*sw+cO*cw*ci,cw*si);
            Double3 fy=Double3.Cross(row.FrameZ,row.FrameX);
            Double3 P=row.FrameX*p.X+fy*p.Y+row.FrameZ*p.Z;
            Double3 Q=row.FrameX*q.X+fy*q.Y+row.FrameZ*q.Z;
            double a=row.SemiMajorAxis,e=row.Eccentricity,b=a*Math.Sqrt(Math.Max(0,1-e*e));
            center=P*(-a*e);axisA=P*a;axisB=Q*b;
        }

        /// <summary>時刻 <paramref name="ttSeconds"/> の位置（黄道座標、メートル、親の中心から）。</summary>
        public static Double3 Position(in Row row,double ttSeconds){
            Ellipse(row,ttSeconds,out Double3 center,out Double3 axisA,out Double3 axisB);
            double anomaly=KeplerSolver.SolveEccentricAnomaly(MeanAnomaly(row,ttSeconds),row.Eccentricity);
            return center+axisA*Math.Cos(anomaly)+axisB*Math.Sin(anomaly);
        }
    }
}
