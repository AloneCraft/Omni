using System;
using Omni;
using Omni.Core;
using UnityEngine;

namespace Omni.Bake
{
    /// <summary>
    /// カメラ非依存の静的な事前計算結果です。空間値はすべてLogicalで保持し、
    /// ワープ後の座標そのものは保存しません（保存してもカメラが動いた瞬間に無効になるため）。
    /// シーンごとに1つ、Editorで明示的にベイクしてディスクへ保存します。
    /// </summary>
    public sealed class RadialBakeData : ScriptableObject
    {
        /// <summary>決定的BVHを含む現行Bake schemaです。</summary>
        public const int CurrentSchemaVersion = 2;

        [SerializeField] private string m_SceneGuid;
        [SerializeField] private Omni.RadialSettings m_BakedSettings;
        [SerializeField] private bool m_HasLogicalCameraRegion;
        [SerializeField] private RadialLogicalAabb m_CameraRegion;
        [SerializeField] private string m_SceneContentHash;
        [SerializeField] private RadialBakeEntry[] m_Entries = Array.Empty<RadialBakeEntry>();
        [SerializeField] private RadialFarFieldGroup[] m_Groups = Array.Empty<RadialFarFieldGroup>();
        [SerializeField] private int m_SchemaVersion;
        [SerializeField] private string m_SpatialContentFingerprint;
        [SerializeField] private RadialBakeSpatialNode[] m_SpatialNodes =
            Array.Empty<RadialBakeSpatialNode>();
        [SerializeField] private int[] m_StaticEntryOrder = Array.Empty<int>();
        [SerializeField] private int[] m_FallbackEntryIndices = Array.Empty<int>();

        /// <summary>ベイク元シーンのアセットGUIDです。</summary>
        public string SceneGuid => m_SceneGuid;

        /// <summary>ベイク時点でのワープ設定です。RadialCameraの現在値と比較して陳腐化を検出します。</summary>
        public Omni.RadialSettings BakedSettings => m_BakedSettings;

        /// <summary>ベイク時に想定したLogicalカメラ可動領域を返します。</summary>
        public bool TryGetCameraRegion(out LogicalAabb cameraRegion)
        {
            cameraRegion = default;
            return m_HasLogicalCameraRegion &&
                m_CameraRegion.TryGetValue(out cameraRegion);
        }

        /// <summary>ベイク時のシーン内容（Renderer構成・Transform・Mesh）のハッシュです。</summary>
        public string SceneContentHash => m_SceneContentHash;

        /// <summary>直列化されたBake schemaの版です。旧assetは0として扱います。</summary>
        public int SchemaVersion => m_SchemaVersion;

        /// <summary>現行schemaの完全なBVHペイロードを保持していればtrueです。</summary>
        public bool IsCurrentSchema => m_SchemaVersion == CurrentSchemaVersion;

        /// <summary>Entry内容と決定的BVH構造を対応付けるfingerprintです。</summary>
        public string SpatialContentFingerprint => m_SpatialContentFingerprint ?? string.Empty;

        /// <summary>Rendererごとのベイク結果です。並びは対応するRadialBakeBindingの配列と一致します。</summary>
        public RadialBakeEntry[] Entries => m_Entries ?? Array.Empty<RadialBakeEntry>();

        /// <summary>空間的に近接する静的遠景Rendererのグループです。</summary>
        public RadialFarFieldGroup[] Groups => m_Groups ?? Array.Empty<RadialFarFieldGroup>();

        /// <summary>決定的BVHのpre-orderノードです。</summary>
        public RadialBakeSpatialNode[] SpatialNodes =>
            m_SpatialNodes ?? Array.Empty<RadialBakeSpatialNode>();

        /// <summary>BVH葉が参照する静的Entry IDの順序です。</summary>
        public int[] StaticEntryOrder => m_StaticEntryOrder ?? Array.Empty<int>();

        /// <summary>BVHへ入れず常に可視候補に残す静的Entry IDです。</summary>
        public int[] FallbackEntryIndices => m_FallbackEntryIndices ?? Array.Empty<int>();

        /// <summary>現行schemaの空間索引ペイロードを取得します。</summary>
        public bool TryGetSpatialIndex(out RadialBakeSpatialIndex spatialIndex)
        {
            spatialIndex = default;
            if (!this.IsCurrentSchema ||
                string.IsNullOrEmpty(this.SpatialContentFingerprint))
            {
                return false;
            }

            spatialIndex = new RadialBakeSpatialIndex(
                this.SpatialContentFingerprint,
                this.SpatialNodes,
                this.StaticEntryOrder,
                this.FallbackEntryIndices);
            return true;
        }

