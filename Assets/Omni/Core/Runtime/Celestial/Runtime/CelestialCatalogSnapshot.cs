using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Omni.Core;
using Omni.Localization;

namespace Omni.Celestial{
    /// <summary>
    /// 1天体の不変な物理定数です。幾何量は<see cref="Omni.Logical.Scalar"/>、
    /// 質量は桁域の異なる<see cref="Omni.Units.Mass"/>で保持します。
    /// </summary>
    public readonly struct CelestialPhysicalConstants{
        /// <summary>赤道直径（メートル）です。</summary>
        public readonly Omni.Logical.Scalar DiameterMeters;

        /// <summary>質量です。正規単位はキログラムです。</summary>
        public readonly Omni.Units.Mass Mass;

        /// <summary>自転軸傾斜角（度）です。</summary>
        public readonly Omni.Logical.Scalar AxialTiltDegrees;

        /// <summary>
        /// 物理定数を構築します。
        /// </summary>
        /// <param name="diameterMeters">赤道直径（メートル）。</param>
        /// <param name="mass">質量。</param>
        /// <param name="axialTiltDegrees">自転軸傾斜角（度）。</param>
        public CelestialPhysicalConstants(Omni.Logical.Scalar diameterMeters,Omni.Units.Mass mass,Omni.Logical.Scalar axialTiltDegrees){
            this.DiameterMeters=diameterMeters;
            this.Mass=mass;
            this.AxialTiltDegrees=axialTiltDegrees;
        }

        /// <summary>赤道半径（メートル）を返します。</summary>
        /// <returns>直径を2で割れない精度構成ではfalse。</returns>
        public bool TryGetRadiusMeters(out Omni.Logical.Scalar radiusMeters){
            return Omni.Logical.Scalar.TryScaleByPowerOfTwo(this.DiameterMeters,-1,out radiusMeters);
        }
    }

    /// <summary>
    /// 天体の不変な軌道要素です。中心天体を持たない場合は<see cref="IsDefined"/>がfalseです。
    /// </summary>
    public readonly struct CelestialOrbitalElements{
        /// <summary>軌道要素を持つ場合はtrueです。</summary>
        public readonly bool IsDefined;

        /// <summary>中心天体キーです。軌道を持たない場合は空文字です。</summary>
        public readonly string CentralBodyKey;

        /// <summary>軌道長半径（メートル）です。</summary>
        public readonly Omni.Logical.Scalar SemiMajorAxisMeters;

        /// <summary>軌道周期（秒）です。</summary>
        public readonly Omni.Logical.Scalar OrbitalPeriodSeconds;

        /// <summary>軌道離心率です。</summary>
        public readonly Omni.Logical.Scalar Eccentricity;

        /// <summary>軌道傾斜角（度）です。</summary>
        public readonly Omni.Logical.Scalar InclinationDegrees;

        /// <summary>
        /// 軌道要素を構築します。
        /// </summary>
        /// <param name="isDefined">軌道要素を持つ場合はtrue。</param>
        /// <param name="centralBodyKey">中心天体キー。</param>
        /// <param name="semiMajorAxisMeters">軌道長半径（メートル）。</param>
        /// <param name="orbitalPeriodSeconds">軌道周期（秒）。</param>
        /// <param name="eccentricity">離心率。</param>
        /// <param name="inclinationDegrees">軌道傾斜角（度）。</param>
        public CelestialOrbitalElements(
            bool isDefined,
            string centralBodyKey,
            Omni.Logical.Scalar semiMajorAxisMeters,
            Omni.Logical.Scalar orbitalPeriodSeconds,
            Omni.Logical.Scalar eccentricity,
            Omni.Logical.Scalar inclinationDegrees){
            this.IsDefined=isDefined;
            this.CentralBodyKey=centralBodyKey??string.Empty;
            this.SemiMajorAxisMeters=semiMajorAxisMeters;
            this.OrbitalPeriodSeconds=orbitalPeriodSeconds;
            this.Eccentricity=eccentricity;
            this.InclinationDegrees=inclinationDegrees;
        }

        /// <summary>中心天体を持たない空の軌道要素です。</summary>
        public static CelestialOrbitalElements None{
            get{
                return new CelestialOrbitalElements(false,string.Empty,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero,Omni.Logical.Scalar.Zero);
            }
        }
    }

