using System;
namespace Omni.SolarSystem.Surface{
    /// <summary>同条件on/offのRGB差。既存Europa画像比較と同じ差12を使用する。</summary>
    public static class SolarSurfaceContribution{
        public static bool Changed(byte ar,byte ag,byte ab,byte br,byte bg,byte bb)=>Math.Abs(ar-br)+Math.Abs(ag-bg)+Math.Abs(ab-bb)>=12;
    }
}
