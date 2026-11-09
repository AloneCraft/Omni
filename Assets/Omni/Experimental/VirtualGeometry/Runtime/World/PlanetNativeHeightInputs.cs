namespace VirtualGeometry.World{
    public struct PlanetHeightNoiseOctave{public double Inverse,Amplitude;public uint Seed;}
    public struct PlanetHeightNoiseLayer{public double Radius;public int Start,Count,AffectsShading;}
    /// <summary>workerが作り終えた基底標高と不変の増幅係数。Native領域の所有はmainのleaseへ渡す。</summary>
    public sealed class PlanetNativeHeightInputs{
        public readonly double[] Heights,Shading;
        public readonly PlanetHeightNoiseLayer[] Layers;
        public readonly PlanetHeightNoiseOctave[] Octaves;
        public PlanetNativeHeightInputs(double[] heights,double[] shading,PlanetHeightNoiseLayer[] layers,PlanetHeightNoiseOctave[] octaves){this.Heights=heights;this.Shading=shading;this.Layers=layers;this.Octaves=octaves;}
    }
}