    /// <summary>
    /// 1天体分の、検証済みで不変なカタログ値です。
    /// </summary>
    public readonly struct CelestialBodySnapshot{
        /// <summary>大文字小文字を区別する一意キーです。</summary>
        public readonly string Key;

        /// <summary>画面表示名です。</summary>
        public readonly string DisplayName;

        /// <summary>物理定数です。</summary>
        public readonly CelestialPhysicalConstants Physical;

        /// <summary>軌道要素です。</summary>
        public readonly CelestialOrbitalElements Orbit;

        /// <summary>
        /// 検証済みの天体Snapshotを構築します。
        /// </summary>
        /// <param name="key">一意キー。</param>
        /// <param name="displayName">表示名。</param>
        /// <param name="physical">物理定数。</param>
        /// <param name="orbit">軌道要素。</param>
        public CelestialBodySnapshot(string key,string displayName,CelestialPhysicalConstants physical,CelestialOrbitalElements orbit){
            this.Key=key??string.Empty;
            this.DisplayName=displayName??string.Empty;
            this.Physical=physical;
            this.Orbit=orbit;
        }
    }

    /// <summary>
    /// <see cref="CelestialCatalogAsset"/>から一度だけ生成する、検証済みの読み取り専用カタログです。
    /// Unity Objectを含まず、同じAuthoring内容から必ず同じ<see cref="Fingerprint"/>を生成します。
    /// </summary>
    public sealed class CelestialCatalogSnapshot{
        /// <summary>content fingerprintの正規化形式の版です。</summary>
        public const int FingerprintSchemaVersion=2;

        private readonly ReadOnlyCollection<CelestialBodySnapshot> m_Bodies;
        private readonly ReadOnlyDictionary<string,int> m_IndexByKey;

        private CelestialCatalogSnapshot(int revision,CelestialBodySnapshot[] bodies,Dictionary<string,int> indexByKey,string fingerprint){
            this.Revision=revision;
            this.m_Bodies=Array.AsReadOnly(bodies);
            this.m_IndexByKey=new ReadOnlyDictionary<string,int>(indexByKey);
            this.Fingerprint=fingerprint;
        }

        /// <summary>Authoring側で明示した改訂番号です。</summary>
        public int Revision{get;}

        /// <summary>カタログ内容を表すSHA-256 hex文字列です。</summary>
        public string Fingerprint{get;}

        /// <summary>検証済み天体数です。</summary>
        public int Count{
            get{
                return this.m_Bodies.Count;
            }
        }

        /// <summary>キー昇順に正規化された天体一覧です。</summary>
        public ReadOnlyCollection<CelestialBodySnapshot> Bodies{
            get{
                return this.m_Bodies;
            }
        }

