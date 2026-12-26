using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Omni.Earth{
    /// <summary>
    /// 地域の川(焼いた "ERIV" 形式。Tools/EarthData/alps_bake.py が作る)。元の HydroRIVERS は配布の条件が合わないので、データは同梱しない。
    /// 区間ごとに、下流の区間の番号、Strahler の次数、平均流量、頂点(緯度経度と水面の高さ)を持つ。
    /// 頂点は上流から下流の順で、水面の高さは下流へ向かって増えない(範囲の外の頂点は NaN)。
    /// </summary>
    public sealed class EarthRegionRivers{
        public const uint Magic=0x56495245u; // "ERIV"
        public const uint Version=1;

        public readonly struct Vertex{
            public readonly double Latitude,Longitude;
            /// <summary>水面の高さ(m)。範囲の外なら NaN。</summary>
            public readonly float Surface;
            public Vertex(double latitude,double longitude,float surface){this.Latitude=latitude;this.Longitude=longitude;this.Surface=surface;}
        }

        public sealed class Reach{
            public uint Id,NextDown;
            public byte Order;
            public float DischargeCms,UplandKm2;
            public Vertex[] Vertices;
        }

        public IReadOnlyList<Reach> Reaches{get;}

        private EarthRegionRivers(List<Reach> reaches){this.Reaches=reaches;}

        public static EarthRegionRivers Read(byte[] bytes){
            using var reader=new BinaryReader(new MemoryStream(bytes??throw new ArgumentNullException(nameof(bytes)),false));
            EarthRegionFormat.Header(reader,Magic,Version,"ERIV");
            uint count=reader.ReadUInt32();
            var reaches=new List<Reach>((int)count);
            for(uint i=0;i<count;i++){
                var reach=new Reach{Id=reader.ReadUInt32(),NextDown=reader.ReadUInt32(),Order=reader.ReadByte()};
                reader.ReadBytes(3);
                reach.DischargeCms=reader.ReadSingle();reach.UplandKm2=reader.ReadSingle();
                uint vertices=reader.ReadUInt32();
                reach.Vertices=new Vertex[vertices];
                for(uint v=0;v<vertices;v++){
                    double latitude=reader.ReadInt32()*1e-7,longitude=reader.ReadInt32()*1e-7;
                    reach.Vertices[v]=new Vertex(latitude,longitude,reader.ReadSingle());
                }
                reaches.Add(reach);
            }
            EarthRegionFormat.End(reader,"ERIV");
            return new EarthRegionRivers(reaches);
        }
    }

    /// <summary>地域の湖(焼いた "ELAK" 形式。HydroLAKES から作る)。湖面の高さは、湖の内側の細かい標高の中央値。</summary>
    public sealed class EarthRegionLakes{
        public const uint Magic=0x4B414C45u; // "ELAK"
        public const uint Version=1;

        public sealed class Lake{
            public uint Id;
            public float Surface,AreaKm2;
            public string Name;
            /// <summary>輪ごとの頂点(緯度・経度、度)。最初の輪が外周。</summary>
            public (double Latitude,double Longitude)[][] Rings;
        }

        public IReadOnlyList<Lake> Lakes{get;}

        private EarthRegionLakes(List<Lake> lakes){this.Lakes=lakes;}

        public static EarthRegionLakes Read(byte[] bytes){
            using var reader=new BinaryReader(new MemoryStream(bytes??throw new ArgumentNullException(nameof(bytes)),false));
            EarthRegionFormat.Header(reader,Magic,Version,"ELAK");
            uint count=reader.ReadUInt32();
            var lakes=new List<Lake>((int)count);
            for(uint i=0;i<count;i++){
                var lake=new Lake{Id=reader.ReadUInt32(),Surface=reader.ReadSingle(),AreaKm2=reader.ReadSingle()};
                ushort nameLength=reader.ReadUInt16();
                lake.Name=Encoding.UTF8.GetString(reader.ReadBytes(nameLength));
                uint rings=reader.ReadUInt32();
                lake.Rings=new (double,double)[rings][];
                for(uint r=0;r<rings;r++){
                    uint vertices=reader.ReadUInt32();
                    var ring=new (double,double)[vertices];
                    for(uint v=0;v<vertices;v++){ring[v]=(reader.ReadInt32()*1e-7,reader.ReadInt32()*1e-7);}
                    lake.Rings[r]=ring;
                }
                lakes.Add(lake);
            }
            EarthRegionFormat.End(reader,"ELAK");
            return new EarthRegionLakes(lakes);
        }

        /// <summary>点(緯度・経度)が湖の内側か(外周の内側で、穴の外側。偶奇の規則)。</summary>
        public static bool Contains(Lake lake,double latitude,double longitude){
            bool inside=false;
            foreach(var ring in lake.Rings){
                for(int i=0,j=ring.Length-1;i<ring.Length;j=i++){
                    var a=ring[i];var b=ring[j];
                    if((a.Latitude>latitude)!=(b.Latitude>latitude)&&
                       longitude<(b.Longitude-a.Longitude)*(latitude-a.Latitude)/(b.Latitude-a.Latitude)+a.Longitude){inside=!inside;}
                }
            }
            return inside;
        }
    }

    internal static class EarthRegionFormat{
        public static void Header(BinaryReader reader,uint magic,uint version,string name){
            if(reader.ReadUInt32()!=magic){throw new InvalidDataException(name+" の形式ではありません。");}
            uint read=reader.ReadUInt32();
            if(read!=version){throw new InvalidDataException(name+" の版が違います: "+read);}
        }

        public static void End(BinaryReader reader,string name){
            if(reader.BaseStream.Position!=reader.BaseStream.Length){throw new InvalidDataException(name+" の末尾に余りがあります。");}
        }
    }
}
