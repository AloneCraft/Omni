using System;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;

namespace Omni.SolarSystem.Candidate{
    /// <summary>
    /// SolarSystem の Europa 一天体を既存 pack 経路へ載せる、焼成用の未受入定義。
    /// payload 検査結果から境界値を渡す。現段階で推定値を科学的DEMとして登録しない。
    /// </summary>
    public static class SolarEuropaPendingDefinition{
        public const string HeightSourceId="europa-image-estimated-photoclinometry-v1";
        public const string AlbedoSourceId="europa-deshaded-dfd760d0bab63326";
        public const string Evidence="ImageEstimated";

        /// <summary>
        /// 検証済み格子の上界(m)、量子化刻み(m)、線形色平均を受け、焼成専用の定義を作る。
        /// Ready は必ず false。実行時登録は同一入力のpack/描画/接地受入後に別パッチで行う。
        /// </summary>
        public static SolarSurfaceDefinition Create(double maximumAbsoluteHeightMeters,float stepMeters,double meanLinearAlbedo,int heightLevel=0,int albedoLevel=0){
            if(!(maximumAbsoluteHeightMeters>0)||maximumAbsoluteHeightMeters>=1560800||double.IsInfinity(maximumAbsoluteHeightMeters)){
                throw new ArgumentOutOfRangeException(nameof(maximumAbsoluteHeightMeters));
            }
            if(!(stepMeters>0)||float.IsInfinity(stepMeters)||maximumAbsoluteHeightMeters>32767.0*stepMeters){
                throw new ArgumentOutOfRangeException(nameof(stepMeters));
            }
            if(!(meanLinearAlbedo>0&&meanLinearAlbedo<=1)){
                throw new ArgumentOutOfRangeException(nameof(meanLinearAlbedo));
            }
            if(heightLevel<0||heightLevel>5){throw new ArgumentOutOfRangeException(nameof(heightLevel));}
            if(albedoLevel<0||albedoLevel>4){throw new ArgumentOutOfRangeException(nameof(albedoLevel));}
            return new SolarSurfaceDefinition{
                Body=SolarBody.Europa,Ready=false,LocalTerrain=false,
                ReferenceRadiusMeters=1560800,HeightMaximumMeters=maximumAbsoluteHeightMeters,HeightStepMeters=stepMeters,
                HeightPackFormat="europa-height-f{0}.otp",AlbedoPackFormat="europa-albedo-f{0}.otp",
                AlbedoSourceId=AlbedoSourceId,PackMaximumLevel=heightLevel,AlbedoMaximumLevel=albedoLevel,
                MaximumLevel=26,TargetPixels=4f,TileCacheSlices=768,MeanAlbedo=meanLinearAlbedo,
                // 一bodyの入力接続をまず観測する。追加手続き細部の振幅は別途受入する。
                DetailAmplitudeMeters=0,DetailHurst=.87,DetailSeed=0,
                RegolithWavelengthMeters=1,RegolithAmplitudeMeters=0,RegolithHurst=.8,MinimumWavelengthMeters=.0026,RegolithSeed=0,
                EditorLocation="Build/SolarSurfaces/Europa",PlayerLocation="StreamingAssets/SolarSurfaces/Europa",WebLocation="../SolarSurfaces/Europa",
                Credits="Europa: USGS Astrogeology / NASA Voyager and Galileo SSI global mosaic; NASA VTAD colour. Height is image-estimated local photoclinometry, assumes 60-degree incidence; not measured topography. Unobserved coverage is unverified.",
            };
        }
    }
}
