using System;
namespace VirtualGeometry.World{
    /// <summary>main threadの選択用。取得やdecodeを行わず、現在保証できる高さの範囲だけを返す。</summary>
    public interface IPlanetHeightBoundsSource{
        bool TryGetHeightRange(in PlanetCellFrame frame,double spacing,out double minimum,out double maximum);
    }
    public interface IPlanetCellHeightBoundsSource{
        PlanetCellHeightStatus GetHeightRange(in PlanetCellKey key,int gridQuads,out double minimum,out double maximum);
    }
    public delegate bool PlanetHeightRangeProvider(in PlanetCellFrame frame,out double minimum,out double maximum);
    public static class PlanetHeightBounds{
        // 既存selectorの角度の保守的上限。等角cube写像の最大0.816倍を0.85倍で囲う。
        public static double AngularRadius(int level)=>Math.PI*.5*Math.Pow(2,-level)*.85;
        public static bool Valid(double minimum,double maximum)=>double.IsFinite(minimum)&&double.IsFinite(maximum)&&minimum<=maximum;
    }
    public sealed partial class PlanetAmplifiedHeightProvider:IPlanetHeightBoundsSource{
        private readonly System.Collections.Generic.Dictionary<(PlanetCellKey,double),(double,double)> heightRanges=new System.Collections.Generic.Dictionary<(PlanetCellKey,double),(double,double)>();
        public bool TryGetHeightRange(in PlanetCellFrame frame,double spacing,out double minimum,out double maximum){
            minimum=maximum=0;var cacheKey=(frame.Key,spacing);if(this.heightRanges.TryGetValue(cacheKey,out var cached)){minimum=cached.Item1;maximum=cached.Item2;return true;}
            if(!(this.basis is IPlanetHeightBoundsSource source)||!source.TryGetHeightRange(in frame,spacing,out double low,out double high))return false;
            PlanetCellMeshBuilder.CenterDirection(in frame,out double x,out double y,out double z);double center=this.DetailMeters(x,y,z,spacing),amplitude=0,slope=0;
            for(int k=0;k<this.octaves;k++){double a=BandWeight(this.wavelengths[k],spacing)*this.amplitudes[k];amplitude+=a;slope+=a/this.wavelengths[k];}
            // 各軸の微分は |gradient|<=1 + fade'<=1.875 * corner差<=4 で8.5以下。normはsqrt(3)*8.5<15。
            double chord=2*this.radius*Math.Sin(Math.Min(Math.PI,PlanetHeightBounds.AngularRadius(frame.Key.Level))*.5);
            double variation=15*slope*(chord+this.radius*1e-14),padding=1e-6+Math.Abs(center)*1e-12;
            minimum=low+Math.Max(-amplitude,center-variation)-padding;maximum=high+Math.Min(amplitude,center+variation)+padding;
            if(!PlanetHeightBounds.Valid(minimum,maximum))return false;
            if(this.heightRanges.Count>=8192)this.heightRanges.Clear();this.heightRanges[cacheKey]=(minimum,maximum);return true;
        }
    }
    public partial class PlanetNoiseShadingSource:IPlanetHeightBoundsSource{
        public bool TryGetHeightRange(in PlanetCellFrame frame,double spacing,out double minimum,out double maximum){minimum=maximum=0;return this.geometry is IPlanetHeightBoundsSource source&&source.TryGetHeightRange(in frame,spacing,out minimum,out maximum);}
    }
}
