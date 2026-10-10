using System;
using System.Globalization;
using Omni.Celestial;
using Omni.Core;

namespace Omni.Galaxy{
    /// <summary>
    /// Galaxyで使う1天体分の、共有物理SnapshotとGalaxy Presentationの合成値です。
    /// 物理定数は<see cref="Celestial"/>、テクスチャ・発光・演出速度は
    /// <see cref="Presentation"/>に明確に分離します。
    /// </summary>
    public readonly struct GalaxyBodyInfo{
        /// <summary>共有CelestialCatalogから得た検証済み物理Snapshotです。</summary>
        public readonly CelestialBodySnapshot Celestial;

        /// <summary>Galaxy固有のテクスチャ・演出値です。</summary>
        public readonly GalaxyBodyPresentation Presentation;

        /// <summary>天体を一意に指す共有キーです。</summary>
        public string Key{
            get{
                return this.Celestial.Key;
            }
        }

        /// <summary>共有カタログの表示名です。</summary>
        public string DisplayName{
            get{
                return this.Celestial.DisplayName;
            }
        }

        /// <summary>共有カタログの赤道直径（メートル）です。</summary>
        public Omni.Logical.Scalar DiameterMeters{
            get{
                return this.Celestial.Physical.DiameterMeters;
            }
        }

        /// <summary>共有カタログの自転軸傾斜角（度）をUnity境界のfloatへ変換した値です。</summary>
        public float AxialTiltDegrees{
            get{
                if(!this.Celestial.Physical.AxialTiltDegrees.TryToFloat(out float value)){
                    throw new InvalidOperationException($"自転軸傾斜角をfloatへ変換できません: {this.Key}");
                }

                return value;
            }
        }

        /// <summary>Galaxy演出用の自転速度（度/秒）です。</summary>
        public float SpinDegreesPerSecond{
            get{
                return this.Presentation.SpinDegreesPerSecond;
            }
        }

        /// <summary>Galaxy表示用アルベドテクスチャのAssetパスです。</summary>
        public string AlbedoTexturePath{
            get{
                return this.Presentation.AlbedoTexturePath;
            }
        }

        /// <summary>Galaxy表示用発光テクスチャのAssetパスです。</summary>
        public string EmissionTexturePath{
            get{
                return this.Presentation.EmissionTexturePath;
            }
        }

        /// <summary>Galaxy表示用発光HDR強度です。</summary>
        public float EmissionHdrIntensity{
            get{
                return this.Presentation.EmissionHdrIntensity;
            }
        }

        /// <summary>Galaxyの表示用リングメッシュを付ける場合はtrueです。</summary>
        public bool HasRing{
            get{
                return this.Presentation.HasRingVisual;
            }
        }

        /// <summary>
        /// 物理SnapshotとPresentation値を同じキーで合成します。
        /// </summary>
        public GalaxyBodyInfo(CelestialBodySnapshot celestial,GalaxyBodyPresentation presentation){
            if(!string.Equals(celestial.Key,presentation.Key,StringComparison.Ordinal)){
                throw new ArgumentException("CelestialとGalaxy Presentationの天体キーが一致しません。",nameof(presentation));
            }

            this.Celestial=celestial;
            this.Presentation=presentation;
        }

        /// <summary>共有物理直径から導出した半径（メートル）です。</summary>
        public Omni.Logical.Scalar RadiusMeters{
            get{
                if(!this.Celestial.Physical.TryGetRadiusMeters(out Omni.Logical.Scalar radius)){
                    throw new InvalidOperationException($"天体半径をLogical型で計算できません: {this.Key}");
                }

                return radius;
            }
        }
    }

    /// <summary>
    /// Galaxyの物理値を共有<see cref="CelestialCatalogRuntime"/>と
    /// <see cref="SaturnRingSnapshotProvider"/>から取得するFacadeです。
    /// 直径・軸傾斜・軌道距離・土星環寸法を静的なGalaxy表へ複製してはなりません。
    /// </summary>
    public static class GalaxyBodyCatalog{
        private static string s_CachedFingerprint=string.Empty;
        private static GalaxyBodyInfo[] s_CachedBodies=Array.Empty<GalaxyBodyInfo>();

        /// <summary>物理直径の昇順に並べたGalaxy表示天体です。</summary>
        public static GalaxyBodyInfo[] Bodies{
            get{
                return GetBodies();
            }
        }

        /// <summary>土星環の内縁半径（メートル）を既存Saturn Authoringから取得します。</summary>
        public static Omni.Logical.Scalar SaturnRingInnerRadiusMeters{
            get{
                return SaturnRingSnapshotProvider.GetSnapshotOrThrow().InnerRadius;
            }
        }

        /// <summary>土星環の外縁半径（メートル）を既存Saturn Authoringから取得します。</summary>
        public static Omni.Logical.Scalar SaturnRingOuterRadiusMeters{
            get{
                return SaturnRingSnapshotProvider.GetSnapshotOrThrow().OuterRadius;
            }
        }