        /// <summary>ベイク結果を設定します。RadialBakerからのみ呼ばれる想定です。</summary>
        public void SetData(
            string sceneGuid,
            Omni.RadialSettings bakedSettings,
            in LogicalAabb cameraRegion,
            bool hasLogicalCameraRegion,
            string sceneContentHash,
            RadialBakeEntry[] entries,
            RadialFarFieldGroup[] groups)
        {
            m_SceneGuid = sceneGuid;
            m_BakedSettings = bakedSettings;
            m_HasLogicalCameraRegion = hasLogicalCameraRegion;
            m_CameraRegion = hasLogicalCameraRegion
                ? RadialLogicalAabb.From(cameraRegion)
                : default;
            m_SceneContentHash = sceneContentHash;
            m_Entries = entries ?? Array.Empty<RadialBakeEntry>();
            m_Groups = groups ?? Array.Empty<RadialFarFieldGroup>();
            m_SchemaVersion = CurrentSchemaVersion;
            m_SpatialContentFingerprint = string.Empty;
            m_SpatialNodes = Array.Empty<RadialBakeSpatialNode>();
            m_StaticEntryOrder = Array.Empty<int>();
            m_FallbackEntryIndices = Array.Empty<int>();
        }

        /// <summary>
        /// ベイク結果と決定的BVHを1回の更新で設定します。Bakerはこのoverloadを使い、
        /// schema、Entry配列、fingerprint、空間ノードを部分更新しません。
        /// </summary>
        public void SetData(
            string sceneGuid,
            Omni.RadialSettings bakedSettings,
            in LogicalAabb cameraRegion,
            bool hasLogicalCameraRegion,
            string sceneContentHash,
            RadialBakeEntry[] entries,
            RadialFarFieldGroup[] groups,
            in RadialBakeSpatialIndex spatialIndex)
        {
            this.SetData(
                sceneGuid,
                bakedSettings,
                in cameraRegion,
                hasLogicalCameraRegion,
                sceneContentHash,
                entries,
                groups);
            m_SpatialContentFingerprint = spatialIndex.ContentFingerprint ?? string.Empty;
            m_SpatialNodes = spatialIndex.SpatialNodes ?? Array.Empty<RadialBakeSpatialNode>();
            m_StaticEntryOrder = spatialIndex.StaticEntryOrder ?? Array.Empty<int>();
            m_FallbackEntryIndices = spatialIndex.FallbackEntryIndices ?? Array.Empty<int>();
        }
    }

    /// <summary>Logical位置をUnityシリアライザで保持するためのラッパーです。</summary>
    [Serializable]
    public struct RadialLogicalPosition3
    {
        [SerializeField] private bool m_HasValue;
        [SerializeField] private LogicalScalarField m_X;
        [SerializeField] private LogicalScalarField m_Y;
        [SerializeField] private LogicalScalarField m_Z;

        public bool HasValue => m_HasValue;

        public static RadialLogicalPosition3 From(in LogicalPosition3 value) => new RadialLogicalPosition3
        {
            m_HasValue = true,
            m_X = value.Value.X,
            m_Y = value.Value.Y,
            m_Z = value.Value.Z,
        };

        public bool TryGetValue(out LogicalPosition3 value)
        {
            value = LogicalPosition3.Zero;
            if (!m_HasValue)
                return false;

            value = new LogicalPosition3(new LogicalVector3(m_X, m_Y, m_Z));
            return true;
        }
    }

    /// <summary>Logical差分ベクトルをUnityシリアライザで保持するためのラッパーです。</summary>
    [Serializable]
    public struct RadialLogicalVector3
    {
        [SerializeField] private bool m_HasValue;
        [SerializeField] private LogicalScalarField m_X;
        [SerializeField] private LogicalScalarField m_Y;
        [SerializeField] private LogicalScalarField m_Z;

        public bool HasValue => m_HasValue;

        public static RadialLogicalVector3 From(in LogicalVector3 value) => new RadialLogicalVector3
        {
            m_HasValue = true,
            m_X = value.X,
            m_Y = value.Y,
            m_Z = value.Z,
        };

        public bool TryGetValue(out LogicalVector3 value)
        {
            value = LogicalVector3.Zero;
            if (!m_HasValue)
                return false;

            value = new LogicalVector3(m_X, m_Y, m_Z);
            return true;
        }
    }

    /// <summary>Logical AABBをUnityシリアライザで保持するためのラッパーです。</summary>
    [Serializable]
    public struct RadialLogicalAabb
    {
        [SerializeField] private RadialLogicalPosition3 m_Center;
        [SerializeField] private RadialLogicalVector3 m_Extents;

        public bool HasValue => m_Center.HasValue && m_Extents.HasValue;