        /// <summary>
        /// 添字で天体Snapshotを取得します。
        /// </summary>
        /// <param name="index">キー昇順の添字。</param>
        /// <returns>天体Snapshot。</returns>
        /// <exception cref="ArgumentOutOfRangeException">添字が範囲外の場合。</exception>
        public CelestialBodySnapshot GetAt(int index){
            if(index<0||index>=this.m_Bodies.Count){
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return this.m_Bodies[index];
        }

        /// <summary>
        /// キーで天体Snapshotを取得します。
        /// </summary>
        /// <param name="key">大文字小文字を区別する天体キー。</param>
        /// <param name="body">見つかったSnapshot。</param>
        /// <returns>存在する場合はtrue。</returns>
        public bool TryGet(string key,out CelestialBodySnapshot body){
            if(!string.IsNullOrEmpty(key)&&this.m_IndexByKey.TryGetValue(key,out int index)){
                body=this.m_Bodies[index];
                return true;
            }

            body=default;
            return false;
        }

        /// <summary>
        /// Authoringレコードを検証し、完全に有効なときだけ不変Snapshotを作成します。
        /// </summary>
        /// <param name="revision">Authoring改訂番号。1以上が必要です。</param>
        /// <param name="bodyAuthoring">天体Authoringレコード。</param>
        /// <param name="snapshot">成功時のSnapshot。失敗時はnull。</param>
        /// <param name="validation">失敗理由を含む検証結果。</param>
        /// <returns>検証に成功しSnapshotを生成した場合はtrue。</returns>
        public static bool TryCreate(
            int revision,
            IReadOnlyList<CelestialBodyAuthoring> bodyAuthoring,
            out CelestialCatalogSnapshot snapshot,
            out CelestialCatalogValidationResult validation){
            snapshot=null;
            var issues=new List<CelestialCatalogValidationIssue>();
            if(revision<1){
                AddIssue(issues,-1,string.Empty,CelestialCatalogValidationCode.InvalidRevision,OmniL10n.Tr("The revision number must be 1 or greater."));
            }

            if(bodyAuthoring==null||bodyAuthoring.Count==0){
                AddIssue(issues,-1,string.Empty,CelestialCatalogValidationCode.EmptyCatalog,OmniL10n.Tr("Define at least one celestial body record."));
                validation=new CelestialCatalogValidationResult(issues);
                return false;
            }

            var keyToAuthoringIndex=new Dictionary<string,int>(StringComparer.Ordinal);
            var parsedBodies=new List<ParsedBody>(bodyAuthoring.Count);
            for(int bodyIndex=0;bodyIndex<bodyAuthoring.Count;bodyIndex++){
                CelestialBodyAuthoring source=bodyAuthoring[bodyIndex];
                if(source==null){
                    AddIssue(issues,bodyIndex,string.Empty,CelestialCatalogValidationCode.NullBody,OmniL10n.Tr("The celestial body record is null."));
                    continue;
                }

                bool isCurrentBodyValid=true;
                string key=source.Key;
                if(!IsCanonicalKey(key)){
                    AddIssue(issues,bodyIndex,string.Empty,CelestialCatalogValidationCode.InvalidKey,OmniL10n.Tr("The body key must be a non-empty, normalized string with no whitespace."));
                    isCurrentBodyValid=false;
                    key=string.Empty;
                }else if(keyToAuthoringIndex.ContainsKey(key)){
                    AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.DuplicateKey,OmniL10n.Tr("The body key is duplicated."));
                    isCurrentBodyValid=false;
                }else{
                    keyToAuthoringIndex.Add(key,bodyIndex);
                }

                string displayName=source.DisplayName;
                if(!IsCanonicalDisplayName(displayName)){
                    AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.InvalidDisplayName,OmniL10n.Tr("The display name must be a normalized string that is not only whitespace."));
                    isCurrentBodyValid=false;
                }

                Omni.Logical.Scalar diameterMeters=Omni.Logical.Scalar.Zero;
                if(!Omni.Logical.Scalar.TryParse(source.DiameterMetersText,out diameterMeters)){
                    AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.InvalidDiameter,OmniL10n.Tr("Could not parse the diameter as a LogicalScalar."));
                    isCurrentBodyValid=false;
                }else if(diameterMeters<=Omni.Logical.Scalar.Zero){
                    AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.NonPositiveDiameter,OmniL10n.Tr("The diameter must be positive."));
                    isCurrentBodyValid=false;
                }

