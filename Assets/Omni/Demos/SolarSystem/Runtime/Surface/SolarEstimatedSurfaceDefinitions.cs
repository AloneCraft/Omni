using Omni.SolarSystem.Ephemeris;
namespace Omni.SolarSystem.Surface
{
    /// <summary>校正前の画像推定地表定義をPendingとして生成する。</summary>
    internal static class SolarEstimatedSurfaceDefinitions
    {
        internal static SolarSurfaceDefinition[] CreateAll() => new SolarSurfaceDefinition[]
        {
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Ariel, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 -2200.000 m は来歴のみ。
                ReferenceRadiusMeters=578900d, HeightMaximumMeters=14048.5d, HeightStepMeters=0.5f,
                HeightPackFormat="ariel-height-f{0}.otp", AlbedoPackFormat="ariel-albedo-f{0}.otp",
                PackMaximumLevel=3, AlbedoMaximumLevel=2, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.17411661486129057d, AlbedoSourceId="ariel-deshaded-1a5e0ff61743",
                EditorLocation="Build/SolarSurfaces/Ariel", PlayerLocation="StreamingAssets/SolarSurfaces/Ariel", WebLocation="../SolarSurfaces/Ariel",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. ariel-vtad: NASA Visualization Technology Applications and Development (VTAD), Ariel 3D model [NASA-Media-Guidelines]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Callisto, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 +0.000 m は来歴のみ。
                ReferenceRadiusMeters=2410300d, HeightMaximumMeters=98468d, HeightStepMeters=4f,
                HeightPackFormat="callisto-height-f{0}.otp", AlbedoPackFormat="callisto-albedo-f{0}.otp",
                PackMaximumLevel=5, AlbedoMaximumLevel=4, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.048885850699551973d, AlbedoSourceId="callisto-deshaded-9c8c4dc8b920",
                EditorLocation="Build/SolarSurfaces/Callisto", PlayerLocation="StreamingAssets/SolarSurfaces/Callisto", WebLocation="../SolarSurfaces/Callisto",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. callisto-vtad: NASA Visualization Technology Applications and Development (VTAD), Callisto 3D model [NASA-Media-Guidelines]; callisto-usgs-voyager-galileo-1km: USGS Astrogeology / NASA (Voyager, Galileo SSI), Callisto global mosaic 1km [US-Government-Work (USGS Astropedia; NASA mission data)]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Ceres, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 -17600.000 m は来歴のみ。
                ReferenceRadiusMeters=469700d, HeightMaximumMeters=12715d, HeightStepMeters=0.5f,
                HeightPackFormat="ceres-height-f{0}.otp", AlbedoPackFormat="ceres-albedo-f{0}.otp",
                PackMaximumLevel=4, AlbedoMaximumLevel=3, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.20944687106667978d, AlbedoSourceId="ceres-deshaded-3d53f6363337",
                EditorLocation="Build/SolarSurfaces/Ceres", PlayerLocation="StreamingAssets/SolarSurfaces/Ceres", WebLocation="../SolarSurfaces/Ceres",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. ceres-usgs-dawn-fc-20ppd: USGS Astrogeology / NASA/JPL-Caltech/UCLA/MPS/DLR/IDA (Dawn Framing Camera), Ceres global mosaic 20 pixels/degree [US-Government-Work (USGS Astropedia; NASA mission data)]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Charon, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 +0.000 m は来歴のみ。
                ReferenceRadiusMeters=606000d, HeightMaximumMeters=20864d, HeightStepMeters=1f,
                HeightPackFormat="charon-height-f{0}.otp", AlbedoPackFormat="charon-albedo-f{0}.otp",
                PackMaximumLevel=5, AlbedoMaximumLevel=4, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.22019993454497946d, AlbedoSourceId="charon-deshaded-d2f2c84a810f",
                EditorLocation="Build/SolarSurfaces/Charon", PlayerLocation="StreamingAssets/SolarSurfaces/Charon", WebLocation="../SolarSurfaces/Charon",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. charon-usgs-newhorizons-300m: USGS Astrogeology / NASA/JHUAPL/SwRI (New Horizons LORRI + MVIC), Charon global mosaic 300m [US-Government-Work (USGS Astropedia; NASA mission data)]; charon-nh-bond-albedo: NASA/JHUAPL/SwRI New Horizons LORRI; Buratti et al. 2017 (Icarus 287), PDS SBN pds4-nh_derived-v4.0 plutosystem_geophysics [NASA PDS public data (New Horizons derived data, PDS Small Bodies Node)]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Dione, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 -2000.000 m は来歴のみ。
                ReferenceRadiusMeters=561400d, HeightMaximumMeters=17208d, HeightStepMeters=1f,
                HeightPackFormat="dione-height-f{0}.otp", AlbedoPackFormat="dione-albedo-f{0}.otp",
                PackMaximumLevel=5, AlbedoMaximumLevel=4, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.24373814275930503d, AlbedoSourceId="dione-deshaded-875fb69b19fb",
                EditorLocation="Build/SolarSurfaces/Dione", PlayerLocation="StreamingAssets/SolarSurfaces/Dione", WebLocation="../SolarSurfaces/Dione",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. dione-usgs-cassini-voyager-154m: USGS Astrogeology / NASA (Cassini ISS, Voyager), Dione global mosaic 154m [US-Government-Work (USGS Astropedia; NASA mission data)]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Enceladus, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 -4500.000 m は来歴のみ。
                ReferenceRadiusMeters=252100d, HeightMaximumMeters=7495.5d, HeightStepMeters=0.5f,
                HeightPackFormat="enceladus-height-f{0}.otp", AlbedoPackFormat="enceladus-albedo-f{0}.otp",
                PackMaximumLevel=5, AlbedoMaximumLevel=4, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.15857443599382637d, AlbedoSourceId="enceladus-deshaded-c1ce1913d5be",
                EditorLocation="Build/SolarSurfaces/Enceladus", PlayerLocation="StreamingAssets/SolarSurfaces/Enceladus", WebLocation="../SolarSurfaces/Enceladus",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. enceladus-usgs-cassini-110m: USGS Astrogeology / NASA (Cassini ISS), Enceladus global mosaic 110m [US-Government-Work (USGS Astropedia; NASA mission data)]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Europa, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 -1800.000 m は来歴のみ。
                ReferenceRadiusMeters=1560800d, HeightMaximumMeters=8901d, HeightStepMeters=0.5f,
                HeightPackFormat="europa-height-f{0}.otp", AlbedoPackFormat="europa-albedo-f{0}.otp",
                PackMaximumLevel=5, AlbedoMaximumLevel=4, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.29761771231987083d, AlbedoSourceId="europa-deshaded-dfd760d0bab63326",
                EditorLocation="Build/SolarSurfaces/Europa", PlayerLocation="StreamingAssets/SolarSurfaces/Europa", WebLocation="../SolarSurfaces/Europa",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. europa-vtad: NASA Visualization Technology Applications and Development (VTAD), Europa 3D model [NASA-Media-Guidelines]; europa-usgs-voyager-galileo-500m: USGS Astrogeology / NASA (Voyager, Galileo SSI), Europa global mosaic 500m [US-Government-Work (USGS Astropedia; NASA mission data)]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Ganymede, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 +2900.000 m は来歴のみ。
                ReferenceRadiusMeters=2634100d, HeightMaximumMeters=102624d, HeightStepMeters=4f,
                HeightPackFormat="ganymede-height-f{0}.otp", AlbedoPackFormat="ganymede-albedo-f{0}.otp",
                PackMaximumLevel=5, AlbedoMaximumLevel=4, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.082675363598254545d, AlbedoSourceId="ganymede-deshaded-7a5496b4622d",
                EditorLocation="Build/SolarSurfaces/Ganymede", PlayerLocation="StreamingAssets/SolarSurfaces/Ganymede", WebLocation="../SolarSurfaces/Ganymede",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. ganymede-vtad: NASA Visualization Technology Applications and Development (VTAD), Ganymede 3D model [NASA-Media-Guidelines]; ganymede-usgs-voyager-galileo-1km: USGS Astrogeology / NASA (Voyager, Galileo SSI), Ganymede global mosaic 1km [US-Government-Work (USGS Astropedia; NASA mission data)]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Iapetus, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 -11200.000 m は来歴のみ。
                ReferenceRadiusMeters=734500d, HeightMaximumMeters=14385d, HeightStepMeters=0.5f,
                HeightPackFormat="iapetus-height-f{0}.otp", AlbedoPackFormat="iapetus-albedo-f{0}.otp",
                PackMaximumLevel=4, AlbedoMaximumLevel=3, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.2346258638689111d, AlbedoSourceId="iapetus-deshaded-7e1f07293235",
                EditorLocation="Build/SolarSurfaces/Iapetus", PlayerLocation="StreamingAssets/SolarSurfaces/Iapetus", WebLocation="../SolarSurfaces/Iapetus",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. iapetus-vtad: NASA Visualization Technology Applications and Development (VTAD), Iapetus 3D model [NASA-Media-Guidelines]; iapetus-usgs-cassini-voyager-783m: USGS Astrogeology / NASA (Cassini ISS, Voyager), Iapetus global mosaic 783m [US-Government-Work (USGS Astropedia; NASA mission data)]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Pluto, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 +0.000 m は来歴のみ。
                ReferenceRadiusMeters=1188300d, HeightMaximumMeters=49948d, HeightStepMeters=2f,
                HeightPackFormat="pluto-height-f{0}.otp", AlbedoPackFormat="pluto-albedo-f{0}.otp",
                PackMaximumLevel=5, AlbedoMaximumLevel=4, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.17007089122370969d, AlbedoSourceId="pluto-deshaded-7241e5567de5",
                EditorLocation="Build/SolarSurfaces/Pluto", PlayerLocation="StreamingAssets/SolarSurfaces/Pluto", WebLocation="../SolarSurfaces/Pluto",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. pluto-usgs-newhorizons-300m: USGS Astrogeology / NASA/JHUAPL/SwRI (New Horizons LORRI + MVIC), Pluto global mosaic 300m [US-Government-Work (USGS Astropedia; NASA mission data)]; pluto-nh-bond-albedo: NASA/JHUAPL/SwRI New Horizons LORRI; Buratti et al. 2017 (Icarus 287), PDS SBN pds4-nh_derived-v4.0 plutosystem_geophysics [NASA PDS public data (New Horizons derived data, PDS Small Bodies Node)]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Rhea, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 -1200.000 m は来歴のみ。
                ReferenceRadiusMeters=763800d, HeightMaximumMeters=15037.5d, HeightStepMeters=0.5f,
                HeightPackFormat="rhea-height-f{0}.otp", AlbedoPackFormat="rhea-albedo-f{0}.otp",
                PackMaximumLevel=5, AlbedoMaximumLevel=4, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.16356242092216397d, AlbedoSourceId="rhea-deshaded-86eea580d688",
                EditorLocation="Build/SolarSurfaces/Rhea", PlayerLocation="StreamingAssets/SolarSurfaces/Rhea", WebLocation="../SolarSurfaces/Rhea",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. rhea-usgs-cassini-voyager-417m: USGS Astrogeology / NASA (Cassini ISS, Voyager), Rhea global mosaic 417m [US-Government-Work (USGS Astropedia; NASA mission data)]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Tethys, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 -7300.000 m は来歴のみ。
                ReferenceRadiusMeters=531100d, HeightMaximumMeters=12602d, HeightStepMeters=0.5f,
                HeightPackFormat="tethys-height-f{0}.otp", AlbedoPackFormat="tethys-albedo-f{0}.otp",
                PackMaximumLevel=5, AlbedoMaximumLevel=4, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.21192701445564954d, AlbedoSourceId="tethys-deshaded-53ac9a12af8e",
                EditorLocation="Build/SolarSurfaces/Tethys", PlayerLocation="StreamingAssets/SolarSurfaces/Tethys", WebLocation="../SolarSurfaces/Tethys",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. tethys-usgs-cassini-293m: USGS Astrogeology / NASA (Cassini ISS), Tethys global mosaic 293m [US-Government-Work (USGS Astropedia; NASA mission data)]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Titania, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 +0.000 m は来歴のみ。
                ReferenceRadiusMeters=788900d, HeightMaximumMeters=17417d, HeightStepMeters=1f,
                HeightPackFormat="titania-height-f{0}.otp", AlbedoPackFormat="titania-albedo-f{0}.otp",
                PackMaximumLevel=3, AlbedoMaximumLevel=2, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.19650633032750331d, AlbedoSourceId="titania-deshaded-54702ce293b1",
                EditorLocation="Build/SolarSurfaces/Titania", PlayerLocation="StreamingAssets/SolarSurfaces/Titania", WebLocation="../SolarSurfaces/Titania",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. titania-vtad: NASA Visualization Technology Applications and Development (VTAD), Titania 3D model [NASA-Media-Guidelines]"
            },
            new SolarSurfaceDefinition
            {
                Body=SolarBody.Triton, Ready=false, LocalTerrain=false,
                // 元metadata基準球を保持する。IAU aとの差 +800.000 m は来歴のみ。
                ReferenceRadiusMeters=1353400d, HeightMaximumMeters=10222.5d, HeightStepMeters=0.5f,
                HeightPackFormat="triton-height-f{0}.otp", AlbedoPackFormat="triton-albedo-f{0}.otp",
                PackMaximumLevel=5, AlbedoMaximumLevel=4, MaximumLevel=26, TargetPixels=4f, TileCacheSlices=768,
                DetailAmplitudeMeters=0, DetailHurst=0.87, DetailSeed=0u, RegolithWavelengthMeters=1, RegolithAmplitudeMeters=0, RegolithHurst=0.8, MinimumWavelengthMeters=0.0026, RegolithSeed=0u,
                MeanAlbedo=0.23675784167490968d, AlbedoSourceId="triton-deshaded-833e0e2de9e4",
                EditorLocation="Build/SolarSurfaces/Triton", PlayerLocation="StreamingAssets/SolarSurfaces/Triton", WebLocation="../SolarSurfaces/Triton",
                Credits="ImageEstimated; assumed incidence 60 degrees; coverage Unknown; not measured or calibrated. triton-vtad: NASA Visualization Technology Applications and Development (VTAD), Triton 3D model [NASA-Media-Guidelines]; triton-usgs-voyager2-600m: USGS Astrogeology / NASA (Voyager 2), Triton global color mosaic 600m [US-Government-Work (USGS Astropedia; NASA mission data)]"
            },
        };
    }
}