        /// <summary>土星環内縁を土星半径で割った無次元比です。</summary>
        public static float SaturnRingInnerRadiusRatio{
            get{
                return DivideToDimensionlessFloat(SaturnRingInnerRadiusMeters,Get("Saturn").RadiusMeters);
            }
        }

        /// <summary>土星環外縁を土星半径で割った無次元比です。</summary>
        public static float SaturnRingOuterRadiusRatio{
            get{
                return DivideToDimensionlessFloat(SaturnRingOuterRadiusMeters,Get("Saturn").RadiusMeters);
            }
        }

        /// <summary>月の共有軌道レコードに定義した地球からの軌道長半径です。</summary>
        public static Omni.Logical.Scalar EarthMoonDistanceMeters{
            get{
                return GetOrbitDistanceOrThrow("Moon","Earth");
            }
        }

        /// <summary>地球の共有軌道レコードに定義した太陽からの軌道長半径です。</summary>
        public static Omni.Logical.Scalar SunEarthDistanceMeters{
            get{
                return GetOrbitDistanceOrThrow("Earth","Sun");
            }
        }

        /// <summary>キーから合成済みGalaxy天体情報を取得します。見つからない場合は例外です。</summary>
        public static GalaxyBodyInfo Get(string key){
            if(TryGet(key,out GalaxyBodyInfo body)){
                return body;
            }

            throw new ArgumentException($"共有CelestialCatalogに存在しないGalaxy天体キーです: {key}",nameof(key));
        }

        /// <summary>キーから合成済みGalaxy天体情報を取得します。</summary>
        public static bool TryGet(string key,out GalaxyBodyInfo body){
            GalaxyBodyInfo[] bodies=GetBodies();
            if(!string.IsNullOrEmpty(key)){
                for(int i=0;i<bodies.Length;i++){
                    if(string.Equals(bodies[i].Key,key,StringComparison.Ordinal)){
                        body=bodies[i];
                        return true;
                    }
                }
            }

            body=default;
            return false;
        }

        /// <summary>2天体の共有物理直径比を返します。</summary>
        public static float DiameterRatio(string largerKey,string smallerKey){
            return DivideToDimensionlessFloat(Get(largerKey).DiameterMeters,Get(smallerKey).DiameterMeters);
        }

        private static GalaxyBodyInfo[] GetBodies(){
            CelestialCatalogSnapshot snapshot=CelestialCatalogRuntime.GetSnapshotOrThrow();
            if(s_CachedBodies.Length>0&&string.Equals(s_CachedFingerprint,snapshot.Fingerprint,StringComparison.Ordinal)){
                return s_CachedBodies;
            }

            GalaxyBodyPresentation[] presentationBodies=GalaxyPresentationCatalog.Bodies;
            var bodies=new GalaxyBodyInfo[presentationBodies.Length];
            for(int i=0;i<presentationBodies.Length;i++){
                GalaxyBodyPresentation presentation=presentationBodies[i];
                if(!snapshot.TryGet(presentation.Key,out CelestialBodySnapshot celestial)){
                    throw new InvalidOperationException($"共有CelestialCatalogにGalaxy Presentationの天体キーがありません: {presentation.Key}");
                }

                bodies[i]=new GalaxyBodyInfo(celestial,presentation);
            }

            Array.Sort(bodies,CompareByDiameter);
            s_CachedFingerprint=snapshot.Fingerprint;
            s_CachedBodies=bodies;
            return bodies;
        }

        private static int CompareByDiameter(GalaxyBodyInfo left,GalaxyBodyInfo right){
            if(left.DiameterMeters<right.DiameterMeters){
                return -1;
            }

            if(left.DiameterMeters>right.DiameterMeters){
                return 1;
            }

            return string.CompareOrdinal(left.Key,right.Key);
        }

        private static Omni.Logical.Scalar GetOrbitDistanceOrThrow(string bodyKey,string expectedCenterKey){
            CelestialBodySnapshot body=Get(bodyKey).Celestial;
            if(!body.Orbit.IsDefined||!string.Equals(body.Orbit.CentralBodyKey,expectedCenterKey,StringComparison.Ordinal)){
                throw new InvalidOperationException($"共有CelestialCatalogの{bodyKey}軌道が{expectedCenterKey}中心として定義されていません。");
            }

            return body.Orbit.SemiMajorAxisMeters;
        }

        private static Omni.Logical.Scalar ToMeters(double meters,string label){
            string text=meters.ToString("R",CultureInfo.InvariantCulture);
            if(!Omni.Logical.Scalar.TryParse(text,out Omni.Logical.Scalar value)||value<=Omni.Logical.Scalar.Zero){
                throw new InvalidOperationException($"{label}をLogical型へ変換できません: {text}");
            }

            return value;
        }

        private static float DivideToDimensionlessFloat(in Omni.Logical.Scalar numerator,in Omni.Logical.Scalar denominator){
            if(!Omni.Logical.Scalar.TryDivide(numerator,denominator,out Omni.Logical.Scalar ratio)||!ratio.TryToFloat(out float value)){
                throw new InvalidOperationException("Logical比をfloat境界へ変換できません。");
            }

            return value;
        }
    }
}
