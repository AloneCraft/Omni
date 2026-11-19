using System;
using Omni.Earth;
using UnityEngine;
using VirtualGeometry.World;

namespace Omni.SolarSystem.Surface{
    /// <summary>
    /// SolarSystem の地球の地面の高さを、デモ共通の地球(Demos/Shared/Earth)の高さにする供給元(<see cref="ISolarEarthHeightFactory"/>)。
    /// 標高の格子(GEBCO)に格子より短い起伏を足し(<see cref="EarthReliefHeightProvider"/>)、アルプス(北緯 45〜48・東経 6〜12)の中は
    /// 実在の標高(<see cref="EarthRegionalHeightProvider"/>)へなめらかに混ぜる。降りる場所の周りの侵食(GPU の計算)は含めない
    /// (<see cref="ISolarEarthHeightFactory.Create"/> は別スレッドから呼ばれ、GPU を使えない)。
    /// 資産(TextAsset)はメインスレッドで <see cref="Capture"/> が読み、<see cref="ISolarEarthHeightFactory.Create"/> は読んだバイトだけを使う
    /// (TextAsset は別スレッドから読めない)。
    /// </summary>
    public sealed class SolarSharedEarthHeights:ISolarEarthHeightFactory{
        private readonly float[] baseHeights;
        private readonly int width,rows;
        private readonly byte[] coarse,fine,lakes,rivers;

        private SolarSharedEarthHeights(float[] baseHeights,int width,int rows,byte[] coarse,byte[] fine,byte[] lakes,byte[] rivers){
            this.baseHeights=baseHeights;this.width=width;this.rows=rows;this.coarse=coarse;this.fine=fine;this.lakes=lakes;this.rivers=rivers;
        }

        /// <summary>
        /// 資産のバイトを読んで供給元を作る(メインスレッド)。標高が合わなければ null(既定の GEBCO08 に戻る)。
        /// regionCoarse が null なら、アルプスの実在の標高を混ぜない(標高の格子と起伏だけ)。
        /// </summary>
        public static SolarSharedEarthHeights Capture(TextAsset baseHeight,TextAsset regionCoarse,TextAsset regionFine,TextAsset regionLakes,TextAsset regionRivers){
            if(baseHeight==null){return null;}
            byte[] bytes=baseHeight.bytes;
            if(bytes.Length!=(long)EarthDefinition.HeightWidth*EarthDefinition.HeightRows*sizeof(float)){return null;}
            var heights=new float[EarthDefinition.HeightWidth*EarthDefinition.HeightRows];
            Buffer.BlockCopy(bytes,0,heights,0,bytes.Length);
            return new SolarSharedEarthHeights(heights,EarthDefinition.HeightWidth,EarthDefinition.HeightRows,
                regionCoarse!=null?regionCoarse.bytes:null,regionFine!=null?regionFine.bytes:null,
                regionLakes!=null?regionLakes.bytes:null,regionRivers!=null?regionRivers.bytes:null);
        }

        public IThreadSafePlanetHeightProvider Create(double radiusMeters,Func<bool> cancel){
            // 半径が地球の定義と違えば、この高さは使えない(高さと形の半径がずれる)
            if(Math.Abs(radiusMeters-EarthDefinition.RadiusMeters)>1.0){return null;}
            var relief=new EarthReliefHeightProvider(new PlanetEquirectangularHeightProvider(this.baseHeights,this.width,this.rows,EarthDefinition.RadiusMeters));
            if(this.coarse==null){return relief;}
            if(cancel!=null&&cancel()){return null;}
            EarthRegionDem coarseDem=EarthRegionDem.Read(this.coarse);
            EarthRegionWaterMask water=this.lakes!=null||this.rivers!=null
                ?new EarthRegionWaterMask(coarseDem,this.lakes!=null?EarthRegionLakes.Read(this.lakes):null,this.rivers!=null?EarthRegionRivers.Read(this.rivers):null)
                :null;
            return new EarthRegionalHeightProvider(relief,coarseDem,this.fine!=null?EarthRegionDem.Read(this.fine):null,water);
        }
    }
}