        public static RadialLogicalAabb From(in LogicalAabb value) => new RadialLogicalAabb
        {
            m_Center = RadialLogicalPosition3.From(value.Center),
            m_Extents = RadialLogicalVector3.From(value.Extents),
        };

        public bool TryGetValue(out LogicalAabb value)
        {
            value = default;
            return m_Center.TryGetValue(out LogicalPosition3 center) &&
                m_Extents.TryGetValue(out LogicalVector3 extents) &&
                LogicalAabb.TryCreate(center, extents, out value);
        }
    }

    /// <summary>距離帯の分類です。</summary>
    public enum RadialBakeTier : byte
    {
        /// <summary>常にlinearRadius内（ThresholdLinearLogでは恒等写像）。</summary>
        NearField,

        /// <summary>NearFieldとFarFieldの中間帯。</summary>
        MidField,

        /// <summary>遠景キャッシュ（RadialFarFieldCache）の対象になりうる帯。</summary>
        FarField,
    }

    /// <summary>Rendererごとのカメラ非依存ベイク結果です。</summary>
    [Serializable]
    public struct RadialBakeEntry
    {
        /// <summary>実空間の権威値であるLogicalワールドAABBです。</summary>
        public RadialLogicalAabb LogicalBounds;

        /// <summary>
        /// ベイク時に得たLogicalな保守半径です。LogicalBoundsが権威値であり、
        /// この値は診断および移行内容確認向けにだけ保持します。
        /// </summary>
        public LogicalScalarField BoundingRadius;

        /// <summary>CameraRegion内のどの点から見ても保証される最小放射距離です。</summary>
        public LogicalScalarField MinimumDistanceFromCameraRegion;

        /// <summary>CameraRegion内のどの点から見ても保証される最大放射距離です。</summary>
        public LogicalScalarField MaximumDistanceFromCameraRegion;

        /// <summary>距離レンジのLogical演算が成功した場合にtrueです。falseはfail-openです。</summary>
        public bool HasLogicalDistanceRange;

        /// <summary>距離帯の分類。</summary>
        public RadialBakeTier Tier;

        /// <summary>GameObject.isStaticベースの静的判定。</summary>
        public bool IsStatic;

        /// <summary>
        /// 反射プローブのボックス投影がワープ後座標を使った場合に生じ得た誤差の見積りです。
        /// 描画境界の診断情報であり、空間正本ではありません。
        /// </summary>
        public float BoxProjectionError;

        /// <summary>所属する遠景グループ（<see cref="RadialBakeData.Groups"/>）のインデックス。無所属は-1。</summary>
        public int FarFieldGroup;

        /// <summary>権威値のLogical AABBを取得します。</summary>
        public bool TryGetLogicalBounds(out LogicalAabb bounds) =>
            LogicalBounds.TryGetValue(out bounds);

        /// <summary>ベイク済みのLogical距離範囲を取得します。</summary>
        public bool TryGetLogicalDistanceRange(
            out LogicalScalar minimumDistance,
            out LogicalScalar maximumDistance)
        {
            minimumDistance = LogicalScalar.Zero;
            maximumDistance = LogicalScalar.Zero;
            if (!HasLogicalDistanceRange)
                return false;

            minimumDistance = MinimumDistanceFromCameraRegion;
            maximumDistance = MaximumDistanceFromCameraRegion;
            return true;
        }
    }

    /// <summary>空間的に近接する静的遠景Rendererのグループです。</summary>
    [Serializable]
    public struct RadialFarFieldGroup
    {
        /// <summary>グループの代表中心（実空間のLogicalワールド座標）です。</summary>
        public RadialLogicalPosition3 RepresentativeCenter;

        /// <summary>グループ内エントリの最小放射距離（CameraRegionから見たLogical値）です。</summary>
        public LogicalScalarField MinimumDistanceFromCameraRegion;

        /// <summary>カメラがこのLogical距離だけ動くまでキャッシュを再利用してよい閾値です。</summary>
        public LogicalScalarField InvalidationDistance;

        /// <summary>無効化距離のLogical演算が成功した場合にtrueです。falseは更新を省略しません。</summary>
        public bool HasLogicalInvalidationDistance;

        /// <summary>このグループに属する<see cref="RadialBakeData.Entries"/>へのインデックス列です。</summary>
        public int[] EntryIndices;

        /// <summary>キャッシュ再利用に使うLogical無効化距離を取得します。</summary>
        public bool TryGetLogicalInvalidationDistance(out LogicalScalar distance)
        {
            distance = LogicalScalar.Zero;
            if (!HasLogicalInvalidationDistance)
                return false;

            distance = InvalidationDistance;
            return true;
        }
    }
}