                Omni.Units.Mass mass=Omni.Units.Mass.Zero;
                if(!Omni.Units.Mass.TryFromKilograms(source.MassKilogramsText,out mass)){
                    AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.InvalidMass,OmniL10n.Tr("Could not parse the mass in kilograms."));
                    isCurrentBodyValid=false;
                }else if(mass.IsZero){
                    AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.NonPositiveMass,OmniL10n.Tr("The mass must be positive."));
                    isCurrentBodyValid=false;
                }

                Omni.Logical.Scalar axialTiltDegrees=Omni.Logical.Scalar.Zero;
                if(!Omni.Logical.Scalar.TryParse(source.AxialTiltDegreesText,out axialTiltDegrees)){
                    AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.InvalidAxialTilt,OmniL10n.Tr("Could not parse the axial tilt as a LogicalScalar."));
                    isCurrentBodyValid=false;
                }

                CelestialOrbitalElements orbit=CelestialOrbitalElements.None;
                if(source.HasOrbitRecord){
                    string centerKey=source.OrbitCenterKey;
                    if(!IsCanonicalKey(centerKey)){
                        AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.InvalidOrbitCenter,OmniL10n.Tr("The orbit center body key must be a non-empty, normalized string with no whitespace."));
                        isCurrentBodyValid=false;
                        centerKey=string.Empty;
                    }

                    Omni.Logical.Scalar semiMajorAxisMeters=Omni.Logical.Scalar.Zero;
                    if(!Omni.Logical.Scalar.TryParse(source.SemiMajorAxisMetersText,out semiMajorAxisMeters)){
                        AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.InvalidSemiMajorAxis,OmniL10n.Tr("Could not parse the semi-major axis as a LogicalScalar."));
                        isCurrentBodyValid=false;
                    }else if(semiMajorAxisMeters<=Omni.Logical.Scalar.Zero){
                        AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.NonPositiveSemiMajorAxis,OmniL10n.Tr("The semi-major axis must be positive."));
                        isCurrentBodyValid=false;
                    }

                    Omni.Logical.Scalar orbitalPeriodSeconds=Omni.Logical.Scalar.Zero;
                    if(!Omni.Logical.Scalar.TryParse(source.OrbitalPeriodSecondsText,out orbitalPeriodSeconds)){
                        AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.InvalidOrbitalPeriod,OmniL10n.Tr("Could not parse the orbital period as a LogicalScalar."));
                        isCurrentBodyValid=false;
                    }else if(orbitalPeriodSeconds<=Omni.Logical.Scalar.Zero){
                        AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.NonPositiveOrbitalPeriod,OmniL10n.Tr("The orbital period must be positive."));
                        isCurrentBodyValid=false;
                    }

                    Omni.Logical.Scalar eccentricity=Omni.Logical.Scalar.Zero;
                    if(!Omni.Logical.Scalar.TryParse(source.EccentricityText,out eccentricity)){
                        AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.InvalidEccentricity,OmniL10n.Tr("Could not parse the eccentricity as a LogicalScalar."));
                        isCurrentBodyValid=false;
                    }else if(eccentricity<Omni.Logical.Scalar.Zero||eccentricity>=Omni.Logical.Scalar.One){
                        AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.EccentricityOutOfRange,OmniL10n.Tr("The eccentricity must be 0 or greater and less than 1."));
                        isCurrentBodyValid=false;
                    }

                    Omni.Logical.Scalar inclinationDegrees=Omni.Logical.Scalar.Zero;
                    if(!Omni.Logical.Scalar.TryParse(source.OrbitalInclinationDegreesText,out inclinationDegrees)){
                        AddIssue(issues,bodyIndex,key,CelestialCatalogValidationCode.InvalidOrbitalInclination,OmniL10n.Tr("Could not parse the orbital inclination as a LogicalScalar."));
                        isCurrentBodyValid=false;
                    }

                    orbit=new CelestialOrbitalElements(true,centerKey,semiMajorAxisMeters,orbitalPeriodSeconds,eccentricity,inclinationDegrees);
                }

                if(isCurrentBodyValid){
                    var physical=new CelestialPhysicalConstants(diameterMeters,mass,axialTiltDegrees);
                    parsedBodies.Add(new ParsedBody(bodyIndex,new CelestialBodySnapshot(key,displayName,physical,orbit)));
                }
            }

            for(int i=0;i<parsedBodies.Count;i++){
                ParsedBody parsed=parsedBodies[i];
                if(!parsed.Body.Orbit.IsDefined){
                    continue;
                }

                string centerKey=parsed.Body.Orbit.CentralBodyKey;
                if(string.Equals(parsed.Body.Key,centerKey,StringComparison.Ordinal)){
                    AddIssue(issues,parsed.AuthoringIndex,parsed.Body.Key,CelestialCatalogValidationCode.SelfOrbitCenter,OmniL10n.Tr("A body cannot be its own orbit center."));
                }else if(!keyToAuthoringIndex.ContainsKey(centerKey)){
                    AddIssue(issues,parsed.AuthoringIndex,parsed.Body.Key,CelestialCatalogValidationCode.UnknownOrbitCenter,OmniL10n.Tr("The orbit center body key does not exist in the catalog."));
                }
            }

            validation=new CelestialCatalogValidationResult(issues);
            if(!validation.IsValid){
                return false;
            }

            parsedBodies.Sort(CompareParsedBodies);
            var bodies=new CelestialBodySnapshot[parsedBodies.Count];
            var indexByKey=new Dictionary<string,int>(parsedBodies.Count,StringComparer.Ordinal);
            for(int i=0;i<parsedBodies.Count;i++){
                CelestialBodySnapshot body=parsedBodies[i].Body;
                bodies[i]=body;
                indexByKey.Add(body.Key,i);
            }

            string fingerprint=ComputeFingerprint(revision,bodies);
            snapshot=new CelestialCatalogSnapshot(revision,bodies,indexByKey,fingerprint);
            return true;
        }

        private static int CompareParsedBodies(ParsedBody left,ParsedBody right){
            return string.CompareOrdinal(left.Body.Key,right.Body.Key);
        }

        private static bool IsCanonicalKey(string value){
            if(string.IsNullOrWhiteSpace(value)||!string.Equals(value,value.Trim(),StringComparison.Ordinal)){
                return false;
            }

            for(int i=0;i<value.Length;i++){
                if(char.IsWhiteSpace(value[i])){
                    return false;
                }
            }

            return true;
        }

        private static bool IsCanonicalDisplayName(string value){
            return !string.IsNullOrWhiteSpace(value)&&string.Equals(value,value.Trim(),StringComparison.Ordinal);
        }

        private static void AddIssue(
            ICollection<CelestialCatalogValidationIssue> issues,
            int bodyIndex,
            string bodyKey,
            CelestialCatalogValidationCode code,
            string message){
            issues.Add(new CelestialCatalogValidationIssue(bodyIndex,bodyKey,code,message));
        }

        private static string ComputeFingerprint(int revision,CelestialBodySnapshot[] bodies){
            var canonical=new StringBuilder();
            AppendCanonical(canonical,FingerprintSchemaVersion.ToString(CultureInfo.InvariantCulture));
            AppendCanonical(canonical,revision.ToString(CultureInfo.InvariantCulture));
            AppendCanonical(canonical,bodies.Length.ToString(CultureInfo.InvariantCulture));
            for(int i=0;i<bodies.Length;i++){
                CelestialBodySnapshot body=bodies[i];
                AppendCanonical(canonical,body.Key);
                AppendCanonical(canonical,body.DisplayName);
                AppendCanonical(canonical,body.Physical.DiameterMeters.ToString());
                AppendCanonical(canonical,body.Physical.Mass.ToString());
                AppendCanonical(canonical,body.Physical.AxialTiltDegrees.ToString());
                AppendCanonical(canonical,body.Orbit.IsDefined?"1":"0");
                AppendCanonical(canonical,body.Orbit.CentralBodyKey);
                AppendCanonical(canonical,body.Orbit.SemiMajorAxisMeters.ToString());
                AppendCanonical(canonical,body.Orbit.OrbitalPeriodSeconds.ToString());
                AppendCanonical(canonical,body.Orbit.Eccentricity.ToString());
                AppendCanonical(canonical,body.Orbit.InclinationDegrees.ToString());
            }

            byte[] data=Encoding.UTF8.GetBytes(canonical.ToString());
            byte[] digest;
            using(SHA256 hash=SHA256.Create()){
                digest=hash.ComputeHash(data);
            }

            var text=new StringBuilder(digest.Length*2);
            for(int i=0;i<digest.Length;i++){
                text.Append(digest[i].ToString("x2",CultureInfo.InvariantCulture));
            }

            return text.ToString();
        }

        private static void AppendCanonical(StringBuilder destination,string value){
            string safeValue=value??string.Empty;
            destination.Append(safeValue.Length.ToString(CultureInfo.InvariantCulture));
            destination.Append(':');
            destination.Append(safeValue);
            destination.Append('|');
        }

        private readonly struct ParsedBody{
            public readonly int AuthoringIndex;
            public readonly CelestialBodySnapshot Body;

            public ParsedBody(int authoringIndex,CelestialBodySnapshot body){
                this.AuthoringIndex=authoringIndex;
                this.Body=body;
            }
        }
    }
}
