using System;
using System.IO;

namespace Omni.Earth{
    /// <summary>
    /// 地域の細かい標高(焼いた "EDEM" 形式。Tools/EarthData/alps_bake.py が作る)。緯度経度の点の格子で、行は北から南、列は西から東。
    /// 点 (r, c) の緯度 = North − r × Step、経度 = West + c × Step(度)。高さ m = Offset + Scale × 値(uint16)。
    /// 読み込んだ後は変わらないので、複数のスレッドから読める。
    /// </summary>
    public sealed class EarthRegionDem{
        public const uint Magic=0x4D454445u; // "EDEM"
        public const uint Version=1;

        private readonly ushort[] values;

        public double North{get;}
        public double South{get;}
        public double West{get;}
        public double East{get;}
        public int Width{get;}
        public int Height{get;}
        /// <summary>点の間隔(度)。</summary>
        public double StepDegrees{get;}
        public float Offset{get;}
        public float Scale{get;}

        private EarthRegionDem(double north,double south,double west,double east,int width,int height,double stepDegrees,float offset,float scale,ushort[] values){
            this.North=north;this.South=south;this.West=west;this.East=east;this.Width=width;this.Height=height;
            this.StepDegrees=stepDegrees;this.Offset=offset;this.Scale=scale;this.values=values;
        }

        /// <summary>焼いたバイト列を読む。形が合わなければ例外(壊れたデータで描かない)。</summary>
        public static EarthRegionDem Read(byte[] bytes){
            if(bytes==null){throw new ArgumentNullException(nameof(bytes));}
            using var reader=new BinaryReader(new MemoryStream(bytes,false));
            if(reader.ReadUInt32()!=Magic){throw new InvalidDataException("EDEM の形式ではありません。");}
            uint version=reader.ReadUInt32();
            if(version!=Version){throw new InvalidDataException("EDEM の版が違います: "+version);}
            double north=reader.ReadDouble(),south=reader.ReadDouble(),west=reader.ReadDouble(),east=reader.ReadDouble();
            uint width=reader.ReadUInt32(),height=reader.ReadUInt32();
            double stepArcSeconds=reader.ReadDouble();
            float offset=reader.ReadSingle(),scale=reader.ReadSingle();
            double step=stepArcSeconds/3600.0;
            if(width<2||height<2||!(step>0)||!(scale>0)){throw new InvalidDataException("EDEM の大きさが不正です。");}
            // 端の点を含む格子なので、範囲 = (点の数 − 1) × 間隔
            if(Math.Abs((north-south)-(height-1)*step)>step*1e-3||Math.Abs((east-west)-(width-1)*step)>step*1e-3){
                throw new InvalidDataException("EDEM の範囲と点の数が合いません。");
            }
            long count=(long)width*height;
            if(reader.BaseStream.Length-reader.BaseStream.Position!=count*2){throw new InvalidDataException("EDEM の値の数が合いません。");}
            if(!BitConverter.IsLittleEndian){throw new PlatformNotSupportedException("ビッグエンディアンには対応していません。");}
            var values=new ushort[count];
            Buffer.BlockCopy(bytes,(int)reader.BaseStream.Position,values,0,(int)(count*2));
            return new EarthRegionDem(north,south,west,east,(int)width,(int)height,step,offset,scale,values);
        }

        /// <summary>
        /// GPU の高さの画像(R16、線形、mip なし、端で止める)。画素 (c, r) は点 (r, c)。シェーダーは v = (r + 0.5) / Height で読む(行 0 が北)。
        /// 高さ m = Offset + Scale × 65535 × 読んだ値。
        /// </summary>
        public UnityEngine.Texture2D CreateHeightTexture(string name){
            var texture=new UnityEngine.Texture2D(this.Width,this.Height,UnityEngine.TextureFormat.R16,false,true){
                name=name,wrapMode=UnityEngine.TextureWrapMode.Clamp,filterMode=UnityEngine.FilterMode.Bilinear,hideFlags=UnityEngine.HideFlags.DontSave};
            texture.SetPixelData(this.values,0);
            texture.Apply(false,true);
            return texture;
        }

        /// <summary>点 (r, c) の高さ(m)。</summary>
        public double At(int row,int column)=>this.Offset+this.Scale*this.values[(long)row*this.Width+column];

        /// <summary>緯度経度が格子の範囲の中か。</summary>
        public bool Contains(double latitudeDegrees,double longitudeDegrees)=>
            latitudeDegrees>=this.South&&latitudeDegrees<=this.North&&longitudeDegrees>=this.West&&longitudeDegrees<=this.East;

        /// <summary>緯度経度(度)の高さ(m、双一次補間)。範囲の外なら false。</summary>
        public bool TrySample(double latitudeDegrees,double longitudeDegrees,out double meters){
            meters=0;
            if(!this.Contains(latitudeDegrees,longitudeDegrees)){return false;}
            double fr=(this.North-latitudeDegrees)/this.StepDegrees,fc=(longitudeDegrees-this.West)/this.StepDegrees;
            int r=Math.Min((int)Math.Floor(fr),this.Height-2),c=Math.Min((int)Math.Floor(fc),this.Width-2);
            double tr=fr-r,tc=fc-c;
            double top=this.At(r,c)+(this.At(r,c+1)-this.At(r,c))*tc;
            double bottom=this.At(r+1,c)+(this.At(r+1,c+1)-this.At(r+1,c))*tc;
            meters=top+(bottom-top)*tr;
            return true;
        }

        /// <summary>地球の単位方向(<see cref="EarthDefinition"/> の向き)の高さ(m)。範囲の外なら false。</summary>
        public bool TrySample(double x,double y,double z,out double meters){
            EarthRegionMath.LatitudeLongitude(x,y,z,out double latitude,out double longitude);
            return this.TrySample(latitude,longitude,out meters);
        }
    }

    /// <summary>地域データの緯度経度の換算(<see cref="EarthDefinition"/> と同じ向き: 緯度 = asin(y)、経度 = atan2(z, x))。</summary>
    public static class EarthRegionMath{
        public static void LatitudeLongitude(double x,double y,double z,out double latitudeDegrees,out double longitudeDegrees){
            latitudeDegrees=Math.Asin(Math.Clamp(y,-1.0,1.0))*(180.0/Math.PI);
            longitudeDegrees=Math.Atan2(z,x)*(180.0/Math.PI);
        }
    }
}
