using System;
using UnityEngine;

namespace Omni.Celestial{
    /// <summary>
    /// <see cref="CelestialCatalogAsset"/>に直列化する1天体分のAuthoring値です。
    /// 数値はfloatではなく10進文字列で保持し、Snapshot化時に幾何量は
    /// <see cref="Omni.Logical.Scalar"/>、質量は<see cref="Omni.Units.Mass"/>へ検証付きで
    /// 変換します。これによりInspectorの表示精度やカルチャ差で物理定数を失いません。
    /// </summary>
    [Serializable]
    public sealed class CelestialBodyAuthoring{
        [SerializeField]private string m_Key=string.Empty;
        [SerializeField]private string m_DisplayName=string.Empty;
        [SerializeField]private string m_DiameterMeters=string.Empty;
        [SerializeField]private string m_MassKilograms=string.Empty;
        [SerializeField]private string m_AxialTiltDegrees="0";
        [SerializeField]private bool m_HasOrbitRecord;
        [SerializeField]private string m_OrbitCenterKey=string.Empty;
        [SerializeField]private string m_SemiMajorAxisMeters=string.Empty;
        [SerializeField]private string m_OrbitalPeriodSeconds=string.Empty;
        [SerializeField]private string m_Eccentricity="0";
        [SerializeField]private string m_OrbitalInclinationDegrees="0";

        /// <summary>カタログ内で一意な、大文字小文字を区別する天体キーです。</summary>
        public string Key{
            get{
                return this.m_Key;
            }
        }

        /// <summary>UIやクレジットで使う表示名です。</summary>
        public string DisplayName{
            get{
                return this.m_DisplayName;
            }
        }

        /// <summary>赤道直径（メートル）の正確な10進表記です。</summary>
        public string DiameterMetersText{
            get{
                return this.m_DiameterMeters;
            }
        }

        /// <summary>質量（キログラム）の正確な10進表記です。</summary>
        public string MassKilogramsText{
            get{
                return this.m_MassKilograms;
            }
        }

        /// <summary>自転軸傾斜角（度）の正確な10進表記です。</summary>
        public string AxialTiltDegreesText{
            get{
                return this.m_AxialTiltDegrees;
            }
        }

        /// <summary>軌道レコードを定義する場合はtrueです。</summary>
        public bool HasOrbitRecord{
            get{
                return this.m_HasOrbitRecord;
            }
        }

        /// <summary>軌道中心天体のキーです。</summary>
        public string OrbitCenterKey{
            get{
                return this.m_OrbitCenterKey;
            }
        }

        /// <summary>軌道長半径（メートル）の正確な10進表記です。</summary>
        public string SemiMajorAxisMetersText{
            get{
                return this.m_SemiMajorAxisMeters;
            }
        }

        /// <summary>軌道周期（秒）の正確な10進表記です。</summary>
        public string OrbitalPeriodSecondsText{
            get{
                return this.m_OrbitalPeriodSeconds;
            }
        }

        /// <summary>軌道離心率の正確な10進表記です。</summary>
        public string EccentricityText{
            get{
                return this.m_Eccentricity;
            }
        }

        /// <summary>軌道傾斜角（度）の正確な10進表記です。</summary>
        public string OrbitalInclinationDegreesText{
            get{
                return this.m_OrbitalInclinationDegrees;
            }
        }

        /// <summary>Unityの直列化復元用の空コンストラクタです。</summary>
        public CelestialBodyAuthoring(){
        }

        /// <summary>
        /// 完全な天体Authoringレコードを構築します。入力値の妥当性はSnapshot化時に検証します。
        /// </summary>
        /// <param name="key">一意な天体キー。</param>
        /// <param name="displayName">表示名。</param>
        /// <param name="diameterMeters">赤道直径（メートル）。</param>
        /// <param name="massKilograms">質量（キログラム）。</param>
        /// <param name="axialTiltDegrees">自転軸傾斜角（度）。</param>
        /// <param name="hasOrbitRecord">軌道要素を使う場合はtrue。</param>
        /// <param name="orbitCenterKey">軌道中心の天体キー。</param>
        /// <param name="semiMajorAxisMeters">軌道長半径（メートル）。</param>
        /// <param name="orbitalPeriodSeconds">軌道周期（秒）。</param>
        /// <param name="eccentricity">離心率。</param>
        /// <param name="orbitalInclinationDegrees">軌道傾斜角（度）。</param>
        public CelestialBodyAuthoring(
            string key,
            string displayName,
            string diameterMeters,
            string massKilograms,
            string axialTiltDegrees,
            bool hasOrbitRecord=false,
            string orbitCenterKey="",
            string semiMajorAxisMeters="",
            string orbitalPeriodSeconds="",
            string eccentricity="0",
            string orbitalInclinationDegrees="0"){
            this.m_Key=key??string.Empty;
            this.m_DisplayName=displayName??string.Empty;
            this.m_DiameterMeters=diameterMeters??string.Empty;
            this.m_MassKilograms=massKilograms??string.Empty;
            this.m_AxialTiltDegrees=axialTiltDegrees??string.Empty;
            this.m_HasOrbitRecord=hasOrbitRecord;
            this.m_OrbitCenterKey=orbitCenterKey??string.Empty;
            this.m_SemiMajorAxisMeters=semiMajorAxisMeters??string.Empty;
            this.m_OrbitalPeriodSeconds=orbitalPeriodSeconds??string.Empty;
            this.m_Eccentricity=eccentricity??string.Empty;
            this.m_OrbitalInclinationDegrees=orbitalInclinationDegrees??string.Empty;
        }

        internal CelestialBodyAuthoring Clone(){
            return new CelestialBodyAuthoring(
                this.m_Key,
                this.m_DisplayName,
                this.m_DiameterMeters,
                this.m_MassKilograms,
                this.m_AxialTiltDegrees,
                this.m_HasOrbitRecord,
                this.m_OrbitCenterKey,
                this.m_SemiMajorAxisMeters,
                this.m_OrbitalPeriodSeconds,
                this.m_Eccentricity,
                this.m_OrbitalInclinationDegrees);
        }
    }
}
