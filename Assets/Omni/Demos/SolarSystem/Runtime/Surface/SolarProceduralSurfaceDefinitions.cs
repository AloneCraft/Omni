using Omni.SolarSystem.Ephemeris;
using VirtualGeometry.World;
namespace Omni.SolarSystem.Surface
{
    /// <summary>既存全球画像へ手続き推定地形を結ぶ未受入5体の定義候補。</summary>
    internal static class SolarProceduralSurfaceDefinitions
    {
        /// <summary>Io/Titan/Miranda/Umbriel/Oberonの未受入定義を作る。</summary>
        internal static SolarSurfaceDefinition[] CreateAll() => new SolarSurfaceDefinition[]
        {
            Create(SolarBody.Io, "io-usgs-galileo-clrmerge-1km: USGS Astrogeology / NASA (Galileo SSI), Io Galileo SSI Global Color Merge Mosaic 1km [US-Government-Work (USGS Astropedia; NASA mission data)]; io-vtad: NASA Visualization Technology Applications and Development (VTAD), Io 3D model [NASA-Media-Guidelines]"),
            Create(SolarBody.Titan, "titan-cassini-iss-pia22770: NASA/JPL-Caltech/Univ. Arizona (Cassini ISS), PIA22770 'Titan Mosaic: The Surface Under the Haze' [NASA/JPL image use policy (Photojournal): free use with credit]; titan-vtad: NASA Visualization Technology Applications and Development (VTAD), Titan 3D model [NASA-Media-Guidelines]"),
            Create(SolarBody.Miranda, "miranda-vtad: NASA Visualization Technology Applications and Development (VTAD), Miranda 3D model [NASA-Media-Guidelines]"),
            Create(SolarBody.Umbriel, "umbriel-vtad: NASA Visualization Technology Applications and Development (VTAD), Umbriel 3D model [NASA-Media-Guidelines]"),
            Create(SolarBody.Oberon, "oberon-vtad: NASA Visualization Technology Applications and Development (VTAD), Oberon 3D model [NASA-Media-Guidelines]"),
        };

        private static SolarSurfaceDefinition Create(SolarBody body, string credits)
        {
            // enum IDは再現性用の安定seed。実測・地質由来ではない。
            uint seed = unchecked((uint)(int)body);
            // 手続き地形の基準球には IAU の赤道半径を使う。
            double radius = SolarSystemEphemeris.RadiiMeters(body).X;
            var provider = new PlanetAmplifiedHeightProvider(new SolarLevelHeight(), radius, 200000, 1800, 0.87, 0.1, seed);
            return new SolarSurfaceDefinition
            {
                Body = body, Ready = false, LocalTerrain = true, ReferenceRadiusMeters = radius,
                // 既存providerから得る保守的な振幅上界。実測標高ではない。
                HeightMaximumMeters = provider.MaximumAbsoluteHeightMeters,
                MaximumLevel = 26, TargetPixels = 4f, TileCacheSlices = 768,
                DetailAmplitudeMeters = 1800, DetailHurst = 0.87, DetailSeed = seed, MinimumWavelengthMeters = 0.1,
                // LocalTerrainは既存Material._BaseMapを使うため、新規albedo pack/source IDを作らない。
                MeanAlbedo = Omni.SolarSystem.SolarSystemExposure.MeanAlbedo(body),
                Credits = "ProceduralEstimated; relief is a procedural estimate, not measured topography. " + credits
            };
        }
    }
}
